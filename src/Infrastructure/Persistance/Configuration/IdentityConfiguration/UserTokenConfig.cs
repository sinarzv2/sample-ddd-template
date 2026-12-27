using Infrastructure.Identity.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistance.Configuration.IdentityConfiguration;

public class UserTokenConfig : IEntityTypeConfiguration<UserTokenRecord>
{
    public void Configure(EntityTypeBuilder<UserTokenRecord> builder)
    {
        builder.ToTable("UserTokens");
    }
}