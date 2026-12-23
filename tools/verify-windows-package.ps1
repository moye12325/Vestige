param(
    [Parameter(Mandatory)][string] $PackageDirectory,
    [Parameter(Mandatory)][string] $ReportDirectory
)
$ErrorActionPreference = 'Stop'
$package = (Resolve-Path -LiteralPath $PackageDirectory).Path
New-Item -ItemType Directory -Path $ReportDirectory -Force | Out-Null
$reports = (Resolve-Path -LiteralPath $ReportDirectory).Path
$required = @('Vestige.exe', 'coreclr.dll', 'e_sqlite3.dll', 'HurlbertVisionLab.LibRawWrapperCore.dll', 'Ijwhost.dll',
    'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll', 'vc-runtime-manifest.json', 'LICENSE', 'THIRD-PARTY-NOTICES.md')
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
function Assert-WorkflowReport($result) {
    $card = $result.cardImport
    if ($card.copied -ne 3 -or $card.verifiedOnRetry -ne 3 -or !($card.contentMatched -is [bool] -and $card.contentMatched)) {
        throw 'Synthetic card import, retry or byte comparison failed.'
    }
    $signature = $result.signature
    if ($signature.width -ne 512 -or $signature.height -le 0 -or $signature.height -gt 512 -or
        !($signature.transparent -is [bool] -and $signature.transparent)) {
        throw 'Transparent signature PNG verification failed.'
    }
    $develop = $result.develop
    if ($develop.bitsPerChannel -ne 16 -or !$develop.matchedRaw -or !$develop.pixelMatch -or !$develop.framedPixelMatch -or
        $develop.width -le 0 -or $develop.height -le 0 -or $develop.captureMetadataMatch -ne $true) {
        throw 'Paired RAW, automatic adjustments or framed 16-bit PNG read-back failed.'
    }
    $frame = $result.frame
    if ($frame.sourceWidth -ne 600 -or $frame.sourceHeight -ne 400 -or $frame.width -ne 680 -or $frame.height -ne 680 -or
        !($frame.signatureVisible -is [bool] -and $frame.signatureVisible) -or $frame.captureMetadataMatch -ne $true) {
        throw 'Signed JPEG export or decoded dimensions verification failed.'
    }
    if (!($result.cleanup -is [bool] -and $result.cleanup) -or $result.workspaceName -notmatch '^Vestige\.Package-[a-zA-Z0-9._-]+$' -or
        (Test-Path -LiteralPath (Join-Path ([IO.Path]::GetTempPath()) $result.workspaceName))) {
        throw 'The synthetic verification workspace was not cleaned up.'
    }
}
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("Vestige-Smoke-{0}.dng" -f [Guid]::NewGuid())
function Invoke-PackageCheck([string] $report) {
    $arguments = @('--verify-package', ('"' + $fixture + '"'), ('"' + $report + '"'))
    $process = Start-Process -FilePath (Join-Path $package 'Vestige.exe') -ArgumentList $arguments -WorkingDirectory $reports -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(30000)) {
        Stop-Process -Id $process.Id
        throw 'Packaged dependency verification timed out.'
    }
    return $process.ExitCode
}
try {
    python (Join-Path $PSScriptRoot 'generate-smoke-dng.py') $fixture
    if ($LASTEXITCODE -ne 0) { throw 'Could not generate the RAW smoke fixture.' }
    $report = Join-Path $reports 'package-verification.json'
    if ((Invoke-PackageCheck $report) -ne 0) {
        if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
        throw 'Packaged RAW/SQLite/runtime or card and frame verification failed.'
    }
    $result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
    if (!$result.success) { throw 'Packaged verification did not report success.' }
    Assert-WorkflowReport $result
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
} finally {
    if (Test-Path -LiteralPath $fixture -PathType Leaf) { Remove-Item -LiteralPath $fixture }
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
Write-Output 'Package verification passed: local runtimes, RAW, SQLite, card import, auto-adjusted and framed 16-bit RAW PNG, signature, framed JPEG read-back, cleanup, missing-CRT rejection, and application startup.'
