using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lisah.API.Data.Config
{
    public sealed class CryptoTradeConfig : IEntityTypeConfiguration<CryptoTradeEntity>
    {
        public void Configure(EntityTypeBuilder<CryptoTradeEntity> builder)
        {
            builder.ToTable("CryptoTrades");
            builder.HasKey(t => t.Id);

            builder.Property(t => t.Side).HasConversion<int>();
            builder.Property(t => t.Status).HasConversion<int>();
            builder.Property(t => t.FromCurrency).HasMaxLength(12).IsRequired();
            builder.Property(t => t.ToCurrency).HasMaxLength(12).IsRequired();
            builder.Property(t => t.FiatAmount).HasColumnType("decimal(18,2)");
            builder.Property(t => t.CryptoAmount).HasColumnType("decimal(38,18)");
            builder.Property(t => t.FeeAmount).HasColumnType("decimal(38,18)");
            builder.Property(t => t.ConvertFromAmount).HasColumnType("decimal(38,18)"); // crypto needs more precision
            builder.Property(t => t.QuotedPrice).HasMaxLength(64);
            builder.Property(t => t.QuotationId).HasMaxLength(64).IsRequired();
            builder.Property(t => t.SwapId).HasMaxLength(64);
            builder.Property(t => t.Reference).HasMaxLength(80).IsRequired();

            // Idempotency: a given quotation/swap maps to exactly one trade row.
            builder.HasIndex(t => t.QuotationId).IsUnique();
            builder.HasIndex(t => t.SwapId).IsUnique(); // Postgres: NULLs are distinct in unique indexes, no filter needed
            builder.HasIndex(t => t.Reference).IsUnique();
            builder.HasIndex(t => t.UserId);
        }
    }
}
