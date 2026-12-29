using System.Collections.Concurrent;
using Application.Abstractions;
using Application.Registration;
using Domain.SeedWork;
using Microsoft.Extensions.DependencyInjection;

namespace Application.Messaging;

internal sealed class DomainEventPublisher(IServiceProvider services) : IDomainEventPublisher, IDomainEventsScopedService
{
    private static readonly ConcurrentDictionary<Type, IEventDispatch> Dispatchers = new();

    public Task PublishAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dispatcher = Dispatchers.GetOrAdd(domainEvent.GetType(), static eventType =>
            (IEventDispatch)Activator.CreateInstance(typeof(EventDispatch<>).MakeGenericType(eventType))!);
        return dispatcher.InvokeAsync(services, domainEvent, cancellationToken);
    }

    private interface IEventDispatch
    {
        Task InvokeAsync(IServiceProvider scope, IDomainEvent domainEvent, CancellationToken cancellationToken);
    }

    private sealed class EventDispatch<TEvent> : IEventDispatch where TEvent : IDomainEvent
    {
        public async Task InvokeAsync(IServiceProvider scope, IDomainEvent domainEvent, CancellationToken cancellationToken)
        {
            var handlers = scope.GetServices<IDomainEventHandler<TEvent>>().DistinctBy(handler => handler.GetType());
            foreach (var handler in handlers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await handler.HandleAsync((TEvent)domainEvent, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
