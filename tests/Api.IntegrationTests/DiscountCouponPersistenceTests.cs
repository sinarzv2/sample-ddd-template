using Infrastructure.Persistance;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Api.IntegrationTests;

public sealed class DiscountCouponPersistenceTests
{
    [CouponSqlServerFact]
    public async Task ReadHistoricalCoupons_RestoresBothStoredDates()
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(CouponSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"CouponDates_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        };
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connection.ConnectionString)
            .Options;
        await using var db = new ApplicationDbContext(options, new HttpContextAccessor(), Mock.Of<IMediator>());

        var today = DateTime.Today;
        var activeId = Guid.NewGuid();
        var activeFrom = today.AddDays(-1);
        var activeTo = today.AddDays(1);
        var expiredId = Guid.NewGuid();
        var expiredFrom = today.AddDays(-7);
        var expiredTo = today.AddDays(-2);

        try
        {
            await db.Database.MigrateAsync();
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
