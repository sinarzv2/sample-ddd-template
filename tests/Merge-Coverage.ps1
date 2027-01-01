#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$ResultsDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$minimums = [ordered]@{ Domain = 90; Application = 85; SharedKernel = 80; Api = 0; Infrastructure = 0 }
$integrationAssemblies = @($minimums.Keys)
$suites = [ordered]@{
    domain = @('Domain', 'SharedKernel')
    application = @('Application', 'Domain', 'SharedKernel')
    architecture = $integrationAssemblies
    'api-fast' = $integrationAssemblies
    'api-services' = $integrationAssemblies
    'infrastructure-fast' = $integrationAssemblies
    'infrastructure-services' = $integrationAssemblies
    'redis-cluster' = $integrationAssemblies
}
$assemblies = @{}
foreach ($assembly in $minimums.Keys) { $assemblies[$assembly] = @{} }

foreach ($suite in $suites.Keys) {
    $directory = Join-Path $ResultsDirectory $suite
    $reports = @(Get-ChildItem -LiteralPath $directory -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^[0-9a-f-]{36}$' } |
        ForEach-Object { Get-Item -LiteralPath (Join-Path $_.FullName 'coverage.json') -ErrorAction SilentlyContinue })
    # VSTest also copies the attachment into the TRX deployment directory.
    if ($reports.Count -ne 1) { throw "Expected one Coverlet attachment for $suite, found $($reports.Count)." }
    $raw = Get-Content -LiteralPath $reports[0].FullName -Raw | ConvertFrom-Json -AsHashtable -Depth 100
    foreach ($assembly in $suites[$suite]) {
        if (!$raw["$assembly.dll"].Count) { throw "Coverage assembly $assembly is absent in $suite." }
    }
    foreach ($module in $raw.Keys) {
        $assembly = [IO.Path]::GetFileNameWithoutExtension($module)
        if (!$assemblies.ContainsKey($assembly)) { throw "Unexpected coverage module $module in $suite." }
        foreach ($document in $raw[$module].GetEnumerator()) {
            $path = [IO.Path]::GetRelativePath($root, $document.Key).Replace('\', '/')
            if ($path -notlike 'src/*' -or !(Test-Path -LiteralPath (Join-Path $root $path) -PathType Leaf)) {
                throw "Unresolved source for $module in ${suite}: $($document.Key)"
            }
            if (!$assemblies[$assembly].ContainsKey($path)) {
                $assemblies[$assembly][$path] = @{ Lines = @{}; Branches = @{} }
            }
            $file = $assemblies[$assembly][$path]
            foreach ($type in $document.Value.GetEnumerator()) {
                foreach ($method in $type.Value.GetEnumerator()) {
                    foreach ($line in $method.Value.Lines.GetEnumerator()) {
                        $number = [int]$line.Key
                        $file.Lines[$number] = [Math]::Max([int]$file.Lines[$number], [int]$line.Value)
                    }
                    foreach ($branch in $method.Value.Branches) {
                        $number = [int]$branch.Line
                        if (!$file.Branches.ContainsKey($number)) { $file.Branches[$number] = @{} }
                        $key = "$($type.Key)|$($method.Key)|$($branch.Offset)|$($branch.EndOffset)|$($branch.Path)|$($branch.Ordinal)"
                        $branches = $file.Branches[$number]
                        $branches[$key] = [Math]::Max([int]$branches[$key], [int]$branch.Hits)
                    }
                }
            }
        }
    }
}

function Get-Rate([int]$Covered, [int]$Total) {
    if (!$Total) { return '0' }
    ([decimal]$Covered / $Total).ToString('0.############################', [cultureinfo]::InvariantCulture)
}

function Format-Count([int]$Covered, [int]$Total) {
    if (!$Total) { return "$Covered / $Total" }
    $percent = ([decimal]$Covered / $Total).ToString('P2', [cultureinfo]::InvariantCulture)
    "$Covered / $Total ($percent)"
}

function Escape([string]$Text) { [Security.SecurityElement]::Escape($Text) }

$output = New-Item -ItemType Directory -Force -Path (Join-Path $ResultsDirectory 'coverage')
$summary = [System.Collections.Generic.List[object]]::new()
$index = [System.Collections.Generic.List[string]]::new()
$failures = [System.Collections.Generic.List[string]]::new()
$html = '<!doctype html><html lang="en"><meta charset="utf-8"><title>Release coverage</title>'
foreach ($assembly in $minimums.Keys) {
    $files = $assemblies[$assembly]
    $linesTotal = $linesCovered = $branchesTotal = $branchesCovered = 0
    $rows = [System.Collections.Generic.List[string]]::new()
    $classes = [System.Collections.Generic.List[string]]::new()
    foreach ($path in ($files.Keys | Sort-Object)) {
        $file = $files[$path]
        $lineNumbers = @($file.Lines.Keys | Sort-Object)
        $covered = @($lineNumbers | Where-Object { $file.Lines[$_] -gt 0 }).Count
        $missed = @($lineNumbers | Where-Object { $file.Lines[$_] -eq 0 })
        $branchCount = $branchHits = 0
        $lineXml = [System.Collections.Generic.List[string]]::new()
        foreach ($number in (@($lineNumbers + @($file.Branches.Keys)) | Sort-Object -Unique)) {
            $hits = [int]$file.Lines[$number]
            $attributes = 'branch="false"'
            if ($file.Branches.ContainsKey($number)) {
                $branches = $file.Branches[$number]
                $hitCount = @($branches.Values | Where-Object { $_ -gt 0 }).Count
                $branchCount += $branches.Count
                $branchHits += $hitCount
                $percent = [Math]::Floor(100 * $hitCount / $branches.Count)
                $attributes = "branch=`"true`" condition-coverage=`"$percent% ($hitCount/$($branches.Count))`""
            }
            $lineXml.Add("<line number=`"$number`" hits=`"$hits`" $attributes />")
        }
        $linesTotal += $lineNumbers.Count
        $linesCovered += $covered
        $branchesTotal += $branchCount
        $branchesCovered += $branchHits
        $escapedPath = Escape $path
        $lineRate = Get-Rate $covered $lineNumbers.Count
        $branchRate = Get-Rate $branchHits $branchCount
        $classes.Add("<class name=`"$escapedPath`" filename=`"$escapedPath`" line-rate=`"$lineRate`" branch-rate=`"$branchRate`" complexity=`"0`"><methods/><lines>$($lineXml -join '')</lines></class>")
        $rows.Add("<tr><th scope='row'>$escapedPath</th><td>$(Format-Count $covered $lineNumbers.Count)</td><td>$(Format-Count $branchHits $branchCount)</td><td>$($missed -join ', ')</td></tr>")
    }
    if (!$linesTotal) { throw "Coverage assembly $assembly has no executable lines." }
    $target = $minimums[$assembly]
    $passed = [long]$linesCovered * 100 -ge [long]$linesTotal * $target
    $threshold = if (!$target) { 'Report only' } elseif ($passed) { "$target% passed" } else { "$target% failed" }
    $lineRate = Get-Rate $linesCovered $linesTotal
    $branchRate = Get-Rate $branchesCovered $branchesTotal
    $summary.Add([ordered]@{
        assembly = $assembly; linesCovered = $linesCovered; linesTotal = $linesTotal
        branchesCovered = $branchesCovered; branchesTotal = $branchesTotal; minimumLinePercent = $target
    })
    @"
<?xml version="1.0" encoding="utf-8"?>
<coverage line-rate="$lineRate" branch-rate="$branchRate" lines-covered="$linesCovered" lines-valid="$linesTotal" branches-covered="$branchesCovered" branches-valid="$branchesTotal" complexity="0" version="17K" timestamp="$([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())">
<sources><source>.</source></sources>
<packages><package name="$assembly" line-rate="$lineRate" branch-rate="$branchRate" complexity="0"><classes>
$($classes -join "`n")
</classes></package></packages></coverage>
"@ | Set-Content -LiteralPath (Join-Path $output.FullName "$assembly.cobertura.xml")
    $lineCount = Format-Count $linesCovered $linesTotal
    $branchSummary = Format-Count $branchesCovered $branchesTotal
    "$html<h1>$assembly coverage</h1><p>Lines: $lineCount. Branches: $branchSummary. Gate: $threshold.</p>
<p><a href='index.html'>All assemblies</a></p>
<table><thead><tr><th>File</th><th>Lines</th><th>Branches</th><th>Uncovered lines</th></tr></thead><tbody>
$($rows -join "`n")</tbody></table></html>" | Set-Content -LiteralPath (Join-Path $output.FullName "$assembly.html")
    $index.Add("<tr><th scope='row'><a href='$assembly.html'>$assembly</a></th><td>$lineCount</td><td>$branchSummary</td><td>$threshold</td></tr>")
    Write-Output "$assembly - lines $lineCount, branches $branchSummary, gate $threshold"
    if (!$passed) { $failures.Add("$assembly ($linesCovered/$linesTotal < $target%)") }
}
$summary | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output.FullName 'summary.json')
"$html<h1>Release coverage</h1>
<table><thead><tr><th>Assembly</th><th>Lines</th><th>Branches</th><th>Line gate</th></tr></thead><tbody>
$($index -join "`n")</tbody></table></html>" | Set-Content -LiteralPath (Join-Path $output.FullName 'index.html')
if ($failures.Count) { throw "Line coverage thresholds missed: $($failures -join ', ')." }
