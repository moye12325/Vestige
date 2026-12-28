<div align="center">

<img src="src/Vestige/Assets/Vestige.png" alt="Vestige Logo" width="88" height="88" />

# Vestige

**From camera to final frame.**

Import, cull, edit and frame your photos offline on Windows x64.

[简体中文](README.md) | **English**

**[Website](https://moye12325.github.io/Vestige/en.html) · [Download for Windows x64](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.9) · [Quick start](#quick-start)**

[![Release](https://img.shields.io/badge/release-v0.1.0--preview.9-315FA1?style=flat-square)](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.9)
[![Windows CI](https://img.shields.io/github/actions/workflow/status/moye12325/Vestige/windows.yml?branch=main&label=Windows%20CI&style=flat-square)](https://github.com/moye12325/Vestige/actions/workflows/windows.yml)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D6?style=flat-square)](docs/releases/v0.1.0-preview.9.md)
[![Stack](https://img.shields.io/badge/.NET%2010-WPF%20%7C%20SQLite%20%7C%20LibRaw-512BD4?style=flat-square)](src/Vestige/Vestige.csproj)
[![License](https://img.shields.io/badge/license-MIT-2EA44F?style=flat-square)](LICENSE)

[Vision](#vision--ideal-workflow) · [Screenshots](#interface-preview) · [Features & Specs](#features--specifications) · [Quick Start](#quick-start) · [Privacy](#privacy-offline-first--local-data) · [FAQ](#faq) · [Roadmap](#roadmap--verification-status) · [Development](#building-from-source--contributing)

</div>

---

> [!NOTE]
> **Current Preview**: [`v0.1.0-preview.9`](docs/releases/v0.1.0-preview.9.md) (Windows x64 portable package, **not RC yet**). The in-app UI and detailed documentation are currently written in **Simplified Chinese**, with an offline user guide built into the app (`F1`). Develop, RAW rendering, Framing, and Signature Studio are experimental preview capabilities.

> [!IMPORTANT]
> **Read-Only Originals & Quality Preservation**: Vestige never modifies original camera files. Edits are stored non-destructively; exports render full-size copies from the source file (lossless PNG by default, 16-bit per channel sRGB PNG for RAW). Always keep independent backups of your originals and recipes.

---

## Vision & Ideal Workflow

> **Vestige — From camera to finished photos, ready to share right after a shoot.**

Vestige is **not** trying to rebuild Lightroom, **not** trying to become Photoshop, and **not** just another plain image viewer. It solves one everyday problem for photography enthusiasts: **after a full day of shooting, how do you get a set of satisfying, share-ready photos with the least time and fewest steps?**

You shouldn't need to master complex post-processing or bounce between three separate apps just to cull, polish, frame, and share. At the same time, photographers who want deeper control still have manual adjustments, local masks, and clean Lightroom / Photoshop handoff — **keep simple things effortless, and give complex needs real choices.**

```text
       📷 Shoot Complete
               ↓
      Import Camera Card
               ↓
         Fast Culling
   Reject · Compare · Keep
               ↓
       One-Click Develop
   Auto Tone · AI Retouch*
               ↓
       One-Click Framing
  Templates · Auto EXIF · Sign
               ↓
          Quick Save
  Share-Ready* · Lossless Archive
               ↓
       Share with Friends
```

> *Note: This diagram represents Vestige's target workflow. The current preview already delivers card import, culling & comparison, safe recycle-only cleanup, auto/manual develop, direct-to-framing handoff, and lossless PNG / JPEG export. Items marked `*` (AI portrait retouching and purpose-based save presets) are still in planning and offline evaluation — see [TODO.md](TODO.md).*

### How Vestige Fits Alongside Existing Tools

| Dimension | Vestige | Lightroom Classic / Capture One | Built-in OS Image Viewer | Mobile Framing Apps |
| --- | --- | --- | --- | --- |
| **Primary Goal** | End-to-end post-shoot culling, light develop & framing | Heavy professional RAW editing & catalog DAM | Basic file viewing | Adding frames after transferring to phone |
| **Setup & Friction** | Open any local folder directly — no catalog lock-in | Catalog creation & preview import overhead | Fast to open, no culling/export loop | Cross-device transfer & compression loss |
| **JPG + RAW Safe Cleanup** | Independent flags + full-path & SHA-256 verification + native Recycle Bin | Supported inside catalog workflows | Rarely handles paired RAW safely | Not supported |
| **Light Edit + Framing + Signature** | Built-in auto/manual develop + 12 framing styles + local signature studio | No built-in gallery framing / signature generator | None | Framing only, no native 16-bit pipeline |
| **Pro Software Handoff** | Copy kept RAWs for Lightroom / open JPG or paired RAW in Photoshop | Is the heavy editor itself | Minimal | Disconnected |

---

## Why Vestige

- **Simple by default, capable when needed**: One-click culling, auto tone, and framing templates out of the box — plus point curves, HSL, color grading, local masks, RAW develop, and Lightroom/Photoshop handoff when you want full control.
- **Folder-first, zero catalog lock-in**: Built with .NET 10, WPF, and SQLite. Recursively scans local directories (skipping directory links) and persists review state and scroll position per folder.
- **Safety-first file handling**: Rejecting a photo only records a decision. Cleanup requires explicit full-path review and SHA-256 verification, using **Windows native Recycle Bin only** — never falling back to permanent deletion and never emptying your Recycle Bin.
- **Privacy-safe exports**: Exports retain only whitelisted shooting EXIF (camera, lens, focal length, aperture, shutter, ISO, capture date) and automatically strip GPS coordinates, serial numbers, MakerNote, thumbnails, and stale orientation tags.
- **Portable & self-contained**: The Windows x64 ZIP ships with the .NET runtime and Microsoft-signed Visual C++ x64 CRT — extract and run `Vestige.exe` with no extra installers.

---

## Interface Preview

![Review, compare, edit and frame in Vestige](site/demo.gif)

15-second sequence of Preview.9 screenshots, not a real-time recording. [Photo credits](docs/设计草图/素材说明.md). The desktop UI and offline manual are in Chinese.

| Review | Compare |
| :---: | :---: |
| ![Review](site/assets/review.webp) | ![Compare](site/assets/compare.webp) |
| **Edit** | **Frame** |
| ![Edit](site/assets/edit.webp) | ![Frame](site/assets/frame.webp) |

> *Note: Preview images above illustrate layout and framing styles and do not represent real-camera compatibility or color validation.*

---

## Features & Specifications

### Workflow Overview

| Stage | Capabilities | Current Status & Boundaries |
| --- | --- | --- |
| **1. Card Import** | Copies whole card or subfolder preserving directory tree (JPG, RAW, video, hidden files); estimates free space; resumable with content verification; never overwrites differing files | Available; physical card-unplug field test pending |
| **2. Review, Sort & Compare** | JPG/JPEG, PNG, BMP, GIF (first frame), TIFF (first page); adjustable grid rows/columns, row-by-row wheel scroll, single & side-by-side synchronized 100% zoom, relative-path or JPEG EXIF capture-time sort, P/X/U flags, filters, undo & resume | Core flow stable; multi-DPI & long-session benchmarks pending |
| **3. Optional RAW Review** | Per-folder toggle (off by default); independent LibRaw decode path including RAW-only files; separate decisions from paired JPGs | 72 MP sensor limit; extension registry does not guarantee every camera/compression mode |
| **4. Safe Recycle Cleanup** | Full-folder rejected review with absolute paths & SHA-256 checks; recycles paired RAW before JPG; supports standalone RAW-only and non-JPEG items | Local fixed drives & Windows native Recycle Bin only |
| **5. Pro Handoff** | Copy uniquely matched RAWs of kept JPGs for Lightroom import; open chosen JPG or paired RAW in verified local Photoshop | Handoff logic tested; external app launch field check pending |
| **6. Develop Studio (Preview)** | JPEG & explicit RAW develop; Auto Tone (`Ctrl+U`), Auto WB, interactive histogram, RGB/channel point curves, HSL, 3-way grading, crop, brush/gradient masks, snapshots, `.vestige-edit` recipes, batch sync/export & direct-to-framing button | Experimental preview; outputs 16-bit sRGB PNG for RAW |
| **7. Framing & Signature Studio (Preview)** | 6 instant presets, 12 frame styles with unified 6-slot layout, EXIF auto-read/override, 8 aspect-ratio canvas pads, on-demand brand logo manager (Sony/Canon/Nikon/FUJIFILM/Leica), local cursive/handwriting/seal signature generator (PNG/SVG), single & batch export | Experimental preview; preserves 16-bit subject pixels from 16-bit PNGs |
| **8. Output Library, Recovery & Backup** | Tracks source-to-output lineage; per-item persistent batch tasks resumable after restart; full `.vbackup` export & merge/overwrite restore with automatic pre-restore safety backup | Available; cross-device & hard-power-loss field tests pending |

### Technical Specifications

| Item | Specification |
| --- | --- |
| **OS** | Windows 10 / 11 x64 (macOS / Linux not on current roadmap) |
| **Standard Formats** | `JPG` / `JPEG`, `PNG`, `BMP`, `GIF` (first frame), `TIFF` (first page) |
| **RAW Registry Extensions** | `ARW`, `CR2`, `CR3`, `NEF`, `NRW`, `RAF`, `ORF`, `ORI`, `RW2`, `PEF`, `DNG`, etc. (see [RawFormats.cs](src/Vestige/Library/RawFormats.cs)); `.TIF/.TIFF` treated as regular TIFF |
| **Resolution Limits** | RAW sensor & framing input up to **72 MP**; framed canvas up to **150 MP** (max edge 65,535 px); PNG signature overlay ≤ 16 MB & ≤ 16 MP |
| **Export Bit Depth** | Lossless **PNG** by default (16-bit sRGB for RAW develop; 8-bit PNG for 8-bit inputs); optional **8-bit JPEG (quality 95)** |
| **Metadata Whitelist** | Keeps camera, lens, focal length, aperture, shutter, ISO, capture date; strips GPS, serial numbers, MakerNote, thumbnails, stale Orientation |

---

## Quick Start

### Portable Download (Recommended)

1. Download `Vestige-v0.1.0-preview.9-win-x64.zip` and `Vestige-v0.1.0-preview.9-win-x64.zip.sha256` from [GitHub Releases](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.9) (do not download Source code).
2. Verify the SHA-256 checksum in PowerShell:
   ```powershell
   Get-FileHash .\Vestige-v0.1.0-preview.9-win-x64.zip -Algorithm SHA256
   Get-Content  .\Vestige-v0.1.0-preview.9-win-x64.zip.sha256
   ```
3. Extract the **entire archive** into a dedicated folder and run `Vestige.exe` (press `F1` anytime for the built-in offline guide).

> The portable ZIP bundles both the self-contained .NET runtime and official Microsoft-signed Visual C++ x64 CRT (`vc-runtime-manifest.json`). Do not copy `Vestige.exe` alone or mix system DLLs.

### Essential Shortcuts

| Context | Shortcut | Action |
| --- | --- | --- |
| **Global** | `Ctrl+O` / `Ctrl+Shift+O` / `F1` | Open folder / Open single image / Offline manual |
| **Review Grid** | `Arrows` / `Space` / `P` `X` `U` / `Enter` / `C` / `Ctrl+Z` | Navigate / Check / Keep, Reject, Pending / Viewer / Compare 2 / Undo |
| **Viewer & Compare** | `Ctrl+Wheel` / `1` / `F` / `[` `]` / `S` / `F11` / `Esc` | Zoom / 1:1 / Fit / Switch active side / Sync zoom / Fullscreen / Back |
| **Develop** | `Ctrl+U` / `Ctrl+Shift+U` / `Ctrl+S` / `\` / `Y` / `Z` / `J` | Auto Tone / Auto WB / Save Copy / Original / Split / 100% / Clipping |
| **Framing & Signature** | `Ctrl+S` / `Ctrl+G` / `Ctrl+P` | Save framed copy / Compare 14 signatures / Photo proof |

---

## Privacy, Offline-First & Local Data

- **Offline by default, zero telemetry, no account required**: All importing, culling, recycling, developing, framing, and signature generation happen locally on your machine.
- **Explicit network access only**: Network calls occur solely when you opt in and click download/terms inside the Brand Logo Manager, fetching only the chosen vendor logo file without sending any photo or EXIF data.
- **Local data directory**: Review decisions, develop history, framing presets, output index, and settings live in `%LOCALAPPDATA%\Vestige` and can be backed up/restored as `.vbackup` archives.
- **Clean uninstall**: Delete the extracted app folder and `%LOCALAPPDATA%\Vestige`. Your original photos and exported copies remain untouched.

---

## FAQ

<details>
<summary><b>Does pressing X (Reject) delete files immediately?</b></summary>

No. Rejecting only saves a decision in SQLite. Files are moved only after you open the Rejected Review confirmation window, inspect full absolute paths, and confirm — and only to the **Windows Recycle Bin** (never permanent deletion).
</details>

<details>
<summary><b>Why are my RAW files hidden by default when opening a folder?</b></summary>

RAW Review defaults to off per folder to keep everyday browsing fast. Toggle "审查 RAW" in the top bar to view and flag RAWs independently, or use "处理 → 调色 RAW 原片" on any paired JPEG to develop its matching RAW directly.
</details>

<details>
<summary><b>Why aren't brand logos bundled inside the package?</b></summary>

To respect vendor trademarks, Vestige ships no third-party camera logos. You can import your own authorized PNG or download official logos on demand after confirming usage rights.
</details>

<details>
<summary><b>Is macOS or Linux supported?</b></summary>

Vestige currently focuses exclusively on Windows x64 (WPF + native Recycle Bin and Explorer integration). macOS and Linux are outside the current roadmap.
</details>

---

## Roadmap & Verification Status

- **Delivered (Preview.1 – Preview.9)**: Whole-card import & retry, folder culling & side-by-side 100% compare, JPEG EXIF capture-time sort, optional LibRaw RAW review, recycle-only paired/standalone cleanup, Lightroom/Photoshop handoff, Develop Studio + local masks, 12-style Framing & Signature Studio, Develop-to-Framing handoff, persistent batch recovery, output library, and `.vbackup` migration.
- **Path to RC (In Progress)**: Multi-brand real RAW compatibility & performance matrix ([#29](https://github.com/moye12325/Vestige/issues/29)), clean Windows & physical card reader verification ([#30](https://github.com/moye12325/Vestige/issues/30)), real-photo Auto Tone evaluation ([#32](https://github.com/moye12325/Vestige/issues/32)).
- **Next Horizon**: Embedded JPEG preview acceleration for RAW culling, purpose-based save presets (Share-Ready vs Lossless Archive), natural AI portrait retouching, high-DPI UI scaling, and WebP/HEIC evaluation. Track live progress in [TODO.md](TODO.md).

---

## Building from Source & Contributing

### Requirements & Commands
- Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/), compatible Visual C++ x64 runtime (for RAW development), and Python 3 (for release doc checks).

```powershell
dotnet run --project src/Vestige
dotnet build src/Vestige/Vestige.csproj --configuration Release
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
python -X utf8 tools/check-release-docs.py
```

### Contributing
- Report bugs or feature ideas via [GitHub Issues](https://github.com/moye12325/Vestige/issues) with OS version, Vestige version (`F1`), and reproduction steps (please never upload private original photos).
- Before opening a PR, please read [AGENTS.md](AGENTS.md) and [TODO.md](TODO.md), add isolated regression tests, and ensure full Release tests and `tools/check-release-docs.py` pass.

---

## Acknowledgments & Licensing

Built with [.NET / WPF](https://github.com/dotnet/wpf), [LibRaw](https://www.libraw.org/) & [LibRawWrapper](https://github.com/HurlbertVisionLab/LibRawWrapper), [SQLite / Microsoft.Data.Sqlite](https://www.sqlite.org/), and Adobe DNG SDK 1.4.

- **Vestige source code**: Licensed under the [MIT License](LICENSE).
- **RAW decoding component**: Uses `HurlbertVisionLab.LibRawWrapper 1.0.2.3` (MIT wrapper) bundling a `LibRaw 202502` snapshot (LGPL 2.1 / CDDL 1.0 dual-licensed; Vestige distributes it under the **CDDL 1.0** path). CI verifies and bundles pinned source archives under `third-party-sources/` in release ZIPs.
- **Third-party notices**: Full license texts, provenance, and pinned source records are provided in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and `third-party-licenses/`.
