# Vestige offline guide · Windows x64

## First photo

Extract the entire portable package, keep its libraries together, then run Vestige.exe. Start with copies of a few JPEGs. RAW processing, editing, framing and signatures are experimental.

1. If your photos are on a memory card, use File → Import from card… first. If they are already on your computer, press Ctrl+O and choose a folder.
2. Double-click a photo to inspect it, or check two photos and press C to compare. Press P to keep, X to reject or U to clear a flag. These keys do not move files.
3. Select one JPEG and click Develop (or Process → Develop matching RAW… for its paired RAW). Press Ctrl+U for Auto, then Z to inspect detail.
4. Just want a border? In development builds, click Frame directly in review. For an edited photo, click Frame current edits… in Develop, then press Ctrl+S in Frame. Only the framed photo is saved. In Preview.12, save a copy in Develop first, then click Frame now.

Press F1 in review, Develop or Frame for help (or File → User guide in the main window). The title bar shows your build. Press Esc to close this guide.

Language: File → Language / 语言. Choose English, 简体中文 or System default and restart Vestige. System default uses Simplified Chinese for Chinese Windows display languages and English otherwise. This preference stays on this PC and is not included in backups. Changing language does not rename existing output paths, and newly exported subfolder names (调色 / 装裱) and file suffixes (-调色 / -装裱) stay fixed. User titles, signatures and old task errors are not translated.

## Import and open

For a memory card, choose File → Import from card…. Select the card root to copy normal files outside DCIM as well (including hidden files, videos and empty subfolders), preserving relative folders. Do not choose a destination inside the source, on the same removable card volume, at a drive root or on a network path. Directory links are skipped, and paths with reserved names, case-only collisions or potential same-stem pairing conflicts are rejected. Check the space estimate, plan, conflicts, failures and pending items. Use the same locations to retry an interrupted transfer: matching files are verified by content, while different files with the same name are skipped without overwriting. Once everything is verified, click Review imported photos to open the copy on your computer, then eject the card safely. Keep another backup.

Press Ctrl+O to open a folder (including subfolders, skipping directory links), or Ctrl+Shift+O / Open photo to open a single file in its folder. You can also drag and drop a folder or supported image onto the main window, or pass a path on the command line. Press Esc or Cancel scan to stop scanning. Review supports JPEG, PNG, BMP, the first GIF frame and the first TIFF page. RAW review is optional per folder. Develop supports JPEG and decodable RAW; Frame accepts JPG, JPEG and PNG. Development builds also accept decodable RAW files. Opening or dropping an individual RAW turns on Review RAW.

## Review and compare

The grid defaults to 2 rows × 3 columns (adjustable from 1–5 rows and 1–6 columns). Scroll the wheel to move one row at a time, and use Page Up / Page Down to step by screen (non-aligned views show an item range instead of page numbers). Use arrows to focus, Space or a click to check, or hover a card and click ✓ / × / ○ to flag that single photo without changing checks or advancing. Enter or double-click opens the single preview.

In the grid, checked photos take priority over focus, including off-page checks. Hidden checks outside the active filter pause Develop, Frame and Photoshop handoff, and stop batch flagging if hidden photos would change; switch back to all photos or clear checks first. The footer separates off-page checks from hidden checks. With nothing checked, pressing P, X or U advances to the next unflagged shot (even when re-pressing the same flag, without rewriting or adding an undo step; holding a key does not repeat, and clicking the same button stays put). Ctrl+Z undoes session flag changes (not file operations). If a filter hides all shots, click Show all photos without losing sort, checks or undo history. Toggling Review RAW in the same folder keeps undo history when files are unchanged. Scan errors report failed subfolders and unreadable files separately.

Check exactly two photos and press C to compare. Link zoom and pan (S) is enabled by default. Use [ and ] to switch the active side; flags apply only to that side and do not advance. In single preview or compare: Ctrl+wheel or + / - zooms, double-click or 1 / Ctrl+1 shows Actual size (100%), F / 0 / Ctrl+0 returns to Fit, and drag or arrow keys pan when zoomed in. In single preview at Fit, ← / →, Page Up / Page Down, Home / End and the mouse wheel step between photos. Press F11 for borderless fullscreen, H (or Tab when hidden, or hover the top edge) to toggle toolbars, and Esc to exit fullscreen first before returning to the grid. Wait for full detail before judging focus.

Capture time sorting (Relative path, Oldest first, Newest first) orders JPEGs by camera timestamp and subseconds without timezone or clock correction; equal times sort by relative path. Files without a usable timestamp, including RAW files, come last. Press Esc or Cancel sort to keep the previous order. Reopening or rescanning the folder restores path order.

## Backup

Local records (flags, browsing positions, RAW folder preference, edit history, framing presets, output index and tool paths) live in %LOCALAPPDATA%\Vestige. Use File → Open data folder to inspect them. File → Export full backup… saves these records to a .vbackup archive. Store it privately: records can include paths and editing history. It does not back up originals, exports, saved .vestige-edit recipes or pending batch task files in tasks/. Copy photos separately.

File → Restore full backup… previews backup date and counts before asking for Merge or Overwrite. Merge keeps existing local records and adds missing flags, positions, edit history, output index entries and presets (single-value settings keep a non-empty local value and import from backup when local is empty). Overwrite replaces local data with the backup. Vestige automatically writes a pre-restore .vbackup safety archive before applying changes and rolls back on cancellation or failure. Importing a legacy .db review backup via Restore full backup… always overwrites local review records after saving a review-before-restore-*.db copy.

Edit history matches first by exact path and content digest. If a moved file uniquely matches one existing edit history by content, Vestige asks before migrating it; ambiguous or changed matches are never applied automatically. Moving folders does not automatically transfer review flags or rewrite output index paths.

## RAW originals

Hover Develop, Process → Develop matching RAW… or Process → Open in Photoshop… to verify the full path and scanned pairing before acting. With a JPEG selected, choose Process → Develop matching RAW… to open its unique same-stem RAW in the same folder without enabling Review RAW. If no unique match exists, choose File → Choose RAW to develop… or Process → Choose another RAW…. Enabling Review RAW shows JPEG and RAW separately with independent flags, including RAW-only shots.

Vestige recognizes ARW, CR2, CR3, NEF, NRW, RAF, ORF, RW2, PEF, DNG and other RAW extensions, but a recognized extension does not guarantee decoding. Support varies with camera, firmware and compression mode; check the online camera matrix on the website for tested samples. Only local single-frame RAW files up to 72 MP (sensor and output) are processed. Ordinary TIF/TIFF files do not auto-pair with RAW.

Vestige uses camera white balance and 16-bit sRGB for RAW development. Preview and histogram use a smaller display image (up to 1600 px on the long edge); export decodes again at full size. A camera JPEG may look different, and adjustments cannot recover highlights already clipped by decoding.

## Develop

**Development build (not Preview.12):** When you drag a slider or adjust a tone curve on a large photo, a smaller preview appears first. Fine details and the histogram can change as the preview settles. Wait for the preview to finish updating before checking details or saving a copy. Export always starts from the source photo, never the temporary preview.

Open Develop from a single photo to load all developable photos in the active filter into the bottom filmstrip (when 2 or more exist). Press Tab to toggle both sidebars, Shift+Tab to also toggle the filmstrip, and F6 / F7 / F8 for filmstrip, left panel (Navigator, Presets, Snapshots, History) and right panel.

Press Ctrl+U for Auto: it computes exposure, contrast, highlights, shadows, whites, blacks, vibrance and saturation from the original preview (zeroing vibrance/saturation in B&W mode, and returning to global adjustments if a layer is selected). Repeating Auto recalculates those eight sliders while preserving white balance, curves, crop and masks. Four built-in presets are in the left panel (preserving crop, masks and effects), and Reset restores defaults. Undo with Ctrl+Z (up to 100 steps) and redo with Ctrl+Y.

Compare before and after with Y (Side by side), Alt+Y (Stacked) or Shift+Y (Split with draggable divider; double-click divider to center), and toggle Original with \. Use Ctrl+Shift+U for Auto WB, W for the WB picker (Esc cancels), or As shot for camera WB. Press J to toggle shadow/highlight clipping overlay. Use Z, double-click, or the Navigator (Fit / 100% / 200%, Ctrl+wheel up to 800%, Esc to fit) and drag to pan.

Drag the five histogram zones vertically to adjust blacks, shadows, exposure, highlights and whites (double-click resets to 0; when focused, arrows / Shift+arrows / Home adjust and reset). Double-click any slider or color wheel to reset. Basic includes Exposure (-3.00 to +3.00 EV), B&W and global Presence (Texture, Clarity, Dehaze). Tone curve offers Parametric (the only curve mode on local layers) and Point curves (RGB / Red / Green / Blue, up to 16 knots; click to add, Shift to fine-drag, arrows to nudge, double-click / right-click / drag off / Delete / Reset channel to remove). Continue with Color mixer (HSL), Color grading wheels, Detail (Sharpen, Denoise), Manual lens corrections and global Effects (Post-crop vignette, Grain).

Press R to drag a crop (free or 7 aspect ratios, Center crop, Rotate 90°, Clear crop while keeping rotation). Press K for brush, M for linear gradient, Shift+M for radial gradient, and O to show the mask overlay. Up to 16 local layers and 16,384 brush points are supported, with strength, feather, invert, visible, remove, brush radius, Paint and Esc to finish. Global-only controls are disabled while a local layer is selected. Exit Original (\), mask drawing and mask overlay before saving.

History and snapshots (up to 20 per photo) save locally. Save a .vestige-edit recipe (up to 2 MiB; never overwrites an existing file) to reuse settings elsewhere. Local history is not an exported image; when edits differ from the last export, Changes not exported is shown. After saving, Frame saved copy (Frame now in Preview.12) opens the new copy directly, while Frame last copy / Frame batch / Frame last batch open the exact last exported file on disk without reverting to an older single export. Hover to check the full path.

## Frame and sign

Development build (not Preview.12): Click Frame in the grid to use the checked photos or, if none are checked, the focused photo. In large view or compare, Frame… uses just the active photo, ignoring grid checks. In a narrow window, look for Frame… and the other actions below the title. Select a JPEG, PNG or decodable local RAW. RAW uses camera white balance without saved adjustments or an intermediate file. Selecting a JPEG never substitutes its paired RAW.

Development build: To include your adjustments and crop, wait for the Develop preview to settle, turn off original or mask view, then click Frame current edits…. This opens just the current photo. Use Show without frame to compare, then uncheck it before saving. Choose the output format in Frame (PNG by default). Vestige renders from the original at full size and saves only the framed result. Close without saving to keep editing. If the file was saved but the library entry failed, check Open folder before trying again. A single save has no resume task.

In Preview.12, choose one or more JPG, JPEG or PNG files (up to 72 MP, not RAW) and open Process → Frame…, or click Frame now right after saving a PNG/JPEG in Develop (labeled Developed copy until Choose another photo… is used). With multiple files, use Previous / Next to step through and Show original to compare (saving is disabled while Show original is checked).

Start from the 6 Frame samples (Classic gallery, Camera, Museum print, Cinema, 120 film rebate, Minimal float) or fine-tune any of the 12 layouts and 9 expand-only output aspect ratios (never crops; up to 150 MP or 65,535 px per side). Adjust paper/glass color, border and bottom margins (or lock equal margins), Fine inset line, corner radius (0–12%), drop shadow, glass haze or Collector's print. Six top/bottom slots support 14 content types (including title, camera details, text or PNG signature, brand mark and date), with reset/clear/keep-layout helpers (0% margin hides slots on that edge). Pick any installed font and adjust PNG ink mode (Original, Auto B&W, Vermilion) and PNG size (50–175%; PNG marks up to 16 MB / 16 MP). Save reusable personal presets locally.

Plate icons offer SLR, Rangefinder, Aperture, None or Brand logo · Match photo. Manage brand logos… supports Sony, Canon, Nikon, FUJIFILM and Leica: import a local transparent PNG (up to 4 MiB, 4096 px per side), or optionally check the authorization box to download and SHA-256-verify an official logo (network is used only when you click download or open terms; no photos or shooting data are sent). Shooting details are read per photo; missing details may print as sample values unless replaced or hidden. Manual text edits affect only the printed border, not embedded EXIF/XMP, and apply to the whole batch.

Signature Studio (Create signature… in Frame): enter 1–24 characters to explore four style families (Cursive with 14 styles across 2 pages, Connected, Handwritten, Seal), Weight (60–160%), Previous set / Next set, and Light paper / Charcoal samples. Press Ctrl+G for All scripts or Ctrl+I for All seals; inside an overview sheet, use keys 1–7, Page Up / Page Down, arrows and Enter / Space to pick a style (in the main preview, Enter applies Use signature into an available signature or empty slot). Press Ctrl+P for On photo proof mode with stroke magnification, Keep draft and Swap (Ctrl+D). Save signature… exports a 2048 px transparent PNG, font-independent SVG, or a 3-color .zip pack (containing 墨黑 / 象牙白 / 朱砂 PNG + SVG files without overwriting existing files).

## Save and share

Choose the file you mean to send. In development builds, click Frame current edits…, select JPEG in Frame and save. To keep an unframed version too, save a PNG in Develop first and click Frame saved copy (Frame now in Preview.12). In Output library, filter by Frame and open the new copy. The developed PNG under 调色 and the framed file under 装裱 are separate; the folder size is not the attachment size. A border adds pixels. Keep the PNG for further edits instead of repeatedly saving a JPEG.

Before sharing, check the title, signature and camera line at full size. A warning about sample values means the example text can appear on the print. Replace it under Shooting details or hide the field. Hiding it does not strip metadata.

Press Ctrl+S (Save copy) to export a new file in the background (one active export per window; you can keep editing or switch photos, and closing waits for an active export unless canceled). PNG is the default lossless format: RAW Develop exports 16-bit sRGB PNG, and framing a 16-bit sRGB color PNG without transparency preserves 16-bit photo pixels while mat, text and rounded corners render at 8-bit. JPEG Develop and 8-bit inputs export 8-bit PNG. Checking JPEG outputs quality-95 8-bit JPEG for smaller files. Check the saved file before sharing; Vestige does not upload photos.

Even if you hide shooting details on the frame, the exported file can retain up to 8 details from the original: camera make, model, lens, focal length, aperture, shutter speed, ISO and the date and time taken. JPEG uses EXIF plus XMP for non-ASCII text; PNG uses XMP. GPS coordinates, serial numbers, MakerNotes, thumbnails and the original orientation tag are not copied.

The default output root is Pictures → Vestige. Change it via Folder…, File → Set output root…, Output library → Set output root…, or when picking a batch export folder; open windows update their destination hint immediately for future saves. Outputs are isolated per source folder under 调色 / 装裱; single and batch Develop auto-number duplicates, while batch Frame pre-checks same-stem conflicts and skips them without overwriting. Output library (toolbar or File) searches original/input/output paths, filters by Develop/Frame, double-clicks to open, locates source or export in Explorer, and closes with Esc. Clear missing entries removes broken index rows without deleting files on disk. If indexing failed, check the output folder before retrying.

## Batch and handoff

**Development build (not Preview.12):** Check two or more JPEG or RAW photos across grid pages and click Develop. Only those photos appear in the filmstrip, in grid order. Develop starts on the focused photo if checked, otherwise on the first checked photo. It never adds a matching RAW. If Develop is disabled, uncheck unsupported formats or switch to All to review hidden checks.

When you enter this way, Batch… starts with all targets selected and Include this photo checked. Clear and JPEGs only also update that checkbox. Sync updates other targets only. Export uses each photo's own edits. Opening the panel does neither.

In Preview.12, multiple checks disable Develop. Start from one photo instead. In either version, opening a single photo in Develop loads the filmstrip when the active filter has at least two developable photos. Use Page Up / Page Down to step through the filmstrip, Ctrl+Shift+C / Ctrl+Shift+V to copy/paste global edits (preserving crop and masks), and click Batch… to sync or export multiple photos.

In Batch…, hover targets to check full paths. When starting from a single photo, JPEG only and Clear affect only the target list. Choose among 8 sync parameter groups (5 checked by default) to update history, or export each photo's current edits (optionally Include this photo and/or quality-95 JPEG; sync never includes the current photo). Batch framing uses Save all and skips conflicting targets. After cancellation or failure, click Resume remaining ({N}) in the same window; completed items are not redone.

To resume unfinished batch tasks, use the startup prompt or choose File → Resume batch tasks…. New batch Develop export tasks verify inputs and freeze per-photo recipes before saving the first file (cancellable before writing). Older tasks without frozen recipes require Rebuild with current edits (records current edits for pending items without exporting yet; never recovers lost recipes) before clicking Resume. Damaged plans never fall back automatically. During recovery, items with missing/changed sources are skipped or failed by SHA-256; neither Develop nor Frame recovery overwrites or auto-claims an existing file at a reserved output path (it fails with Reserved output exists so you can inspect the folder and catalog). Discard task removes only the task record, never saved files.

When using assistive technology, verify the photo count after toggling Review RAW. After changing Keep subfolders, check the ready count, conflicts and destination paths. If Preview.12 only changes the check mark, toggle with Space and recheck the list before copying. The development build after Preview.12 (unreleased) refreshes both lists on a state change and disables copying during verification.

For Lightroom, File → Copy kept RAW files… copies unique RAW pairs of kept JPEGs plus standalone kept RAWs from Review RAW mode (blocking pairs whose RAW is rejected, and flagging same-stem target JPEGs as conflicts). Flat layout is default; check Keep subfolders to separate identical filenames when needed, wait for verification and import manually in Lightroom. For Photoshop, select a single JPEG and choose Process → Open in Photoshop… to send either the JPEG or its unique RAW; Vestige verifies Photoshop.exe's Adobe signature and remembers the path after a successful launch.

## Recycle bin

X marks a reject only. Review rejects checks the entire folder, not just the visible grid. Recycling requires a local fixed drive (network and removable drives are unsupported). Check every path and back up first. Unique paired RAWs are listed with rejected JPEGs; if a paired RAW is marked Kept, the entire group is skipped. Paired RAWs that were not individually rejected require an extra confirmation checkbox before proceeding. RAW-only and other supported formats are listed individually; ambiguous or changed groups are skipped.

Confirmed groups recycle the paired RAW before the JPEG (if the RAW fails, the JPEG is kept). Do not close the main window while recycling is active; afterward the folder rescans automatically (resetting sort and session undo). Restore recycled files from the Windows Recycle Bin, not with Ctrl+Z. Vestige never empties the Recycle Bin or falls back to permanent deletion.

## Troubleshooting

Missing previews: wait for the scan, check permissions and try a matching JPEG. For RAW, enable Review RAW for this folder and check your exact camera and compression mode.

Unexpected target: inspect the checked count, other pages, hidden filters and filename under Process. Clear checks and select one file again.

Cannot save: wait for preview or the active save to finish, exit Original (\), mask drawing or mask overlay (or uncheck Show original in Frame), and check free space, permissions, duplicate names and source changes. Preserve completed files. If history cannot be saved, save a .vestige-edit recipe separately.

For a bug report, include the build shown in the title bar, Windows version and reproducible steps. Omit private photos, paths, serial numbers and location data.
