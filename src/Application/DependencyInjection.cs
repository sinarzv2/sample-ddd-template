using Application.Abstractions;
using Application.Accounts.GetClaims;
using Application.Common;
using Application.Registration;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Scrutor;

namespace Application;

public static class DependencyInjection
{
    private static readonly Type[] ServiceMarkers =
        [typeof(IApplicationScopedService), typeof(IDomainEventsTransientService)];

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
        AddDomainEventServices(services);
        services.AddMediatR(config => config.RegisterServicesFromAssembly(assembly));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidateCommandBehavior<,>));
        services.AddValidatorsFromAssembly(assembly);
    }

    public static void AddApplicationDomainEvents(this IServiceCollection services)
    {
        AddDomainEventServices(services);
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly);
            config.TypeEvaluator = type => type.GetInterfaces().Any(contract =>
                contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INotificationHandler<>));
        });
    }

    private static void AddDomainEventServices(IServiceCollection services) =>
        services.Scan(scan => scan.FromAssemblies(typeof(DependencyInjection).Assembly)
            .AddClasses(classes => classes.AssignableTo<IDomainEventsTransientService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithTransientLifetime());
}
