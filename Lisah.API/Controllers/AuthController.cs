using BCrypt.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Lisah.API.Utilities;
using Lisah.API.Interfaces;
using Lisah.API.Services;
using Lisah.API.Dtos;
using Lisah.API.Data;
using Lisah.API.Entities;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    public class AuthController : ControllerBase
    {
        private readonly JwtService jwtService;
        private readonly PasswordHandlerService passwordHandler;
        private readonly LisahDbContext dbContext;
        private readonly IEmailService emailService;

        // Register Services via DI
        public AuthController(
            PasswordHandlerService _passwordHandler,
            LisahDbContext _dbContext,
            JwtService _jwtService,
            IEmailService _emailService
            )
        {
            passwordHandler = _passwordHandler;
            dbContext = _dbContext;
            jwtService = _jwtService;
            emailService = _emailService;
        }

        //-------------------------------- Sign In an existing user --------------------------------------
        /// <summary>
        /// Authenticates a user and returns access and refresh tokens.
        /// </summary>
        /// <remarks>
        /// This endpoint allows a registered and verified user to sign in by providing valid credentials.  
        /// If successful, it returns an access token and attaches a refresh token as an HttpOnly cookie.
        /// The response also includes basic user details along with aggregated statistics such as the  
        /// number of farms, ponds, and fishes associated with the user.  
        /// 
        /// If the account is unverified or credentials are invalid, appropriate error responses are returned.
        ///
        /// Sample request:
        /// 
        ///     POST /signin
        ///     {
        ///         "email": "jane.doe@example.com",
        ///         "password": "YourStrongPassword123"
        ///     }
        ///
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": {
        ///             "token": "eyJhbGciOiJIUzI1NiIsInR...",
        ///             "user": {
        ///                 "id": 1,
        ///                 "firstName": "Jane",
        ///                 "lastName": "Doe",
        ///                 "email": "jane.doe@example.com",
        ///                 "wallet": "0xabc123...",
        ///                 "farmCount": 2,
        ///                 "pondCount": 5,
        ///                 "fishCount": 1200
        ///             }
        ///         },
        ///         "statusCode": 200
        ///     }
        ///
        /// Sample error response (unverified):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "User not verified",
        ///         "statusCode": 401
        ///     }
        /// </remarks>
        /// <param name="request">User login credentials (email and password).</param>
        /// <returns>A success response with access token and user info, or an error if authentication fails.</returns>
        [HttpPost("signin")]
        [ProducesResponseType(typeof(SuccessResponseDto<AuthResponseDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<ApiResponseDto>> SignIn([FromBody] SignInDto request)
        {
            request.Email = request.Email.Trim().ToLower();
            // Query user details from database
            var userData = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Email == request.Email)
                .Select(u => new
                {
                    u.Id,
                    u.FirstName,
                    u.LastName,
                    u.Email,
                    u.IsVerified,
                    u.Password
                })
                .FirstOrDefaultAsync();

            // Check if user exists
            if (userData is null)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "User does not exist", StatusCode = StatusCodes.Status400BadRequest });
            }

            // Check if user is verified
            if (!userData.IsVerified)
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "User not verified", StatusCode = StatusCodes.Status401Unauthorized });
            }

            // Verify passwords match
            bool verified = passwordHandler.VerifyPassword(userData.Password, request.Password);
            if (!verified)
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Invalid Password", StatusCode = StatusCodes.Status401Unauthorized });
            }

            // Generate access and refresh token
            CreateTokenForUserDto user = new(userData.Id, userData.Email);
            (string accessToken, RefreshTokenEntity refreshToken) = jwtService.GenerateTokens(user, HttpContext.Connection.RemoteIpAddress?.ToString());

            // Revoke any existing refresh tokens for this user
            var existingToken = await dbContext.RefreshTokens
                                .FirstOrDefaultAsync(rt => rt.UserId == userData.Id && !rt.IsRevoked);

            if (existingToken is not null)
            {
                existingToken.IsRevoked = true;
                existingToken.ReplacedByToken = refreshToken.Token; // Clear replaced token     
            }

            dbContext.RefreshTokens.Add(refreshToken);
            await dbContext.SaveChangesAsync();

            // Attach refresh token to cookie
            Response.Cookies.Append("refreshToken", refreshToken.Token, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Expires = refreshToken.ExpiresAt,
                Path = "/"
            });

            // Send Response
            AuthResponseDto response = new()
            {
                Token = accessToken,
                User = new UserInfoDto(userData.Id, userData.FirstName, userData.LastName, userData.Email)
            };

            return Ok(new SuccessResponseDto<AuthResponseDto> { Data = response, StatusCode = StatusCodes.Status200OK });
        }

        //---------------------------------- Sign Up a new user ------------------------------------------
        /// <summary>
        /// Registers a new user account and sends an email verification link.
        /// </summary>
        /// <remarks>
        /// This endpoint allows a new user to create an account by providing their details (email, password,  
        /// first name, and last name). If the email already exists, the request is rejected.  
        /// 
        /// Upon successful registration:
        /// - The user is created with an unverified status.  
        /// - A verification token is generated and stored in the database.  
        /// - A verification email containing a unique URL is sent to the user.  
        /// 
        /// The user must verify their email before being able to sign in.  
        /// 
        /// Sample request:
        /// 
        ///     POST /signup
        ///     {
        ///         "email": "jane.doe@example.com",
        ///         "password": "YourStrongPassword123",
        ///         "firstName": "Jane",
        ///         "lastName": "Doe"
        ///     }
        /// 
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "Sign-up successful. Please check your email to verify your account.",
        ///         "statusCode": 201
        ///     }
        /// 
        /// Sample error response (user already exists):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "User already exists",
        ///         "statusCode": 409
        ///     }
        /// </remarks>
        /// <param name="request">User registration details (email, password, first name, last name).</param>
        /// <param name="config">Configuration object for retrieving app base URL.</param>
        /// <returns>
        /// A success response with a verification email sent message, or an error if the user already exists.
        /// </returns>
        [HttpPost("signup")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status409Conflict)]
        public async Task<ActionResult<ApiResponseDto>> SignUp([FromBody] SignUpDto request, IConfiguration config)
        {
            request.Email = request.Email.Trim().ToLower();
            // Check if existing user on database
            bool userExists = await dbContext.Users.AsNoTracking().AnyAsync(user => user.Email == request.Email);

            // Reject if already exist
            if (userExists)
            {
                return Conflict(new ErrorResponseDto<string> { Errors = "User already exists", StatusCode = StatusCodes.Status409Conflict });
            }

            // Create new user on database
            UserEntity user = new()
            {
                Email = request.Email,
                Password = passwordHandler.HashPassword(request.Password), // Hash the password first
                FirstName = request.FirstName,
                LastName = request.LastName,
                IsVerified = false,
            };

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            var verificationCode = RandomNumberGenerator.GetInt32(100000, 999999).ToString();

            // Store email verification code in DB
            dbContext.EmailVerifications.Add(new()
            {
                UserId = user.Id,
                VerificationCode = BCrypt.Net.BCrypt.HashPassword(verificationCode),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(10),
                IsUsed = false,
                AttemptCount = 0
            });
            await dbContext.SaveChangesAsync();
            await emailService.SendAsync(user.Email, "Verify your email", $"Your verification code is: {verificationCode}. This code will expire in 10 minutes.");

            // Send Response
            string response = "Sign-up successful. Please check your email to verify your account.";
            return Created("", new SuccessResponseDto<string> { Data = response, StatusCode = StatusCodes.Status201Created });
        }

        //------------------------------------ Verify user email ------------------------------------------
        /// <summary>
        /// Verifies a user's email address using a verification token.
        /// </summary>
        /// <remarks>
        /// This endpoint confirms a user's email by validating a previously generated verification token.  
        /// 
        /// Workflow:
        /// - The token is checked for validity (not expired, not already used, and exists in the database).  
        /// - If valid, the token is marked as used, and the user's account is marked as verified.  
        /// 
        /// Sample request:
        /// 
        ///     GET /verify-email?token=eyJhbGciOiJIUzI1NiIsInR...
        /// 
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "Email verified successfully",
        ///         "statusCode": 200
        ///     }
        /// 
        /// Sample error response (invalid or expired token):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "Invalid or expired verification token",
        ///         "statusCode": 400
        ///     }
        /// </remarks>
        /// <param name="request">The verification token sent to the user's email.</param>
        /// <returns>
        /// A success response if verification is completed, or an error if the token is invalid or expired.
        /// </returns>
        [HttpPost("verify-email")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<ApiResponseDto>> VerifyEmail([FromBody] VerifyEmailDto request)
        {
            // Normalize email input
            request.Email = request.Email.Trim().ToLower();

            // Find the unverified user by email
            var unverifiedUser = await dbContext.Users
                .FirstOrDefaultAsync(u => u.Email == request.Email && !u.IsVerified);

            if (unverifiedUser == null)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Invalid email or user already verified", StatusCode = StatusCodes.Status400BadRequest });
            }

            // Find the latest valid verification token for this user. Tbh Ive made sure only one is active at any particular time
            var verification = await dbContext.EmailVerifications
                .OrderByDescending(ev => ev.CreatedAt)
                .FirstOrDefaultAsync(ev => 
                    ev.UserId == unverifiedUser.Id &&
                    !ev.IsUsed &&
                    ev.ExpiresAt > DateTime.UtcNow);

            if (verification == null)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Invalid or expired verification code", StatusCode = StatusCodes.Status400BadRequest });
            }

            if (verification.IsLocked)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Too many attempts. Please request a new code.",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }

            // Verify the provided code against the stored hash
            if (!BCrypt.Net.BCrypt.Verify(request.Code, verification.VerificationCode))
            {
                verification.AttemptCount++;

                if (verification.AttemptCount >= 5)
                {
                    verification.IsLocked = true;
                }
                await dbContext.SaveChangesAsync();

                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Invalid code",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            // Mark the token as used
            verification.IsUsed = true;
            unverifiedUser.IsVerified = true;
            await dbContext.SaveChangesAsync();
            return Ok(new SuccessResponseDto<string> { Data = "Email verified successfully", StatusCode = StatusCodes.Status200OK });
        }

        //--------------------------------------- Refresh Access Token ----------------------------------------
        // Refresh access token using refresh token
        /// <summary>
        /// Renews a user's access token using a valid refresh token.
        /// </summary>
        /// <remarks>
        /// This endpoint issues a new access token if a valid refresh token is provided.  
        /// 
        /// Workflow:
        /// - The refresh token is retrieved from the HttpOnly cookie.  
        /// - It is validated against the database to ensure it exists, is not expired, and is not revoked.  
        /// - If valid, a new access token is generated and returned.  
        /// 
        /// Sample request:
        /// 
        ///     POST /refresh
        ///     (No body required, refresh token must be stored in cookies)
        /// 
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "eyJhbGciOiJIUzI1NiIsInR...",
        ///         "statusCode": 200
        ///     }
        /// 
        /// Sample error response (missing or invalid refresh token):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "Invalid or expired refresh token",
        ///         "statusCode": 401
        ///     }
        /// </remarks>
        /// <returns>
        /// A success response with a new access token, or an error if the refresh token is invalid or expired.
        /// </returns>
        [HttpPost("refresh")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<ApiResponseDto>> RefreshAccessToken()
        {
            var refreshToken = Request.Cookies["refreshToken"];

            if (string.IsNullOrEmpty(refreshToken))
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Refresh token missing", StatusCode = StatusCodes.Status401Unauthorized });
            }

            var existingToken = await dbContext.RefreshTokens
                .Include(rt => rt.User)
                .FirstOrDefaultAsync(rt => rt.Token == refreshToken);

            if (existingToken == null || existingToken.ExpiresAt < DateTime.UtcNow || existingToken.IsRevoked)
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Invalid or expired refresh token", StatusCode = StatusCodes.Status401Unauthorized });
            }

            // Renew access token
            string accessToken = jwtService.RenewAccessToken(new CreateTokenForUserDto(existingToken.User.Id, existingToken.User.Email));

            return Ok(new SuccessResponseDto<string>
            {
                Data = accessToken,
                StatusCode = StatusCodes.Status200OK
            });
        }

        //----------------------------------------- Logout user ------------------------------------------------
        // Logout user by revoking refresh token
        /// <summary>
        /// Logs out a user by revoking their refresh token and deleting it from cookies.
        /// </summary>
        /// <remarks>
        /// This endpoint ensures that a user's refresh token is invalidated, preventing further token renewals.  
        /// 
        /// Workflow:
        /// - The refresh token is retrieved from the HttpOnly cookie.  
        /// - If missing, the request is rejected with a 401 Unauthorized response.  
        /// - If found, the token is revoked in the database (marked as no longer valid).  
        /// - The refresh token cookie is then deleted from the client.  
        /// 
        /// Sample request:
        /// 
        ///     GET /logout
        ///     (No body required, refresh token must exist in cookies)
        /// 
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "Logged out successfully",
        ///         "statusCode": 200
        ///     }
        /// 
        /// Sample error response (missing refresh token):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "Refresh token missing",
        ///         "statusCode": 401
        ///     }
        /// </remarks>
        /// <returns>
        /// A success response confirming the user has been logged out,  
        /// or an error if no valid refresh token was found.
        /// </returns>
        [HttpGet("logout")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<ApiResponseDto>> Logout()
        {
            var refreshToken = Request.Cookies["refreshToken"];
            if (string.IsNullOrEmpty(refreshToken))
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Refresh token missing", StatusCode = StatusCodes.Status401Unauthorized });
            }
            var existingToken = await dbContext.RefreshTokens
                .FirstOrDefaultAsync(rt => rt.Token == refreshToken);
            if (existingToken != null)
            {
                existingToken.IsRevoked = true;
                await dbContext.SaveChangesAsync();
            }
            Response.Cookies.Delete("refreshToken", new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                //Path = "/refresh-token",
                Expires = DateTime.UtcNow.AddDays(-1) // ensures full deletion
            });
            return Ok(new SuccessResponseDto<string> { Data = "Logged out successfully", StatusCode = StatusCodes.Status200OK });
        }

        //--------------------------------------- Resend verification email ---------------------------------------
        // Resend verification email
        /// <summary>
        /// Resends an email verification link to a registered user who has not yet verified their account.
        /// </summary>
        /// <remarks>
        /// This endpoint allows users who have registered but not yet verified their email to request a new  
        /// verification link. If the user exists and is unverified, any previously issued tokens are invalidated,  
        /// and a fresh token is generated. A verification link containing the new token is then sent to the  
        /// user’s email. Cooldown of a minute before requesting another code is implemented to prevent abuse.
        /// 
        /// If the user is not found or is already verified, appropriate error responses are returned.
        ///
        /// Sample request:
        /// 
        ///     POST /resend-verification
        ///     {
        ///         "email": "jane.doe@example.com"
        ///     }
        ///
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "Verification email resent successfully",
        ///         "statusCode": 200
        ///     }
        ///
        /// Sample error response (already verified):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "Email already verified",
        ///         "statusCode": 400
        ///     }
        ///
        /// Sample error response (not found):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "User not found",
        ///         "statusCode": 404
        ///     }
        /// </remarks>
        /// <param name="request">The email of the user requesting a new verification link.</param>
        /// <param name="config">Application configuration for resolving the base URL.</param>
        /// <returns>A success response if the verification email is resent, or an error if the request fails.</returns>
        [HttpPost("resend-verification")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ApiResponseDto>> ResendVerification([FromBody] ResendVerificationDto request, IConfiguration config)
        {
            var user = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == request.Email);
            if (user == null)
            {
                return NotFound(new ErrorResponseDto<string>
                {
                    Errors = "User not found",
                    StatusCode = StatusCodes.Status404NotFound
                });
            }

            if (user.IsVerified)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Email already verified",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            var userVerifications = await dbContext.EmailVerifications
                .Where(ev => ev.UserId == user.Id)
                .OrderByDescending(ev => ev.CreatedAt)
                .ToListAsync();

            var lastCode = userVerifications.FirstOrDefault();

            var cooldown = TimeSpan.FromMinutes(1);

            if (lastCode != null && lastCode.CreatedAt > DateTime.UtcNow.Subtract(cooldown))
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Please wait before requesting another code.",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            // Mark any existing tokens as used
            foreach (var old in userVerifications.Where(ev => !ev.IsUsed))
            {
                old.IsUsed = true;
            }

            // Create a new token
            var verificationCode = RandomNumberGenerator.GetInt32(100000, 999999).ToString();

            // Store email verification code in DB
            dbContext.EmailVerifications.Add(new()
            {
                UserId = user.Id,
                VerificationCode = BCrypt.Net.BCrypt.HashPassword(verificationCode),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(10),
                IsUsed = false,
                AttemptCount = 0
            });
            await dbContext.SaveChangesAsync();
            await emailService.SendAsync(user.Email, "Verify your email", $"Your verification code is: {verificationCode}. This code will expire in 10 minutes.");
            return Ok(new SuccessResponseDto<string>
            {
                Data = "Verification email resent successfully",
                StatusCode = StatusCodes.Status200OK
            });
        }

        //----------------------------------------- Forgot Password ----------------------------------------
        // Send password reset link to email
        /// <summary>
        /// Initiates the password reset process by sending a reset link to the user’s registered email.
        /// </summary>
        /// <remarks>
        /// This endpoint allows a verified user to request a password reset link.  
        /// If the user exists and the account is verified, a secure token is generated, stored in the database with an expiration time,  
        /// and sent to the user’s email inside a reset link.  
        /// 
        /// If the user does not exist or the account is unverified, appropriate error responses are returned.
        /// 
        /// Sample request:
        /// 
        ///     POST /forgot-password
        ///     {
        ///         "email": "jane.doe@example.com"
        ///     }
        /// 
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "A link to reset your password has been sent to your mail",
        ///         "statusCode": 200
        ///     }
        /// 
        /// Sample error response (unverified account):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "User Account not verified",
        ///         "statusCode": 401
        ///     }
        /// 
        /// Sample error response (user not found):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "User not found",
        ///         "statusCode": 404
        ///     }
        /// </remarks>
        /// <param name="request">The email of the user requesting a password reset.</param>
        /// <param name="config">Application configuration used to resolve the base URL for the reset link.</param>
        /// <returns>A success response with confirmation that the reset link was sent, or an error if the request fails.</returns>
        [HttpPost("forgot-password")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ApiResponseDto>> ForgotPassword([FromBody] ForgotPasswordDto request, IConfiguration config)
        {
            // Check if existing user on database
            var user = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Email == request.Email)
                .Select(u => new
                {
                    u.Id,
                    u.Email,
                    u.IsVerified,
                })
                .FirstOrDefaultAsync();

            if (user == null)
            {
                return NotFound(new ErrorResponseDto<string> { Errors = "User not found", StatusCode = StatusCodes.Status404NotFound });
            }
            if (!user.IsVerified)
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "User Account not verified", StatusCode = StatusCodes.Status401Unauthorized });
            }

            string passwordResetToken = TokenGenerator.GenerateSecureToken();
            string encodedToken = Uri.EscapeDataString(passwordResetToken);
            string? configuredBaseUrl = Environment.GetEnvironmentVariable("APP_BASE_URL")
                            ?? config["AppSettings:BaseUrl"];

            string baseUrl = !string.IsNullOrWhiteSpace(configuredBaseUrl) ? configuredBaseUrl : $"{Request.Scheme}://{Request.Host}";
            string passwordResetUrl = $"{baseUrl}/reset-password?token={encodedToken}";

            await emailService.SendAsync(user.Email, "Reset your password", $"A request to reset your password was initiated: {passwordResetUrl}. If this was not you. Please ignore this mail");

            // Store email verification token in DB
            dbContext.PasswordResetTokens.Add(new()
            {
                UserId = user.Id,
                TokenHash = TokenHasher.HashToken(passwordResetToken),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                IsUsed = false
            });
            await dbContext.SaveChangesAsync();

            return Ok(new SuccessResponseDto<string>
            {
                Data = "A link to reset your password has been sent to your mail",
                StatusCode = StatusCodes.Status200OK
            });
        }

        //------------------------------------------- Reset Password -----------------------------------------------
        // Reset password using reset token
        /// <summary>
        /// Resets a user’s password using a valid password reset token.
        /// </summary>
        /// <remarks>
        /// This endpoint allows a user to reset their password by submitting a new password along with a valid reset token.  
        /// The token must not be expired or previously used. If the token is valid, the user’s password is updated and the  
        /// token is marked as used to prevent reuse.  
        /// 
        /// If the token is invalid, expired, or already used, or if the associated user is not found, appropriate error  
        /// responses are returned.
        /// 
        /// Sample request:
        /// 
        ///     POST /reset-password
        ///     {
        ///         "token": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
        ///         "newPassword": "NewStrongPassword123"
        ///     }
        /// 
        /// Sample successful response:
        /// 
        ///     {
        ///         "success": true,
        ///         "data": "Password reset successful.",
        ///         "statusCode": 200
        ///     }
        /// 
        /// Sample error response (invalid/expired token):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "Invalid or expired reset token.",
        ///         "statusCode": 400
        ///     }
        /// 
        /// Sample error response (user not found):
        /// 
        ///     {
        ///         "success": false,
        ///         "errors": "User not found.",
        ///         "statusCode": 404
        ///     }
        /// </remarks>
        /// <param name="request">The reset password request containing the token and the new password.</param>
        /// <returns>A success response if the password reset is successful, or an error response if it fails.</returns>
        [HttpPost("reset-password")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ApiResponseDto>> ResetPassword([FromBody] ResetPasswordDto request)
        {
            string hashedToken = TokenHasher.HashToken(request.Token);

            var resetTokenEntry = await dbContext.PasswordResetTokens
                .FirstOrDefaultAsync(t =>
                    t.TokenHash == hashedToken &&
                    t.ExpiresAt > DateTime.UtcNow &&
                    !t.IsUsed);

            if (resetTokenEntry is null)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Invalid or expired reset token.",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }

            var user = await dbContext.Users.FindAsync(resetTokenEntry.UserId);
            if (user is null)
            {
                return NotFound(new ErrorResponseDto<string>
                {
                    Errors = "User not found.",
                    StatusCode = StatusCodes.Status404NotFound
                });
            }

            // Update password
            user.Password = passwordHandler.HashPassword(request.NewPassword);
            resetTokenEntry.IsUsed = true;
            await dbContext.SaveChangesAsync();

            return Ok(new SuccessResponseDto<string>
            {
                Data = "Password reset successful.",
                StatusCode = StatusCodes.Status200OK
            });
        }
    }
}
