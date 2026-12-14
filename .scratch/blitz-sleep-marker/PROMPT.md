# Lane B362 blitz-sleep-marker (glm-5.4)

You own lane B361 in the worktree `/data/projects/ffx-unity-wt/blitz-sleep-marker` (branch `lane/blitz-sleep-marker`). The brief is
`docs/lanes/briefs/B362-blitz-sleep-marker.md`. Read it, then do it, the whole class, with tests that fail first.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- **Never open or read image files** (png, jpg, mp4): check layout with text (logged rects, LayoutReport, test
  asserts). Say which pictures you made so the lead can look.
- Players only through `tools/xleft.sh --host x-left` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-marker`; developer
  saves only; the owner report copy named in the brief is text only; never `~/.config/unity3d/`; clean the box
  afterwards (`--host x-left clean --all`).
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID. Batch tool calls; never poll in short loops. On a 429 or
  rate limit, wait 60-90 s and carry on.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
- Finish with `.scratch/blitz-sleep-marker/REPORT.md` (line 1 `ready <sha>` or `blocked <sha>`; cause, change, tests that failed
  first, checks, pictures made, owner-check line), committed last with `git add -f`, then stop.
