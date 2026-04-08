using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    public class ResendVerificationDto
    {
        [EmailAddress]
        [Required]
        public string Email { get; set; }
    }
}
