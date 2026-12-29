# Service registration with Scrutor

The Scrutor version is managed in `Directory.Packages.props`. Application,
Infrastructure, and Api each scan their own assembly. The API uses Autofac
to build its container from the service collection. The provisioning CLI
uses the default .NET container.

## Conventions and host boundaries

| Composition method | Opt-in and lifetime | Current registrations |
| --- | --- | --- |
| `AddInfrastructurePersistence` | `IScopedService` for scoped services and `ITransientService` for transient services | `IDiscountCouponRepository` and `IPermissionReader` are scoped. `IDiscountCouponSummaryReader` is transient. |
| `AddInfrastructureIdentity` | Scoped `IIdentityScopedService` | `ITokenIssuer` via the internal `TokenIssuer` JWT adapter, formerly `JwtService`. API and bootstrap opt into Identity. |
| `AddInfrastructureSeeding` | Scoped `ISeedingScopedService`, registered as self | `RoleDataInitializer` and `UserDataInitializer` are invoked by the bootstrap commands. |
| `AddInfrastructurePermissionLookup` | Scoped `IPermissionLookupScopedService`, registered as self | The API opts into the compatibility entry point `Infrastructure.Permissions.RequestPermissionLookup` whether Redis is enabled or disabled. |
| `AddInfrastructurePermissionCache` | Optional singleton cache and interceptors | The API and both bootstrap commands opt into Redis permission caching and commit-time invalidation when configured. |
| `AddApplication` | Scoped `IApplicationScopedService` | Application's `RequestPermissionLookup` is registered as self with a scoped `IRequestPermissionLookup` alias. |
| `AddApplication` or `AddApplicationDomainEvents` | Scoped `IDomainEventsScopedService` and transient closed `IDomainEventHandler<TEvent>` | `IDomainEventPublisher` resolves typed handlers from the current scope. The API uses full Application composition and the provisioning CLI uses domain events only. |
| `AddApiCurrentUser` | Scoped `IHttpScopedService` | `ICurrentUser` via the internal `CurrentUser` HTTP adapter, formerly `HttpCurrentUser`. The CLI uses the same adapter's fallback when there is no HTTP request. |

Both persistence selections explicitly scan the Infrastructure assembly with
`publicOnly: false`, use `AsMatchingInterface()`, and apply their lifetimes
independently. The repository and permission reader each resolve once per
scope. Each resolution of the summary reader creates a new reader that uses
the current scope's context.

For interface registration, put the implementation in the owning assembly,
implement exactly one marker for that layer, and use the `ServiceName` /
`IServiceName` naming convention. A marked implementation with a missing or
ambiguous name match fails during composition. Rename an internal
implementation to match its contract. Keep a deliberate nonmatching public
contract explicit when compatibility prevents renaming. The convention also
rejects conflicting markers, open generic implementations, and duplicate
service contracts. The matching-interface selections expose the matching
interface. Marker interfaces, extra interfaces, and unmarked types such as
the generic persistence helper `Repository<T>` stay outside the container.

## Factories and aliases

| Registration | Reason |
| --- | --- |
| `ApplicationDbContext` and `IUnitOfWork` | EF configures the SQL Server provider and installs the optional permission interceptors in order. The scoped alias resolves the same context used by repositories and readers. |
| `IdentityAccounts` and its three account interfaces | The scoped factories alias one instance so account operations share tracked records and the scope's context. |
| Application `RequestPermissionLookup` and `IRequestPermissionLookup` | Scrutor's filtered `AsSelfWithInterfaces` registration aliases the concrete scoped lookup. The legacy Infrastructure `GetAsync` forwards to that same instance, so it shares request-level cache entries with permission checks. Passing `allowCaching: false` on either entry point still reads current permissions directly. |
| ASP.NET Core Identity, JWT authentication, HTTP context accessor, MVC, versioning and Swagger | Framework setup controls options, stores, token providers, authentication schemes or pipeline behavior. The version-aware problem-details writer is inserted ahead of the default writers. |
| `SiteSettings`, permission authorization options and `PermissionAuthorizationFilter` | Host configuration supplies the options. MVC resolves the scoped filter through its explicit filter registration. |
| Mapster configuration and `IMapper` | The factory creates one infrastructure mapping configuration. The scoped `ServiceMapper` integrates it with the container. |
| Distributed cache, `RedisPermissionCache`, `IEffectivePermissionCache`, and the permission change and commit interceptors | Configuration selects the distributed cache provider. Permission caching constructs one optional Redis cache with the configured connection, prefix and TTL. Its singleton alias and interceptors preserve shared state and commit ordering. |
| Typed request handlers and FluentValidation | Application scans for closed command and query handlers, registers one transient handler per request, and applies one Scrutor validation decorator per contract. FluentValidation discovers scoped validators once. See [step 15J](step-15j-typed-cqrs.md). |
Domain event registration needs no DI factory or alias. Scrutor binds the publisher
by matching interface and exposes each handler only through its closed event
contracts. See [step 15K](step-15k-domain-events.md).

`--migrate`, `--bootstrap` and `--bootstrap-admin` compose Application
domain events only. All three omit both lookup entry points. Migration
uses persistence alone for database work. The bootstrap commands add the
optional permission interceptors so tracked permission changes, including
the admin role assignment, invalidate Redis after the transaction commits.

## Verification

`ServiceConventionTests` proves that a new internal implementation resolves
through the same persistence scan without a registration edit. It checks
invalid markers, missing or ambiguous names, duplicate contracts, unintended
registrations and the default container's CLI service boundaries, including
bootstrap's optional interceptors. `HostStartupTests` checks the Autofac API
host, including lookup behavior with Redis disabled. `PermissionCacheTests`
uses Redis to check both lookup entry points, cache bypass and scope isolation.

Run the full suite in Release against disposable SQL Server and Redis
instances. Use a SQL login with database creation and removal rights, and set
`COUPON_TEST_SQL`, `PERSISTENCE_TEST_SQL`, and `PERMISSION_TEST_SQL` to its
connection string. Set `PERMISSION_TEST_REDIS` and
`STEP6_TEST_REDIS_ENDPOINT` to the disposable Redis endpoint and set
`PERMISSION_TEST_REDIS_CONTAINER` to its Docker container name so the outage
test can stop and restart it. Then run `dotnet test -c Release`.
