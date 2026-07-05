using Lisah.API.Data;
using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Services
{
    /// <summary>
    /// The lock primitive: "buy it, then can't touch it until the date". Assets are custodied at the
    /// provider (Quidax for crypto; a broker for stocks later), so a lock is enforced HERE — every
    /// sell/withdraw path must ask <see cref="GetAvailableQuantityAsync"/> and refuse to move locked
    /// quantity. Because users have no direct access to the provider account, app-level enforcement
    /// is airtight.
    ///
    /// Maturity is passive: an Active lock whose UnlockAt has passed simply stops counting against
    /// the available balance — no background job needed. Release() is bookkeeping that flips the
    /// row to Released once matured.
    /// </summary>
    public sealed class AssetLockService(LisahDbContext db, ILogger<AssetLockService> logger)
    {
        public sealed record LockResult(bool Created, AssetLockEntity? Lock, string? Error);

        /// <summary>
        /// Create a lock. Idempotent when an idempotencyKey is supplied (webhook-driven auto-locks
        /// pass the trade/order reference; a redelivered webhook can't double-lock).
        /// Callers are responsible for having verified the user actually holds the quantity
        /// (auto-locks lock what was just bought, which is held by construction).
        /// </summary>
        public async Task<LockResult> CreateLockAsync(
            int userId,
            AssetType assetType,
            string symbol,
            decimal quantity,
            DateTime unlockAtUtc,
            AssetLockSource source,
            string? sourceReference = null,
            string? idempotencyKey = null,
            string provider = "quidax",
            string? note = null,
            CancellationToken ct = default)
        {
            if (quantity <= 0m) return new(false, null, "Quantity must be positive");
            if (unlockAtUtc <= DateTime.UtcNow) return new(false, null, "Unlock time must be in the future");

            symbol = Normalize(assetType, symbol);

            if (idempotencyKey is not null)
            {
                var existing = await db.AssetLocks.FirstOrDefaultAsync(l => l.IdempotencyKey == idempotencyKey, ct);
                if (existing is not null) return new(false, existing, null); // already created (webhook retry)
            }

            var entity = new AssetLockEntity
            {
                UserId = userId,
                AssetType = assetType,
                Symbol = symbol,
                Quantity = quantity,
                Provider = provider,
                Source = source,
                SourceReference = sourceReference,
                Status = AssetLockStatus.Active,
                LockedAt = DateTime.UtcNow,
                UnlockAt = unlockAtUtc,
                IdempotencyKey = idempotencyKey,
                Note = note
            };

            db.AssetLocks.Add(entity);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (idempotencyKey is not null)
            {
                // Lost the race on the unique IdempotencyKey index — a concurrent webhook delivery won.
                db.Entry(entity).State = EntityState.Detached;
                var raced = await db.AssetLocks.FirstOrDefaultAsync(l => l.IdempotencyKey == idempotencyKey, ct);
                if (raced is not null) return new(false, raced, null);
                throw;
            }

            logger.LogInformation("Lock {LockId}: user {UserId} locked {Qty} {Symbol} until {UnlockAt} (source {Source}).",
                entity.Id, userId, quantity, symbol, unlockAtUtc, source);
            return new(true, entity, null);
        }

        /// <summary>
        /// Quantity of an asset the user CANNOT touch right now: the sum of Active locks whose
        /// UnlockAt is still in the future. Matured locks fall out automatically.
        /// </summary>
        public async Task<decimal> GetLockedQuantityAsync(int userId, AssetType assetType, string symbol, CancellationToken ct = default)
        {
            symbol = Normalize(assetType, symbol);
            var now = DateTime.UtcNow;
            return await db.AssetLocks
                .Where(l => l.UserId == userId
                         && l.AssetType == assetType
                         && l.Symbol == symbol
                         && l.Status == AssetLockStatus.Active
                         && l.UnlockAt > now)
                .SumAsync(l => (decimal?)l.Quantity, ct) ?? 0m;
        }

        /// <summary>totalHeld comes from the custodian (e.g. the Quidax wallet balance); we subtract our locks.</summary>
        public async Task<decimal> GetAvailableQuantityAsync(int userId, AssetType assetType, string symbol, decimal totalHeld, CancellationToken ct = default)
        {
            var locked = await GetLockedQuantityAsync(userId, assetType, symbol, ct);
            var available = totalHeld - locked;
            return available < 0m ? 0m : available; // never negative even if custodian balance drifted
        }

        /// <summary>Mark a matured lock Released. Returns false if not found, not the user's, or not yet matured.</summary>
        public async Task<(bool Ok, string? Error)> ReleaseAsync(int userId, long lockId, CancellationToken ct = default)
        {
            var entity = await db.AssetLocks.FirstOrDefaultAsync(l => l.Id == lockId && l.UserId == userId, ct);
            if (entity is null) return (false, "Lock not found");
            if (entity.Status == AssetLockStatus.Released) return (true, null); // idempotent
            if (entity.UnlockAt > DateTime.UtcNow) return (false, $"Lock matures at {entity.UnlockAt:u}");

            entity.Status = AssetLockStatus.Released;
            entity.ReleasedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return (true, null);
        }

        private static string Normalize(AssetType assetType, string symbol) =>
            assetType == AssetType.Crypto
                ? symbol.Trim().ToLowerInvariant()   // quidax codes are lowercase
                : symbol.Trim().ToUpperInvariant();  // stock tickers are uppercase
    }
}
