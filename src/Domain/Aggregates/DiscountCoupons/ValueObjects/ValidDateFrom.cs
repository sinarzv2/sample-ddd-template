using SharedKernel.Results;
using Common.Resources;
using Common.Resources.Messages;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Aggregates.DiscountCoupons.ValueObjects;

public class ValidDateFrom : Date
{
    public static readonly ValidDateFrom Default = new(DateTime.MinValue);
    public static FluentResult<ValidDateFrom> Create(DateTime? value, DateTime? businessDate = null)
    {
        var result = new FluentResult<ValidDateFrom>();

        if (value is null)
        {
            var errorMessage = string.Format(Validations.Required, DataDictionary.ValidDateFrom);

            result.AddError(errorMessage);

            return result;
        }

        if (value.Value.Date < (businessDate ?? DateTime.Today).Date)
        {
            var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_FieldValue, DataDictionary.ValidDateFrom, DataDictionary.CurrentDate);

            result.AddError(errorMessage);

            return result;
        }

        var returnValue = new ValidDateFrom(value.Value);

        result.SetData(returnValue);

        return result;
    }


    public static ValidDateFrom Restore(DateTime value) => new(value);

    private ValidDateFrom(DateTime value) : base(value)
    {
    }


}
