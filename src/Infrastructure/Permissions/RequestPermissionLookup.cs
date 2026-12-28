using Application.Abstractions;
using Infrastructure.Registration;
using MediatR;
using ApplicationLookup = Application.Accounts.GetClaims.RequestPermissionLookup;

namespace Infrastructure.Permissions;

// Keep the existing Infrastructure entry point for callers of the legacy lookup API.
public sealed class RequestPermissionLookup : IPermissionCacheScopedService
{
    private readonly ApplicationLookup _lookup;

    public RequestPermissionLookup(IMediator mediator, IEffectivePermissionCache? cache = null)
    {
        _lookup = new ApplicationLookup(mediator, cache);
    }

    public Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType, bool allowCaching,
        CancellationToken cancellationToken) => _lookup.GetAsync(userId, claimType, allowCaching, cancellationToken);
}
