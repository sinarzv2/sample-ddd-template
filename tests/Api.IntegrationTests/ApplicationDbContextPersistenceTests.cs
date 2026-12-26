using System.Security.Claims;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Provinces;
using Domain.SeedWork;
using Infrastructure.Core;
using Infrastructure.Persistance;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Api.IntegrationTests;

public sealed class ApplicationDbContextPersistenceTests
{
    [Fact]
    public void SqlServerModel_AuditsMappedEntitiesAndMatchesMigrationSnapshot()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer().Options;
        using var db = CreateContext(options);
        string[] fields = { "CreatedDate", "CreatedBy", "UpdatedDate", "UpdatedBy" };

        Assert.All(db.Model.GetEntityTypes(), entity =>
        {
            var audited = typeof(IEntity).IsAssignableFrom(entity.ClrType);
            Assert.All(fields, field => Assert.Equal(audited, entity.FindProperty(field) is not null));
        });

        Assert.Equal(new[]
        {
            "20230806105228_init", "20230806110346_refreshToken", "20261226170318_ProtectRefreshSessions"
        }, db.Database.GetMigrations());

        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot!;
        var snapshotModel = db.GetService<IModelRuntimeInitializer>().Initialize(snapshot.Model, designTime: true);
        var current = db.GetService<IDesignTimeModel>().Model;
        var differences = db.GetService<IMigrationsModelDiffer>()
            .GetDifferences(snapshotModel.GetRelationalModel(), current.GetRelationalModel());
        Assert.Empty(differences);
    }

    [PersistenceSqlServerFact]
    public Task MissingIdsAndAuditFieldsAcrossSaveOverloads() => WithDatabase(async options =>
    {
        var http = new HttpContextAccessor { HttpContext = PrincipalContext("creator") };
        await using var db = new ApplicationDbContext(options, http, Mock.Of<IPublisher>());
        var repository = new Repository<Province>(db);
        try
        {
            var missing = Guid.NewGuid();
            Assert.Null(repository.GetById(missing));
            Assert.Null(await repository.GetByIdAsync(CancellationToken.None, missing));
            repository.DeleteById(missing);
            await repository.DeleteByIdAsync(missing, CancellationToken.None);
            Assert.Equal(0, await db.SaveChangesAsync());

            var province = Province.Create("First province").Data;
            repository.Add(province);
            Assert.Equal(1, db.SaveChanges(acceptAllChangesOnSuccess: false));
            Assert.Equal(EntityState.Added, db.Entry(province).State);
            db.ChangeTracker.AcceptAllChanges();

            await using var reader = CreateContext(options);
            var created = reader.Entry(await reader.Provinces.SingleAsync(item => item.Id == province.Id));
            var createdDate = created.Property<DateTime>("CreatedDate").CurrentValue;
            Assert.NotEqual(default, createdDate);
            Assert.Equal("creator", created.Property<string>("CreatedBy").CurrentValue);
            Assert.Equal(createdDate, created.Property<DateTime?>("UpdatedDate").CurrentValue);
            Assert.Equal("creator", created.Property<string>("UpdatedBy").CurrentValue);

            http.HttpContext = PrincipalContext("editor");
            Assert.True(province.Update("Updated province").IsSuccess);
            db.Entry(province).Property("CreatedBy").CurrentValue = "overwritten";
            db.Entry(province).Property("CreatedDate").CurrentValue = createdDate.AddDays(-1);
            Assert.Equal(1, await db.SaveChangesAsync(acceptAllChangesOnSuccess: false));
            db.ChangeTracker.AcceptAllChanges();

            await created.ReloadAsync();
            Assert.Equal("Updated province", created.Entity.Name.Value);
            Assert.Equal(createdDate, created.Property<DateTime>("CreatedDate").CurrentValue);
            Assert.Equal("creator", created.Property<string>("CreatedBy").CurrentValue);
            Assert.True(created.Property<DateTime?>("UpdatedDate").CurrentValue >= createdDate);
            Assert.Equal("editor", created.Property<string>("UpdatedBy").CurrentValue);
        }
        finally
        {
            http.HttpContext = null;
        }
    });

    [PersistenceSqlServerFact]
    public Task FailedSaveRetainsEventsForSuccessfulRetry() => WithDatabase(async options =>
    {
        var publisher = new Mock<IPublisher>();
        await using var db = CreateContext(options, publisher.Object);
        var user = NewUser();
        user.UserName = new string('x', 21);
        var notification = user.RaisePasswordChangedEvent();
        db.Users.Add(user);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        publisher.Verify(p => p.Publish(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Same(notification, Assert.Single(user.DomainEvents));
        await using var reader = CreateContext(options);
        Assert.Empty(await reader.Users.ToListAsync());

        user.UserName = "valid-user";
        Assert.True(await db.SaveChangesAsync() > 0);
        Assert.Equal(0, await db.SaveChangesAsync());
        publisher.Verify(p => p.Publish((object)notification, CancellationToken.None), Times.Once);
        Assert.Empty(user.DomainEvents);
        Assert.Single(await reader.Users.ToListAsync());
    });

    [PersistenceSqlServerFact]
    public Task FailedHandlerLeavesCommittedWriteSuccessfulAndIsNotRetried() => WithDatabase(async options =>
    {
        var user = NewUser();
        var failed = user.RaisePasswordChangedEvent();
        var next = user.RaisePasswordChangedEvent();
        var committedRowSeen = false;
        var publisher = new Mock<IPublisher>();
        publisher.Setup(p => p.Publish((object)failed, CancellationToken.None)).Returns(async () =>
        {
            await using var reader = CreateContext(options);
            committedRowSeen = await reader.Users.AnyAsync(saved => saved.Id == user.Id).ConfigureAwait(false);
            throw new InvalidOperationException("Test notification handler failed.");
        });
        var logger = new Mock<ILogger<ApplicationDbContext>>();
        await using var db = CreateContext(options, publisher.Object, logger.Object);
        db.Users.Add(user);

        Assert.True(db.SaveChanges() > 0);
        Assert.True(committedRowSeen);
        Assert.Empty(user.DomainEvents);
        Assert.Equal(0, await db.SaveChangesAsync());
        publisher.Verify(p => p.Publish((object)failed, CancellationToken.None), Times.Once);
        publisher.Verify(p => p.Publish((object)next, CancellationToken.None), Times.Once);
        Assert.Single(logger.Invocations.Where(call => call.Method.Name == nameof(ILogger.Log) &&
            Equals(call.Arguments[0], LogLevel.Error)));
        await using var check = CreateContext(options);
        Assert.Single(await check.Users.ToListAsync());
    });

    [PersistenceSqlServerFact]
    public Task ExplicitTransactionPublishesAfterCommitAndDiscardsOnRollback() => WithDatabase(async options =>
    {
        var publisher = new Mock<IPublisher>();
        await using var db = CreateContext(options, publisher.Object);
        var rolledBack = NewUser();
        var discarded = rolledBack.RaisePasswordChangedEvent();
        await db.ExecuteInTransactionAsync(async () =>
        {
            db.Users.Add(rolledBack);
            await db.SaveChangesAsync();
            return false;
        }, commit => commit, CancellationToken.None);

        var committed = NewUser();
        var published = committed.RaisePasswordChangedEvent();
        string? nameAtPublication = null;
        publisher.Setup(p => p.Publish((object)published, CancellationToken.None)).Returns(async () =>
        {
            await using var reader = CreateContext(options);
            nameAtPublication = (await reader.Users.SingleAsync()).UserName;
            throw new InvalidOperationException("Test notification handler failed after the explicit commit.");
        });
        Assert.True(await db.ExecuteInTransactionAsync(async () =>
        {
            db.Users.Add(committed);
            await db.SaveChangesAsync();
            committed.UserName = "updated-user";
            await db.SaveChangesAsync();
            publisher.Verify(p => p.Publish(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
            return true;
        }, commit => commit, CancellationToken.None));

        Assert.Equal("updated-user", nameAtPublication);
        Assert.Equal(0, await db.SaveChangesAsync());
        publisher.Verify(p => p.Publish((object)published, CancellationToken.None), Times.Once);
        publisher.Verify(p => p.Publish((object)discarded, CancellationToken.None), Times.Never);
        await using var check = CreateContext(options);
        Assert.Equal(committed.Id, (await check.Users.SingleAsync()).Id);
    });

    private static ApplicationDbContext CreateContext(DbContextOptions options, IPublisher? publisher = null,
        ILogger<ApplicationDbContext>? logger = null) =>
        new(options, new HttpContextAccessor(), publisher ?? Mock.Of<IPublisher>(), logger);

    private static User NewUser()
    {
        var result = User.Create("sample-user", "Sample_Test1", "sample@example.test",
            "09120000000", 1, "Sample", "User", new DateTime(1995, 1, 2));
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors));
        result.Data.PasswordHash = "test-only-password-hash";
        return result.Data;
    }

    private static DefaultHttpContext PrincipalContext(string name) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, name) }, "test"))
    };

    private static async Task WithDatabase(Func<DbContextOptions, Task> test)
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(PersistenceSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"Persistence_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        };
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
        await using var db = CreateContext(options);
        try
        {
            await db.Database.MigrateAsync();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            await test(options);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}

public sealed class PersistenceSqlServerFactAttribute : FactAttribute
{
    internal const string ConnectionStringVariable = "PERSISTENCE_TEST_SQL";

    public PersistenceSqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
            Skip = $"Set {ConnectionStringVariable} to a disposable SQL Server connection string.";
    }
}
