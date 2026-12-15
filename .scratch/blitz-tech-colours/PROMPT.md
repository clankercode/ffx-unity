# B376 blitz-tech-colours (glm54)

You own lane B376 in `/data/projects/ffx-unity-wt/blitz-tech-colours` (branch `lane/blitz-tech-colours`). The brief is `docs/lanes/briefs/B376-blitz-tech-colours.md`: read it first,
then `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md`. Do everything the brief asks,
including its checks, a census for the class, and pictures you look at yourself.

## Finish

Write `.scratch/blitz-tech-colours/REPORT.md` (line 1 `ready <sha>` or `blocked: <why>`; then the cause, each fix with its
commit, the tests that failed first, the census, pictures, cost and every check with its result), commit it last
(`git add -f` for REPORT.md only), then stop.

## Rules

- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Do not read images yourself; log values instead.
- Long jobs in the background; wait on their exact PID (`$!`, `wait`, `tail --pid`) and keep working. Don't end
  your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only through `tools/xleft.sh` (`--exclusive` windowed runs only, at most 300 s); developer saves only;
  never `~/.config/unity3d/`; never load or copy an owner report's saves; nothing derived from the game in git;
  clean the boxes after.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never close the Unity Hub editor. Never touch other
  worktrees.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
