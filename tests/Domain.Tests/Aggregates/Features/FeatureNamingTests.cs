using Common.Resources;
using Common.Resources.Messages;
using Domain.Aggregates.Features.ValueObjects;
using SharedKernel.Utilities;

namespace Domain.Tests.Aggregates.Features;

public class FeatureNamingTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void NameFactories_RejectMissingNames(string? value)
    {
        var feature = FeatureName.Create(value);
        var package = PackageName.Create(value);

        Assert.False(feature.IsSuccess);
        Assert.Null(feature.Data);
        Assert.Equal(string.Format(Validations.Required, DataDictionary.FeatureName), Assert.Single(feature.Errors));
        Assert.False(package.IsSuccess);
        Assert.Null(package.Data);
        Assert.Equal(string.Format(Validations.Required, DataDictionary.PackageName), Assert.Single(package.Errors));
    }

    [Fact]
    public void NameFactories_AcceptExactlyTheMaximumLengthAfterTrimming()
    {
        var featureName = new string('f', FeatureName.MaxLength);
        var packageName = new string('p', PackageName.MaxLength);

        var feature = FeatureName.Create($"  {featureName}  ");
        var package = PackageName.Create($"  {packageName}  ");

        Assert.True(feature.IsSuccess);
        Assert.Equal(featureName, feature.Data.Value);
        Assert.True(package.IsSuccess);
        Assert.Equal(packageName, package.Data.Value);
    }

    [Fact]
    public void NameFactories_RejectOneCharacterOverTheMaximum()
    {
        var feature = FeatureName.Create(new string('f', FeatureName.MaxLength + 1));
        var package = PackageName.Create(new string('p', PackageName.MaxLength + 1));

        Assert.False(feature.IsSuccess);
        Assert.Null(feature.Data);
        var featureError = string.Format(Validations.MaxLength, DataDictionary.FeatureName, FeatureName.MaxLength);
        Assert.Equal(featureError.CleanString(), Assert.Single(feature.Errors));
        Assert.False(package.IsSuccess);
        Assert.Null(package.Data);
        var packageError = string.Format(Validations.MaxLength, DataDictionary.PackageName, PackageName.MaxLength);
        Assert.Equal(packageError.CleanString(), Assert.Single(package.Errors));
    }
}
