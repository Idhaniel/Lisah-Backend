using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Request body for initiating a password reset. A 6-digit code will be emailed if the account exists.
    /// </summary>
    public class ForgotPasswordDto
    {
        /// <summary>Email associated with the account.</summary>
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Provide a valid email address.")]
        public string Email { get; set; }
    }
}
