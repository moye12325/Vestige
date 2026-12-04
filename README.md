# Vestige

Vestige 是一款面向 Windows 摄影者的本地选片工具。当前开发版可以打开本地 JPG/JPEG 文件夹、自定义网格行列并翻页浏览。完整选片流程见下方设计文档。

一次拍摄回来，把存储卡里的 JPG 和 RAW 完整复制到电脑，或者直接打开已经导入的文件夹。按自己习惯的行列数看照片，用鼠标标记保留或淘汰。遇到难选的两张，放大到 100% 并排比较。确认后把保留的 RAW 交给 Lightroom，或选一张交给 Photoshop。同一目录里配对的索尼 JPG 和 ARW 共用一个标记。

![第一版目标界面草图：3 行 4 列，两张照片已勾选](docs/设计草图/审片工作区-3x4.png)

## 运行开发版

在 Windows 上安装 .NET 10 SDK，然后在仓库根目录运行：

```powershell
dotnet run --project src/Vestige
```

用「打开文件夹」或 Ctrl+O 选择照片文件夹。开发版会扫描子文件夹并按相对路径排序，跳过目录链接。默认显示 2 行 × 3 列，可独立设置行列；用底部按钮或 Page Up / Page Down 翻页。也可以在命令末尾加 `-- "D:\照片"`，启动时直接打开指定目录。

## 打包与发布

推送到 `main` 或提交针对 `main` 的 Pull Request 时，GitHub Actions 会构建 Windows 版本。可在 [Actions](https://github.com/moye12325/Vestige/actions/workflows/windows.yml) 手动运行 **Windows build and release**，在运行详情的 Artifacts 中试下载 `vestige-windows-x64`。

发版时，从要发布的提交创建版本标签并推送。以下示例使用预发布标签：

```powershell
git tag -a v0.1.0-preview.1 -m "Vestige v0.1.0-preview.1"
git push origin v0.1.0-preview.1
```

标签构建成功后，工作流会创建 [GitHub Release](https://github.com/moye12325/Vestige/releases)，附上 Windows x64 便携 ZIP 和 SHA-256 校验文件。带 `-preview.1` 等后缀的版本标为预发布。ZIP 内含 .NET 运行时，下载后解压到同一个目录并运行 `Vestige.exe`。

## 阅读顺序

| 想了解什么 | 文档 |
| --- | --- |
| 一次完整拍摄怎样导入、筛选和交给后期 | [第一版产品需求](docs/第一版产品需求.md) |
| 勾选与保留有何区别，2 × 3、3 × 4 和双图对比分别怎样操作 | [审片工作区设计](docs/审片工作区设计.md) |
| 怎样支持快速浏览，并为后续调色和图层编辑留出空间 | [技术架构与选型](docs/技术架构与选型.md) |
| 每个阶段交付什么，什么时候用真实相机验证 | [第一版开发计划](docs/第一版开发计划.md) |
| 如何复测整卡导入、翻页、标记及双图放大的表现 | [性能验收方案](docs/性能验收方案.md) |

草图里的小尺寸示例图用于讨论操作和布局。索尼机型兼容性、预览尺寸和导入速度仍待实测。项目许可证待定。
