# Vestige 可靠性、长任务体验与自动调色实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 关闭当前备份迁移、长任务体验、批量可靠性和 RAW 验收缺口，并以可解释的基础校正为第一阶段实现 Lightroom 风格自动调色。

**Architecture:** 先建立数据迁移和统一任务基础设施，再让备份/恢复、导入、RAW 解码、批量调色和装裱复用这些基础设施。自动调色先保持纯算法、可解释、可撤销，不引入模型依赖；在真实 RAW 验收集和人工评测完成后，再决定是否增加场景识别模型。

**Tech Stack:** Windows / WPF / .NET 10 / C# / SQLite / LibRaw / MSTest / GitHub Issues。

## Global Constraints

- 原片只读；任何自动调色、导出、回收或迁移都不能静默修改原片。
- 备份恢复必须具备完整性校验、恢复前安全备份和失败回滚。
- 调色历史匹配必须优先保证不误配，不能仅凭相同内容摘要在多个候选之间猜测。
- 长任务取消后必须保留已完成结果，并明确区分失败、跳过和未处理项目。
- RAW 处理要保留无解码、取消、损坏文件和超限文件的安全边界。
- 新能力必须有自动化测试；真实 RAW 与干净 Windows 验收要有可复测记录。
- 自动调色不是 Lightroom 的逐像素复制，不依赖 Adobe 私有实现；第一阶段必须有无模型回退路径。

## Issue 分组和依赖关系

### 数据安全与备份

- #22 移动文件后的调色历史安全迁移
- #23 备份/恢复阶段进度、取消和安全清理
- #24 恢复逐类统计和跨设备路径诊断
- #25 备份期间写入锁和多数据库一致性

建议顺序：#22 → #25 → #23 → #24。#23 和 #24 共享备份任务结果模型，可以在同一个备份恢复迭代中完成。

### 长任务基础设施

- #26 统一导入、解码、调色和装裱的长任务模型
- #27 持久化批量任务并支持重启后继续
- #28 节流 RAW 解码进度回调

建议顺序：#26 → #28 → #27。#27 依赖统一任务摘要和每项结果状态。

### 验收与产品边界

- #29 多品牌真实 RAW 兼容性与性能验收矩阵
- #30 干净 Windows、低磁盘空间和异常恢复验收
- #31 RAW-only 和非 JPEG 的明确淘汰回收流程

#29/#30 是发布验证轨道，可以在核心功能完成后并行；#31 是独立文件安全功能，不能因为 #29/#30 延后而改变现有 JPEG 回收保护。

### 自动调色

- #32 研究并实现 Lightroom 风格自动基础调色
- 与现有 #8“按 Lightroom Classic 修改照片工作区逐项对齐调色”关联，但不替代 #8。
- #32 的样本集可复用 #29 的真实 RAW 验收资源，但自动调色算法的第一版不能等待完整多品牌样本才开始。

---

## Task 1: 建立移动文件调色历史的安全迁移规则（#22）

**Files:**
- Modify: `src/Vestige/Library/DevelopArchive.cs`
- Modify: `src/Vestige/DevelopWindow.Archive.cs`
- Modify: `src/Vestige/DevelopWindow.xaml` 或新增迁移提示控件
- Test: `tests/Vestige.Tests/DevelopArchiveTests.cs`
- Test: 新增调色历史迁移交互测试（沿用现有 WPF STA 测试模式）
- Modify: `docs/使用手册.md`
- Modify: `docs/wiki/备份与迁移.md`

**Implementation:**
- 保留完整路径 + 摘要的精确读取作为第一优先级。
- 新增只读候选查询接口：按摘要查找历史，返回原路径、摘要、revision 和候选数量，不直接改变数据库。
- 只有唯一候选才显示“可迁移”；多个候选、摘要缺失、内容变化和旧记录显示不可迁移原因。
- 用户确认后，在事务中把历史身份迁移到当前路径；保留原条目或记录回退信息，避免确认后不可恢复。
- 更新 `HistoryRequiresExactPathAndContentDigest` 测试为精确匹配、唯一迁移、多候选拒绝和内容变化拒绝四组测试。
- 修正文档中“会自动迁移”的描述，明确迁移需要用户确认。

**Verification:**
- 运行 `dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --filter FullyQualifiedName~DevelopArchive`。
- 验证移动后唯一摘要可以迁移，两个相同摘要候选不会猜测。
- 验证迁移后重启仍可读取，原片和备份数据不被修改。

**Commit:** `Fix safe develop history migration after file moves`

## Task 2: 统一数据读写锁并保证备份快照一致性（#25）

**Files:**
- Create: `src/Vestige/Library/VestigeDataLock.cs`
- Modify: `src/Vestige/Library/ReviewStore.cs`
- Modify: `src/Vestige/Library/DevelopArchive.cs`
- Modify: `src/Vestige/Library/ProcessedLibrary.cs`
- Modify: `src/Vestige/Library/VestigeBackup.cs`
- Modify: `src/Vestige/MainWindow.xaml.cs` 及数据写入入口
- Test: 新增并发备份/写入测试

**Implementation:**
- 提供进程内读写锁；写入、备份、恢复和数据库迁移统一使用它。
- 备份开始时阻止新的写入并等待已有写入完成。
- 对外部占用、其他实例或无法取得锁的情况给出可理解错误。
- 为备份清单增加会话 ID 和一致性时间戳；如果无法跨 SQLite 文件建立事务，明确记录“应用级一致性快照”。
- 不把锁逻辑散落在 UI 中，数据层必须能独立测试。

**Verification:**
- 并发启动写入和备份，确认备份不出现半条记录或跨库无提示混合状态。
- 恢复备份后运行 SQLite integrity check 和既有备份测试。

**Commit:** `Serialize Vestige data snapshots and writes`

## Task 3: 抽取统一长任务进度和结果摘要模型（#26）

**Files:**
- Create: `src/Vestige/Library/TaskProgress.cs`
- Create: `src/Vestige/Library/TaskSummary.cs`
- Modify: `src/Vestige/Library/PhotoBatch.cs`
- Modify: `src/Vestige/Library/CardImportCopy.cs`
- Modify: `src/Vestige/DevelopBatchWindow.xaml.cs`
- Modify: `src/Vestige/FrameWindow.xaml.cs`
- Modify: `src/Vestige/CardImportWindow.xaml.cs`
- Modify: 对应 XAML 的进度和摘要区域
- Test: `tests/Vestige.Tests/PhotoBatchTests.cs`、`CardImport*Tests.cs` 及新增模型测试

**Implementation:**
- 定义阶段、当前文件、总数、已完成、成功、跳过、冲突、失败、未处理、取消状态和输出目录字段。
- 让照片级任务和字节级导入任务都能报告自己的细粒度进度，但共享同一摘要契约。
- 统一取消等待、失败清单、重试入口和输出目录提示。
- 不在第一版重构所有业务算法，只替换状态传递和 UI 组装方式。

**Verification:**
- 导入、批量调色、批量装裱和 RAW 批量导出都显示统一字段。
- 取消后已完成和未处理数量一致，既有回归测试全部通过。

**Commit:** `Unify long-running task progress and summaries`

## Task 4: 增加 RAW 进度节流和取消优先级（#28）

**Files:**
- Modify: `src/Vestige/Imaging/RawDevelopDecoder.cs`
- Modify: RAW 批量导出/预览的进度接收代码
- Test: 新增进度节流和取消响应测试

**Implementation:**
- 在解码层提供可测试的进度采样器，阶段变化立即发送，阶段内最多约 100ms 发送一次。
- 只保留最近一次未消费的 UI 更新，避免 Dispatcher 队列无限增长。
- 取消后丢弃过期更新，最终状态只能是“已取消/失败/完成”，不能被旧进度覆盖。

**Verification:**
- 使用长时间或模拟高频回调验证 UI 更新次数受限。
- 验证取消令牌能在合理时间内终止解码和导出。

**Commit:** `Throttle RAW progress updates and prioritize cancellation`

## Task 5: 为备份/恢复接入进度、取消和逐类统计（#23、#24）

**Files:**
- Modify: `src/Vestige/Library/VestigeBackup.cs`
- Modify: `src/Vestige/MainWindow.ReviewBackup.cs`
- Modify: `src/Vestige/MainWindow.xaml`
- Create or modify: 备份恢复进度对话框/控件
- Test: `tests/Vestige.Tests/VestigeBackupTests.cs`
- Modify: `docs/wiki/备份与迁移.md`

**Implementation:**
- 将 `Create`、`Inspect`、`Restore` 扩展为接收 `CancellationToken` 和统一进度回调。
- 返回 `BackupRestoreSummary`，包含审片、调色、成片索引、预设和设置的新增/冲突/跳过/失败统计。
- 备份和恢复分别显示阶段、组件、记录数和取消状态。
- 恢复前检测 Photoshop 路径和成片根目录，标明存在、缺失、保留本机或采用备份。
- 取消和异常复用安全临时目录及已有回滚机制，保证不会把半成品作为正式数据。

**Verification:**
- 添加导出取消、恢复取消、恢复失败回滚和逐类统计测试。
- 在合并和覆盖模式下分别核对摘要。
- 验证跨电脑路径缺失只产生警告，不破坏当前可用设置。

**Commit:** `Add cancellable backup progress and restore summaries`

## Task 6: 持久化批量任务并支持重启后续做（#27）

**Files:**
- Create: `src/Vestige/Library/PhotoTaskStore.cs`
- Modify: `src/Vestige/DevelopBatchWindow.xaml.cs`
- Modify: `src/Vestige/FrameWindow.xaml.cs`
- Modify: `src/Vestige/MainWindow.xaml.cs` 或启动恢复提示入口
- Test: 新增 `PhotoTaskStoreTests.cs` 和窗口恢复测试
- Modify: `docs/使用手册.md`

**Implementation:**
- 使用原子 JSON 或 SQLite 任务记录保存输入路径、摘要、目标目录、输出格式、设置版本和每项结果。
- 每完成一项就更新任务记录；不能等整个批次结束才写入。
- 启动时扫描未完成任务，允许继续、查看详情或放弃。
- 继续前重新验证源身份和目标冲突，旧结果不直接覆盖新文件。
- 定义任务记录损坏和版本升级策略。
- 当前已接入启动/菜单恢复、逐项快照、源 SHA-256 核对和输出目标预留；恢复会把已落盘的预留输出登记为成功，并沿用同一目标路径，避免中断后生成重复成片。外部目标冲突仍只报错、不覆盖。

**Verification:**
- 关闭窗口、强制中断和重启后恢复任务。
- 验证已完成项不重复处理，源文件变化和目标冲突可见。

**Commit:** `Persist resumable photo batch tasks`

## Task 7: 完成移动/回收边界与非 JPEG 回收（#31）

**Files:**
- Modify: `src/Vestige/Library/RejectedReviewOperation.cs`
- Modify: 回收确认窗口和结果窗口
- Modify: `src/Vestige/MainWindow.xaml.cs`
- Test: `tests/Vestige.Tests/RejectedReviewOperationTests.cs` 或现有回收测试
- Modify: `docs/使用手册.md`

**Implementation:**
- 把可回收项按 JPEG/RAW 关联组、RAW-only 和其他受支持非 JPEG 分组。
- 执行前重新核对文件存在性、摘要、审片决定和 JPEG/RAW 关联。
- 使用同一 Windows 回收站适配，不允许失败回退为永久删除。
- 对关联不明确、文件变化或当前版本不支持的格式显示跳过原因，不隐藏决定。

**Verification:**
- 覆盖 RAW-only、非 JPEG、关联歧义、文件变化、回收失败和取消。
- 现有约 1 TB 文件保留和 JPEG 组保护测试继续通过。

**Commit:** `Add explicit non-JPEG recycle workflow`

## Task 8: 建立真实 RAW 和干净 Windows 验收基线（#29、#30）

**Files:**
- Create: `docs/验收/真实RAW验收矩阵.md`
- Create: `docs/验收/干净Windows与异常恢复验收.md`
- Modify: `tools/` 下的打包/验收脚本
- Modify: `.github/workflows/windows.yml`（只增加可自动化的检查）
- Modify: `TODO.md`、发布说明和使用手册

**Implementation:**
- 固定合法可分发的多品牌 RAW 样本清单和 hash；无法入库的样本记录获取方式和脱敏信息。
- 记录缩略图、预览、100%、自动调色、导出和装裱的耗时、峰值内存、结果和失败原因。
- 建立干净 Windows、低磁盘、无权限、中文/空格/长路径、升级和中断恢复的逐步验收表。
- 自动化脚本负责包 hash、依赖检查、启动、SQLite 和基础 RAW smoke；主观画质由人工记录。

**Verification:**
- 至少完成一轮多品牌真实样本和一轮干净 Windows 验收。
- 发布说明明确支持范围、已知限制和测试环境。

**Commit:** `Document real RAW and clean Windows acceptance baselines`

## Task 9: 设计并实现 Lightroom 风格自动基础调色 MVP（#32）

**Files:**
- Modify: `src/Vestige/Imaging/DevelopAuto.cs`
- Modify: `src/Vestige/Imaging/DevelopHistogram.cs`（如需拆分统计特征）
- Modify: `src/Vestige/DevelopWindow.Color.cs`
- Modify: `src/Vestige/DevelopWindow.xaml`
- Test: `tests/Vestige.Tests/DevelopAssistantTests.cs`
- Test: 新增 JPEG/RAW 自动调色样本回归测试
- Create: `docs/自动调色评测.md`
- Modify: `docs/使用手册.md`

**Implementation:**

### 9.1 先固定目标和测量
- 把 Auto 定位为全局基础校正建议，不承诺主体识别或风格复制。
- 建立正常曝光、逆光、夜景、肤色、雾景、高饱和、低对比和黑白样本。
- 对 JPEG 和 RAW 分别记录参数变化、亮度/通道剪裁率、耗时和峰值内存。
- 采用人工盲评 + 参数/剪裁指标，不以 Lightroom 结果逐像素一致作为标准。

### 9.2 实现纯算法 MVP
- 使用亮度分位数、中间调、通道峰值、动态范围和色度分布计算参数。
- 曝光以中间调为目标，同时受高光 headroom 限制。
- 高光/阴影以分位数和通道剪裁率为依据；不能只把直方图两端填满。
- 白场/黑场使用受保护阈值，给雾景、夜景和低调人像保留空间。
- 对比度和饱和度采用保守范围；自然饱和度优先于全局饱和度。
- 自动白平衡继续独立，不在第一版与 Auto 绑定。

### 9.3 接入编辑事务和解释 UI
- Auto 一次写入一个可撤销编辑事务，重复执行不叠加旧 Auto。
- 显示自动调整改变的参数和“重置/撤销”入口。
- 批量 Auto 复用 #26 的进度和结果摘要。
- 保证 Auto 只更新编辑记录，不写回原片。

### 9.4 第二阶段再评估模型
- 只有纯算法 MVP 在样本集和盲评中达到可接受结果后，才评估场景识别或 ONNX 模型。
- 任何模型必须提供无模型回退路径、版本号和可复现结果。

**Verification:**
- 自动化验证重复 Auto 稳定、可撤销、原文件 hash 不变、JPEG/RAW 路径一致。
- 样本回归验证高光和阴影剪裁率没有恶化到不可接受范围。
- 批量 Auto 的成功、失败、跳过和取消与统一任务模型一致。

**Commit:** `Improve explainable automatic tone adjustment`

## Task 10: 统一文档、Issue 状态和发布验收

**Files:**
- Modify: `TODO.md`
- Modify: `README.md`
- Modify: `docs/使用手册.md`
- Modify: `docs/wiki/备份与迁移.md`
- Modify: `docs/releases/*.md`
- Test/Tool: `tools/check-release-docs.py`

**Implementation:**
- 每个 Issue 完成后在验收记录中写明代码、测试和已知限制。
- 修正“自动迁移”“备份一致性”“继续未完成”和自动调色支持范围的描述。
- 明确哪些能力是预览版、哪些是正式版前置条件。
- 发布前运行完整构建、测试、`git diff --check`、发布文档检查和包验收。

**Commit:** `Align documentation with reliability and auto-adjustment behavior`

---

## 建议执行批次

### 批次 A：数据安全

1. Task 1 / #22
2. Task 2 / #25
3. Task 5 / #23 + #24

完成标准：移动历史迁移有明确确认；备份可取消、可回滚、有统计；并发写入有一致性规则。

### 批次 B：长任务基础设施

1. Task 3 / #26
2. Task 4 / #28
3. Task 6 / #27

完成标准：导入、RAW、调色和装裱采用同一任务契约，且批量任务可在重启后继续。

### 批次 C：文件安全和发布验证

1. Task 7 / #31
2. Task 8 / #29 + #30

完成标准：非 JPEG 回收边界清楚；多品牌 RAW 和干净 Windows 结果可复测并写入发布文档。

### 批次 D：自动调色

1. 复用 Task 8 的样本和性能记录。
2. Task 9 / #32 先做纯算法 MVP。
3. 根据盲评决定是否进入场景策略或模型研究，不默认增加 ML 依赖。

完成标准：自动调色可解释、可撤销、稳定、不修改原片，并有 JPEG/RAW 分别验证的结果。

### 批次 E：收尾

1. Task 10
2. 完整构建和测试。
3. 创建/更新发布验收记录。
4. 将完成的 Issue 逐项关闭，未完成限制保留在 Issue 和文档中。

## 全量验证命令

```powershell
dotnet build src/Vestige/Vestige.csproj --configuration Release
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
git diff --check
python tools/check-release-docs.py
```

## 风险控制

- #22 迁移优先采用“用户确认 + 唯一候选”，不做静默自动迁移。
- #23/#25 任何取消和锁失败都不能破坏现有数据，宁可不完成备份。
- #27 任务记录必须以内容摘要复核，不能只相信路径。
- #29/#30 真实验收记录要区分“程序能处理”和“画质主观可接受”。
- #32 不以“像 Lightroom”作为模糊目标，必须有自己的样本、指标和人工评价；模型引入放在 MVP 之后。
