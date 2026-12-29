using Application;
using Application.Abstractions;
using Application.Accounts.ChangePassword;
using Application.Messaging;
using Autofac.Extensions.DependencyInjection;
using Domain.Aggregates.Identity.Events;
using Domain.SeedWork;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Api.IntegrationTests;

public sealed class DomainEventPublisherTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publishes_to_both_handlers_with_the_same_decorator(bool useAutofac)
    {
        var provider = BuildDecoratedProvider(useAutofac);
        await using var providerLifetime = (IAsyncDisposable)provider;
        await using var scope = provider.CreateAsyncScope();
        var scoped = scope.ServiceProvider;

        Assert.Collection(scoped.GetServices<IDomainEventHandler<TestEvent>>(),
            handler => Assert.IsType<HandlerDecorator>(handler),
            handler => Assert.IsType<HandlerDecorator>(handler));

        await scoped.GetRequiredService<IDomainEventPublisher>().PublishAsync(new TestEvent(), CancellationToken.None);

        Assert.Equal(["A", "B"], scoped.GetRequiredService<HandlerCalls>().Order);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_publish_runs_both_decorated_handlers_in_its_own_scope(bool useAutofac)
    {
        var provider = BuildDecoratedProvider(useAutofac);
        await using var providerLifetime = (IAsyncDisposable)provider;
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();
        var firstPublisher = firstScope.ServiceProvider.GetRequiredService<IDomainEventPublisher>();
        var secondPublisher = secondScope.ServiceProvider.GetRequiredService<IDomainEventPublisher>();
        var domainEvent = new TestEvent();

        await firstPublisher.PublishAsync(domainEvent, CancellationToken.None);
        await secondPublisher.PublishAsync(domainEvent, CancellationToken.None);
        await firstPublisher.PublishAsync(domainEvent, CancellationToken.None);

        Assert.Equal(["A", "B", "A", "B"], firstScope.ServiceProvider.GetRequiredService<HandlerCalls>().Order);
        Assert.Equal(["A", "B"], secondScope.ServiceProvider.GetRequiredService<HandlerCalls>().Order);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discovery_skips_an_explicit_registration_of_the_same_handler(bool registerInstance)
    {
        IServiceCollection services = new ServiceCollection();
        var existing = registerInstance
            ? ServiceDescriptor.Singleton<IDomainEventHandler<UserPasswordChangedEvent>>(
                new UserPasswordChangedEventHandler(NullLogger<UserPasswordChangedEventHandler>.Instance))
            : ServiceDescriptor.Scoped<IDomainEventHandler<UserPasswordChangedEvent>, UserPasswordChangedEventHandler>();
        services.Add(existing);

        services.AddApplicationDomainEvents();

        Assert.Same(existing, Assert.Single(services,
            descriptor => descriptor.ServiceType == typeof(IDomainEventHandler<UserPasswordChangedEvent>)));
    }

    [Fact]
    public void Discovery_adds_a_different_handler_for_an_already_registered_event_contract()
    {
        var services = new ServiceCollection();
        var existing = Mock.Of<IDomainEventHandler<UserPasswordChangedEvent>>();
        services.AddSingleton(existing);

        services.AddApplicationDomainEvents();

        Assert.Collection(services.Where(descriptor =>
                descriptor.ServiceType == typeof(IDomainEventHandler<UserPasswordChangedEvent>)),
            descriptor => Assert.Same(existing, descriptor.ImplementationInstance),
            descriptor => Assert.Equal(typeof(UserPasswordChangedEventHandler), descriptor.ImplementationType));
    }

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
        return services.BuildServiceProvider(validateScopes: true);
    }

    public sealed class TestEvent : IDomainEvent;

    private static IServiceProvider BuildDecoratedProvider(bool useAutofac)
    {
        var services = new ServiceCollection();
        services.AddApplicationDomainEvents();
        services.AddScoped<HandlerCalls>();
        services.AddTransient<IDomainEventHandler<TestEvent>, HandlerA>();
        services.AddTransient<IDomainEventHandler<TestEvent>, HandlerB>();
        services.Decorate<IDomainEventHandler<TestEvent>, HandlerDecorator>();

        if (useAutofac)
        {
            var factory = new AutofacServiceProviderFactory();
            return factory.CreateServiceProvider(factory.CreateBuilder(services));
        }

        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class HandlerCalls
    {
        public List<string> Order { get; } = [];
    }

    private sealed class HandlerA(HandlerCalls calls) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken cancellationToken)
        {
            calls.Order.Add("A");
            return Task.CompletedTask;
        }
    }

    private sealed class HandlerB(HandlerCalls calls) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken cancellationToken)
        {
            calls.Order.Add("B");
            return Task.CompletedTask;
        }
    }

    private sealed class HandlerDecorator(IDomainEventHandler<TestEvent> inner) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken cancellationToken) =>
            inner.HandleAsync(domainEvent, cancellationToken);
    }

    private sealed class FirstHandler(Func<TestEvent, CancellationToken, Task> handle) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken cancellationToken) =>
            handle(domainEvent, cancellationToken);
    }
}
