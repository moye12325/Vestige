# Vestige Preview.8 到 v0.2 路线实施计划

> 先读 [AGENTS.md](../../../AGENTS.md) 和 [TODO 当前进度](../../../TODO.md)。本文件保留任务编号、技术方案和分步验收；每完成一步同步回写 TODO。旧日期记录是历史快照，不是待执行指令。

**Goal:** 收口现有可靠性和文档缺口，完成真实 RAW 与干净 Windows 验收，再基于实拍证据决定 RC 和 v0.2 的高频工作流功能。

**Architecture:** Preview.8 只承载可在当前开发环境验证的修复、文档和打包结果。RAW 兼容、自动调色质量及干净 Windows 结果作为独立验收轨道记录；内嵌 RAW 预览先做性能原型，再决定是否进入产品实现。RC 只能在预先定义的现场验收门槛通过后发布。

**Tech Stack:** Windows x64、.NET 10、WPF、C#、SQLite、LibRaw / HurlbertVisionLab.LibRawWrapper、MSTest、GitHub Actions。

## Global Constraints

- 原片保持只读；调色、装裱、恢复和导入失败不能覆盖来源文件。
- 批量恢复继续核对源文件内容，并且已经发布的输出不能被重复写入或错误登记。
- 真实 RAW 样本必须有存储和测试许可；每个结论区分格式识别、解码成功、性能和主观画质。
- 合成 CFA DNG 只验证运行路径，不替代相机样本兼容验收。
- Preview.8 与 RC 是两个发布门槛；缺少 #29、#30 现场记录或 #32 评测结果时，不把 Preview.8 标为 RC。
- LibRaw 的 CDDL 1.0 分发路径与 Vestige 自身许可证分别记录，不从依赖许可证推导项目许可证。
- RAW 内嵌 JPEG 预览缺失、损坏或方向信息异常时，必须能回退到现有 LibRaw 路径。
- 第三阶段功能保持独立、可撤销或可回退，不扩展为全盘图库或图层合成产品。

## 方案决策

- **版本策略：** Preview.8 是代码与文档收口版；RC 是现场证据通过后的独立阶段，不合并成一个标签。
- **项目许可证决定：** Vestige 自身代码采用 MIT，版权行使用 `Copyright (c) 2026 Kane`；该决定独立于 LibRaw 已选的 CDDL 1.0。
- **RAW 浏览策略：** 内嵌 JPEG 仅承担网格和初看加速；1:1 查焦、Auto 和高质量导出继续走完整 LibRaw 路径，并保留回退。
- **v0.2 优先级：** 调色后直接装裱先做；EXIF 排序、格式扩展、显示缩放和预设分享各自先验证需求与边界，再决定是否进入版本范围。

---

## 2026-12-25 工作区核对（历史快照）

本轮同步后、写入本次文档前，六个 worktree 的已跟踪文件均与 `origin/main` 的 `96bed86` 一致。没有找到尚待合并的 #49 实现。以下只用于追溯，接手时以当前 Git 状态和 TODO 为准，不要求复建这些目录。

| 当时的工作区 | 已合入的工作或用途 |
| --- | --- |
| `main` | `7aac959` 修复 7 项 UX 问题；`2e85a0e`、`e2c1ec0`、`2c4da06` 分别带入 #18、#48、#19 的补丁，旧分支虽有不同提交号，补丁等价。 |
| `preview8-roadmap` | `a12fc18` 空卡与摘要、`65b748a` 恢复一致性；后续 UX 核对、MIT 和发布文档至 `57d0c30`。 |
| `bowhead` | `eb09e91` 至 `667c81a` 补发布校验、现场模板、下载说明及延迟加载测试，已随 PR #50 合入。之后的现场验收分支尚无新增结果。 |
| `scup`、`medusa`、`brittlestar` | 分别用于续做路线、核查发布和本轮接手，当时均无独立未合入的业务改动。 |

## 续做记录（2026-12-23）

- `57d0c30` 已包含 Task 1–5 的实现和文档；Task 4 的勾选来自 `preview8-roadmap` 未提交的记录。主工作区早期副本未反映这些进度。
- Task 5 已核对当前版本、文档和 GitHub issue 状态（#14–#19、#21 开放，#20 已关闭）。Task 6 的本地结果和限制见[发行说明](../../releases/v0.1.0-preview.8.md#本地验证2026-12-23)。
- `3e5fc5b` 补齐手册版本、日期和包根目录 `LICENSE` 检查。已用错误版本、缺失/非法日期及移除许可的临时副本复验拒绝路径。
- 第二阶段准备：[Task 7–8 样本目标与接口实验](../../验收/真实RAW验收矩阵.md)、[Task 9 盲评草案](../../自动调色评测.md)、[Task 10 现场清单](../../验收/干净Windows与异常恢复验收.md)。合成探针不算实拍，评分规则待确认。
- 发布结果已补录在 Task 6。Task 7–10 需要独立的实拍和干净机器证据，不从发布成功推断。

## 计划起点（2026-12-22，非当前状态）

- `docs/releases/current.txt` 指向 `v0.1.0-preview.7`。
- `main` 与 `origin/main` 同步；Release 测试为 1028 通过、1 跳过、0 失败。
- #48 的装裱输出恢复测试已合入并关闭。
- #18 已合入一项修复：合并备份时，相同内容但来源路径不同的调色历史仍保持独立；#18 整体仍开放。
- #19 已合入读卡导入摘要切片；导入、解码、导出和恢复体验仍需统一，#19 仍开放。
- #14–#19 和 #21 当前仍为开放 issue；#20 已关闭。
- `narwhal` worktree 已移除。主工作区仍有未跟踪目录 `tools/codex-responses-proxy/`；它不是 Vestige 发布构件，删除请求曾被自动审查以 `blocked by policy` 拒绝。旧本地分支引用也尚未全部清理。

## 文件地图

- `src/Vestige/CardImportWindow.xaml.cs`：读卡导入过程和最终结果摘要。
- `tests/Vestige.Tests/CardImportWindowTests.cs`：读卡导入成功、冲突、取消、空清单和重试行为。
- `src/Vestige/Library/PhotoTaskStore.cs`：持久化批量任务、恢复、输出对账和源内容核验。
- `src/Vestige/PhotoTaskRecoveryWindow.cs`：从用户界面恢复批量任务。
- `tests/Vestige.Tests/PhotoTaskStoreTests.cs`：恢复任务、输出登记和失败边界。
- `docs/releases/current.txt` 与 `docs/releases/v0.1.0-preview.8.md`：当前预览版唯一来源及发行记录。
- `tools/check-release-docs.py`：检查当前版本引用与发行说明一致性。
- `README.md`、`TODO.md`、`docs/需求对齐分析.md`、`docs/第一版产品需求.md`、`docs/使用手册.md`：公开状态、产品边界和适用版本。
- `docs/验收/真实RAW验收矩阵.md`、`docs/自动调色评测.md`、`docs/验收/干净Windows与异常恢复验收.md`：现场证据记录。
- `src/Vestige/Imaging/RawImageDecoder.cs`：网格与初看；`src/Vestige/Imaging/RawDevelopDecoder.cs`：调色显影。
- `src/Vestige/Imaging/DevelopAuto.cs`、`tests/Vestige.Tests/DevelopAssistantTests.cs`：自动调色算法与回归测试。

## 第一阶段：质量收口与 Preview.8

### Task 1：去重读卡导入摘要并处理空结果

**Files:**
- Modify: `src/Vestige/CardImportWindow.xaml.cs`
- Test: `tests/Vestige.Tests/CardImportWindowTests.cs`

- [x] 将成功数、冲突/跳过数、失败数、未处理数和输出目录合并到一条摘要中；保留“新复制”和“已存在”细分，但不再重复打印同一统计。
- [x] 在 `CopyAsync` 更新列表后，仅当 `FileList.Items.Count > 0` 时滚动到第一项。
- [x] 增加空卡目录测试：扫描和复制空清单不抛异常，显示“没有可导入文件”，且不提供打开空目标目录审片的入口。
- [x] 保留现有冲突与取消测试，并核对新摘要对成功、跳过、失败、未处理计数的表达。

**Verification:**

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release --filter FullyQualifiedName~CardImportWindowTests
```

Expected: all `CardImportWindowTests` pass, including the empty-source case.

### Task 2：明确任务恢复使用的成片库并覆盖未发布输出

**Files:**
- Modify: `src/Vestige/Library/PhotoTaskStore.cs`
- Modify: `src/Vestige/PhotoTaskRecoveryWindow.cs`
- Test: `tests/Vestige.Tests/PhotoTaskStoreTests.cs`

- [x] 在 `PhotoTaskRecovery.ResumeAsync` 入口确定一次成片库实例：传入的 `library` 优先，否则使用 `ProcessedLibrary.Local`；把同一实例用于已发布输出对账和恢复时的装裱保存。
- [x] 记录现状：生产调用省略参数时当前实现会回退到 `ProcessedLibrary.Local`，因此先解决依赖一致性与测试隔离，不把它写成已证实的用户数据丢失问题。
- [x] 在 `PhotoTaskRecoveryWindow.OnResume` 中显式传入 `ProcessedLibrary.Local`，让 UI 恢复路径与服务层测试使用相同依赖。
- [x] 增加装裱恢复测试：任务已预留目标路径、目标文件尚不存在、源摘要未变化时，恢复会重新执行输出；完成后文件存在、登记为 `ProcessedKind.Frame`，任务不再待恢复。
- [x] 保留已发布输出恢复测试，证明文件字节不变且索引登记；保留源摘要变化负例，证明不会误登记或覆盖输出。
- [x] 对调色恢复复用同一成片库规则，避免装裱和调色通过不同实例写索引。

**Verification:**

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release --filter FullyQualifiedName~PhotoTaskStoreTests
```

Expected: published-output, missing-output, changed-source and pending-task recovery cases pass.

### Task 3：逐条审核 #14–#20 的 UX 与数据验收

**Files:**
- Review: GitHub issues #14–#20 and their linked tests/manual walkthroughs.
- Add: `docs/验收/Issue-14-20-状态核对-2026-12-22.md`
- Update only when evidence requires it: `docs/验收/人工体验走查-2026-12-22.md`, `docs/ux-issues/`, relevant WPF views and tests.

- [x] 对 #14–#17 核对筛选/勾选范围、主流程入口、RAW/JPEG 关联提示和真实处理文件身份；记录每项复现步骤及对应测试或现场证据。
- [x] 对 #18 核对审片决定、RAW 偏好、调色历史/配方、预设和成片索引的备份、恢复、合并/覆盖及路径+摘要匹配；保留跨设备现场验证为独立验收。
- [x] 对 #19 核对导卡、RAW 解码、批量调色、装裱和任务恢复的当前阶段、当前项、取消、结果分类、输出目录及续做入口。
- [x] 对 #20 核对淘汰标记与回收站行为的说明、RAW-only/非 JPEG/歧义分组、逐项结果及不能永久删除的保护。
- [x] 只有所有验收项都有代码测试或明确的人工记录时才关闭 issue；其余缺口按单一用户行为拆成小 issue，避免用“已实现相关功能”代替验收。

#### 千张连续初筛（#14）

- [x] 恢复 `tools/SpeedProof/Smoke.ps1` 的隔离构建及原 24 张合成自测，保留无输入拒绝、摘要核对与清理。
- [x] 新增仅合成的独立负载：1,087 张双机位 JPEG、默认 2×3 共 182 页。核对正反序、缺时间、取消和当前照片；计时到本页缩略图就绪，连续标记、撤销、切换筛选并回读隔离数据库；记录分位数，不把机器速度写成硬阈值。
- [x] 分离 EXIF 读取与排序合计用时（不含 UI），分别测筛选、撤销与重标；`Smoke.ps1` 及千张单独复跑通过。详见[合成基线与实拍走查表](../../验收/千张连续初筛.md)。
- [ ] 前台使用约千张授权多机位实拍，记录等待、定位、连续操作卡顿和筛选恢复。自动化不代替人工反馈；基于可复现断点再决定优化，不以合成结果关闭 #14。

#### 方案 B · 审片范围与流程引导（#15、#16）

- [x] #15 在当前焦点和已勾选总数之外，区分同一筛选的其他页和筛选外勾选。隔离库回读全量、跨页混合、重复标记、撤销与并发冲突，确认计数和写入一致。见[审片范围与工作流](../../验收/审片范围与工作流.md)。
- [x] #15 仅在有照片但筛选为空时提供查看全部入口，保留勾选、排序与撤销；空目录、扫描取消与 RAW 未显示时不误导。完整 Release 与千张自测见同一验收记录。
- [x] #16 按有无照片、当前处理对象、筛选与勾选状态给出可执行的下一步，展示常用初筛快捷键。
- [x] #16 核对次级菜单、路由键和最小宽度；分段验证从审片到调色、装裱和导出的入口及处理对象一致；完整 Release 结果见同一验收记录。
- [ ] #15、#16 实际首次使用体验、控件焦点与键鼠连按仍需授权前台走查，见[人工待测](../../验收/审片范围与工作流.md)。

#### 扫描反馈与配对可见性（#17）

- [x] 部分子目录或文件读取失败时保留可读照片、分开报告失败数量。根目录失败与取消不算部分成功；不支持、主动隐藏 RAW、重解析点不算读取失败。保留进度、排序及配对语义。见[扫描反馈与配对](../../验收/扫描反馈与配对.md)。
- [x] 隔离核对开启/关闭 RAW、唯一或歧义匹配、处理菜单与双图操作侧提示、RAW 解析和交接参数。完整回归见同一验收记录。
- [x] 批量调色当前照片、目标行与「同时导出当前照片」均可悬停核对完整输入路径；自动化核对提示属性，不代表现场可读性验收。
- [x] 用合成 JPEG、DNG 核对唯一配对、多 JPEG、多 RAW、跨目录同名和 RAW-only。确认批量调色只同步所选目标，仅在明确勾选时额外导出当前照片，核对历史、成片索引、同名编号。
- [x] 批量装裱按目标目录核对同主名 JPEG、PNG、RAW 及批内重名，验证冲突跳过、清单、任务记录、非冲突输出和索引一致。
- [x] 对照混合勾选和纯 RAW 的装裱入口与实际输入；没有可装裱对象时仅进入另选流程，不自动替换 RAW。
- [x] 批处理逐项核对后完成 Release 回归，1,068 通过、0 失败、1 跳过；见[批处理证据](../../验收/扫描反馈与配对.md)。
- [x] 隔离窗口导入混合卡，复核重试和审片入口，24 份文件逐一核对。见[操作走查](../../验收/拍摄后操作走查.md)。
- [x] 窗口复现重排后下一页跳过一行；对比标记、筛选外操作及 RAW 交接见记录。
- [x] 复核纯 RAW 标记与交接、调色转装裱、批量导出、重开和成片索引。
- [x] 复查配对 RAW 的待定/保留及独立 RAW 淘汰三种预览，全部取消，未执行回收。
- [ ] 实拍、设备权限变化与人工前台可读性仍需单独验证；合成验证不能替代真实相机验收。

#### 装裱测试稳定性（独立回归）

- [ ] 对照[已有运行记录](../../验收/长任务进度与续做.md)，分开重复签名单测和全套回归。记录 `W. Li / Seal / 5` 每次的失败位置、环境和顺序；仅在定位可复现原因后修正，保留逐像素一致性断言。

#### 拍摄后操作走查回归（开发版，详见[证据](../../验收/拍摄后操作走查.md)）

- [x] [#64](https://github.com/moye12325/Vestige/issues/64) P0 · 说明、分类数量和逐项路径一致；待定 RAW 显式确认，保留保护、执行前复核和取消不变。
- [x] [#65](https://github.com/moye12325/Vestige/issues/65) P0 · 滚动、排序、重开及变密度后前后翻页连续；覆盖首尾与末页不足。
- [x] [#66](https://github.com/moye12325/Vestige/issues/66) P0 · 核对后续保存目标、目录提示和在途任务，覆盖装裱；已通过系统选择器切换和取消的隔离窗口复核。
- [x] [#67](https://github.com/moye12325/Vestige/issues/67) P1 · 身份与决定未变时保留安全撤销；不可用或隐藏时有提示，不误写替换文件。
- [x] [#68](https://github.com/moye12325/Vestige/issues/68) P1 · 支持明确保留的独立 RAW；说明范围、去重、保留冲突和原片保护。
- [x] [#69](https://github.com/moye12325/Vestige/issues/69) P1 · 保留跨筛选勾选，执行前明确范围或阻止隐藏目标，支持返回和取消。
- [x] [#70](https://github.com/moye12325/Vestige/issues/70) P1 · 同图单张保存后再改参数，明确未导出、装裱使用上次副本；沿用实际落盘路径，不重复渲染。
- [x] [#71](https://github.com/moye12325/Vestige/issues/71) P2 · 可按相对目录安全交接；用空格切换布局时锁定复制并重算清单，不覆盖、不越界，预览与结果一致。
- [x] [#72](https://github.com/moye12325/Vestige/issues/72) P2 · 顶部显示可辨来源与完整路径提示，切图同步刷新。
- [x] [#73](https://github.com/moye12325/Vestige/issues/73) P2 · 单张重复按快捷键前进，重复点击按钮不跳；不增加撤销，批量和对比不误跳。
- [x] #64–#73 [PR #74](https://github.com/moye12325/Vestige/pull/74) 本地 Release 1,087 通过、0 失败、1 跳过；[CI](https://github.com/moye12325/Vestige/actions/runs/51832064302) 1,088 全通过，已合入 `ff814ed`。

**[第二轮复测](../../验收/拍摄后操作走查.md#第二轮合入-main-后) · 勾选代表走查已执行，发现的问题另列。**

- [x] 第二轮 · PR #74 合入 `ff814ed`，CI 1,088 全通过，隔离 Release 编译成功。
- [x] 第二轮 · 导入 24、重试已有 24，双目录逐路径哈希一致，识别 16 JPG 和 7 RAW。
- [x] 第二轮 · #65 网格 4–9 → 10–15 → 13–16 连续，main 构建成功。
- [x] 第二轮 · #73 重复快捷键、按钮和撤销符合预期，#69 阻止混合勾选改写。
- [x] 第二轮 · #67 隐藏 RAW 不跨步撤销，重新开启可撤销并定位原片。
- [x] 第二轮 · #68、#71 空格切换复查 1 → 3，交接 3 份逐路径 SHA-256 一致，重查 3 冲突。
- [x] 第二轮 · 复现辅助功能切换后仍平铺交接；#64 纯 JPEG 和独立 RAW 清单正确并已取消。
- [x] 第二轮 · #64 待定配对须勾选同意且可撤回，保留 RAW 整组跳过；取消后原片未变。
- [x] 第二轮 · #70 明确装裱使用上次副本；#72 路径可辨，但切到另一张仍显示前图状态。
- [x] 第二轮 · #66 批量 A → B 后系统选择器指向 B，取消后同窗口新保存落在 B。
- [x] 第二轮 · #66 装裱改回 A、#70 原图版本与独立 DNG 调色装裱核对成功，反向切图也有状态残留。
- [x] 第二轮 · #70 不切图也能复现批量已导出但单张窗口提示未导出；像素及装裱输入已核对。
- [x] 第二轮 · 重启恢复保留筛选、焦点、RAW 及三张调色历史；13 条成片记录与文件逐一吻合。
- [x] 第二轮 · main CI 1,088 全通过，ZIP 启动成功；本地 Release 1,087 通过、0 失败、1 跳过。

**第二轮待修与验收顺序**

- [x] #70 切图：先覆盖已保存 JPG → 未导出 DNG → 返回、反向切换及在途保存。按来源绑定状态和目录，无对应副本时不得展示上一张的成功提示或入口。
- [x] #70 批量：不切图，单张保存旧版 → 调参 → 批量含当前 → 装裱。按实际成功项核对当前图和版本，装裱指向本图的批量结果，不按文件名推测；跳过、取消、失败不得标成功。
- [x] #70 装裱：仅使用本图确切单张或批量输出的路径和保存时身份；改参数后明确提示旧副本。验证同名避让、移走和实际装裱输入。
- [x] Preview.9 · 本地 Release 全量 1,092 通过、0 失败、1 跳过。
- [x] Preview.9 · 发行说明、版本入口与手册已核对，Release 构建通过。
- [x] Preview.9 · [PR #76](https://github.com/moye12325/Vestige/pull/76) 已合入 main `b79ea11`，PR、主线 Windows CI 通过，6 个工作区已快进。
- [x] T6 Preview.9：`b79ea11` 的[标签 CI](https://github.com/moye12325/Vestige/actions/runs/51951892828) 完成独立解压、包验证和启动，已预发布。回下载核对附件摘要、程序版本及运行库；本机额外启动被策略阻止，异机待用户反馈。见[交付证据](../../验收/拍摄后操作走查.md#preview9-修复与发布)。
- [ ] #71、#67 切换：对照 TogglePattern 和空格的 On / Off，核对 1 ↔ 3 份、16 ↔ 23 张。复核中锁定复制，确认时布局与清单必须一致；避免恢复界面时重复重扫。
- [ ] #73 物理点按与长按、人工可读性；授权实拍和干净 Windows 另验。

- [x] PR #75 已通过检查并合入 `051e28d`，登记三项 P1 和新预发布门槛。

#### 隔离备份与路径迁移（#18）

- [x] 在独立的源库与目标库之间导出、检查、合并和覆盖，重开核对审片决定、RAW 偏好、调色配方与快照、装裱预设和成片索引；验证安全备份可用及中途失败回滚。见[隔离核对](../../验收/备份恢复与跨路径核对.md)。
- [x] 用合成照片复制到不同目录，核对路径绑定与唯一摘要候选，验证确认期间增加同内容历史时不会误迁移。记录独立配方文件、照片和成片的备份边界。
- [ ] 用获授权的副本在另一设备走查菜单、冲突摘要、拒绝与确认迁移、恢复后重新打开；不以同机隔离测试代替现场。

#### 批量 RAW 中断与长任务反馈（#19）

- [x] [区分成功、失败、跳过和未处理](../../验收/长任务进度与续做.md)，确保恢复跳过附带原因时不重复计数；本轮完成数包含已尝试的失败项，续做只重试失败与未处理项。
- [x] 生成多张合成 DNG，在恢复导出第二张时于解包后取消，检查落盘任务和临时文件；重开隔离任务库、历史库及索引续做，核对原片、已成功文件与索引不重复。记录阶段及输出目录。
- [x] 以隐藏窗口核对恢复的取消入口、进度序号、结果摘要与输出目录，保留逐项诊断；取消后重新选中原任务，可直接续做。
- [x] 核对批量调色、装裱的序号、取消、警告及摘要，导出显示目标目录，参数同步不显示输出目录。
- [x] 核对读卡导入的阶段、取消、冲突、容量不足和重试，确认摘要与输出目录。
- [ ] 获授权后走查真实前台取消、继续与设备异常；合成 DNG 不替代机型验证。

### Task 4：确认 Vestige 自身许可证

**Files:**
- Create: `LICENSE`
- Modify: `README.md`, `TODO.md`, `src/Vestige/Vestige.csproj`
- Update `THIRD-PARTY-NOTICES.md` only if the project-level statement needs clarification.

- [x] 项目维护者已选择 MIT，并确认为 `Kane`，年份为 2026。
- [x] 项目决定开放源代码，因此不采用暂不开放源代码的备选路径。
- [x] 将选定许可原文写入根目录 `LICENSE`，并把它复制到 Windows publish 包根目录；明确第三方组件继续按各自许可分发。
- [x] 保持 LibRaw CDDL 1.0 源码、版权、通知和获取路径在 `THIRD-PARTY-NOTICES.md` 中独立完整。

**Verification:** Review `LICENSE`, `THIRD-PARTY-NOTICES.md`, the package contents and README language together; no dependency license is described as Vestige's project license.

### Task 5：同步产品、版本和发行文档

**Files:**
- Modify: `docs/releases/current.txt`
- Create: `docs/releases/v0.1.0-preview.8.md`
- Modify: `README.md`, `TODO.md`, `docs/需求对齐分析.md`, `docs/第一版产品需求.md`, `docs/使用手册.md`
- Verify: `tools/check-release-docs.py`

- [x] 仅将 `docs/releases/current.txt` 设为 `v0.1.0-preview.8`，并创建标题完全匹配的发行说明。
- [x] 更新 README、TODO、需求分析、产品需求和使用手册中的当前版本链接及更新时间；保留历史发行说明原文。
- [x] 在发布说明里分别列出已发布能力、实验能力、尚未验证的 RAW 型号/压缩方式以及现场验收限制。
- [x] 更新 #14–#21 的 issue 状态时，只描述已经合入并验证的行为；#18/#19 的局部改动不能写成整体完成。
- [x] 运行版本一致性脚本，不修改 GitHub Actions 或版本配置，除非检查明确发现可重复的自动化缺口。

**Verification:**

```powershell
python -X utf8 tools/check-release-docs.py
```

Expected: `Release documentation matches docs/releases/current.txt`.

#### 发布后文档复核（#21）

- [x] [独立双语站](../../../site/README.md)：核对 Preview.9 两附件、公开样片 WPF 运行截图、合成初筛和本地子路径浏览器检查。
- [x] #95 已合入，Pages 部署、线上双语访问、下载与截图见[产品官网验收](../../验收/产品官网.md)。仓库 Social preview 已由维护者设置，GitHub API 已确认。
- [ ] [国际化与摄影社区](2026-12-29-international.md)：双语 README 与英文入门已合入 #103 → [桌面双语开发机验证](../../验收/桌面国际化.md)（Preview.11 已包含 #109；[后续文案复核](../../验收/桌面国际化.md#2026-12-30-桌面文案复核)未发布，[隔离捕获对照](../../验收/桌面国际化.md#隔离桌面鼠标捕获)已修正合成输入激活，原筛选 18/0/0，六组 76/0/0，全量 1,252/0/1，待实机输入和多缩放） → T7 已有 [14 份公开样片实测](../../验收/真实RAW验收矩阵.md)与机型查询、反馈表单 → 60 秒演示与作品投稿；逐项验收，不作为 RC 结论。

- [x] 按 `current.txt` 逐项对照 README、TODO、产品需求、需求对齐分析、离线手册与 Preview.8 发行说明，区分已发布、实验、未发布和待验收，见[核对表](../../验收/发布与开发版文档核对.md)。
- [x] 复现 README 页首版本、日期、链接及重复说明的漏检；与手册共用校验，运行 `python -X utf8 tools/test-release-docs.py` 验证正反例，不修改历史发行说明或标签。
- [ ] 下次候选发布时按实际合入范围重新核对上述文档、下载文件名、发布标签和包内手册；不在本次改动中发布。

### Task 6：执行 Preview.8 发布门槛

- [x] Release build 成功。
- [x] 完整 Release 测试通过，记录通过、跳过和失败数。
- [x] `tools/check-release-docs.py`、Windows package verification 和 `git diff --check` 通过。
- [x] 发行说明只记入实际跑过的命令和环境；不把实拍 RAW 或干净 Windows 结果从模板推断为通过。
- [x] `v0.1.0-preview.8` 已作为预发布版本发布；RC 仍须独立验收。

**发布记录（2026-12-25 复核）：** 2026-12-23 21:40（北京时间）[PR #50](https://github.com/moye12325/Vestige/pull/50) 合入 `96bed86`。[主分支构建](https://github.com/moye12325/Vestige/actions/runs/51346295848)及[标签构建与发布](https://github.com/moye12325/Vestige/actions/runs/51348734234)成功，21:57 发布 [GitHub Pre-release](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.8)。

- 附件 `Vestige-v0.1.0-preview.8-win-x64.zip`（69,105,517 字节）和同名 `.sha256`。校验文件与 GitHub ZIP 摘要一致：`4e3789a22fd637741dd31bbd8b484266e3c085d13723e357c1b743351d1addbd`。这是发布侧核对；T10 仍要对下载到测试机的 ZIP 计算哈希。
- 2026-12-25 在 `96bed86` 运行下方 Release 测试：1030 通过、0 失败、1 跳过（`ReparseFileAndAncestorAreRejectedWithoutNativeCalls`）。NU1900：NuGet 漏洞数据未取得。版本检查和差异检查通过；不计入现场验收。

**Verification:**

```powershell
dotnet build src/Vestige/Vestige.csproj --configuration Release
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
python -X utf8 tools/check-release-docs.py
git diff --check
```

## 第二阶段：真实素材、性能和现场验收

### Task 7：完成 #29 真实 RAW 基线

**Files:** `docs/验收/真实RAW验收矩阵.md`, `README.md`, `docs/使用手册.md`, `docs/releases/v0.1.0-preview.8.md` after results are known.

- [x] 首个 [Sony 实拍样本](../../验收/真实RAW验收矩阵.md)登记；仅覆盖预览显影和 Auto 建议。
- [x] 已从 raw.pixls.us 取得并复核 CC0 的 Sony、Canon、Nikon、Fujifilm 样本；DNG 作为独立格式列，不算品牌。
- [ ] 每个样本记录机型、扩展名、压缩模式、尺寸、位深、来源授权、SHA-256、Vestige commit、wrapper/LibRaw 版本、Windows/CPU/内存。
- [x] 对本轮 14 份 CC0 样片的缩略图、适应窗口、100%、Auto、全尺寸 PNG 导出和装裱分别记录耗时、累计峰值工作集、结果；无阶段失败。
- [ ] 将解码成功与主观曝光、颜色、肤色、高光、阴影、方向观察分开记录；不能用扩展名识别或合成 CFA DNG 代替样本验收。
- [ ] 将实际失败记录到支持边界，并在文档中说明目前尚未覆盖的机型/压缩方式。

**Verification:** Every matrix row has source authorization, hash, tested stages and a result or an explicit reason it could not be tested.

### Task 8：先验证 RAW 内嵌 JPEG 预览可行性

**Files:**
- 从 `src/Vestige/Imaging/RawImageDecoder.cs` 和 `THIRD-PARTY-NOTICES.md` 指定的 wrapper 源码核对浏览路径；不要把调色用的 `RawDevelopDecoder` 改成内嵌预览。
- [x] 用合成 DNG 验证无 JPEG、正常 JPEG 和损坏 JPEG 三种情况，见[探针记录](../../验收/真实RAW验收矩阵.md)。只证明接口行为，不启用产品快速路径。

- [ ] 用 #29 的授权样本确认 wrapper 是否提供可用的内嵌预览 API；记录无内嵌预览、预览损坏、方向和色彩配置不同的样本。
- [ ] 对同一批真实文件比较当前 LibRaw 首屏耗时与内嵌预览提取耗时，并记录加载失败比例和预览尺寸。
- [ ] 原型只用于网格/初看；100% 查焦和高质量显影仍使用完整 LibRaw 路径。
- [ ] 无法安全提取时回退到现有 decoder；不改变原片读写权限或调色输出位深。
- [ ] 只有预览方向/色彩正确、实测明显降低首屏耗时、失败回退覆盖充分时才建立产品实现 issue；否则记录不采用的原因。

### Task 9：用真实样本评测 #32 自动基础调色

**Files:** `src/Vestige/Imaging/DevelopAuto.cs`, `tests/Vestige.Tests/DevelopAssistantTests.cs`, `docs/自动调色评测.md`, `docs/使用手册.md` after results are known.

- [x] 2026-12-27 记录[合成高光边界](../../自动调色评测.md)，仅验证现版相邻输入存在曝光跳变，不是实拍结论。
- [x] 只读初筛 102 张 Sony ARW，解码及哈希核对 102/102，未计入盲评。
- [x] 白点、非纯白亮点和单通道彩灯的门限回归；D1 同批复测 17/102 少提亮至少 0.30 EV，仅对照，未换默认。
- [x] [离线对照工具](../../../tools/AutoToneProof/AutoComparison.cs)及合成隐私与分支测试。
- [x] [5 对 JPEG/ARW](../../自动调色评测.md)完成 A/B/C/D1 诊断，蓝调 JPEG 仅明暗就有大面积蓝通道到顶；不是盲评。
- [x] 按[调色实施方案](2026-12-27-auto-tone.md)单测 D2；10 份预览中 05 蓝高光减少，其余 9 份像素不变。
- [x] 同批 102 对扩测：D2 回退 6 JPEG + 4 RAW，其余建议不变。
- [x] 6 对全尺寸内存渲染复核：2 个 JPEG 仍触发复核。
- [x] 两张 JPEG 全尺寸回退试算 579 / 1027 ms，均降到实验线内；保存不另算参数。
- [x] 离线测量合成回归：Bgr32 / Bgr24、不同尺寸、边界值、旋转 JPEG 与 16 位 DNG 输入。
- [x] 固化同参数评测：可复跑 6 对输入的 C / D2 与各通道新增计数，源复读一致；无私人路径、无成片落库。
- [x] 实现并合成验证额外两档解码和两种不平均像素的分层点取样。
- [x] 6 对先导：基准一致；2560 / 3200 仍漏一张，继续测原诊断集。
- [x] [脱敏汇总](../../../tools/AutoToneProof/summarize.py)合成和先导数据验证，拒绝混合模式、重复输入和不全的批次。
- [x] [102 对缩放对比](../../自动调色评测.md)：1600 的 D2 漏 11 张 JPEG，2560 / 3200 均漏 1 张，点取样本批未漏但须解码全尺寸。
- [x] `--risk` 合成覆盖按需触发、逐位置多通道、同通道相邻对和换行边界。
- [x] [D3 同批试验](../../自动调色评测.md)：点取与逐像素回退同值，额外载入与试算中位约 591 ms，亮度与成本仍需权衡。
- [x] 跨批汇总按摘要和 D2 基线校验，102 张 JPEG 复算通过。
- [x] [D4 亮部保护](../../自动调色评测.md)：固定位置对比 102 张 JPEG，复现 D2 与 Point，统计反差与各亮度区间的变化。
- [x] 自动定位 3 张反差退步，分离量化前已损失和量化后才越线的像素对。
- [x] 合成白阶、亮部层次、低亮蓝、彩灯与量化边界。
- [x] 同批 11 张复测实拍白点、饱和度及相对重置色相，三项离线诊断见[评测](../../自动调色评测.md)。
- [x] [D5.1–2](2026-12-27-auto-tone.md)：[合成试验](../../自动调色评测.md)已执行，唯一候选未通过。白点和级数改善，但量化后新增到顶、近顶彩灯达到 255。停止，跳过 D5.3–4。
- D5.3–4（本候选不执行，以下为原门槛）：先逐张比较 3 张反例与其余 8 张，再核对同批 102 张 JPEG、预览误差和性能。不得用诊断图调参或代替独立样本。
- [ ] D5 取舍后回到重置 / 仅明暗 / 完整 Auto 同片对照，按证据区分显影、低调氛围、肤色及高饱和问题；与 T7 补 RAW 全尺寸验证。暂缓人工评审及相关功能，不改默认。
- [x] 118 对旧候选的 JPEG 全与早期初筛内容重复，整对隔离，不计为未见 RAW。
- [x] JPEG 按内容、拍摄时间、缩略图初分组：422 张 / 51 个留出候选组，未跑候选算法。
- [ ] 按组复核场景独立性及授权，未见 RAW 配对待补。
- [ ] 从 #29 样本中建立正常曝光、逆光、人像肤色、夜景、雪景/高亮、雾景和高饱和场景集合。
- [ ] 在评测前约定盲评量表和可接受的剪裁阈值；逐样本记录 Auto 前后参数、亮度/通道剪裁率、耗时、峰值内存和评审结果。
- [ ] 评估“日常片一键可用”的比例，但将 80% 保留为产品目标，除非样本规模和评分规则已足以支持它成为发布验收阈值。
- [ ] 验证重复 Auto 稳定、可撤销、单次事务且不修改原片哈希；JPEG 与 RAW 结果分开报告。
- [ ] 只有当评测暴露出可重复算法缺陷时才修改算法；不因单张主观偏好引入模型或扩大专业滑杆范围。

### Task 10：完成 #30 干净 Windows 和实物流程验收

**Files:** `docs/验收/干净Windows与异常恢复验收.md`, package verification tools under `tools/` only when a deterministic CI gap is demonstrated.

- [ ] 在没有 .NET SDK 和 VC++ 开发运行环境的 Windows 10/11 x64 机器记录系统版本、包 SHA-256、应用 commit 和步骤。
- [ ] 用真实读卡器及授权照片副本验证解压启动、导卡中断/重试、目标冲突、取消清理、调色、装裱和成片读取。
- [ ] 使用可丢弃副本验证系统回收站中的项目能恢复；不以自动化 fake filesystem 或开发机回收站结果替代。
- [ ] 记录中文/空格路径、只读源、无权限目标、低磁盘和进程中断场景；每项填写结果或阻塞原因。
- [ ] 只将可重复、无交互的检查加入 CI；机器和设备相关步骤保留为人工验收记录。

## RC 决策门槛

- [ ] #29 的最低相机/格式覆盖和失败报告达到发布前约定的矩阵范围；尚未测试的格式与机型明确列为限制。
- [ ] #30 的干净 Windows 启动、读卡重试、导出、回收站恢复和恢复任务路径有完整记录，阻断级失败关闭。
- [ ] #32 的 Auto 评测量表、阈值和 JPEG/RAW 结果已写入评测文档；不以“80%”口号代替结果。
- [ ] Release build、Release tests、发布文档检查和包验收通过，GitHub Release 内容与 `docs/releases/current.txt` 一致。

如果任一门槛缺少授权样本、干净机器或可复测证据，继续发布 Preview，不标记 RC。

## 第三阶段：v0.2 高频工作流候选

### Task 11：调色保存后直接继续装裱

[#49](https://github.com/moye12325/Vestige/issues/49) 从 #14 拆出。只接通「单张调色导出成功 → 用户点击直接去装裱 → 装裱读取这次成片」，保留原有打开目录、继续编辑和手动选图路径。批量、外部编辑器和自动打开窗口不在范围内。完成状态逐项记在 [TODO 的 T11.1–T11.4](../../../TODO.md)。

**T11.1 · 先用回归测试固定保存结果。** 在 `tests/Vestige.Tests/DevelopWindowTests.cs` 中用隔离目录保存两个不同版本，验证拿到第二次的实际路径；分别覆盖显式指定路径和成片库自动避让同名文件。`DevelopWindow.ExportAsync` 经 `SinglePhotoSave.RunAsync` 调用 `Library/ManagedPhotoSave.cs`，后者已有 `ManagedSaveResult.Path`。在 `src/Vestige/SinglePhotoSave.cs` 暴露本次成功结果，不能从状态文本、目录或预期文件名推导。区分写入失败与文件已保存但索引登记警告，后者保留警告。

验证（2026-12-25）：`SavedPathFollowsPublishedVersionAndExplicitDestination` 对照隔离成片索引确认第二版路径、首版内容不变及显式 JPEG 输出；连同成片库回归 13 项通过。

**T11.2 · 接通调色出口。** 在 `src/Vestige/DevelopWindow.xaml` 和 `DevelopWindow.xaml.cs` 添加按钮。保存开始即清除旧目标，落盘后才可点击；取消、失败或切换输入后不出现陈旧路径。保存中继续编辑不影响已提交的设置快照。测试「成功 → 再次保存 → 取消 / 冲突」不会串用旧结果。

验证（2026-12-25）：`FrameActionNeverReusesACancelledOrFailedExport` 和切图回归覆盖保存中隐藏、取消清理、同名失败以及切走再返回，调色窗口与交互共 20 项通过。

**T11.3 · 直接交接成片。** 点击时复核文件仍可读且支持装裱；不可用时保留调色窗口并提示。参照 `src/Vestige/MainWindow.Framing.cs` 构造单个 `PhotoFile`，不要复用主窗口勾选集合或弹出选图器。通过 `FrameWindow.xaml.cs` 和 `FrameWindow.xaml` 显示输入文件名与调色来源；普通装裱入口保持原行为。

验证（2026-12-25）：`FrameActionShowsTheSavedFileAndItsOrigin` 打开真实装裱窗口核对 JPEG 名称、路径与来源；`FrameActionRejectsMissingReplacedAndLockedOutput` 验证删除、大小或修改时间变化及独占锁定时留在调色页。只复核元数据与可读性，不做保存到点击之间的全文件哈希比对。

**T11.4 · 验证整条路径。** 用 WPF 集成测试触发保存和按钮，断言装裱的输入路径等于最终输出路径。复用 `LosslessExportTests.cs` 的 16 位 PNG 主体像素比较，校验原片 SHA-256 不变；用 `ProcessedLibraryTests.cs` 核对版本和来源链。测试隔离成片索引、任务记录，检查取消清理、同名保护、保存中继续编辑和源文件失效。更新[使用手册](../../使用手册.md)，注明适用版本。

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --filter "FullyQualifiedName~DevelopWindowTests|FullyQualifiedName~DevelopLayerInteractionTests|FullyQualifiedName~LosslessExportTests|FullyQualifiedName~ProcessedLibraryTests"
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release
```

验证（2026-12-25，开发版未发布）：`FramingSecondRawExportPreservesPixelsAndSourceChain` 经实际按钮连续保存两版，第二次写入期间继续改曝光，装裱读取索引中的第二版而非当前预览。校验装裱记录的原片、输入与输出路径，`AssertFramedRgb48` 逐字节比较完整矩形照片区域，原始合成 DNG 的 SHA-256 不变。以上 Release 专项 46 通过、0 失败、0 跳过；全量 1035 通过、0 失败、1 跳过（`ReparseFileAndAncestorAreRejectedWithoutNativeCalls`）。NU1900：NuGet 漏洞数据请求 SSL 失败。此结果不替代多品牌实机验收。

### Task 12：按价值拆分选片和装裱候选

- [x] [#53](https://github.com/moye12325/Vestige/issues/53) EXIF 拍摄时间排序（审片，已随 Preview.9 预发布）。
  - [x] T12.1 核对现状，列出时区选择、排序示例和验收条件。仅完成评估，见下方样例。
  - [x] T12.2 2026-12-25 用户确认方案 A，首版只读取 JPEG，已立项 #53。
  - [x] T12.3 已实现 JPEG 时间读取与排序，默认扫描未改，路径模式不读取 EXIF。
  - [x] T12.4 已接入审片界面，验证筛选、跨页定位、勾选、撤销、取消和切换文件夹；已同步手册和需求并跑 Release 全量回归。
- [ ] [Preview.9 体验候选](2026-12-27-editing-experience.md)：先复现相机铭牌跨位置品牌重复，再做 WPF 菜单与下拉局部对照。保留选片与装裱主流程。
- [ ] T12 · [自然人像自动修图](2026-12-27-portrait-retouch.md)：先以人工蒙版验证局部效果，再对照本机自动分区。许可、肤色和保护区、等待时间过关后再接单张预览、撤销和全尺寸输出，最后逐片批量。与 T9 独立，不纳入 RC 门槛。
- [ ] T12 · [从相机到可分享的成片](2026-12-27-editing-experience.md)：[现版同源对照](../../实拍调色验收.md)已核对尺寸、单件与累计体积、位深和 PNG 主体像素；仍需核实反馈成片与分享观感，再评估只存最终成片。区分单文件体积与总占用，比较有无装裱、单张和批量的操作次数、耗时与返工。
- [ ] 将 WebP 与 HEIC 分开评估：先验证 Windows 解码依赖、授权/分发、方向、色彩、缩略图和全尺寸路径，再分别决定是否创建实现 issue。
- [ ] 通过高 DPI 和不同显示缩放实测决定是否增加字号/缩放偏好；区分系统 DPI 适配缺陷与用户偏好需求。
- [ ] 为装裱预设分享定义版本化格式、输入路径约束、签名/字体资产边界和导入失败行为，再开发导入/导出。
- [ ] 每个功能使用独立 issue 和验收标准；一次只实现一个工作流，未被用户验证的候选保持在 backlog。

#### T12.1 审片排序样例

**现状（2026-12-25，`f00d2d2`）。** `FolderCatalog.Read` 递归收集文件属性，按相对路径排序。`MainWindow.Review.cs` 从 `allPhotos` 筛选并按相对路径定位当前照片。`CaptureMetadata` 用于装裱和导出，缺少原始拍摄时间时还会尝试数字化时间和普通日期，不能把它的 `Timestamp` 一律当作拍摄时间。

**确认范围（方案 A）。** 默认仍按相对路径，审片时可选「拍摄时间 · 最早优先」或「拍摄时间 · 最新优先」。只改变查看顺序，不改文件名、原片或审片记录的身份。首版只读取 JPEG 的 `DateTimeOriginal` 与 `SubSecTimeOriginal`；其他格式暂归未知，不借用同名 JPEG 的时间，不为排序解码 RAW。保留现有 RAW 可见性与配对规则。

**时区规则。** 假设同一天有三张照片：甲 `10:00 +08:00`、乙 `09:30 +02:00`、丙 `09:45` 未写偏移。以下均为最早优先，不套用电脑所在时区。

- **A · 按相机显示时间（已选）**：乙 → 丙 → 甲。适合同一现场、相机时钟已对齐但偏移记录不一致的情况。跨时区旅行时不一定反映实际先后。
- **B · 优先按实际时刻（不采用）**：甲（02:00 UTC）→ 乙（07:30 UTC）→ 丙。带有效偏移的先排；缺失或无效偏移的单列其后，组内按相机时间排。跨时区更准确，但同一场拍摄可能被拆成两组。

**验收样例（预期，实测结果见下）。** 一次排序对整个目录使用同一规则，不因筛选或比较对象不同而切换算法。最新优先只反转组内时间，未知组始终最后，同刻与未知组内固定按现有相对路径升序（`OrdinalIgnoreCase`，再 `Ordinal`）。

| 场景 | 输入 | 预期 |
| --- | --- | --- |
| 跨天与缺失 | 甲 12 月 1 日 23:59，乙 12 月 2 日 00:01，丙无 EXIF | 最早优先甲乙丙，最新优先乙甲丙；改文件修改时间不改变结果 |
| 多机位同名 | `B/IMG_1.jpg` 和 `A/IMG_1.jpg` 同刻 | 两个方向均 A 在 B 前，两张都保留；反转扫描顺序结果不变 |
| 连拍 | 同一秒，A 为 `.120`、B 为 `.09`、C 无小数 | 无效或缺失小数按零；最早优先 CBA，最新优先 ABC |
| 时间不可用 | 只有普通日期、只有数字化时间、无效日期 `2026:02:29`、元数据损坏或文件被锁 | 已扫描的条目不丢失，放入未知组；全部未知时等同路径顺序 |
| 混合偏移 | 上述甲、乙、丙，另加丁无日期 | 升序乙丙甲丁、降序甲丙乙丁 |

**审片回归。** 在「保留」筛选下勾选跨页照片再改排序，当前照片仍可见时跟随照片而不是旧页码，筛选计数、决定、勾选对象和撤销历史不变。读元数据期间取消则保留原顺序；切换目录后旧任务不能覆盖新目录。默认路径模式不额外打开图片，不建常驻索引。

基线（不是 EXIF 排序验收）：2026-12-25 本地 Release 77 通过、0 失败、0 跳过。NU1900：NuGet 漏洞数据请求 SSL 失败。

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~FolderCatalogTests|FullyQualifiedName~ReviewUiTests|FullyQualifiedName~CaptureMetadataTests|FullyQualifiedName~ReviewBoundaryTests"
```

#### T12.2 实施与验证顺序

- T12.3：`tests/Vestige.Tests/ReviewSortTests.cs` 用临时 JPEG 写入 EXIF，先验证例表、锁定、取消及路径排序不读元数据，再在 `src/Vestige/Library/ReviewSort.cs` 实现。每张 JPEG 只读取一次排序键，不改 `PhotoFile` 身份，不使用装裱日期回退。运行 Release `ReviewSortTests` 与 `FolderCatalogTests`。
- T12.4：`ReviewUiTests.cs` 先覆盖真实下拉框、勾选、撤销、定位与取消，再在 `MainWindow.xaml` 和审片相关分部类接入。后台操作在副本排序，完成时按当前照片重新筛选，取消或切换目录丢弃结果；重新打开目录默认路径排序，不写数据库偏好。同步 `docs/使用手册.md` 和 `docs/需求对齐分析.md`，运行审片专项、全量 Release 与版本检查。每步测试和交接同提交。

验证（2026-12-25）：`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~ReviewSortTests|FullyQualifiedName~FolderCatalogTests"` 27 通过、0 失败、0 跳过。4 项新增回归在仅返回输入的占位实现上均失败。隔离 JPEG 覆盖跨日与混合偏移、亚秒、同名、锁定、删除、损坏、缺失、输入不变与取消；注入读取计数验证路径模式及非 JPEG 不读取时间。NU1900 未获取漏洞数据。

#### T12.4 审片排序验收

2026-12-25 开发版未发布。`MainWindow.Sort.cs` 为审片另存排序结果，保留扫描清单供批处理使用。`CaptureOrderFollowsCurrentPhotoPreservesReviewAndRejectsStaleResults` 在未接入时因无下拉框失败；接入后使用真实 WPF 窗口与隔离数据，在「保留」筛选下跨页勾选、正反排序、按照片定位并撤销，核对取消和换目录不会替换原列表或新目录。见[使用手册](../../使用手册.md#审片与比较)。

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~ReviewSortTests|FullyQualifiedName~ReviewUiTests|FullyQualifiedName~FolderCatalogTests|FullyQualifiedName~ReviewBoundaryTests|FullyQualifiedName~CaptureMetadataTests"
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release
```

- 专项 82 通过、0 失败、0 跳过。全量首轮 1036 通过、4 失败、1 跳过，涉及导入提示、曲线和签名等；`CopySpaceTests`、`DevelopGestureTests`、`SignatureOverviewTests` 单独合跑 52 通过。第二轮全量 1039 通过、1 失败（`LatestPreviewWinsAndHistoryComparisonAndExportStayInSync` 蒙版断言）、1 跳过。
- 未修改代码或放宽断言，第三轮全量 1040 通过、0 失败、1 跳过。跳过 `ReparseFileAndAncestorAreRejectedWithoutNativeCalls`（无符号链接权限）；NU1900 未获取漏洞数据。前两轮不稳定原因未定。合成文件和自动化不能替代 #14 的千张实拍连续初筛。

## 明确不做

- 不建设全盘图库目录、索引服务或类似 Lightroom Catalog 的后台管理。
- 不做 Photoshop 级图层合成、AI 消除或必须依赖云端模型的功能。
- 不把 macOS 作为当前发布支持平台。

## 执行顺序
历史起点：T1–6 已随 Preview.8 完成；T11、#53 与 #70 的三项 P1 已进入 Preview.9，不重做旧发布。当前任务状态只在 [TODO](../../../TODO.md) 勾选。下述顺序是 2026-12-28 确认的产品路线，不是版本承诺，也不表示已开启并行开发。

### 快速出片执行顺序

目标是让用户选好照片后少返工、快交付。按「导入 → 选片 → 自动调色 → 可选自然人像 → 可选装裱 → 保存」比较同一组照片的首张成片操作数与耗时、整组耗时、失败与返工张数；分开记单张和批量、机器测量与主观判断。暂停人工评审和配套功能，不能把自动指标当观感结论。

| 阶段 | 先做什么 | 何时转到下一步 |
| --- | --- | --- |
| P0 · [T9 高光保护](2026-12-27-auto-tone.md) | D5、A4、A5 均已停止。A6 排除统一亮部级数与同倍率压灯保灰；先测近灰到彩灯的连续过渡及相邻曝光，不跑实拍。 | 记录保留或停止依据，两种结果都转到观感定位；不在诊断样本上循环调参。 |
| P1 · T7 / T9 显影、影调、色彩 | 先比重置 RAW、预览与全尺寸方向和颜色，再分开测仅明暗、完整 Auto；区分低调与欠曝、逆光、肤色、高饱和及相邻帧。 | 每轮只改一个变量；锁定单一候选前不用 51 个 JPEG 候选组。独立 RAW 与主观证据不足就保留原默认，不阻塞其他任务。 |
| P1 · [T12 成片存储](2026-12-27-editing-experience.md) | 已取得合成和同类实拍基线。批量调色导出已接逐张计划与旧任务显式重建。先测批量开销和发布件归属，装裱另验。另核对约 110 MB 反馈的文件属性，独立评估日常分享、无损留存、只存最终成片；不静默改历史设置。 | 分享版不缩图、避免反复有损编码，留存版核对位深与像素；取消和失败不丢历史或登记错版本。未拿到原反馈文件时不声称复现。 |
| P1 · [T12 自然人像](2026-12-27-portrait-retouch.md) | 先单人局部效果，再本机自动分区，核对保护区、耗时和模型许可；不做五官重塑或通用精修。 | 不可靠时跳过且保留调色，强度为零与关闭一致；单张预览、撤销、重开与全尺寸验证后再考虑批量。未决定接入模型。 |
| P2 · T12 组合与界面 | 单项稳定后组合用户选择的操作。相机铭牌可先独立复现，再用现有 WPF 试处理菜单与排序控件，不迁移技术栈。 | 核对实际输出版本、跳过与失败提示、整组撤销及返工；铭牌品牌不重复，预览与导出一致，检查键盘及 100% / 150% / 200% 缩放。 |

验收线不依赖上述顺序：T7 补多品牌 RAW，T8 仅做首屏实验；有干净 Windows 与授权卡副本就测 T10。#14 千张实拍、#67 / #71 辅助功能和签名间歇差异按独立问题处理。RC 仍按原门槛单独决定，缺证据不发版。

### 多 worktree 试行方案

建议从 **一个主工作区 + 两个短期任务工作区** 起步，不按功能数量常驻开分支。只有不同会话或执行者确实在工作时才有并行收益；单人单会话可按上表串行。先试一轮，比较等待时间、重复跑测和冲突返工，若主要时间耗在抢资源或协调上就退回串行。

| 分工 | 本轮可写范围（另含各自 TODO、路线图原条目及交接） | 独立交付和检查 |
| --- | --- | --- |
| 主线 | `main` 只同步、核对 PR 和整体验证，不混入未跟踪工具 | 核实两条线分支起点、结果和未通过项；每次只合一个 PR。 |
| A · T9 D5.1–2 | `tools/AutoToneProof/HighlightShoulder.cs`、`tests/Vestige.Tests/DevelopAutoShoulderTests.cs`、[调色方案](2026-12-27-auto-tone.md)与[评测](../../自动调色评测.md) | `dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --filter FullyQualifiedName~DevelopAutoShoulder`；提交合成对照和继续或停止的理由。D5.3–4 仅在合成达标时另开。 |
| B · T12 存储基线 | `tests/Vestige.Tests/DevelopExportTests.cs`、`tests/Vestige.Tests/LosslessExportTests.cs`、[保存方案](2026-12-27-editing-experience.md)与[验收](../../实拍调色验收.md)；只读现有导出路径 | 固定现版配方，不使用 A 的候选。[合成 DNG 四路径对照](../../实拍调色验收.md#t12-合成-dng-保存基线)已核对画布、位深、单件与累计字节、编码次数和回读像素；主控另测[一对实拍的保存耗时与峰值](../../实拍调色验收.md#t12-同源实拍复核)。不交照片或成片。 |

B 线导出专项：`dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release --filter "FullyQualifiedName~DevelopExport|FullyQualifiedName~LosslessExport"`。

1. 启动前获取 `origin/main`，检查 `git worktree list` 与各工作区状态。由整合者先在 TODO 对应原条目登记认领、基线和范围，让两条线从同一已共享提交起步；不用本机目录名标记进度。已有空闲工作区经确认可复用。
2. 两线都不改 `DevelopRenderer`、`FrameExport`、窗口、配方格式、项目引用及默认行为。发现必须改变共用接口时，先写复现和约束，单独合入前置改动，再更新另一线基线。T7 RAW 和 T9 显影可能共用解码路径，T12 人像与调色可能共用渲染器，均不同时改同一层。
3. 原片仅本地只读，不使用未开放的留出集。两线各用隔离的临时目录、数据库、缓存和成片库；性能测量、全量回归与大批量 RAW 解码错峰。记录构建、输入类别、尺寸与测量条件，机器繁忙时不做性能结论。
4. 每条线按 [AGENTS.md](../../../AGENTS.md) 先验证再记进度。默认 A 先合；A 被阻塞且 B 无依赖时可先合 B。后一条线同步最新主线，手工保留双方交接和未完成项，重跑受影响专项、全量 Release 和文档检查，CI 通过后再合。检查无独有提交、未提交内容和待保留资料后按授权清理。

**2026-12-28 首轮复盘**：两线共享认领提交 `8f66c07`，主控另做同源实拍，测量时错开构建与测试。业务代码没有冲突；合并时需手工保留 TODO 交接、路线图相邻行、合成与实拍验收记录。下轮仍可并行独立任务，但提前划分证据章节，页首与总体验收只由主控更新。两线只跑各自专项，主控重现关键数字、核对文件范围并串行跑全量。没有单线等量耗时对照，不据此估算提速。涉及同一显影或导出入口仍串行。

**第二轮 · 基线 `d962184` + 共同认领提交**。主控负责页首、[实拍矩阵](../../验收/真实RAW验收矩阵.md)、跨线复测和全量回归。两线只用合成输入，分别修改对应的 TODO 子项、交接与下列本行，不改 `src/`，不动独立留出组。

| 分工 | 限定写入 | 验收 |
| --- | --- | --- |
| A · T7 / T9 重置显影 | `tools/AutoToneProof` 诊断与入口、`RawResetComparisonTests.cs`、测试项目的源文件链接、[调色方案](2026-12-27-auto-tone.md)与[评测](../../自动调色评测.md) | 合成验收完成：`--raw-reset` 同片双解码、方向与画布拒绝（含转置/裁短）、非整数对齐、已知偏差及匿名输出；Release 7 通过。实拍由主控复测。 |
| B · T12 仅存最终成片 | `FinalOnlyExportTests.cs`、[保存方案](2026-12-27-editing-experience.md)与[保存验收](../../实拍调色验收.md) | 合成专项 4 通过（含相关回归共 21 通过）：直连与两步全画布及拍摄字段一致；发布前取消、冲突、源变化和隔离重试无覆盖或残留。未接索引、编辑记录、切图与任务恢复。 |

**第二轮复核**：主控在[真实 RAW 矩阵](../../验收/真实RAW验收矩阵.md)对账 A 线 6 张、96 个指标，并独立核对 B 线横竖各一张的 4 组同格式输出。仅 TODO 和路线图相邻行冲突，已逐条保留。T9 六张双尺度已分离仅明暗与完整 Auto，下一步在完整 Auto 下分别对照白色和对比度；T12 在临时库验证记录和失败恢复，生产入口仍不并行改动。

**第三轮 · 基线 `b317c34` + 共同认领提交**。仅合成输入与脱敏诊断；不改 `src/`。各线只写各自 TODO 子项、追加交接、更新下列本人段落及指定文件。主控负责页首、实拍矩阵、串行实拍与全量验证。

- A · T9：`tools/AutoToneProof` 入口与 `ToneAblation.cs`、`ToneAblationTests.cs` 和测试工程链接、调色方案与评测。在同一组完整 Auto 下分别撤白色、对比度，核对新增近截断、中间调与亮部反差；不引入新默认。
  - A 线已用合成帧核对[固定集合统计](../../自动调色评测.md)，`--tone-ablation` 同源双尺度通过合成 DNG 和脱敏 CLI 复测。实拍 12 张共 708 个字段与主控独立计算一致。

- B · T12：`FinalOnlyRecoveryTests.cs`、必要的 `FinalOnlyExportTests.cs` 复用、保存方案与验收。用临时库核对原片、编辑记录、成片索引及中断后重试；无法恢复时明确缺口，不替产品实现建假模型。 [临时库追溯](../../实拍调色验收.md#t12-临时库追溯与恢复)已核对原片路径、可变历史与预设、取消及占用。发布后已知路径可补登记，源变化时拒绝续做；单张无待办，批量装裱不能从 DNG 重做，该阶段复现误认同路径成片并改写来源，后续修复见下。

- 主控 · T7 / T9 / T12：[实拍矩阵](../../验收/真实RAW验收矩阵.md)扩至 12 张，两种单项撤销都未恢复竖 3 亮部反差；两张新增保存资源抽测完成，直连省中间文件但仍需暂存。三张固定集合全部在曝光后越过色调表上界。独立留出组不参与调参。

**第三轮后串行安全修复 · T12**：主控只改批量调色与装裱恢复、成片库补登记和对应回归与文档。已登记的目标须核对原片、直接输入与类型，不匹配则失败，原记录及文件保持不动；相同归属重复恢复不改原记录。未登记的输出仍缺本次任务身份凭据，不扩大到默认保存或启用直连。[已登记冲突回归](../../验收/长任务进度与续做.md)及相关专项 44 通过。

**第四轮 · 基线 `684a0d0` + 共同认领提交**。不改默认调色、保存或直连入口。分支独立 PR，各自只改本段对应行、TODO 已分配子项和交接；主控整合页首与全量。

- A4 · T9：`tools/AutoToneProof`、新增 `src/Vestige/Imaging/DevelopRenderer.Proof.cs`（仅内部离线强类型复用，原渲染不改）、独立曝光实验测试与测试工程链接、调色方案和评测。[进表前合成对照](../../自动调色评测.md)已完成：暗部保留，完整 Auto 两盏 D5 灯后段越界，灰 160 降 24 码；停止候选，不扩实拍。

- B4 · T12：独立发布身份测试、保存方案与实拍调色验收文档的隔离库段落。[临时库真实续做](../../实拍调色验收.md#t12-发布身份隔离实验)已复现调色与装裱 6 种误认；[发布身份候选](2026-12-27-editing-experience.md#发布身份候选仅测试)已核验文件身份、摘要、任务项与冻结设置，取消后同字节抢占仍会误认，未改产品存储协议或接入恢复。

- 主控4 · #19 / T9：[导入与签名诊断](../../验收/长任务进度与续做.md)已复现首次绑定竞态，专项 33 通过。签名两例本机未复现，保留逐字节断言。两线合并后联测 60 通过，[原渲染独立预期](../../验收/真实RAW验收矩阵.md)与 A4 亮端 480 个合成像素的 BGR 完全一致。全量 1196 通过、0 失败、1 符号链接跳过。候选未达标，未触及实拍和留出组。

**第五轮边界 · `555c316` + 共同认领**：T12 先在隔离任务验证逐项快照、重开后历史或预设变化、缺失和损坏。通过后再串行设计发布凭据与旧任务兼容，不提前改正式存储。T9 可并行只改离线工具与独立回归；先冻结完整 Auto 下的增益余量与中灰保护判据，再试一条候选。共享工程文件与全量验收由主控处理。

- A5 · T9：只改离线 `ExposureProof.cs`、独立测试、调色方案和自动调色评测。[A5 基础组](../../自动调色评测.md#a5-完整调整后的峰值约束)合成 43 项通过；[12 组复核](../../验收/真实RAW验收矩阵.md#a5-独立合成复核)两组中灰损失超标，停止，不启用产品。

- B5 · T12：[逐项快照隔离实验](../../实拍调色验收.md#t12-逐项冻结与重开)已完成：历史与预设变化后，两项按原配方、编号和签名渲染；14 个拒绝对照通过。未接入生产。

- 主控5：[旧任务多项恢复](../../验收/长任务进度与续做.md#旧任务逐项配方对照)复现新旧版本混用仍报成功。独立复核 A5 已停止候选。本机全量 Release 1206 通过、0 失败、1 跳过（符号链接）。

第五轮交接：T12 先验证无法证明计划版本的旧待办不得默默重渲染或补登，保留成功项、文件与索引，明确重建后才处理；再拆分不可变计划和进度，验证发布前后中断。T9 先核对中灰损失与亮端级数能否兼得，不调 A5。

**第六轮边界 · `0b4dd27`**：分区独立提交，主控串行接线、交叉验收和全量验证。仅在临时库运行，不迁移正式任务、不发布。

- A6 · T9：独立合成测试和自动调色评测，[灰阶预算及彩灯余量](../../自动调色评测.md#a6-灰阶预算和彩灯余量)已验证，8 组预算冲突，不引入新曲线。
- B6 · T12：独立计划类型、`DevelopBatch` 渲染参数与定向测试，逐项固定输入身份、配方、导出类型；[重开和错误拒绝](../../实拍调色验收.md#t12-b6-逐张导出计划)定向 10 通过。窗口由主控接入。
- 主控6：[批量调色导出及恢复](../../验收/长任务进度与续做.md#第六轮调色恢复)已接入开发版，旧任务须明确重建再继续；不凭路径认领，保留完成件和索引。已验证取消重开、已打开原片替换、预留路径和格式错误。全量 Release 1213 通过、0 失败、1 跳过（符号链接）。

下一步：T12 先量化多张 RAW 导出前的摘要计算、任务文件体积、每次进度保存的重写成本及取消响应，再验证计划与进度分离、成片发布到登记间中断。装裱仍可能误认未登记或同源其他版本，维持直连入口关闭。T9 用固定亮度的近灰至彩灯样本和相邻曝光验证连续性；不据此更改默认。

### 第七轮与后续夜间验证

2026-12-29 · 基线 `0891474`（含第六轮及官网验收）。三工作区分别提交和验收；各自在 TODO 原条目、最近交接与本节对应子项回写。共享代码由主控串行接入。性能测试独占测量时段，实拍仅本机只读，不在仓库内生成测试库或图像。

- A7 · T9：[过渡基线](../../自动调色评测.md#a7-等亮度过渡与相邻曝光)已锁定；两类灯相邻曝光最多差 1 码，暖灯相对重置仍有偏色。A8 先登记再试一条候选，兼顾中性灰级数、峰值和连续性，独立复查前不扩实拍。
- B7 · T12：[三轮探针](../../验收/批量调色任务开销.md)百项实写 23.78 MB；千项抽样 26 次实写 30.42 MB，按 2,002 次估约 2.34 GB。B8 [千项实写](../../验收/批量调色任务开销.md#b8-逐项存储对照)确认原版累计约 2.34 GB，逐项原型 WAL 20.81 MB，重开与个别提交仍慢。B9 / #105 查整批重建、异常退出与发布中断。未改正式任务库。
- 主控7 · T12 / [#100](../../验收/长任务进度与续做.md#第七轮装裱预留冲突)：装裱恢复不再自动认领占位文件。混合任务、取消重启、原索引与窗口均通过；本机整套 Release 1217 通过、0 失败、1 符号链接环境跳过。开发版未发布，不是发布凭证或断电验收。

后续按证据推进，不按时间强制切换：A 线先用独立样本推翻或保留单一候选，再动用保留集；B 线若有瓶颈先验优化和中断，再比同尺寸 PNG 与 JPEG 不同质量、编码次数、视觉细节和元信息。主控核对真实工作流与 RAW 预览，阻塞时转 T7、签名稳定性或自然人像隔离预研。不做人工评审功能、不改默认、不发布、不关闭待验收问题。

### 第八轮快速出片

2026-12-29 · #106 后基线 `4b5a388`。主控已[串联导入、选留、RAW 自动调色、相机铭牌、两步保存与重开追溯](../../验收/快速出片工作流.md)，#107 品牌重复定位到左侧机身字段；仅改测试和验收，区分程序调用、窗口交互和真实读卡。A8 限调色离线候选、B9 限批量任务隔离实验，沿用上节门槛与三工作区分工。每线独立 PR，串行计量，复杂冲突先停下核实。

A8 · [单一离线候选预登记](2026-12-27-auto-tone.md)：按灰 160 浮点输出动态分配灰阶码值，限制完整调整后的峰值。[实测未过](../../自动调色评测.md#a8-分段峰值候选已停止)，停止。A9 先诊断量化端点和绿色饱和度。

B9 · #105，基于第八轮先分离恢复时整批快照与重建，再用独立进程验证未提交的预留或结果、已发布文件不被认领，保持旧任务只读。

### T6 · Preview.12 收敛

四条线本地整合，验证版本入口、全量 Release 和便携包；先保全本地资料再清理已合入的独立工作区。现场门槛保持，非 RC。
