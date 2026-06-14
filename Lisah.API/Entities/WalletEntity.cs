using Lisah.API;
using Lisah.API.Entities;

namespace Lisah.API.Entities
{
    public class WalletEntity
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public UserEntity User { get; set; } = null!;

        public string Currency { get; set; } = "NGN";   // "NGN" | "USD"
        public WalletProvider Provider { get; set; }

        // Flutterwave PSA identifiers (null for USD / self-managed wallets)
        public string? AccountReference { get; set; }    // balances + withdrawals (debit_subaccount)
        public string? BarterId { get; set; }            // wallet-to-wallet funding target
        public string? Nuban { get; set; }               // static account customers transfer to
        public string? BankName { get; set; }
        public string? BankCode { get; set; }

        /// <summary>
        /// Cached spendable balance. THE INVARIANT: this always equals the signed sum of the wallet's
        /// ledger entries. It is only ever changed inside <c>WalletLedgerService</c>, atomically and in
        /// the same transaction as the posting that justifies the change. Never write it by hand.
        /// </summary>
        public decimal Balance { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}