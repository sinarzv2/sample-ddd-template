using Common.Resources;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Domain.Aggregates.DiscountCoupons;

namespace Domain.Tests.Aggregates.DiscountCoupons;

public class DiscountCouponTests
{
    private static readonly DateTime BusinessDate = new(2040, 6, 15, 13, 30, 0);

    [Fact]
    public void Create_SendAllParametersNull_Return3Errors()
    {
        var result = DiscountCoupon.Create(null, null, null, businessDate: BusinessDate);

        Assert.False(result.IsSuccess);

        AssertMissingFields(result.Errors);
        Assert.Null(result.Data);
    }

    [Fact]
    public void Create_ValidDateToBeforeValidDateFrom_ResultIsNotSuccess()
    {
        var result = DiscountCoupon.Create(50, BusinessDate.AddDays(2), BusinessDate.AddDays(1), businessDate: BusinessDate);

        Assert.False(result.IsSuccess);

        var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_TwoFields, DataDictionary.ValidDateTo, DataDictionary.ValidDateFrom);

        Assert.Equal(errorMessage.CleanString(), Assert.Single(result.Errors));
        Assert.Null(result.Data);
    }

    [Fact]
    public void Create_SendCorrectValues_ResultIsSuccess()
    {
        var result = DiscountCoupon.Create(50, BusinessDate.AddDays(1), BusinessDate.AddDays(2), businessDate: BusinessDate);

        Assert.True(result.IsSuccess);
        Assert.Equal(50, result.Data.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, result.Data.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, result.Data.ValidDateTo.Value);
    }

    [Fact]
    public void Create_BothDatesAreToday_ResultIsSuccess()
    {
        var result = DiscountCoupon.Create(50, BusinessDate.Date, BusinessDate.Date, businessDate: BusinessDate);

        Assert.True(result.IsSuccess);
        Assert.Equal(50, result.Data.DiscountPercent.Value);
        Assert.Equal(BusinessDate.Date, result.Data.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.Date, result.Data.ValidDateTo.Value);
    }

    [Fact]
    public void Create_StartDateIsYesterday_ReturnsStartDateError()
    {
        var result = DiscountCoupon.Create(50, BusinessDate.AddDays(-1), BusinessDate, businessDate: BusinessDate);

        Assert.False(result.IsSuccess);
        var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_FieldValue,
            DataDictionary.ValidDateFrom, DataDictionary.CurrentDate);
        Assert.Equal(errorMessage.CleanString(), Assert.Single(result.Errors));
    }

    [Fact]
    public void Update_SendAllParametersNull_Return3Errors()
    {
        var mainResult = DiscountCoupon.Create(50, BusinessDate.AddDays(1), BusinessDate.AddDays(2), businessDate: BusinessDate);

        Assert.True(mainResult.IsSuccess);
        Assert.Equal(50, mainResult.Data.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, mainResult.Data.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, mainResult.Data.ValidDateTo.Value);

        var discountCoupon = mainResult.Data;

        var result = discountCoupon.Update(null, null, null, businessDate: BusinessDate);

        Assert.False(result.IsSuccess);
       
        AssertMissingFields(result.Errors);
        Assert.Equal(50, discountCoupon.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, discountCoupon.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, discountCoupon.ValidDateTo.Value);
    }

    [Fact]
    public void Update_ValidDateToBeforeValidDateFrom_ResultIsNotSuccess()
    {
        var mainResult = DiscountCoupon.Create(50, BusinessDate.AddDays(1), BusinessDate.AddDays(2), businessDate: BusinessDate);

        Assert.True(mainResult.IsSuccess);
        Assert.Equal(50, mainResult.Data.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, mainResult.Data.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, mainResult.Data.ValidDateTo.Value);

        var discountCoupon = mainResult.Data;

        var result = discountCoupon.Update(70, BusinessDate.AddDays(2), BusinessDate.AddDays(1), businessDate: BusinessDate);

        Assert.False(result.IsSuccess);

        var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_TwoFields, DataDictionary.ValidDateTo, DataDictionary.ValidDateFrom);

        Assert.Equal(errorMessage.CleanString(), Assert.Single(result.Errors));
        Assert.Equal(50, discountCoupon.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, discountCoupon.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, discountCoupon.ValidDateTo.Value);
    }

    [Fact]
    public void Update_SendCorrectValues_ResultIsSuccess()
    {
        var mainResult = DiscountCoupon.Create(50, BusinessDate.AddDays(1), BusinessDate.AddDays(2), businessDate: BusinessDate);

        Assert.True(mainResult.IsSuccess);
        Assert.Equal(50, mainResult.Data.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, mainResult.Data.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, mainResult.Data.ValidDateTo.Value);

        var discountCoupon = mainResult.Data;

        var result = discountCoupon.Update(70, BusinessDate.AddDays(3), BusinessDate.AddDays(4), businessDate: BusinessDate);

        Assert.True(result.IsSuccess);
        Assert.Equal(70, discountCoupon.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(3).Date, discountCoupon.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(4).Date, discountCoupon.ValidDateTo.Value);
    }

    [Fact]
    public void Update_BothDatesAreToday_ResultIsSuccess()
    {
        var mainResult = DiscountCoupon.Create(50, BusinessDate.AddDays(1), BusinessDate.AddDays(2), businessDate: BusinessDate);

        Assert.True(mainResult.IsSuccess);
        Assert.Equal(50, mainResult.Data.DiscountPercent.Value);
        Assert.Equal(BusinessDate.AddDays(1).Date, mainResult.Data.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.AddDays(2).Date, mainResult.Data.ValidDateTo.Value);

        var discountCoupon = mainResult.Data;

        var result = discountCoupon.Update(70, BusinessDate.Date, BusinessDate.Date, businessDate: BusinessDate);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected: 70, discountCoupon.DiscountPercent.Value);
        Assert.Equal(BusinessDate.Date, discountCoupon.ValidDateFrom.Value);
        Assert.Equal(BusinessDate.Date, discountCoupon.ValidDateTo.Value);
    }

    [Theory]
    [InlineData(-2, 0, true)]
    [InlineData(0, -1, false)]
    public void Update_AfterTheCouponWasCreated_RejectsPastInputDates(
        int startOffset, int endOffset, bool pastStart)
    {
        var yesterday = BusinessDate.Date.AddDays(-1);
        var tomorrow = BusinessDate.Date.AddDays(1);
        var coupon = DiscountCoupon.Create(50, yesterday, tomorrow, businessDate: yesterday).Data;

        var result = coupon.Update(70, BusinessDate.AddDays(startOffset), BusinessDate.AddDays(endOffset),
            businessDate: BusinessDate);

        Assert.False(result.IsSuccess);
        var field = pastStart ? DataDictionary.ValidDateFrom : DataDictionary.ValidDateTo;
        var errorMessage = string.Format(Validations.GreaterThanOrEqualTo_FieldValue, field, DataDictionary.CurrentDate);
        Assert.Equal(errorMessage.CleanString(), Assert.Single(result.Errors));
        Assert.Equal(50, coupon.DiscountPercent.Value);
        Assert.Equal(yesterday, coupon.ValidDateFrom.Value);
        Assert.Equal(tomorrow, coupon.ValidDateTo.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Create_InclusivePercentLimitsAndSameCalendarDay_AreAccepted(int percent)
    {
        var midnight = new DateTime(2040, 3, 1);
        var endOfPreviousDay = midnight.AddTicks(-1);

        var accepted = DiscountCoupon.Create(percent, endOfPreviousDay, endOfPreviousDay.Date,
            businessDate: endOfPreviousDay);
        var rejected = DiscountCoupon.Create(percent, endOfPreviousDay, midnight, businessDate: midnight);

        Assert.True(accepted.IsSuccess);
        Assert.Equal(percent, accepted.Data.DiscountPercent.Value);
        Assert.Equal(endOfPreviousDay.Date, accepted.Data.ValidDateFrom.Value);
        Assert.Equal(endOfPreviousDay.Date, accepted.Data.ValidDateTo.Value);
        Assert.False(rejected.IsSuccess);
        Assert.Equal(string.Format(Validations.GreaterThanOrEqualTo_FieldValue,
            DataDictionary.ValidDateFrom, DataDictionary.CurrentDate).CleanString(), Assert.Single(rejected.Errors));
    }

    private static void AssertMissingFields(IReadOnlyList<string> errors)
    {
        Assert.Equal(3, errors.Count);
        Assert.Contains(string.Format(Validations.Required, DataDictionary.DiscountPercent), errors);
        Assert.Contains(string.Format(Validations.Required, DataDictionary.ValidDateFrom), errors);
        Assert.Contains(string.Format(Validations.Required, DataDictionary.ValidDateTo), errors);
    }
}
