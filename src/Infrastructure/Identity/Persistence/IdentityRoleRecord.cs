using Domain.Aggregates.Identity;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity.Persistence;

public sealed class IdentityRoleRecord : IdentityRole<Guid>, IAuditedIdentityRecord
{
    public static IdentityRoleRecord FromDomain(Role role) => new()
    {
        Id = role.Id,
        Name = role.Name
    };
}
