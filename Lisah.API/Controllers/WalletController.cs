using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Entities;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace Lisah.API.Controllers
{
    [Route("api/wallets")]
    [ApiController]
    [Authorize(Policy = "RequireKycComplete")]
    //[ApiExplorerSettings(IgnoreApi = true)]
    public class WalletController : ControllerBase
    {
        private readonly FlutterwaveService _flutterwaveService;
        private readonly LisahDbContext _dbContext;
        private readonly WalletLedgerService _ledger;
        private readonly FlutterwaveOptions _flwOptions;
        private readonly ILogger<WalletController> _logger;

        public WalletController(FlutterwaveService flutterwaveService, LisahDbContext dbContext, WalletLedgerService ledger, IOptions<FlutterwaveOptions> flwOptions, ILogger<WalletController> logger)
        {
            _flutterwaveService = flutterwaveService;
            this._dbContext = dbContext;
            this._ledger = ledger;
            this._flwOptions = flwOptions.Value;
            _logger = logger;
        }

        /// <summary>
        /// Create an NGN or USD wallet for the signed-in user.
        /// </summary>
        /// <remarks>
        /// For <c>NGN</c>, this provisions a Flutterwave payout subaccount (PSA) with a dedicated virtual
        /// account number the user can fund by bank transfer. <c>USD</c> is self-managed (no provider account).
        /// The wallet row is claimed in our database before the provider is called, so concurrent requests can
        /// never create a duplicate or an orphaned subaccount. Most users are provisioned automatically at KYC;
        /// this endpoint is the manual/fallback path.
        /// </remarks>
        /// <response code="200">Wallet created. Returns the account number and bank for NGN.</response>
        /// <response code="400">Unsupported currency, KYC incomplete, or the wallet already exists.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Flutterwave was unavailable; no wallet was created. Safe to retry.</response>
        [HttpPost]
        public async Task<ActionResult<ApiResponseDto>> CreateWallet([FromBody] CreateWalletDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out var userId))
            {
                return Unauthorized(Error("Invalid token", StatusCodes.Status401Unauthorized));
            }

            var currency = request.Currency?.Trim().ToUpperInvariant();
            if (currency is not ("NGN" or "USD"))
            {
                return BadRequest(Error("Unsupported currency", StatusCodes.Status400BadRequest));
            }

            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null) 
            { 
                return BadRequest(Error("User not found", StatusCodes.Status400BadRequest));
            }
            if (!user.IsKycVerified) 
            { 
                return BadRequest(Error("Complete KYC first", StatusCodes.Status400BadRequest));
            }

            // Claim the (UserId, Currency) slot in OUR database FIRST. The unique index is the real guard:
            // if a concurrent request already claimed it, SaveChanges throws here and we stop BEFORE calling
            // Flutterwave — so two racing requests can never create two subaccounts for the same wallet.

            var wallet = new WalletEntity
            {
                UserId = userId,
                Currency = currency,
                Provider = currency == "NGN" ? WalletProvider.FlutterwavePsa : WalletProvider.SelfManaged
            };
            _dbContext.Add(wallet);
            try
            {
                await _dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                _dbContext.Entry(wallet).State = EntityState.Detached;
                return BadRequest(Error($"{currency} wallet already exists", StatusCodes.Status400BadRequest));
            }

            // USD is self-managed — nothing to provision at Flutterwave.
            if (currency == "USD")
                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { wallet.Id, wallet.Currency, wallet.Nuban, wallet.BankName, wallet.AccountReference },
                    StatusCode = StatusCodes.Status200OK
                });

            // NGN: provision the PSA now that the slot is safely ours.
            try
            {
                var psa = await _flutterwaveService.CreateWalletAsync(new CreatePsaRequest($"{user.LastName} {user.FirstName}", user.Email), ct);

                StaticAccountData? account = null;
                try 
                { 
                    account = await _flutterwaveService.GetStaticAccountAsync(psa.AccountReference, ct); 
                }
                catch (FlutterwaveException ex) 
                {
                    _logger.LogWarning(ex, "Static account not ready for {Ref}", psa.AccountReference); 
                }

                wallet.AccountReference = psa.AccountReference;
                wallet.BarterId = psa.BarterId;
                wallet.Nuban = account?.StaticAccount ?? psa.Nuban;
                wallet.BankName = account?.BankName ?? psa.BankName;
                wallet.BankCode = account?.BankCode ?? psa.BankCode;
                wallet.UpdatedAt = DateTime.UtcNow;
                await _dbContext.SaveChangesAsync(ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { wallet.Id, wallet.Currency, wallet.Nuban, wallet.BankName, wallet.AccountReference },
                    StatusCode = StatusCodes.Status200OK
                });
            }
            catch (FlutterwaveException ex)
            {
                // The subaccount wasn't created. Release our claim so the user isn't permanently blocked by an
                // empty, half-created wallet row — a clean retry can claim the slot again.
                _dbContext.Remove(wallet);
                await _dbContext.SaveChangesAsync(ct);
                return MapFlutterwaveError(ex);
            }
        }

        /// <summary>
        /// Get the user's wallet balance for a currency.
        /// </summary>
        /// <remarks>
        /// Returns our own ledger balance, which is the authoritative figure — no provider round-trip is made.
        /// The currency is case-insensitive.
        /// </remarks>
        /// <param name="currency">Wallet currency, e.g. <c>NGN</c> or <c>USD</c>.</param>
        /// <response code="200">Balance returned.</response>
        /// <response code="400">The user has no wallet in that currency.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("{currency}/balance")]
        public async Task<ActionResult<ApiResponseDto>> GetBalance(string currency, CancellationToken ct)
        {
            if (!TryGetUserId(out var userId))
            {
                return Unauthorized(Error("Invalid token", StatusCodes.Status401Unauthorized));
            }

            var wallet = await _dbContext.Wallets
                         .FirstOrDefaultAsync(w => w.UserId == userId && w.Currency == currency.ToUpperInvariant(), ct);
            if (wallet is null) 
            { 
                return BadRequest(Error($"No {currency} wallet", StatusCodes.Status400BadRequest)); 
            }

            // Our ledger balance is authoritative. Returned immediately; no provider round-trip needed.
            return Ok(new SuccessResponseDto<object>
            {
                Data = new { wallet.Currency, balance = wallet.Balance },
                StatusCode = StatusCodes.Status200OK
            });
        }

        /// <summary>
        /// Start a card deposit and get a hosted checkout link.
        /// </summary>
        /// <remarks>
        /// Creates a Flutterwave hosted (card-only) checkout and returns its <c>paymentLink</c> plus the
        /// transaction <c>reference</c>. The wallet is <b>not</b> credited here — the credit is posted only
        /// after the payment is confirmed and verified via webhook, so a user who abandons checkout is never
        /// charged in our ledger.
        /// </remarks>
        /// <response code="200">Checkout created. Returns paymentLink and reference.</response>
        /// <response code="400">Non-positive amount, unsupported currency, or no wallet in that currency.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Flutterwave was unavailable. Safe to retry.</response>
        [HttpPost("deposit/card")]
        public async Task<ActionResult<ApiResponseDto>> StartCardDeposit([FromBody] CardDepositDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", StatusCodes.Status401Unauthorized));
            }
            if (request.Amount <= 0)
            {
                return BadRequest(Error("Amount must be positive", StatusCodes.Status400BadRequest));
            }
            if (request.Currency is not ("NGN" or "USD")) 
            { 
                return BadRequest(Error("Unsupported currency", StatusCodes.Status400BadRequest)); 
            }

            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null) 
            { 
                return BadRequest(Error("User not found", StatusCodes.Status400BadRequest));
            }

            var wallet = await _dbContext.Wallets
                            .FirstOrDefaultAsync(w => w.UserId == userId && w.Currency == request.Currency, ct);
            if (wallet is null) 
            { 
                return BadRequest(Error($"No {request.Currency} wallet", StatusCodes.Status400BadRequest));
            }

            // Wallet id is embedded in the reference so the webhook knows which wallet to credit.
            // We do NOT post a pending credit here — credits are posted only once the charge is verified.
            var txRef = $"DEP-{wallet.Id}-{Guid.NewGuid():N}";

            try
            {
                var payment = await _flutterwaveService.CreateCardCheckoutAsync(
                    new StandardPaymentRequest(
                        TxRef: txRef, 
                        Amount: request.Amount, 
                        Currency: request.Currency,
                        RedirectUrl: _flwOptions.CardRedirectUrl,
                        Customer: new StandardCustomer(user.Email, $"{user.FirstName} {user.LastName}"),
                        PaymentOptions: "card")
                    , ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { paymentLink = payment.Link, reference = txRef },
                    StatusCode = StatusCodes.Status200OK
                });
            }
            catch (FlutterwaveException ex) { return MapFlutterwaveError(ex); }
        }

        /// <summary>
        /// Withdraw funds from a wallet to a bank account.
        /// </summary>
        /// <remarks>
        /// The amount is reserved in our ledger first (an atomic, balance-guarded hold) before the transfer is
        /// requested at Flutterwave — this is the gate that prevents double-spend. The final outcome arrives by
        /// webhook: a confirmed transfer settles the hold, a failed one reverses it. NGN debits the user's PSA;
        /// USD is sent as an international transfer and requires beneficiary details in <c>Meta</c>.
        /// </remarks>
        /// <response code="200">Withdrawal accepted and processing. Returns the reference and status.</response>
        /// <response code="400">Non-positive amount, no wallet in that currency, or insufficient balance.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Flutterwave rejected the transfer upstream; the reservation was released.</response>
        [HttpPost("withdraw")]
        public async Task<ActionResult<ApiResponseDto>> Withdraw([FromBody] WithdrawDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out var userId))
            {
                return Unauthorized(Error("Invalid token", StatusCodes.Status401Unauthorized));
            }

            if (request.Amount <= 0)
            {
                return BadRequest(Error("Amount must be positive", StatusCodes.Status400BadRequest));
            }

            var wallet = await _dbContext.Wallets
                            .FirstOrDefaultAsync(w => w.UserId == userId && w.Currency == request.Currency, ct);
            if (wallet is null)
            {
                return BadRequest(Error($"No {request.Currency} wallet", StatusCodes.Status400BadRequest));
            }

            var reference = $"WD-{wallet.Id}-{Guid.NewGuid():N}";

            // 1) Reserve the funds in OUR ledger first. This is the gate that prevents double-spend:
            //    a concurrent withdrawal can't pass because the atomic balance check is in the DB.
            var hold = await _ledger.TryDebitAsync(
                wallet.Id, request.Amount, request.Currency, LedgerType.WithdrawalHold,
                providerReference: reference, reference: reference, narration: "Withdrawal", ct: ct);

            if (hold.InsufficientFunds)
            { 
                return BadRequest(Error("Insufficient balance", StatusCodes.Status400BadRequest)); 
            
            }
            if (hold.DuplicateIgnored) // extremely unlikely (fresh GUID); treat as already in flight
            {
                return Ok(new SuccessResponseDto<object> { Data = new { reference, status = "PENDING" }, StatusCode = StatusCodes.Status200OK });
            }

            // 2) Now ask Flutterwave to move the money. The final result arrives via the webhook.
            try
            {
                CreateTransferRequest transfer = wallet.Provider == WalletProvider.FlutterwavePsa
                    ? new CreateTransferRequest(                    // NGN: debit the customer's PSA directly
                        AccountBank: request.BankCode!, AccountNumber: request.AccountNumber,
                        Amount: request.Amount, Currency: "NGN", Reference: reference,
                        Narration: "Wallet withdrawal",
                        DebitSubaccount: wallet.AccountReference, DebitCurrency: "NGN")
                    : new CreateTransferRequest(                    // USD: international transfer from your main USD balance
                        AccountBank: request.BankCode!, AccountNumber: request.AccountNumber,
                        Amount: request.Amount, Currency: "USD", Reference: reference,
                        Narration: "Wallet withdrawal",
                        DebitSubaccount: null, DebitCurrency: "USD",
                        Meta: request.Meta); // beneficiary details required by the USD corridor (see docs)

                var result = await _flutterwaveService.CreateTransferAsync(transfer, ct);
                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { reference, status = result.Status },
                    StatusCode = StatusCodes.Status200OK
                });
            }
            catch (FlutterwaveException ex)
            {
                // Flutterwave rejected it synchronously → the money never left. Release the reservation.
                await _ledger.ReverseWithdrawalAsync(reference, ct);
                return MapFlutterwaveError(ex);
            }
        }


        /// <summary>
        /// List all payout subaccounts on the Flutterwave account. Admin/diagnostic use.
        /// </summary>
        /// <remarks>
        /// <b>Warning:</b> this returns every customer's subaccount on the platform, not just the caller's, and
        /// currently passes the raw provider response through. Restrict it to an admin role before exposing it,
        /// or replace it with a query of the caller's own wallets.
        /// </remarks>
        /// <response code="200">Subaccounts returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="500">Unexpected error fetching subaccounts.</response>
        [HttpGet]
        public async Task<IActionResult> GetAllWallets()
        {
            // Check if authorized (disallow if not)
            var subClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (subClaim is null || !int.TryParse(subClaim.Value, out int userId))
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Missing or invalid token claim", StatusCode = StatusCodes.Status401Unauthorized });
            }

            //var user = await _dbContext.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);

            try
            {
                var result = await _flutterwaveService.GetAllWalletsAsync();

                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = ex.Message,
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error fetching all customers wallet");
                return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponseDto<string>
                {
                    Errors = "An unexpected error occurred. Please try again.",
                    StatusCode = StatusCodes.Status500InternalServerError
                });
            }
        }

        /// <summary>
        /// Simulate funding a wallet (Flutterwave test mode only).
        /// </summary>
        /// <remarks>
        /// Calls Flutterwave's mock funding endpoint to credit a PSA in <b>test mode</b>. It does not move real
        /// money and is not guaranteed to fire the funding webhook, so it will not update the user's ledger
        /// balance. Use the simulated <c>transfer.completed</c> webhook to exercise the real crediting path.
        /// </remarks>
        /// <response code="200">Mock funding submitted.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="500">Unexpected error during mock funding.</response>
        [HttpPost("fund")]
        public async Task<IActionResult> FundCustomerWallet([FromBody] FundCustomerWalletDto request)
        {
            // Check if authorized (disallow if not)
            var subClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (subClaim is null || !int.TryParse(subClaim.Value, out int userId))
            {
                return Unauthorized(new ErrorResponseDto<string> { Errors = "Missing or invalid token claim", StatusCode = StatusCodes.Status401Unauthorized });
            }

            try
            {
                var result = await _flutterwaveService.FundCustomerWalletAsync(request);

                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new ErrorResponseDto<string>
                {
                    Errors = ex.Message,
                    StatusCode = StatusCodes.Status400BadRequest
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error test funding");
                return StatusCode(StatusCodes.Status500InternalServerError, new ErrorResponseDto<string>
                {
                    Errors = "An unexpected error occurred. Please try again.",
                    StatusCode = StatusCodes.Status500InternalServerError
                });
            }
        }

        private bool TryGetUserId(out int userId)
        {
            return int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
        }

        private static ErrorResponseDto<string> Error(string msg, int code)
        {
            return new() { Errors = msg, StatusCode = code };
        }

        private ActionResult MapFlutterwaveError(FlutterwaveException ex)
        {
            var status = (int)ex.StatusCode is 0 or 402 or 424 or >= 500
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status400BadRequest;
            return StatusCode(status, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = status });
        }
    }
}
