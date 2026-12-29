using Serilog;

namespace Api.Extensions;

public static class ConfigureHostBuilderExtensions
{
    public static void UseCustomSerilog(this ConfigureHostBuilder host)
    {
        host.UseSerilog((context, configuration) =>
        {
            configuration.ReadFrom.Configuration(context.Configuration);
            configuration.AddElasticsearchSink(context.Configuration);
        });
    }
}
