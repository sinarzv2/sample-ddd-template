using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Infrastructure.Observability;
using Infrastructure.Persistence.Outbox;
using Infrastructure.Permissions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using Xunit;

namespace Api.IntegrationTests;

// Runtime activity listeners and the Redis outage tests observe process-wide state.
[Collection(nameof(DisposableRedisCollection))]
public sealed class TelemetryTests(ITestOutputHelper output)
{
    private const string Secret = "synthetic-private-value";

    [Fact]
    public async Task Disabled_telemetry_ignores_collector_configuration()
    {
        await using var api = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            ["Telemetry:OtlpEndpoint"] = "ignored"
        });
        using var client = api.CreateClient();
        using var response = await client.GetAsync("/swagger/v2/swagger.json", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(api.Services.GetService<TracerProvider>());
        Assert.Null(api.Services.GetService<MeterProvider>());
        Assert.Null(api.Services.GetService<SqlActivityInterceptor>());
    }

    [Fact]
    public async Task Http_and_ef_export_only_safe_attributes_and_preserve_trace_parentage()
    {
        var token = TestContext.Current.CancellationToken;
        var receivedParent = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var stub = Loopback();
        stub.MapPost("/{path}", (HttpContext context) =>
        {
            receivedParent.TrySetResult(context.Request.Headers["traceparent"].ToString());
            return Results.NoContent();
        });
        await stub.StartAsync(token);
        using var outgoing = new HttpClient { BaseAddress = new Uri(Assert.Single(stub.Urls)) };

        var traceId = ActivityTraceId.CreateRandom();
        var parentId = ActivitySpanId.CreateRandom();
        var exporter = new HttpTraceCapture(traceId, parentId);
        var metrics = new List<Metric>();
        await using var main = EnabledApi();
        await using var api = main.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddOpenTelemetry()
                .WithTracing(tracing => tracing.AddProcessor(new SimpleActivityExportProcessor(exporter)))
                .WithMetrics(provider => provider.AddInMemoryExporter(metrics, options =>
                    options.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = Timeout.Infinite));
            services.AddSingleton<IStartupFilter>(new Probe(async context =>
            {
                var dbOptions = new DbContextOptionsBuilder<ProbeContext>()
                    .UseSqlite("Data Source=:memory:")
                    .AddInterceptors(context.RequestServices.GetRequiredService<SqlActivityInterceptor>()).Options;
                await using var db = new ProbeContext(dbOptions);
                await db.Database.OpenConnectionAsync(context.RequestAborted);
                await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => db.Rows.CountAsync(context.RequestAborted));
                await db.Database.EnsureCreatedAsync(context.RequestAborted);
                db.Rows.Add(new ProbeRow { Value = Secret });
                await db.SaveChangesAsync(context.RequestAborted);
                Assert.Equal(Secret, (await db.Rows.SingleAsync(context.RequestAborted)).Value);

                using var request = new HttpRequestMessage(HttpMethod.Post, $"/{Secret}?token={Secret}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret);
                request.Content = new StringContent(Secret);
                using var result = await outgoing.SendAsync(request, context.RequestAborted);
                context.Response.StatusCode = (int)result.StatusCode;
            }));
        }));

        using var client = api.CreateClient();
        using var incoming = new HttpRequestMessage(HttpMethod.Post, $"/probe/{Secret}?token={Secret}");
        incoming.Headers.Add("traceparent", $"00-{traceId}-{parentId}-01");
        incoming.Headers.Add("tracestate", $"test={Secret}");
        incoming.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret);
        incoming.Content = new StringContent(Secret);
        var started = Stopwatch.GetTimestamp();
        using var response = await client.SendAsync(incoming, token);
        var responseReturned = Stopwatch.GetTimestamp();
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        // TestServer can finish sending the response before the host stops its request activity.
        var (serverSpan, exportedAt) = await exporter.ServerExported.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        output.WriteLine($"HTTP response at {Stopwatch.GetElapsedTime(started, responseReturned).TotalMilliseconds:F3} ms, " +
            $"HTTP server exported at {Stopwatch.GetElapsedTime(started, exportedAt).TotalMilliseconds:F3} ms, " +
            $"remote parent matched: {serverSpan.ParentSpanId == parentId}.");
        Assert.True(api.Services.GetRequiredService<TracerProvider>().ForceFlush());
        Assert.True(api.Services.GetRequiredService<MeterProvider>().ForceFlush());

        var spans = exporter.Spans.ToArray();
        var trace = spans.Where(span => span.TraceId == traceId).ToArray();
        var inbound = Assert.Single(trace, span => span.ParentSpanId == parentId);
        var outbound = Assert.Single(trace, span => span.DisplayName == "HTTP client");
        Assert.Equal("HTTP server", inbound.DisplayName);
        Assert.Equal(inbound.SpanId, outbound.ParentSpanId);
        Assert.Equal($"00-{traceId}-{outbound.SpanId}-01", await receivedParent.Task.WaitAsync(token));
        Assert.Contains(trace, span => span.DisplayName == "sql.execute" && span.ParentSpanId == inbound.SpanId);
        Assert.Contains(trace, span => span.DisplayName == "sql.execute" && span.Status == ActivityStatusCode.Error);
        Assert.All(spans, span =>
        {
            Assert.Empty(span.Events);
            Assert.Null(span.StatusDescription);
            Assert.Equal(string.Empty, span.TraceStateString);
            Assert.DoesNotContain(Secret, span.DisplayName);
            Assert.All(span.TagObjects, tag =>
            {
                Assert.Contains(tag.Key, new[] { "http.request.method", "http.response.status_code" });
                Assert.DoesNotContain(Secret, tag.Value?.ToString() ?? "");
            });
        });
        Assert.Contains(metrics, metric => metric.Name == "http.server.request.duration");
        Assert.Contains(metrics, metric => metric.Name == "http.client.request.duration");
        AssertMetricTags(metrics);
    }

    [PermissionScriptFact]
    public async Task Redis_and_outbox_publish_bounded_telemetry()
    {
        var token = TestContext.Current.CancellationToken;
        var spans = new List<Activity>();
        var metrics = new List<Metric>();
        var store = new BacklogProbe();
        await using var main = EnabledApi(new Dictionary<string, string?>
        {
            ["SiteSettings:RedisSettings:IsEnabled"] = "true",
            ["SiteSettings:RedisSettings:Connection"] = Environment.GetEnvironmentVariable(PermissionScriptFactAttribute.RedisVariable),
            ["SiteSettings:RedisSettings:InstanceName"] = Guid.NewGuid().ToString("N"),
            ["SiteSettings:PermissionCache:IsEnabled"] = "true",
            ["SiteSettings:OutboxDispatcher:IsEnabled"] = "true"
        });
        await using var api = main.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IOutboxStore>();
            services.AddSingleton<IOutboxStore>(store);
            services.AddOpenTelemetry().WithTracing(tracing => tracing.AddInMemoryExporter(spans))
                .WithMetrics(provider => provider.AddInMemoryExporter(metrics));
        }));

        var cache = api.Services.GetRequiredService<RedisPermissionCache>();
        var user = Guid.NewGuid();
        Assert.NotNull(await cache.GetAsync(user, Secret, _ => Task.FromResult<string[]?>([Secret]), token));
        Assert.True(await cache.InvalidateUsersAfterCommitAsync([user]));
        await store.Sampled.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.True(api.Services.GetRequiredService<MeterProvider>().ForceFlush());
        foreach (var operation in new[] { "redis.connection.wait", "redis.lookup", "redis.publish", "redis.invalidate" })
            Assert.Empty(Assert.Single(spans, span => span.DisplayName == operation).TagObjects);
        Assert.Contains(metrics, metric => metric.Name == "permission_cache.sql_refills");
        Assert.Contains(metrics, metric => metric.Name == "outbox.backlog");
        AssertMetricTags(metrics);
    }

    [Fact]
    public async Task Unreachable_collector_leaves_api_available()
    {
        var token = TestContext.Current.CancellationToken;
        await using var api = EnabledApi(new Dictionary<string, string?>
        {
            ["Telemetry:OtlpEndpoint"] = "http://127.0.0.1:1"
        });
        using var client = api.CreateClient();
        using var first = await client.GetAsync("/swagger/v2/swagger.json", token);
        api.Services.GetRequiredService<TracerProvider>().ForceFlush(5000);
        api.Services.GetRequiredService<MeterProvider>().ForceFlush(5000);
        using var second = await client.GetAsync("/swagger/v2/swagger.json", token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task Explicit_collector_receives_both_otlp_signals()
    {
        var token = TestContext.Current.CancellationToken;
        var traces = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var metrics = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var stub = Loopback();
        stub.MapPost("/v1/traces", (HttpContext context) => Receive(context, traces));
        stub.MapPost("/v1/metrics", (HttpContext context) => Receive(context, metrics));
        await stub.StartAsync(token);
        await using var api = EnabledApi(new Dictionary<string, string?>
        {
            ["Telemetry:OtlpEndpoint"] = Assert.Single(stub.Urls)
        });
        using var client = api.CreateClient();
        using var response = await client.GetAsync("/swagger/v2/swagger.json", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(api.Services.GetRequiredService<TracerProvider>().ForceFlush(5000));
        Assert.True(api.Services.GetRequiredService<MeterProvider>().ForceFlush(5000));
        Assert.Equal("application/x-protobuf", await traces.Task.WaitAsync(TimeSpan.FromSeconds(5), token));
        Assert.Equal("application/x-protobuf", await metrics.Task.WaitAsync(TimeSpan.FromSeconds(5), token));

        static async Task Receive(HttpContext context, TaskCompletionSource<string?> signal)
        {
            await context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted);
            signal.TrySetResult(context.Request.ContentType);
            context.Response.ContentType = "application/x-protobuf";
            context.Response.ContentLength = 0;
        }
    }

    private static void AssertMetricTags(IEnumerable<Metric> metrics)
    {
        foreach (var metric in metrics)
        foreach (ref readonly var point in metric.GetMetricPoints())
        foreach (var tag in point.Tags)
        {
            Assert.Contains(tag.Key, new[] { "http.response.status_code", "otel.metric.overflow", "failure_code", "scope" });
            Assert.DoesNotContain(Secret, tag.Value?.ToString() ?? "");
        }
    }

    private static TestingApiFactory EnabledApi(Dictionary<string, string?>? settings = null)
    {
        settings ??= [];
        settings["Telemetry:Enabled"] = "true";
        settings["Telemetry:TraceSampleRatio"] = "1";
        return new TestingApiFactory("Testing", settings);
    }

    private static WebApplication Loopback()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        return builder.Build();
    }

    private sealed class Probe(RequestDelegate handler) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/probe", branch => branch.Run(handler));
            next(app);
        };
    }

    private sealed class HttpTraceCapture(ActivityTraceId traceId, ActivitySpanId parentId) : BaseExporter<Activity>
    {
        public ConcurrentQueue<Activity> Spans { get; } = new();
        public TaskCompletionSource<(Activity Span, long Timestamp)> ServerExported { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var span in batch)
            {
                Spans.Enqueue(span);
                if (span.Kind == ActivityKind.Server && span.TraceId == traceId && span.ParentSpanId == parentId)
                    ServerExported.TrySetResult((span, Stopwatch.GetTimestamp()));
            }

            return ExportResult.Success;
        }
    }

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
    {
        public DbSet<ProbeRow> Rows => Set<ProbeRow>();
    }

    private sealed class ProbeRow
    {
        public int Id { get; set; }
        public string Value { get; set; } = "";
    }

    private sealed class BacklogProbe : IOutboxStore
    {
        public TaskCompletionSource Sampled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<OutboxBacklog> ReadBacklogAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new OutboxBacklog(1, null));

        public Task<int> PruneAsync(CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<OutboxClaim> ClaimAsync(CancellationToken cancellationToken)
        {
            Sampled.TrySetResult();
            return Task.FromResult(new OutboxClaim(Guid.Empty, []));
        }

        public Task<bool> RenewAsync(Guid id, Guid owner, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<bool> CompleteAsync(OutboxMessage message, Guid owner, OutboxFailureCode? failure,
            CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
