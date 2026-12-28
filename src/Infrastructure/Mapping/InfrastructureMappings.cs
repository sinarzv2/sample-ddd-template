using Application.DiscountCoupons.GetSummary;
using Domain.Aggregates.DiscountCoupons;
using Mapster;

namespace Infrastructure.Mapping;

internal static class InfrastructureMappings
{
    public static TypeAdapterConfig Create()
    {
        var config = new TypeAdapterConfig
        {
            RequireExplicitMapping = true,
            RequireDestinationMemberSource = true
        };

        config.NewConfig<DiscountCoupon, DiscountCouponSummary>()
            .Map(dto => dto.Id, coupon => coupon.Id)
            .Map(dto => dto.DiscountPercent, coupon => coupon.DiscountPercent.Value)
            .Map(dto => dto.ValidDateFrom, coupon => coupon.ValidDateFrom.Value!.Value)
            .Map(dto => dto.ValidDateTo, coupon => coupon.ValidDateTo.Value!.Value);

        config.Compile();
        config.CompileProjection();
        return config;
    }
}
