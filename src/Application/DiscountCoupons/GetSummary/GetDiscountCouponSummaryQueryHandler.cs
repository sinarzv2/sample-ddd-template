using Application.Abstractions.Messaging;
using Application.Abstractions.Persistence;
using SharedKernel.Results;

namespace Application.DiscountCoupons.GetSummary;

public sealed class GetDiscountCouponSummaryQueryHandler(IDiscountCouponSummaryReader reader)
    : IQueryHandler<GetDiscountCouponSummaryQuery, DiscountCouponSummary?>
{
    public async Task<FluentResult<DiscountCouponSummary?>> Handle(GetDiscountCouponSummaryQuery request,
        CancellationToken cancellationToken)
    {
        var result = new FluentResult<DiscountCouponSummary?>();
        result.SetData(await reader.FindByIdAsync(request.Id, cancellationToken));
        return result;
    }
}
