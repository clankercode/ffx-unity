# B206 load-stalls: the game's own main-thread stalls when an event or room loads

Found by B194 hd-sleeves (2026-12-10). Its REPORT's "Follow-ups" has the evidence; a read-only copy is at
`/data/projects/ffx-unity/.scratch/b206-evidence-hd-sleeves-REPORT.md`.
Six bvyt09 runs (devsave 73, x-left) show the same stalls every time, with FFXU's own work on or off:

- **Update 32, 2.15-2.26 s:** a blocking disc read at event start, on the main thread:
  `CdReadSync ← Ch_ReadSync ← Sg_EventjumpCacheChrs ← Sg_EventjumpInit ← AtelActorSetUp2 ← AtelEventSetUp`.
- **Update 1, 428-476 ms:** Phyre mesh/material set-up for dynamic geometry
  (`Phyre_PCluster_allocateInstanceList ← PhyreScene_newMeshInstance ← VFXDynamicGeometry_SetupWithShader`).
- **Runs of 100-110 ms updates during the scene event** (2-12 fps for a few seconds), waiting in
  `JobScheduleWait_Ch_CalcMiddle_Batch`, `Ch_DrawMain`, `Sg_ChrMovePushApart`, `yiCallFieldParticle`.
- kino07: `Native_SetModel/TkCh_Allocate2` 350 ms once, then 100-117 ms updates during its event.

The hitch lines are `ffx-host: hitch:` in the player logs. The owner wants more than 100 fps everywhere; a 2.2 s
freeze is the worst frame we know of.

## Do

1. **Measure first:** a census of the worst stalls across the 70 developer saves (or a good spread, ≥ 20 rooms):
   room, update, duration, the top native frames. Say which ones are FFXU's and which are the game's.
2. **Fix the class, not bvyt09:** for each kind (synchronous character reads at event start, Phyre dynamic-geometry
   set-up, the event-time job waits), find the shared cause in the host/native seam (`native/`, the carried ffx-rust
   patches; ffx-rust itself is read-only) and fix it for every room: e.g. prefetch the event's characters off the
   main thread or behind B95's load hold, warm Phyre's instance lists once, or let the host keep drawing while a read
   is in flight. The game's logic and timing must stay exact (sweep exact).
3. **No new stalls elsewhere:** the census again after the fix.

## Checks

- Native: `cargo clippy`, build, install and native tests (as the post-land scripts do); `tools/unity.sh check`
  and the EditMode tests for what you touch.
- bvyt09 and kino07 before/after on x-left `--exclusive`: worst update, p99, and the count of updates over 50 ms;
  main-thread work, render thread, GPU (mean + p95).
- `tools/xleft.sh sweep 7 15 27` must stay exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-stalls`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
## When done

Write `.scratch/load-stalls/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after evidence paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
