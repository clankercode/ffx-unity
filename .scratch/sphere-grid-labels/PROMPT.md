# Lane B348 sphere-grid-labels (agy Gemini 4 Neon, high)

You own lane B348 in the worktree `/data/projects/ffx-unity-wt/sphere-grid-labels` (branch `lane/sphere-grid-labels`). The brief is
`docs/lanes/briefs/B348-sphere-grid-labels.md`. Read it, then do it, the whole class, with tests that fail first and live pictures.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels`;
  developer saves only; the owner report copies named in the brief are text and pictures only (no saves); never
  `~/.config/unity3d/`; clean the box afterwards (`--host x-left clean --all`).
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- Look at your own pictures before you call anything done.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
- Finish with `.scratch/sphere-grid-labels/REPORT.md` (line 1 `ready <sha>` or `blocked <sha>`), committed last with
  `git add -f`, then stop.
