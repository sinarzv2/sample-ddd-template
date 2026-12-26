namespace Domain.SeedWork;

public interface IAggregateRoot : IEntity
{
    void ClearDomainEvents();
    void RemoveDomainEvent(IDomainEvent? domainEvent);

    IReadOnlyList<IDomainEvent> DomainEvents { get; }
}
