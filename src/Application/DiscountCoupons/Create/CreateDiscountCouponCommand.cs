using Application.Abstractions.Messaging;

namespace Application.DiscountCoupons.Create;

public sealed record CreateDiscountCouponCommand(int? DiscountPercent, DateTime? ValidDateFrom, DateTime? ValidDateTo)
    : ICommand<CreatedDiscountCoupon>;

public sealed record CreatedDiscountCoupon(Guid Id);
