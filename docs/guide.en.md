# Vestige offline guide · Windows x64

## First photo

Extract the entire portable package, keep its libraries together, then run Vestige.exe. Start with copies of a few JPEGs. RAW processing, editing, framing and signatures are experimental.

1. Press Ctrl+O and choose a folder. Double-click a photo to inspect it. Press P to keep, X to reject or U to clear a flag. These keys do not move files.
2. Select just one JPEG. Open Develop, press Ctrl+U for a starting point, then adjust exposure. Press Y to compare.
3. Press Ctrl+S to save a copy. Find it in the output library. To add a border, open the saved file in Frame and save another copy.

Press F1 in review, Develop or Frame for help. The title bar shows your build. Press Esc to close this guide.

Language: File → Language / 语言. Choose English, 简体中文 or System default and restart Vestige. System default uses Simplified Chinese for Chinese Windows display languages and English otherwise. This preference stays on this PC. Existing output paths and file suffixes do not change. The Preview.9 download predates language selection.

## Import and open

For a memory card, select Import from card in File. Choose the card root to include files outside DCIM, then choose a separate folder on the computer. Check the plan and available space. Use the same locations to retry an interrupted transfer. Matching files are verified; different files with the same name are not overwritten. Check conflicts, failures and pending items before ejecting the card. Keep another backup.

Ctrl+O opens a folder including subfolders, skipping directory links. Ctrl+Shift+O starts from a file in its folder. Esc stops a scan. Review supports JPEG, PNG, BMP, the first GIF frame and the first TIFF page. RAW review is optional per folder. Open the copy on your computer, not the card.

## Review and compare

Use arrows to focus, Space or a click to check, Enter or double-click to inspect. In the grid, checked photos take priority over focus, even on other pages. Return to all photos to review hidden checks before acting. With nothing checked, flagging advances through the shoot. Ctrl+Z undoes flag changes from this session, not file operations. Switch back to all photos if a filter hides a flagged photo.

Check exactly two photos and press C. Use [ and ] to choose the active side. Flags apply only to that side and do not advance. Press S for linked zoom and pan, 1 for actual pixels, F to fit and Esc to return. Wait for full detail before judging focus.

Capture time sorting uses JPEG camera time without timezone or clock correction. Files without a usable timestamp, including RAW files, come last. Reopening the folder restores path order.

## Backup

Use the full backup command in File to save local records to a .vbackup archive. Store it privately: records can include paths and editing history. It is not a backup of originals or exports. Copy those separately. Back up the destination before restoring. Merge keeps local conflicts; overwrite replaces local data. Read the counts and warnings before confirming. A review-only backup is not a full backup.

If a moved file matches an existing edit history by content, check the old and new paths before confirming migration. Ambiguous matches are not applied automatically.

## RAW originals

With a JPEG selected, open the RAW command under Process. Check the proposed filename. If no unique match exists, choose the RAW file directly under File. Enabling RAW review shows JPEG and RAW separately, with independent flags. A recognized extension does not guarantee decoding. Support varies with camera, firmware and compression mode.

Vestige uses camera white balance and 16-bit sRGB for RAW development. The preview and histogram use a smaller image. Export decodes again at full size. A camera JPEG may look different. Adjustments cannot recover highlights already clipped by decoding.

## Develop

Start with a JPEG or decodable RAW. Ctrl+U computes exposure, contrast, highlights, shadows, whites, blacks, vibrance and saturation from the original preview. Repeating it replaces those eight values but preserves white balance, curves, masks and crop. Undo with Ctrl+Z and redo with Ctrl+Y.

Use Y to compare, Z for detail and drag to pan. Drag a crop and release to apply. Use gradients or brush masks for local light and color. Switch back to global adjustments for controls that are unavailable on a layer. Save a .vestige-edit recipe to reuse adjustments on other photos.

Local history is not an exported image. After further adjustments, save again with Ctrl+S. A shortcut to a previous copy opens the file already on disk, not the current preview. Check the path before framing.

## Frame and sign

Choose a JPG, JPEG or PNG, not a RAW file. To frame your edits, open the exported copy. Select a layout and check the border, font, title and signature at output size.

Camera settings are read per photo. Missing details may appear as sample values and can be printed. Replace or hide them before saving. Manual overrides apply to the whole batch. Use only logos and signatures you are authorized to reproduce.

Enter a name to try signature styles. Use the numbered cards, arrow keys and Enter to select a style. Check contrast on both dark and light backgrounds. Transparent PNG is suitable for reuse. The signature tool also supports SVG and a three-color pack.

## Save and share

Ctrl+S saves a new file. PNG is the default. Allow extra space for high bit depth files. JPEG is smaller and lossy. A 16-bit frame input must be an sRGB color PNG without transparency. Check the actual saved file before sharing, including any visible camera data, caption and embedded metadata. Share the file yourself; Vestige does not publish it.

The default output root is Pictures → Vestige. Change it in File for future exports. The output library indexes saved files and their sources. Clearing missing entries does not delete files on disk. If indexing failed, check the output folder before retrying.

## Batch and handoff

Review all selected files and the destination first. Sync applies edits to history; export writes files. After interruption, check pending items before resuming. Older tasks without individual recipes may need rebuilding from current edits. This can change pending results. Completed files are not recreated by rebuilding.

For Lightroom, review kept RAW pairs and the destination. Only confirmed originals are copied. Missing, conflicting and ambiguous matches require review. Wait for verification and import the destination folder into Lightroom manually. For Photoshop, choose the installed Photoshop.exe and verify which file will open.

## Recycle bin

X marks a reject only. Review rejects checks the entire folder, not just the visible grid. Check every path and back up first. Some paired RAW files may not have been rejected individually. Only confirm their inclusion if you intend to recycle them too. Changed or ambiguous groups may be skipped.

Recycling requires a local fixed drive. Restore recycled files from the Windows Recycle Bin, not with Ctrl+Z. Review failures and skipped groups before retrying.

## Troubleshooting

Missing previews: wait for the scan, check permissions and try a matching JPEG. For RAW, enable review for this folder and check your exact camera and compression mode.

Unexpected target: inspect the checked count, other pages, filters and filename under Process. Clear checks and select one file again.

Cannot save: check free space, permissions, duplicate names and source changes. Preserve completed files. If history cannot be saved, save a recipe separately.

For a bug report, include the build shown above, Windows version and reproducible steps. Omit private photos, paths, serial numbers and location data.
