# Vestige · Preview.12 之后的开发与验收计划

> 2026-12-31 · 以 [Preview.12](../../releases/v0.1.0-preview.12.md) 的代码 `6c181ce` 为比较基线。[发布核验](../../验收/发布与开发版文档核对.md#preview12-公开发布核验)回答“发布了什么”，[TODO](../../../TODO.md)是唯一进度表。本文细化[原路线图](2026-12-22-preview8-to-v02-roadmap.md#快速出片执行顺序)，不预定版本号和发布日期。执行时按 `executing-plans` 逐项验证，未要求并行时串行处理。

**目标：从相机到成片，拍完就能分享。** 用户能导入照片、快速筛选、一键出图、可选装裱、保存并找到正确成片。不需要先理解位深和中间文件，也能保留精修、无损留存和外部软件交接的选择。

**架构：** 维持 .NET 10 / WPF / SQLite / LibRaw。窗口负责操作和反馈，`Library` 负责身份、清单和记录，`Imaging` 负责显影与输出。正式任务仍用 JSON 快照，逐项存储实验只用隔离 SQLite。先证明失败后能安全续做，再谈缩小写入量或省去中间文件。

## 从一张照片看项目现状

| 用户动作 | 已有基础与代码入口 | 下一处值得解决的问题 |
| --- | --- | --- |
| 导入与筛选 | [导卡清单](../../../src/Vestige/Library/CardImportPlan.cs)、[审片决定](../../../src/Vestige/Library/ReviewStore.cs)、[排序](../../../src/Vestige/Library/ReviewSort.cs)；配对、保留、撤销与并排对比 | [开发版修正](../../验收/拍摄后操作走查.md#raw-开关与辅助输入)已覆盖两处 RAW 开关；外部读屏待验。千张实拍连续性未验。 |
| 显影与调色 | [RAW 解码](../../../src/Vestige/Imaging/RawDevelopDecoder.cs)、[自动调整](../../../src/Vestige/Imaging/DevelopAuto.cs)、[渲染](../../../src/Vestige/Imaging/DevelopRenderer.cs)；可撤销、可手动精修 | 提亮可能压平高光。A8 失败，后续诊断没产生可换用的默认算法。 |
| 保存与装裱 | #49/#70 已按实际落盘路径打开成片；[装裱导出](../../../src/Vestige/Imaging/FrameExport.cs)、[相机铭牌](../../../src/Vestige/Imaging/CameraPlate.cs)、[成片索引](../../../src/Vestige/Library/ProcessedLibrary.cs) | 照片最终有多大、过程中占多少磁盘、是否重复编码，要分别回答。铭牌重复不能靠全局删品牌解决。 |
| 批量与中断续做 | [任务快照与恢复](../../../src/Vestige/Library/PhotoTaskStore.cs)、[批量调色](../../../src/Vestige/Imaging/DevelopBatch.cs)；计划逐项冻结，预留路径不等于文件归属 | 千项实测约 2.34 GB 是累计写量，约 215 MB 是 `Capture` 累计托管分配，均不是单张成片或峰值内存。 |
| 获得帮助与升级 | 双语桌面、离线 F1、[英文入门](../../quick-start.en.md)、[官网下载与样片检索](../../验收/产品官网.md) | 已有功能不等于各种设备都测过。把公开包、真实输入、屏幕缩放与读卡器证据分开。 |

**取舍：** 不先重写界面、替换技术栈或接人像模型。下一轮先做一次有明确终点的高光诊断，同时准备可独立交付的恢复验证和 RAW 交接修正。自动调色研究即使没有正向结果，也不阻塞已知缺陷修复。

## 开放工单如何处理

按 2026-12-31 的 26 个开放 Issue 分组，每项只列一次。此表用于决定做什么，不替代 [TODO 的逐项状态](../../../TODO.md)。**若复现错删、漏图、写错目录或误认成片，暂停受影响的交付，先修数据安全问题。** 现有证据不支持把三个已回归的 P0 全部重做，也不支持直接关单。

| 工单 | 本轮应作的决定 | 原有证据或执行入口 |
| --- | --- | --- |
| #64、#65、#66 | 作为每轮交付的重点回归。确认回收逐项路径、待定 RAW 二次同意和保留保护；重排后翻页不漏图；改成片目录后旧窗口的新保存与提示一致，在途任务不改。 | [第二轮隔离走查](../../验收/拍摄后操作走查.md#第二轮合入-main-后)三项原路径未复现；取消回收不能证明真实还原。 |
| #100 | 验证混合任务和再次重开。预留路径已有文件而没有发布证明时必须报冲突，不能计为成功、补登或覆盖。 | [取消、重开和窗口回归](../../验收/长任务进度与续做.md#第七轮装裱预留冲突)已覆盖部分场景，用户现场仍待验。 |
| #17、#67、#71 | 优先修已知的辅助功能切换偏差，不重做配对与撤销。 | [扫描与配对](../../验收/扫描反馈与配对.md)及下文第 3 项。 |
| #29、#30、#32 | 分别影响 RAW 支持声明、分发可靠性与自动调色质量。三项是 RC 决策依据，不能互相抵扣。 | 下文第 1 项、现场清单和原路线图。 |
| #105、#107 | 分开评估任务存储与自动机身行。前者先看错误恢复，后者先明确重复品牌的条件。 | 下文第 2、4 项。 |
| #14、#15、#16、#53、#68、#69、#73 | 一次连续初筛覆盖拍摄时间、标记前进、空筛选与隐藏勾选、独立 RAW 交接；分别记录问题，不以单次操作代替长时体验。 | [审片范围](../../验收/审片范围与工作流.md)、[千张初筛](../../验收/千张连续初筛.md)。 |
| #49、#70、#72 | 在同名、切图和批量后核对来源、未导出提示与实际装裱副本；沿用已有入口。 | [调色至装裱的交付记录](../../验收/拍摄后操作走查.md#preview9-修复与发布)。 |
| #18、#19、#21 | 把跨路径恢复、长任务结果和手册一致性纳入同一轮验收，三项单独记录。 | [备份恢复](../../验收/备份恢复与跨路径核对.md)、[长任务](../../验收/长任务进度与续做.md)、[版本核对](../../验收/发布与开发版文档核对.md)。 |
| #8 | 专业编辑差距另行对照，只安排能给出输入、预期、回归方法的单项。 | [调色与局部编辑实验](../../调色与局部编辑实验.md)，不扩展 Auto 的验收范围。 |

## 每阶段如何交付

2026-12-31，主线起点 `f562a6b`。沿用下方每项文件、对照和停止条件，先检验风险再做界面与资料。每段先做定向验证，再执行文末回归和文档检查。把实现、证据、TODO 与下一条可执行命令一起提交，非强制推送后回读远端并报告 SHA。恢复时先核对 `git status -sb`、`git log -3 --oneline`、`git worktree list` 与 TODO 末条交接；不凭提交数推断线上结果。

| 阶段 | 可复核交付 | 下一步触发条件 |
| --- | --- | --- |
| 0 · 计划与环境 | 核对标签构建、公开版、Wiki 分支与非输入桌面 | 限制不影响合成实验 |
| 1 · T9 | 第 1 项逐码归因；不重新选曲线 | 给出反例及停止结论 |
| 2 · T12 | 第 2 项写满故障、恢复和开销；仅测试账本 | 错认、丢失或覆盖则停止接入 |
| 3 · #17 | 第 3 项先复现再修两处开关及清单，回归数据安全 | 仅开发版，不追改标签 |
| 4 · T12 | 第 4 项同画布对照、铭牌矩阵、恢复与冲突回归 | 匿名反馈和设备证据另取，不改默认 |
| 5 · T5 / #21 | 优化 `README.md` / `README.en.md`、`site/` 双语首页、`docs/wiki/` 和双语手册；从常见任务直达操作并保留下载校验。检查相对链接、英文截图隐私、`npm run build` 和 `npm test` | Wiki 先比对独立远端已有内容；推送后单列 Pages 部署、线上回读与仍需实机项目 |

**并行隔离**：T12 AI 快速出片由独立实验分支单独计划、测试、推送和汇报；只经外部大语言模型 API + Key 做决策，不内置模型。主线不合入实验、不使用用户数据，不把实验写成已发布能力。两线隔离数据，在同机串行重测试；真实设备、真人授权与现场验收按下文另记。

## 执行顺序与分工

| 顺序 | 负责范围 | 可交付结果 | 依赖或停止点 |
| --- | --- | --- | --- |
| 1 · T9 / #32 | 离线影像验证，不改产品 | 灰 160 到输出码的可复算记录；说明第 8 组少一级的原因或未能解释之处 | 只用既有合成组，完成一次归因就停 |
| 2 · T12 / #105 | 恢复测试，不迁库 | SQLite 写满前后能重开、重试的对照，或最小失败用例 | 先证明真实数据库错误，再谈速度 |
| 3 · #17 / #67 / #71 | 桌面交互，首个面向用户的修复 | 复选框、列表、复制清单和落盘四者一致 | 与 1、2 无代码依赖；有隔离 WPF 环境即可提前做 |
| 4 · T12 / #107 | 保存方案与铭牌分开验证 | 同画布质量和占用报告、自动机身行边界表 | 缺反馈文件只做对照；未经确认不改默认 |
| 贯穿各轮 · T5 / T7 / T10 | 发布维护、授权样片与现场人员 | 公开包和手册一致、真实 RAW 矩阵、干净机验收记录 | 现场资源到位即可测，不必等新功能 |

### 1. T9 / #32：解释灰阶损失，不再改 A8

依据：[自动调色方案](2026-12-27-auto-tone.md)和[A11 结论](../../自动调色评测.md#a11-色彩调整归因)。A9 已知端点容量不足，A10 排除只靠后段等比衰减，A11 旁路增加暗部反例。下一步不是重跑同一张级数表。

- [x] 在 [ToneContinuityTests.Diagnostics.cs](../../../tests/Vestige.Tests/ToneContinuityTests.Diagnostics.cs) 复用 `DiagnosticCases()` 的 12 组与 3 个对照、[Budget.MapLinear](../../../tests/Vestige.Tests/ToneContinuityTests.Budget.cs)。原版和固定 A8 使用相同 RGB48 输入；核对 `protect=false` 和原通道输出，起点不同就停。
- [x] 对灰 160…255 逐码记录限峰前后线性值、直接 sRGB 浮点码、实际查表索引与最终字节。先独立重算 `Channel` 的两次量化，再与真实返回值逐码比较；把码值的改变定位到限峰、查表或取整，不能只比较浮点端点。

```csharp
// 仅供测试核对当前渲染器；linear 为 MapLinear 返回的单通道 float。
int index = (int)(Math.Clamp(linear, 0f, 1f) * 32768 + .5f);
double direct = 255 * DevelopRenderer.Encode(Math.Clamp(linear, 0f, 1f));
double lookup = 255 * DevelopRenderer.Encode(index / 32768d);
Assert.AreEqual((byte)Math.Round(lookup), DevelopRenderer.Channel(linear));
```

- [x] 分开统计 160…224 和 224…255 的实际级数、缺码与相邻输入合并位置，224 是共享端点。复现第 8 组原版 242…255 有 11 级、A8 238…247 只有 10 级、亮段 9 级，并保留第 2 组绿色和第 8 组暗点反例。结果写回[评测](../../自动调色评测.md)。复现拒绝也算诊断完成，不是算法通过。
[A12 结果](../../自动调色评测.md#a12-灰阶量化归因)：第 8 组已定位，停止。若仍有未解释的偏差，保存首个分歧和两条计算路径。无论结果如何，本轮不调曲线或阈值，不碰默认、预览、保存、51 个 JPEG 候选组和独立 RAW。另有预登记的新假设后才考虑下一候选。

**这一步不能关闭 [#32](https://github.com/moye12325/Vestige/issues/32)。** 未来通过离线门槛且另获实拍授权后，JPEG 与 RAW 分开报告参数、剪裁、直方图、用时和峰值内存。覆盖常规、逆光、夜景、肤色、雾景、高饱和和低对比；核对撤销、重复执行和同组相邻帧稳定性，观感盲评与客观指标都要有独立证据。

### 2. T12 / #105：先让数据库真正写满，再判断能否恢复

[B11](../../验收/批量调色任务开销.md#b11-重试与账本提交)在事务内抛过 `IOException`，没有证明 SQLite 分配新页失败时会发生什么。只修改 [BatchLedgerProbe.cs](../../../tests/Vestige.Tests/BatchLedgerProbe.cs)、[BatchLedgerTests.cs](../../../tests/Vestige.Tests/BatchLedgerTests.cs) 和 [IncrementalCaptureTests.Ledger.cs](../../../tests/Vestige.Tests/IncrementalCaptureTests.Ledger.cs)。

- [x] 用 `TestWorkspace` 建独立账本，保留一项已成功且带警告和一项失败待重试。先跑不限页同负载对照。记录 `PRAGMA page_count`、`freelist_count`、`max_page_count`；在同一写连接限制页数，读回实际限制。用合法的大记录或预填到下一次插入需要新页，不能假定每次写都增长。
- [x] 分别尝试重试清错、单项结果、收尾标记。只在实际捕获 `SqliteException.SqliteErrorCode == 13`（`SQLITE_FULL`）时记为触发。未触发、注入异常、普通写入失败分别记录，不用填满物理盘。
- [x] 对每个触发点核对 `head.last`、`entries`、`Task`、`Writes` 和 `Finished`，关闭再 `Open`，与最后一次提交逐项比较。清错失败不得开始处理；已出图但提交失败不得认领或覆盖；收尾失败只补结束标记。解除限额后重试、再重开，核对源摘要、已成功项、警告、索引及文件数量。任何错认、漏项或重复写都阻止接入。
- [x] 按 [#105](https://github.com/moye12325/Vestige/issues/105) 补旧 JSON 读取、损坏提示、双写者进度不能回退的对照。正确性成立后，在同机串行跑 100 / 500 / 1,000 项，对照旧路径和原型：保留预留与完成两个检查点，列累计逻辑写量和每项平均写量，看增长是否接近线性；另列托管分配、首次等待、重开时间、单次写入尾部延迟和取消响应。见 [B12 结果](../../验收/批量调色任务开销.md#b12-解除限额与千项对照)，取消时延仅覆盖旧冻结。
- [ ] 补写入时取消响应：仅在 `tests/Vestige.Tests/` 隔离账本中，重试清错、结果入账和收尾三处 SQL 执行后、提交前请求取消。记录到 Save 和调用方返回的时间；核对不开始下一项、重开与续做不重复已完成项。不是物理慢盘或 UI 测速。
- [ ] 补实拍 RAW 准备、真实低盘和前台卡顿；未测不迁正式库、不删除旧任务、不改变 #100 的冲突保护。结果写回[批量开销](../../验收/批量调色任务开销.md)。

### 3. #67 / #71：把 RAW 开关和实际操作绑在一起

- [x] 先在 [KeptRawWindowTests.cs](../../../tests/Vestige.Tests/KeptRawWindowTests.cs) 与 [ReviewUiTests.cs](../../../tests/Vestige.Tests/ReviewUiTests.cs) 的异步扫描宿主重放[走查反例](../../验收/拍摄后操作走查.md)：通过控件自动化切换，不能再额外发送一次 `Click` 帮它刷新。用同组空格操作作正对照。记录修复前失败。
- [x] 对照 `src/Vestige/` 下的 `MainWindow.xaml` / `MainWindow.xaml.cs` 和 `KeptRawWindow.xaml` / `KeptRawWindow.xaml.cs`。两处分别从状态变化触发刷新，不重复订阅点击；保留初始化、扫描、回收和程序回填保护。重算期间禁用复制，过期结果不能覆盖新选择，确认前核对当前选项和清单一致。
- [x] 同组应从 16 项变为 23 项（含 7 RAW）；平铺 1 待复制、2 冲突，改保留目录后 3 待复制、0 冲突。逐路径比对 3 份 DNG，再次检查应为 3 冲突且不可复制。补反向切换、快速连切、取消和隐藏 RAW 撤销。保留选择与原片摘要；没有前台许可只做隔离测试，不勾真实输入。

### 4. T12：分开解决保存体积和铭牌问题

- [ ] **先问清 110 MB 指什么。** 只需匿名格式、像素尺寸、每通道位深、字节数、是否装裱及同目录中间件数量，不索取私人原片。已有[横竖两张对照](../../验收/快速出片工作流.md)中 PNG 约 157 MB、最终 JPEG 约 7.01 / 5.79 MB，画布不同，不能据此解释反馈件。
- [x] [固定合成同画布](../../验收/快速出片工作流.md#同画布与暂存占用)实测四条路径、暂存刷新后的字节与无拦截耗时，复测模拟卡、归属反例及横竖铭牌文字回退。
- [ ] **继续核实真实同画布质量。** [QuickPrintWorkflowTests.cs](../../../tests/Vestige.Tests/QuickPrintWorkflowTests.cs) 复核模拟卡到重开索引；[FinalOnlyExportTests.cs](../../../tests/Vestige.Tests/FinalOnlyExportTests.cs) 和 [FinalOnlyRecoveryTests.cs](../../../tests/Vestige.Tests/FinalOnlyRecoveryTests.cs) 分别验证同画布输出与归属。固定 RAW、配方、边框和尺寸，比较无损 PNG、最终一次 JPEG 95、两步保存；分别记成片、留存总量、临时峰值、编码次数、耗时。留存看位深和像素；分享不缩图，另查肤色、细节与渐变，不能称 JPEG 无损。
- [ ] **先给选择，不换默认。** 只有取消、重开、同名冲突和原片保护通过，且能确定本次成片和配方归属，才评估“日常分享 / 无损留存”入口。直连验证未通过时保留现有两步，不在失败现场自动二次写出；不删历史文件、不静默迁移预设。
- [ ] **[#107](https://github.com/moye12325/Vestige/issues/107) 单独评审。** 用 [FrameMetadata.Resolve](../../../src/Vestige/Imaging/FrameMetadata.cs)、[FrameSlots](../../../src/Vestige/Imaging/FrameSlots.cs) 和 [CameraPlateLayoutTests](../../../tests/Vestige.Tests/CameraPlateLayoutTests.cs) 对照横竖预览与回读。仅当右侧实际显示同一品牌（含缺图后回退的品牌文字），且自动机身行去品牌后仍有型号，才考虑省略一次。手动文字、签名、隐藏徽标、异品牌、仅品牌、未知品牌、无 EXIF 和旧预设不改写；检查型号自带前缀、单张和混合机型。边界确认后才改实现。菜单和排序另按[体验方案](2026-12-27-editing-experience.md)做 WPF 多缩放、焦点和键盘对照。

## 需要现场资源的工作

发布维护先确认版本文件、标签和工作流提交一致，实取 ZIP 后将本机 SHA-256 同 `.sha256`、GitHub 附件摘要三方比对。通过后再更新双语下载入口，用公开页面复查下载与校验链接、演示和作品。现场人员只使用已核实的包，不以开发机本地构建代替。

| 入口 | 先准备什么 | 什么证据才算完成 |
| --- | --- | --- |
| T5 / #21 | [英文入门](../../quick-start.en.md)六组已补（非输入桌面，公开样片） | 语言菜单、审片网格、并排对比、含 `Frame now` 的调色、装裱、签名工坊与品牌管理。逐处去隐私、替换插图、核对链接；真实输入与 DPI 单记在[国际化](../../验收/桌面国际化.md)。 |
| T7 / #29、T8 | 已有 14 份 CC0、13 款机身；另找有方向标记的竖片及可授权压缩样本 | [真实 RAW 矩阵](../../验收/真实RAW验收矩阵.md)逐份记版本、方向、色彩、压缩/位深、分段耗时、峰值内存和失败隔离；限制同步到手册和发行说明。此前 14 份方向均为 1；内嵌 JPEG 只评估网格和初看，100%、Auto、导出仍完整解码。 |
| T10 / #30 | 通过三方校验的公开 ZIP、无开发环境的 Windows x64、实体读卡器与授权测试副本 | [现场清单](../../验收/干净Windows与异常恢复验收.md)：中文/空格/长路径解压、离线启动与 F1、导卡中断重试、冲突/只读/无权限/低盘、调色装裱、旧库升级、备份恢复、临时清理与回收站还原。只用可丢弃副本，不在用户工作盘制造低盘。 |
| #14–19 | 授权千张混合样片、独立目录和备份、真实操作许可 | [连续初筛](../../验收/千张连续初筛.md)、[跨路径恢复](../../验收/备份恢复与跨路径核对.md)、[长任务与签名](../../验收/长任务进度与续做.md#签名方印复核)分开记。`W. Li` 再现时先保留原绘图、重绘与差异坐标，不降低逐像素断言。 |

## 验证和版本决策

在仓库根目录执行。下列是**下一轮验收命令，不是本轮测试结果**。WPF 只在确认隔离的非输入桌面或专用测试机运行；各组按需串行，筛选为零不算通过。

```powershell
$p = 'tests/Vestige.Tests/Vestige.Tests.csproj'
dotnet test $p -c Release --filter 'FullyQualifiedName~ToneContinuityTests|FullyQualifiedName~DevelopAuto' --logger 'console;verbosity=detailed'
dotnet test $p -c Release --filter 'FullyQualifiedName~BatchLedgerTests|FullyQualifiedName~IncrementalCaptureTests|FullyQualifiedName~BatchCaptureTests|FullyQualifiedName~PhotoTaskStoreTests'
dotnet test $p -c Release --filter 'FullyQualifiedName~KeptRawWindowTests|FullyQualifiedName~KeptRawCopyTests|FullyQualifiedName~ReviewScopeTests|FullyQualifiedName~ReviewSortTests'
dotnet test $p -c Release --filter 'FullyQualifiedName~QuickPrintWorkflowTests|FullyQualifiedName~FinalOnly|FullyQualifiedName~CameraPlate|FullyQualifiedName~FrameWindowSlotTests'
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release
python -X utf8 tools/check-release-docs.py
git diff --check
git diff --cached --check
```

- 每个可验证步骤先做定向检查，随同实现回写原任务、[路线图](2026-12-22-preview8-to-v02-roadmap.md)和对应验收。代码整项完成前跑全量 Release，分列通过、失败、跳过和未测；用户可见行为同步双语手册。每项独立提交，实验失败也保留反例。
- **对用户是否更快**：同一组授权照片分别走单张不装裱、单张装裱、整组批量。记录从导入到首张可分享成片的时间和操作数、整组时间、失败与返工张数。复制等待单列，不能用后端计时冒充用户耗时。原片改变、覆盖未知文件或错认成片时立即停止。
- **后续功能**：有授权人像时可单独验证[单人自然修图](2026-12-27-portrait-retouch.md)的保护区、撤销与重开。自动调色、可选人像、装裱和按用途保存分别成立后，再测一键组合；不把组合或专业编辑器对齐当作 RC 前提。
- **仍是 Preview**：#29、#30、#32 都有可复测结论，阻断问题解决，目标提交的构建、测试、文档和包验收齐备，才按 [RC 门槛](2026-12-22-preview8-to-v02-roadmap.md#rc-决策门槛)另行决策。此次发布授权不延伸到下一版本、合并 PR 或关闭 Issue。

- [x] 2026-12-31 · T5 阶段 5A [英文入门六组插图](../../验收/桌面国际化.md#英文入门六组插图)（8 张）、双语 F1 选附件与隐私说明、装裱英文连句修正。开发版全量 1297/0/1，真实输入和多缩放另验。

- [x] 2026-12-31 · T5 阶段 5B [双语跟做与英文工作区](../../验收/产品官网.md#双语跟做与英文工作区)，两份 README 与 Pages 源文件、站点回归 10/10。公开部署和 Wiki 另验。

- [x] 2026-12-31 · T5 阶段 5C [独立 Wiki 同步](../../验收/产品官网.md#独立-wiki-同步)：对照远端原稿，补英文和备份入口、批量续做与隐私提示；本地 78 处链接，Wiki `a0782de` 公开回读 13/13。

- [x] 2026-12-31 · T5/T6 阶段 5D [公开回读](../../验收/产品官网.md#推送后的公开站点复核)：线上基线 `4e69f83`，静态 11/11、浏览器 10/10，Preview.11 ZIP 与校验文件及 GitHub 摘要一致。

- [ ] 远端作业仍排队：[Pages](https://github.com/moye12325/Vestige/actions/runs/52839976362) 成功后复测 `#guide` 与英文图；[原标签](https://github.com/moye12325/Vestige/actions/runs/52816156508) 成功后核对 Preview.12 两附件，未验不改下载。
