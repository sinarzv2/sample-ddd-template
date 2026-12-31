using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;
using Xunit;

namespace Api.IntegrationTests;

[Collection(nameof(ElasticsearchLoggingTests))]
public sealed class ElasticsearchLoggingTests
{
    private const string SettingsPath = "Logging:Elasticsearch";
    private const string Section = SettingsPath + ":";
    private const string Endpoint = "http://127.0.0.1:1";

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
        using var response = await client.GetAsync("/swagger/v2/swagger.json", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Enabled", "private-flag", nameof(Diagnostics.ElasticsearchFlagInvalid))]
    [InlineData("Endpoint", null, nameof(Diagnostics.ElasticsearchEndpointInvalid))]
    [InlineData("Endpoint", "http://private-host.invalid:9200", nameof(Diagnostics.ElasticsearchEndpointInvalid))]
    [InlineData("Endpoint", "https://private-user:private-password@localhost:9200", nameof(Diagnostics.ElasticsearchEndpointInvalid))]
    [InlineData("Endpoint", "https://localhost:9200/private-path", nameof(Diagnostics.ElasticsearchEndpointInvalid))]
    [InlineData("Endpoint", "https://localhost:9200/?private-query", nameof(Diagnostics.ElasticsearchEndpointInvalid))]
    [InlineData("Endpoint", "https://localhost:9200/#private-fragment", nameof(Diagnostics.ElasticsearchEndpointInvalid))]
    [InlineData("Namespace", "private-invalid-name", nameof(Diagnostics.ElasticsearchNamespaceInvalid))]
    [InlineData("Bootstrap", "private-flag", nameof(Diagnostics.ElasticsearchFlagInvalid))]
    public async Task Invalid_settings_report_the_resource_diagnostic_without_configuration_values(
        string key, string? value, string reasonKey)
    {
        const string apiKey = "private-api-key";
        var settings = new Dictionary<string, string?>
        {
            [Section + "Enabled"] = "true",
            [Section + "Endpoint"] = Endpoint,
            [Section + "ApiKey"] = apiKey
        };
        settings[Section + key] = value;
        await using var api = new TestingApiFactory("Testing", settings);

        var reason = Diagnostics.ResourceManager.GetString(reasonKey, CultureInfo.GetCultureInfo("fa-IR"));
        Assert.NotNull(reason);
        AssertValidationError(api, key, reason, value, apiKey, Endpoint, "private-", "localhost:9200");
    }

    [Theory]
    [InlineData(null, null, null, false)]
    [InlineData(null, "local-user", null, false)]
    [InlineData(null, null, "local-password", false)]
    [InlineData("encoded-key", "local-user", null, false)]
    [InlineData("encoded-key", null, "local-password", false)]
    [InlineData("encoded-key", "local-user", "local-password", false)]
    [InlineData(" ", "local-user", " ", false)]
    [InlineData("encoded-key", null, null, true)]
    [InlineData(null, "local-user", "local-password", true)]
    public async Task Enabled_sink_requires_exactly_one_complete_credential(
        string? apiKey, string? username, string? password, bool canStart)
    {
        await using var api = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            [Section + "Enabled"] = "true",
            [Section + "Endpoint"] = Endpoint,
            [Section + "ApiKey"] = apiKey,
            [Section + "Username"] = username,
            [Section + "Password"] = password
        });

        if (canStart)
            Assert.NotNull(api.Services);
        else
            AssertValidationError(api, "ApiKey", Diagnostics.ElasticsearchCredentialsInvalid,
                apiKey, username, password, Endpoint);
    }

    [Fact]
    public async Task Api_logger_writes_an_authenticated_ecs_bulk_request_to_the_configured_stream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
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
        await stub.StartAsync(cancellationToken: cancellationToken);

        using var activity = new Activity("logging-test").SetIdFormat(ActivityIdFormat.W3C).Start();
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

        var write = await received.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken: cancellationToken);
        Assert.Equal(stream, write.Target);
        Assert.Equal("ApiKey " + apiKey, write.Authorization);
        Assert.True(write.Event.GetProperty("@timestamp").TryGetDateTimeOffset(out _));
        Assert.True(write.Event.TryGetProperty("log.level", out var level), write.Event.GetRawText());
        Assert.Equal("Information", level.GetString());
        Assert.Equal(activity.TraceId.ToHexString(), write.Event.GetProperty("trace.id").GetString());
    }

    private static void AssertValidationError(
        TestingApiFactory api, string key, string reason, params string?[] redactedValues)
    {
        var startupError = Record.Exception(() => _ = api.Services);
        var error = Assert.IsType<OptionsValidationException>(startupError?.GetBaseException());
        var expected = string.Format(CultureInfo.CurrentCulture, Diagnostics.ConfigurationSettingInvalid,
            Section + key, reason);
        Assert.Equal(SettingsPath, error.OptionsName);
        Assert.Equal(typeof(LoggerConfiguration), error.OptionsType);
        Assert.Equal(expected, Assert.Single(error.Failures));
        Assert.Equal(expected, error.Message);

        var startupDetails = startupError!.ToString();
        foreach (var value in redactedValues)
        {
            if (!string.IsNullOrWhiteSpace(value))
                Assert.DoesNotContain(value, startupDetails);
        }
    }
}

// API hosts using UseSerilog share Serilog's static logger.
[CollectionDefinition(nameof(ElasticsearchLoggingTests), DisableParallelization = true)]
public sealed class ElasticsearchLoggingCollection;
