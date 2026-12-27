using Domain.Aggregates.Features;
using Domain.Aggregates.Features.ValueObjects;

namespace Domain.Tests.Aggregates.Features;

public class FeatureTests
{
    [Fact]
    public void Constructor_PreservesRootAndChildHierarchy()
    {
        var parentName = FeatureName.Create("Accounts");
        var childName = FeatureName.Create("  Reset  password  ");
        var packageName = PackageName.Create("  Administration  ");
        Assert.True(parentName.IsSuccess);
        Assert.True(childName.IsSuccess);
        Assert.True(packageName.IsSuccess);

        var parent = new Feature(parentName.Data, packageName.Data, null!);
        var child = new Feature(childName.Data, packageName.Data, parent);

        Assert.Null(parent.Parent);
        Assert.Equal("Accounts", parent.Name.Value);
        Assert.Same(parent, child.Parent);
        Assert.Equal("Reset password", child.Name.Value);
        Assert.Equal("Administration", child.PackageName.Value);
    }

    [Fact]
    public void Constructor_RejectsMissingName()
    {
        var package = PackageName.Create("Administration");
        Assert.True(package.IsSuccess);

        Assert.Throws<ArgumentNullException>("name", () => new Feature(null!, package.Data, null!));
    }

    [Fact]
    public void Constructor_RejectsMissingPackage()
    {
        var feature = FeatureName.Create("Accounts");
        Assert.True(feature.IsSuccess);

        Assert.Throws<ArgumentNullException>("packageName", () => new Feature(feature.Data, null!, null!));
    }
}
