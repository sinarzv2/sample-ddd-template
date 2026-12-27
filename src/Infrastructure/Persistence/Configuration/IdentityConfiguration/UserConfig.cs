using Domain.Aggregates.Identity.ValueObjects;
using Domain.SharedKernel.Enumerations;
using Domain.SharedKernel.ValueObjects;
using Infrastructure.Identity.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configuration.IdentityConfiguration;

internal sealed class UserConfig : IEntityTypeConfiguration<IdentityUserRecord>
{
    public void Configure(EntityTypeBuilder<IdentityUserRecord> builder)
    {
        builder.ToTable("Users");
        builder.Property(user => user.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        builder.Property(user => user.UserName).IsRequired().HasMaxLength(Username.MaxLength);
        builder.Property(user => user.PasswordHash).IsRequired().HasMaxLength(500);
        builder.Property(user => user.FirstName).IsRequired().HasMaxLength(FirstName.MaxLength);
        builder.Property(user => user.LastName).IsRequired().HasMaxLength(LastName.MaxLength);
        builder.HasOne<Gender>().WithMany().HasForeignKey(user => user.GenderId).IsRequired();
        builder.Property(user => user.RefreshTokenDigest).IsUnicode(false).HasMaxLength(RefreshToken.DigestLength);
    }
}
