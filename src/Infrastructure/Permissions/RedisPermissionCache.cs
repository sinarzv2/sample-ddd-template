using Common.Resources.Messages;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Resources;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Application.Abstractions;
using Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Infrastructure.Permissions;

public sealed class RedisPermissionCache : IEffectivePermissionCache, IAsyncDisposable
{
    internal const string MeterName = "Infrastructure.PermissionCache";
    private static readonly Meter CacheMeter = new(MeterName);
    private static readonly Histogram<double> WaitDuration = CacheMeter.CreateHistogram<double>("permission_cache.wait.duration", "ms");
    private static readonly Counter<long> Retries = CacheMeter.CreateCounter<long>("permission_cache.retries");
    private static readonly Counter<long> TimeoutFallbacks = CacheMeter.CreateCounter<long>("permission_cache.timeout_fallbacks");
    private static readonly Counter<long> SqlRefills = CacheMeter.CreateCounter<long>("permission_cache.sql_refills");
    private static readonly Counter<long> InvalidationFailures = CacheMeter.CreateCounter<long>("permission_cache.invalidation.failures");

    private static readonly string LookupScript = ReadScript("Infrastructure.Permissions.Scripts.Lookup.lua");
    private static readonly string PublishScript = ReadScript("Infrastructure.Permissions.Scripts.Publish.lua");

    private static string ReadScript(string resourceName)
    {
        using var stream = typeof(RedisPermissionCache).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new MissingManifestResourceException(string.Format(Diagnostics.PermissionCacheScriptMissing, resourceName));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private readonly Lazy<Task<ConnectionMultiplexer>> _connection;
    private readonly ILogger<RedisPermissionCache> _logger;
    private readonly PermissionCacheKeys _keys;
    private readonly long _ttlMs;
    private readonly long _leaseMs;
    private readonly int _minRetryDelayMs;
    private readonly int _maxRetryDelayMs;

    internal string Destination { get; }

    public RedisPermissionCache(ConfigurationOptions redis, string instance, string application,
        string environment, TimeSpan ttl, ILogger<RedisPermissionCache> logger)
        : this(redis, instance, application, environment, ttl, logger,
            PermissionCacheSettings.DefaultMinRetryDelayMilliseconds, PermissionCacheSettings.DefaultMaxRetryDelayMilliseconds)
    {
    }

    internal RedisPermissionCache(ConfigurationOptions redis, string instance, string application,
        string environment, TimeSpan ttl, ILogger<RedisPermissionCache> logger, int minRetryDelayMs, int maxRetryDelayMs)
    {
        if (ttl < TimeSpan.FromMilliseconds(1) || ttl > TimeSpan.FromSeconds(PermissionCacheSettings.MaxAbsoluteTtlSeconds))
            throw new ArgumentOutOfRangeException(nameof(ttl),
                string.Format(Diagnostics.PermissionCacheLifetimeOutOfRange, PermissionCacheSettings.MaxAbsoluteTtlSeconds));

        if (minRetryDelayMs <= 0 || maxRetryDelayMs < minRetryDelayMs)
            throw new ArgumentException(Diagnostics.PermissionCacheRetryDelaysInvalid);

        _connection = new(() => ConnectionMultiplexer.ConnectAsync(redis));
        _keys = new(instance, application, environment);
        Destination = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_keys.SharedGeneration.ToString())));
        _ttlMs = (long)ttl.TotalMilliseconds;
        _leaseMs = Math.Min(5000, _ttlMs);
        _minRetryDelayMs = minRetryDelayMs;
        _maxRetryDelayMs = maxRetryDelayMs;
        _logger = logger;
    }

    public async Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType,
        Func<CancellationToken, Task<string[]?>> load, CancellationToken cancellationToken)
    {
        var keys = _keys.ScriptKeys(userId, claimType);
        var wait = Stopwatch.StartNew();
        var budget = TimeSpan.FromMilliseconds(_leaseMs);
        var retryCeilingMs = Math.Min(2L * _minRetryDelayMs, _maxRetryDelayMs);
        var retry = false;
        var finalWait = false;

        try
        {
            var db = (await _connection.Value.WaitAsync(cancellationToken)).GetDatabase();
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (retry)
                    Retries.Add(1);
                retry = true;
                var started = Stopwatch.GetTimestamp();
                var result = (RedisResult[])(await db.ScriptEvaluateAsync(LookupScript, keys,
                    new RedisValue[] { Guid.NewGuid().ToString("N"), _leaseMs, 2 * _ttlMs }))!;
                switch ((string?)result[0])
                {
                    case "hit":
                        var values = JsonSerializer.Deserialize<string[]>((string)result[1]!)
                            ?? throw new JsonException(Diagnostics.CachedPermissionSetMissing);
                        return Unexpired(values, started, (long)result[2]);
                    case "load":
                        var owner = (string)result[1]!;
                        string[]? loaded = null;
                        long remaining;
                        try
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            SqlRefills.Add(1);
                            loaded = await load(cancellationToken);
                        }
                        finally
                        {
                            started = Stopwatch.GetTimestamp();
                            remaining = await Publish(db, keys, owner, loaded);
                        }

                        if (loaded is null || remaining < 0)
                            return null;
                        if (remaining > 0)
                            return Unexpired(loaded, started, remaining);
                        // A newer generation or a lost lease makes the SQL snapshot ineligible.
                        break;
                    default:
                        var remainingBudget = budget - wait.Elapsed;
                        if (remainingBudget < TimeSpan.FromMilliseconds(1))
                            break;

                        var lowerMs = Math.Max(_minRetryDelayMs, retryCeilingMs / 2);
                        var jitteredMs = Random.Shared.NextInt64(lowerMs, retryCeilingMs + 1);
                        var delay = TimeSpan.FromMilliseconds(jitteredMs);
                        finalWait = delay >= remainingBudget;
                        if (finalWait)
                            delay = remainingBudget;
                        var waitStarted = Stopwatch.GetTimestamp();
                        try
                        {
                            await Task.Delay(delay, cancellationToken);
                        }
                        finally
                        {
                            WaitDuration.Record(Stopwatch.GetElapsedTime(waitStarted).TotalMilliseconds);
                        }
                        retryCeilingMs = Math.Min(retryCeilingMs * 2, _maxRetryDelayMs);
                        break;
                }
            } while (!finalWait && budget - wait.Elapsed >= TimeSpan.FromMilliseconds(1));

            cancellationToken.ThrowIfCancellationRequested();
            TimeoutFallbacks.Add(1);
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException or JsonException)
        {
            _logger.LogWarning("Permission cache read failed ({ExceptionType}).", exception.GetType().Name);
        }

        return null;
    }

    private async Task<long> Publish(IDatabase db, RedisKey[] keys, string owner, string[]? loaded)
    {
        try
        {
            return (long)await db.ScriptEvaluateAsync(PublishScript, keys, new RedisValue[]
            {
                owner, loaded is null ? "" : JsonSerializer.Serialize(loaded), _ttlMs, _leaseMs
            });
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            _logger.LogWarning("Permission cache publication failed ({ExceptionType}).", exception.GetType().Name);
            return -1;
        }
    }

    private static PermissionSnapshot? Unexpired(string[] values, long started, long remainingMs)
    {
        var deadline = started + (long)(remainingMs * (Stopwatch.Frequency / 1000d));
        var snapshot = new PermissionSnapshot(values, deadline);
        return snapshot.IsExpired ? null : snapshot;
    }

    /// <summary>Invalidates effective permissions for known users after the writer confirms its SQL commit.</summary>
    /// <returns>Whether Redis acknowledged the invalidation, or there were no users to invalidate.</returns>
    public Task<bool> InvalidateUsersAfterCommitAsync(IReadOnlyCollection<Guid> userIds)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        return InvalidateAfterCommitAsync(false, userIds);
    }

    /// <summary>Invalidates effective permissions across this cache namespace after the writer confirms its SQL commit.</summary>
    /// <returns>Whether Redis acknowledged the invalidation.</returns>
    public Task<bool> InvalidateAllAfterCommitAsync() => InvalidateAfterCommitAsync(true, []);

    private async Task<bool> InvalidateAfterCommitAsync(bool allUsers, IReadOnlyCollection<Guid> userIds)
    {
        RedisKey[] keys = allUsers ? [_keys.SharedGeneration] : userIds.Distinct().Select(_keys.UserGeneration).ToArray();
        if (keys.Length == 0)
            return true;

        var scope = allUsers ? "all" : "users";
        try
        {
            var db = (await _connection.Value.ConfigureAwait(false)).GetDatabase();
            await db.KeyDeleteAsync(keys).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            InvalidationFailures.Add(1, new KeyValuePair<string, object?>("scope", scope));
            _logger.LogError("{Message}", string.Format(Diagnostics.PermissionCacheInvalidationFailed, scope, exception.GetType().Name));
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection.IsValueCreated)
        {
            try
            {
                (await _connection.Value).Dispose();
            }
            catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
            {
                // A failed connection attempt has no connection to dispose.
            }
        }
    }
}
