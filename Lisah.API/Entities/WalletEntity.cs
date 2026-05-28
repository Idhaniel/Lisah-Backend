namespace Lisah.API.Entities
{
    public class WalletEntity
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public UserEntity User { get; set; }

        public decimal Balance { get; set; } = 0;

        public string Currency { get; set; } = "NGN";

        public string Status { get; set; } = "Active";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
