using Application.Abstractions.Messaging;

namespace Application.DiscountCoupons.GetSummary;

public sealed record GetDiscountCouponSummaryQuery(Guid Id) : IQuery<DiscountCouponSummary?>;

public sealed record DiscountCouponSummary
{
    public Guid Id { get; init; }
    public int DiscountPercent { get; init; }
    public DateTime ValidDateFrom { get; init; }
    public DateTime ValidDateTo { get; init; }
}
