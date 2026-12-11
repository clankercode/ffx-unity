# B231 report-frames: frame times in the bug report, and size-aware culling padding (B221 follow-ups b, c)

B221 `fp-cutscene-lag` (landed aaa55d2c, owner check 211) left these open (BACKLOG, the B221 **Landed** note;
review in `.scratch/landed/fp-cutscene-lag/REVIEW.md` in the main tree):

(b) The owner's slow-scene report had no frame times, so the lane had to guess when and where the time went.
    The bug report's snapshot should carry the recent frame times.
(c) The own cameras (Third, First, Free) pose only characters inside their frustum, padded by a fixed 35-unit
    box (70 wide, 12 up). Large bodies (Shoopuf, big monsters, mounts) whose root is far from their body may pop
    in at the very edge of the view when the camera turns.

## Start from

`tools/wt.sh new report-frames`. Code: `Runtime/Debug/BugReports.cs` (the report: `report.md`, `snapshot.txt`),
`Runtime/Debug/BenchSamples.cs` and the FPS HUD (whatever keeps recent frame times), `StateView3D.cs` (about
line 242, the own-camera frustum cull and its padding; B221's `Shows`, `CulledByGameFrustum`, `_frustumPlanes`).

## Do

1. **(b) Frame times in the report.** Add to `report.md` (a short block) and `snapshot.txt` (full): the last
   ~10 s of frame times. Use what the game already keeps if it can, and never add a per-frame allocation:
   - main-thread work minus waits/sleeps, render thread and GPU, if available (see `docs/lanes/RULES.md` and the
     FPS HUD for what is measured), as mean, p95, p99 and the worst frame with its age;
   - the time between frames beside it, labelled as such.
   Also the current camera mode, game speed and look (Classic/Remastered), if not already there. Keep the
   report's open time as it is (B129/B140 made it fast; measure before and after).
2. **(c) Size-aware padding.** Pad each character's cull test by its own size (its renderers' bounds, or the
   model's bind-pose extent), not one fixed box, so a large body is posed before any part of it enters the view.
   Keep the cost flat (bounds kept, not recomputed per frame) and no per-frame allocation. A census over the
   monster and NPC models: list the ones whose extent exceeds the old 35-unit box.
3. Tests for both (EditMode): the report block's format and numbers from a fake sample ring; the padding rule
   (a large body just outside the view counts as in; a small one far outside does not).

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BugReport|Bench|CameraCutscene|GameStateView|ThirdPerson|OpsCameras|Camera"`.
- One live bug report on a developer save (x-boss, hidden player): the frame-time block is filled in.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/report-frames tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/report-frames`.
  Developer saves only. `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While
  ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code. Bug reports made in tests stay in `.scratch/` and are deleted from the boxes.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/report-frames/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then each item's
   outcome with evidence, each change (file:line), the census, the checks with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
