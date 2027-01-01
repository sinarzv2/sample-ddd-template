using Application.Accounts.Login;
using Application.Accounts.Register;
using Application.Accounts.Refresh;
using Application.Accounts.Revoke;
using Application.Accounts.ChangePassword;
using Application.Accounts.GetClaims;
using Application.Accounts.Dtos;
using Application.Abstractions.Persistence;
using Infrastructure;
using Application.Abstractions;
using SharedKernel.Results;
using Infrastructure.Configuration;
using Domain.Aggregates.Identity.Events;
using Infrastructure.Persistence;
using Application.Messaging;
using Application;
using Application.Abstractions.Messaging;
using Application.DiscountCoupons.Create;
using Application.DiscountCoupons.GetSummary;
using Application.Common.Exceptions;
using Domain.Aggregates.Identity;
using Domain.Aggregates.DiscountCoupons;
using Domain.SharedKernel.ValueObjects;
using FluentValidation;
using Common.Resources.Messages;
using Infrastructure.Core;
using Infrastructure.Registration;
using Infrastructure.Seeding;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using LegacyPermissionLookup = Infrastructure.Permissions.RequestPermissionLookup;

namespace Api.IntegrationTests;

public class HostStartupTests : IClassFixture<TestingApiFactory>
{
    private readonly TestingApiFactory _factory;

    public HostStartupTests(TestingApiFactory factory) => _factory = factory;

    [Fact]
    public void Starts_in_production_without_connecting_to_the_database()
    {
        using var production = new TestingApiFactory("Production");
        Assert.Equal("Production", production.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);
        var configuration = production.Services.GetRequiredService<IConfiguration>();
        Assert.False(string.IsNullOrWhiteSpace(configuration.GetConnectionString("SqlServer")));

        using var scope = production.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database;
        var configuredConnection = new SqlConnectionStringBuilder(configuration.GetConnectionString("SqlServer"));
        var contextConnection = new SqlConnectionStringBuilder(database.GetConnectionString());
        Assert.Equal(configuredConnection.DataSource, contextConnection.DataSource);
        Assert.Equal(configuredConnection.InitialCatalog, contextConnection.InitialCatalog);
        Assert.Equal(configuredConnection.IntegratedSecurity, contextConnection.IntegratedSecurity);
        Assert.Equal(configuredConnection.ConnectTimeout, contextConnection.ConnectTimeout);

        var jwtOptions = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.Equal("integration-tests", jwtOptions.TokenValidationParameters.ValidIssuer);
        Assert.Equal(128, jwtOptions.TokenValidationParameters.TokenDecryptionKey.KeySize);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("true", null, true)]
    [InlineData("true", "", true)]
    [InlineData(null, "true", true)]
    [InlineData("true", "false", false)]
    [InlineData("false", "true", true)]
    public void Password_policy_binds_both_spellings_and_prefers_the_corrected_key(
        string? legacyValue, string? correctedValue, bool expected)
    {
        const string prefix = "SiteSettings:IdentitySettings:";
        var overrides = new Dictionary<string, string?>();
        if (legacyValue is not null)
            overrides[prefix + nameof(IdentitySettings.PasswordRequireNonAlphanumic)] = legacyValue;
        if (correctedValue is not null)
            overrides[prefix + nameof(IdentitySettings.PasswordRequireNonAlphanumeric)] = correctedValue;

        using var production = new TestingApiFactory("Production", overrides);
        var options = production.Services.GetRequiredService<IOptions<IdentityOptions>>().Value;

        Assert.Equal(expected, options.Password.RequireNonAlphanumeric);
    }

    [Fact]
    public void Startup_reports_missing_and_invalid_configuration_without_values()
    {
        const string invalidKey = "invalid-test-value";
        using var production = new TestingApiFactory("Production", new Dictionary<string, string?>
        {
            ["ConnectionStrings:SqlServer"] = "",
            ["SiteSettings:JwtSettings:SecretKey"] = "",
            ["SiteSettings:JwtSettings:EncryptKey"] = invalidKey
        });

        var error = Assert.Throws<OptionsValidationException>(() => _ = production.Services);
        Assert.Equal(new[]
        {
            string.Format(Diagnostics.SqlServerConfigurationInvalid, "ConnectionStrings:SqlServer"),
            Diagnostics.JwtSigningKeyInvalid,
            Diagnostics.JwtEncryptionKeyInvalid
        }, error.Failures);
        Assert.Contains("ConnectionStrings:SqlServer", error.Message);
        Assert.Contains("SiteSettings:JwtSettings:SecretKey", error.Message);
        Assert.Contains("SiteSettings:JwtSettings:EncryptKey", error.Message);
        Assert.DoesNotContain(invalidKey, error.ToString());
    }

    [Fact]
    public void Enabled_redis_with_no_connection_reports_localized_configuration_error()
    {
        using var host = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            ["SiteSettings:RedisSettings:IsEnabled"] = "true",
            ["SiteSettings:RedisSettings:Connection"] = null
        });

        var error = Assert.Throws<OptionsValidationException>(() => _ = host.Services);
        Assert.Equal(Diagnostics.RedisConfigurationInvalid, Assert.Single(error.Failures));
    }

    [Fact]
    public void Invalid_option_types_report_the_section_without_binder_details()
    {
        const string invalidValue = "private-invalid-option-value";
        using var production = new TestingApiFactory("Production", new Dictionary<string, string?>
        {
            ["SiteSettings:IdentitySettings:PasswordRequiredLength"] = invalidValue
        });

        var error = Assert.Throws<OptionsValidationException>(() => _ = production.Services);
        Assert.Equal(new[]
        {
            string.Format(Diagnostics.ConfigurationSectionInvalid, "SiteSettings:IdentitySettings"),
            Diagnostics.IdentityPasswordLengthInvalid
        }, error.Failures);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(invalidValue, error.ToString());
    }

    [Theory]
    [InlineData(0, 150)]
    [InlineData(-1, 150)]
    [InlineData(15, 0)]
    [InlineData(150, 149)]
    public void Permission_cache_rejects_invalid_retry_delays_at_startup(int minimum, int maximum)
    {
        using var host = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            ["SiteSettings:RedisSettings:IsEnabled"] = "true",
            ["SiteSettings:RedisSettings:Connection"] = "127.0.0.1:1",
            ["SiteSettings:PermissionCache:IsEnabled"] = "true",
            ["SiteSettings:PermissionCache:MinRetryDelayMilliseconds"] = minimum.ToString(),
            ["SiteSettings:PermissionCache:MaxRetryDelayMilliseconds"] = maximum.ToString()
        });

        var error = Assert.Throws<OptionsValidationException>(() => _ = host.Services);
        Assert.Equal(Diagnostics.PermissionCacheRetryDelaysInvalid, Assert.Single(error.Failures));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(61)]
    public void Permission_cache_rejects_ttl_outside_the_supported_range(int ttl)
    {
        using var host = new TestingApiFactory("Testing", new Dictionary<string, string?>
        {
            ["SiteSettings:RedisSettings:IsEnabled"] = "true",
            ["SiteSettings:RedisSettings:Connection"] = "127.0.0.1:1",
            ["SiteSettings:PermissionCache:IsEnabled"] = "true",
            ["SiteSettings:PermissionCache:AbsoluteTtlSeconds"] = ttl.ToString()
        });

        var error = Assert.Throws<OptionsValidationException>(() => _ = host.Services);
        Assert.Equal(string.Format(Diagnostics.PermissionCacheTtlInvalid, 60), Assert.Single(error.Failures));
    }

    [Fact]
    public void Infrastructure_registers_the_internal_permission_reader_as_scoped()
    {
        var services = new ServiceCollection();
        services.AddInfrastructurePersistence(connectionString: null);

        var registration = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPermissionReader));
        var implementation = Assert.IsAssignableFrom<Type>(registration.ImplementationType);
        Assert.Equal("Infrastructure.Permissions.PermissionReader", implementation.FullName);
        Assert.True(implementation.IsNotPublic);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
    }

    [Fact]
    public void Resolves_permission_reader_once_per_scope()
    {
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();

        var reader = firstScope.ServiceProvider.GetRequiredService<IPermissionReader>();
        Assert.Equal("Infrastructure.Permissions.PermissionReader", reader.GetType().FullName);
        Assert.Same(reader, firstScope.ServiceProvider.GetRequiredService<IPermissionReader>());
        Assert.NotSame(reader, secondScope.ServiceProvider.GetRequiredService<IPermissionReader>());
        Assert.Single(firstScope.ServiceProvider.GetServices<IPermissionReader>());
    }

    [Fact]
    public void Scans_the_internal_coupon_services_as_their_intended_contracts()
    {
        Assert.IsType<Autofac.Extensions.DependencyInjection.AutofacServiceProvider>(_factory.Services);
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        var repository = Assert.Single(first.GetServices<IDiscountCouponRepository>());
        Assert.IsAssignableFrom<IScopedService>(repository);
        Assert.True(repository.GetType().IsNotPublic);
        Assert.Same(repository, first.GetRequiredService<IDiscountCouponRepository>());
        Assert.NotSame(repository, Assert.Single(second.GetServices<IDiscountCouponRepository>()));

        var reader = Assert.Single(first.GetServices<IDiscountCouponSummaryReader>());
        Assert.IsAssignableFrom<ITransientService>(reader);
        Assert.True(reader.GetType().IsNotPublic);
        Assert.NotSame(reader, first.GetRequiredService<IDiscountCouponSummaryReader>());
        Assert.NotSame(reader, Assert.Single(second.GetServices<IDiscountCouponSummaryReader>()));

        Assert.Null(typeof(ApplicationDbContext).Assembly
            .GetType("Infrastructure.Persistence.Readers.DiscountCouponSummaryRow"));
        Assert.Null(first.GetService<Repository<DiscountCoupon>>());
        Assert.Null(first.GetService<RoleDataInitializer>());
        Assert.Null(first.GetService<UserDataInitializer>());
        Assert.Null(first.GetService(repository.GetType()));
        Assert.Null(first.GetService(reader.GetType()));
        Assert.Empty(first.GetServices<IScopedService>());
        Assert.Empty(first.GetServices<ITransientService>());
    }

    [Theory]
    [InlineData(typeof(ITokenIssuer))]
    [InlineData(typeof(ICurrentUser))]
    public void Resolves_one_instance_of_each_scoped_service_per_scope(Type contract)
    {
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        var instance = Assert.Single(first.GetServices(contract));
        Assert.Same(instance, first.GetRequiredService(contract));
        Assert.NotSame(instance, Assert.Single(second.GetServices(contract)));
        Assert.Null(first.GetService(instance!.GetType()));
    }

    [Fact]
    public async Task Permission_entry_points_read_current_claims_with_redis_disabled()
    {
        var userId = Guid.NewGuid();
        const string permission = "probe";
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var reader = new Mock<IPermissionReader>(MockBehavior.Strict);
        reader.SetupSequence(service => service.ReadAsync(userId, PermissionClaim.Type,
                It.Is<CancellationToken>(readToken => readToken.CanBeCanceled)))
            .ReturnsAsync([new ClaimDto { ClaimType = PermissionClaim.Type, ClaimValue = permission }])
            .ReturnsAsync([])
            .ReturnsAsync([new ClaimDto { ClaimType = PermissionClaim.Type, ClaimValue = permission }])
            .ReturnsAsync([]);
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IPermissionReader>(_ => reader.Object)));
        using var firstScope = factory.Services.CreateScope();
        using var secondScope = factory.Services.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        Assert.Null(first.GetService<IEffectivePermissionCache>());
        var legacy = Assert.Single(first.GetServices<LegacyPermissionLookup>());
        var application = Assert.Single(first.GetServices<IRequestPermissionLookup>());
        Assert.Same(legacy, first.GetRequiredService<LegacyPermissionLookup>());
        Assert.Same(application, Assert.Single(first.GetServices<RequestPermissionLookup>()));
        Assert.NotSame(legacy, Assert.Single(second.GetServices<LegacyPermissionLookup>()));
        Assert.NotSame(application, Assert.Single(second.GetServices<IRequestPermissionLookup>()));

        var loaded = await legacy.GetAsync(userId, PermissionClaim.Type, true, token);
        Assert.Equal(permission, Assert.Single(Assert.IsType<PermissionSnapshot>(loaded).Values));
        Assert.False(await application.HasPermissionAsync(userId, permission, true, token));
        Assert.True(await application.HasPermissionAsync(userId, permission, false, token));
        var bypassed = await legacy.GetAsync(userId, PermissionClaim.Type, false, token);
        Assert.Empty(Assert.IsType<PermissionSnapshot>(bypassed).Values);
        reader.Verify(service => service.ReadAsync(userId, PermissionClaim.Type,
            It.Is<CancellationToken>(readToken => readToken.CanBeCanceled)), Times.Exactly(4));
    }

    [Fact]
    public void Resolves_one_domain_event_publisher_per_scope()
    {
        using var scope = _factory.Services.CreateScope();
        using var otherScope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var publisher = Assert.Single(services.GetServices<IDomainEventPublisher>());

        Assert.Same(publisher, services.GetRequiredService<IDomainEventPublisher>());
        Assert.NotSame(publisher, otherScope.ServiceProvider.GetRequiredService<IDomainEventPublisher>());
        Assert.Null(services.GetService(publisher.GetType()));
    }

    [Fact]
    public void Explicit_identity_aliases_and_unit_of_work_share_their_scoped_instances()
    {
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        var accounts = Assert.Single(first.GetServices<IAccountRegistration>());
        Assert.Same(accounts, Assert.Single(first.GetServices<IAccountSessions>()));
        Assert.Same(accounts, Assert.Single(first.GetServices<IAccountPasswords>()));
        Assert.Same(accounts, first.GetRequiredService(accounts.GetType()));
        Assert.NotSame(accounts, second.GetRequiredService<IAccountRegistration>());

        var context = Assert.Single(first.GetServices<ApplicationDbContext>());
        Assert.Same(context, first.GetRequiredService<ApplicationDbContext>());
        Assert.Same(context, Assert.Single(first.GetServices<IUnitOfWork>()));
        var secondContext = Assert.Single(second.GetServices<ApplicationDbContext>());
        Assert.NotSame(context, secondContext);
        Assert.Same(secondContext, Assert.Single(second.GetServices<IUnitOfWork>()));
    }

    [Fact]
    public async Task Password_change_event_invokes_the_discovered_handler_once()
    {
        var logger = new Mock<ILogger<UserPasswordChangedEventHandler>>();
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton(logger.Object)));
        using var scope = factory.Services.CreateScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IDomainEventPublisher>();
        var domainEvent = new UserPasswordChangedEvent(FullName.Default, emailAddress: null);

        await publisher.PublishAsync(domainEvent, CancellationToken.None);

        Assert.Single(logger.Invocations, invocation => invocation.Method.Name == nameof(ILogger.Log));
    }

    [Fact]
    public void Resolves_account_handlers_from_the_real_container()
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;

        Assert.Single(services.GetServices<ICommandHandler<RegisterUserCommand>>());
        Assert.Single(services.GetServices<ICommandHandler<LoginCommand, TokenDto>>());
        Assert.Single(services.GetServices<ICommandHandler<ChangePasswordCommand>>());
        Assert.Single(services.GetServices<ICommandHandler<RefreshTokenCommand, TokenDto>>());
        Assert.Single(services.GetServices<ICommandHandler<RevokeTokenCommand>>());
        Assert.Single(services.GetServices<IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>>());
        Assert.Single(services.GetServices<ICommandHandler<CreateDiscountCouponCommand, CreatedDiscountCoupon>>());
        Assert.Single(services.GetServices<IQueryHandler<GetDiscountCouponSummaryQuery, DiscountCouponSummary?>>());
        Assert.IsType<UserPasswordChangedEventHandler>(Assert.Single(
            services.GetServices<IDomainEventHandler<UserPasswordChangedEvent>>()));
    }

    [Fact]
    public void Rejects_duplicate_request_handlers_during_registration()
    {
        var services = new ServiceCollection();
        services.AddTransient<ICommandHandler<LoginCommand, TokenDto>, LoginCommandHandler>();

        var exception = Assert.Throws<InvalidOperationException>(services.AddApplication);

        Assert.Equal(string.Format(Diagnostics.DuplicateRequestHandler, typeof(LoginCommand).FullName),
            exception.Message);
    }

    [Fact]
    public async Task Permission_query_without_a_validator_forwards_the_request_and_token()
    {
        var query = new GetClaimsByTypeQuery { UserId = Guid.NewGuid(), Type = PermissionClaim.Type };
        using var cancellation = new CancellationTokenSource();
        var claims = new List<ClaimDto>();
        var reader = new Mock<IPermissionReader>(MockBehavior.Strict);
        reader.Setup(service => service.ReadAsync(query.UserId, query.Type, cancellation.Token))
            .ReturnsAsync(claims);
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped(_ => reader.Object)));
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        Assert.Empty(services.GetServices<IValidator<GetClaimsByTypeQuery>>());
        var handler = services.GetRequiredService<IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>>();

        var result = await handler.Handle(query, cancellation.Token);

        Assert.Same(claims, result.Data);
        reader.Verify(service => service.ReadAsync(query.UserId, query.Type, cancellation.Token), Times.Once);
    }

    [Fact]
    public void Resolves_one_scoped_registration_validator()
    {
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        var validator = Assert.IsType<RegisterUserValidator>(
            Assert.Single(first.GetServices<IValidator<RegisterUserCommand>>()));
        Assert.Same(validator, first.GetRequiredService<IValidator<RegisterUserCommand>>());
        Assert.NotSame(validator, second.GetRequiredService<IValidator<RegisterUserCommand>>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Registration_validates_once_and_only_dispatches_a_valid_command(bool usernameTaken)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string username = "Step15Probe";
        const string password = "DisposableTest_1";
        var accounts = new Mock<IAccountRegistration>(MockBehavior.Strict);
        accounts.Setup(service => service.IsUsernameTakenAsync(username)).ReturnsAsync(usernameTaken);
        accounts.Setup(service => service.RegisterAsync(It.IsAny<User>(), password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FluentResult());

        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IAccountRegistration>(_ => accounts.Object)));
        using var scope = factory.Services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<RegisterUserCommand>>();
        var command = new RegisterUserCommand
        {
            UserName = username,
            Password = password,
            ConfirmPassword = password,
            Email = "step15@example.test",
            PhoneNumber = "09120000000",
            FirstName = "Test",
            LastName = "User",
            Gender = 1,
            BirthDate = new DateTime(1995, 1, 2)
        };

        if (usernameTaken)
            await Assert.ThrowsAsync<MultiplyMessageException>(() => handler.Handle(command, cancellationToken: cancellationToken));
        else
            Assert.True((await handler.Handle(command, cancellationToken: cancellationToken)).IsSuccess);

        accounts.Verify(service => service.IsUsernameTakenAsync(username), Times.Once);
        accounts.Verify(service => service.RegisterAsync(It.IsAny<User>(), password, It.IsAny<CancellationToken>()),
            usernameTaken ? Times.Never() : Times.Once());
    }
}
