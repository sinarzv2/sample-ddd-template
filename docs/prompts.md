# Sample DDD template implementation prompts

17G5A and the 17G6 dashboard passed verification. The single Compose file and Grafana 13.4.1 pin are implemented. 17G6B now enables discovery and Trace ID lookup. Service search works through observability/Find-GrafanaTrace.ps1 via the Grafana data source proxy. Keep the gate open until native Explore search returns the known trace. Retest all paths before removing the experimental toggle. Earlier prompts record their original scope. Preserve explicit API versions, localized HTTP 400 when missing and Asp.Versioning 10.2.2. [Dashboard verification](17G5A-17G6-verification.md) · [17G6A verification](17G6A-verification.md) · [17G6B verification](17G6B-verification.md) · [Current startup commands](../README.md#full-observability-with-jaeger)

## Execution order

- 13A through 13G: architecture, legacy tests, naming, DDD, repositories and unit of work.
- 14, 14A, 14B: .NET 11, Persian messages and uniform FluentResult API contracts.
- 15, 15A, 15B, 15C through 15K, 15K1, 16, 16A through 16E, 17: package upgrades, Mapster, Scrutor, Docker and Redis keys.
- 17A through 17G: Redis and required transactional outbox.
- 17G1 through 17G5 cover transaction safety, cache performance, OpenTelemetry, Prometheus and operations.
- 17G5A and 17G6 cover telemetry test isolation and optional Grafana dashboards.
- 17G6A consolidated Compose and pinned Grafana 13.4.1. Grafana Jaeger service search remains open.
- 17G6B reproduced the Grafana Jaeger search incompatibility. A stable, signed release with v3 search is still required for full Grafana compatibility.
- 17H through 17K: integration tests, published API E2E, zero warnings and line coverage gates.
- 18: project template and CI. Repeat the warning and full test gates on generated projects.

## 1. Capture the baseline

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 1 (Capture the baseline). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Read the solution, tests, Program.cs and the V1 controllers. Run existing tests unchanged. Add Application.Tests and Api.IntegrationTests using compatible dependencies. Isolate Testing from startup migration and seeding. Capture the route, binding, response status and JSON shape for all five Account actions. Test host startup and resolve the handlers and IUnitOfWork in a scope. Check whether Scrutor discovers the internal UnitOfWork class. Register it explicitly as scoped only if resolution fails.

Acceptance criteria
Keep all 175 original tests discoverable. Verify form login and the existing wrapped refresh response. Never connect tests to the user's LocalDB.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 2. Secure startup and provisioning

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 2 (Secure startup and provisioning). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Inspect Api/appsettings*.json, Program, ApplicationBuilderExtensions and Application/Common/DataInitializer. Remove committed JWT keys, Basic logging credentials and hardcoded admin credentials. Provide placeholders, local User Secrets instructions and deployment configuration keys. Validate required options at startup. Move migrations and bootstrap behind explicit commands. Seed roles before users asynchronously and idempotently. Admin creation requires explicit input and secure credentials. Document rotation of any previously used secrets and review of existing admin accounts.

Acceptance criteria
Normal production startup performs no DDL and creates no admin. Run bootstrap twice against a disposable database without duplicates. Missing keys produce useful errors without revealing values.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 2A. Provision local dependencies with Docker Compose

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 2A (Provision local dependencies with Docker Compose). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Create docker-compose.yml at the repository root for local development with Docker Desktop on Windows in Linux container mode. Keep the API running on the host. Read Api/appsettings*.json, the startup extensions and Serilog configuration first. Include SQL Server Developer and Redis by default. Put Elasticsearch behind an optional logging profile. Only add other services if the code actually uses them. Pin supported compatible image tags and verify them against the image documentation.
Use persistent bind mounts with long YAML syntax. Default the host root to D:\Docker\SampleTemplate and use forward slashes in Compose. Map these paths exactly:
- SQLSERVER_DATA_DIR (WSL ext4 under D:/Docker/SampleTemplate/wsl) -> /var/opt/mssql
- D:/Docker/SampleTemplate/redis -> /data
- D:/Docker/SampleTemplate/elasticsearch -> /usr/share/elasticsearch/data
Allow an override for CI and isolated tests. Document folder creation, drive access, container write permissions and how to diagnose mount failures. Never silently switch to named volumes or delete existing data. Enable Redis AOF persistence.
Bind published ports to localhost only, with configurable defaults 1433, 6379 and 9200. Add working authenticated readiness checks using tools available inside the selected images. Supply a secret-free .env.example, ignore .env and document SQL Server license acceptance. Require credentials without hardcoded defaults. Keep the default stack usable without Elasticsearch credentials. Avoid printing secrets in commands, logs or health checks.
Document how to configure ConnectionStrings__SqlServer, SiteSettings__RedisSettings__IsEnabled, Redis connection and credentials, and the optional Serilog sink for the host API. Ensure logging works when the profile is off. Include PowerShell commands for startup, health checks, explicit migrations, bootstrap and shutdown without data loss. Explain that Compose .env values must also be supplied separately to the host API.

Acceptance criteria
Validate both profiles using docker compose config --quiet with appropriate local settings. Use a disposable override directory to test startup, SQL SELECT 1, Redis PING and optional Elasticsearch health. Write synthetic data and verify it after container recreation. Check the actual mount sources. Do not touch the user's existing services or data. If Docker or the drive is unavailable, state exactly which checks remain unverified.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 3. Make HTTP errors and authentication consistent

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 3 (Make HTTP errors and authentication consistent). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Review AccountController, Filters, ServiceCollectionExtensions and CustomExceptionHandlerMiddleware. Require authorization on ChangePassword. Let a single challenge handler write the 401 body. Do not write a response in OnAuthenticationFailed. Provide a generic nonempty production message. Guard every exception path against an already started response. Replace unsafe Guid.Parse in the authorization filter. Define behavior for public endpoints receiving an invalid bearer header.

Acceptance criteria
Test protected endpoints with missing and invalid credentials (401), insufficient permissions (403), invalid input (400) and unexpected failures (500). Each completed error response has one valid JSON body and no production stack trace.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 4. Fix account lifecycle and password changes

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 4 (Fix account lifecycle and password changes). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Review AccountApplication/Commands, validators, User and Identity options. Enclose user creation and role assignment in one transaction. Enforce active status and lockout on login and refresh. Use Identity for failed sign-in tracking and password changes. Align password rules for registration and password change. Update the security stamp and emit the password change event exactly once on success.

Acceptance criteria
Test rollback on role assignment failure, denial for disabled or locked users, and rejection of the old password after a successful change.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 5. Protect refresh and revocation

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 5 (Protect refresh and revocation). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Inspect Login, RefreshToken and RevokeToken handlers, JwtService, UserConfig and RefreshToken. Keep the existing single-session policy. Bind refresh to a stable user ID. Use UTC expiration and store only a digest of a securely random token using standard libraries. Rotate tokens atomically with concurrency control. Remove duplicate generation in the factory and User constructor. Invalidate refresh on password change and revoke. Document migration of existing sessions and any required sign-in.

Acceptance criteria
Use two independent database contexts to show that exactly one simultaneous refresh succeeds. Reject reused, expired and revoked tokens. Verify no raw refresh token is stored. Test and document separately what happens to previously issued access tokens.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 6. Correct permission caching

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 6 (Correct permission caching). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Review GetClaimsByTypeQueryHandler, UserClaimRepository, CustomAuthorizeAttribute and AddDistributedCache. Remove indefinite permission caching in database mode. If caching is retained, invalidate on both role and user changes and set a finite TTL. Ensure the actual Redis connection uses the supplied password. Deny access if permission lookup fails.

Acceptance criteria
Test both UseTokenClaim modes and both Redis settings. With UseTokenClaim=false, removing a permission takes effect on the next request. Document the lifetime of permissions embedded in JWTs.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 6A. Add optional, measurable permission caching

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work only on permission caching in sample-ddd-template. Read CustomAuthorizeAttribute, GetClaimsByTypeQueryHandler, UserClaimRepository, the actual Identity mutation paths, AddDistributedCache and AccountLifecycleTests. Preserve existing behavior for UseTokenClaim=true and keep the default database mode strict. Do not change the HTTP contract.

Add opt-in Redis caching of effective permissions in database mode for explicitly selected low-risk actions such as WeatherForecast.Get. Keep Account.Revoke and unclassified sensitive actions on a fresh database check. Keep the existing query as fallback. Introduce a small Application abstraction, implement it in Infrastructure and wire it in Api. Use one effective permission set per user, keyed by application, environment, user ID, claim type and tenant if applicable. Deduplicate lookups within a request. Never cache bearer tokens. Use a short configurable absolute TTL (start with 30 seconds for evaluation), no sliding lifetime, and coalesce concurrent misses.

Invalidate after committed changes to user claims, role claims and role membership across API instances. Prevent stale in-flight reads from repopulating a revoked key using versioned keys or equivalent. For a role change a shared permission generation is acceptable initially. Include explicit handling for failed invalidation and out-of-band writes. Document the maximum stale window. If any change path lacks reliable notification, keep strict checks for actions requiring immediate revocation. Never grant from expired data. On cache errors query SQL and deny if SQL also fails. Do not weaken existing strict-mode tests.

Prove the result with a disposable Redis and SQL Server. Count permission queries separately from other SQL. After one warm-up, 100 sequential identical cacheable checks must issue zero further permission SQL queries while the entry is valid. Test grants, revocations, membership changes, two API instances, concurrent refill, cache expiry, Redis outage and an unavailable database. Verify sensitive actions bypass Redis. Compare measured SQL counts, hit rate and latency with caching off and on. Report actual results, unverified cases and changes in Persian. Do not commit or push.
```

## 7. Separate coupon creation from database rehydration

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 7 (Separate coupon creation from database rehydration). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Inspect ValidDateFrom, ValidDateTo, DiscountCouponConfig and DiscountCouponTest. Restore valid historical dates without applying creation-time rules. Supply a controllable business date to Create and Update. Keep the restriction on new past dates. Replace repeated DateTime.Now calls in tests with a fixed date.

Acceptance criteria
Read an active coupon starting yesterday and an expired coupon from SQL with their exact non-null dates. Reject new past dates and reversed ranges. Test today and equal bounds.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 8. Improve domain examples and tests

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 8 (Improve domain examples and tests). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Review Order, Item, Product, Entity and domain tests. Add a valid Order factory and compare duplicate products by stable ID. If examples have already moved to samples, apply the fixes there. Do not invent payment rules. Add behavior tests for Customer, Product, Order and User events. Remove brittle error index assumptions in UserTest unless ordering is contractual.

Acceptance criteria
Two objects with the same product ID cannot create duplicate items. Failed operations preserve state. Persian validation messages are tested independently of incidental order.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 9. Clarify persistence and event handling

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 9 (Clarify persistence and event handling). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Review Infrastructure/Core/Repository, UnitOfWork and ApplicationDbContext. In ApplicationDbContext.OnModelCreating replace AppDomain-wide assembly scanning with filtering mapped EF entity types by IEntity assignability. Test model creation and migration discovery. Remove Task.Run around synchronous tracking operations and update callers. Reflect nullable Find results. Unify save paths so auditing and events cannot be bypassed. Let DI dispose its scoped context. Snapshot events and define publication relative to commit, including handler failure behavior. Avoid adding an outbox solely for a logging handler.

Acceptance criteria
Test missing IDs, creation and update audits, failed saves, failed handlers and duplicate event prevention against disposable SQL Server. A post-commit failure must not cause duplicate writes.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 10. Isolate Application

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 10 (Isolate Application). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Define small use-case-driven interfaces in Application/Abstractions for current user, account management, token issuance and permission reads. Implement HttpContext access in Api. Move Identity adapters, JWT, cache implementations and seeding into Infrastructure. Remove JwtSecurityToken from TokenDto. Keep handlers dependent on abstractions. Register implementations through layer-specific extensions composed in Program. Move web and Redis references to the outer projects that implement those capabilities.

Acceptance criteria
Test handlers with fakes without HTTP or SQL. Application contains no UserManager, SignInManager, HttpContext or JWT implementation. Preserve V1 contracts.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 11. Remove EF from repository contracts

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 11 (Remove EF from repository contracts). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Map consumers of Domain/IRepository and Application/UnitOfWork. Define focused operations in Application/Abstractions. Keep DbSet, IQueryable, Attach, tracking and public repository save methods out of inner contracts. Implement persistence in Infrastructure. Keep the generic repository example in Infrastructure and preserve its test coverage. Move EF Core, SqlServer and Tools references to their actual consumers as dependencies allow.

Acceptance criteria
Inner contracts expose no DbSet or IQueryable. Test merged role and user claims and registration transactions against SQL Server.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 12. Separate Identity persistence from domain behavior

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 12 (Separate Identity persistence from domain behavior). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Move IdentityUser, IdentityRole and related framework types from Domain/Aggregates/Identity into Infrastructure/Identity persistence models. Keep business behavior and events framework-independent. Explicitly map IDs, FullName, Gender, birth date and session state. Adapt DbContext and configurations. Remove Identity.EntityFrameworkCore from Domain. Preserve migration history and check historical references.

Acceptance criteria
Test login and refresh on a fresh SQL database and a synthetic database upgraded from the previous schema. Review model differences for unintended table recreation or data loss.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 13. Enforce architecture and organize folders

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 13 (Enforce architecture and organize folders). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Move ICommand, IQuery and handler contracts from SeedWork to Application. Decouple IDomainEvent from MediatR through an adapter. Split Common by usage. Keep pure primitives in SharedKernel or a small independent library. Move SiteSettings and routes outward and MockHelper to tests if used. Preserve Persian resources and generated namespaces. Rename Extentions to Extensions, Persistance to Persistence and Cityconfig to CityConfig. Group commands, handlers and validators under Application/Accounts by Login, Register, Refresh, Revoke, ChangePassword and GetClaims. Make one logical move at a time.

Acceptance criteria
Add project and assembly dependency tests. Domain must have no EF, Identity, ASP.NET, MediatR or outer layer dependency. Application cannot depend on Api or Infrastructure. Controllers cannot use DbContext directly. Verify migration discovery, resources and API routes.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 13A. Close authorization and architecture gaps

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13A only. Inspect git status and relevant current code first. Preserve unrelated work.
Review CustomAuthorizeAttribute, RequestPermissionLookup, Application/Abstractions and ArchitectureTests. Keep the existing attribute syntax as metadata. Use a DI-created filter or policy handler and constructor injection. Move request-level permission orchestration behind a small application contract. Keep HTTP principal extraction in Api, cache and SQL adapters in Infrastructure. Pass a narrow API-owned configuration object for UseTokenClaim. Remove direct Infrastructure types and HttpContext.RequestServices from controllers and filters. Keep Infrastructure registration in the composition root. Preserve V1 HTTP statuses, token mode, fail-closed behavior, permission caching opt-in and fresh checks on sensitive actions in database mode.
Extend tests to forbid EF, ASP.NET Core, Identity, Redis and JWT implementation dependencies in Application and forbid Infrastructure in controllers and filters. Test the checks with a temporary violation and revert it. Preserve IScopedService, ITransientService and Repository<TEntity> for steps 13F and 15B. Do not remove or reintroduce packages or repositories as part of this step.

Acceptance criteria
All six existing architecture cases plus the new rules pass. Run API contracts, account lifecycle, permission cache and persistence tests against isolated Redis and SQL Server. Show the final dependency graph and any exceptions.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```


## 13B. Review legacy tests and establish a reliable baseline

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13B only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Inventory the existing domain, application, API contract, SQL Server, Redis and architecture suites. Start from commit 143d5b5 with 187 domain, 11 application and 80 API test cases. Record discovered, passed, failed and skipped cases separately. Inspect fixture isolation, private-constructor reflection, assertions, coverage gaps and culture/time dependence. In DateTest use fixed dates. In CityTest and DiscountCouponTest stop relying on error order unless contractual. Preserve exact Persian message coverage in dedicated tests. Exercise public factories and business behavior wherever possible. Add missing high-value negative and boundary cases, particularly Agent, Company and Feature. Do not paper over a behavioral defect by changing the expected result.

Acceptance criteria
Run twice with independent data, test date boundaries and cultures explicitly, compare coverage and explain changes to test discovery. Preserve the baseline behavior and report uncovered domain rules. External service tests must be marked unverified if skipped.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 13C. Standardize names without breaking consumers

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13C only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Review solution, projects, folders, namespaces, public types, DTOs, async methods, tests, configuration and resource names. Produce a small before/after rename list and apply justified renames. Check Domain.Test versus Domain.Tests, MultiplyMessageException, PasswordRequireNonAlphanumic and AuthorizationFaild. Use consistent test naming and the domain vocabulary. Preserve V1 routes, JSON property names, config binding for old keys, SQL table/column names, migration IDs, serialized events and cache keys. For a corrected config key support its legacy spelling with documented precedence. Regenerate resource designers from source resources and verify Persian strings. Update solution, project references, test paths, README, templates and CI.

Acceptance criteria
Verify build and discovery on a case-sensitive filesystem where available. Test both old and corrected configuration keys and unchanged V1 payloads. Check there is no unintended schema diff. Keep renames separate from business changes.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 13D. Audit DDD boundaries and correct aggregate behavior

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13D only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Read Domain/Aggregates and SeedWork. Document which types are aggregate roots, owned entities, value objects and external IDs. For each aggregate record its existing invariants and supported operations. Start with Customer.AssignToCompany: distinct Company objects with the same stable ID should not create duplicate relations. Write a failing test first, then fix using stable identity. Inspect Order, Item, Payment, Customer, Relation, Product and Feature for mutation outside the root, exposed backing lists and references that let one aggregate mutate another. Keep behavior on roots and protect collections. Favor IDs for independent lifecycles where justified. Do not impose new payment rules or restructure unrelated aggregates without evidence.

Acceptance criteria
Test duplicate IDs across different instances, rejected operations preserving state, allowed transitions and collection encapsulation. Document unresolved business rules. Confirm unchanged API and persistence contracts.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 13E. Review DDD value objects, identity and reconstruction

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13E only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Review Entity identity/equality, ValueObject equality and hashing, mutable static defaults and the creation versus rehydration paths. Review Feature.Parent nullability, BirthDate static range, User.Create with Guid.Empty, IdentityUserRecord.ToDomain and its unchecked use of FullName.Create(...).Data and BirthDate.Create(...).Data. Separate stored-data reconstruction from new-input policy where necessary. Reject inconsistent state explicitly with safe errors. Do not invent age limits, modify accepted birth years, or change identity generation without a documented business rule. Keep technical persistence and mapping dependencies outside Domain.

Acceptance criteria
Add tests for equal values and hashes, different aggregate types, transient IDs, valid historical data, invalid stored records and identity round trips. Run migration snapshot, login, refresh and domain event tests. Document any business decision still required.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 13F. Restore aggregate repositories with a real example

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13F only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Restore a minimal aggregate-root-only IRepository<TAggregate> contract in Application/Abstractions/Persistence and a focused IDiscountCouponRepository. Use the already mapped DiscountCoupon aggregate and its existing Create and Update rules. Adapt Infrastructure/Core/Repository<TEntity> or wrap its persistence mechanics in an EF implementation under Infrastructure/Persistence/Repositories. Preserve the existing generic repository example and tests. Expose only required operations such as FindByIdAsync and AddAsync, with cancellation and nullable lookup. Do not expose DbSet, IQueryable, tracking, Attach or SaveChanges in inner contracts. Keep IPermissionReader and existing Identity ports. Register the example explicitly until the Scrutor step.

Acceptance criteria
Prove add, lookup, missing ID, historical coupon loading and tracked update against disposable SQL Server. Check that repositories never independently commit. Keep architecture tests green. Document how a new aggregate gets a dedicated repository.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 13G. Restore IUnitOfWork without a second DbContext

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 13G only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Add Application/Abstractions/Persistence/IUnitOfWork with Task<int> SaveChangesAsync(CancellationToken cancellationToken = default). Have ApplicationDbContext implement the contract through its existing audited EF save pipeline. Resolve IUnitOfWork to the same scoped ApplicationDbContext instance used by repositories. Do not expose repository properties, IDisposable or EF types through the interface. Preserve the explicit transaction helper for multi-save Identity operations. Add a real application use case that creates or updates a DiscountCoupon through IDiscountCouponRepository and commits once. A public HTTP endpoint is unnecessary. Keep transaction ownership and domain event publication unambiguous.

Acceptance criteria
Use fakes to verify one commit on success and none on validation failure. Test shared scopes, SQL rollback, no partial write, audit fields, concurrency behavior and exactly one post-commit event. Verify the later outbox can join this write without introducing a second commit.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 14. Upgrade the solution to .NET 11

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 14 (Upgrade the solution to .NET 11). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Inventory every project including tests and samples. Pin a stable .NET 11 SDK in global.json with roll-forward limited to major version 11. Target net11.0 everywhere. Centralize direct versions in Directory.Packages.props. Align Microsoft.AspNetCore.Mvc.Testing, EF Core SQLite, EF Core, Design, Tools if needed, SqlServer, Identity EF, JwtBearer, Microsoft Redis caching and dotnet-ef to compatible stable 11.0.x patches. Align JWT and IdentityModel packages with secure compatible versions. Review breaking changes for 8, 9, 10 and 11. Limit other upgrades to build and security requirements.

Acceptance criteria
Confirm dotnet --version reports 11.x. Run restore, Release build and Release tests on the native .NET 11 runtime. Run dotnet ef migrations has-pending-model-changes with Infrastructure as project and Api as startup project. Investigate differences without deleting old migrations.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 14A. Localize public errors with Persian resources

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 14A only. Inspect git status and relevant current code first. Preserve unrelated work.
Audit all API-visible validation, identity, authorization, domain and application failures. Start with SharedKernel/Resources/Messages and DataDictionary.resx. Use strongly typed .resx entries for user-facing messages and display names. Preserve existing resource keys as compatibility aliases. Check AccessToken and RefreshToken display names, Order.AddItem, IdentityAccounts.ToResult, ChangePasswordAsync, FluentValidation defaults, invalid JSON, model binding, invalid enums and unsupported API versions. Translate Identity error codes through a resource-backed IdentityErrorDescriber or an explicit mapping. Never forward raw Identity descriptions, input values, exception details, JSON paths or framework messages. Use a safe generic Persian fallback. Keep operator diagnostics separate. Preserve clean layer boundaries. Do not edit generated designers manually.

Acceptance criteria
Exercise malformed JSON, duplicate email and username, invalid password, invalid enum, required fields and unexpected exceptions under fa-IR and en-US in Production. Assert exact resource text and no input or stack trace leakage. Add automated checks for missing keys, bad placeholders and hardcoded public messages with explicit internal-log exclusions.

Add regression tests and run Release build and tests. Use only disposable services. Do not expose secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, measured results, skipped checks and risks in Persian.
```

## 14B. Unify API responses using FluentResult

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 14B only. Inspect git status and relevant current code first. Preserve unrelated work.
Use the existing SharedKernel.Results.FluentResult and FluentResult<T>. Standardize all application-generated API errors, including empty status responses and ProblemDetails, on one envelope with isSuccess, successes, errors and optional data. Apply the localized errors from 14A. Preserve HTTP status codes and protocol headers, including WWW-Authenticate and Allow. Cover routing, API versioning, model binding, auth challenge, forbid, validation and exception middleware. Do not rewrite started responses, double-wrap results or add bodies to HEAD, 204 or 304. Keep Swagger assets and non-API endpoints outside the formatter.
Maintain V1 compatibility for existing successful payloads and OAuth form login. Introduce a documented explicit V2 API contract covering all current business endpoints. Return FluentResult<T> for data, including tokens and collections. Return HTTP 200 with FluentResult for successful no-data operations. Keep OAuth protocol responses on the compatible endpoint required by Swagger. Document the V1-to-V2 migration, preserve explicit V1 clients and share handlers across versions. Do not make a breaking silent switch to V1.

Acceptance criteria
Test every V2 success and failure plus V1 compatibility in real HTTP tests. Include register, login, refresh, revoke, change password and weather, malformed JSON, duplicate email, unknown route, wrong method and invalid media type. Check 400, 401, 403, 404, 405, 415, applicable 409/429 and 500. Check one valid JSON body, coherent isSuccess, Persian messages, no stack traces and correct OpenAPI schemas.

Add regression tests and run Release build and tests. Use only disposable services. Do not expose secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, measured results, skipped checks and risks in Persian.
```

## 15. Upgrade application and DI packages

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 15 (Upgrade application and DI packages). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Leave MediatR for removal in 15J and 15K. Review FluentValidation.DependencyInjectionExtensions, Autofac.Extensions.DependencyInjection and other active DI dependencies. Mapster and Scrutor are required and will be restored in 15A and 15B. Preserve registrations for existing use cases. Upgrade one family at a time to the latest stable compatible release for net11.0. Check licensing and report decisions requiring owner input. Report suspected duplicates. Consolidate only confirmed double invocations with regression coverage. Build and test after each family.

Acceptance criteria
Verify handler and validator invocation counts, open generic pipeline behavior registration, scoped resolution and ClaimDto mapping. Report before and after versions.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 15A. Restore Mapster with a useful projection

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 15A only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Add the latest stable net11.0-compatible Mapster and Mapster.DependencyInjection versions to central package management and the appropriate outer project. Register explicit configuration through Infrastructure DI. Implement a real read-only DiscountCoupon summary query returning an application DTO projected in SQL. Use an Application-owned reader interface. Keep the existing optimized permission SQL projection and explicit domain factories, identity and token mapping. Do not map requests onto aggregate internals or leak IMapper into Domain. Include one documented mapping and an extension example.

Acceptance criteria
Compile mapping config and run SQL Server projection tests with historical dates. Verify translated SQL selects required columns without loading a graph or causing N+1 queries. Verify scope registration, DTO contract and unchanged V1 responses. Keep Mapster as a supported template feature.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 15B. Restore Scrutor with selective registration

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 15B only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Restore the latest stable compatible Scrutor in Infrastructure using central package management. Reuse IScopedService and ITransientService markers where appropriate. Scan only explicitly selected assemblies and supported classes. Include intended internal implementations explicitly. Demonstrate a scoped aggregate repository and a query reader registered by scanning. Replace only the redundant explicit registration of these exact implementations. Keep DbContext, IUnitOfWork, IdentityAccounts aliases, connection multiplexers, hosted workers and other lifetime-sensitive dependencies explicitly registered. Preserve Autofac and existing MediatR and FluentValidation discovery. Document conventions for new projects.

Acceptance criteria
Test the actual host container. Assert exactly one registration per example contract, correct scoped and transient behavior, one shared IdentityAccounts instance across aliases, one context per scope and no duplicate handler invocation. Verify scanning never registers unsuitable helpers.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 15C. EF LINQ and Mapster

```text
This is a reusable Clean Architecture and DDD template. Preserve all optional features, tests, contracts, DI lifetimes and migration history. Work only on the coupon summary query. Use EF Core LINQ exclusively. No handwritten SQL, SqlQueryRaw, FromSql, Dapper, string queries or direct ADO.NET. Keep Mapster as a real projection example.

In DiscountCouponSummaryReader use context.DiscountCoupons.AsNoTracking().Where(coupon => coupon.Id == id).ProjectToType<DiscountCouponSummary>(mapping).SingleOrDefaultAsync(cancellationToken). In InfrastructureMappings change the source to Domain.Aggregates.DiscountCoupons.DiscountCoupon. Map Id directly, DiscountPercent from coupon.DiscountPercent.Value and the dates from coupon.ValidDateFrom.Value!.Value and coupon.ValidDateTo.Value!.Value. Preserve explicit mapping, compile and compile-projection checks. This approach passed the existing projection test against SQL Server in a disposable copy. Do not fetch a graph or call ToList/AsEnumerable before projection.
Retire the raw-only DiscountCouponSummaryRow implementation detail after replacing its functionality. HostStartupTests currently demands this obsolete type by reflection. Replace that check with an assertion that the obsolete type is absent and keep the exclusions for unrelated helpers and lifetime markers. Update docs/step-15a-mapster-projections.md. Add a regression guard against handwritten SQL in production source. Verify one parameterized SQL query, four fields, no JOIN, no tracking, valid historical coupons, missing IDs and cancellation. Verify the policy for invalid stored values without leaking database errors to clients.

Run Release build, full tests with isolated SQL Server and Redis, and EF pending-model check. Preserve all regression coverage. Report evidence and unverified checks in Persian. Do not commit or push.
```

## 15D. Real convention-based Scrutor registration

```text
This is a reusable Clean Architecture and DDD template. Preserve every feature and migration. Use Scrutor conventions for normal service registrations. Avoid registration lists disguised as scans. No hardcoded concrete-type equality predicates or individual As<ISpecificContract>() entries for conventional services. Do not introduce raw SQL.
In Infrastructure.DependencyInjection scan the Infrastructure assembly explicitly. Include internal classes via publicOnly: false. Use AssignableTo<IScopedService>().AsMatchingInterface().WithScopedLifetime() and the equivalent ITransientService convention on separate AddClasses selections. Add IScopedService to PermissionReader and remove its now redundant manual registration. This convention worked for DiscountCouponRepository, DiscountCouponSummaryReader and PermissionReader in a disposable copy. Do not expose marker interfaces or the generic persistence helper.
Inventory other ordinary registrations including JwtService/ITokenIssuer, IRequestPermissionLookup and ICurrentUser. Apply layer-local scanning conventions for eligible services, including a safe policy for nonmatching names. Never reference Infrastructure from Application. Do not break CLI bootstrap or register optional services in the wrong host. Keep special factories, shared aliases, external framework setup, configuration, interceptors and open generic behavior explicit where identity, ordering or construction requires it. Document each exception and preserve one shared IdentityAccounts instance, one scoped DbContext and its IUnitOfWork alias. Do not double-register MediatR or FluentValidation.
Add a proof that a new convention-compliant service resolves without editing registration code. Test invalid marker combinations, duplicate contracts, internal visibility, scope identities and no accidental registrations. Update docs/step-15b-scrutor-registration.md. Run full tests on disposable services and report in Persian. Do not commit or push.
```

## 15E. Enforce EF-only access in integration tests

```text
This is a reusable template. Keep every failure scenario and test. The owner prohibits handwritten SQL across the repository. Review AccountLifecycleTests, AccountPersistenceTests, DiscountCouponPersistenceTests and PermissionCacheTests. Replace direct SQL setup and inspection with EF Core LINQ, ExecuteUpdateAsync, ExecuteDeleteAsync, dedicated test-only EF models for legacy or malformed rows, isolated test schemas generated by EF, and fault-injection interceptors or disposable service controls. Preserve actual migration checks and real SQL Server testing. Simulated failures must be identified as such. Avoid string SQL and direct ADO.NET commands even through EF wrappers. Reading EF-generated SQL from an interceptor to verify query shape is allowed. Do not alter shipped migration history or drop essential assertions. Report remaining conflicts explicitly. Add a CI guard for raw access, document EF-only guidance for future steps, run Release and isolated tests, and report results in Persian. Do not commit or push.
```

## 15F. Close the resource gap

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15F in sample-ddd-template. Inspect git status first and preserve unrelated work. Move the three InvalidOperationException templates in src/Application/Registration/ServiceConvention.cs into strongly typed Diagnostics.resx in SharedKernel/Resources/Messages. Use Persian defaults, optional English fallback by culture, formatted full type names and required interface names. Preserve fail-fast startup and exception types. Replace English substring assertions in ServiceConventionTests with formatted resource expectations. Cover conflicting markers, missing and ambiguous interfaces and open generics. Keep internal diagnostics out of HTTP responses. Verify production errors still use Errors, Validations or Successes and the existing FluentResult contract.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```

## 15F1. Audit other messages

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15F1 in sample-ddd-template. Inspect git status first and preserve unrelated work. Inventory exception literals, option failures, validation, CLI stderr, seeding, persistence and domain guards. Start with ProvisioningCommands, StartupSettings, UserDataInitializer, IdentityUserRecord and DiscountCoupon. Move remaining project-owned error text into appropriate typed Persian resources in small batches. Keep technical diagnostics separate from public messages. Preserve layer boundaries, machine-readable keys, CLI exit codes, HTTP status, V1 and V2 contracts. Never expose exception text, type names, secrets or SQL to clients. Add regression tests for Persian defaults, placeholders and sanitized failures. Add a scoped guard against newly introduced literal errors. Exclude structured log templates and third-party messages with documented reasons.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```

## 15G. Fix provisioning DI and share permission lookups

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15G in sample-ddd-template. Inspect git status first and preserve unrelated work. Reproduce in ServiceConventionTests.Composes_provisioning_without_http_request_handlers_or_optional_redis. Resolve Infrastructure.Permissions.RequestPermissionLookup and call GetAsync(Guid.NewGuid(), "probe", false, CancellationToken.None). The CLI registers a lookup without its GetClaimsByTypeQuery handler. Keep the CLI domain-events-only. Separate API lookup registration from shared cache and interceptor setup. Verify --migrate, --bootstrap and --bootstrap-admin do not register any unusable lookup and preserve required invalidation. In API composition keep the legacy GetAsync entry point, replace new ApplicationLookup with forwarding to a single scoped application instance via a narrow GetAsync contract or scoped alias. Preserve call semantics. Use Scrutor once per implementation. Verify both API entry points share a per-scope cache, cache bypass still works and two scopes remain isolated. Test with and without Redis and both containers. Update docs/step-15b-scrutor-registration.md.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```

## 15H. Upgrade the Redis client

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15H in sample-ddd-template. Inspect git status first and preserve unrelated work. Use dotnet nuget why src/Api StackExchange.Redis. Upgrade the direct StackExchange.Redis reference centrally from 2.7.27 to the latest compatible stable version. Version 3.6.0 passed a combined disposable probe. Keep the Microsoft caching integration and the Redis server image unchanged here. Check API changes, serialization, scripts, TTL, invalidation, disabled mode, cold requests across two hosts, outage fallback and recovery. Verify no new NuGet warnings.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```

## 15I. Align the SQL driver and Azure extension

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15I in sample-ddd-template. Inspect git status first and preserve unrelated work. Run dotnet nuget why for Microsoft.Data.SqlClient, Microsoft.Data.SqlClient.Internal.Logging and Microsoft.Data.SqlClient.Extensions.Azure. EF Core SQL Server 11.0.1 currently resolves driver 7.1.2. Upgrading Azure alone to 8.0.0 causes NU1608. Add a direct versionless Microsoft.Data.SqlClient reference to Infrastructure.csproj and central versions for both driver and Azure extension on the same compatible stable line. 8.0.0 for both passed the local probe. Verify resolved dependencies, no NU1608 or downgrades, clean migrations and existing database upgrade, persistence and authentication. Do not suppress warnings or use direct database commands. Clearly flag Azure authentication as untested without an authorized Azure environment.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```

## 15J. Replace MediatR request dispatch

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15J in sample-ddd-template. Inspect git status first and preserve unrelated work. The owner explicitly wants to retire MediatR and retain CQRS. First characterize handler resolution, validation order, cancellation and V1/V2 responses. Keep ICommand, IQuery and their handler variants including non-generic results. Replace MediatR request inheritance with local typed Handle methods preserving FluentResult types. Use Scrutor to register exactly one handler per closed request and decorate with asynchronous FluentValidation once, preserving MultipleMessageException semantics. Inject typed handlers directly into account controllers and permission lookup. Migrate request tests, fixtures and mocks. Keep MediatR only for domain notifications until 15K. Keep CLI free of request handlers. Avoid service location in controllers, dynamic dispatch and a new mediator package. Check dependency cycles and test duplicate registrations, missing validators, cancellation and invalid requests.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```

## 15K. Remove MediatR completely

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K.

Implement only 15K in sample-ddd-template. Inspect git status first and preserve unrelated work. Complete the explicitly requested MediatR removal after 15J. Preserve IDomainEvent and IDomainEventPublisher. Replace DomainEventNotification, IPublisher and INotificationHandler with small local typed event handlers and a scoped dispatcher or typed adapters. Support zero and multiple handlers per concrete event, sequential execution, cancellation, existing error handling, post-commit timing, rollback and no duplicate delivery within one publish. Use Scrutor discovery for API and CLI, keep Domain independent and do not build a general mediator framework. Migrate UserPasswordChangedEventHandler, bootstrap composition, tests, package references and central versions. Preserve architecture tests forbidding MediatR. Verify package list --include-transitive and production sources have no remaining dependency. Document the constructor changes and keep the future transactional outbox steps.

Run .github/scripts/check-ef-only.ps1, Release build and all tests using isolated SQL Server and Redis. Check EF pending model changes. Preserve all existing scenarios. Report the diff, test counts, skips, warning deltas and unverified checks in Persian. Do not commit or push.
```


## 15K1. Preserve every distinct decorated event handler

~~~text
This is a reusable .NET 11 Clean Architecture and DDD template. Work only on event handler registration, dispatch, tests and related documentation. Preserve all optional features, public behavior, EF-only access, typed Persian diagnostics, Scrutor, Mapster, IUnitOfWork, aggregate repositories and the existing domain event contract. Do not reintroduce MediatR. Do not implement the future transactional outbox here.

Reproduce first in tests/Api.IntegrationTests/DomainEventPublisherTests.cs. Call AddApplicationDomainEvents, register two different IDomainEventHandler<TestEvent> implementations A and B, then use Scrutor Decorate<IDomainEventHandler<TestEvent>, SharedDecorator>(). SharedDecorator forwards to its inner handler. Assert that both handlers resolve and that a publish records [A, B] in order. The current result is [A]. Repeat the publish and expect [A, B, A, B]. Verify with Microsoft DI and the API Autofac container.

In src/Application/Messaging/DomainEventPublisher.cs, DistinctBy(handler => handler.GetType()) conflates different implementations behind the same wrapper. Move duplicate detection to composition before decoration. Use the original closed event contract AND original concrete implementation as the identity for registrations the template controls. Allow multiple different handlers for one event. Ensure repeated discovery of the same original implementation cannot trigger duplicate processing. Document the policy for manual, instance and factory registrations. Never inspect private decorator fields or de-duplicate by wrapper/proxy type. Preserve the duplicate-prevention intent in DomainEventPublisherTests.BuildProvider, which deliberately registers FirstHandler twice. Add focused duplicate-registration coverage at the composition boundary. Do not just remove the assertion.

Keep zero-handler behavior, scope isolation, sequential execution, cancellation, failure propagation, post-commit timing, rollback and domain-events-only provisioning. Update docs/step-15k-domain-events.md. Run Release build, full tests with disposable SQL and Redis, EF-only guard and pending-model check. Preserve all 427 existing scenarios and add the new regression cases. Report evidence, skips and warning changes in Persian. Do not commit or push.
~~~

## 16. Upgrade API and logging packages

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 16 (Upgrade API and logging packages). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Upgrade Asp.Versioning.Mvc, Swashbuckle.AspNetCore and Annotations, Serilog.AspNetCore, Settings.Configuration, Sinks.Console and the logging adapter one family at a time to compatible stable versions. Adapt Swagger filters and OpenAPI APIs. Keep both V1 and V2 documents and verify V2 operations and defaults. Match Swagger security to form login and bearer authentication. Check sink maintenance and compatibility with the optional Compose Elasticsearch image. Prepare the Elasticsearch sink migration for 16A. Keep the existing logging capability working until its replacement is verified. Document the V2 FluentResult schemas introduced by 14B.

Acceptance criteria
Validate V1 OpenAPI, Account operations and versioned routes. Test console logging with the logging profile disabled and local Elasticsearch with it enabled. Never send test logs to external services or include secrets.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 16A. Update Docker images and Elasticsearch logging together

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 16A only. Inspect git status and relevant current code first. Preserve unrelated work.
At execution time verify official stable release notes, registry tags, digest and platform support for SQL Server Developer, Redis and Elasticsearch. Compare the pinned tags to the installed images and report exact versions. On 2026-12-28 SQL Server 2025 CU11 GDR1 Ubuntu 24.04 and Redis 8.12.2 Alpine 3.23 were current, and Elastic listed 9.6.0. Pin exact supported stable tags after verification. Do not use floating latest or preview tags. Keep the optional logging profile, Windows D:/Docker/SampleTemplate roots, WSL ext4 SQL storage, health checks, AOF, credentials and localhost bindings.
Upgrade the sample to the latest supported stable Elasticsearch 9.x with Elastic.Serilog.Sinks or another maintained compatible adapter verified on the target version. Reconcile step 16 with this migration. The old Serilog.Sinks.Elasticsearch 9.0.3 uses Elasticsearch.Net 7.17.5. Preserve console-only mode, existing logging configuration migration guidance, authentication, template/data stream permissions and log redaction. Avoid duplicate writes. Check the official 8.19-to-9 upgrade path, snapshot and recovery prerequisites. Test on a fresh isolated volume and a disposable copy of 8.x data. Never start a newer image on existing user data or downgrade its files. Document rollback via a compatible backup and keep real upgrades manual.

Acceptance criteria
Validate Compose in both profiles. Prove SQL migrations, Redis authentication and Lua permission tests, readiness and data persistence after recreation. Write a synthetic log through the real API and verify the corresponding event in Elasticsearch. Report tested versions, upgrade blockers and any unverified migration paths. Include rollback instructions and update README and .env.example.

Add regression tests and run Release build and tests. Use only disposable services. Do not expose secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, measured results, skipped checks and risks in Persian.
```

## 16B. Centralize production Redis key generation

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 16B only. Inspect git status and relevant current code first. Preserve unrelated work.
Move production key construction from Infrastructure/Permissions/RedisPermissionCache.cs into a single typed Infrastructure key builder such as PermissionCacheKeys. Preserve the exact namespace, URI escaping, version prefix, environment, instance, user, claim type, cluster hash tag, shared generation, user generation, lease and script key order. Use it for invalidation and lookup. Keep keys out of Domain and Application. The tests/Api.IntegrationTests/CacheKeys.cs helper holds the obsolete ClaimsKey_ format intentionally. Rename it to LegacyCacheKeys for clarity and retain the regression proving legacy values cannot grant access. Never read old permissions into the active cache.

Acceptance criteria
Use independent golden key strings to verify byte-for-byte compatibility, special characters, user/environment separation and hash slots. Repeat warm hits, two-host coalescing, revocation during refill and outage tests on disposable Redis. Keep operational invalidation examples synchronized.

Add regression tests and run Release build and tests. Use only disposable services. Do not expose secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, measured results, skipped checks and risks in Persian.
```

## 16C. Localize Elasticsearch startup errors

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused, public behavior, migration history, CQRS, Mapster, Scrutor, aggregate repositories, IUnitOfWork, existing tests and Persian FluentResult responses. No MediatR, handwritten SQL or direct ADO.NET. Use EF Core and layer-local Scrutor conventions. Work only on this step. Inspect git status first and preserve unrelated work.

Implement 16C. In src/Api/Extensions/ElasticsearchLoggingExtensions.cs replace all four English reasons for invalid endpoint, namespace, credentials and boolean flags. Put Persian defaults and the key/reason format in typed Diagnostics resources. Preserve OptionsValidationException, section paths and configuration keys. Never include secret values or endpoint details. Leave valid options and disabled mode unchanged. Expand ElasticsearchLoggingTests to check exact resource-backed diagnostics for each error, invalid credential combinations and redaction. Extend the scoped PersianResourceTests guard to cover InvalidSetting arguments. Keep .env.example synchronized with README. Distinguish Compose ELASTIC_PASSWORD from the separate host Logging__Elasticsearch__* options, keep the sink disabled by default and use empty secret placeholders.

Run Release build, the EF-only guard and all tests against disposable SQL Server and Redis. Preserve the 455 existing scenarios. Report the diff, test counts, skips and warning changes in Persian. Do not commit or push.
```

## 16D. Register scoped self and matching interface with a marker

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused, public behavior, migration history, CQRS, Mapster, Scrutor, aggregate repositories, IUnitOfWork, existing tests and Persian FluentResult responses. No MediatR, handwritten SQL or direct ADO.NET. Use EF Core and layer-local Scrutor conventions. Work only on this step. Inspect git status first and preserve unrelated work.

Implement 16D. In Application introduce a separate internal marker such as IApplicationSelfAndInterfaceScopedService. Include it in ServiceMarkers and require exactly one marker. Replace the old marker on Application.Accounts.GetClaims.RequestPermissionLookup. Remove both hardcoded type predicates and the explicit IRequestPermissionLookup filter from Application/DependencyInjection.cs. Use layer-local Scrutor discovery with publicOnly:false. For the new marker register the concrete class once per scope and alias exactly its naming-matched interface to the same instance. Use ServiceConvention for missing, ambiguous or generic types. Do not expose marker interfaces or unrelated interfaces. Keep normal interface-only registration and duplicate rejection. Do not change the legacy adapter or introduce a lookup into CLI provisioning. Prove with a second internal fixture that a new service needs no scan edits. Test reference equality within scope, isolation across scopes, conflicting markers, duplicate contracts, both DI containers, existing permission cache sharing and bypass. Update docs/step-15b-scrutor-registration.md.

Run Release build, the EF-only guard and all tests against disposable SQL Server and Redis. Preserve the 455 existing scenarios. Report the diff, test counts, skips and warning changes in Persian. Do not commit or push.
```

## 16E. Resolve API versioning analyzer warnings

```text
This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused, public behavior, migration history, CQRS, Mapster, Scrutor, aggregate repositories, IUnitOfWork, existing tests and Persian FluentResult responses. No MediatR, handwritten SQL or direct ADO.NET. Use EF Core and layer-local Scrutor conventions. Work only on this step. Inspect git status first and preserve unrelated work.

Implement 16E. Resolve five new warnings from versioning. Review AV0021, AV0015 and AV0016 in src/Api/Program.cs and AV0014 in two test controllers. Preserve explicit URL versions, mandatory version selection, current query-string behavior, version errors, V1 form login, V2 JSON and the exact Swagger operation sets. Avoid blindly switching to query-only version selection. Test missing, conflicting, unsupported and explicit versions and both OpenAPI documents. Keep localized FluentResult, authentication and routes intact. Do not use blanket suppression. If an intentional compatibility setting requires a narrow diagnostic exception, document evidence and request a decision before suppressing. Keep remaining cleanup in 17J.

Run Release build, the EF-only guard and all tests against disposable SQL Server and Redis. Preserve the 455 existing scenarios. Report the diff, test counts, skips and warning changes in Persian. Do not commit or push.
```

## 17. Upgrade tests and audit all packages

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 17 (Upgrade tests and audit all packages). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Review Microsoft.NET.Test.Sdk, Moq, xunit, xunit.runner.visualstudio, coverlet.collector and all packages added during earlier steps. Exclude MediatR, scheduled for removal. Upgrade all remaining packages to the latest compatible stable versions and preserve optional template capabilities. Treat migration to another xUnit family as a separate decision. Preserve PrivateAssets and IncludeAssets. Run dotnet package list separately with --outdated, --deprecated and --vulnerable --include-transitive. Trace warnings using dotnet nuget why and update parent packages first.

Acceptance criteria
Inventory all projects again and account for all current direct package IDs, including architecture test packages, and reconcile historical removals. Resolve every retained package to the latest stable compatible version available at execution time. Check NuGet metadata for packages missing from outdated output. Review transitive versions via parent upgrades. Explicitly document any gap to the latest stable release, deprecated package, replacement or licensing blocker. Report final version, removal reason or documented deferral for each. Do not suppress advisories. Verify test discovery, Release execution and coverage output.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```

## 17A. Measure Redis Cluster distribution

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17A only. Inspect git status and relevant current code first. Preserve unrelated work.
Inspect RedisPermissionCache key construction and both Lua scripts. Show why the shared hash tag keeps script keys together. Measure key-slot distribution with many synthetic users and different application/environment prefixes. Use an isolated Redis Cluster when available. Compare throughput, p95, Redis operations and SQL loads for warm traffic, cold bursts and role changes. Evaluate per-bucket hash tags with per-bucket shared generations, considering invalidation fan-out and partial failures. Keep single-slot behavior by default until measurements justify a change. Never split the keys of one Lua invocation across slots.

Acceptance criteria
Document a reproducible benchmark and a scaling decision. Distinguish simulated slot analysis from actual cluster results. For any proposed change prove no CROSSSLOT errors and safe invalidation across affected buckets. If no cluster is available, mark cluster behavior unverified.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```

## 17A1. Isolate the Redis fault test

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Work only on test isolation and docs. Preserve all optional examples, EF-only access, Scrutor, Mapster, repository, IUnitOfWork, explicit API version requirements, production Redis keys, both Lua scripts and all existing scenarios.

In tests/Run-PermissionCacheCluster.ps1 and PermissionCacheClusterTests.cs prevent the fault test from mutating permissions of the default Redis user. Use a disposable named test identity scoped to this run on all three temporary primaries, with separate administrative setup and cleanup owned by the isolated runner. Verify ownership with a random per-run marker on every target before any mutation. Never mutate external endpoints. If ownership cannot be proven, refuse the fault scenario safely. Keep the partial invalidation, stale load, retry and TTL assertions. Prove that default permissions are unchanged before and after an injected exception. Avoid printing credentials. Clear STEP6_TEST_REDIS_PASSWORD for the temporary passwordless standalone node and restore it in finally. Preserve all prior environment values.

Record clean Release warning counts separately from incremental builds in docs/step-17a-permission-cache-cluster.md. Run the EF guard, Release suite and both real cluster tests using disposable SQL and Redis. Report counts, skips, warnings, cleanup and evidence in Persian. Do not commit or push.
```
## 17A2. Migrate the three test projects to xUnit v3

```text
Work only on 17A2 in sample-ddd-template. This reusable .NET 11 Clean Architecture and DDD template is intended for larger projects. Preserve optional examples, all test scenarios, EF-only access, Scrutor, Mapster, repositories, IUnitOfWork, Persian FluentResult responses and mandatory API versions. Keep production code and migrations unchanged. Do not delete, weaken or silently skip tests to make the build pass.

1. Inspect git status, global.json, Directory.Packages.props, the three test projects, CI workflows and tests/Run-PermissionCacheCluster.ps1. Preserve unrelated work. Check that 17A1 isolation is in place before running the cluster fault test. Use only disposable SQL Server and Redis instances. Never change a shared Redis user's permissions.

2. Capture a pre-migration Release test inventory by project and scenario, including parameterized cases, skips, warnings and coverage. The verified b406791 reference is 228 Domain, 16 Application, 236 ordinary API integration and 2 separate real cluster cases (482 executed). Keep any tests added since then. Discovery counts can differ from execution counts. Compare executed cases and explain every delta.

3. Follow https://xunit.net/docs/getting-started/v3/migration and verify current NuGet metadata. Replace xunit 2.9.3 with the latest stable compatible xunit.v3 framework in Domain.Tests, Application.Tests and Api.IntegrationTests using central versions and versionless PackageReference entries. Configure executable test projects as required by v3. Preserve dotnet test with VSTest, Microsoft.NET.Test.Sdk, xunit.runner.visualstudio and coverlet.collector, including PrivateAssets and IncludeAssets. Do not migrate CI to Microsoft.Testing.Platform in this step. Check for entry point conflicts with the API's public partial Program and WebApplicationFactory. Keep API tests bound to the actual API entry point.

4. Update IAsyncLifetime in AccountLifecycleTests and PermissionCacheTests for v3 ValueTask lifecycle methods and correct cleanup. Replace Xunit.Abstractions imports for ITestOutputHelper in PermissionCacheTests, PermissionCacheKeysTests and PermissionCacheClusterTests. Check all custom FactAttribute subclasses, conditional skips, fixtures, collection parallelism, theory data, cancellation, assertions and async signatures. Preserve environment checks, failure recovery, benchmark output and isolation of tests sharing Serilog or Docker state. Do not use global warning suppression.

5. Run a clean Release build and dotnet test sample-ddd-template.sln -c Release --no-build --list-tests. Run the full isolated suite with pwsh -NoProfile -File tests/Run-PermissionCacheCluster.ps1. Verify the ordinary and cluster filters still select the intended tests without overlap. Require zero failures and zero unexpected skips with dependencies available. If blocked, identify unverified cases explicitly. Run dotnet test tests/Domain.Tests -c Release --no-build --collect "XPlat Code Coverage" and parse coverage.cobertura.xml. Compare Domain and SharedKernel coverage to the baseline. Run .github/scripts/check-ef-only.ps1 and verify CI command compatibility.

6. Run dotnet package list separately with --outdated, --deprecated and --vulnerable, each with --include-transitive. Confirm removal of the five legacy xUnit v2 framework dependencies and investigate remaining references using dotnet nuget why. Keep the compatible VS adapter. Document versions, before/after test evidence, coverage, warning changes, remaining risks and rollback in docs/step-17a2-xunit-v3.md. Report results in Persian. Never print secrets. Do not commit, push or start 17B.
```
## 17B. Bound cache wait retries

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17B only. Inspect git status and relevant current code first. Preserve unrelated work.
Inspect RedisPermissionCache.GetAsync and PermissionCacheSettings. Replace fixed 25 ms polling with bounded exponential backoff and jitter. Validate configurable minimum and maximum delays, cap each delay at the remaining wait budget, preserve cancellation and avoid extending the lease or TTL. Instrument waits, retry counts, timeout fallbacks and SQL refills with low-cardinality metrics. Do not record user IDs, claims, credentials or tokens.

Acceptance criteria
Compare before and after runs with 25 and 100 concurrent cold lookups across two hosts. Assert a single SQL load for a healthy refill within the lease, zero SQL on 100 warm hits, safe fallback on stalled loads and no stale publication. Report p95 and Redis calls.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```

## 17C. Isolate and test Redis scripts

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17C only. Inspect git status and relevant current code first. Preserve unrelated work.
Move LookupScript and PublishScript to Infrastructure/Permissions/Scripts/Lookup.lua and Publish.lua as EmbeddedResource assets. Load once from the Infrastructure assembly with explicit resource names. Preserve the existing KEYS and ARGV ordering, lease ownership, generation checks, absolute expiry and hash-slot behavior. Document these contracts in the scripts. Keep the application abstraction Redis-free.

Acceptance criteria
Test hit, load, wait, lost lease, changed generation, expiry and failed publication against real disposable Redis. Verify both scripts load in a published Release build without depending on the working directory. Re-run permission tests.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```

## 17D. Bound stale grants and recover invalidation failures

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17D only. Inspect git status and relevant current code first. Preserve unrelated work.
Review PermissionChangeInterceptor and all Identity write paths. In database mode keep Account.Revoke and unclassified sensitive actions on fresh SQL. Preserve JWT mode and document its revocation limits. Keep opt-in absolute TTL at 30 seconds by default, validate an explicit upper bound and document the stale window for each write path. Instrument failed invalidations and expose a safe post-commit invalidation entry point for bulk writers. Design a durable invalidation message for step 17G. Retain immediate post-commit invalidation. Do not claim atomic SQL and Redis commits.

Acceptance criteria
Exercise two API instances, grants and revocations during refill, rollback, raw SQL, Redis outages, cache recovery and simultaneous SQL and Redis outages. Verify denied access for failed authoritative lookups and no TTL extension on hits.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```

## 17E. Persist transactional outbox messages

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17E only. Inspect git status and relevant current code first. Preserve unrelated work.
Implement a required transactional outbox for selected durable events using SQL Server and EF Core 11. Inspect ApplicationDbContext, IdentityAccounts, IdentityUserRecord.DomainEventSource, IDomainEventPublisher and the existing password-change handler. Define an application-owned versioned integration contract with a stable event ID. Use a password-change notification containing only the necessary stable user ID and timestamp as the first example. Exclude credentials, tokens and unnecessary personal data. Keep domain types free of infrastructure dependencies.
Add an Infrastructure outbox table and migration with message ID, type, schema version, payload, creation time, attempt count, next attempt, lease owner and expiry, processed time and sanitized failure state. Use UTC, unique IDs and an index for due messages. Persist the message in the same SQL transaction as the business write. Handle sync and async saves, retries and multiple saves inside an explicit transaction. Avoid recursive SaveChanges. Keep non-durable local events separate. Do not dispatch the same external effect via both channels.

Acceptance criteria
On actual SQL Server show a committed change and exactly one durable row, no row on rejected password change, failure or rollback, no duplicate on retry and no need for a running worker to commit. Validate clean and upgraded databases and preserve existing migrations.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```

## 17F. Dispatch the outbox reliably

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17F only. Inspect git status and relevant current code first. Preserve unrelated work.
Implement a hosted dispatcher with scoped dependencies and a test transport that records deliveries locally. Claim small due batches atomically using short SQL transactions and expiring leases. Dispatch outside the claim transaction. Update status only for the current lease owner. Handle restart, cancellation, bounded retry with jitter, poison messages, manual replay and retention. Use explicit versioned handler registration. Do not send real messages or perform payments. Document at-least-once delivery. Implement an idempotent demo consumer with durable deduplication by message ID and consumer name in the same transaction as its local effect. Use downstream idempotency keys for external effects when supported.

Acceptance criteria
Run two workers against isolated SQL Server. Test crashed workers before delivery and after delivery but before acknowledgement, lease expiry, one logical effect despite redelivery, transient failures, permanent failures, unknown message types, graceful shutdown and replay. Verify no open SQL transaction during network delivery.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```

## 17G. Connect permission invalidation and verify operations

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17G only. Inspect git status and relevant current code first. Preserve unrelated work.
Use the transactional outbox to retry permission invalidation for tracked Identity writes. Capture user or global generation changes before the same SQL commit, preserve the immediate post-commit fast path and make delayed duplicate invalidation safe. Avoid creating outbox messages while updating worker bookkeeping. Keep the TTL safety bound and strict SQL path even when workers are offline. Document external writers that cannot participate. Add metrics for backlog, oldest pending age, delivery time, failures and retries. Provide a Persian operations guide with migration order, safe replay, retention and rollback.

Acceptance criteria
Demonstrate Redis failure at commit, recovery and redelivery across two hosts before a deliberately longer test TTL expires. Verify no invalidation on rollback, no repeated business action, no sensitive log data and SQL commit success when Redis is offline. Add worker and outbox integration tests to the template CI workflow.

Add regression tests and run the Release build and test suite. Use isolated disposable services only. Never print secrets or modify live data. Report changed files, actual results, skipped checks and rollback risks in Persian. Do not commit, push or start another step.
```


## 17G1. Enforce transaction safety for every durable message

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Preserve optional features, EF Core only, migration history, Mapster, Scrutor, repositories, IUnitOfWork, explicit API versions, Persian resource-backed diagnostics and FluentResult. No raw SQL or MediatR. Preserve unrelated work.

Implement only 17G1. In ApplicationDbContextPersistenceTests reproduce the failure on disposable SQL Server. Save a new IdentityUserRecord. Assign DomainEventSource via ToDomain(), raise the password event and modify SecurityStamp. Delete the same row with ExecuteDeleteAsync from another context. With AutoTransactionBehavior.Never and no explicit transaction the update fails but a password outbox row survives. Test sync and async and verify using a fresh context. Include a control with normal EF transactions and assert the concurrency exception. In ApplicationDbContext guard every durable event before database work when no permitted transaction is available. Preserve existing managed transaction rules and normal saves. Use typed Diagnostics. Keep the event retryable. Test with permission caching on and off, successful managed transactions, rollback and SaveChanges(false). Review the receipt and demo effect atomicity too. Never rely on SQL statement order.

Run the EF-only guard, Release build and full isolated test runner including cluster. Preserve the existing 515 scenarios. Report results, skips, warning changes and risks in Persian. Do not commit or push.
```

## 17G2. Bound cache operations and benchmark retry settings

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Preserve optional features, EF Core only, migration history, Mapster, Scrutor, repositories, IUnitOfWork, explicit API versions, Persian resource-backed diagnostics and FluentResult. No raw SQL or MediatR. Preserve unrelated work.

Implement only 17G2. Profile fixed 25 ms polling versus jitter caps 50, 75, 100 and 150 ms with minimum 15 ms. Alternate order and repeat on two hosts with 25 and 100 cold calls, 100 warm calls, realistic and deliberately delayed refills, stalled Redis and cancellation. Report p50/p95/p99, EVAL counts, SQL reads, timeouts and confidence limits. Keep defaults unless measurements justify a change. Bound the entire Redis wait including connection, script and publish with a shared deadline. Separate the SQL fallback budget, preserve caller cancellation and fail closed for sensitive reads. Account for Redis operations that can complete after WaitAsync times out. Do not allow stale publication, duplicate business effects or longer TTL. Add timeout, cancellation and recovery tests.

Run the EF-only guard, Release build and full isolated test runner including cluster. Preserve the existing 515 scenarios. Report results, skips, warning changes and risks in Persian. Do not commit or push.
```

## 17G3. Instrument with OpenTelemetry

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Preserve optional features, EF Core only, migration history, Mapster, Scrutor, repositories, IUnitOfWork, explicit API versions, Persian resource-backed diagnostics and FluentResult. No raw SQL or MediatR. Preserve unrelated work.

Implement only 17G3. Add opt-in OpenTelemetry metrics and distributed tracing at the API composition root using centrally managed compatible stable packages. Subscribe to Infrastructure.PermissionCache and Infrastructure.Outbox, ASP.NET Core and outgoing HTTP. Add bounded spans for SQL and Redis operations without statements or keys. Correlate Serilog with trace IDs without duplicate sinks. Use an OTLP collector only when explicitly configured. Do not emit credentials, request bodies, tokens, claims, user IDs, message IDs as metric labels, raw URLs or payloads. Preserve startup, CLI, EF tooling and business operations with exporters disabled or unreachable. Test via a local in-memory exporter and inspect emitted attributes. Document sampling, cardinality, privacy, overhead and rollback.

Run the EF-only guard, Release build and full isolated test runner including cluster. Preserve the existing 515 scenarios. Report results, skips, warning changes and risks in Persian. Do not commit or push.
```

## 17G3A. Stabilize cancellation verification

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Preserve all optional examples, EF only, explicit API versions, Scrutor, Mapster, repositories and existing diagnostics. Do not modify unrelated code.

Investigate only PermissionCacheConnectionDeadlineTests. On fc87b35 the cancel=true case at line 39 returned without throwing in a cold full run. Five isolated reruns passed. Capture elapsed time at accept, cancellation and completion without secrets. Check whether the 600 ms cache deadline or an early Redis failure won before cancellation. Separate testing cancellation from deadline expiry. Synchronize cancellation with an in-flight connection using a deterministic gate if needed. Preserve the actual timeout test, the caller token assertion and the no-refill assertion. No sleeps, weakened assertions, automatic retries or production timeout increases. Change production code only with a reproducible defect. Run both cases repeatedly in fresh processes and run the full isolated cluster script. Report results and warnings in Persian. Do not commit or push.
```


## 17G4. Add Prometheus and operational alerts

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Preserve optional features, EF Core only, migration history, Mapster, Scrutor, repositories, IUnitOfWork, explicit API versions, Persian resource-backed diagnostics and FluentResult. No raw SQL or MediatR. Preserve unrelated work.

Implement only 17G4. After 17G3 add a separate optional observability Compose profile. Use pinned compatible OpenTelemetry Collector and Prometheus images. Route OTLP metrics from the Windows API to the collector and scrape its Prometheus exporter internally. Bind required host ports to loopback only. Persist metrics under D:/Docker/SampleTemplate/prometheus. Keep existing SQL, Redis and Elastic mounts and profiles unchanged. Accept traces on the same listener with a local discard pipeline when Jaeger is off. Reserve optional forwarding for 17G4A. Add scrape health, retention, sample queries, and tested alerts for oldest pending age, backlog growth, dead letters, lost leases, failed invalidation and SQL fallback rate. Add missing low-cardinality instruments as needed. Avoid summing duplicate global backlog gauges across workers. Validate console-only startup and real local scraping with synthetic events. Never export to third-party services. Update README and .env.example.

Run the EF-only guard, Release build and full isolated test runner including cluster. Preserve the existing 533 scenarios. Report results, skips, warning changes and risks in Persian. Do not commit or push.
```

## 17G4A. Optional Jaeger trace explorer

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Keep optional examples, EF only, explicit API versions, Scrutor, Mapster, repositories, Persian resources and all existing data mounts. Work only on 17G4A after 17G4.

Add a local opt-in Compose override for a pinned supported Jaeger v2 all-in-one image with transient storage. Keep the normal and metrics-only modes working without Jaeger. Reuse the existing Collector listener on loopback 4318 for the API's single OTLP HTTP/protobuf base address. Route only traces from Collector to jaeger:4317 over the private Compose network. Keep the Prometheus metrics pipeline unchanged. Bind only the Jaeger UI to 127.0.0.1:16686. Keep logs in Serilog. Do not expose secrets, keys, SQL, payloads, identity attributes or raw URLs. Do not send telemetry externally. Explain transient retention and the separate trace and metrics paths.

In an isolated environment temporarily set Telemetry__TraceSampleRatio=1. Make a versioned test request, find its trace by ID in Jaeger and verify SQL or Redis child spans when those operations run. Verify the metrics target still scrapes, no duplicate exports, graceful behavior on backend outage, and startup with all telemetry disabled. Restore test settings. Do not claim automatic HTTP-to-worker trace continuity. Document any gaps in README and update the architecture diagram if present. Run the full isolated suite and report evidence in Persian. Do not commit or push.
```


## 17G5. Verify outbox operations and storage growth

```text
This is a reusable .NET 11 Clean Architecture and DDD template. Preserve optional features, EF Core only, migration history, Mapster, Scrutor, repositories, IUnitOfWork, explicit API versions, Persian resource-backed diagnostics and FluentResult. No raw SQL or MediatR. Preserve unrelated work.

Implement only 17G5. Exercise disabled workers, duplicate fast and deferred invalidation, namespace drift, slow delivery exceeding leases, timeout and restart. Document safe activation, replay and disposition of mismatched destinations. Measure backlog and retention cost. Plan retention for receipts and demo effects separately with a deduplication horizon covering retries, manual replay and restores. Never automatically delete deduplication evidence without an approved safe policy. Keep downstream idempotency by consumer and message ID. Confirm logs and metrics are sanitized.

Run the EF-only guard, Release build and full isolated test runner including cluster. Preserve the existing 533 scenarios. Report results, skips, warning changes and risks in Persian. Do not commit or push.
```

## 17G5A. Diagnose telemetry test isolation before 17H

```text
Work only on the telemetry test failure in this reusable .NET 11 Clean Architecture and DDD template. Preserve EF-only access, all optional examples, Persian resources, explicit versioning, Mapster, Scrutor, repositories and existing uncommitted Jaeger files. Do not commit or push.

At d8cbd68 plus the local Jaeger changes, two full runs failed at tests/Api.IntegrationTests/TelemetryTests.cs line 99. The inbound span with the supplied ParentSpanId was missing from the snapshot. Six fresh isolated runs with both connection deadline tests passed. Real Kestrel to Collector to Jaeger preserved the remote parent and SQL child. Reproduce in the full isolated script. Capture only safe operation names, timing and parent-match booleans. Check whether TestServer finishes the inbound activity after SendAsync, whether exporter collection reads race with writes, and whether listeners from other hosts interfere. Do not assume the cause. If timing is confirmed, use bounded synchronization on span completion and a thread-safe capture before asserting. Preserve exact parent and child checks, redaction assertions and HTTP metrics. Do not add sleeps, retries, blanket serialization or skips. Change production code only with evidence. Run EF guard, Release build, repeated isolated tests and at least two complete tests/Run-PermissionCacheCluster.ps1 runs including cluster. Report counts and limitations in Persian.
```

## 17G6. Optional local Grafana dashboards

```text
Work only on optional local Grafana for this reusable .NET 11 template. Preserve all optional examples, existing Compose profiles and data, the application and all current instrumentation. Read README, docker-compose.yml, docker-compose.jaeger.yml, observability/*.yml and docs/architecture.svg. Do not commit or push.

Add an opt-in pinned Grafana OSS Compose override on the observability network. Bind only 127.0.0.1:3000. Require a local admin secret only when Grafana is enabled. Disable anonymous access and external reporting. Use the existing SAMPLE_DATA_ROOT convention with D:/Docker/SampleTemplate/grafana as the default data path. Provision Prometheus at http://prometheus:9090 and provision Jaeger at http://jaeger:16686 only in tracing mode. Keep dashboard JSON and provisioning YAML versioned. No external downloads at runtime.

Check real metric names and labels first. Provide API request rate, status and latency, fresh outbox backlog and oldest age using the existing recording rules, lost leases, dead letters, SQL fallback and invalidation failures. Distinguish disabled or stale workers from zero backlog. Show scrape health. Reuse Prometheus alert rules. Do not duplicate alerts or promise trace correlation through exemplars when exemplars are disabled. Document manual trace ID lookup and the missing worker linkage. Verify default, metrics-only, dashboards without Jaeger and full tracing profiles. Test dashboard queries with synthetic traffic, stale samples, restart persistence and service outages. Update README, .env.example and both languages of the SVG with English as default. Refresh documentation archive consistently. Report evidence and limitations in Persian.
```

## 17G6A. Consolidate Docker Compose and verify Grafana with Jaeger

This step remains open. See [17G6A verification](17G6A-verification.md) for the remaining plugin compatibility gate.

```text
Implement only 17G6A in sample-ddd-template. Read docs/17G5A-17G6-verification.md, README, all four Compose files, .env.example and observability configs first. Check git status. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Keep optional features, all current tests, EF-only access, repositories, IUnitOfWork, Mapster, Scrutor, Persian resources and explicit API versions. Preserve unrelated changes. No application code, package or database changes for this step.

1. Record the effective services, volumes, ports, networks and dependencies in each existing mode using disposable values. Never print or commit secrets. Keep one root docker-compose.yml. SQL Server and Redis start by default. The logging profile adds Elasticsearch. The observability profile adds Collector, Prometheus, Jaeger and Grafana together. Both profiles must compose. Preserve lightweight metrics-only and dashboards-without-Jaeger workflows via explicit service selection and documented optional config selection within the same file. Use the existing nop trace pipeline when Jaeger is omitted. Provision the Jaeger data source only in tracing mode. Test switching back with the same Grafana database. Do not silently leave a broken data source or a retrying exporter. Keep dedicated configs and dashboard JSON under observability/. Update scripts, CI, templates and active instructions before retiring the three redundant override files. Leave historical verification records intact.

2. Upgrade Grafana OSS to grafana/grafana:13.4.1@sha256:5733544633c2af3000acf7cb689848aaa9a87f8562d15e3f27b3f0f1341263a7. Verify tag and digest. Preserve SQL Server's WSL path, existing mounts including D:/Docker/SampleTemplate via SAMPLE_DATA_ROOT, retention limits, permissions, Jaeger transient storage, health checks and the private observability network. Keep published ports on loopback only. Require strong Grafana credentials only when Grafana runs. Keep anonymous access, external reporting and automatic downloads disabled. Never delete user data, migrate volumes or run down -v on a shared stack.

3. Reproduce the Grafana Jaeger plugin failure on 13.4.1 with Jaeger 2.23.0. Direct TraceID lookup works but service discovery and data source health fail. Compare actual plugin requests with supported Jaeger APIs, including /api/services and /api/v3/services. Find a supported compatible configuration and validate the real data source health, nonempty service list, service search and TraceID lookup of a known HTTP request with its SQL child. Do not fake health, disable checks or silently downgrade. If incompatible, document evidence and propose the smallest compatible change for review. Keep the step open until verified.

4. Preserve all 11 dashboard panels and 13 existing queries. Distinguish pending and firing alerts with legible amber and red indicators and visible text. Verify empty, stale and missing worker samples, collector outage and recovery, multiple workers sharing a queue, real HTTP latency, status and request rate, and synthetic permission and outbox failures. Reuse Prometheus alerts. Verify all queries via Grafana and inspect the rendered dashboard. Recreate containers to verify retained preferences and provisioning.

5. Test default, logging, observability, both profiles, metrics-only and dashboard-only combinations in an isolated Compose project with disposable paths, free ports and temporary credentials. Verify docker compose config and real startup. Run promtool config and rule tests, EF-only guard, Release build and tests/Run-PermissionCacheCluster.ps1 including cluster. Preserve 538 existing cases and report warnings and skips. Update .env.example, README commands, bilingual docs/architecture.svg (English default), plan status and docs/plan.zip. Include the exact commands for switching modes and rollback. Report results and remaining risks in Persian. Do not commit or push.
```


## 17G6B. Resolve Grafana and Jaeger query compatibility

```text
Work only on 17G6B. Reproduce datasource health, discovery, trace lookup and service search with the pinned Grafana, Jaeger and bundled plugin. Compare the actual plugin request paths, protocols and response formats with the Jaeger Query API and official stable releases. Evaluate supported provisioning, Jaeger Query configuration, Grafana feature toggles and official signed plugin or image upgrades in that order.

Keep the single Compose file, optional startup modes, instrumentation, dashboards, data directories, pinned images, security settings and offline startup. Verify from Grafana using a real application trace with the expected HTTP, SQL and applicable Redis spans. Check Prometheus, outage recovery, reprovisioning, dashboard regressions and the existing Release test suite with disposable resources. If no supported release passes all Jaeger operations, keep the acceptance gate open and document the commands, evidence and limitations in Persian. Do not start 17H, commit or push.
```

## 17H. Expand integration coverage and make skips visible

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17H only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Inventory existing WebApplicationFactory, SQLite, SQL Server and Redis tests before adding cases. Keep fast substitutes and real-service suites clearly distinguished. Add missing integration cases for the new aggregate repository, IUnitOfWork, Mapster SQL projection, Scrutor lifetimes, Redis invalidation, outbox atomicity, competing workers and migration from the preceding schema. Reuse existing fixtures and avoid duplicating covered scenarios. Isolate databases, namespaces, ports and credentials for each run. Run pause, ACL and outage tests exclusively on dedicated disposable containers. In the full CI job fail if required dependencies are unavailable or mandatory tests are skipped.

Acceptance criteria
Produce a coverage matrix by use case and failure path, actual run counts and CI artifacts. Verify repeatability and safe teardown after failures. Distinguish skipped tests from passes and preserve the original suite.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 17I. Exercise the published API end to end

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17I only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Add a separate Api.EndToEndTests project. Publish Release and launch the actual API as a separate Kestrel process on a unique loopback port using disposable SQL Server and Redis, real migrations and explicit bootstrap. Use public HTTP endpoints and actual JWTs. Do not replace authentication, mediator, handlers or persistence. Seed authorized test identities and role claims only via isolated setup. Cover register, form login, authenticated and forbidden requests, refresh rotation and replay, password change, revoke by an authorized user and rejected renewal. Verify the agreed access-token behavior separately from refresh revocation. Check that a committed event reaches the durable demo consumer after worker restart. Use bounded readiness and delivery polling, redact secrets and clean up only owned resources.

Acceptance criteria
Run from a clean database twice and once after migration from a previous schema. Verify V1 compatibility, Persian errors and the full V2 FluentResult contract, worker recovery and a single logical consumer effect. Save sanitized diagnostics on failure. Run this suite in CI and against a generated template instance.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 17J. Eliminate warnings and enforce a clean build

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17J only. Inspect git status and relevant code. Preserve unrelated work and use current paths.
Rebuild from a clean checkout under the pinned .NET 11 SDK. Inventory restore, compiler, analyzer, test and package warnings across every project. Baseline 143d5b5 had 39 compiler warnings on SDK 7. Check SiteSettings, Enumeration, Assert, EnumExtensions, StringExtensions, Relation, Feature, Item, RefreshTokenRequestDto, Repository and the historical init migration. Fix root causes with correct null contracts, constructors, validation, annotations and compatible package updates. Preserve existing migration IDs, designer linkage and SQL history. Avoid blanket NoWarn, disabling nullable, mass null-forgiving operators and empty placeholders that hide bad state. For generated code prefer a metadata-preserving fix. Document any unavoidable warning rather than suppressing it.

Acceptance criteria
Run restore, clean Debug and Release builds, full tests and dependency audit. Target zero warnings. After achieving zero, enforce warnings as errors in CI, including generated template smoke builds. List any remaining warning with path, cause and proposed fix. Do not claim completion while unresolved.

Add regression coverage and run Release build and tests. Use isolated disposable services. Never reveal secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, actual results, skipped checks and remaining risks in Persian.
```

## 17K. Reach and enforce per-assembly line coverage targets

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template on step 17K only. Inspect git status and relevant current code first. Preserve unrelated work.
Measure coverage after the .NET 11 migration with a compatible collector. Produce and merge line coverage for the full unit and integration test run by production assembly, source file and executable line. Count each executable line once across suites. Include assemblies even if no tests load them. Set hard minimum line coverage of 90% for Domain, 85% for Application and 80% for SharedKernel. Report branch coverage separately. Capture the baseline, list uncovered behaviors and add meaningful tests for edge cases, failed operations, events, validators, value objects, resource formatting, FluentResult and utilities. Keep live SQL and Redis integration coverage. Never weaken assertions, change production behavior to inflate coverage or silently filter files. Report raw coverage and any separately approved generated-code exclusions.

Acceptance criteria
CI must fail on missing reports, absent assemblies, required skipped tests or any target missed before rounding. Publish per-assembly Cobertura and human-readable HTML summaries with counts. Verify that a deliberately failing coverage sample is rejected and rerun the real gate. Document local commands and enforce the same gates on generated template builds. Preserve the zero-warning gate after adding tests.

Add regression tests and run Release build and tests. Use only disposable services. Do not expose secrets, modify live data, rewrite Git history, commit, push or start another step. Report files changed, measured results, skipped checks and risks in Persian.
```

## 18. Ship a reusable template and CI workflow

```text
This is a reusable Clean Architecture and DDD sample for larger projects. An unused example, package, marker, abstraction or extension point may be intentional. Never delete or disable a capability just because it has no current caller. Preserve samples, tests, migration history and public contracts. Keep Mapster, Scrutor, aggregate repositories and IUnitOfWork once restored. This is a reusable .NET 11 Clean Architecture and DDD template for larger projects. Preserve optional examples even when unused. Keep Mapster, Scrutor, aggregate repositories, IUnitOfWork, migration history and public API behavior. Use EF Core LINQ only, including tests and the outbox. No handwritten SQL or direct ADO.NET. Use layer-local Scrutor scans for ordinary services and document necessary factories and aliases. Use typed Persian resources for errors. Do not reintroduce MediatR after 15K. Require explicit API versions on versioned endpoints via URL segment or api-version query. Preserve HTTP 400 with localized FluentResult and Errors.ApiVersionRequired when both are missing. Never enable AssumeDefaultVersionWhenUnspecified. Only change the requested scope. If a capability seems redundant, report evidence and a proposal for owner approval without removing it.

Work in sample-ddd-template. Implement only step 18 (Ship a reusable template and CI workflow). Inspect git status and the current repository layout first. Find renamed files by class name. Preserve unrelated work.

Organize Domain.Tests, Application.Tests, Infrastructure.IntegrationTests, Api.IntegrationTests, Api.EndToEndTests and Architecture.Tests. Preserve every test and keep any architecture checks that inspect source paths working. Include a template capability inventory explaining why optional examples exist, how to enable them and what to customize. Verify the generated solution includes Mapster, Scrutor, repositories and IUnitOfWork. Enforce per-assembly line coverage gates of 90% Domain, 85% Application and 80% SharedKernel. Enforce zero warnings, repeat full integration and published API E2E tests, and flag missing required tests. Run isolated SQL Server and Redis tests. Configure CI with SDK 11 for restore, build, tests, audit and migration checks. Include both embedded scripts and the outbox migration, worker and operating guide in template verification. Validate docker-compose.yml in default mode, with each profile, with both profiles and with explicit metrics and dashboard service selection. Override the Windows storage root with a disposable CI directory. Write a Persian README for configuration, Compose, bootstrap, upgrades, rollback and how consumers can customize WeatherForecast and business samples without removing them from the template. Add dotnet new template metadata and renaming instructions. Include docker-compose.yml, .env.example and the observability configuration and dashboard files in generated projects. Document how separate projects can override the default data root and ports to avoid collisions.

Acceptance criteria
Generate a differently named project in a temporary directory. Verify restore, build, tests, Compose validation and a smoke test. Exclude real .env files, personal database names, secrets, bin and obj from generated output.

Add or run relevant regression checks. Build and test the solution when applicable. Use disposable test data only. Do not print secrets, remove tests, rewrite Git history, commit, push or start another step. Report changed files, actual command results, unverified checks and rollback risks in Persian.
```
