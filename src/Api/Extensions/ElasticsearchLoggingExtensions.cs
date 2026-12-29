using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using Microsoft.Extensions.Options;
using Serilog;

namespace Api.Extensions;

internal static class ElasticsearchLoggingExtensions
{
    internal static void AddElasticsearchSink(this LoggerConfiguration logger, IConfiguration configuration)
    {
        var settings = configuration.GetSection("Logging:Elasticsearch");
        if (!ReadFlag(settings, "Enabled"))
            return;

        if (!Uri.TryCreate(settings["Endpoint"], UriKind.Absolute, out var endpoint) ||
            endpoint.Host.Length == 0 || endpoint.UserInfo.Length != 0 ||
            endpoint.AbsolutePath != "/" || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
            (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)))
            throw InvalidSetting(settings, "Endpoint", "Use an HTTPS origin or a loopback HTTP origin.");

        var streamNamespace = settings["Namespace"] ?? "local";
        if (streamNamespace.Length is < 1 or > 100 ||
            streamNamespace.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_')) ||
            streamNamespace[0] == '_')
            throw InvalidSetting(settings, "Namespace", "Use 1–100 lowercase ASCII letters, digits or underscores, starting with a letter or digit.");

        var apiKey = settings["ApiKey"];
        var username = settings["Username"];
        var password = settings["Password"];
        var hasApiKey = !string.IsNullOrWhiteSpace(apiKey);
        var hasUsername = !string.IsNullOrWhiteSpace(username);
        var hasPassword = !string.IsNullOrWhiteSpace(password);
        if (hasUsername != hasPassword || hasApiKey == hasUsername)
            throw InvalidSetting(settings, "ApiKey", "Supply either ApiKey or both Username and Password.");

        var bootstrap = ReadFlag(settings, "Bootstrap");
        logger.WriteTo.Elasticsearch([endpoint], options =>
        {
            options.DataStream = new DataStreamName("logs", "sample.ddd", streamNamespace);
            options.BootstrapMethod = bootstrap ? BootstrapMethod.Failure : BootstrapMethod.None;
        }, transport =>
        {
            // The runtime writer has stream privileges only. Compose checks cluster readiness separately.
            transport.DisablePing();
            if (hasApiKey)
                transport.Authentication(new ApiKey(apiKey!));
            else
                transport.Authentication(new BasicAuthentication(username!, password!));
        });
    }

    private static bool ReadFlag(IConfigurationSection settings, string key)
    {
        var value = settings[key];
        if (value is null)
            return false;
        if (bool.TryParse(value, out var enabled))
            return enabled;
        throw InvalidSetting(settings, key, "Use true or false.");
    }

    private static OptionsValidationException InvalidSetting(IConfigurationSection settings, string key, string reason) =>
        new(settings.Path, typeof(LoggerConfiguration), [$"{settings.Path}:{key}. {reason}"]);
}
