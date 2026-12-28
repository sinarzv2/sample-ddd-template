# Mapster read projections

`GetDiscountCouponSummaryQuery` reads one stored coupon by ID through
`IDiscountCouponSummaryReader`. Its Application DTO has a `Guid Id`,
an `int DiscountPercent`, and the stored dates as `DateTime ValidDateFrom` and
`DateTime ValidDateTo`. A missing ID returns a successful result with null data. Expired
coupons remain readable. The query is available through MediatR and adds no HTTP route.

`AddInfrastructurePersistence` registers a shared, isolated `TypeAdapterConfig`
and a scoped `IMapper`. `InfrastructureMappings` registers the mapping from
`DiscountCouponSummaryRow` to `DiscountCouponSummary` and compiles both mapping
and projection expressions. Keep registrations in that configuration before
compilation and treat the config resolved from DI as read-only.

The reader starts with a composable SQL query over the four stored scalar
columns. The aggregate's EF value converters serve the repository and its domain
rehydration rules. The read query uses the stored scalar values directly, so
keep table and column names aligned with migrations. EF composes the ID predicate
and Mapster projection before execution. Domain factories and explicit identity,
token and permission mappings serve their existing paths.

## Extension example

For a future read case that needs just the ID and percentage, define an
Application DTO with `Guid Id` and `int DiscountPercent` init properties.
Register its projection in `InfrastructureMappings.Create` before compilation.

```csharp
config.NewConfig<DiscountCouponSummaryRow, CouponDiscountDto>()
    .Map(dto => dto.Id, row => row.Id)
    .Map(dto => dto.DiscountPercent, row => row.DiscountPercent);
```

In the new reader, apply `ProjectToType<CouponDiscountDto>(mapping)` to the
filtered `IQueryable<DiscountCouponSummaryRow>` before its async terminal
operation. Verify the resulting SQL and result columns on SQL Server for each
new projection.

## Verification

Set `COUPON_TEST_SQL` to a disposable SQL Server connection string whose login
can create and drop test databases, then run:

```powershell
dotnet test tests/Api.IntegrationTests -c Release --filter FullyQualifiedName~DiscountCouponPersistenceTests
```

The summary test verifies historical dates, missing IDs, the selected columns,
the parameterized server-side predicate, a single SQL read per lookup, and an
empty change tracker.
