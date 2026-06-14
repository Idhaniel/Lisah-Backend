using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Entities
{
    public class UserEntity
    {
        public int Id { get; set; }
        public string Username { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string Password { get; set; }

        [Required]
        public string Email { get; set; }
        public bool IsEmailVerified { get; set; }

        public string? PhoneNo { get; set; }
        public bool IsPhoneVerified { get; set; }

        //public bool IsVerified { get; set; }
        public bool IsKycVerified { get; set; }
        public string? BVN { get; set; }
        public string? BvnHash { get; set; }
        public string? FlutterwaveCustomerId { get; set; }
    }
}
