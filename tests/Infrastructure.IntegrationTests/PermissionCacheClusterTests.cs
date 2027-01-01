using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Application.Abstractions;
using Infrastructure.Identity.Persistence;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using StackExchange.Redis;
using Xunit;
using static Infrastructure.IntegrationTests.PermissionCacheKeysTests;

namespace Infrastructure.IntegrationTests;

public sealed class PermissionCacheClusterTests(ITestOutputHelper output)
{
    private const string ClaimType = "permission";
    private const string Permission = "Benchmark.Read";
    private const int BucketCount = 16;
    private const int WorkerCount = 96;
    private static ConfigurationOptions RedisOptions
    {
        get
        {
            var options = ConfigurationOptions.Parse(Environment.GetEnvironmentVariable(PermissionClusterFactAttribute.RedisVariable)!);
            if (Environment.GetEnvironmentVariable("PERMISSION_CLUSTER_PASSWORD") is { } password)
                options.Password = password;
            return options;
        }
    }

    [PermissionClusterFact]
    public async Task Benchmark_single_slot_and_bucketed_scripts_on_cluster_and_sql_server()
    {
        using var admin = await ConnectToCluster();
        var servers = Primaries(admin);
        var users = SyntheticUsers(1024);
        var baselineLog = new CacheLog();
        var bucketLog = new CacheLog();
        await using var baseline = new Layout(1, "Benchmark", TimeSpan.FromSeconds(30), baselineLog);
        await using var buckets = new Layout(BucketCount, "Benchmark", TimeSpan.FromSeconds(30), bucketLog);
        await VerifySlots(admin, servers[0], baseline, users);
        await VerifySlots(admin, servers[0], buckets, users);
        var routes = buckets.Keys.GroupBy(keys => admin.GetDatabase().IdentifyEndpoint(keys.SharedGeneration));
        output.WriteLine($"Cluster primary order: {string.Join(", ", servers.Select(server => server.EndPoint))}; " +
            $"baseline slot={HashSlot(baseline.Keys[0].SharedGeneration)}; " +
            $"bucket routes (endpoint=count): {string.Join(", ", routes.Select(group => $"{group.Key}={group.Count()}"))}");
        Assert.Equal(servers.Length, routes.Count());
        var before = await ReadCounters(servers);

        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("PERMISSION_TEST_SQL"))
        {
            InitialCatalog = $"PermissionCluster_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty,
            MaxPoolSize = WorkerCount + 4
        };
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
        var currentUser = Mock.Of<ICurrentUser>();
        var publisher = Mock.Of<IDomainEventPublisher>();
        await using var writer = new ApplicationDbContext(options, currentUser, publisher);
        var role = new IdentityRoleRecord { Id = Guid.NewGuid(), Name = "Benchmark", NormalizedName = "BENCHMARK" };
        var claim = new RoleClaimRecord { RoleId = role.Id, ClaimType = ClaimType, ClaimValue = Permission };
        try
        {
            await writer.Database.MigrateAsync();
            writer.Roles.Add(role);
            writer.RoleClaims.Add(claim);
            writer.Users.AddRange(users.Select((user, index) => new IdentityUserRecord
            {
                Id = user, UserName = $"benchmark-{index}", NormalizedUserName = $"BENCHMARK-{index}",
                FirstName = "Synthetic", LastName = "User", GenderId = 1, BirthDate = new DateTime(1995, 1, 1),
                PasswordHash = "test-only-password-hash"
            }));
            writer.UserRoles.AddRange(users.Select(user => new UserRoleRecord { UserId = user, RoleId = role.Id }));
            await writer.SaveChangesAsync();

            var sqlReads = 0;
            async Task<string[]?> Load(Guid user, CancellationToken token)
            {
                await using var db = new ApplicationDbContext(options, currentUser, publisher);
                var claims = await new PermissionReader(db).ReadAsync(user, ClaimType, token);
                Interlocked.Increment(ref sqlReads);
                return claims.Select(item => item.ClaimValue).ToArray();
            }

            async Task Read(Layout layout, Guid user, string expected, CancellationToken token)
            {
                var snapshot = await layout.For(user).GetAsync(user, ClaimType, ct => Load(user, ct), token);
                Assert.NotNull(snapshot);
                Assert.Equal(new[] { expected }, snapshot.Values);
            }

            async Task Measure(Layout layout, int round, string scenario, int requests, Func<int, int> userIndex,
                string expected, double? commitMs = null, double? invalidateMs = null, Counters[]? invalidate = null)
            {
                var counters = await ReadCounters(servers);
                var sqlBefore = Volatile.Read(ref sqlReads);
                var elapsed = new double[requests];
                var started = Stopwatch.GetTimestamp();
                await Parallel.ForAsync(0, requests, new ParallelOptions { MaxDegreeOfParallelism = WorkerCount },
                    async (index, token) =>
                    {
                        var request = Stopwatch.GetTimestamp();
                        await Read(layout, users[userIndex(index)], expected, token);
                        elapsed[index] = Stopwatch.GetElapsedTime(request).TotalMilliseconds;
                    });
                var seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
                var deltas = Difference(await ReadCounters(servers), counters);
                var loads = Volatile.Read(ref sqlReads) - sqlBefore;
                Assert.Equal(scenario == "warm" ? 0 : users.Length, loads);
                Assert.Equal(0, deltas.Sum(item => item.CrossSlot));
                Array.Sort(elapsed);
                output.WriteLine(FormattableString.Invariant(
                    $"round={round} buckets={layout.Keys.Length} {scenario} n={requests} throughput={requests / seconds:F0}/s p95={elapsed[(int)Math.Ceiling(requests * .95) - 1]:F3}ms SQL={loads} {Format(deltas)}"));
                if (invalidate is not null)
                    output.WriteLine(FormattableString.Invariant($"  role SQL-write SaveChanges={commitMs:F3}ms invalidation={invalidateMs:F3}ms {Format(invalidate)}"));
            }

            foreach (var layout in new[] { baseline, buckets })
            {
                await layout.InvalidateAll();
                await Parallel.ForEachAsync(users, new ParallelOptions { MaxDegreeOfParallelism = WorkerCount },
                    async (user, token) => await Read(layout, user, Permission, token));
            }

            for (var round = 1; round <= 3; round++)
            {
                foreach (var layout in round == 2 ? new[] { buckets, baseline } : new[] { baseline, buckets })
                {
                    claim.ClaimValue = Permission;
                    await writer.SaveChangesAsync();
                    await layout.ClearBenchmarkKeys(admin.GetDatabase(), users);
                    await Measure(layout, round, "cold", users.Length * 4, index => index / 4, Permission);
                    await Measure(layout, round, "warm", users.Length * 16, index => index % users.Length, Permission);

                    var started = Stopwatch.GetTimestamp();
                    claim.ClaimValue = "Benchmark.Changed";
                    Assert.Equal(1, await writer.SaveChangesAsync());
                    var commitMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    var counters = await ReadCounters(servers);
                    started = Stopwatch.GetTimestamp();
                    await layout.InvalidateAll();
                    var invalidateMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    var invalidation = Difference(await ReadCounters(servers), counters);
                    Assert.Equal(layout.Keys.Length, invalidation.Sum(item => item.Deletes));
                    await Measure(layout, round, "role", users.Length * 4, index => index / 4,
                        claim.ClaimValue, commitMs, invalidateMs, invalidation);
                }
            }

            Assert.Empty(baselineLog.Events);
            Assert.Empty(bucketLog.Events);
            Assert.Equal(0, Difference(await ReadCounters(servers), before).Sum(item => item.CrossSlot));
        }
        finally
        {
            await writer.Database.EnsureDeletedAsync();
        }
    }

    [PermissionClusterFact]
    public async Task Cluster_bucket_invalidation_rejects_stale_loads_and_exposes_partial_failure()
    {
        var marker = Environment.GetEnvironmentVariable("PERMISSION_CLUSTER_MARKER");
        var adminPassword = Environment.GetEnvironmentVariable("PERMISSION_CLUSTER_ADMIN_PASSWORD");
        var faultPassword = Environment.GetEnvironmentVariable("PERMISSION_CLUSTER_FAULT_PASSWORD");
        var cluster = Environment.GetEnvironmentVariable(PermissionClusterFactAttribute.RedisVariable) ?? "";
        var endpoints = cluster.Split(',');
        if (!Guid.TryParseExact(marker, "N", out _) || string.IsNullOrWhiteSpace(adminPassword) ||
            string.IsNullOrWhiteSpace(faultPassword) || endpoints.Distinct().Count() != 3 || endpoints.Length != 3 ||
            endpoints.Any(value => !IPEndPoint.TryParse(value, out var endpoint) || !endpoint.Address.Equals(IPAddress.Loopback)))
            throw new InvalidOperationException("The Redis fault scenario requires the isolated runner.");

        var faultUser = $"fault_{marker}";
        var adminOptions = ConfigurationOptions.Parse(cluster);
        adminOptions.User = $"admin_{marker}";
        adminOptions.Password = adminPassword;
        using var admin = await ConnectToCluster(adminOptions);
        Assert.True(admin.GetEndPoints().Select(endpoint => endpoint.ToString()).ToHashSet().SetEquals(endpoints),
            "The Redis fault scenario requires the runner's exact primary endpoints.");
        var servers = Primaries(admin);
        await Task.WhenAll(servers.Select(server => VerifyOwnership(server, marker!)));
        var defaultRules = await ReadDefaultRules(servers);
        var faultOptions = ConfigurationOptions.Parse(cluster);
        faultOptions.User = faultUser;
        faultOptions.Password = faultPassword;
        var before = await ReadCounters(servers);
        var log = new CacheLog();
        var ttl = TimeSpan.FromSeconds(8);
        await using var layout = new Layout(BucketCount, "Fault", ttl, log, faultOptions);
        var users = SyntheticUsers(1024).DistinctBy(user => Bucket(user, BucketCount)).ToArray();
        Assert.Equal(BucketCount, users.Length);
        var grant = true;
        Task<string[]?> Load(CancellationToken _) => Task.FromResult<string[]?>(grant ? [Permission] : []);
        async Task Check(Guid user, bool expected)
        {
            var snapshot = await layout.For(user).GetAsync(user, ClaimType, Load, CancellationToken.None);
            Assert.NotNull(snapshot);
            Assert.Equal(expected, snapshot.Values.Contains(Permission));
        }

        async Task CheckAll(bool expected) => await Task.WhenAll(users.Select(user => Check(user, expected)));
        await layout.InvalidateAll();
        await CheckAll(true);
        // Targeted invalidation groups user generations by the same bucket as the scripts.
        // Two users per bucket exercise each same-slot multi-key DEL.
        var secondUsers = SyntheticUsers(1024).Except(users).DistinctBy(user => Bucket(user, BucketCount)).ToArray();
        Assert.Equal(BucketCount, secondUsers.Length);
        await Task.WhenAll(secondUsers.Select(user => Check(user, true)));
        grant = false;
        await layout.InvalidateUsers(users.Concat(secondUsers));
        await CheckAll(false);
        await Task.WhenAll(secondUsers.Select(user => Check(user, false)));

        grant = true;
        await layout.InvalidateAll();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var first = users[0];
        var inFlight = layout.For(first).GetAsync(first, ClaimType, async token =>
        {
            var loaded = await Load(token);
            if (Interlocked.Increment(ref attempts) == 1)
            {
                reached.SetResult();
                await resume.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            }
            return loaded;
        }, CancellationToken.None);
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            grant = false;
            await layout.InvalidateAll();
        }
        finally
        {
            resume.SetResult();
        }
        Assert.Empty(Assert.IsType<PermissionSnapshot>(await inFlight).Values);
        Assert.Equal(2, attempts);
        await CheckAll(false);

        grant = true;
        await layout.InvalidateAll();
        await CheckAll(true);
        var warmed = Stopwatch.StartNew();
        var db = admin.GetDatabase();
        var failed = admin.GetServer(db.IdentifyEndpoint(layout.Keys[Bucket(first, BucketCount)].SharedGeneration)!);
        var affected = users.Where(user => Equals(failed.EndPoint,
            db.IdentifyEndpoint(layout.Keys[Bucket(user, BucketCount)].SharedGeneration))).ToHashSet();
        Assert.InRange(affected.Count, 2, BucketCount - 1);
        await Assert.ThrowsAsync<InjectedFaultException>(async () =>
        {
            await VerifyOwnership(failed, marker!);
            try
            {
                await failed.ExecuteAsync("ACL", "SETUSER", faultUser, "-del", "-unlink");
                grant = false;
                await layout.InvalidateAll();
                Assert.Equal(affected.Count, log.Events.Count);
                Assert.All(log.Events, level => Assert.Equal(LogLevel.Error, level));
                await Task.WhenAll(users.Select(user => Check(user, affected.Contains(user))));
                Assert.True(Enumerable.SequenceEqual(defaultRules, await ReadDefaultRules(servers)),
                    "Default ACL rules changed during the fault.");
                throw new InjectedFaultException();
            }
            finally
            {
                await VerifyOwnership(failed, marker!);
                await failed.ExecuteAsync("ACL", "SETUSER", faultUser, "+del", "+unlink");
                Assert.True(Enumerable.SequenceEqual(defaultRules, await ReadDefaultRules(servers)),
                    "Default ACL rules changed after the injected fault exception.");
            }
        });
        output.WriteLine("Verified identical default ACL rules on all three primaries before, during, and after the injected exception.");

        // Restoring write access alone leaves the missed generations in place.
        await Task.WhenAll(affected.Select(user => Check(user, true)));
        await layout.For(first).InvalidateAllAfterCommitAsync();
        await Check(first, false);
        var remaining = ttl + TimeSpan.FromMilliseconds(250) - warmed.Elapsed;
        if (remaining > TimeSpan.Zero)
            await Task.Delay(remaining);
        await CheckAll(false);
        await layout.InvalidateAll(); // A subsequent fan-out succeeds on all primaries.
        Assert.Equal(affected.Count, log.Events.Count);
        Assert.Equal(0, Difference(await ReadCounters(servers), before).Sum(item => item.CrossSlot));
        output.WriteLine($"Denied DEL/UNLINK for {affected.Count}/{BucketCount} buckets; other buckets refreshed immediately; " +
            $"one failed bucket refreshed after retry and the remaining {affected.Count - 1} by TTL.");
    }

    private sealed class InjectedFaultException : Exception;

    private static async Task VerifyOwnership(IServer server, string marker)
    {
        // CONFIG is local to the addressed Redis process and does not follow slot redirects.
        var config = (RedisResult[]?)await server.ExecuteAsync("CONFIG", "GET", "cluster-announce-human-nodename");
        Assert.True(config is { Length: 2 } && (string?)config[1] == marker,
            "The Redis fault scenario refused an endpoint whose ownership could not be verified.");
    }

    private static Task<string[]> ReadDefaultRules(IServer[] servers) => Task.WhenAll(servers.Select(async server =>
    {
        var rules = (RedisResult[])(await server.ExecuteAsync("ACL", "LIST"))!;
        return rules.Select(rule => (string)rule!).Single(rule => rule.StartsWith("user default ", StringComparison.Ordinal));
    }));

    private static async Task<ConnectionMultiplexer> ConnectToCluster(ConfigurationOptions? options = null)
    {
        options ??= RedisOptions;
        options.AllowAdmin = true;
        var connection = await ConnectionMultiplexer.ConnectAsync(options);
        try
        {
            Assert.All(Primaries(connection), server => Assert.Equal(ServerType.Cluster, server.ServerType));
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static IServer[] Primaries(ConnectionMultiplexer connection)
    {
        var servers = connection.GetEndPoints().Select(endpoint => connection.GetServer(endpoint))
            .Where(server => server.IsConnected && !server.IsReplica).ToArray();
        Assert.Equal(3, servers.Length);
        return servers;
    }

    private static async Task VerifySlots(ConnectionMultiplexer admin, IServer server, Layout layout, Guid[] users)
    {
        foreach (var user in users.DistinctBy(user => Bucket(user, layout.Keys.Length)))
        {
            var keys = layout.Keys[Bucket(user, layout.Keys.Length)].ScriptKeys(user, ClaimType);
            var expected = HashSlot(keys[0]);
            foreach (var key in keys)
            {
                Assert.Equal(expected, admin.GetHashSlot(key));
                Assert.Equal(expected, (int)await server.ExecuteAsync("CLUSTER", "KEYSLOT", key.ToString()));
            }
        }
    }

    private sealed record Counters(long Scripts, long Gets, long Sets, long Deletes, long Ttls, long CrossSlot);

    private static Task<Counters[]> ReadCounters(IServer[] servers) => Task.WhenAll(servers.Select(async server =>
    {
        var stats = (string)(await server.ExecuteAsync("INFO", "commandstats"))!;
        var errors = (string)(await server.ExecuteAsync("INFO", "errorstats"))!;
        long Count(string command) => Counter(stats, $"cmdstat_{command}:calls=");
        return new Counters(Count("eval") + Count("evalsha"), Count("get"), Count("set"),
            Count("del") + Count("unlink"), Count("pttl"), Counter(errors, "errorstat_CROSSSLOT:count="));
    }));

    private static long Counter(string stats, string prefix) =>
        long.TryParse(Regex.Match(stats, $"^{Regex.Escape(prefix)}([0-9]+)", RegexOptions.Multiline).Groups[1].Value,
            out var count) ? count : 0;

    private static Counters[] Difference(Counters[] after, Counters[] before) => after.Zip(before, (a, b) =>
        new Counters(a.Scripts - b.Scripts, a.Gets - b.Gets, a.Sets - b.Sets, a.Deletes - b.Deletes,
            a.Ttls - b.Ttls, a.CrossSlot - b.CrossSlot)).ToArray();

    private static string Format(Counters[] deltas) =>
        $"EVAL/EVALSHA={deltas.Sum(item => item.Scripts)} [{string.Join("/", deltas.Select(item => item.Scripts))}] " +
        $"GET={deltas.Sum(item => item.Gets)} SET={deltas.Sum(item => item.Sets)} " +
        $"DEL/UNLINK={deltas.Sum(item => item.Deletes)} PTTL={deltas.Sum(item => item.Ttls)}";

    private sealed class CacheLog : ILogger<RedisPermissionCache>
    {
        public readonly ConcurrentQueue<LogLevel> Events = new();
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                Events.Enqueue(logLevel);
        }
    }

    private sealed class Layout : IAsyncDisposable
    {
        private readonly RedisPermissionCache[] _caches;
        public PermissionCacheKeys[] Keys { get; }

        public Layout(int count, string environment, TimeSpan ttl, CacheLog log, ConfigurationOptions? options = null)
        {
            var instance = $"Step17A_{Environment.GetEnvironmentVariable("PERMISSION_CLUSTER_MARKER")}";
            var apps = Enumerable.Range(0, count)
                .Select(index => count == 1 ? "Api" : BucketApplication("Api", index)).ToArray();
            Keys = apps.Select(app => new PermissionCacheKeys(instance, app, environment)).ToArray();
            _caches = apps.Select(app => new RedisPermissionCache(options ?? RedisOptions, instance, app, environment, ttl, log)).ToArray();
        }

        public RedisPermissionCache For(Guid user) => _caches[Bucket(user, _caches.Length)];

        public Task InvalidateAll() => Task.WhenAll(_caches.Select(cache => cache.InvalidateAllAfterCommitAsync()));

        public Task InvalidateUsers(IEnumerable<Guid> users) => Task.WhenAll(users.GroupBy(user => Bucket(user, _caches.Length))
            .Select(group => _caches[group.Key].InvalidateUsersAfterCommitAsync(group.ToArray())));

        public Task ClearBenchmarkKeys(IDatabase db, IEnumerable<Guid> users) =>
            Task.WhenAll(users.GroupBy(user => Bucket(user, Keys.Length)).Select(group =>
                db.KeyDeleteAsync(group.SelectMany(user => Keys[group.Key].ScriptKeys(user, ClaimType)).Distinct().ToArray())));

        public async ValueTask DisposeAsync()
        {
            foreach (var cache in _caches)
                await cache.DisposeAsync();
        }
    }
}

public sealed class PermissionClusterFactAttribute : FactAttribute, IRealServiceTest
{
    internal const string RedisVariable = "PERMISSION_TEST_CLUSTER";

    public PermissionClusterFactAttribute(
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RedisVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERMISSION_TEST_SQL")))
            Skip = "Requires a disposable three-primary Redis Cluster and disposable SQL Server.";
    }
}
