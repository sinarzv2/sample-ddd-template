using Application.Abstractions.Persistence;
using Application.DiscountCoupons.GetSummary;
using Infrastructure.Registration;
using Mapster;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence.Readers;

internal sealed class DiscountCouponSummaryReader(ApplicationDbContext context, TypeAdapterConfig mapping)
    : IDiscountCouponSummaryReader, ITransientService
{
    public Task<DiscountCouponSummary?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        context.Database.SqlQueryRaw<DiscountCouponSummaryRow>("""
                SELECT [Id], [DiscountPercent], [ValidDateFrom], [ValidDateTo]
                FROM [DiscountCoupons]
                """)
            .Where(row => row.Id == id)
            .ProjectToType<DiscountCouponSummary>(mapping)
            .SingleOrDefaultAsync(cancellationToken);
}

internal sealed class DiscountCouponSummaryRow
{
    public Guid Id { get; init; }
    public int DiscountPercent { get; init; }
    public DateTime ValidDateFrom { get; init; }
    public DateTime ValidDateTo { get; init; }
}
