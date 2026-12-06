# Lane B69 `hidden-power`: the game's own threads go quiet while minimized

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane.

## Why

The owner, 2026-12-06 02:20: "When minimized, the game client should use significantly fewer resources." Lane B61
`background-power` (landed 68af256, owner check 63) throttled Unity: minimized, Unity's threads went from about 75% to
14% of a core and the player's GPU from 25% to 0.5%. The whole process still uses 139-153% of a core. Its review
found 125-137% of that in the game's own threads (`game thread 0x1` 70-87%, `ffx-game` about 51%). The goal in
B61's brief, "minimized well under 10% of a core", needs native work. BACKLOG (Dev tools, the first entry) has the
notes.

## What is known (read it first)

- **B61's work:** `Runtime/BackgroundPower.cs` (the window state: focused, unfocused-visible, minimized; the X11
  signal and why), `Runtime/SelfTests/BackgroundTest.cs` (`--selftest-background`), the setting
  `UserSettings.Background` (`--background=full|save`), and its report in `.scratch/landed/background-power/`.
- **The game's draw already skipped:** lane N3's `native/ffx-unity-core/src/world_skip.rs` skips
  `PRenderer::renderWorldCulledSorted` always, and can skip the effects' mesh draws in `PhyreScene_DrawMostVFX`
  (`FFXU_SKIP_VFX_DRAW=1`, an experiment with its own audit in `docs/performance.md`). The effect capture and the cloth
  capture FFXU reads run outside those calls; keep them correct for the first frame after restore.
- **How the game thread runs:** `native/ffx-unity-core/src/game.rs` (`run_game`, the `ffx-game` thread, the frame
  boundary and its jobs), the host's frame loop and wait in the pinned ffx-rust (`crates/ffx-host`; the patched copy
  under `.build/ffx-rust-patched/`). The game keeps 30 updates a second of game time at ×1; FFXU's speed setting
  changes that.
- **What must not change:** game time, music and ambience, movies' sound, the autosave clock, and the game's state.
  Minimized, the game keeps playing (the owner comes back to where they were); only work that feeds the picture may
  stop.

## What to do

1. **Profile first.** On x-left, a windowed run minimized with the window manager (as B61 did), with `perf` or the
   host's own counters: which functions the two busy threads spend their time in. Write the top items in the report
   before changing anything. Expect some of: the remaining scene draws (skinning, the job workers' draw passes,
   `DrawMostVFX`, 2D/UI draws into the null device), the effect and cloth captures, the snapshot build for Unity, and
   a frame wait that spins instead of sleeping.
2. **A hidden flag through the C ABI** (`ffxu_set_hidden(g, on)`), set by `BackgroundPower` when minimized and cleared
   on restore. While it is on, skip the picture-only work the profile found, at the frame boundary, never mid-update.
   Each skip needs a line on why the game's logic never reads what it skips (the style of `world_skip.rs`'s header).
3. **Pace instead of spin**, if the profile shows a spin or busy wait: sleep to the next update's time while hidden.
   If the wait is in upstream ffx-host, carry the smallest patch the way `ffx-sound-mix-buses` is carried
   (`tools/ffx-rust-source.sh`, `docs/upstream/`), or hook it from `ffx-unity-core`; say which in the report.
4. **Restore:** the first frame after restore shows the current scene (poses, effects, cloth, menus) with no stale or
   black frame; B61's restore check must still pass. Save thumbnails taken while minimized (BACKLOG: `Freeze()` often
   returns null at 1 frame in 10) either work or say clearly they wait for restore.

## Checks

- **The owner's number:** the whole process's CPU (`/proc/<pid>/stat` utime+stime over 30 s, and per thread from
  `/proc/<pid>/task/*/stat`) on x-left, windowed, minimized by the window manager, before and after; focused numbers
  unchanged. The goal: well under 10% of a core minimized; say what's left and why if it isn't reached.
- Game time and sound while minimized for 60 s: the game's update count advances at its rate (within 1%), music keeps
  playing with no underrun (the mix's counters), the autosave clock keeps time.
- `--selftest-background` still passes; add the hidden flag's state to it.
- Native tests for the flag (skips only while set, nothing skipped while clear), `tools/native.sh build linux &&
  tools/native.sh install-unity linux && tools/native.sh test && tools/native.sh clippy`.
- The 3-save sweep (7, 15, 27) stays exact: nothing changes while the window is shown.
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- Also fix two small B61 leftovers from BACKLOG: `BackgroundTest`'s render-thread and GPU recorders that read 0 (use
  `FrameTimingManager`, or drop them and say so), and `AudioPolicy.cs`'s header comment (lines 8-13) about `--mute`.

## Files you own

- Native: the hidden flag and its skips (`world_skip.rs` or a new `hidden.rs`), any carried patch, the export in
  `native/include/`, tests, the `Interop/` call.
- `Runtime/BackgroundPower.cs`, `Runtime/SelfTests/BackgroundTest.cs`, `AudioPolicy.cs` (the comment only),
  `docs/performance.md` and `docs/dev-tools.md` (the background section).

Other lanes now: live-look (B67; `GameSettings`, every remaster feature), room-warp (B66; `ffxu_request_map_jump`,
`Runtime/Debug/RoomGraph/`, `ffx_unity_core.h`, `Interop/`), atel-view (B68; a new `ffx_unity_atel.h`,
`atel_stall.rs`, `Interop/`), falling-water (R10), lua-mods (B62, review), battle-cameras (B52, review). Add your
parts to shared files in their own places and keep both sides on a merge.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only.

## When done

Write `.scratch/hidden-power/REPORT.md` in the worktree: the profile (top functions per thread, before), what is
skipped and why each skip is safe, the pacing change, the before/after CPU per thread and in total (work, not the gap),
game time and sound while minimized, the restore check, the checks with their numbers, and what's left. Commit on
`lane/hidden-power`.
