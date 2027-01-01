using Application.Accounts.Login;
using Application.Accounts.Register;
using Application.Accounts.Refresh;
using Application.Accounts.Revoke;
using Application.Accounts.ChangePassword;
using Application.Accounts.GetClaims;
using Application.Accounts.Dtos;
using System.Security.Claims;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Application.Common.Exceptions;
using Application.Abstractions;
using Infrastructure.Identity;
using SharedKernel.Results;
using Infrastructure.Configuration;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.Events;
using Infrastructure.Identity.Persistence;
using Infrastructure.Persistence;
using Application.Messaging;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Assert = Xunit.Assert;

namespace Api.IntegrationTests;

[Collection(nameof(DisposableRedisCollection))]
public sealed class AccountLifecycleTests : IAsyncLifetime
{
    private const string UserName = "disposable-user";
    private const string OldPassword = "Disposable_1";
    private const string NewPassword = "Disposable_2";
    private readonly string _connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
    private AsyncServiceScope? _databaseLifetime;
    private readonly ConnectionObserver _connections = new();
    private readonly SimulatedPermissionReadFailure _permissionReadFailure = new();
    private readonly ConcurrentSaves _concurrentSaves = new();
    private readonly TestingApiFactory _factory = new("Testing", new Dictionary<string, string?>
    {
        ["SiteSettings:IdentitySettings:PasswordRequireNonAlphanumeric"] = "true"
    });
    private readonly PasswordChangeRecorder _recorder = new();
    private WebApplicationFactory<Program> _host = null!;

    public async ValueTask InitializeAsync()
    {
        try
        {
            _host = WithDatabase(_factory);
            var scope = _host.Services.CreateAsyncScope();
            _databaseLifetime = scope;
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.OpenConnectionAsync();
            await db.Database.EnsureCreatedAsync();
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

    private WebApplicationFactory<Program> WithDatabase(TestingApiFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connectionString)
                .AddInterceptors(new SqliteTestFunctions(), _connections, _concurrentSaves, _permissionReadFailure));
            services.AddSingleton<IDomainEventHandler<UserPasswordChangedEvent>>(_recorder);
        }));

    public async ValueTask DisposeAsync()
    {
        await using var factory = _factory;
        await using var host = _host;
        if (_databaseLifetime is { } scope)
            await scope.DisposeAsync();
    }

    [Theory]
    [InlineData("/api/v2", "")]
    [InlineData("/api", "?api-version=2")]
    public async Task V2_http_lifecycle_uses_the_same_handlers_and_returns_envelopes(string prefix, string versionQuery)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = WithDatabase(_factory);
        using var client = ApiV2ContractTests.CreateLoopbackClient(host);
        await using var scope = host.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
        var role = new IdentityRoleRecord { Name = ConstantRoles.User };
        Assert.True((await roles.CreateAsync(role)).Succeeded);
        Assert.True((await roles.AddClaimAsync(role, new Claim(ConstantClaim.Permission, "Account.Revoke"))).Succeeded);
        Assert.True((await roles.AddClaimAsync(role, new Claim(ConstantClaim.Permission, "WeatherForecast.Get"))).Succeeded);

        string AccountPath(string action) => $"{prefix}/account/{action}{versionQuery}";
        var weatherPath = $"{prefix}/weatherforecast{versionQuery}";
        using var registration = await client.PostAsJsonAsync(AccountPath("register"), Register(), cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(registration, HttpStatusCode.OK);

        using var invalidLogin = await client.PostAsJsonAsync(AccountPath("login"), Login(NewPassword), cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(invalidLogin, HttpStatusCode.BadRequest, Errors.InvalidUsernameOrPassword);
        using var login = await client.PostAsJsonAsync(AccountPath("login"), Login(OldPassword), cancellationToken: cancellationToken);
        var token = ApiV2ContractTests.ReadToken(await ApiV2ContractTests.ReadEnvelope(login, HttpStatusCode.OK, hasData: true));

        using var anonymousWeather = await client.GetAsync(weatherPath, cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(anonymousWeather, HttpStatusCode.Unauthorized, Errors.YouAreNotLoggedIn);
        Assert.Equal("Bearer", Assert.Single(anonymousWeather.Headers.WwwAuthenticate).Scheme);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var weather = await client.GetAsync(weatherPath, cancellationToken: cancellationToken);
        var forecast = await ApiV2ContractTests.ReadEnvelope(weather, HttpStatusCode.OK, hasData: true);
        Assert.Equal(5, forecast.GetArrayLength());
        Assert.All(forecast.EnumerateArray(), entry => Assert.True(entry.TryGetProperty("temperatureC", out _)));
        using var legacyWeather = await client.GetAsync("/api/v1/weatherforecast", cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.OK, legacyWeather.StatusCode);
        Assert.Equal(5, (await legacyWeather.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken)).GetArrayLength());

        using var refresh = await client.PostAsJsonAsync(AccountPath("refresh"), Refresh(token), cancellationToken: cancellationToken);
        var rotated = ApiV2ContractTests.ReadToken(await ApiV2ContractTests.ReadEnvelope(refresh, HttpStatusCode.OK, hasData: true));
        Assert.True(rotated.RefreshToken != token.RefreshToken);
        using var replay = await client.PostAsJsonAsync(AccountPath("refresh"), Refresh(token), cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(replay, HttpStatusCode.BadRequest, Errors.InvalidRefreshToken);

        using var unknownUser = await client.PostAsync(AccountPath($"revoke/{Guid.NewGuid()}"), null, cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(unknownUser, HttpStatusCode.BadRequest, Errors.UserNotFound);
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>().FindByNameAsync(UserName);
        Assert.NotNull(user);
        using var revoke = await client.PostAsync(AccountPath($"revoke/{user.Id}"), null, cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(revoke, HttpStatusCode.OK);
        using var revokedRefresh = await client.PostAsJsonAsync(AccountPath("refresh"), Refresh(rotated), cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(revokedRefresh, HttpStatusCode.BadRequest, Errors.InvalidRefreshToken);

        using var invalidChange = await client.PostAsJsonAsync(AccountPath("changepassword"), new ChangePasswordCommand
        {
            CurrentPassword = NewPassword, NewPassword = OldPassword, ConfirmNewPassword = OldPassword
        }, cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(invalidChange, HttpStatusCode.BadRequest, Errors.InvalidCurrentPassword);
        using var changed = await client.PostAsJsonAsync(AccountPath("changepassword"), new ChangePasswordCommand
        {
            CurrentPassword = OldPassword, NewPassword = NewPassword, ConfirmNewPassword = NewPassword
        }, cancellationToken: cancellationToken);
        await ApiV2ContractTests.ReadEnvelope(changed, HttpStatusCode.OK);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = UserName, ["password"] = NewPassword, ["grant_type"] = "password"
        });
        using var legacyLogin = await client.PostAsync("/api/v1/account/login", form, cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.OK, legacyLogin.StatusCode);
        var legacyToken = ApiV2ContractTests.ReadToken(await legacyLogin.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken));
        using var legacyRefresh = await client.PostAsJsonAsync("/api/v1/account/refresh", Refresh(legacyToken), cancellationToken: cancellationToken);
        ApiV2ContractTests.ReadToken(await ApiV2ContractTests.ReadEnvelope(legacyRefresh, HttpStatusCode.OK, hasData: true));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", legacyToken.AccessToken);
        using var legacyRevoke = await client.PostAsync($"/api/v1/account/revoke/{user.Id}", null, cancellationToken: cancellationToken);
        using var legacyChange = await client.PostAsJsonAsync("/api/v1/account/changepassword", new ChangePasswordCommand
        {
            CurrentPassword = NewPassword, NewPassword = OldPassword, ConfirmNewPassword = OldPassword
        }, cancellationToken: cancellationToken);
        var legacyRegistration = Register("legacy-disposable", email: "legacy-disposable@example.test");
        using var legacyRegister = await client.PostAsJsonAsync("/api/v1/account/register", legacyRegistration, cancellationToken: cancellationToken);
        foreach (var response in new[] { legacyRevoke, legacyChange, legacyRegister })
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken: cancellationToken));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Permission_changes_follow_the_configured_source_without_redis(bool useTokenClaim) =>
        AssertPermissionChanges(useTokenClaim, redisEnabled: false);

    [LifecycleRedisFact]
    public Task Permission_changes_follow_database_claims_with_redis() =>
        AssertPermissionChanges(useTokenClaim: false, redisEnabled: true);

    [LifecycleRedisFact]
    public Task Permission_changes_follow_token_claims_with_redis() =>
        AssertPermissionChanges(useTokenClaim: true, redisEnabled: true);

    private async Task AssertPermissionChanges(bool useTokenClaim, bool redisEnabled)
    {
        const string permission = "WeatherForecast.Get";
        var claim = new Claim(ConstantClaim.Permission, permission);
        var redisEndpoint = Environment.GetEnvironmentVariable(LifecycleRedisFactAttribute.EndpointVariable);
        var redisPassword = Environment.GetEnvironmentVariable("STEP6_TEST_REDIS_PASSWORD");
        using var factory = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            ["SiteSettings:UseTokenClaim"] = useTokenClaim.ToString(),
            ["SiteSettings:RedisSettings:IsEnabled"] = redisEnabled.ToString(),
            ["SiteSettings:RedisSettings:Connection"] = redisEndpoint ?? "127.0.0.1:1",
            ["SiteSettings:RedisSettings:Password"] = redisPassword,
            ["SiteSettings:RedisSettings:InstanceName"] = $"step6-test:{Guid.NewGuid():N}:"
        });
        using var host = WithDatabase(factory);
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        await RegisterWithRole();

        await using var scope = host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
        var user = (await users.FindByNameAsync(UserName))!;
        var role = (await roles.FindByNameAsync(ConstantRoles.User))!;
        Assert.True((await roles.AddClaimAsync(role, claim)).Succeeded);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await IssueAccessToken());

        // A legacy entry must never authorize a request after a database permission is removed.
        var cache = host.Services.GetRequiredService<IDistributedCache>();
        var cacheKey = LegacyCacheKeys.ClaimsKey(ConstantClaim.Permission, user.Id);
        var cachedClaim = JsonSerializer.Serialize(new[] { new ClaimDto { ClaimType = claim.Type, ClaimValue = claim.Value } });
        await cache.SetStringAsync(cacheKey, cachedClaim,
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1) });
        Assert.Equal(cachedClaim, await cache.GetStringAsync(cacheKey));

        await AssertPermission(HttpStatusCode.OK);
        Assert.True((await roles.RemoveClaimAsync(role, claim)).Succeeded);
        await AssertPermission(useTokenClaim ? HttpStatusCode.OK : HttpStatusCode.Forbidden);

        Assert.True((await users.AddClaimAsync(user, claim)).Succeeded);
        await AssertPermission(HttpStatusCode.OK);
        Assert.True((await users.RemoveClaimAsync(user, claim)).Succeeded);
        await AssertPermission(useTokenClaim ? HttpStatusCode.OK : HttpStatusCode.Forbidden);

        if (useTokenClaim)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await IssueAccessToken());
            await AssertPermission(HttpStatusCode.Forbidden);
        }
        else
        {
            Assert.True((await users.AddClaimAsync(user, claim)).Succeeded);
            await AssertPermission(HttpStatusCode.OK);
            using (_permissionReadFailure.Enable())
                await AssertPermission(HttpStatusCode.Forbidden);
            Assert.Equal(1, _permissionReadFailure.Attempts);
            await AssertPermission(HttpStatusCode.OK);
        }

        async Task<string> IssueAccessToken()
        {
            var token = await scope.ServiceProvider.GetRequiredService<ITokenIssuer>().GenerateAsync(user.ToDomain());
            return token.AccessToken;
        }

        async Task AssertPermission(HttpStatusCode expectedStatus)
        {
            using var response = await client.GetAsync("/api/v1/WeatherForecast");
            Assert.Equal(expectedStatus, response.StatusCode);
            if (expectedStatus == HttpStatusCode.Forbidden)
            {
                using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var error = Assert.Single(result.RootElement.GetProperty("errors").EnumerateArray()).GetString();
                Assert.Equal(Errors.AuthorizationFailed.CleanString(), error);
            }
        }
    }

    [Fact]
    public async Task Registration_rolls_back_when_default_role_is_missing_and_can_be_retried()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Handle(Register()));

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Users.AnyAsync(cancellationToken: cancellationToken));
            Assert.False(await db.UserRoles.AnyAsync(cancellationToken: cancellationToken));
        }

        await RegisterWithRole();
        await using var retryScope = _host.Services.CreateAsyncScope();
        var users = retryScope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
        var user = await users.FindByNameAsync(UserName);
        Assert.NotNull(user);
        Assert.True(await users.IsInRoleAsync(user, ConstantRoles.User));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disabled_or_locked_account_cannot_log_in_or_refresh(bool disabled)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await RegisterWithRole();
        var login = await Handle(Login(OldPassword));
        Assert.True(login.IsSuccess);
        var refresh = new RefreshTokenCommand
        {
            AccessToken = login.Data.AccessToken,
            RefreshToken = login.Data.RefreshToken!
        };
        var rotated = await Handle(refresh);
        Assert.True(rotated.IsSuccess);
        Assert.True(rotated.Data.RefreshToken != refresh.RefreshToken);
        refresh = new RefreshTokenCommand
        {
            AccessToken = rotated.Data.AccessToken,
            RefreshToken = rotated.Data.RefreshToken!
        };

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(cancellationToken: cancellationToken);
            if (disabled)
                db.Entry(user).Property(account => account.IsActive).CurrentValue = false;
            else
                user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync(cancellationToken: cancellationToken);
        }

        var deniedLogin = await Handle(Login(OldPassword));
        var deniedRefresh = await Handle(refresh);
        Assert.Equal(Errors.InvalidUsernameOrPassword.CleanString(), Assert.Single(deniedLogin.Errors));
        Assert.Equal(Errors.InvalidRefreshToken.CleanString(), Assert.Single(deniedRefresh.Errors));
        Assert.Null(deniedLogin.Data);
        Assert.Null(deniedRefresh.Data);
        Assert.True((await ReadUser()).ToDomain().RefreshToken?.IsValid(refresh.RefreshToken, DateTime.UtcNow));
    }

    [Fact]
    public async Task Simultaneous_refreshes_from_independent_contexts_have_exactly_one_winner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await RegisterWithRole();
        var login = await Handle(Login(OldPassword));
        Assert.True(login.IsSuccess);
        var refresh = Refresh(login.Data);

        await using var first = _host.Services.CreateAsyncScope();
        await using var second = _host.Services.CreateAsyncScope();
        var firstDb = first.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var secondDb = second.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotSame(firstDb, secondDb);
        var firstHandler = first.ServiceProvider.GetRequiredService<ICommandHandler<RefreshTokenCommand, TokenDto>>();
        var secondHandler = second.ServiceProvider.GetRequiredService<ICommandHandler<RefreshTokenCommand, TokenDto>>();

        _concurrentSaves.Arm();
        var results = await Task.WhenAll(
            firstHandler.Handle(refresh, cancellationToken),
            secondHandler.Handle(refresh, cancellationToken));

        Assert.NotSame(_connections.ConnectionFor(firstDb), _connections.ConnectionFor(secondDb));
        var winner = Assert.Single(results.Where(result => result.IsSuccess));
        AssertRefreshRejected(Assert.Single(results.Where(result => !result.IsSuccess)));
        AssertRefreshRejected(await Handle(refresh));
        Assert.True((await Handle(Refresh(winner.Data))).IsSuccess);
    }

    [Fact]
    public async Task Login_persists_only_the_digest_and_supersedes_the_previous_session()
    {
        await RegisterWithRole();
        Assert.Null((await ReadUser()).ToDomain().RefreshToken);
        var first = await Handle(Login(OldPassword));
        var second = await Handle(Login(OldPassword));
        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        AssertRefreshRejected(await Handle(Refresh(first.Data)));

        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var storedUser = await db.Users.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        var rawToken = second.Data.RefreshToken!;
        var expectedDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
        Assert.Equal(expectedDigest, storedUser.RefreshTokenDigest);
        var containsRawToken = db.Entry(storedUser).Properties.Any(property =>
        {
            var value = property.CurrentValue;
            var converter = property.Metadata.GetTypeMapping().Converter;
            var storedValue = converter is null ? value : converter.ConvertToProvider(value);
            return storedValue is string text && text.Contains(rawToken, StringComparison.Ordinal);
        });
        Assert.False(containsRawToken, "The user row contains a raw refresh token.");
        Assert.Equal(DateTimeKind.Utc, (await ReadUser()).ToDomain().RefreshToken!.ExpiresAtUtc.Kind);
    }

    [Fact]
    public async Task Refresh_uses_the_stable_user_id_after_a_username_change()
    {
        await RegisterWithRole();
        var login = await Handle(Login(OldPassword));
        Assert.True(login.IsSuccess);
        var user = await ReadUser();
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
            var account = await users.FindByIdAsync(user.Id.ToString());
            Assert.True((await users.SetUserNameAsync(account!, "renamed-user")).Succeeded);
        }

        Assert.True((await Handle(Refresh(login.Data))).IsSuccess);
    }

    [Fact]
    public async Task Refresh_rejects_an_expired_session()
    {
        await RegisterWithRole();
        var login = await Handle(Login(OldPassword));
        Assert.True(login.IsSuccess);
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var expiredAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.Equal(1, await db.Users.Where(user => user.UserName == UserName)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.RefreshTokenExpiresAtUtc, expiredAt),
                TestContext.Current.CancellationToken));

        AssertRefreshRejected(await Handle(Refresh(login.Data)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Password_change_and_revoke_clear_the_refresh_session(bool changePassword)
    {
        await RegisterWithRole();
        var login = await Handle(Login(OldPassword));
        Assert.True(login.IsSuccess);
        var user = await ReadUser();
        if (changePassword)
        {
            Assert.False(await ChangePassword(user, "Wrong_123", NewPassword));
            Assert.True((await ReadUser()).ToDomain().RefreshToken?.IsValid(login.Data.RefreshToken!, DateTime.UtcNow));
            Assert.True(await ChangePassword(user, OldPassword, NewPassword));
        }
        else
        {
            Assert.True((await Handle(new RevokeTokenCommand(user.Id))).IsSuccess);
        }

        Assert.Null((await ReadUser()).ToDomain().RefreshToken);
        AssertRefreshRejected(await Handle(Refresh(login.Data)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Previously_issued_access_token_can_still_authenticate_after_password_change_or_revoke(bool changePassword)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await RegisterWithRole();
        var login = await Handle(Login(OldPassword));
        Assert.True(login.IsSuccess);
        var user = await ReadUser();
        if (changePassword)
            Assert.True(await ChangePassword(user, OldPassword, NewPassword));
        else
            Assert.True((await Handle(new RevokeTokenCommand(user.Id))).IsSuccess);

        using var client = _host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Data.AccessToken);
        using var response = await client.PostAsJsonAsync("/api/v1/Account/ChangePassword", new
        {
            CurrentPassword = "Wrong_123",
            NewPassword,
            ConfirmNewPassword = NewPassword
        }, cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        Assert.Equal(Errors.InvalidCurrentPassword.CleanString(), body.GetProperty("errors")[0].GetString());
    }

    private static RefreshTokenCommand Refresh(TokenDto token) => new()
    {
        AccessToken = token.AccessToken,
        RefreshToken = token.RefreshToken!
    };

    private static void AssertRefreshRejected(FluentResult<TokenDto> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Null(result.Data);
        Assert.Equal(Errors.InvalidRefreshToken.CleanString(), Assert.Single(result.Errors));
    }

    [Fact]
    public async Task Failed_logins_use_Identity_lockout_and_a_success_resets_the_counter()
    {
        await RegisterWithRole();
        await using var scope = _host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
        var maxAttempts = users.Options.Lockout.MaxFailedAccessAttempts;

        Assert.False((await Handle(Login("Wrong_123"))).IsSuccess);
        Assert.Equal(1, (await ReadUser()).AccessFailedCount);
        Assert.True((await Handle(Login(OldPassword))).IsSuccess);
        Assert.Equal(0, (await ReadUser()).AccessFailedCount);

        for (var attempt = 0; attempt < maxAttempts; attempt++)
            Assert.False((await Handle(Login("Wrong_123"))).IsSuccess);

        var locked = await ReadUser();
        Assert.True(await users.IsLockedOutAsync(locked));
        Assert.False((await Handle(Login(OldPassword))).IsSuccess);
    }

    [Fact]
    public async Task Registration_and_password_change_enforce_the_same_password_rules()
    {
        await RegisterWithRole();
        var user = await ReadUser();
        const string tooShort = "Short_1";
        const string noSymbol = "Disposable3";

        await Assert.ThrowsAsync<MultiplyMessageException>(() => Handle(Register("other-user", tooShort)));
        await Assert.ThrowsAsync<MultiplyMessageException>(() => ChangePassword(user, OldPassword, tooShort));

        var registration = await Handle(Register("other-user", noSymbol));
        Assert.False(registration.IsSuccess);
        Assert.False(await ChangePassword(user, OldPassword, noSymbol));
        Assert.Equal(0, _recorder.Count);
        Assert.True((await ReadUser()).SecurityStamp == user.SecurityStamp);
    }

    [Fact]
    public async Task Password_change_updates_the_stamp_and_emits_one_event_after_persistence()
    {
        await RegisterWithRole();
        var original = await ReadUser();

        var wrongCurrentPassword = await ChangePassword(original, "Wrong_123", NewPassword);
        Assert.False(wrongCurrentPassword);
        Assert.True((await ReadUser()).SecurityStamp == original.SecurityStamp);
        Assert.Equal(0, _recorder.Count);

        string? stampAtPublication = null;
        _recorder.OnPublished = async () => { stampAtPublication = (await ReadUser()).SecurityStamp; };
        Assert.True(await ChangePassword(original, OldPassword, NewPassword));
        Assert.True((await ReadUser()).SecurityStamp != original.SecurityStamp);
        Assert.Equal((await ReadUser()).SecurityStamp, stampAtPublication);
        Assert.Equal(1, _recorder.Count);
        Assert.False(await ChangePassword(original, OldPassword, NewPassword));
        Assert.False((await Handle(Login(OldPassword))).IsSuccess);
        Assert.True((await Handle(Login(NewPassword))).IsSuccess);
        Assert.Equal(1, _recorder.Count);
    }

    [Fact]
    public async Task Password_change_event_contains_the_users_name_and_email()
    {
        await RegisterWithRole();
        var user = await ReadUser();
        Assert.Null(_recorder.LastNotification);

        Assert.True(await ChangePassword(user, OldPassword, NewPassword));

        var notification = Assert.IsType<UserPasswordChangedEvent>(_recorder.LastNotification);
        Assert.Equal(user.ToDomain().FullName, notification.FullName);
        Assert.Equal(user.Email, notification.EmailAddress);
    }

    private async Task<bool> ChangePassword(IdentityUserRecord user, string currentPassword, string newPassword)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())
            }, "test"))
        };
        try
        {
            var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<ChangePasswordCommand>>().Handle(new ChangePasswordCommand
            {
                CurrentPassword = currentPassword,
                NewPassword = newPassword,
                ConfirmNewPassword = newPassword
            });
            return result.IsSuccess;
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    private async Task RegisterWithRole()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
        Assert.True((await roles.CreateAsync(IdentityRoleRecord.FromDomain(Role.Create(ConstantRoles.User).Data))).Succeeded);
        Assert.True((await Handle(Register())).IsSuccess);
    }

    private async Task<IdentityUserRecord> ReadUser()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.AsNoTracking().SingleAsync();
    }

    private Task<FluentResult> Handle(RegisterUserCommand request) =>
        InScope<ICommandHandler<RegisterUserCommand>, FluentResult>(handler => handler.Handle(request));

    private Task<FluentResult<TokenDto>> Handle(LoginCommand request) =>
        InScope<ICommandHandler<LoginCommand, TokenDto>, FluentResult<TokenDto>>(handler => handler.Handle(request));

    private Task<FluentResult<TokenDto>> Handle(RefreshTokenCommand request) =>
        InScope<ICommandHandler<RefreshTokenCommand, TokenDto>, FluentResult<TokenDto>>(handler => handler.Handle(request));

    private Task<FluentResult> Handle(RevokeTokenCommand request) =>
        InScope<ICommandHandler<RevokeTokenCommand>, FluentResult>(handler => handler.Handle(request));

    private async Task<TResult> InScope<THandler, TResult>(Func<THandler, Task<TResult>> invoke)
        where THandler : notnull
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await invoke(scope.ServiceProvider.GetRequiredService<THandler>());
    }

    private static LoginCommand Login(string password) => new() { UserName = UserName, Password = password };

    private static RegisterUserCommand Register(string userName = UserName, string password = OldPassword,
        string email = "disposable@example.test") => new()
    {
        UserName = userName,
        Password = password,
        ConfirmPassword = password,
        Email = email,
        PhoneNumber = "09120000000",
        FirstName = "Test",
        LastName = "User",
        Gender = 1,
        BirthDate = new DateTime(1995, 1, 2)
    };

    private sealed class ConnectionObserver : DbConnectionInterceptor
    {
        private readonly ConcurrentDictionary<DbContextId, DbConnection> _observedConnections = new();

        public DbConnection ConnectionFor(ApplicationDbContext context) => _observedConnections[context.ContextId];

        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is { } context)
                _observedConnections[context.ContextId] = connection;
            return Task.CompletedTask;
        }
    }

    private sealed class ConcurrentSaves : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _bothReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining;

        public void Arm() => _remaining = 2;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _remaining) > 0)
            {
                if (Interlocked.Decrement(ref _remaining) == 0)
                    _bothReady.SetResult();
                await _bothReady.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            return result;
        }
    }

    private sealed class PasswordChangeRecorder : IDomainEventHandler<UserPasswordChangedEvent>
    {
        public int Count { get; private set; }
        public UserPasswordChangedEvent? LastNotification { get; private set; }
        public Func<Task>? OnPublished { get; set; }

        public Task HandleAsync(UserPasswordChangedEvent domainEvent, CancellationToken cancellationToken)
        {
            Count++;
            LastNotification = domainEvent;
            return OnPublished?.Invoke() ?? Task.CompletedTask;
        }
    }
}

public sealed class LifecycleRedisFactAttribute : FactAttribute, IRealServiceTest
{
    internal const string EndpointVariable = "STEP6_TEST_REDIS_ENDPOINT";

    public LifecycleRedisFactAttribute(
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EndpointVariable)))
            Skip = $"Set {EndpointVariable} to a disposable Redis endpoint.";
    }
}
