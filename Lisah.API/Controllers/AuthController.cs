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
        private readonly OtpService otpService;
        private readonly ILogger<AuthController> logger;

        // Register Services via DI
        public AuthController(
            PasswordHandlerService _passwordHandler,
            LisahDbContext _dbContext,
            JwtService _jwtService,
            IEmailService _emailService,
            OtpService _otpService,
            ILogger<AuthController> _logger
            )
        {
            passwordHandler = _passwordHandler;
            dbContext = _dbContext;
            jwtService = _jwtService;
            emailService = _emailService;
            otpService = _otpService;
            logger = _logger;
        }

        /// <summary>
        /// Sign in to an existing account.
        /// </summary>
        /// <remarks>
        /// On success, returns a JWT access token in the body and a 7-day refresh token in an
        /// <c>HttpOnly</c> cookie. The response's <c>user.isKycVerified</c> flag tells the frontend
        /// whether to route the user into the app or to the KYC screen.
        /// </remarks>
        /// <response code="200">Sign-in successful.</response>
        /// <response code="400">No account exists for the provided email.</response>
        /// <response code="401">Email not verified, or password is incorrect.</response>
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
                    u.Username,
                    u.Email,
                    u.IsEmailVerified,
                    u.IsKycVerified,
                    u.Password
                })
                .FirstOrDefaultAsync();

            // Check if user exists
            if (userData is null)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "User does not exist", StatusCode = StatusCodes.Status400BadRequest });
            }

            // Check if user is verified
            if (!userData.IsEmailVerified)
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
            CreateTokenForUserDto user = new(userData.Id, userData.Email, userData.IsKycVerified);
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
                User = new UserInfoDto(userData.Id, userData.Username, userData.Email, userData.IsKycVerified)
            };

            return Ok(new SuccessResponseDto<AuthResponseDto> { Data = response, StatusCode = StatusCodes.Status200OK });
        }

        /// <summary>
        /// Create a new user account.
        /// </summary>
        /// <remarks>
        /// On success, a 6-digit verification code is emailed to the address provided. The code
        /// expires in 10 minutes. The account remains in an <c>unverified</c> state until
        /// <c>verify-email</c> is called with the correct code.
        /// </remarks>
        /// <response code="201">Sign-up successful. Verification email sent.</response>
        /// <response code="409">An account already exists for the provided email.</response>
        [HttpPost("signup")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status409Conflict)]
        public async Task<ActionResult<ApiResponseDto>> SignUp([FromBody] SignUpDto request)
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
                Username = request.Username,
                Password = passwordHandler.HashPassword(request.Password), // Hash the password first           
                IsEmailVerified = false,
            };

            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            var otp = await otpService.CreateAsync(user.Id, OtpPurpose.EmailVerification);

            try
            {
                await emailService.SendAsync(user.Email, "Verify your email",
                    $"Your verification code is: {otp.Code}. It expires in 10 minutes.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Verification email failed to send for {Email}", user.Email);
                // account + OTP already exist; let them request a resend instead of 500-ing
            }

            // Send Response
            string response = $"Sign-up successful. Please check your email to verify your account. Token is {otp.Code}";
            return Created("", new SuccessResponseDto<string> { Data = response, StatusCode = StatusCodes.Status201Created });
        }

        /// <summary>
        /// Verify the user's email using the 6-digit code sent at signup.
        /// </summary>
        /// <remarks>
        /// After 5 failed attempts the active code is locked and a new one must be requested via
        /// <c>verify-email</c>.
        /// </remarks>
        /// <response code="200">Email verified successfully. The user can now sign in.</response>
        /// <response code="400">Invalid email, expired code, wrong code, or too many attempts.</response>
        [HttpPost("verify-email")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<ApiResponseDto>> VerifyEmail([FromBody] VerifyEmailDto request)
        {
            // Normalize email input
            request.Email = request.Email.Trim().ToLower();

            // Find the unverified user by email
            var unverifiedUser = await dbContext.Users
                .FirstOrDefaultAsync(u => u.Email == request.Email && !u.IsEmailVerified);

            if (unverifiedUser == null)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Invalid email or user already verified", StatusCode = StatusCodes.Status400BadRequest });
            }

            var result = await otpService.VerifyAsync(unverifiedUser.Id, OtpPurpose.EmailVerification, request.Code);

            if (!result.Success)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = result.Error, StatusCode = StatusCodes.Status400BadRequest });
            }

            unverifiedUser.IsEmailVerified = true;
            await dbContext.SaveChangesAsync();
            return Ok(new SuccessResponseDto<string> { Data = "Email verified successfully", StatusCode = StatusCodes.Status200OK });
        }


        /// <summary>
        /// Exchange the refresh token cookie for a new access token.
        /// </summary>
        /// <remarks>
        /// Reads the user's current <c>IsKycVerified</c> from the database, so a freshly-issued token
        /// reflects KYC completion even if the previous token was issued before KYC was finished.
        /// </remarks>
        /// <response code="200">New access token returned.</response>
        /// <response code="401">Refresh token missing, expired, or revoked.</response>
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
            string accessToken = jwtService.RenewAccessToken(new CreateTokenForUserDto(existingToken.User.Id, existingToken.User.Email, existingToken.User.IsKycVerified));

            return Ok(new SuccessResponseDto<string>
            {
                Data = accessToken,
                StatusCode = StatusCodes.Status200OK
            });
        }

        /// <summary>
        /// Log out by revoking the active refresh token and clearing the cookie.
        /// </summary>
        /// <remarks>
        /// The frontend should also discard its in-memory access token after calling this.
        /// </remarks>
        /// <response code="200">Logout successful.</response>
        /// <response code="401">No refresh token cookie was present.</response>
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
        public async Task<ActionResult<ApiResponseDto>> ResendVerification([FromBody] ResendVerificationDto request)
        {
            // normalize email
            var email = request.Email.Trim().ToLower();

            var user = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == request.Email);
            if (user is null)
            {
                return NotFound(new ErrorResponseDto<string>
                {
                    Errors = "User not found",
                    StatusCode = StatusCodes.Status404NotFound
                });
            }

            if (user.IsEmailVerified)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Email already verified",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }

            var otp = await otpService.CreateAsync(user.Id, OtpPurpose.EmailVerification);
            if (!otp.Success)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = otp.Error,
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            try
            {
                await emailService.SendAsync(user.Email, "Verify your email", $"Your verification code is: {otp.Code}. It expires in 10 minutes.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Verification email failed to send for {Email}", user.Email);
                // account + OTP already exist; let them request a resend instead of 500-ing
            }
            return Ok(new SuccessResponseDto<string>
            {
                Data = $"Verification email resent successfully. Code is {otp.Code}",
                StatusCode = StatusCodes.Status200OK
            });
        }

        /// <summary>
        /// Initiate a password reset. A 6-digit code will be emailed if the account exists.
        /// </summary>
        /// <remarks>
        /// Always returns 200 with a generic message to prevent attackers from enumerating which
        /// emails are registered. The reset code expires in 15 minutes.
        /// </remarks>
        /// <response code="200">Always - the response is generic whether or not the account exists.</response>
        [HttpPost("forgot-password")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ApiResponseDto>> ForgotPassword([FromBody] ForgotPasswordDto request)
        {
            // Check if existing user on database
            var user = await dbContext.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email == request.Email.Trim().ToLower());

            //const string generic = $"If an account exists, a reset code has been sent.";
            string generic = $"If an account exists, a reset code has been sent.";

            if (user is null || !user.IsEmailVerified) // not revealing existence on purpose
            {
                return Ok(new SuccessResponseDto<string> { Data = generic, StatusCode = StatusCodes.Status200OK });
            }

            var otp = await otpService.CreateAsync(user.Id, OtpPurpose.PasswordReset, validity: TimeSpan.FromMinutes(15));

            if(otp.Success)
            {
                try
                {
                    await emailService.SendAsync(user.Email, "Reset your password", $"Your password reset code is : {otp.Code}. It expires in 15 minutes. If this wasn't you, ignore this email");
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Password reset mail failed to send for {Email}", user.Email);
                    // account + OTP already exist; let them request a resend instead of 500-ing
                }
            }
            generic += $"Code is {otp.Code}";
            return Ok(new SuccessResponseDto<string>
            {
                Data = generic,
                StatusCode = StatusCodes.Status200OK
            });
        }

        /// <summary>
        /// Set a new password using the code received via <c>forgot-password</c>.
        /// </summary>
        /// <response code="200">Password reset successfully.</response>
        /// <response code="400">Invalid email, wrong/expired code, or too many failed attempts.</response>
        [HttpPost("reset-password")]
        [ProducesResponseType(typeof(SuccessResponseDto<string>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ApiResponseDto>> ResetPassword([FromBody] ResetPasswordDto request)
        {
            

            var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == request.Email.Trim().ToLower());
            if (user is null) // the error message is intentional here so not to leak existence
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = "Invalid or expired code.",
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            var result = await otpService.VerifyAsync(user.Id, OtpPurpose.PasswordReset, request.Code);
            if(!result.Success)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = result.Error,
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }

            // Update password
            user.Password = passwordHandler.HashPassword(request.NewPassword);
            await dbContext.SaveChangesAsync();

            return Ok(new SuccessResponseDto<string>
            {
                Data = "Password reset successful.",
                StatusCode = StatusCodes.Status200OK
            });
        }
    }
}
