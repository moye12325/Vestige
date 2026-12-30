# T12 AI Lab 验收｜未发布

2026-12-31，按[独立方案](../superpowers/plans/2026-12-31-t12-ai-lab.md)执行。S1：git status -sb、log -3、worktree list、branch、顶层目录核对为空净独立 codex/t12-ai-lab，初始 f562a6b；SDK 10.0.405。读过现有工作流、调色 A11、人像与发布边界。文档阶段无代码测试、实拍或服务调用。

S2：对照 10 款工具、一篇论文、两个服务契约及 QuickPrintWorkflowTests → Develop → Frame 的实现。原型与产品的边界、未知项、协议提案见方案。已核对本地源码链接；无代码测试、无服务调用，未验第三方实机与费用。

## S3a · 2026-12-31 原型首次回归

先建测试与空工程，首次构建缺入口 CS5001（不是测试通过）；补实现后基础 6 项通过，再加量化与反例。`dotnet test tools/VestigeAiLab/Tests -c Release --no-restore --logger "console;verbosity=detailed"` 11 通过、0 失败、0 跳过。两个 vendor 走真实序列化和解析、注入 HttpMessageHandler，假密钥仅内存；不请求真实服务。合成、取消、重复、只读与敏感数据检查通过，尚待全量与会话工具闭环。

## S3b · 2026-12-31 原型门槛

新增两项先红（11 通过、2 失败：Agent 决策未接入、发布前变更未拦截），再实现快照绑定和发布前重读。`dotnet test tools/VestigeAiLab/Tests -c Release --no-restore` 最终 **13 通过、0 失败、0 跳过**。覆盖授权前零请求、两种请求体/认证头与模拟响应到实际位图、401/429/503、异常正文与超时、缺密钥、未知端点、恶意 JPEG 注释/XMP/文件名、过大/异常/重复/未知字段与越界、重复组、输入变更、输出已存在、取消不发布和原计划恢复。限量合成、未实测网络超时或平台可用性。

`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release`：**1280 通过、0 失败、1 跳过**（ReparseFileAndAncestorAreRejectedWithoutNativeCalls），进程退出 0，约 66 秒。持 `Local\VestigeReleaseTests`，CreateDesktop 新建非输入桌面，启动器核验线程桌面与输入桌面不同后启动命令并继承，未切换桌面；未另取到 testhost 的线程桌面名。隔离 TEMP/TMP，测试程序集 TestDataIsolation 重定向成片库和任务目录，清空可选实拍与性能环境开关；限制处理器计数 2，未做 NuGet 漏洞审计。无正式代码变更。
