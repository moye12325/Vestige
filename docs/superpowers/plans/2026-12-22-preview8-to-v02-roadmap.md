# Vestige Preview.8 到 v0.2 路线实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 收口现有可靠性和文档缺口，完成真实 RAW 与干净 Windows 验收，再基于实拍证据决定 RC 和 v0.2 的高频工作流功能。

**Architecture:** Preview.8 只承载可在当前开发环境验证的修复、文档和打包结果。RAW 兼容、自动调色质量及干净 Windows 结果作为独立验收轨道记录；内嵌 RAW 预览先做性能原型，再决定是否进入产品实现。RC 只能在预先定义的现场验收门槛通过后发布。

**Tech Stack:** Windows x64、.NET 10、WPF、C#、SQLite、LibRaw / HurlbertVisionLab.LibRawWrapper、MSTest、GitHub Actions。

## Global Constraints

- 原片保持只读；调色、装裱、恢复和导入失败不能覆盖来源文件。
- 批量恢复继续核对源文件内容，并且已经发布的输出不能被重复写入或错误登记。
- 真实 RAW 样本必须有存储和测试许可；每个结论区分格式识别、解码成功、性能和主观画质。
- 合成 CFA DNG 只验证运行路径，不替代相机样本兼容验收。
- Preview.8 与 RC 是两个发布门槛；未经 #29 和 #30 现场记录，不把 Preview.8 标为 RC。
- LibRaw 的 CDDL 1.0 分发路径与 Vestige 自身许可证分别记录，不从依赖许可证推导项目许可证。
- RAW 内嵌 JPEG 预览缺失、损坏或方向信息异常时，必须能回退到现有 LibRaw 路径。
- 第三阶段功能保持独立、可撤销或可回退，不扩展为全盘图库或图层合成产品。

## 方案决策

- **版本策略：** Preview.8 是代码与文档收口版；RC 是现场证据通过后的独立阶段，不合并成一个标签。
- **项目许可证决定：** Vestige 自身代码采用 MIT，版权行使用 `Copyright (c) 2026 Kane`；该决定独立于 LibRaw 已选的 CDDL 1.0。
- **RAW 浏览策略：** 内嵌 JPEG 仅承担网格和初看加速；1:1 查焦、Auto 和高质量导出继续走完整 LibRaw 路径，并保留回退。
- **v0.2 优先级：** 调色后直接装裱先做；EXIF 排序、格式扩展、显示缩放和预设分享各自先验证需求与边界，再决定是否进入版本范围。

---

## 续做记录（2026-12-23）

- 以本文件为准。`57d0c30` 已包含 Task 1–5 的实现和文档；Task 4 的勾选来自 `preview8-roadmap` 未提交的记录。主工作区早期副本未反映这些进度。
- Task 5 已核对当前版本、文档和 GitHub issue 状态（#14–#19、#21 开放，#20 已关闭）。Task 6 的本地结果和限制见[发行说明](../../releases/v0.1.0-preview.8.md#本地验证2026-12-23)。
- `3e5fc5b` 补齐手册版本、日期和包根目录 `LICENSE` 检查。已用错误版本、缺失/非法日期及移除许可的临时副本复验拒绝路径。
- 第二阶段准备：[Task 7–8 样本目标与接口实验](../../验收/真实RAW验收矩阵.md)、[Task 9 盲评草案](../../自动调色评测.md)、[Task 10 现场清单](../../验收/干净Windows与异常恢复验收.md)。合成探针不算实拍，评分规则待确认。
- 下一步：用正式 Windows workflow 验证候选提交，确认发布后再推送标签 `v0.1.0-preview.8`，核对标签构建、Release 附件和校验值。不以开发机本地包代替正式附件。Task 7–10 的实拍和干净机器验收尚未完成。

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
- `src/Vestige/Imaging/RawDevelopDecoder.cs`、`tests/Vestige.Tests/RawDevelopDecoderTests.cs`：RAW 预览与显影路径。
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

### Task 6：执行 Preview.8 发布门槛

- [x] Release build 成功。
- [x] 完整 Release 测试通过，记录通过、跳过和失败数。
- [x] `tools/check-release-docs.py`、Windows package verification 和 `git diff --check` 通过。
- [x] 发行说明只记入实际跑过的命令和环境；不把实拍 RAW 或干净 Windows 结果从模板推断为通过。
- [ ] 将标签命名为 `v0.1.0-preview.8`；RC 保留到第二阶段验收后再单独决定。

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

- [ ] 先建立可合法保存/测试的 Sony、Canon、Nikon、Fujifilm 样本；DNG 作为独立格式列，不算品牌。
- [ ] 每个样本记录机型、扩展名、压缩模式、尺寸、位深、来源授权、SHA-256、Vestige commit、wrapper/LibRaw 版本、Windows/CPU/内存。
- [ ] 对缩略图、适应窗口、100%、Auto、全尺寸 PNG 导出和装裱分别记录耗时、峰值内存、结果和失败阶段。
- [ ] 将解码成功与主观曝光、颜色、肤色、高光、阴影、方向观察分开记录；不能用扩展名识别或合成 CFA DNG 代替样本验收。
- [ ] 将实际失败记录到支持边界，并在文档中说明目前尚未覆盖的机型/压缩方式。

**Verification:** Every matrix row has source authorization, hash, tested stages and a result or an explicit reason it could not be tested.

### Task 8：先验证 RAW 内嵌 JPEG 预览可行性

**Files:**
- Inspect first: `src/Vestige/Imaging/RawDevelopDecoder.cs` and the pinned wrapper source documented in `THIRD-PARTY-NOTICES.md`.
- Modify only after the API spike proves feasibility: `src/Vestige/Imaging/RawDevelopDecoder.cs` and `tests/Vestige.Tests/RawDevelopDecoderTests.cs`.
- Create a separate GitHub issue for product implementation if the spike passes.

- [ ] 用 #29 的授权样本确认 wrapper 是否提供可用的内嵌预览 API；记录无内嵌预览、预览损坏、方向和色彩配置不同的样本。
- [ ] 对同一批真实文件比较当前 LibRaw 首屏耗时与内嵌预览提取耗时，并记录加载失败比例和预览尺寸。
- [ ] 原型只用于网格/初看；100% 查焦和高质量显影仍使用完整 LibRaw 路径。
- [ ] 无法安全提取时回退到现有 decoder；不改变原片读写权限或调色输出位深。
- [ ] 只有预览方向/色彩正确、实测明显降低首屏耗时、失败回退覆盖充分时才建立产品实现 issue；否则记录不采用的原因。

### Task 9：用真实样本评测 #32 自动基础调色

**Files:** `src/Vestige/Imaging/DevelopAuto.cs`, `tests/Vestige.Tests/DevelopAssistantTests.cs`, `docs/自动调色评测.md`, `docs/使用手册.md` after results are known.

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

- [ ] 在调色保存成功且输出文件落盘后提供“直接去装裱”入口，携带刚保存的输出路径进入装裱窗口。
- [ ] 装裱窗口显示输入文件名及其为调色成片的来源；取消或保存失败时不打开错误目标。
- [ ] 为单张调色到装裱增加端到端 UI/集成测试，验证 16-bit PNG 主体像素仍正确且原片哈希不变。

### Task 12：按价值拆分选片和装裱候选

- [ ] 为 EXIF 拍摄时间排序先定义无 EXIF、时区缺失、同一时间和多机位文件名冲突的排序规则，再实现与测试。
- [ ] 将 WebP 与 HEIC 分开评估：先验证 Windows 解码依赖、授权/分发、方向、色彩、缩略图和全尺寸路径，再分别决定是否创建实现 issue。
- [ ] 通过高 DPI 和不同显示缩放实测决定是否增加字号/缩放偏好；区分系统 DPI 适配缺陷与用户偏好需求。
- [ ] 为装裱预设分享定义版本化格式、输入路径约束、签名/字体资产边界和导入失败行为，再开发导入/导出。
- [ ] 每个功能使用独立 issue 和验收标准；一次只实现一个工作流，未被用户验证的候选保持在 backlog。

## 明确不做

- 不建设全盘图库目录、索引服务或类似 Lightroom Catalog 的后台管理。
- 不做 Photoshop 级图层合成、AI 消除或必须依赖云端模型的功能。
- 不把 macOS 作为当前发布支持平台。

## 执行顺序

1. Task 1、Task 2 完成代码与测试收口。
2. Task 3 审核 #14–#20；Task 4 取得许可证决定；Task 5 同步 Preview.8 文档。
3. Task 6 通过后发布 Preview.8，不宣称 RC。
4. Task 7 建样本基线；Task 8 做内嵌预览可行性测试；Task 9 和 Task 10 在有样本/机器时并行验收。
5. 所有 RC 门槛满足后再发布 RC；Task 11–12 进入 v0.2 backlog，逐项实现。
