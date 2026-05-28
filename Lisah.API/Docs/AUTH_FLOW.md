# Lisah API - Authentication & KYC Flow

This is the canonical reference for how a user goes from signup to a fully-verified, app-accessing account. Read this end-to-end before integrating.

## TL;DR

A new user moves through **four sequential steps**:

1. **Sign up** -> submits email, username, password -> email OTP is sent
1. **Verify email** -> submits the 6-digit code from the email
1. **Sign in** -> submits email + password -> receives JWT (with `is_kyc = false`)
1. **Complete KYC** -> submits BVN + selfie file -> receives **a new JWT** (with `is_kyc = true`)

Once the user has a token with `is_kyc = true`, they can access the main app. Until then, protected endpoints return **403**.

-----

## Key concepts

### Tokens

- **Access token (JWT)** - short-lived (~60 min). Returned by signin and KYC. Send on every protected request as `Authorization: Bearer <token>`. Carries `nameid` (user id), `email`, and **`is_kyc`** (`"true"` / `"false"`).
- **Refresh token** - 7-day lifetime. Returned as an `HttpOnly` cookie by signin. Used by `/auth/refresh` to mint a new access token without re-asking the user for credentials. You never read or send this manually; the browser does.

### KYC gating

Protected endpoints check `is_kyc` in the access token.

- `is_kyc = "true"` -> allowed
- `is_kyc = "false"` -> **403** `{"errors": "Complete KYC verification to access this resource.", "statusCode": 403}`
- No token / expired token -> **401**

**Critical**: when the user completes KYC, the `/auth/kyc` response contains a **new access token** with `is_kyc = true`. The frontend must **replace** the stored token with this new one. The user does *not* need to log in again.

### Response envelope

Every response is wrapped consistently.

**Success:**

```json
{ "data": <payload>, "statusCode": 200 }
```

**Error:**

```json
{ "errors": "human-readable message", "statusCode": 400 }
```

-----

## Happy path

### 1. Sign up

```http
POST /auth/signup
Content-Type: application/json

{
  "username": "jdoe",
  "email": "demo@example.com",
  "password": "Passw0rd!"
}
```

**201 Created:**

```json
{ "data": "Sign-up successful. Please check your email to verify your account.", "statusCode": 201 }
```

A 6-digit code is emailed. Expires in 10 minutes.

**Errors:**

- `409` - `"User already exists"`

-----

### 2. Verify email

```http
POST /auth/verify-email
Content-Type: application/json

{ "email": "demo@example.com", "code": "123456" }
```

**200 OK:** `{ "data": "Email verified successfully", "statusCode": 200 }`

**Errors:**

- `400` - `"Invalid email or user already verified"`
- `400` - `"Invalid code."` (wrong code; counts toward 5-attempt lockout)
- `400` - `"Too many attempts. Please request a new code."`
- `400` - `"Invalid or expired code."`

-----

### 3. Resend verification (optional)

```http
POST /auth/resend-verification
Content-Type: application/json

{ "email": "demo@example.com" }
```

**200 OK:** `{ "data": "Verification email resent successfully", "statusCode": 200 }`

**Errors:**

- `404` - `"User not found"`
- `400` - `"Email already verified"`
- `400` - `"Please wait before requesting another code."` (1-minute cooldown between requests)

-----

### 4. Sign in

```http
POST /auth/signin
Content-Type: application/json

{ "email": "demo@example.com", "password": "Passw0rd!" }
```

**200 OK** (also sets a `refreshToken` HttpOnly cookie):

```json
{
  "data": {
    "token": "<JWT_ACCESS_TOKEN>",
    "user": {
      "id": 1,
      "username": "jdoe",
      "email": "demo@example.com",
      "isKycVerified": false
    }
  },
  "statusCode": 200
}
```

**What to do with the response:**

- Store `token` in memory (do **not** put it in `localStorage`).
- If `user.isKycVerified === false` -> route to the KYC screen.
- If `user.isKycVerified === true` -> user has full access; route to the app.

**Errors:**

- `400` - `"User does not exist"`
- `401` - `"User not verified"` (email not verified yet — route to verify-email)
- `401` - `"Invalid Password"`

-----

### 5. Complete KYC

```http
POST /auth/kyc
Authorization: Bearer <JWT from signin>
Content-Type: multipart/form-data

Bvn=22222222222
SelfieImage=<file>
```

- In sandbox, use BVN `22222222222`.
- Selfie should be a clear JPEG/PNG of the user’s face, ≤ 5MB.
- iPhones default to HEIC - switch to “Most Compatible” in Camera settings, or re-export as JPEG.

**200 OK:**

```json
{
  "data": {
    "token": "<NEW_JWT — has is_kyc=true>",
    "firstName": "JOHN",
    "lastName": "DOE",
    "kycVerified": true
  },
  "statusCode": 200
}
```

**Replace the previously-stored access token with this new one.** All subsequent requests must use it, otherwise they’ll be blocked by KYC gating.

**Errors:**

- `400` - `"Verify your email first"`
- `400` - `"KYC already completed"`
- `400` - `"Selfie Image required"` / `"Selfie too large (max 5MB)."`
- `400` - `"Liveness check failed. Please retake your selfie."` — selfie was flagged as a spoof. Ask the user to retake in good lighting, without filters, not pointed at a screen.
- `400` - `"Your selfie does not match the BVN record."` — face mismatch with the BVN registry photo.
- `503` - `"Verification service temporarily unavailable. Please try again later."` — Dojah is having issues. Show a retry button.

-----

### 6. Access protected endpoints

```http
GET /<any protected endpoint>
Authorization: Bearer <new JWT from KYC>
```

- **200** if the token has `is_kyc = true`
- **403** with `"Complete KYC verification to access this resource."` if `is_kyc = false`
- **401** if no token or token expired (try `/auth/refresh` first before forcing re-login)

-----

## Auxiliary flows

### Forgot password

```http
POST /auth/forgot-password
Content-Type: application/json

{ "email": "demo@example.com" }
```

**Always returns 200** (does not reveal whether the account exists):

```json
{ "data": "If an account exists, a reset code has been sent.", "statusCode": 200 }
```

If the email belongs to a verified account, a 6-digit reset code is emailed. Expires in 15 minutes.

-----

### Reset password

```http
POST /auth/reset-password
Content-Type: application/json

{
  "email": "demo@example.com",
  "code": "123456",
  "newPassword": "NewPassw0rd!"
}
```

**200 OK:** `{ "data": "Password reset successful.", "statusCode": 200 }`

**Errors:**

- `400` - `"Invalid or expired code."`
- `400` - `"Invalid code."`
- `400` - `"Too many attempts. Please request a new code."`

-----

### Refresh access token

```http
POST /auth/refresh
Cookie: refreshToken=<auto-included by browser>
```

**200 OK:** `{ "data": "<NEW_JWT>", "statusCode": 200 }`

**Errors:**

- `401` - `"Refresh token missing"` or `"Invalid or expired refresh token"` (force a full re-login)

The refresh endpoint reads `IsKycVerified` from the database, so if the user completed KYC since their last token was issued, the new token will reflect that.

-----

### Logout

```http
GET /auth/logout
Cookie: refreshToken=<auto-included>
```

**200 OK:** `{ "data": "Logged out successfully", "statusCode": 200 }`

The server revokes the refresh token and clears the cookie. Clear your in-memory access token too.

-----

## Routing state machine

```
                [NOT REGISTERED]
                      |
                      │ POST /auth/signup
                      |
                      ▼
              [EMAIL UNVERIFIED]
                      |
                      │ POST /auth/verify-email
                      |
                      ▼
          [EMAIL VERIFIED, LOGGED OUT]
                      |
                      │ POST /auth/signin
                      |
                      ▼
              [LOGGED IN, NO KYC]      <- isKycVerified=false, is_kyc="false" in token
                      |
                      │ POST /auth/kyc/verify
                      |
                      ▼
                [FULLY VERIFIED]         <- new token with is_kyc="true" — app accessible
```

Frontend routing logic should be:

1. **No valid access token?** -> signin page
1. **After signin, `isKycVerified === false`?** -> KYC page
1. **Hit a protected endpoint and got 403?** -> KYC page
1. **Hit a protected endpoint and got 401?** -> try `/auth/refresh`. If that also fails -> signin page

-----

## Error handling cheatsheet

|Status|Meaning                                        |Frontend should…                                                                |
|------|-----------------------------------------------|--------------------------------------------------------------------------------|
|400   |User input issue                               |Show the `errors` message; let the user fix and retry                           |
|401   |Bad credentials, expired token, or missing auth|Send to signin (or try `/auth/refresh` first if token might have just expired)  |
|403   |KYC not complete                               |Send to KYC screen                                                              |
|404   |Resource not found                             |Show a generic error                                                            |
|409   |Conflict (e.g., email already in use)          |Show the specific error                                                         |
|503   |Upstream/third-party (Dojah) failure           |Show “Service unavailable, try again” with a retry button - don’t blame the user|

-----

## Notes on the KYC selfie

- Send as `multipart/form-data` with field name `SelfieImage`. Use a real `File` object from an `<input type="file">` (or capture from camera). Do not base64-encode - the server handles that internally.
- JPEG or PNG. **HEIC will not work.**
- Max 5MB.
- The selfie goes through two checks:
1. **Liveness** - Dojah decides whether this looks like a live human or a spoof (photo of a photo, screen capture, etc.).
1. **Face match** - Dojah compares the selfie to the photo stored on the user’s BVN. Both must pass.
- If liveness keeps failing on real photos: re-save as JPEG with rotation baked in (open in Photos/Preview -> Export -> JPEG). EXIF rotation breaks detection.

-----

## Auth header summary

|Endpoint                        |Auth required     |Notes                                        |
|--------------------------------|------------------|---------------------------------------------|
|`POST /auth/signup`             |No                |                                             |
|`POST /auth/verify-email`       |No                |                                             |
|`POST /auth/resend-verification`|No                |                                             |
|`POST /auth/signin`             |No                |Sets refresh cookie                          |
|`POST /auth/forgot-password`    |No                |Always returns 200                           |
|`POST /auth/reset-password`     |No                |                                             |
|`POST /auth/refresh`            |No (uses cookie)  |                                             |
|`GET  /auth/logout`             |No (uses cookie)  |                                             |
|`POST /auth/kyc`                |Bearer token      |Doesn’t require KYC, but does require sign-in|
|`<protected endpoints>`         |Bearer token + KYC|Returns 403 if `is_kyc` is false             |