#requires -Version 7.2
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# EF needs valid startup configuration to construct the model. This comparison is offline.
$settings = @{
    ASPNETCORE_ENVIRONMENT = 'Testing'
    DOTNET_ENVIRONMENT = 'Testing'
    ConnectionStrings__SqlServer = 'Server=127.0.0.1,1;Database=MigrationModelCheck;Integrated Security=true;Connect Timeout=1'
    SiteSettings__JwtSettings__SecretKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    SiteSettings__JwtSettings__EncryptKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
    Logging__Elasticsearch__Enabled = 'false'
    SiteSettings__RedisSettings__IsEnabled = 'false'
    SiteSettings__PermissionCache__IsEnabled = 'false'
    SiteSettings__OutboxDispatcher__IsEnabled = 'false'
    Telemetry__Enabled = 'false'
}
$previous = @{}
Push-Location (Split-Path $PSScriptRoot)
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    dotnet tool restore
    dotnet ef migrations has-pending-model-changes --project src/Infrastructure --startup-project src/Api --configuration Release --no-build
}
finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, ($previous[$key] ?? [NullString]::Value))
    }
    Pop-Location
}
