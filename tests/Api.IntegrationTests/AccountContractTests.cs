using Application.Accounts.Login;
using Application.Accounts.Register;
using Application.Accounts.Refresh;
using Application.Accounts.Revoke;
using Application.Accounts.ChangePassword;
using Application.Accounts.Dtos;
using Application.Abstractions;
using Application.Common.Exceptions;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Infrastructure.Identity;
using SharedKernel.Results;
using Infrastructure.Configuration;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Xunit;
using Assert = Xunit.Assert;

namespace Api.IntegrationTests;

public class AccountContractTests : IClassFixture<TestingApiFactory>
{
    private const string AccountRoute = "/api/v1/Account";
    private const string Failure = "Baseline command failure";
    private const string UserName = "baseline-user";
    private const string Password = "Disposable1!";
    private const string NewPassword = "Disposable2!";
    private readonly TestingApiFactory _factory;

    public AccountContractTests(TestingApiFactory factory) => _factory = factory;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Register_binds_json_and_returns_no_content_or_an_error(bool succeeds)
    {
        var handler = new Mock<ICommandHandler<RegisterUserCommand>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.Is<RegisterUserCommand>(c =>
                c.UserName == UserName && c.Password == Password && c.ConfirmPassword == Password &&
                c.Email == "baseline@example.test" && c.PhoneNumber == "09120000000" &&
                c.FirstName == "Test" && c.LastName == "User" && c.Gender == 1 &&
                c.BirthDate == new DateTime(1995, 1, 2)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommandResult(succeeds));
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/Register", new
        {
            userName = UserName, password = Password, confirmPassword = Password,
            email = "baseline@example.test", phoneNumber = "09120000000",
            firstName = "Test", lastName = "User", gender = 1, birthDate = "1995-01-02T00:00:00"
        }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertNoContentOrError(response, succeeds);
        handler.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_binds_form_fields_and_returns_the_unwrapped_token_or_an_error(bool succeeds)
    {
        var handler = new Mock<ICommandHandler<LoginCommand, TokenDto>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.Is<LoginCommand>(c => c.UserName == UserName && c.Password == Password),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenResult(succeeds));
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = UserName,
            ["password"] = Password
        });
        using var response = await client.PostAsync($"{AccountRoute}/Login", form, cancellationToken: TestContext.Current.CancellationToken);

        if (succeeds)
        {
            using var json = await ReadJson(response, HttpStatusCode.OK);
            AssertToken(json.RootElement);
        }
        else
        {
            await AssertError(response, HttpStatusCode.BadRequest, Failure);
        }

        handler.VerifyAll();
    }

    [Fact]
    public async Task Login_json_credentials_are_not_bound_to_the_form_command()
    {
        using var client = CreateClient(_factory);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/Login", new
        {
            userName = UserName, password = Password
        }, cancellationToken: TestContext.Current.CancellationToken);

        using var json = await ReadJson(response, HttpStatusCode.BadRequest);
        AssertKeys(json.RootElement, "isSuccess", "successes", "errors");
        Assert.False(json.RootElement.GetProperty("isSuccess").GetBoolean());
        Assert.Empty(json.RootElement.GetProperty("successes").EnumerateArray());
        Assert.Equal(2, json.RootElement.GetProperty("errors").GetArrayLength());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Login_returns_the_same_v1_payload_for_both_validation_exception_types(bool legacy)
    {
        var messages = new List<string> { "تکمیل نام کاربری الزامی است!" };
        var exception = legacy ? new MultiplyMessageException(messages) : new MultipleMessageException(messages);
        var handler = new Mock<ICommandHandler<LoginCommand, TokenDto>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = UserName,
            ["password"] = Password
        });

        using var response = await client.PostAsync($"{AccountRoute}/Login", form, cancellationToken: TestContext.Current.CancellationToken);

        await AssertError(response, HttpStatusCode.BadRequest, messages[0]);
        handler.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePassword_binds_json_and_returns_no_content_or_an_error(bool succeeds)
    {
        var handler = new Mock<ICommandHandler<ChangePasswordCommand>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.Is<ChangePasswordCommand>(c =>
                c.CurrentPassword == Password && c.NewPassword == NewPassword &&
                c.ConfirmNewPassword == NewPassword), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommandResult(succeeds));
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Other.Permission");
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/ChangePassword", new
        {
            currentPassword = Password, newPassword = NewPassword, confirmNewPassword = NewPassword
        }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertNoContentOrError(response, succeeds);
        handler.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_binds_json_and_returns_the_wrapped_token_or_an_error(bool succeeds)
    {
        var handler = new Mock<ICommandHandler<RefreshTokenCommand, TokenDto>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.Is<RefreshTokenCommand>(c =>
                c.AccessToken == "old-access" && c.RefreshToken == "old-refresh"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenResult(succeeds));
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/Refresh", new
        {
            accessToken = "old-access", refreshToken = "old-refresh"
        }, cancellationToken: TestContext.Current.CancellationToken);

        if (succeeds)
        {
            using var json = await ReadJson(response, HttpStatusCode.OK);
            var root = json.RootElement;
            AssertKeys(root, "data", "isSuccess", "successes", "errors");
            Assert.True(root.GetProperty("isSuccess").GetBoolean());
            Assert.Empty(root.GetProperty("successes").EnumerateArray());
            Assert.Empty(root.GetProperty("errors").EnumerateArray());
            AssertToken(root.GetProperty("data"));
        }
        else
        {
            await AssertError(response, HttpStatusCode.BadRequest, Failure);
        }

        handler.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revoke_binds_the_route_guid_and_returns_no_content_or_an_error(bool succeeds)
    {
        var userId = Guid.NewGuid();
        var handler = new Mock<ICommandHandler<RevokeTokenCommand>>(MockBehavior.Strict);
        handler.Setup(m => m.Handle(It.Is<RevokeTokenCommand>(c => c.UserId == userId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommandResult(succeeds));
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Account.Revoke");
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/{userId}", null, cancellationToken: TestContext.Current.CancellationToken);

        await AssertNoContentOrError(response, succeeds);
        handler.VerifyAll();
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Other.Permission", HttpStatusCode.Forbidden)]
    public async Task Revoke_requires_identity_and_permission(string? permission, HttpStatusCode status)
    {
        var handler = new Mock<ICommandHandler<RevokeTokenCommand>>(MockBehavior.Strict);
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        if (permission is not null)
            client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, permission);
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/{Guid.NewGuid()}", null, cancellationToken: TestContext.Current.CancellationToken);

        await AssertError(response, status);
        handler.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revoke_uses_the_configured_permission_source_and_denies_failed_database_checks(bool useTokenClaim)
    {
        var callerId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        using var production = new TestingApiFactory("Production", new Dictionary<string, string?>
        {
            ["SiteSettings:UseTokenClaim"] = useTokenClaim.ToString()
        });
        var handler = new Mock<ICommandHandler<RevokeTokenCommand>>(MockBehavior.Strict);
        var lookup = new Mock<IRequestPermissionLookup>(MockBehavior.Strict);
        if (useTokenClaim)
        {
            handler.Setup(m => m.Handle(It.Is<RevokeTokenCommand>(c => c.UserId == targetId),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(CommandResult(true));
        }
        else
        {
            lookup.Setup(p => p.HasPermissionAsync(callerId, "Account.Revoke", false, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("disposable lookup failure"));
        }

        using var host = production.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            ReplaceHandler(services, handler.Object);
            services.RemoveAll<IRequestPermissionLookup>();
            services.AddScoped(_ => lookup.Object);
        }));
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            IssueToken(host, "Account.Revoke", callerId.ToString()));

        using var response = await client.PostAsync($"{AccountRoute}/Revoke/{targetId}", null, cancellationToken: TestContext.Current.CancellationToken);

        if (useTokenClaim)
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            handler.VerifyAll();
            lookup.VerifyNoOtherCalls();
        }
        else
        {
            await AssertError(response, HttpStatusCode.Forbidden, "شما مجوز دسترسی ندارید.");
            lookup.VerifyAll();
            handler.VerifyNoOtherCalls();
        }
    }

    [Fact]
    public async Task Revoke_rejects_a_malformed_route_guid()
    {
        var handler = new Mock<ICommandHandler<RevokeTokenCommand>>(MockBehavior.Strict);
        using var host = WithHandler(handler.Object);
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Account.Revoke");
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/invalid-guid", null, cancellationToken: TestContext.Current.CancellationToken);

        await AssertError(response, HttpStatusCode.BadRequest);
        handler.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("ChangePassword", null)]
    [InlineData("ChangePassword", "malformed")]
    [InlineData("ChangePassword", "expired")]
    [InlineData("Revoke", null)]
    [InlineData("Revoke", "malformed")]
    public async Task Protected_actions_challenge_missing_and_invalid_bearer_credentials(string action, string? credential)
    {
        using var production = new TestingApiFactory("Production");
        using var client = CreateClient(production);
        if (credential is not null)
        {
            var token = credential == "expired"
                ? IssueToken(production, expired: true)
                : "invalid-test-bearer";
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var route = action == "Revoke" ? $"{AccountRoute}/Revoke/{Guid.NewGuid()}" : $"{AccountRoute}/{action}";
        using var response = await client.PostAsync(route, null, cancellationToken: TestContext.Current.CancellationToken);

        await AssertBearerChallenge(response);
    }

    [Fact]
    public async Task Public_login_runs_normally_with_an_invalid_bearer()
    {
        using var production = new TestingApiFactory("Production");
        using var client = CreateClient(production);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-test-bearer");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = UserName });
        using var response = await client.PostAsync($"{AccountRoute}/Login", form, cancellationToken: TestContext.Current.CancellationToken);

        await AssertError(response, HttpStatusCode.BadRequest);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revoke_challenges_a_bearer_with_a_malformed_user_id(bool useTokenClaim)
    {
        using var production = new TestingApiFactory("Production", new Dictionary<string, string?>
        {
            ["SiteSettings:UseTokenClaim"] = useTokenClaim.ToString()
        });
        using var client = CreateClient(production);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            IssueToken(production, "Account.Revoke", userId: "invalid-guid"));
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/{Guid.NewGuid()}", null, cancellationToken: TestContext.Current.CancellationToken);

        await AssertBearerChallenge(response);
    }

    [Theory]
    [InlineData("Other.Permission", HttpStatusCode.Forbidden)]
    [InlineData("Account.Revoke", HttpStatusCode.BadRequest)]
    public async Task Production_revoke_returns_json_for_permission_and_route_errors(string permission, HttpStatusCode status)
    {
        using var production = new TestingApiFactory("Production");
        using var client = CreateClient(production);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(production, permission));
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/invalid-guid", null, cancellationToken: TestContext.Current.CancellationToken);

        await AssertError(response, status);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }

    [Fact]
    public async Task Production_change_password_returns_json_for_command_validation_errors()
    {
        using var production = new TestingApiFactory("Production");
        using var client = CreateClient(production);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(production));
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/ChangePassword", new
        {
            currentPassword = Password, newPassword = "Disposable2", confirmNewPassword = Password
        }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertError(response, HttpStatusCode.BadRequest, Validations.ConfirmPassword.CleanString());
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(SecurityTokenExpiredException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Production_change_password_hides_exception_details(Type exceptionType)
    {
        using var production = new TestingApiFactory("Production");
        var handler = new Mock<ICommandHandler<ChangePasswordCommand>>(MockBehavior.Strict);
        var exception = (Exception)Activator.CreateInstance(exceptionType, "disposable exception detail")!;
        handler.Setup(m => m.Handle(It.IsAny<ChangePasswordCommand>(), It.IsAny<CancellationToken>())).ThrowsAsync(exception);
        using var host = production.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            ReplaceHandler(services, handler.Object)));
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(host));
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/ChangePassword", new
        {
            currentPassword = Password, newPassword = NewPassword, confirmNewPassword = NewPassword
        }, cancellationToken: TestContext.Current.CancellationToken);

        if (exceptionType == typeof(InvalidOperationException))
            await AssertError(response, HttpStatusCode.InternalServerError, Errors.UnexpectedError.CleanString());
        else
            await AssertBearerChallenge(response);
        handler.VerifyAll();
    }

    private static async Task AssertBearerChallenge(HttpResponseMessage response)
    {
        await AssertError(response, HttpStatusCode.Unauthorized, Errors.YouAreNotLoggedIn.CleanString());
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Null(challenge.Parameter);
    }

    private static string IssueToken(WebApplicationFactory<Program> host, string? permission = null,
        string? userId = null, bool expired = false)
    {
        var validation = host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId ?? Guid.NewGuid().ToString()) };
        if (permission is not null)
            claims.Add(new Claim(ConstantClaim.Permission, permission));

        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(validation.ValidIssuer, validation.ValidAudience, claims, now.AddMinutes(-5),
            expired ? now.AddMinutes(-2) : now.AddMinutes(5),
            new SigningCredentials(validation.IssuerSigningKey, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void ReplaceHandler<THandler>(IServiceCollection services, THandler handler) where THandler : class
    {
        services.RemoveAll<THandler>();
        services.AddSingleton(handler);
    }

    private WebApplicationFactory<Program> WithHandler<THandler>(THandler handler) where THandler : class =>
        _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            ReplaceHandler(services, handler);
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = RevokeTestAuthenticationHandler.SchemeName;
            }).AddScheme<AuthenticationSchemeOptions, RevokeTestAuthenticationHandler>(
                RevokeTestAuthenticationHandler.SchemeName, _ => { });
        }));

    private static HttpClient CreateClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

    private static FluentResult CommandResult(bool succeeds)
    {
        var result = new FluentResult();
        if (!succeeds)
            result.AddError(Failure);
        return result;
    }

    private static FluentResult<TokenDto> TokenResult(bool succeeds)
    {
        var result = new FluentResult<TokenDto>();
        if (succeeds)
        {
            result.SetData(new TokenDto("new-access", 300) { RefreshToken = "new-refresh" });
        }
        else
        {
            result.AddError(Failure);
        }
        return result;
    }

    private static void AssertToken(JsonElement token)
    {
        AssertKeys(token, "access_token", "refresh_token", "token_type", "expires_in");
        Assert.Equal("new-access", token.GetProperty("access_token").GetString());
        Assert.Equal("new-refresh", token.GetProperty("refresh_token").GetString());
        Assert.Equal("Bearer", token.GetProperty("token_type").GetString());
        Assert.Equal(300, token.GetProperty("expires_in").GetInt32());
    }

    private static async Task AssertNoContentOrError(HttpResponseMessage response, bool succeeds)
    {
        if (succeeds)
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        }
        else
        {
            await AssertError(response, HttpStatusCode.BadRequest, Failure);
        }
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status,
        string? expectedError = null)
    {
        using var json = await ReadJson(response, status);
        var root = json.RootElement;
        AssertKeys(root, "isSuccess", "successes", "errors");
        Assert.False(root.GetProperty("isSuccess").GetBoolean());
        Assert.Empty(root.GetProperty("successes").EnumerateArray());
        var error = Assert.Single(root.GetProperty("errors").EnumerateArray()).GetString();
        Assert.False(string.IsNullOrWhiteSpace(error));
        if (expectedError is not null)
            Assert.Equal(expectedError, error);
    }

    private static async Task<JsonDocument> ReadJson(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.OrderBy(key => key, StringComparer.Ordinal),
            element.EnumerateObject().Select(property => property.Name).OrderBy(key => key, StringComparer.Ordinal));
}
