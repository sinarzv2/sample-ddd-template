using Domain.Aggregates.DiscountCoupons;

namespace Application.Abstractions.Persistence;

public interface IDiscountCouponRepository : IRepository<DiscountCoupon>
{
}
