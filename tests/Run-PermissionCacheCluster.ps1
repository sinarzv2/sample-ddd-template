param([switch]$SkipSuite)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$redisImage = 'redis:8.12.2-alpine3.23'
$sqlImage = 'mcr.microsoft.com/mssql/server:2025-CU11-GDR1-ubuntu-24.04'
$name = 'permission-17a-' + [guid]::NewGuid().ToString('N')
$containers = [System.Collections.Generic.List[string]]::new()
$network = $null
$ports = 17379..17381
$testVariables = @(
    'MSSQL_SA_PASSWORD', 'PERMISSION_TEST_SQL', 'PERMISSION_TEST_REDIS',
    'PERMISSION_TEST_REDIS_CONTAINER', 'STEP6_TEST_REDIS_ENDPOINT', 'COUPON_TEST_SQL',
    'PERSISTENCE_TEST_SQL', 'PERMISSION_TEST_CLUSTER'
)
$previous = @{}
foreach ($variable in $testVariables) {
    $previous[$variable] = [Environment]::GetEnvironmentVariable($variable)
}

function Wait-Ready([scriptblock]$Probe) {
    $deadline = [DateTime]::UtcNow.AddMinutes(2)
    do {
        if (& $Probe) { return }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'A disposable service did not become ready.'
}

Push-Location (Split-Path $PSScriptRoot)
try {
    # Docker reads the temporary password from the process environment.
    $env:MSSQL_SA_PASSWORD = 'Aa1!' + [guid]::NewGuid().ToString('N')
    $network = docker network create $name
    $sql = docker run -d --rm --network $network --name "$name-sql" -p '127.0.0.1:11433:1433' -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD $sqlImage
    $containers.Add($sql)
    $redis = docker run -d --rm --network $network --name "$name-redis" -p '127.0.0.1:17382:6379' $redisImage redis-server --save '' --appendonly no
    $containers.Add($redis)

    # One container shares a loopback interface across the three Redis processes.
    # Matching host/client ports let the Windows client use the advertised endpoints.
    $startCluster = @'
set -eu
for port in 17379 17380 17381; do
    mkdir -p "/tmp/redis-$port"
    redis-server --port "$port" --dir "/tmp/redis-$port" --cluster-enabled yes --cluster-announce-ip 127.0.0.1 --cluster-bus-port-protected-mode no --save '' --appendonly no --daemonize yes
done
exec sleep infinity
'@
    $startCluster = $startCluster.Replace([string][char]13, '')
    $redisPorts = $ports | ForEach-Object { '-p', "127.0.0.1:${_}:${_}" }
    $cluster = docker run -d --rm --network $network --name "$name-cluster" @redisPorts $redisImage sh -c $startCluster
    $containers.Add($cluster)
    Wait-Ready {
        docker inspect --format '{{.State.Running}}' $cluster | Out-Null
        $PSNativeCommandUseErrorActionPreference = $false
        $ready = @($ports | Where-Object { (docker exec $cluster redis-cli -p $_ PING 2>$null) -eq 'PONG' })
        $ready.Count -eq $ports.Count
    }
    $nodes = $ports | ForEach-Object { "127.0.0.1:${_}" }
    docker exec $cluster redis-cli --cluster create @nodes --cluster-replicas 0 --cluster-yes
    Wait-Ready {
        [bool](docker logs $sql 2>&1 | Select-String -Quiet 'ready for client connections')
    }

    $connection = "Server=127.0.0.1,11433;Database=master;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
    $env:PERMISSION_TEST_SQL = $connection
    $env:PERMISSION_TEST_REDIS = '127.0.0.1:17382'
    $env:PERMISSION_TEST_REDIS_CONTAINER = "$name-redis"
    $env:STEP6_TEST_REDIS_ENDPOINT = $env:PERMISSION_TEST_REDIS
    $env:COUPON_TEST_SQL = $connection
    $env:PERSISTENCE_TEST_SQL = $connection
    Remove-Item Env:PERMISSION_TEST_CLUSTER -ErrorAction SilentlyContinue
    dotnet build sample-ddd-template.sln -c Release
    if (!$SkipSuite) {
        dotnet test sample-ddd-template.sln -c Release --no-build --logger 'console;verbosity=normal' --filter 'FullyQualifiedName!~PermissionCacheClusterTests'
    }
    $env:PERMISSION_TEST_CLUSTER = $nodes -join ','
    dotnet test tests/Api.IntegrationTests -c Release --no-build --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~PermissionCacheClusterTests'
}
finally {
    $PSNativeCommandUseErrorActionPreference = $false
    foreach ($container in $containers) {
        docker rm -f $container | Out-Null
    }
    if ($network) {
        docker network rm $network | Out-Null
    }
    foreach ($variable in $testVariables) {
        [Environment]::SetEnvironmentVariable($variable, $previous[$variable])
    }
    Pop-Location
}
