using Application.Abstractions;
using Application.Registration;
using Domain.SeedWork;
using MediatR;

namespace Application.Messaging;

internal sealed class DomainEventPublisher : IDomainEventPublisher, IDomainEventsTransientService
{
    private readonly IPublisher _publisher;

    public DomainEventPublisher(IPublisher publisher) => _publisher = publisher;

    public Task PublishAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        // Persistence supplies the event through its domain interface. MediatR dispatches by the concrete notification type.
        var notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
        var notification = Activator.CreateInstance(notificationType, domainEvent)!;
        return _publisher.Publish(notification, cancellationToken);
    }
}
