using Application.Abstractions;
using Application.Abstractions.Messaging;
using Application.Registration;

namespace Application.Accounts.GetClaims;

public sealed class RequestPermissionLookup : IRequestPermissionLookup, IApplicationSelfAndInterfaceScopedService
{
    private readonly IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>> _claimsHandler;
    private readonly IEffectivePermissionCache? _cache;
    private readonly Dictionary<(Guid UserId, string ClaimType), Task<PermissionSnapshot?>> _lookups = new();

    public RequestPermissionLookup(IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>> claimsHandler,
        IEffectivePermissionCache? cache = null)
    {
        _claimsHandler = claimsHandler;
        _cache = cache;
    }

    public async Task<bool> HasPermissionAsync(Guid userId, string permission, bool allowCaching,
        CancellationToken cancellationToken)
    {
        var permissions = await GetAsync(userId, PermissionClaim.Type, allowCaching, cancellationToken);
        if (permissions?.IsExpired == true)
            permissions = await GetAsync(userId, PermissionClaim.Type, false, cancellationToken);

        return permissions?.Values.Contains(permission, StringComparer.Ordinal) == true;
    }

    public async Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType, bool allowCaching,
        CancellationToken cancellationToken)
    {
        if (!allowCaching || _cache is null)
            return await LoadFromDatabase(userId, claimType, cancellationToken);

        Task<PermissionSnapshot?> lookup;
        lock (_lookups)
        {
            var key = (userId, claimType);
            if (!_lookups.TryGetValue(key, out lookup!) ||
                (lookup.IsCompletedSuccessfully && lookup.Result?.IsExpired == true))
            {
                lookup = LoadCacheable(userId, claimType, cancellationToken);
                _lookups[key] = lookup;
            }
        }

        var snapshot = await lookup;
        return snapshot?.IsExpired == true
            ? await LoadFromDatabase(userId, claimType, cancellationToken)
            : snapshot;
    }

    private async Task<PermissionSnapshot?> LoadCacheable(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        var snapshot = await _cache!.GetAsync(userId, claimType, async token =>
        {
            var permissions = await LoadFromDatabase(userId, claimType, token);
            return permissions?.Values;
        }, cancellationToken);

        return snapshot ?? await LoadFromDatabase(userId, claimType, cancellationToken);
    }

    private async Task<PermissionSnapshot?> LoadFromDatabase(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        var permissions = await _claimsHandler.Handle(new GetClaimsByTypeQuery
        {
            Type = claimType,
            UserId = userId
        }, cancellationToken);

        return permissions.IsSuccess && permissions.Data is { } claims
            ? new PermissionSnapshot(claims.Select(claim => claim.ClaimValue).Distinct(StringComparer.Ordinal).ToArray())
            : null;
    }
}
