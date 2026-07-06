using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lisah.API.Data.Config
{
    public sealed class CryptoOrderConfig : IEntityTypeConfiguration<CryptoOrderEntity>
    {
        public void Configure(EntityTypeBuilder<CryptoOrderEntity> builder)
        {
            builder.ToTable("CryptoOrders");
            builder.HasKey(o => o.Id);

            builder.Property(o => o.Side).HasConversion<int>();
            builder.Property(o => o.OrderType).HasConversion<int>();
            builder.Property(o => o.Status).HasConversion<int>();

            builder.Property(o => o.Market).HasMaxLength(20).IsRequired();
            builder.Property(o => o.BaseUnit).HasMaxLength(12).IsRequired();
            builder.Property(o => o.QuoteUnit).HasMaxLength(12).IsRequired();
            builder.Property(o => o.QuidaxUserId).HasMaxLength(64).IsRequired();

            builder.Property(o => o.Price).HasColumnType("decimal(38,18)");
            builder.Property(o => o.Volume).HasColumnType("decimal(38,18)");
            builder.Property(o => o.ExecutedVolume).HasColumnType("decimal(38,18)");
            builder.Property(o => o.AvgPrice).HasColumnType("decimal(38,18)");
            builder.Property(o => o.FiatHold).HasColumnType("decimal(18,2)");
            builder.Property(o => o.FeeAmount).HasColumnType("decimal(18,2)");

            builder.Property(o => o.OrderId).HasMaxLength(64);
            builder.Property(o => o.Reference).HasMaxLength(80).IsRequired();

            // Idempotency: one row per Quidax order, one row per reference.
            // NOTE (Postgres): unique indexes treat NULLs as distinct, so no filter is needed for OrderId.
            builder.HasIndex(o => o.OrderId).IsUnique();
            builder.HasIndex(o => o.Reference).IsUnique();
            builder.HasIndex(o => o.UserId);
        }
    }
}
