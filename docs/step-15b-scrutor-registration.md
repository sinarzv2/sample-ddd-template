# Infrastructure service registration

Manage the Scrutor version in `Directory.Packages.props` and reference it from
Infrastructure. Autofac builds the API container from the resulting service
collection. Application keeps its existing MediatR handler and FluentValidation
validator discovery.

| Contract | Implementation | Lifetime |
| --- | --- | --- |
| `IDiscountCouponRepository` | `DiscountCouponRepository` | Scoped via `IScopedService` |
| `IDiscountCouponSummaryReader` | `DiscountCouponSummaryReader` | Transient via `ITransientService` |

Both implementations are internal. The reader is created on each resolution
inside a request scope and uses that scope's `ApplicationDbContext`. The
repository and `IUnitOfWork` use the same context in that scope.

For each new service that fits this pattern, select its assembly explicitly
using a known type. Add the lifetime marker to the concrete class and explicitly
include that class in the scan. Use `publicOnly: false` for deliberately included
internal implementations. Map each class to its service contract with `As<T>()`.
Keep markers, implementation types, generic persistence helpers, projection
rows, seeders, validators, and handlers outside those mappings.

Use explicit registrations for DbContext, the `IUnitOfWork` alias, Identity
aliases, Redis clients and connection multiplexers, hosted workers,
interceptors, and services that need factories, configuration, or shared
instance ownership. The three account contracts resolve the same
`IdentityAccounts` instance within a scope.

Cover each scanned contract in the real API host. Verify one registration, its
expected lifetime, and the absence of unintended registrations. Run the
integration tests in Release with disposable services for database and Redis
cases.
