# B384 blitz-top-scorers (agy Gemini 4 Neon, high)

You own lane B384 in `/data/projects/ffx-unity-wt/blitz-top-scorers` (branch `lane/blitz-top-scorers`). The brief is
`docs/lanes/briefs/B384-blitz-top-scorers.md`: read it first, then `docs/lanes/RULES.md` and
`/data/projects/ffx-unity/.scratch/crash-continue.md`. Do everything the brief asks, including its checks, a census
for the class, and pictures you look at yourself.

This is an owner idea, not a bug report: build what the brief describes. Native is touched, so run
`tools/native.sh` clippy/build/test/install-unity before the Unity checks.

## Finish

Write `.scratch/blitz-top-scorers/REPORT.md` (line 1 `ready <sha>` or `blocked: <why>`; then each cause with its
evidence, each fix with its commit, the tests that failed first, the census, pictures and what each shows, timings,
cost and every check with its result), commit it last (`git add -f` for REPORT.md only), then stop.

## Rules

- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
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
