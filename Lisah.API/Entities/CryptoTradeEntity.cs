namespace Lisah.API.Entities
{
    /// <summary>
    /// One row per buy/sell attempt. Survives the quote→confirm→webhook lifecycle and is the
    /// idempotency anchor: QuotationId and SwapId are unique, so a replayed webhook can't double-apply.
    /// </summary>
    public sealed class CryptoTradeEntity
    {
        public long Id { get; set; }

        public int UserId { get; set; }
        public string QuidaxUserId { get; set; } = string.Empty;

        public CryptoTradeSide Side { get; set; }
        public CryptoTradeStatus Status { get; set; } = CryptoTradeStatus.QuoteCreated;

        /// <summary>Currency codes as Quidax uses them (lowercase): e.g. from "ngn" to "btc" on a buy.</summary>
        public string FromCurrency { get; set; } = string.Empty;
        public string ToCurrency { get; set; } = string.Empty;

        /// <summary>The fiat (NGN) leg of the trade — what we debit/credit in YOUR ledger.</summary>
        public decimal FiatAmount { get; set; }

        /// <summary>The crypto leg — informational; the crypto itself is custodied at Quidax.</summary>
        public decimal CryptoAmount { get; set; }

        public string? QuotedPrice { get; set; }

        /// <summary>Quidax swap quotation id (returned by create-swap). Unique.</summary>
        public string QuotationId { get; set; } = string.Empty;

        /// <summary>Quidax swap transaction id (returned by confirm-swap). Unique once set.</summary>
        public string? SwapId { get; set; }

        /// <summary>Our own reference, also used as the ledger entry reference for the NGN leg.</summary>
        public string Reference { get; set; } = string.Empty;

        /// <summary>Buys/converts only: if set, the received crypto is auto-locked for this many days when the swap completes.</summary>
        public int? LockDays { get; set; }

        /// <summary>
        /// Platform fee taken on this trade. Buys: NGN, carved out of what the user pays, fixed at
        /// quote time (revenue rests in the FLW merchant wallet). Sells: NGN, taken off the actual
        /// proceeds at settlement (revenue rests in the Quidax master — it feeds the float).
        /// Converts: in FromCurrency, collected by sweeping it sub→master at settlement.
        /// </summary>
        public decimal FeeAmount { get; set; }
        public string? FeeCurrency { get; set; }

        /// <summary>Converts only: the GROSS from-coin amount the user gives up (net swapped + fee collected).</summary>
        public decimal? ConvertFromAmount { get; set; }

        /// <summary>Quidax internal-withdrawal id of the settlement move (crypto delivery to the sub on buys, NGN sweep to master on sells).</summary>
        public string? SettlementTransferId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ConfirmedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
    }
}
