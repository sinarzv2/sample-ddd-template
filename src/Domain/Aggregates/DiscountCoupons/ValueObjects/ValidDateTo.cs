using SharedKernel.Results;
using Common.Resources;
using Common.Resources.Messages;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Aggregates.DiscountCoupons.ValueObjects;

public class ValidDateTo : Date
{
    public static readonly ValidDateTo Default = new(DateTime.MaxValue);
    public static FluentResult<ValidDateTo> Create(DateTime? value, DateTime? businessDate = null)
    {
        var result = new FluentResult<ValidDateTo>();

        if (value is null)
        {
            var errorMessage = string.Format(Validations.Required, DataDictionary.ValidDateTo);

            result.AddError(errorMessage);

            return result;
        }

        if (value.Value.Date < (businessDate ?? DateTime.Today).Date)
        {
            var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_FieldValue, DataDictionary.ValidDateTo, DataDictionary.CurrentDate);

            result.AddError(errorMessage);

            return result;
        }

        var returnValue = new ValidDateTo(value.Value);

        result.SetData(returnValue);

        return result;
    }



    public static ValidDateTo Restore(DateTime value) => new(value);

    private ValidDateTo(DateTime value) : base(value)
    {
    }

}
