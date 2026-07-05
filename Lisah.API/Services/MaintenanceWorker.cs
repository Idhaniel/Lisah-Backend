using Lisah.API.Data;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Services
{
    /// <summary>
    /// Safety net for everything webhook-driven. Webhooks DO get missed (provider hiccups, deploys,
    /// network) — without this, a missed swap.completed would strand a user's buy hold forever.
    ///
    /// Every 10 minutes:
    ///  - Swaps stuck in Confirmed for >15 min are re-queried and settled through the exact same
    ///    idempotent path the webhook uses (<see cref="TradeSettlementService"/>).
    ///  - Open orders are re-queried the same way. Limit orders legitimately rest on the book for
    ///    days — re-querying just syncs fill progress and finalizes the ones Quidax says are done.
    ///
    /// Once a day (~02:00 UTC):
    ///  - <see cref="WalletLedgerService.VerifyIntegrityAsync"/> over every wallet: recompute the
    ///    hash chain and confirm balance == signed sum of postings. A failure here means either a
    ///    bug or tampering — it logs CRITICAL; wire that log level to your alerting.
    /// </summary>
    public sealed class MaintenanceWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<MaintenanceWorker> _logger;
        private DateOnly _lastIntegrityRun = DateOnly.MinValue;

        public MaintenanceWorker(IServiceScopeFactory scopeFactory, ILogger<MaintenanceWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Small startup delay so migrations/app warmup finish first.
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { return; }

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
            do
            {
                try
                {
                    await SweepStuckTradesAsync(stoppingToken);
                    await MaybeRunIntegrityCheckAsync(stoppingToken);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "MaintenanceWorker cycle failed; will retry next tick.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }

        private async Task SweepStuckTradesAsync(CancellationToken ct)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LisahDbContext>();
            var settlement = scope.ServiceProvider.GetRequiredService<TradeSettlementService>();

            var cutoff = DateTime.UtcNow.AddMinutes(-15);

            // Swaps: Confirmed means we're waiting on a webhook that may never come.
            var stuckTrades = await db.CryptoTrades
                .Where(t => t.Status == CryptoTradeStatus.Confirmed && t.ConfirmedAt < cutoff && t.SwapId != null)
                .OrderBy(t => t.ConfirmedAt)
                .Take(50)
                .ToListAsync(ct);

            foreach (var trade in stuckTrades)
            {
                try
                {
                    var settled = await settlement.TrySettleSwapAsync(trade, ct);
                    if (settled)
                    {
                        _logger.LogInformation("Sweeper settled stuck swap {Ref} (webhook was missed).", trade.Reference);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Sweeper could not settle swap {Ref}; will retry next tick.", trade.Reference);
                }
            }

            // Orders: re-query open ones. Resting limit orders just get their fill progress synced.
            var openOrders = await db.CryptoOrders
                .Where(o => o.Status == CryptoOrderStatus.Open && o.OrderId != null && o.CreatedAt < cutoff)
                .OrderBy(o => o.CreatedAt)
                .Take(50)
                .ToListAsync(ct);

            foreach (var order in openOrders)
            {
                try
                {
                    var settled = await settlement.TrySettleOrderAsync(order, ct);
                    if (settled)
                    {
                        _logger.LogInformation("Sweeper finalized order {Ref} (webhook was missed).", order.Reference);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Sweeper could not finalize order {Ref}; will retry next tick.", order.Reference);
                }
            }
        }

        private async Task MaybeRunIntegrityCheckAsync(CancellationToken ct)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (_lastIntegrityRun == today || DateTime.UtcNow.Hour != 2)
            {
                return; // run once, in the quiet 02:00-03:00 UTC window
            }
            _lastIntegrityRun = today;

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LisahDbContext>();
            var ledger = scope.ServiceProvider.GetRequiredService<WalletLedgerService>();

            var walletIds = await db.Wallets.Select(w => w.Id).ToListAsync(ct);
            var failures = 0;

            foreach (var id in walletIds)
            {
                try
                {
                    if (!await ledger.VerifyIntegrityAsync(id, ct))
                    {
                        failures++;
                        _logger.LogCritical("LEDGER INTEGRITY FAILURE on wallet {WalletId}: chain broken or balance != sum of postings. Freeze and investigate.", id);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Integrity check errored for wallet {WalletId}.", id);
                }
            }

            _logger.LogInformation("Nightly ledger integrity check complete: {Count} wallets, {Failures} failures.", walletIds.Count, failures);
        }
    }
}
