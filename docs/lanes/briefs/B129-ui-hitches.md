# Lane B129 `ui-hitches`: no long frame when a screen opens, a report is filed or the window comes back

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance" and "Frame time is work, not the gap".
- `docs/lanes/BACKLOG.md`, the entries "The PC (Esc) menu's open is a visible stutter again" (B123's leftovers),
  "B111 `pause-info` follow-ups", "Room map: animated textures stop after F7 or a Foliage change in the same room",
  and in "Far less CPU and GPU while minimized" the line "The restore wait sleeps up to 50 ms on Unity's main thread".
- The reviews they come from: `.scratch/landed/menu-open/REVIEW.md`, `.scratch/landed/pause-info/REVIEW.md`,
  `.scratch/landed/minimap-kilika/REVIEW.md`, `.scratch/landed/hidden-power/REVIEW.md` (in the main tree,
  `/data/projects/ffx-unity`; read only).
- The code: `Runtime/Debug/BugReports.cs` (`MapPicture`, `ReadShots`), `Runtime/UI/PauseView.cs`,
  `PauseInfoView.cs`, `PcMenuBackdrop.cs`, `Runtime/Map/MapRenderer.cs` (`SurfaceTextures`, `_textured`), the
  hidden-window restore path from B69 `hidden-power`, and `Runtime/SelfTests/PcMenuBench.cs`.

Write in English. One commit per step (or more).

## The problem

Each of these is one long frame the player can feel, measured by the reviews on x-left:
1. **Filing a bug report** (Insert, then Ctrl+Enter): the longest frame is 16.3 ms on Vulkan, 31.7 ms on OpenGL,
   because the map's GPU read-back is asked for in the same frame that draws the map still.
2. **The Esc menu's first open in a room after a cold start**: the map still's first draw adds about 5.6 ms.
3. **The first Esc open after a UI-scale or window-size change**: the still and backdrop targets are reallocated in
   the open frame (about 17 ms).
4. **Coming back from minimized**: the first restored picture waits up to 50 ms on Unity's main thread for fresh
   effects (39.2 ms measured).
5. **Not a hitch, the same screens**: after F7 (or a Foliage Quality change) without a room change, the room map's
   animated textures (water, fires) stop until the next room load (`MapRenderer._textured` keeps the old material
   instances).

## What to do

1. **Find the class.** List every FFXU place that, in one visible frame, (a) asks for a GPU read-back of something
   drawn that same frame, (b) allocates or resizes render targets or textures on a user action (open, toggle,
   resize), or (c) blocks the main thread waiting on a worker, the GPU or the game. Name each with its ms in a
   census table (file, what, when, frame cost before).
2. **Fix by rule, for all of them:** read back on a later frame (as `ReadShots` does); create targets ahead (at
   boot, room load, or on the resize itself, spread over frames) and resize them lazily off the open frame; never
   sleep or spin on the main thread: hold the last picture, or skip a draw, until the fresh one is ready. Keep what
   the player sees the same (the report's map picture, the still, the restored picture).
3. **The map's textures after F7:** re-read the room's materials on a look or foliage change (`LiveLook` already
   signals it), for the minimap and the room map.
4. **Keep it measured:** extend `PcMenuBench` (or a sibling bench) with the open after a UI-scale change and the
   report filing, so a regression shows up; say whether it belongs in `tools/release.sh`'s checks (it must stay
   short).

## Checks

- EditMode tests for each rule you add; `tools/unity.sh check`;
  `tools/unity.sh test EditMode 'PcMenuTests|PauseInfoTests|BugReport|MapRenderer|HiddenPower|<yours>'` (use the
  real fixture names you find).
- On x-left `--exclusive` (short runs): each of the five before and after, with main-thread work, render thread and
  GPU (mean, p95, p99), on Vulkan and once on OpenGL for the report. On x-boss hidden: the bench passes.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/ui-hitches/REPORT.md` in the worktree, first line `ready <sha>`: the census table, each fix and what
it covers, the before/after numbers, the bench changes and the test totals. Commit it with `git add -f` as the last
commit, clean your run folders on both boxes, and stop.
