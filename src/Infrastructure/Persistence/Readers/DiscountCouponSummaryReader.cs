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
        context.DiscountCoupons.AsNoTracking()
            .Where(coupon => coupon.Id == id)
            .ProjectToType<DiscountCouponSummary>(mapping)
            .SingleOrDefaultAsync(cancellationToken);
}
