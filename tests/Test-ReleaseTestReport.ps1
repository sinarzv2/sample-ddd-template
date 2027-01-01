#requires -Version 7.2
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Read-ReleaseTestReport.ps1"
$path = New-TemporaryFile
$namespace = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'

function New-Result([int]$Execution, [string]$Outcome) {
    '<t:UnitTestResult executionId="00000000-0000-0000-0000-{0:D12}" testId="00000000-0000-0000-0000-000000000100" outcome="{1}" />' -f $Execution, $Outcome
}

function Write-Report([int]$Total, [int]$Executed, [int]$Passed, [int]$Failed, [int]$Skipped,
    [string[]]$Records, [string]$Outcome = 'Completed', [int]$Aborted = 0) {
    $results = if ($null -ne $Records) { "<Results>$($Records -join '')</Results>" }
    @"
<TestRun xmlns="$namespace" xmlns:t="$namespace">
  $results
  <ResultSummary outcome="$Outcome">
    <Counters total="$Total" executed="$Executed" passed="$Passed" failed="$Failed" error="0" timeout="0"
      aborted="$Aborted" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="$Skipped"
      disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
  </ResultSummary>
</TestRun>
"@ | Set-Content -LiteralPath $path.FullName
}

function Assert-Report([string]$Name, [string]$Counts, [string]$Issue, [int]$ExitCode, [int]$ExpectedCount) {
    $report = Read-ReleaseTestReport -Path $path.FullName -TestExitCode $ExitCode -ExpectedCount $ExpectedCount
    $actualCounts = @($report.Passed, $report.Failed, $report.Skipped, $report.Total) -join '/'
    $issues = $report.Issues -join '; '
    if ($actualCounts -ne $Counts -or ($Issue -and !$issues.Contains($Issue)) -or (!$Issue -and $issues)) {
        throw "$Name produced $actualCounts with issues [$issues]. Expected $Counts and issue [$Issue]."
    }
    $verdict = if ($issues) { 'rejected' } else { 'accepted' }
    Write-Output "$Name - $verdict ($actualCounts)"
}

try {
    $passed = New-Result 1 Passed
    $skipped = New-Result 2 NotExecuted
    Write-Report 3 0 0 0 0 @((New-Result 1 NotExecuted), $skipped, (New-Result 3 NotExecuted))
    Assert-Report 'VSTest all skipped with zero summary skips' '0/0/3/3' 'counter notExecuted is 0 but records show 3' -ExpectedCount 3

    Write-Report 2 1 1 0 0 @($passed, $skipped)
    Assert-Report 'VSTest mixed results with zero summary skips' '1/0/1/2' 'counter notExecuted is 0 but records show 1'
    Write-Report 2 1 1 0 1 @($passed, $skipped)
    Assert-Report 'CI rejects one mandatory skip with matching counters' '1/0/1/2' 'mandatory tests were skipped' -ExpectedCount 1

    Write-Report 2 2 2 0 0 @($passed, (New-Result 2 Passed))
    Assert-Report 'All passed' '2/0/0/2' -ExpectedCount 2
    Assert-Report 'Nonzero process exit' '2/0/0/2' 'dotnet test exited 7' -ExitCode 7
    Assert-Report 'E2E count mismatch' '2/0/0/2' 'expected 3 passing tests' -ExpectedCount 3

    Write-Report 4 2 1 1 0 @($passed, (New-Result 2 Failed), (New-Result 3 Aborted), (New-Result 4 Inconclusive)) -Outcome Failed -Aborted 1
    Assert-Report 'Failed, aborted and inconclusive results' '1/1/0/4' 'mandatory tests failed'
    Write-Report 2 1 1 0 1 @($passed, $skipped, $skipped)
    Assert-Report 'Duplicate execution' '1/0/1/2' 'duplicate TRX execution ID'
    Write-Report 2 2 2 0 0 @($passed)
    Assert-Report 'Some result records missing' '1/0/0/1' 'counter total is 2 but records show 1'

    Write-Report 2 2 2 0 0
    Assert-Report 'Complete summary only' '2/0/0/2'
    Write-Report 2 1 1 0 1 @()
    Assert-Report 'Summary-only mandatory skip' '1/0/1/2' 'mandatory tests were skipped'
    Write-Report 2 1 1 0 0
    Assert-Report 'Incomplete summary only' '1/0//2' 'summary cannot account for all tests'
    Write-Report 2 1 1 0 1 -Outcome Aborted -Aborted 1
    Assert-Report 'Aborted summary cannot establish skips' '1/0//2' 'TRX counter aborted is 1'
    Write-Report 0 0 0 0 0
    Assert-Report 'Zero tests' '0/0/0/0' 'no passing tests reported'

    '<TestRun' | Set-Content -LiteralPath $path.FullName
    Assert-Report 'Malformed report' '///' 'unreadable or malformed TRX'
    Remove-Item -LiteralPath $path.FullName
    Assert-Report 'Missing report' '///' 'missing TRX'
}
finally {
    if (Test-Path -LiteralPath $path.FullName) { Remove-Item -LiteralPath $path.FullName }
}
