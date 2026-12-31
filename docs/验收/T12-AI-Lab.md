# T12 AI Lab 验收｜未发布

**整次拍摄**：[百张验收设计](#s12c-百张验收)；其上方 S12b 为本轮实测，未完成百张 AI 成片。

**只试单张交接**：直接到[第 6 步](#6-s5-单张交给-vestige-继续调色)。先审阅，再单独授权；手动导入前先备份现有设置。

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

### 6. S5 单张交给 Vestige 继续调色

**2027-01-01 首次试用**：在本分支根目录打开 PowerShell 7.1+。按第 2 步的隔离条件，另备只含一张 sRGB JPEG 的 `Copies`，不要用用户原片、旧成片或 GDI+ 预览输出。下面 A 是全新的离线对照，不需要 Key、没有 AI 推理。**若已有第 2–4 步的 `$dll`、`$copies` 和已审阅的 `$p`，跳过 A，从 B 开始**，不要覆盖已有计划。合成 `--demo` 没有对应的磁盘文件，不能用来冒充产品副本。Lab 可读 PNG，但这里仅演示正式软件的 JPG/JPEG 入口。

**A · 仅无现成计划时运行。**

```powershell
dotnet build tools/VestigeAiLab -c Release
if ($LASTEXITCODE) { throw 'build failed' }
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$copies = (Resolve-Path -LiteralPath (Read-Host '测试副本目录完整路径')).Path
$p = dotnet $dll plan --input $copies --style sunset --count 1
if ($LASTEXITCODE) { throw 'plan failed' }
```

**B · 看完整计划，明确选择其中一张。** 低置信先复核；要看近似图可先走第 4 步。只将本机计划 JSON 作为 stdin，不执行模型给的命令、路径或授权。显示的摘要和路径请留在本机。

```powershell
if (!$p) { throw 'missing plan' }
$valid = $p | dotnet $dll validate --input $copies | ConvertFrom-Json
if ($LASTEXITCODE -or $valid.status -ne 'valid') { throw 'invalid plan' }
$valid.plan | ConvertTo-Json -Depth 8
$oneId = Read-Host '核对计划后输入所选 pick 的完整大写 id'
$dest = Join-Path (Split-Path -Parent $copies) ('Develop-' + [guid]::NewGuid().ToString('N') + '.vestige-edit')
$handoff = @('recipe','--input',$copies,'--id',$oneId,'--out',$dest)
$check = $p | dotnet $dll @handoff | ConvertFrom-Json
if ($LASTEXITCODE -or $check.status -ne 'dry-run' -or $check.id -cne $oneId) { throw 'review failed' }
$jpg = @(Get-ChildItem -LiteralPath $copies -File -Force | Where-Object {
    $_.Extension -in '.jpg','.jpeg' -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash -ceq $oneId
})
if ($jpg.Count -ne 1) { throw 'need exactly one matching JPEG' }
$jpg[0].FullName
$dest
$check | ConvertTo-Json -Depth 5
```

预期：只有 `dry-run`，无文件。核对打印的**这一个 JPEG 的完整路径**、内容 ID、新配方路径、曝光（35 即 +0.35 EV）、高光（`-protect`）、饱和度。`excluded` 表示局部柔化和边框不迁移。`replacesSettings` 提醒载入会替换整套设置，包括已有手调、裁切、曲线和蒙版；不是叠加三个滑杆。配方本身不含图片、ID 或路径，Vestige **不会替你核对**是不是这张照片。

**C · 另行确认，才写新文件。** 不复用 API 或预览同意。保持目录不变，切勿给不可信 Agent 代为确认。

```powershell
if ($check.status -ne 'dry-run' -or $jpg.Count -ne 1 -or $check.id -cne $oneId) {
    throw 'repeat B first'
} elseif ((Read-Host '确认仅新建上面的单张配方？输入 RECIPE') -ceq 'RECIPE') {
    $saved = $p | dotnet $dll @handoff --confirm-recipe --review $check.review | ConvertFrom-Json
    if ($LASTEXITCODE -or $saved.status -ne 'written') { throw 'recipe not written' }
    if ((Get-FileHash -LiteralPath $jpg[0].FullName).Hash -cne $saved.id) { throw 'source changed; do not import' }
    $jpg[0].FullName
    $dest
    Get-Content -LiteralPath $dest -Raw
} else { '未授权，不写文件。' }
```

**D · 用户手动导入和撤销。**

1. 核对落盘的 `Schema:1` 和三值与 B 一致，其他字段为零。在 Vestige 打开 `Copies`，取消其他勾选，只勾选上面打印的 JPEG，核对文件名与画面，点「调色」。不要改选 RAW、预览 PNG、原片或同名不同路径的图。若文件或目录有变，停止并重新核对。
2. **已有设置先用「另存配方…」备份到另一个新文件**；不愿替换就停止。点「载入配方…」选 `$dest`，查看全局曝光、高光、饱和度，再按需要手调。正式 Develop 与 GDI+ 算法不同，不保证视觉或像素一致。不是自动点击、后台改库、自动导出或本地模型。
3. 若载入改变了设置，**在调色窗口**立即「撤销」或 `Ctrl+Z`；若设置完全相同则没有新增历史，不要盲撤上一步。后续又改过可逐步撤销或载入备份。产品可能自动保存本机编辑历史，丢弃配方文件不能回滚已载入的设置；未载入时直接不用即可。见[调色说明](../调色与局部编辑实验.md)。

**恢复**：`selection` 只用已有 picks 的完整 ID，`ambiguous` 将同内容 JPEG 留在单独的新测试集再制订计划，勿删除原件；`stale` 从第 2 步或 A 重做。`recipe-path`/`sibling-required` 只选副本目录同父级的全新 `.vestige-edit`，`exists`/`review-required` 从 B 重新核对，不覆盖、不复用旧授权。误选取消就停在 B。异常退出先查 `$dest` 是否已存在、内容是否正确，未发布的 `.vestige-lab-*.tmp` 不要导入。既有有效计划无需重新请求 API。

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

## S5c · 2026-12-31 手册复跑

在非输入桌面与互斥内用临时 192×128 合成 JPEG，分两次执行第 6 步 A–C（将交互回答替换为隔离目录、该唯一 ID 和核对后确认的测试值）。Release 构建 0 警告 0 错误。离线 rules 给出 −5/50/5；先验证并按 ID 找到唯一 JPEG，预演与明确拒绝写入均无目标文件，确认后实际配方为 −5/−50/5，无局部柔化/边框，源摘要不变。重放退出 1、`exists`、旧配方摘要不变。D 只核对正式源码、手册与上面的真实引擎/会话测试，未自动操作 UI，不算实拍或外部服务推理。

## S6a · 测试准备（2026-12-31）

原实验远端与本地同为 `3e26afb`，新分支 `codex/t12-ai-lab-ux-qa`。本机 Codex CLI 0.180.0 的本地模型清单识别 `gpt-6.1-sol`，尚未验证服务返回。仓库已启用 Issues。范围、分段与数据边界见[原方案](../superpowers/plans/2026-12-31-t12-ai-lab.md)。

## S6b · Codex 接入与 CLI 体验回归（2026-12-31，Windows）

**真实模型请求受阻，离线流程可重放。** 本机 Codex CLI 沿用用户配置，仅在本次调用中指定 `--model gpt-6.1-sol`。只给合成样本的分组、统计量与决策约束，禁用搜索、记忆和子代理、只读临时会话。两次执行的模型头均为指定 ID，各约 18 秒，重连结束均为 HTTP 403、退出 1，无可供验证的模型 JSON。未换模型，未查看凭据或改配置；不能从该状态码推断具体拒绝原因。为避免重复请求已停止。**不是 Vestige API 适配器返回的 403**。恢复：先由用户确认该本地配置能访问此模型，再单独授权重试同一组合成特征；收到有效 choices 后绑定原 inspect 快照，走 agent → validate → preview → recipe。未测真实厂商 API、模型选片质量、真实照片、可见 UI 与主观人像效果。

### 离线复现（新分支根目录，PowerShell 7.4+，.NET 10）

```powershell
dotnet build tools/VestigeAiLab/VestigeAiLab.csproj -c Release
pwsh -NoProfile -File tools/VestigeAiLab/Tests/UxSmoke.ps1 -StrictUX
```

脚本只向 `tools/VestigeAiLab/obj/ux-<随机值>/` 写合成数据，每次新建。**严格模式目前预期非零**，末尾汇总 7 项不符；省略 `-StrictUX` 用于观察全部诊断，核心断言仍会抛错。`series/` 有三组对比、装裱和报告，`selected.vestige-edit` 对应第 3 个选择（第 4 个输入 JPEG）。不使用 Key、不发送特征，`agent` 的 choices 在脚本中手写，不是模型返回。

| 项目 | 实测与判断 |
| --- | --- |
| 扫描、选片 | 取 demo 左半原图生成 3 PNG + 1 JPEG，分组 1/1/2/3；手写索引 1/3/4 成功，重复组和旧快照拒绝。另测 24 张 480×320 单像素差异 PNG 归 1 组，含进程启动 193 ms；第 25 张、伪 JPEG 分别报 batch-size、format。 |
| 调色、柔化、装裱 | 三张剪切占比 1.081% / 2.331% / 0.658% → 均 0；亮度均值 108.47 → 110.22、107.60 → 107.06、49.49 → 54.67。批量无区域返回 no-region/no-region/off，低置信第 3 张标记复核。横竖单图中心均可应用，越界拒绝。白、深、无框布局与抽样像素通过，另看过合成白框/深框铭牌。三图报告渲染 66 ms、进程峰值 45,690,880 字节（单机单次，不含模型，非原片性能结论）。 |
| 写入交接 | 预演无落盘、错误 review 拒绝；新配方 Schema 1 读到 35/−47/−13，重放拒绝；四份输入 SHA-256 不变，已存在报告未改。不是 UI 自动化。 |
| **缺陷 · 区域 2 项** | 480×320 `120,500,150` 与 320×480 `500,120,150`：长轴中心距边 57.6 px，短边换算半径 48 px，完全在内仍报 region。`Workflow.cs` 用相同千分比作两轴约束，`Pixels.cs` 按短边渲染。暂用更靠中心的安全区域，不能确定时跳过。 |
| **预检缺口 3 项** | preview 指定已存在目录、输入子目录、缺失父级：预演均退出 0，确认才报 exists / sibling-required / directory。未发生覆盖。暂用与输入同父级的新目录。 |
| **可发现性 2 项** | `--help` / `recipe --help` 退出 1，仅给 command / arguments。首次运行需在本文查找示例；建议提供不扫描、不联网、不写盘的用法入口。 |

### 回归记录

在隔离非输入桌面校验通过后持 `Local\VestigeReleaseTests` 串行执行，使用独立 TEMP/TMP。Release：`dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release` 18/0/0（通过/失败/跳过，含两家模拟 HTTP）；S5 外置夹具 1/0/0，真实 Decode 和 DevelopRenderer 另用夹具合成 JPEG，35/−47/−13 与手调 23,040 字节一致，非中性结果。`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280/0/1，69 秒，跳过 `ReparseFileAndAncestorAreRejectedWithoutNativeCalls`。以上不包含单独执行的严格 UX 探针（退出 1）。

### S6c · 体验反馈已提交（2026-12-31）

查重后在原仓库新建并回读下列 3 单，均为 OPEN，附实验分支及复现提交 `93a8d7a2ccfb0fdd1d3ec15aba5fc8f14ec32962`。建议顺序：

1. [#112 合法局部选区误拒](https://github.com/moye12325/Vestige/issues/112)：功能缺陷，2 个探针。
2. [#113 输出预检](https://github.com/moye12325/Vestige/issues/113)：减少确认后返工，3 个探针。
3. [#114 CLI 帮助](https://github.com/moye12325/Vestige/issues/114)：降低首次使用成本，2 个探针。

本次只诊断、未修复；按 S6b 命令复测，逐项消除偏差，不能用普通模式退出码替代严格模式。模型访问 403 单独等待授权核对，不归因于产品。

### S6d · Responses 协议与备选模型复测（2026-12-31）

本机 Codex CLI 0.180.0 当前选用的服务配置为 `wire_api = "responses"`。按用户指定顺序，先试 `gpt-6.1-sol`，访问失败才切到 `gpt-6.3-astra`。两次使用同一组 S6b 合成图的分组、统计量与 sunset 选 3 张的约束，不传图片、不改服务配置。独立非输入桌面、互斥串行，`codex exec` 临时只读会话，禁用搜索、记忆和子代理。仅记录脱敏结果，不保存完整错误响应到仓库。

| CLI 指定与回显一致 | 错误记录的请求路径后缀 | HTTP | 退出码 | 单次 CLI 总耗时 |
| --- | --- | --- | --- | --- |
| `gpt-6.1-sol` | `/responses` | 403 | 1 | 23.097 s |
| `gpt-6.3-astra` | `/responses` | 403 | 1 | 21.367 s |

两次均未拿到 choices；未运行**真实决策**的绑定、渲染与配方导出。失败耗时不代表推理速度；不能据此断言模型权限、凭据或服务端策略的具体原因，也不能判定后端实际加载过哪个模型。本轮重跑 S6b 离线脚本的核心断言通过，不改变 #112–#114 的结论；仅追加记录，未重复跑全量。没有直连厂商 API 或改用其他服务。

恢复入口：由用户在平时可用的终端同一配置下先做无图最小请求 `codex exec --model gpt-6.3-astra --ephemeral --sandbox read-only --no-subagents --no-read-memories --web-search disabled "Reply only OK. Do not use tools."`。若仍为 403，先向服务方核实该配置的 Responses 访问；若成功，再对照 CLI 执行环境、重测合成决策，勿提供密钥或原始日志。

### S6e · 原生客户端请求头复核（2026-12-31）

S6d 的调用方是本机 `codex exec`，不是 `VestigeAiLab.Service`。本次只测同一 CLI 0.180.0 的默认发包行为：独立非输入桌面和测试互斥、临时空配置目录、隔离进程环境、无凭据、无自定义 HTTP 请求头，目标限定在本机回环测试端点。使用无图最小提示，不保留头值。分别指定 `gpt-6.1-sol`、`gpt-6.3-astra`，均观察到 POST `/v1/responses`，两次 `User-Agent` 均含 Codex 标识。测试端只接收并拒绝请求，不返回模型结果；两个 CLI 进程退出 1，出站标识检查 2/2 通过，**不是推理成功**。

未改本机真实配置和产品请求头，未重试远程请求。本次不证明 S6d 上游最终收到的头值，也不能解释 403。下一步用常用终端运行 S6d 无图请求；如仍失败，向服务方核对拒绝原因与受支持的接入方式。不共享凭据、完整请求头或原始日志。本轮仅追加证据，未重复全量回归。

### S7a · 接入前核对（2026-12-31）

独立体验分支基线 `d7feec4`。用户指定目录下有 6 个普通 TXT 候选，其中 5 个小于 1 KiB。只核对文件系统元数据，不等于已验证 5 个服务或用户已授权读取明文密钥。原生 CLI 可执行文件可定位。配置选择、Sol 决策与回归待测。

### S7b · 多配置选择 → 原生 Codex Responses（2026-12-31，独立实验）

PowerShell 7.4+、.NET 10、Windows、已安装且可信的 `codex.exe`。从仓库根执行，默认合成图。只在本地固定磁盘、可信目录下放 1–100 个普通 TXT；建议一份只有地址的文件对应一个服务。仅支持首行 UTF-8（≤512 字节）形如 `https://service.example/v1` 或 `base_url = "https://service.example/v1"`，也接受域名根或 `/v1/responses`，可带端口。不支持查询、凭据、其他路径、IP、任意 TOML 或密钥文件。仅解析选中项首行，不导入其他行。不要把密钥写进文件。只选自己确认有权使用、可信且支持原生 Codex 的服务。

```powershell
dotnet build tools/VestigeAiLab/VestigeAiLab.csproj -c Release
$choose = '.\tools\VestigeAiLab\Choose-Codex.ps1'
$dir = Read-Host '可信地址配置目录的绝对路径'
$review = & $choose -ConfigDir $dir -Model gpt-6.1-sol
if (!$review) { throw '已取消' }
$r = $review | ConvertFrom-Json
$r | Select-Object status,index,endpoint,model,variable
```

按文件名 ordinal 排序，只显示编号、大小。选编号预演或回车取消；列表不读文件内容。也可直接加 `-Profile 2`。预演不取密钥、不开客户端。找不到程序时加 `-CodexExe` 指向可信原生 EXE 的绝对路径。目录内容变化后重新核对，编号不是永久标识。`profile-format` 时请新建仅含服务地址的专用 TXT，切勿分享原文件。

仅在用户已为该服务在当前进程安全注入 `LAB_SOL_KEY` 后继续，或两次均用 `-KeyEnv` 指定其他 `LAB_` / `VESTIGE_LAB_` 前缀大写环境变量名，不能传密钥值。第二次会重新预演；核对屏幕上的程序、服务、模型、变量名和所有特征。输入 **SEND** 才能启动原生客户端，可能计费；其他输入取消。除提示外，客户端可另附工具描述、运行环境等上下文，不要当成只有统计量的直接 HTTP 请求。实验程序不附照片、原始 EXIF、文件名。不要向不可信服务发送。

```powershell
$p = & $choose -ConfigDir $dir -Profile $r.index -Model gpt-6.1-sol -SendFeatures
if (!$p) { throw '未得到计划' }
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$p | dotnet $dll validate --demo
$p | dotnet $dll preview --demo
```

写图需另按前文 `preview --out ... --confirm-write`；若用 `-Copies`，两次均加同一绝对副本目录，后续把 `--demo` 换为 `--input` 和同一目录。选择器仅为实验 CLI，不是正式产品界面。底层 `profiles --config-dir`、`plan --provider codex --config-dir ... --profile ... --codex-exe ... --model gpt-6.1-sol --key-env LAB_SOL_KEY --demo`，发送必须额外 `--send-features --review` 加本次摘要。摘要覆盖所选路径与地址、程序散列、模型、变量名、提示与输入快照，不保存密钥。临时独立客户端目录、Responses、90 秒超时。失败不换服务或模型；403 先核实服务授权，勿分享头值和原始日志。

验证：新增选择与授权用例先红（2 失败、18 通过）；实现后实验室 22/22，含变更拒绝、取消、超时和错误脱敏。两份合成配置交互选 2 正确预演，拒绝发送无计划；指定目录仅元数据列出 6 个候选，未确认内容兼容。另设 `LAB_TEST_CODEX_EXE` 为可信 CLI 绝对路径，`dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release -p:NativeCodexTest=true --filter FullyQualifiedName~CodexLoopback` 1/1：真实客户端 POST `/v1/responses`、User-Agent 含 Codex、请求模型为 `gpt-6.1-sol`，回环模拟 SSE → 计划校验 → 对比与装裱 PNG；不证明远端推理。非输入桌面及互斥串行，`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 通过、0 失败、1 跳过（`ReparseFileAndAncestorAreRejectedWithoutNativeCalls`）。未改产品或正式测试。

### S7c · Sol 实际请求（2026-12-31）

在 S7b `df947a0` 后，非输入桌面、互斥串行运行原有离线合成烟测及一次本机默认配置的原生 `codex exec --model gpt-6.1-sol`。合成统计量提示通过发送前检查，无原片，不打开用户候选文件，不读取或打印本机密钥。不替换客户端标识，未切到其他模型。CLI 确认选择 Sol，日志中路径以 `/responses` 结尾；20,748 ms 后 HTTP 403、退出 1，未拿到决策。耗时含失败处理，不是推理延迟。未验证远端所见请求头、拒绝原因或实际后端模型。没有用模拟决策冒充该次调用的预览或配方。未重复 S7b 的全量回归。

恢复入口：先用 S7b 的 `& $choose -ConfigDir $dir -Model gpt-6.1-sol` 选择用户确认的地址文件并核对目标，使用相应运行时变量，授权后才 `-SendFeatures`。仅需告知编号、地址行的脱敏格式、变量名，不要提供凭据文件、密钥或完整日志。仍返回 403 时向服务方核实是否支持该模型及客户端访问。原有本机配置的失败不能外推到目录下任一服务。

### S8a · 两行配置的验收边界（2026-12-31）

基线 `047967f` 已核对：S7 地址解析止于首行，授权后只取指定环境变量，不能直接消费两行文件。新增模式待测。仅通过合成文件和本机回环验收，不读用户真实密钥，不以回环结果推断服务的授权状态。

### S8b · 已有两行 TXT 直接使用（2026-12-31，实验 CLI）

S7b 的环境变量方式仍适用；**已有两行文件改用 `-TwoLine`，不需要另设变量**。只用于本人有权使用、第一行地址与第二行密钥确实配对的可信本地文件。明文文件本身没有存储保护，应限制读取权限，不要提交或分享文件。仅支持 S7b 的 HTTPS 地址格式，下一行是纯值（1–4096 个可见 ASCII 字符，不带空格、引号包装或前缀，LF/CRLF，可有一个末尾换行）。不支持额外行。不要把密钥传给命令行。

```powershell
dotnet build tools/VestigeAiLab/VestigeAiLab.csproj -c Release
$choose = '.\tools\VestigeAiLab\Choose-Codex.ps1'
$dir = Read-Host '可信两行配置目录的绝对路径'
$r = & $choose -ConfigDir $dir -TwoLine -Model gpt-6.1-sol | ConvertFrom-Json
if (!$r) { throw '已取消' }
$r | Select-Object status,index,keySource,model,endpoint
```

选编号预演，列表仅元数据。确认程序与服务可信后，下面的命令再次显示模型、目标与合成图提示，**输入 SEND 才读所选第二行并发送**，可能计费。也可直接运行带 `-SendFeatures` 的命令并省略 `-Profile` 交互选择。`-TwoLine` 与 `-KeyEnv` 互斥。所有由此入口选择的配置都使用原生 Codex Responses，不切换协议、服务或模型，不伪装客户端。非正式产品 UI。

```powershell
$p = & $choose -ConfigDir $dir -Profile $r.index -TwoLine -Model gpt-6.1-sol -SendFeatures
if (!$p) { throw '无计划，已停止' }
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$p | dotnet $dll validate --demo
$p | dotnet $dll preview --demo
```

底层 `--two-line` 替代 `--key-env 名称`。默认预演，不读第二行。授权复核覆盖地址、来源、文件路径、大小及修改时间和 S7b 其他项；不哈希密钥，文件元数据不能防御恶意同尺寸同时间替换。确认后在同一只读句柄复核首行再读第二行，仅将值传入隔离子进程环境，不写入请求正文、计划、生成的 TOML 或命令参数。`review-required` 请重新预演，`key-unavailable` 检查第二行格式，403 请核实所选服务的使用权限，不自动轮询。原有明文文件不会被改写。

**验证**：3 项新增用例先失败（其余 22 通过），实现后实验室 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release` 25/25。锁定第二行仍可预演；覆盖来源混用、授权变更、非法行、未选中文件独占锁、脱敏和绑定。合成 TXT 交互选择 2、取消发送、旧环境变量预演均符合预期。用户目录中 5 个小 TXT 的首行分别预演 5/5：Sol、两行模式、目标 `/v1/responses`，未读取真实第二行，未打开另一个大文件；不代表密钥有效或服务可用。

原生回环按 S7b 命令 2/2：两种模拟密钥来源、真实 CLI、POST `/v1/responses`、Codex 标识、模拟授权字段与 Sol 模型均匹配；模拟 SSE 后生成对比及装裱图。与真实服务无关。非输入桌面、命名互斥串行，`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 通过、0 失败、1 跳过（`ReparseFileAndAncestorAreRejectedWithoutNativeCalls`）。本阶段未发起真实推理；S7c 的 403 来自另一配置，不能代替本阶段实测。

### S9a · 真实服务验收准备（2026-12-31）

核对 S8b 已交付的入口与脱敏边界；S9 按用户最新授权执行五项实际应用测试，非 S7c 默认配置、非 S8b 回环。已检查原生进程隔离、无重试设置与合成烟测入口；尚无 S9 推理结果。

### S9b · 五项真实请求与回读（2026-12-31）

同一批四张合成副本、三组，原生 Codex 客户端 Responses，指定 `gpt-6.1-sol`、`sunset`、最多三张，分别预演并按授权发送合成数值特征，不传照片。耗时为单次请求流程，不推断服务端实际加载的模型、长期可靠性或费用。

|配置序号|实测|后续|
|---|---|---|
|1|6.744 s，HTTP 403|无可用计划|
|2|22.308 s，HTTP 503|无可用计划|
|3|外层等待超过 180 s，未取到状态|检查时应用进程已退出，停止本次测试调用方；不是已知 HTTP 失败。见 [#115](https://github.com/moye12325/Vestige/issues/115)|
|4|61.141 s，计划通过|应用报告渲染 97 ms，峰值工作集 46,063,616 B|
|5|23.933 s，计划通过|应用报告渲染 127 ms，峰值工作集 46,047,232 B|

后两项限制外层测试程序等待时间，不代表已修复 #115。均选中输入序号 1、3、4，未选较软的重复帧 2；三组取三组不能外推选片准确率。各自 `validate` 后 `preview` 预演无落盘，确认后生成三张对比、三张预览及报告。前两张无框，第三张白框（置信度 64）；每张抽 20 点，装裱内容与对比右半一致。报告剪切比例由约 1.081%、2.331%、0.658% 均降至 0，不等于找回高光细节。未柔化。各自对第 1 张单独预演、授权新建配方，JSON 读回 Schema 1，曝光 / 高光 / 饱和度分别 0 / −25 / −3 和 0 / −25 / −4；输入快照不变。本轮未测 WPF 加载、真实照片推理或正式渲染等价。

### S10a · 主线取样依据（2026-12-31）

按用户指定目录只读清点，JPG / ARW 数与[既有初筛](../自动调色评测.md#2026-12-27--授权实拍初筛非盲评)相符，排除未下载完成文件。沿用[快速出片工作流](快速出片工作流.md)横竖抽样，不使用留出集。此时尚未实测实拍预览。

### S10b · 授权实拍 JPEG 离线验证（2026-12-31）

- 对齐主线 `260db33` 的实验边界和既有快速出片抽样。仅在已测的 102 组中按 JPEG 方向分组并按名称排序，各取零基下标 `floor(n/2)`。横竖各一张以临时匿名副本输入；不解码 RAW、不使用留出集。非输入桌面、命名互斥串行；不启用外部提供方，图片和特征未提交服务。与 S9 的合成图真实服务验证是两项不同测试。
- Release、`--provider rules --style natural --count 2`。运行 `inspect → plan → validate → preview` 预演及显式写入。两组各选一张，均提示复核，无选区均跳过柔化。预演不产生文件；确认后 2 对比、2 装裱、1 报告。独立读回方向和 1024 长边，两张调色均有像素变化；白框内部全幅 RGB 均与对应对比图右半逐字节一致，四张 PNG 读回无 EXIF。分别预演并单独确认两张的配方，Schema 1 三参数 2/2 一致。源与副本前后 SHA-256 相同，复查 inspect 一致；临时输入已关闭并自动移除。只留本机隔离输出，不分发照片、路径、摘要或计划。
- 单次五个命令墙钟分别 1125、1000、968、1016、1578 ms，合计 5687 ms，不含取样和配方；写预览报告的内部渲染 279 ms、峰值工作集 263,700,480 B。各次均重新扫描解码，不能把差值全部归给解码，见 [#116](https://github.com/moye12325/Vestige/issues/116)。
- 只验证实验 CLI 处理与文件交接，不是实拍模型推理、选片优劣、人工观感、正式界面或撤销验收。S9–10 无受版本控制的程序改动，未重复全量；回归基线见 S8b。

### S11a · 授权范围（2026-12-31）

复核 `CodexClient`、`Service.Prompt`、`Inputs.Scan` 与 S10 记录。只允许本次配置 5 的实拍匿名特征计划，使用原生客户端隔离工作目录，模型请求与后端身份分开记录。尚未调用。

### S11b · 第一次实拍特征请求（2026-12-31）

已核对 S10 两个源摘要，预演请求照片数据逐项匹配 `inspect` 的七项数值、组号和序号。配置 5、Responses、`gpt-6.1-sol`，单次调用 92.375 s 返回 `input-or-io`，无可校验的计划、HTTP 状态或计费信息，未自动重试或切换，未生成预览及配方。输入临时副本已自动移除，客户端隔离目录遗留三个空文件，其中一个只读。

离线最小对照：在独立临时目录构造只读空文件，在 try 中抛出取消异常，finally 使用与适配器相同的 `DirectoryInfo.Delete(true)`，外层捕获 `UnauthorizedAccessException`，即清理可掩盖先前异常。实际首因未明，不能直接判为服务端超时；[已补充 #115](https://github.com/moye12325/Vestige/issues/115#issuecomment-8245958330)。

### S11c · 同片独立复测与结论（2026-12-31）

S11b 后另行手动复测一次，非客户端自动重试。仍是配置 5 的原生 Codex Responses、`gpt-6.1-sol`、`natural`、两组取两张；本次固定 S10 序号并比对整批快照，预演的特征对象与检查结果一致。未换服务、模型或样片。两轮都在非输入桌面、`Local\VestigeReleaseTests` 互斥下执行。

此次进程 92.656 s 后返回 `input-or-io`，进程返回后原件、临时副本摘要一致。核对两次隔离目录：照片副本均已自动移除，每次客户端残留三个空文件（只读一个、合计零字节）。**两次调用，0 份可用计划**。未取得 HTTP 状态，远端是否处理、使用的模型和费用均未知。未做后续计划校验、调色、柔化、装裱、配方和同片像素对比；S10 文件仍为离线结果。未改程序，未重跑全量。

停止真实请求。首个恢复动作：在本分支 `tools/VestigeAiLab/Tests/CodexTests.cs` 增加离线回调在本次临时目录留只读空文件并抛取消的用例，运行 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release --filter FullyQualifiedName~CodexTests`（隔离桌面及互斥），保留调用与清理两种错误信息，另查 #115 的管道等待。不要通过盲目重复发送来定位原因。

### S12a · 验收起点（2026-12-31）

核对 S11 证据和实验入口。配置 1 的旧 `gpt-6.1-sol` 结果与新拼写分开，不假定服务支持别名。百张以拍摄张数计而非文件数；本次只验证局部现状，完整用户旅程另列验收。未开启缩略图发送。

### S12b · 百张现状，不是百张 AI 成片验收（2026-12-31）

非输入桌面、`Local\VestigeReleaseTests` 串行，沿用 Release CLI。以下请求和本地批次严格分离。

- **服务**：配置 1，误用 `gpt-6.1-solo`（不计为 Sol），不是 S9 的 `gpt-6.1-sol`。原生 Responses；仅 S10 的两个样本，快照、特征白名单、源与副本摘要核对通过。一次调用 92.500 s 后 `input-or-io`，仍残留三个空文件（一只读）。无 HTTP 状态或模型决策，后端模型、费用、首因未知。无重发或替换；没有继续调色和装裱。本次换配置没有绕开 #115 的症状。
- **离线百张**：既有 102 组按文件名排序取前 100 组，仅使用 JPEG 临时副本，不读 RAW 内容、不碰留出集。100 个不同摘要，单目录 `inspect` 125 ms 拒绝 `batch-size`；这是对实验 CLI 限制的验证，不能推断正式导入功能受限。用同一顺序划成 5×20，批内匿名临时名称随机，逐批运行 `inspect` 与 `plan --provider rules --style natural --count 10`。检查每批 ID 集合、快照、来源及数量。没有外发这些批次。

|批|输入|局部分组|规则选中|inspect ms|plan ms|
|---|---:|---:|---:|---:|---:|
|1|20|16|10|8094|8359|
|2|20|16|10|8688|8218|
|3|20|19|10|8000|7953|
|4|20|18|10|7859|7860|
|5|20|16|10|8250|8140|
|合计|100|85|50|40891|40530|

局部组数相加不是全局场景数，50 个不同输入也不是用户要的全局十佳。批内枚举顺序可能影响分组。两条命令累计 81.421 s，含准备、文件校验和额外探针的夹具全程 92.11 s，单次开发机数据。另取同一张副本做控制：分置两次单图计划各中选一次，同目录双份 `inspect` 仅一条。证明独立计划不共享去重状态，不代表百张中发现跨批重复。源与第一套副本摘要复核 100/100，临时照片余量 0。未验证近重复准确率、整体排名、人工喜好、实拍模型处理或正式 UI。

## S12C 百张验收

对应[百张一组出片](../superpowers/plans/2026-12-31-t12-ai-lab.md#s12c-百张一组出片)。**以下为拟执行的测试，不是现有命令或通过记录**。S12b 只测到输入、局部规则和一次双片调用失败。分别记录离线回放、真实服务特征、真实服务视觉、正式引擎、真人操作，不能互相代签。

### 一条必须跑到底的旅程

1. **准备**：隔离空库、空草稿区及新输出根，固定种子生成 60 对 RAW+JPEG、30 张仅 JPEG、10 张仅 RAW（160 文件，100 次拍摄）。保留独立的真值清单：配对、相似组、场景、目标去向、互换关系、版本、输入摘要。导入后预置一张已手调且必留、一张明确拒绝；目标是「日常分享，最多 10 张」。不要把真值交给模型。合成 RAW 仅测管道，需另跑授权相机副本。
2. **执行**：导入结果点一次「帮我出一组」，不写提示词、不打开调色面板。先在本地隔离替身中核对数据范围及预算，再模拟授权。任务展示阶段和进度。固定回包应得到 **精选 8 / 待定 3 / 备选 24 / 暂不推荐 65**，一共 100 条可追溯记录，8 张均有前后对照、排序和装裱预览。数字仅为回放断言，不要求真实审美服从固定配额。
3. **审阅**：从备选换入同组另一张，原代表回备选，总数不变；提升一张待定到精选，变成 **9 / 2 / 24 / 65**。撤销、关闭、重开再重做，逐片核对选择、顺序、手调锁和理由；换模板后旧预览不能直接导出。允许剩下两张待定不处理。
4. **交付**：预览确认前成片数为 0；确认后产生 9 个可解码分享 JPEG，只有这 9 个成片进入隔离成片库。逐一核对来源、顺序、尺寸、方向、显影版本、模板和隐私字段。沿任一成片返回正确原作；整体撤销草稿，9 个文件仍在，原件摘要、原手调、人工去留与任务前相同。另跑「全组无合格」：显示原因、能回看、不可导出，不凑满。

### 分阶段的通过条件

|关卡|输入或故障|判定与留证|
|---|---|---|
|A 清点|完整夹具；另加同名异目录、缺时钟、错误配对、损坏、离线源、字节副本|完整组 160→100，文件可反查，副本保留来源但不重复推荐；歧义不强配，损坏/缺失单列未处理。各类加未处理等于清点总数，不能用「不推荐」隐藏解码错误。|
|B 全局分组|将同组连拍跨 20/21、24/25，唯一好片排第 100；按 1、7、20、24 分块，反转枚举和打乱完成顺序|固定回放的组成员、代表、最终顺序和去向完全相同，最后一张有机会入选；同一画面默认最多一张。记录误并、漏并的具体编号。真实模型另测波动，不要求逐字一致。|
|C 取舍与人优先|0、6、超过 10 张可用；有意剪影、运动模糊、可救暗片、已拒绝的高分片；必留超过上限或与排除冲突|固定真值分别选 0、6、最多 10；争议样本可复核，人工拒绝不复活，冲突显式解决前不覆盖或截断。全组决策缺项、重号、外来编号、超限或非法 JSON 均不能落草稿。|
|D 服务与隐私|先离线拦截：未授权、只给数值、撤销、恶意 EXIF/图中文字、超预算、拒绝、429、断流、超时叠加只读残留、取消后迟到回包。之后才分别测授权服务|无授权外发 0；数值包无图片、路径、稳定摘要或 EXIF；图片需另批，核对像素上限、去元数据和临时编号。不得执行返回路径或命令。分列请求首错与清理错误（#115）；保留完成批次，迟到不生效、未知送达不自动重发，日志无密钥。真实视觉先用打乱编号的合成图辨别内容，不能仅凭 HTTP 成功判定。|
|E 调色与装裱|同光线一组、横竖全景、混合色温、夕阳、夜景、灰阶/纹理标板、无铭牌字段、已有手调 RAW|真实显影与同配方人工渲染对照，核对色彩空间和编辑源；不静默切换相机 JPEG。记录新增高低端剪切比例、灰块色差、阴影噪声、组内亮度离散和纹理变化；超过预先固定的场景容差须回退或标复核。模板外扩，图内遮挡、文字越界、隐私字段、无选区修饰均为 0。|
|F 审阅与历史|走上述换片、重开、重做、整组淡一点/去框、单片锁定、回原样；渲染中修改源、模板或人工设置|用户锁优先，不相关组不重新发请求；失效范围与原因可见，旧结果不能覆盖新版。核对每一步选中编号及渲染版本，不只比数量。|
|G 导出与恢复|目录冲突、磁盘写满、第 4 张落盘后登记前中断、源过期、取消并重开、再次确认同一任务|不覆盖、不误登记、不自动换位置；校验既有文件归属再补登记，只补缺项，最终恰好 9 片 9 条记录。未完成与可重试逐片可见，重复执行不产生第二套；比较恢复前后已完成文件摘要。|
|H 真实体验|在新授权的独立实拍留出组和隔离库重走导入→选片→调色→装裱→审阅→导出→重开。涵盖连拍活动、旅行风景、低光混合场景|必须真的打开导出图并核对，没有人工代挑或手工搬运中间文件。记录服务模式与实返模型信息（不可得就写未知）、摄影者选择、失败原因、主动操作和等待时间。未通过 D 的模式不可宣称实测完成。|

### 如何知道比手动更好

- **先定真值再看结果**：每组 100 次拍摄，由摄影者预先标出最多 10 个不可漏的瞬间和每个瞬间可接受的替代片，另请两位评审独立标出明显技术废片与争议片。保留分歧；主观分歧不算作技术错误。不同光线和题材分别报告，不拿 S12b 调试样本当留出集。
- **对照**：相同用途、上限和交付尺寸，比纯手动、本机规则、外部特征、经单独授权的视觉模式。盲评隐藏来源、随机顺序，同一摄影者用匹配组交叉轮换流程，避免第二遍已记住照片。固定输入另跑三次重复性测试（真实请求须在预算内），按可替代组计算精选集合交并比，报告原始分子分母；空集单列。
- **建议首轮体验门槛，尚未达标验证**：至少 3 位试用者各完成一次无教学、零提示词交付；与手动相比主动操作时间中位数至少减半，同时报告等待与总时间。初选未经换片且无需重调即可分享的张数 / 初选张数 ≥70%；漏到暂不推荐或未处理的必留瞬间为 0，另报直接入选率及需翻看的照片数，防止全部塞入待定。默认重复入选 0，人工明确保留两张另记。零入选不能计作 100% 满意。未达到则按漏选、风格、框、操作、等待分开修正。
- **性能与证据**：同机器串行，记录硬件、文件规模、缓存冷热、版本、模式、首屏/首张可审/整组完成/导出墙钟、峰值工作集、解码次数（#116）、网络等待、调用数和服务实际报告用量。与 S12b 同输入时单列本机开销，不拿 81.421 s 当端到端 SLA。测试报告仅留匿名统计与失败阶段；图片、模型原文和含个人信息的路径不入库。

**恢复入口**：先在独立实验测试工程添加 B/C 失败用例和固定百张清单；#115 按 S11 的离线复现并行排查，不重发照片。后续代码验证用非输入桌面及 `Local\VestigeReleaseTests` 互斥串行，先 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release`，再 `dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release`。对照现有 [QuickPrintWorkflowTests](../../tests/Vestige.Tests/QuickPrintWorkflowTests.cs)、[FinalOnlyExportTests](../../tests/Vestige.Tests/FinalOnlyExportTests.cs) 和 [FinalOnlyRecoveryTests](../../tests/Vestige.Tests/FinalOnlyRecoveryTests.cs)，它们本身不覆盖新 AI 旅程。本阶段仅文档设计，不改正式工程，未重跑上述代码测试。

### S12d · 模型更正（2026-12-31）

目标是配置 1 的 `gpt-6.1-sol`。S9b 的 403 是合成特征，S12b 的 92.500 s 是另一个拼写；两者都不是本次结果。按 S10 双片同快照预演，核对精确模型名和原生 Responses，只发两组匿名数值一次，不传照片、不切换、不重试；仅有效计划进入本地验证。

### S12e · 配置 1 Sol 实拍特征结果（2026-12-31）

非输入桌面、`Local\VestigeReleaseTests` 互斥。预演确认配置 1、`gpt-6.1-sol`、原生 Codex Responses、S10 同一双片快照与七项统计白名单；仅发匿名数值，不传图片。单次实测 **13.078 s，HTTP 403**，未获得计划；非 S12b 的超时疑似症状。未自动重试或换服务。与 S9b 同为 403，但不能推断具体拒绝原因、后端模型或费用。源与临时副本摘要核对通过，结束后临时照片和客户端残留目录均为 0。无计划可验证，未运行后续预览、调色、装裱或配方；无产品或测试代码变更，未重跑全量。先核对该服务对所选配置、模型及 Responses 的授权，不盲重发。

### S13 起点（2026-12-31）

分支与 `1940c3a` 基线、S12C A–H、CLI v1 与非输入桌面互斥入口已核对。先做 B/C 的离线失败测试和 JPEG/PNG 整组入口，再补 A 的混合输入。只验证计划；未运行代码、未发请求。恢复：`git status -sb`，核对 S13a 用例是否已落库。

### S13a · 全局取舍与回放（2026-12-31）

隔离 Release CLI，以下两行无需服务、密钥或个人资料：

```powershell
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$draft = dotnet $dll shoot --demo --json
$draft | dotnet $dll shoot-check --demo
```

可将两处 `--demo` 换为 `--input $copies`（本机独立副本目录），同传 `--count 1..10`（上限）与 `--chunk 1..24`（遍历块）。可用 `--snapshot` 加 `--keep` / `--reject` / `--edited` 指定逗号分隔的本地内容 ID，回放需重复相同人工约束，拒绝未知、冲突或过期。`edited` 仅表示后续禁止自动调色的锁，不读取正式手调。`shoot-check` 从 stdin 读 v2（上限 262144 字符），重新分析、比较所有行；不信任计划自报锁。不会落图、改评级或触网。

JPEG/PNG 仅当前层 1–200 文件，单文件沿用 32 MiB、5000 万像素和 1024 预览限制。一次仅解码一张，重复字节保留份数，按内容标识定序；按方向比例、红蓝差和 8×8 亮度差匹配固定代表，技术候选按边缘/噪声/曝光排序。`rules` 仅技术初筛，非视觉理解。块大小不参与名额。四种去向 pick/review/reserve/skip，解码异常另列 unprocessed；安全限制导致的拒绝不静默跳过。

非输入桌面 + `Local\VestigeReleaseTests`。先红 3 项 `command`（旧 25 通过），实现后 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release` 28 过、0 败、0 跳；`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 过、0 败、1 跳 `ReparseFileAndAncestorAreRejectedWithoutNativeCalls`。100 合成图 98 组、10 入选、90 备选，单次含启动 100 ms，独立进程回放一致；100 个 PNG 的变体覆盖零合格、末张唯一、跨 20/21 和 24/25 的相似图、字节副本及反序重命名后仍取 6。未测实拍新流程、RAW、模型或主观质量。下步按 A 增加混合清点与组图预演。

### S13b · 混合清点与一页精选（2026-12-31）

`shoot` / `shoot-check` 可同传 `--pair-by-stem`，仅用于已经人工核对同目录同名配对的测试副本。复用只读 [RawFormats](../../src/Vestige/Library/RawFormats.cs) 扩展名表；默认不猜配对。当前层最多 200 个受支持文件，RAW 单件 ≤256 MiB，仅读内容摘要；配对绑定两者字节，明确 `jpeg-with-raw` 只分析 JPEG，不冒充 RAW 显影。单独 RAW 计 `unprocessed/raw-only`。启用配对后同名多 RAW 或多 JPEG 列 `ambiguous-pair`；坏图另列 `decode`。本版快照包含媒体、配对与异常状态，请重新生成早期实验草稿。

```powershell
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$draft = dotnet $dll shoot --demo --json
$out = Join-Path $env:TEMP ("shortlist-" + [guid]::NewGuid().ToString('N') + ".png")
$sheet = @('shoot-sheet','--demo','--out',$out)
$dry = $draft | dotnet $dll @sheet | ConvertFrom-Json
# 复核目标和数量，再单独执行下一行。实际输入要求与副本目录同父级，文件名限英文、数字、连字符和下划线。
$draft | dotnet $dll @sheet --confirm-write --review $dry.review
```

`shoot-sheet` 输出未调色精选联系表，顺序同 `selected`。只接受回放一致的草稿，授权绑定路径与内容；写入前复核文件，禁止覆盖。此阶段未验相机 RAW、真实外部服务、调色装裱和正式界面。

先红 2 项（旧 28 通过），再按 S13a 两条 Release 测试命令非输入桌面互斥串行：实验 30/30、全量 1280 过 0 败 1 跳（同 S13a）。90 个合成 JPEG 和 70 个 RAW 占位文件，显式 60 对后 160→100，其中 10 单 RAW 未处理；改配对内容后拒绝旧快照，歧义 3 件与坏图另列。以上脚本独立进程实跑，生成 1200×400、10 格 PNG；自动测试回读每格、变更路径及重写被拒。

### S14a · #115 调用首错与尾部管道（2026-12-31）

- 先用只读夹具复现：超时、取消和 403 被清理异常覆盖；取消后迟到的结果仍被解析。现在首错单列，伴随的清理失败仅加 `cleanup: failed`，成功后清理失败也不签发计划；不改动遗留文件属性，不回显子进程文本。失败时隔离目录可能残留，须本地核实后再处理。
- 真实客户端 + 本地合成 Responses：两次各 1/2 超时（两种取值方式交替，服务器已写出回包）。插入固定阶段计时后 2/2 但总耗时 47.31 s；子进程约 1.3、1.5 s 就退出，两管道仍在等。给单次调用分配私有 Windows Job，投递前加入，主进程退出后结束本 Job 中的辅助进程再取完整输出，取消时管道等待有界。Job 不可用则失败，不降级启动第二次。未证明历史真实超时均由该问题引起。
- 不放宽原 30 s 限制，改后两次各 2/2，总计时分别 4.81、4.29 s。只到 127.0.0.1 的假 SSE，验证原生请求、认证占位符和回包→预览，未验证真实外部推理。实验 35/35。恢复：在非输入桌面持有 `Local\VestigeReleaseTests`，指定测试夹具的 `LAB_TEST_CODEX_EXE` 为可信原生客户端绝对路径，再运行 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release -p:NativeCodexTest=true --filter FullyQualifiedName~CodexLoopback`，无需服务凭证。
- 同一非输入桌面策略串行全量 Release 1280 过、0 败、1 跳（ReparseFileAndAncestorAreRejectedWithoutNativeCalls）。

### S14b · 一组只授权一次的数值决策（2026-12-31）

**恢复入口**：非输入桌面及 `Local\VestigeReleaseTests` 下执行 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release --filter FullyQualifiedName~ShootProviderTests`。原生本机回环沿用 S14a 命令。以下操作示例不是今晚外发许可；命令中 `$profiles` 为隔离服务文本目录，`$exe` 是已核验的原生 codex.exe 绝对路径，`$journal` 为现有本地父目录下未使用的 `session.json` 绝对路径，非输入目录内文件。服务按文件名序号选取；示例用两行文本（服务地址、仅该项的 Key），也可用 `--key-env LAB_SOL` 代替 `--two-line`，只列变量名。

```powershell
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$sourceArgs = @('--demo')  # 若另有授权，可改为 @('--input',$copyDir)，journal 必须是 copyDir 的同级文件
$jobArgs = @('shoot') + $sourceArgs + @('--provider','codex','--config-dir',$profiles,'--profile','1','--codex-exe',$exe,'--model','gpt-6.1-sol','--two-line','--journal',$journal)
$dry = dotnet $dll @jobArgs | ConvertFrom-Json
$dry | Format-List *  # 人工核对 endpoint、模型、输入、prompt、权限及本次写入路径；到这里不发出
```

仅在核对服务可用、费用与隐私并另行批准本次外发及创建日志后，单独执行 `dotnet $dll @jobArgs --send-features --review $dry.review`。不是自动重试命令。**目标已存在就停**。成功的日志本身是可重开的本地草稿：`Get-Content -Raw $journal | dotnet $dll shoot-check @sourceArgs`。使用配对或锁时须带相同选项。空、截断、无效日志表示结果未知，先对账，不删除重试，不自动换配置。校验保证结构/输入/约束一致，不是服务签名或真实性认证。

- S13 本地分块提取和跨块分组后，单次整组决策替代逐块配额 + 第二次投票。上限 200 文件、最多十张、允许零张；只发临时编号、组号、技术数值及必留/手调布尔，不发拒绝项或 RAW-only。未经挑选的每张也必须归类。模型不能提供命令、路径或选区。已有手调禁止任何调色变更。用户授权绑定本次日志、源、锁、提示、端点、档位和客户端。调用前独占创建记录，重复执行拒绝；成功前再核对源。一次授权限制为一次客户端启动，不代表服务端费用或 token 硬上限；原生客户端仍有协议元数据，不能等同于仅发送 prompt 字节。
- 先红 3 项（尚无入口），增加用户锁、组冲突、零片及调用中源变化后实验 40/40。真实原生客户端 → 本机模拟 HTTP 3/3，含单次百张完整提示、固定选择第 100 张，未透传路径或凭据到提示。原生客户端不是模型替身的真实推理证明。模型结果不合法、超时、不确定送达或工作区清理异常均不降级伪造选择。`scanMs`、`decodeAttempts` 只度量本次扫描（合成内存输入没有文件解码）；#116 跨次缓存、实拍端到端延迟仍未验。外部 403、真实模型可用性、视觉能力及费用未重新测试。
- 全量 Release 1280 过、0 败、1 跳（同 S14a）。

### S15a · 可重开的审阅历史（2026-12-31）

`shoot-review` 只读旧 JSON，输出新 JSON，不写源、不重发、不打开 UI。每次用当前源、现有锁及最初计划重算，从头检查至多 128 步（包括撤销尾段）。换片仅限同组唯一代表和备选，不能换掉必留或手调；提升待定/备选不可越限或重复组。`undo`、`redo` 移动游标，撤销后新增动作舍弃旧分叉；`reset` 回初选，`original` 保留当前入选且设为原色无框，`lighter` 设为 50%，`white|dark|none` 指定整组框。此阶段核对计划和顺序，不代表已经渲染。

```powershell
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$base = dotnet $dll shoot --demo --json
$less = $base | dotnet $dll shoot-review --demo --action lighter
$undo = $less | dotnet $dll shoot-review --demo --action undo
$undo | dotnet $dll shoot-check --demo | dotnet $dll shoot-review --demo --action redo
```

- 固定手写回包（100 张均可解码的标板，不是实拍/真实接口）：8/3/24/65 → 换同组代表保持 8 → 提升后 9/2/24/65，逐 ID 核对排序；撤销重读再重做 JSON 完全一致，篡改撤销尾段、脱离锁、跨组换入均拦截。先红 2 项，实验 42 过。混合组中的单独 RAW 仍应另列未处理，不能记成技术淘汰。
- 恢复入口：在非输入桌面和互斥下执行 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release --filter FullyQualifiedName~ShootReviewTests`。以影像副本或 `--demo` 重放时始终附原锁选项。组内 `--action swap --id <备选ID>`，提升 `--action promote --id <待定ID>`。历史是本地数据，不是防篡改签名；不要信任来源不明的审阅文件。
- 全量 Release 1280 过、0 败、1 跳（同 S14a）。

### S15b · 逐片前后对照与整组装裱（2026-12-31）

```powershell
$dll = 'tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$sourceArgs = @('--demo')  # 真实副本改 --input，和初选保持相同锁与配对选项
$draft = dotnet $dll shoot @sourceArgs
$gallery = Join-Path $env:TEMP ('proof-'+[guid]::NewGuid().ToString('N'))
$previewArgs = @('shoot-preview') + $sourceArgs + @('--out',$gallery)
$dry = $draft | dotnet $dll @previewArgs | ConvertFrom-Json
$dry  # 核对数量和目标；以下是单独同意写隔离预览，不是导出也不外发
$proof = $draft | dotnet $dll @previewArgs --confirm-write --review $dry.review | ConvertFrom-Json
$proof.results | Format-Table number,origin,risk,newHigh,newLow,redBlueShift,width,height
```

真实副本需选择其同级、全新的本地目录名（1–64 个 ASCII 字母、数字、下划线或连字符）。模型决策草稿用已验证的日志替代 `$draft`；草稿和记录只在本地保留。每张提供 `NN-compare.png`（左原右调）、`NN-frame.png` 及共享 `report.json`。降采样最长边 1024，不冒充原尺寸显影；JPEG+RAW 只对 JPEG 处理。红蓝均差不是色差 ΔE。对每个像素统计新触及上端（任一通道 ≥254）与下端（亮度 <12）的比例。实验性复核线：新增高端 >0.5%、低端 >1%、红蓝均差变化绝对值 >5、平区残差增长 >1 或边缘能量下降 >20% 任一即 `risk:true`。人工核对，不自动判废；不是经实拍校准的场景阈值。组内可统一框和调色强度，不推断光源或人脸。没有选区不修饰。手调保护只保持输入副本像素，不加载正式手调；换入/提升没有模型参数时单列 `rules`，不套原片参数。

- 两项先红；固定 8 张 × 128×96，逐像素比对画内遮挡 0/98,304，手调保护片原色变化 0/12,288，其余 7 张均有变化。强调色触发复核，原色无框指标一致，换框旧授权失效，拒绝覆盖。
- 另用隔离 MSBuild 夹具在非输入桌面串行跑 `LabRecipeProof`。一条 S5 JPEG 的 Schema 1 实际解码与手工显影 23,040 字节一致；另一条合成 PNG 从真实 CLI 报告取得 6/-25/4，映射到真实 `DevelopRenderer` 与 `FrameRenderer` 的 Gallery 白纸、禁元数据及编号模式，344×281 与手工设定渲染逐字节一致，和中性结果不同。夹具只验证映射与引擎，不等于产品接入，也不保证 GDI+ 与正式像素一致。
- 恢复入口：非输入桌面持有 `Local\VestigeReleaseTests`，`dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release --filter FullyQualifiedName~ShootPreviewTests`。预览写入中断可能留未发布 `.lab-*` 暂存目录，核对后处理，不把它当作成片。未测实拍色彩空间、全景极限、实际调色偏好与真人评审。
- 实验 Release 44 过，隔离引擎 2 过，全量 Release 1280 过、0 败、1 跳（同 S14a）。

### S16a · 冻结交付与中断恢复（2026-12-31）

沿用 S15b 的 `$dll`、`$sourceArgs`、`$draft`、`$gallery`。**先逐片查看对照、外框和风险项**；换入/提升的参数可能来自规则。新目录和预览目录必须同级；已有目录绝不自动续写。目录中 `job.json` 是任务归属标记，`NN.jpg` 是降采样分享图，`NN.entry.json` 是本地逐片登记，均不得作为正式成片库或正式导出的证明。仅向他人分享 JPEG，不分享含本地摘要的登记或草稿。

```powershell
$share = Join-Path (Split-Path $gallery) ('share-'+[guid]::NewGuid().ToString('N'))
$sendToDisk = @('shoot-export') + $sourceArgs + @('--preview',$gallery,'--out',$share)
$check = $draft | dotnet $dll @sendToDisk | ConvertFrom-Json
$check | Format-List *   # 应为 dry-run；inspect 列表须人工复核，此时没有成片
# 仅在人工同意交付当前版本后单独执行：
$draft | dotnet $dll @sendToDisk --confirm-write --review $check.review
```

中断后先保留草稿和原目标，不重新生成 `$share`；恢复同一变量和工作目录，**先只读**：

```powershell
$resume = $sendToDisk + @('--resume')
$state = $draft | dotnet $dll @resume | ConvertFrom-Json
$state.rows | Format-Table number,status
$state.status  # complete 就停；只有 dry-run 并人工核对缺项后才执行下一条
# $draft | dotnet $dll @resume --confirm-write --review $state.review
```

- 重算当前计划、PNG、报告和目标 JPEG；任务绑定源、版本、路径与每图内容。要求同环境渲染字节匹配，否则停止。登记前重查源，不覆写、不为未核验文件补登记；未登记图和缺失图分列。已有登记却丢图、夹杂未知文件、标记或图像不匹配须人工排查。每图校验会重复读源，属于保守实验取舍，尚无批量实拍性能结论。异常可留独立 `.lab-*` 临时文件，非自动清理；只在受信隔离目录内使用，不能防御同机恶意竞争写入。
- 先缺故障注入入口，增加测试后又抓到写完图至登记前源变化未拒绝，已加登记前复核。注入第 4 张写后 I/O 异常，磁盘 4 图 3 登记 → 复核未登记 1、缺图 5 → 9 图 9 登记；旧文件摘要与修改时间不变，重复恢复显示 complete。9 张逐个解码 144×142，按顺序核对来源 ID，抽检相机、镜头相关私密标识（厂商、型号、GPS、原始日期、机身序号）无值；重置草稿不删成片。写后取消、替换预览、模板失效、目录与登记冲突均不盲续。只模拟 I/O 故障，未制造真实磁盘耗尽或断电。
- 恢复测试：非输入桌面、`Local\VestigeReleaseTests` 下执行 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release --filter FullyQualifiedName~ShootDeliveryTests`。
- 实验 Release 49 过，全量 Release 1280 过、0 败、1 跳（同 S14a）。

### S16b · 混合组端到端实跑及 A–H 对账（2026-12-31）

恢复：用 S14a 的本机回环夹具，过滤 `FullyQualifiedName~MixedShootFromOneLoopbackRequestToReopenedDelivery`。需可信本地原生客户端；服务只在本机，密钥为固定夹具占位，未调用外部模型。160 个隔离文件（90 个 128×96 合成 JPEG、70 个 RAW 占位）在同一次测试中串起清点、真实客户端对本机 Responses、日志、8 张试调、换片、提升、撤销、重开、重做、9 张重渲染、干跑、交付和再次核对，最后重置草稿。按预先写定的拍摄序号生成替身结果，不从本地评分倒推真值。

|项|本次证据|不能据此宣称|
|---|---|---|
|A|160→100，60 对、30 单 JPEG、10 单 RAW；160/160 源摘要不变|RAW 显影、跨目录自动关联、相机导入均未验|
|B|90 张可评 JPEG 中 88 组；20/21、24/25 两个预设近似对均合并，无额外误并；S13a 另测块大小、反序与最后英雄片|实拍近似率和跨场景重复率未知|
|C|固定回包首次 8/3/24/55 + 未处理 10，后为 9/2/24/55 + 未处理 10；锁与拒绝均在。四类 8/3/24/65 → 9/2/24/65 另在全可解码 S15a 核对|不能把占位 RAW 算技术废片，不能把固定回包说成模型选得好|
|D|只提交 89 条数值（排除 1 拒绝），原生客户端对本机替身一次，审阅后未再调用；最终来源 6 条决策、1 条保护、2 条替换后规则|配置 1 先前 403 未解除，无新授权、不重发、不切配置；视觉、真实预算、实返模型、真实拒绝及服务稳定性未通过|
|E|最终 9 张新增高、低端比例最大均为 0，红蓝均差变化绝对值最大 1.25260，风险标记 0；引擎对照另见 S15b|不能代表 HDR、混合光、肤色和真实图像质感；不是同光线自动匹配或全尺寸正式渲染|
|F|验证序列 20→21，提升 8 号，重做后为 21、1–8；第 1 号输入手调保护，90 号拒绝|未持久化正式手调版本，CLI 尚非审片 UI|
|G|复开交付为 complete；逐个打开 9 个 JPEG 核对 144×142，9 条登记一一对应原 ID，重置后仍在。故障测试见 S16a|无正式库事务、系统掉电或故障磁盘实测|
|H|未执行：需独立实拍留出集、服务许可和真人参与|不能签收一键现场体验、分享满意度、真人盲评或节时比例|

单次开发机测试内计时，扫描 50 ms，原生客户端到替身往返 619 ms，开始至首组 8 张可看 1,332 ms、到交付 1,940 ms、重开复核共 2,047 ms；测试宿主峰值 142,815,232 B，不是全机或子进程独立峰值。计时不含样本生成及构建，非冷启动 SLA。初扫 90 次，之后 13 次 CLI 应用层调用按当前路径各重扫 90 个文件，另有入选片渲染，明显不是用户期望的交互次数；下一步先在离线会话中复用受校验的整组扫描，保持操作前复核和单独写入确认。未做自动联网或本地模型推断。
- 本机原生回环 4 过；实验 Release 49 过，全量 Release 1280 过、0 败、1 跳（同 S14a）。

### S16c · 一次分析完成审阅、看样、交付（2026-12-31）

在独立分支仓库根目录、Windows .NET 10 PowerShell 执行。以下全程离线、合成测试图、默认技术规则，不是模型看图。无须先跑 S13–16b 的分步命令。

```powershell
dotnet build tools/VestigeAiLab/VestigeAiLab.csproj -c Release
$dll='tools/VestigeAiLab/bin/Release/net10.0-windows/VestigeAiLab.dll'
$tag=[guid]::NewGuid().ToString('N')
$gallery=Join-Path $env:TEMP "proof-$tag"
$share=Join-Path $env:TEMP "share-$tag"
$gallery; $share
dotnet $dll shoot-session --demo --out $gallery --share $share
```

- 等 `ready`，在同一个终端逐行输入。`preview` 只预检，核对目录、数量；同意才输入 `write`，手动查看 `$gallery` 的 `collection.png`。白字 PICK 为成片顺序，金字 REVIEW 待定、蓝字 RESERVE 备选（两类合计至多 30，优先同组替代），`#` 后是固定片号，`G` 后是组号。用 `inspect` 返回的成片序号对照 `NN-compare.png`、`NN-frame.png` 和 `report.json` 查看风险。没有自动打开窗口。
- 可选：`swap N` 换入同组备选，`promote N` 在未满时加入其他组待定或备选（N 换为片号，不带 #）。`lighter` 减半、`white`/`dark`/`none` 改框、`original` 去调色和框、`undo`/`redo`、`reset`。改动即作废旧确认，需再 `preview` → `write`，第二版在 `$gallery-02`，不覆盖。错误会退出；`quit` 或输入结束不会替人确认，最多 128 步，仅已写入版本持久化。
- 确认喜欢当前预览后，`export` 只检查；同意交付才输入 `deliver`，再 `quit`。检查 `$share` 的 JPEG 与登记；这是实验分享尺寸（加框前长边至多 1024），非全尺寸、非正式库。中断时按 S16a 使用最新已写入预览目录及原交付目录：`Get-Content -Raw "$gallery/draft.json" | dotnet $dll shoot-export --demo --preview $gallery --out $share --resume`，如有修订先改 `$gallery`。不要跳过缺项核对。
- 用户自己测试副本时将 `--demo` 换成 `--input $dir`，`$dir` 为单层 JPEG/PNG 隔离副本绝对目录，两个新目录都改在 `Split-Path $dir -Parent` 下，名限 1–64 位英数、下划线和短横线，预留修订后缀。仅配对可信时加 `--pair-by-stem`，单 RAW 不显影。重开另选两个新目录，加 `--draft` 和已写入 `draft.json` 或 S14b 决策草稿的绝对路径，沿用原清点、上限、快照及所有锁参数。这里不能调用服务，草稿会逐项重建核对，输入变化则停止。

先测缺接口编译失败，接入后验证：100 张合成 PNG 落盘，两次看样、减半、撤销重做、预检交付和实写 10 张，分析解码保持 100 次；另有 100 次渲染取图（两版各 10+30，导出两次各 10）。每步仍复查源摘要，未做跨进程缓存，不能推导百张实拍耗时。测试另覆盖旧授权、错误片号、输入改变、禁止发送、重开换片。实际 DLL 合成冒烟 `ready → dry-run → preview → dry-run → delivered → closed`，单版 60 次渲染取图；检查了合成联系表与编号文字。非输入桌面、命名互斥：实验 53/53、原生客户端对本机替身 4/4、独立引擎夹具 2/2；正式 Release 1280 过、0 败、1 跳（同 S14a）。S16b 的 D、H 和正式产品阻塞不变。

### S16d · 零精选也能回查（2026-12-31）

- 复用 S16c 的 `shoot-session` 入口，`ready`/修订/关闭带 `counts` 和 `reasons`。普通 `preview` 限量展示；想检查其余时输入 `all`。两者都先返回 `count`（精选数）、`thumbnails`（实际展示图像数）、`all` 和 `reviewOnly`，仍须明确 `write` 才写新目录。全览按精选优先和固定片号展示，每条拍摄记录一个位置，副本数看 `draft.json` 的 `copies`。拒绝和未处理仅标出原因，不放缩略图。`RISK` 表示技术上不推荐，不等于用户拒绝。
- 零精选时 `preview` 自动转全览，`write` 仅保存 `collection.png`、草稿和空结果报告，状态 `review-only`，没有成片预览，`export` 报 `empty-selection`，不创建交付目录。非会话 `shoot-preview` 仍拒绝空集。
- 想找回一张 `RISK`，输入 `rescue N`（N 为 # 后片号），只允许技术风险、同组无精选且额度未满；所用建议标为本地规则或已有编辑保护，并非外部模型调过这张。可撤销、重做。需再次看样确认方可交付。`REJECTED`、未处理不可找回；不能将 `promote` 用作绕过。
- 先红：新增 2 项均失败，原 53 过；修复后非输入桌面互斥实验 Release 55/55、全量 1280 过、0 败、1 跳（同 S14a）。黑白 PNG 与单 RAW 占位分别为技术风险、用户拒绝、未处理，仅 1 张展示，后两格无图像且均拒绝找回。百张全落选固定回包从末位找回 #100，撤销重做 1→0→1，两版均 100 张可看，未交付。未调用模型。

### S16e · 混合光漏报、极端画幅与实验交接（2026-12-31）

**测试先行。** `ShootChartTests` 首轮 2 过、1 败：两块等面积冷暖色，饱和度 +20 后左右的红蓝差各变化 +16、−16，全图有符号均值恰好为 0，原先未提示。保留有符号统计，再计算逐像素红蓝差变化的绝对值均值；超过 5 个 8 位码值时在 `report.json` 写 `redBlueDriftWarning`、标 `risk`，放进 `inspect`。这不是 ΔE、肤色判断或自动白平衡，不修改实际输出像素。高饱和创作可能误报，小面积变化可能漏报。旧报告若因新警告与复算不符，不跳过校验；保留旧文件，用原版本核对未完成交付，或另建目录重新看样，不能混用。

|固定离线输入|结果|
|---|---|
|冷暖对分板|有符号偏移 0，绝对均值 16，新警告命中，新增高低端均 0|
|三块中性纹理板（中心 96、120、144）|本机规则后组内平均亮度极差 48→40.5；红蓝差变化和新增高低端均 0；最大噪声代理增量 0，最小边缘比 0.875（门槛 0.8）。不等于能识别同一光源|
|暖亮与暗部对分板|+0.60 EV 无保护新增高端占 50%，保护 60 后为 0；−0.60 EV 新增低端占 50%；两个越线样本均标风险。只测明暗边界，不代替夜景/日落实拍|
|64×1024 与 1024×64，白/暗框各一|262,144 个画内像素无覆盖，四张都有编号墨迹，画外墨迹触纸边或侵入照片区域为 0；非字体可读性或全尺寸验收|

**最终复测**：Windows 非输入桌面，`Local\VestigeReleaseTests` 互斥，定向 `dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release --filter FullyQualifiedName~ShootChartTests` 4/4（已包括在实验 59/59 内）。按 S16c 实际 DLL 冒烟，预检、看样、交付 10 张、关闭；S14a 原生客户端对本机 HTTP 替身 4/4；S15b 独立正式引擎夹具 2/2；`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 过、0 败、1 跳（`ReparseFileAndAncestorAreRejectedWithoutNativeCalls`）。本次混合组从启动到复核 2911 ms，其中原生客户端到本机替身 1507 ms，最终 9 张风险 0，非真实服务耗时。未改产品、正式测试或版本，未重新访问实拍或服务。

**从这里接手**：先 `git status -sb`，核对独立分支及本节，再运行 S16c 的 `shoot-session --demo` 命令。停在 `ready` 不会写出图片。按 S16b 矩阵，A/B/C 已有隔离清点、分组、人工锁证据；S16d 补零精选复查；E/F 有标板、手调保护和可重开草稿；G 为实验 JPEG 及逐片登记恢复。三道门仍不能签收：

1. D：先由服务方核实配置 1 对 `gpt-6.1-sol` 的 Responses 权限（S12e 双片数值 403），明确用量上限及本次范围。**不重发、不换配置**。若取得新授权，按 S14b 仅做预演，核准具体数值包后方可单次派发；有效草稿用 `--draft $journal` 交给 S16c。视觉授权和合成识图能力测试另列，当前百张路径不发送图片，也不能判断瞬间/主体。
2. 正式产品：需主线另授权接导入和历史、原作定位、真实 RAW、手调增量、全尺寸渲染和成片库事务。离线引擎对照不能替代 UI、相机、磁盘写满与断电验证。实验 V2 不能当 S5 的单张配方直接导入。
3. H：仅在获准的独立实拍留出组、服务模式通过 D、正式体验可用后，按 S12C 的盲评协议安排至少 3 位试用者；保留分母、漏片、误并、主动和等待时间。现无真实满意度、节时比例或视觉质量结论。父项保持未验收。

### S16f 计划 · G 从隔离交付回到原作（2026-12-31）

核对 `ce18a3c`：`shoot-export` 已登记成片序号、ID 与任务，但 `recipe` 只接旧单批计划。S15b 外置夹具直接构造设置，不能证明百张旅程能交接给使用者。限定一张已交付的成片：先测试拒绝旧草稿或缺登记、重复来源、手调、错误序号和覆写，再复用 G 的只读复算及 S5 的 Schema 1 编码器。默认回显输入内容摘要和三参数，不列本机路径；确认绑定精确交付、序号、快照和全新输出。只针对唯一 JPEG/PNG 显影源；同名配对亦仅交 JPEG。外置夹具必须经真实 Decode 和 Renderer 与人工结果核对。仅计划，尚未运行新增测试。D/H 与正式接入阻塞不变。

### S16f · 已交付组图中选一张继续调色（2026-12-31）

前置：在 S16c 用 `--input $dir` 的隔离副本完成看样和交付。`--demo` 没有源文件，不能交接。沿用同一 `$dll`、`$dir`、已确认的 `$gallery`（有修订时指向实际交付版，如 `-02`）和已完成的 `$share`。下面以交付 `01.jpg` 为例，`--number` 是成片顺序，不是联系表的 # 片号。全程本地，另选新目标，不会重新发请求。

```powershell
$base=@('--input',$dir) # 原用过 --pair-by-stem、数量、必留、拒绝、手调等参数时，须在此原样追加
$dest=Join-Path (Split-Path $dir -Parent) ('continue-'+[guid]::NewGuid().ToString('N')+'.vestige-edit')
$draft=Get-Content -LiteralPath (Join-Path $gallery 'draft.json') -Raw -Encoding utf8
$handoff=@('shoot-recipe')+$base+@('--preview',$gallery,'--share',$share,'--number','1','--out',$dest)
$check=$draft | dotnet $dll @handoff | ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or $check.status -ne 'dry-run'){throw '停止：交付或草稿未通过核对'}
$match=@(Get-ChildItem -LiteralPath $dir -File | Where-Object {
  $_.Extension -in '.jpg','.jpeg','.png' -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
} | Where-Object {(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash -eq $check.sourceSha256})
if($match.Count -ne 1){throw '停止：无法唯一定位源副本'}
$match[0].FullName; $dest; $check | Format-List *
```

在本机核对原作副本、画面、风险、三值和目标路径，不分享路径或摘要。配对时 `id` 不等于 JPEG 内容摘要。**载入会替换整套设置**。仅在同意创建配方后，单独执行：

```powershell
$draft | dotnet $dll @handoff --confirm-recipe --review $check.review
if($LASTEXITCODE -ne 0){throw '停止：不要导入，先核查错误'}
```

- 只交接曝光、高光（保护值取负）、饱和度。文件为标准 Schema 1；局部柔化和装裱不迁移。按 S5 的手动导入步骤，在 Vestige 仅选上面唯一的 JPEG/PNG 副本，不选配对 RAW、成片或预览。进入「调色」先「另存配方…」备份，再「载入配方…」选择 `$dest`。若设置改变可立即在调色窗口 `Ctrl+Z`；相同则不要盲撤，后续可载入备份。不是自动操作 UI，不保证 GDI+ 与正式显影像素一致。
- `delivery-incomplete` 回 S16a 先核实缺项，不会自动补登记。`mismatch`/`stale` 停止，复核源、草稿、预览和交付，勿混用修订版；`locked-edit`/`ambiguous` 不交接，不移除保护绕过；`selection` 核对交付顺序；`exists`/`review-required` 选新目标从预检重来。确认前重算整组并检查所有登记，发布前再验源，不覆盖。
- 测试先红：`ShootRecipeTests` 四项均报 `command`，接入后 4/4。覆盖序号、减半、错误确认、已有文件、缺失/篡改登记、过期、不同 ID 下相同 JPEG 和手调锁。独立正式引擎夹具 3/3：100 张合成 JPEG 实际走到交付 02，`DevelopRecipe.Decode` 读回 9/−13/2，`DevelopRenderer` 与人工设置逐字节相同（23,040 B），与中性结果不同。原生客户端接本机 HTTP 替身 4/4：160 混合文件交付 03 对应第 02 对的 JPEG，配方 12/−30/4，仍只有一次替身请求，源 160/160 未变。以上不是实拍、真实服务或 UI 验收。
- 非输入桌面、`Local\VestigeReleaseTests` 互斥串行。`dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release` 63 过、0 败、0 跳（含定向 4 项）；`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 过、0 败、1 跳（同 S16e）。恢复从 S16c 或本节预检开始，D、正式接入、H 仍按 S16e 分开解除阻塞。

### S16g 计划 · F 单片锁定与满额取舍（2026-12-31）

`03e4b35` 的必留和已有手调不等于审阅中锁定。`ShootHistory` 仅有整组强度和模板；满额时只允许同组换片，无法撤下一张再加入其他组。先用固定回包和离线会话测试：锁定当前精选的调色与模板，后续整组操作跳过它，禁止换出或撤下；解除后回到当前整组设置，不解除原人工保护。撤下仅退到备选，不删图；撤销、重开重做、满额替换、旧确认失效、真实交付像素和草稿篡改均要复核。锁定不固定交付序号，不修改旧版草稿序列化，不发请求。D、正式接入、H 仍未解除。

### S16g · 整组改动时保留一张，满额时撤下一张（2026-12-31）

沿用 S16c，在 `ready` 返回的 `picks` 中选一个固定片号 N（联系表 `#` 后的数字，**不是**成片序号）。在同一会话输入 `pin N`，再用 `lighter`、`original`、`white`、`dark` 或 `none` 调整其他照片。`pinned` 和联系表 `PIN` 标明锁定的精选。`unpin N` 立即跟随当前整组强度和模板；不是解除已有手调或必留保护。锁不固定顺序，前片撤下后序号、框内编号可能变化。`reset` 回初选、清除本轮审阅锁，仍受原人工锁约束；可 `undo`。单次命令对应 `shoot-review --action pin|unpin|drop --id` 加完整 ID，按 S15a 传草稿与原参数。

满 10 张时先 `drop N` 把可撤下的精选放回备选，再 `promote M` 加入其他组。不会删除或变更源评级。锁定、必留、已有手调不能换出或撤下；已拒绝仍不可加回。更新后按 `preview` → 核对 → `write` 再看新目录，确认交付仍须 `export` → `deliver`。每次修订使先前确认失效；错误会结束会话，已存版本用 S16c `--draft` 恢复。

- 首次修正测试 API 编译错误后，新增 3 项均因缺动作而失败。实现后从 PNG 重编码比 JPEG 在偏移 21 出现差异，改为直接比较两个独立目录的实际交付文件，不用重编码推测成片。100 张固定回包，减半暗框后锁首张、关闭重开、全组回原样、解锁再撤销：第一张前后报告行及两个交付 JPEG 逐字节相同，第三张已改变；重做后第一张无框、曝光归零。篡改锁强度拒绝；满额 10→9→10 并撤销重做，逐片核对顺序与退回备选，仍有 100 条记录。无锁时省略 `pins`，旧草稿继续可用。
- 非输入桌面及 `Local\VestigeReleaseTests` 互斥。`dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release` 66 过、0 败、0 跳（含 `ShootSessionTests` 新增 3 项）；独立正式引擎夹具 3/3；本机 HTTP 替身 4/4；`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 过、0 败、1 跳（同 S16e）。未访问外部模型或实拍，未接正式产品。D 的本机成功回环不证明真实客户端在拒绝、限流或断流时不会重发。

### S16h 计划 · D 在原生客户端边界核实失败（2026-12-31）

`6e652fe` 配置了两项重试上限为 0，原生 HTTP 回环只走成功路径，未证明拒绝、限流和中途断流后没有第二次请求。将已安装客户端指向独立本机监听器，只给固定替身凭据和百张合成统计。逐项核对预检无请求、确认后准确一次、非成功与截断 SSE 不产生可用草稿、错误不回显正文、原日志禁止重发，补取消后合法迟到回包。对原生客户端能否明确区分 403、429 和断流按实测记录，无法判清不猜测。外部授权、正式工程、H 不变。

### S16h · 百张请求失败时不重发、不采纳半份回复（2026-12-31）

- 新增原生失败回环先测 7 项中 5 过、2 败：百张合成统计的命令行客户端回显耗尽原来仅保留的前 16,385 字符，403 和 429 都成了 `codex-failed`。改为仅对标准错误保留等长末尾，403 恢复，429 仍失败；对本机版本的明确 `429 Too Many Requests` 补充判别。数字、含糊文字不作状态码，正式错误仅显示白名单短码，不记录诊断正文。标准输出仍拒绝超过 16,384 字符。该判断依赖客户端诊断文本，不是服务签名；版本、语言或过长错误正文变化仍可能返回通用错误。
- 原生客户端 + 仅本机监听 + 固定替身凭据。三项均预检 0 次，确认后各收到 1 次 `POST /v1/responses`，核对百张合成输入、模型字符串、原生标记，返回 `Connection: close`，检查至客户端退出无第二条连接。403 → `http-403`，429 → `http-429`，200 返回结构合法的整组结果项但在完成事件前截断 → `codex-failed`。三项均保留零字节登记、同日志再派发被拒，勿删日志重试。另用不理会取消的客户端替身返回完整合法回包，取消仍优先，0 字节、1 次且重放拒绝。不能从上述本机观察推断外部网关重试、实际计费或实返模型。
- 非输入桌面、`Local\VestigeReleaseTests` 下按 S14a 原生回环命令跑两次，均为 7/7；故障项过滤 `FullyQualifiedName~NativeFailureNeverReplaysOrCommitsPartialDecision`。`dotnet test tools/VestigeAiLab/Tests/Lab.Tests.csproj -c Release` 68 过、0 败、0 跳；`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release` 1280 过、0 败、1 跳（同 S16e）。本次无真实请求、未读取用户配置或照片；正式引擎夹具上次为 S16g 3/3。

**交接与解除条件**：按 S16b 的 A–H 对账，F 追加 S16g、G 追加 S16f、D 只补本机失败证据。离线恢复先 `git status -sb`，再按 S16c 合成会话或 S16g 试用。真实 D 仍只有 S12e 的配置 1 双片特征 403；先由服务方核实该配置对 `gpt-6.1-sol` 的 Responses 权限，再明确本次可发的数据范围和预算，才可按 S14b 预检并在单独获准后单次发送。旧双片授权不适用于百张或视觉。正式导入、手调历史、RAW 显影与全尺寸成片库仍需另行放行，H 需要独立留出组、试用者及评审，不可用同一批合成图或更多替身调用代验。
