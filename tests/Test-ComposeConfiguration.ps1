#requires -Version 7.2
param([switch]$PrometheusRules)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$tempRoot = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$scratch = New-Item -ItemType Directory (Join-Path $tempRoot "ddd-compose-$([guid]::NewGuid().ToString('N'))")
$storage = $scratch.FullName.Replace('\', '/')
$settings = @{
    ACCEPT_EULA = 'Y'
    MSSQL_SA_PASSWORD = 'Aa1!' + [guid]::NewGuid().ToString('N')
    REDIS_PASSWORD = [guid]::NewGuid().ToString('N')
    ELASTIC_PASSWORD = ''
    GRAFANA_ADMIN_PASSWORD = ''
    SAMPLE_DATA_ROOT = $storage
    SQLSERVER_DATA_DIR = "$storage/sqlserver"
    SAMPLE_OBSERVABILITY_MODE = 'jaeger'
    COMPOSE_PROFILES = ''
}
$previous = @{}
$compose = @('--file', (Join-Path $PSScriptRoot '../docker-compose.yml'),
    '--env-file', (Join-Path $storage 'compose.env'), '--project-name', $scratch.Name)

try {
    New-Item -ItemType File (Join-Path $storage 'compose.env') | Out-Null
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    docker compose @compose config --quiet
    $env:ELASTIC_PASSWORD = [guid]::NewGuid().ToString('N')
    docker compose @compose --profile logging config --quiet
    $env:GRAFANA_ADMIN_PASSWORD = 'Aa1!' + [guid]::NewGuid().ToString('N')
    docker compose @compose --profile observability config --quiet
    docker compose @compose --profile logging --profile observability config --quiet
    $env:SAMPLE_OBSERVABILITY_MODE = 'metrics'
    docker compose @compose --profile observability config --quiet otel-collector prometheus
    docker compose @compose --profile observability config --quiet otel-collector prometheus grafana
    Write-Output 'Compose validated in all six modes.'

    if ($PrometheusRules) {
        New-Item -ItemType Directory (Join-Path $storage 'prometheus') | Out-Null
        docker compose @compose run --rm --no-deps --entrypoint promtool prometheus check config /etc/prometheus/prometheus.yml
        docker compose @compose run --rm --no-deps --entrypoint promtool prometheus test rules /etc/prometheus/alerts.test.yml
    }
}
finally {
    try {
        if ($PrometheusRules) {
            docker compose @compose --profile logging --profile observability down --remove-orphans
        }
    }
    finally {
        foreach ($key in $previous.Keys) {
            [Environment]::SetEnvironmentVariable($key, ($previous[$key] ?? [NullString]::Value))
        }
        $expected = [IO.Path]::GetFullPath((Join-Path $tempRoot $scratch.Name))
        $resolved = Get-Item -LiteralPath $scratch.FullName
        if ($resolved.FullName -ne $expected -or $resolved.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw 'Refusing to remove a directory outside the disposable Compose workspace.'
        }
        Remove-Item -LiteralPath $resolved.FullName -Recurse -Force
    }
}
