using Lisah.API.Entities;
using Lisah.API.Data.Config;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Data
{
    public class LisahDbContext(DbContextOptions<LisahDbContext> options) : DbContext(options)
    {
        public DbSet<UserEntity> Users { get; set; }
        public DbSet<OneTimeCode> OneTimeCodes { get; set; }
        public DbSet<RefreshTokenEntity> RefreshTokens { get; set; }
        public DbSet<WalletEntity> Wallets { get; set; }
        public DbSet<VirtualAccountEntity> VirtualAccounts { get; set; }
        public DbSet<TransactionEntity> Transactions { get; set; }
        public DbSet<WebhookEventEntity>  WebhookEvents { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new UserConfig());
        }
    }    
}
