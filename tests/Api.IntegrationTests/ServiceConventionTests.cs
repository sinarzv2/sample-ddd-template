using System.Reflection;
using System.Reflection.Emit;
using Api.Extensions;
using Application;
using Application.Abstractions;
using Application.Accounts.GetClaims;
using Application.Messaging;
using Domain.Aggregates.Identity.Events;
using FluentValidation;
using Infrastructure;
using Infrastructure.Configuration;
using Infrastructure.Permissions;
using Infrastructure.Registration;
using Infrastructure.Seeding;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Scrutor;
using SharedKernel.Results;
using Xunit;

namespace Api.IntegrationTests;

public sealed class ServiceConventionTests
{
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
        AddClass(fixture, "NewService", typeof(INewService), typeof(IScopedService), typeof(ITransientService));

        var error = Assert.Throws<InvalidOperationException>(() =>
            Infrastructure.DependencyInjection.AddPersistenceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Contains("exactly one registration marker", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_missing_or_ambiguous_matching_interfaces(bool ambiguous)
    {
        var fixture = CreateFixture();
        if (ambiguous)
            AddClass(fixture, "NewService", typeof(INewService), typeof(OtherContracts.INewService), typeof(IScopedService));
        else
            AddClass(fixture, "NonmatchingName", typeof(INewService), typeof(IScopedService));

        var error = Assert.Throws<InvalidOperationException>(() =>
            Infrastructure.DependencyInjection.AddPersistenceConventions(new ServiceCollection(), fixture.Assembly));

        Assert.Contains("exactly one non-marker interface", error.Message);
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

    [Fact]
    public void Composes_provisioning_without_http_request_handlers_or_optional_redis()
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
            descriptor.ServiceType == typeof(Infrastructure.Permissions.RequestPermissionLookup));

        services.AddInfrastructurePermissionCache(new PermissionCacheSettings(), null, Mock.Of<IHostEnvironment>());
        services.AddInfrastructureIdentity(new IdentitySettings());
        services.AddInfrastructureSeeding();

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider;
        Assert.Single(scoped.GetServices<ICurrentUser>());
        Assert.Single(scoped.GetServices<IDomainEventPublisher>());
        Assert.Single(scoped.GetServices<INotificationHandler<DomainEventNotification<UserPasswordChangedEvent>>>());
        Assert.Single(scoped.GetServices<RoleDataInitializer>());
        Assert.Single(scoped.GetServices<UserDataInitializer>());
        Assert.Single(scoped.GetServices<Infrastructure.Permissions.RequestPermissionLookup>());
        Assert.Empty(scoped.GetServices<IRequestPermissionLookup>());
        Assert.Empty(scoped.GetServices<IRequestHandler<GetClaimsByTypeQuery, FluentResult<List<ClaimDto>>>>());
        Assert.Empty(scoped.GetServices<IValidator<GetClaimsByTypeQuery>>());
        Assert.Empty(scoped.GetServices<IEffectivePermissionCache>());
        Assert.Empty(scoped.GetServices<PermissionChangeInterceptor>());
        Assert.Empty(scoped.GetServices<PermissionCommitInterceptor>());
    }

    private static ModuleBuilder CreateFixture() => AssemblyBuilder
        .DefineDynamicAssembly(new AssemblyName("ServiceConventionFixture"), AssemblyBuilderAccess.Run)
        .DefineDynamicModule("Services");

    private static Type AddClass(ModuleBuilder fixture, string name, params Type[] interfaces) =>
        fixture.DefineType(name, TypeAttributes.NotPublic | TypeAttributes.Sealed, typeof(object), interfaces)
            .CreateType();

    public interface INewService;
    public interface IUnmarkedService;

    public static class OtherContracts
    {
        public interface INewService;
    }
}
