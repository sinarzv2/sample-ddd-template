using Application.DiscountCoupons.GetSummary;
using Infrastructure.Persistence.Readers;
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

        config.NewConfig<DiscountCouponSummaryRow, DiscountCouponSummary>()
            .Map(dto => dto.Id, row => row.Id)
            .Map(dto => dto.DiscountPercent, row => row.DiscountPercent)
            .Map(dto => dto.ValidDateFrom, row => row.ValidDateFrom)
            .Map(dto => dto.ValidDateTo, row => row.ValidDateTo);

        config.Compile();
        config.CompileProjection();
        return config;
    }
}
