# Windows RAW 审查与 JPG/RAW 回收实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在 Windows/WPF 版本中加入默认关闭但可开启的多品牌 RAW 审查，并在确认淘汰项后将 JPG 与明确匹配 RAW 一起移入 Windows 回收站。

**Architecture:** 保持 Windows/WPF/.NET 10 架构，不进行 macOS 或跨平台重构。使用现有非 RAW WPF 解码路径，RAW 通过 Windows x64 LibRaw .NET 封装独立解码；RAW 扫描、预览和 JPG/RAW 关联都由开关控制，关闭时不访问 RAW 内容。文件操作先生成并复核任务清单，再调用 Windows 回收站 API。

**Tech Stack:** .NET 10 Windows, WPF, SQLite, MSTest, HurlbertVisionLab.LibRawWrapper 1.0.2.3, Windows Shell COM recycle-bin API.

## Global Constraints

- 默认 RAW 审查关闭；关闭时网格、标记、筛选和预览不得打开或解码 RAW。
- RAW 扩展名注册表用于扫描资格和配对识别，不等同于所有机型解码保证。
- JPG/JPEG 与同目录同主文件名的 RAW 只有在候选唯一时才自动配对；歧义不得猜测处理。
- 淘汰标记不立即改动文件；只有复查并明确确认后才执行回收站操作。
- 回收操作必须移入 Windows 回收站，不得直接永久删除。
- 真实相机 RAW 样本不在当前电脑；测试必须明确区分合成/接口测试与真实 RAW 验收。

---

### Task 1: RAW 模式模型、扫描与可持久化设置

**Files:**
- Create: `src/Vestige/Library/ReviewMode.cs`
- Modify: `src/Vestige/Library/FolderCatalog.cs`
- Modify: `src/Vestige/Library/ReviewStore.cs`
- Modify: `src/Vestige/MainWindow.xaml.cs`
- Modify: `src/Vestige/MainWindow.Review.cs`
- Modify: `src/Vestige/MainWindow.xaml`
- Test: `tests/Vestige.Tests/FolderCatalogTests.cs`
- Test: `tests/Vestige.Tests/ReviewStoreTests.cs`

**Interfaces:**
- `ReviewMode` exposes `bool IncludeRaw`.
- `FolderCatalog.Read(string folder, CancellationToken token, bool includeRaw = false)` includes `ImageFormats` always and `RawFormats` only when `includeRaw` is true.
- `ReviewPosition` persists `IncludeRaw` with existing position state and remains backward-compatible with existing SQLite databases.

- [x] **Step 1: Write failing tests** for RAW exclusion by default, RAW inclusion when enabled, RAW-only inclusion when enabled, and persistence of the mode.
- [x] **Step 2: Run the focused tests and verify they fail for missing mode behavior.**
- [x] **Step 3: Implement the mode enum/record, catalog filter, SQLite migration/default, and load/save wiring.**
- [x] **Step 4: Add a header CheckBox labeled `审查 RAW（较慢）`, defaulting to false for old databases, and rescan when toggled.**
- [x] **Step 5: Run focused and full library tests.**


### Task 2: RAW decoder and image preview pipeline

**Files:**
- Modify: `src/Vestige/Vestige.csproj`
- Create: `src/Vestige/Imaging/RawImageDecoder.cs`
- Modify: `src/Vestige/Imaging/ImageThumbnails.cs`
- Modify: `src/Vestige/MainWindow.xaml.cs`
- Test: `tests/Vestige.Tests/RawImageDecoderTests.cs`
- Test: `tests/Vestige.Tests/ReviewBoundaryTests.cs`

**Interfaces:**
- `RawImageDecoder.TryDecode(PhotoFile file, int width, int height, bool actualSize, CancellationToken token)` returns `ImagePreview?` and catches decoder/file failures as an unavailable preview.
- `ImageThumbnails` dispatches to the RAW decoder only when `RawFormats.Supports(extension)` and never sends RAW files to WPF's ordinary decoder.

- [x] **Step 1: Add the LibRaw wrapper package and a failing decoder dispatch test using a synthetic RAW-named unsupported file.**
- [x] **Step 2: Run the focused tests and verify the RAW decode path is not yet present.**
- [x] **Step 3: Implement the x64 LibRaw wrapper adapter with cancellation checks before and after decode, converting the returned `BitmapFrame` to a frozen WPF bitmap and scaling it.**
- [x] **Step 4: Add RAW-specific placeholder/error behavior without causing a folder scan failure.**
- [x] **Step 5: Run build and focused tests; document that synthetic files cannot prove camera RAW compatibility.**


### Task 3: Windows recycle-bin operation and review confirmation UI

**Files:**
- Create: `src/Vestige/Library/RejectedFilePlan.cs`
- Create: `src/Vestige/Library/WindowsRecycleBin.cs`
- Create: `src/Vestige/RejectedFilesWindow.xaml`
- Create: `src/Vestige/RejectedFilesWindow.xaml.cs`
- Modify: `src/Vestige/MainWindow.xaml`
- Modify: `src/Vestige/MainWindow.Review.cs`
- Modify: `src/Vestige/MainWindow.xaml.cs`
- Test: `tests/Vestige.Tests/RejectedFilePlanTests.cs`
- Test: `tests/Vestige.Tests/WindowsRecycleBinTests.cs`

**Interfaces:**
- `RejectedFilePlan.Build(IReadOnlyList<PhotoFile> rejectedImages)` produces JPG paths, unique matched RAW paths, and ambiguity/missing diagnostics without changing files.
- `WindowsRecycleBin.MoveToRecycleBin(IReadOnlyList<string> paths)` moves files through `IFileOperation`/Shell API and reports per-path failure.
- Main window opens a review dialog for rejected items, requires explicit confirmation, then refreshes the folder and keeps failed decisions visible.

- [x] **Step 1: Write failing plan-builder tests for unique JPG+RAW, no RAW, ambiguous RAW, missing JPG, and RAW-only exclusion.**
- [x] **Step 2: Run focused tests and verify failure.**
- [x] **Step 3: Implement plan builder with execution-time re-scan and no guessing.**
- [x] **Step 4: Implement Windows recycle-bin adapter behind an internal interface; test path validation and non-destructive planning without requiring a real user recycle operation.**
- [x] **Step 5: Add `复查淘汰项` and confirmation dialog; show counts and skipped ambiguities.**
- [x] **Step 6: Execute only confirmed safe paths, report partial failures, refresh catalog and review state.**
- [x] **Step 7: Run focused and full tests.**


### Task 4: Documentation, release metadata, and acceptance boundaries

**Files:**
- Modify: `README.md`
- Modify: `TODO.md`
- Modify: `docs/需求对齐分析.md`
- Modify: `docs/第一版产品需求.md`
- Create: `docs/releases/v0.1.0-preview.3.md`

- [ ] **Step 1: Document RAW mode default-off behavior, decoder limitations, and Windows-only recycle behavior.
- [ ] **Step 2: Document that no real camera RAW samples were available for this validation.
- [ ] **Step 3: Run Markdown link/diff checks and prepare release notes.

### Task 5: Verification and delivery

**Files:**
- Modify: `.github/workflows/windows.yml` only if package/runtime validation needs the RAW native dependency.

- [ ] **Step 1: Run Release tests.
- [ ] **Step 2: Run Release build.
- [ ] **Step 3: Run `git diff --check` and inspect the complete diff.
- [ ] **Step 4: Commit the implementation.
- [ ] **Step 5: Push branch and `main` as authorized by the user.
- [ ] **Step 6: Create and push the next prerelease tag only after local verification.
- [ ] **Step 7: Confirm GitHub Actions build/release success and report exact tag, commit, and artifact.

## Integration review and evidence (2026-12-10)

- Added isolated STA/WPF workflow coverage: default RAW off, mode persistence restored before scanning, RAW-only switch, JPG/RAW comparison and 100%, cancelled confirmation with page load preserved, confirmed temporary JPG/RAW recycling and catalog refresh.
- Independent review reproduced permanent deletion of an over-quota sparse fixture with recycle flags alone. Added `FOF_WANTNUKEWARNING` plus a mandatory thread-local Shell dialog veto; a fresh 1 TB logical sparse fixture stays at its original path, followed by successful ordinary recycling.
- Revalidate remaining decisions before each per-file recycle; if JPG changes to Kept during RAW recycling, preserve JPG and report partial completion.
- Extracted package smoke exercises native LibRaw with original generated CFA DNG; actual camera compatibility/quality/performance remain unverified.
- Publish includes third-party notices/licenses and hash-verified source archives; Visual C++ v14 x64 runtime is an explicit prerequisite for RAW.
