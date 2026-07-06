using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Integrations.Dojah;
using Lisah.API.Integrations.Dojah.Dtos;
using Lisah.API.Services;
using Lisah.API.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using static Org.BouncyCastle.Math.EC.ECCurve;

namespace Lisah.API.Controllers
{
    /// <summary>
    /// KYC (Know Your Customer) verification endpoints. Requires an authenticated user.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class KycController : ControllerBase
    {
        private readonly DojahService _dojahService;
        private readonly BvnProtector _bvnProtector;
        private readonly JwtService _jwtService;
        private readonly LisahDbContext dbContext;
        private readonly ILogger<KycController> _logger;
        private readonly IConfiguration _config;
        private readonly WalletProvisioningService _provisioning;

        public KycController(DojahService dojahService, LisahDbContext _dbContext, JwtService jwtService, ILogger<KycController> logger, IConfiguration config, BvnProtector bvnProtector, WalletProvisioningService provisioning)
        {
            _dojahService = dojahService;
            dbContext = _dbContext;
            _jwtService = jwtService;
            _logger = logger;
            _bvnProtector = bvnProtector;
            _provisioning = provisioning;
            _config = config;
        }

        /// <summary>
        /// Submit BVN and selfie for KYC verification directly (No Dojah widget).
        /// </summary>
        /// <remarks>
        /// Sent as <c>multipart/form-data</c>. Performs two checks against Dojah:
        /// <list type="number">
        ///   <item><description><b>Liveness</b> — confirms the selfie is of a live human (not a screen or print).</description></item>
        ///   <item><description><b>BVN match</b> — pulls the photo on file at the BVN registry and compares to the selfie.</description></item>
        /// </list>
        /// On success, the user's <c>FirstName</c> and <c>LastName</c> are populated from the BVN
        /// (source of truth), and the response includes a **new access token with <c>is_kyc=true</c>**
        /// that the frontend must use for subsequent requests.
        /// </remarks>
        /// <response code="200">KYC passed. New access token returned.</response>
        /// <response code="400">Validation failure, liveness failure, face mismatch, or KYC already completed.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Dojah is temporarily unavailable (low balance, upstream failure, timeout).</response>
        [HttpPost("verify")]
        [RequestSizeLimit(10 * 1024 * 1024)]
        [ProducesResponseType(typeof(SuccessResponseDto<KycResultDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<ApiResponseDto>> SubmitKyc([FromForm] KycSubmitDto request)
        {
            var idClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(idClaim, out var userId))
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Invalid token", StatusCode = StatusCodes.Status401Unauthorized });
            }
                
            var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId);

            if (user is null)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "User not found", StatusCode = StatusCodes.Status400BadRequest });
            }
                
            if (!user.IsEmailVerified)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Verify your email first", StatusCode = StatusCodes.Status400BadRequest });
            }
                

            // if (!user.IsPhoneVerified)   // incase we do phone verification
            //     return BadRequest(new ErrorResponseDto<string> { Errors = "Verify your phone first", StatusCode = 400 });

            if (user.IsKycVerified)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "KYC already completed", StatusCode = StatusCodes.Status400BadRequest });
            }
            
            if (request.SelfieImage is null || request.SelfieImage.Length == 0)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Selfie Image required", StatusCode= StatusCodes.Status400BadRequest });
            }

            if (request.SelfieImage.Length > 5 * 1024 * 1024)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Selfie too large (max 5MB).", StatusCode = StatusCodes.Status400BadRequest});
            }

            using var ms = new MemoryStream();
            await request.SelfieImage.CopyToAsync(ms);
            var selfieBase64 = Convert.ToBase64String(ms.ToArray());

            ///-----------------------------------Dev
            var bypass = _config.GetValue<bool>("Dojah:BypassChecks");

            if (bypass)
            {
                _logger.LogWarning("DOJAH BYPASS ENABLED — accepting KYC without real checks. User {UserId}", userId);
                user.FirstName = "Test";
                user.LastName = "User";
                user.BVN = request.Bvn;
                user.BvnHash = _bvnProtector.Hash(request.Bvn);
                user.IsKycVerified = true;
                await dbContext.SaveChangesAsync();

                // KYC passed → the user's wallets exist before they even leave this screen.
                // Best-effort: a provider hiccup logs and retries later, never fails the KYC.
                await _provisioning.ProvisionAfterKycAsync(user);

                var freshToken = _jwtService.RenewAccessToken(new CreateTokenForUserDto(user.Id, user.Email, true));
                return Ok(new SuccessResponseDto<KycResultDto>
                {
                    Data = new KycResultDto(freshToken, user.FirstName, user.LastName, true),
                    StatusCode = StatusCodes.Status200OK
                });
            }
            //-------------------------------------------------------------------
            // 1) Liveness — gate before spending on the BVN call. Trust Dojah's boolean.
            try
            {
                var liveness = await _dojahService.CheckLivenessAsync(selfieBase64);
                //if (!liveness.LivenessCheck)
                if (!liveness.Face.Detected || liveness.Liveness.Spoof)
                {
                    _logger.LogWarning($"Liveness failed for user {userId}: detected={liveness.Face.Detected}, spoof={liveness.Liveness.Spoof}, spoofConfidence={liveness.Liveness.Confidence}, brightness={liveness.Face?.Quality?.Brightness}, sharpness={liveness.Face?.Quality?.Sharpness}, msg={liveness.Face?.Message}");
                    return BadRequest(new ErrorResponseDto<string> { Errors = "Liveness check failed. Please retake your selfie.", StatusCode = StatusCodes.Status400BadRequest });
                }

                // 2) BVN + selfie face match (also returns canonical identity)
                var bvn = await _dojahService.VerifyBvnWithSelfieAsync(request.Bvn, selfieBase64);
                if (!bvn.SelfieVerification.Match)
                {
                    return BadRequest(new ErrorResponseDto<string> { Errors = "Your selfie does not match the BVN record.", StatusCode = StatusCodes.Status400BadRequest });
                }

                // 3) BVN is source of truth
                var bvnHash = _bvnProtector.Hash(request.Bvn);
                var bvnInUse = await dbContext.Users.AnyAsync(u => u.BvnHash == bvnHash && u.Id != userId);
                if (bvnInUse)
                {
                    _logger.LogWarning("KYC rejected for user {UserId}: BVN already linked to another account.", userId);
                    return BadRequest(new ErrorResponseDto<string> { Errors = "This BVN is already linked to another account.", StatusCode = StatusCodes.Status400BadRequest });
                }

                user.FirstName = bvn.FirstName;
                user.LastName = bvn.LastName;
                user.BVN = request.Bvn;
                user.BvnHash = bvnHash;
                user.IsKycVerified = true;
                await dbContext.SaveChangesAsync();

                // KYC passed → the user's wallets exist before they even leave this screen.
                // Best-effort: a provider hiccup logs and retries later, never fails the KYC.
                await _provisioning.ProvisionAfterKycAsync(user);

                var freshToken = _jwtService.RenewAccessToken(new CreateTokenForUserDto(user.Id, user.Email, true));

                return Ok(new SuccessResponseDto<KycResultDto>
                {
                    Data = new KycResultDto(freshToken, user.FirstName, user.LastName, true),
                    StatusCode = StatusCodes.Status200OK
                });
            }
            catch (DojahException ex)
            {
                var status = (int)ex.StatusCode is 402 or 424 or >= 500 or 0
                    ? StatusCodes.Status503ServiceUnavailable
                    : StatusCodes.Status400BadRequest;

                return StatusCode(status, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = status });
            }
        }

        /// <summary>
        /// Confirm a KYC verification compltede via Dojah widget. Takes the reference_id returned by the widget's onSuccess callback
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost("confirm")]
        [ProducesResponseType(typeof(SuccessResponseDto<KycResultDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ErrorResponseDto<string>), StatusCodes.Status503ServiceUnavailable)]
        public async Task<ActionResult<ApiResponseDto>> ConfirmKyc([FromBody] KycConfirmDto request)
        {
            var idClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(idClaim, out var userId))
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Invalid token", StatusCode = StatusCodes.Status401Unauthorized });

            var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user is null)
                return BadRequest(new ErrorResponseDto<string> { Errors = "User not found", StatusCode = StatusCodes.Status400BadRequest });

            if (!user.IsEmailVerified)
                return BadRequest(new ErrorResponseDto<string> { Errors = "Verify your email first", StatusCode = StatusCodes.Status400BadRequest });

            if (user.IsKycVerified)
                return BadRequest(new ErrorResponseDto<string> { Errors = "KYC already completed", StatusCode = StatusCodes.Status400BadRequest });

            // Dev bypass (same as before, just no selfie to pretend about)
            if (_config.GetValue<bool>("Dojah:BypassChecks"))
            {
                _logger.LogWarning("DOJAH BYPASS — accepting KYC for user {UserId}", userId);
                user.FirstName = "Test"; user.LastName = "User"; user.IsKycVerified = true;
                await dbContext.SaveChangesAsync();
                await _provisioning.ProvisionAfterKycAsync(user);
                var bypassToken = _jwtService.RenewAccessToken(new CreateTokenForUserDto(user.Id, user.Email, true));
                return Ok(new SuccessResponseDto<KycResultDto>
                {
                    Data = new KycResultDto(bypassToken, user.FirstName, user.LastName, true),
                    StatusCode = StatusCodes.Status200OK
                });
            }

            try
            {
                var verification = await _dojahService.GetVerificationByReferenceAsync(request.ReferenceId);

                // SECURITY: confirm this reference_id belongs to this user.
                // The frontend will pass user_id in widget metadata. we verify it matches.
                var metaUserId = verification.Metadata?.TryGetProperty("user_id", out var v) == true ? v.GetString() : null;
                if (metaUserId != userId.ToString())
                {
                    _logger.LogWarning("Reference {Ref} metadata user_id {Meta} doesn't match JWT user {User}", request.ReferenceId, metaUserId, userId);
                    return BadRequest(new ErrorResponseDto<string> { Errors = "Invalid verification reference.", StatusCode = StatusCodes.Status400BadRequest });
                }

                if (!string.Equals(verification.VerificationStatus, "Completed", StringComparison.OrdinalIgnoreCase))
                    return BadRequest(new ErrorResponseDto<string> { Errors = $"Verification status is '{verification.VerificationStatus}'.", StatusCode = StatusCodes.Status400BadRequest });

                if (verification.Data?.Selfie?.Status != true)
                    return BadRequest(new ErrorResponseDto<string> { Errors = "Selfie/liveness verification failed.", StatusCode = StatusCodes.Status400BadRequest });

                if (verification.Data?.GovernmentData?.Status != true)
                    return BadRequest(new ErrorResponseDto<string> { Errors = "Government ID verification failed.", StatusCode = StatusCodes.Status400BadRequest });

                // BVN is source of truth; fall back to user_data if BVN entity is missing
                var bvnEntity = verification.Data?.GovernmentData?.Data?.Bvn?.Entity;
                var userPayload = verification.Data?.UserData?.Data;

                user.FirstName = bvnEntity?.FirstName ?? userPayload?.FirstName ?? "";
                user.LastName = bvnEntity?.LastName ?? userPayload?.LastName ?? "";
                user.BVN = bvnEntity?.Bvn;

                // LOOSE END FIX: this path previously never set BvnHash, so BVN-based lookups and
                // duplicate detection couldn't see widget-verified users. Hash it and guard duplicates.
                if (!string.IsNullOrWhiteSpace(bvnEntity?.Bvn))
                {
                    var bvnHash = _bvnProtector.Hash(bvnEntity.Bvn);
                    var bvnInUse = await dbContext.Users.AnyAsync(u => u.BvnHash == bvnHash && u.Id != userId);
                    if (bvnInUse)
                    {
                        _logger.LogWarning("KYC (widget) rejected for user {UserId}: BVN already linked to another account.", userId);
                        return BadRequest(new ErrorResponseDto<string> { Errors = "This BVN is already linked to another account.", StatusCode = StatusCodes.Status400BadRequest });
                    }
                    user.BvnHash = bvnHash;
                }

                user.IsKycVerified = true;
                await dbContext.SaveChangesAsync();

                // KYC passed → the user's wallets exist before they even leave this screen.
                // Best-effort: a provider hiccup logs and retries later, never fails the KYC.
                await _provisioning.ProvisionAfterKycAsync(user);

                var freshToken = _jwtService.RenewAccessToken(new CreateTokenForUserDto(user.Id, user.Email, true));
                return Ok(new SuccessResponseDto<KycResultDto>
                {
                    Data = new KycResultDto(freshToken, user.FirstName, user.LastName, true),
                    StatusCode = StatusCodes.Status200OK
                });
            }
            catch (DojahException ex)
            {
                var status = (int)ex.StatusCode is 402 or 424 or >= 500 or 0
                    ? StatusCodes.Status503ServiceUnavailable
                    : StatusCodes.Status400BadRequest;
                return StatusCode(status, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = status });
            }
        }
    }
}


