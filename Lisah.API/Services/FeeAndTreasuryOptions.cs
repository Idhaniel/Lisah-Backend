namespace Lisah.API.Services
{
    /// <summary>
    /// Platform fee percentages, all defaulting to 0 (inert until you decide pricing). Where each
    /// fee's revenue physically lands is deliberate:
    ///  - Buy fees stay in the FLW MERCHANT wallet (the PSA→merchant move brings the gross; the
    ///    Quidax master only spends the net).
    ///  - Sell fees stay in the QUIDAX MASTER (gross proceeds are swept in; the user is paid net)
    ///    — meaning sell fees automatically replenish your NGN float.
    ///  - Convert fees are collected in the FROM coin, swept sub→master at settlement.
    /// </summary>
    public sealed class FeeOptions
    {
        public const string SectionName = "Fees";

        /// <summary>Percent taken out of the NGN a user spends on a buy (swap or order). E.g. 1.5 = 1.5%.</summary>
        public decimal BuyPercent { get; init; } = 0m;

        /// <summary>Percent taken off the NGN proceeds of a sell (swap or order), applied to the ACTUAL executed amount.</summary>
        public decimal SellPercent { get; init; } = 0m;

        /// <summary>Percent taken out of the from-amount of a crypto→crypto convert, denominated in the from coin.</summary>
        public decimal ConvertPercent { get; init; } = 0m;
    }

    /// <summary>
    /// Float management between the FLW merchant wallet and the Quidax master NGN wallet.
    /// The funding bank details are the NGN deposit account Quidax gives YOUR master account
    /// (dashboard → NGN wallet → deposit via bank transfer). A rebalance is a real interbank
    /// transfer: it takes minutes, which is exactly why it's a background/guard mechanism and
    /// never inline in a user's trade.
    /// </summary>
    public sealed class TreasuryOptions
    {
        public const string SectionName = "Treasury";

        /// <summary>Bank code of the Quidax master NGN deposit account (from your Quidax dashboard).</summary>
        public string QuidaxFundingBankCode { get; init; } = string.Empty;

        /// <summary>Account number of the Quidax master NGN deposit account.</summary>
        public string QuidaxFundingAccountNumber { get; init; } = string.Empty;

        /// <summary>
        /// When a buy finds the Quidax float short, automatically fire a FLW→Quidax rebalance
        /// (bounded by the cooldown) instead of only logging. Off by default — turn it on once
        /// you've verified the funding account details with a manual rebalance.
        /// </summary>
        public bool AutoRebalance { get; init; } = false;

        /// <summary>Minimum minutes between automatic rebalances, so a burst of buys can't spam bank transfers.</summary>
        public int AutoRebalanceCooldownMinutes { get; init; } = 15;

        /// <summary>Floor for any auto-rebalance amount (NGN) — small top-ups waste transfer fees.</summary>
        public decimal MinRebalanceAmount { get; init; } = 50_000m;

        /// <summary>
        /// DEV/SANDBOX ONLY: skip the master-float check on buys. Useful before you've funded the
        /// Quidax (sandbox) master NGN wallet — the buy proceeds to Quidax, which will still reject
        /// it itself if there's genuinely no balance, and the failure path reverses cleanly.
        /// Never enable in production: the guard exists to stop trades BEFORE money moves.
        /// </summary>
        public bool SkipFloatCheck { get; init; } = false;
    }
}
