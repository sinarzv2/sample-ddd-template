using SharedKernel.Results;
using Common.Resources;
using Common.Resources.Messages;
using Domain.Aggregates.DiscountCoupons.Events;
using Domain.Aggregates.DiscountCoupons.ValueObjects;
using Domain.SeedWork;

namespace Domain.Aggregates.DiscountCoupons;

public class DiscountCoupon : AggregateRoot
{
    public static FluentResult<DiscountCoupon> Create(
        int? discountPercent, DateTime? validDateFrom, DateTime? validDateTo, DateTime? businessDate = null)
    {
        var result = ValidateAndBuild(discountPercent, validDateFrom, validDateTo, businessDate);
        if (result.IsSuccess)
            result.Data.RaiseDomainEvent(new DiscountCouponCreatedEvent(result.Data.Id));

        return result;
    }

    private static FluentResult<DiscountCoupon> ValidateAndBuild(
        int? discountPercent, DateTime? validDateFrom, DateTime? validDateTo, DateTime? businessDate)
    {
        var result = new FluentResult<DiscountCoupon>();

        var discountPercentResult = DiscountPercent.Create(value: discountPercent);

        result.AddErrors(discountPercentResult.Errors);

        var today = businessDate ?? DateTime.Today;
        var validDateFromResult = ValidDateFrom.Create(validDateFrom, today);

        result.AddErrors(validDateFromResult.Errors);

        var validDateToResult = ValidDateTo.Create(validDateTo, today);

        result.AddErrors(validDateToResult.Errors);

        if (result.Errors.Any())
        {
            return result;
        }

        if (!HasOrderedDates(validDateFromResult.Data, validDateToResult.Data))
        {
            var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_TwoFields, DataDictionary.ValidDateTo, DataDictionary.ValidDateFrom);

            result.AddError(errorMessage);
        }

        if (result.Errors.Any())
        {
            return result;
        }

        var returnValue = new DiscountCoupon(discountPercentResult.Data,
            validDateFromResult.Data, validDateToResult.Data);

        result.SetData(returnValue);

        return result;
    }

    private DiscountCoupon(DiscountPercent discountPercent, ValidDateFrom validDateFrom, ValidDateTo validDateTo)
    {
        if (!HasOrderedDates(validDateFrom, validDateTo))
            throw new InvalidOperationException("DiscountCoupon.ValidDateTo must be on or after ValidDateFrom.");

        ValidDateTo = validDateTo;
        ValidDateFrom = validDateFrom;
        DiscountPercent = discountPercent;
    }

    private static bool HasOrderedDates(ValidDateFrom from, ValidDateTo to) => from <= to;

    public ValidDateTo ValidDateTo { get; private set; } = ValidDateTo.Default;

    public ValidDateFrom ValidDateFrom { get; private set; } = ValidDateFrom.Default;

    public DiscountPercent DiscountPercent { get; private set; } = DiscountPercent.Default;


    public FluentResult Update
        (int? discountPercent, DateTime? validDateFrom, DateTime? validDateTo, DateTime? businessDate = null)
    {
        var result = ValidateAndBuild(discountPercent, validDateFrom, validDateTo, businessDate);

        if (result.Errors.Any())
        {
            return result;
        }

        ValidDateTo = result.Data.ValidDateTo;
        ValidDateFrom = result.Data.ValidDateFrom;
        DiscountPercent = result.Data.DiscountPercent;

        return result;
    }
}
