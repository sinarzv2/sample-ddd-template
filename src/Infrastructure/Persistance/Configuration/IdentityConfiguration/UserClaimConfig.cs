using Infrastructure.Identity.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistance.Configuration.IdentityConfiguration;

public class UserClaimConfig : IEntityTypeConfiguration<UserClaimRecord>
{
    public void Configure(EntityTypeBuilder<UserClaimRecord> builder)
    {
        builder.Property(p => p.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        builder.HasIndex(p => new { p.ClaimType, p.ClaimValue }).IsUnique();
        builder.ToTable("UserClaims");
    }
}