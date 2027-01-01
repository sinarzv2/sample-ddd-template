function Read-ReleaseTestReport([string]$Path, [int]$TestExitCode, [int]$ExpectedCount) {
    $issues = [System.Collections.Generic.List[string]]::new()
    $report = [pscustomobject]@{ Passed = $null; Failed = $null; Skipped = $null; Total = $null; Issues = $issues }
    if ($TestExitCode -ne 0) { $issues.Add("dotnet test exited $TestExitCode") }
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) {
        $issues.Add('missing TRX')
        return $report
    }

    try {
        $trx = [xml]::new()
        $trx.Load($Path)
    }
    catch {
        $issues.Add('unreadable or malformed TRX')
        return $report
    }

    $ns = [System.Xml.XmlNamespaceManager]::new($trx.NameTable)
    $ns.AddNamespace('trx', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
    $summaries = $trx.SelectNodes('/trx:TestRun/trx:ResultSummary', $ns)
    $counters = $trx.SelectNodes('/trx:TestRun/trx:ResultSummary/trx:Counters', $ns)
    $counts = @{}
    $reliableCounters = $true
    $required = 'total', 'executed', 'passed', 'failed', 'notExecuted'
    $other = 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted', 'notRunnable',
        'disconnected', 'warning', 'completed', 'inProgress', 'pending'
    if ($summaries.Count -ne 1 -or $counters.Count -ne 1) {
        $issues.Add('expected one TRX summary with counters')
    }
    else {
        if ($summaries[0].GetAttribute('outcome') -notin 'Completed', 'Passed') {
            $issues.Add('TRX summary outcome does not allow acceptance')
        }
        foreach ($counter in ($required + $other)) {
            if ($counter -in $other -and !$counters[0].HasAttribute($counter)) { continue }
            $value = 0
            if (![int]::TryParse($counters[0].GetAttribute($counter), [ref]$value) -or $value -lt 0) {
                $issues.Add("missing or invalid TRX counter: $counter")
                $reliableCounters = $false
                continue
            }
            $counts[$counter] = $value
            if ($counter -in $other -and $value -gt 0) {
                $issues.Add("TRX counter $counter is $value")
                $reliableCounters = $false
            }
        }
    }

    $resultSets = $trx.SelectNodes("/trx:TestRun/*[local-name()='Results']", $ns)
    $records = $trx.SelectNodes("/trx:TestRun/*[local-name()='Results']/*", $ns)
    if ($resultSets.Count -gt 1) { $issues.Add('multiple TRX Results sections') }
    if ($resultSets.Count -eq 1 -and $resultSets[0].NamespaceURI -ne $ns.LookupNamespace('trx')) {
        $issues.Add('invalid TRX Results namespace')
    }
    if ($records.Count -gt 0) {
        $report.Passed = $report.Failed = $report.Skipped = $report.Total = 0
        $executions = [System.Collections.Generic.HashSet[guid]]::new()
        $otherOutcomes = [System.Collections.Generic.HashSet[string]]::new()
        foreach ($record in $records) {
            if ($record.LocalName -ne 'UnitTestResult' -or $record.NamespaceURI -ne $ns.LookupNamespace('trx')) {
                $issues.Add('unexpected TRX result record')
                continue
            }
            $id = [guid]::Empty
            if (![guid]::TryParse($record.GetAttribute('executionId'), [ref]$id) -or $id -eq [guid]::Empty) {
                $issues.Add('invalid TRX execution ID')
                continue
            }
            if (!$executions.Add($id)) {
                $issues.Add('duplicate TRX execution ID')
                continue
            }
            $report.Total++
            switch ($record.GetAttribute('outcome')) {
                'Passed' { $report.Passed++ }
                'Failed' { $report.Failed++ }
                { $_ -in 'NotExecuted', 'Skipped' } { $report.Skipped++ }
                default {
                    # Never print raw TRX content in diagnostics.
                    $outcome = if ($_ -in $other) { $_ } else { 'unknown or missing' }
                    if ($otherOutcomes.Add($outcome)) { $issues.Add("non-passing TRX outcome: $outcome") }
                }
            }
        }
        $recordCounts = @{ total = $report.Total; passed = $report.Passed; failed = $report.Failed; notExecuted = $report.Skipped }
        if ($recordCounts.total -eq ($recordCounts.passed + $recordCounts.failed + $recordCounts.notExecuted)) {
            $recordCounts.executed = $report.Passed + $report.Failed
        }
        foreach ($counter in $required) {
            if ($counts.ContainsKey($counter) -and $recordCounts.ContainsKey($counter) -and
                $counts[$counter] -ne $recordCounts[$counter]) {
                $issues.Add("TRX counter $counter is $($counts[$counter]) but records show $($recordCounts[$counter])")
            }
        }
    }
    else {
        # Summary-only reports must account for every test before their skip count is trusted.
        $report.Total = $counts.total
        $report.Passed = $counts.passed
        $report.Failed = $counts.failed
        if ($reliableCounters -and $null -notin @($counts.total, $counts.executed, $counts.passed, $counts.failed, $counts.notExecuted) -and
            $counts.executed -eq ($counts.passed + $counts.failed) -and
            $counts.total -eq ($counts.executed + $counts.notExecuted)) {
            $report.Skipped = $counts.notExecuted
        }
        else { $issues.Add('TRX summary cannot account for all tests without result records') }
    }

    if ($report.Skipped -gt 0) { $issues.Add('mandatory tests were skipped') }
    if ($report.Failed -gt 0) { $issues.Add('mandatory tests failed') }
    if ($report.Passed -le 0 -or $null -eq $report.Passed) { $issues.Add('no passing tests reported') }
    if ($ExpectedCount -gt 0 -and $report.Passed -ne $ExpectedCount) {
        $issues.Add("expected $ExpectedCount passing tests")
    }
    return $report
}
