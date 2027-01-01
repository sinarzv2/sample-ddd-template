using Common.Resources;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Domain.SharedKernel.Enumerations;

namespace Domain.Tests.SharedKernel.Enumerations;

public class GenderTests
{
    [Fact]
    public void TryLookupReturnsTheNamedOrNumericValueAndNullOnFailure()
    {
        Assert.True(Gender.TryGetFromValueOrName<Gender>(Gender.Female.Name, out var byName));
        Assert.Same(Gender.Female, byName);
        Assert.True(Gender.TryGetFromValueOrName<Gender>("0", out var byNumber));
        Assert.Same(Gender.Male, byNumber);
        Assert.False(Gender.TryGetFromValueOrName<Gender>("99", out var unknown));
        Assert.Null(unknown);
        Assert.False(Gender.TryGetFromValueOrName<Gender>(null, out var missing));
        Assert.Null(missing);
    }

    [Fact]
    public void ADefinedValueSortsAfterNull()
    {
        Gender? missing = null;

        Assert.True(Gender.Male > missing);
        Assert.False(Gender.Male <= missing);
        Assert.True(missing < Gender.Male);
        Assert.Throws<ArgumentException>(() => Gender.Male.CompareTo("0"));
    }

    [Fact]
    public void GetByValue_SendNull_ResultIsNotSuccess()
    {
        var result = Gender.GetByValue(null);

        var errorMessage = string.Format(Validations.Required, DataDictionary.Gender);

        Assert.False(condition: result.IsSuccess);
        Assert.Equal(errorMessage, result.Errors[0]);
        Assert.Single(result.Errors);
        Assert.Empty(result.Successes);
    }

    [Fact]
    public void GetByValue_SendOutOfRange_ResultIsNotSuccess()
    {
        var result = Gender.GetByValue(10);
        var errorMessage = string.Format(Validations.InvalidCode, DataDictionary.Gender);

        Assert.False(condition: result.IsSuccess);
        Assert.Equal(errorMessage.CleanString(), result.Errors[0]);
        Assert.Single(result.Errors);
        Assert.Empty(result.Successes);
    }

    [Fact]
    public void GetByValue_SendMaleValue_ResultIsNotSuccess()
    {
        var result = Gender.GetByValue(0);

        Assert.True(result.IsSuccess);
        Assert.Equal(Gender.Male, result.Data);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Successes);
    }

    [Fact]
    public void GetByValue_SendFemaleValue_ResultIsNotSuccess()
    {
        var result = Gender.GetByValue(value: 1);

        Assert.True(condition: result.IsSuccess);
        Assert.Equal(Gender.Female, result.Data);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Successes);
    }
}