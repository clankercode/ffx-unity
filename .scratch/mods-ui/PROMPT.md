# Lane B357 mods-ui (agy Gemini 4 Neon, high)

You own lane B357 in the worktree `/data/projects/ffx-unity-wt/mods-ui` (branch `lane/mods-ui`).
The brief is `docs/lanes/briefs/B357-mods-ui.md`. Read it, then do it, the whole class,
with tests that fail first and live pictures and a 60 fps clip. Commit slice 1 before you start slice 2.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui`;
  developer saves only; the owner report copies named in the brief are text and pictures only (no saves); never
  `~/.config/unity3d/`; clean the box afterwards (`--host x-left clean --all`).
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- Look at your own pictures before you call anything done.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
- Finish with `.scratch/mods-ui/REPORT.md` (line 1 `ready <sha>` or `blocked <sha>`), committed last with
  `git add -f`, then stop.
