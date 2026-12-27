# Step 13F aggregate repositories

1. Define an interface for the aggregate in `Application/Abstractions/Persistence` that extends `IRepository<TAggregate>`. Inject this dedicated interface into application handlers. Add aggregate-specific methods when a use case needs them.
2. Implement the interface under `Infrastructure/Persistence/Repositories` using the aggregate's EF mapping and the scoped `ApplicationDbContext`. The coupon implementation wraps the lookup and add operations from the existing `Infrastructure.Core.Repository<TEntity>` sample.
3. Register the dedicated interface and implementation with `AddScoped` in `AddInfrastructurePersistence`.
4. Create aggregates using their domain factory and stage new instances with `AddAsync`. Load an existing aggregate with `FindByIdAsync`, handle a missing ID, and apply changes through its domain methods. The EF implementation tracks the loaded aggregate in the same scope. The caller owns the save and transaction boundary. Both repository operations accept the caller's cancellation token.

The coupon integration tests apply the existing migrations to a fresh database per test. They exercise historical dates, missing IDs, and the visibility of inserts and updates before and after the caller saves. Set `COUPON_TEST_SQL` to a disposable SQL Server connection string with database creation and removal rights before running the tests.

```powershell
dotnet test tests/Api.IntegrationTests -c Release --filter FullyQualifiedName~DiscountCouponPersistenceTests
```
