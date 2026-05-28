namespace Lisah.API.Entities
{
    public class TransactionEntity
    {
        public int Id { get; set; }

        public int WalletId { get; set; }
        public WalletEntity Wallet { get; set; }

        public decimal Amount { get; set; }

        public string Type { get; set; }
        // Credit | Debit

        public string Reference { get; set; }

        public string Status { get; set; }
        // Pending | Success | Failed

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
