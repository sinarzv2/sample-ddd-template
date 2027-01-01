# Secure startup and provisioning

This reference preserves the operational notes from before step 18. The current setup and test layout are in the [Persian README](../README.md).

The API validates its configuration before accepting requests. Web startup leaves the schema and accounts untouched. Run migrations and bootstrap as explicit deployment jobs against the intended database.

## Local development

Run these commands from the repository root in PowerShell 7 on x64 Windows. Start Docker Desktop in Linux container mode with the **WSL 2** backend. The root Compose file starts SQL Server Developer and Redis by default. The API runs on Windows. The `logging` profile adds one Elasticsearch node. The `observability` profile adds Collector, Prometheus, Jaeger and Grafana. You can enable both profiles together.

The images are pinned to SQL Server 2025 CU11 GDR1 on Ubuntu 24.04 (engine 17.0.5075.4), Redis 8.12.2 on Alpine 3.23, and Elasticsearch 9.6.0 from Elastic's Docker Hub repository. The optional Elasticsearch sink uses Elastic.Serilog.Sinks 9.0.0. [SQL Server builds](https://learn.microsoft.com/en-us/troubleshoot/sql/releases/sqlserver-2025/build-versions) · [Redis image tags](https://hub.docker.com/_/redis) · [Elasticsearch image](https://hub.docker.com/r/elastic/elasticsearch/tags?name=9.6.0) · [Elastic sink package](https://www.nuget.org/packages/Elastic.Serilog.Sinks/9.0.0)

### Prepare storage and credentials

The host storage root is `D:/Docker/SampleTemplate`. Redis and Elasticsearch bind directly to Windows folders. SQL Server binds to an ext4 directory inside a dedicated WSL 2 distribution whose virtual disk lives under that same host root. This gives SQL Server the filesystem operations it needs and keeps its persistent files on drive D. [SQL Server on Linux requirements](https://learn.microsoft.com/en-us/sql/linux/sql-server-linux-setup?view=sql-server-ver17) · [Docker Desktop WSL 2 filesystem guidance](https://docs.docker.com/desktop/features/wsl/best-practices/)

```powershell
docker info --format '{{.OSType}} {{.Architecture}}'
docker compose version
if (-not (Test-Path -LiteralPath .env)) { Copy-Item .env.example .env -ErrorAction Stop }
$dataRoot = 'D:/Docker/SampleTemplate'
'redis', 'elasticsearch9' | ForEach-Object {
    New-Item -ItemType Directory -Force -Path (Join-Path $dataRoot $_) | Out-Null
}
```

For a fresh setup, download an x86_64 Alpine **Mini root filesystem** archive and import it into a new `wsl` directory under the storage root. Set `$rootfs` to the downloaded archive. If `SampleTemplate` is already registered, confirm that its `ext4.vhdx` is under this storage root and reuse it. [Alpine downloads](https://alpinelinux.org/downloads/) · [Microsoft WSL import commands](https://learn.microsoft.com/en-us/windows/wsl/basic-commands#import-a-distribution)

```powershell
$rootfs = 'C:/path/to/alpine-minirootfs-x86_64.tar.gz'
wsl --import SampleTemplate "$dataRoot/wsl" $rootfs --version 2
if ($LASTEXITCODE -ne 0) { throw 'WSL import failed' }
if (-not (Test-Path -LiteralPath "$dataRoot/wsl/ext4.vhdx" -PathType Leaf)) {
    throw 'The SampleTemplate VHDX was not found on drive D'
}
```

Enable integration for `SampleTemplate` in Docker Desktop **Settings → WSL integration** (under **Resources** in some versions). Apply the change before starting Compose. Docker Desktop may restart its engine when applying this setting. Create the SQL Server directory with write access for UID and GID `10001`.

```powershell
wsl -d SampleTemplate -u root --exec install -d -m 770 -o 10001 -g 10001 /srv/sampletemplate/sqlserver
if ($LASTEXITCODE -ne 0) { throw 'SQL Server storage preparation failed' }
wsl -d SampleTemplate --exec cat /proc/mounts | Select-String ' / ext4 '
```

In `.env`, set `ACCEPT_EULA=Y` after reviewing and accepting the SQL Server license. Developer edition is for development and testing. Supply separate, strong local values for `MSSQL_SA_PASSWORD` and `REDIS_PASSWORD`. SQL Server requires at least eight characters with characters from at least three of uppercase, lowercase, digits and symbols. Single-quote passwords in `.env` to preserve literal characters such as `$`. Supply `ELASTIC_PASSWORD` only if you plan to use the logging profile. Keep the file private and out of Git. Use only `config --quiet` to validate configuration with real credentials. Print selected inspect fields rather than the container environment. [SQL Server container quickstart and license](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker?view=sql-server-linux-ver17)

| Service | Default bind source | Container destination |
| --- | --- | --- |
| SQL Server | `\\wsl.localhost\SampleTemplate\srv\sampletemplate\sqlserver` inside `D:/Docker/SampleTemplate/wsl/ext4.vhdx` | `/var/opt/mssql` |
| Redis | `D:/Docker/SampleTemplate/redis` | `/data` |
| Elasticsearch (`logging` profile) | `D:/Docker/SampleTemplate/elasticsearch9` | `/usr/share/elasticsearch/data` |

`SAMPLE_DATA_ROOT` selects the parent of the Redis and Elasticsearch directories. Elasticsearch 9 uses a fresh directory alongside the 8.x directory. See the [step 16A transition notes](step-16-api-and-logging.md#elasticsearch-migration-in-16a) for historical logs and rollback. `SQLSERVER_DATA_DIR` independently selects the SQL Server directory. From Windows use a single-quoted WSL UNC path with backslashes in `.env`. From Linux use an absolute path on ext4 or XFS visible to the daemon. For disposable tests, create fresh sources for both settings, use a unique `docker compose -p <project>` name and assign unused `SQLSERVER_PORT`, `REDIS_PORT` and `ELASTICSEARCH_PORT` values. Apply the same overrides to every command for that project. The default published ports are 1433, 6379 and 9200, all on `127.0.0.1`.

### Start and check the dependencies

```powershell
docker compose config --quiet
docker compose up -d --wait --wait-timeout 240
docker compose ps
docker compose exec -T sqlserver sh -ec 'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U sa -C -b -l 4 </dev/null'
docker compose exec -T redis sh -ec 'export REDISCLI_AUTH="$REDIS_PASSWORD"; exec redis-cli -e PING'
```

For Elasticsearch, set its password in `.env`, then use the following commands. The node serves authenticated HTTP on loopback for local development. Its health check waits for yellow or green. A single node can remain yellow when indices have replica shards. [Elastic Docker configuration and host requirements](https://www.elastic.co/docs/deploy-manage/deploy/self-managed/install-elasticsearch-docker-prod)

```powershell
docker compose --profile logging config --quiet
docker compose --profile logging up -d --wait --wait-timeout 240
docker compose --profile logging ps
```

If a mount fails, check the selected Docker context, drive D, and the bind source paths. An error mentioning a missing `distro-services` socket calls for enabling WSL integration for `SampleTemplate`. For SQL Server permission errors, check the WSL directory's Linux ownership and mode. For Redis and Elasticsearch permission errors, check the Windows ACLs on their respective folders. If Elasticsearch reports a low `vm.max_map_count`, follow Elastic's instructions for the active Docker Desktop backend. [Docker Desktop WSL 2](https://docs.docker.com/desktop/features/wsl) · [SQL Server bind-mount permissions](https://learn.microsoft.com/en-us/sql/linux/containers/security?view=sql-server-linux-ver17) · [Elastic Docker host requirements](https://www.elastic.co/docs/deploy-manage/deploy/self-managed/install-elasticsearch-docker-prod)

```powershell
Test-Path -LiteralPath 'D:/Docker/SampleTemplate/wsl/ext4.vhdx' -PathType Leaf
Test-Path -LiteralPath '\\wsl.localhost\SampleTemplate\srv\sampletemplate\sqlserver' -PathType Container
$id = docker compose ps --all --quiet sqlserver
if ($id) {
    docker inspect --format '{{range .Mounts}}{{println .Type .Source .Destination .RW}}{{end}}' $id
    docker inspect --format '{{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' $id
}
docker compose logs --tail 40 sqlserver
docker compose exec -T sqlserver df -T /var/opt/mssql
```

`df` should report `ext4` for the default SQL Server mount. Compose requires the source directories to exist. Redis and Elasticsearch should each have a writable bind from the intended Windows directory. Docker Desktop may display those Windows sources under `/run/desktop/mnt/host/`. [Docker bind mounts](https://docs.docker.com/engine/storage/bind-mounts/)

The original whole-directory Windows bind reached `AppLoader.exe` and failed before authentication was available. In the Phase A trace, the Windows bind was `9p` and returned `EOPNOTSUPP` (errno 95) for `O_TMPFILE` under `/var/opt/mssql/.system/system`, including when run as root. A separate test with Windows binds for `data`, `log`, and `secrets` got past AppLoader and failed when SQL Server tried to create `tempdb.mdf` (OS error 31, SQL errors 17053 and 1802). The single ext4 bind keeps the engine state and SQL files together. [SQL Server container troubleshooting](https://learn.microsoft.com/en-us/sql/linux/containers/troubleshoot)

An existing `D:/Docker/SampleTemplate/sqlserver` directory stays in place. The ext4 directory starts a fresh SQL Server instance. To carry over an existing database, restore a SQL Server backup from a working instance into the new server. Before changing the source path, confirm which database files each path contains. Preserve the WSL distro and its VHDX along with your database backups. [SQL Server backup and restore](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/restore-a-database-backup-using-ssms)

### Phase A storage verification

Before step 16A, Docker Desktop 4.103.0 with WSL 2 and Compose 5.8.1 was tested with a disposable project, a separate VHDX on drive D, fresh Windows bind directories, and loopback ports 31435, 36379 and 39200. Compose validated for both profiles. The default services started with `ELASTIC_PASSWORD` empty. SQL Server accepted an authenticated connection, Redis returned `PONG` with AOF enabled, and authenticated Elasticsearch cluster health reached green. The Windows API applied both EF Core migrations. Two `--bootstrap` runs left one `Admin` role and one `User` role. After all three containers were recreated, SQL retained its migrations, roles and test row, Redis retained its test key, and Elasticsearch retained its document and reached yellow health.

### Configure and run the Windows API

Compose reads `.env` for its containers. Supply the connection settings and credentials separately to the host API through the current PowerShell session or Development User Secrets. Use the same credentials and published ports as Compose. The API project targets .NET 11 and already has a User Secrets ID. Its Development settings load User Secrets from outside the repository. [Microsoft User Secrets documentation](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0)

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'

$sqlPort = 1433     # Match SQLSERVER_PORT in .env
$redisPort = 6379   # Match REDIS_PORT in .env
$sql = [System.Data.SqlClient.SqlConnectionStringBuilder]::new()
$sql.DataSource = "127.0.0.1,$sqlPort"
$sql.InitialCatalog = 'SampleDddDevelopment'
$sql.UserID = 'sa'
$sql.Password = Read-Host -MaskInput 'Local SQL Server password from .env'
$sql.Encrypt = $true
$sql.TrustServerCertificate = $true  # Local SQL container certificate
$env:ConnectionStrings__SqlServer = $sql.ConnectionString
$sql.Clear()

$env:SiteSettings__RedisSettings__IsEnabled = 'true'
$env:SiteSettings__RedisSettings__Connection = "127.0.0.1:${redisPort}"
$env:SiteSettings__RedisSettings__Password = Read-Host -MaskInput 'Local Redis password from .env'

@{
    'SiteSettings:JwtSettings:SecretKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    'SiteSettings:JwtSettings:EncryptKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
} | ConvertTo-Json -Compress | dotnet user-secrets set --project src/Api
```

Run the User Secrets setup once for each local environment. Rerunning it rotates both local JWT keys. User Secrets are intended for development and are stored unencrypted in the user profile. [Microsoft User Secrets documentation](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0)

`SiteSettings__RedisSettings__Password`, when nonempty, sets the Redis connection password and takes precedence over any `password=` option in `SiteSettings__RedisSettings__Connection`. The built-in in-memory cache is selected when `SiteSettings__RedisSettings__IsEnabled=false`.

Console logging is active in both profiles. The Elasticsearch sink defaults to `Enabled=false` and `Bootstrap=false`. Compose uses `ELASTIC_PASSWORD` for its Elasticsearch node. The host API reads the separate `Logging__Elasticsearch__*` options from its environment or Development User Secrets. The entries in `.env.example` document the host settings and leave credentials empty. Set either `ApiKey` or both `Username` and `Password` when enabling the sink.

Wait for the node to be healthy before enabling the sink. For a fresh local node, use the Compose `elastic` account with `Bootstrap=true` for one API startup to install ECS templates. Stop the API and switch to the scoped writer described in the [step 16A setup](step-16-api-and-logging.md#elasticsearch-migration-in-16a).

```powershell
$elasticPort = 9200  # Match ELASTICSEARCH_PORT in .env
$env:Logging__Elasticsearch__Enabled = 'true'
$env:Logging__Elasticsearch__Endpoint = "http://127.0.0.1:$elasticPort"
$env:Logging__Elasticsearch__Namespace = 'local'
$env:Logging__Elasticsearch__Bootstrap = 'true'
$env:Logging__Elasticsearch__ApiKey = $null
$env:Logging__Elasticsearch__Username = 'elastic'
$env:Logging__Elasticsearch__Password = Read-Host -MaskInput 'Local Elasticsearch password from .env'
```

Run migrations and role bootstrap once the dependency checks pass. Confirm the connection targets your local development database before applying migrations. Run the API after both commands succeed.

```powershell
dotnet run --project src/Api --no-launch-profile -- --migrate
if ($LASTEXITCODE -ne 0) { throw 'Migration failed' }
dotnet run --project src/Api --no-launch-profile -- --bootstrap
if ($LASTEXITCODE -ne 0) { throw 'Bootstrap failed' }
dotnet run --project src/Api
```

Stop the host API with Ctrl+C, then run `docker compose --profile logging --profile observability down`. This stops the project and leaves the bind-mounted files in place. Keep the same data root on startup. Redis uses AOF. SQL Server retains the initialized `sa` password in its database, so changing `.env` alone can break authentication. If you reset the `elastic` password through Elasticsearch, update both `.env` and the API's sink credentials. Back up the data before applying migrations or changing image versions. Container removal leaves migrations in place, and older images may be unable to open data written by newer versions.

## Build and test

With the .NET 11 SDK specified in `global.json` installed, run these commands from the repository root.

```sh
dotnet --version
dotnet restore sample-ddd-template.sln
dotnet build sample-ddd-template.sln -c Release --no-restore
dotnet test sample-ddd-template.sln -c Release --no-build --list-tests
dotnet test sample-ddd-template.sln -c Release --no-build
```

The test projects are `tests/Domain.Tests/Domain.Tests.csproj`,
`tests/Application.Tests/Application.Tests.csproj` and
`tests/Api.IntegrationTests/Api.IntegrationTests.csproj`. Linux CI runs these commands
on a case-sensitive filesystem. Tests that require SQL Server or Redis are opt-in
and require disposable instances.

Mapster is a supported Infrastructure feature for read projections. See the
[coupon summary and mapping extension example](step-15a-mapster-projections.md).

Scrutor registers selected Infrastructure services. See the
[service registration conventions](step-15b-scrutor-registration.md) for new projects.

With the API startup settings supplied as described above, compare the SQL Server
model to its migration snapshot with the repository's EF tool.

```sh
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/Infrastructure --startup-project src/Api --configuration Release --no-build
```

### EF-only database access

- Use EF Core LINQ for reads and tracked changes or `ExecuteUpdateAsync` and `ExecuteDeleteAsync` for writes. For bulk tests, filter by the fixture key and assert the affected row count. EF bulk writes bypass change tracking and its invalidation hooks.
- Map legacy or malformed rows with a separate EF context using the stored scalar types. Keep production converters and materializers in the path being tested. Apply actual migrations with `MigrateAsync` or `IMigrator` when testing schema compatibility. Use EF-generated schema for test-only tables and a disposable database for every schema-changing test.
- Use a scoped interceptor or a disposable service control to exercise failures. Label injected failures as simulated and assert that the fault fired. An interceptor may read EF-generated command text for query-shape assertions.
- Keep handwritten SQL, raw EF commands, direct ADO.NET commands, and SQL scripts out of application code, tests, provisioning and examples. CI runs `pwsh -File .github/scripts/check-ef-only.ps1`. Its existing schema metadata exceptions cover the SQL Server defaults and filtered indexes carried by the current model and migration history. Use structured EF migration operations for new schema changes.

### Audit persisted coupons and place names

Before deploying the materialization checks, use a read-only EF Core context and an account with read access to `DiscountCoupons`, `Cities` and `Provinces`. Map the rows to primitive storage types, as in the `StoredRowsContext` fixture in `DiscountCouponPersistenceTests`. For an audit, map the inspected values as nullable so an unexpected null can be reported. Stream ID and column projections with `AsNoTracking` and `AsAsyncEnumerable`. Use a readable replica or a low-traffic window for large tables.

- Report a coupon's ID and each failed rule. Check that the stored percent is present and in the range 0–100, both dates are present and ordered, and each date equals its `Date` component. Check validity independently of today's date.
- Report the table and ID for each invalid or noncanonical place name. Validate the stored name with the domain's `Name.Create`, then compare the canonical value with the stored string using ordinal equality. This applies the same length and whitespace rules as the production materializer.

Review the IDs before rollout. Invalid rows can fail EF materialization.

## Deployment configuration

To require a non-alphanumeric character in passwords, set
`SiteSettings__IdentitySettings__PasswordRequireNonAlphanumeric=true`, or set
`SiteSettings:IdentitySettings:PasswordRequireNonAlphanumeric` in JSON
configuration. The legacy spelling `PasswordRequireNonAlphanumic` still binds
in both configuration formats. If both keys are present, the corrected key
wins even when it is `false`. The template leaves the corrected key at
`null` to allow a legacy override. If both keys are unset, the default is
`false`. Use a Boolean when setting either key.

Populate the following environment variables from the deployment secret store or inject the equivalent ASP.NET Core configuration keys. Use the same JWT settings across all replicas and restart all replicas when rotating them.

| Environment variable | Value |
| --- | --- |
| `ConnectionStrings__SqlServer` | SQL Server connection string with an explicit server and database |
| `SiteSettings__JwtSettings__SecretKey` | Independent, randomly generated signing key of at least 32 UTF-8 bytes |
| `SiteSettings__JwtSettings__EncryptKey` | Base64 encoding of exactly 16 independently generated random bytes |
| `SiteSettings__JwtSettings__Issuer`, `SiteSettings__JwtSettings__Audience` | Token issuer and audience appropriate for the deployment |
| `SiteSettings__JwtSettings__NotBeforeMinutes`, `SiteSettings__JwtSettings__ExpirationMinutes` | Nonnegative activation delay and a strictly greater lifetime in minutes |
| `SiteSettings__IdentitySettings__PasswordRequiredLength`, `SiteSettings__LoginUrl` | Positive Identity password length and relative API login URL |
| `SiteSettings__RedisSettings__IsEnabled`, `SiteSettings__RedisSettings__Connection`, `SiteSettings__RedisSettings__Password` | Optional Redis enable flag, connection configuration and password. Supply any Redis credentials through the secret store. |

JWT keys and the SQL connection string have empty placeholders in the checked-in settings. Cluster logging uses the Console sink by default. To opt in to Elasticsearch, provision the ECS template and data stream as a separate deployment task. Set `Logging__Elasticsearch__Enabled=true`, `Logging__Elasticsearch__Endpoint=<https-origin>` and `Logging__Elasticsearch__Namespace=<environment>`. Inject `Logging__Elasticsearch__ApiKey` from the secret store as the encoded API key. Keep `Logging__Elasticsearch__Bootstrap` off for the runtime writer. [Step 16A setup](step-16-api-and-logging.md#elasticsearch-migration-in-16a)

From the published API directory, run the applicable commands as separate jobs. Each provisioning command takes one argument and exits without serving HTTP. Use a migration identity with schema permissions, a bootstrap identity with account and role data permissions, and a runtime identity with only the permissions the API needs. Run one migration job at a time against the target database. [EF Core migration deployment guidance](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)

```sh
dotnet Api.dll --migrate
dotnet Api.dll --bootstrap
dotnet Api.dll
```

`--migrate` applies pending migrations. `--bootstrap` requires the current schema and ensures the Admin and User roles exist. `--bootstrap-admin` ensures the same roles first, then provisions the requested admin in the same transaction. An active admin with the supplied username and email is accepted as already provisioned. A conflicting account requires manual review.

### Optional administrator

Use the following settings exclusively for the `dotnet Api.dll --bootstrap-admin` job. In local development, the equivalent command is `dotnet run --project src/Api --no-launch-profile -- --bootstrap-admin`. Environment variables use double underscores. Local User Secrets use colons in their place.

| Environment variable | Value |
| --- | --- |
| `BootstrapAdmin__Username` | Explicit new username, 8–20 letters, digits, underscores or hyphens |
| `BootstrapAdmin__Password` | A unique password generated in a password manager, 16–20 letters, digits, underscores or hyphens, with at least 10 distinct characters, uppercase, lowercase and digits. It must also meet the deployment's Identity password policy. |
| `BootstrapAdmin__Email`, `BootstrapAdmin__PhoneNumber` | Explicit email address and 11-digit phone number beginning with `09` |
| `BootstrapAdmin__FirstName`, `BootstrapAdmin__LastName` | Explicit names |
| `BootstrapAdmin__Gender` | Profile gender code, `0` for male or `1` for female |
| `BootstrapAdmin__BirthDate` | Profile birth date in `yyyy-MM-dd` format |

Inject the password through the secret store or local User Secrets. Remove the bootstrap inputs from the job environment or local configuration after use. To repeat bootstrap for verification, use the same disposable inputs. Use the account password reset process for later rotations.

## Permission checks

With `SiteSettings__UseTokenClaim=false`, protected actions default to a fresh database read of direct user permissions and permissions from assigned roles. `Account.Revoke` and other actions without `AllowPermissionCaching = true` use this path even when Redis and permission caching are enabled. A failed SQL permission lookup denies access with HTTP 403.

With `SiteSettings__UseTokenClaim=true`, permissions are captured when an access JWT is issued. An already-issued JWT retains its permissions until its `exp` time, set by `SiteSettings__JwtSettings__ExpirationMinutes` from issuance and validated with zero clock skew. Signing in or refreshing issues a new JWT using current permissions. Removing a permission alone does not revoke already-issued JWTs.

### Optional Redis permission cache

Set `SiteSettings__PermissionCache__IsEnabled=true` and `SiteSettings__RedisSettings__IsEnabled=true` to enable caching for explicitly marked actions in database mode. Currently, only `WeatherForecast.Get` is marked. `SiteSettings__PermissionCache__AbsoluteTtlSeconds` defaults to 30 and accepts 1 through 60 seconds when caching is enabled. Redis stores one set of effective permission values per application, environment, user ID and claim type, including empty sets. The repository has no tenant dimension. Use the same Redis primary and `SiteSettings__RedisSettings__InstanceName` across replicas and Identity provisioning commands for the same SQL database. Use a distinct instance name for each separate SQL database sharing Redis.

Eligible checks in the same request share a lookup. Across replicas, a short Redis lease coalesces cold reads. The absolute lifetime starts before the SQL read, and hits leave the expiry intact. An inaccessible or unusable cache falls back to the existing SQL query. Bearer tokens are excluded from the cache.

Committed EF Identity writes to user claims and user-role membership invalidate that user's generation. Committed role claim changes and role deletions invalidate the shared generation. User deletion invalidates the user's generation. Publication checks both generations and the refill lease atomically, so a read started under an invalidated generation cannot republish its result. A cache authorization already decided before invalidation can proceed.

Tracked permission changes commit an invalidation message with the Identity write. The API attempts Redis invalidation immediately after commit and the outbox worker retries delivery. If Redis invalidation fails, the API logs a localized error and increments `permission_cache.invalidation.failures` on the `Infrastructure.PermissionCache` meter, tagged with `scope=users` or `scope=all`. Cached grants and denials can persist until the old snapshot expires. The default bound is 30 seconds from refill start. See the [Persian 17G operations guide](step-17g-permission-outbox.md).

After a bulk LINQ write or a transaction committed outside EF's transaction interceptor, call `RedisPermissionCache.InvalidateUsersAfterCommitAsync` for known affected users or `InvalidateAllAfterCommitAsync` for a role claim change or an unknown affected set. Supply the same Redis namespace as the readers. Both methods report whether Redis acknowledged the operation and can be retried after a Redis failure. For an operator repairing an out-of-band change after commit, use the same generation keys on the Redis primary. For example, with the default instance name, app name and production environment:

```text
DEL permissions:v1:{SampleTemplate_|Api|Production}:generation
```

For a write affecting a single known user, delete that user's generation after SQL commits. Format the user ID as 32 lowercase hexadecimal digits without hyphens:

```text
DEL permissions:v1:{SampleTemplate_|Api|Production}:user:00112233445566778899aabbccddeeff:generation
```

Use the namespace prefix values for your deployment. URI-escape the instance, application and environment separately, in that order. Keep the braces and pipe separators literal so keys in the namespace share a Redis Cluster hash slot. During rollout, enable invalidation on all Identity writers sharing the cache before relying on notifications. Invalidate the generation when lowering the TTL so snapshots created with the earlier lifetime are discarded. Keep actions that require immediate revocation on fresh SQL authorization.

### Permission cache verification

`AccountLifecycleTests` exercises both database and token claim modes using disposable SQLite data. Database claim mode uses a simulated permission-read failure in place of removing the claims table. The two Redis cases are skipped unless `STEP6_TEST_REDIS_ENDPOINT` points to a disposable Redis instance. Set `STEP6_TEST_REDIS_PASSWORD` if that instance requires a password.

`AccountPersistenceTests` and `DiscountCouponPersistenceTests` use databases created and migrated on SQL Server. Set `PERSISTENCE_TEST_SQL` and `COUPON_TEST_SQL` to disposable SQL Server connection strings with database creation and removal rights. The coupon rollback fixture uses an EF-generated outbox foreign key to restrict discount percentages to 0–39 and checks the actual SQL Server constraint error after the coupon insert.

`PermissionCacheTests` uses real SQL Server and Redis with isolated SQL databases and two API hosts. Run the complete Release suite with the disposable-service runner. It provisions SQL Server, standalone Redis and a three-primary Redis Cluster, with temporary credentials and Docker-assigned loopback ports. The pause, ACL fault and outage cases use the runner's dedicated containers. The runner saves TRX reports in a unique directory and fails if a selected suite is empty or has skipped or failed tests.

```powershell
pwsh -NoProfile -File tests/Run-PermissionCacheCluster.ps1
dotnet test tests/Api.IntegrationTests -c Release --filter 'Integration!=RealService'
```

The second command runs the integration tests that use in-process substitutes. The full CI job also runs the SQL Server and Redis suites and uploads the reports as `release-test-results`. See the [17H coverage matrix](17H-verification.md).

### Release coverage

Run from the repository root with the SDK from `global.json`, PowerShell 7.2 or later, and Docker in Linux-container mode.

```powershell
dotnet restore sample-ddd-template.sln -warnaserror -p:NuGetAudit=true -p:NuGetAuditMode=all
dotnet build sample-ddd-template.sln -c Release --no-restore -warnaserror
pwsh -NoProfile -File tests/Test-CoverageGate.ps1
pwsh -NoProfile -File tests/Run-PermissionCacheCluster.ps1 -NoBuild -ResultsDirectory (Join-Path ([IO.Path]::GetTempPath()) 'sample-ddd-release')
```

The full runner collects Coverlet JSON for unit and integration tests, including the live SQL Server, Redis and Redis Cluster cases. It applies the same line thresholds to the repository and the instance generated by `dotnet new`. Domain requires 90%, Application 85% and SharedKernel 80%. Api and Infrastructure have coverage reports. Branch coverage is reported independently. Each executable line contributes once per assembly and source file. Resource designers and migrations are included.

Open `coverage/index.html` and `generated/coverage/index.html` under the printed run directory. Both contain links to per-file summaries, and each coverage directory contains per-assembly Cobertura XML and a JSON summary. CI publishes these alongside the original Coverlet JSON and TRX files. The published API end-to-end scenarios have their own TRX reports. The coverage gate runs in full mode. For repository results already collected, rerun the merge and gate with `pwsh -NoProfile -File tests/Merge-Coverage.ps1 -ResultsDirectory <run-directory>`. See the [17K measurements](17K-coverage-verification.md).

### Published API end-to-end tests

```powershell
pwsh -NoProfile -File tests/Run-PermissionCacheCluster.ps1 -EndToEndOnly
```

The runner publishes Release and tests the API over HTTP on a loopback Kestrel port with disposable SQL Server and Redis. It runs two fresh database scenarios and one preceding-schema upgrade against both the repository and an instance created by `dotnet new` using a temporary template and hive. The full Release run includes these scenarios. The reports are `e2e-repository.trx` and `e2e-generated.trx`. Failed scenarios save sanitized diagnostic logs with their reports.

### Optional OpenTelemetry

Set `Telemetry__Enabled=true` to collect API metrics and traces. Set `Telemetry__OtlpEndpoint` explicitly to export them over OTLP HTTP/protobuf. [Step 17G3 configuration and data policy](step-17g3-opentelemetry.md)

### Metrics only

On Windows with Docker Desktop in Linux-container mode, create the Prometheus data directory and start the two observability services. Use the existing Compose `.env` setup for interpolation. If you set `SAMPLE_DATA_ROOT`, create its `prometheus` subdirectory instead. The container user needs write access to that directory.

```powershell
New-Item -ItemType Directory -Force D:/Docker/SampleTemplate/prometheus
$env:SAMPLE_OBSERVABILITY_MODE = 'metrics'
docker compose --profile observability config --quiet otel-collector prometheus
docker compose --profile observability up -d --wait otel-collector prometheus
$env:Telemetry__Enabled = 'true'
$env:Telemetry__OtlpEndpoint = 'http://127.0.0.1:4318'
# Start the Windows API from this session with your normal SQL and JWT settings.
```

Use the configured `OTLP_HTTP_PORT` in the API endpoint if you override the default. The API posts metrics and traces to the same loopback listener. In metrics-only mode, the Collector serves metrics on port 8889 inside the observability network and discards traces locally. Prometheus stores metrics under the data directory with 15-day and 2 GiB retention limits. The size limit applies to persisted blocks, so allow additional disk for the WAL and head data.

Open [Prometheus](http://127.0.0.1:9090), check [Targets](http://127.0.0.1:9090/targets) and review [Alerts](http://127.0.0.1:9090/alerts). Substitute `PROMETHEUS_PORT` if customized. `/-/ready` checks Prometheus readiness and `up{job="otel-collector"}` checks the scrape. API series appear after it handles traffic and exports a batch. Enable the outbox dispatcher and permission cache separately to see their metrics. Alerts are evaluated and displayed locally.

| Query | Interpretation |
| --- | --- |
| `sum(rate(http_server_request_duration_seconds_count{job="otel-collector"}[5m]))` | API requests per second |
| `sample_template:outbox_backlog:max` | Shared database backlog, using the maximum fresh worker sample |
| `sample_template:outbox_oldest_pending_age_seconds:max` | Oldest pending age in seconds |
| `delta(sample_template:outbox_backlog:max[10m])` | Estimated growth of the shared backlog over ten minutes |
| `sum(increase(outbox_dead_letters_total{job="otel-collector"}[10m]))` | New dead-letter transitions in ten minutes |
| `sum(increase(outbox_lost_leases_total{job="otel-collector"}[10m]))` | Outbox renewal or completion attempts rejected by the ownership check |
| `sum by (scope) (increase(permission_cache_invalidation_failures_total{job="otel-collector"}[10m]))` | Failed Redis invalidation attempts by scope |
| `60 * sum(rate(permission_cache_sql_fallbacks_total{job="otel-collector"}[5m]))` | Direct SQL fallback attempts per minute after a cacheable lookup, excluding normal refills and intentional cache bypass |

Use this profile for API workers sharing one outbox database. The backlog rules ignore worker samples aged two minutes or more. A missing backlog series can indicate that the dispatcher is disabled or SQL sampling stopped. Counter rates and increases are estimates and need a baseline sample. An event recorded before the first scrape of its counter series can be missed. Review and tune the local thresholds in [alerts.yml](../observability/alerts.yml) for your workload.

```powershell
docker compose --profile observability exec prometheus promtool check config /etc/prometheus/prometheus.yml
docker compose --profile observability exec prometheus promtool test rules /etc/prometheus/alerts.test.yml
```

For console-only operation, leave telemetry and Elasticsearch disabled and start the API normally. To stop observability, clear the API's OTLP endpoint, restart the API and run `docker compose --profile observability stop grafana jaeger prometheus otel-collector`.

### Full observability with Jaeger

Use the same Compose project and API settings as in the Prometheus setup. Create the Grafana directory and set its password as described below before starting the full profile. Use `jaeger` for the Collector's trace exporter and Grafana's trace data source.

```powershell
$env:SAMPLE_OBSERVABILITY_MODE = 'jaeger'
docker compose --profile observability config --quiet
docker compose --profile observability up -d --wait --wait-timeout 240
# To also include Elasticsearch, set ELASTIC_PASSWORD and use both profiles.
docker compose --profile logging --profile observability up -d --wait --wait-timeout 240
```

The API uses one OTLP HTTP/protobuf base address, `http://127.0.0.1:4318` by default. The Collector forwards `/v1/traces` to `jaeger:4317` using OTLP/gRPC on the private Compose network. It serves samples received on `/v1/metrics` at `otel-collector:8889` for the existing Prometheus scrape. The Jaeger UI is its only published port, bound to `127.0.0.1:16686`. Both telemetry paths stay local and application logs stay in Serilog.

Jaeger holds up to 10,000 traces in memory. Older traces can be evicted at capacity, and restarting Jaeger clears that memory. During an outage the Collector retries within its in-memory queue and retry limits. Delivery is best effort, so traces can be lost and a retry after a lost acknowledgement can repeat a batch. The API and Prometheus scrape can continue while Jaeger is unavailable. [Jaeger all-in-one documentation](https://www.jaegertracing.io/docs/2.23/getting-started/)

For a disposable smoke test, temporarily launch the API with `Telemetry__TraceSampleRatio=1`. Make a versioned request against the disposable database, such as `POST /api/v1/account/login` with a synthetic account. Find the same trace ID from Serilog or a supplied W3C `traceparent` in the [Jaeger UI](http://127.0.0.1:16686). Look for `sql.execute` and, on permission-cache requests that use Redis, `redis.lookup` under the HTTP span. A cache hit can skip SQL. Recheck `up{job="otel-collector"}` and restore the previous sample ratio before restarting the API. The [17G3 data policy](step-17g3-opentelemetry.md) covers the span and metric attributes. Deferred Outbox delivery has no automatic HTTP-to-worker trace continuity.

To run Jaeger without Grafana, use `SAMPLE_OBSERVABILITY_MODE=jaeger` and select `otel-collector prometheus jaeger` explicitly with `docker compose --profile observability up -d --wait`. If Grafana was running in this project, stop it with `docker compose --profile observability stop grafana`.

### Dashboards without Jaeger

Compose pins Grafana OSS 13.4.1 by digest. Before starting Grafana, set a random local `GRAFANA_ADMIN_PASSWORD` in the private `.env` with at least 16 characters and uppercase, lowercase, digits and symbols. The password initializes the `admin` login on a fresh data directory. Change an existing user's password in Grafana and update `.env` as needed. Editing `.env` alone leaves the stored password in place.

Create the Prometheus and Grafana data directories under the same `SAMPLE_DATA_ROOT` as in `.env`. The Grafana container user (UID 472) needs write access to its directory. Stop or recreate Grafana using the same data root to retain users and preferences.

```powershell
$dataRoot = 'D:/Docker/SampleTemplate'  # Match SAMPLE_DATA_ROOT in .env
'prometheus', 'grafana' | ForEach-Object {
    New-Item -ItemType Directory -Force -Path (Join-Path $dataRoot $_) | Out-Null
}
$env:SAMPLE_OBSERVABILITY_MODE = 'metrics'
docker compose --profile observability config --quiet otel-collector prometheus grafana
docker compose --profile observability up -d --wait otel-collector prometheus grafana
```

Open [Grafana](http://127.0.0.1:3000), sign in as `admin`, and open **Sample Template · Local observability** from **Dashboards**. Grafana and Jaeger publish only on loopback. Set `GRAFANA_PORT` or `JAEGER_PORT` in `.env` to change their host ports. The bundled data sources and panels require no runtime plugin downloads. Anonymous access, external usage reporting and update checks are disabled. Dashboard JSON and provisioning YAML live in [observability/grafana](../observability/grafana) and mount read-only.

The dashboard queries Prometheus at `http://prometheus:9090` over the observability network. Use the API telemetry settings above, then send a few requests and allow time for export and at least two scrapes. The request rate and latency use the ASP.NET Core duration histogram. The status chart groups requests by `http_response_status_code`. The counter charts show lost leases, dead letters, permission SQL fallback and Redis invalidation failures. An absent counter can indicate that the feature is disabled or its series has yet to be emitted.

The two Outbox stats use the existing freshness-filtered recording rules. A fresh zero is a valid sample. **Stale** means the observed workers last sampled SQL at least two minutes ago. **No worker sample** covers a disabled dispatcher, a worker that has yet to sample, and samples that have expired from the Collector. The metrics cannot distinguish those cases once the series disappears. Check **Collector scrape** separately. A data-source error indicates Grafana could not query Prometheus. **Active Prometheus alerts** displays the alert name and state, with amber for pending and red for firing. The rules live in [alerts.yml](../observability/alerts.yml).

In tracing mode Grafana provisions **Sample Template Jaeger** at `http://jaeger:16686` on the observability network. In Grafana Explore, select that data source, choose **Trace ID**, paste the sampled request's ID and run the query to inspect its spans. For service, operation and time-range search, open the [Jaeger UI](http://127.0.0.1:16686) and select `sample-ddd-template`. Grafana 13.4.1 bundles Jaeger data source 13.0.9. Compose enables the experimental `jaegerEnableGrpcEndpoint` toggle for health, service and operation discovery and Trace ID lookup. **Explore → Search still returns 404** from a retired Jaeger route. To search by service and operation, use Jaeger UI or run this PowerShell 7.2+ command from the repository root. Enter your local Grafana credentials at the prompt.

```powershell
./observability/Find-GrafanaTrace.ps1 -Service sample-ddd-template -Operation 'HTTP server' -Minutes 15
```

The command queries Jaeger v3 through Grafana's existing data source proxy over loopback. With a custom port, pass `-GrafanaPort`. Omit `-Operation` for all operations. A search with no matches returns no rows. Copy a returned ID into Explore → Trace ID. Allow a few seconds for export. [17G6B verification](17G6B-verification.md)

For direct lookup, copy the trace ID from Serilog or the 32 hexadecimal characters in the trace ID field of its W3C `traceparent`. In Grafana **Explore**, select **Sample Template Jaeger**, select **Trace ID**, paste the ID and run the query. Exemplars are disabled in the API, so the metric charts have no automatic trace links. Deferred Outbox workers do not carry the originating HTTP trace context.

### Switch modes and roll back observability

Run the following commands with the same Compose project and data paths. Switching to dashboards-only recreates the Collector with its `nop` trace exporter and removes the template's Jaeger data source from the existing Grafana database. Compose leaves unselected running services up, so stop Jaeger after the mode change.

```powershell
$env:SAMPLE_OBSERVABILITY_MODE = 'metrics'
docker compose --profile observability up -d --wait otel-collector prometheus grafana
if ($LASTEXITCODE -ne 0) { throw 'Observability mode switch failed' }
docker compose --profile observability stop jaeger

# From dashboards-only to metrics-only.
docker compose --profile observability stop grafana
docker compose --profile observability up -d --wait otel-collector prometheus

# Back to full tracing. Omit logging unless you also want Elasticsearch.
$env:SAMPLE_OBSERVABILITY_MODE = 'jaeger'
docker compose --profile observability up -d --wait --wait-timeout 240

# Return to the default stack.
docker compose --profile observability stop grafana jaeger prometheus otel-collector
docker compose --profile logging stop elasticsearch
docker compose up -d --wait --wait-timeout 240
```

To roll back the Compose definition, stop the current project without removing volumes and use the previous Compose definition from a separate worktree. Set `$project` to this stack's existing project name, and set `$localEnv` to the absolute path to its private `.env`. Run these commands from the current repository root. This restores the previous default stack. Use `--profile logging` to restore Elasticsearch as well. For an older Grafana, use a separate pre-upgrade backup of its data directory. Keep the 13.4.1 database for the current image.

```powershell
$localEnv = (Resolve-Path .env).Path
$project = 'sample-ddd-template'  # Match the existing project name.
docker compose --env-file $localEnv -p $project --profile logging --profile observability down
if ($LASTEXITCODE -ne 0) { throw 'Stopping the current stack failed' }
git worktree add --detach ../sample-ddd-template-pre-17g6a ffa63c8
docker compose --env-file $localEnv -p $project -f ../sample-ddd-template-pre-17g6a/docker-compose.yml up -d --wait --wait-timeout 240
```

Open the architecture map directly in a browser to switch between English and Persian. [Architecture map](architecture.svg) · [Grafana Docker configuration](https://grafana.com/docs/grafana/latest/setup-grafana/configure-docker/) · [Jaeger data source](https://grafana.com/docs/grafana/latest/datasources/jaeger/)

## Cutover and rollback

1. Treat previously committed JWT keys, logging credentials and default admin passwords as exposed. Generate fresh independent JWT keys, revoke and replace the old logging credentials, and rotate any reused credentials, including SQL Server or Redis credentials if exposed. Update the secret store and remove obsolete deployment overrides.
2. Audit existing admin accounts and Admin role assignments in each deployed database. Review ownership, permissions and sign-in activity for accounts created by the old bootstrap. Disable or remove unauthorized accounts, reset retained passwords and revoke affected sessions and refresh tokens. Record the review and rotation.
3. Coordinate deployment across replicas. The new encryption key format is Base64, and previous access tokens will fail after key rotation. Plan for users to sign in again. Confirm the optional log sink works if the deployment uses it.
4. Take a backup before applying migrations. Application rollback leaves database migrations, roles and accounts in place. Review schema compatibility and account changes before rollback. Rolling back to a build with startup provisioning can reintroduce DDL and default-admin creation. Keep the replacement secrets in the secret store and use a rollback build with the secure startup behavior.

## Refresh-session migration

Stop API instances that use the old schema, then run `dotnet Api.dll --migrate` with the new build before starting the API. `ProtectRefreshSessions` removes the old plaintext refresh-token and expiration columns. Existing accounts must sign in again to get a new refresh token. The API keeps one refresh session per account and stores a SHA-256 digest and a seven-day UTC expiration. A successful sign-in replaces the current refresh session, and a successful refresh rotates its token. A successful password change or revoke clears the session. If a password change or revoke returns a concurrency error, retry the operation against the current account state.

Already-issued access JWTs can still authenticate until their original expiration, subject to normal bearer validation and endpoint authorization. This applies after the migration, password change, or revoke when JWT keys and validation settings stay the same. An expired access JWT can accompany a refresh request while the associated refresh session is still valid.

Roll back the schema and application together. The down migration recreates the old columns with empty, expired refresh sessions and discards current digests. Users must sign in again, and the old application will resume storing plaintext refresh tokens. Pre-migration backups can still contain the original plaintext values.

## Transactional outbox

Apply `AddTransactionalOutbox` and `AddOutboxDispatch` with `dotnet Api.dll --migrate`. A successful password change commits the account update, refresh-session revocation and outbox row together. The existing domain-event handler logs after commit. Enable the hosted demo dispatcher with `SiteSettings__OutboxDispatcher__IsEnabled=true` after migrating. It defaults to off, and writes continue to enqueue messages while it is off.

The dispatcher explicitly registers `identity.password-changed` version `1`. The JSON body contains `userId` and `occurredAtUtc`. The process-local test transport records the last 256 delivery IDs. The durable demo consumer records a local effect and its receipt in one EF transaction. The [dispatcher runbook](step-17f-outbox-dispatch.md) covers delivery guarantees, replay, retention and rollback.

## API V2 and migration from V1

Use `/api/v2/…` or add `?api-version=2` to `/api/account/…` and `/api/weatherforecast` to select V2. Requests to those routes without a version return HTTP 400. Existing clients can keep calling `/api/v1/…` for their current success formats. Swagger opens V2 by default and offers both versioned descriptions.

| Method and route after `/api/v{version}` | V1 success | V2 success |
| --- | --- | --- |
| `POST /account/register` | `204` | `200`, result without data |
| `POST /account/login` | Form request, `200` with token fields at the top level | JSON request, `200` with token fields under `data` |
| `POST /account/refresh` | `200`, result with token under `data` | `200`, result with token under `data` |
| `POST /account/revoke/{userid}` | `204` | `200`, result without data |
| `POST /account/changepassword` | `204` | `200`, result without data |
| `GET /weatherforecast` | `200`, forecast array at the top level | `200`, forecast array under `data` |

V2 login takes `application/json` with `userName` and `password`. The token fields are `access_token`, `refresh_token`, `token_type` and `expires_in` in both versions. Keep `SiteSettings__LoginUrl` pointed at the compatible form endpoint, which defaults to `/api/v1/account/login`. Swagger's OAuth password flow uses this URL with either API document, and the issued bearer token works with both versions.

A V2 success without data looks like `{"isSuccess":true,"successes":[],"errors":[]}`. When the endpoint returns data, the result also has a `data` property. Continue checking the HTTP status first and read the appropriate payload shape for the requested version.

Application-generated API failures in both versions return JSON with `isSuccess: false`, `successes` and Persian messages in `errors`. Clients that read Problem Details fields such as `title` or `detail` should switch to `errors`. Status codes and protocol headers still determine HTTP behavior. For example, a bearer challenge returns `401` with `WWW-Authenticate`, and an unsupported method returns `405` with `Allow`. Duplicate registration retains `400`. HEAD, `204` and `304` have no body.
