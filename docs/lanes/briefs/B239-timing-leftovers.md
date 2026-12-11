# B239 timing-leftovers: dead frame-timing code and the hall rerun (B237 follow-ups)

B237 `gl-frame-times` (landed 7480ffa3e) left three follow-ups (BACKLOG, the B237 **Landed** note):
1. `Runtime/Debug/BugReports.cs` about lines 1198-1204 (B231's frame ring) still has the
   `FrameTimingManager.IsFeatureEnabled()` fallback that B237 removed from `Sample()` as dead: frame timing stats
   stay off (`ProjectSettings.asset` `enableFrameTimingStats: 0`), so it never runs.
2. `Runtime/SelfTests/CameraCutsceneSelfTest.cs` about line 1013 calls `FrameTimingManager.CaptureFrameTimings()`
   every frame, which B237 measured as useless with the stats off.
3. The ×1 Great Hall run was measured before the review fixed `--camera-cutscene-talk-all` (it now skips objects
   and counts rounds only once it walks). Third person was +0.86 ms over Game at p95, close to the 1 ms limit.

## Start from

`tools/wt.sh new timing-leftovers`. Read `docs/lanes/RULES.md` (the frame-time rule),
`.scratch/landed/gl-frame-times/REPORT.md` and `REVIEW.md` in the main tree (commands, save, results), and the
two code places above. Find every other `FrameTimingManager` use (`grep -rn FrameTimingManager unity/FFXUnity/Assets`)
and treat the class: each one is dead or alive for the same reason.

## Do

1. Remove the dead fallbacks and per-frame captures (every place, not only the two named), or keep one with a
   one-line reason if it really runs. Tests stay green; add one only if logic remains.
2. Rerun the hall event at ×1 through the proposal scene and the FMV, on x-left, windowed at the largest size it
   holds (1861×1024), with the B221/B237 save and flags, in **Third** and **First** (Free is not like for like).
   Report main-thread work, render thread and GPU (mean / p95 / p99), the worst frame, and the gap to Game on the
   same run. If Third is over 1 ms worse at p95, find the cause (profile markers, not guesses) and fix it if
   small; otherwise write a BACKLOG-ready note.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Bench|BugReport|FrameTime|Camera|BoxHold"`.
- The two hall runs, with numbers in the report.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/timing-leftovers tools/xleft.sh sweep 7 15 27` only if something drawn
  changes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/timing-leftovers`.
  - Use the save B237 used (developer save, or the read-only owner copy it named); never `~/.config/unity3d/`.
    Delete save copies from the boxes when done.
  - `--exclusive` runs last at most 300 s, windowed only. Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; logs stay in `.scratch/timing-leftovers/`. The game
  folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.

## When done

1. Write `.scratch/timing-leftovers/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then each removed
   place (file:line), the per-camera table, any cause found, and the checks with numbers.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop and reply with line 1 of REPORT.md.
