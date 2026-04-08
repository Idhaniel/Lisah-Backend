using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// DTO for user sign-in request.
    /// </summary>
    public class SignInDto
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; }

        /// <summary>
        /// User's account password.
        /// </summary>
        [Required]
        public string Password { get; set; }
    }
}
