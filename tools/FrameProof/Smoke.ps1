# Exercise the public launcher in disposable processes with no real input.
$ErrorActionPreference = 'Stop'
$env:FRAMEPROOF_SOURCE = $null
$runner = Join-Path $PSScriptRoot 'Run.ps1'
if (!(Test-Path -LiteralPath $runner)) { throw 'launcher missing' }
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
