using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Entities;
using Lisah.API.Integrations.Flutterwave;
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
        private readonly AssetLockService _locks;
        private readonly TreasuryService _treasury;
        private readonly QuidaxOptions _options;
        private readonly FeeOptions _fees;
        private readonly string _fiat;
        private readonly ILogger<CryptoController> _logger;

        public CryptoController(LisahDbContext dbContext, QuidaxService quidaxService, WalletLedgerService ledger, AssetLockService locks, TreasuryService treasury, IOptions<QuidaxOptions> options, IOptions<FeeOptions> fees, ILogger<CryptoController> logger)
        {
            _fees = fees.Value;
            _dbContext = dbContext;
            _quidaxService = quidaxService;
            _ledger = ledger;
            _locks = locks;
            _treasury = treasury;
            _options = options.Value;
            _fiat = _options.FiatCurrency.ToLowerInvariant();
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

            // Fiat is the expensive leg (PSA moves, float, treasury), so it's funneled through the
            // gateway coin(s) — NGN ⇄ USDT by default. Everything else is a crypto→crypto convert.
            if (!_options.FiatGatewayCoins.Contains(coin, StringComparer.OrdinalIgnoreCase))
            {
                var gateways = string.Join(", ", _options.FiatGatewayCoins).ToUpperInvariant();
                return BadRequest(Error(side == CryptoTradeSide.Buy
                    ? $"Direct naira purchases are limited to {gateways}. Buy {gateways} first, then use /api/crypto/convert to swap into {coin.ToUpperInvariant()}."
                    : $"Direct naira sales are limited to {gateways}. Convert {coin.ToUpperInvariant()} to {gateways} first, then sell.", 400));
            }

            // lockDays only makes sense on buys; validate bounds up front so the user isn't
            // surprised after the money moved.
            if (request.LockDays is int days)
            {
                if (side != CryptoTradeSide.Buy)
                {
                    return BadRequest(Error("lockDays only applies to buys", 400));
                }
                if (days < _options.MinLockDays || days > _options.MaxLockDays)
                {
                    return BadRequest(Error($"lockDays must be between {_options.MinLockDays} and {_options.MaxLockDays}", 400));
                }
            }

            var (quidaxUserId, err) = await EnsureSubAccountAsync(userId, ct);
            if (err is not null)
            {
                return err;
            }

            // SELLS must respect locks: the user can only sell what isn't time-locked.
            if (side == CryptoTradeSide.Sell)
            {
                var (available, availErr) = await GetAvailableToSellAsync(userId, quidaxUserId!, coin, ct);
                if (availErr is not null)
                {
                    return availErr;
                }
                if (request.Amount > available)
                {
                    return BadRequest(Error($"Amount exceeds available (unlocked) balance of {available} {coin.ToUpperInvariant()}", 400));
                }
            }

            // Buy: spend NGN (from_amount in NGN). Sell: spend COIN (from_amount in coin).
            var (from, to) = side == CryptoTradeSide.Buy ? (_fiat, coin) : (coin, _fiat);

            // BUY fee is carved out of what the user pays, fixed at quote time: user pays GROSS,
            // Quidax swaps the NET, the fee stays in the FLW merchant wallet as revenue.
            // SELL fee is on the ACTUAL proceeds and is applied at settlement (see TradeSettlementService);
            // here we only estimate it for display.
            decimal grossPay = request.Amount;
            decimal buyFee = 0m;
            if (side == CryptoTradeSide.Buy && _fees.BuyPercent > 0m)
            {
                grossPay = decimal.Round(grossPay, 2, MidpointRounding.ToEven);
                buyFee = decimal.Round(grossPay * _fees.BuyPercent / 100m, 2, MidpointRounding.AwayFromZero);
            }
            var netSwapAmount = side == CryptoTradeSide.Buy ? grossPay - buyFee : request.Amount;
            if (netSwapAmount <= 0)
            {
                return BadRequest(Error("Amount too small after fees", 400));
            }
            var amount = netSwapAmount.ToString(CultureInfo.InvariantCulture);

            // Execution account: users never hold NGN at Quidax, so BUYS run on the MASTER ("me",
            // whose NGN float pays) and the coins are delivered to the sub on completion. SELLS run
            // on the SUB, where the crypto already sits; proceeds are swept to master immediately.
            var executionAccount = TradeSettlementService.ExecutionAccount(side, quidaxUserId!);

            try
            {
                var quote = await _quidaxService.CreateSwapQuotationAsync(executionAccount, new CreateSwapRequest(from, to, FromAmount: amount), ct);

                // Persist the trade in QuoteCreated state so confirm/webhooks can find it.
                // For buys FiatAmount is the GROSS the user pays (net swapped + fee) — the ledger
                // hold and the PSA→merchant move must both cover the full spend.
                var fiatAmount = side == CryptoTradeSide.Buy ? grossPay : ParseDecimal(quote.ToAmount);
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
                    LockDays = side == CryptoTradeSide.Buy ? request.LockDays : null,
                    FeeAmount = buyFee,
                    FeeCurrency = buyFee > 0 ? "NGN" : null,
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
                        youPay = new { amount = side == CryptoTradeSide.Buy ? grossPay : ParseDecimal(quote.FromAmount), currency = from.ToUpperInvariant() },
                        fee = side == CryptoTradeSide.Buy
                            ? new { amount = buyFee, currency = "NGN" }
                            : new { amount = decimal.Round(ParseDecimal(quote.ToAmount) * _fees.SellPercent / 100m, 2, MidpointRounding.AwayFromZero), currency = "NGN" },
                        youReceive = side == CryptoTradeSide.Buy
                            ? new { amount = ParseDecimal(quote.ToAmount), currency = to.ToUpperInvariant() }
                            : new { amount = ParseDecimal(quote.ToAmount) - decimal.Round(ParseDecimal(quote.ToAmount) * _fees.SellPercent / 100m, 2, MidpointRounding.AwayFromZero), currency = to.ToUpperInvariant() },
                        rate = quote.QuotedPrice,
                        expiresAt = quote.ExpiresAt,
                        lockDays = trade.LockDays,
                        note = "Quote is valid for ~15 seconds. Confirm before it expires, or refresh it."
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

            // SELLS re-check locks at confirm time — the quote check could be seconds stale, and this
            // is the last gate before crypto actually leaves the wallet.
            if (side == CryptoTradeSide.Sell)
            {
                var (available, availErr) = await GetAvailableToSellAsync(userId, trade.QuidaxUserId, trade.FromCurrency, ct);
                if (availErr is not null)
                {
                    return availErr;
                }
                if (trade.CryptoAmount > available)
                {
                    return BadRequest(Error($"Amount exceeds available (unlocked) balance of {available} {trade.FromCurrency.ToUpperInvariant()}", 400));
                }
            }

            // For a BUY we reserve the user's NGN in YOUR ledger BEFORE confirming, then physically
            // move it PSA → merchant wallet (internal FLW transfer) so the spend is real, not just
            // bookkeeping. Both are reversed if anything downstream fails.
            WalletEntity? ngnWallet = null;
            if (side == CryptoTradeSide.Buy)
            {
                // Float guard FIRST: if the Quidax master can't cover the swap, stop before any
                // money moves. Costs the user nothing but a friendly retry (and may auto-top-up).
                var netSwap = trade.FiatAmount - trade.FeeAmount;
                var (floatOk, floatMsg) = await _treasury.EnsureFloatForBuyAsync(netSwap, ct);
                if (!floatOk)
                {
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, Error(floatMsg!, 503));
                }

                ngnWallet = await _dbContext.Wallets.FirstOrDefaultAsync(w => w.UserId == userId && w.Currency == "NGN", ct);
                if (ngnWallet is null)
                {
                    return BadRequest(Error("No NGN wallet found", 400));
                }

                var debit = await _ledger.TryDebitAsync(
                    ngnWallet.Id, 
                    trade.FiatAmount, 
                    "NGN", 
                    LedgerType.CryptoBuyHold,
                    providerReference: trade.Reference, 
                    reference: trade.Reference,
                    narration: $"Buy {trade.ToCurrency.ToUpperInvariant()}",
                    ct: ct);

                if (debit.InsufficientFunds)
                {
                    return BadRequest(Error("Insufficient NGN balance", 400));
                }

                try
                {
                    await _treasury.MoveUserNgnToMerchantAsync(ngnWallet, trade.FiatAmount, $"PSA-{trade.Reference}", ct);
                }
                catch (FlutterwaveException ex)
                {
                    // The physical move failed — release the ledger hold and stop before Quidax.
                    await _ledger.ReverseWithdrawalAsync(trade.Reference, ct);
                    _logger.LogError(ex, "PSA→merchant move failed for trade {Ref}; hold reversed.", trade.Reference);
                    return StatusCode(StatusCodes.Status503ServiceUnavailable,
                        Error("Could not move funds from your wallet. Nothing was charged — please try again.", 503));
                }
            }

            try
            {
                var swap = await _quidaxService.ConfirmSwapAsync(
                    TradeSettlementService.ExecutionAccount(side, trade.QuidaxUserId), trade.QuotationId, ct);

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
                // Confirm failed (e.g. quote expired). Release the NGN reservation for buys so the
                // user isn't charged — and physically return the NGN to their PSA.
                if (side == CryptoTradeSide.Buy)
                {
                    await _ledger.ReverseWithdrawalAsync(trade.Reference, ct);
                    if (ngnWallet is not null)
                    {
                        await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, trade.FiatAmount, $"RTN-{trade.Reference}", "Purchase reversal", ct);
                    }
                }

                trade.Status = CryptoTradeStatus.Failed;
                await _dbContext.SaveChangesAsync(ct);
                return MapError(ex);
            }
        }

        // ---------------- crypto → crypto converts ----------------

        /// <summary>
        /// Quote a crypto→crypto swap (e.g. USDT → BTC) inside the user's own holdings.
        /// </summary>
        /// <remarks>
        /// This is how users reach every non-gateway coin: buy USDT with naira once, then convert
        /// freely between supported tokens. Converts run entirely inside the sub-account — no fiat,
        /// no treasury, near-instant. Pass <c>lockDays</c> to auto-lock the RECEIVED coin the moment
        /// the convert completes (the "buy and lock" button for tokens). Locked holdings can't be
        /// converted — the amount is checked against the unlocked balance.
        /// </remarks>
        /// <response code="200">Quote returned (valid ~15 seconds; confirm or refresh).</response>
        /// <response code="400">Invalid pair/amount, or amount exceeds unlocked holdings.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpPost("convert/quote")]
        public async Task<ActionResult<ApiResponseDto>> ConvertQuote([FromBody] ConvertQuoteDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var fromCoin = request.FromCoin?.Trim().ToLowerInvariant();
            var toCoin = request.ToCoin?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(fromCoin) || string.IsNullOrWhiteSpace(toCoin)
                || fromCoin == toCoin || fromCoin == _fiat || toCoin == _fiat)
            {
                return BadRequest(Error("Invalid coin pair (fiat pairs go through buy/sell, not convert)", 400));
            }
            if (request.Amount <= 0)
            {
                return BadRequest(Error("Amount must be positive", 400));
            }
            if (request.LockDays is int days && (days < _options.MinLockDays || days > _options.MaxLockDays))
            {
                return BadRequest(Error($"lockDays must be between {_options.MinLockDays} and {_options.MaxLockDays}", 400));
            }

            var (quidaxUserId, err) = await EnsureSubAccountAsync(userId, ct);
            if (err is not null)
            {
                return err;
            }

            // Fee in the FROM coin, rounded DOWN so it can never overdraw. Quidax swaps the net.
            var convertFee = _fees.ConvertPercent > 0m
                ? RoundDown(request.Amount * _fees.ConvertPercent / 100m, 8)
                : 0m;
            var netAmount = request.Amount - convertFee;
            if (netAmount <= 0)
            {
                return BadRequest(Error("Amount too small after fees", 400));
            }

            // The user gives up GROSS (net swapped + fee collected) — check it against UNLOCKED holdings.
            var (available, availErr) = await GetAvailableToSellAsync(userId, quidaxUserId!, fromCoin, ct);
            if (availErr is not null)
            {
                return availErr;
            }
            if (request.Amount > available)
            {
                return BadRequest(Error($"Amount exceeds available (unlocked) balance of {available} {fromCoin.ToUpperInvariant()}", 400));
            }

            try
            {
                var quote = await _quidaxService.CreateSwapQuotationAsync(quidaxUserId!,
                    new CreateSwapRequest(fromCoin, toCoin, FromAmount: netAmount.ToString(CultureInfo.InvariantCulture)), ct);

                var trade = new CryptoTradeEntity
                {
                    UserId = userId,
                    QuidaxUserId = quidaxUserId!,
                    Side = CryptoTradeSide.Convert,
                    Status = CryptoTradeStatus.QuoteCreated,
                    FromCurrency = fromCoin,
                    ToCurrency = toCoin,
                    FiatAmount = 0m,
                    CryptoAmount = ParseDecimal(quote.ToAmount),
                    QuotedPrice = quote.QuotedPrice,
                    QuotationId = quote.Id,
                    LockDays = request.LockDays,
                    FeeAmount = convertFee,
                    FeeCurrency = convertFee > 0 ? fromCoin : null,
                    ConvertFromAmount = request.Amount,
                    Reference = $"CVT-{userId}-{Guid.NewGuid():N}"
                };
                _dbContext.Add(trade);
                await _dbContext.SaveChangesAsync(ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new
                    {
                        quotationId = quote.Id,
                        youPay = new { amount = request.Amount, currency = fromCoin.ToUpperInvariant() },
                        fee = new { amount = convertFee, currency = fromCoin.ToUpperInvariant() },
                        youReceive = new { amount = ParseDecimal(quote.ToAmount), currency = toCoin.ToUpperInvariant() },
                        rate = quote.QuotedPrice,
                        expiresAt = quote.ExpiresAt,
                        lockDays = trade.LockDays,
                        note = "Quote is valid for ~15 seconds. Confirm before it expires, or refresh it."
                    },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        /// <summary>
        /// Confirm a crypto→crypto convert quote.
        /// </summary>
        /// <remarks>
        /// Executes on the user's sub-account. Completion (and the auto-lock, if requested) lands via
        /// webhook/sweeper — poll <c>GET /api/crypto/trades/{reference}</c> for the final state.
        /// </remarks>
        /// <response code="200">Convert submitted; completion arrives asynchronously.</response>
        /// <response code="400">Quote not found, already actioned, or amount now exceeds unlocked holdings.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable (e.g. quote expired — refresh it).</response>
        [HttpPost("convert/confirm")]
        public async Task<ActionResult<ApiResponseDto>> ConvertConfirm([FromBody] TradeConfirmDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }
            if (string.IsNullOrWhiteSpace(request.QuotationId))
            {
                return BadRequest(Error("quotationId is required", 400));
            }

            var trade = await _dbContext.CryptoTrades.FirstOrDefaultAsync(
                t => t.QuotationId == request.QuotationId && t.UserId == userId && t.Side == CryptoTradeSide.Convert, ct);
            if (trade is null)
            {
                return BadRequest(Error("Quote not found", 400));
            }
            if (trade.Status != CryptoTradeStatus.QuoteCreated)
            {
                return BadRequest(Error("Quote already actioned", 400));
            }

            // Last-gate availability re-check: gross = net + fee still must fit in unlocked holdings.
            var gross = trade.ConvertFromAmount ?? 0m;
            var (available, availErr) = await GetAvailableToSellAsync(userId, trade.QuidaxUserId, trade.FromCurrency, ct);
            if (availErr is not null)
            {
                return availErr;
            }
            if (gross > available)
            {
                return BadRequest(Error($"Amount exceeds available (unlocked) balance of {available} {trade.FromCurrency.ToUpperInvariant()}", 400));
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
                        reference = trade.Reference,
                        status = "Processing",
                        youReceive = new { amount = trade.CryptoAmount, currency = trade.ToCurrency.ToUpperInvariant() },
                        lockDays = trade.LockDays,
                        note = trade.LockDays is null
                            ? "Completion lands via webhook — poll GET /api/crypto/trades/{reference}."
                            : "On completion the received coins are auto-locked. Poll GET /api/crypto/trades/{reference}."
                    },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex)
            {
                trade.Status = CryptoTradeStatus.Failed;
                await _dbContext.SaveChangesAsync(ct);
                return MapError(ex);
            }
        }

        // ---------------- refresh / status / history ----------------

        /// <summary>
        /// Refresh an expired (or expiring) swap quote and get updated amounts.
        /// </summary>
        /// <remarks>
        /// Quidax swap quotes are only valid ~15 seconds. Instead of restarting the flow, this calls the
        /// provider's refresh endpoint for the same quotation and updates our stored trade with the new
        /// amounts. Only quotes that haven't been confirmed yet can be refreshed.
        /// </remarks>
        /// <response code="200">Fresh quote returned with updated amounts and expiry.</response>
        /// <response code="400">Quote not found or already actioned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpPost("quote/{quotationId}/refresh")]
        public async Task<ActionResult<ApiResponseDto>> RefreshQuote(string quotationId, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var trade = await _dbContext.CryptoTrades.FirstOrDefaultAsync(t => t.QuotationId == quotationId && t.UserId == userId, ct);
            if (trade is null)
            {
                return BadRequest(Error("Quote not found", 400));
            }
            if (trade.Status != CryptoTradeStatus.QuoteCreated)
            {
                return BadRequest(Error("Quote already actioned", 400));
            }

            try
            {
                var quote = await _quidaxService.RefreshSwapQuotationAsync(
                    TradeSettlementService.ExecutionAccount(trade.Side, trade.QuidaxUserId), quotationId, ct);

                // Amounts can shift with the market — persist the refreshed RECEIVE leg and rate.
                // What the user pays doesn't change on refresh (buys: gross NGN incl. fee; sells:
                // coin amount), so FiatAmount on buys is deliberately left alone.
                if (trade.Side == CryptoTradeSide.Buy)
                {
                    trade.CryptoAmount = ParseDecimal(quote.ToAmount);
                }
                else if (trade.Side == CryptoTradeSide.Sell)
                {
                    trade.FiatAmount = ParseDecimal(quote.ToAmount);
                }
                else // Convert: receive leg is the to-coin
                {
                    trade.CryptoAmount = ParseDecimal(quote.ToAmount);
                }
                trade.QuotedPrice = quote.QuotedPrice;
                await _dbContext.SaveChangesAsync(ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new
                    {
                        quotationId = quote.Id,
                        youPay = new { amount = ParseDecimal(quote.FromAmount), currency = quote.FromCurrency.ToUpperInvariant() },
                        youReceive = new { amount = ParseDecimal(quote.ToAmount), currency = quote.ToCurrency.ToUpperInvariant() },
                        rate = quote.QuotedPrice,
                        expiresAt = quote.ExpiresAt,
                        lockDays = trade.LockDays
                    },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        /// <summary>
        /// List the signed-in user's swap trades (most recent first).
        /// </summary>
        /// <response code="200">Trades returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("trades")]
        public async Task<ActionResult<ApiResponseDto>> GetTrades([FromQuery] int limit, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var take = limit is > 0 and <= 100 ? limit : 50;
            var trades = await _dbContext.CryptoTrades
                .Where(t => t.UserId == userId)
                .OrderByDescending(t => t.CreatedAt)
                .Take(take)
                .Select(t => new
                {
                    t.Reference,
                    side = t.Side.ToString().ToLowerInvariant(),
                    status = t.Status.ToString(),
                    coin = (t.Side == CryptoTradeSide.Buy ? t.ToCurrency : t.FromCurrency).ToUpper(), // ToUpper (not Invariant): translatable to SQL
                    fiatAmount = t.FiatAmount,
                    cryptoAmount = t.CryptoAmount,
                    rate = t.QuotedPrice,
                    lockDays = t.LockDays,
                    createdAt = t.CreatedAt,
                    completedAt = t.CompletedAt
                })
                .ToListAsync(ct);

            return Ok(new SuccessResponseDto<object> { Data = trades, StatusCode = 200 });
        }

        /// <summary>
        /// Get one trade by our reference, re-querying Quidax for the live swap state when in flight.
        /// </summary>
        /// <remarks>
        /// If the trade is Confirmed but not yet finalized by webhook, this fetches the authoritative
        /// state from Quidax so the frontend can poll while the swap executes.
        /// </remarks>
        /// <response code="200">Trade returned.</response>
        /// <response code="400">No trade with that reference for this user.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("trades/{reference}")]
        public async Task<ActionResult<ApiResponseDto>> GetTrade(string reference, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var trade = await _dbContext.CryptoTrades.FirstOrDefaultAsync(t => t.Reference == reference && t.UserId == userId, ct);
            if (trade is null)
            {
                return BadRequest(Error("Trade not found", 400));
            }

            string? providerStatus = null;
            if (trade.Status == CryptoTradeStatus.Confirmed && trade.SwapId is not null)
            {
                try
                {
                    var swap = await _quidaxService.GetSwapTransactionAsync(
                        TradeSettlementService.ExecutionAccount(trade.Side, trade.QuidaxUserId), trade.SwapId, ct);
                    providerStatus = swap.Status;
                }
                catch (QuidaxException ex)
                {
                    _logger.LogWarning(ex, "Could not re-query swap {SwapId}", trade.SwapId);
                }
            }

            return Ok(new SuccessResponseDto<object>
            {
                Data = new
                {
                    trade.Reference,
                    side = trade.Side.ToString().ToLowerInvariant(),
                    status = trade.Status.ToString(),
                    providerStatus,
                    fiatAmount = trade.FiatAmount,
                    cryptoAmount = trade.CryptoAmount,
                    lockDays = trade.LockDays,
                    createdAt = trade.CreatedAt,
                    confirmedAt = trade.ConfirmedAt,
                    completedAt = trade.CompletedAt
                },
                StatusCode = 200
            });
        }

        /// <summary>
        /// How much of a coin the user can actually sell right now: Quidax balance minus active locks.
        /// </summary>
        /// <response code="200">Total, locked, and available quantities returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpGet("wallets/{coin}/available")]
        public async Task<ActionResult<ApiResponseDto>> GetAvailable(string coin, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            coin = coin.Trim().ToLowerInvariant();
            var (quidaxUserId, err) = await EnsureSubAccountAsync(userId, ct);
            if (err is not null)
            {
                return err;
            }

            try
            {
                var wallet = await _quidaxService.GetWalletAsync(quidaxUserId!, coin, ct);
                var total = ParseDecimal(wallet.Balance);
                var locked = await _locks.GetLockedQuantityAsync(userId, AssetType.Crypto, coin, ct);
                var available = total - locked;
                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { symbol = coin.ToUpperInvariant(), total, locked, available = available < 0m ? 0m : available },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        /// <summary>Total held at Quidax minus our active locks. Any sell path must go through this.</summary>
        private async Task<(decimal Available, ActionResult<ApiResponseDto>? Error)> GetAvailableToSellAsync(int userId, string quidaxUserId, string coin, CancellationToken ct)
        {
            try
            {
                var wallet = await _quidaxService.GetWalletAsync(quidaxUserId, coin, ct);
                var total = ParseDecimal(wallet.Balance);
                var available = await _locks.GetAvailableQuantityAsync(userId, AssetType.Crypto, coin, total, ct);
                return (available, null);
            }
            catch (QuidaxException ex)
            {
                return (0m, MapError(ex));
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

        private static decimal RoundDown(decimal value, int decimals)
        {
            var factor = (decimal)Math.Pow(10, decimals);
            return Math.Floor(value * factor) / factor;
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

