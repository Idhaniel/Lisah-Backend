using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lisah.API.Data.Config
{
    public sealed class AssetLockConfig : IEntityTypeConfiguration<AssetLockEntity>
    {
        public void Configure(EntityTypeBuilder<AssetLockEntity> builder)
        {
            builder.ToTable("AssetLocks");
            builder.HasKey(l => l.Id);

            builder.Property(l => l.AssetType).HasConversion<int>();
            builder.Property(l => l.Source).HasConversion<int>();
            builder.Property(l => l.Status).HasConversion<int>();

            builder.Property(l => l.Symbol).HasMaxLength(20).IsRequired();
            builder.Property(l => l.Provider).HasMaxLength(40).IsRequired();
            builder.Property(l => l.SourceReference).HasMaxLength(100);
            builder.Property(l => l.IdempotencyKey).HasMaxLength(120);
            builder.Property(l => l.Note).HasMaxLength(255);

            builder.Property(l => l.Quantity).HasColumnType("decimal(38,18)");

            // The hot query: sum of active locked quantity per user+asset.
            builder.HasIndex(l => new { l.UserId, l.AssetType, l.Symbol, l.Status });

            // Idempotency: a completion webhook creates at most one lock per source.
            // (Postgres unique indexes treat NULLs as distinct — manual locks all have a NULL key.)
            builder.HasIndex(l => l.IdempotencyKey).IsUnique();
        }
    }
}
