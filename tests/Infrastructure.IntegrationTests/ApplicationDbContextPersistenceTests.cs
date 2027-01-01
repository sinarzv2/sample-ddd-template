using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Application.Abstractions;
using Application.Accounts.ChangePassword;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Provinces;
using Domain.SeedWork;
using Infrastructure.Core;
using Infrastructure.Identity.Persistence;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using RedisOptions = StackExchange.Redis.ConfigurationOptions;

namespace Infrastructure.IntegrationTests;

public sealed class ApplicationDbContextPersistenceTests
{
    private const string InitialMigration = "20230806105228_init";
    private const string OutboxMigration = "20261230194034_AddTransactionalOutbox";
    private const string DispatchMigration = "20261230195100_AddOutboxDispatch";

    [Fact]
    public void SqlServerModel_AuditsMappedEntitiesAndMatchesMigrationSnapshot()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer().Options;
        using var db = CreateContext(options);
        string[] fields = { "CreatedDate", "CreatedBy", "UpdatedDate", "UpdatedBy" };

        string[] identityTables = { "Users", "Roles", "UserClaims", "RoleClaims", "UserRoles", "UserLogins", "UserTokens" };
        Assert.Null(db.Model.FindEntityType(typeof(User)));
        Assert.Null(db.Model.FindEntityType(typeof(Role)));
        Assert.All(db.Model.GetEntityTypes(), entity =>
        {
            var audited = typeof(IEntity).IsAssignableFrom(entity.ClrType) || identityTables.Contains(entity.GetTableName());
            Assert.All(fields, field => Assert.Equal(audited, entity.FindProperty(field) is not null));
        });

        Assert.Equal(new[]
        {
            InitialMigration, "20230806110346_refreshToken", "20261226170318_ProtectRefreshSessions",
            OutboxMigration, DispatchMigration
        }, db.Database.GetMigrations());

        var migrations = db.GetService<IMigrationsAssembly>();
        var initial = migrations.CreateMigration(migrations.Migrations[InitialMigration], db.Database.ProviderName!);
        Assert.IsType<Infrastructure.Migrations.@init>(initial);
        Assert.NotNull(initial.TargetModel.FindEntityType("Domain.SharedKernel.Enumerations.Gender"));

        var snapshot = migrations.ModelSnapshot!;
        var latest = migrations.CreateMigration(migrations.Migrations[DispatchMigration],
            db.Database.ProviderName!);
        var initializer = db.GetService<IModelRuntimeInitializer>();
        var current = db.GetService<IDesignTimeModel>().Model;
        var differ = db.GetService<IMigrationsModelDiffer>();
        foreach (var model in new[] { snapshot.Model, latest.TargetModel })
        {
            var baseline = initializer.Initialize(model, designTime: true);
            Assert.Empty(differ.GetDifferences(baseline.GetRelationalModel(), current.GetRelationalModel()));
        }
    }

    [PersistenceSqlServerFact]
    public Task MissingIdsAndAuditFieldsAcrossSaveOverloads() => WithDatabase(async options =>
    {
        var currentUser = new TestCurrentUser { Name = "creator" };
        await using var db = new ApplicationDbContext(options, currentUser, Mock.Of<IDomainEventPublisher>());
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

            currentUser.Name = "editor";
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
            currentUser.Name = null;
        }
    });

    [PersistenceSqlServerFact]
    public Task FailedSaveRetainsEventsForSuccessfulRetry() => WithDatabase(async options =>
    {
        var publisher = new Mock<IDomainEventPublisher>();
        await using var db = CreateContext(options, publisher.Object);
        var user = NewUser();
        var view = user.DomainEvents;
        var notification = user.RaisePasswordChangedEvent();
        var record = NewRecord(user);
        record.UserName = new string('x', 21);
        db.Users.Add(record);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        publisher.Verify(p => p.PublishAsync(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Same(notification, Assert.Single(view));
        await using var reader = CreateContext(options);
        Assert.Empty(await reader.Users.ToListAsync());
        Assert.Empty(await reader.Set<OutboxMessage>().ToListAsync());

        record.UserName = "valid-user";
        Assert.True(await db.SaveChangesAsync() > 0);
        Assert.Equal(0, await db.SaveChangesAsync());
        publisher.Verify(p => p.PublishAsync(notification, CancellationToken.None), Times.Once);
        Assert.Empty(view);
        Assert.Single(await reader.Users.ToListAsync());
        var message = await reader.Set<OutboxMessage>().SingleAsync();
        Assert.Equal(notification.EventId, message.Id);
        Assert.Equal(notification.OccurredAtUtc, message.CreatedAtUtc);
    });

    [PersistenceSqlServerTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task DeletedPasswordUserCannotLeaveAnOutboxRow(bool permissionCaching, bool useAsync) =>
        WithDatabase(async options =>
        {
            await using var cache = CreatePermissionCache();
            var publisher = new Mock<IDomainEventPublisher>();
            await using var db = CreateContext(WithPermissionCaching(options, permissionCaching, cache), publisher.Object);
            db.Database.AutoTransactionBehavior = AutoTransactionBehavior.Never;
            var record = NewRecord(NewUser());
            record.SecurityStamp = "before";
            db.Users.Add(record);
            Assert.Equal(1, await db.SaveChangesAsync());

            var source = record.DomainEventSource = record.ToDomain();
            var notification = source.RaisePasswordChangedEvent();
            record.SecurityStamp = "after";
            await using (var deleter = CreateContext(options))
            {
                Assert.Equal(1, await deleter.Users.Where(user => user.Id == record.Id).ExecuteDeleteAsync());
            }

            var saveStarted = false;
            db.SavingChanges += (_, _) => saveStarted = true;
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => SaveChanges(db, useAsync));
            Assert.Equal(Diagnostics.DurableDomainEventsRequireTransaction, failure.Message);
            Assert.False(saveStarted);

            await using (var reader = CreateContext(options))
            {
                Assert.False(await reader.Users.AnyAsync(user => user.Id == record.Id));
                Assert.Empty(await reader.Set<OutboxMessage>()
                    .Where(row => row.Type == PasswordChangedV1.MessageType).ToListAsync());
            }

            Assert.Same(notification, Assert.Single(source.DomainEvents));
            Assert.Empty(db.ChangeTracker.Entries<OutboxMessage>());

            db.Database.AutoTransactionBehavior = AutoTransactionBehavior.WhenNeeded;
            var concurrency = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                () => SaveChanges(db, useAsync));
            Assert.Same(record, Assert.Single(concurrency.Entries).Entity);
            Assert.Same(notification, Assert.Single(source.DomainEvents));
            Assert.Empty(db.ChangeTracker.Entries<OutboxMessage>());
            publisher.Verify(p => p.PublishAsync(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()),
                Times.Never);

            await using var check = CreateContext(options);
            Assert.False(await check.Users.AnyAsync(user => user.Id == record.Id));
            Assert.Empty(await check.Set<OutboxMessage>().ToListAsync());
        });

    private static async Task<int> SaveChanges(ApplicationDbContext db, bool useAsync) =>
        useAsync ? await db.SaveChangesAsync(acceptAllChangesOnSuccess: false)
            : db.SaveChanges(acceptAllChangesOnSuccess: false);

    [PersistenceSqlServerFact]
    public Task FailedHandlerLeavesCommittedWriteSuccessfulAndIsNotRetried() => WithDatabase(async options =>
    {
        var user = NewUser();
        var failed = user.RaisePasswordChangedEvent();
        var next = user.RaisePasswordChangedEvent();
        var record = NewRecord(user);
        var committedRowSeen = false;
        var publisher = new Mock<IDomainEventPublisher>();
        publisher.Setup(p => p.PublishAsync(failed, CancellationToken.None)).Returns(async () =>
        {
            await using var reader = CreateContext(options);
            committedRowSeen = await reader.Users.AnyAsync(saved => saved.Id == record.Id).ConfigureAwait(false);
            throw new InvalidOperationException("Test notification handler failed.");
        });
        var logger = new Mock<ILogger<ApplicationDbContext>>();
        await using var db = CreateContext(options, publisher.Object, logger.Object);
        db.Users.Add(record);

        Assert.True(db.SaveChanges() > 0);
        Assert.True(committedRowSeen);
        Assert.Empty(user.DomainEvents);
        Assert.Equal(0, await db.SaveChangesAsync());
        publisher.Verify(p => p.PublishAsync(failed, CancellationToken.None), Times.Once);
        publisher.Verify(p => p.PublishAsync(next, CancellationToken.None), Times.Once);
        Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log) &&
            Equals(call.Arguments[0], LogLevel.Error));
        await using var check = CreateContext(options);
        Assert.Single(await check.Users.ToListAsync());
    });

    [PersistenceSqlServerTheory]
    [InlineData(AutoTransactionBehavior.WhenNeeded, false)]
    [InlineData(AutoTransactionBehavior.Never, false)]
    [InlineData(AutoTransactionBehavior.Never, true)]
    public Task ExplicitTransactionPublishesAfterCommitAndDiscardsOnRollback(
        AutoTransactionBehavior automaticTransactions, bool permissionCaching) => WithDatabase(async options =>
    {
        var publisher = new Mock<IDomainEventPublisher>();
        await using var cache = CreatePermissionCache();
        await using var db = CreateContext(WithPermissionCaching(options, permissionCaching, cache), publisher.Object);
        db.Database.AutoTransactionBehavior = automaticTransactions;
        var rolledBack = NewUser();
        var rolledBackView = rolledBack.DomainEvents;
        var discarded = rolledBack.RaisePasswordChangedEvent();
        await db.ExecuteInTransactionAsync(async () =>
        {
            var rolledBackRecord = NewRecord(rolledBack);
            db.Users.Add(rolledBackRecord);
            Assert.Equal(1, await db.SaveChangesAsync(acceptAllChangesOnSuccess: false));
            Assert.Equal(EntityState.Added, db.Entry(rolledBackRecord).State);
            return false;
        }, commit => commit, CancellationToken.None);
        Assert.Empty(rolledBackView);
        await using (var reader = CreateContext(options))
        {
            Assert.Empty(await reader.Users.ToListAsync());
            Assert.Empty(await reader.Set<OutboxMessage>().ToListAsync());
        }

        var committed = NewUser();
        var committedView = committed.DomainEvents;
        var published = committed.RaisePasswordChangedEvent();
        var record = NewRecord(committed);
        db.Users.Add(record);
        if (automaticTransactions == AutoTransactionBehavior.Never)
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Equal(Diagnostics.DurableDomainEventsRequireTransaction, failure.Message);
            Assert.Same(published, Assert.Single(committedView));
        }

        string? nameAtPublication = null;
        publisher.Setup(p => p.PublishAsync(published, CancellationToken.None)).Returns(async () =>
        {
            await using var reader = CreateContext(options);
            nameAtPublication = (await reader.Users.SingleAsync()).UserName;
            throw new InvalidOperationException("Test notification handler failed after the explicit commit.");
        });
        Assert.True(await db.ExecuteInTransactionAsync(async () =>
        {
            Assert.Equal(1, db.SaveChanges(acceptAllChangesOnSuccess: false));
            Assert.Equal(EntityState.Added, db.Entry(record).State);
            Assert.Empty(db.ChangeTracker.Entries<OutboxMessage>());
            db.ChangeTracker.AcceptAllChanges();
            record.UserName = "updated-user";
            await db.SaveChangesAsync();
            Assert.Equal(published.EventId, await db.Set<OutboxMessage>().Select(row => row.Id).SingleAsync());
            publisher.Verify(p => p.PublishAsync(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Never);
            return true;
        }, commit => commit, CancellationToken.None));

        Assert.Equal("updated-user", nameAtPublication);
        Assert.Empty(committedView);
        Assert.Equal(0, await db.SaveChangesAsync());
        publisher.Verify(p => p.PublishAsync(published, CancellationToken.None), Times.Once);
        publisher.Verify(p => p.PublishAsync(discarded, CancellationToken.None), Times.Never);
        await using var check = CreateContext(options);
        Assert.Equal(record.Id, (await check.Users.SingleAsync()).Id);
        Assert.Equal(published.EventId, await check.Set<OutboxMessage>().Select(row => row.Id).SingleAsync());
    });

    [PersistenceSqlServerFact]
    public Task PasswordConsumerCommitsReceiptAndEffectTogetherWithAutomaticTransactionsDisabled() =>
        WithDatabase(async options =>
        {
            var commitFailure = new RejectFirstCommit();
            var writerOptions = new DbContextOptionsBuilder(options).AddInterceptors(commitFailure).Options;
            await using var db = CreateContext(writerOptions);
            db.Database.AutoTransactionBehavior = AutoTransactionBehavior.Never;
            var handler = new PasswordChangedOutboxHandler(db, new LocalOutboxTransport());
            var occurredAt = DateTimeOffset.UtcNow;
            var message = new OutboxMessage
            {
                Id = Guid.NewGuid(),
                Payload = JsonSerializer.Serialize(new PasswordChangedV1.Body(Guid.NewGuid(), occurredAt))
            };

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => handler.HandleAsync(message, CancellationToken.None));
            Assert.Same(commitFailure.Failure, failure);
            await using (var reader = CreateContext(options))
            {
                Assert.Empty(await reader.Set<OutboxConsumerReceipt>().ToListAsync());
                Assert.Empty(await reader.Set<PasswordChangedDemoEffect>().ToListAsync());
            }

            Assert.Null(await handler.HandleAsync(message, CancellationToken.None));
            Assert.Null(await handler.HandleAsync(message, CancellationToken.None));
            await using var check = CreateContext(options);
            var receipt = await check.Set<OutboxConsumerReceipt>().SingleAsync();
            Assert.Equal(message.Id, receipt.MessageId);
            Assert.Equal(PasswordChangedOutboxHandler.ConsumerName, receipt.ConsumerName);
            var effect = await check.Set<PasswordChangedDemoEffect>().SingleAsync();
            Assert.Equal(message.Id, effect.MessageId);
            Assert.Equal(occurredAt, effect.OccurredAtUtc);
        });

    [PersistenceSqlServerFact]
    public Task FailedOutboxInsertPreventsBusinessCommitAndCanBeRetriedAfterMigration() => WithDatabase(async options =>
    {
        await using var db = CreateContext(options);
        var record = NewRecord(NewUser());
        record.SecurityStamp = "before";
        db.Users.Add(record);
        await db.SaveChangesAsync();

        // Run against the previous schema to make SQL Server reject the required outbox insert.
        await db.GetService<IMigrator>().MigrateAsync("20261226170318_ProtectRefreshSessions");
        record.DomainEventSource = record.ToDomain();
        var notification = record.DomainEventSource.RaisePasswordChangedEvent();
        record.SecurityStamp = "after";

        var exception = Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        Assert.Equal(208, Assert.IsType<SqlException>(exception.InnerException).Number);
        await using var reader = CreateContext(options);
        Assert.Equal("before", await reader.Users.Select(user => user.SecurityStamp).SingleAsync());

        await reader.Database.MigrateAsync();
        Assert.Empty(await reader.Set<OutboxMessage>().ToListAsync());
        Assert.Equal(1, await db.SaveChangesAsync(acceptAllChangesOnSuccess: false));
        db.ChangeTracker.AcceptAllChanges();
        Assert.Equal(0, await db.SaveChangesAsync());
        Assert.Equal("after", await reader.Users.Select(user => user.SecurityStamp).SingleAsync());
        Assert.Equal(notification.EventId, await reader.Set<OutboxMessage>().Select(row => row.Id).SingleAsync());
    });

    [PersistenceSqlServerFact]
    public Task FailedOutboxSaveWithoutSavepointsPreventsCommitEvenIfCaught() => WithDatabase(async options =>
    {
        await using var db = CreateContext(options);
        db.Database.AutoSavepointsEnabled = false;
        var user = NewUser();
        user.RaisePasswordChangedEvent();
        var record = NewRecord(user);
        record.UserName = new string('x', 21);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.ExecuteInTransactionAsync(async () =>
        {
            db.Users.Add(record);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            return true;
        }, commit => commit, CancellationToken.None));

        await using var reader = CreateContext(options);
        Assert.Empty(await reader.Users.ToListAsync());
        Assert.Empty(await reader.Set<OutboxMessage>().ToListAsync());
    });

    private static ApplicationDbContext CreateContext(DbContextOptions options, IDomainEventPublisher? publisher = null,
        ILogger<ApplicationDbContext>? logger = null) =>
        new(options, Mock.Of<ICurrentUser>(), publisher ?? Mock.Of<IDomainEventPublisher>(), logger);

    private static RedisPermissionCache CreatePermissionCache() =>
        new(new RedisOptions(), "Persistence", "Api", "Testing", TimeSpan.FromSeconds(60),
            NullLogger<RedisPermissionCache>.Instance);

    private static DbContextOptions WithPermissionCaching(DbContextOptions options, bool enabled,
        RedisPermissionCache cache)
    {
        if (!enabled)
            return options;

        var changes = new PermissionChangeInterceptor(cache, NullLogger<PermissionChangeInterceptor>.Instance);
        return new DbContextOptionsBuilder(options).AddInterceptors(changes, new PermissionCommitInterceptor(changes))
            .Options;
    }

    private sealed class RejectFirstCommit : DbTransactionInterceptor
    {
        private bool _rejected;
        public InvalidOperationException Failure { get; } = new("Test failure before committing the receipt and effect.");

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (_rejected)
                return ValueTask.FromResult(result);

            _rejected = true;
            throw Failure;
        }
    }

    private static User NewUser()
    {
        var result = User.Create("sample-user", "Sample_Test1", "sample@example.test",
            "09120000000", 1, "Sample", "User", new DateTime(1995, 1, 2));
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors));
        return result.Data;
    }

    private static IdentityUserRecord NewRecord(User user)
    {
        var record = IdentityUserRecord.FromDomain(user);
        record.PasswordHash = "test-only-password-hash";
        return record;
    }

    private sealed class TestCurrentUser : ICurrentUser
    {
        public Guid? UserId => null;
        public string? Name { get; set; }
    }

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

public sealed class PersistenceSqlServerFactAttribute : FactAttribute, IRealServiceTest
{
    internal const string ConnectionStringVariable = "PERSISTENCE_TEST_SQL";

    public PersistenceSqlServerFactAttribute(
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
            Skip = $"Set {ConnectionStringVariable} to a disposable SQL Server connection string.";
    }
}

public sealed class PersistenceSqlServerTheoryAttribute : TheoryAttribute, IRealServiceTest
{
    public PersistenceSqlServerTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PersistenceSqlServerFactAttribute.ConnectionStringVariable)))
            Skip = $"Set {PersistenceSqlServerFactAttribute.ConnectionStringVariable} to a disposable SQL Server connection string.";
    }
}
