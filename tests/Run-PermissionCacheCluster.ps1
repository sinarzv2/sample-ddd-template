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
    if (!(Test-Path -LiteralPath $reportPath)) {
        $failedReports.Add("$Report (missing TRX)")
        return
    }

    [xml]$trx = Get-Content -LiteralPath $reportPath -Raw
    $counts = $trx.TestRun.ResultSummary.Counters
    $passed = [int]$counts.passed
    $failed = [int]$counts.failed
    $skipped = [int]$counts.notExecuted
    Write-Output "$Report - passed $passed, failed $failed, skipped $skipped, total $($counts.total)"
    if ($testExitCode -ne 0 -or $passed -eq 0 -or ($ExpectedCount -gt 0 -and $passed -ne $ExpectedCount) -or $skipped -ne 0 -or
        $passed -ne [int]$counts.executed -or $passed -ne [int]$counts.total) {
        $failedReports.Add($Report)
    }
}

function Invoke-PublishedApiTests([string]$Report, [string]$PublishDirectory) {
    dotnet publish src/Api/Api.csproj -c Release -o $PublishDirectory -warnaserror -p:NuGetAuditMode=all
    $env:SAMPLE_E2E_API = Join-Path $PublishDirectory 'Api.dll'
    $env:SAMPLE_E2E_DIAGNOSTICS = (New-Item -ItemType Directory -Path (Join-Path $results.FullName $Report)).FullName
    Invoke-ReleaseTests -Project tests/Api.EndToEndTests -Report $Report -ExpectedCount 3
}

function Invoke-UnitAndIntegrationTests([IO.DirectoryInfo]$results) {
    if (!$SkipSuite) {
        Invoke-ReleaseTests tests/Domain.Tests domain
        Invoke-ReleaseTests tests/Application.Tests application
        Invoke-ReleaseTests tests/Api.IntegrationTests integration-fast 'Integration!=RealService'
        Invoke-ReleaseTests tests/Api.IntegrationTests integration-services 'Integration=RealService&FullyQualifiedName!~PermissionCacheClusterTests'
    }
    if (!$SkipCluster) {
        Invoke-ReleaseTests tests/Api.IntegrationTests redis-cluster 'Integration=RealService&FullyQualifiedName~PermissionCacheClusterTests'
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

function Invoke-EndToEndTests {
    $work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "e2e-$run")
    try {
        Invoke-PublishedApiTests 'e2e-repository' (Join-Path $work.FullName 'published-repository')

        # Stage the current source in a private dotnet-new hive. The smoke metadata
        # exercises a named instance without registering a machine-wide template.
        $source = New-Item -ItemType Directory -Path (Join-Path $work.FullName 'source')
        $paths = @('src', 'tests', 'observability', '.env.example', 'Directory.Packages.props',
            'docker-compose.yml', 'global.json', 'sample-ddd-template.sln')
        $files = git -c core.quotepath=false ls-files --cached --others --exclude-standard -- @paths
        foreach ($file in $files | Sort-Object -Unique) {
            if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
            $destination = Join-Path $source.FullName $file
            New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
            Copy-Item -LiteralPath $file -Destination $destination
        }
        $templateConfig = New-Item -ItemType Directory -Path (Join-Path $source.FullName '.template.config')
        @{
            '$schema' = 'http://json.schemastore.org/template'
            identity = 'SampleDdd.EndToEndSmoke'
            name = 'Sample DDD end-to-end smoke instance'
            shortName = 'sample-ddd-e2e'
            sourceName = 'sample-ddd-template'
            preferNameDirectory = $true
            sources = @(@{ include = @('**/*', '.env.example') })
        } | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $templateConfig.FullName 'template.json')

        $hive = Join-Path $work.FullName 'template-hive'
        $instance = Join-Path $work.FullName 'instance'
        dotnet new install $source.FullName --debug:custom-hive $hive
        dotnet new sample-ddd-e2e --debug:custom-hive $hive --name E2eSample --output $instance
        Push-Location -LiteralPath $instance
        try {
            dotnet build E2eSample.sln -c Release -warnaserror -p:NuGetAuditMode=all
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
        dotnet build $buildTarget -c Release -warnaserror -p:NuGetAuditMode=all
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
            [Environment]::SetEnvironmentVariable($variable, $previous[$variable])
        }
        Pop-Location
    }
}
