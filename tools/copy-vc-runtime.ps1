param([Parameter(Mandatory)][string] $Destination)
$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere -PathType Leaf)) { throw 'Visual Studio vswhere is required to locate official redistributables.' }
$installations = & $vswhere -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ($LASTEXITCODE -ne 0) { throw 'Could not locate Visual Studio C++ tools.' }
$candidates = foreach ($installation in $installations) {
    $root = Join-Path $installation 'VC/Redist/MSVC'
    if (Test-Path -LiteralPath $root) {
        foreach ($version in Get-ChildItem -LiteralPath $root -Directory) {
            if ($version.Name -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { continue }
            Get-ChildItem -Path (Join-Path $version.FullName 'x64/Microsoft.VC*.CRT') -Directory -ErrorAction SilentlyContinue |
                ForEach-Object { [pscustomobject]@{ Version = [version]$version.Name; Directory = $_.FullName } }
        }
    }
}
$source = $candidates | Sort-Object Version -Descending | Select-Object -First 1
if (!$source) { throw 'The official Visual Studio x64 CRT REDIST directory was not found.' }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$required = @('msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll')
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $source.Directory $name) -PathType Leaf)) { throw "Official CRT component missing: $name" }
}
$files = @(foreach ($file in Get-ChildItem -LiteralPath $source.Directory -Filter '*.dll' -File | Sort-Object Name) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        throw "CRT component is not validly signed by Microsoft: $($file.Name)"
    }
    # IMAGE_FILE_MACHINE_AMD64 (0x8664); never mix ARM64/x86 redistributables into this package.
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
    if ([BitConverter]::ToUInt16($bytes, $peOffset + 4) -ne 0x8664) { throw "CRT architecture is not x64: $($file.Name)" }
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $Destination $file.Name)
    [ordered]@{
        file = $file.Name
        version = $file.VersionInfo.FileVersion
        sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        signer = $signature.SignerCertificate.Subject
    }
})
$manifest = [ordered]@{
    source = 'Microsoft Visual Studio VC/Redist/MSVC/' + $source.Version + '/x64/' + (Split-Path $source.Directory -Leaf)
    documentation = 'https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files'
    files = $files
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $Destination 'vc-runtime-manifest.json') -Encoding utf8
Write-Output "Copied $($files.Count) signed x64 CRT files from $($manifest.source)"
