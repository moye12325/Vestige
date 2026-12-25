# Run in a separate PowerShell process. No real input is needed.
$ErrorActionPreference = 'Stop'
$env:SPEEDPROOF_SOURCE = $null
$runner = Join-Path $PSScriptRoot 'Run.ps1'
if (!(Test-Path -LiteralPath $runner)) { throw 'missing launcher' }
$guard = & pwsh -NoProfile -File $runner 2>&1
if ($LASTEXITCODE -eq 0 -or ($guard -join '|') -cne 'FAIL input|PASS cleanup') { throw 'input guard' }
$lines = & pwsh -NoProfile -File $runner -SelfTest 2>&1
if ($LASTEXITCODE -ne 0) { throw 'synthetic verification failed' }
foreach ($check in 'PASS sample jpeg=24 count=24','PASS cache hits=240 checks=240','PASS pages count=33 reused=108',
    'PASS zoom fit=8 actual=8','PASS integrity count=24','PASS cleanup') {
    if ($lines -cnotcontains $check) { throw 'missing check' }
}
$counts = @{ thumb=24; reuse=240; initial=6; immediate=9; forward=9; back=9; fit=24; fitRepeat=24; actual=8; actualRepeat=8; zoomOut=8; zoomIn=8 }
function Assert-Timings($lines, $counts) {
    foreach ($metric in $counts.Keys) {
        $matchesForMetric = @($lines | Where-Object { $_ -cmatch "^TIME $metric n=$($counts[$metric]) p50_us=([0-9.]+) p95_us=([0-9.]+) max_us=([0-9.]+)$" })
        if ($matchesForMetric.Count -ne 1) { throw 'timing missing' }
        $values = $matchesForMetric[0].Split(' ')[3..5] | ForEach-Object { [double]($_.Split('=')[1]) }
        if ($values[0] -lt 0 -or $values[0] -gt $values[1] -or $values[1] -gt $values[2]) { throw 'quantiles' }
    }
}
Assert-Timings $lines $counts
foreach ($phase in 'baseline','thumb','pages','fit','actual','pressure','zoom','collected') {
    if (@($lines -cmatch "^MEM $phase ws_mib=\d+ private_mib=\d+ managed_mib=\d+ peak_ws_mib=\d+$").Count -ne 1) { throw 'memory missing' }
}
if (!($lines -cmatch '^PASS pressure .*evicted=1$')) { throw 'cache eviction' }
$scale = & pwsh -NoProfile -File $runner -ReviewScale 2>&1
if ($LASTEXITCODE -ne 0) { throw 'review scale failed' }
foreach ($check in 'PASS review pages=182 marked=1087 undo=22','PASS integrity count=1087','PASS cleanup') {
    if ($scale -cnotcontains $check) { throw 'missing review check' }
}
Assert-Timings $scale @{ earliest=1; latest=1; cancel=1; next=181; mark=1087; undo=22; reapply=22; pending=1; kept=1; restore=1; exifSort=3 }
'PASS smoke'
