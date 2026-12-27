using Domain.SeedWork;
using MediatR;

namespace Application.Messaging;

public sealed record DomainEventNotification<TEvent>(TEvent Event) : INotification
    where TEvent : IDomainEvent;
