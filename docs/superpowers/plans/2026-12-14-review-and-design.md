# Vestige review and design issues implementation plan

> **For agentic workers:** Use this plan task-by-task, verifying each task before proceeding.

**Goal:** Resolve GitHub issues #1–#5 with tested pixel-accurate image review, row-wise scrolling, discoverable histogram-based developing, configurable frame placements, and a cohesive application icon and UI.

**Architecture:** Keep ordinary photo-review/framing/icon work on `docs-explain-project`; isolate developing-workspace changes on `experiment/develop-studio`. Preserve the existing WPF and image-rendering boundaries, and keep all new state compatible with existing saved review positions and frame presets.

**Tech Stack:** .NET 10, WPF, C#, MSTest, existing local LibRaw integration.

## Global constraints

- Do not modify user originals or publish personal photo paths or metadata.
- RAW files remain excluded from ordinary review unless explicitly enabled; no RAW decoding is introduced by marking a JPG.
- Experimental developing functionality stays on its existing experimental branch.
- Preserve older frame presets and existing review-position restoration.
- Verify each issue with focused tests, then run the full release test suite.

---

### Task 1: Full-detail single and comparison preview (#1)

**Files:** `src/Vestige/Imaging/PreviewPane.xaml.cs`, `src/Vestige/Imaging/PreviewSession.cs`, `src/Vestige/Imaging/ImageThumbnails.cs`, `tests/Vestige.Tests/PreviewSessionTests.cs`, `tests/Vestige.Tests/ReviewUiTests.cs`.

- [x] Reproduce with a high-resolution synthetic image; verify viewport fit and native 1:1 resolution.
- [x] Add a regression asserting 4096×3072 source pixels remain available beyond grid-thumbnail dimensions.
- [x] Make 1:1 detail discoverable from the toolbar and by double-clicking the preview; keep existing decode limits and cache rules.
- [x] Run focused image-preview and UI tests.

### Task 2: One-row mouse-wheel navigation (#2)

**Files:** `src/Vestige/MainWindow.xaml`, `src/Vestige/MainWindow.xaml.cs`, `src/Vestige/MainWindow.Review.cs`, `tests/Vestige.Tests/ReviewUiTests.cs`.

- [x] Add UI regression for one-row stride, overlap, reverse scrolling, and retained cross-row comparison checks.
- [x] Accumulate partial wheel deltas and move the visible start by one row per notch; the grid owns wheel input.
- [x] Keep page controls, filters, selection anchors, and review-position restoration consistent.
- [x] Run focused review tests and complete Release suites: ordinary branch 660 passed / 1 existing environment-specific skip; Develop Studio 865 passed / 1 skip.

### Task 3: Discoverable Lightroom-inspired developing workspace (#3; experimental branch only)

**Files:** current developing entry/menu UI, `src/Vestige/DevelopWindow.xaml(.cs)`, histogram/tone code under `src/Vestige/Imaging`, related developing tests/docs.

- [x] Verify the existing tonal model and render pipeline before choosing scope; keep RAW decoding opt-in and outside ordinary review.
- [x] Add a selected-photo entry accessible from the main review toolbar without opening the large preview; cross-row selection remains a stable edit target.
- [x] Add a responsive histogram derived from the rendered/decoded image and interactive tonal-region adjustment with synchronized controls, reset, and undo. This is a Lightroom-inspired experimental workspace, not feature parity with Lightroom.
- [x] Test histogram bins/updates and tone-range interactions; run existing experimental-develop tests (865 passed, 1 environment-specific skip in the complete suite).

### Task 4: Flexible six-position frame layout (#4)

**Files:** `src/Vestige/Imaging/FrameRenderer.cs`, frame preset/metadata models, `src/Vestige/FrameWindow.xaml(.cs)`, and framing tests.

- [x] Define compatible, independently configurable top-left/center/right and bottom-left/center/right slots.
- [x] Add per-slot content and overflow handling; support custom title, camera settings, lens, and signature as composable items.
- [x] Ensure preview and export use the same layout; persist/load both new and old presets.
- [x] Test the user's bottom-left title / center camera parameters / right signature example and all six locations.

### Task 5: Original Vestige app icon and UI refinement (#5)

**Files:** native vector/source icon assets, `src/Vestige/Vestige.csproj`, app/window XAML, relevant UI tests and packaging proof scripts.

- [x] Create a distinctive original multi-size application icon, apply it to executable and WPF windows; use a separate high-resolution PNG for in-app branding.
- [x] Refine visual hierarchy, spacing, primary-action discoverability, selection/focus states, and the core review/framing entry points.
- [x] Verify standard and experimental self-contained package outputs, icon resources, and common window sizes.

### Final verification

- [x] Run focused tests after each task and the complete Release suites after integration: standard 660 passed / 1 skip; Develop Studio 865 passed / 1 skip.
- [x] Run verified Windows self-contained publishes and package checks for both editions.
- [x] Update GitHub Issues #1–#5 with implementation/verification evidence; close items included in their verified branch build.
- [x] Summarize issue status and branch/build location; no formal release tag was created.
