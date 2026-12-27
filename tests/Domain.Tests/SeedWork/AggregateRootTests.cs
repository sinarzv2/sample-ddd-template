using Domain.SeedWork;

namespace Domain.Tests.SeedWork;

public class AggregateRootTests
{
    [Fact]
    public void DomainEvents_PreventsExternalMutationAndReflectsRootOperations()
    {
        var root = new SampleAggregate();
        var view = root.DomainEvents;
        var first = new SampleEvent();
        var second = new SampleEvent();

        root.Raise(first);
        root.Raise(second);

        Assert.Throws<NotSupportedException>(() => ((IList<IDomainEvent>)view).Clear());
        Assert.Equal(new IDomainEvent[] { first, second }, view);
        root.RemoveDomainEvent(first);
        Assert.Same(second, Assert.Single(view));
        root.ClearDomainEvents();
        Assert.Empty(view);
    }

    private sealed class SampleAggregate : AggregateRoot
    {
        public void Raise(IDomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    private sealed class SampleEvent : IDomainEvent
    {
    }
}
