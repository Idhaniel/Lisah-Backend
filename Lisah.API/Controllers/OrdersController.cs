using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Entities;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Integrations.Quidax.Dtos;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Security.Claims;

namespace Lisah.API.Controllers
{
    /// <summary>
    /// Order-book trading (limit + market orders) against Quidax, complementing the instant-swap
    /// flow in <see cref="CryptoController"/>. Money model mirrors swaps: a BUY reserves the NGN
    /// in OUR ledger before the order is placed; the final settlement (settle + refund of any
    /// unspent difference) happens on the order.done / order.cancelled webhook, where we re-query
    /// Quidax for the authoritative fill before moving money.
    /// </summary>
    [Route("api/crypto/orders")]
    [ApiController]
    [Authorize(Policy = "RequireKycComplete")]
    public class OrdersController : ControllerBase
    {
        private readonly LisahDbContext _dbContext;
        private readonly QuidaxService _quidaxService;
        private readonly WalletLedgerService _ledger;
        private readonly AssetLockService _locks;
        private readonly TreasuryService _treasury;
        private readonly QuidaxOptions _options;
        private readonly FeeOptions _fees;
        private readonly string _fiat;
        private readonly ILogger<OrdersController> _logger;

        public OrdersController(LisahDbContext dbContext, QuidaxService quidaxService, WalletLedgerService ledger, AssetLockService locks, TreasuryService treasury, IOptions<QuidaxOptions> options, IOptions<FeeOptions> fees, ILogger<OrdersController> logger)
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
        /// Place a limit or market order to buy or sell crypto against naira.
        /// </summary>
        /// <remarks>
        /// <b>Limit</b>: pass <c>price</c> (NGN per coin) and <c>volume</c> (coin amount). The order rests on
        /// the book until matched or cancelled.
        /// <b>Market buy</b>: pass <c>spendAmount</c> (NGN) — the coin volume is derived from the live ask and
        /// the order executes immediately at the best available prices.
        /// <b>Market sell</b>: pass <c>volume</c> (coin amount).
        ///
        /// For buys the naira is reserved in our ledger before the order is placed; when the order finishes,
        /// the actual fill cost is settled and any unspent difference is refunded automatically. Sells only
        /// go through if the amount doesn't exceed the user's <i>unlocked</i> holdings. Buys may include
        /// <c>lockDays</c> to auto-lock the purchased coins the moment the order fills.
        /// </remarks>
        /// <response code="200">Order placed. Returns our reference, the Quidax order id, and its status.</response>
        /// <response code="400">Validation error, insufficient NGN, or amount exceeds unlocked holdings.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable; any reservation was released.</response>
        [HttpPost]
        public async Task<ActionResult<ApiResponseDto>> PlaceOrder([FromBody] PlaceOrderDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            // ---- validate shape ----
            var coin = request.Coin?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(coin) || coin == _fiat)
            {
                return BadRequest(Error("Invalid coin", 400));
            }

            // Order-book pairs are fiat pairs (e.g. usdtngn) — same gateway rule as swaps: fiat
            // trades only against the gateway coin(s). Other tokens are reached via converts.
            if (!_options.FiatGatewayCoins.Contains(coin, StringComparer.OrdinalIgnoreCase))
            {
                var gateways = string.Join(", ", _options.FiatGatewayCoins).ToUpperInvariant();
                return BadRequest(Error($"Order-book trading is limited to {gateways}/NGN. Use /api/crypto/convert for other tokens.", 400));
            }

            var side = request.Side?.Trim().ToLowerInvariant() switch
            {
                "buy" => CryptoTradeSide.Buy,
                "sell" => CryptoTradeSide.Sell,
                _ => (CryptoTradeSide)0
            };
            if (side == 0)
            {
                return BadRequest(Error("side must be 'buy' or 'sell'", 400));
            }

            var orderType = request.OrderType?.Trim().ToLowerInvariant() switch
            {
                "limit" => CryptoOrderType.Limit,
                "market" => CryptoOrderType.Market,
                _ => (CryptoOrderType)0
            };
            if (orderType == 0)
            {
                return BadRequest(Error("orderType must be 'limit' or 'market'", 400));
            }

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

            var market = $"{coin}{_fiat}"; // e.g. "btcngn"

            // ---- resolve volume, price, and (for buys) the NGN we must reserve ----
            decimal volume;
            decimal? price = null;
            decimal fiatHold = 0m;

            if (orderType == CryptoOrderType.Limit)
            {
                if (request.Price is not > 0 || request.Volume is not > 0)
                {
                    return BadRequest(Error("Limit orders need positive price and volume", 400));
                }
                price = request.Price.Value;
                volume = request.Volume.Value;
                if (side == CryptoTradeSide.Buy)
                {
                    // The user asked for an exact volume, so the fee goes ON TOP: reserve cost + fee.
                    // (Settlement charges the fee on the EXECUTED cost, so partial fills only pay
                    // fees on what actually filled — the rest of the reservation refunds.)
                    var cost = decimal.Round(price.Value * volume, 2, MidpointRounding.AwayFromZero);
                    var fee = decimal.Round(cost * _fees.BuyPercent / 100m, 2, MidpointRounding.AwayFromZero);
                    fiatHold = cost + fee;
                }
            }
            else if (side == CryptoTradeSide.Buy) // market buy: user thinks in NGN
            {
                if (request.SpendAmount is not > 0)
                {
                    return BadRequest(Error("Market buys need a positive spendAmount (NGN)", 400));
                }
                // The user gave a total budget, so the fee comes OUT of it: hold the full spend,
                // size the order from the net (spend ÷ (1 + fee%)) so executed cost + fee ≈ spend.
                fiatHold = decimal.Round(request.SpendAmount.Value, 2, MidpointRounding.ToEven);
                var netBudget = _fees.BuyPercent > 0m
                    ? decimal.Round(fiatHold / (1m + _fees.BuyPercent / 100m), 2, MidpointRounding.ToZero)
                    : fiatHold;

                try
                {
                    // The ask ("sell" in the ticker) is what a buyer pays. Derive volume from it,
                    // rounded DOWN so the fill cost can't exceed what we reserved.
                    var ticker = await _quidaxService.GetTickerAsync(market, ct);
                    var ask = ticker.Ticker.Sell > 0 ? ticker.Ticker.Sell : ticker.Ticker.Last;
                    if (ask <= 0)
                    {
                        return BadRequest(Error("No live price for this market", 400));
                    }
                    volume = RoundDown(netBudget / ask, 8);
                    if (volume <= 0)
                    {
                        return BadRequest(Error("spendAmount too small for this market", 400));
                    }
                }
                catch (QuidaxException ex) { return MapError(ex); }
            }
            else // market sell
            {
                if (request.Volume is not > 0)
                {
                    return BadRequest(Error("Market sells need a positive volume (coin amount)", 400));
                }
                volume = request.Volume.Value;
            }

            // ---- sells must respect locks: only unlocked holdings can be sold ----
            if (side == CryptoTradeSide.Sell)
            {
                try
                {
                    var wallet = await _quidaxService.GetWalletAsync(quidaxUserId!, coin, ct);
                    var total = ParseDecimal(wallet.Balance);
                    var available = await _locks.GetAvailableQuantityAsync(userId, AssetType.Crypto, coin, total, ct);
                    if (volume > available)
                    {
                        return BadRequest(Error($"Volume exceeds available (unlocked) balance of {available} {coin.ToUpperInvariant()}", 400));
                    }
                }
                catch (QuidaxException ex) { return MapError(ex); }
            }

            var order = new CryptoOrderEntity
            {
                UserId = userId,
                QuidaxUserId = quidaxUserId!,
                Market = market,
                BaseUnit = coin,
                QuoteUnit = _fiat,
                Side = side,
                OrderType = orderType,
                Status = CryptoOrderStatus.Open,
                Price = price,
                Volume = volume,
                FiatHold = fiatHold,
                LockDays = side == CryptoTradeSide.Buy ? request.LockDays : null,
                Reference = $"ORD-{userId}-{Guid.NewGuid():N}"
            };

            // ---- buys: reserve the NGN in OUR ledger, then physically move it PSA → merchant ----
            WalletEntity? ngnWallet = null;
            if (side == CryptoTradeSide.Buy)
            {
                // Float guard FIRST: the master pays the executed cost (hold minus our fee), so it
                // must be able to cover it before anything moves.
                var (floatOk, floatMsg) = await _treasury.EnsureFloatForBuyAsync(fiatHold, ct);
                if (!floatOk)
                {
                    return StatusCode(StatusCodes.Status503ServiceUnavailable,
                        new ErrorResponseDto<string> { Errors = floatMsg!, StatusCode = 503 });
                }

                ngnWallet = await _dbContext.Wallets.FirstOrDefaultAsync(w => w.UserId == userId && w.Currency == "NGN", ct);
                if (ngnWallet is null)
                {
                    return BadRequest(Error("No NGN wallet found", 400));
                }

                var debit = await _ledger.TryDebitAsync(
                    ngnWallet.Id, fiatHold, "NGN", LedgerType.CryptoOrderBuyHold,
                    providerReference: order.Reference, reference: order.Reference,
                    narration: $"{orderType} buy {coin.ToUpperInvariant()}", provider: "quidax", ct: ct);

                if (debit.InsufficientFunds)
                {
                    return BadRequest(Error("Insufficient NGN balance", 400));
                }

                try
                {
                    await _treasury.MoveUserNgnToMerchantAsync(ngnWallet, fiatHold, $"PSA-{order.Reference}", ct);
                }
                catch (Integrations.Flutterwave.FlutterwaveException ex)
                {
                    await _ledger.ReverseWithdrawalAsync(order.Reference, ct);
                    _logger.LogError(ex, "PSA→merchant move failed for order {Ref}; hold reversed.", order.Reference);
                    return StatusCode(StatusCodes.Status503ServiceUnavailable,
                        new ErrorResponseDto<string> { Errors = "Could not move funds from your wallet. Nothing was charged — please try again.", StatusCode = 503 });
                }
            }

            // ---- place at Quidax: BUYS on the master (its NGN float pays; coins delivered to the
            // sub on fill), SELLS on the sub where the crypto already sits ----
            var executionAccount = TradeSettlementService.ExecutionAccount(side, quidaxUserId!);
            try
            {
                var placed = await _quidaxService.CreateOrderAsync(executionAccount, new CreateOrderRequest(
                    Market: market,
                    Side: side == CryptoTradeSide.Buy ? "buy" : "sell",
                    OrdType: orderType == CryptoOrderType.Limit ? "limit" : "market",
                    Volume: volume.ToString(CultureInfo.InvariantCulture),
                    Price: price?.ToString(CultureInfo.InvariantCulture)), ct);

                order.OrderId = placed.Id;
                if (string.Equals(placed.Status, "done", StringComparison.OrdinalIgnoreCase))
                {
                    // Market orders can fill synchronously; the webhook will still arrive and do the
                    // money movement idempotently — we just reflect the state early.
                    order.Status = CryptoOrderStatus.Done;
                    order.DoneAt = DateTime.UtcNow;
                }
                _dbContext.Add(order);
                await _dbContext.SaveChangesAsync(ct);

                return Ok(new SuccessResponseDto<object>
                {
                    Data = new
                    {
                        reference = order.Reference,
                        orderId = placed.Id,
                        market = market,
                        side = request.Side!.ToLowerInvariant(),
                        orderType = request.OrderType!.ToLowerInvariant(),
                        price,
                        volume,
                        reservedNgn = side == CryptoTradeSide.Buy ? fiatHold : (decimal?)null,
                        lockDays = order.LockDays,
                        status = placed.Status,
                        note = "Fills settle via webhook. Any unspent part of a buy reservation is refunded automatically."
                    },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex)
            {
                // Quidax rejected the order synchronously — release the reservation (ledger AND the
                // physical NGN back to the PSA) and keep a Rejected row for the audit trail.
                if (side == CryptoTradeSide.Buy)
                {
                    await _ledger.ReverseWithdrawalAsync(order.Reference, ct);
                    if (ngnWallet is not null)
                    {
                        await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, fiatHold, $"RTN-{order.Reference}", "Order rejected", ct);
                    }
                }
                order.Status = CryptoOrderStatus.Rejected;
                _dbContext.Add(order);
                await _dbContext.SaveChangesAsync(ct);
                return MapError(ex);
            }
        }

        /// <summary>
        /// List the signed-in user's orders (most recent first).
        /// </summary>
        /// <response code="200">Orders returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet]
        public async Task<ActionResult<ApiResponseDto>> GetOrders([FromQuery] int limit, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var take = limit is > 0 and <= 100 ? limit : 50;
            var orders = await _dbContext.CryptoOrders
                .Where(o => o.UserId == userId)
                .OrderByDescending(o => o.CreatedAt)
                .Take(take)
                .Select(o => new
                {
                    o.Reference,
                    o.Market,
                    coin = o.BaseUnit.ToUpper(), // ToUpper (not Invariant): translatable to SQL
                    side = o.Side.ToString().ToLowerInvariant(),
                    orderType = o.OrderType.ToString().ToLowerInvariant(),
                    status = o.Status.ToString(),
                    o.Price,
                    o.Volume,
                    o.ExecutedVolume,
                    o.AvgPrice,
                    reservedNgn = o.FiatHold,
                    o.LockDays,
                    o.CreatedAt,
                    o.DoneAt
                })
                .ToListAsync(ct);

            return Ok(new SuccessResponseDto<object> { Data = orders, StatusCode = 200 });
        }

        /// <summary>
        /// Get one order by our reference, refreshed from Quidax while it's still open.
        /// </summary>
        /// <response code="200">Order returned.</response>
        /// <response code="400">No order with that reference for this user.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("{reference}")]
        public async Task<ActionResult<ApiResponseDto>> GetOrder(string reference, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var order = await _dbContext.CryptoOrders.FirstOrDefaultAsync(o => o.Reference == reference && o.UserId == userId, ct);
            if (order is null)
            {
                return BadRequest(Error("Order not found", 400));
            }

            string? providerStatus = null;
            if (order.Status == CryptoOrderStatus.Open && order.OrderId is not null)
            {
                try
                {
                    var live = await _quidaxService.GetOrderAsync(
                        TradeSettlementService.ExecutionAccount(order.Side, order.QuidaxUserId), order.OrderId, ct);
                    providerStatus = live.Status;
                    // Refresh execution progress for a nicer poll experience; money still moves only via webhook.
                    order.ExecutedVolume = ParseDecimal(live.ExecutedVolume?.Amount);
                    var avg = ParseDecimal(live.AvgPrice?.Amount);
                    if (avg > 0) order.AvgPrice = avg;
                    await _dbContext.SaveChangesAsync(ct);
                }
                catch (QuidaxException ex)
                {
                    _logger.LogWarning(ex, "Could not re-query order {OrderId}", order.OrderId);
                }
            }

            return Ok(new SuccessResponseDto<object>
            {
                Data = new
                {
                    order.Reference,
                    orderId = order.OrderId,
                    order.Market,
                    side = order.Side.ToString().ToLowerInvariant(),
                    orderType = order.OrderType.ToString().ToLowerInvariant(),
                    status = order.Status.ToString(),
                    providerStatus,
                    order.Price,
                    order.Volume,
                    order.ExecutedVolume,
                    order.AvgPrice,
                    reservedNgn = order.FiatHold,
                    order.LockDays,
                    order.CreatedAt,
                    order.DoneAt
                },
                StatusCode = 200
            });
        }

        /// <summary>
        /// Cancel an open order.
        /// </summary>
        /// <remarks>
        /// Cancellation is queued at Quidax; the final accounting (refund of the unfilled part of a buy
        /// reservation, credit of any partial sell proceeds) happens when the order.cancelled webhook
        /// confirms it. Cancelling an already-final order is a no-op.
        /// </remarks>
        /// <response code="200">Cancellation requested (or the order was already final).</response>
        /// <response code="400">No order with that reference for this user.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable. Safe to retry.</response>
        [HttpPost("{reference}/cancel")]
        public async Task<ActionResult<ApiResponseDto>> CancelOrder(string reference, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var order = await _dbContext.CryptoOrders.FirstOrDefaultAsync(o => o.Reference == reference && o.UserId == userId, ct);
            if (order is null)
            {
                return BadRequest(Error("Order not found", 400));
            }
            if (order.Status is not CryptoOrderStatus.Open || order.OrderId is null)
            {
                return Ok(new SuccessResponseDto<object> { Data = new { status = order.Status.ToString() }, StatusCode = 200 });
            }

            try
            {
                var result = await _quidaxService.CancelOrderAsync(
                    TradeSettlementService.ExecutionAccount(order.Side, order.QuidaxUserId), order.OrderId, ct);
                return Ok(new SuccessResponseDto<object>
                {
                    Data = new { reference, status = result.Status, note = "Final refund/credit lands when the cancellation webhook confirms." },
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        // ---------------- helpers ----------------

        /// <summary>Same claim-then-create pattern as CryptoController — one Quidax sub-account per user.</summary>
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

        private bool TryGetUserId(out int userId)
        {
            userId = 0;
            var sub = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(sub, out userId);
        }

        private static decimal ParseDecimal(string? s) =>
            decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

        private static decimal RoundDown(decimal value, int decimals)
        {
            var factor = (decimal)Math.Pow(10, decimals);
            return Math.Floor(value * factor) / factor;
        }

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
