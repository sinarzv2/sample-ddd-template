using System.Diagnostics;
using Infrastructure.Permissions;
using Infrastructure.Persistence.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Infrastructure.Observability;

public static class DataActivities
{
    public const string SourceName = "Infrastructure.Data";
    public const string PermissionCacheMeterName = RedisPermissionCache.MeterName;
    public const string OutboxMeterName = OutboxDispatcher.MeterName;

    internal static readonly ActivitySource Source = new(SourceName);

    public static void AddInfrastructureDataTracing(this IServiceCollection services) =>
        services.TryAddSingleton<SqlActivityInterceptor>();
}
