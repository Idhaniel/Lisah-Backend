using Lisah.API.Entities;
using Lisah.API.Data.Config;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Data
{
    public class LisahDbContext(DbContextOptions<LisahDbContext> options) : DbContext(options)
    {
        public DbSet<UserEntity> Users { get; set; }
        public DbSet<RefreshTokenEntity> RefreshTokens { get; set; }
        public DbSet<EmailVerificationEntity> EmailVerifications { get; set; }
        public DbSet<PasswordResetTokenEntity> PasswordResetTokens { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new UserConfig());
        }
    }    
}
