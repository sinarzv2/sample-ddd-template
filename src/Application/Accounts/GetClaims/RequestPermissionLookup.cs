using System.Diagnostics;
using System.Diagnostics.Metrics;
using Application.Abstractions;
using Application.Abstractions.Messaging;
using Application.Registration;

namespace Application.Accounts.GetClaims;

public sealed class RequestPermissionLookup : IRequestPermissionLookup, IApplicationSelfAndInterfaceScopedService
{
    public const string MeterName = "Application.PermissionLookup";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> SqlFallbacks = Meter.CreateCounter<long>("permission_cache.sql_fallbacks");
    private static readonly TimeSpan SqlReadBudget = TimeSpan.FromSeconds(5);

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
            permissions = await LoadFallback(userId, PermissionClaim.Type, cancellationToken);

        return permissions?.Values.Contains(permission, StringComparer.Ordinal) == true;
    }

    public async Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType, bool allowCaching,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!allowCaching || _cache is null)
            return await LoadDirect(userId, claimType, cancellationToken);

        Task<PermissionSnapshot?> lookup;
        var ownsLookup = false;
        lock (_lookups)
        {
            var key = (userId, claimType);
            if (!_lookups.TryGetValue(key, out lookup!) || lookup.IsCanceled || lookup.IsFaulted ||
                (lookup.IsCompletedSuccessfully && lookup.Result?.IsExpired == true))
            {
                ownsLookup = true;
                lookup = LoadCacheable(userId, claimType, cancellationToken);
                _lookups[key] = lookup;
            }
        }

        var snapshot = ownsLookup ? await lookup : await lookup.WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return snapshot?.IsExpired == true
            ? await LoadFallback(userId, claimType, cancellationToken)
            : snapshot;
    }

    private async Task<PermissionSnapshot?> LoadCacheable(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        var snapshot = await _cache!.GetAsync(userId, claimType, async token =>
        {
            var permissions = await LoadFromDatabase(userId, claimType, token);
            return permissions?.Values;
        }, cancellationToken);

        return snapshot ?? await LoadFallback(userId, claimType, cancellationToken);
    }

    private Task<PermissionSnapshot?> LoadFallback(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SqlFallbacks.Add(1);
        return LoadDirect(userId, claimType, cancellationToken);
    }

    private async Task<PermissionSnapshot?> LoadDirect(Guid userId, string claimType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var elapsed = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(SqlReadBudget);
        try
        {
            var snapshot = await LoadFromDatabase(userId, claimType, deadline.Token);
            return deadline.IsCancellationRequested || elapsed.Elapsed >= SqlReadBudget ? null : snapshot;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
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
