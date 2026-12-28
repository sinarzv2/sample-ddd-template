using Application.DiscountCoupons.GetSummary;

namespace Application.Abstractions.Persistence;

public interface IDiscountCouponSummaryReader
{
    Task<DiscountCouponSummary?> FindByIdAsync(Guid id, CancellationToken cancellationToken);
}
