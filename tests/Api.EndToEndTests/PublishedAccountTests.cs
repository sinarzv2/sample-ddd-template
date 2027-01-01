using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Application;
using Application.Abstractions;
using Application.Accounts.ChangePassword;
using Application.Accounts.Dtos;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Infrastructure;
using Infrastructure.Configuration;
using Infrastructure.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Xunit;
using static Api.EndToEndTests.ProbeFailure;

namespace Api.EndToEndTests;

public sealed class PublishedAccountTests
{
    private const string UserName = "e2e-account";
    private const string AdminName = "e2e-admin";
    private const string PreviousMigration = "20261230194034_AddTransactionalOutbox";
    private const string V1 = "/api/v1/account";
    private const string V2 = "/api/v2/account";

    public static bool HasRunner => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SAMPLE_E2E_API"));

    [Theory(Skip = "Run tests/Run-PermissionCacheCluster.ps1 -EndToEndOnly to provision isolated services.",
        SkipUnless = nameof(HasRunner))]
    [InlineData("clean-1", false)]
    [InlineData("clean-2", false)]
    [InlineData("upgrade", true)]
    public async Task Published_account_lifecycle_and_durable_delivery(string scenario, bool upgrade)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = deadline.Token;
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fa-IR");
        ConcurrentQueue<string> diagnostics = new();
        try
        {
            diagnostics.Enqueue($"Starting {scenario}");
            var assembly = Required("SAMPLE_E2E_API");
            var settings = CreateSettings();
            Check(File.Exists(assembly), "Published API assembly missing");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<ICurrentUser, SetupUser>();
            services.AddApplicationDomainEvents();
            // A failed connection to the fresh catalog must not mask the history
            // created a moment later by the published migration process.
            var observerConnection = new SqlConnectionStringBuilder(settings["ConnectionStrings__SqlServer"]) { Pooling = false };
            services.AddInfrastructurePersistence(observerConnection.ConnectionString);
            services.AddInfrastructureIdentity(new IdentitySettings());
            await using var provider = services.BuildServiceProvider();
            await using (var setup = provider.CreateAsyncScope())
            {
                var setupDb = setup.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Check(!(await setupDb.Database.GetAppliedMigrationsAsync(ct)).Any(), "Expected a fresh database");
                if (upgrade)
                {
                    diagnostics.Enqueue("Apply preceding schema and insert a marker role");
                    await setupDb.GetService<IMigrator>().MigrateAsync(PreviousMigration, ct);
                    Check((await setupDb.Database.GetAppliedMigrationsAsync(ct)).Last() == PreviousMigration, "Unexpected preceding schema");
                    setupDb.Roles.Add(new IdentityRoleRecord { Id = Guid.NewGuid(), Name = "Upgrade marker", NormalizedName = "UPGRADE MARKER" });
                    await setupDb.SaveChangesAsync(ct);
                }
            }

            await RunCommand("--migrate");
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToArray();
            var expected = db.Database.GetMigrations().ToArray();
            Check(applied.SequenceEqual(expected) && applied.Length > 0,
                $"Published migration history mismatch, applied={applied.Length}, expected={expected.Length}");
            if (upgrade)
                Check(await db.Roles.AnyAsync(role => role.NormalizedName == "UPGRADE MARKER", ct), "Upgrade lost the marker role");

            await RunCommand("--bootstrap-admin");
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
            await Grant(ConstantRoles.Admin, "Account.Revoke");
            await Grant(ConstantRoles.User, "WeatherForecast.Get");

            var oldPassword = Password();
            var newPassword = Password();
            Guid userId;
            await using (var api = StartServer(dispatcher: false))
            {
                using var client = PublishedApi.CreateClient(await api.WaitForHttp(ct));
                var http = new AccountHttp(client, diagnostics, ct);
                await http.Envelope("/api/weatherforecast", HttpStatusCode.BadRequest, error: Errors.ApiVersionRequired);
                await http.Envelope("/api/v2/weatherforecast", HttpStatusCode.Unauthorized, error: Errors.YouAreNotLoggedIn);
                await http.Legacy($"{V1}/register", HttpStatusCode.NoContent,
                    JsonContent.Create(Registration("e2e-legacy", oldPassword)));
                await http.Envelope($"{V2}/register", body: Registration(UserName, oldPassword));
                userId = await db.Users.Where(user => user.UserName == UserName).Select(user => user.Id).SingleAsync(ct);

                var form = await http.FormLogin(UserName, oldPassword);
                var forecastV1 = await http.Legacy("/api/v1/weatherforecast", access: form.AccessToken);
                Check(forecastV1.GetArrayLength() == 5, "Unexpected V1 forecast array");
                var forecastV2 = await http.Envelope("/api/weatherforecast?api-version=2", access: form.AccessToken, hasData: true);
                Check(forecastV2.GetArrayLength() == 5 &&
                    forecastV2.EnumerateArray().All(entry => entry.TryGetProperty("temperatureC", out _)), "Unexpected V2 forecast data");
                await VerifyRedis(userId, settings, ct);

                await http.Envelope($"{V2}/revoke/{userId}", HttpStatusCode.Forbidden,
                    access: form.AccessToken, error: Errors.AuthorizationFailed);
                var legacyRefresh = AccountHttp.Token(await http.Envelope($"{V1}/refresh", body: Refresh(form), hasData: true));
                var rotated = AccountHttp.Token(await http.Envelope($"{V2}/refresh", body: Refresh(legacyRefresh), hasData: true));
                Check(rotated.RefreshToken != legacyRefresh.RefreshToken && legacyRefresh.RefreshToken != form.RefreshToken,
                    "Refresh token did not rotate");
                await http.Envelope($"{V2}/refresh", HttpStatusCode.BadRequest, Refresh(legacyRefresh), error: Errors.InvalidRefreshToken);

                var changePassword = new
                {
                    CurrentPassword = oldPassword, NewPassword = newPassword, ConfirmNewPassword = newPassword
                };
                if (scenario == "clean-2")
                    await http.Legacy($"{V1}/changepassword", HttpStatusCode.NoContent,
                        JsonContent.Create(changePassword), rotated.AccessToken);
                else
                    await http.Envelope($"{V2}/changepassword", body: changePassword, access: rotated.AccessToken);
                await http.Envelope($"{V2}/refresh", HttpStatusCode.BadRequest, Refresh(rotated), error: Errors.InvalidRefreshToken);
                await http.Envelope("/api/v2/weatherforecast", access: rotated.AccessToken, hasData: true);
                await http.Envelope($"{V2}/login", HttpStatusCode.BadRequest,
                    new { UserName, Password = oldPassword }, error: Errors.InvalidUsernameOrPassword);
                var updated = AccountHttp.Token(await http.Envelope("/api/account/login?api-version=2",
                    body: new { UserName, Password = newPassword }, hasData: true));

                var admin = await http.FormLogin(AdminName, settings["BootstrapAdmin__Password"]);
                await http.Envelope($"{V2}/revoke/{userId}", access: admin.AccessToken);
                await http.Envelope($"{V2}/refresh", HttpStatusCode.BadRequest, Refresh(updated), error: Errors.InvalidRefreshToken);
                await http.Envelope("/api/v2/weatherforecast", access: updated.AccessToken, hasData: true);
                await http.Legacy($"{V1}/revoke/{userId}", HttpStatusCode.NoContent, access: admin.AccessToken);
            }

            diagnostics.Enqueue("Read committed password-change outbox message");
            var messages = db.Set<OutboxMessage>();
            var pending = await messages.AsNoTracking().SingleAsync(message => message.Type == PasswordChangedV1.MessageType, ct);
            var payload = JsonSerializer.Deserialize<PasswordChangedV1.Body>(pending.Payload);
            Check(payload?.UserId == userId && pending.SchemaVersion == PasswordChangedV1.SchemaVersion &&
                pending.AttemptCount == 0 && pending.ProcessedAtUtc is null && pending.DeadLetteredAtUtc is null,
                "Expected one pending event for the changed account");
            await VerifyEffects(0);

            await using (var worker = StartServer(dispatcher: true))
            {
                await worker.WaitForHttp(ct);
                await WaitForDelivery(1);
                await VerifyEffects(1);
            }

            diagnostics.Enqueue("Simulate delivery committed before acknowledgement and restart the worker");
            var reset = await messages.Where(message => message.Id == pending.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(message => message.ProcessedAtUtc, (DateTimeOffset?)null), ct);
            Check(reset == 1, "Expected to requeue one delivered event");
            await using (var worker = StartServer(dispatcher: true))
            {
                await worker.WaitForHttp(ct);
                await WaitForDelivery(2);
                await VerifyEffects(1);
            }

            async Task WaitForDelivery(int attempts)
            {
                using var delivery = CancellationTokenSource.CreateLinkedTokenSource(ct);
                delivery.CancelAfter(TimeSpan.FromSeconds(45));
                while (true)
                {
                    var message = await messages.AsNoTracking().SingleAsync(row => row.Id == pending.Id, delivery.Token);
                    Check(message.DeadLetteredAtUtc is null, "Password-change message dead-lettered");
                    if (message.ProcessedAtUtc is not null)
                    {
                        Check(message.AttemptCount == attempts && message.LastFailureCode is null,
                            "Unexpected password-change delivery result");
                        return;
                    }
                    await Task.Delay(250, delivery.Token);
                }
            }

            async Task VerifyEffects(int count)
            {
                Check(await db.Set<OutboxConsumerReceipt>().CountAsync(receipt => receipt.MessageId == pending.Id &&
                    receipt.ConsumerName == PasswordChangedOutboxHandler.ConsumerName, ct) == count,
                    "Unexpected durable receipt count");
                var effects = await db.Set<PasswordChangedDemoEffect>().Where(effect => effect.MessageId == pending.Id)
                    .Select(effect => effect.OccurredAtUtc).ToArrayAsync(ct);
                Check(effects.Length == count && effects.All(time => time == payload!.OccurredAtUtc),
                    "Unexpected durable demo effect");
            }

            async Task Grant(string roleName, string permission)
            {
                var role = await roleManager.FindByNameAsync(roleName);
                Check(role is not null, "Bootstrap role missing");
                Check((await roleManager.AddClaimAsync(role!, new Claim(ConstantClaim.Permission, permission))).Succeeded,
                    "Could not seed isolated role claim");
            }

            async Task RunCommand(string command)
            {
                diagnostics.Enqueue(command);
                await using var process = new PublishedApi(assembly, settings, diagnostics, command);
                await process.WaitForCommand(ct);
            }

            PublishedApi StartServer(bool dispatcher)
            {
                diagnostics.Enqueue($"Start Kestrel, dispatcher enabled={dispatcher}");
                settings["SiteSettings__OutboxDispatcher__IsEnabled"] = dispatcher.ToString();
                return new PublishedApi(assembly, settings, diagnostics);
            }
        }
        catch (Exception exception)
        {
            var cause = exception is ProbeFailure ? exception.Message : exception.GetType().Name;
            diagnostics.Enqueue($"Failure: {cause}");
            // Preserve diagnostics even if the scenario deadline cancelled the test operations.
            File.WriteAllLines(Path.Combine(Required("SAMPLE_E2E_DIAGNOSTICS"), $"{scenario}.log"), diagnostics);
            Assert.Fail($"{scenario}: {cause}. See the sanitized scenario log.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
    }

    private static async Task VerifyRedis(Guid userId, Dictionary<string, string> settings, CancellationToken ct)
    {
        var options = ConfigurationOptions.Parse(settings["SiteSettings__RedisSettings__Connection"]);
        options.Password = settings["SiteSettings__RedisSettings__Password"];
        var keys = new PermissionCacheKeys(settings["SiteSettings__RedisSettings__InstanceName"], "Api", "Production");
        await using var connection = await ConnectionMultiplexer.ConnectAsync(options).WaitAsync(ct);
        var value = await connection.GetDatabase().StringGetAsync(keys.ScriptKeys(userId, ConstantClaim.Permission)[2]).WaitAsync(ct);
        Check(value.HasValue, "Expected the API to publish the permission snapshot to Redis");
    }

    private static object Refresh(TokenDto token) => new { token.AccessToken, token.RefreshToken };

    private static object Registration(string username, string password) => new
    {
        UserName = username, Password = password, ConfirmPassword = password, Email = $"{username}@example.test",
        PhoneNumber = "09120000000", FirstName = "Test", LastName = "User", Gender = 1, BirthDate = "1995-01-02"
    };

    private static string Password() => "Aa1_bC2dE3" +
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(8)).Replace('+', '-').Replace('/', '_')[..10];

    private static string Required(string key) =>
        Environment.GetEnvironmentVariable(key) ?? throw new ProbeFailure($"Missing runner setting {key}");

    private static Dictionary<string, string> CreateSettings()
    {
        var sqlPort = int.Parse(Required("SAMPLE_E2E_SQL_PORT"), CultureInfo.InvariantCulture);
        var redisPort = int.Parse(Required("SAMPLE_E2E_REDIS_PORT"), CultureInfo.InvariantCulture);
        var id = Guid.NewGuid().ToString("N");
        var sql = new SqlConnectionStringBuilder
        {
            DataSource = $"127.0.0.1,{sqlPort}", InitialCatalog = $"E2E_{id}", UserID = "sa",
            Password = Required("SAMPLE_E2E_SQL_PASSWORD"), TrustServerCertificate = true, ConnectTimeout = 10
        };

        return new()
        {
            ["ConnectionStrings__SqlServer"] = sql.ConnectionString,
            ["SiteSettings__JwtSettings__SecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["SiteSettings__JwtSettings__EncryptKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)),
            ["SiteSettings__RedisSettings__Connection"] = $"127.0.0.1:{redisPort}",
            ["SiteSettings__RedisSettings__Password"] = Required("SAMPLE_E2E_REDIS_PASSWORD"),
            ["SiteSettings__RedisSettings__InstanceName"] = $"E2E_{id}",
            ["SiteSettings__RedisSettings__IsEnabled"] = "true",
            ["SiteSettings__PermissionCache__IsEnabled"] = "true",
            ["BootstrapAdmin__Username"] = AdminName,
            ["BootstrapAdmin__Password"] = Password(),
            ["BootstrapAdmin__Email"] = "e2e-admin@example.test",
            ["BootstrapAdmin__PhoneNumber"] = "09120000001",
            ["BootstrapAdmin__Gender"] = "1",
            ["BootstrapAdmin__FirstName"] = "Test",
            ["BootstrapAdmin__LastName"] = "Admin",
            ["BootstrapAdmin__BirthDate"] = "1995-01-02"
        };
    }

    private sealed class SetupUser : ICurrentUser
    {
        public Guid? UserId => null;
        public string? Name => null;
    }
}
