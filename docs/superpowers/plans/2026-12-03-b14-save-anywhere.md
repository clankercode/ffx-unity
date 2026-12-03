# B14 Save Anywhere Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Save from the field and load from either book without writing anywhere-derived progress to the classic book.

**Architecture:** Run all game calls on the existing frame-boundary queue. The managed library owns the entry index and asynchronous file I/O; the core validates and packs or loads a fixed 0x6900-byte buffer. Keep convenience entries separate from the stock slot namespace, and switch the stock namespace before map entry.

**Tech Stack:** Rust/C ABI, ffx-host, C# 9, Unity 6.3 UI Toolkit.

**Spec:** `docs/lanes/briefs/B14-save-anywhere.md`; `docs/superpowers/specs/2026-12-03-ffx-unity-design.md` §4.3.

## Global Constraints

- Work only in `lane/save-anywhere`. `upstream/`, the game install and Steam are read-only; never read the owner's real saves.
- `FFX_NO_STEAM=1`, private `.scratch` data/document folders. Player runs use `--data-dir` and private Xvfb under timeout.
- One heavy job at a time, at least 8 GiB available before each job, four Cargo jobs, `tools/capped.sh nice -n 10`; editor only via `tools/unity.sh`.
- Native first. Do not edit `PauseView` until B7 lands. No game files in Git.

## Review Focus

- A corrupt or truncated save must not switch the active book or a pending load target (Task 2).
- A sphere save must not replace a managed quick or kept save (Task 2).
- A symlink from either book to an external save directory must not be followed (Tasks 2–3).
- A canceled or failed save must not consume an existing quick save (Task 3).
- A stale UI eligibility result must not let a request through after control is lost (Tasks 1 and 4).

### Task 1: Boundary packing and availability

**Files:** `native/ffx-unity-core/src/abi/saves.rs`, `native/ffx-unity-core/src/abi/mod.rs`, `native/include/ffx_unity_core.h`, existing real-game native smoke test.

**Interfaces:** `ffxu_save_availability(g) -> i32` (0 unknown, 1 available, 2 field blocked, 3 battle); `ffxu_request_save_pack(g) -> i32`; `ffxu_take_save_pack(g, bytes, capacity, metadata, metadata_capacity) -> i32` (0 pending, 1 consumed, -1 failed; undersized outputs do not consume the result). Use one in-flight pack at a time.

- [ ] Add a table-registration test for every game call and a real-game Besaid smoke assertion for 0x6900 packed bytes and a blocked title/battle or cutscene request.
- [ ] Run native tests with four jobs; verify red on the unimplemented ABI.
- [ ] Use the non-mutating predicates from `TOMenuTryOpen(0)` and recheck them in the pack job. Call `TkGetSaveEventAddress`, `MenuSave_PackSave`, and the PC `SaveDataWriteCrc` on arena scratch; release on either result. Return the header fields and available player coordinates without claiming verified exact placement.
- [ ] Run synthetic and opt-in real-game tests. Commit the verified packing slice.

### Task 2: Private book routing and load

**Files:** `abi/saves.rs`, ABI header, minimal registration and canonical startup plumbing in `game.rs`, native smoke tests, `THIRD-PARTY-NOTICES.md` if adapting the private upstream sequence.

**Interfaces:** `ffxu_save_book(g) -> i32` (0 Classic, 1 Anywhere); `ffxu_request_load_pack(g, bytes, len, book) -> i32` copies exactly 0x6900 bytes. Host paths are never accepted from the UI. Asynchronous completion reports CRC failure or the actual placement outcome.

- [ ] Add wrong-size, bad CRC, unsafe directory and stock/managed path separation tests. Real-game smoke: load the Besaid pack, assert map, entrance, gil, party and event flags, hash all classic documents before and after, confirm `anywhere/ffx_000` appears. Repeat for Classic.
- [ ] Verify red on the missing load ABI. Verify how the actual pinned host resolves the classic directory before changing routing.
- [ ] Adapt `ffx-host/src/harness.rs::load_save`: tightly scoped manager scratch and CRC validation before committing any routing change; use the same game's success, scene jump and fade functions on the boundary. Restore failed CRC scratch, scope script context restoration even on call errors, and select the target book before map-entry autosave. Treat title entry as a separate transition from New Game or load; verify when classic routing resets. Preserve the existing classic nested slot layout and keep native writes to `anywhere/ffx_000..199` outside `anywhere/quick/<id>/`.
- [ ] Establish whether the field setter can validate the original triangle and avoid unintended triggers. If not, report entrance fallback explicitly and do not call a raw transform setter. Record displacement only from a verified run.
- [ ] Run native suite and build Linux/Windows. Commit the verified load/routing slice.

### Task 3: Managed library and load page

**Files:** `unity/FFXUnity/Assets/FFXU/Runtime/Saves/`, `Runtime/UI/AnywhereLoadView.cs`, `Tests/EditMode/AnywhereSaveTests.cs` and Unity metas.

**Interfaces:** `SaveLibrary` lists typed `SaveEntry` rows for both books and rotates the ten non-kept quick entries. `AnywhereLoadView` consumes rows and emits confirmed load and delete actions, with no dependency on `PauseView`.

- [ ] Add EditMode tests for the eleventh save replacing the oldest non-kept entry, kept entries never being replaced, a failed write preserving the previous ten, unsupported sidecar version and unsafe entry paths. Verify red in the editor.
- [ ] Write a versioned JSON sidecar next to the game file, including position if the native API supplies it, place, time, party, label and kept status. Capture a small PNG from the running view before the pause UI, and publish by committing a staged entry directory off-thread. Keep malformed entries unavailable and never write/delete classic entries from the managed library.
- [ ] Add a standalone load UI with Anywhere before Classic, explicit book labels, metadata and thumbnails, keyboard/pad focus, clickable/touchable controls, and confirmation for actions. Show corrupt entries as unavailable. Verify EditMode tests and iterate rendered screenshots via `visual-review-and-fix`.

### Task 4: B7 integration and player evidence

**Files:** B7 `Runtime/UI/PauseView.cs`, `GameInput.cs` and `UserSettings.cs`, B14 runtime and PlayMode tests. Only start after B7 lands, following the actual B7 interface.

- [ ] Add a test for visibility controlled by a default-on setting and a request that becomes disabled after losing field control. Verify red.
- [ ] Wire Save here, Load, active book label and toast. Add F5/F6 only if neither is bound to the game. Defer a title continue option if it requires title ownership changes, and report it.
- [ ] Verify the Besaid quit/restart round trip, classic hash check, disabled cutscene and battle cases, Linux/Windows builds and privacy. Store the menu, toast and both-books page screenshots under `.scratch/b14/`. Report unrun checks and review findings before requesting landing.

### Later: exact placement (not in B14)

B14 returns to the room entrance; do not add position restore to this version. For a future investigation, `Native_SetPos_0126` reaches `AtelSetPos3d`; with `snap=1` it synchronizes position history on both the worker and control work. Line triggers compare the segment from `pos+0x10` to `pos+0`, so synchronizing both endpoints matters, but the force-check bit is an exception to the ordinary movement check. Point and box trigger membership, walk-mesh validity, and safe event timing remain unverified. Do not treat the setter alone as a safe placement API.
