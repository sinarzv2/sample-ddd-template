using System.Security.Claims;
using Application.AccountApplication.Commands;
using Application.AccountApplication.Queries;
using Common.Constant;
using Domain.Aggregates.Identity;
using Infrastructure.Persistance;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Api.IntegrationTests;

public sealed class AccountPersistenceTests
{
    private const string UserName = "disposable-user";
    private const string Password = "Disposable_1";

    [PersistenceSqlServerFact]
    public Task Effective_claims_merge_user_and_role_values_without_duplicates() => WithDatabase(async services =>
    {
        Guid userId;
        await using (var setup = services.CreateAsyncScope())
        {
            var roles = setup.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            var role = await CreateDefaultRole(roles);
            Assert.True((await roles.AddClaimAsync(role, new Claim(ConstantClaim.Permission, "role-only"))).Succeeded);
            Assert.True((await roles.AddClaimAsync(role, new Claim(ConstantClaim.Permission, "shared"))).Succeeded);

            var unassignedRole = Role.Create("Unassigned").Data;
            Assert.True((await roles.CreateAsync(unassignedRole)).Succeeded);
            Assert.True((await roles.AddClaimAsync(unassignedRole, new Claim(ConstantClaim.Permission, "unassigned"))).Succeeded);

            var mediator = setup.ServiceProvider.GetRequiredService<IMediator>();
            Assert.True((await mediator.Send(Registration())).IsSuccess);
            var users = setup.ServiceProvider.GetRequiredService<UserManager<User>>();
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
        var result = await read.ServiceProvider.GetRequiredService<IMediator>().Send(new GetClaimsByTypeQuery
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
    public Task Registration_rolls_back_without_default_role_and_commits_on_retry() => WithDatabase(async services =>
    {
        await using (var attempt = services.CreateAsyncScope())
        {
            var mediator = attempt.ServiceProvider.GetRequiredService<IMediator>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => mediator.Send(Registration()));
        }

        await using (var retry = services.CreateAsyncScope())
        {
            var db = retry.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await db.Users.ToListAsync());
            Assert.Empty(await db.UserRoles.ToListAsync());
            await CreateDefaultRole(retry.ServiceProvider.GetRequiredService<RoleManager<Role>>());

            var mediator = retry.ServiceProvider.GetRequiredService<IMediator>();
            Assert.True((await mediator.Send(Registration())).IsSuccess);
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

    private static async Task<Role> CreateDefaultRole(RoleManager<Role> roles)
    {
        var role = Role.Create(ConstantRoles.User).Data;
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

    private static async Task WithDatabase(Func<IServiceProvider, Task> test)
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
            await db.Database.MigrateAsync();
            await test(services);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
