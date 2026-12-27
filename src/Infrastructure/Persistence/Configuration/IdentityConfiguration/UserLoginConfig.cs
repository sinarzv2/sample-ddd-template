using Infrastructure.Identity.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configuration.IdentityConfiguration;

public class UserLoginConfig : IEntityTypeConfiguration<UserLoginRecord>
{
    public void Configure(EntityTypeBuilder<UserLoginRecord> builder)
    {

        builder.ToTable("UserLogins");
    }
}