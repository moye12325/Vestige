# T12 AI Lab 验收｜未发布

2026-12-31，按[独立方案](../superpowers/plans/2026-12-31-t12-ai-lab.md)执行。S1：git status -sb、log -3、worktree list、branch、顶层目录核对为空净独立 codex/t12-ai-lab，初始 f562a6b；SDK 10.0.405。读过现有工作流、调色 A11、人像与发布边界。文档阶段无代码测试、实拍或服务调用。

S2：对照 10 款工具、一篇论文、两个服务契约及 QuickPrintWorkflowTests → Develop → Frame 的实现。原型与产品的边界、未知项、协议提案见方案。已核对本地源码链接；无代码测试、无服务调用，未验第三方实机与费用。

## S3a · 2026-12-31 原型首次回归

先建测试与空工程，首次构建缺入口 CS5001（不是测试通过）；补实现后基础 6 项通过，再加量化与反例。`dotnet test tools/VestigeAiLab/Tests -c Release --no-restore --logger "console;verbosity=detailed"` 11 通过、0 失败、0 跳过。两个 vendor 走真实序列化和解析、注入 HttpMessageHandler，假密钥仅内存；不请求真实服务。合成、取消、重复、只读与敏感数据检查通过，尚待全量与会话工具闭环。

## S3b · 2026-12-31 原型门槛

新增两项先红（11 通过、2 失败：Agent 决策未接入、发布前变更未拦截），再实现快照绑定和发布前重读。`dotnet test tools/VestigeAiLab/Tests -c Release --no-restore` 最终 **13 通过、0 失败、0 跳过**。覆盖授权前零请求、两种请求体/认证头与模拟响应到实际位图、401/429/503、异常正文与超时、缺密钥、未知端点、恶意 JPEG 注释/XMP/文件名、过大/异常/重复/未知字段与越界、重复组、输入变更、输出已存在、取消不发布和原计划恢复。限量合成、未实测网络超时或平台可用性。

`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release`：**1280 通过、0 失败、1 跳过**（ReparseFileAndAncestorAreRejectedWithoutNativeCalls），进程退出 0，约 66 秒。持 `Local\VestigeReleaseTests`，CreateDesktop 新建非输入桌面，启动器核验线程桌面与输入桌面不同后启动命令并继承，未切换桌面；未另取到 testhost 的线程桌面名。隔离 TEMP/TMP，测试程序集 TestDataIsolation 重定向成片库和任务目录，清空可选实拍与性能环境开关；限制处理器计数 2，未做 NuGet 漏洞审计。无正式代码变更。

## S4a · 2026-12-31 会话工具闭环

本会话以外部 Agent 身份实际执行 `inspect --demo`。1、2 同组，1 的边缘 5.261 对 0.470，剪切 1.081% 对 1.697%，但噪声也更大；3 红蓝差为负，4 均值仅 49.56。以暖色夕阳和保留细节为意图选 1，低置信待复核。不是从规则复制的计划，亦不是付费服务反馈。以下为这次决策的可重放记录，重放不算新增推理。PowerShell 7，仓库根目录，按下文先构建并设置 `$dll`：

```powershell
$inspect = dotnet $dll inspect --demo | ConvertFrom-Json
$decision = @{snapshot=$inspect.snapshot; choices=@(@{index=1;exposure=14;protect=47;saturation=2;smooth=16;frame='white';confidence=68;reason='detail'})} | ConvertTo-Json -Depth 4 -Compress
$p = $decision | dotnet $dll plan --demo --provider agent --count 1 --style sunset
$p | dotnet $dll validate --demo
$p | dotnet $dll preview --demo --region 500,500,180
# 仅合成样例，确认才执行；目录已存在则改用另一个新名称
$p | dotnet $dll preview --demo --region 500,500,180 --out .\tools\VestigeAiLab\obj\Replay --confirm-write
```

实际回读左右对照 960×320 和白色外扩铭牌 512×382：山脊与太阳未裁，文字在画面下。中心手工区域仅用于验证局部通路，不是皮肤。均值 108.468→112.193，任一通道 ≥254 的比率 1.081%→0，红减蓝均值 28.198→29.335，review=true；报告渲染段 47 ms，进程峰值工作集 43,155,456 字节。降剪切不等于还原已经过曝的细节。额外保存本地计划首次误用 Set-Content -NoClobber（无此参数），已改为 Out-File，成功后才执行写入。

## S4b · 2026-12-31 发送前复核

新增用例先因缺 review 字段失败。绑定后 `dotnet test tools/VestigeAiLab/Tests -c Release --no-restore --logger "console;verbosity=detailed"` **14 通过、0 失败、0 跳过**。无审阅值、模型/数量/服务或变量名变化及新加入不同内容 PNG 均拒绝，模拟发包 0 次。原认证头、异常脱敏、模拟响应改变像素等断言仍通过。

第二次同一全量 Release 命令及互斥、隔离条件，1280 通过、0 失败、1 跳过（同一重解析点项），退出 0。除启动器核验外，运行中在命名的非输入桌面枚举到 30 个属于本次 testhost 的窗口句柄，未切换桌面、未操作输入。

## S4d · 2026-12-31 量化结果和边界

- 固定四张合成图（两张暖景近似、一张竖向冷景、一张暗景）。先验目标为 1/3/4，2 是简化细节的近似备选。8×8 分组 1/1/2/3；同组命中 1/1、异组误并 0/5。规则 sunset 选中 3/3，目标漏选 0/3，重复入选 0/3；连续两次 `demo --json` 完全一致。这里没有人类偏好盲标；边缘与噪声混淆、跨场景亮度接近均可能误选。实际删除数始终为 0。
- 规则 sunset 组三张任一通道 ≥254 占比 1.081% / 2.331% / 1.042% → 均为 0；R−B 均值变化 +1.164 / −2.813 / −3.959 码，只是偏移代理，非色准或肤色验收。白/深/无框 × 三张，裁回原区域逐字节相同，9/9 尺寸通过，主体遮挡 0。未测打印、超长签名或真实铭牌。
- 合成 480×320、中心半径 57.6 px、强度 20：区外差异 0，区内蓝通道变更 3791 像素，横向相邻蓝通道绝对差总量保留 88.901%；强度 0 全图一致。不是皮肤、瑕疵或人像效果验证。
- PowerShell 调用独立 CLI 进程对取自合成输出的 JPG+PNG 测试副本实走 inspect、两家服务 dry-run、规则 plan、validate、preview dry-run 与确认写入。两件输入 SHA-256 不变，dry-run 无目录；新目录 1 对 PNG 加报告，未指定区域为 no-region，渲染 55 ms、峰值 48,156,672 字节。计时不含扫描、网络、报告落盘和发布前重读；单机单次非性能承诺。
- 离线仅指无需服务的本地路径，未断开整机网络。已取消令牌不发布，原计划可重跑；未实测中途断电、磁盘写满、并发对抗、真实网络、真实模型遵约率、计费、授权实拍、干净 Windows 或具体硬件门槛。正式 T12、#32 与产品验收均未完成。

**最终自审**：7 段 PowerShell 语法解析通过，合成三张预览写出 6 张 PNG 与 1 份报告；手册记录决策重放与原计划相同。两段 MCP JSON 可解析，四份变动文档的相对文件链接均存在。仅核对代码与方案承诺，未将意图模板说成自由文本理解、未把模拟 HTTP 说成真正推理、未接入主程序。

## 明早试用（2027-01-01，Windows 上的 PowerShell 7.1+）

### 1. 先看免费合成例子

在本独立分支的仓库根目录运行。Windows 需 .NET 10 SDK 和桌面运行时；首次构建可能需要还原开发依赖，构建时不要设密钥。CLI 无需安装模型。`demo` 本身只返回 JSON，**不会**出图；以下先预演，末行仅确认后执行。不要把 JSON 计划或报告上传到聊天窗口。

```powershell
dotnet build tools/VestigeAiLab -c Release
if ($LASTEXITCODE) { throw 'build failed' }
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
dotnet $dll demo --json
$demoPlan = dotnet $dll plan --demo --style sunset --count 3
$demoPlan | dotnet $dll preview --demo
$demoOut = Join-Path 'tools/VestigeAiLab/obj' ('demo-' + [guid]::NewGuid().ToString('N'))
$demoPlan | dotnet $dll preview --demo --out $demoOut --confirm-write
$demoOut
```

### 2. 指向单独准备的副本

在固定本地盘、普通不共享且非同步的文件夹中建 `Copies`。只放有权处理的测试副本，不用原片目录、网络盘、云占位、快捷方式、链接、正式成片库或不可信文件；预览与计划将放在它旁边。冻结目录直到运行结束。推荐 3–8 张已转 sRGB 的 JPG/JPEG/PNG，含一对近似和一张竖片。只看顶层 1–24 件匹配扩展的文件，单件 ≤32 MiB、≤5000 万像素，长边等比缩至最多 1024 后短边至少 64。相同文件内容合并，其他扩展忽略；没有 RAW、评级或调色历史读取。若只要五星或保留手调，先在原软件按条件导出已应用手调的副本；不是自动锁定旧参数。自行核实 EXIF 方向，透明底按白处理。

```powershell
$copies = (Resolve-Path -LiteralPath (Read-Host '输入测试副本目录完整路径')).Path
$parent = Split-Path -Parent $copies
$scan = dotnet $dll inspect --input $copies | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'inspect failed' }
$scan.photos | ConvertTo-Json -Depth 6
# 离线对照，不代表 AI；也可跳过第 3 步直接用这一份走第 4 步
$p = dotnet $dll plan --input $copies --style sunset --count 1
if ($LASTEXITCODE) { throw 'plan failed' }
```

`--style natural` 或 `sunset`；`--count 1..10` 是上限，按组数收缩。编号按路径排序后去重，id 是内容摘要；可用 `Get-FileHash -LiteralPath <单个副本路径>` 在本机比对。指标含亮度、近黑和剪切比例、边缘、平坦区残差、中央边缘占比、红蓝差，不代表语义理解。默认不发图，不扫描人脸。

### 3. 可选真 API，分两次执行

仅在自己控制的本机终端执行，勿在聊天、脚本文件、命令行参数、历史、录屏或共享终端输入密钥。不要复用客户端登录。先选服务与有权限、支持普通文本 JSON 回复的模型 ID，检查其项目预算、留存与数据授权。两家均用官方服务直连，不支持自定义中转；`--endpoint` 可省略，只接受方案中与该服务完全一致的官方地址。`--key-env` 是专用变量**名**，本例临时随机生成。无密钥可先预演：

```powershell
$vendor = Read-Host '输入 openai 或 anthropic'
$model = Read-Host '输入该服务可用的模型 ID，不要输入 Key'
$keyName = 'LAB_' + [guid]::NewGuid().ToString('N').ToUpperInvariant()
$api = @('plan','--input',$copies,'--count','1','--style','sunset','--provider',$vendor,'--model',$model,'--key-env',$keyName)
$review = dotnet $dll @api | ConvertFrom-Json
if ($LASTEXITCODE -or $review.status -ne 'dry-run') { throw 'review failed' }
$review | Format-List endpoint, model, maxTokens, prompt, review
```

核对完整提示、编号、特征和用途。只发送模板和数值，不含照片、缩略图、文件名、摘要、路径或 EXIF；特征仍可能敏感。**下一段会真实发送，可能收费**。仅当同意该批数据外发时执行；不需要时完全跳过。用 PowerShell 7.1+ 的掩码输入，密钥只在本次运行时置于进程环境，结束清除；环境变量仍可被有权限的本机进程读取。只在此处启动可信 CLI，不开启调试日志。

```powershell
$p = $null
if ((Read-Host '确认将上述特征发送给所选服务并承担费用？输入 SEND') -cne 'SEND') { throw 'not sent' }
try {
    [Environment]::SetEnvironmentVariable($keyName, (Read-Host '仅在此输入 API Key' -MaskInput), 'Process')
    $p = dotnet $dll @api --review $review.review --send-features
    if ($LASTEXITCODE) { $p = $null; throw 'no API plan; do not retry automatically' }
} finally {
    [Environment]::SetEnvironmentVariable($keyName, $null, 'Process')
}
$p
```

一次请求，输出上限 4096 tokens，45 秒超时；并非金额上限，也不保证模型严格输出 JSON。API 失败不会自动改用规则。不要重复点击或整段重跑；先检查服务用量。模型只决定编号与有限参数，不执行命令。确定性引擎本地生成预览。

### 4. 审核后再落盘，不需要 Key

```powershell
if (!$p) { throw 'no plan' }
$p | dotnet $dll validate --input $copies
if ($LASTEXITCODE) { throw 'invalid plan' }
$out = Join-Path $parent ('Preview-' + [guid]::NewGuid().ToString('N'))
$viewArgs = @('preview','--input',$copies,'--out',$out)
# 可选：仅单张且已确认该圆适合轻度柔化才取消注释，坐标须按照片调整
# $viewArgs += @('--region','500,500,120')
$p | dotnet $dll @viewArgs
if ($LASTEXITCODE) { throw 'preview check failed' }
$out
```

这里是参数预演，不生成文件。区域为校正方向后中心 x、y（宽高千分比）与半径（短边千分比 20–200），仅手工确认的平坦小区，避开眼唇、发丝、轮廓与要保留的纹理。没有可靠区域请不要加参数。smooth=0 为 off；指定非零却无选区则 no-region。置信度 <75 在报告标记复核，所有选择均需人看。可本地修改计划并将 source 改为 manual，重新校验；曝光 −60…60（百分档），保护 0…60、饱和度 −20…20、柔化 0…20、边框 white/dark/none。要白色铭牌可将 frame 改为 white。不把组数不足当作必须凑足十张。

```powershell
if ((Read-Host '确认在上述新目录生成预览？输入 WRITE') -cne 'WRITE') { throw 'no write' }
$p | dotnet $dll @viewArgs --confirm-write
if ($LASTEXITCODE) { throw 'preview failed' }
Get-ChildItem -LiteralPath $out
```

每张有 `NN-compare.png`（左原、右调色与可选局部处理），`NN-frame.png`（按计划装裱），整批 `report.json`（计划、前后指标、复核标志、耗时和内存）。绝不写回或覆盖已有目标。放弃整份预览即可撤销；报告与输出含私有信息，勿入库。关闭终端前若需保留未渲染计划，可在用户同意后用 `$p | Out-File -Encoding utf8 -NoClobber -FilePath (Join-Path $parent 'reviewed-plan.json')`，重开先设置 `$dll` 和 `$copies`，`$p = Get-Content -Raw -LiteralPath (Join-Path $parent 'reviewed-plan.json')` 再走第 4 步；也可从既有报告取 `.plan` 后 `ConvertTo-Json -Depth 8 -Compress`。无需再次付费。

### 5. 失败时停在哪一步

退出码 0 成功，1 时看标准错误的 `error`，不回显异常正文。`review-required` 重新预演、复核而非跳过授权；`key-unavailable`/`config`/`endpoint` 核对变量名、模型 ID 和服务；`http-401/403` 查项目权限，`http-429` 查额度，`network`/`timeout`/`http-5xx` 先查用量与网络。`json`/`response`/`incomplete`/`count`/`selection`/`range` 表示结构、数量或取值不合格，勿直接执行远端文本。`stale` 重新 inspect 并重新拟定计划；`exists` 换新目录；`sibling-required` 输出须与副本目录同父级。`input-or-io`、`format`、`dimensions`、`size` 或 `batch-size` 检查副本与空间。Ctrl+C 取消是协作式，解码和编码中的取消可能延迟；失败或取消可能在父目录留下 `.vestige-lab-*` 未发布暂存，按敏感文件对待，确认归属后人工处理。不要把暂存当作成片；计划仍有效则从第 4 步另选新目录重做。没有跨崩溃断点续算保证。

## S5a · 2026-12-31 交接基线

独立工作区与远端同名分支均为 d5cd483，开工时无改动。只读核对：DevelopRecipe.Decode 接受无构图/图层的 Schema 1；DevelopWindow.OnLoadRecipe → ApplyRecipe → session.Set 是整套替换，不是增量叠加。CLI 现有预览按内容去重，交接时还须拒绝所选内容对应多份副本。计划阶段只查源码、分支和文档，不算产品读回、渲染、交互或实拍通过。恢复：`dotnet build tools/VestigeAiLab/VestigeAiLab.csproj -c Release`，随后在隔离桌面执行新增测试。

## S5b · 2026-12-31 离线验证

测试先行：实现前 Lab 首跑 15 通过、3 因 `command` 失败；拒绝用例随后加了有效预演前置，避免错把未知命令当拒绝成功。外置产品夹具初跑也因 `command` 失败。实现并复验后：

- Lab 18 通过、0 失败、0 跳过。新增 4 项覆盖多选中明确指定第二张、边界数值、无路径泄露、只写标准字段、无写入预演、取消、重放防覆盖、错选/漏选、错授权、变更目标或其他 pick、模型夹带路径、重复字段、过期快照、同内容歧义与原有 preview 去重。
- 外置 [MSBuild 夹具](../../tools/VestigeAiLab/Tests/Proof/RecipeProof.targets) 1/0/0。用 96×80 合成 JPEG 与手工 Plan 真实启动 CLI，inspect → recipe 预演 → 单独确认新建；`DevelopRecipe.Decode` 与 `Read` 均等于人工 `DevelopSettings(Exposure: 35, Highlights: -47, Saturation: -13)`，即 +0.35 EV、保护 47、饱和度 −13。`DevelopRenderer.Render` 两路 7,680 像素 / 23,040 BGR 字节全等，且不同于中性结果。源 JPEG 摘要未变。`DevelopSession.Set` 替换原对比度和色调，`Undo` 恢复先前整套值。不是 GDI+ 像素对比或 UI 点击测试。
- 未带夹具的 Release 全量 1280 通过、0 失败、1 跳过（68 秒）；`ReparseFileAndAncestorAreRejectedWithoutNativeCalls` 创建符号链接条件不足。各次在独立非输入桌面上持 `Local\VestigeReleaseTests` 串行、隔离 TEMP/TMP 和测试库，另核对全量 testhost 窗口位于该桌面。未测真实服务、用户图、可见窗口、断电或并发恶意换目录。

维护者复测：**仅在已经核实非输入桌面、已持上述互斥、隔离临时目录并禁用实拍样本的测试环境内**逐条执行；先构建 Release Lab，夹具只由该次命令显式引入，不修改正式工程、不通过反射访问。每条退出码非零先停止排查；夹具还须明确看到 1 项通过。

```powershell
dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release
$fixture = (Resolve-Path tools/VestigeAiLab/Tests/Proof/RecipeProof.targets).Path
$artifacts = Join-Path (Resolve-Path tools/VestigeAiLab/obj).Path 'engine-proof'
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --artifacts-path $artifacts "-p:CustomAfterMicrosoftCommonTargets=$fixture" --filter FullyQualifiedName~LabRecipeProof --logger 'console;verbosity=detailed'
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release
```
