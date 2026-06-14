using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lisah.API.Data.Config
{
    public class WalletConfig : IEntityTypeConfiguration<WalletEntity>
    {
        public void Configure(EntityTypeBuilder<WalletEntity> builder)
        {
            builder.ToTable("Wallets");
            builder.HasKey(w => w.Id);

            builder.HasOne(w => w.User)
                   .WithMany()
                   .HasForeignKey(w => w.UserId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(w => new { w.UserId, w.Currency }).IsUnique();

            builder.Property(w => w.Currency).HasMaxLength(3).IsRequired();
            builder.Property(w => w.Provider).HasConversion<int>();
            builder.Property(w => w.Balance).HasColumnType("decimal(18,2)");

            builder.Property(w => w.AccountReference).HasMaxLength(100);
            builder.Property(w => w.BarterId).HasMaxLength(100);
            builder.Property(w => w.Nuban).HasMaxLength(20);
            builder.Property(w => w.BankName).HasMaxLength(100);
            builder.Property(w => w.BankCode).HasMaxLength(20);

            builder.HasIndex(w => w.AccountReference)
                   .IsUnique()
                   .HasFilter("[AccountReference] IS NOT NULL"); // SQL Server filtered index

            builder.HasIndex(w => w.Nuban)
                   .IsUnique()
                   .HasFilter("[Nuban] IS NOT NULL"); // webhook funding lookups hit this
        }
    }
}