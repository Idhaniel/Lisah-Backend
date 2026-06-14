using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lisah.API.Data.Config
{
    public class LedgerEntryConfig : IEntityTypeConfiguration<LedgerEntryEntity>
    {
        public void Configure(EntityTypeBuilder<LedgerEntryEntity> builder)
        {
            builder.ToTable("Ledger");
            builder.HasKey(l => l.Id);

            builder.HasOne(l => l.Wallet)
                   .WithMany()
                   .HasForeignKey(l => l.WalletId)
                   .OnDelete(DeleteBehavior.Restrict); // never cascade-delete money records

            builder.Property(l => l.Amount).HasColumnType("decimal(18,2)");
            builder.Property(l => l.Currency).HasMaxLength(3);
            builder.Property(l => l.Direction).HasConversion<int>();
            builder.Property(l => l.Type).HasConversion<int>();
            builder.Property(l => l.Outcome).HasConversion<int>();
            builder.Property(l => l.Provider).HasMaxLength(40).IsRequired();
            builder.Property(l => l.PreviousHash).HasMaxLength(64);
            builder.Property(l => l.EntryHash).HasMaxLength(64);

            // These three are indexed (Reference) or part of a unique index (ProviderReference),
            // so they MUST be bounded — SQL Server can't index nvarchar(max).
            builder.Property(l => l.Reference).HasMaxLength(100).IsRequired();
            builder.Property(l => l.ProviderReference).HasMaxLength(100).IsRequired();
            builder.Property(l => l.RelatedReference).HasMaxLength(100);
            builder.Property(l => l.Narration).HasMaxLength(255);

            builder.Ignore(l => l.SignedAmount);

            // Idempotency guard: one external event posts at most once.
            builder.HasIndex(l => new { l.Provider, l.ProviderReference }).IsUnique();
            // Chain guard: per-wallet sequence is dense and unique.
            builder.HasIndex(l => new { l.WalletId, l.Sequence }).IsUnique();
            builder.HasIndex(l => l.Reference);
        }
    }
}
