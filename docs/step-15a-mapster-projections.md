# Mapster read projections

`GetDiscountCouponSummaryQuery` reads one stored coupon by ID through
`IDiscountCouponSummaryReader`. Its Application DTO has a `Guid Id`,
an `int DiscountPercent`, and the stored dates as `DateTime ValidDateFrom` and
`DateTime ValidDateTo`. A missing ID returns a successful result with null data. Expired
coupons remain readable. The query is available through its typed handler and adds no HTTP route.

`AddInfrastructurePersistence` registers a shared, isolated `TypeAdapterConfig`
and a scoped `IMapper`. `InfrastructureMappings` registers the mapping from
`DiscountCoupon` to `DiscountCouponSummary`. It maps the ID explicitly and
unwraps the percentage and date value objects. Both explicit mapping and
destination-member checks are enabled. Register mappings before compiling the
mapping and projection expressions and treat the config resolved from DI as
read-only.

The reader starts with `context.DiscountCoupons.AsNoTracking()`, filters by ID,
applies Mapster's `ProjectToType<DiscountCouponSummary>(mapping)`, and executes
`SingleOrDefaultAsync(cancellationToken)`. EF Core generates one SQL Server
query with a parameterized ID predicate and four result columns. The
projection reads those columns without materializing a coupon aggregate.

The EF value converters reject a stored percentage outside the allowed range
or a date with a time component. The summary query propagates those failures.
The existing API exception middleware logs such failures and writes a generic
HTTP 500 error envelope when a query is invoked from an API request. Date
ordering is an aggregate rehydration rule. The summary returns the stored dates
even when they are reversed.

## Extension example

For a future read case that needs just the ID and percentage, define an
Application DTO with `Guid Id` and `int DiscountPercent` init properties.
Register its projection in `InfrastructureMappings.Create` before compilation.

```csharp
config.NewConfig<DiscountCoupon, CouponDiscountDto>()
    .Map(dto => dto.Id, coupon => coupon.Id)
    .Map(dto => dto.DiscountPercent, coupon => coupon.DiscountPercent.Value);
```

In the new reader, apply `ProjectToType<CouponDiscountDto>(mapping)` to the
filtered `IQueryable<DiscountCoupon>` before its async terminal
operation. Verify the resulting SQL and result columns on SQL Server for each
new projection.

## Verification

Set `COUPON_TEST_SQL` to a disposable SQL Server connection string whose login
can create and drop test databases, then run:

```powershell
dotnet test tests/Api.IntegrationTests -c Release --filter FullyQualifiedName~DiscountCouponPersistenceTests
```

The SQL Server tests verify historical dates, missing IDs, cancellation,
invalid stored values, and the generic error envelope at the middleware
boundary. The SQL interceptor checks for one command per completed lookup,
one ID parameter, exactly four result columns, and zero joins. The tests also
check the change tracker. An architecture test checks production query source
for handwritten SQL.
