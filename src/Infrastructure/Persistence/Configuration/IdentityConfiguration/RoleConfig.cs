using Infrastructure.Identity.Persistence;
using Domain.SharedKernel.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configuration.IdentityConfiguration;

public class RoleConfig : IEntityTypeConfiguration<IdentityRoleRecord>
{
    public void Configure(EntityTypeBuilder<IdentityRoleRecord> builder)
    {
        builder.Property(p => p.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        builder.Property(p => p.Name).IsRequired().HasMaxLength(Name.MaxLength);
        builder.ToTable("Roles");

    }
}