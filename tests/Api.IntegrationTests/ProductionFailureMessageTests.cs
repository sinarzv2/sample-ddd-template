using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Accounts.Login;
using Application.Accounts.Register;
using Application.Registration;
using Common.Resources;
using Common.Resources.Messages;
using FluentValidation;
using Infrastructure.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Assert = Xunit.Assert;

namespace Api.IntegrationTests;

public sealed class ProductionFailureMessageTests
{
    private const string Route = "/api/v1/Account";
    private const string Input = "disposable-marker";
    private const string Password = "Disposable_1";
    private const string Email = "disposable-input-marker@example.test";

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public async Task Binding_and_required_errors_have_exact_safe_messages(string culture)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = new TestingApiFactory("Production");
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddAuthentication(options => options.DefaultAuthenticateScheme = RevokeTestAuthenticationHandler.SchemeName)
                .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, RevokeTestAuthenticationHandler>(
                    RevokeTestAuthenticationHandler.SchemeName, _ => { })));
        using var client = CreateClient(host, culture);

        using var brokenJson = new StringContent("{\"accessToken\":\"" + Input, Encoding.UTF8, "application/json");
        using var malformed = await client.PostAsync(Route + "/Refresh", brokenJson, cancellationToken: cancellationToken);
        await AssertErrors(malformed, HttpStatusCode.BadRequest, Errors.InvalidJson);

        using var wrongType = await client.PostAsJsonAsync(Route + "/Refresh", new { accessToken = new { value = Input } }, cancellationToken: cancellationToken);
        await AssertErrors(wrongType, HttpStatusCode.BadRequest, Errors.InvalidJson);

        using var plainText = new StringContent(Input);
        using var unsupportedMedia = await client.PostAsync(Route + "/Refresh", plainText, cancellationToken: cancellationToken);
        await AssertErrors(unsupportedMedia, HttpStatusCode.UnsupportedMediaType, Errors.UnsupportedMediaType);

        using var emptyJson = new StringContent("", Encoding.UTF8, "application/json");
        using var missingBody = await client.PostAsync(Route + "/Refresh", emptyJson, cancellationToken: cancellationToken);
        await AssertErrors(missingBody, HttpStatusCode.BadRequest, Errors.RequestBodyRequired);

        var accessRequired = string.Format(Validations.Required, DataDictionary.AccessToken);
        var refreshRequired = string.Format(Validations.Required, DataDictionary.RefreshToken);
        using var missingFields = await client.PostAsJsonAsync(Route + "/Refresh", new { }, cancellationToken: cancellationToken);
        await AssertErrors(missingFields, HttpStatusCode.BadRequest, accessRequired, refreshRequired);

        using var nullFields = await client.PostAsJsonAsync(Route + "/Refresh", new { accessToken = (string?)null, refreshToken = (string?)null }, cancellationToken: cancellationToken);
        await AssertErrors(nullFields, HttpStatusCode.BadRequest, accessRequired, refreshRequired);

        using var anonymous = await client.PostAsync(Route + "/Revoke/" + Input, null, cancellationToken: cancellationToken);
        await AssertErrors(anonymous, HttpStatusCode.Unauthorized, Errors.YouAreNotLoggedIn);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Other.Permission");
        using var forbidden = await client.PostAsync(Route + "/Revoke/" + Input, null, cancellationToken: cancellationToken);
        await AssertErrors(forbidden, HttpStatusCode.Forbidden, Errors.AuthorizationFailed);
        client.DefaultRequestHeaders.Remove(RevokeTestAuthenticationHandler.PermissionHeader);
        client.DefaultRequestHeaders.Add(RevokeTestAuthenticationHandler.PermissionHeader, "Account.Revoke");
        using var invalidRouteValue = await client.PostAsync(Route + "/Revoke/" + Input, null, cancellationToken: cancellationToken);
        await AssertErrors(invalidRouteValue, HttpStatusCode.BadRequest, Errors.InvalidRequest);
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public async Task Unsupported_url_version_returns_a_localized_404_without_request_details(string culture)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = new TestingApiFactory("Production");
        using var client = CreateClient(factory, culture);
        using var response = await client.PostAsJsonAsync("/api/v999/Account/Refresh?marker=" + Input, new { }, cancellationToken: cancellationToken);
        await AssertErrors(response, HttpStatusCode.NotFound, Errors.RouteNotFound);

        client.DefaultRequestHeaders.Accept.ParseAdd("text/plain");
        using var conflicting = await client.PostAsJsonAsync(Route + "/Refresh?api-version=999&marker=" + Input, new { }, cancellationToken: cancellationToken);
        await AssertErrors(conflicting, HttpStatusCode.BadRequest, Errors.AmbiguousApiVersion);
    }

    [Theory]
    [InlineData("fa-IR", false)]
    [InlineData("en-US", false)]
    [InlineData("fa-IR", true)]
    [InlineData("en-US", true)]
    public async Task Identity_and_application_failures_have_exact_resource_messages(string culture, bool v2)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = v2 ? "/api/v2/account" : Route;
        using var factory = new TestingApiFactory("Production", new Dictionary<string, string?>
        {
            ["SiteSettings:IdentitySettings:RequireUniqueEmail"] = "true",
            ["SiteSettings:IdentitySettings:PasswordRequireNonAlphanumeric"] = "true"
        });
        var connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connectionString)
                .AddInterceptors(new SqliteTestFunctions()));
            services.AddScoped<IUserValidator<IdentityUserRecord>, AdditionalIdentityFailures>();
        }));
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken: cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken: cancellationToken);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRoleRecord>>();
        Assert.True((await roles.CreateAsync(new IdentityRoleRecord { Name = ConstantRoles.User })).Succeeded);

        using var client = CreateClient(host, culture);
        using var created = await client.PostAsJsonAsync(route + "/Register", Registration(Input, Email), cancellationToken: cancellationToken);
        if (v2)
            await ApiV2ContractTests.ReadEnvelope(created, HttpStatusCode.OK);
        else
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);

        using var duplicateName = await client.PostAsJsonAsync(route + "/Register", Registration(Input, "other@example.test"), cancellationToken: cancellationToken);
        await AssertErrors(duplicateName, HttpStatusCode.BadRequest, Errors.DuplicateUsername);

        using var duplicateEmail = await client.PostAsJsonAsync(route + "/Register", Registration("other-user", Email), cancellationToken: cancellationToken);
        await AssertErrors(duplicateEmail, HttpStatusCode.BadRequest, Errors.DuplicateEmail);

        using var identityDuplicate = await client.PostAsJsonAsync(route + "/Register", Registration("identity-duplicate", "other@example.test"), cancellationToken: cancellationToken);
        await AssertErrors(identityDuplicate, HttpStatusCode.BadRequest, Errors.DuplicateUsername);

        using var unknown = await client.PostAsJsonAsync(route + "/Register", Registration("identity-unknown", "other@example.test"), cancellationToken: cancellationToken);
        await AssertErrors(unknown, HttpStatusCode.BadRequest, Errors.IdentityOperationFailed);

        using var shortPassword = await client.PostAsJsonAsync(route + "/Register", Registration("other-user", "other@example.test", "abc1"), cancellationToken: cancellationToken);
        await AssertErrors(shortPassword, HttpStatusCode.BadRequest,
            string.Format(Validations.MinLength, DataDictionary.Password, Domain.Aggregates.Identity.ValueObjects.Password.MinLength));

        using var invalidGender = await client.PostAsJsonAsync(route + "/Register", Registration("other-user", "other@example.test", gender: 789123), cancellationToken: cancellationToken);
        await AssertErrors(invalidGender, HttpStatusCode.BadRequest, string.Format(Validations.InvalidCode, DataDictionary.Gender));

        using HttpContent credentials = v2
            ? JsonContent.Create(new { userName = Input, password = Password })
            : new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = Input, ["password"] = Password });
        using var login = await client.PostAsync(route + "/Login", credentials, cancellationToken: cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var token = JsonDocument.Parse(await login.Content.ReadAsStringAsync(cancellationToken: cancellationToken));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (v2 ? token.RootElement.GetProperty("data") : token.RootElement).GetProperty("access_token").GetString());

        const string newPassword = "Disposable2";
        using var invalidNew = await client.PostAsJsonAsync(route + "/ChangePassword", new
        {
            currentPassword = Password, newPassword, confirmNewPassword = newPassword
        }, cancellationToken: cancellationToken);
        await AssertErrors(invalidNew, HttpStatusCode.BadRequest, Errors.InvalidIdentityPassword);

        using var invalidCurrent = await client.PostAsJsonAsync(route + "/ChangePassword", new
        {
            currentPassword = Input, newPassword, confirmNewPassword = newPassword
        }, cancellationToken: cancellationToken);
        await AssertErrors(invalidCurrent, HttpStatusCode.BadRequest, Errors.InvalidCurrentPassword);
    }

    [Theory]
    [InlineData("fa-IR", false)]
    [InlineData("en-US", false)]
    [InlineData("fa-IR", true)]
    [InlineData("en-US", true)]
    public async Task Unmapped_validation_and_unexpected_exceptions_use_safe_fallbacks(string culture, bool throws)
    {
        using var factory = new TestingApiFactory("Production");
        var validator = new UnmappedLoginValidator(throws);
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IValidator<LoginCommand>>(validator)));
        using var client = CreateClient(host, culture);
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = Input, ["password"] = Password });

        using var response = await client.PostAsync(Route + "/Login", credentials, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((culture, culture), validator.Cultures);
        await AssertErrors(response, throws ? HttpStatusCode.InternalServerError : HttpStatusCode.BadRequest,
            throws ? Errors.UnexpectedError : Errors.InvalidRequest);
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public async Task Service_registration_diagnostics_do_not_appear_in_production_responses(string culture)
    {
        using var factory = new TestingApiFactory("Production");
        var validator = new InlineValidator<LoginCommand>();
        validator.RuleFor(command => command.UserName)
            .Must(_ => ServiceConvention.RequireMatchingInterface(typeof(InlineValidator<LoginCommand>),
                typeof(IValidator<LoginCommand>)));
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IValidator<LoginCommand>>(validator)));
        using var client = CreateClient(host, culture);
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = Input, ["password"] = Password });

        using var response = await client.PostAsync(Route + "/Login", credentials, cancellationToken: TestContext.Current.CancellationToken);

        await AssertErrors(response, HttpStatusCode.InternalServerError, Errors.UnexpectedError);
    }

    [Theory]
    [InlineData("fa-IR", false)]
    [InlineData("en-US", true)]
    public async Task Persistence_diagnostics_and_nested_exception_details_stay_off_the_wire(string culture, bool v2)
    {
        using var factory = new TestingApiFactory("Production");
        var validator = new InlineValidator<LoginCommand>();
        validator.RuleFor(command => command.UserName).Must(_ =>
            throw new InvalidOperationException(Diagnostics.StoredIdentityUserInvalid,
                new ArgumentException(Input + " private database statement")));
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IValidator<LoginCommand>>(validator)));
        using var client = CreateClient(host, culture);
        using HttpContent credentials = v2
            ? JsonContent.Create(new { userName = Input, password = Password })
            : new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = Input, ["password"] = Password });

        using var response = await client.PostAsync(v2 ? "/api/v2/account/login" : Route + "/Login", credentials, cancellationToken: TestContext.Current.CancellationToken);

        await AssertErrors(response, HttpStatusCode.InternalServerError, Errors.UnexpectedError);
    }

    private static RegisterUserCommand Registration(string userName, string email, string password = Password, int gender = 1) => new()
    {
        UserName = userName, Email = email, Password = password, ConfirmPassword = password, Gender = gender,
        PhoneNumber = "09120000000", BirthDate = new DateTime(1995, 1, 2), FirstName = "Test", LastName = "User"
    };

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, string culture)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        return client;
    }

    private static async Task AssertErrors(HttpResponseMessage response, HttpStatusCode status, params string[] expected)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var json = await ReadSafeJson(response);
        var root = json.RootElement;
        Assert.Equal(new[] { "errors", "isSuccess", "successes" }, root.EnumerateObject().Select(p => p.Name).Order());
        Assert.False(root.GetProperty("isSuccess").GetBoolean());
        Assert.Empty(root.GetProperty("successes").EnumerateArray());
        Assert.Equal(expected.Order(), root.GetProperty("errors").EnumerateArray().Select(e => e.GetString()).Order());
    }

    private static async Task<JsonDocument> ReadSafeJson(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        foreach (var forbidden in new[] { Input, Password, "abc1", "789123", "v999", "$.", "stackTrace",
                     "InvalidOperationException", "BytePositionInLine", "ValidationFailure" })
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
        return JsonDocument.Parse(body);
    }

    private sealed class AdditionalIdentityFailures : IUserValidator<IdentityUserRecord>
    {
        public Task<IdentityResult> ValidateAsync(UserManager<IdentityUserRecord> manager, IdentityUserRecord user) =>
            Task.FromResult(user.UserName switch
            {
                "identity-duplicate" => IdentityResult.Failed(manager.ErrorDescriber.DuplicateUserName(Input)),
                "identity-unknown" => IdentityResult.Failed(new IdentityError { Code = Input, Description = Input }),
                _ => IdentityResult.Success
            });
    }

    private sealed class UnmappedLoginValidator : AbstractValidator<LoginCommand>
    {
        public (string Culture, string UICulture) Cultures { get; private set; }

        public UnmappedLoginValidator(bool throws)
        {
            RuleFor(command => command.UserName)
                .Must(input =>
                {
                    Cultures = (CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name);
                    return throws ? throw new InvalidOperationException(input) : true;
                })
                .Equal("another-username");
        }
    }
}
