using Application;
using Application.Abstractions;
using Application.Abstractions.Persistence;
using Application.DiscountCoupons.Create;
using Autofac.Extensions.DependencyInjection;
using Domain.Aggregates.DiscountCoupons;
using Domain.Aggregates.DiscountCoupons.Events;
using Domain.SeedWork;
using Infrastructure;
using Infrastructure.Persistence;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Data.Common;
using Xunit;

namespace Api.IntegrationTests;

public sealed class DiscountCouponPersistenceTests
{
    [CouponSqlServerFact]
    public Task CreateCommandUsesScopedUnitOfWorkAndPublishesAfterCommit() => WithDatabase(async services =>
    {
        await using var writer = services.CreateAsyncScope();
        await using var reader = services.CreateAsyncScope();
        var db = writer.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var unit = writer.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var otherUnit = reader.ServiceProvider.GetRequiredService<IUnitOfWork>();
        Assert.Same(db, unit);
        Assert.Same(reader.ServiceProvider.GetRequiredService<ApplicationDbContext>(), otherUnit);
        Assert.NotSame(unit, otherUnit);

        var publisher = Mock.Get(writer.ServiceProvider.GetRequiredService<IDomainEventPublisher>());
        var repository = reader.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        DiscountCoupon? visibleAtPublication = null;
        publisher.Setup(p => p.PublishAsync(It.IsAny<DiscountCouponCreatedEvent>(), CancellationToken.None))
            .Returns(async (IDomainEvent notification, CancellationToken token) =>
            {
                var created = (DiscountCouponCreatedEvent)notification;
                visibleAtPublication = await repository.FindByIdAsync(created.CouponId, token);
            });

        var result = await writer.ServiceProvider.GetRequiredService<ISender>().Send(NewCreateCommand());

        Assert.True(result.IsSuccess);
        Assert.Equal(result.Data.Id, Assert.IsType<DiscountCoupon>(visibleAtPublication).Id);
        Assert.Same(db.DiscountCoupons.Local.Single(),
            await writer.ServiceProvider.GetRequiredService<IDiscountCouponRepository>()
                .FindByIdAsync(result.Data.Id, CancellationToken.None));
        var saved = reader.ServiceProvider.GetRequiredService<ApplicationDbContext>().Entry(visibleAtPublication!);
        var createdDate = saved.Property<DateTime>("CreatedDate").CurrentValue;
        Assert.NotEqual(default, createdDate);
        Assert.Equal("coupon-writer", saved.Property<string>("CreatedBy").CurrentValue);
        Assert.Equal(createdDate, saved.Property<DateTime?>("UpdatedDate").CurrentValue);
        Assert.Equal("coupon-writer", saved.Property<string>("UpdatedBy").CurrentValue);
        Assert.Equal(0, await unit.SaveChangesAsync());
        var published = Assert.Single(publisher.Invocations);
        Assert.Equal(new DiscountCouponCreatedEvent(result.Data.Id), published.Arguments[0]);
    });

    [CouponSqlServerFact]
    public Task StaleUpdateFailsAndRollsBackOtherWritesInTheCommand() => WithDatabase(async services =>
    {
        await using var editor = services.CreateAsyncScope();
        await using var deleter = services.CreateAsyncScope();
        var sender = editor.ServiceProvider.GetRequiredService<ISender>();
        var create = NewCreateCommand();
        var original = await sender.Send(create);
        Assert.True(original.IsSuccess);
        var stale = editor.ServiceProvider.GetRequiredService<ApplicationDbContext>().DiscountCoupons.Local.Single();

        var deleteDb = deleter.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var current = await deleteDb.DiscountCoupons.SingleAsync();
        deleteDb.DiscountCoupons.Remove(current);
        await deleter.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();

        Assert.True(stale.Update(40, create.ValidDateFrom, create.ValidDateTo).IsSuccess);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => sender.Send(create));

        await using var reader = services.CreateAsyncScope();
        Assert.Empty(await reader.ServiceProvider.GetRequiredService<ApplicationDbContext>().DiscountCoupons.ToListAsync());
        var publisher = Mock.Get(editor.ServiceProvider.GetRequiredService<IDomainEventPublisher>());
        var published = Assert.Single(publisher.Invocations);
        Assert.Equal(new DiscountCouponCreatedEvent(original.Data.Id), published.Arguments[0]);
    });

    [CouponSqlServerFact]
    public Task OutboxRowAndCouponShareOneCommit() => WithTestOutbox(async (services, observer) =>
    {
        await using var writer = services.CreateAsyncScope();
        await using var reader = services.CreateAsyncScope();
        var readDb = reader.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var publisher = Mock.Get(writer.ServiceProvider.GetRequiredService<IDomainEventPublisher>());
        var rowsAtPublication = new List<Guid>();
        publisher.Setup(p => p.PublishAsync(It.IsAny<DiscountCouponCreatedEvent>(), CancellationToken.None))
            .Returns(async () => rowsAtPublication.AddRange(await readDb.Set<TestOutboxRow>()
                .Select(row => row.CouponId).ToListAsync()));

        var result = await writer.ServiceProvider.GetRequiredService<ISender>().Send(NewCreateCommand());

        Assert.True(result.IsSuccess);
        Assert.Equal(1, observer.SaveCount);
        Assert.Equal(1, observer.CommitCount);
        Assert.Equal(result.Data.Id, Assert.Single(rowsAtPublication));
        Assert.Equal(result.Data.Id, (await readDb.DiscountCoupons.SingleAsync()).Id);
        Assert.Single(publisher.Invocations);
    });

    [CouponSqlServerFact]
    public Task SqlRejectsOutboxRowAndRollsBackCouponWithoutPublishing() => WithTestOutbox(async (services, observer) =>
    {
        await using var writer = services.CreateAsyncScope();
        var command = NewCreateCommand(40);
        var sender = writer.ServiceProvider.GetRequiredService<ISender>();

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => sender.Send(command));

        Assert.Equal(547, Assert.IsType<SqlException>(failure.InnerException).Number);
        Assert.Equal(1, observer.SaveCount);
        Assert.Equal(0, observer.CommitCount);
        Assert.Equal(1, observer.CouponInsertCount);
        var publisher = Mock.Get(writer.ServiceProvider.GetRequiredService<IDomainEventPublisher>());
        Assert.Empty(publisher.Invocations);
        await using var reader = services.CreateAsyncScope();
        var readDb = reader.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await readDb.DiscountCoupons.ToListAsync());
        Assert.Empty(await readDb.Set<TestOutboxRow>().ToListAsync());
    });

    [CouponSqlServerFact]
    public Task Repository_AddsAndUpdatesThroughTheCallerOwnedSave() => WithDatabase(async services =>
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var businessDate = new DateTime(2026, 6, 1);
        var created = DiscountCoupon.Create(15, businessDate, businessDate.AddDays(2), businessDate);
        Assert.True(created.IsSuccess);
        var coupon = created.Data;

        await using var editScope = services.CreateAsyncScope();
        var editor = editScope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();

        await using (var addScope = services.CreateAsyncScope())
        {
            var writer = addScope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
            var db = addScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var canceled = new CancellationToken(canceled: true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.AddAsync(coupon, canceled));
            await writer.AddAsync(coupon, token);
            Assert.Null(await editor.FindByIdAsync(coupon.Id, token));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.FindByIdAsync(coupon.Id, canceled));
            Assert.Same(coupon, await writer.FindByIdAsync(coupon.Id, token));
            Assert.Null(await writer.FindByIdAsync(Guid.NewGuid(), token));
            Assert.Null(await editor.FindByIdAsync(coupon.Id, token));
            Assert.Equal(1, await db.SaveChangesAsync(token));
        }

        var loaded = Assert.IsType<DiscountCoupon>(await editor.FindByIdAsync(coupon.Id, token));
        Assert.Equal(coupon.Id, loaded.Id);
        Assert.Equal(15, loaded.DiscountPercent.Value);
        Assert.Equal(businessDate, loaded.ValidDateFrom.Value);
        Assert.Equal(businessDate.AddDays(2), loaded.ValidDateTo.Value);

        var updatedFrom = businessDate.AddDays(1);
        var updatedTo = businessDate.AddDays(5);
        Assert.True(loaded.Update(30, updatedFrom, updatedTo, businessDate).IsSuccess);
        Assert.Same(loaded, await editor.FindByIdAsync(coupon.Id, token));
        await using (var beforeSaveScope = services.CreateAsyncScope())
        {
            var reader = beforeSaveScope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
            var saved = Assert.IsType<DiscountCoupon>(await reader.FindByIdAsync(coupon.Id, token));
            Assert.Equal(15, saved.DiscountPercent.Value);
            Assert.Equal(businessDate, saved.ValidDateFrom.Value);
            Assert.Equal(businessDate.AddDays(2), saved.ValidDateTo.Value);
        }

        var editDb = editScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await editDb.SaveChangesAsync(token));
        await using var afterSaveScope = services.CreateAsyncScope();
        var afterSave = afterSaveScope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        var updated = Assert.IsType<DiscountCoupon>(await afterSave.FindByIdAsync(coupon.Id, token));
        Assert.Equal(30, updated.DiscountPercent.Value);
        Assert.Equal(updatedFrom, updated.ValidDateFrom.Value);
        Assert.Equal(updatedTo, updated.ValidDateTo.Value);
    });

    [CouponSqlServerFact]
    public Task ReadHistoricalCoupons_RestoresBothStoredDates() => WithDatabase(async services =>
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        var today = DateTime.Today;
        var activeId = Guid.NewGuid();
        var activeFrom = today.AddDays(-1);
        var activeTo = today.AddDays(1);
        var expiredId = Guid.NewGuid();
        var expiredFrom = today.AddDays(-7);
        var expiredTo = today.AddDays(-2);

        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO [DiscountCoupons] ([Id], [DiscountPercent], [ValidDateFrom], [ValidDateTo])
            VALUES ({activeId}, {50}, {activeFrom}, {activeTo}),
                   ({expiredId}, {25}, {expiredFrom}, {expiredTo})");

        var coupons = await db.DiscountCoupons.AsNoTracking().ToDictionaryAsync(coupon => coupon.Id);

        Assert.Equal(2, coupons.Count);
        Assert.Equal(activeFrom, coupons[activeId].ValidDateFrom.Value);
        Assert.Equal(activeTo, coupons[activeId].ValidDateTo.Value);
        Assert.Equal(expiredFrom, coupons[expiredId].ValidDateFrom.Value);
        Assert.Equal(expiredTo, coupons[expiredId].ValidDateTo.Value);

        var active = Assert.IsType<DiscountCoupon>(await repository.FindByIdAsync(activeId, CancellationToken.None));
        Assert.Equal(activeFrom, active.ValidDateFrom.Value);
        Assert.Equal(activeTo, active.ValidDateTo.Value);
        var expired = Assert.IsType<DiscountCoupon>(await repository.FindByIdAsync(expiredId, CancellationToken.None));
        Assert.Equal(expiredFrom, expired.ValidDateFrom.Value);
        Assert.Equal(expiredTo, expired.ValidDateTo.Value);
    });

    private static CreateDiscountCouponCommand NewCreateCommand(int percent = 25)
    {
        var from = DateTime.Today.AddDays(1);
        return new CreateDiscountCouponCommand(percent, from, from.AddDays(2));
    }

    private static IServiceCollection CreateRegistrations(string connectionString)
    {
        var registrations = new ServiceCollection();
        registrations.AddApplication();
        registrations.AddSingleton(Mock.Of<ICurrentUser>(user => user.Name == "coupon-writer"));
        registrations.AddSingleton(Mock.Of<IDomainEventPublisher>());
        registrations.AddInfrastructurePersistence(connectionString);
        return registrations;
    }

    private static Task WithTestOutbox(Func<IServiceProvider, WriteObserver, Task> test) =>
        WithDatabase(async services =>
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE TestOutbox (
                    CouponId uniqueidentifier PRIMARY KEY REFERENCES DiscountCoupons(Id),
                    DiscountPercent int NOT NULL CHECK (DiscountPercent < 40)
                )
                """);

            var observer = new WriteObserver();
            var connectionString = db.Database.GetConnectionString()!;
            var registrations = CreateRegistrations(connectionString);
            var options = new DbContextOptionsBuilder<OutboxTestContext>()
                .UseSqlServer(connectionString, sql => sql.MaxBatchSize(1))
                .AddInterceptors(new StageOutboxRow(observer), new ObserveCouponInsert(observer),
                    new ObserveCommit(observer)).Options;
            registrations.AddScoped<ApplicationDbContext>(provider => new OutboxTestContext(options,
                provider.GetRequiredService<ICurrentUser>(), provider.GetRequiredService<IDomainEventPublisher>()));
            await using var outboxServices = BuildProvider(registrations);
            await test(outboxServices, observer);
        });

    private sealed class OutboxTestContext : ApplicationDbContext
    {
        public OutboxTestContext(DbContextOptions options, ICurrentUser user, IDomainEventPublisher publisher)
            : base(options, user, publisher)
        {
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            var outbox = builder.Entity<TestOutboxRow>();
            outbox.ToTable("TestOutbox").HasKey(row => row.CouponId);
            outbox.HasOne<DiscountCoupon>().WithOne().HasForeignKey<TestOutboxRow>(row => row.CouponId);
        }
    }

    private sealed class TestOutboxRow
    {
        public Guid CouponId { get; init; }
        public int DiscountPercent { get; init; }
    }

    private sealed class StageOutboxRow : SaveChangesInterceptor
    {
        private readonly WriteObserver _observer;

        public StageOutboxRow(WriteObserver observer) => _observer = observer;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _observer.SaveCount++;
            var context = eventData.Context!;
            var coupons = context.ChangeTracker.Entries<DiscountCoupon>().Select(entry => entry.Entity).ToArray();
            foreach (var coupon in coupons)
            {
                foreach (var created in coupon.DomainEvents.OfType<DiscountCouponCreatedEvent>())
                {
                    context.Add(new TestOutboxRow
                    {
                        CouponId = created.CouponId,
                        DiscountPercent = coupon.DiscountPercent.Value!.Value
                    });
                }
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class WriteObserver
    {
        public int SaveCount { get; set; }
        public int CommitCount { get; set; }
        public int CouponInsertCount { get; set; }
    }

    private sealed class ObserveCouponInsert : DbCommandInterceptor
    {
        private readonly WriteObserver _observer;

        public ObserveCouponInsert(WriteObserver observer) => _observer = observer;

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("INSERT INTO [DiscountCoupons]", StringComparison.Ordinal))
                _observer.CouponInsertCount++;

            return ValueTask.FromResult(result);
        }
    }

    private sealed class ObserveCommit : DbTransactionInterceptor
    {
        private readonly WriteObserver _observer;

        public ObserveCommit(WriteObserver observer) => _observer = observer;

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            _observer.CommitCount++;
            return Task.CompletedTask;
        }
    }

    private static async Task WithDatabase(Func<IServiceProvider, Task> test)
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(CouponSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"CouponDates_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        };
        var registrations = CreateRegistrations(connection.ConnectionString);
        await using var services = BuildProvider(registrations);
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

    private static AutofacServiceProvider BuildProvider(IServiceCollection registrations)
    {
        var factory = new AutofacServiceProviderFactory();
        return (AutofacServiceProvider)factory.CreateServiceProvider(factory.CreateBuilder(registrations));
    }
}

public sealed class CouponSqlServerFactAttribute : FactAttribute
{
    internal const string ConnectionStringVariable = "COUPON_TEST_SQL";

    public CouponSqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
            Skip = $"Set {ConnectionStringVariable} to a disposable SQL Server connection string.";
    }
}
