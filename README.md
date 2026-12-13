# Vestige

Vestige 是面向 Windows x64 的本地选片工具，采用 .NET 10、WPF 和 SQLite。

现有普通图片审片功能继续保留：JPG/JPEG、PNG、BMP、GIF、TIFF 的网格浏览，单张或批量标记待定／保留／淘汰，撤销、状态筛选、关闭后继续，以及单图和双图对比、100% 查看。GIF 和多页 TIFF 分别显示首帧和首页。

当前预览版 **`v0.1.0-preview.4`** 已发布；实现与限制见[发行说明](docs/releases/v0.1.0-preview.4.md)。发布不代表真实照片、干净 Windows 或性能验收完成。

![第一版目标界面草图：3 行 4 列，两张照片已勾选](docs/设计草图/审片工作区-3x4.png)

## 打开照片与审查 RAW

先使用读卡器或其他工具把 JPG 和 RAW 完整复制到电脑，完成后再拔卡。Vestige 当前打开已有本地文件夹；**整卡导入、断点重试和复制冲突处理尚未实现**。

用「打开文件夹」或 Ctrl+O 选择照片目录。Windows 文件夹选择器只显示子文件夹，进入目标目录后点「选择文件夹」即可。也可用「打开图片」或 Ctrl+Shift+O 打开一张图片并定位到其所在文件夹。应用递归扫描子目录，跳过目录链接，按相对路径稳定排序。

「审查 RAW（较慢）」对首次打开的文件夹默认关闭，设置按文件夹持久化。关闭时只浏览受支持的非 RAW 图片，不打开注册表识别的 RAW，也不提取其内嵌预览。开启后，识别的 RAW 各自成为独立审片项，**包括只有 RAW 的照片**；同一组 JPG 和 RAW 分别显示、分别保存决定。关闭再开启不会把 JPG 的决定复制给 RAW，标记 JPG 本身不会触发关联 RAW 的解码。

RAW 缩略图、适应窗口预览和 100% 查看使用独立的 LibRaw 解码路径。RAW 传感器尺寸 `RawWidth × RawHeight` 上限为 **7200 万像素**，超过上限不处理；100% 使用处理后图像的完整像素。此限制不表示已经验证大文件性能。ARW、CR2/CR3、NEF/NRW、RAF、ORF/ORI、RW2、PEF、DNG 等多品牌扩展名由[注册表](src/Vestige/Library/RawFormats.cs)识别；**扩展名登记不是所有品牌、机型、压缩模式或文件的解码保证**。普通 TIFF 与少数相机 RAW 共用 `.TIF/.TIFF`，本版仍按普通 TIFF 浏览，不自动把 TIFF 当作 RAW 伴侣。

默认网格为 2 行 × 3 列，行列可独立设置。单击勾选，双击或 Enter 看大图；勾选恰好两张后点「对比」或按 C。对比支持同步缩放和平移、单侧调整和 100%。Esc 返回网格；方向键定位，空格勾选，P / X / U 标记，Ctrl+Z 撤销当前会话的最近一次标记。审片决定、浏览位置和 RAW 模式保存在 `%LOCALAPPDATA%\Vestige\review.db`。**淘汰标记只保存决定**，移动文件须经过下方独立确认。

## 确认后回收淘汰 JPG 与关联 RAW

复查淘汰项后打开回收确认窗口，核对每组 JPG/JPEG 与 RAW 的**完整绝对路径**、组数和实际文件数，取消不动文件。文件操作准备时重新扫描同目录、同主名的 RAW，大小写不敏感；双方唯一才自动关联，不跨目录或按近似名称猜测。没有 RAW 的 JPG 可单独列入，缺失情况会显示。

多个 JPG/JPEG 或 RAW 候选、文件变化或路径不安全、关联 RAW 已标记为保留时，整组跳过。确认后、执行前再次核对文件身份、关联和审片决定，清单只能缩小，不能自动加入未经确认的新文件。每组先回收 RAW，再回收 JPG；RAW 失败时保留 JPG，逐文件显示失败或跳过原因。操作不是事务：RAW 已回收而 JPG 失败时不会自动回滚，应根据结果复查，并在需要时从 Windows 回收站恢复。

本版仅使用 Windows 原生回收站处理**本地固定磁盘**上的普通文件；网络盘、可移动介质和不安全路径不在支持范围。Vestige 只将已确认的照片移入系统回收站，**不会清空回收站、永久删除其中已有项目或替用户管理回收站**；恢复或永久删除由用户在 Windows 中自行决定。回收站不可用或未确认成功时报告错误，不回退为永久删除；该 recycle-only 路径已通过包含约 1 TB 文件保留场景的测试。Ctrl+Z 只撤销审片决定，不恢复已回收文件。

RAW-only、RAW 独立项以及 PNG 等其他非 JPEG 图片的淘汰决定仍会保存；**本版回收窗口只处理 JPG/JPEG 组**，其他淘汰项保留文件并列入诊断。保留项 RAW 复制给 Lightroom、选择 JPG／RAW 交给 Photoshop 尚未实现；调色、裁切、画笔、蒙版、图层及可编辑版本留待后续规划。

## 装裱与分享副本（开发版）

此功能在当前源码中，已发布的 `v0.1.0-preview.4` 尚未包含。选中当前照片或在当前页勾选多张，点击顶部「装裱」。优先使用勾选的 JPG/JPEG，混选时跳过其他格式。没有符合条件的照片时会打开文件选择器。也可以在装裱窗口用「另选照片」直接打开后期成片。

- 「画廊」默认按短边留白 4%，可添加署名。「相机铭牌」可独立开关机身、镜头、焦距、光圈、快门、ISO，缺失项自动省略。「摄影画册」提供标题与题注。这些版式都可调边宽和纸色。
- 「毛玻璃」将照片色彩延伸至外框，主图保持清晰。默认边宽 10%，雾度 6 级，可在 1–10 级间调节。切回其他版式时恢复原边宽。
- 「取色卡」逐张提取最多五种颜色。「胶片」在黑框下方用琥珀色标出照片在本次列表中的序号。两者都可添加题注。
- 右侧六张小样用当前照片展示各版式的示例效果。用方向键切换选项，实际调整结果以左侧大图为准。
- 用「上一张」「下一张」逐张预览。「对照原图」只切换预览，取消对照后可另存。批量共用版式和文字，每张独立读取参数。文字过长会提示调整。
- 选择「另存当前」或「另存全部」，指定目录，核对清单后点「开始另存」。同批重名、已有同名 JPEG 或对应 RAW 的目标会跳过。取消时保留已经写好的副本，并显示每张的结果。
- 输入上限为 7200 万像素。导出保留照片完整尺寸，向外扩展画布，输出 `原名-装裱.jpg`（JPEG 质量 95，sRGB）。不复制原图 EXIF，所选参数会作为画面文字显示。不读取关联 RAW，不写审片决定，不覆盖文件。建议选独立输出目录，避免下次扫描时把副本也列入网格。

[装裱窗口截图](docs/设计草图/装裱工作区.jpg) · [三种新风格对照](docs/设计草图/装裱新风格对照.jpg) · [四组样片对照与评审记录](docs/装裱设计与参考作品.md#开发版打样记录)

## 下载与开发

当前预览版 `v0.1.0-preview.4` 的 Windows x64 附件可从 [GitHub Releases](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.4) 获取，包括 `Vestige-v0.1.0-preview.4-win-x64.zip` 和同名 `.sha256`。解压整个目录后运行 `Vestige.exe`；便携包包含 .NET 运行时。发布包核验及已知限制见[发行说明](docs/releases/v0.1.0-preview.4.md)。

**便携包运行环境：** Windows x64，完整解压后直接运行 `Vestige.exe`。preview.4 随包提供 .NET 运行时和 RAW 所需的官方 Microsoft Visual C++ x64 CRT，无需另行安装 SDK、.NET 或 VC++ 运行库。不要只复制 EXE，也不要从系统目录补 DLL。CRT 来自 GitHub runner 的 Visual Studio 官方 REDIST 目录，构建时核对 Microsoft 签名和 x64 架构，文件版本与 SHA-256 保存在包内 `vc-runtime-manifest.json`。从源码开发 RAW 功能仍需本机具有兼容的 Visual C++ 运行库。

在 Windows 安装 .NET 10 SDK：

```powershell
dotnet run --project src/Vestige
# 也可指定目录：
dotnet run --project src/Vestige -- "D:\照片"
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
dotnet build src/Vestige/Vestige.csproj --configuration Release
```

Windows workflow 在 PR/main 构建、手动打包和标签发布前运行测试，打包流程生成便携 ZIP 与 SHA-256 并检查解压启动。每次 PR/main、手动和标签构建都执行实际打包及解压验收：RAW 缩略图／预览／完整分辨率解码、SQLite 读写、依赖实际加载路径、缺失 CRT 拒绝，以及应用隐藏启动。未通过不上传软件包或发布。真实照片与干净 Windows 人工验收仍未完成。

## 验证范围与依赖许可

自动化覆盖扫描、模式持久化、独立决定、撤销、解码边界、文件关联及回收准备／失败处理。有效的程序生成 CFA DNG 已通过原生 LibRaw 运行时测试，验证适应窗口与完整分辨率像素输出；这是真正的 CFA DNG，**不是把 BMP 改扩展名**。改名位图只用于拒绝不支持格式的边界测试。

目前本地没有真实相机文件样本。真实 JPG/RAW 的方向、色彩、压缩变体、机型兼容性、首屏、翻页、100% 等待和内存、干净 Windows 仍需验证；recycle-only 回收路径已通过包含约 1 TB 文件保留场景的测试，不作真实使用性能承诺。

RAW 依赖 `HurlbertVisionLab.LibRawWrapper 1.0.2.3`：包装层为 MIT，内含的 LibRaw 202502 快照另有 LGPL 2.1／CDDL 1.0 双许可。本项目对该 LibRaw 组件选择 CDDL 1.0 分发路径，许可原文、固定版本源码和分发材料见 [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md)。这些第三方许可不授予 Vestige 自身代码许可证；**项目代码许可证仍待确定**。项目已配置将声明和 `third-party-licenses/` 原文复制到 publish；CI 自动下载、校验两份固定源码并放入 ZIP 的 `third-party-sources/`。完整 ZIP 的独立下载、哈希和内容复核状态见[发行说明](docs/releases/v0.1.0-preview.4.md)。

## 阅读顺序

| 内容 | 文档 |
| --- | --- |
| 最新需求、当前交付范围和未来工作 | [第一版产品需求](docs/第一版产品需求.md) |
| 装裱打样、边框水印和批量导出 | [装裱设计与参考作品](docs/装裱设计与参考作品.md) |
| 当前实现与需求的偏差 | [需求对齐分析](docs/需求对齐分析.md) |
| 已完成项、待办和发布条件 | [功能清单](TODO.md) |
| 当前预览版 | [preview.4 发行说明](docs/releases/v0.1.0-preview.4.md) |
| 依赖出处、许可和源码获取 | [第三方声明](THIRD-PARTY-NOTICES.md) |
| 待实测项目与记录方法 | [性能验收方案](docs/性能验收方案.md) |

[审片工作区设计](docs/审片工作区设计.md)、[交互规格](docs/第一版交互规格.md)、[技术架构](docs/技术架构与选型.md)和[开发计划](docs/第一版开发计划.md)保留部分早期规划；RAW 与回收范围以本文件、最新产品需求及 preview.4 说明为准。草图中的小图用于讨论界面，不构成真实相机验证材料。

Adobe DNG SDK 1.4 的原始 MIT 通知已补齐，包来源与固定构建源码的证据见[第三方声明](THIRD-PARTY-NOTICES.md)。.NET Runtime 的 `LICENSE.TXT`、`THIRD-PARTY-NOTICES.TXT`／`LICENSE`，以及 Microsoft.Data.Sqlite 和 SQLitePCLRaw 的许可原文均显式保存在 `third-party-licenses/`，并由 publish 内容规则复制到包内；不要求另行开展完整 SBOM。
