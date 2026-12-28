using Common.Resources.Messages;
using System.Diagnostics;
using System.Text.Json;
using Application.Abstractions;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Infrastructure.Permissions;

public sealed class RedisPermissionCache : IEffectivePermissionCache, IAsyncDisposable
{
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
    private readonly string _prefix;
    private readonly long _ttlMs;
    private readonly long _leaseMs;

    public RedisPermissionCache(ConfigurationOptions redis, string instance, string application,
        string environment, TimeSpan ttl, ILogger<RedisPermissionCache> logger)
    {
        _connection = new(() => ConnectionMultiplexer.ConnectAsync(redis));
        _prefix = $"permissions:v1:{{{Uri.EscapeDataString(instance)}|{Uri.EscapeDataString(application)}|{Uri.EscapeDataString(environment)}}}";
        _ttlMs = (long)ttl.TotalMilliseconds;
        _leaseMs = Math.Min(5000, _ttlMs);
        _logger = logger;
    }

    private RedisKey SharedGeneration => $"{_prefix}:generation";
    private RedisKey UserGeneration(Guid userId) => $"{_prefix}:user:{userId:N}:generation";

    public async Task<PermissionSnapshot?> GetAsync(Guid userId, string claimType,
        Func<CancellationToken, Task<string[]?>> load, CancellationToken cancellationToken)
    {
        var permissionKey = $"{_prefix}:user:{userId:N}:claims:{Uri.EscapeDataString(claimType)}";
        RedisKey[] keys = { SharedGeneration, UserGeneration(userId), permissionKey, $"{permissionKey}:lease" };
        var wait = Stopwatch.StartNew();

        try
        {
            var db = (await _connection.Value.WaitAsync(cancellationToken)).GetDatabase();
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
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
                        await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
                        break;
                }
            } while (wait.ElapsedMilliseconds < _leaseMs);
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
            var keys = allUsers ? new[] { SharedGeneration } : userIds.Select(UserGeneration).ToArray();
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
