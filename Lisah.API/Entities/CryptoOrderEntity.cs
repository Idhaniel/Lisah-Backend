namespace Lisah.API.Entities
{
    /// <summary>
    /// One row per order-book order (limit or market) placed at Quidax via
    /// POST /users/{user_id}/orders. Distinct from <see cref="CryptoTradeEntity"/> which tracks
    /// instant swaps. OrderId (Quidax) and Reference (ours) are unique, so a replayed
    /// order.done / order.cancelled webhook can never double-apply.
    /// </summary>
    public sealed class CryptoOrderEntity
    {
        public long Id { get; set; }

        public int UserId { get; set; }
        public string QuidaxUserId { get; set; } = string.Empty;

        /// <summary>Quidax market id, lowercase, e.g. "btcngn".</summary>
        public string Market { get; set; } = string.Empty;

        /// <summary>Base unit of the market ("btc" in btcngn), lowercase.</summary>
        public string BaseUnit { get; set; } = string.Empty;

        /// <summary>Quote unit of the market ("ngn" in btcngn), lowercase.</summary>
        public string QuoteUnit { get; set; } = string.Empty;

        public CryptoTradeSide Side { get; set; }
        public CryptoOrderType OrderType { get; set; }
        public CryptoOrderStatus Status { get; set; } = CryptoOrderStatus.Open;

        /// <summary>Limit price in quote units per base unit. Null for market orders.</summary>
        public decimal? Price { get; set; }

        /// <summary>Requested volume in BASE units (coin amount).</summary>
        public decimal Volume { get; set; }

        /// <summary>Filled volume in BASE units, updated from webhooks / re-queries.</summary>
        public decimal ExecutedVolume { get; set; }

        /// <summary>Volume-weighted average execution price, once known.</summary>
        public decimal? AvgPrice { get; set; }

        /// <summary>
        /// NGN reserved in OUR ledger when a BUY was placed (0 for sells). The final spend can be
        /// lower (partial fill / better price); the difference is refunded when the order finishes.
        /// </summary>
        public decimal FiatHold { get; set; }

        /// <summary>If set, on completion the purchased quantity is auto-locked for this many days.</summary>
        public int? LockDays { get; set; }

        /// <summary>Platform fee (NGN) computed on the executed cost at settlement. For buys it's part of FiatHold; for sells it's taken off the proceeds.</summary>
        public decimal FeeAmount { get; set; }

        /// <summary>Quidax order id, unique once set.</summary>
        public string? OrderId { get; set; }

        /// <summary>Our reference — also the ledger Reference for the NGN hold leg.</summary>
        public string Reference { get; set; } = string.Empty;

        /// <summary>Quidax internal-withdrawal id of the settlement move (crypto delivery on buys, NGN sweep on sells).</summary>
        public string? SettlementTransferId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? DoneAt { get; set; }
    }
}
