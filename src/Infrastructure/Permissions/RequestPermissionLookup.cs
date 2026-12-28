using Application.Abstractions;
using Infrastructure.Registration;
using ApplicationLookup = Application.Accounts.GetClaims.RequestPermissionLookup;

namespace Infrastructure.Permissions;

// Keep the existing Infrastructure entry point for callers of the legacy lookup API.
public sealed class RequestPermissionLookup : IPermissionLookupScopedService
{
    private readonly ApplicationLookup _lookup;

    public RequestPermissionLookup(ApplicationLookup lookup) => _lookup = lookup;

    public Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType, bool allowCaching,
        CancellationToken cancellationToken) => _lookup.GetAsync(userId, claimType, allowCaching, cancellationToken);
}
