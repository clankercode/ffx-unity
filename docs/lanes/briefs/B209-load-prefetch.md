# B209 load-prefetch: the rest of the room-load time, and B206's small follow-ups

B206 load-stalls (landed 90e4d43e) removed the game's unseen work from room loads: 31 rooms are 2-3× faster. What is
left on x-left is 640-1580 ms per heavy room (bvyt09, kino07, nagi00, mtgz00): the real `.chr`/`.mgrp`/`.dae.phyre`
VBF reads, vertex/index uploads and `Ch_Allocate2` character and cloth setup, all on the game's main thread. Read
`/data/projects/ffx-unity/.scratch/landed/load-stalls/REPORT.md` and `REVIEW.md` first (census, per-phase profile,
follow-ups), and `native/ffx-unity-core/src/load_stalls.rs`.

1. **Room loads:** cut the remaining stall for every room, not one. Options to weigh (measure, then pick): read and
   decompress the next room's VBF entries on a worker thread while the game still runs the previous room (the
   game's own `Sg_EventjumpCacheChrs` / jump targets tell you which), a decompressed-block cache keyed by VBF
   entry, or spreading the work across B95's load-hold frames. The game's state must stay byte-exact: the bytes the
   game reads and the order it sees them must not change; extend `FFXU_FAST_LOAD_VERIFY` to cover what you add. The
   off switch `--no-fast-load` turns it off too. Census before/after across the same 31 rooms
   (`native/ffx-unity-core/tests/load_stalls_census.rs`).
2. **B206 follow-ups:**
   - cube maps: give `fast_create_tex_nodata` (load_stalls.rs:718) the same 0x100 toggle as 2D/3D;
   - print `verify=N/M` once at quit whenever verify is on, not only under `FFXU_LOAD_STALLS_TRACE=1`;
   - `UpdateMenu` calls the hooked `SetUpAll` every frame: latch it once per load;
   - Fix 1 (loading-screen poll) has no bit-exact check: count skipped polls in verify mode and compare the sound
     and callback state around each one.

## Checks

- `tools/native.sh clippy`, `tools/native.sh build linux`, `tools/native.sh install-unity linux`,
  `tools/native.sh test`; then `tools/unity.sh check` and `tools/unity.sh test EditMode "FastLoad|LoadHold"`.
- The 31-room census before/after; x-left `--exclusive` (≤300 s) cold loads of bvyt09 (devsave 73) and kino07
  (devsave 44): load time, plus steady-state main-thread work, render thread, GPU (mean + p95) unchanged.
- Verify run (`--fast-load-verify`) across boot and 6 saves: 0 mismatches.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-prefetch`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; dumps stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. Never read the 20.7 GB VBF whole. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh` takes
  one machine-wide lock: never launch or close the Unity editor directly. Native builds share a cargo target with
  other lanes: if a build clashes, rerun it.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID and keep working.

## When done

Write `.scratch/load-prefetch/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after census and timings in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95), and the owner-check text.

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
