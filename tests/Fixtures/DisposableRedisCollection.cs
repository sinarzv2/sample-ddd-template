using Xunit;

namespace TestFixtures;

[CollectionDefinition(nameof(DisposableRedisCollection), DisableParallelization = true)]
public sealed class DisposableRedisCollection;
