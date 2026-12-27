using Application.Abstractions;
using Application.AccountApplication.Dtos;
using Domain.Aggregates.Identity;
using Domain.IRepository;
using Infrastructure.Core;
using Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repository;

public class UserClaimRepository : Repository<UserClaim>, IUserClaimRepository, IPermissionReader
{
    public UserClaimRepository(ApplicationDbContext dbContext) : base(dbContext)
    {
    }

    async Task<List<ClaimDto>> IPermissionReader.ReadAsync(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        var claims = await GetClaimsByType(userId, claimType, cancellationToken);
        return claims.Select(claim => new ClaimDto
        {
            Id = claim.Id,
            ClaimType = claim.ClaimType!,
            ClaimValue = claim.ClaimValue!
        }).ToList();
    }

    public Task<List<UserClaim>> GetClaimsByType(Guid userId, string type, CancellationToken cancellationToken = default)
    {
        var userClaims = DbContext.UserClaims.Where(d => d.UserId == userId && d.ClaimType == type).Select(s => new
        {
            Type = s.ClaimType,
            Value = s.ClaimValue
        });

        var roleClaims = from userRole in DbContext.UserRoles
            join roleClaim in DbContext.RoleClaims on userRole.RoleId equals roleClaim.RoleId
            where userRole.UserId == userId && roleClaim.ClaimType == type
            select new
            {
                Type = roleClaim.ClaimType,
                Value = roleClaim.ClaimValue
            };
        return userClaims.Union(roleClaims).TagWith("Effective permissions").Select(s => new UserClaim()
        {
            ClaimType = s.Type,
            ClaimValue = s.Value
        }).ToListAsync(cancellationToken);
    }
}
