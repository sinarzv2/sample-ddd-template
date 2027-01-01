#requires -Version 7.2
param(
    [switch]$SkipSuite,
    [switch]$SkipCluster,
    [switch]$EndToEndOnly,
    [switch]$NoBuild,
    [string]$ResultsDirectory = [IO.Path]::GetTempPath()
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/Read-ReleaseTestReport.ps1"
if ($SkipSuite -and $SkipCluster) { throw 'Select at least one test suite.' }
if ($EndToEndOnly -and $SkipSuite) { throw 'EndToEndOnly requires the Release suite.' }

$redisImage = 'redis:8.12.2-alpine3.23'
$sqlImage = 'mcr.microsoft.com/mssql/server:2025-CU11-GDR1-ubuntu-24.04'
$run = [guid]::NewGuid().ToString('N')
$name = "permission-17h-$run"
$label = "sample-ddd.integration-run=$run"
$results = New-Item -ItemType Directory -Force -Path (Join-Path $ResultsDirectory $name)
Write-Output "Test reports: $($results.FullName)"

$testVariables = @(
    'MSSQL_SA_PASSWORD', 'REDISCLI_AUTH', 'PERMISSION_TEST_RUN',
    'PERMISSION_TEST_SQL', 'PERMISSION_TEST_REDIS', 'PERMISSION_TEST_REDIS_CONTAINER',
    'PERMISSION_TEST_SQL_CONTAINER', 'STEP6_TEST_REDIS_ENDPOINT', 'STEP6_TEST_REDIS_PASSWORD',
    'COUPON_TEST_SQL', 'PERSISTENCE_TEST_SQL', 'PERMISSION_TEST_CLUSTER', 'PERMISSION_CLUSTER_PASSWORD',
    'PERMISSION_CLUSTER_MARKER', 'PERMISSION_CLUSTER_ADMIN_PASSWORD', 'PERMISSION_CLUSTER_FAULT_PASSWORD',
    'SAMPLE_E2E_API', 'SAMPLE_E2E_DIAGNOSTICS', 'SAMPLE_E2E_SQL_PORT', 'SAMPLE_E2E_REDIS_PORT',
    'SAMPLE_E2E_SQL_PASSWORD', 'SAMPLE_E2E_REDIS_PASSWORD'
)
$previous = @{}
foreach ($variable in $testVariables) {
    $previous[$variable] = [Environment]::GetEnvironmentVariable($variable)
}
$failedReports = [System.Collections.Generic.List[string]]::new()
$fullRun = !$SkipSuite -and !$SkipCluster -and !$EndToEndOnly

function Wait-Ready([string]$Service, [scriptblock]$Probe) {
    $PSNativeCommandUseErrorActionPreference = $false
    $deadline = [DateTime]::UtcNow.AddMinutes(2)
    do {
        if (& $Probe) { return }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Disposable $Service did not become ready."
}

function Get-MappedPort([string]$Container, [int]$Port) {
    $binding = docker port $Container "$Port/tcp"
    if ($binding -notmatch '^127\.0\.0\.1:(\d+)$') { throw 'Expected one loopback port binding.' }
    [int]$Matches[1]
}

function Invoke-ReleaseTests([string]$Project, [string]$Report, [string]$Filter, [int]$ExpectedCount) {
    $PSNativeCommandUseErrorActionPreference = $false
    $suiteDirectory = $results.FullName
    if ($fullRun -and $Report -notlike 'e2e-*') {
        $suiteDirectory = Join-Path $results.FullName $Report
    }
    $arguments = @('test', $Project, '-c', 'Release', '--no-build', '--results-directory', $suiteDirectory,
        '--logger', "trx;LogFileName=$Report.trx")
    if ($suiteDirectory -ne $results.FullName) {
        $arguments += '--collect', 'XPlat Code Coverage', '--settings', "$PSScriptRoot/coverage.runsettings"
    }
    if ($Filter) { $arguments += '--filter', $Filter }
    dotnet @arguments
    $testExitCode = $LASTEXITCODE
    $reportPath = Join-Path $suiteDirectory "$Report.trx"
    $reportCounts = Read-ReleaseTestReport -Path $reportPath -TestExitCode $testExitCode -ExpectedCount $ExpectedCount
    Write-Output "$Report - passed $($reportCounts.Passed ?? 'unknown'), failed $($reportCounts.Failed ?? 'unknown'), skipped $($reportCounts.Skipped ?? 'unknown'), total $($reportCounts.Total ?? 'unknown'), dotnet exit $testExitCode"
    if ($reportCounts.Issues.Count -gt 0) {
        Write-Output "$Report - $($reportCounts.Issues -join '; ')"
        $failedReports.Add($Report)
    }
}

function Invoke-PublishedApiTests([string]$Report, [string]$PublishDirectory) {
    dotnet publish src/Api/Api.csproj -c Release -o $PublishDirectory -warnaserror -p:NuGetAudit=true -p:NuGetAuditMode=all
    $env:SAMPLE_E2E_API = Join-Path $PublishDirectory 'Api.dll'
    $env:SAMPLE_E2E_DIAGNOSTICS = (New-Item -ItemType Directory -Path (Join-Path $results.FullName $Report)).FullName
    Invoke-ReleaseTests -Project tests/Api.EndToEndTests -Report $Report -ExpectedCount 3
}

function Invoke-UnitAndIntegrationTests([IO.DirectoryInfo]$results) {
    if (!$SkipSuite) {
        Invoke-ReleaseTests tests/Domain.Tests domain -ExpectedCount 242
        Invoke-ReleaseTests tests/Application.Tests application -ExpectedCount 33
        Invoke-ReleaseTests tests/Architecture.Tests architecture -ExpectedCount 38
        Invoke-ReleaseTests tests/Infrastructure.IntegrationTests infrastructure-fast 'Integration!=RealService' -ExpectedCount 21
        Invoke-ReleaseTests tests/Infrastructure.IntegrationTests infrastructure-services 'Integration=RealService&FullyQualifiedName!~PermissionCacheClusterTests' -ExpectedCount 44
        Invoke-ReleaseTests tests/Api.IntegrationTests api-fast 'Integration!=RealService' -ExpectedCount 150
        Invoke-ReleaseTests tests/Api.IntegrationTests api-services 'Integration=RealService' -ExpectedCount 30
    }
    if (!$SkipCluster) {
        Invoke-ReleaseTests tests/Infrastructure.IntegrationTests redis-cluster 'Integration=RealService&FullyQualifiedName~PermissionCacheClusterTests' -ExpectedCount 2
    }
    if ($fullRun) {
        try {
            & ./tests/Merge-Coverage.ps1 -ResultsDirectory $results.FullName
        }
        catch {
            Write-Output "Coverage gate failed in $($results.FullName). $($_.Exception.Message)"
            $failedReports.Add("coverage ($($results.Name))")
        }
    }
}

function Assert-GeneratedTemplate([string]$Instance, [string]$SolutionName) {
    $required = @(
        "$SolutionName.sln", '.env.example', 'docker-compose.yml', 'dotnet-tools.json',
        'README.md', 'docs/template-capabilities.md', 'docs/step-17f-outbox-dispatch.md',
        'docs/step-17g-permission-outbox.md', '.github/workflows/release.yml',
        'observability/Find-GrafanaTrace.ps1', 'observability/alerts.yml', 'observability/alerts.test.yml',
        'observability/collector.yml', 'observability/collector.metrics.yml', 'observability/collector.jaeger.yml',
        'observability/jaeger.yml', 'observability/prometheus.yml', 'observability/grafana/dashboards.yml',
        'observability/grafana/dashboards/local-observability.json',
        'observability/grafana/datasources/jaeger.yml', 'observability/grafana/datasources/metrics.yml',
        'observability/grafana/datasources/prometheus.yml',
        'src/Application/Abstractions/Persistence/IRepository.cs',
        'src/Application/Abstractions/Persistence/IDiscountCouponRepository.cs',
        'src/Application/Abstractions/Persistence/IUnitOfWork.cs',
        'src/Infrastructure/Persistence/Repositories/DiscountCouponRepository.cs',
        'src/Infrastructure/Persistence/Outbox/OutboxDispatcher.cs',
        'src/Infrastructure/Migrations/20261230194034_AddTransactionalOutbox.cs',
        'src/Infrastructure/Migrations/20261230195100_AddOutboxDispatch.cs',
        'src/Infrastructure/Permissions/Scripts/Lookup.lua',
        'src/Infrastructure/Permissions/Scripts/Publish.lua'
    )
    foreach ($file in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $Instance $file) -PathType Leaf)) {
            throw "Generated solution is missing $file."
        }
    }
    $forbidden = Get-ChildItem -LiteralPath $Instance -Recurse -Force | Where-Object {
        $_.Name -in 'bin', 'obj', '.git', '.vs', '.template.config', 'TestResults', 'secrets' -or
        ($_.Name -like '.env*' -and $_.Name -ne '.env.example') -or
        $_.Name -like '*secrets.json' -or $_.Extension -in '.pfx', '.pem', '.key', '.user'
    }
    if ($forbidden) { throw 'The generated solution contains private files or build artifacts.' }

    foreach ($project in 'Application', 'Infrastructure') {
        [xml]$projectXml = Get-Content -Raw -LiteralPath (Join-Path $Instance "src/$project/$project.csproj")
        $packages = $projectXml.SelectNodes('//PackageReference') | ForEach-Object { $_.GetAttribute('Include') }
        $expected = if ($project -eq 'Application') { 'Scrutor' } else { 'Scrutor', 'Mapster', 'Mapster.DependencyInjection' }
        foreach ($package in $expected) {
            if ($package -notin $packages) { throw "Generated $project is missing $package." }
        }
    }
    foreach ($configFile in 'appsettings.json', 'appsettings.Development.json') {
        $config = Get-Content -Raw -LiteralPath (Join-Path $Instance "src/Api/$configFile") | ConvertFrom-Json
        if ($config.ConnectionStrings.SqlServer -or $config.SiteSettings.JwtSettings.SecretKey -or
            $config.SiteSettings.JwtSettings.EncryptKey -or $config.SiteSettings.RedisSettings.Password -or
            $config.Logging.Elasticsearch.Password -or $config.Logging.Elasticsearch.ApiKey) {
            throw 'Generated API configuration contains populated credential or database settings.'
        }
    }
    $composeExample = Get-Content -LiteralPath (Join-Path $Instance '.env.example')
    foreach ($key in 'MSSQL_SA_PASSWORD', 'REDIS_PASSWORD', 'ELASTIC_PASSWORD', 'GRAFANA_ADMIN_PASSWORD') {
        $entry = @($composeExample -clike "$key=*")
        if ($entry.Count -ne 1 -or $entry[0] -cne "$key=") {
            throw "Generated .env.example must leave $key blank."
        }
    }
    Write-Output "Verified template contents for $SolutionName."
}

function Invoke-EndToEndTests {
    $work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "e2e-$run")
    try {
        Invoke-PublishedApiTests 'e2e-repository' (Join-Path $work.FullName 'published-repository')

        # A consumer checkout has no template metadata and runs its own published API tests.
        if (!(Test-Path -LiteralPath '.template.config/template.json' -PathType Leaf)) { return }
        $hive = Join-Path $work.FullName 'template-hive'
        $instance = Join-Path $work.FullName 'instance'
        $solutionName = 'E2eSample'
        dotnet new install . --debug:custom-hive $hive
        dotnet new ddd-clean --debug:custom-hive $hive --name $solutionName --output $instance
        Assert-GeneratedTemplate $instance $solutionName
        Push-Location -LiteralPath $instance
        try {
            dotnet restore "$solutionName.sln" -warnaserror -p:NuGetAudit=true -p:NuGetAuditMode=all
            dotnet build "$solutionName.sln" -c Release --no-restore -warnaserror
            & ./tests/Test-ComposeConfiguration.ps1
            & ./tests/Test-MigrationModel.ps1
            if ($fullRun) {
                $generatedResults = New-Item -ItemType Directory -Path (Join-Path $results.FullName 'generated')
                Invoke-UnitAndIntegrationTests $generatedResults
            }
            Invoke-PublishedApiTests 'e2e-generated' (Join-Path $work.FullName 'published-generated')
        }
        finally { Pop-Location }
    }
    finally {
        $expected = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) "e2e-$run"))
        $resolved = Get-Item -LiteralPath $work.FullName
        if ($resolved.FullName -ne $expected -or $resolved.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw 'Refusing to remove a directory outside the owned E2E workspace.'
        }
        Remove-Item -LiteralPath $resolved.FullName -Recurse -Force
    }
}

function Start-RedisCluster([string]$Network) {
    $env:PERMISSION_CLUSTER_MARKER = $run
    $env:PERMISSION_CLUSTER_ADMIN_PASSWORD = [guid]::NewGuid().ToString('N')
    $env:PERMISSION_CLUSTER_FAULT_PASSWORD = [guid]::NewGuid().ToString('N')
    $env:PERMISSION_CLUSTER_PASSWORD = [guid]::NewGuid().ToString('N')
    $env:REDISCLI_AUTH = $env:PERMISSION_CLUSTER_PASSWORD
    $ports = 17379..17381
    $startCluster = @'
set -eu
umask 077
printf 'user default on >%s ~* &* +@all\n' "$REDISCLI_AUTH" >/tmp/runner.acl
printf 'user admin_%s on >%s ~* &* +@all\n' "$PERMISSION_CLUSTER_MARKER" "$PERMISSION_CLUSTER_ADMIN_PASSWORD" >>/tmp/runner.acl
printf 'user fault_%s on >%s ~permissions:v1:{Step17A_%s|Api.bucket-*|Fault}:* +@connection +info +cluster|slots +cluster|shards +cluster|nodes +eval +evalsha +script|load +get +set +pttl +del +unlink\n' \
    "$PERMISSION_CLUSTER_MARKER" "$PERMISSION_CLUSTER_FAULT_PASSWORD" "$PERMISSION_CLUSTER_MARKER" >>/tmp/runner.acl
for port in 17379 17380 17381; do
    mkdir -p "/tmp/redis-$port"
    redis-server --port "$port" --dir "/tmp/redis-$port" --cluster-enabled yes --cluster-announce-ip 127.0.0.1 --cluster-bus-port-protected-mode no --save '' --appendonly no --daemonize yes \
        --aclfile /tmp/runner.acl --cluster-announce-human-nodename "$PERMISSION_CLUSTER_MARKER"
done
exec sleep infinity
'@
    $startCluster = $startCluster.Replace([string][char]13, '')
    $publish = $ports | ForEach-Object { '-p', "127.0.0.1::$($_)" }
    $credentials = '-e', 'REDISCLI_AUTH', '-e', 'PERMISSION_CLUSTER_MARKER',
        '-e', 'PERMISSION_CLUSTER_ADMIN_PASSWORD', '-e', 'PERMISSION_CLUSTER_FAULT_PASSWORD'
    $cluster = docker run -d --network $Network --label $label --name "$name-cluster" @publish @credentials $redisImage sh -c $startCluster
    Wait-Ready 'Redis Cluster nodes' {
        $ready = @($ports | Where-Object { (docker exec $cluster redis-cli -e -p $_ PING 2>$null) -eq 'PONG' })
        $ready.Count -eq $ports.Count
    }
    $internalNodes = $ports | ForEach-Object { "127.0.0.1:$_" }
    docker exec $cluster redis-cli --cluster create @internalNodes --cluster-replicas 0 --cluster-yes | Out-Null

    # Redis gossip uses internal bus ports. External clients need the host ports in the slot map.
    $nodes = foreach ($port in $ports) {
        $hostPort = Get-MappedPort $cluster $port
        docker exec $cluster redis-cli -e -p $port CONFIG SET cluster-announce-port $hostPort | Out-Null
        "127.0.0.1:$hostPort"
    }
    Wait-Ready 'Redis Cluster advertised slots' {
        foreach ($port in $ports) {
            $topology = (docker exec $cluster redis-cli -e -p $port CLUSTER NODES 2>$null) -join ' '
            foreach ($node in $nodes) {
                if (!$topology.Contains("$node@")) { return $false }
            }
        }
        $true
    }
    $env:PERMISSION_TEST_CLUSTER = $nodes -join ','
}

Push-Location (Split-Path $PSScriptRoot)
try {
    if (!$NoBuild) {
        $buildTarget = if ($EndToEndOnly) { 'tests/Api.EndToEndTests' } else { 'sample-ddd-template.sln' }
        dotnet build $buildTarget -c Release -warnaserror -p:NuGetAudit=true -p:NuGetAuditMode=all
    }

    $env:PERMISSION_TEST_RUN = $run
    $env:MSSQL_SA_PASSWORD = 'Aa1!' + [guid]::NewGuid().ToString('N')
    $redisPassword = [guid]::NewGuid().ToString('N')
    $env:REDISCLI_AUTH = $redisPassword
    $network = docker network create --label $label $name
    $sql = docker run -d --network $network --label $label --name "$name-sql" -p '127.0.0.1::1433' -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD $sqlImage
    $startRedis = @'
set -eu
umask 077
printf 'user default on >%s ~* &* +@all\n' "$REDISCLI_AUTH" >/tmp/runner.acl
exec redis-server --aclfile /tmp/runner.acl --save "" --appendonly no
'@
    $startRedis = $startRedis.Replace([string][char]13, '')
    $redis = docker run -d --network $network --label $label --name "$name-redis" -p '127.0.0.1::6379' -e REDISCLI_AUTH $redisImage sh -c $startRedis
    Wait-Ready 'Redis' { (docker exec $redis redis-cli -e PING 2>$null) -eq 'PONG' }
    Wait-Ready 'SQL Server' { [bool](docker logs $sql 2>&1 | Select-String -Quiet 'ready for client connections') }

    $sqlPort = Get-MappedPort $sql 1433
    $redisPort = Get-MappedPort $redis 6379
    $connection = "Server=127.0.0.1,$sqlPort;Database=master;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
    $env:PERMISSION_TEST_SQL = $connection
    $env:PERMISSION_TEST_REDIS = "127.0.0.1:$redisPort,password=$redisPassword"
    $env:PERMISSION_TEST_REDIS_CONTAINER = $redis
    $env:PERMISSION_TEST_SQL_CONTAINER = $sql
    $env:STEP6_TEST_REDIS_ENDPOINT = "127.0.0.1:$redisPort"
    $env:STEP6_TEST_REDIS_PASSWORD = $redisPassword
    $env:COUPON_TEST_SQL = $connection
    $env:PERSISTENCE_TEST_SQL = $connection
    $env:SAMPLE_E2E_SQL_PORT = [string]$sqlPort
    $env:SAMPLE_E2E_REDIS_PORT = [string]$redisPort
    $env:SAMPLE_E2E_SQL_PASSWORD = $env:MSSQL_SA_PASSWORD
    $env:SAMPLE_E2E_REDIS_PASSWORD = $redisPassword
    Remove-Item Env:PERMISSION_TEST_CLUSTER -ErrorAction SilentlyContinue
    if (!$SkipCluster -and !$EndToEndOnly) {
        Start-RedisCluster $network
    }

    if (!$EndToEndOnly) {
        Invoke-UnitAndIntegrationTests $results
    }
    if (!$SkipSuite) {
        Invoke-EndToEndTests
    }
    if ($failedReports.Count -gt 0) {
        throw "Release tests failed or did not execute in full. See reports: $($failedReports -join ', ')."
    }
}
finally {
    try {
        # The label identifies even partially provisioned resources. Removing the
        # containers also destroys the disposable ACL configuration.
        $PSNativeCommandUseErrorActionPreference = $false
        $cleanupFailed = $false
        $ownedContainers = docker ps -aq --no-trunc --filter "label=$label"
        if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true }
        foreach ($container in $ownedContainers) {
            if ((docker inspect --format '{{.State.Paused}}' $container) -eq 'true') {
                docker unpause $container | Out-Null
            }
            docker rm -fv $container | Out-Null
            if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true }
        }
        $ownedNetworks = docker network ls -q --filter "label=$label"
        if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true }
        foreach ($ownedNetwork in $ownedNetworks) {
            docker network rm $ownedNetwork | Out-Null
            if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true }
        }
        if ($cleanupFailed) { throw "Docker cleanup failed for run $name." }
    }
    finally {
        foreach ($variable in $testVariables) {
            [Environment]::SetEnvironmentVariable($variable, ($previous[$variable] ?? [NullString]::Value))
        }
        Pop-Location
    }
}
