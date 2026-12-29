using System.Reflection;
using Application.Messaging;
using Application.Registration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Scrutor;

namespace Application;

public static class DependencyInjection
{
    private static readonly Type[] ServiceMarkers =
    [
        typeof(IApplicationScopedService),
        typeof(IApplicationSelfAndInterfaceScopedService),
        typeof(IDomainEventsScopedService)
    ];

    public static void AddApplication(this IServiceCollection services)
    {
        AddServiceConventions(services, typeof(DependencyInjection).Assembly);
        services.AddRequestHandlers();
        services.AddApplicationDomainEvents();
    }

    internal static void AddServiceConventions(IServiceCollection services, Assembly assembly) =>
        services.Scan(scan => scan.FromAssemblies(assembly)
            .AddClasses(classes => classes.AssignableTo<IApplicationScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IApplicationSelfAndInterfaceScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(new ScopedSelfAndMatchingInterface())
            .AsMatchingInterface()
            .WithScopedLifetime());

    public static void AddApplicationDomainEvents(this IServiceCollection services) =>
        services.Scan(scan => scan.FromAssemblies(typeof(DependencyInjection).Assembly)
            .AddClasses(classes => classes.AssignableTo<IDomainEventsScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo(typeof(IDomainEventHandler<>))
                .Where(type => !type.ContainsGenericParameters), publicOnly: false)
            .UsingRegistrationStrategy(new UniqueDomainEventHandlers())
            .AsImplementedInterfaces(contract => contract.IsGenericType &&
                contract.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))
            .WithTransientLifetime());

    private sealed class ScopedSelfAndMatchingInterface : RegistrationStrategy
    {
        public override void Apply(IServiceCollection services, ServiceDescriptor descriptor)
        {
            var implementation = descriptor.ImplementationType!;
            RegistrationStrategy.Throw.Apply(services, ServiceDescriptor.Scoped(implementation, implementation));
            RegistrationStrategy.Throw.Apply(services, ServiceDescriptor.Scoped(descriptor.ServiceType,
                provider => provider.GetRequiredService(implementation)));
        }
    }

    private sealed class UniqueDomainEventHandlers : RegistrationStrategy
    {
        public override void Apply(IServiceCollection services, ServiceDescriptor descriptor) =>
            services.TryAddEnumerable(descriptor);
    }
}
