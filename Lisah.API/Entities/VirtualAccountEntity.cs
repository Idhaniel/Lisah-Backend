namespace Lisah.API.Entities
{
    public class VirtualAccountEntity
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public UserEntity User { get; set; }

        // Fields from Flutterwave's virtual_account schema
        public string FlutterwaveId { get; set; }       // flutterwave id of the virtual account
        public string AccountNumber { get; set; }
        public string AccountBankName { get; set; }
        public string Status { get; set; }              // "active" | "inactive"
        public string Reference { get; set; }           // your tx ref
        public string? CustomerReference { get; set; }  // ref customer sends as narration
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
