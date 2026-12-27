using Application.Abstractions;
using Application.Common;
using Application.Messaging;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Application;

public static class DependencyInjection
{
    public static void AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;
        services.AddTransient<IDomainEventPublisher, MediatRDomainEventPublisher>();
        services.AddMediatR(config => config.RegisterServicesFromAssembly(assembly));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidateCommandBehavior<,>));
        services.AddValidatorsFromAssembly(assembly);
    }

    public static void AddApplicationDomainEvents(this IServiceCollection services)
    {
        services.AddTransient<IDomainEventPublisher, MediatRDomainEventPublisher>();
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly);
            config.TypeEvaluator = type => type.GetInterfaces().Any(contract =>
                contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INotificationHandler<>));
        });
    }
}
