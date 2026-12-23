using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.AccountApplication.Commands;
using Application.AccountApplication.Dtos;
using Common.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Xunit;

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
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(m => m.Send(It.Is<RegisterUserCommand>(c =>
                c.UserName == UserName && c.Password == Password && c.ConfirmPassword == Password &&
                c.Email == "baseline@example.test" && c.PhoneNumber == "09120000000" &&
                c.FirstName == "Test" && c.LastName == "User" && c.Gender == 1 &&
                c.BirthDate == new DateTime(1995, 1, 2)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommandResult(succeeds));
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/Register", new
        {
            userName = UserName, password = Password, confirmPassword = Password,
            email = "baseline@example.test", phoneNumber = "09120000000",
            firstName = "Test", lastName = "User", gender = 1, birthDate = "1995-01-02T00:00:00"
        });

        await AssertNoContentOrError(response, succeeds);
        mediator.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_binds_form_fields_and_returns_the_unwrapped_token_or_an_error(bool succeeds)
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(m => m.Send(It.Is<LoginCommand>(c => c.UserName == UserName && c.Password == Password),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenResult(succeeds));
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = UserName,
            ["password"] = Password
        });
        using var response = await client.PostAsync($"{AccountRoute}/Login", form);

        if (succeeds)
        {
            using var json = await ReadJson(response, HttpStatusCode.OK);
            AssertToken(json.RootElement);
        }
        else
        {
            await AssertError(response, HttpStatusCode.BadRequest, Failure);
        }

        mediator.VerifyAll();
    }

    [Fact]
    public async Task Login_json_credentials_are_not_bound_to_the_form_command()
    {
        using var client = CreateClient(_factory);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/Login", new
        {
            userName = UserName, password = Password
        });

        using var json = await ReadJson(response, HttpStatusCode.BadRequest);
        AssertKeys(json.RootElement, "IsSuccess", "Successes", "Errors");
        Assert.False(json.RootElement.GetProperty("IsSuccess").GetBoolean());
        Assert.Empty(json.RootElement.GetProperty("Successes").EnumerateArray());
        Assert.Equal(2, json.RootElement.GetProperty("Errors").GetArrayLength());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePassword_binds_json_and_returns_no_content_or_an_error(bool succeeds)
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(m => m.Send(It.Is<ChangePasswordCommand>(c =>
                c.CurrentPassword == Password && c.NewPassword == NewPassword &&
                c.ConfirmNewPassword == NewPassword), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommandResult(succeeds));
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/ChangePassword", new
        {
            currentPassword = Password, newPassword = NewPassword, confirmNewPassword = NewPassword
        });

        await AssertNoContentOrError(response, succeeds);
        mediator.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_binds_json_and_returns_the_wrapped_token_or_an_error(bool succeeds)
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(m => m.Send(It.Is<RefreshTokenCommand>(c =>
                c.AccessToken == "old-access" && c.RefreshToken == "old-refresh"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenResult(succeeds));
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        using var response = await client.PostAsJsonAsync($"{AccountRoute}/Refresh", new
        {
            accessToken = "old-access", refreshToken = "old-refresh"
        });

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

        mediator.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revoke_binds_the_route_guid_and_returns_no_content_or_an_error(bool succeeds)
    {
        var userId = Guid.NewGuid();
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(m => m.Send(It.Is<RevokeTokenCommand>(c => c.UserId == userId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommandResult(succeeds));
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Account.Revoke");
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/{userId}", null);

        await AssertNoContentOrError(response, succeeds);
        mediator.VerifyAll();
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Other.Permission", HttpStatusCode.Forbidden)]
    public async Task Revoke_requires_identity_and_permission(string? permission, HttpStatusCode status)
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        if (permission is not null)
            client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, permission);
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/{Guid.NewGuid()}", null);

        await AssertError(response, status);
        mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Revoke_rejects_a_malformed_route_guid()
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        using var host = WithMediator(mediator.Object);
        using var client = CreateClient(host);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Account.Revoke");
        using var response = await client.PostAsync($"{AccountRoute}/Revoke/invalid-guid", null);

        await AssertError(response, HttpStatusCode.BadRequest);
        mediator.VerifyNoOtherCalls();
    }

    private WebApplicationFactory<Program> WithMediator(IMediator mediator) =>
        _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMediator>();
            services.AddSingleton(mediator);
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
            result.SetData(new TokenDto(new JwtSecurityToken(expires: DateTime.UtcNow.AddMinutes(5)))
            {
                AccessToken = "new-access",
                RefreshToken = "new-refresh",
                ExpiresIn = 300
            });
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
