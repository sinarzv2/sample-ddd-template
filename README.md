# Secure startup and provisioning

The API validates its configuration before accepting requests. Web startup leaves the schema and accounts untouched. Run migrations and bootstrap as explicit deployment jobs against the intended database.

## Local development

Run these commands from the repository root in PowerShell 7. Start Docker Desktop in Linux container mode on an x64 Windows host. Compose runs SQL Server Developer and Redis. The API runs on Windows. The `logging` profile adds one Elasticsearch node.

The images are pinned to SQL Server 2025 CU11 GDR1 on Ubuntu 24.04, Redis 8.12.2 on Alpine 3.23, and Elasticsearch 8.19.27. The existing Serilog sink uses Elasticsearch.Net 7.17.5 and supports Elasticsearch 8. [Microsoft image tags](https://mcr.microsoft.com/v2/mssql/server/tags/list) · [Redis image tags](https://hub.docker.com/_/redis) · [Elastic Docker image](https://www.elastic.co/guide/en/elasticsearch/reference/8.19/docker.html) · [Serilog sink compatibility](https://github.com/serilog-contrib/serilog-sinks-elasticsearch)

### Prepare storage and credentials

```powershell
docker info --format '{{.OSType}} {{.Architecture}}'
docker compose version
if (-not (Test-Path -LiteralPath .env)) { Copy-Item .env.example .env -ErrorAction Stop }
$dataRoot = 'D:/Docker/SampleTemplate'
'sqlserver', 'redis', 'elasticsearch' | ForEach-Object {
    New-Item -ItemType Directory -Force -Path (Join-Path $dataRoot $_) | Out-Null
}
```

In `.env`, set `ACCEPT_EULA=Y` after reviewing and accepting the SQL Server license. Developer edition is for development and testing. Supply separate, strong local values for `MSSQL_SA_PASSWORD` and `REDIS_PASSWORD`. SQL Server requires at least eight characters with characters from at least three of uppercase, lowercase, digits and symbols. Single-quote passwords in `.env` to preserve literal characters such as `$`. Use a long random alphanumeric Redis password so it can also be used in the API's comma-delimited connection setting. Supply `ELASTIC_PASSWORD` only if you plan to use the logging profile. Keep the file private and out of Git. Use only `config --quiet` to validate configuration with real credentials. Print selected inspect fields rather than the container environment. [SQL Server container quickstart and license](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker?view=sql-server-linux-ver17)

| Default Windows source | Container destination |
| --- | --- |
| `D:/Docker/SampleTemplate/sqlserver` | `/var/opt/mssql` |
| `D:/Docker/SampleTemplate/redis` | `/data` |
| `D:/Docker/SampleTemplate/elasticsearch` | `/usr/share/elasticsearch/data` |

Set `SAMPLE_DATA_ROOT` to an absolute path for CI or disposable tests, using forward slashes on Windows. Create the same subdirectories under that root on the Docker daemon's host. For isolation, use a unique project name with `docker compose -p <project>`, an empty test root, and unused `SQLSERVER_PORT`, `REDIS_PORT` and `ELASTICSEARCH_PORT` values. Apply the same overrides to every command for that project. The default published ports are 1433, 6379 and 9200, all on `127.0.0.1`.

### Start and check the dependencies

```powershell
docker compose config --quiet
docker compose up -d --wait --wait-timeout 240
docker compose ps
docker compose exec -T sqlserver sh -ec 'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U sa -C -b -Q "SET NOCOUNT ON; SELECT 1"'
docker compose exec -T redis sh -ec 'export REDISCLI_AUTH="$REDIS_PASSWORD"; exec redis-cli -e PING'
```

For Elasticsearch, set its password in `.env`, then use the following commands. The node serves authenticated HTTP on loopback for local development. Its health check waits for yellow or green. A single node can remain yellow when indices have replica shards. [Elastic Docker configuration and host requirements](https://www.elastic.co/guide/en/elasticsearch/reference/8.19/docker.html)

```powershell
docker compose --profile logging config --quiet
docker compose --profile logging up -d --wait --wait-timeout 240
docker compose --profile logging ps
```

If a mount fails, confirm that the selected Docker context points to Docker Desktop, that the drive is online and available to Docker Desktop, and that each source exists. With WSL 2, check that Docker Desktop can access the Windows path. With the Hyper-V backend, grant access to the folder under Docker Desktop **Settings → Resources → File sharing** if required. The source must allow writes by the container's service user. The pinned SQL Server image runs as UID and GID 10001. Elasticsearch uses UID 1000 with group 0. The official Redis entrypoint prepares ownership for its `redis` user before dropping privileges. Check Windows ACLs on the specific folders, or Linux ownership and mode if using a Linux test root. Keep existing data directories intact when investigating permission errors. [Docker Desktop WSL 2](https://docs.docker.com/desktop/features/wsl) · [SQL Server bind-mount permissions](https://learn.microsoft.com/en-us/sql/linux/containers/security?view=sql-server-linux-ver17) · [Redis image](https://hub.docker.com/_/redis)

```powershell
Test-Path 'D:/Docker/SampleTemplate/sqlserver' -PathType Container
$id = docker compose ps --all --quiet sqlserver
if ($id) {
    docker inspect --format '{{range .Mounts}}{{println .Type .Source .Destination .RW}}{{end}}' $id
    docker inspect --format '{{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' $id
}
docker compose logs --tail 40 sqlserver
```

Repeat with `redis` or `elasticsearch` as needed, using `--profile logging` for Elasticsearch. Check for `bind source path does not exist`, `Mounts denied`, or permission errors such as `EACCES` and `AccessDeniedException`. Docker Desktop may represent the source as a Linux path under `/run/desktop/mnt/host/`. Each data mount should be a writable `bind` from the intended Windows directory. If Elasticsearch reports a low `vm.max_map_count`, apply Elastic's Docker Desktop instructions for the active backend. Compose requires the source folders to exist and uses no named volumes. [Docker bind mounts](https://docs.docker.com/engine/storage/bind-mounts/) · [Elastic Docker host requirements](https://www.elastic.co/guide/en/elasticsearch/reference/8.19/docker.html)

If SQL Server exits with an `AppLoader.exe` fatal error before it opens port 1433, check the mapped `sqlserver/log` directory. On the tested Docker Desktop WSL 2 engine, the Windows bind mounted as `9p`. SQL Server tried to open a temporary file with `O_TMPFILE` under `/var/opt/mssql/.system/system` and the filesystem returned `EOPNOTSUPP` (errno 95). Running as root reproduced the failure. Compose settings and Windows ACL changes cannot add that filesystem operation. Microsoft lists ext4 and XFS for Linux SQL Server database storage. [SQL Server on Linux requirements](https://learn.microsoft.com/en-us/sql/linux/sql-server-linux-setup?view=sql-server-ver17) · [SQL Server container troubleshooting](https://learn.microsoft.com/en-us/sql/linux/containers/troubleshoot)

The same image passed startup and data recreation checks with a native Linux bind source. For an isolated comparison, set `SAMPLE_DATA_ROOT` explicitly to a fresh directory on a native Linux filesystem visible to the daemon, such as a directory in a Docker-integrated WSL distribution. Run Compose from that distribution and keep the API on Windows. The Windows default remains `D:/Docker/SampleTemplate`. Changing the root selects a different set of data files. [Docker Desktop WSL 2 filesystem guidance](https://docs.docker.com/desktop/features/wsl/best-practices/)

### Configure and run the Windows API

Compose reads `.env` for its containers. Supply the connection settings and credentials separately to the host API through the current PowerShell session or Development User Secrets. Use the same credentials and published ports as Compose. The API project targets .NET 7 and already has a User Secrets ID. Its Development settings load User Secrets from outside the repository. [Microsoft User Secrets documentation](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-7.0)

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

$redisPassword = Read-Host -MaskInput 'Local Redis password from .env'
$env:SiteSettings__RedisSettings__IsEnabled = 'true'
$env:SiteSettings__RedisSettings__Connection = "127.0.0.1:${redisPort},password=$redisPassword"
Remove-Variable redisPassword

@{
    'SiteSettings:JwtSettings:SecretKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    'SiteSettings:JwtSettings:EncryptKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
} | ConvertTo-Json -Compress | dotnet user-secrets set --project src/Api
```

Run the User Secrets setup once for each local environment. Rerunning it rotates both local JWT keys. User Secrets are intended for development and are stored unencrypted in the user profile. [Microsoft User Secrets documentation](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-7.0)

The Redis multiplexer reads the password from `SiteSettings__RedisSettings__Connection`. Setting `SiteSettings__RedisSettings__Password` alone does not authenticate that multiplexer. The built-in in-memory cache is selected when `SiteSettings__RedisSettings__IsEnabled=false`.

With the logging profile off, start the API with the checked-in Console sink and leave the Elasticsearch sink variables unset. To opt in, wait for Elasticsearch to be healthy, then set the following values in the API's PowerShell session. The Basic header is a credential, so keep it private. The `elastic` and `sa` credentials in these examples are for local development only. [Serilog Elasticsearch sink configuration](https://github.com/serilog-contrib/serilog-sinks-elasticsearch)

```powershell
$elasticPort = 9200  # Match ELASTICSEARCH_PORT in .env
$elasticPassword = Read-Host -MaskInput 'Local Elasticsearch password from .env'
$elasticAuth = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("elastic:${elasticPassword}"))
$env:Serilog__Using__1 = 'Serilog.Sinks.Elasticsearch'
$env:Serilog__WriteTo__1__Name = 'Elasticsearch'
$env:Serilog__WriteTo__1__Args__nodeUris = "http://127.0.0.1:$elasticPort"
$env:Serilog__WriteTo__1__Args__indexFormat = 'sample-ddd-local-{0:yyyy.MM.dd}'
$env:Serilog__WriteTo__1__Args__autoRegisterTemplate = 'false'
$env:Serilog__WriteTo__1__Args__connectionGlobalHeaders = "Authorization=Basic $elasticAuth"
Remove-Variable elasticPassword, elasticAuth
```

Run migrations and role bootstrap once the dependency checks pass. Confirm the connection targets your local development database before applying migrations. Run the API after both commands succeed.

```powershell
dotnet run --project src/Api --no-launch-profile -- --migrate
if ($LASTEXITCODE -ne 0) { throw 'Migration failed' }
dotnet run --project src/Api --no-launch-profile -- --bootstrap
if ($LASTEXITCODE -ne 0) { throw 'Bootstrap failed' }
dotnet run --project src/Api
```

Stop the host API with Ctrl+C, then run `docker compose --profile logging down`. This stops either variant and leaves the bind-mounted files in place. Keep the same data root on startup. Redis uses AOF. SQL Server retains the initialized `sa` password in its database, so changing `.env` alone can break authentication. If you reset the `elastic` password through Elasticsearch, update both `.env` and the API's sink credentials. Back up the data before applying migrations or changing image versions. Container removal leaves migrations in place, and older images may be unable to open data written by newer versions.

## Deployment configuration

Populate the following environment variables from the deployment secret store or inject the equivalent ASP.NET Core configuration keys. Use the same JWT settings across all replicas and restart all replicas when rotating them.

| Environment variable | Value |
| --- | --- |
| `ConnectionStrings__SqlServer` | SQL Server connection string with an explicit server and database |
| `SiteSettings__JwtSettings__SecretKey` | Independent, randomly generated signing key of at least 32 UTF-8 bytes |
| `SiteSettings__JwtSettings__EncryptKey` | Base64 encoding of exactly 16 independently generated random bytes |
| `SiteSettings__JwtSettings__Issuer`, `SiteSettings__JwtSettings__Audience` | Token issuer and audience appropriate for the deployment |
| `SiteSettings__JwtSettings__NotBeforeMinutes`, `SiteSettings__JwtSettings__ExpirationMinutes` | Nonnegative activation delay and a strictly greater lifetime in minutes |
| `SiteSettings__IdentitySettings__PasswordRequiredLength`, `SiteSettings__LoginUrl` | Positive Identity password length and relative API login URL |
| `SiteSettings__RedisSettings__IsEnabled`, `SiteSettings__RedisSettings__Connection` | Optional Redis enable flag and Redis connection configuration. Supply any Redis credentials through the secret store. |

JWT keys and the SQL connection string have empty placeholders in the checked-in settings. Cluster logging uses the Console sink by default. To opt in to Elasticsearch, configure `Serilog__Using__1=Serilog.Sinks.Elasticsearch`, `Serilog__WriteTo__1__Name=Elasticsearch`, `Serilog__WriteTo__1__Args__nodeUris=<https-endpoint>` and `Serilog__WriteTo__1__Args__autoRegisterTemplate=false`. If Basic authentication is required, inject `Serilog__WriteTo__1__Args__connectionGlobalHeaders` from the secret store in the form `Authorization=Basic <base64-credentials>`. Provision the logging template separately.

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

## Cutover and rollback

1. Treat previously committed JWT keys, logging credentials and default admin passwords as exposed. Generate fresh independent JWT keys, revoke and replace the old logging credentials, and rotate any reused credentials, including SQL Server or Redis credentials if exposed. Update the secret store and remove obsolete deployment overrides.
2. Audit existing admin accounts and Admin role assignments in each deployed database. Review ownership, permissions and sign-in activity for accounts created by the old bootstrap. Disable or remove unauthorized accounts, reset retained passwords and revoke affected sessions and refresh tokens. Record the review and rotation.
3. Coordinate deployment across replicas. The new encryption key format is Base64, and previous access tokens will fail after key rotation. Plan for users to sign in again. Confirm the optional log sink works if the deployment uses it.
4. Take a backup before applying migrations. Application rollback leaves database migrations, roles and accounts in place. Review schema compatibility and account changes before rollback. Rolling back to a build with startup provisioning can reintroduce DDL and default-admin creation. Keep the replacement secrets in the secret store and use a rollback build with the secure startup behavior.
