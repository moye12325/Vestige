# End-to-end smoke checks without access to an actual photo library.
$ErrorActionPreference = 'Stop'
$runner = Join-Path $PSScriptRoot 'Run.ps1'
function Assert-ProofRun([string[]]$Options, [int]$ExpectedCode, [string[]]$ExpectedLines) {
    $lines = @(& pwsh -NoProfile -File $runner @Options 2>&1)
    if ($LASTEXITCODE -ne $ExpectedCode -or (Compare-Object $ExpectedLines $lines -SyncWindow 0 -CaseSensitive)) {
        throw 'Unexpected exit status or unapproved output.'
    }
}
$env:REVIEWPROOF_SOURCE = 'invalid-private-marker'
Assert-ProofRun @('-SelfTest','-RawOnly') 0 @(
    'PASS sample count=2', 'PASS rawactual count=2', 'PASS rawguard count=2',
    'PASS rawpane count=2', 'PASS rawdevelop count=2', 'PASS integrity count=2', 'PASS cleanup'
)
Assert-ProofRun @('-RawOnly','-Raw') 1 @('FAIL input', 'PASS cleanup')
Assert-ProofRun @('-RawOnly') 1 @('FAIL input', 'PASS cleanup')
Assert-ProofRun @() 1 @('FAIL input', 'PASS cleanup')
Assert-ProofRun @('-SelfTest') 0 @(
    'PASS scan nonraw=8 raw=5', 'PASS associations unique=3 ambiguous=1 missing=4',
    'PASS thumbnails count=8', 'PASS preview count=2', 'SKIP raw',
    'PASS comparison', 'PASS decisions', 'PASS filters', 'PASS reopen', 'PASS position',
    'PASS import count=6', 'PASS photoshop count=6',
    'PASS retrychanged count=1', 'PASS retrymissing count=1', 'PASS retryrestored count=3',
    'PASS transfer count=3', 'PASS pairkeep count=3', 'PASS pairlock count=3', 'PASS pairrestore count=6',
    'PASS integrity count=14', 'PASS inventory', 'PASS cleanup'
)
# The synthetic RAWs are intentionally invalid. Fail closed after anonymous copies exist.
Assert-ProofRun @('-SelfTest','-Raw') 1 @(
    'PASS scan nonraw=8 raw=5', 'PASS associations unique=3 ambiguous=1 missing=4',
    'PASS thumbnails count=8', 'PASS preview count=2', 'PASS inventory',
    'FAIL raw', 'PASS cleanup'
)
'PASS smoke'
