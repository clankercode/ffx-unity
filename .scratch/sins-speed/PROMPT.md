# Lane B351 sins-speed (Opus, high)

You own lane B351 in the worktree `/data/projects/ffx-unity-wt/sins-speed` (branch `lane/sins-speed`).
The brief is `docs/lanes/briefs/B351-sins-speed.md`: find why game speed has no effect in the sins02 field,
fix the class with a census, tests that fail first, and live numbers.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sins-speed`;
  developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`; clean the box afterwards.
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID and keep working.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
- Finish with `.scratch/sins-speed/REPORT.md` (line 1 `ready <sha>` or `blocked <sha>`), committed last with
  `git add -f`, then reply with its first line and stop.
