using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Request body for signing in to an existing account.
    /// </summary>
    public class SignInDto
    {
        /// <summary>Email used during registration.</summary>
        /// <example>user@example.com</example>
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Provide a valid email address.")]
        public string Email { get; set; }

        /// <summary>Account password.</summary>
        [Required(ErrorMessage = "Password is required.")]
        public string Password { get; set; }
    }
}
