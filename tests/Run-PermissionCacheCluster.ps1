param([switch]$SkipSuite, [switch]$SkipCluster, [switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$redisImage = 'redis:8.12.2-alpine3.23'
$sqlImage = 'mcr.microsoft.com/mssql/server:2025-CU11-GDR1-ubuntu-24.04'
$name = 'permission-17a-' + [guid]::NewGuid().ToString('N')
$containers = [System.Collections.Generic.List[string]]::new()
$network = $null
$cluster = $null
$ports = 17379..17381
$testVariables = @(
    'MSSQL_SA_PASSWORD', 'PERMISSION_TEST_SQL', 'PERMISSION_TEST_REDIS',
    'PERMISSION_TEST_REDIS_CONTAINER', 'PERMISSION_TEST_SQL_CONTAINER', 'STEP6_TEST_REDIS_ENDPOINT', 'STEP6_TEST_REDIS_PASSWORD',
    'COUPON_TEST_SQL', 'PERSISTENCE_TEST_SQL', 'PERMISSION_TEST_CLUSTER',
    'PERMISSION_CLUSTER_MARKER', 'PERMISSION_CLUSTER_ADMIN_PASSWORD', 'PERMISSION_CLUSTER_FAULT_PASSWORD'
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

function Invoke-ClusterAcl([string]$Action) {
    # Run inside the container identified by docker run, with secrets supplied by its environment.
    $acl = @'
set -eu
export REDISCLI_AUTH="$PERMISSION_CLUSTER_ADMIN_PASSWORD"
cli() {
    redis-cli -e --raw --user "admin_$PERMISSION_CLUSTER_MARKER" -p "$port" "$@"
}
for port in 17379 17380 17381; do
    marker=$(cli CONFIG GET cluster-announce-human-nodename | tail -n 1)
    if [ "$marker" != "$PERMISSION_CLUSTER_MARKER" ]; then
        echo "Redis ACL operation refused: ownership could not be verified." >&2
        exit 1
    fi
done
for port in 17379 17380 17381; do
    case "$1" in
        setup)
            [ "$(cli ACL SETUSER "fault_$PERMISSION_CLUSTER_MARKER" reset on ">$PERMISSION_CLUSTER_FAULT_PASSWORD" \
                '~permissions:v1:{Step17A_|Api.bucket-*|Fault}:*' +@connection +info +cluster\|slots \
                +cluster\|shards +cluster\|nodes +eval +evalsha +script\|load +get +set +pttl +del +unlink)" = OK ]
            ;;
        cleanup)
            cli ACL DELUSER "fault_$PERMISSION_CLUSTER_MARKER" >/dev/null
            ;;
        *) exit 1 ;;
    esac
done
'@
    $acl = $acl.Replace([string][char]13, '')
    docker exec $cluster sh -c $acl sh $Action
}

Push-Location (Split-Path $PSScriptRoot)
try {
    # Docker reads the temporary password from the process environment.
    $env:MSSQL_SA_PASSWORD = 'Aa1!' + [guid]::NewGuid().ToString('N')
    $env:PERMISSION_CLUSTER_MARKER = [guid]::NewGuid().ToString('N')
    $env:PERMISSION_CLUSTER_ADMIN_PASSWORD = [guid]::NewGuid().ToString('N')
    $env:PERMISSION_CLUSTER_FAULT_PASSWORD = [guid]::NewGuid().ToString('N')
    $network = docker network create $name
    $sql = docker run -d --rm --network $network --name "$name-sql" -p '127.0.0.1:11433:1433' -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD $sqlImage
    $containers.Add($sql)
    $redis = docker run -d --rm --network $network --name "$name-redis" -p '127.0.0.1:17382:6379' $redisImage redis-server --save '' --appendonly no
    $containers.Add($redis)

    # One container shares a loopback interface across the three Redis processes.
    # Matching host/client ports let the Windows client use the advertised endpoints.
    if (!$SkipCluster) {
        $startCluster = @'
set -eu
umask 077
printf 'user admin_%s on >%s ~* &* +@all\n' "$PERMISSION_CLUSTER_MARKER" "$PERMISSION_CLUSTER_ADMIN_PASSWORD" >/tmp/runner.acl
for port in 17379 17380 17381; do
    mkdir -p "/tmp/redis-$port"
    redis-server --port "$port" --dir "/tmp/redis-$port" --cluster-enabled yes --cluster-announce-ip 127.0.0.1 --cluster-bus-port-protected-mode no --save '' --appendonly no --daemonize yes \
        --aclfile /tmp/runner.acl --cluster-announce-human-nodename "$PERMISSION_CLUSTER_MARKER"
done
exec sleep infinity
'@
        $startCluster = $startCluster.Replace([string][char]13, '')
        $redisPorts = $ports | ForEach-Object { '-p', "127.0.0.1:${_}:${_}" }
        $cluster = docker run -d --rm --network $network --name "$name-cluster" @redisPorts `
            -e PERMISSION_CLUSTER_MARKER -e PERMISSION_CLUSTER_ADMIN_PASSWORD -e PERMISSION_CLUSTER_FAULT_PASSWORD $redisImage sh -c $startCluster
        $containers.Add($cluster)
        Wait-Ready {
            docker inspect --format '{{.State.Running}}' $cluster | Out-Null
            $PSNativeCommandUseErrorActionPreference = $false
            $ready = @($ports | Where-Object { (docker exec $cluster redis-cli -p $_ PING 2>$null) -eq 'PONG' })
            $ready.Count -eq $ports.Count
        }
        $nodes = $ports | ForEach-Object { "127.0.0.1:${_}" }
        docker exec $cluster redis-cli --cluster create @nodes --cluster-replicas 0 --cluster-yes
        Invoke-ClusterAcl setup
    }
    Wait-Ready {
        $PSNativeCommandUseErrorActionPreference = $false
        (docker exec $redis redis-cli PING 2>$null) -eq 'PONG'
    }
    Wait-Ready {
        [bool](docker logs $sql 2>&1 | Select-String -Quiet 'ready for client connections')
    }

    $connection = "Server=127.0.0.1,11433;Database=master;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
    $env:PERMISSION_TEST_SQL = $connection
    $env:PERMISSION_TEST_REDIS = '127.0.0.1:17382'
    $env:PERMISSION_TEST_REDIS_CONTAINER = "$name-redis"
    $env:PERMISSION_TEST_SQL_CONTAINER = "$name-sql"
    $env:STEP6_TEST_REDIS_ENDPOINT = $env:PERMISSION_TEST_REDIS
    Remove-Item Env:STEP6_TEST_REDIS_PASSWORD -ErrorAction SilentlyContinue
    $env:COUPON_TEST_SQL = $connection
    $env:PERSISTENCE_TEST_SQL = $connection
    Remove-Item Env:PERMISSION_TEST_CLUSTER -ErrorAction SilentlyContinue
    if (!$NoBuild) {
        dotnet clean sample-ddd-template.sln -c Release --verbosity quiet
        dotnet build sample-ddd-template.sln -c Release
    }
    if (!$SkipSuite) {
        dotnet test sample-ddd-template.sln -c Release --no-build --logger 'console;verbosity=normal' --filter 'FullyQualifiedName!~PermissionCacheClusterTests'
    }
    if (!$SkipCluster) {
        $env:PERMISSION_TEST_CLUSTER = $nodes -join ','
        dotnet test tests/Api.IntegrationTests -c Release --no-build --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~PermissionCacheClusterTests'
    }
}
finally {
    try {
        $PSNativeCommandUseErrorActionPreference = $false
        if ($cluster) {
            Invoke-ClusterAcl cleanup
            if ($LASTEXITCODE -ne 0) { Write-Warning 'Redis ACL cleanup failed before container removal.' }
        }
        foreach ($container in $containers) {
            docker rm -f $container | Out-Null
        }
        if ($network) {
            docker network rm $network | Out-Null
        }
    }
    finally {
        foreach ($variable in $testVariables) {
            [Environment]::SetEnvironmentVariable($variable, $previous[$variable])
        }
        Pop-Location
    }
}
