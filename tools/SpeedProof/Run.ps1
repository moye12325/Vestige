# Run in a fresh PowerShell process. Never pass source paths on a command line.
param([switch]$SelfTest, [switch]$ReviewScale)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$source = $env:SPEEDPROOF_SOURCE
$env:SPEEDPROOF_SOURCE = $null
$stage = 'temp'
$root = $null
$exitCode = 1
function Assert-LocalDirectory([IO.DirectoryInfo]$directory) {
    if ($directory.FullName -notmatch '^[A-EG-Z]:\\' -or [IO.DriveInfo]::new($directory.Root.Name).DriveType -ne 'Fixed') { throw 'temp' }
    for ($item = $directory; $item; $item = $item.Parent) {
        if (!$item.Exists -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'temp' }
    }
}
try {
    $temp = [IO.DirectoryInfo][IO.Path]::GetTempPath()
    Assert-LocalDirectory $temp
    $root = [IO.Directory]::CreateTempSubdirectory('SpeedProof-')
    Assert-LocalDirectory $root
    $work = $root.FullName
    $stage = 'input'
    if ($SelfTest -and $ReviewScale) { throw 'input' }
    $synthetic = $SelfTest -or $ReviewScale
    if (!$synthetic -and [string]::IsNullOrWhiteSpace($source)) { throw 'input' }
    $stage = 'build'
    $env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $env:NUGET_HTTP_CACHE_PATH = $work
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:DOTNET_NOLOGO = $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_EnableDiagnostics = '0'
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
    if ($cache -notmatch '^[A-EG-Z]:[\\/]' -or $cache.Contains(';')) { throw 'cache' }
    Assert-LocalDirectory ([IO.DirectoryInfo]$cache)
    $env:NUGET_PACKAGES = Join-Path $work 'packages'
    $repo = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
    # Snapshot only build inputs. WPF can create temporary project files next to its csproj.
    foreach ($subdir in 'src/Vestige','src/Vestige/Imaging','src/Vestige/Library','tools/SpeedProof') {
        $target = [IO.Directory]::CreateDirectory("$work/$subdir")
        Get-ChildItem -LiteralPath "$repo/$subdir" -File | Where-Object Extension -In '.cs','.xaml','.csproj','.manifest' |
            Where-Object Name -NotLike '*_wpftmp.csproj' | Copy-Item -Destination $target.FullName
    }
    $assets = [IO.Directory]::CreateDirectory("$work/src/Vestige/Assets")
    foreach ($name in 'Vestige.ico','Vestige.png') {
        Copy-Item -LiteralPath "$repo/src/Vestige/Assets/$name" -Destination $assets.FullName
    }
    $docs = [IO.Directory]::CreateDirectory("$work/docs")
    Copy-Item -LiteralPath "$repo/docs/使用手册.md" -Destination $docs.FullName
    Copy-Item -LiteralPath "$repo/LICENSE" -Destination $work
    Copy-Item -LiteralPath "$repo/THIRD-PARTY-NOTICES.md" -Destination $work
    '<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content -LiteralPath "$work/NuGet.Config"
    $project = "$work/tools/SpeedProof/SpeedProof.csproj"
    $dotnet = if (Test-Path -LiteralPath "$HOME/.dotnet/sdk") { "$HOME/.dotnet/dotnet.exe" } else { 'dotnet.exe' }
    $build = & $dotnet build $project -c Release --disable-build-servers --source $cache -p:RestoreConfigFile="$work/NuGet.Config" -p:NuGetAudit=false 2>&1
    if ($LASTEXITCODE) {
        $build | ForEach-Object { if ($_ -match '\berror ((?:CS|MSB|NU|NETSDK|MC)\d{4})\b') { "FAIL build $($Matches[1])" } } | Sort-Object -Unique
        throw 'build'
    }
    $stage = 'runtime'
    if (!$synthetic) { $env:SPEEDPROOF_SOURCE = $source }
    $options = @()
    if ($SelfTest) { $options += 'synthetic' }
    if ($ReviewScale) { $options += 'review' }

    $output = & $dotnet "$work/tools/SpeedProof/bin/Release/net10.0-windows/Vestige.Tests.dll" @options 2>&1
    $result = $LASTEXITCODE
    # Do not forward application logs, paths, stack traces or unexpected text.
    $allowed = @(
        '^FAIL (input|scan|sample|runtime|integrity|thumb|cache|pages|fit|actual|pressure|zoom|memory|stats|sort|cancel|mark|undo|filter|store)$',
        '^PASS sample jpeg=\d+ count=\d+$',
        '^PASS integrity count=\d+$',
        '^PASS cache hits=\d+ checks=\d+$',
        '^PASS zoom fit=\d+ actual=\d+$',
        '^PASS review pages=182 marked=1087 undo=22$',
        '^PASS pages count=\d+ reused=\d+$',
        '^PASS pressure budget_kib=\d+ used_kib=\d+ entries=\d+ evicted=1$',
        '^TIME (thumb|reuse|initial|immediate|forward|back|fit|fitRepeat|actual|actualRepeat|zoomOut|zoomIn|earliest|latest|cancel|next|mark|undo|reapply|pending|kept|restore|exifSort) n=\d+ p50_us=\d+\.\d+ p95_us=\d+\.\d+ max_us=\d+\.\d+$',
        '^MEM (baseline|thumb|pages|fit|actual|pressure|zoom|collected) ws_mib=\d+ private_mib=\d+ managed_mib=\d+ peak_ws_mib=\d+$'
    ) -join '|'
    if (!$output) { throw 'output' }
    foreach ($line in $output) {
        if ($line -isnot [string] -or $line -cnotmatch $allowed) { throw 'output' }
        $line
    }
    $count = if ($ReviewScale) { 1087 } else { 24 }
    $exitCode = if ($result -eq 0 -and $output -ccontains "PASS integrity count=$count") { 0 } else { 1 }
} catch { "FAIL $stage" }
finally {
    $env:SPEEDPROOF_SOURCE = $null
    if ($root) {
        try {
            $root.Refresh()
            Assert-LocalDirectory $root
            if ($root.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator($temp.FullName) -or $root.Name -notlike 'SpeedProof-*') { throw 'boundary' }
            [IO.Directory]::Delete($root.FullName, $true)
            if ([IO.Directory]::Exists($root.FullName)) { throw 'cleanup' }
            'PASS cleanup'
        } catch { 'FAIL cleanup'; $exitCode = 1 }
    }
}
exit $exitCode
