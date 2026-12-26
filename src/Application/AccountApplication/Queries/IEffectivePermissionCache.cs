using System.Diagnostics;

namespace Application.AccountApplication.Queries;

public interface IEffectivePermissionCache
{
    Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType,
        Func<CancellationToken, Task<string[]?>> load, CancellationToken cancellationToken);
}

public sealed record PermissionSnapshot(string[] Values, long? ExpiresAt = null)
{
    public bool IsExpired => ExpiresAt is { } deadline && Stopwatch.GetTimestamp() >= deadline;
}
