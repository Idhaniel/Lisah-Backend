using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Request body for creating a new user account.
    /// </summary>
    public class SignUpDto
    {
        /// <summary>
        /// Unique display name. 3–30 characters: letters, numbers, and underscores only.
        /// </summary>
        /// <example>jdoe</example>
        [Required(ErrorMessage = "Username is required.")]
        [StringLength(30, MinimumLength = 3, ErrorMessage = "Username must be between 3 and 30 characters.")]
        [RegularExpression(@"^[a-zA-Z0-9_]+$", ErrorMessage = "Username can only contain letters, numbers, and underscores.")]
        public string Username { get; set; }

        /// <summary>
        /// User's email address. Must be a valid format.
        /// </summary>
        /// <example>user@example.com</example>
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Provide a valid email address.")]
        public string Email { get; set; }

        /// <summary>
        /// Account password. At least 8 characters with one uppercase letter, one lowercase letter, and one digit.
        /// </summary>
        /// <example>Passw0rd!</example>
        [Required(ErrorMessage = "Password is required.")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
        [RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).+$",
            ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, and one number.")]
        public string Password { get; set; }
    }
}
