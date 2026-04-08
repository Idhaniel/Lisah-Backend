using System.Security.Cryptography;
using System.Text;

namespace Lisah.API.Utilities
{
    public static class TokenHasher
    {
        public static string HashToken(string token)
        {
            using var sha256 = SHA256.Create();
            var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(token));
            return Convert.ToBase64String(bytes);
        }
    }
}
