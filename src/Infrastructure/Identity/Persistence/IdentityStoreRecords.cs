using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity.Persistence;

internal interface IAuditedIdentityRecord
{
}

public sealed class UserClaimRecord : IdentityUserClaim<Guid>, IAuditedIdentityRecord
{
    public new Guid Id { get; set; }
}

public sealed class RoleClaimRecord : IdentityRoleClaim<Guid>, IAuditedIdentityRecord
{
    public new Guid Id { get; set; }
}

public sealed class UserLoginRecord : IdentityUserLogin<Guid>, IAuditedIdentityRecord
{
}

public sealed class UserRoleRecord : IdentityUserRole<Guid>, IAuditedIdentityRecord
{
}

public sealed class UserTokenRecord : IdentityUserToken<Guid>, IAuditedIdentityRecord
{
}
