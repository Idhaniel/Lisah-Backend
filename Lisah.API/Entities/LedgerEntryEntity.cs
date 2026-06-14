using Lisah.API.Entities;

namespace Lisah.API.Entities
{
    /// <summary>
    /// An immutable, append-only money posting. The wallet balance is, by definition, the signed
    /// sum of these (Credit = +Amount, Debit = -Amount). Financial fields are frozen after insert
    /// (enforced by <c>LedgerImmutabilityInterceptor</c>); only Outcome/SettledAt may transition.
    ///
    /// Idempotency: (Provider, ProviderReference) is unique, so the same external event can never
    /// post twice. Integrity: each entry hashes its own immutable fields plus the previous entry's
    /// hash, forming a per-wallet chain that makes silent edits detectable.
    /// </summary>
    public class LedgerEntryEntity
    {
        public long Id { get; set; }

        public int WalletId { get; set; }
        public WalletEntity Wallet { get; set; } = null!;

        /// <summary>Per-wallet monotonic position in the chain (1, 2, 3...). Unique within a wallet.</summary>
        public long Sequence { get; set; }

        public LedgerDirection Direction { get; set; }
        public LedgerType Type { get; set; }

        /// <summary>Always positive. The sign comes from <see cref="Direction"/>.</summary>
        public decimal Amount { get; set; }

        public string Currency { get; set; } = "NGN";

        /// <summary>Our own operation reference (the tx_ref / withdrawal reference we generated).</summary>
        public string Reference { get; set; } = string.Empty;

        /// <summary>The idempotency key from the provider's perspective. Unique per provider.</summary>
        public string ProviderReference { get; set; } = string.Empty;

        public string Provider { get; set; } = "flutterwave";

        /// <summary>For a reversal: the Reference of the original hold it cancels.</summary>
        public string? RelatedReference { get; set; }

        public string? Narration { get; set; }

        // ----- mutable lifecycle (never affects balance) -----
        public LedgerOutcome Outcome { get; set; } = LedgerOutcome.Settled;
        public DateTime? SettledAt { get; set; }

        // ----- integrity (immutable) -----
        public string PreviousHash { get; set; } = string.Empty;
        public string EntryHash { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>The signed contribution of this posting to the wallet balance.</summary>
        public decimal SignedAmount => Direction == LedgerDirection.Credit ? Amount : -Amount;
    }
}
