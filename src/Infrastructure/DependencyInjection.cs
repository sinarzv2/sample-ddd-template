using System.Reflection;
using Application.Abstractions;
using Application.Abstractions.Persistence;
using Application.Accounts.ChangePassword;
using Application.Registration;
using Infrastructure.Configuration;
using Infrastructure.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Mapping;
using Infrastructure.Observability;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Infrastructure.Registration;
using MapsterMapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Scrutor;
using StackExchange.Redis;

namespace Infrastructure;

public static class DependencyInjection
{
    private static readonly Type[] ServiceMarkers =
    [
        typeof(IScopedService), typeof(ITransientService), typeof(IIdentityScopedService),
        typeof(ISeedingScopedService), typeof(IPermissionLookupScopedService)
    ];

    public static void AddInfrastructurePersistence(this IServiceCollection services, string? connectionString)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<OutboxPolicy>();
        services.AddSingleton(_ => InfrastructureMappings.Create());
        services.AddScoped<IMapper, ServiceMapper>();

        services.AddDbContext<ApplicationDbContext>((provider, options) =>
        {
            options.UseSqlServer(connectionString);
            if (provider.GetService<SqlActivityInterceptor>() is { } telemetry)
                options.AddInterceptors(telemetry);
            if (provider.GetService<PermissionChangeInterceptor>() is { } changes)
                options.AddInterceptors(changes, provider.GetRequiredService<PermissionCommitInterceptor>());
        });
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<ApplicationDbContext>());
        AddPersistenceConventions(services, typeof(DependencyInjection).Assembly);
    }

    public static void AddInfrastructureOutboxDispatcher(this IServiceCollection services)
    {
        services.TryAddSingleton<ILocalOutboxTransport, LocalOutboxTransport>();
        services.AddKeyedScoped<IOutboxHandler, PasswordChangedOutboxHandler>(
            (PasswordChangedV1.MessageType, PasswordChangedV1.SchemaVersion));
        services.AddHostedService<OutboxDispatcher>();
    }

    internal static void AddPersistenceConventions(IServiceCollection services, Assembly assembly)
    {
        services.Scan(scan => scan
            .FromAssemblies(assembly)
            .AddClasses(classes => classes.AssignableTo<IScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<ITransientService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithTransientLifetime());
    }

    public static void AddInfrastructureIdentity(this IServiceCollection services, IdentitySettings settings)
    {
        services.AddIdentity<IdentityUserRecord, IdentityRoleRecord>(options =>
            {
                options.Password.RequireDigit = settings.PasswordRequireDigit;
                options.Password.RequiredLength = settings.PasswordRequiredLength;
                options.Password.RequireNonAlphanumeric =
                    settings.PasswordRequireNonAlphanumeric ?? settings.PasswordRequireNonAlphanumic;
                options.Password.RequireUppercase = settings.PasswordRequireUppercase;
                options.Password.RequireLowercase = settings.PasswordRequireLowercase;
                options.User.RequireUniqueEmail = settings.RequireUniqueEmail;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IdentityAccounts>();
        services.AddScoped<IAccountRegistration>(provider => provider.GetRequiredService<IdentityAccounts>());
        services.AddScoped<IAccountSessions>(provider => provider.GetRequiredService<IdentityAccounts>());
        services.AddScoped<IAccountPasswords>(provider => provider.GetRequiredService<IdentityAccounts>());
        services.Scan(scan => scan.FromAssemblies(typeof(DependencyInjection).Assembly)
            .AddClasses(classes => classes.AssignableTo<IIdentityScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime());
    }

    public static void AddInfrastructureSeeding(this IServiceCollection services)
    {
        AddScopedConcreteServices<ISeedingScopedService>(services);
    }

    public static void AddInfrastructureDistributedCache(this IServiceCollection services, RedisSettings settings)
    {
        if (settings.IsEnabled)
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.InstanceName = settings.InstanceName;
                options.ConfigurationOptions = CreateRedisOptions(settings);
            });
        }
        else
        {
            services.AddDistributedMemoryCache();
        }
    }

    public static void AddInfrastructurePermissionLookup(this IServiceCollection services)
    {
        AddScopedConcreteServices<IPermissionLookupScopedService>(services);
    }

    public static void AddInfrastructurePermissionCache(this IServiceCollection services,
        PermissionCacheSettings settings, RedisSettings? redis, IHostEnvironment environment)
    {
        if (!settings.IsEnabled)
            return;

        var options = CreateRedisOptions(redis!);
        options.AbortOnConnectFail = false;
        options.ConnectRetry = 0;
        services.AddSingleton(provider => new RedisPermissionCache(options, redis!.InstanceName ?? "",
            environment.ApplicationName, environment.EnvironmentName, TimeSpan.FromSeconds(settings.AbsoluteTtlSeconds),
            provider.GetRequiredService<ILogger<RedisPermissionCache>>(), settings.MinRetryDelayMilliseconds,
            settings.MaxRetryDelayMilliseconds));
        services.AddSingleton<IEffectivePermissionCache>(provider => provider.GetRequiredService<RedisPermissionCache>());
        services.AddSingleton<PermissionChangeInterceptor>();
        services.AddSingleton<PermissionCommitInterceptor>();
        services.AddKeyedScoped<IOutboxHandler, PermissionInvalidationOutboxHandler>(
            (PermissionInvalidationV1.MessageType, PermissionInvalidationV1.SchemaVersion));
    }

    private static void AddScopedConcreteServices<TMarker>(IServiceCollection services) =>
        services.Scan(scan => scan.FromAssemblies(typeof(DependencyInjection).Assembly)
            .AddClasses(classes => classes.AssignableTo<TMarker>()
                .Where(type => ServiceConvention.RequireConcreteService(type, ServiceMarkers)), publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsSelf()
            .WithScopedLifetime());

    private static ConfigurationOptions CreateRedisOptions(RedisSettings settings)
    {
        var options = ConfigurationOptions.Parse(settings.Connection
            ?? throw new InvalidOperationException(Common.Resources.Messages.Diagnostics.RedisConfigurationInvalid));
        if (!string.IsNullOrEmpty(settings.Password))
            options.Password = settings.Password;
        return options;
    }
}
