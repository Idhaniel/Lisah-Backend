using System.Security.Cryptography;
using System.Text;

namespace Lisah.API.Utilities
{
    public sealed class BvnProtector
    {
        private readonly byte[] _key; // 32 bytes, AES-256
        private readonly IConfiguration _config;

        public BvnProtector(IConfiguration config)
        {
            _config = config;
            var b64 = config["Crypto:BvnKey"] ?? throw new InvalidOperationException("Crypto:BvnKey not configured");
            _key = Convert.FromBase64String(b64);
            if (_key.Length != 32) throw new InvalidOperationException("BVN key must be 32 bytes");
        }

        public string? Encrypt(string? plaintext)
        {
            if (string.IsNullOrWhiteSpace(plaintext))
            {
                return plaintext;
            }
            var iv = RandomNumberGenerator.GetBytes(12);
            var pt = Encoding.UTF8.GetBytes(plaintext);
            var ct = new byte[pt.Length];
            var tag = new byte[16];
            using var gcm = new AesGcm(_key, 16);
            gcm.Encrypt(iv, pt, ct, tag);
            var blob = new byte[12 + 16 + ct.Length];
            Buffer.BlockCopy(iv, 0, blob, 0, 12);
            Buffer.BlockCopy(tag, 0, blob, 12, 16);
            Buffer.BlockCopy(ct, 0, blob, 28, ct.Length);
            return Convert.ToBase64String(blob);
        }

        public string? Decrypt(string? stored)
        {
            if (string.IsNullOrEmpty(stored))
            {
                return stored;
            }
            var blob = Convert.FromBase64String(stored);
            var iv = blob[..12];
            var tag = blob[12..28];
            var ct = blob[28..];
            var pt = new byte[ct.Length];
            using var gcm = new AesGcm(_key, 16);
            gcm.Decrypt(iv, ct, tag, pt);
            return Encoding.UTF8.GetString(pt);
        }

        public string Hash(string bvn)
        {
            byte[] _key = Convert.FromBase64String(_config["Crypto:BvnHmacKey"] ?? throw new InvalidOperationException("Crypto:BvnHmacKey not configured"));
            using var hmac = new System.Security.Cryptography.HMACSHA256(_key);
            var bytes = hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(bvn));
            return Convert.ToHexString(bytes); // store this
        }
    }
}
