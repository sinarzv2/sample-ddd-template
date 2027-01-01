#requires -Version 7.2
<#
.SYNOPSIS
Search local Jaeger v3 via Grafana's provisioned data source. Open a returned ID in Explore.
.EXAMPLE
./observability/Find-GrafanaTrace.ps1 -Operation 'HTTP server' -Minutes 15
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string]$Service = 'sample-ddd-template',
    [string]$Operation,
    [ValidateRange(1, 1440)][int]$Minutes = 15,
    [ValidateRange(1, 100)][int]$Limit = 20,
    [ValidateRange(1, 65535)][int]$GrafanaPort = 3000,
    [pscredential]$Credential = (Get-Credential -Message 'Local Grafana user')
)

$ErrorActionPreference = 'Stop'
$end = [datetime]::UtcNow
$parameters = @{
    'query.service_name' = $Service
    'query.start_time_min' = $end.AddMinutes(-$Minutes).ToString('o')
    'query.start_time_max' = $end.ToString('o')
    'query.num_traces' = $Limit
}
if ($Operation) { $parameters['query.operation_name'] = $Operation }

# Only send credentials to the local Grafana instance. Never follow a redirect.
$uri = "http://127.0.0.1:$GrafanaPort/api/datasources/proxy/uid/sample-jaeger/api/v3/traces"
$response = Invoke-WebRequest -Uri $uri -Method Get -Body $parameters -TimeoutSec 30 `
    -Credential $Credential -Authentication Basic -AllowUnencryptedAuthentication -MaximumRedirection 0 -SkipHttpErrorCheck
if ($response.StatusCode -eq 404) {
    $failure = ($response.Content | ConvertFrom-Json -ErrorAction SilentlyContinue).error
    if ($failure.httpCode -eq 404 -and $failure.message -eq 'No traces found') { return }
}
if ($response.StatusCode -ne 200) { throw "Grafana query failed (HTTP $($response.StatusCode))." }

# Jaeger's streaming gateway can send several JSON envelopes. Keep one result per trace.
$matchesById = @{}
foreach ($line in $response.Content -split '\r?\n') {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $envelope = ConvertFrom-Json -InputObject $line
    if ($envelope.error -or !$envelope.result) { throw 'Unexpected Jaeger v3 response.' }
    foreach ($resource in $envelope.result.resourceSpans) {
        $name = $resource.resource.attributes | Where-Object key -EQ 'service.name'
        if ($name.value.stringValue -cne $Service) { continue }
        foreach ($span in $resource.scopeSpans.spans) {
            if ($Operation -and $span.name -cne $Operation) { continue }
            $id = $span.traceId
            if ($id -notmatch '^[a-f0-9]{32}$') { throw 'Invalid Jaeger trace ID.' }
            $start = [datetimeoffset]::FromUnixTimeMilliseconds([long]$span.startTimeUnixNano / 1000000)
            if (!$matchesById.ContainsKey($id) -or $start.UtcDateTime -lt $matchesById[$id].StartUtc) {
                $matchesById[$id] = [pscustomobject]@{
                    StartUtc = $start.UtcDateTime
                    Service = $Service
                    Operation = $span.name
                    TraceId = $id
                }
            }
        }
    }
}
$matchesById.Values | Sort-Object StartUtc -Descending | Select-Object -First $Limit
