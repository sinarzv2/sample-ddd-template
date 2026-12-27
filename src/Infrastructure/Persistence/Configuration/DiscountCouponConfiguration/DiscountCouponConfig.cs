using Domain.Aggregates.DiscountCoupons;
using Domain.Aggregates.DiscountCoupons.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configuration.DiscountCouponConfiguration;

class DiscountCouponConfig : IEntityTypeConfiguration<DiscountCoupon>
{
    public void Configure(EntityTypeBuilder<DiscountCoupon> builder)
    {
        builder.Property(p => p.Id).HasDefaultValueSql("NEWSEQUENTIALID()");

        builder
            .Property(p => p.DiscountPercent)
            .IsRequired()
            .HasConversion(p => p.Value, p => ReadDiscountPercent(p));

        builder
            .Property(p => p.ValidDateFrom)
            .IsRequired()
            .HasConversion(p => p.Value!.Value,
                p => ValidDateFrom.Restore(RequireDateOnly(p, nameof(DiscountCoupon.ValidDateFrom))));

        builder
            .Property(p => p.ValidDateTo)
            .IsRequired()
            .HasConversion(p => p.Value!.Value,
                p => ValidDateTo.Restore(RequireDateOnly(p, nameof(DiscountCoupon.ValidDateTo))));
    }

    private static DiscountPercent ReadDiscountPercent(int? value)
    {
        var result = DiscountPercent.Create(value);
        if (!result.IsSuccess)
            throw new InvalidOperationException("Stored DiscountCoupon.DiscountPercent is outside the allowed range.");

        return result.Data;
    }

    private static DateTime RequireDateOnly(DateTime value, string property)
    {
        if (value != value.Date)
            throw new InvalidOperationException($"Stored DiscountCoupon.{property} must be a date without a time component.");

        return value;
    }
}
