using Application;
using Application.Abstractions;
using Application.Messaging;
using Domain.SeedWork;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Api.IntegrationTests;

public sealed class DomainEventPublisherTests
{
    [Fact]
    public async Task An_event_without_a_concrete_handler_completes()
    {
        var fallback = new Mock<IDomainEventHandler<IDomainEvent>>(MockBehavior.Strict);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplicationDomainEvents();
        services.AddSingleton(fallback.Object);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<IDomainEventPublisher>()
            .PublishAsync(new TestEvent(), CancellationToken.None);

        fallback.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Awaits_distinct_handlers_in_registration_order_on_each_publish()
    {
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var domainEvent = new TestEvent();
        using var cancellation = new CancellationTokenSource();
        var firstCalls = 0;
        var second = new Mock<IDomainEventHandler<TestEvent>>(MockBehavior.Strict);
        second.Setup(handler => handler.HandleAsync(domainEvent, cancellation.Token)).Returns(Task.CompletedTask);
        var first = new FirstHandler((received, token) =>
        {
            Assert.Same(domainEvent, received);
            Assert.Equal(cancellation.Token, token);
            firstCalls++;
            return releaseFirst.Task;
        });
        await using var provider = BuildProvider(first, second.Object);
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IDomainEventPublisher>();

        var publish = publisher.PublishAsync(domainEvent, cancellation.Token);
        try
        {
            Assert.Equal(1, firstCalls);
            second.VerifyNoOtherCalls();
        }
        finally
        {
            releaseFirst.SetResult();
        }

        await publish;
        await publisher.PublishAsync(domainEvent, cancellation.Token);
        Assert.Equal(2, firstCalls);
        second.Verify(handler => handler.HandleAsync(domainEvent, cancellation.Token), Times.Exactly(2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancellation_before_or_between_handlers_stops_dispatch(bool cancelBeforePublish)
    {
        using var cancellation = new CancellationTokenSource();
        var firstCalls = 0;
        var first = new FirstHandler((_, _) =>
        {
            firstCalls++;
            cancellation.Cancel();
            return Task.CompletedTask;
        });
        var second = new Mock<IDomainEventHandler<TestEvent>>(MockBehavior.Strict);
        await using var provider = BuildProvider(first, second.Object);
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IDomainEventPublisher>();
        if (cancelBeforePublish)
            cancellation.Cancel();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await publisher.PublishAsync(new TestEvent(), cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(cancelBeforePublish ? 0 : 1, firstCalls);
        second.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handler_failure_propagates_and_stops_dispatch()
    {
        var failure = new InvalidOperationException();
        var second = new Mock<IDomainEventHandler<TestEvent>>(MockBehavior.Strict);
        await using var provider = BuildProvider(new FirstHandler((_, _) => Task.FromException(failure)), second.Object);
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IDomainEventPublisher>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(new TestEvent(), CancellationToken.None));

        Assert.Same(failure, error);
        second.VerifyNoOtherCalls();
    }

    private static ServiceProvider BuildProvider(FirstHandler first, IDomainEventHandler<TestEvent> second)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplicationDomainEvents();
        services.AddSingleton<IDomainEventHandler<TestEvent>>(first);
        services.AddSingleton(second);
        services.AddSingleton<IDomainEventHandler<TestEvent>>(new FirstHandler((_, _) => throw new InvalidOperationException()));
        return services.BuildServiceProvider(validateScopes: true);
    }

    public sealed class TestEvent : IDomainEvent;

    private sealed class FirstHandler(Func<TestEvent, CancellationToken, Task> handle) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken cancellationToken) =>
            handle(domainEvent, cancellationToken);
    }
}
