# B241 cloth-own-cameras: cut the C# cloth's cost per surface (B240 follow-up (a))

B240 `hall-talk-all` (landed af8cada5a) measured the Great Hall event at ×1, 1861x1024, on x-left. Third person
fails the frame-time rule on the mean only: +1.48 ms of main-thread work over Game (p95 +0.64). First passes.
- **The cause:** B194's C# cloth (`ClothView.StepFallbacks`). FFXU's own cameras show people the game camera hides,
  so more cloth runs: 55 surfaces / 2,521 vertices a frame under Third, against 34 / 1,570 under First.
- **The cost:** about 0.1 ms a frame, plus 18-20 µs a surface. That splits into:
  - the job: 11 µs (`ClothFallbackJob.Run`, 6 iterations a step);
  - the pose: 4 µs (`ClothFallback.PoseNow`, bone matrices read one surface at a time);
  - the writes: 5 µs (the texel loop after the job, `ClothFallback.AfterJob` / the atlas writes).

The evidence is in the main tree's `.scratch/landed/hall-talk-all/REPORT.md` (BACKLOG-ready), with its `REVIEW.md`,
`hall.sh` and `table.sh`.

## Start from

`tools/wt.sh new cloth-own-cameras`. Read:
- `docs/lanes/RULES.md` (the frame-time rule, "fix the class");
- `Runtime/Effects/ClothView.cs` (`StepFallbacks`, the B240 split stamps `FallbackPoseMs`, `FallbackJobMs`);
- `Runtime/Effects/ClothFallback.cs` (`PoseNow`, `AfterJob`, `Iterations`);
- `Runtime/Effects/ClothFallbackJob.cs`;
- the BACKLOG B194, B208 and B218 notes (what the cloth must keep: drape, no stretch, re-entry, cut frames).

## Do

Bring the per-surface cost down for every room and camera, not only the hall. Measure each step; don't guess.
1. **Pose:** read each character's bone matrices once a frame and share them among its surfaces, rather than once
   per surface.
2. **Writes:** write the texels inside the Burst job, or in one tight pass, so the main thread does no per-vertex
   work after the job.
3. **Job:** try a cheaper step for surfaces far from the drawing camera or small on screen. For example, fewer
   iterations, or a half-rate step that is blended between steps (memory `all-3d-animation-smooth`: never a visible
   30 Hz step).
   - Keep full quality near the camera.
   - Keep B208's limits on stretch and speed, using the self-test counters the cloth already has.
4. **Tests:** EditMode tests for any rule you add (the far/near choice, the shared bone matrices).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|Camera|BoxHold"`.
- **Before and after on one build pair:**
  - the hall run in `Game,Third` (B240's `hall.sh`, the same save and flags);
  - a cloth bench room (B208's kino07).

  Report main-thread work, render thread and GPU as mean / p95 / p99, plus the cloth split. The aim is Third within
  1 ms of Game on the mean.
- **Look:** cloth must not visibly change near the camera. Show it from the numbers B208's self-test gives (stretch,
  speed, slip; re-entry peak).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-own-cameras tools/xleft.sh sweep 7 15 27` stays exact or within
  B208's tolerance; say which.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-own-cameras`.
  - Use the read-only owner save copy B240 used, or developer saves. Never use `~/.config/unity3d/`.
  - Delete save copies from the boxes when you are done.
  - `--exclusive` runs last at most 300 s and are windowed only. A hall run is longer, so run it shared. Discard any
    run where other players average over about 2% GPU (xleft.sh's GPU line), and run it again.
  - Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git. Logs stay in `.scratch/cloth-own-cameras/`.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/cloth-own-cameras/REPORT.md` (at most about 400 words, plus tables):
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - each change (file:line);
   - the before/after tables;
   - the look numbers;
   - the checks, with numbers;
   - an owner-check text, if there is anything to look at.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop, and reply with line 1 of REPORT.md.
