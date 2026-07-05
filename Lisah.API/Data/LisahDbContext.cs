using Lisah.API.Entities;
using Lisah.API.Data.Config;
using Microsoft.EntityFrameworkCore;
using Lisah.API.Utilities;

namespace Lisah.API.Data
{
    public sealed class LisahDbContext(DbContextOptions<LisahDbContext> options, BvnProtector protector) : DbContext(options)
    {
        private readonly BvnProtector _protector = protector;
        public DbSet<UserEntity> Users { get; set; }
        public DbSet<OneTimeCode> OneTimeCodes { get; set; }
        public DbSet<RefreshTokenEntity> RefreshTokens { get; set; }
        public DbSet<WalletEntity> Wallets { get; set; }
        public DbSet<LedgerEntryEntity> Ledger { get; set;  }
        public DbSet<QuidaxAccountEntity> QuidaxAccounts { get; set; }
        public DbSet<CryptoTradeEntity> CryptoTrades { get; set; }
        public DbSet<CryptoOrderEntity> CryptoOrders { get; set; }
        public DbSet<AssetLockEntity> AssetLocks { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new UserConfig(_protector));
            modelBuilder.ApplyConfiguration(new WalletConfig());
            modelBuilder.ApplyConfiguration(new LedgerEntryConfig());
            modelBuilder.ApplyConfiguration(new QuidaxAccountConfig());
            modelBuilder.ApplyConfiguration(new CryptoTradeConfig());
            modelBuilder.ApplyConfiguration(new CryptoOrderConfig());
            modelBuilder.ApplyConfiguration(new AssetLockConfig());
        }
    }    
}
