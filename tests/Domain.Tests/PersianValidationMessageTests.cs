using Domain.Aggregates.Cities;
using Domain.Aggregates.DiscountCoupons;

namespace Domain.Tests;

public class PersianValidationMessageTests
{
    [Theory]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public void City_RequiredMessagesUseTheOriginalPersianText(string culture)
    {
        using var scope = new TestCulture(culture);

        var result = City.Create(null, null);

        Assert.Equal(2, result.Errors.Count);
        Assert.Contains("تکمیل استان الزامی است!", result.Errors);
        Assert.Contains("تکمیل نام الزامی است!", result.Errors);
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public void Coupon_RequiredMessagesUseTheOriginalPersianText(string culture)
    {
        using var scope = new TestCulture(culture);

        var result = DiscountCoupon.Create(null, null, null, new DateTime(2040, 2, 29));

        Assert.Equal(3, result.Errors.Count);
        Assert.Contains("تکمیل درصد تخفیف الزامی است!", result.Errors);
        Assert.Contains("تکمیل اعتبار از تاریخ الزامی است!", result.Errors);
        Assert.Contains("تکمیل اعتبار تا تاریخ الزامی است!", result.Errors);
    }

    [Fact]
    public void Coupon_ReversedDatesReturnTheExactNormalizedPersianMessage()
    {
        using var scope = new TestCulture("fa-IR");
        var today = new DateTime(2040, 2, 29);

        var result = DiscountCoupon.Create(50, today.AddDays(1), today, today);

        Assert.Equal("مقدار فیلد اعتبار تا تاریخ باید بزرگ تر یا مساوی مقدار فیلد اعتبار از تاریخ باشد!",
            Assert.Single(result.Errors));
    }
}
