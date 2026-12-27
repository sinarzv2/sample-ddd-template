using System.Text.Json.Serialization;

namespace Domain.SeedWork;

public abstract class AggregateRoot : Entity, IAggregateRoot
{
    protected AggregateRoot()
    {
        _domainEvents = new List<IDomainEvent>();
        DomainEvents = _domainEvents.AsReadOnly();
    }

    [JsonIgnore]
    private readonly List<IDomainEvent> _domainEvents;

    [JsonIgnore]
    public IReadOnlyList<IDomainEvent> DomainEvents { get; }

    protected void RaiseDomainEvent(IDomainEvent? domainEvent)
    {
        if (domainEvent is null)
        {
            return;
        }

        _domainEvents.Add(domainEvent);
    }

    public void RemoveDomainEvent(IDomainEvent? domainEvent)
    {
        if (domainEvent is null)
        {
            return;
        }

        _domainEvents.Remove(domainEvent);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}
