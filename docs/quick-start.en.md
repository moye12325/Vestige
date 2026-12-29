# Your first photo in Vestige

[English overview](../README.en.md) · [简体中文手册](使用手册.md) · [Watch the 15-second tour (Preview.9 Chinese UI)](../site/demo.gif)

This walkthrough covers the Windows x64 preview [v0.1.0-preview.11](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.11). Start with copies of a few JPEGs. You can finish this exercise without a card reader, a RAW file or an internet connection after download.

**English interface included:** Preview.11 includes English menus and [offline help](guide.en.md). On first launch it follows your Windows display language (Simplified Chinese on Chinese Windows, English otherwise), or switch under **File → Language / 语言 → English** and restart. Switching language does not rename existing folders or files; output subfolder names (`调色` / `装裱`) and file suffixes (`-调色` / `-装裱`) stay fixed in Chinese across both languages.

<!-- TODO: 补充英文界面 File → Language / 语言 子菜单截图（展示 System default / 简体中文 / English 选项） -->

## 1. Get the portable build

Download the [Windows ZIP](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.11/Vestige-v0.1.0-preview.11-win-x64.zip) and [SHA-256 file](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.11/Vestige-v0.1.0-preview.11-win-x64.zip.sha256) to the same folder. Skip the “Source code” archives. Open PowerShell in that folder:

```powershell
Get-FileHash .\Vestige-v0.1.0-preview.11-win-x64.zip -Algorithm SHA256
Get-Content .\Vestige-v0.1.0-preview.11-win-x64.zip.sha256
```

Compare the two 64-character hashes, ignoring case. If they differ, stop and download again. On Windows 10 or 11 x64, choose **Extract All**, then launch `Vestige.exe` from the extracted folder. Keep the bundled runtime and DLLs alongside the app.

## 2. Open a shoot

Press `Ctrl + O` or click **Open folder** (`打开文件夹`). Subfolders are included. `Ctrl + Shift + O` or **Open photo** (`打开图片`) starts from a single photo in its folder; you can also drag and drop a folder or image onto the main window. `Esc` stops a scan.

Using a memory card instead? Choose **File → Import from card…** (`文件 → 读卡器导入…`). Select the card root to include files outside DCIM, and a separate destination on your computer. Check for conflicts, failures and unfinished items before ejecting. Click **Review imported photos** (or open the **copy**, not the card) to continue.

<!-- TODO: 更新英文界面审片网格截图（替换当前 Preview.9 中文截图 pick1.webp，展示已勾选 2 张照片及英文菜单/筛选栏） -->
![Review grid with two checked photos (Preview.9 Chinese UI)](../site/assets/pick1.webp)

## 3. Compare, then flag

Click the first photo once. Click a second photo. With **exactly two** checked, press `C` to compare. Linked zoom and pan (`S`) starts on by default. Use `[` and `]` to switch sides, `1` (or `Ctrl + 1`) to inspect at 100%, `F` (or `0`) to fit, `+` / `-` to zoom, and `F11` for fullscreen. `Esc` exits fullscreen first and then returns to the grid.

<!-- TODO: 更新英文界面双图并排对比截图（替换当前 Preview.9 中文截图 compare.webp，展示 Compare side by side 与 Keep / Reject / Clear 按钮） -->
![Side-by-side comparison (Preview.9 Chinese UI)](../site/assets/compare.webp)

Click checked photos again to uncheck them. Now move with the arrow keys (or hover a card to click `✓` / `×` / `○`) and try these flags:

| Key | Button (English / 中文) | What happens |
| --- | --- | --- |
| `P` | Keep / 保留 | Keep the shot. |
| `X` | Reject / 标记淘汰 | Mark as rejected. The file stays in place. |
| `U` | Clear / 待定 | Return to **Unflagged**. |
| `Ctrl + Z` | Undo / 撤销 | Undo the last flag change, not a file operation. |

In the grid, any checked photos take precedence over the focused photo, **including checks on other pages**. During comparison, flags apply to the active side.

You do not need **Review rejects** (`复查淘汰项`) for this walkthrough. It checks the whole folder and may also list paired RAW files (groups whose paired RAW is marked Keep are skipped). Only confirm after checking all paths and backing up. Recycling requires a local fixed drive. Restore recycled files from the Windows Recycle Bin.

## 4. Develop a copy

Check only your favorite JPEG (checking two or more disables **Develop**; opening one photo automatically loads all developable photos in the current filter into the bottom filmstrip). Click **Develop** (`调色`). Press `Ctrl + U` for **Auto**, adjust **Exposure** (`曝光`), and press `Y` (Side by side), `Alt + Y` (Stacked), `Shift + Y` (Split), or `\` (Original) to compare. `Z` inspects detail, `Tab` toggles sidebars, and `Ctrl + Z` undoes the last adjustment here.

<!-- TODO: 更新完整英文界面调色截图（包含已调色效果及保存后的 Frame now 按钮状态；当前先展示实机英文调色界面 develop-en.webp） -->
![Develop window in English with controls for exposure, contrast and white balance](设计草图/develop-en.webp)

**Prefer the RAW?** With a JPEG selected, use **Process → Develop matching RAW…** (`处理 → 调色 RAW 原片…`). Verify the filename. If there is no unique match, choose **File → Choose RAW to develop…** (`文件 → 选择 RAW 调色…`) or **Process → Choose another RAW…** (`处理 → 另选 RAW 调色…`). **Review RAW** (`审查 RAW`) enables RAW review for the folder; it is off by default. JPEG and RAW decisions are separate. Support depends on the camera and compression mode. [Search the camera tests](https://moye12325.github.io/Vestige/en.html#cameras) for samples, not a blanket compatibility guarantee.

## 5. Save, frame and share

1. Press `Ctrl + S` (**Save copy** / `保存副本`) and wait for completion. Editing history alone is not an image file. PNG is the default; leave extra space for 16-bit RAW exports.
2. Right after a single export finishes in Develop, click **Frame now** (`直接去装裱`) in the bottom bar to open that exact saved PNG or JPEG directly in Frame—or open **Output library** (`成片库`) in the main window to locate it. The default root is `Pictures → Vestige`, changeable via **File → Set output root…** (`文件 → 设置成片根目录…`).
3. You can also open **Process → Frame…** (`处理 → 装裱…`) from the main window and use **Choose another photo…** (`另选照片…`) to pick an exported PNG (not the original RAW). Pick one of the 6 Frame samples or 12 layouts, optionally open **Create signature…** (`生成签名…`) or **Manage brand logos…** (`管理品牌标识…`), then press `Ctrl + S` (**Save copy**) to save another copy. Choose JPEG (quality 95) for a smaller, lossy file.
4. Open the final copy from the output library. Check the image, caption and visible camera details before sharing the file yourself. Vestige does not upload photos (only optional brand-logo downloads in **Manage brand logos…** access the network when you explicitly click download).

<!-- TODO: 更新英文界面装裱工作区截图（替换当前 Preview.9 中文截图 finish.webp，展示英文 Frame 工作区、版式、签名/品牌标识入口与 Save copy 按钮） -->
![Framing workspace showing the finished print layout (Preview.9 Chinese UI)](../site/assets/finish.webp)

<!-- TODO: 补充英文界面签名工坊（Signature Studio / On photo 照片试签）与品牌标识管理（Manage brand logos）截图 -->

## If something looks wrong

- **No RAW thumbnails?** Check **Review RAW** (`审查 RAW`). A listed extension does not guarantee decoding. Try the matching JPEG and see the [camera test log](验收/真实RAW验收矩阵.md).
- **Save button disabled?** Wait for the preview or active export to finish, and turn off **Original** (`\`), mask drawing, or mask overlay (or **Show original** in Frame).
- **Need to move to another PC?** Use **File → Export full backup…** (`文件 → 导出完整备份…`) to export a `.vbackup` of local records. Copy your photos and exports separately. **File → Restore full backup…** (`文件 → 恢复完整备份…`) automatically writes a safety backup before restoring; review merge versus overwrite before confirming.
- **Need help?** `F1` opens the offline manual in your active UI language and shows your build in the title bar. Include the build, Windows version and reproduction steps in an [issue](https://github.com/moye12325/Vestige/issues), without private images, paths or serial numbers. See also the [release notes](releases/v0.1.0-preview.11.md) and [sample credits](设计草图/素材说明.md).
