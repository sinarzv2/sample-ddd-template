using Domain.Aggregates.DiscountCoupons.ValueObjects;
using Domain.Aggregates.Identity.ValueObjects;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Tests.SharedKernel.ValueObjects;

public class DateTests
{
    private static readonly DateTime LeapDay = new(2040, 2, 29);

    [Fact]
    public void LessThan_Compare_ReturnTrue()
    {
        Date earlier = ValidDateFrom.Restore(LeapDay.AddDays(-1));
        Date midnight = ValidDateFrom.Restore(LeapDay);
        Date late = ValidDateFrom.Restore(LeapDay.AddDays(1).AddTicks(-1));

        Assert.True(earlier < midnight);
        Assert.True(earlier <= midnight);
        Assert.True(midnight <= late);
        Assert.False(midnight < late);
        Assert.Equal(midnight, late);
        Assert.Equal(LeapDay, late.Value);
    }

    [Fact]
    public void GreaterThan_Compare_ReturnTrue()
    {
        Date nextMonth = ValidDateFrom.Restore(LeapDay.AddDays(1));
        Date late = ValidDateFrom.Restore(LeapDay.AddDays(1).AddTicks(-1));
        Date midnight = ValidDateFrom.Restore(LeapDay);

        Assert.True(nextMonth > late);
        Assert.True(nextMonth >= late);
        Assert.True(late >= midnight);
        Assert.False(late > midnight);
    }

    [Theory]
    [InlineData(1920)]
    [InlineData(2020)]
    public void BirthDate_Create_AcceptsBothInclusiveLimits(int year)
    {
        var boundary = new DateTime(year, 1, 1);
        var result = BirthDate.Create(boundary.AddDays(1).AddTicks(-1));

        Assert.True(result.IsSuccess);
        Assert.Equal(boundary, result.Data.Value);
    }

    [Theory]
    [InlineData("en-US", "2024/03/20")]
    [InlineData("fa-IR", "1403/01/01")]
    public void ToString_UsesTheCurrentCultureCalendar(string culture, string expected)
    {
        using var scope = new TestCulture(culture);
        var date = ValidDateFrom.Restore(new DateTime(2024, 3, 20));

        Assert.Equal(expected, date.ToString());
    }

    [Fact]
    public void MissingDate_DisplaysPlaceholderAndDoesNotCompareAsAnEarlierDate()
    {
        Date missing = new MissingDate();
        Date present = ValidDateFrom.Restore(LeapDay);

        Assert.Null(missing.Value);
        Assert.Equal("-----", missing.ToString());
        Assert.False(missing < present);
        Assert.False(missing <= present);
        Assert.False(present > missing);
        Assert.False(present >= missing);
    }

    private sealed class MissingDate : Date
    {
        public MissingDate() : base(null) { }
    }
}
