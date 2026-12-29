using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Api.IntegrationTests;

[Collection(nameof(ElasticsearchLoggingTests))]
public sealed class ElasticsearchLoggingTests
{
    private const string Section = "Logging:Elasticsearch:";

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task Disabled_sink_does_not_require_Elasticsearch_settings(string? enabled)
    {
        await using var api = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            [Section + "Enabled"] = enabled,
            [Section + "Endpoint"] = "unused-value",
            [Section + "Bootstrap"] = "unused-value"
        });
        using var client = api.CreateClient();
        using var response = await client.GetAsync("/swagger/v2/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Enabled", "private-flag")]
    [InlineData("Endpoint", "http://private-host.invalid:9200")]
    [InlineData("Endpoint", "https://private-user:private-password@localhost:9200")]
    [InlineData("Endpoint", "https://localhost:9200/?private-query")]
    [InlineData("Namespace", "private-invalid-name")]
    [InlineData("Bootstrap", "private-flag")]
    public async Task Invalid_settings_report_the_key_without_the_value(string key, string value)
    {
        var settings = new Dictionary<string, string?>
        {
            [Section + "Enabled"] = "true",
            [Section + "Endpoint"] = "http://127.0.0.1:1",
            [Section + "ApiKey"] = "private-api-key"
        };
        settings[Section + key] = value;
        await using var api = new TestingApiFactory("Testing", settings);

        var error = StartupError(api);
        Assert.Contains(Section + key, error.Message);
        Assert.DoesNotContain(value, error.ToString());
        Assert.DoesNotContain("private-api-key", error.ToString());
    }

    [Theory]
    [InlineData(null, null, null, false)]
    [InlineData(null, "local-user", null, false)]
    [InlineData("encoded-key", "local-user", "local-password", false)]
    [InlineData("encoded-key", null, null, true)]
    [InlineData(null, "local-user", "local-password", true)]
    public async Task Enabled_sink_requires_exactly_one_complete_credential(
        string? apiKey, string? username, string? password, bool canStart)
    {
        await using var api = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            [Section + "Enabled"] = "true",
            [Section + "Endpoint"] = "http://127.0.0.1:1",
            [Section + "ApiKey"] = apiKey,
            [Section + "Username"] = username,
            [Section + "Password"] = password
        });

        if (canStart)
            Assert.NotNull(api.Services);
        else
            Assert.Contains(Section + "ApiKey", StartupError(api).Message);
    }

    [Fact]
    public async Task Api_logger_writes_an_authenticated_ecs_bulk_request_to_the_configured_stream()
    {
        const string apiKey = "test-encoded-writer-key";
        const string stream = "logs-sample.ddd-regression";
        var marker = "step16a-" + Guid.NewGuid().ToString("N");
        var received = new TaskCompletionSource<(string Target, string Authorization, JsonElement Event)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var node = WebApplication.CreateSlimBuilder();
        node.Logging.ClearProviders();
        node.WebHost.UseUrls("http://127.0.0.1:0");
        await using var stub = node.Build();
        stub.MapMethods("/{**bulkPath}", ["GET", "HEAD", "POST", "PUT"], async (HttpContext context) =>
        {
            context.Response.Headers["X-Elastic-Product"] = "Elasticsearch";
            if (!context.Request.Path.Value!.EndsWith("/_bulk", StringComparison.Ordinal))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var body = context.Request.Headers.ContentEncoding == "gzip"
                ? new GZipStream(context.Request.Body, CompressionMode.Decompress)
                : context.Request.Body;
            using var reader = new StreamReader(body);
            try
            {
                while (await reader.ReadLineAsync() is { } actionLine &&
                       await reader.ReadLineAsync() is { } eventLine)
                {
                    using var action = JsonDocument.Parse(actionLine);
                    using var log = JsonDocument.Parse(eventLine);
                    var entry = log.RootElement;
                    if (!entry.GetProperty("message").GetString()!.Contains(marker, StringComparison.Ordinal))
                        continue;

                    var target = action.RootElement.GetProperty("create").TryGetProperty("_index", out var index)
                        ? index.GetString()!
                        : context.Request.Path.Value!.Split('/')[1];
                    received.TrySetResult((target, context.Request.Headers.Authorization.ToString(), entry.Clone()));
                }
            }
            catch (Exception exception)
            {
                received.TrySetException(exception);
                throw;
            }

            return Results.Json(new { took = 0, errors = false, items = Array.Empty<object>() });
        });
        await stub.StartAsync();

        await using (var api = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            [Section + "Enabled"] = "true",
            [Section + "Endpoint"] = Assert.Single(stub.Urls),
            [Section + "ApiKey"] = apiKey,
            [Section + "Namespace"] = "regression"
        }))
        {
            api.Services.GetRequiredService<ILogger<Program>>()
                .LogInformation("Synthetic API log {Marker}", marker);
        }

        var write = await received.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(stream, write.Target);
        Assert.Equal("ApiKey " + apiKey, write.Authorization);
        Assert.True(write.Event.GetProperty("@timestamp").TryGetDateTimeOffset(out _));
        Assert.True(write.Event.TryGetProperty("log.level", out var level), write.Event.GetRawText());
        Assert.Equal("Information", level.GetString());
    }

    private static OptionsValidationException StartupError(TestingApiFactory api)
    {
        var error = Record.Exception(() => _ = api.Services);
        return Assert.IsType<OptionsValidationException>(error?.GetBaseException());
    }
}

// API hosts using UseSerilog share Serilog's static logger.
[CollectionDefinition(nameof(ElasticsearchLoggingTests), DisableParallelization = true)]
public sealed class ElasticsearchLoggingCollection;
