namespace Lisah.API
{
    public enum OtpPurpose
    {
        EmailVerification,
        PasswordReset,
        PhoneVerification
    }

    public enum LedgerPostStatus
    {
        /// <summary>The posting was written and the balance moved.</summary>
        Applied,
        /// <summary>This exact posting already existed; nothing changed (safe retry).</summary>
        DuplicateIgnored,
        /// <summary>A debit was refused because the wallet lacked the funds.</summary>
        InsufficientFunds
    }

    public enum LedgerDirection
    {
        Credit = 1,
        Debit = 2
    }

    public enum LedgerType
    {
        Deposit = 1,           // money in (card or bank transfer), credit
        WithdrawalHold = 2,    // money reserved for an outgoing transfer, debit
        WithdrawalReversal = 3, // a failed withdrawal returning funds, credit
        CryptoBuyHold = 4,
        CryptoSellCredit = 5,

        /// <summary>NGN reserved when an order-book BUY order (limit or market) is placed. Debit.</summary>
        CryptoOrderBuyHold = 6,

        /// <summary>NGN proceeds credited when an order-book SELL order fills. Credit.</summary>
        CryptoOrderSellCredit = 7,

        /// <summary>
        /// Partial refund of an order hold: a buy filled for less than we reserved (better price,
        /// partial fill before cancel). Credit, linked to the hold via RelatedReference.
        /// </summary>
        CryptoOrderRefund = 8
    }

    /// <summary>
    /// Lifecycle marker for a posting. This is the ONLY part of a ledger entry that may change
    /// after creation, and it never affects the balance (the balance is the signed sum of Amounts).
    /// A withdrawal hold starts Pending and becomes Settled (transfer succeeded) or Reversed
    /// (transfer failed → a separate reversal credit is posted). Credits are Settled on creation.
    /// </summary>
    public enum LedgerOutcome
    {
        Pending = 1,
        Settled = 2,
        Reversed = 3
    }

    public enum WalletProvider
    {
        /// <summary>NGN wallet whose funds are custodied in a Flutterwave Payout Subaccount.</summary>
        FlutterwavePsa = 1,

        /// <summary>USD wallet held in your main Flutterwave balance; balance tracked entirely by your ledger.</summary>
        SelfManaged = 2
    }

    public enum CryptoTradeSide
    {
        Buy = 1,     // fiat -> crypto (executes on the master; NGN leg + treasury involved)
        Sell = 2,    // crypto -> fiat (executes on the sub; proceeds swept + credited)
        Convert = 3  // crypto -> crypto (executes entirely inside the sub; no fiat, no ledger, no treasury)
    }

    public enum CryptoTradeStatus
    {
        QuoteCreated = 1, // quotation generated, not yet confirmed
        Confirmed = 2,    // user confirmed; swap enqueued at Quidax (status "initiated")
        Completed = 3,    // swap.completed webhook received
        Failed = 4        // swap.failed webhook received (and NGN hold reversed for buys)
    }

    /// <summary>Order-book order type (Quidax `ord_type`).</summary>
    public enum CryptoOrderType
    {
        Limit = 1,
        Market = 2
    }

    /// <summary>Lifecycle of an order-book order. Mirrors Quidax statuses: wait / done / cancel.</summary>
    public enum CryptoOrderStatus
    {
        /// <summary>Placed on the Quidax order book, waiting to match (Quidax "wait").</summary>
        Open = 1,
        /// <summary>Fully matched (Quidax "done"). Buy hold settled / sell proceeds credited.</summary>
        Done = 2,
        /// <summary>Cancelled (Quidax "cancel"). Unfilled portion of a buy hold refunded.</summary>
        Cancelled = 3,
        /// <summary>Quidax rejected the order at submission. Any hold was reversed.</summary>
        Rejected = 4
    }

    /// <summary>
    /// What kind of asset a lock applies to. Designed to grow: when NG/US stocks land,
    /// the same lock table and service work unchanged — only a new provider integration is added.
    /// </summary>
    public enum AssetType
    {
        Crypto = 1,
        NgStock = 2,
        UsStock = 3
    }

    public enum AssetLockStatus
    {
        /// <summary>Quantity is locked. It is excluded from "available to sell/withdraw" while UnlockAt is in the future.</summary>
        Active = 1,
        /// <summary>Lock matured (or was administratively released) and is now inert.</summary>
        Released = 2
    }

    /// <summary>Where a lock came from — an instant swap buy, an order-book buy, or created manually by the user.</summary>
    public enum AssetLockSource
    {
        CryptoSwap = 1,
        CryptoOrder = 2,
        Manual = 3
    }
}
