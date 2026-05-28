using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Request body for resending the email verification OTP.
    /// </summary>
    public class ResendVerificationDto
    {
        /// <summary>Email associated with the unverified account.</summary>
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Provide a valid email address.")]
        public string Email { get; set; }
    }
}
