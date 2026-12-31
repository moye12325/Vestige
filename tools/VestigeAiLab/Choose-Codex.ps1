#Requires -Version 7.4
# Choose a local service without printing filenames or credentials. Plan only.
[CmdletBinding(DefaultParameterSetName='Environment')]
param(
    [Parameter(Mandatory)][string]$ConfigDir,
    [string]$CodexExe,
    [ValidateRange(1,100)][int]$Profile,
    [Parameter(ParameterSetName='Environment')][string]$KeyEnv = 'LAB_SOL_KEY',
    [Parameter(ParameterSetName='File',Mandatory)][switch]$TwoLine,
    [string]$Model = 'gpt-6.1-sol',
    [string]$Copies,
    [ValidateRange(1,10)][int]$Count = 3,
    [ValidateSet('sunset','natural')][string]$Style = 'sunset',
    [switch]$SendFeatures
)
$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'bin/Release/net10.0-windows/VestigeAiLab.dll'
if (!(Test-Path -LiteralPath $dll -PathType Leaf)) { throw '请先构建 VestigeAiLab Release。' }
function Invoke-Lab([string[]]$Options) {
    $result = & dotnet $dll @Options
    if ($LASTEXITCODE -ne 0) { throw '操作已停止。请检查上方错误码，未切换服务或模型。' }
    return $result
}
$items = (Invoke-Lab @('profiles','--config-dir',$ConfigDir) | ConvertFrom-Json).profiles
if (!$Profile) {
    Write-Host 'TXT 候选（仅元数据，未核实内容）'
    foreach ($entry in $items) { Write-Host ("{0,3}  {1,8} 字节" -f $entry.index,$entry.bytes) }
    $choice = Read-Host '选一个编号，回车取消'
    if (!$choice) { return }
    if ($choice -notmatch '^[1-9][0-9]{0,2}$') { throw '无效编号。' }
    $Profile = [int]$choice
}
if ($Profile -notin $items.index) { throw '编号不存在。' }
if (!$CodexExe) {
    $cmd = Get-Command codex -CommandType Application,ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd -and $cmd.Name -eq 'codex.exe') { $CodexExe = $cmd.Source }
    elseif ($cmd) {
        $CodexExe = Join-Path (Split-Path $cmd.Source) 'node_modules/@openai/codex/node_modules/@openai/codex-win32-x64/vendor/x86_64-pc-windows-msvc/bin/codex.exe'
    }
}
if (!$CodexExe -or !(Test-Path -LiteralPath $CodexExe -PathType Leaf)) { throw '请用 -CodexExe 指定可信的 codex.exe 绝对路径。' }
$source = if ($Copies) { @('--input',$Copies) } else { @('--demo') }
$opts = @('plan','--provider','codex','--config-dir',$ConfigDir,'--profile',"$Profile",'--codex-exe',$CodexExe,
    '--model',$Model,'--count',"$Count",'--style',$Style) + $source
if ($TwoLine) { $opts += '--two-line' } else { $opts += @('--key-env',$KeyEnv) }
$dry = Invoke-Lab $opts
if (!$SendFeatures) { return $dry }
$check = $dry | ConvertFrom-Json
if ($check.status -ne 'dry-run' -or !$check.review) { throw '预演异常。' }
Write-Host "原生客户端：$CodexExe"
Write-Host "配置序号：$Profile  Responses：$($check.endpoint)  模型：$($check.model)"
if ($TwoLine) { Write-Host '密钥来源：仅本次选中的 TXT 第二行，确认后才读取。' }
else { Write-Host "环境变量名：$($check.variable)" }
Write-Host '请确认客户端和服务可信。将向该服务发送下列特征及 Codex 客户端上下文，可能计费。不会发送照片。'
Write-Host $check.prompt
if ((Read-Host '仅输入 SEND 才发送本次请求，其他输入取消') -cne 'SEND') { return }
Invoke-Lab ($opts + @('--send-features','--review',$check.review))
