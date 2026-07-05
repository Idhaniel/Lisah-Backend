namespace Lisah.API.Entities
{
    /// <summary>
    /// A time-lock over a quantity of an asset the user holds. This is the core product primitive:
    /// "buy and lock". The asset itself is custodied at the provider (crypto at Quidax today; NG/US
    /// stocks at a broker later) — the lock is enforced by US: any sell/withdraw path must go through
    /// <c>AssetLockService.GetAvailableQuantityAsync</c> and refuse to touch locked quantity.
    ///
    /// Deliberately provider- and asset-agnostic:
    ///  - <see cref="AssetType"/> + <see cref="Symbol"/> identify the instrument ("btc", "AAPL", "DANGOTE").
    ///  - <see cref="Provider"/> names the custodian ("quidax" now; "ng-broker"/"us-broker" later).
    ///  - Quantity uses decimal(38,18) so it fits satoshis today and fractional shares tomorrow.
    /// Nothing here changes when stocks are introduced.
    /// </summary>
    public sealed class AssetLockEntity
    {
        public long Id { get; set; }

        public int UserId { get; set; }

        public AssetType AssetType { get; set; } = AssetType.Crypto;

        /// <summary>Instrument symbol. Lowercase for crypto ("btc"); ticker for stocks ("AAPL").</summary>
        public string Symbol { get; set; } = string.Empty;

        /// <summary>Locked quantity in the asset's native unit (coins / shares).</summary>
        public decimal Quantity { get; set; }

        /// <summary>Custodian of the underlying asset. "quidax" for crypto.</summary>
        public string Provider { get; set; } = "quidax";

        public AssetLockSource Source { get; set; }

        /// <summary>Reference of the trade/order that funded this lock (CryptoTrade.Reference / CryptoOrder.Reference). Null for manual locks.</summary>
        public string? SourceReference { get; set; }

        public AssetLockStatus Status { get; set; } = AssetLockStatus.Active;

        public DateTime LockedAt { get; set; } = DateTime.UtcNow;

        /// <summary>The moment the lock matures. A matured lock stops counting against available balance automatically.</summary>
        public DateTime UnlockAt { get; set; }

        public DateTime? ReleasedAt { get; set; }

        /// <summary>Idempotency anchor: one lock per (source) reference. Unique when not null.</summary>
        public string? IdempotencyKey { get; set; }

        public string? Note { get; set; }
    }
}
