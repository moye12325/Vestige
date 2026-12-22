# Exercise the public launcher in disposable processes with no real input.
$ErrorActionPreference = 'Stop'
$env:FRAMEPROOF_SOURCE = $null
$runner = Join-Path $PSScriptRoot 'Run.ps1'
if (!(Test-Path -LiteralPath $runner)) { throw 'launcher missing' }
$missing = & pwsh -NoProfile -File $runner -DevelopOnly 2>&1
if ($LASTEXITCODE -ne 1 -or ($missing -join '|') -cne 'FAIL input|PASS cleanup') { throw 'develop missing input guard' }
$develop = @(& pwsh -NoProfile -File $runner -SelfTest -DevelopOnly 2>&1)
if ($LASTEXITCODE -ne 0) { throw 'develop synthetic run failed' }
$expectedDevelop = @(
    'PASS scan jpeg=8', 'PASS sample count=8', 'PASS recipe count=1 blocked=3',
    'PASS conflicts blocked=5', 'PASS cancel blocked=3', 'PASS privacy blocked=3',
    'PASS orientation count=8 variants=8', 'PASS develop preview=8 full=8 paired=8',
    'PASS layout rotated=8 full=8', 'PASS layers preview=8 full=8 kinds=3', 'PASS privacy count=24 icc=24', 'PASS integrity count=8', 'PASS cleanup'
)
$timings = @($develop | Where-Object { $_ -cmatch '^PASS timing ' })
$checks = @($develop | Where-Object { $_ -cnotmatch '^PASS timing ' })
if (($checks -join '|') -cne ($expectedDevelop -join '|') -or $timings.Count -ne 5) { throw 'develop result' }
foreach ($kind in 'decode','render','export','localrender','localexport') {
    $row = @($timings -cmatch "^PASS timing $kind=8 ")
    if ($row.Count -ne 1 -or $row[0] -cnotmatch ' p50us=(\d+) p95us=(\d+) maxus=(\d+)$' -or
        [long]$Matches[1] -le 0 -or [long]$Matches[1] -gt [long]$Matches[2] -or [long]$Matches[2] -ne [long]$Matches[3]) {
        throw 'develop timing'
    }
}
$denied = & pwsh -NoProfile -File $runner 2>&1
if ($LASTEXITCODE -eq 0 -or ($denied -join '|') -cne 'FAIL input|PASS cleanup') { throw 'missing input guard' }
$result = & pwsh -NoProfile -File $runner -SelfTest 2>&1
if ($LASTEXITCODE -ne 0) { throw 'synthetic run failed' }
foreach ($expected in 'PASS orientation count=8 variants=8','PASS templates count=12 preview=24 full=24',
    'PASS marks kinds=4 prints=2','PASS batch count=2 blocked=2','PASS privacy count=28 icc=28',
    'PASS privacy blocked=3','PASS window count=12','PASS integrity count=8','PASS cleanup') {
    if ($result -cnotcontains $expected) { throw 'missing anonymous result' }
}
'PASS smoke'
