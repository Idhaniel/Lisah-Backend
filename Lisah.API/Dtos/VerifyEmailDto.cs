using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Request body for confirming email ownership using the 6-digit OTP sent at signup.
    /// </summary>
    public class VerifyEmailDto
    {
        /// <summary>Email used during signup.</summary>
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Provide a valid email address.")]
        public string Email { get; set; }

        /// <summary>The 6-digit verification code sent to the user's email.</summary>
        /// <example>123456</example>
        [Required(ErrorMessage = "Verification code is required.")]
        [RegularExpression(@"^\d{6}$", ErrorMessage = "Code must be exactly 6 digits.")]
        public string Code { get; set; }
    }
}
