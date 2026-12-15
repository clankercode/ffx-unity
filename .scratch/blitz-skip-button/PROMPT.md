# B385 blitz-skip-button (glm54)

You own lane B385 in `/data/projects/ffx-unity-wt/blitz-skip-button` (branch `lane/blitz-skip-button`). The brief is
`docs/lanes/briefs/B385-blitz-skip-button.md`: read it first, then `docs/lanes/RULES.md` and
`/data/projects/ffx-unity/.scratch/crash-continue.md`. Do everything the brief asks, including its checks and the census.
This is a small lane: compile + the filtered EditMode run + the one live log; the full suite only if you touch shared code.

## Finish

Write `.scratch/blitz-skip-button/REPORT.md` (line 1 `ready <sha>` or `blocked: <why>`; then the cause with its
evidence, each fix with its commit, the tests that failed first, the census table, the live log and what it shows, and
every check with its result), commit it last (`git add -f` for REPORT.md only), then send the lead ("main") one line:
`B385 ready <sha>` or `B385 blocked: <why>`, and stop.

## Rules

- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs in the background; wait on their exact PID (`$!`, `wait`, `tail --pid`) and keep working.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents. No images (you
  can't read them): use logs and numbers.
- Players only through `tools/xleft.sh` (`--exclusive` windowed runs only, at most 300 s); developer saves only;
  never `~/.config/unity3d/`; nothing derived from the game in git; clean the boxes after.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never close the Unity Hub editor. Never touch other worktrees.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
