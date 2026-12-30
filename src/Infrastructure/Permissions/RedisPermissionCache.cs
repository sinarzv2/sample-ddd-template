using Common.Resources.Messages;
using System.Diagnostics;
using System.Diagnostics.Metrics;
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

    // Missing generation keys get a fresh value so eviction or a manual DEL cannot reuse an old version.
    // All keys share a Redis hash slot so lookup, lease acquisition and publication are atomic.
    private const string LookupScript = """
        local shared = redis.call('GET', KEYS[1])
        if not shared then
            shared = ARGV[1]
            redis.call('SET', KEYS[1], shared)
        end
        local user = redis.call('GET', KEYS[2])
        if not user then
            user = ARGV[1]
            redis.call('SET', KEYS[2], user, 'PX', ARGV[3])
        end
        local version = shared .. user
        local entry = redis.call('GET', KEYS[3])
        if entry and string.sub(entry, 1, 64) == version then
            local remaining = redis.call('PTTL', KEYS[3])
            if remaining > 0 then return { 'hit', string.sub(entry, 65), remaining } end
        end
        local lease = redis.call('GET', KEYS[4])
        if lease and string.sub(lease, 1, 64) == version then return { 'wait' } end
        local owner = version .. ARGV[1]
        redis.call('SET', KEYS[4], owner, 'PX', ARGV[2])
        return { 'load', owner }
        """;

    private const string PublishScript = """
        if redis.call('GET', KEYS[4]) ~= ARGV[1] then return 0 end
        local leaseRemaining = redis.call('PTTL', KEYS[4])
        redis.call('DEL', KEYS[4])
        if ARGV[2] == '' then return 0 end
        local shared = redis.call('GET', KEYS[1])
        local user = redis.call('GET', KEYS[2])
        if not shared or not user or shared .. user ~= string.sub(ARGV[1], 1, 64) then return 0 end
        -- Charge the time spent loading against the absolute lifetime.
        local remaining = tonumber(ARGV[3]) - tonumber(ARGV[4]) + leaseRemaining
        if remaining <= 0 then return 0 end
        redis.call('SET', KEYS[3], shared .. user .. ARGV[2], 'PX', remaining)
        return remaining
        """;

    private readonly Lazy<Task<ConnectionMultiplexer>> _connection;
    private readonly ILogger<RedisPermissionCache> _logger;
    private readonly PermissionCacheKeys _keys;
    private readonly long _ttlMs;
    private readonly long _leaseMs;
    private readonly int _minRetryDelayMs;
    private readonly int _maxRetryDelayMs;

    public RedisPermissionCache(ConfigurationOptions redis, string instance, string application,
        string environment, TimeSpan ttl, ILogger<RedisPermissionCache> logger)
        : this(redis, instance, application, environment, ttl, logger,
            PermissionCacheSettings.DefaultMinRetryDelayMilliseconds, PermissionCacheSettings.DefaultMaxRetryDelayMilliseconds)
    {
    }

    internal RedisPermissionCache(ConfigurationOptions redis, string instance, string application,
        string environment, TimeSpan ttl, ILogger<RedisPermissionCache> logger, int minRetryDelayMs, int maxRetryDelayMs)
    {
        if (minRetryDelayMs <= 0 || maxRetryDelayMs < minRetryDelayMs)
            throw new ArgumentException(Diagnostics.PermissionCacheRetryDelaysInvalid);

        _connection = new(() => ConnectionMultiplexer.ConnectAsync(redis));
        _keys = new(instance, application, environment);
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

    internal async Task InvalidateAsync(bool allUsers, IReadOnlyCollection<Guid> userIds)
    {
        try
        {
            var db = (await _connection.Value.ConfigureAwait(false)).GetDatabase();
            var keys = allUsers ? new[] { _keys.SharedGeneration } : userIds.Select(_keys.UserGeneration).ToArray();
            await db.KeyDeleteAsync(keys).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            _logger.LogError("Permission invalidation failed after SQL commit ({ExceptionType}). " +
                "Existing permission snapshots can remain visible until their absolute TTL.", exception.GetType().Name);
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
