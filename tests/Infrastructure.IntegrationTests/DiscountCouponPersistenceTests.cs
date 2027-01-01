using Api.Common.Middlewares;
using Application;
using Application.Abstractions;
using Application.Abstractions.Persistence;
using Application.DiscountCoupons.Create;
using Application.DiscountCoupons.GetSummary;
using Autofac.Extensions.DependencyInjection;
using Common.Resources.Messages;
using Domain.Aggregates.DiscountCoupons;
using Domain.Aggregates.DiscountCoupons.Events;
using Domain.SeedWork;
using Infrastructure;
using Infrastructure.Persistence;
using Mapster;
using MapsterMapper;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Data.Common;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using Xunit;

namespace Infrastructure.IntegrationTests;

public sealed class DiscountCouponPersistenceTests
{
    [Fact]
    public void SummaryReaderIsTransientAndScopedMappersShareTheCompiledConfiguration()
    {
        using var factory = new TestingApiFactory();
        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();
        var firstReader = first.ServiceProvider.GetRequiredService<IDiscountCouponSummaryReader>();
        var secondReader = second.ServiceProvider.GetRequiredService<IDiscountCouponSummaryReader>();
        var firstMapper = first.ServiceProvider.GetRequiredService<IMapper>();
        var secondMapper = second.ServiceProvider.GetRequiredService<IMapper>();

        Assert.NotSame(firstReader, first.ServiceProvider.GetRequiredService<IDiscountCouponSummaryReader>());
        Assert.NotSame(firstReader, secondReader);
        Assert.Same(firstMapper, first.ServiceProvider.GetRequiredService<IMapper>());
        Assert.NotSame(firstMapper, secondMapper);
        Assert.Same(first.ServiceProvider.GetRequiredService<TypeAdapterConfig>(), firstMapper.Config);
        Assert.Same(firstMapper.Config, secondMapper.Config);
        Assert.NotSame(TypeAdapterConfig.GlobalSettings, firstMapper.Config);

        var repository = Assert.Single(first.ServiceProvider.GetServices<IDiscountCouponRepository>());
        Assert.Same(repository, first.ServiceProvider.GetRequiredService<IDiscountCouponRepository>());
        Assert.NotSame(repository, second.ServiceProvider.GetRequiredService<IDiscountCouponRepository>());
    }

    [CouponSqlServerFact]
    public Task SummaryQueryProjectsHistoricalCouponInOneSqlCommand()
    {
        var observer = new SummarySqlObserver();
        return WithDatabase(async services =>
        {
            var from = new DateTime(2019, 2, 1);
            var to = from.AddDays(10);
            var coupon = DiscountCoupon.Create(35, from, to, businessDate: from).Data;
            var otherCoupon = DiscountCoupon.Create(10, from, to, businessDate: from).Data;
            await using (var writer = services.CreateAsyncScope())
            {
                var repository = writer.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
                await repository.AddAsync(coupon, CancellationToken.None);
                await repository.AddAsync(otherCoupon, CancellationToken.None);
                await writer.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
            }

            observer.Reads.Clear();
            await using var reader = services.CreateAsyncScope();
            var handler = reader.ServiceProvider.GetRequiredService<IQueryHandler<GetDiscountCouponSummaryQuery, DiscountCouponSummary?>>();
            var found = await handler.Handle(new GetDiscountCouponSummaryQuery(coupon.Id));

            Assert.True(found.IsSuccess);
            Assert.Equal(new DiscountCouponSummary
            {
                Id = coupon.Id,
                DiscountPercent = 35,
                ValidDateFrom = from,
                ValidDateTo = to
            }, found.Data);
            AssertSummarySql(Assert.Single(observer.Reads), coupon.Id);
            Assert.Empty(reader.ServiceProvider.GetRequiredService<ApplicationDbContext>().ChangeTracker.Entries());

            observer.Reads.Clear();
            var missingId = Guid.NewGuid();
            var missing = await handler.Handle(new GetDiscountCouponSummaryQuery(missingId));
            Assert.True(missing.IsSuccess);
            Assert.Null(missing.Data);
            AssertSummarySql(Assert.Single(observer.Reads), missingId);

            observer.Reads.Clear();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                handler.Handle(new GetDiscountCouponSummaryQuery(coupon.Id), new CancellationToken(canceled: true)));
            Assert.Empty(observer.Reads);
            Assert.Empty(reader.ServiceProvider.GetRequiredService<ApplicationDbContext>().ChangeTracker.Entries());
        }, services => services.ConfigureDbContext<ApplicationDbContext>(options => options.AddInterceptors(observer)));
    }

    private static void AssertSummarySql(SummarySqlRead read, Guid id)
    {
        Assert.Equal(new[] { "DiscountPercent", "Id", "ValidDateFrom", "ValidDateTo" }, read.Columns.Order());
        Assert.Contains("FROM [DiscountCoupons]", read.Sql);
        Assert.DoesNotContain("JOIN", read.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("*", read.Sql);

        var parameter = Assert.Single(read.Parameters);
        Assert.Equal(id, parameter.Value);
        Assert.Matches(@"(?i)\bWHERE\s+\[[^\]]+\]\.\[Id\]\s*=\s*" + Regex.Escape(parameter.Name), read.Sql);
    }

    private sealed record SummarySqlRead(string Sql, string[] Columns, (string Name, object Value)[] Parameters);

    private sealed class SummarySqlObserver : DbCommandInterceptor
    {
        public List<SummarySqlRead> Reads { get; } = new();

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            Reads.Add(new SummarySqlRead(command.CommandText,
                Enumerable.Range(0, result.FieldCount).Select(result.GetName).ToArray(),
                command.Parameters.Cast<DbParameter>().Select(parameter => (parameter.ParameterName, parameter.Value!))
                    .ToArray()));
            return ValueTask.FromResult(result);
        }
    }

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

        var result = await writer.ServiceProvider.GetRequiredService<ICommandHandler<CreateDiscountCouponCommand, CreatedDiscountCoupon>>().Handle(NewCreateCommand());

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
        var handler = editor.ServiceProvider.GetRequiredService<ICommandHandler<CreateDiscountCouponCommand, CreatedDiscountCoupon>>();
        var create = NewCreateCommand();
        var original = await handler.Handle(create);
        Assert.True(original.IsSuccess);
        var stale = editor.ServiceProvider.GetRequiredService<ApplicationDbContext>().DiscountCoupons.Local.Single();

        var deleteDb = deleter.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var current = await deleteDb.DiscountCoupons.SingleAsync();
        deleteDb.DiscountCoupons.Remove(current);
        await deleter.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();

        Assert.True(stale.Update(40, create.ValidDateFrom, create.ValidDateTo).IsSuccess);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => handler.Handle(create));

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

        var result = await writer.ServiceProvider.GetRequiredService<ICommandHandler<CreateDiscountCouponCommand, CreatedDiscountCoupon>>().Handle(NewCreateCommand());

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
        var handler = writer.ServiceProvider.GetRequiredService<ICommandHandler<CreateDiscountCouponCommand, CreatedDiscountCoupon>>();

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => handler.Handle(command));

        var sqlError = Assert.IsType<SqlException>(failure.InnerException);
        Assert.Equal(547, sqlError.Number);
        Assert.Contains("FK_TestOutbox_AllowedDiscountPercent", sqlError.Message, StringComparison.Ordinal);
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
    public Task Cancelled_unit_of_work_preserves_the_pending_aggregate_for_retry() => WithDatabase(async services =>
    {
        await using var writer = services.CreateAsyncScope();
        await using var reader = services.CreateAsyncScope();
        var repository = writer.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        var independentRepository = reader.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        var unit = writer.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var publisher = Mock.Get(writer.ServiceProvider.GetRequiredService<IDomainEventPublisher>());
        var date = new DateTime(2026, 6, 1);
        var coupon = DiscountCoupon.Create(25, date, date.AddDays(1), date).Data;
        var token = TestContext.Current.CancellationToken;
        await repository.AddAsync(coupon, token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            unit.SaveChangesAsync(new CancellationToken(canceled: true)));
        Assert.Null(await independentRepository.FindByIdAsync(coupon.Id, token));
        Assert.Empty(publisher.Invocations);
        Assert.Same(coupon, await repository.FindByIdAsync(coupon.Id, token));

        Assert.Equal(1, await unit.SaveChangesAsync(token));
        Assert.Equal(coupon.Id, (await independentRepository.FindByIdAsync(coupon.Id, token))?.Id);
        Assert.Equal(0, await unit.SaveChangesAsync(token));
        var published = Assert.Single(publisher.Invocations);
        Assert.Equal(new DiscountCouponCreatedEvent(coupon.Id), published.Arguments[0]);
    });

    [CouponSqlServerFact]
    public Task ReadCoupon_RejectsOutOfRangePercent() => WithDatabase(async services =>
    {
        await using var scope = services.CreateAsyncScope();
        await using var storage = OpenStorage(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
        var repository = scope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        var handler = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetDiscountCouponSummaryQuery, DiscountCouponSummary?>>();
        var from = new DateTime(2020, 1, 1);
        var to = from.AddDays(1);

        foreach (var percent in new[] { 101, -1 })
        {
            var id = Guid.NewGuid();
            storage.Add(new CouponRow(id, percent, from, to));
            await storage.SaveChangesAsync();

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => repository.FindByIdAsync(id, CancellationToken.None));
            Assert.Equal(Diagnostics.StoredDiscountPercentInvalid, failure.Message);

            var query = new GetDiscountCouponSummaryQuery(id);
            var summaryFailure = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(query));
            Assert.Equal(failure.Message, summaryFailure.Message);

            using var body = new MemoryStream();
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            http.Request.Path = "/api/test";
            http.Response.Body = body;
            var middleware = new CustomExceptionHandlerMiddleware(
                async request => { await handler.Handle(query, request.RequestAborted); },
                Mock.Of<IWebHostEnvironment>(),
                NullLogger<CustomExceptionHandlerMiddleware>.Instance);
            await middleware.Invoke(http);

            Assert.Equal(StatusCodes.Status500InternalServerError, http.Response.StatusCode);
            body.Position = 0;
            using var response = await JsonDocument.ParseAsync(body);
            var envelope = response.RootElement;
            Assert.Equal(new[] { "errors", "isSuccess", "successes" }, envelope.EnumerateObject().Select(p => p.Name).Order());
            Assert.False(envelope.GetProperty("isSuccess").GetBoolean());
            Assert.Empty(envelope.GetProperty("successes").EnumerateArray());
            Assert.Equal(SharedKernel.Utilities.StringExtensions.CleanString(Errors.UnexpectedError),
                Assert.Single(envelope.GetProperty("errors").EnumerateArray()).GetString());
        }
    });

    [CouponSqlServerFact]
    public Task ReadCoupon_RejectsReversedDates() => WithDatabase(async services =>
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IDiscountCouponRepository>();
        var from = new DateTime(2020, 1, 2);
        var to = from.AddDays(-1);
        var id = Guid.NewGuid();
        await using var storage = OpenStorage(db);
        storage.Add(new CouponRow(id, 25, from, to));
        await storage.SaveChangesAsync();

        var message = Diagnostics.DiscountCouponDatesOutOfOrder;
        var untrackedFailure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.DiscountCoupons.AsNoTracking().SingleAsync(coupon => coupon.Id == id));
        Assert.Equal(message, untrackedFailure.Message);
        var trackedFailure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => repository.FindByIdAsync(id, CancellationToken.None));
        Assert.Equal(message, trackedFailure.Message);
        Assert.Empty(db.DiscountCoupons.Local);

        var summary = await scope.ServiceProvider.GetRequiredService<IQueryHandler<GetDiscountCouponSummaryQuery, DiscountCouponSummary?>>()
            .Handle(new GetDiscountCouponSummaryQuery(id));
        Assert.True(summary.IsSuccess);
        Assert.Equal(from, summary.Data!.ValidDateFrom);
        Assert.Equal(to, summary.Data.ValidDateTo);
    });

    [CouponSqlServerFact]
    public Task ReadCoupon_RejectsTimeInDateOnlyFields() => WithDatabase(async services =>
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var date = new DateTime(2020, 1, 1);
        await using var storage = OpenStorage(db);

        foreach (var (from, to, field) in new[]
        {
            (date.AddHours(1), date.AddDays(1), "ValidDateFrom"),
            (date, date.AddHours(1), "ValidDateTo")
        })
        {
            var id = Guid.NewGuid();
            storage.Add(new CouponRow(id, 25, from, to));
            await storage.SaveChangesAsync();

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => db.DiscountCoupons.AsNoTracking().SingleAsync(coupon => coupon.Id == id));
            Assert.Equal(string.Format(Diagnostics.StoredDiscountCouponDateHasTime, field), failure.Message);

            var handler = scope.ServiceProvider.GetRequiredService<IQueryHandler<GetDiscountCouponSummaryQuery, DiscountCouponSummary?>>();
            var summaryFailure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => handler.Handle(new GetDiscountCouponSummaryQuery(id)));
            Assert.Equal(failure.Message, summaryFailure.Message);
        }
    });

    [CouponSqlServerFact]
    public Task ReadCityAndProvince_RejectsInvalidOrNoncanonicalNames() => WithDatabase(async services =>
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var storage = OpenStorage(db);
        var provinceId = Guid.Parse("AD6FBB80-48CE-4788-B940-50F6D522B70B");
        Assert.Equal("Tehran", (await db.Provinces.SingleAsync(province => province.Id == provinceId)).Name.Value);

        var validCityId = Guid.NewGuid();
        storage.Add(new CityRow(validCityId, "Valid City", provinceId));
        await storage.SaveChangesAsync();
        Assert.Equal("Valid City", (await db.Cities.SingleAsync(city => city.Id == validCityId)).Name.Value);

        foreach (var name in new[] { "\t\u00a0", "Private  Test Name" })
        {
            var invalidId = Guid.NewGuid();
            storage.Add(new ProvinceRow(invalidId, name));
            storage.Add(new CityRow(invalidId, name, provinceId));
            await storage.SaveChangesAsync();

            var cityFailure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => db.Cities.SingleAsync(city => city.Id == invalidId));
            Assert.Equal(string.Format(Diagnostics.StoredNameInvalid, "City.Name"), cityFailure.Message);
            var provinceFailure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => db.Provinces.SingleAsync(province => province.Id == invalidId));
            Assert.Equal(string.Format(Diagnostics.StoredNameInvalid, "Province.Name"), provinceFailure.Message);
        }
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

        await using var storage = OpenStorage(db);
        storage.AddRange(new CouponRow(activeId, 100, activeFrom, activeTo),
            new CouponRow(expiredId, 0, expiredFrom, expiredTo));
        await storage.SaveChangesAsync();

        var coupons = await db.DiscountCoupons.AsNoTracking().ToDictionaryAsync(coupon => coupon.Id);

        Assert.Equal(2, coupons.Count);
        Assert.Equal(100, coupons[activeId].DiscountPercent.Value);
        Assert.Equal(activeFrom, coupons[activeId].ValidDateFrom.Value);
        Assert.Equal(activeTo, coupons[activeId].ValidDateTo.Value);
        Assert.Equal(0, coupons[expiredId].DiscountPercent.Value);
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

    private static StoredRowsContext OpenStorage(ApplicationDbContext db) =>
        new(new DbContextOptionsBuilder<StoredRowsContext>().UseSqlServer(db.Database.GetConnectionString()).Options);

    // Maps storage types directly so fixtures bypass the production materialization converters.
    private sealed class StoredRowsContext(DbContextOptions<StoredRowsContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.Entity<CouponRow>().ToTable("DiscountCoupons").Property(row => row.Id).ValueGeneratedNever();
            builder.Entity<ProvinceRow>().ToTable("Provinces").Property(row => row.Id).ValueGeneratedNever();
            builder.Entity<CityRow>().ToTable("Cities").Property(row => row.Id).ValueGeneratedNever();
        }
    }

    private sealed record CouponRow(Guid Id, int DiscountPercent, DateTime ValidDateFrom, DateTime ValidDateTo);
    private sealed record ProvinceRow(Guid Id, string Name);
    private sealed record CityRow(Guid Id, string Name, Guid ProvinceId);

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
            var observer = new WriteObserver();
            var connectionString = db.Database.GetConnectionString()!;
            var schemaOptions = new DbContextOptionsBuilder<OutboxSchemaContext>().UseSqlServer(connectionString).Options;
            await using (var schema = new OutboxSchemaContext(schemaOptions))
            {
                await schema.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
                schema.AddRange(Enumerable.Range(0, 40).Select(percent => new AllowedOutboxPercent(percent)));
                await schema.SaveChangesAsync();
            }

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
            ConfigureOutbox<DiscountCoupon>(builder);
        }
    }

    private sealed class OutboxSchemaContext(DbContextOptions<OutboxSchemaContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.Entity<OutboxCoupon>().ToTable("DiscountCoupons", table => table.ExcludeFromMigrations());
            ConfigureOutbox<OutboxCoupon>(builder);
        }
    }

    private static void ConfigureOutbox<TCoupon>(ModelBuilder builder) where TCoupon : class
    {
        var allowed = builder.Entity<AllowedOutboxPercent>().ToTable("TestOutboxAllowedPercent");
        allowed.HasKey(row => row.Percent);
        allowed.Property(row => row.Percent).ValueGeneratedNever();

        var outbox = builder.Entity<TestOutboxRow>().ToTable("TestOutbox");
        outbox.HasKey(row => row.CouponId);
        outbox.HasOne<TCoupon>().WithOne().HasForeignKey<TestOutboxRow>(row => row.CouponId);
        outbox.HasOne<AllowedOutboxPercent>().WithMany().HasForeignKey(row => row.DiscountPercent)
            .HasConstraintName("FK_TestOutbox_AllowedDiscountPercent");
    }

    private sealed record OutboxCoupon(Guid Id);
    private sealed record AllowedOutboxPercent(int Percent);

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

    private static async Task WithDatabase(Func<IServiceProvider, Task> test,
        Action<IServiceCollection>? configure = null)
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(CouponSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"CouponDates_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        };
        var registrations = CreateRegistrations(connection.ConnectionString);
        configure?.Invoke(registrations);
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

public sealed class CouponSqlServerFactAttribute : FactAttribute, IRealServiceTest
{
    internal const string ConnectionStringVariable = "COUPON_TEST_SQL";

    public CouponSqlServerFactAttribute(
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
            Skip = $"Set {ConnectionStringVariable} to a disposable SQL Server connection string.";
    }
}
