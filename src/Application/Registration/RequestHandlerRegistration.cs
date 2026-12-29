using System.Globalization;
using Application.Abstractions.Messaging;
using Application.Common;
using Common.Resources.Messages;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Scrutor;

namespace Application.Registration;

internal static class RequestHandlerRegistration
{
    private static readonly IReadOnlyDictionary<Type, Type> Decorators = new Dictionary<Type, Type>
    {
        [typeof(ICommandHandler<>)] = typeof(ValidatingCommandHandler<>),
        [typeof(ICommandHandler<,>)] = typeof(ValidatingCommandHandler<,>),
        [typeof(IQueryHandler<>)] = typeof(ValidatingQueryHandler<>),
        [typeof(IQueryHandler<,>)] = typeof(ValidatingQueryHandler<,>)
    };

    public static void AddRequestHandlers(this IServiceCollection services)
    {
        var assembly = typeof(RequestHandlerRegistration).Assembly;
        services.Scan(scan => scan.FromAssemblies(assembly)
            .AddClasses(classes => classes.Where(type => !type.ContainsGenericParameters &&
                type.GetInterfaces().Any(IsHandlerContract)), publicOnly: false)
            .UsingRegistrationStrategy(new SingleHandlerPerRequest())
            .As(type => type.GetInterfaces().Where(IsHandlerContract))
            .WithTransientLifetime());

        services.AddValidatorsFromAssembly(assembly);
        foreach (var (contract, decorator) in Decorators)
            services.TryDecorate(contract, decorator);
    }

    private static bool IsHandlerContract(Type type) =>
        type.IsConstructedGenericType && Decorators.ContainsKey(type.GetGenericTypeDefinition());

    private sealed class SingleHandlerPerRequest : RegistrationStrategy
    {
        public override void Apply(IServiceCollection services, ServiceDescriptor descriptor)
        {
            var request = descriptor.ServiceType.GenericTypeArguments[0];
            if (services.Any(existing => !existing.IsKeyedService && IsHandlerContract(existing.ServiceType) &&
                existing.ServiceType.GenericTypeArguments[0] == request))
                throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture,
                    Diagnostics.DuplicateRequestHandler, request.FullName));

            services.Add(descriptor);
        }
    }
}
