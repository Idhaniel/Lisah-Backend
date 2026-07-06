using Lisah.API.Data;
using Lisah.API.Entities;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Integrations.Quidax.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Globalization;

namespace Lisah.API.Services
{
    /// <summary>
    /// Finalizes swaps and orders: settles/reverses ledger holds, moves the physical money via
    /// <see cref="TreasuryService"/>, credits proceeds, and creates auto-locks. Shared by the
    /// Quidax webhook controller AND the background sweeper (webhooks get missed; the sweeper
    /// re-queries and lands here), so both paths behave identically. Everything is idempotent:
    /// ledger unique indexes, lock idempotency keys, and provider-side reference dedup.
    ///
    /// Execution-account convention (per the "users never hold NGN at Quidax" model):
    ///   BUY  → executed on the MASTER ("me"); settlement delivers crypto master→sub.
    ///   SELL → executed on the SUB (the crypto lives there); settlement sweeps NGN sub→master.
    /// </summary>
    public sealed class TradeSettlementService
    {
        private readonly LisahDbContext _db;
        private readonly WalletLedgerService _ledger;
        private readonly AssetLockService _locks;
        private readonly TreasuryService _treasury;
        private readonly QuidaxService _quidax;
        private readonly FeeOptions _fees;
        private readonly ILogger<TradeSettlementService> _logger;

        public TradeSettlementService(LisahDbContext db, WalletLedgerService ledger, AssetLockService locks,
            TreasuryService treasury, QuidaxService quidax, IOptions<FeeOptions> fees, ILogger<TradeSettlementService> logger)
        {
            _db = db;
            _ledger = ledger;
            _locks = locks;
            _treasury = treasury;
            _quidax = quidax;
            _fees = fees.Value;
            _logger = logger;
        }

        /// <summary>Which Quidax account a trade/order executes on. Buys run on the master; sells and converts on the sub (that's where the crypto lives).</summary>
        public static string ExecutionAccount(CryptoTradeSide side, string subAccountId) =>
            side == CryptoTradeSide.Buy ? "me" : subAccountId;

        // ---------------- swaps ----------------

        /// <summary>Re-queries the swap and finalizes the trade if Quidax says it's final. Returns true when final.</summary>
        public async Task<bool> TrySettleSwapAsync(CryptoTradeEntity trade, CancellationToken ct = default)
        {
            if (trade.Status is CryptoTradeStatus.Completed or CryptoTradeStatus.Failed)
            {
                return true; // already final, idempotent
            }
            if (trade.SwapId is null)
            {
                return false;
            }

            var account = ExecutionAccount(trade.Side, trade.QuidaxUserId);
            var swap = await _quidax.GetSwapTransactionAsync(account, trade.SwapId, ct);
            var status = swap.Status?.ToLowerInvariant();

            if (status is "completed" or "success" or "successful")
            {
                await CompleteSwapAsync(trade, ParseDecimal(swap.ReceivedAmount), ct);
                return true;
            }
            if (status is "failed" or "reversed")
            {
                await FailSwapAsync(trade, ct);
                return true;
            }
            return false; // still in flight
        }

        private async Task CompleteSwapAsync(CryptoTradeEntity trade, decimal actualReceived, CancellationToken ct)
        {
            if (trade.Side == CryptoTradeSide.Buy)
            {
                var quantity = actualReceived > 0 ? actualReceived : trade.CryptoAmount;

                // Physically deliver the coins from the master (where the swap ran) into the user's
                // sub-account — their custody bucket. Reference-idempotent at Quidax.
                var transferId = await _treasury.DeliverCryptoToSubAsync(
                    trade.QuidaxUserId, trade.ToCurrency, quantity, $"DLV-{trade.Reference}", ct);
                trade.SettlementTransferId ??= transferId;

                // The NGN hold placed at confirm is now truly spent.
                await _ledger.MarkWithdrawalSettledAsync(trade.Reference, ct);

                // The product moment: buy → lock, automatically, on the ACTUAL quantity received.
                if (trade.LockDays is int days && days > 0)
                {
                    await _locks.CreateLockAsync(
                        trade.UserId, AssetType.Crypto, trade.ToCurrency, quantity,
                        unlockAtUtc: DateTime.UtcNow.AddDays(days),
                        source: AssetLockSource.CryptoSwap,
                        sourceReference: trade.Reference,
                        idempotencyKey: $"SWAP-{trade.Reference}",
                        note: $"Auto-lock on buy ({days}d)", ct: ct);
                }
            }
            else if (trade.Side == CryptoTradeSide.Convert)
            {
                // CONVERT: both legs live in the sub already; there's no money to move except the
                // fee (in the FROM coin), collected sub→master. Then auto-lock the received coin.
                var received = actualReceived > 0 ? actualReceived : trade.CryptoAmount;

                if (trade.FeeAmount > 0 && trade.FeeCurrency is not null)
                {
                    var transferId = await _treasury.CollectFromSubAsync(
                        trade.QuidaxUserId, trade.FeeCurrency, trade.FeeAmount, $"FEE-{trade.Reference}", ct);
                    trade.SettlementTransferId ??= transferId;
                }

                if (trade.LockDays is int convertLockDays && convertLockDays > 0)
                {
                    await _locks.CreateLockAsync(
                        trade.UserId, AssetType.Crypto, trade.ToCurrency, received,
                        unlockAtUtc: DateTime.UtcNow.AddDays(convertLockDays),
                        source: AssetLockSource.CryptoSwap,
                        sourceReference: trade.Reference,
                        idempotencyKey: $"SWAP-{trade.Reference}",
                        note: $"Auto-lock on convert ({convertLockDays}d)", ct: ct);
                }
            }
            else // SELL: the swap ran on the sub, so the NGN landed there. Sweep it out immediately.
            {
                var grossProceeds = actualReceived > 0 ? actualReceived : trade.FiatAmount;
                grossProceeds = decimal.Round(grossProceeds, 2, MidpointRounding.ToEven);

                // Sell fee is taken off the ACTUAL proceeds: the user is credited net; the fee
                // portion stays in the Quidax master after the sweep (it literally feeds the float).
                var sellFee = _fees.SellPercent > 0m
                    ? decimal.Round(grossProceeds * _fees.SellPercent / 100m, 2, MidpointRounding.AwayFromZero)
                    : 0m;
                var netProceeds = grossProceeds - sellFee;
                trade.FeeAmount = sellFee;
                trade.FeeCurrency = sellFee > 0 ? "NGN" : trade.FeeCurrency;

                var transferId = await _treasury.SweepNgnFromSubAsync(
                    trade.QuidaxUserId, grossProceeds, $"SWP-{trade.Reference}", ct);
                trade.SettlementTransferId ??= transferId;

                var ngnWallet = await _db.Wallets.FirstOrDefaultAsync(w => w.UserId == trade.UserId && w.Currency == "NGN", ct);
                if (ngnWallet is not null)
                {
                    // Credit the user's ledger with the NET proceeds...
                    await _ledger.CreditAsync(
                        ngnWallet.Id, netProceeds, "NGN", LedgerType.CryptoSellCredit,
                        providerReference: trade.SwapId!, reference: $"{trade.Reference}-CREDIT",
                        narration: sellFee > 0 ? $"Sell {trade.FromCurrency.ToUpperInvariant()} (fee {sellFee} NGN)" : $"Sell {trade.FromCurrency.ToUpperInvariant()}",
                        provider: "quidax", ct: ct);

                    // ...and physically top up their PSA from the merchant wallet so bank
                    // withdrawals (which debit the PSA) keep working. Reference-idempotent.
                    await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, netProceeds, $"FUND-{trade.Reference}", "Crypto sale proceeds", ct);
                }
                else
                {
                    _logger.LogError("Sell completed but user {UserId} has no NGN wallet to credit (trade {Ref}).", trade.UserId, trade.Reference);
                }
            }

            trade.Status = CryptoTradeStatus.Completed;
            trade.CompletedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        private async Task FailSwapAsync(CryptoTradeEntity trade, CancellationToken ct)
        {
            if (trade.Side == CryptoTradeSide.Buy)
            {
                // Refund the ledger hold AND physically return the NGN to the user's PSA
                // (it was moved PSA→merchant at confirm).
                await _ledger.ReverseWithdrawalAsync(trade.Reference, ct);

                var ngnWallet = await _db.Wallets.FirstOrDefaultAsync(w => w.UserId == trade.UserId && w.Currency == "NGN", ct);
                if (ngnWallet is not null)
                {
                    await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, trade.FiatAmount, $"RTN-{trade.Reference}", "Purchase reversal", ct);
                }
            }
            // Sell/convert failed: the crypto never left the sub in this model; nothing to undo.

            trade.Status = CryptoTradeStatus.Failed;
            await _db.SaveChangesAsync(ct);
        }

        // ---------------- orders ----------------

        /// <summary>Re-queries the order and finalizes if Quidax says it's done/cancelled. Returns true when final.</summary>
        public async Task<bool> TrySettleOrderAsync(CryptoOrderEntity order, CancellationToken ct = default)
        {
            if (order.Status is CryptoOrderStatus.Done or CryptoOrderStatus.Cancelled or CryptoOrderStatus.Rejected)
            {
                return true;
            }
            if (order.OrderId is null)
            {
                return false;
            }

            var account = ExecutionAccount(order.Side, order.QuidaxUserId);
            var live = await _quidax.GetOrderAsync(account, order.OrderId, ct);
            var status = live.Status?.ToLowerInvariant();
            if (status is not ("done" or "cancel" or "cancelled"))
            {
                // Still on the book. Refresh fill progress for observability, then wait.
                order.ExecutedVolume = ParseDecimal(live.ExecutedVolume?.Amount);
                var progressAvg = ParseDecimal(live.AvgPrice?.Amount);
                if (progressAvg > 0) order.AvgPrice = progressAvg;
                await _db.SaveChangesAsync(ct);
                return false;
            }

            var executedVolume = ParseDecimal(live.ExecutedVolume?.Amount);
            var avgPrice = ParseDecimal(live.AvgPrice?.Amount);

            // Actual quote-currency value of the fills. Prefer the trade legs (exact), fall back to avg × volume.
            decimal executedCost = 0m;
            if (live.Trades is { Count: > 0 })
            {
                foreach (var t in live.Trades)
                {
                    executedCost += ParseDecimal(t.Total?.Amount);
                }
            }
            if (executedCost <= 0m && avgPrice > 0m)
            {
                executedCost = avgPrice * executedVolume;
            }
            executedCost = decimal.Round(executedCost, 2, MidpointRounding.AwayFromZero);

            var ngnWallet = await _db.Wallets.FirstOrDefaultAsync(w => w.UserId == order.UserId && w.Currency == "NGN", ct);

            if (order.Side == CryptoTradeSide.Buy)
            {
                if (executedVolume > 0m)
                {
                    // Deliver the coins that actually filled from master → the user's sub.
                    // (Executed cost was paid by the master float; the fee portion of the hold
                    // never reaches Quidax — it stays in the FLW merchant wallet as revenue.)
                    var transferId = await _treasury.DeliverCryptoToSubAsync(
                        order.QuidaxUserId, order.BaseUnit, executedVolume, $"DLV-{order.Reference}", ct);
                    order.SettlementTransferId ??= transferId;

                    // Settle the hold; refund the unspent remainder to ledger AND PSA.
                    await _ledger.MarkWithdrawalSettledAsync(order.Reference, ct);

                    var refund = order.FiatHold - executedCost;
                    if (refund > 0m)
                    {
                        await _ledger.RefundHoldDifferenceAsync(order.Reference, refund,
                            narration: $"Order refund ({order.BaseUnit.ToUpperInvariant()})", ct);
                        if (ngnWallet is not null)
                        {
                            await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, refund, $"RFD-{order.Reference}", "Order refund", ct);
                        }
                    }

                    if (order.LockDays is int days && days > 0)
                    {
                        await _locks.CreateLockAsync(
                            order.UserId, AssetType.Crypto, order.BaseUnit, executedVolume,
                            unlockAtUtc: DateTime.UtcNow.AddDays(days),
                            source: AssetLockSource.CryptoOrder,
                            sourceReference: order.Reference,
                            idempotencyKey: $"ORDER-{order.Reference}",
                            note: $"Auto-lock on order fill ({days}d)", ct: ct);
                    }
                }
                else
                {
                    // Cancelled untouched: full ledger reversal + physically return the NGN to the PSA.
                    await _ledger.ReverseWithdrawalAsync(order.Reference, ct);
                    if (ngnWallet is not null)
                    {
                        await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, order.FiatHold, $"RTN-{order.Reference}", "Order cancelled", ct);
                    }
                }
            }
            else // SELL: fills paid NGN into the SUB (order ran there). Sweep, credit, top up PSA.
            {
                if (executedCost > 0m)
                {
                    var sellOrderFee = _fees.SellPercent > 0m
                        ? decimal.Round(executedCost * _fees.SellPercent / 100m, 2, MidpointRounding.AwayFromZero)
                        : 0m;
                    var netProceeds = executedCost - sellOrderFee;
                    order.FeeAmount = sellOrderFee;

                    // Sweep the GROSS to master (the fee stays there, feeding the float); pay the user NET.
                    var transferId = await _treasury.SweepNgnFromSubAsync(
                        order.QuidaxUserId, executedCost, $"SWP-{order.Reference}", ct);
                    order.SettlementTransferId ??= transferId;

                    if (ngnWallet is not null)
                    {
                        await _ledger.CreditAsync(
                            ngnWallet.Id, netProceeds, "NGN", LedgerType.CryptoOrderSellCredit,
                            providerReference: $"ORDSELL-{order.OrderId}", reference: $"{order.Reference}-CREDIT",
                            narration: sellOrderFee > 0 ? $"Sell {order.BaseUnit.ToUpperInvariant()} (order, fee {sellOrderFee} NGN)" : $"Sell {order.BaseUnit.ToUpperInvariant()} (order)",
                            provider: "quidax", ct: ct);

                        await _treasury.MoveMerchantNgnToUserAsync(ngnWallet, netProceeds, $"FUND-{order.Reference}", "Crypto sale proceeds", ct);
                    }
                    else
                    {
                        _logger.LogError("Sell order finished but user {UserId} has no NGN wallet (order {Ref}).", order.UserId, order.Reference);
                    }
                }
            }

            order.ExecutedVolume = executedVolume;
            order.AvgPrice = avgPrice > 0 ? avgPrice : order.AvgPrice;
            order.Status = status == "done" ? CryptoOrderStatus.Done : CryptoOrderStatus.Cancelled;
            order.DoneAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            return true;
        }

        private static decimal ParseDecimal(string? s) =>
            decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;
    }
}
