#Requires -Version 7.4
param([switch]$StrictUX)
# Offline process-level checks. Only synthetic files under a new, ignored directory.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Add-Type -AssemblyName System.Drawing
$dll = (Resolve-Path "$PSScriptRoot/../bin/Release/net10.0-windows/VestigeAiLab.dll").Path
$root = [IO.Directory]::CreateDirectory("$PSScriptRoot/../obj/ux-$([guid]::NewGuid().ToString('N'))").FullName
$copies = [IO.Directory]::CreateDirectory("$root/copies").FullName

function Check($condition, $message) {
    if (!$condition) { throw $message }
}
function RunLab([string[]]$argv, [string]$data = '', [string]$errorCode = '') {
    $lines = $data | & dotnet $dll @argv 2>&1
    $code = $LASTEXITCODE
    $result = ($lines -join "`n") | ConvertFrom-Json
    if ($errorCode) {
        Check ($code -eq 1 -and $result.error -ceq $errorCode) "Expected $errorCode on $($argv[0]), got $lines"
    } else {
        Check ($code -eq 0 -and $null -ne $result) "Failed $($argv[0]): $lines"
    }
    return $result
}
function Json($obj) { ConvertTo-Json -InputObject $obj -Compress -Depth 12 }

# Recreate the four originals (left half of each comparison), including the soft duplicate.
$demo = RunLab @('demo','--json')
foreach ($i in 1..4) {
    $plan = $demo.plan
    $plan.source = 'manual'
    $plan.picks = @($plan.picks[0])
    $plan.picks[0].id = $demo.inspect.photos[$i-1].id
    $temp = "$root/scene$i"
    $null = RunLab @('preview','--demo','--out',$temp,'--confirm-write') (Json $plan)
    $pair = [Drawing.Bitmap]::new("$temp/01-compare.png")
    try {
        $image = $pair.Clone([Drawing.Rectangle]::new(0,0,$pair.Width/2,$pair.Height), $pair.PixelFormat)
        try {
            if ($i -eq 4) { $image.Save("$copies/$i.jpg", [Drawing.Imaging.ImageFormat]::Jpeg) }
            else { $image.Save("$copies/$i.png", [Drawing.Imaging.ImageFormat]::Png) }
        } finally { $image.Dispose() }
    } finally { $pair.Dispose() }
}
$src = @('--input',$copies)
$scan = RunLab (@('inspect') + $src)
Check (($scan.photos.feature.group -join ',') -eq '1,1,2,3') 'Unexpected grouping'
$request = RunLab (@('plan','--style','sunset','--count','3','--provider','openai','--model','gpt-6.1-sol','--key-env','LAB_UNUSED') + $src)
Check ($request.status -eq 'dry-run') 'Expected feature preview only'

# Hand-authored, NOT an inference. Verify the external decision boundary offline.
$choices = @(
    @{index=1; exposure=8;  protect=48; saturation=4;  smooth=20; frame='white'; confidence=86; reason='detail'}
    @{index=3; exposure=0;  protect=44; saturation=-3; smooth=10; frame='dark';  confidence=76; reason='balance'}
    @{index=4; exposure=35; protect=47; saturation=-13; smooth=0;  frame='none';  confidence=58; reason='diversity'}
)
function SourceHashes { ((Get-ChildItem -LiteralPath $copies -File | Sort-Object Name | Get-FileHash).Hash -join ':') }
$before = SourceHashes
$agent = @('plan','--provider','agent','--count','3','--style','sunset') + $src
$decision = Json @{snapshot=$scan.snapshot;choices=$choices}
$plan = RunLab $agent $decision
$p = Json $plan
Check ($plan.source -eq 'agent' -and ($plan.picks.id -join ':') -eq ($scan.photos[0,2,3].id -join ':')) 'Wrong selection'
Check ((RunLab (@('validate') + $src) $p).status -eq 'valid') 'Validation'
$null = RunLab $agent (Json @{snapshot='old';choices=$choices}) 'stale'
$null = RunLab $agent (Json @{snapshot=$scan.snapshot;choices=@($choices[0],$choices[0],$choices[2])}) 'selection'

$target = "$root/series"
$preview = @('preview') + $src
$view = $preview + @('--out',$target)
Check ((RunLab $view $p).status -eq 'dry-run' -and !(Test-Path $target)) 'Unexpected write'
$report = RunLab ($view + '--confirm-write') $p
Check ($report.status -eq 'preview' -and (Get-ChildItem $target -File).Count -eq 7) 'Incomplete output'
Check (($report.results.retouch -join ',') -eq 'no-region,no-region,off') 'Unexpected retouch'
Check (($report.results.review -join ',') -eq 'False,False,True') 'Confidence flags'
Check ((Get-Content "$target/report.json" -Raw | ConvertFrom-Json).plan.snapshot -eq $scan.snapshot) 'Wrong snapshot'
foreach ($row in $report.results) {
    $i = '{0:d2}' -f $row.number
    $frame = [Drawing.Bitmap]::new("$target/$i-frame.png")
    $pair = [Drawing.Bitmap]::new("$target/$i-compare.png")
    try {
        $w = $pair.Width/2
        $pad = if ($row.number -eq 3) { 0 } else { 16 }
        $extra = if ($pad) { 30 } else { 0 }
        Check ($frame.Width -eq $w+2*$pad -and $frame.Height -eq $pair.Height+2*$pad+$extra) 'Layout'
        Check ($frame.GetPixel(20+$pad,20+$pad) -eq $pair.GetPixel($w+20,20)) 'Shifted content'
        Check ($row.before.mean -ne $row.after.mean -and $row.after.clipped -le $row.before.clipped) 'Tone response'
    } finally { $frame.Dispose(); $pair.Dispose() }
    "scene $i clipped=$($row.before.clipped)->$($row.after.clipped) mean=$($row.before.mean)->$($row.after.mean)"
}
$dest = "$root/selected.vestige-edit"
$handoff = @('recipe','--id',$plan.picks[2].id,'--out',$dest) + $src
$dry = RunLab $handoff $p
Check ($dry.status -eq 'dry-run' -and !(Test-Path $dest) -and $dry.replacesSettings) 'Recipe preview'
$null = RunLab ($handoff + @('--confirm-recipe','--review','wrong')) $p 'review-required'
$write = $handoff + @('--confirm-recipe','--review',$dry.review)
Check ((RunLab $write $p).status -eq 'written') 'Recipe write'
$recipe = Get-Content $dest -Raw | ConvertFrom-Json
Check ($recipe.Schema -eq 1 -and $recipe.Exposure -eq 35 -and $recipe.Highlights -eq -47 -and $recipe.Saturation -eq -13) 'Recipe mapping'
$null = RunLab $write $p 'exists'
$null = RunLab ($view + @('--region','500,500,150')) $p 'single-only'

# Probe the documented batch limit without modifying the source directory.
$limit = [IO.Directory]::CreateDirectory("$root/limit").FullName
$img = [Drawing.Bitmap]::new("$copies/1.png")
try {
    foreach ($n in 1..24) {
        $img.SetPixel(0,0,[Drawing.Color]::FromArgb($n,0,0))
        $img.Save("$limit/$n.png", [Drawing.Imaging.ImageFormat]::Png)
    }
} finally { $img.Dispose() }
$timer = [Diagnostics.Stopwatch]::StartNew()
$batch = RunLab @('inspect','--input',$limit)
$timer.Stop()
Check ($batch.photos.Count -eq 24 -and (($batch.photos.feature.group | Sort-Object -Unique) -join ',') -eq '1') '24 near duplicates'
"inspect24Ms=$($timer.ElapsedMilliseconds)"
Copy-Item -LiteralPath "$copies/4.jpg" -Destination "$limit/25.jpg"
$null = RunLab @('inspect','--input',$limit) '' 'batch-size'
$bad = [IO.Directory]::CreateDirectory("$root/bad").FullName
[IO.File]::WriteAllText("$bad/invalid.jpg", 'not a jpeg')
$null = RunLab @('inspect','--input',$bad) '' 'format'
# Independent usability expectations. Collect all mismatches; strict mode fails at the end.
$findings = [Collections.Generic.List[string]]::new()
function Probe($name, $argv, $data, $expected) {
    $lines = $data | & dotnet $dll @argv 2>&1
    $code = $LASTEXITCODE
    if ($code -eq 0) { $actual = 'ok' }
    else { $actual = (($lines -join "`n") | ConvertFrom-Json).error }
    if ($actual -cne $expected) { $findings.Add("${name}: expected=$expected actual=$actual") }
}
Probe 'help' @('--help') '' 'ok'
Probe 'recipe help' @('recipe','--help') '' 'ok'
$hash = (Get-FileHash "$target/report.json").Hash
foreach ($case in @(@($target,'exists'),@("$copies/child",'sibling-required'),@("$root/missing/out",'directory'))) {
    $argv = $preview + @('--out',$case[0])
    Probe "dry-run $($case[1])" $argv $p $case[1]
    $null = RunLab ($argv + '--confirm-write') $p $case[1]
}
Check ((Get-FileHash "$target/report.json").Hash -ceq $hash -and !(Test-Path "$copies/child") -and !(Test-Path "$root/missing")) 'Rejected paths changed disk'
foreach ($i in 0,1) {
    $single = $p | ConvertFrom-Json
    $single.source = 'manual'
    $single.picks = @($plan.picks[$i])
    $one = Json $single
    $region = if (!$i) { '120,500,150' } else { '500,120,150' }
    $center = $preview + @('--region','500,500,150','--out',"$root/center$i",'--confirm-write')
    Check ((RunLab $center $one).results[0].retouch -eq 'manual-region') 'Valid center rejected'
    $null = RunLab ($preview + @('--region','50,50,150')) $one 'region'
    Probe "in-bounds $region" ($preview + @('--region',$region)) $one 'ok'
}
Check ((SourceHashes) -ceq $before) 'Changed input'
"Core workflow passed. Synthetic output: $root"
"renderMs=$($report.renderMs) peakWorkingSet=$($report.peakWorkingSet) UX mismatches=$($findings.Count)"
$findings
if ($StrictUX -and $findings.Count) { throw "Unresolved UX checks: $($findings.Count)" }
