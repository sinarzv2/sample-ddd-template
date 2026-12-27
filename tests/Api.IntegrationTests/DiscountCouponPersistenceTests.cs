using Application.Abstractions;
using Application.Abstractions.Persistence;
using Domain.Aggregates.DiscountCoupons;
using Infrastructure;
using Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Api.IntegrationTests;

public sealed class DiscountCouponPersistenceTests
{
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

    private static async Task WithDatabase(Func<IServiceProvider, Task> test)
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(CouponSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"CouponDates_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        };
        var registrations = new ServiceCollection();
        registrations.AddSingleton(Mock.Of<ICurrentUser>());
        registrations.AddSingleton(Mock.Of<IDomainEventPublisher>());
        registrations.AddInfrastructurePersistence(connection.ConnectionString);
        await using var services = registrations.BuildServiceProvider(validateScopes: true);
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

public sealed class CouponSqlServerFactAttribute : FactAttribute
{
    internal const string ConnectionStringVariable = "COUPON_TEST_SQL";

    public CouponSqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
            Skip = $"Set {ConnectionStringVariable} to a disposable SQL Server connection string.";
    }
}
