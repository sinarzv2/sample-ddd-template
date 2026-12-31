using System.Diagnostics;
using System.Globalization;
using Application.Accounts.GetClaims;
using Common.Resources.Messages;
using Infrastructure.Observability;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Api.Extensions;

internal static class ApiTelemetryExtensions
{
    private const string AspNetSource = "Microsoft.AspNetCore";
    private const string AspNetMeter = "Microsoft.AspNetCore.Hosting";
    private const string HttpClientSource = "System.Net.Http";

    public static void AddApiTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection("Telemetry");
        if (!bool.TryParse(settings["Enabled"] ?? "false", out var enabled))
            throw InvalidSetting("Enabled");
        if (!enabled)
            return;

        if (!double.TryParse(settings["TraceSampleRatio"] ?? "0.1", NumberStyles.Float, CultureInfo.InvariantCulture,
                out var ratio) || !double.IsFinite(ratio) || ratio is < 0 or > 1)
            throw InvalidSetting("TraceSampleRatio");

        var collector = ReadCollector(settings["OtlpEndpoint"]);
        var instanceId = Guid.NewGuid().ToString("D");
        services.AddInfrastructureDataTracing();
        services.AddOpenTelemetry()
            .WithTracing(tracing =>
            {
                tracing.SetResourceBuilder(CreateResource(instanceId))
                    .AddSource(AspNetSource, HttpClientSource, DataActivities.SourceName)
                    .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(ratio)))
                    .AddProcessor(new SafeSpans());

                if (collector is not null)
                    tracing.AddOtlpExporter("api-traces", options => ConfigureExporter(options, collector, "traces"));
            })
            .WithMetrics(metrics =>
            {
                metrics.SetResourceBuilder(CreateResource(instanceId))
                    .AddMeter(AspNetMeter, HttpClientSource, DataActivities.PermissionCacheMeterName,
                        RequestPermissionLookup.MeterName, DataActivities.OutboxMeterName)
                    .SetExemplarFilter(ExemplarFilterType.AlwaysOff)
                    .AddView(instrument => (instrument.Meter.Name, instrument.Name) switch
                    {
                        (AspNetMeter, "http.server.request.duration") or (HttpClientSource, "http.client.request.duration")
                            => new MetricStreamConfiguration { TagKeys = ["http.response.status_code"], CardinalityLimit = 64 },
                        (AspNetMeter or HttpClientSource, _) => MetricStreamConfiguration.Drop,
                        (_, "permission_cache.invalidation.failures") => new MetricStreamConfiguration { TagKeys = ["scope"] },
                        (_, "outbox.delivery.failures") => new MetricStreamConfiguration { TagKeys = ["failure_code"] },
                        _ => new MetricStreamConfiguration { TagKeys = [] }
                    });

                if (collector is not null)
                    metrics.AddOtlpExporter("api-metrics", options => ConfigureExporter(options, collector, "metrics"));
            });
    }

    private static ResourceBuilder CreateResource(string instanceId) =>
        ResourceBuilder.CreateEmpty().AddTelemetrySdk().AddService("sample-ddd-template", serviceInstanceId: instanceId);

    private static Uri? ReadCollector(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 ||
            uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" || uri.Fragment.Length != 0)
            throw InvalidSetting("OtlpEndpoint");

        return uri;
    }

    private static void ConfigureExporter(OtlpExporterOptions options, Uri collector, string signal)
    {
        options.Endpoint = new Uri(collector, "v1/" + signal);
        options.Protocol = OtlpExportProtocol.HttpProtobuf;
        options.Headers = string.Empty;
        options.TimeoutMilliseconds = 2000;
    }

    private static OptionsValidationException InvalidSetting(string key) =>
        new("Telemetry", typeof(ApiTelemetryExtensions),
            [string.Format(CultureInfo.CurrentCulture, Diagnostics.ConfigurationSectionInvalid, "Telemetry:" + key)]);

    private sealed class SafeSpans : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity)
        {
            if (activity.Source.Name is AspNetSource or HttpClientSource)
            {
                activity.DisplayName = activity.Source.Name == AspNetSource ? "HTTP server" : "HTTP client";
                foreach (var tag in activity.TagObjects.ToArray())
                {
                    if (tag.Key == "http.response.status_code" && tag.Value is int ||
                        tag.Key == "http.request.method" && tag.Value is
                            "GET" or "HEAD" or "POST" or "PUT" or "DELETE" or "CONNECT" or "OPTIONS" or "TRACE" or "PATCH" or "_OTHER")
                        continue;

                    activity.SetTag(tag.Key, null);
                }
            }

            activity.SetStatus(activity.Status);
            // A null value would fall back to the live parent's trace state.
            activity.TraceStateString = string.Empty;
        }
    }
}
