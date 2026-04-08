using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Entities
{
    public class UserEntity
    {
        public int Id { get; set; }

        [Required]
        public string FirstName { get; set; }

        [Required]
        public string LastName { get; set; }
        public string Password { get; set; }
        public string Email { get; set; }
        public bool IsVerified { get; set; }
    }
}
