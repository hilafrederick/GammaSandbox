param(
    [string]$Profile = 'docs/performance/decay-series-profile-before.json',
    [string]$Reference = 'docs/performance/decay-series-full-transport.json'
)
$ErrorActionPreference = 'Stop'
$profileReport = Get-Content -LiteralPath $Profile -Raw | ConvertFrom-Json
$referenceReport = Get-Content -LiteralPath $Reference -Raw | ConvertFrom-Json
if ($profileReport.workerSha256 -ne $referenceReport.workerSha256) { throw 'Comparisons require the same worker executable.' }
function Median($values) {
    $ordered = @($values | Sort-Object)
    if ($ordered.Count -eq 0) { throw 'No observations.' }
    if ($ordered.Count % 2) { return $ordered[[int][math]::Floor($ordered.Count / 2)] }
    return ($ordered[$ordered.Count / 2 - 1] + $ordered[$ordered.Count / 2]) / 2
}
$compared = 0
foreach ($row in $profileReport.rows | Where-Object threads -eq 1) {
    $matched = @($referenceReport.rows | Where-Object { $_.source -eq $row.source -and $_.seed -eq $row.seed -and $_.threads -eq 1 })
    if ($matched.Count -ne 1 -or $matched[0].sourceSignature -ne $row.sourceSignature -or
        $matched[0].rawSha256 -ne $row.rawSha256 -or $matched[0].events -ne $row.events) {
        throw "Instrumented/reference spectrum mismatch: $($row.source), seed $($row.seed)."
    }
    $compared++
}
Write-Output "PASS $compared single-thread instrumented/reference raw spectra are identical."
foreach ($row in $referenceReport.rows) {
    if ($row.profile) { throw 'Throughput reference must disable profiling.' }
    if ($row.source.Contains('photon')) {
        $emitted = ($row.photons | Measure-Object histories -Sum).Sum
    } else { $emitted = $row.timing.rootDecays }
    if ($emitted -ne $row.events) { throw "Emission accounting mismatch: $($row.source)." }
}
Write-Output 'PASS throughput-reference initiating root/photon accounting.'
$summary = foreach ($group in $referenceReport.rows | Group-Object source, threads) {
    $rows = @($group.Group)
    [pscustomobject]@{
        Source = $rows[0].source; Threads = $rows[0].threads; Repetitions = $rows.Count
        NativeMedian = [math]::Round((Median $rows.nativeSeconds), 4)
        NativeMin = ($rows.nativeSeconds | Measure-Object -Minimum).Minimum
        NativeMax = ($rows.nativeSeconds | Measure-Object -Maximum).Maximum
        WallMedian = [math]::Round((Median $rows.wallSeconds), 4)
    }
}
$summary | Format-Table -AutoSize
foreach ($group in $profileReport.rows | Group-Object source) {
    $source = $group.Name
    $seedSet = @($group.Group.seed)
    $off = @($referenceReport.rows | Where-Object { $_.source -eq $source -and $_.threads -eq 1 -and $seedSet.Contains($_.seed) })
    $overhead = (Median $group.Group.nativeSeconds) / (Median $off.nativeSeconds) - 1
    Write-Output ("Profiling overhead for {0}: {1:P2} (matched-seed medians)." -f $source, $overhead)
}
