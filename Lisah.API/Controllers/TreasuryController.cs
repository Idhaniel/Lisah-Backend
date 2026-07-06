using Lisah.API.Dtos;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;
using System.Text;

namespace Lisah.API.Controllers
{
    /// <summary>
    /// Operator-only float management: see both sides of the NGN float and move money FLW → Quidax
    /// when the trading balance runs low ("Flutterwave has the money but Quidax doesn't").
    ///
    /// You have no admin-role system yet, so these are gated by a shared secret: set
    /// <c>Admin:ApiKey</c> in config and send it as the <c>X-Admin-Key</c> header (on top of a
    /// normal JWT). If the key isn't configured, the endpoints 404 — they simply don't exist.
    /// Replace with a proper admin role when you grow one.
    /// </summary>
    [Route("api/treasury")]
    [ApiController]
    [Authorize]
    public class TreasuryController : ControllerBase
    {
        private readonly TreasuryService _treasury;
        private readonly IConfiguration _config;
        private readonly ILogger<TreasuryController> _logger;

        public TreasuryController(TreasuryService treasury, IConfiguration config, ILogger<TreasuryController> logger)
        {
            _treasury = treasury;
            _config = config;
            _logger = logger;
        }

        public sealed record RebalanceDto(decimal Amount);

        /// <summary>
        /// Both sides of the NGN float: the Quidax master trading balance and the FLW merchant wallet.
        /// </summary>
        /// <response code="200">Float status returned.</response>
        /// <response code="404">Admin key not configured or wrong — the endpoint "doesn't exist".</response>
        [HttpGet("float")]
        public async Task<ActionResult<ApiResponseDto>> GetFloat(CancellationToken ct)
        {
            if (!IsAdmin())
            {
                return NotFound();
            }

            var status = await _treasury.GetFloatStatusAsync(ct);
            return Ok(new SuccessResponseDto<object>
            {
                Data = new
                {
                    quidaxMasterNgn = status.QuidaxMasterNgn,
                    flutterwaveMerchantNgn = status.FlutterwaveMerchantNgn,
                    rebalanceConfigured = status.RebalanceConfigured,
                    autoRebalanceEnabled = status.AutoRebalanceEnabled
                },
                StatusCode = 200
            });
        }

        /// <summary>
        /// Manually move NGN from the FLW merchant wallet to the Quidax master's funding account.
        /// </summary>
        /// <remarks>
        /// This is a real bank transfer — it lands in minutes. Use it when the float log/endpoint
        /// shows the Quidax side is low. Requires <c>Treasury:QuidaxFundingBankCode</c> and
        /// <c>Treasury:QuidaxFundingAccountNumber</c> (your Quidax NGN deposit account details).
        /// </remarks>
        /// <response code="200">Rebalance initiated.</response>
        /// <response code="400">Bad amount or treasury funding account not configured.</response>
        /// <response code="404">Admin key not configured or wrong.</response>
        /// <response code="503">Flutterwave rejected the transfer.</response>
        [HttpPost("rebalance")]
        public async Task<ActionResult<ApiResponseDto>> Rebalance([FromBody] RebalanceDto request, CancellationToken ct)
        {
            if (!IsAdmin())
            {
                return NotFound();
            }
            if (request.Amount <= 0)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = "Amount must be positive", StatusCode = 400 });
            }

            try
            {
                var reference = $"REB-{Guid.NewGuid():N}";
                await _treasury.RebalanceToQuidaxAsync(request.Amount, reference, ct);
                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { reference, amount = request.Amount, note = "Bank transfer initiated — the Quidax float updates when it lands (minutes)." },
                    StatusCode = 200
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = 400 });
            }
            catch (FlutterwaveException ex)
            {
                _logger.LogError(ex, "Manual rebalance failed.");
                return StatusCode(503, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = 503 });
            }
        }

        private bool IsAdmin()
        {
            var configured = _config["Admin:ApiKey"];
            if (string.IsNullOrEmpty(configured))
            {
                return false; // no key configured → endpoints are invisible
            }
            if (!Request.Headers.TryGetValue("X-Admin-Key", out var provided) || provided.Count == 0)
            {
                return false;
            }
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(provided.ToString()),
                Encoding.UTF8.GetBytes(configured));
        }
    }
}
