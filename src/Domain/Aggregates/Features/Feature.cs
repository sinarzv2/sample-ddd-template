using Domain.Aggregates.Features.ValueObjects;
using Domain.SeedWork;
using Common.Resources.Messages;

namespace Domain.Aggregates.Features;

public class Feature : AggregateRoot
{
    private readonly FeatureName? _name;
    private readonly PackageName? _packageName;

    private Feature()
    {
    }

    public Feature(FeatureName name, PackageName packageName, Feature? parent)
    {

        _name = name ?? throw new ArgumentNullException(nameof(name), Diagnostics.ArgumentRequired);
        Parent = parent;
        _packageName = packageName ?? throw new ArgumentNullException(nameof(packageName), Diagnostics.ArgumentRequired);
    }

    public Feature? Parent { get; }

    public FeatureName Name => _name ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(Name)));

    public PackageName PackageName => _packageName ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(PackageName)));
}