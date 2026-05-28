using System.ComponentModel.DataAnnotations;

namespace Lisah.API.Dtos.DojahKyc
{
    /// <summary>
    /// Request body for submitting KYC verification. Sent as <c>multipart/form-data</c>.
    /// </summary>
    public class KycSubmitDto
    {
        /// <summary>11-digit Nigerian Bank Verification Number.</summary>
        /// <example>22222222222</example>
        [Required(ErrorMessage = "BVN is required.")]
        [RegularExpression(@"^\d{11}$", ErrorMessage = "BVN must be exactly 11 digits.")]
        public string Bvn { get; set; }

        /// <summary>
        /// User's selfie as an uploaded image file. JPEG or PNG only. Maximum 5MB.
        /// </summary>
        [Required(ErrorMessage = "Selfie image is required.")]
        [AllowedImageTypes("image/jpeg", "image/jpg", "image/png",
            ErrorMessage = "Selfie must be a JPEG or PNG image.")]
        public IFormFile SelfieImage { get; set; }
    }

    /// <summary>
    /// Response returned after successful KYC submission.
    /// </summary>
    /// <param name="Token">New JWT access token with <c>is_kyc=true</c>. The frontend must replace the previously-stored token with this one.</param>
    /// <param name="FirstName">First name pulled from the BVN registry (source of truth).</param>
    /// <param name="LastName">Last name pulled from the BVN registry (source of truth).</param>
    /// <param name="KycVerified">Always true on a successful response.</param>
    public record KycResultDto(string Token, string FirstName, string LastName, bool KycVerified);

    /// <summary>
    /// Validates that an uploaded <see cref="IFormFile"/> has one of the allowed content types.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public sealed class AllowedImageTypesAttribute : ValidationAttribute
    {
        private readonly string[] _allowedContentTypes;

        public AllowedImageTypesAttribute(params string[] allowedContentTypes)
        {
            _allowedContentTypes = allowedContentTypes
                .Select(t => t.ToLowerInvariant())
                .ToArray();
        }

        protected override ValidationResult IsValid(object value, ValidationContext validationContext)
        {
            if (value is not IFormFile file) return ValidationResult.Success;
            if (string.IsNullOrEmpty(file.ContentType))
                return new ValidationResult(ErrorMessage ?? "File content type is missing.");

            return _allowedContentTypes.Contains(file.ContentType.ToLowerInvariant())
                ? ValidationResult.Success
                : new ValidationResult(ErrorMessage ?? "Unsupported file type.");
        }
    }
}
