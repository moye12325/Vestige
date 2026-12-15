# Invoke in a new pwsh process. The build never inherits the input location.
param([switch]$SelfTest, [switch]$DevelopOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$source = $env:FRAMEPROOF_SOURCE
$env:FRAMEPROOF_SOURCE = $null
$stage = 'temp'
$root = $null
$exitCode = 1
function Assert-LocalDirectory([IO.DirectoryInfo]$directory) {
    if ($directory.FullName -notmatch '^[A-EG-Z]:\\' -or [IO.DriveInfo]::new($directory.Root.Name).DriveType -ne 'Fixed') { throw 'drive' }
    for ($item = $directory; $item; $item = $item.Parent) {
        if (!$item.Exists -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'directory' }
    }
}
try {
    $temp = [IO.DirectoryInfo][IO.Path]::GetTempPath()
    Assert-LocalDirectory $temp
    $root = [IO.Directory]::CreateTempSubdirectory('FrameProof-')
    Assert-LocalDirectory $root
    $work = $root.FullName
    $stage = 'input'
    if (!$SelfTest -and [string]::IsNullOrWhiteSpace($source)) { throw 'missing' }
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
    # WPF can emit temporary project files beside its csproj. Only snapshot build inputs.
    foreach ($subdir in 'src/Vestige','src/Vestige/Imaging','src/Vestige/Library','tools/FrameProof') {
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
    Copy-Item -LiteralPath "$repo/THIRD-PARTY-NOTICES.md" -Destination $work
    '<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content -LiteralPath "$work/NuGet.Config"
    $project = "$work/tools/FrameProof/FrameProof.csproj"
    $dotnet = if (Test-Path -LiteralPath "$HOME/.dotnet/sdk") { "$HOME/.dotnet/dotnet.exe" } else { 'dotnet.exe' }
    $build = & $dotnet build $project -c Release --disable-build-servers --source $cache -p:RestoreConfigFile="$work/NuGet.Config" -p:NuGetAudit=false 2>&1
    if ($LASTEXITCODE) {
        $build | ForEach-Object { if ($_ -match '\berror ((?:CS|MSB|NU|NETSDK|MC)\d{4})\b') { "FAIL build $($Matches[1])" } } | Sort-Object -Unique
        throw 'build'
    }
    $stage = 'runtime'
    $options = @()
    if ($SelfTest) { $options += 'synthetic' } else { $env:FRAMEPROOF_SOURCE = $source }
    if ($DevelopOnly) { $options += 'develop' }
    $output = & $dotnet "$work/tools/FrameProof/bin/Release/net10.0-windows/Vestige.Tests.dll" @options 2>&1
    $result = $LASTEXITCODE
    if (!$output) { throw 'output' }
    foreach ($line in $output) {
        if ($line -isnot [string] -or $line -cnotmatch '^(PASS|FAIL|SKIP) (input|scan|sample|decode|orientation|metadata|templates|preview|export|layout|pixels|marks|preset|window|batch|privacy|icc|integrity|recipe|conflicts|cancel|develop|layers|timing|runtime)( (count|jpeg|variants|landscape|portrait|rotated|make|camera|lens|focal|aperture|shutter|iso|preview|full|icc|kinds|prints|blocked|scaled|complete|private|distinct|decode|render|export|localrender|localexport|paired|p50us|p95us|maxus)=[0-9]+)*$') { throw 'output' }
        $line
    }
    $exitCode = if ($result -eq 0) { 0 } else { 1 }
} catch { "FAIL $stage" }
finally {
    $env:FRAMEPROOF_SOURCE = $null
    if ($root) {
        try {
            $root.Refresh()
            Assert-LocalDirectory $root
            if ($root.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator($temp.FullName) -or $root.Name -notlike 'FrameProof-*') { throw 'boundary' }
            [IO.Directory]::Delete($root.FullName, $true)
            if ([IO.Directory]::Exists($root.FullName)) { throw 'cleanup' }
            'PASS cleanup'
        } catch { 'FAIL cleanup'; $exitCode = 1 }
    }
}
exit $exitCode
