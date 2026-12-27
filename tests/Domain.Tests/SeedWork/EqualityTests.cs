using Domain.Aggregates.Features;
using Domain.Aggregates.Features.ValueObjects;
using Domain.Aggregates.Provinces;
using Domain.SeedWork;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Tests.SeedWork;

public sealed class EqualityTests
{
    [Fact]
    public void EntitiesWithTheSameTypeAndPersistentIdCompareEqual()
    {
        var first = Province.Create("Province").Data;
        var copy = Province.Create("Renamed province", first.Id).Data;
        var feature = new Feature(FeatureName.Default, PackageName.Default, null) { Id = first.Id };
        var another = Province.Create("Province").Data;

        Assert.False(first.IsTransient());
        Assert.True(first == copy);
        Assert.Equal(first, copy);
        Assert.Equal(first.GetHashCode(), copy.GetHashCode());
        Assert.True(new HashSet<Entity> { first }.Contains(copy));
        Assert.False(first.Equals(feature));
        Assert.False(feature.Equals(first));
        Assert.True(first != another);
        Assert.False(first.Equals(null));
    }

    [Fact]
    public void TransientEntitiesCompareEqualOnlyToTheSameInstance()
    {
        var first = Province.Create("Province", Guid.Empty).Data;
        var another = Province.Create("Province", Guid.Empty).Data;

        Assert.True(first.IsTransient());
        Assert.Equal(first, first);
        Assert.True(first != another);
        Assert.Equal(2, new HashSet<Entity> { first, another }.Count);
    }

    [Fact]
    public void ValueObjectsCompareComponentsInOrderAndIncludeTheirType()
    {
        var first = FullName.Create(0, "Sample", "Account").Data;
        var copy = FullName.Create(0, "Sample", "Account").Data;
        var reversed = FullName.Create(0, "Account", "Sample").Data;

        Assert.True(first == copy);
        Assert.Equal(first, copy);
        Assert.Equal(first.GetHashCode(), copy.GetHashCode());
        Assert.True(new HashSet<ValueObject> { first }.Contains(copy));
        Assert.True(first != reversed);
        Assert.False(first.FirstName.Equals(LastName.Create("Sample").Data));
        Assert.False(first.Equals(null));
    }

    [Fact]
    public void ValueObjectHashesSupportEmptyAndNullComponents()
    {
        AssertEqualHashes(new EmptyValue(), new EmptyValue());
        AssertEqualHashes(new MissingDate(), new MissingDate());
    }

    private static void AssertEqualHashes(ValueObject first, ValueObject second)
    {
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    private sealed class EmptyValue : ValueObject
    {
        protected override IEnumerable<object?> GetEqualityComponents() => Array.Empty<object?>();
    }

    private sealed class MissingDate : Date
    {
    }
}
