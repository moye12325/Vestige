param(
    [Parameter(Mandatory)][string] $PackageDirectory,
    [Parameter(Mandatory)][string] $ReportDirectory
)
$ErrorActionPreference = 'Stop'
$package = (Resolve-Path -LiteralPath $PackageDirectory).Path
New-Item -ItemType Directory -Path $ReportDirectory -Force | Out-Null
$reports = (Resolve-Path -LiteralPath $ReportDirectory).Path
$required = @('Vestige.exe', 'coreclr.dll', 'e_sqlite3.dll', 'HurlbertVisionLab.LibRawWrapperCore.dll', 'Ijwhost.dll',
    'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll', 'vc-runtime-manifest.json', 'THIRD-PARTY-NOTICES.md')
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $package $name) -PathType Leaf)) {
        throw "Missing packaged dependency: $name"
    }
}
$manifest = Get-Content -LiteralPath (Join-Path $package 'vc-runtime-manifest.json') -Raw | ConvertFrom-Json
if (@($manifest.files).Count -lt 3) { throw 'The CRT manifest is incomplete.' }
foreach ($item in $manifest.files) {
    if ([IO.Path]::GetFileName($item.file) -cne $item.file) { throw 'Invalid manifest file name.' }
    $path = Join-Path $package $item.file
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $item.sha256) {
        throw "CRT hash mismatch: $($item.file)"
    }
}
$fixture = Join-Path $reports 'synthetic.dng'
python (Join-Path $PSScriptRoot 'generate-smoke-dng.py') $fixture
if ($LASTEXITCODE -ne 0) { throw 'Could not generate the RAW smoke fixture.' }
function Invoke-PackageCheck([string] $report) {
    $arguments = @('--verify-package', ('"' + $fixture + '"'), ('"' + $report + '"'))
    $process = Start-Process -FilePath (Join-Path $package 'Vestige.exe') -ArgumentList $arguments -WorkingDirectory $reports -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(30000)) {
        Stop-Process -Id $process.Id
        throw 'Packaged dependency verification timed out.'
    }
    return $process.ExitCode
}
$report = Join-Path $reports 'package-verification.json'
if ((Invoke-PackageCheck $report) -ne 0) {
    if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
    throw 'Packaged RAW/SQLite/runtime verification failed.'
}
$result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
if (!$result.success) { throw 'Packaged verification did not report success.' }
# A developer machine may have a global CRT: missing package files must still fail.
$crt = Join-Path $package 'msvcp140.dll'
$hidden = Join-Path $package 'msvcp140.dll.verification-disabled'
if (Test-Path -LiteralPath $hidden) { throw 'A previous verification left a disabled CRT.' }
Move-Item -LiteralPath $crt -Destination $hidden
try {
    $negativeReport = Join-Path $reports 'missing-crt-verification.json'
    if ((Invoke-PackageCheck $negativeReport) -eq 0) { throw 'Missing CRT was silently accepted.' }
    $failure = Get-Content -LiteralPath $negativeReport -Raw | ConvertFrom-Json
    if ($failure.success -or $failure.error -notlike '*msvcp140.dll*') {
        throw 'Missing CRT did not produce the expected diagnostic.'
    }
} finally {
    Move-Item -LiteralPath $hidden -Destination $crt
}
$application = Start-Process -FilePath (Join-Path $package 'Vestige.exe') -WorkingDirectory $reports -WindowStyle Hidden -PassThru
try {
    if (!$application.WaitForInputIdle(15000) -or $application.WaitForExit(1500)) {
        throw 'Vestige did not stay running after startup.'
    }
} finally {
    if (!$application.HasExited) { Stop-Process -Id $application.Id }
}
Get-Content -LiteralPath $report
Write-Output 'Package verification passed: local runtimes, RAW, SQLite, missing-CRT rejection, and application startup.'
