using Application.Accounts.Register;
using Application.Accounts.ChangePassword;
using Application.Accounts.Refresh;
using Application.Accounts.GetClaims;
using System.Security.Claims;
using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using Application.Abstractions;
using Infrastructure.Identity;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.ValueObjects;
using Infrastructure.Identity.Persistence;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Infrastructure.IntegrationTests;

public sealed class AccountPersistenceTests
{
    private const string UserName = "disposable-user";
    private const string Password = "Disposable_1";
    private const string LegacyMigration = "20230806110346_refreshToken";

    [PersistenceSqlServerFact]
    public Task Password_change_writes_one_outbox_message_on_a_clean_database() =>
        WithDatabase(factory => VerifyPasswordChangeOutbox(factory, upgrade: false));

    [PersistenceSqlServerFact]
    public Task Password_change_writes_one_outbox_message_after_upgrading_an_existing_account() =>
        WithDatabase(factory => VerifyPasswordChangeOutbox(factory, upgrade: true), "20261226170318_ProtectRefreshSessions");

    private static async Task VerifyPasswordChangeOutbox(TestingApiFactory factory, bool upgrade)
    {
        const string newPassword = "Disposable_2";
        Guid userId;
        string? originalStamp;
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var services = setup.ServiceProvider;
            await CreateDefaultRole(services.GetRequiredService<RoleManager<IdentityRoleRecord>>());
            Assert.True((await services.GetRequiredService<ICommandHandler<RegisterUserCommand>>().Handle(Registration())).IsSuccess);
            var db = services.GetRequiredService<ApplicationDbContext>();
            var account = await db.Users.AsNoTracking().SingleAsync();
            userId = account.Id;
            originalStamp = account.SecurityStamp;
            if (upgrade)
                await db.Database.MigrateAsync();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }

        using var client = CreateClient(factory);
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = UserName,
            ["Password"] = Password
        });
        using var login = await client.PostAsync("/api/v1/Account/Login", credentials);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var tokens = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            tokens.RootElement.GetProperty("access_token").GetString());

        Task<HttpResponseMessage> ChangePassword(string currentPassword) => client.PostAsJsonAsync(
            "/api/v1/Account/ChangePassword", new ChangePasswordCommand
            {
                CurrentPassword = currentPassword, NewPassword = newPassword, ConfirmNewPassword = newPassword
            });

        await using var verification = factory.Services.CreateAsyncScope();
        var reader = verification.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        using var rejected = await ChangePassword("Incorrect_3");
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.True(originalStamp == await reader.Users.Select(user => user.SecurityStamp).SingleAsync());
        Assert.Empty(await reader.Set<OutboxMessage>().ToListAsync());

        var beforeChange = DateTimeOffset.UtcNow;
        using var changed = await ChangePassword(Password);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        using var replay = await ChangePassword(Password);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);

        var saved = await reader.Users.AsNoTracking().SingleAsync();
        var manager = verification.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
        Assert.True(originalStamp != saved.SecurityStamp);
        Assert.True(await manager.CheckPasswordAsync(saved, newPassword));
        Assert.Null(saved.RefreshTokenDigest);

        var message = await reader.Set<OutboxMessage>().SingleAsync();
        Assert.NotEqual(Guid.Empty, message.Id);
        Assert.Equal(PasswordChangedV1.MessageType, message.Type);
        Assert.Equal(PasswordChangedV1.SchemaVersion, message.SchemaVersion);
        Assert.Equal(0, message.AttemptCount);
        Assert.Null(message.LeaseOwner);
        Assert.Null(message.LeaseExpiresAtUtc);
        Assert.Null(message.LastFailureCode);
        Assert.Null(message.ProcessedAtUtc);
        Assert.Equal(message.CreatedAtUtc, message.NextAttemptAtUtc);
        using var payload = JsonDocument.Parse(message.Payload);
        Assert.Equal(new[] { "occurredAtUtc", "userId" }, payload.RootElement.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(userId, payload.RootElement.GetProperty("userId").GetGuid());
        var occurredAt = payload.RootElement.GetProperty("occurredAtUtc").GetDateTimeOffset();
        Assert.Equal(TimeSpan.Zero, occurredAt.Offset);
        Assert.Equal(occurredAt, message.CreatedAtUtc);
        Assert.InRange(occurredAt, beforeChange, DateTimeOffset.UtcNow);
    }

    [PersistenceSqlServerFact]
    public Task Login_and_refresh_rotate_the_session_on_a_fresh_database() => WithDatabase(async factory =>
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await CreateDefaultRole(scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>());
            Assert.True((await scope.ServiceProvider.GetRequiredService<ICommandHandler<RegisterUserCommand>>().Handle(Registration())).IsSuccess);
        }

        var refreshToken = await LoginAndRotate(factory);
        await using var read = factory.Services.CreateAsyncScope();
        var db = read.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var account = (await db.Users.SingleAsync()).ToDomain();
        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.True(account.RefreshToken?.IsValid(refreshToken, DateTime.UtcNow));
        Assert.Equal(DateTimeKind.Utc, account.RefreshToken!.ExpiresAtUtc.Kind);
    });

    [PersistenceSqlServerFact]
    public Task Login_and_refresh_work_after_upgrading_an_account_from_the_previous_schema() =>
        WithDatabase(async factory =>
        {
            var userId = Guid.NewGuid();
            var roleId = Guid.NewGuid();
            var birthDate = new DateTime(1919, 1, 2);
            const string firstName = "  Legacy  Name  ";
            await using (var setup = factory.Services.CreateAsyncScope())
            {
                var services = setup.ServiceProvider;
                var db = services.GetRequiredService<ApplicationDbContext>();
                var hasher = services.GetRequiredService<IPasswordHasher<IdentityUserRecord>>();
                var passwordHash = hasher.HashPassword(new IdentityUserRecord { Id = userId }, Password);
                var legacySession = new string('A', 43) + "=";
                Assert.Equal(LegacyMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
                await using (var legacy = new LegacyAccountContext(new DbContextOptionsBuilder<LegacyAccountContext>()
                    .UseSqlServer(db.Database.GetConnectionString()).Options))
                {
                    legacy.Add(new LegacyUser
                    {
                        Id = userId,
                        UserName = UserName,
                        NormalizedUserName = UserName.ToUpperInvariant(),
                        Email = "old@example.test",
                        NormalizedEmail = "OLD@EXAMPLE.TEST",
                        PhoneNumber = "09120000000",
                        FirstName = firstName,
                        LastName = "Account",
                        GenderId = 1,
                        BirthDate = birthDate,
                        IsActive = true,
                        PasswordHash = passwordHash,
                        SecurityStamp = Guid.NewGuid().ToString(),
                        ConcurrencyStamp = Guid.NewGuid().ToString(),
                        EmailConfirmed = true,
                        LockoutEnabled = true,
                        RefreshToken = legacySession,
                        RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(1)
                    });
                    legacy.Add(new IdentityRole<Guid>
                    {
                        Id = roleId,
                        Name = ConstantRoles.User,
                        NormalizedName = ConstantRoles.User.ToUpperInvariant()
                    });
                    legacy.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
                    Assert.Equal(3, await legacy.SaveChangesAsync());
                    Assert.Equal(legacySession,
                        await legacy.Set<LegacyUser>().AsNoTracking().Select(user => user.RefreshToken).SingleAsync());
                }
                await db.Database.MigrateAsync();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            }

            await using (var read = factory.Services.CreateAsyncScope())
            {
                var accounts = read.ServiceProvider.GetRequiredService<IAccountSessions>();
                var account = await accounts.FindByIdAsync(userId);
                Assert.NotNull(account);
                Assert.Equal(userId, account.Id);
                Assert.Equal(UserName, account.UserName);
                Assert.Equal("old@example.test", account.Email);
                Assert.Equal("09120000000", account.PhoneNumber);
                Assert.Equal(firstName, account.FullName.FirstName.Value);
                Assert.Equal("Account", account.FullName.LastName.Value);
                Assert.Equal(1, account.FullName.Gender!.Value);
                Assert.Equal(birthDate, account.BirthDate.Value);
                Assert.Null(account.RefreshToken);
                var db = read.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var membership = await db.UserRoles.SingleAsync();
                Assert.Equal(userId, membership.UserId);
                Assert.Equal(roleId, membership.RoleId);
            }

            var refreshToken = await LoginAndRotate(factory);
            await using var verification = factory.Services.CreateAsyncScope();
            var accountAfterRotation = await verification.ServiceProvider.GetRequiredService<IAccountSessions>()
                .FindByIdAsync(userId);
            Assert.True(accountAfterRotation?.RefreshToken?.IsValid(refreshToken, DateTime.UtcNow));
        }, LegacyMigration);

    [PersistenceSqlServerFact]
    public Task Existing_protected_session_can_refresh_before_the_next_login() => WithDatabase(async factory =>
    {
        var (session, originalToken) = RefreshToken.Create(DateTime.UtcNow);
        Guid userId;
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var services = setup.ServiceProvider;
            await CreateDefaultRole(services.GetRequiredService<RoleManager<IdentityRoleRecord>>());
            Assert.True((await services.GetRequiredService<ICommandHandler<RegisterUserCommand>>().Handle(Registration())).IsSuccess);
            var db = services.GetRequiredService<ApplicationDbContext>();
            userId = await db.Users.Select(user => user.Id).SingleAsync();
            Assert.Equal(1, await db.Users.Where(user => user.Id == userId).ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.RefreshTokenDigest, session.Digest)
                .SetProperty(user => user.RefreshTokenExpiresAtUtc, session.ExpiresAtUtc)));
        }

        string accessToken;
        await using (var deployment = factory.Services.CreateAsyncScope())
        {
            var services = deployment.ServiceProvider;
            await services.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
            var accounts = services.GetRequiredService<IAccountSessions>();
            var user = await accounts.FindByIdAsync(userId);
            Assert.NotNull(user);
            accessToken = (await services.GetRequiredService<ITokenIssuer>().GenerateAsync(user)).AccessToken;
        }

        using var client = CreateClient(factory);
        await Rotate(client, new RefreshTokenCommand { AccessToken = accessToken, RefreshToken = originalToken });
    });

    [PersistenceSqlServerFact]
    public Task Effective_claims_merge_user_and_role_values_without_duplicates() => WithDatabase(async factory =>
    {
        var services = factory.Services;
        Guid userId;
        await using (var setup = services.CreateAsyncScope())
        {
            var roles = setup.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
            var role = await CreateDefaultRole(roles);
            Assert.True((await roles.AddClaimAsync(role, new Claim(ConstantClaim.Permission, "role-only"))).Succeeded);
            Assert.True((await roles.AddClaimAsync(role, new Claim(ConstantClaim.Permission, "shared"))).Succeeded);

            var unassignedRole = IdentityRoleRecord.FromDomain(Role.Create("Unassigned").Data);
            Assert.True((await roles.CreateAsync(unassignedRole)).Succeeded);
            Assert.True((await roles.AddClaimAsync(unassignedRole, new Claim(ConstantClaim.Permission, "unassigned"))).Succeeded);

            var handler = setup.ServiceProvider.GetRequiredService<ICommandHandler<RegisterUserCommand>>();
            Assert.True((await handler.Handle(Registration())).IsSuccess);
            var users = setup.ServiceProvider.GetRequiredService<UserManager<IdentityUserRecord>>();
            var user = await users.FindByNameAsync(UserName);
            Assert.NotNull(user);
            userId = user.Id;
            Assert.True((await users.AddClaimsAsync(user, new[]
            {
                new Claim(ConstantClaim.Permission, "user-only"),
                new Claim(ConstantClaim.Permission, "shared"),
                new Claim("other-type", "excluded")
            })).Succeeded);
        }

        await using var read = services.CreateAsyncScope();
        var result = await read.ServiceProvider.GetRequiredService<IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>>().Handle(new GetClaimsByTypeQuery
        {
            UserId = userId,
            Type = ConstantClaim.Permission
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(new[] { "role-only", "shared", "user-only" },
            result.Data.Select(claim => claim.ClaimValue).OrderBy(value => value, StringComparer.Ordinal));
        Assert.All(result.Data, claim =>
        {
            Assert.Equal(ConstantClaim.Permission, claim.ClaimType);
            Assert.Equal(Guid.Empty, claim.Id);
        });
    });

    [PersistenceSqlServerFact]
    public Task Registration_rolls_back_without_default_role_and_commits_on_retry() => WithDatabase(async factory =>
    {
        var services = factory.Services;
        await using (var attempt = services.CreateAsyncScope())
        {
            var handler = attempt.ServiceProvider.GetRequiredService<ICommandHandler<RegisterUserCommand>>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(Registration()));
        }

        await using (var retry = services.CreateAsyncScope())
        {
            var db = retry.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await db.Users.ToListAsync());
            Assert.Empty(await db.UserRoles.ToListAsync());
            await CreateDefaultRole(retry.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>());

            var handler = retry.ServiceProvider.GetRequiredService<ICommandHandler<RegisterUserCommand>>();
            Assert.True((await handler.Handle(Registration())).IsSuccess);
        }

        await using var verification = services.CreateAsyncScope();
        var persisted = verification.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = Assert.Single(await persisted.Users.ToListAsync());
        var membership = Assert.Single(await persisted.UserRoles.ToListAsync());
        var role = Assert.Single(await persisted.Roles.ToListAsync());
        Assert.Equal(UserName, user.UserName);
        Assert.Equal(ConstantRoles.User, role.Name);
        Assert.Equal(user.Id, membership.UserId);
        Assert.Equal(role.Id, membership.RoleId);
    });

    private static async Task<IdentityRoleRecord> CreateDefaultRole(RoleManager<IdentityRoleRecord> roles)
    {
        var role = IdentityRoleRecord.FromDomain(Role.Create(ConstantRoles.User).Data);
        Assert.True((await roles.CreateAsync(role)).Succeeded);
        return role;
    }

    private static RegisterUserCommand Registration() => new()
    {
        UserName = UserName,
        Password = Password,
        ConfirmPassword = Password,
        Email = "disposable@example.test",
        PhoneNumber = "09120000000",
        FirstName = "Test",
        LastName = "User",
        Gender = 1,
        BirthDate = new DateTime(1995, 1, 2)
    };

    private static async Task<string> LoginAndRotate(TestingApiFactory factory)
    {
        using var client = CreateClient(factory);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = UserName,
            ["Password"] = Password
        });
        using var login = await client.PostAsync("/api/v1/Account/Login", form);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var loginJson = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync());
        return await Rotate(client, new RefreshTokenCommand
        {
            AccessToken = loginJson.RootElement.GetProperty("access_token").GetString()!,
            RefreshToken = loginJson.RootElement.GetProperty("refresh_token").GetString()!
        });
    }

    private static HttpClient CreateClient(TestingApiFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static async Task<string> Rotate(HttpClient client, RefreshTokenCommand request)
    {
        using var refresh = await client.PostAsJsonAsync("/api/v1/Account/Refresh", request);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        using var refreshJson = await JsonDocument.ParseAsync(await refresh.Content.ReadAsStreamAsync());
        var rotated = refreshJson.RootElement.GetProperty("data").GetProperty("refresh_token").GetString();
        Assert.True(!string.IsNullOrEmpty(rotated) && rotated != request.RefreshToken);
        using var replay = await client.PostAsJsonAsync("/api/v1/Account/Refresh", request);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        return rotated!;
    }

    private static async Task WithDatabase(Func<TestingApiFactory, Task> test, string? targetMigration = null)
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(PersistenceSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"AccountPersistence_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        };
        await using var factory = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            ["ConnectionStrings:SqlServer"] = connection.ConnectionString
        });
        var services = factory.Services;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            await db.GetService<IMigrator>().MigrateAsync(targetMigration);
            await test(factory);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    // Used only against the schema created by the shipped legacy migration.
    private sealed class LegacyAccountContext(DbContextOptions<LegacyAccountContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            var user = builder.Entity<LegacyUser>().ToTable("Users");
            user.Property(row => row.Id).ValueGeneratedNever();
            user.Property(row => row.RefreshToken).HasMaxLength(44);

            var role = builder.Entity<IdentityRole<Guid>>().ToTable("Roles");
            role.Property(row => row.Id).ValueGeneratedNever();

            var membership = builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
            membership.HasKey(row => new { row.UserId, row.RoleId });
            membership.HasOne<LegacyUser>().WithMany().HasForeignKey(row => row.UserId);
            membership.HasOne<IdentityRole<Guid>>().WithMany().HasForeignKey(row => row.RoleId);
        }
    }

    private sealed class LegacyUser : IdentityUser<Guid>
    {
        public string FirstName { get; init; } = null!;
        public string LastName { get; init; } = null!;
        public int GenderId { get; init; }
        public DateTime BirthDate { get; init; }
        public bool IsActive { get; init; }
        public string RefreshToken { get; init; } = null!;
        public DateTime RefreshTokenExpiryTime { get; init; }
    }
}
