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
