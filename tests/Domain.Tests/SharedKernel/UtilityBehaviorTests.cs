using System.ComponentModel.DataAnnotations;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Guard = SharedKernel.Utilities.Assert;

namespace Domain.Tests.SharedKernel;

public sealed class UtilityBehaviorTests
{
    [Fact]
    public void Guard_accepts_present_values_and_formats_localized_details_for_empty_values()
    {
        using var culture = new TestCulture("fa-IR");
        Guard.NotNull<int>(0, "quantity");
        Guard.NotEmpty(new[] { 1 }, "items");

        var missing = Assert.Throws<ArgumentNullException>(() => Guard.NotNull<int>(null, "quantity"));
        Assert.StartsWith(Diagnostics.ArgumentRequired, missing.Message);
        var empty = Assert.Throws<ArgumentException>(() => Guard.NotEmpty(Array.Empty<int>(), "items", "سفارش"));
        Assert.StartsWith(string.Format(Diagnostics.ArgumentEmptyWithDetail, "سفارش"), empty.Message);
        Assert.Throws<ArgumentException>(() => Guard.NotEmpty("unset", "option", defaultValue: "unset"));
    }

    [Fact]
    public void Enum_helpers_read_display_attributes_and_select_only_present_flags()
    {
        var selected = Access.Read | Access.Write;
        Assert.Equal([Access.Read, Access.Write, Access.Manage], selected.GetEnumValues());
        Assert.Equal([Access.Read, Access.Write], selected.GetEnumFlags());
        Assert.Equal("خواندن", Access.Read.ToDisplay());
        Assert.Equal("خواندن داده", Access.Read.ToDisplay(DisplayProperty.Description));
        Assert.Equal("Write", Access.Write.ToDisplay());
        Assert.Equal("خواندن", selected.ToDictionary()[1]);
        Assert.Throws<NotSupportedException>(() => 1.GetEnumValues());
        Assert.Throws<NotSupportedException>(() => 1.GetEnumFlags().ToArray());
    }

    [Fact]
    public void Persian_normalization_preserves_digit_values_across_supported_scripts()
    {
        Assert.Equal("۰۱۲۳۴۵۶۷۸۹", "0123456789".En2Fa());
        Assert.Equal("0123456789-0123456789", "۰۱۲۳۴۵۶۷۸۹-٠١٢٣٤٥٦٧٨٩".Fa2En());
        Assert.Equal("کی فارسی", "  كي‌  فارسی  ".CleanString());
    }

    [Flags]
    private enum Access
    {
        [Display(Name = "خواندن", Description = "خواندن داده")]
        Read = 1,
        Write = 2,
        Manage = 4
    }
}
