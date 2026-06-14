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
        CryptoSellCredit = 5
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
        Buy = 1,   // fiat -> crypto
        Sell = 2   // crypto -> fiat
    }

    public enum CryptoTradeStatus
    {
        QuoteCreated = 1, // quotation generated, not yet confirmed
        Confirmed = 2,    // user confirmed; swap enqueued at Quidax (status "initiated")
        Completed = 3,    // swap.completed webhook received
        Failed = 4        // swap.failed webhook received (and NGN hold reversed for buys)
    }
}
