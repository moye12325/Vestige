[![Vestige](docs/设计草图/vestige-cover.jpg)](https://moye12325.github.io/Vestige/)

**简体中文**　/　[English](README.en.md)

# 从一整张存储卡，选到一张值得分享的照片

Vestige 是 Windows 上的开源摄影工作台。把照片复制到电脑，用键盘选片、放大比焦，再把选中的一张调色、装裱，另存为新文件。全程可以离线，不需要账号。

**[下载 Windows x64 便携版](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.12/Vestige-v0.1.0-preview.12-win-x64.zip)**　·　[产品官网](https://moye12325.github.io/Vestige/)　·　[60 秒实操](https://moye12325.github.io/Vestige/#film)　·　[使用手册](docs/使用手册.md)　·　[Wiki](https://github.com/moye12325/Vestige/wiki)

[![Vestige 审片网格，六张风光样片，左上第一张为当前焦点](site/assets/review.webp)](site/assets/review.webp)

## 第一次选片，先试两张 JPEG

应用支持简体中文与 English，首次跟随系统显示语言。可在「文件 → Language / 语言」随时切换并重启生效，按 `F1` 打开对应语言的离线手册（[英文离线帮助](docs/guide.en.md)）。

1. **打开。** Windows 10 / 11 x64 上完整解压 ZIP，运行 `Vestige.exe`。按 `Ctrl + O` 打开照片文件夹。照片还在卡上？用「文件 → 读卡器导入…」复制，核对结果后再退卡。
2. **比焦。** 单击勾选两张，按 `C` 并排看，`1` 看原大，`S` 切换同步缩放。按 `Esc` 回到网格。取消勾选后，用方向键移动，按 `P` 保留、`X` 标记淘汰、`U` 恢复待定。
3. **出片。** 只勾选一张，点「调色」。`Ctrl + U` 试自动调色，`Y` 对照原图，`Ctrl + S` 保存副本。保存 PNG 后点「直接去装裱」，加上边框，勾选 JPEG 再保存一份。去「成片库」按装裱筛选，打开最终副本核对标题和拍摄信息。

[<img src="site/assets/compare.webp" alt="两张照片并排比较" width="49%">](site/assets/compare.webp) [<img src="site/assets/finish.webp" alt="为调色后的副本添加边框与署名" width="49%">](site/assets/finish.webp)

**标记不等于删除。** 网格有勾选时，标记会作用于所有勾选项，包括其他页。「复查淘汰项」检查整个目录，还可能列出同名 RAW。确认前逐组核对；只走 Windows 回收站，不会回退到永久删除。`Ctrl + Z` 只能撤销标记，不能恢复文件。

**接下来想做什么？** [找同名 RAW](docs/使用手册.md#raw-原片调色) · [加签名](docs/使用手册.md#装裱与署名) · [分清 PNG 和 JPEG](docs/使用手册.md#保存与画质) · [换电脑前备份](docs/使用手册.md#数据备份与迁移) · [15 秒动图](site/demo.gif)

## 下载前须知

预发布 [v0.1.0-preview.12](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.12) · [SHA-256 校验文件](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.12/Vestige-v0.1.0-preview.12-win-x64.zip.sha256) · [发行说明](docs/releases/v0.1.0-preview.12.md)

- **机型。** 默认先看普通图片，按目录开启「审查 RAW」。只想调某张 JPEG 的同名原片？用「处理 → 调色 RAW 原片…」。识别扩展名不代表所有压缩模式都能解码，可[查询机型](https://moye12325.github.io/Vestige/#cameras)或查看[实拍记录](docs/验收/真实RAW验收矩阵.md)。
- **输出。** 默认 PNG，RAW 调色可输出每通道 16 位 sRGB；分享可选体积更小的 8 位 JPEG。调色、RAW 显影、装裱和签名仍属实验功能。请保留原片备份。
- **数据。** 审片和编辑记录留在 `%LOCALAPPDATA%\Vestige`，成片默认放在「图片 → Vestige」。换电脑前先[备份本机记录](docs/wiki/备份与迁移.md)，照片另行复制。按 `F1` 可打开离线手册。

<details>
<summary>如何校验便携包？</summary>

将 ZIP 和校验文件放在同一文件夹。在该目录打开 PowerShell，比较两行中的 SHA-256。不同就不要运行。包内已带运行库，请勿单独移动 EXE。

```powershell
Get-FileHash .\Vestige-v0.1.0-preview.12-win-x64.zip -Algorithm SHA256
Get-Content .\Vestige-v0.1.0-preview.12-win-x64.zip.sha256
```

</details>

## 从源码构建与开发

Windows x64 · .NET 10 SDK · Visual C++ x64 运行库（RAW）· Python 3（文档检查）

```powershell
dotnet run --project src/Vestige
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release
python -X utf8 tools/check-release-docs.py
```

遇到问题？[提交 Issue](https://github.com/moye12325/Vestige/issues) 时请附系统版本、`F1` 显示的版本和复现步骤，不要上传私人原片。提交 PR 前请读[协作规则](AGENTS.md)与[当前进度](TODO.md)。

[实施路线图](docs/superpowers/plans/2026-12-22-preview8-to-v02-roadmap.md) · [测试与打包](.github/workflows/windows.yml) · [网站维护](site/README.md) · [样片来源](docs/设计草图/素材说明.md)

Vestige 源码采用 [MIT](LICENSE)。LibRaw 按 CDDL 1.0 分发；依赖、许可和对应源码见[第三方声明](THIRD-PARTY-NOTICES.md)。

文档更新：2026-12-31。当前预览版：[v0.1.0-preview.12](docs/releases/v0.1.0-preview.12.md)。
