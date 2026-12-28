using Application.Accounts.GetClaims;
using Application.Abstractions;
using Infrastructure.Persistence;
using Infrastructure.Registration;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Permissions;

internal sealed class PermissionReader : IPermissionReader, IScopedService
{
    private readonly ApplicationDbContext _context;

    public PermissionReader(ApplicationDbContext context) => _context = context;

    public Task<List<ClaimDto>> ReadAsync(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        var userClaims = _context.UserClaims
            .Where(claim => claim.UserId == userId && claim.ClaimType == claimType)
            .Select(claim => new { claim.ClaimType, claim.ClaimValue });

        var roleClaims = from userRole in _context.UserRoles
            join roleClaim in _context.RoleClaims on userRole.RoleId equals roleClaim.RoleId
            where userRole.UserId == userId && roleClaim.ClaimType == claimType
            select new
            {
                roleClaim.ClaimType,
                roleClaim.ClaimValue
            };

        return userClaims.Union(roleClaims)
            .TagWith("Effective permissions")
            .Select(claim => new ClaimDto
            {
                ClaimType = claim.ClaimType!,
                ClaimValue = claim.ClaimValue!
            })
            .ToListAsync(cancellationToken);
    }
}
