using Microsoft.AspNetCore.Identity;

namespace Lisah.API.Services
{
    public class PasswordHandlerService
    {
        private PasswordHasher<object> hasher = new();

        public string HashPassword(string password)
        {
            return hasher.HashPassword(null, password);
        }

        public bool VerifyPassword(string hashedPassword, string providedPassword)
        {
            var result = hasher.VerifyHashedPassword(null, hashedPassword, providedPassword);
            return result == PasswordVerificationResult.Success;
        }
    }
}
