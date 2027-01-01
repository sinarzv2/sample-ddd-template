using Application.Accounts.GetClaims;
using Asp.Versioning;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Filters;
using Application.Abstractions;
using Infrastructure.Identity;
using SharedKernel.Results;
using Infrastructure.Configuration;
using Domain.Aggregates.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Xunit;
using LegacyPermissionLookup = Infrastructure.Permissions.RequestPermissionLookup;
using Role = Domain.Aggregates.Identity.Role;

namespace Api.IntegrationTests;

[Collection(nameof(DisposableRedisCollection))]
public sealed partial class PermissionCacheTests : IAsyncLifetime
{
    private const string Weather = "/api/v1/WeatherForecast";
    private const string UserName = "permission-user";
    private static readonly Claim WeatherClaim = new(ConstantClaim.Permission, "WeatherForecast.Get");
    private static readonly Claim RevokeClaim = new(ConstantClaim.Permission, "Account.Revoke");
    private readonly string _database = $"Permissions_{Guid.NewGuid():N}";
    private readonly string _instance = $"test-{Guid.NewGuid():N}";
    private readonly string _secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private readonly string _encryption = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    private readonly SqlCounts _sql = new();
    private readonly SimulatedPermissionReadFailure _permissionReadFailure = new();
    private readonly QueryGate _gate = new();
    private readonly ITestOutputHelper _output;
    private readonly List<WebApplicationFactory<Program>> _hosts = new();
    private WebApplicationFactory<Program> _first = null!;
    private WebApplicationFactory<Program> _second = null!;
    private HttpClient _client = null!;
    private HttpClient _other = null!;
    private ConnectionMultiplexer _redis = null!;
    private bool _databaseMigrationStarted;
    private string _token = null!;
    private Guid _userId;

    public PermissionCacheTests(ITestOutputHelper output) => _output = output;

    private static string RedisEndpoint => Environment.GetEnvironmentVariable("PERMISSION_TEST_REDIS")!;
    private static string SqlEndpoint => Environment.GetEnvironmentVariable("PERMISSION_TEST_SQL")!;

    public async ValueTask InitializeAsync()
    {
        try
        {
            await InitializeServicesAsync();
        }
        catch (Exception initializationError)
        {
            // xUnit v3 does not dispose a test instance whose initialization throws.
            try
            {
                await DisposeAsync();
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException(initializationError, cleanupError);
            }
            throw;
        }
    }

    private async ValueTask InitializeServicesAsync()
    {
        // The fixture uses INFO command statistics and ACL changes on the disposable server.
        var adminOptions = ConfigurationOptions.Parse(RedisEndpoint);
        adminOptions.AllowAdmin = true;
        _redis = await ConnectionMultiplexer.ConnectAsync(adminOptions);
        _first = CreateHost();
        _second = CreateHost();
        await using var scope = _first.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        _databaseMigrationStarted = true;
        await db.Database.MigrateAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
        Assert.True((await roles.CreateAsync(IdentityRoleRecord.FromDomain(Role.Create("Weather").Data))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
        var candidate = User.Create(UserName, "Sample_Test1", "permission@example.test", "09120000000",
            1, "Permission", "Test", new DateTime(1995, 1, 2));
        Assert.True(candidate.IsSuccess, string.Join(", ", candidate.Errors));
        var user = IdentityUserRecord.FromDomain(candidate.Data);
        var result = await users.CreateAsync(user, "Sample_Test1");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Description)));
        _userId = user.Id;
        _token = (await scope.ServiceProvider.GetRequiredService<ITokenIssuer>().GenerateAsync(user.ToDomain())).AccessToken;
        _client = CreateClient(_first);
        _other = CreateClient(_second);
    }

    public async ValueTask DisposeAsync()
    {
        using var redis = _redis;
        try
        {
            if (_databaseMigrationStarted)
            {
                await using var scope = _first.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync();
            }
        }
        finally
        {
            foreach (var host in Enumerable.Reverse(_hosts))
                await host.DisposeAsync();
        }
    }

    [PermissionServicesFact]
    public async Task Hundred_warm_checks_and_request_deduplication()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.Forbidden, "/permission-test/two-filters");
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, RevokeClaim));
        using var strict = CreateClient(CreateHost(cacheEnabled: false));
        await Check(strict, HttpStatusCode.OK);
        await Check(_client, HttpStatusCode.OK);

        await Measure("Cache off", strict, 100, 0);
        await Measure("Cache on", _client, 0, 100);

        var redisBefore = await RedisScriptCalls();
        await Check(_client, HttpStatusCode.OK, "/permission-test/two-filters");
        Assert.Equal(1, await RedisScriptCalls() - redisBefore);

        // The warm effective set contains Account.Revoke. Revoke must independently load SQL.
        var sqlBefore = _sql.Snapshot;
        redisBefore = await RedisScriptCalls();
        using var revoked = await _client.PostAsync($"/api/v1/Account/Revoke/{_userId}", null);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(1, _sql.Snapshot.Permission - sqlBefore.Permission);
        Assert.Equal(0, await RedisScriptCalls() - redisBefore);

        await using var scope = _second.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.UserClaims
            .Where(claim => claim.UserId == _userId && claim.ClaimValue == RevokeClaim.Value)
            .ExecuteDeleteAsync());
        sqlBefore = _sql.Snapshot;
        redisBefore = await RedisScriptCalls();
        using var denied = await _client.PostAsync($"/api/v1/Account/Revoke/{_userId}", null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(1, _sql.Snapshot.Permission - sqlBefore.Permission);
        Assert.Equal(0, await RedisScriptCalls() - redisBefore);
    }

    [PermissionServicesFact]
    public async Task Legacy_permission_entry_cannot_grant_access_with_active_cache_enabled()
    {
        var distributedCache = _first.Services.GetRequiredService<IDistributedCache>();
        var key = LegacyCacheKeys.ClaimsKey(WeatherClaim.Type, _userId);
        var legacyGrant = JsonSerializer.Serialize(new[]
        {
            new ClaimDto { ClaimType = WeatherClaim.Type, ClaimValue = WeatherClaim.Value }
        });
        await distributedCache.SetStringAsync(key, legacyGrant,
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1) });

        var before = _sql.Snapshot.Permission;
        await Check(_client, HttpStatusCode.Forbidden);
        Assert.Equal(1, _sql.Snapshot.Permission - before);

        var redisBefore = await RedisScriptCalls();
        await Check(_other, HttpStatusCode.Forbidden);
        Assert.Equal(1, _sql.Snapshot.Permission - before);
        Assert.Equal(1, await RedisScriptCalls() - redisBefore);
        Assert.Equal(legacyGrant, await distributedCache.GetStringAsync(key));
    }

    [PermissionServicesFact]
    public async Task Permission_entry_points_share_request_cache_and_bypass_it_independently()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await using var first = _first.Services.CreateAsyncScope();
        await using var second = _first.Services.CreateAsyncScope();
        var legacy = first.ServiceProvider.GetRequiredService<LegacyPermissionLookup>();
        var application = first.ServiceProvider.GetRequiredService<IRequestPermissionLookup>();
        var otherLegacy = second.ServiceProvider.GetRequiredService<LegacyPermissionLookup>();
        var otherApplication = second.ServiceProvider.GetRequiredService<IRequestPermissionLookup>();
        var token = CancellationToken.None;
        var sqlBefore = _sql.Snapshot.Permission;

        var snapshot = await legacy.GetAsync(_userId, PermissionClaim.Type, true, token);
        Assert.Contains(WeatherClaim.Value, Assert.IsType<PermissionSnapshot>(snapshot).Values);
        Assert.Equal(1, _sql.Snapshot.Permission - sqlBefore);
        var redisBefore = await RedisScriptCalls();

        Assert.True(await application.HasPermissionAsync(_userId, WeatherClaim.Value, true, token));
        Assert.Equal(redisBefore, await RedisScriptCalls());
        Assert.Equal(1, _sql.Snapshot.Permission - sqlBefore);

        Assert.True(await application.HasPermissionAsync(_userId, WeatherClaim.Value, false, token));
        var bypassed = await legacy.GetAsync(_userId, PermissionClaim.Type, false, token);
        Assert.Contains(WeatherClaim.Value, Assert.IsType<PermissionSnapshot>(bypassed).Values);
        Assert.Equal(redisBefore, await RedisScriptCalls());
        Assert.Equal(3, _sql.Snapshot.Permission - sqlBefore);

        Assert.Same(snapshot, await legacy.GetAsync(_userId, PermissionClaim.Type, true, token));
        Assert.True(await otherApplication.HasPermissionAsync(_userId, WeatherClaim.Value, true, token));
        Assert.NotSame(snapshot, await otherLegacy.GetAsync(_userId, PermissionClaim.Type, true, token));
        Assert.Equal(1, await RedisScriptCalls() - redisBefore);
        Assert.Equal(3, _sql.Snapshot.Permission - sqlBefore);
    }

    [PermissionServicesFact]
    public async Task Token_claim_mode_keeps_the_issued_permission_and_skips_the_cache()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        var tokenMode = CreateHost(useTokenClaim: true);
        using var client = CreateClient(tokenMode);
        await using var scope = tokenMode.Services.CreateAsyncScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>().FindByNameAsync(UserName))!;
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenIssuer>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await tokens.GenerateAsync(user.ToDomain())).AccessToken);
        await ChangeUser(_second, (users, current) => users.RemoveClaimAsync(current, WeatherClaim));

        var before = _sql.Snapshot;
        var redisBefore = await RedisScriptCalls();
        await Check(client, HttpStatusCode.OK);
        Assert.Equal(before, _sql.Snapshot);
        Assert.Equal(redisBefore, await RedisScriptCalls());

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await tokens.GenerateAsync(user.ToDomain())).AccessToken);
        await Check(client, HttpStatusCode.Forbidden);
    }

    [PermissionServicesFact]
    public async Task Changes_follow_commit_and_in_flight_revocation_cannot_repopulate()
    {
        await Check(_client, HttpStatusCode.Forbidden);
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        await ChangeUser(_second, (users, user) => users.RemoveClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.Forbidden);

        await ChangeRole((roles, role) => roles.AddClaimAsync(role, WeatherClaim));
        await using (var scope = _second.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var user = (await users.FindByIdAsync(_userId.ToString()))!;
            Assert.True((await users.AddToRoleAsync(user, "Weather")).Succeeded);
            await Check(_client, HttpStatusCode.Forbidden);
            await transaction.CommitAsync();
        }
        await Check(_client, HttpStatusCode.OK);

        await ChangeRole((roles, role) => roles.RemoveClaimAsync(role, WeatherClaim));
        await Check(_client, HttpStatusCode.Forbidden);
        await ChangeRole((roles, role) => roles.AddClaimAsync(role, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);

        await using (var scope = _second.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var user = (await users.FindByIdAsync(_userId.ToString()))!;
            Assert.True((await users.RemoveFromRoleAsync(user, "Weather")).Succeeded);
            await transaction.RollbackAsync();
        }
        var before = _sql.Snapshot;
        await Check(_client, HttpStatusCode.OK);
        Assert.Equal(before, _sql.Snapshot);

        await ChangeUser(_second, (users, user) => users.RemoveFromRoleAsync(user, "Weather"));
        await Check(_client, HttpStatusCode.Forbidden);

        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        var delay = _gate.HoldNext();
        var request = Check(_client, HttpStatusCode.Forbidden);
        try
        {
            await delay.Reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await ChangeUser(_second, (users, user) => users.RemoveClaimAsync(user, WeatherClaim));
            await Check(_other, HttpStatusCode.Forbidden);
        }
        finally
        {
            delay.Resume.TrySetResult();
        }
        await request;
        await Check(_client, HttpStatusCode.Forbidden);
    }

    [PermissionServicesFact]
    public async Task Committed_user_claim_change_preserves_an_unrelated_warm_redis_entry()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        var token = TestContext.Current.CancellationToken;
        var unrelatedUser = Guid.NewGuid();
        var cache = _first.Services.GetRequiredService<RedisPermissionCache>();
        Assert.NotNull(await cache.GetAsync(unrelatedUser, WeatherClaim.Type,
            _ => Task.FromResult<string[]?>([WeatherClaim.Value]), token));

        await ChangeUser(_second, (users, user) => users.RemoveClaimAsync(user, WeatherClaim));
        await Check(_other, HttpStatusCode.Forbidden);
        var otherCache = _second.Services.GetRequiredService<RedisPermissionCache>();
        var snapshot = await otherCache.GetAsync(unrelatedUser, WeatherClaim.Type,
            _ => throw new InvalidOperationException("The unrelated permission entry should still be warm."), token);
        Assert.Equal(WeatherClaim.Value, Assert.Single(Assert.IsType<PermissionSnapshot>(snapshot).Values));
    }

    [PermissionServicesFact]
    public async Task Role_grant_during_refill_cannot_repopulate_an_old_denial()
    {
        await ChangeUser(_second, (users, user) => users.AddToRoleAsync(user, "Weather"));
        var delay = _gate.HoldNext();
        var request = Check(_client, HttpStatusCode.OK);
        try
        {
            await delay.Reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await ChangeRole((roles, role) => roles.AddClaimAsync(role, WeatherClaim));
            await Check(_other, HttpStatusCode.OK);
        }
        finally
        {
            delay.Resume.TrySetResult();
            await request;
        }
        var before = _sql.Snapshot.Permission;
        await Check(_client, HttpStatusCode.OK);
        Assert.Equal(before, _sql.Snapshot.Permission);
    }

    [PermissionServicesFact]
    public async Task Bulk_writers_can_invalidate_a_known_user_or_the_namespace_after_commit()
    {
        var invalidation = _second.Services.GetRequiredService<RedisPermissionCache>();
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);

        await using var scope = _second.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.Equal(1, await db.UserClaims.Where(claim => claim.UserId == _userId).ExecuteDeleteAsync());
            await Check(_client, HttpStatusCode.OK);
            await transaction.CommitAsync();
        }
        await Check(_other, HttpStatusCode.OK);
        Assert.True(await invalidation.InvalidateUsersAfterCommitAsync([_userId]));
        await Check(_client, HttpStatusCode.Forbidden);

        await ChangeUser(_second, (users, user) => users.AddToRoleAsync(user, "Weather"));
        await ChangeRole((roles, role) => roles.AddClaimAsync(role, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        Assert.Equal(1, await db.RoleClaims.Where(claim => claim.ClaimType == WeatherClaim.Type).ExecuteDeleteAsync());
        await Check(_client, HttpStatusCode.OK);
        Assert.True(await invalidation.InvalidateAllAfterCommitAsync());
        Assert.True(await invalidation.InvalidateAllAfterCommitAsync());
        await Check(_other, HttpStatusCode.Forbidden);
    }

    [PermissionServicesFact]
    public async Task Tracked_role_and_user_deletions_invalidate_cascaded_permissions()
    {
        await ChangeUser(_second, (users, user) => users.AddToRoleAsync(user, "Weather"));
        await ChangeRole((roles, role) => roles.AddClaimAsync(role, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        await ChangeRole((roles, role) => roles.DeleteAsync(role));
        await Check(_client, HttpStatusCode.Forbidden);

        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        await ChangeUser(_second, (users, user) => users.DeleteAsync(user));
        await Check(_client, HttpStatusCode.Forbidden);
    }

    [PermissionServicesFact]
    public async Task Cold_and_warm_lookup_contention_across_two_hosts()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        await Check(_other, HttpStatusCode.OK);
        var cache = _second.Services.GetRequiredService<RedisPermissionCache>();
        var token = TestContext.Current.CancellationToken;

        for (var round = 1; round <= 3; round++)
        {
            foreach (var count in round == 2 ? new[] { 100, 25 } : new[] { 25, 100 })
            {
                Assert.True(await cache.InvalidateUsersAfterCommitAsync([_userId]));
                await MeasureBurst(round, count, cold: true);
            }

            await MeasureBurst(round, 100, cold: false);
        }

        if (Environment.GetEnvironmentVariable("PERMISSION_17G2_PROFILE") is { Length: > 0 } profile)
            await ProfileRetryPolicies(profile, token);

        async Task MeasureBurst(int round, int count, bool cold)
        {
            var before = _sql.Snapshot;
            var redisBefore = await RedisScriptCalls();
            var delay = cold ? _gate.HoldNext() : null;
            var requests = new List<Task<double>>(count) { Read(0) };
            try
            {
                if (delay is not null)
                    await delay.Reached.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
                requests.AddRange(Enumerable.Range(1, count - 1).Select(Read));
                if (delay is not null)
                {
                    await Task.Delay(250, token);
                    Assert.Equal(1, _sql.Snapshot.Permission - before.Permission);
                }
            }
            finally
            {
                delay?.Resume.TrySetResult();
                await Task.WhenAll(requests);
            }

            var timings = requests.Select(request => request.Result).Order().ToArray();
            var sql = _sql.Snapshot.Permission - before.Permission;
            var redis = await RedisScriptCalls() - redisBefore;
            Assert.Equal(cold ? 1 : 0, sql);
            Assert.Equal(0, _sql.Snapshot.Other - before.Other);
            if (!cold)
                Assert.Equal(count, redis);
            var phase = cold ? "cold" : "warm";
            _output.WriteLine(FormattableString.Invariant(
                $"17B round={round} {phase} n={count} p95={timings[(int)Math.Ceiling(count * .95) - 1]:F3}ms Redis={redis} SQL={sql}"));
        }

        async Task<double> Read(int index)
        {
            var started = Stopwatch.GetTimestamp();
            await Check(index % 2 == 0 ? _client : _other, HttpStatusCode.OK);
            return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
    }

    [PermissionServicesFact]
    public async Task Stalled_refill_caps_wait_honors_cancellation_and_cannot_publish_after_lease_loss()
    {
        const int ttlSeconds = 2;
        var first = CreateHost(ttlSeconds: ttlSeconds, retryDelayMs: 10_000);
        var second = CreateHost(ttlSeconds: ttlSeconds, retryDelayMs: 10_000);
        using var ownerClient = CreateClient(first);
        using var followerClient = CreateClient(second);
        await Check(ownerClient, HttpStatusCode.Forbidden);
        await Check(followerClient, HttpStatusCode.Forbidden);
        await ChangeUser(second, (users, user) => users.AddClaimAsync(user, WeatherClaim));

        var measurements = new ConcurrentQueue<(string Name, double Value, int TagCount)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, active) =>
        {
            if (instrument.Meter.Name == RedisPermissionCache.MeterName)
                active.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, value, tags.Length)));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, value, tags.Length)));
        listener.Start();

        var token = TestContext.Current.CancellationToken;
        var cache = second.Services.GetRequiredService<RedisPermissionCache>();
        var environment = second.Services.GetRequiredService<IHostEnvironment>();
        var keys = new PermissionCacheKeys($"{_instance}-{ttlSeconds}", environment.ApplicationName, environment.EnvironmentName);
        var entry = keys.ScriptKeys(_userId, WeatherClaim.Type)[2];
        var before = _sql.Snapshot.Permission;
        var delay = _gate.HoldNext();
        var owner = Check(ownerClient, HttpStatusCode.Forbidden);
        try
        {
            await delay.Reached.Task.WaitAsync(TimeSpan.FromSeconds(5), token);

            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var redisBefore = await RedisScriptCalls();
            var canceled = cache.GetAsync(_userId, WeatherClaim.Type,
                _ => throw new InvalidOperationException("A canceled follower must not refill."), cancellation.Token);
            var started = Stopwatch.StartNew();
            try
            {
                while (await RedisScriptCalls() == redisBefore && started.Elapsed < TimeSpan.FromSeconds(1))
                    await Task.Delay(10, token);
                Assert.Equal(redisBefore + 1, await RedisScriptCalls());
            }
            finally
            {
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.WaitAsync(TimeSpan.FromSeconds(1), token));
            }

            // Revoke directly through EF to exercise lease expiry independently of generation invalidation.
            await using var scope = second.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await db.UserClaims.Where(claim => claim.UserId == _userId && claim.ClaimType == WeatherClaim.Type)
                .ExecuteDeleteAsync(token));

            redisBefore = await RedisScriptCalls();
            started.Restart();
            await Check(followerClient, HttpStatusCode.Forbidden).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(redisBefore + 1, await RedisScriptCalls());
            Assert.False(await _redis.GetDatabase().KeyExistsAsync(entry));
            _output.WriteLine(FormattableString.Invariant($"17B stalled follower={started.Elapsed.TotalMilliseconds:F3}ms Redis=1 fallback SQL=1"));
        }
        finally
        {
            delay.Resume.TrySetResult();
            await owner;
        }

        Assert.Equal(3, _sql.Snapshot.Permission - before);
        Assert.False(await _redis.GetDatabase().KeyExistsAsync(entry));
        Assert.All(measurements, measurement => Assert.Equal(0, measurement.TagCount));
        Assert.Equal(2, measurements.Count(measurement => measurement.Name == "permission_cache.wait.duration"));
        Assert.DoesNotContain(measurements, measurement => measurement.Name == "permission_cache.retries");
        Assert.Equal(2, measurements.Where(item => item.Name == "permission_cache.timeout_fallbacks").Sum(item => item.Value));
        Assert.Equal(1, measurements.Where(item => item.Name == "permission_cache.sql_refills").Sum(item => item.Value));

        await Check(followerClient, HttpStatusCode.Forbidden);
        await Check(ownerClient, HttpStatusCode.Forbidden);
        Assert.Equal(4, _sql.Snapshot.Permission - before);
    }

    [PermissionServicesFact(needsDocker: true)]
    public async Task Absolute_expiry_bounds_out_of_band_writes_and_failed_invalidation()
    {
        await VerifyDisposableContainer("PERMISSION_TEST_REDIS_CONTAINER");
        var shortTtl = CreateHost(ttlSeconds: 2);
        using var client = CreateClient(shortTtl);
        await ChangeUser(shortTtl, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(client, HttpStatusCode.OK);
        var sinceWarm = Stopwatch.StartNew();
        await using (var scope = _second.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await db.UserClaims
                .Where(claim => claim.UserId == _userId && claim.ClaimType == WeatherClaim.Type)
                .ExecuteDeleteAsync());
        }
        // A hit halfway through the lifetime must not push the original deadline out.
        await Task.Delay(TimeSpan.FromSeconds(1));
        await Check(client, HttpStatusCode.OK);
        await WaitForExpiry(sinceWarm, client);

        await ChangeUser(shortTtl, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(client, HttpStatusCode.OK);
        sinceWarm.Restart();
        var admin = _redis.GetDatabase();
        var failures = new ConcurrentQueue<string>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, observer) =>
            {
                if (instrument.Meter.Name == RedisPermissionCache.MeterName &&
                    instrument.Name == "permission_cache.invalidation.failures")
                    observer.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, count, tags, _) =>
        {
            Assert.Equal(1, count);
            var tag = Assert.Single(tags.ToArray());
            Assert.Equal("scope", tag.Key);
            failures.Enqueue(Assert.IsType<string>(tag.Value));
        });
        listener.Start();
        await admin.ExecuteAsync("ACL", "SETUSER", "default", "-del", "-unlink");
        try
        {
            await ChangeUser(shortTtl, (users, user) => users.RemoveClaimAsync(user, WeatherClaim));
            var invalidation = shortTtl.Services.GetRequiredService<RedisPermissionCache>();
            Assert.False(await invalidation.InvalidateAllAfterCommitAsync());
            Assert.Equal(new[] { "users", "all" }, failures.ToArray());
            await Check(client, HttpStatusCode.OK);
        }
        finally
        {
            await admin.ExecuteAsync("ACL", "SETUSER", "default", "+del", "+unlink");
        }
        await WaitForExpiry(sinceWarm, client);
    }

    [PermissionServicesFact(needsDocker: true)]
    public async Task Permission_outbox_redelivers_after_redis_outage_before_ttl_on_two_hosts()
    {
        await VerifyDisposableContainer("PERMISSION_TEST_REDIS_CONTAINER");
        const int ttl = 60;
        var logs = new PermissionOutboxLogs();
        var writer = CreateHost(ttlSeconds: ttl, outboxLogs: logs);
        using var writerClient = CreateClient(writer);
        var measurements = new ConcurrentQueue<(string Name, double Value, KeyValuePair<string, object?>[] Tags)>();
        using var meter = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == OutboxDispatcher.MeterName)
                    listener.EnableMeasurementEvents(instrument);
            }
        };
        meter.SetMeasurementEventCallback<long>((instrument, value, tags, _) => measurements.Enqueue((instrument.Name, value, tags.ToArray())));
        meter.SetMeasurementEventCallback<double>((instrument, value, tags, _) => measurements.Enqueue((instrument.Name, value, tags.ToArray())));
        meter.Start();

        await using var scope = writer.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var initialClaims = new[] { WeatherClaim, RevokeClaim }.Select(claim => new UserClaimRecord
        {
            UserId = _userId, ClaimType = claim.Type, ClaimValue = claim.Value
        }).ToArray();
        db.UserClaims.AddRange(initialClaims);
        Assert.Equal(2, await db.SaveChangesAsync());
        var messages = db.Set<OutboxMessage>();
        var seed = await messages.AsNoTracking().SingleAsync();
        // Keep the worker outcome specific to the revocation.
        Assert.Equal(1, await messages.Where(row => row.Id == seed.Id).ExecuteDeleteAsync());

        var warmed = Stopwatch.StartNew();
        await Check(writerClient, HttpStatusCode.OK);
        var admin = _redis.GetDatabase();
        var environment = writer.Services.GetRequiredService<IHostEnvironment>();
        var keys = new PermissionCacheKeys($"{_instance}-{ttl}", environment.ApplicationName, environment.EnvironmentName);
        var generation = keys.UserGeneration(_userId);
        var originalGeneration = await admin.StringGetAsync(generation);
        Assert.True(originalGeneration.HasValue);

        async Task RemoveClaims()
        {
            db.UserClaims.RemoveRange(await db.UserClaims.Where(claim => claim.UserId == _userId).ToArrayAsync());
            Assert.Equal(2, await db.SaveChangesAsync());
        }

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await RemoveClaims();
            Assert.Equal(1, await messages.CountAsync());
            await transaction.RollbackAsync();
        }
        Assert.Equal(0, await messages.CountAsync());
        Assert.Equal(originalGeneration, await admin.StringGetAsync(generation));
        Assert.Equal(2, await db.UserClaims.CountAsync(claim => claim.UserId == _userId));

        // Even a DEL sent just before a Redis timeout cannot invalidate when Redis resumes.
        await admin.ExecuteAsync("ACL", "SETUSER", "default", "-del", "-unlink");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        async Task<OutboxMessage> WaitForMessage(Func<OutboxMessage, bool> ready)
        {
            while (true)
            {
                var row = await messages.AsNoTracking().SingleAsync(deadline.Token);
                if (ready(row))
                    return row;
                await Task.Delay(50, deadline.Token);
            }
        }

        try
        {
            await Docker("pause");
            try
            {
                await RemoveClaims();
                Assert.False(await db.UserClaims.AnyAsync(claim => claim.UserId == _userId));
                Assert.False((await messages.AsNoTracking().SingleAsync()).ProcessedAtUtc.HasValue);
                Assert.Contains(logs.Entries, entry => entry.Category == nameof(RedisPermissionCache));
                using var denied = await writerClient.PostAsync($"/api/v1/Account/Revoke/{_userId}", null);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            }
            finally
            {
                await Docker("unpause");
            }

            await using var worker = CreateHost(ttlSeconds: ttl, outboxEnabled: true, outboxLogs: logs);
            using var workerClient = CreateClient(worker);
            var failed = await WaitForMessage(row => row.AttemptCount > 0);
            Assert.Equal(OutboxFailureCode.DeliveryFailed, failed.LastFailureCode);
            Assert.Null(failed.ProcessedAtUtc);
            Assert.Equal(_userId, JsonSerializer.Deserialize<PermissionInvalidationV1>(failed.Payload)!.UserId);
            Assert.Equal(originalGeneration, await admin.StringGetAsync(generation));
            await CheckBothHostsUseWarmCache(writerClient, workerClient, HttpStatusCode.OK);
            await admin.ExecuteAsync("ACL", "SETUSER", "default", "+del", "+unlink");

            var delivered = await WaitForMessage(row => row.ProcessedAtUtc is not null);
            Assert.Equal(failed.Id, delivered.Id);
            Assert.True(delivered.AttemptCount >= 2);
            await Check(writerClient, HttpStatusCode.Forbidden);
            await Check(workerClient, HttpStatusCode.Forbidden);
            Assert.True(warmed.Elapsed < TimeSpan.FromSeconds(ttl));
            _output.WriteLine(FormattableString.Invariant($"17G: both hosts refreshed after {warmed.Elapsed.TotalSeconds:F2}s (TTL {ttl}s)."));

            // Simulate a stale repeat after a newer grant. The handler can only cause a SQL refill.
            db.UserClaims.Add(new UserClaimRecord
            {
                UserId = _userId, ClaimType = WeatherClaim.Type, ClaimValue = WeatherClaim.Value
            });
            Assert.Equal(1, await db.SaveChangesAsync());
            await Check(writerClient, HttpStatusCode.OK);
            await using var deliveryScope = worker.Services.CreateAsyncScope();
            var handler = deliveryScope.ServiceProvider.GetRequiredKeyedService<IOutboxHandler>(
                (delivered.Type, delivered.SchemaVersion));
            Assert.Null(await handler.HandleAsync(delivered, deadline.Token));
            await Check(workerClient, HttpStatusCode.OK);
            Assert.Equal(1, await db.UserClaims.CountAsync(claim => claim.UserId == _userId));
            Assert.Equal(2, await messages.CountAsync());
            Assert.False(await db.Set<OutboxConsumerReceipt>().AnyAsync());
            Assert.False(await db.Set<PasswordChangedDemoEffect>().AnyAsync());

            foreach (var name in new[] { "outbox.backlog", "outbox.oldest_pending.age", "outbox.delivery.duration",
                         "outbox.delivery.age", "outbox.delivery.failures", "outbox.delivery.retries" })
                Assert.Contains(measurements, measure => measure.Name == name && measure.Value > 0);

            Assert.Contains(measurements, measure => measure.Name == "outbox.delivery.failures" &&
                measure.Tags.Length == 1 && Equals(measure.Tags[0].Value, nameof(OutboxFailureCode.DeliveryFailed)));
            foreach (var measure in measurements)
            {
                if (measure.Name == "outbox.delivery.failures")
                {
                    var tag = Assert.Single(measure.Tags);
                    Assert.Equal("failure_code", tag.Key);
                    Assert.Contains(tag.Value, Enum.GetNames<OutboxFailureCode>());
                }
                else
                    Assert.Empty(measure.Tags);
            }

            Assert.Contains(logs.Entries, entry => entry.Category == nameof(OutboxDispatcher));
            foreach (var entry in logs.Entries)
            {
                Assert.Null(entry.Exception);
                Assert.False(new[] { _userId.ToString(), _userId.ToString("N"), _token, _secret, _encryption,
                    WeatherClaim.Value, RevokeClaim.Value, RedisEndpoint, generation.ToString(), failed.Payload,
                    SqlEndpoint, UserName, _instance, JsonSerializer.Deserialize<PermissionInvalidationV1>(failed.Payload)!.Destination
                    }.Any(value => entry.Message.Contains(value, StringComparison.OrdinalIgnoreCase)),
                    "The invalidation log included sensitive data.");
            }
        }
        finally
        {
            await admin.ExecuteAsync("ACL", "SETUSER", "default", "+del", "+unlink");
        }
    }

    [PermissionServicesFact]
    public async Task Disabled_worker_preserves_fast_invalidation_and_drift_requires_matching_namespace_for_replay()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var redis = _redis.GetDatabase();
        var environment = _first.Services.GetRequiredService<IHostEnvironment>();
        var matchingKey = new PermissionCacheKeys($"{_instance}-30", environment.ApplicationName, environment.EnvironmentName)
            .UserGeneration(_userId);
        var driftedKey = new PermissionCacheKeys($"{_instance}-30-drift", environment.ApplicationName, environment.EnvironmentName)
            .UserGeneration(_userId);
        Assert.DoesNotContain(_first.Services.GetServices<IHostedService>(), service => service is OutboxDispatcher);

        await ChangeUser(_first, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        var granted = await redis.StringGetAsync(matchingKey);
        Assert.True(granted.HasValue);
        await using var wrong = CreateHost(namespaceSuffix: "-drift");
        using var wrongClient = CreateClient(wrong);
        await Check(wrongClient, HttpStatusCode.OK);
        var drifted = await redis.StringGetAsync(driftedKey);
        Assert.True(drifted.HasValue);

        await ChangeUser(_first, (users, user) => users.RemoveClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.Forbidden);
        var revoked = await redis.StringGetAsync(matchingKey);
        Assert.True(revoked.HasValue);
        Assert.NotEqual(granted, revoked);

        await using var scope = _first.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = db.Set<OutboxMessage>().AsNoTracking();
        var pending = await rows.ToArrayAsync(token);
        Assert.Equal(2, pending.Length);
        Assert.All(pending, row =>
        {
            Assert.Equal(0, row.AttemptCount);
            Assert.Null(row.LeaseOwner);
            Assert.Null(row.ProcessedAtUtc);
            Assert.Null(row.DeadLetteredAtUtc);
        });

        var logs = new PermissionOutboxLogs();
        await using (var driftedWorker = CreateHost(outboxEnabled: true, outboxLogs: logs, namespaceSuffix: "-drift"))
        {
            using var driftedClient = CreateClient(driftedWorker);
            await WaitForRows(row => row.DeadLetteredAtUtc is not null);
            Assert.All(await rows.ToArrayAsync(token), row =>
            {
                Assert.Equal(OutboxFailureCode.Rejected, row.LastFailureCode);
                Assert.Equal(1, row.AttemptCount);
                Assert.Null(row.ProcessedAtUtc);
                Assert.Null(row.LeaseOwner);
            });
            Assert.Equal(revoked, await redis.StringGetAsync(matchingKey));
            Assert.Equal(drifted, await redis.StringGetAsync(driftedKey));
        }

        Assert.Equal(2, logs.Entries.Count);
        foreach (var entry in logs.Entries)
        {
            Assert.Equal(nameof(OutboxDispatcher), entry.Category);
            Assert.Null(entry.Exception);
            Assert.Equal(new[] { "Diagnostic", "MessageId", "FailureCode", "{OriginalFormat}" },
                entry.Properties.Select(property => property.Key));
            Assert.Contains(entry.Properties, property => property.Key == "FailureCode" &&
                Equals(property.Value, OutboxFailureCode.Rejected));
            var privateValues = new[] { _instance, _userId.ToString(), _userId.ToString("N"), RedisEndpoint, SqlEndpoint }
                .Concat(pending.Select(row => JsonSerializer.Deserialize<PermissionInvalidationV1>(row.Payload)!.Destination));
            Assert.DoesNotContain(privateValues, value => entry.Message.Contains(value, StringComparison.OrdinalIgnoreCase));
        }

        await using var matchingWorker = CreateHost(outboxEnabled: true);
        using var matchingClient = CreateClient(matchingWorker);
        var replay = scope.ServiceProvider.GetRequiredService<IOutboxReplay>();
        foreach (var row in pending)
            Assert.True(await replay.ReplayAsync(row.Id, token));
        await WaitForRows(row => row.ProcessedAtUtc is not null);
        foreach (var row in pending)
        {
            var processed = await rows.SingleAsync(candidate => candidate.Id == row.Id, token);
            Assert.Equal(row.Payload, processed.Payload);
            Assert.Equal(1, processed.AttemptCount);
            Assert.Null(processed.LastFailureCode);
        }
        Assert.False(await redis.KeyExistsAsync(matchingKey));
        Assert.Equal(drifted, await redis.StringGetAsync(driftedKey));
        await Check(_client, HttpStatusCode.Forbidden);
        await Check(matchingClient, HttpStatusCode.Forbidden);
        Assert.False(await db.Set<OutboxConsumerReceipt>().AnyAsync(token));
        Assert.False(await db.Set<PasswordChangedDemoEffect>().AnyAsync(token));

        async Task WaitForRows(Func<OutboxMessage, bool> ready)
        {
            while ((await rows.ToArrayAsync(token)).Count(ready) != pending.Length)
                await Task.Delay(30, token);
        }
    }

    [PermissionServicesFact]
    public async Task Global_invalidation_is_transactional_and_savepoint_rollback_keeps_generation()
    {
        await Check(_client, HttpStatusCode.Forbidden);
        var admin = _redis.GetDatabase();
        var environment = _second.Services.GetRequiredService<IHostEnvironment>();
        var generation = new PermissionCacheKeys($"{_instance}-30", environment.ApplicationName, environment.EnvironmentName)
            .SharedGeneration;
        var before = await admin.StringGetAsync(generation);
        Assert.True(before.HasValue);
        await using var scope = _second.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var roleId = await db.Roles.Select(role => role.Id).SingleAsync();
        var messages = db.Set<OutboxMessage>();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await transaction.CreateSavepointAsync("BeforePermission");
            db.RoleClaims.Add(new RoleClaimRecord { RoleId = roleId, ClaimType = WeatherClaim.Type, ClaimValue = WeatherClaim.Value });
            Assert.Equal(1, await db.SaveChangesAsync());
            Assert.Null(JsonSerializer.Deserialize<PermissionInvalidationV1>((await messages.SingleAsync()).Payload)!.UserId);
            Assert.Equal(before, await admin.StringGetAsync(generation));
            await transaction.RollbackToSavepointAsync("BeforePermission");
            await transaction.CommitAsync();
        }
        Assert.False(await messages.AnyAsync());
        Assert.False(await db.RoleClaims.AnyAsync());
        Assert.Equal(before, await admin.StringGetAsync(generation));

        db.RoleClaims.Add(new RoleClaimRecord { RoleId = roleId, ClaimType = WeatherClaim.Type, ClaimValue = WeatherClaim.Value });
        Assert.Equal(1, db.SaveChanges());
        var committed = await messages.SingleAsync();
        Assert.Null(JsonSerializer.Deserialize<PermissionInvalidationV1>(committed.Payload)!.UserId);
        Assert.False(await admin.KeyExistsAsync(generation));

        await Check(_client, HttpStatusCode.Forbidden);
        Assert.True(await admin.KeyExistsAsync(generation));
        var handler = scope.ServiceProvider.GetRequiredKeyedService<IOutboxHandler>((committed.Type, committed.SchemaVersion));
        Assert.Null(await handler.HandleAsync(committed, TestContext.Current.CancellationToken));
        Assert.False(await admin.KeyExistsAsync(generation));
    }

    [PermissionServicesFact]
    public async Task Failed_permission_save_without_savepoint_cannot_commit_a_partial_batch()
    {
        await using var scope = _second.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.AutoSavepointsEnabled = false;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.RoleClaims.Add(new RoleClaimRecord
            {
                RoleId = Guid.NewGuid(), ClaimType = WeatherClaim.Type, ClaimValue = WeatherClaim.Value
            });
            var saveFailure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var commitFailure = await Assert.ThrowsAsync<DbUpdateException>(() => transaction.CommitAsync());
            Assert.Same(saveFailure, commitFailure);
            await transaction.RollbackAsync();
        }
        Assert.False(await db.Set<OutboxMessage>().AnyAsync());
        Assert.False(await db.RoleClaims.AnyAsync());
    }

    [PermissionServicesFact(needsDocker: true)]
    public async Task Redis_outage_falls_back_to_sql_denies_on_sql_failure_and_recovers()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        await Docker("pause");
        try
        {
            var before = _sql.Snapshot;
            await Check(_client, HttpStatusCode.OK);
            Assert.Equal(1, _sql.Snapshot.Permission - before.Permission);
            using (_permissionReadFailure.Enable())
            {
                await Check(_client, HttpStatusCode.Forbidden);
                using var denied = await _client.PostAsync($"/api/v1/Account/Revoke/{_userId}", null);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            }
            Assert.Equal(2, _permissionReadFailure.Attempts);
            await Check(_client, HttpStatusCode.OK);
        }
        finally
        {
            await Docker("unpause");
        }

        // The original host must resume serving permissions from Redis after the pause.
        var recovery = Stopwatch.StartNew();
        int permissionReads;
        do
        {
            var before = _sql.Snapshot.Permission;
            await Check(_client, HttpStatusCode.OK);
            permissionReads = _sql.Snapshot.Permission - before;
            if (permissionReads == 0)
                break;

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        } while (recovery.Elapsed < TimeSpan.FromSeconds(10));

        Assert.Equal(0, permissionReads);
    }

    [PermissionServicesFact(needsDocker: true, needsSqlDocker: true)]
    public async Task Simultaneous_sql_and_redis_outage_denies_and_both_hosts_recover()
    {
        const string sqlContainer = "PERMISSION_TEST_SQL_CONTAINER";
        var outageHost = CreateHost(sqlCommandTimeout: 2);
        using var client = CreateClient(outageHost);
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(client, HttpStatusCode.OK);
        await Check(_other, HttpStatusCode.OK);

        await Docker("pause");
        try
        {
            await Docker("pause", sqlContainer);
            try
            {
                await Check(client, HttpStatusCode.Forbidden);
                using var denied = await client.PostAsync($"/api/v1/Account/Revoke/{_userId}", null);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            }
            finally
            {
                await Docker("unpause", sqlContainer);
            }
        }
        finally
        {
            await Docker("unpause");
        }

        await using var scope = _second.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database;
        var recovery = Stopwatch.StartNew();
        var sqlReady = false;
        do
        {
            sqlReady = await database.CanConnectAsync(TestContext.Current.CancellationToken);
            if (sqlReady)
                break;

            await Task.Delay(TimeSpan.FromMilliseconds(250), TestContext.Current.CancellationToken);
        } while (recovery.Elapsed < TimeSpan.FromSeconds(20));
        Assert.True(sqlReady, "SQL Server did not recover after the outage.");
        await CheckBothHostsUseWarmCache(client, HttpStatusCode.OK);

        await ChangeUser(_second, (users, user) => users.RemoveClaimAsync(user, WeatherClaim));
        await Check(client, HttpStatusCode.Forbidden);
        await Check(_other, HttpStatusCode.Forbidden);
        await CheckBothHostsUseWarmCache(client, HttpStatusCode.Forbidden);
    }

    [PermissionServicesFact]
    public async Task A_sensitive_read_with_a_warm_grant_denies_after_its_own_sql_deadline_and_recovers()
    {
        await ChangeUser(_second, (users, user) => users.AddClaimAsync(user, WeatherClaim));
        await Check(_client, HttpStatusCode.OK);
        await using var scope = _first.Services.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IRequestPermissionLookup>();
        var token = TestContext.Current.CancellationToken;
        var before = _sql.Snapshot.Permission;
        var delay = _gate.HoldNext();
        var started = Stopwatch.StartNew();
        var allowed = lookup.HasPermissionAsync(_userId, WeatherClaim.Value, allowCaching: false, token);
        try
        {
            await delay.Reached.Task.WaitAsync(TimeSpan.FromSeconds(3), token);
            Assert.False(await allowed.WaitAsync(TimeSpan.FromSeconds(8), token));
            Assert.InRange(started.Elapsed.TotalSeconds, 4.8, 8);
            Assert.Equal(1, _sql.Snapshot.Permission - before);
        }
        finally
        {
            delay.Resume.TrySetResult();
            await allowed;
        }

        Assert.True(await lookup.HasPermissionAsync(_userId, WeatherClaim.Value, allowCaching: false, token));
        Assert.Equal(2, _sql.Snapshot.Permission - before);
    }

    private Task CheckBothHostsUseWarmCache(HttpClient client, HttpStatusCode expected) =>
        CheckBothHostsUseWarmCache(client, _other, expected);

    private async Task CheckBothHostsUseWarmCache(HttpClient client, HttpClient other, HttpStatusCode expected)
    {
        var recovery = Stopwatch.StartNew();
        do
        {
            var before = _sql.Snapshot.Permission;
            await Check(client, expected);
            await Check(other, expected);
            if (_sql.Snapshot.Permission == before)
                return;

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        } while (recovery.Elapsed < TimeSpan.FromSeconds(10));

        Assert.Fail("Both hosts did not recover Redis cache hits.");
    }

    private WebApplicationFactory<Program> CreateHost(bool cacheEnabled = true, int ttlSeconds = 30,
        bool useTokenClaim = false, int? retryDelayMs = null, int? sqlCommandTimeout = null,
        bool outboxEnabled = false, PermissionOutboxLogs? outboxLogs = null,
        int? minimumRetryDelayMs = null, int redisAsyncTimeoutMs = 500, string namespaceSuffix = "")
    {
        var sql = new SqlConnectionStringBuilder(SqlEndpoint)
        {
            InitialCatalog = _database,
            AttachDBFilename = string.Empty,
            ConnectTimeout = 2
        };
        var redis = ConfigurationOptions.Parse(RedisEndpoint);
        redis.AsyncTimeout = redisAsyncTimeoutMs;
        redis.ConnectTimeout = 1000;
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:SqlServer"] = sql.ConnectionString,
            ["SiteSettings:JwtSettings:SecretKey"] = _secret,
            ["SiteSettings:JwtSettings:EncryptKey"] = _encryption,
            ["SiteSettings:UseTokenClaim"] = useTokenClaim.ToString(),
            ["SiteSettings:RedisSettings:IsEnabled"] = "true",
            ["SiteSettings:RedisSettings:Connection"] = redis.ToString(includePassword: true),
            ["SiteSettings:RedisSettings:InstanceName"] = $"{_instance}-{ttlSeconds}{namespaceSuffix}",
            ["SiteSettings:PermissionCache:IsEnabled"] = cacheEnabled.ToString(),
            ["SiteSettings:OutboxDispatcher:IsEnabled"] = outboxEnabled.ToString(),
            ["SiteSettings:PermissionCache:AbsoluteTtlSeconds"] = ttlSeconds.ToString()
        };
        if (retryDelayMs is int delay)
        {
            settings["SiteSettings:PermissionCache:MinRetryDelayMilliseconds"] = (minimumRetryDelayMs ?? delay).ToString();
            settings["SiteSettings:PermissionCache:MaxRetryDelayMilliseconds"] = delay.ToString();
        }
        var factory = new TestingApiFactory("Testing", settings);
        var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var options = services.Single(service => service.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
            services.Replace(ServiceDescriptor.Scoped(provider =>
                new DbContextOptionsBuilder<ApplicationDbContext>(
                    (DbContextOptions<ApplicationDbContext>)options.ImplementationFactory!(provider))
                    .UseSqlServer(sqlOptions => sqlOptions.CommandTimeout(sqlCommandTimeout))
                    .AddInterceptors(_sql, _permissionReadFailure).Options));
            services.AddSingleton(_gate);
            if (outboxLogs is not null)
            {
                services.AddSingleton<ILogger<RedisPermissionCache>>(outboxLogs.For<RedisPermissionCache>());
                services.AddSingleton<ILogger<OutboxDispatcher>>(outboxLogs.For<OutboxDispatcher>());
            }
            services.Decorate<IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>, GatedClaimsHandler>();
            services.AddControllers().AddApplicationPart(typeof(PermissionTestController).Assembly);
        }));
        _hosts.Add(factory);
        return host;
    }

    private HttpClient CreateClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return client;
    }

    private static async Task Check(HttpClient client, HttpStatusCode expected, string route = Weather)
    {
        using var response = await client.GetAsync(route);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task ChangeUser(WebApplicationFactory<Program> host, Func<UserManager<IdentityUserRecord>, IdentityUserRecord, Task<IdentityResult>> change)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
        var user = (await users.FindByIdAsync(_userId.ToString()))!;
        Assert.True((await change(users, user)).Succeeded);
    }

    private async Task ChangeRole(Func<RoleManager<IdentityRoleRecord>, IdentityRoleRecord, Task<IdentityResult>> change)
    {
        await using var scope = _second.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
        var role = (await roles.FindByNameAsync("Weather"))!;
        Assert.True((await change(roles, role)).Succeeded);
    }

    private async Task Measure(string label, HttpClient client, int permissionSql, int expectedRedisCalls)
    {
        var before = _sql.Snapshot;
        var redisBefore = await RedisScriptCalls();
        var timings = new double[100];
        for (var i = 0; i < timings.Length; i++)
        {
            var started = Stopwatch.GetTimestamp();
            await Check(client, HttpStatusCode.OK);
            timings[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(timings);
        var after = _sql.Snapshot;
        var redisCalls = await RedisScriptCalls() - redisBefore;
        var hits = redisCalls == timings.Length ? timings.Length - (after.Permission - before.Permission) : 0;
        _output.WriteLine($"{label}: permission SQL {after.Permission - before.Permission}; other SQL {after.Other - before.Other}; " +
            $"hits {hits}/100; mean {timings.Average():F3} ms; p50 {(timings[49] + timings[50]) / 2:F3} ms; p95 {timings[94]:F3} ms.");
        Assert.Equal(permissionSql, after.Permission - before.Permission);
        Assert.Equal(0, after.Other - before.Other);
        Assert.Equal(expectedRedisCalls, redisCalls);
    }

    private async Task<long> RedisScriptCalls()
    {
        var info = (string)(await _redis.GetDatabase().ExecuteAsync("INFO", "commandstats"))!;
        return Regex.Matches(info, @"cmdstat_eval(?:sha)?:calls=(\d+)").Sum(match => long.Parse(match.Groups[1].Value));
    }

    private async Task WaitForExpiry(Stopwatch sinceWarm, HttpClient client)
    {
        var remaining = TimeSpan.FromMilliseconds(2250) - sinceWarm.Elapsed;
        if (remaining > TimeSpan.Zero)
            await Task.Delay(remaining);
        var before = _sql.Snapshot;
        await Check(client, HttpStatusCode.Forbidden);
        Assert.Equal(1, _sql.Snapshot.Permission - before.Permission);
    }

    private static async Task Docker(string operation, string containerVariable = "PERMISSION_TEST_REDIS_CONTAINER")
    {
        // Docker does not report published ports for some paused containers.
        var containerId = await VerifyDisposableContainer(containerVariable, verifyPort: operation == "pause");
        await RunDocker(operation, containerId);
    }

    private static async Task<string> VerifyDisposableContainer(string containerVariable, bool verifyPort = true)
    {
        var marker = Environment.GetEnvironmentVariable("PERMISSION_TEST_RUN");
        var containerId = Environment.GetEnvironmentVariable(containerVariable);
        if (!Guid.TryParseExact(marker, "N", out _) || containerId is null ||
            !Regex.IsMatch(containerId, @"\A[a-f0-9]{64}\z"))
            throw new InvalidOperationException("Fault injection requires a container created by the isolated runner.");

        var label = await RunDocker("inspect", "--format", """{{index .Config.Labels "sample-ddd.integration-run"}}""", containerId);
        if (label != marker)
            throw new InvalidOperationException("Fault injection could not verify container ownership.");
        if (!verifyPort)
            return containerId;

        var isRedis = containerVariable == "PERMISSION_TEST_REDIS_CONTAINER";
        var servicePort = isRedis ? "6379/tcp" : "1433/tcp";
        var binding = await RunDocker("port", containerId, servicePort);
        var expected = isRedis ? ConfigurationOptions.Parse(RedisEndpoint).EndPoints.Single().ToString() :
            new SqlConnectionStringBuilder(SqlEndpoint).DataSource.Replace(',', ':');
        if (!binding.StartsWith("127.0.0.1:", StringComparison.Ordinal) || binding != expected)
            throw new InvalidOperationException("Fault injection could not verify the container endpoint.");

        return containerId;
    }

    private static async Task<string> RunDocker(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("docker")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await errors;
        Assert.Equal(0, process.ExitCode);
        return (await output).Trim();
    }

    private sealed class PermissionOutboxLogs
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public sealed record LogEntry(string Category, string Message, Exception? Exception,
            KeyValuePair<string, object?>[] Properties);

        public ILogger<T> For<T>() => new CapturingLogger<T>(Entries);

        private sealed class CapturingLogger<T>(ConcurrentQueue<LogEntry> entries) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => entries.Enqueue(new(typeof(T).Name,
                    formatter(state, exception), exception, state is IEnumerable<KeyValuePair<string, object?>> properties
                        ? properties.ToArray() : []));
        }
    }

    private sealed class SqlCounts : DbCommandInterceptor
    {
        private int _permission;
        private int _other;
        public (int Permission, int Other) Snapshot => (Volatile.Read(ref _permission), Volatile.Read(ref _other));

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("-- Effective permissions", StringComparison.Ordinal))
                Interlocked.Increment(ref _permission);
            else
                Interlocked.Increment(ref _other);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _other);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _other);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class QueryGate
    {
        internal sealed record Delay(TaskCompletionSource Reached, TaskCompletionSource Resume);
        private Delay? _next;

        internal Delay HoldNext() => _next = new Delay(new(TaskCreationOptions.RunContinuationsAsynchronously),
            new(TaskCreationOptions.RunContinuationsAsynchronously));

        internal Delay? TakeNext() => Interlocked.Exchange(ref _next, null);
    }

    private sealed class GatedClaimsHandler(IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>> inner, QueryGate gate)
        : IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>
    {
        public async Task<FluentResult<List<ClaimDto>>> Handle(GetClaimsByTypeQuery request, CancellationToken cancellationToken)
        {
            var delay = gate.TakeNext();
            var result = await inner.Handle(request, cancellationToken);
            if (delay is not null)
            {
                delay.Reached.TrySetResult();
                await delay.Resume.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
}

// The lifecycle cases use the same Redis container that the permission cases pause.
[CollectionDefinition(nameof(DisposableRedisCollection), DisableParallelization = true)]
public sealed class DisposableRedisCollection;

public sealed class PermissionServicesFactAttribute : FactAttribute, IRealServiceTest
{
    public PermissionServicesFactAttribute(bool needsDocker = false, bool needsSqlDocker = false,
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERMISSION_TEST_SQL")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERMISSION_TEST_REDIS")) ||
            (needsDocker && (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERMISSION_TEST_REDIS_CONTAINER")) ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERMISSION_TEST_RUN")))) ||
            (needsSqlDocker && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERMISSION_TEST_SQL_CONTAINER"))))
            Skip = "Requires disposable SQL Server and Redis. Outage cases also require the affected disposable Docker container names.";
    }
}

[ApiController]
[ApiVersionNeutral]
[Route("permission-test/two-filters")]
public sealed class PermissionTestController : ControllerBase
{
    [HttpGet]
    [TestWeatherPermission]
    [CustomAuthorize("Account.Revoke", AllowPermissionCaching = true)]
    public IActionResult Get() => Ok();
}

public sealed class TestWeatherPermissionAttribute : CustomAuthorizeAttribute
{
    public TestWeatherPermissionAttribute() : base("WeatherForecast.Get") => AllowPermissionCaching = true;
}
