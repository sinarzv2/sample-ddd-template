# Secure startup and provisioning

The API validates its configuration before accepting requests. Web startup leaves the schema and accounts untouched. Run migrations and bootstrap as explicit deployment jobs against the intended database.

## Local development

Run these commands from the repository root in PowerShell 7. Use a disposable LocalDB database for verification. The API project already has a User Secrets ID. ASP.NET Core loads User Secrets in Development and stores them outside the repository. [Microsoft User Secrets documentation](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-7.0)

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'

@{
    'ConnectionStrings:SqlServer' = 'Server=(localdb)\MSSQLLocalDB;Database=SampleDddDevelopment;Integrated Security=true'
    'SiteSettings:JwtSettings:SecretKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    'SiteSettings:JwtSettings:EncryptKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
} | ConvertTo-Json -Compress | dotnet user-secrets set --project src/Api

dotnet run --project src/Api --no-launch-profile -- --migrate
dotnet run --project src/Api --no-launch-profile -- --bootstrap
dotnet run --project src/Api
```

Run the User Secrets setup once for each local environment. Rerunning it rotates both local JWT keys. User Secrets are intended for development and are stored unencrypted in the user profile. [Microsoft User Secrets documentation](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-7.0)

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
