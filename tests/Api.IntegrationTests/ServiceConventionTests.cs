using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using Api.Extensions;
using Autofac.Extensions.DependencyInjection;
using Application;
using Application.Abstractions;
using Application.Abstractions.Messaging;
using Application.Accounts.Register;
using Application.Accounts.GetClaims;
using Application.Messaging;
using Application.Registration;
using Common.Resources.Messages;
using Domain.Aggregates.Identity.Events;
using FluentValidation;
using Infrastructure;
using Infrastructure.Configuration;
using Infrastructure.Permissions;
using Infrastructure.Persistence;
using Infrastructure.Registration;
using Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Scrutor;
using Xunit;
using ApplicationRegistration = Application.DependencyInjection;

namespace Api.IntegrationTests;

public sealed class ServiceConventionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discovers_an_internal_application_alias_and_keeps_regular_services_interface_only(bool useAutofac)
    {
        var fixture = CreateApplicationFixture();
        var implementation = AddClass(fixture, "NewService", typeof(INewService), typeof(IUnmarkedService),
            typeof(IApplicationSelfAndInterfaceScopedService));
        var interfaceOnly = AddClass(fixture, "InterfaceOnlyService", typeof(IInterfaceOnlyService),
            typeof(IUnmarkedService), typeof(IApplicationScopedService));
        var services = new ServiceCollection();

        ApplicationRegistration.AddServiceConventions(services, fixture.Assembly);

        Assert.True(implementation.IsNotPublic);
        Assert.Equal(3, services.Count);
        Assert.All(services, descriptor => Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime));
        Assert.Equal(implementation, Assert.Single(services, entry => entry.ServiceType == implementation)
            .ImplementationType);
        Assert.NotNull(Assert.Single(services, entry => entry.ServiceType == typeof(INewService))
            .ImplementationFactory);
        Assert.Equal(interfaceOnly, Assert.Single(services, entry => entry.ServiceType == typeof(IInterfaceOnlyService))
            .ImplementationType);

        var factory = new AutofacServiceProviderFactory();
        var provider = useAutofac
            ? factory.CreateServiceProvider(factory.CreateBuilder(services))
            : services.BuildServiceProvider(validateScopes: true);
        using var providerLifetime = (IDisposable)provider;
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var firstAlias = Assert.Single(first.ServiceProvider.GetServices<INewService>());
        var secondAlias = Assert.Single(second.ServiceProvider.GetServices<INewService>());
        Assert.Same(firstAlias, first.ServiceProvider.GetRequiredService(implementation));
        Assert.Same(firstAlias, first.ServiceProvider.GetRequiredService<INewService>());
        Assert.Same(secondAlias, second.ServiceProvider.GetRequiredService(implementation));
        Assert.NotSame(firstAlias, secondAlias);
        Assert.IsType(interfaceOnly, first.ServiceProvider.GetRequiredService<IInterfaceOnlyService>());
        Assert.Null(first.ServiceProvider.GetService(interfaceOnly));
        Assert.Empty(first.ServiceProvider.GetServices<IApplicationSelfAndInterfaceScopedService>());
        Assert.Empty(first.ServiceProvider.GetServices<IApplicationScopedService>());
        Assert.Empty(first.ServiceProvider.GetServices<IUnmarkedService>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_application_alias_services_with_conflicting_markers(bool useDomainEventsMarker)
    {
        var fixture = CreateApplicationFixture();
        var implementation = AddClass(fixture, "NewService", typeof(INewService),
            typeof(IApplicationSelfAndInterfaceScopedService),
            useDomainEventsMarker ? typeof(IDomainEventsScopedService) : typeof(IApplicationScopedService));

        var error = Assert.Throws<InvalidOperationException>(() =>
            ApplicationRegistration.AddServiceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Diagnostics.ServiceRequiresSingleMarker,
            implementation.FullName), error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_application_alias_services_with_missing_or_ambiguous_contracts(bool ambiguous)
    {
        var fixture = CreateApplicationFixture();
        var implementation = ambiguous
            ? AddClass(fixture, "NewService", typeof(INewService), typeof(OtherContracts.INewService),
                typeof(IApplicationSelfAndInterfaceScopedService))
            : AddClass(fixture, "NonmatchingName", typeof(INewService), typeof(IApplicationSelfAndInterfaceScopedService));

        var error = Assert.Throws<InvalidOperationException>(() =>
            ApplicationRegistration.AddServiceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Diagnostics.ServiceRequiresMatchingInterface,
            implementation.FullName, ambiguous ? "INewService" : "INonmatchingName"), error.Message);
    }

    [Fact]
    public void Rejects_open_generic_application_alias_services()
    {
        var fixture = CreateApplicationFixture();
        var builder = fixture.DefineType("OpenService`1", TypeAttributes.NotPublic | TypeAttributes.Sealed,
            typeof(object), [typeof(IApplicationSelfAndInterfaceScopedService)]);
        builder.DefineGenericParameters("T");
        var implementation = builder.CreateType();

        var error = Assert.Throws<InvalidOperationException>(() =>
            ApplicationRegistration.AddServiceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Diagnostics.ServiceRequiresClosedType,
            implementation.FullName), error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_duplicate_application_alias_contracts(bool useInterfaceOnlyMarker)
    {
        var fixture = CreateApplicationFixture();
        AddClass(fixture, "First.NewService", typeof(INewService), typeof(IApplicationSelfAndInterfaceScopedService));
        AddClass(fixture, "Second.NewService", typeof(INewService),
            useInterfaceOnlyMarker ? typeof(IApplicationScopedService) : typeof(IApplicationSelfAndInterfaceScopedService));

        Assert.Throws<DuplicateTypeRegistrationException>(() =>
            ApplicationRegistration.AddServiceConventions(new ServiceCollection(), fixture.Assembly));
    }

    [Fact]
    public void Discovers_a_new_internal_service_without_changing_the_scan()
    {
        var fixture = CreateFixture();
        var implementation = AddClass(fixture, "NewService", typeof(INewService), typeof(IScopedService),
            typeof(IUnmarkedService));
        AddClass(fixture, "UnmarkedService", typeof(IUnmarkedService));
        var services = new ServiceCollection();

        Infrastructure.DependencyInjection.AddPersistenceConventions(services, fixture.Assembly);

        var descriptor = Assert.Single(services);
        Assert.Equal(typeof(INewService), descriptor.ServiceType);
        Assert.Equal(implementation, descriptor.ImplementationType);
        Assert.True(implementation.IsNotPublic);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var instance = first.ServiceProvider.GetRequiredService<INewService>();
        Assert.Same(instance, first.ServiceProvider.GetRequiredService<INewService>());
        Assert.NotSame(instance, second.ServiceProvider.GetRequiredService<INewService>());
    }

    [Fact]
    public void Rejects_conflicting_lifetime_markers()
    {
        var fixture = CreateFixture();
        var implementation = AddClass(fixture, "Fixtures.NewService", typeof(INewService), typeof(IScopedService),
            typeof(ITransientService));

        var error = Assert.Throws<InvalidOperationException>(() =>
            Infrastructure.DependencyInjection.AddPersistenceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Diagnostics.ServiceRequiresSingleMarker,
            implementation.FullName), error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_missing_or_ambiguous_matching_interfaces(bool ambiguous)
    {
        var fixture = CreateFixture();
        var implementation = ambiguous
            ? AddClass(fixture, "Fixtures.NewService", typeof(INewService), typeof(OtherContracts.INewService),
                typeof(IScopedService))
            : AddClass(fixture, "Fixtures.NonmatchingName", typeof(INewService), typeof(IScopedService));

        var error = Assert.Throws<InvalidOperationException>(() =>
            Infrastructure.DependencyInjection.AddPersistenceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Diagnostics.ServiceRequiresMatchingInterface,
            implementation.FullName, ambiguous ? "INewService" : "INonmatchingName"), error.Message);
    }

    [Theory]
    [InlineData("fa-IR", "")]
    [InlineData("en-US", "en")]
    public void Rejects_open_generics_with_the_resource_for_the_ui_culture(string uiCulture, string resourceCulture)
    {
        var fixture = CreateFixture();
        var builder = fixture.DefineType("Fixtures.OpenService`1", TypeAttributes.NotPublic | TypeAttributes.Sealed,
            typeof(object), [typeof(IScopedService)]);
        builder.DefineGenericParameters("T");
        var implementation = builder.CreateType();
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
            var expectedResourceSet = Diagnostics.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(resourceCulture),
                createIfNotExists: true, tryParents: false);
            Assert.NotNull(expectedResourceSet);
            var template = expectedResourceSet.GetString(nameof(Diagnostics.ServiceRequiresClosedType));
            Assert.NotNull(template);

            var error = Assert.Throws<InvalidOperationException>(() =>
                Infrastructure.DependencyInjection.AddPersistenceConventions(new ServiceCollection(), fixture.Assembly));

            Assert.Equal(string.Format(CultureInfo.CurrentCulture, template, implementation.FullName), error.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_duplicate_contracts_within_or_across_lifetime_selections(bool differentLifetimes)
    {
        var fixture = CreateFixture();
        AddClass(fixture, "First.NewService", typeof(INewService), typeof(IScopedService));
        AddClass(fixture, "Second.NewService", typeof(INewService),
            differentLifetimes ? typeof(ITransientService) : typeof(IScopedService));

        Assert.Throws<DuplicateTypeRegistrationException>(() =>
            Infrastructure.DependencyInjection.AddPersistenceConventions(new ServiceCollection(), fixture.Assembly));
    }

    [Fact]
    public void Rejects_a_conflicting_explicit_registration()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => Mock.Of<IPermissionReader>());

        Assert.Throws<DuplicateTypeRegistrationException>(() => services.AddInfrastructurePersistence(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Composes_provisioning_without_http_request_handlers_or_optional_redis(bool enableRedis)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructurePersistence(null);
        services.AddApiCurrentUser();
        services.AddApplicationDomainEvents();

        Assert.DoesNotContain(services, descriptor =>
            descriptor.ServiceType == typeof(RoleDataInitializer) ||
            descriptor.ServiceType == typeof(UserDataInitializer) ||
            descriptor.ServiceType == typeof(ITokenIssuer) ||
            descriptor.ServiceType == typeof(IEffectivePermissionCache));
        AssertNoPermissionLookups(services);

        var redis = enableRedis ? new RedisSettings { Connection = "127.0.0.1:1" } : null;
        var environment = Mock.Of<IHostEnvironment>(host => host.ApplicationName == "Api" &&
            host.EnvironmentName == "Testing");
        services.AddInfrastructurePermissionCache(new PermissionCacheSettings { IsEnabled = enableRedis }, redis, environment);
        services.AddInfrastructureIdentity(new IdentitySettings());
        services.AddInfrastructureSeeding();
        AssertNoPermissionLookups(services);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var scoped = scope.ServiceProvider;
        Assert.Single(scoped.GetServices<ICurrentUser>());
        Assert.Single(scoped.GetServices<IDomainEventPublisher>());
        Assert.Single(scoped.GetServices<IDomainEventHandler<UserPasswordChangedEvent>>());
        Assert.Single(scoped.GetServices<RoleDataInitializer>());
        Assert.Single(scoped.GetServices<UserDataInitializer>());
        Assert.Empty(scoped.GetServices<Infrastructure.Permissions.RequestPermissionLookup>());
        Assert.Empty(scoped.GetServices<IRequestPermissionLookup>());
        Type[] requestHandlerContracts =
            [typeof(ICommandHandler<>), typeof(ICommandHandler<,>), typeof(IQueryHandler<>), typeof(IQueryHandler<,>)];
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.IsGenericType &&
            requestHandlerContracts.Contains(descriptor.ServiceType.GetGenericTypeDefinition()));
        Assert.Empty(scoped.GetServices<IValidator<RegisterUserCommand>>());
        var interceptors = scoped.GetRequiredService<DbContextOptions<ApplicationDbContext>>()
            .FindExtension<CoreOptionsExtension>()?.Interceptors;
        if (enableRedis)
        {
            Assert.Same(scoped.GetRequiredService<RedisPermissionCache>(),
                Assert.Single(scoped.GetServices<IEffectivePermissionCache>()));
            Assert.Collection(Assert.IsAssignableFrom<IEnumerable<IInterceptor>>(interceptors),
                changes => Assert.Same(Assert.Single(scoped.GetServices<PermissionChangeInterceptor>()), changes),
                commit => Assert.Same(Assert.Single(scoped.GetServices<PermissionCommitInterceptor>()), commit));
        }
        else
        {
            Assert.Empty(scoped.GetServices<IEffectivePermissionCache>());
            Assert.Empty(scoped.GetServices<PermissionChangeInterceptor>());
            Assert.Empty(scoped.GetServices<PermissionCommitInterceptor>());
            Assert.Null(interceptors);
        }
    }

    private static void AssertNoPermissionLookups(IServiceCollection services) =>
        Assert.DoesNotContain(services, descriptor =>
            descriptor.ServiceType == typeof(Infrastructure.Permissions.RequestPermissionLookup) ||
            descriptor.ServiceType == typeof(Application.Accounts.GetClaims.RequestPermissionLookup) ||
            descriptor.ServiceType == typeof(IRequestPermissionLookup));

    private static ModuleBuilder CreateFixture() => AssemblyBuilder
        .DefineDynamicAssembly(new AssemblyName("ServiceConventionFixture"), AssemblyBuilderAccess.Run)
        .DefineDynamicModule("Services");

    // Use the test assembly's friend identity so fixtures can implement Application's internal markers.
    private static ModuleBuilder CreateApplicationFixture() => AssemblyBuilder
        .DefineDynamicAssembly(typeof(ServiceConventionTests).Assembly.GetName(), AssemblyBuilderAccess.Run)
        .DefineDynamicModule("ApplicationServices");

    private static Type AddClass(ModuleBuilder fixture, string name, params Type[] interfaces) =>
        fixture.DefineType(name, TypeAttributes.NotPublic | TypeAttributes.Sealed, typeof(object), interfaces)
            .CreateType();

    public interface INewService;
    public interface IInterfaceOnlyService;
    public interface IUnmarkedService;

    public static class OtherContracts
    {
        public interface INewService;
    }
}
