using Application.Abstractions;
using Application.Accounts.GetClaims;
using Application.Messaging;
using Application.Registration;
using Microsoft.Extensions.DependencyInjection;
using Scrutor;

namespace Application;

public static class DependencyInjection
{
    private static readonly Type[] ServiceMarkers =
        [typeof(IApplicationScopedService), typeof(IDomainEventsScopedService)];

    public static void AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;
        services.Scan(scan => scan.FromAssemblies(assembly)
            .AddClasses(classes => classes.AssignableTo<IApplicationScopedService>()
                .Where(type => type != typeof(RequestPermissionLookup) &&
                    ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IApplicationScopedService>()
                .Where(type => type == typeof(RequestPermissionLookup) &&
                    ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsSelfWithInterfaces(contract => contract == typeof(IRequestPermissionLookup))
            .WithScopedLifetime());
        services.AddRequestHandlers();
        services.AddApplicationDomainEvents();
    }

    public static void AddApplicationDomainEvents(this IServiceCollection services) =>
        services.Scan(scan => scan.FromAssemblies(typeof(DependencyInjection).Assembly)
            .AddClasses(classes => classes.AssignableTo<IDomainEventsScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo(typeof(IDomainEventHandler<>))
                .Where(type => !type.ContainsGenericParameters), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Append)
            .AsImplementedInterfaces(contract => contract.IsGenericType &&
                contract.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))
            .WithTransientLifetime());
}
