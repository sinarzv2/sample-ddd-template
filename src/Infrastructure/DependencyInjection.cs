using Application.Abstractions;
using Application.Abstractions.Persistence;
using Infrastructure.Configuration;
using Infrastructure.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Mapping;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Readers;
using Infrastructure.Persistence.Repositories;
using Infrastructure.Registration;
using Infrastructure.Seeding;
using MapsterMapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Infrastructure;

public static class DependencyInjection
{
    public static void AddInfrastructurePersistence(this IServiceCollection services, string? connectionString)
    {
        services.AddSingleton(_ => InfrastructureMappings.Create());
        services.AddScoped<IMapper, ServiceMapper>();

        services.AddDbContext<ApplicationDbContext>((provider, options) =>
        {
            options.UseSqlServer(connectionString);
            if (provider.GetService<PermissionChangeInterceptor>() is { } changes)
                options.AddInterceptors(changes, provider.GetRequiredService<PermissionCommitInterceptor>());
        });
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<ApplicationDbContext>());
        services.AddScoped<IPermissionReader, PermissionReader>();

        services.Scan(scan => scan
            .FromAssemblies(typeof(DependencyInjection).Assembly)
            .AddClasses(classes => classes.AssignableTo<IScopedService>()
                .Where(type => type == typeof(DiscountCouponRepository)), publicOnly: false)
            .As<IDiscountCouponRepository>()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<ITransientService>()
                .Where(type => type == typeof(DiscountCouponSummaryReader)), publicOnly: false)
            .As<IDiscountCouponSummaryReader>()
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
        services.AddScoped<ITokenIssuer, JwtService>();
    }

    public static void AddInfrastructureSeeding(this IServiceCollection services)
    {
        services.AddScoped<RoleDataInitializer>();
        services.AddScoped<UserDataInitializer>();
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

    public static void AddInfrastructurePermissionCache(this IServiceCollection services,
        PermissionCacheSettings settings, RedisSettings? redis, IHostEnvironment environment)
    {
        services.AddScoped<RequestPermissionLookup>();
        if (!settings.IsEnabled)
            return;

        var options = CreateRedisOptions(redis!);
        options.AbortOnConnectFail = false;
        options.ConnectRetry = 0;
        services.AddSingleton(provider => new RedisPermissionCache(options, redis!.InstanceName ?? "",
            environment.ApplicationName, environment.EnvironmentName, TimeSpan.FromSeconds(settings.AbsoluteTtlSeconds),
            provider.GetRequiredService<ILogger<RedisPermissionCache>>()));
        services.AddSingleton<IEffectivePermissionCache>(provider => provider.GetRequiredService<RedisPermissionCache>());
        services.AddSingleton<PermissionChangeInterceptor>();
        services.AddSingleton<PermissionCommitInterceptor>();
    }

    private static ConfigurationOptions CreateRedisOptions(RedisSettings settings)
    {
        var options = ConfigurationOptions.Parse(settings.Connection);
        if (!string.IsNullOrEmpty(settings.Password))
            options.Password = settings.Password;
        return options;
    }
}
