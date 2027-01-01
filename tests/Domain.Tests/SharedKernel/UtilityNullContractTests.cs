using System.ComponentModel.DataAnnotations;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Guard = SharedKernel.Utilities.Assert;

namespace Domain.Tests.SharedKernel;

public sealed class UtilityNullContractTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CleanStringHandlesBlankInput(string input)
    {
        Assert.Equal("", input.CleanString());
        Assert.Null(input.Trim().NullIfEmpty());
    }

    [Fact]
    public void NotEmptyRejectsNullEvenWithACustomDefault()
    {
        var error = Assert.Throws<ArgumentException>(() => Guard.NotEmpty<string>(null, "text", defaultValue: "default"));
        Assert.StartsWith(Diagnostics.ArgumentEmpty, error.Message);
    }

    [Fact]
    public void EnumFlagsAndDisplayHandleMissingMetadata()
    {
        var combined = Flags.Read | Flags.Write;

        Assert.Equal(new[] { Flags.Read, Flags.Write }, combined.GetEnumFlags());
        Assert.Equal("خواندن", Flags.Read.ToDisplay());
        Assert.Equal(nameof(Flags.Read), Flags.Read.ToDisplay(DisplayProperty.Description));
        Assert.Equal(combined.ToString(), combined.ToDisplay());
    }

    [Flags]
    private enum Flags
    {
        [Display(Name = "خواندن")]
        Read = 1,
        Write = 2
    }
}
