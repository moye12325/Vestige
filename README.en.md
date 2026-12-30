[![Vestige](docs/设计草图/vestige-cover.jpg)](https://moye12325.github.io/Vestige/en.html)

[简体中文](README.md)　/　**English**

# From a full memory card to one photograph worth sharing

Vestige is an open-source photo workspace for Windows. Copy a shoot, compare focus at 100%, then develop and frame your pick without overwriting the original. Work offline, without an account.

**[Download for Windows x64](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.11/Vestige-v0.1.0-preview.11-win-x64.zip)**　·　[Website](https://moye12325.github.io/Vestige/en.html)　·　[Tour (15&nbsp;s)](site/demo.gif)　·　[English quick start](docs/quick-start.en.md)

[![Vestige’s review grid showing six landscapes with the first photo in focus](site/assets/review.webp)](site/assets/review.webp)

## Try it with two JPEGs

Preview.11 includes **English and Simplified Chinese** menus plus [offline help](docs/guide.en.md). On first launch it follows your Windows display language (Simplified Chinese on Chinese Windows, English otherwise), or choose **File → Language / 语言 → English** and restart. The [illustrated guide](docs/quick-start.en.md) walks through the first shoot step by step.

1. **Open a shoot.** Extract the entire ZIP on Windows 10 or 11 x64. Launch `Vestige.exe` and press `Ctrl + O` to open a folder. For a memory card, choose 文件 → 读卡器导入… (File → Import from card). Verify the copy before ejecting.
2. **Compare focus.** Click two photos to check them. Press `C` for a side-by-side view, `1` for actual pixels and `S` to toggle linked zoom. Press `Esc` to return. Clear the checkmarks, then use the arrow keys and `P` to keep, `X` to reject or `U` to clear a flag.
3. **Export a copy.** Check one photo and click 调色 (Develop). Try `Ctrl + U` for automatic adjustments, `Y` for before and after, and `Ctrl + S` to export. Open the resulting PNG in 装裱 (Frame) to add a border. 成片库 (Output library) links exports back to the originals.

[<img src="site/assets/compare.webp" alt="Inspect two shots side by side" width="49%">](site/assets/compare.webp) [<img src="site/assets/finish.webp" alt="Frame and sign an exported copy" width="49%">](site/assets/finish.webp)

**Rejecting is not deleting.** Grid flags apply to all checked items, even on other pages. 复查淘汰项 (Review rejects) checks the whole folder and can include matching RAW files. Inspect every group before confirming. Vestige only uses the Windows Recycle Bin; it never falls back to permanent deletion. `Ctrl + Z` undoes a flag, not a file operation.

## Before you download

Pre-release [v0.1.0-preview.11](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.11) · [SHA-256 checksum](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.11/Vestige-v0.1.0-preview.11-win-x64.zip.sha256) · [Release notes (Chinese)](docs/releases/v0.1.0-preview.11.md)

- **Camera support.** RAW review is opt-in per folder. You can also open a JPEG’s matching RAW directly. File extensions alone don’t guarantee support for every compression mode. [Search tested samples](https://moye12325.github.io/Vestige/en.html#cameras) or see the [camera test log (Chinese)](docs/验收/真实RAW验收矩阵.md).
- **Output.** PNG is the default, with 16-bit sRGB per channel for RAW development. Choose 8-bit JPEG for smaller files. Development, framing and signatures are experimental. Keep a separate backup of your originals.
- **Local data.** Decisions and edits stay in `%LOCALAPPDATA%\Vestige`. Exports go to Pictures → Vestige by default. [Back up the records](docs/wiki/备份与迁移.md) and copy photos separately when moving computers. `F1` opens the offline manual in your active UI language.

## Build from source

Windows x64 · .NET 10 SDK · Visual C++ x64 runtime for RAW · Python 3 for documentation checks

```powershell
dotnet run --project src/Vestige
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release
python -X utf8 tools/check-release-docs.py
```

## Contributing

[Report a problem](https://github.com/moye12325/Vestige/issues) with your Windows version, the build shown under `F1` and steps to reproduce. Never attach private originals. Before opening a PR, check the [working agreements](AGENTS.md) and [current tasks](TODO.md).

[Roadmap](docs/superpowers/plans/2026-12-22-preview8-to-v02-roadmap.md) · [Build and packaging](.github/workflows/windows.yml) · [Website](site/README.md) · [Photo credits](docs/设计草图/素材说明.md)

Vestige source code is licensed under [MIT](LICENSE). LibRaw is distributed under CDDL 1.0. See the [third-party notices](THIRD-PARTY-NOTICES.md) for dependencies, licenses and source archives.
