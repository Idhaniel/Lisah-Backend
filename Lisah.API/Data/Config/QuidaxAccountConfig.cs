using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lisah.API.Data.Config
{
    public sealed class QuidaxAccountConfig : IEntityTypeConfiguration<QuidaxAccountEntity>
    {
        public void Configure(EntityTypeBuilder<QuidaxAccountEntity> builder)
        {
            builder.ToTable("QuidaxAccounts");
            builder.HasKey(a => a.Id);

            builder.Property(a => a.QuidaxUserId).HasMaxLength(64).IsRequired();
            builder.Property(a => a.Sn).HasMaxLength(64);

            // One Quidax sub-account per Lisah user.
            builder.HasIndex(a => a.UserId).IsUnique();
            builder.HasIndex(a => a.QuidaxUserId).IsUnique();
        }
    }
}
