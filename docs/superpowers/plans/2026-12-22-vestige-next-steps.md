# Vestige Next Steps Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans to work through this plan task by task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Close the outstanding release and field-validation gaps, then sequence data reliability, long-task usability, and automatic-adjustment work.

**Architecture:** Start with the remaining manual recovery and product-flow checks so regressions become visible before feature work. Run real-RAW and clean-Windows validation as release tracks, then continue the data-safety and long-task work already specified in the reliability plan. Use the resulting sample set to evaluate automatic adjustment.

**Tech Stack:** Windows x64, .NET 10, WPF, C#, SQLite, LibRaw, MSTest.

## Global Constraints

- Source photos remain read-only.
- Backup and restore keep integrity checks, a pre-restore safety copy, and rollback on failure.
- Resume checks source content and retains completed output paths.
- Cancellation preserves completed results and distinguishes failed, skipped, and unprocessed items.
- Synthetic RAW samples prove execution paths and do not establish camera compatibility or image quality.
- Release claims match recorded real-sample and clean-Windows results.

---

### Task 1: Finish manual workflow and recovery validation

**Files:**
- Update: `docs/验收/人工体验走查-2026-12-22.md`
- Update: `TODO.md`
- Add: a focused issue note under `docs/ux-issues/` for each reproducible product defect

**Deliverable:** The remaining product workflows are either exercised and recorded or linked to a reproducible issue. Recovery checks include abrupt process termination and restart for batch develop and framing.

- [ ] Run the unchecked checklist items in the manual walkthrough on the Release build, recording Windows version, app commit, sample set, observed result, and any defect.
- [ ] Exercise batch resume after forced process termination and verify source changes, reserved output recovery, and conflict handling.
- [ ] Triage findings in this order: data loss or misleading success, workflow blockers, discoverability, then visual consistency.
- [ ] Add a regression test for each code defect before marking its issue resolved.

**Verification:** Run `dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release` after code fixes. Keep manual results separate from automated coverage.

### Task 2: Complete real-camera RAW acceptance (#29)

**Files:**
- Update: `docs/验收/真实RAW验收矩阵.md`
- Update: `docs/使用手册.md`
- Update: the current release notes after results are known

**Deliverable:** A reproducible multi-brand sample matrix records sample identity, source rights, hash, decode stages, timing, peak memory, image observations, and failures.

- [ ] Add only samples the project has permission to store and test. Record local-only acquisition details for samples that cannot be committed.
- [ ] For each available sample, test scan, thumbnail, fit preview, 100% view, Auto, full-resolution PNG export, and framing.
- [ ] Record technical decode success separately from subjective exposure, highlight, shadow, skin-tone, color, and orientation checks.
- [ ] Update the documented RAW support boundary to match the observed results.

**Verification:** Review the sample hashes and environment metadata, and confirm that every failing sample has a recorded stage and reason.

### Task 3: Complete clean-Windows and failure-path acceptance (#30)

**Files:**
- Update: `docs/验收/干净Windows与异常恢复验收.md`
- Update: release packaging checks under `tools/` and `.github/workflows/windows.yml` only when a repeatable automated gap is found
- Update: release notes after results are known

**Deliverable:** A clean-machine run records launch, offline help, RAW smoke, output behavior, cancellation, low-disk behavior, and recovery results.

- [ ] Validate the self-contained package on a clean Windows x64 machine with no .NET SDK or VC++ runtime installed.
- [ ] Exercise Chinese, spaced, and long paths, read-only sources, unwritable output folders, name conflicts, temporary-file cleanup, and low disk space.
- [ ] Interrupt import, RAW decode, batch export, backup, and restore. Confirm completed work remains usable and the next action is clear.
- [ ] Automate only checks that can run deterministically in CI. Record interactive and environment-specific checks in the acceptance document.

**Verification:** Run the Release build, complete Release tests, package smoke checks, and `git diff --check`.

### Task 4: Continue data safety and backup work (#22, #25, #23, #24)

**Files:**
- Follow the detailed file map and test design in `docs/superpowers/plans/2026-12-21-vestige-reliability-and-auto-adjustment.md`, Tasks 1, 2, and 5

**Deliverable:** Moved-photo edit history has an explicit safe migration path, backup snapshots have a consistent write boundary, and backup/restore reports progress, cancellation, per-category results, and rollback status.

- [ ] Implement #22 with exact-path matching first and user-confirmed migration only for one unambiguous content match.
- [ ] Implement #25 before expanding backup progress so review, edit history, and processed-library data cannot be silently captured at inconsistent points.
- [ ] Implement #23 and #24 using the same backup/restore result model.
- [ ] Add tests for ambiguous history matches, concurrent writes, cancellation, failed restore rollback, and per-category summaries.

**Verification:** Run the focused archive and backup test groups, then the full Release test suite and SQLite integrity checks.

### Task 5: Unify long-task progress and RAW callback behavior (#26, #28)

**Files:**
- Follow the detailed file map and interfaces in `docs/superpowers/plans/2026-12-21-vestige-reliability-and-auto-adjustment.md`, Tasks 3 and 4
- Keep `PhotoTaskStore` and its current recovery tests as the existing #27 implementation baseline

**Deliverable:** Import, RAW decode, develop, and framing expose consistent task state while RAW progress stays bounded and cancellation wins over stale progress updates.

- [ ] Define the shared task phase and result summary contract before changing window presentation.
- [ ] Adapt import, decode, develop, and framing one operation at a time, preserving their detailed progress internally.
- [ ] Throttle RAW progress updates and discard queued updates after cancellation.
- [ ] Retain #27's source-digest and reserved-output recovery behavior and close its forced-interruption manual acceptance from Task 1.

**Verification:** Add model, throttling, and cancellation tests; run existing `PhotoBatch` and card-import tests plus the full Release suite.

### Task 6: Evaluate automatic adjustment against real samples (#32)

**Files:**
- Follow the detailed file map in `docs/superpowers/plans/2026-12-21-vestige-reliability-and-auto-adjustment.md`, Task 9
- Update: `docs/自动调色评测.md`
- Update: `docs/使用手册.md` after behavior is agreed

**Deliverable:** A conservative, explainable Auto adjustment is judged on JPEG and RAW samples with undo, repeatability, clipping, and original-file protection recorded.

- [ ] Establish a small sample set covering normal exposure, backlight, night, skin tones, fog, high saturation, low contrast, and monochrome.
- [ ] Record baseline and adjusted parameters, clipping measures, runtime, and blind human ratings.
- [ ] Keep Auto as one repeatable undoable edit transaction and verify source hashes remain unchanged.
- [ ] Decide from the evaluation whether to refine the pure algorithm or study a model. Do not make model work a release prerequisite.

**Verification:** Run the automatic-adjustment tests on JPEG and RAW inputs and compare recorded clipping and blind-review results against the baseline.

## Execution Order

1. Complete Task 1 to find release-blocking recovery and workflow issues.
2. Run Tasks 2 and 3 as parallel acceptance tracks when authorized sample material and a clean machine are available.
3. Continue Task 4 in the dependency order #22 → #25 → #23/#24.
4. Continue Task 5 in the dependency order #26 → #28. #27 code is present and needs the interruption acceptance in Task 1.
5. Start Task 6 with the samples gathered in Task 2. Keep #8 professional-editor alignment as a separately tracked comparison, not an implicit Auto requirement.

## Current Baseline

- All local branch heads are reachable from `main`; `clear-batch-plans` was already an ancestor before the local merge commits.
- The merged branch histories currently produce no file-tree difference from `origin/main`.
- Release tests passed with 1019 passed, 1 skipped, and 0 failed.
- The manual workflow, real-RAW, and clean-Windows checklists still contain open items.
