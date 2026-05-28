using Lisah.API;
using Lisah.API.Data;
using Lisah.API.Entities;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Services
{

    public class OtpService
    {
        private readonly LisahDbContext _dbContext;
        private static readonly TimeSpan DefaultValidity = TimeSpan.FromMinutes(10);

        public record CreateResult(bool Success, string? Code, string? Error);
        public record VerifyResult(bool Success, string? Error);

        public OtpService(LisahDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        // Generates a fresh code, invalidates prior active ones, enforces cooldown.
        public async Task<CreateResult> CreateAsync(
            int userId, OtpPurpose purpose, TimeSpan? validity = null, TimeSpan? cooldown = null)
        {
            cooldown ??= TimeSpan.FromMinutes(1);

            var existing = await _dbContext.OneTimeCodes
                .Where(c => c.UserId == userId && c.Purpose == purpose)
                .OrderByDescending(c => c.CreatedAt)
                .ToListAsync();

            var last = existing.FirstOrDefault();
            if (last is not null && last.CreatedAt > DateTime.UtcNow - cooldown.Value)
                return new(false, null, "Please wait before requesting another code.");

            foreach (var c in existing.Where(c => !c.IsUsed)) c.IsUsed = true;  // invalidate old

            var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString(); // note: upper bound is exclusive

            _dbContext.OneTimeCodes.Add(new OneTimeCode
            {
                UserId = userId,
                Purpose = purpose,
                CodeHash = BCrypt.Net.BCrypt.HashPassword(code),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.Add(validity ?? DefaultValidity),
            });
            await _dbContext.SaveChangesAsync();
            return new(true, code, null);
        }

        public async Task<VerifyResult> VerifyAsync(int userId, OtpPurpose purpose, string code)
        {
            var otp = await _dbContext.OneTimeCodes
                .Where(c => c.UserId == userId && c.Purpose == purpose
                            && !c.IsUsed && c.ExpiresAt > DateTime.UtcNow)
                .OrderByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync();

            if (otp is null) return new(false, "Invalid or expired code.");
            if (otp.IsLocked) return new(false, "Too many attempts. Please request a new code.");

            if (!BCrypt.Net.BCrypt.Verify(code, otp.CodeHash))
            {
                otp.AttemptCount++;
                if (otp.AttemptCount >= 5) otp.IsLocked = true;
                await _dbContext.SaveChangesAsync();
                return new(false, "Invalid code.");
            }

            otp.IsUsed = true;
            await _dbContext.SaveChangesAsync();
            return new(true, null);
        }
    }
}