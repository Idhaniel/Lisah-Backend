using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    public class VerifyEmailDto
    {
        [EmailAddress(ErrorMessage = "Provide a valid email")]
        [Required(ErrorMessage = "Provide an email")]
        public string Email { get; set; }

        [Required(ErrorMessage = "Enter verification code")]
        public string Code { get; set; }
    }
}
