# Vestige

Vestige 是一款面向 Windows 摄影者的本地选片工具。当前预览版支持浏览 JPG/JPEG、PNG、BMP、GIF 和 TIFF，可逐张或批量标记保留、淘汰、待定，也可以放大单图或并排比较两张。GIF 和多页 TIFF 分别显示首帧和首页。完整选片流程见下方设计文档。

当前审片按扩展名浏览受支持的图片，决定保存在每张审片图片上。网格、大图和双图对比不会打开已识别的 RAW 扩展名文件，也不提取其内嵌预览；只有这类 RAW 的目录不会产生审片项。扩展名检查不鉴定文件内容；少数相机 RAW 与普通 TIFF 共用 `.TIF/.TIFF`，当前会按 TIFF 扫描和解码，这是默认审片边界的已知限制。添加或移除配对 RAW 不会改变 JPG 的审片决定；绑定关系只在后续确认文件操作时使用。

计划中的完整流程是：通过读卡器把 JPG 和 RAW 完整复制到电脑，复制完成后拔卡；审片后，经复查和确认，将淘汰图片与明确匹配的 RAW 一起回收，或把保留图片关联的 RAW 复制给 Lightroom，也可明确选择 JPG 或 RAW 交给 Photoshop。**整卡导入、断点重试、冲突处理、回收和后期交接尚未实现。** 开发版已提供独立的 JPG/JPEG 与同目录同名主流 RAW 扩展名（如 ARW、CR3、NEF、RAF、ORF、RW2、DNG）的元数据关联查询，尚未接入这些文件操作或界面；扩展名识别不等于 RAW 解码支持，也不保证覆盖所有机型。默认不审查 RAW；用户要求的“审查 RAW”开关、RAW 扫描和解码仍待单独实现。

![第一版目标界面草图：3 行 4 列，两张照片已勾选](docs/设计草图/审片工作区-3x4.png)

## 下载试用

本次版本为 `v0.1.0-preview.2`，变化与未实现功能见[发行说明](docs/releases/v0.1.0-preview.2.md)。

从 [GitHub Releases](https://github.com/moye12325/Vestige/releases) 下载 Windows x64 便携 ZIP，解压整个包后运行 `Vestige.exe`。包内含 .NET 运行时。

勾选恰好两张图片，再点底栏「对比」或按 C。对比默认同步，点「100%」可拖动比较细节。关闭同步后，先点击要调整的一侧，再更换缩放或拖动。每侧的保留、淘汰和待定按钮各自生效，Esc 返回原来的网格页。使用状态筛选时，改变标记后的筛选结果会在返回网格时更新。

## 运行开发版

在 Windows 上安装 .NET 10 SDK，然后在仓库根目录运行：

```powershell
dotnet run --project src/Vestige
```

用「打开文件夹」或 Ctrl+O 选择照片文件夹。Windows 的文件夹选择器只显示子文件夹，进入目标目录后直接点「选择文件夹」即可。也可以用「打开图片」或 Ctrl+Shift+O 点选一张图片，Vestige 会浏览它所在的文件夹并定位到该图。

开发版会扫描子文件夹并按相对路径排序，跳过目录链接。默认显示 2 行 × 3 列，可独立设置行列；用底部按钮或 Page Up / Page Down 翻页。也可以在命令末尾加 `-- "D:\照片"`，启动时直接打开指定目录。

单击缩略图即可勾选或取消勾选，点几张就能批量标记。把鼠标移到图片上，可以直接标记这一张。双击或按 Enter 看大图，支持适应窗口和 100% 查看，Esc 返回原页并保留原有勾选。键盘也支持方向键移动、空格勾选，P / X / U 标记保留、淘汰和待定，Ctrl+Z 撤销当前会话最近一次标记。标记和浏览位置保存在 `%LOCALAPPDATA%\Vestige\review.db`，重开同一文件夹会恢复。淘汰只记录筛选决定，原文件留在磁盘上。

## 自动化验证

在 Windows 上安装 .NET 10 SDK 后，运行：

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
dotnet build src/Vestige/Vestige.csproj --configuration Release
```

测试直接引用应用代码，覆盖目录递归扫描、格式过滤、排序、元数据和目录链接跳过，以及 SQLite 浏览位置、标记持久化、批量冲突回滚和撤销状态恢复。每个存储测试都显式传入独立的临时数据库路径，结束时清理，不使用个人审片数据库。新增测试覆盖 RAW-only 排除、格式伪装下的解码拒绝、RAW 文件锁定时的 JPG 标记，以及同目录关联、歧义和状态独立性。用于解码边界的 1 × 1 合成 BMP 不代表真实相机样本；UI、真实照片解码和性能仍按[性能验收方案](docs/性能验收方案.md)另外验证。

Windows workflow 在普通构建、手动打包和标签发布前都会运行这组测试，测试失败会阻止后续打包与发布。

## 打包与发布

推送到 `main` 或提交针对 `main` 的 Pull Request 时，GitHub Actions 会运行回归测试并构建 Windows 版本。可在 [Actions](https://github.com/moye12325/Vestige/actions/workflows/windows.yml) 手动运行 **Windows build and release**，在运行详情的 Artifacts 中试下载 `vestige-windows-x64`。

发版时，从要发布的提交创建版本标签并推送。以下示例使用预发布标签：

```powershell
git tag -a v0.1.0-preview.2 -m "Vestige v0.1.0-preview.2"
git push origin v0.1.0-preview.2
```

标签构建成功后，工作流会创建 [GitHub Release](https://github.com/moye12325/Vestige/releases)，附上 Windows x64 便携 ZIP 和 SHA-256 校验文件。带 `-preview.1` 等后缀的版本标为预发布。ZIP 内含 .NET 运行时，下载后解压到同一个目录并运行 `Vestige.exe`。

## 阅读顺序

| 想了解什么 | 文档 |
| --- | --- |
| 一次完整拍摄怎样导入、筛选和交给后期 | [第一版产品需求](docs/第一版产品需求.md) |
| 勾选与保留有何区别，2 × 3、3 × 4 和双图对比分别怎样操作 | [审片工作区设计](docs/审片工作区设计.md) |
| 每个动作的鼠标入口、键盘入口、反馈和边界 | [第一版交互规格](docs/第一版交互规格.md) |
| 怎样支持快速浏览，并为后续调色和图层编辑留出空间 | [技术架构与选型](docs/技术架构与选型.md) |
| 每个阶段交付什么，什么时候用真实相机验证 | [第一版开发计划](docs/第一版开发计划.md) |
| 哪些功能已实现，哪些反馈和功能待处理 | [功能清单](TODO.md) |
| 当前实现是否偏离最新需求，本次纠正了什么 | [需求对齐分析](docs/需求对齐分析.md) |
| 如何复测整卡导入、翻页、标记及双图放大的表现 | [性能验收方案](docs/性能验收方案.md) |

草图里的小尺寸示例图用于讨论操作和布局。真实相机 JPG 的方向与性能、文件关联及未来导入速度仍待实测；当前默认不加载已识别的 RAW，也不做 RAW 预览兼容性承诺；RAW 审查开关仍未实现，之后需要单独的解码支持和实机验证。项目许可证待定。
