# Your first photo in Vestige

[English overview](../README.en.md) · [简体中文手册](使用手册.md) · [Watch the 60-second walkthrough with English captions](https://moye12325.github.io/Vestige/en.html#film)

This walkthrough covers the Windows x64 preview [v0.1.0-preview.12](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.12). Start with copies of a few JPEGs. You can finish this exercise without a card reader, a RAW file or an internet connection after download.

**Language:** Preview.12 includes English menus and [offline help](guide.en.md). On first launch it follows your Windows display language (Simplified Chinese on Chinese Windows, English otherwise), or switch under **File → Language / 语言 → English** and restart. Switching language does not rename existing folders or files; output subfolder names (`调色` / `装裱`) and file suffixes (`-调色` / `-装裱`) stay fixed in Chinese across both languages.

![File menu and Language submenu with System default, 简体中文 and English](设计草图/guide-language-en.webp)

The illustrations use the English **development build** with [public sample photos](设计草图/素材说明.md). Press `F1` for the instructions that match your installed build. The two menu panels are shown together; the folder path is hidden.

## 1. Get the portable build

Download the [Windows ZIP](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.12/Vestige-v0.1.0-preview.12-win-x64.zip) and [SHA-256 file](https://github.com/moye12325/Vestige/releases/download/v0.1.0-preview.12/Vestige-v0.1.0-preview.12-win-x64.zip.sha256) to the same folder. Skip the “Source code” archives. Open PowerShell in that folder:

```powershell
Get-FileHash .\Vestige-v0.1.0-preview.12-win-x64.zip -Algorithm SHA256
Get-Content .\Vestige-v0.1.0-preview.12-win-x64.zip.sha256
```

Compare the two 64-character hashes, ignoring case. If they differ, stop and download again. On Windows 10 or 11 x64, choose **Extract All**, then launch `Vestige.exe` from the extracted folder. Keep the bundled runtime and DLLs alongside the app.

## 2. Open a shoot

Press `Ctrl + O` or click **Open folder** (`打开文件夹`). Subfolders are included. `Ctrl + Shift + O` or **Open photo** (`打开图片`) starts from a single photo in its folder; you can also drag and drop a folder or image onto the main window. `Esc` stops a scan.

Using a memory card instead? Choose **File → Import from card…** (`文件 → 读卡器导入…`). Select the card root to include files outside DCIM, and a separate destination on your computer. Check for conflicts, failures and unfinished items before ejecting. Click **Review imported photos** (or open the **copy**, not the card) to continue.

![Six photos in the review grid, the first two checked, with a checked count of two](设计草图/guide-grid-en.webp)

## 3. Compare, then flag

Click the first photo once. Click a second photo. With **exactly two** checked, press `C` to compare. Linked zoom and pan (`S`) starts on by default. Use `[` and `]` to switch sides, `1` (or `Ctrl + 1`) to inspect at 100%, `F` (or `0`) to fit, `+` / `-` to zoom, and `F11` for fullscreen. `Esc` exits fullscreen first and then returns to the grid.

![Two views of the lake, the left side active, with Keep, Reject and Clear for each side](设计草图/guide-compare-en.webp)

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

For this walkthrough, check just your favorite JPEG. In Preview.12, checking more than one disables **Develop**. In the development build, checking multiple JPEG or RAW photos limits the filmstrip to those photos in grid order. Click **Develop** (`调色`). Press `Ctrl + U` for **Auto**, adjust **Exposure** (`曝光`), and press `Y` (Side by side), `Alt + Y` (Stacked), `Shift + Y` (Split), or `\` (Original) to compare. `Z` inspects detail, `Tab` toggles sidebars, and `Ctrl + Z` undoes the last adjustment here.

Here is the result after Auto and the first **Save copy** in step 5. Look for **Frame now** beside **Open folder** at the bottom.

![Develop with adjusted exposure and highlights, a saved PNG and Frame now available](设计草图/guide-edit-en.webp)

**Prefer the RAW?** With a JPEG selected, use **Process → Develop matching RAW…** (`处理 → 调色 RAW 原片…`). Verify the filename. If there is no unique match, choose **File → Choose RAW to develop…** (`文件 → 选择 RAW 调色…`) or **Process → Choose another RAW…** (`处理 → 另选 RAW 调色…`). **Review RAW** (`审查 RAW`) enables RAW review for the folder; it is off by default. JPEG and RAW decisions are separate. Support depends on the camera and compression mode. [Search the camera tests](https://moye12325.github.io/Vestige/en.html#cameras) for samples, not a blanket compatibility guarantee.

## 5. Save, frame and share

**Development build, not Preview.12:** For a border without developing first, click **Frame** in the grid or **Frame…** on the active photo in large view or compare. JPEG, PNG and decodable local RAW work directly. To include edits and a crop without an intermediate file, click **Frame current edits…** in Develop. Pick the layout and output format in Frame and press `Ctrl + S`. To keep an unframed copy too, use the Preview.12 steps below, replacing **Frame now** with **Frame saved copy**.

1. Press `Ctrl + S` (**Save copy** / `保存副本`) and wait for completion. Editing history alone is not an image file. PNG is the default; leave extra space for 16-bit RAW exports.
2. Right after a single export finishes in Develop, click **Frame now** (`直接去装裱`) in the bottom bar to open that exact saved PNG or JPEG directly in Frame—or open **Output library** (`成片库`) in the main window to locate it. The default root is `Pictures → Vestige`, changeable via **File → Set output root…** (`文件 → 设置成片根目录…`).
3. You can also open **Process → Frame…** (`处理 → 装裱…`) from the main window and use **Choose another photo…** (`另选照片…`) to pick an exported PNG (Preview.12 cannot frame the original RAW directly). Pick one of the 6 Frame samples or 12 layouts, optionally open **Create signature…** (`生成签名…`) or **Manage brand logos…** (`管理品牌标识…`), then press `Ctrl + S` (**Save copy**) to save another copy. Choose JPEG (quality 95) for a smaller, lossy file.
4. Open the final copy from the output library. Check the image, caption and visible camera details before sharing the file yourself. Vestige does not upload photos. Opening the manufacturer’s terms or downloading a logo is optional and requires a connection.

![Frame with a Gallery layout, custom title and signature, and Save copy at the bottom](设计草图/guide-frame-en.webp)

Scroll down the right panel. **Sample values** are examples, not evidence of the camera used. Replace them or hide them before exporting.

![Frame sidebar showing Create signature, Shooting details and Manage brand logos](设计草图/guide-details-en.webp)

### Optional: sign a print or add a logo

In Frame, choose **Create signature…**, type a name and select **On photo** (`Ctrl + P`). Check the size against the actual border and the close-up, then choose **Use signature**. Saving the signature alone does not export the framed photo.

![Signature studio: an Echo signature on the lake print and a magnified view](设计草图/guide-signature-en.webp)

Prefer a camera badge? **Manage brand logos…** shows what is installed. If you do not have permission to use a manufacturer's logo, keep the text fallback. No download is needed for that.

![Brand logos showing Not installed, camera text fallback and unchecked download permission](设计草图/guide-logos-en.webp)

## If something looks wrong

- **The photo is too large to share?** Open the **Frame** result in **Output library**. The PNG in `调色` is a separate developed copy. For a smaller final file, keep the PNG and save a JPEG from Frame; do not repeatedly re-encode a JPEG. A frame can add pixels. Check the dimensions and file size of the actual attachment.
- **Hiding the caption for privacy?** It does not remove embedded camera details or the capture date. See [Save and share](guide.en.md#save-and-share) before sending a copy.
- **No RAW thumbnails?** Check **Review RAW** (`审查 RAW`). A listed extension does not guarantee decoding. Try the matching JPEG and see the [camera test log](验收/真实RAW验收矩阵.md).
- **Save button disabled?** Wait for the preview or active export to finish, and turn off **Original** (`\`), mask drawing, or mask overlay (or **Show original** in Frame).
- **Need to move to another PC?** Use **File → Export full backup…** (`文件 → 导出完整备份…`) to export a `.vbackup` of local records. Copy your photos and exports separately. **File → Restore full backup…** (`文件 → 恢复完整备份…`) automatically writes a safety backup before restoring; review merge versus overwrite before confirming.
- **Need help?** `F1` opens the offline manual in your active UI language and shows your build in the title bar. Include the build, Windows version and reproduction steps in an [issue](https://github.com/moye12325/Vestige/issues), without private images, paths or serial numbers. See also the [release notes](releases/v0.1.0-preview.12.md) and [sample credits](设计草图/素材说明.md).
