using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Request body for setting a new password using the code from forgot-password.
    /// </summary>
    public class ResetPasswordDto
    {
        /// <summary>The 6-digit reset code sent to the user's email.</summary>
        /// <example>123456</example>
        [Required(ErrorMessage = "Reset code is required.")]
        [RegularExpression(@"^\d{6}$", ErrorMessage = "Code must be exactly 6 digits.")]
        public string Code { get; set; }

        /// <summary>Email associated with the account.</summary>
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Provide a valid email address.")]
        public string Email { get; set; }

        /// <summary>New account password. Same complexity rules as signup.</summary>
        [Required(ErrorMessage = "New password is required.")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
        [RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).+$",
            ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, and one number.")]
        public string NewPassword { get; set; }
    }
}
