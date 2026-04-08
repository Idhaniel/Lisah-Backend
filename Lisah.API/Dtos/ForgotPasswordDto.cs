using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    public class ForgotPasswordDto
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; }
    }
}
