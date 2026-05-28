using Lisah.API.Dtos;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Policy = "RequireKycComplete")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class WalletController : ControllerBase
    {
        private readonly FlutterwaveService _flutterwaveService;
        private readonly ILogger<WalletController> _logger;

        public WalletController(FlutterwaveService flutterwaveService, ILogger<WalletController> logger)
        {
            _flutterwaveService = flutterwaveService;
            _logger = logger;
        }

        [HttpGet("test-token")]
        public async Task<IActionResult> TestToken()
        {
            var token = await _flutterwaveService.GetAccessTokenAsync();
            return Ok(token);
        }

        [HttpPost("virtual-account")]
        public async Task<IActionResult> CreateVirtualAccount()
        {
            // Check if authorized (disallow if not)
            var subClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (subClaim is null || !int.TryParse(subClaim.Value, out int userId))
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Missing or invalid token claim", StatusCode = StatusCodes.Status401Unauthorized });
            }

            try
            {
                var virtualAccount = await _flutterwaveService.CreateVirtualAccountForUser(userId);

                return Ok(new
                {
                    StatusCode = StatusCodes.Status200OK,
                    Data = new
                    {
                        virtualAccount.AccountNumber,
                        virtualAccount.AccountBankName,
                        virtualAccount.Status,
                        virtualAccount.Reference
                    }
                });
            }
            catch (InvalidOperationException ex)
            {
                // known business logic failures (not KYC'd, Flutterwave rejection, etc.)
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = ex.Message,
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error creating virtual account for userId {UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponseDto<string>
                {
                    Errors = "An unexpected error occurred. Please try again.",
                    StatusCode = StatusCodes.Status500InternalServerError
                });
            }
        }
    }
}
