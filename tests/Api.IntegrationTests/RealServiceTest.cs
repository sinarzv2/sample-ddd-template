using Xunit.v3;

namespace Api.IntegrationTests;

internal interface IRealServiceTest : ITraitAttribute
{
    IReadOnlyCollection<KeyValuePair<string, string>> ITraitAttribute.GetTraits() =>
        [new("Integration", "RealService")];
}
