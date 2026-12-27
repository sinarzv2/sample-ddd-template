using Application.Abstractions.Messaging;
using Application.Abstractions.Persistence;
using Domain.Aggregates.DiscountCoupons;
using SharedKernel.Results;

namespace Application.DiscountCoupons.Create;

public sealed class CreateDiscountCouponCommandHandler : ICommandHandler<CreateDiscountCouponCommand, CreatedDiscountCoupon>
{
    private readonly IDiscountCouponRepository _coupons;
    private readonly IUnitOfWork _unitOfWork;

    public CreateDiscountCouponCommandHandler(IDiscountCouponRepository coupons, IUnitOfWork unitOfWork)
    {
        _coupons = coupons;
        _unitOfWork = unitOfWork;
    }

    public async Task<FluentResult<CreatedDiscountCoupon>> Handle(CreateDiscountCouponCommand request,
        CancellationToken cancellationToken)
    {
        var result = new FluentResult<CreatedDiscountCoupon>();
        var coupon = DiscountCoupon.Create(request.DiscountPercent, request.ValidDateFrom, request.ValidDateTo);
        if (!coupon.IsSuccess)
        {
            result.AddErrors(coupon.Errors);
            return result;
        }

        await _coupons.AddAsync(coupon.Data, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        result.SetData(new CreatedDiscountCoupon(coupon.Data.Id));
        return result;
    }
}
