using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Entities;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Integrations.Quidax.Dtos;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Security.Claims;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Policy = "RequireKycComplete")]
    public class CryptoController : ControllerBase
    {
        private readonly LisahDbContext _dbContext;
        private readonly QuidaxService _quidaxService;
        private readonly WalletLedgerService _ledger;
        private readonly string _fiat;
        private readonly ILogger<CryptoController> _logger;

        public CryptoController(LisahDbContext dbContext, QuidaxService quidaxService, WalletLedgerService ledger, IOptions<QuidaxOptions> options, ILogger<CryptoController> logger)
        {
            _dbContext = dbContext;
            _quidaxService = quidaxService;
            _ledger = ledger;
            _fiat = options.Value.FiatCurrency.ToLowerInvariant(); ;
            _logger = logger;
        }

        /// <summary>
        /// List the signed-in user's crypto holdings.
        /// </summary>
        /// <remarks>
        /// Returns the user's Quidax crypto wallets with a positive balance, including each asset's value in the
        /// account's reference currency. Zero-balance and fiat wallets are omitted. The user's Quidax sub-account
        /// is created on first call if it doesn't already exist.
        /// </remarks>
        /// <response code="200">Holdings returned (possibly an empty list).</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpGet("wallets")]
        public async Task<ActionResult<ApiResponseDto>> GetCryptoWallets(CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var (quidaxUserId, err) = await EnsureSubAccountAsync(userId, ct);
            if (err is not null)
            {
                return err;
            }

            try
            {
                var wallets = await _quidaxService.GetWalletsAsync(quidaxUserId!, ct);
                var shaped = wallets
                    .Where(w => w.IsCrypto && ParseDecimal(w.Balance) > 0)
                    .Select(w => new {
                        symbol = w.Currency.ToUpperInvariant(),
                        currency = w.Currency,
                        balance = ParseDecimal(w.Balance),
                        value = ParseDecimal(w.ConvertedBalance),
                        valueCurrency = w.ReferenceCurrency
                    })
                    .ToList();
                return Ok(new SuccessResponseDto<object> { Data = shaped, StatusCode = 200 });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        // POST /api/crypto/buy/quote   { "coin": "btc", "amount": 50000 }  (amount in NGN)
        /// <summary>
        /// Get a quote to buy crypto with naira.
        /// </summary>
        /// <remarks>
        /// Returns a locked exchange rate for spending <c>amount</c> NGN on the chosen coin, valid for ~15
        /// seconds. No money moves and nothing is reserved — the quote is recorded so it can be confirmed via
        /// <c>buy/confirm</c> before it expires.
        /// </remarks>
        /// <response code="200">Quote returned. Includes quotationId, you-pay/you-receive amounts, and expiry.</response>
        /// <response code="400">Invalid coin or non-positive amount.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpPost("buy/quote")]
        public Task<ActionResult<ApiResponseDto>> BuyQuote([FromBody] TradeQuoteDto request, CancellationToken ct)
        {
            return QuoteAsync(CryptoTradeSide.Buy, request, ct);
        }

        // POST /api/crypto/sell/quote  { "coin": "btc", "amount": 0.001 } (amount in COIN)
        /// <summary>
        /// Get a quote to sell crypto for naira.
        /// </summary>
        /// <remarks>
        /// Returns a locked exchange rate for selling <c>amount</c> of the chosen coin, valid for ~15 seconds.
        /// No money moves and nothing is reserved — confirm it via <c>sell/confirm</c> before it expires.
        /// </remarks>
        /// <response code="200">Quote returned. Includes quotationId, you-pay/you-receive amounts, and expiry.</response>
        /// <response code="400">Invalid coin or non-positive amount.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpPost("sell/quote")]
        public Task<ActionResult<ApiResponseDto>> SellQuote([FromBody] TradeQuoteDto request, CancellationToken ct)
        {
            return QuoteAsync(CryptoTradeSide.Sell, request, ct);
        }

        // POST /api/crypto/buy/confirm    { "quotationId": "sg23ypz5" }
        /// <summary>
        /// Confirm a buy quote and execute the purchase.
        /// </summary>
        /// <remarks>
        /// Reserves the user's naira in our ledger, then executes the swap. Returns immediately with a
        /// <c>processing</c> status — the purchase settles asynchronously and the user's crypto balance updates
        /// once the provider confirms by webhook. Confirming an expired or already-actioned quote is safe: it
        /// returns the quote's current state without charging twice.
        /// </remarks>
        /// <response code="200">Confirmation accepted and processing (or the quote's existing state if already actioned).</response>
        /// <response code="400">Quote not found, side mismatch, missing quotationId, no NGN wallet, or insufficient balance.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable; any reservation was released.</response>
        [HttpPost("buy/confirm")]
        public Task<ActionResult<ApiResponseDto>> BuyConfirm([FromBody] TradeConfirmDto request, CancellationToken ct)
        {
            return ConfirmAsync(CryptoTradeSide.Buy, request, ct);
        }

        // POST /api/crypto/sell/confirm   { "quotationId": "sg23ypz5" }
        /// <summary>
        /// Confirm a sell quote and execute the sale.
        /// </summary>
        /// <remarks>
        /// Executes the swap from crypto to naira. Returns immediately with a <c>processing</c> status — the sale
        /// settles asynchronously and the naira proceeds are credited to the user's wallet once the provider
        /// confirms by webhook. Confirming an expired or already-actioned quote is safe and won't double-process.
        /// </remarks>
        /// <response code="200">Confirmation accepted and processing (or the quote's existing state if already actioned).</response>
        /// <response code="400">Quote not found, side mismatch, or missing quotationId.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpPost("sell/confirm")]
        public Task<ActionResult<ApiResponseDto>> SellConfirm([FromBody] TradeConfirmDto request, CancellationToken ct)
        {
            return ConfirmAsync(CryptoTradeSide.Sell, request, ct);
        }

        // ---------------- quote ----------------

        private async Task<ActionResult<ApiResponseDto>> QuoteAsync(CryptoTradeSide side, TradeQuoteDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var coin = request.Coin?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(coin) || coin == _fiat)
            {
                return BadRequest(Error("Invalid coin", 400));
            }

            if (request.Amount <= 0)
            {
                return BadRequest(Error("Amount must be greater than zero", 400));
            }

            var (quidaxUserId, err) = await EnsureSubAccountAsync(userId, ct);
            if (err is not null)
            {
                return err;
            }

            // Buy: spend NGN (from_amount in NGN). Sell: spend COIN (from_amount in coin).
            var (from, to) = side == CryptoTradeSide.Buy ? (_fiat, coin) : (coin, _fiat);
            var amount = request.Amount.ToString(CultureInfo.InvariantCulture);

            try
            {
                var quote = await _quidaxService.CreateSwapQuotationAsync(quidaxUserId!, new CreateSwapRequest(from, to, FromAmount: amount), ct);

                // Persist the trade in QuoteCreated state so confirm/webhooks can find it.
                var fiatAmount = side == CryptoTradeSide.Buy ? ParseDecimal(quote.FromAmount) : ParseDecimal(quote.ToAmount);
                var cryptoAmount = side == CryptoTradeSide.Buy ? ParseDecimal(quote.ToAmount) : ParseDecimal(quote.FromAmount);

                var trade = new CryptoTradeEntity
                {
                    UserId = userId,
                    QuidaxUserId = quidaxUserId!,
                    Side = side,
                    Status = CryptoTradeStatus.QuoteCreated,
                    FromCurrency = from,
                    ToCurrency = to,
                    FiatAmount = fiatAmount,
                    CryptoAmount = cryptoAmount,
                    QuotedPrice = quote.QuotedPrice,
                    QuotationId = quote.Id,
                    Reference = $"{(side == CryptoTradeSide.Buy ? "BUY" : "SELL")}-{userId}-{Guid.NewGuid():N}"
                };
                _dbContext.Add(trade);
                await _dbContext.SaveChangesAsync(ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new
                    {
                        quotationId = quote.Id,
                        side = side.ToString().ToLowerInvariant(),
                        coin = coin.ToUpperInvariant(),
                        youPay = new { amount = ParseDecimal(quote.FromAmount), currency = from.ToUpperInvariant() },
                        youReceive = new { amount = ParseDecimal(quote.ToAmount), currency = to.ToUpperInvariant() },
                        rate = quote.QuotedPrice,
                        expiresAt = quote.ExpiresAt,
                        note = "Quote is valid for ~15 seconds. Confirm before it expires."
                    },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        // ---------------- confirm ----------------

        private async Task<ActionResult<ApiResponseDto>> ConfirmAsync(CryptoTradeSide side, TradeConfirmDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            if (string.IsNullOrWhiteSpace(request.QuotationId))
            {
                return BadRequest(Error("quotationId is required", 400));
            }

            var trade = await _dbContext.CryptoTrades.FirstOrDefaultAsync(t => t.QuotationId == request.QuotationId && t.UserId == userId, ct);
            if (trade is null)
            {
                return BadRequest(Error("Quote not found", 400));
            }

            if (trade.Side != side)
            {
                return BadRequest(Error("Quote side mismatch", 400));
            }

            if (trade.Status != CryptoTradeStatus.QuoteCreated)
            {
                return Ok(new SuccessResponseDto<object> { Data = new { trade.Status, trade.SwapId }, StatusCode = 200 }); // already acted on
            }

            // For a BUY we reserve the user's NGN in YOUR ledger BEFORE confirming, so the spend is
            // accounted for atomically and can be reversed if the swap fails.
            if (side == CryptoTradeSide.Buy)
            {
                var ngnWallet = await _dbContext.Wallets.FirstOrDefaultAsync(w => w.UserId == userId && w.Currency == "NGN", ct);
                if (ngnWallet is null)
                {
                    return BadRequest(Error("No NGN wallet found", 400));
                }

                var debit = await _ledger.TryDebitAsync(
                    ngnWallet.Id, trade.FiatAmount, "NGN", LedgerType.CryptoBuyHold,
                    providerReference: trade.Reference, reference: trade.Reference,
                    narration: $"Buy {trade.ToCurrency.ToUpperInvariant()}", ct);

                if (debit.InsufficientFunds)
                {
                    return BadRequest(Error("Insufficient NGN balance", 400));
                }
            }

            try
            {
                var swap = await _quidaxService.ConfirmSwapAsync(trade.QuidaxUserId, trade.QuotationId, ct);

                trade.SwapId = swap.Id;
                trade.Status = CryptoTradeStatus.Confirmed;
                trade.ConfirmedAt = DateTime.UtcNow;
                await _dbContext.SaveChangesAsync(ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new
                    {
                        swapId = swap.Id,
                        status = "processing",
                        note = "Trade is executing. Final balance updates arrive via webhook."
                    },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex)
            {
                // Confirm failed (e.g. quote expired). Release the NGN reservation for buys so the user isn't charged.
                if (side == CryptoTradeSide.Buy)
                    await _ledger.ReverseWithdrawalAsync(trade.Reference, ct);

                trade.Status = CryptoTradeStatus.Failed;
                await _dbContext.SaveChangesAsync(ct);
                return MapError(ex);
            }
        }

        // ---------------- sub-account provisioning ----------------

        /// <summary>Returns the user's Quidax sub-account id, creating it on first use. Claim-first to avoid orphans.</summary>
        private async Task<(string? quidaxUserId, ActionResult<ApiResponseDto>? error)> EnsureSubAccountAsync(int userId, CancellationToken ct)
        {
            var existing = await _dbContext.QuidaxAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
            if (existing is not null)
            {
                return (existing.QuidaxUserId, null);
            }

            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null)
            {
                return (null, BadRequest(Error("User not found", 400)));
            }

            if (!user.IsKycVerified)
            {
                return (null, BadRequest(Error("Complete KYC first", 400)));
            }

            try
            {
                var sub = await _quidaxService.CreateSubAccountAsync(new CreateSubAccountRequest(user.Email, user.FirstName ?? "Lisah", user.LastName ?? "User"), ct);

                var account = new QuidaxAccountEntity { UserId = userId, QuidaxUserId = sub.Id, Sn = sub.Sn };
                _dbContext.Add(account);
                try
                {
                    await _dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // A concurrent request already created it — load and use that one.
                    _dbContext.Entry(account).State = EntityState.Detached;
                    var raced = await _dbContext.QuidaxAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
                    if (raced is not null)
                    {
                        return (raced.QuidaxUserId, null);
                    }

                    throw;
                }
                return (sub.Id, null);
            }
            catch (QuidaxException ex)
            {
                return (null, MapError(ex));
            }
        }

        // ---------------- helpers ----------------

        private bool TryGetUserId(out int userId)
        {
            userId = 0;
            var sub = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(sub, out userId);
        }

        private static decimal ParseDecimal(string? s) =>
            decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

        private ActionResult<ApiResponseDto> MapError(QuidaxException ex)
        {
            _logger.LogWarning(ex, "Quidax call failed: {Status}", ex.StatusCode);
            var code = ex.IsTransient ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest;
            return StatusCode(code, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = code });
        }

        private static ErrorResponseDto<string> Error(string message, int status)
        {
            return new() { Errors = message, StatusCode = status };
        }
    }
}

