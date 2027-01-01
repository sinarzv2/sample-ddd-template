using System.Diagnostics;
using System.Runtime.CompilerServices;
using Infrastructure.Permissions;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace Api.IntegrationTests;

[Collection(nameof(DisposableRedisCollection))]
public sealed class PermissionCacheScriptTests : IAsyncLifetime
{
    private const string ClaimType = "permission";
    private const int EntryTtlMs = 10_000;
    private const int LeaseTtlMs = 5_000;
    private const string Payload = """["WeatherForecast.Get"]""";
    private static readonly string LookupScript = ReadScript("Infrastructure.Permissions.Scripts.Lookup.lua");
    private static readonly string PublishScript = ReadScript("Infrastructure.Permissions.Scripts.Publish.lua");
    private readonly Guid _userId = Guid.NewGuid();
    private readonly string _instance = $"script-test-{Guid.NewGuid():N}";
    private ConnectionMultiplexer _redis = null!;
    private RedisKey[] _keys = null!;
    private IDatabase Db => _redis.GetDatabase();
    private static ConfigurationOptions RedisOptions =>
        ConfigurationOptions.Parse(Environment.GetEnvironmentVariable(PermissionScriptFactAttribute.RedisVariable)!);

    public async ValueTask InitializeAsync()
    {
        _keys = new PermissionCacheKeys(_instance, "Api", "Testing").ScriptKeys(_userId, ClaimType);
        var options = RedisOptions;
        options.AllowAdmin = true;
        _redis = await ConnectionMultiplexer.ConnectAsync(options);
    }

    public async ValueTask DisposeAsync()
    {
        using var redis = _redis;
        await Db.KeyDeleteAsync(_keys);
    }

    [PermissionScriptFact]
    public async Task Cold_lookup_loads_second_lookup_waits_and_hit_keeps_absolute_expiry()
    {
        Assert.All(_keys, key => Assert.Equal(_redis.GetHashSlot(_keys[0]), _redis.GetHashSlot(key)));
        var owner = await AcquireLease();
        Assert.Equal("wait", (string?)Assert.Single(await Lookup()));

        // Simulate time spent loading using Redis's lease TTL instead of a client-side sleep.
        Assert.True(await Db.KeyExpireAsync(_keys[3], TimeSpan.FromSeconds(3)));
        var remaining = await Publish(owner);
        Assert.InRange(remaining, 5_000, 8_000);
        Assert.False(await Db.KeyExistsAsync(_keys[3]));

        var hit = await Lookup();
        Assert.Equal("hit", (string?)hit[0]);
        Assert.Equal(Payload, (string?)hit[1]);
        Assert.InRange((long)hit[2], 1, remaining);

        Assert.True(await Db.KeyExpireAsync(_keys[2], TimeSpan.FromMilliseconds(50)));
        await Task.Delay(100);
        Assert.NotEqual(owner, await AcquireLease());
    }

    [PermissionScriptFact]
    public async Task Lost_lease_cannot_publish_or_release_the_replacement_lease()
    {
        var abandonedOwner = await AcquireLease();
        Assert.True(await Db.KeyDeleteAsync(_keys[3]));
        var newOwner = await AcquireLease();

        Assert.NotEqual(abandonedOwner, newOwner);
        Assert.Equal(0, await Publish(abandonedOwner));
        Assert.Equal(newOwner, (string?)await Db.StringGetAsync(_keys[3]));
        Assert.False(await Db.KeyExistsAsync(_keys[2]));
        Assert.True(await Publish(newOwner) > 0);
    }

    [PermissionScriptFact]
    public async Task Changed_generation_rejects_publication_even_if_the_caller_still_owns_the_lease()
    {
        var owner = await AcquireLease();
        await Db.StringSetAsync(_keys[1], Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(20));

        Assert.Equal(0, await Publish(owner));
        Assert.False(await Db.KeyExistsAsync(_keys[2]));
        Assert.False(await Db.KeyExistsAsync(_keys[3]));
        Assert.NotEqual(owner, await AcquireLease());
    }

    [PermissionScriptFact]
    public async Task Elapsed_lifetime_and_empty_payload_release_the_lease_without_publishing()
    {
        var owner = await AcquireLease();
        Assert.True(await Db.KeyExpireAsync(_keys[3], TimeSpan.FromSeconds(3)));
        Assert.Equal(0, await Publish(owner, ttlMs: 1_000));
        Assert.False(await Db.KeyExistsAsync(_keys[2]));
        Assert.False(await Db.KeyExistsAsync(_keys[3]));

        owner = await AcquireLease();
        Assert.Equal(0, await Publish(owner, payload: ""));
        Assert.False(await Db.KeyExistsAsync(_keys[2]));
        Assert.False(await Db.KeyExistsAsync(_keys[3]));
    }

    [PermissionScriptFact]
    public async Task Publication_error_discards_the_loaded_snapshot_and_a_later_refill_can_hit()
    {
        await using var cache = new RedisPermissionCache(RedisOptions, _instance, "Api", "Testing",
            TimeSpan.FromMilliseconds(EntryTtlMs), NullLogger<RedisPermissionCache>.Instance);
        var snapshot = await cache.GetAsync(_userId, ClaimType, async _ =>
        {
            // Publish's generation GET fails with WRONGTYPE after it releases the owned lease.
            Assert.True(await Db.KeyDeleteAsync(_keys[1]));
            await Db.ListLeftPushAsync(_keys[1], "wrong-type");
            return ["stale"];
        }, TestContext.Current.CancellationToken);

        Assert.Null(snapshot);
        Assert.False(await Db.KeyExistsAsync(_keys[2]));
        Assert.False(await Db.KeyExistsAsync(_keys[3]));
        Assert.True(await Db.KeyDeleteAsync(_keys[1]));

        string[] expected = ["fresh"];
        snapshot = await cache.GetAsync(_userId, ClaimType, _ => Task.FromResult<string[]?>(expected),
            TestContext.Current.CancellationToken);
        Assert.Equal(expected, Assert.IsType<Application.Abstractions.PermissionSnapshot>(snapshot).Values);

        snapshot = await cache.GetAsync(_userId, ClaimType, _ => throw new InvalidOperationException("Expected a cache hit."),
            TestContext.Current.CancellationToken);
        Assert.Equal(expected, Assert.IsType<Application.Abstractions.PermissionSnapshot>(snapshot).Values);
    }

    [PermissionScriptFact]
    public async Task Publication_deadline_rejects_an_exact_owner_with_a_live_lease()
    {
        var owner = await AcquireLease();
        Assert.True(await Db.KeyExpireAsync(_keys[3], TimeSpan.FromSeconds(2)));
        Assert.Equal(0, (long)await Db.ScriptEvaluateAsync(PublishScript, _keys,
            [owner, Payload, EntryTtlMs, LeaseTtlMs, 3_000]));
        Assert.False(await Db.KeyExistsAsync(_keys[2]));
        Assert.False(await Db.KeyExistsAsync(_keys[3]));
        Assert.True(await Publish(await AcquireLease()) > 0);
    }

    [PermissionScriptFact]
    public async Task Stalled_lookup_and_publish_share_one_deadline_and_recover()
    {
        var token = TestContext.Current.CancellationToken;
        await using var cache = new RedisPermissionCache(RedisOptions, _instance, "Api", "Testing",
            TimeSpan.FromSeconds(1), NullLogger<RedisPermissionCache>.Instance);
        Assert.NotNull(await cache.GetAsync(_userId, ClaimType, _ => Task.FromResult<string[]?>(["warmup"]), token));
        await Db.KeyDeleteAsync(_keys);

        var started = Stopwatch.StartNew();
        var refillStarted = TimeSpan.Zero;
        await Db.ExecuteAsync("CLIENT", "PAUSE", 500, "ALL");
        var snapshot = await cache.GetAsync(_userId, ClaimType, async _ =>
        {
            refillStarted = started.Elapsed;
            await Db.ExecuteAsync("CLIENT", "PAUSE", 800, "ALL");
            return ["abandoned"];
        }, token);

        Assert.Null(snapshot);
        Assert.InRange(refillStarted.TotalMilliseconds, 350, 1000);
        Assert.InRange(started.Elapsed.TotalMilliseconds, 900, 1450);
        await Db.PingAsync();
        Assert.False(await Db.KeyExistsAsync(_keys[2]));

        snapshot = await cache.GetAsync(_userId, ClaimType, _ => Task.FromResult<string[]?>(["fresh"]), token);
        Assert.Equal(["fresh"], Assert.IsType<Application.Abstractions.PermissionSnapshot>(snapshot).Values);
        Assert.InRange((await Db.KeyTimeToLiveAsync(_keys[2]))!.Value.TotalMilliseconds, 1, 1000);
    }

    [PermissionScriptFact]
    public async Task A_canceled_refill_cannot_publish_even_if_its_loader_completes()
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var cache = new RedisPermissionCache(RedisOptions, _instance, "Api", "Testing",
            TimeSpan.FromSeconds(2), NullLogger<RedisPermissionCache>.Instance);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cache.GetAsync(_userId, ClaimType, async _ =>
            {
                await cancellation.CancelAsync();
                return ["abandoned"];
            }, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(await Db.KeyExistsAsync(_keys[2]));

        Assert.True(await cache.InvalidateUsersAfterCommitAsync([_userId]));
        var snapshot = await cache.GetAsync(_userId, ClaimType, _ => Task.FromResult<string[]?>(["fresh"]), token);
        Assert.Equal(["fresh"], Assert.IsType<Application.Abstractions.PermissionSnapshot>(snapshot).Values);
    }

    private async Task<RedisResult[]> Lookup() => (RedisResult[])(await Db.ScriptEvaluateAsync(LookupScript, _keys,
        [Guid.NewGuid().ToString("N"), LeaseTtlMs, 2 * EntryTtlMs]))!;

    private async Task<string> AcquireLease()
    {
        var lookup = await Lookup();
        Assert.Equal("load", (string?)lookup[0]);
        return (string)lookup[1]!;
    }

    private async Task<long> Publish(string owner, string payload = Payload, int ttlMs = EntryTtlMs) =>
        (long)await Db.ScriptEvaluateAsync(PublishScript, _keys, [owner, payload, ttlMs, LeaseTtlMs]);

    private static string ReadScript(string name)
    {
        using var stream = typeof(RedisPermissionCache).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

public sealed class PermissionScriptFactAttribute : FactAttribute, IRealServiceTest
{
    internal const string RedisVariable = "PERMISSION_TEST_REDIS";

    public PermissionScriptFactAttribute(
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RedisVariable)))
            Skip = $"Set {RedisVariable} to a disposable Redis endpoint.";
    }
}
