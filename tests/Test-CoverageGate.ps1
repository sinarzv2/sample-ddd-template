#requires -Version 7.2
$ErrorActionPreference = 'Stop'
$workspace = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "coverage-check-$([guid]::NewGuid())")
$root = Split-Path $PSScriptRoot
$sources = @{
    Domain = 'src/Domain/SeedWork/Entity.cs'
    Application = 'src/Application/Common/ConstantValidation.cs'
    SharedKernel = 'src/SharedKernel/Results/FluentResult.cs'
    Api = 'src/Api/Program.cs'
    Infrastructure = 'src/Infrastructure/DependencyInjection.cs'
}
$suites = [ordered]@{
    domain = @('Domain', 'SharedKernel')
    application = @('Application', 'Domain', 'SharedKernel')
    architecture = @($sources.Keys)
    'api-fast' = @($sources.Keys)
    'api-services' = @($sources.Keys)
    'infrastructure-fast' = @($sources.Keys)
    'infrastructure-services' = @($sources.Keys)
    'redis-cluster' = @($sources.Keys)
}

function Write-Fixture([int]$LastDomainHit, [switch]$MissingAssembly, [string]$BelowThreshold) {
    foreach ($suite in $suites.Keys) {
        $path = Join-Path $workspace.FullName "$suite/00000000-0000-0000-0000-000000000001/coverage.json"
        New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
        $modules = @{}
        foreach ($assembly in $suites[$suite]) {
            if ($MissingAssembly -and $suite -eq 'redis-cluster' -and $assembly -eq 'Infrastructure') { continue }
            $lines = @{}
            foreach ($line in 1..10) {
                $hits = if ($assembly -eq 'Infrastructure') { 0 }
                    elseif ($assembly -eq $BelowThreshold -and $line -gt 7) { 0 }
                    elseif ($assembly -ne 'Domain') { 1 }
                    elseif ($suite -eq 'domain' -and $line -le 8) { 1 }
                    elseif ($suite -eq 'application' -and $line -eq $LastDomainHit) { 1 }
                    else { 0 }
                $lines["$line"] = $hits
            }
            $modules["$assembly.dll"] = @{
                (Join-Path $root $sources[$assembly]) = @{
                    Fixture = @{ Run = @{ Lines = $lines; Branches = @() } }
                }
            }
        }
        $modules | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $path
    }
}

function Assert-Rejected([string]$Expected) {
    try {
        & "$PSScriptRoot/Merge-Coverage.ps1" -ResultsDirectory $workspace.FullName | Out-Null
    }
    catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw }
        Write-Output "Coverage fixture rejected: $($_.Exception.Message)"
        return
    }
    throw "Coverage accepted an invalid fixture: $Expected."
}

try {
    Assert-Rejected 'Expected one Coverlet attachment for domain'
    Write-Fixture -LastDomainHit 9 -MissingAssembly
    Assert-Rejected 'Coverage assembly Infrastructure is absent in redis-cluster'
    Write-Fixture -LastDomainHit 8
    Assert-Rejected 'Domain (8/10 < 90%)'
    Write-Fixture -LastDomainHit 9 -BelowThreshold Application
    Assert-Rejected 'Application (7/10 < 85%)'
    Write-Fixture -LastDomainHit 9 -BelowThreshold SharedKernel
    Assert-Rejected 'SharedKernel (7/10 < 80%)'
    Write-Fixture -LastDomainHit 9
    & "$PSScriptRoot/Merge-Coverage.ps1" -ResultsDirectory $workspace.FullName | Out-Null
    $summary = Get-Content -LiteralPath (Join-Path $workspace.FullName 'coverage/summary.json') -Raw | ConvertFrom-Json
    $domain = $summary | Where-Object assembly -eq Domain
    $unloaded = $summary | Where-Object assembly -eq Infrastructure
    if ($domain.linesCovered -ne 9 -or $domain.linesTotal -ne 10 -or
        $unloaded.linesCovered -ne 0 -or $unloaded.linesTotal -ne 10) {
        throw 'Coverage fixture counts differ from the union of executable lines.'
    }
    Write-Output 'Coverage fixture passed at exactly 90% and preserved the zero-hit assembly.'
}
finally {
    $owned = Get-Item -LiteralPath $workspace.FullName
    if ($owned.FullName -ne $workspace.FullName -or $owned.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        throw 'Refusing to remove a directory outside the owned coverage fixture workspace.'
    }
    Remove-Item -LiteralPath $owned.FullName -Recurse -Force
}
