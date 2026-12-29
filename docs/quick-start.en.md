# Your first photo in Vestige

[English overview](../README.en.md) · [简体中文手册](使用手册.md) · [Watch the 15-second tour](../site/demo.gif)

This walkthrough covers the Windows x64 preview [v0.1.0-preview.11](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.11). Start with copies of a few JPEGs. You can finish this exercise without a card reader, a RAW file or an internet connection after download.

**English interface included:** Preview.11 includes English menus and [offline help](guide.en.md) (following Windows display language by default, or switch under **File (文件) → Language / 语言 → English** and restart). Switching language does not change existing file or folder names. Screenshots below still show earlier Chinese review captures alongside the English Develop workspace.

<details>
<summary>Preview the English Develop workspace</summary>

![Development build with the English controls for exposure, contrast and white balance](设计草图/develop-en.webp)

</details>

## 1. Get the portable build

Download the [Windows ZIP](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.11/Vestige-v0.1.0-preview.11-win-x64.zip) and [SHA-256 file](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.11/Vestige-v0.1.0-preview.11-win-x64.zip.sha256) to the same folder. Skip the “Source code” archives. Open PowerShell in that folder:

```powershell
Get-FileHash .\Vestige-v0.1.0-preview.11-win-x64.zip -Algorithm SHA256
Get-Content .\Vestige-v0.1.0-preview.11-win-x64.zip.sha256
```

Compare the two 64-character hashes, ignoring case. If they differ, stop and download again. On Windows 10 or 11 x64, choose **Extract All**, then launch `Vestige.exe` from the extracted folder. Keep the bundled runtime and DLLs alongside the app.

## 2. Open a shoot

Press `Ctrl + O` or click **打开文件夹** (Open folder). Subfolders are included. `Ctrl + Shift + O` starts from a single photo in its folder. `Esc` stops a scan.

Using a memory card instead? Choose **文件 → 读卡器导入…** (File → Import from card). Select the card root to include files outside DCIM, and a separate destination on your computer. Check for conflicts, failures and unfinished items before ejecting. Open the **copy**, not the card, to continue.

![Review grid with two checked photos](../site/assets/pick1.webp)

## 3. Compare, then flag

Click the first photo once. Click a second photo. With **exactly two** checked, press `C` to compare. Use `[` and `]` to switch sides, `1` to inspect at 100%, `F` to fit, and `S` to toggle synchronized zoom and pan. `Esc` returns to the grid.

![Side-by-side comparison](../site/assets/compare.webp)

Click checked photos again to uncheck them. Now move with the arrow keys and try these flags:

| Key | On screen | What happens |
| --- | --- | --- |
| `P` | 保留 | Keep the shot. |
| `X` | 淘汰 | Mark as rejected. The file stays in place. |
| `U` | 待定 | Return to undecided. |
| `Ctrl + Z` | 撤销 | Undo the last flag change, not a file operation. |

In the grid, any checked photos take precedence over the focused photo, **including checks on other pages**. During comparison, flags apply to the active side.

You do not need **复查淘汰项** (Review rejects) for this walkthrough. It checks the whole folder and may also list paired RAW files. Only confirm after checking all paths and backing up. Recycling requires a local fixed drive. Restore recycled files from the Windows Recycle Bin.

## 4. Develop a copy

Check only your favorite JPEG. Click **调色** (Develop). Press `Ctrl + U` for a starting point, adjust **曝光** (Exposure), and press `Y` to compare before and after. `Z` inspects detail. `Ctrl + Z` undoes the last adjustment here.

![Develop window with the photograph on the left and adjustments on the right](../site/assets/edit.webp)

**Prefer the RAW?** With a JPEG selected, use **处理 → 调色 RAW 原片…** (Process → Develop matching RAW). Verify the filename. If there is no unique match, choose **文件 → 选择 RAW 调色…** (File → Choose RAW). **审查 RAW** enables RAW review for the folder; it is off by default. JPEG and RAW decisions are separate. Support depends on the camera and compression mode. [Search the camera tests](https://moye12325.github.io/Vestige/en.html#cameras) for samples, not a blanket compatibility guarantee.

## 5. Save, frame and share

1. Press `Ctrl + S` (**保存副本**, Save a copy) and wait for completion. Editing history alone is not an image file. PNG is the default; leave extra space for 16-bit RAW exports.
2. Back in the main window, **成片库** (Output library) lets you locate the exported file. The default root is Pictures → Vestige. Change future destinations with **文件 → 设置成片根目录…** (File → Set output root).
3. For a border, open **处理 → 装裱…** (Process → Frame). Choose **另选照片…** (Choose another photo) and open the exported PNG, not the original RAW. Select a layout, then press `Ctrl + S` to save another copy. Choose JPEG for a smaller, lossy file.
4. Open the final copy from the output library. Check the image, caption and visible camera details before sharing the file yourself. Vestige does not upload it.

![Framing workspace showing the finished print layout](../site/assets/finish.webp)

## If something looks wrong

- **No RAW thumbnails?** Check **审查 RAW**. A listed extension does not guarantee decoding. Try the matching JPEG and see the [camera test log](验收/真实RAW验收矩阵.md).
- **Need to move to another PC?** Use **文件 → 导出完整备份…** to export a `.vbackup` of local records. Copy your photos and exports separately. **恢复完整备份…** restores records; review merge versus overwrite before confirming.
- **Need help?** `F1` opens the offline manual in your active UI language and shows your build. Include the build, Windows version and reproduction steps in an [issue](https://github.com/moye12325/Vestige/issues), without private images, paths or serial numbers. See also the [release notes](releases/v0.1.0-preview.11.md) and [sample credits](设计草图/素材说明.md).
