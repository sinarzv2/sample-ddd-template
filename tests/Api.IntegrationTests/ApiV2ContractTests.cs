using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Accounts.Dtos;
using Application.Accounts.Login;
using Asp.Versioning;
using Common.Resources.Messages;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using SharedKernel.Results;
using SharedKernel.Utilities;
using Xunit;
using Assert = Xunit.Assert;

namespace Api.IntegrationTests;

public sealed class ApiV2ContractTests
{
    [Fact]
    public async Task Routing_binding_and_auth_errors_preserve_status_and_protocol_headers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = new TestingApiFactory("Production");
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddAuthentication(options => options.DefaultAuthenticateScheme = RevokeTestAuthenticationHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, RevokeTestAuthenticationHandler>(
                    RevokeTestAuthenticationHandler.SchemeName, _ => { })));
        using var client = CreateLoopbackClient(host);
        client.DefaultRequestHeaders.Accept.ParseAdd("text/plain");
        using var missing = await client.GetAsync("/api/v2/account/missing", cancellationToken: cancellationToken);
        await ReadEnvelope(missing, HttpStatusCode.NotFound, Errors.RouteNotFound);
        using var wrongMethod = await client.GetAsync("/api/v2/account/login", cancellationToken: cancellationToken);
        await ReadEnvelope(wrongMethod, HttpStatusCode.MethodNotAllowed, Errors.MethodNotAllowed);
        Assert.Equal("POST", Assert.Single(wrongMethod.Content.Headers.Allow));

        using var broken = new StringContent("{\"userName\":", Encoding.UTF8, "application/json");
        using var malformed = await client.PostAsync("/api/v2/account/login", broken, cancellationToken: cancellationToken);
        await ReadEnvelope(malformed, HttpStatusCode.BadRequest, Errors.InvalidJson);
        using var text = new StringContent("disposable-marker");
        using var media = await client.PostAsync("/api/v2/account/login", text, cancellationToken: cancellationToken);
        await ReadEnvelope(media, HttpStatusCode.UnsupportedMediaType, Errors.UnsupportedMediaType);
        using var conflicting = await client.PostAsJsonAsync("/api/v2/account/login?api-version=1", new { }, cancellationToken: cancellationToken);
        await ReadEnvelope(conflicting, HttpStatusCode.BadRequest, Errors.AmbiguousApiVersion);
        using var unspecified = await client.GetAsync("/api/weatherforecast", cancellationToken: cancellationToken);
        await ReadEnvelope(unspecified, HttpStatusCode.BadRequest, Errors.ApiVersionRequired);

        using var challenge = await client.PostAsync("/api/v2/account/changepassword", null, cancellationToken: cancellationToken);
        await ReadEnvelope(challenge, HttpStatusCode.Unauthorized, Errors.YouAreNotLoggedIn);
        var bearer = Assert.Single(challenge.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", bearer.Scheme);
        Assert.Null(bearer.Parameter);

        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Other.Permission");
        using var forbiddenWeather = await client.GetAsync("/api/v2/weatherforecast", cancellationToken: cancellationToken);
        await ReadEnvelope(forbiddenWeather, HttpStatusCode.Forbidden, Errors.AuthorizationFailed);
        using var forbiddenRevoke = await client.PostAsync($"/api/v2/account/revoke/{Guid.NewGuid()}", null, cancellationToken: cancellationToken);
        await ReadEnvelope(forbiddenRevoke, HttpStatusCode.Forbidden, Errors.AuthorizationFailed);
    }

    [Fact]
    public async Task Exceptions_are_sanitized_and_non_api_responses_keep_their_own_format()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new Mock<ICommandHandler<LoginCommand, TokenDto>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("disposable-marker"));
        using var factory = new TestingApiFactory("Production");
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICommandHandler<LoginCommand, TokenDto>>();
            services.AddSingleton(handler.Object);
        }));
        using var client = CreateLoopbackClient(host);
        using var failed = await client.PostAsJsonAsync("/api/v2/account/login", new { userName = "test", password = "Disposable_1" }, cancellationToken: cancellationToken);
        await ReadEnvelope(failed, HttpStatusCode.InternalServerError, Errors.UnexpectedError);
        using var missing = await client.GetAsync("/not-an-api-endpoint", cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(await missing.Content.ReadAsByteArrayAsync(cancellationToken: cancellationToken));
        using var swagger = await client.GetAsync("/swagger-ui.css", cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
        Assert.Equal("text/css", swagger.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Empty_responses_problem_details_and_bodyless_requests_follow_the_same_contract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = new TestingApiFactory("Production");
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(ContractProbeController).Assembly)));
        using var client = CreateLoopbackClient(host);

        using var conflict = await client.GetAsync("/api/contract-probe/conflict", cancellationToken: cancellationToken);
        await ReadEnvelope(conflict, HttpStatusCode.Conflict, Errors.InvalidRequest);
        using var limited = await client.GetAsync("/api/contract-probe/status/429", cancellationToken: cancellationToken);
        await ReadEnvelope(limited, HttpStatusCode.TooManyRequests, Errors.InvalidRequest);
        Assert.Equal(TimeSpan.FromSeconds(15), limited.Headers.RetryAfter?.Delta);

        using var head = new HttpRequestMessage(HttpMethod.Head, "/api/contract-probe/conflict");
        using var headResponse = await client.SendAsync(head, cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, headResponse.StatusCode);
        Assert.Empty(await headResponse.Content.ReadAsByteArrayAsync(cancellationToken: cancellationToken));
        foreach (var status in new[] { HttpStatusCode.NoContent, HttpStatusCode.NotModified })
        {
            using var empty = await client.GetAsync($"/api/contract-probe/status/{(int)status}", cancellationToken: cancellationToken);
            Assert.Equal(status, empty.StatusCode);
            Assert.Empty(await empty.Content.ReadAsByteArrayAsync(cancellationToken: cancellationToken));
        }
    }

    [Theory]
    [InlineData("/api/v2/account/login")]
    [InlineData("/api/account/login?api-version=2.0")]
    [InlineData("/api/v2/account/login?api-version=2")]
    public async Task Explicit_v2_requests_accept_json_and_return_the_v2_envelope(string path)
    {
        var result = new FluentResult<TokenDto>();
        result.SetData(new TokenDto("disposable-access", 60) { RefreshToken = "disposable-refresh" });
        var handler = new Mock<ICommandHandler<LoginCommand, TokenDto>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);
        using var factory = new TestingApiFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICommandHandler<LoginCommand, TokenDto>>();
            services.AddSingleton(handler.Object);
        }));
        using var client = CreateLoopbackClient(host);
        using var response = await client.PostAsJsonAsync(path, new { userName = "test", password = "Disposable_1" }, cancellationToken: TestContext.Current.CancellationToken);
        var data = await ReadEnvelope(response, HttpStatusCode.OK, hasData: true);
        Assert.Equal("disposable-access", ReadToken(data).AccessToken);
    }

    [Theory]
    [InlineData("/api/account/login", HttpStatusCode.BadRequest, nameof(Errors.ApiVersionRequired))]
    [InlineData("/api/account/login?api-version=1&api-version=2", HttpStatusCode.BadRequest, nameof(Errors.AmbiguousApiVersion))]
    [InlineData("/api/account/login?api-version=1", HttpStatusCode.BadRequest, nameof(Errors.UnsupportedApiVersion))]
    [InlineData("/api/account/login?api-version=3", HttpStatusCode.BadRequest, nameof(Errors.UnsupportedApiVersion))]
    [InlineData("/api/v3/account/login", HttpStatusCode.NotFound, nameof(Errors.RouteNotFound))]
    [InlineData("/api/account/login?api-version=invalid", HttpStatusCode.BadRequest, nameof(Errors.InvalidApiVersion))]
    [InlineData("/api/vinvalid/account/login", HttpStatusCode.NotFound, nameof(Errors.RouteNotFound))]
    [InlineData("/api/vinvalid/account/login?api-version=2", HttpStatusCode.NotFound, nameof(Errors.RouteNotFound))]
    public async Task Rejected_versions_keep_localized_errors(string path, HttpStatusCode status, string error)
    {
        using var factory = new TestingApiFactory("Production");
        using var client = CreateLoopbackClient(factory);
        using var response = await client.PostAsJsonAsync(path, new { }, cancellationToken: TestContext.Current.CancellationToken);
        await ReadEnvelope(response, status, Errors.ResourceManager.GetString(error));
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public async Task OpenApi_matches_the_versioned_success_error_and_oauth_contracts(string version)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = new TestingApiFactory();
        using var client = CreateLoopbackClient(factory);
        using var response = await client.GetAsync($"/swagger/{version}/swagger.json", cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken: cancellationToken));
        var root = json.RootElement;
        Assert.StartsWith("3.0.", root.GetProperty("openapi").GetString());
        Assert.Equal(version, root.GetProperty("info").GetProperty("version").GetString());
        Assert.False(root.TryGetProperty("security", out _));
        var paths = root.GetProperty("paths");
        var account = $"/api/{version}/account";
        AssertKeys(paths, $"/api/{version}/weatherforecast", account + "/login", account + "/refresh",
            account + "/register", account + "/changepassword", account + "/revoke/{userid}");
        AssertKeys(paths.GetProperty($"/api/{version}/weatherforecast"), "get");
        foreach (var path in paths.EnumerateObject().Where(path => path.Name.StartsWith(account + "/", StringComparison.Ordinal)))
            AssertKeys(path.Value, "post");
        var weather = paths.GetProperty($"/api/{version}/weatherforecast").GetProperty("get");
        var login = paths.GetProperty(account + "/login").GetProperty("post");
        var refresh = paths.GetProperty(account + "/refresh").GetProperty("post");
        var register = paths.GetProperty(account + "/register").GetProperty("post");
        var changePassword = paths.GetProperty(account + "/changepassword").GetProperty("post");
        var revoke = paths.GetProperty(account + "/revoke/{userid}").GetProperty("post");
        foreach (var operation in new[] { weather, login, refresh, register, changePassword })
            Assert.False(operation.TryGetProperty("parameters", out _));
        var v2 = version == "v2";

        foreach (var operation in new[] { login, refresh, register })
            Assert.False(operation.TryGetProperty("security", out _));
        foreach (var operation in new[] { weather, changePassword, revoke })
        {
            var alternatives = operation.GetProperty("security").EnumerateArray().ToArray();
            Assert.Collection(alternatives,
                form => Assert.Empty(Assert.Single(form.EnumerateObject()).Value.EnumerateArray()),
                bearer => Assert.Empty(Assert.Single(bearer.EnumerateObject()).Value.EnumerateArray()));
            AssertKeys(alternatives[0], "Bearer");
            AssertKeys(alternatives[1], "BearerToken");
        }
        Assert.Equal("userid", Assert.Single(revoke.GetProperty("parameters").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal(v2 ? "Login with JSON credentials" : "Login", login.GetProperty("summary").GetString());
        AssertTokenSchema(v2 ? Data(Schema(login, "200")) : Schema(login, "200"));
        AssertTokenSchema(Data(Schema(refresh, "200")));
        var weatherSchema = Schema(weather, "200");
        Assert.Equal("array", (v2 ? Data(weatherSchema) : weatherSchema).GetProperty("type").GetString());
        foreach (var route in new[] { "/register", "/revoke/{userid}", "/changepassword" })
        {
            var operation = paths.GetProperty(account + route).GetProperty("post");
            if (v2)
                AssertEnvelopeSchema(Schema(operation, "200"));
            else
                Assert.False(operation.GetProperty("responses").GetProperty("204").TryGetProperty("content", out _));
            AssertEnvelopeSchema(Schema(operation, "400"));
        }
        AssertEnvelopeSchema(Schema(login, "400"));
        AssertEnvelopeSchema(Schema(login, "500"));
        AssertEnvelopeSchema(Schema(refresh, "415"));
        AssertEnvelopeSchema(Schema(weather, "401"));
        AssertEnvelopeSchema(Schema(weather, "403"));
        Assert.True(weather.GetProperty("responses").GetProperty("401").GetProperty("headers")
            .TryGetProperty("WWW-Authenticate", out _));
        var loginContent = login.GetProperty("requestBody").GetProperty("content");
        Assert.True(loginContent.TryGetProperty(v2 ? "application/json" : "application/x-www-form-urlencoded", out _));
        var schemes = root.GetProperty("components").GetProperty("securitySchemes");
        var formLogin = schemes.GetProperty("Bearer");
        Assert.Equal("oauth2", formLogin.GetProperty("type").GetString());
        var passwordFlow = formLogin.GetProperty("flows").GetProperty("password");
        Assert.Equal("/api/v1/Account/Login", passwordFlow.GetProperty("tokenUrl").GetString());
        Assert.Empty(passwordFlow.GetProperty("scopes").EnumerateObject());
        var bearerToken = schemes.GetProperty("BearerToken");
        Assert.Equal("http", bearerToken.GetProperty("type").GetString());
        Assert.Equal("bearer", bearerToken.GetProperty("scheme").GetString());
        Assert.Equal("JWT", bearerToken.GetProperty("bearerFormat").GetString());

        JsonElement Schema(JsonElement operation, string status) => Resolve(operation.GetProperty("responses")
            .GetProperty(status).GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        JsonElement Data(JsonElement schema)
        {
            var properties = schema.GetProperty("properties");
            AssertKeys(properties, "data", "isSuccess", "successes", "errors");
            AssertRequiredEnvelopeKeys(schema);
            return Resolve(properties.GetProperty("data"));
        }
        JsonElement Resolve(JsonElement schema) => schema.TryGetProperty("$ref", out var reference)
            ? root.GetProperty("components").GetProperty("schemas").GetProperty(reference.GetString()!.Split('/')[^1])
            : schema;
    }

    internal static async Task<JsonElement> ReadEnvelope(HttpResponseMessage response, HttpStatusCode status,
        string? error = null, bool hasData = false)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        foreach (var detail in new[] { "stackTrace", "disposable-marker", "InvalidOperationException", "BytePositionInLine" })
            Assert.DoesNotContain(detail, body, StringComparison.OrdinalIgnoreCase);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        AssertKeys(root, hasData ? ["data", "isSuccess", "successes", "errors"] : ["isSuccess", "successes", "errors"]);
        Assert.Equal(response.IsSuccessStatusCode, root.GetProperty("isSuccess").GetBoolean());
        var errors = root.GetProperty("errors").EnumerateArray();
        if (response.IsSuccessStatusCode)
            Assert.Empty(errors);
        else
        {
            Assert.Empty(root.GetProperty("successes").EnumerateArray());
            var message = Assert.Single(errors).GetString();
            Assert.Matches("[\u0600-\u06FF]", message!);
            Assert.Equal(error?.CleanString(), message);
        }
        return hasData ? root.GetProperty("data").Clone() : default;
    }

    internal static TokenDto ReadToken(JsonElement data)
    {
        AssertKeys(data, "access_token", "refresh_token", "token_type", "expires_in");
        Assert.Equal("Bearer", data.GetProperty("token_type").GetString());
        var token = data.Deserialize<TokenDto>()!;
        Assert.False(string.IsNullOrEmpty(token.AccessToken));
        Assert.False(string.IsNullOrEmpty(token.RefreshToken));
        Assert.True(token.ExpiresIn > 0);
        return token;
    }

    private static void AssertTokenSchema(JsonElement schema) =>
        AssertKeys(schema.GetProperty("properties"), "access_token", "refresh_token", "token_type", "expires_in");

    private static void AssertEnvelopeSchema(JsonElement schema)
    {
        var properties = schema.GetProperty("properties");
        AssertKeys(properties, "isSuccess", "successes", "errors");
        Assert.Equal("boolean", properties.GetProperty("isSuccess").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("errors").GetProperty("items").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("successes").GetProperty("items").GetProperty("type").GetString());
        AssertRequiredEnvelopeKeys(schema);
    }

    private static void AssertRequiredEnvelopeKeys(JsonElement schema) =>
        Assert.Equal(new[] { "errors", "isSuccess", "successes" },
            schema.GetProperty("required").EnumerateArray().Select(property => property.GetString()).Order());

    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(), element.EnumerateObject().Select(property => property.Name).Order());

    internal static HttpClient CreateLoopbackClient(WebApplicationFactory<Program> host)
    {
        host.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var addresses = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(addresses.Addresses.Single()),
            AllowAutoRedirect = false
        });
    }
}

[ApiController]
[ApiVersionNeutral]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/contract-probe")]
public sealed class ContractProbeController : ControllerBase
{
    [HttpGet("conflict")]
    [HttpHead("conflict")]
    public IActionResult ConflictProblem() =>
        Problem("disposable-marker", statusCode: StatusCodes.Status409Conflict);

    [HttpGet("status/{status}")]
    public IActionResult EmptyStatus([FromRoute] int status) => new EmptyStatusResult(status);

    private sealed class EmptyStatusResult(int status) : IActionResult
    {
        public Task ExecuteResultAsync(ActionContext context)
        {
            var response = context.HttpContext.Response;
            response.StatusCode = status;
            if (status == StatusCodes.Status429TooManyRequests)
            {
                response.ContentLength = 0;
                response.Headers.RetryAfter = "15";
            }
            return Task.CompletedTask;
        }
    }
}
