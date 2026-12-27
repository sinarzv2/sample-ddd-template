using Common.Resources;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Domain.Aggregates.DiscountCoupons.ValueObjects;

namespace Domain.Tests.Aggregates.DiscountCoupons.ValueObjects;

public class ValidDateFromTests
{
    private static readonly DateTime BusinessDate = new(2040, 6, 15, 13, 30, 0);

    [Fact]
    public void Create_SendNullValue_resultIsNotSuccess()
    {
        var result = ValidDateFrom.Create(null, businessDate: BusinessDate);

        Assert.False(result.IsSuccess);

        var errorMessage = string.Format(Validations.Required, DataDictionary.ValidDateFrom);

        Assert.Equal(errorMessage, result.Errors[0]);

        Assert.Single(result.Errors);
    }

    [Fact]
    public void Create_SendLessThanCurrentDate_resultIsNotSuccess()
    {
        var result = ValidDateFrom.Create(BusinessDate.AddDays(-1), businessDate: BusinessDate);

        Assert.False(result.IsSuccess);

        var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_FieldValue, DataDictionary.ValidDateFrom, DataDictionary.CurrentDate);

        Assert.Equal(errorMessage.CleanString(), result.Errors[0]);

        Assert.Single(result.Errors);
    }

    [Fact]
    public void Create_SendCorrectDate_resultIsSuccess()
    {
        var result = ValidDateFrom.Create(BusinessDate, businessDate: BusinessDate);

        Assert.True(result.IsSuccess);
        Assert.Equal(BusinessDate.Date, result.Data.Value);
    }

    [Fact]
    public void Create_SendMoreThanCurrentDate_resultIsSuccess()
    {
        var result = ValidDateFrom.Create(BusinessDate.AddDays(1), businessDate: BusinessDate);

        Assert.True(result.IsSuccess);
        Assert.Equal(BusinessDate.AddDays(1).Date, result.Data.Value);
    }
}