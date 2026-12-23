param([Parameter(Mandatory)][string]$Evidence)

$raw = Get-Content -Raw -LiteralPath $Evidence | ConvertFrom-Json
if ($raw.samples.Count -lt 2) { throw 'Expected at least two observations.' }

$metrics = 'WriteRoundTripMs', 'WriteObservedMs', 'DiagnosticsMs', 'HistoryMs', 'LastCommitMs'
$summary = foreach ($metric in $metrics) {
    $values = @($raw.samples | ForEach-Object { $_.$metric } | Sort-Object)
    [pscustomobject]@{
        Metric = $metric
        Samples = $values.Count
        P50 = [Math]::Round($values[[Math]::Ceiling(0.50 * $values.Count) - 1], 2)
        P95 = [Math]::Round($values[[Math]::Ceiling(0.95 * $values.Count) - 1], 2)
        P99 = [Math]::Round($values[[Math]::Ceiling(0.99 * $values.Count) - 1], 2)
    }
}
$summary | Format-Table
$first = $raw.samples[0]
$last = $raw.samples[-1]
$interval = $last.ElapsedSeconds - $first.ElapsedSeconds
[pscustomobject]@{
    RuntimeSeconds = [Math]::Round($raw.durationSeconds, 2)
    Persisted = $last.Persisted
    RowsPerSecond = [Math]::Round(($last.Persisted - $first.Persisted) / $interval, 1)
    MaximumSampledQueue = ($raw.samples.QueueDepth | Measure-Object -Maximum).Maximum
    Dropped = $last.Dropped
    Failed = $last.Failed
    PeakSampledWorkingSetMiB = [Math]::Round(($raw.samples.TestHostWorkingSetBytes | Measure-Object -Maximum).Maximum / 1MB, 1)
    AveragePercentOfOneCore = [Math]::Round(($last.TestHostCpuMs - $first.TestHostCpuMs) / (10 * $interval), 1)
} | Format-List
