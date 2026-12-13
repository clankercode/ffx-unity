# B266 stop-screen: the "game stopped" screen fits and works at every window shape

Owner report: at a normal 16:9 window the stop screen (`GameStoppedView`) is unreadable and its menu unusable. The
long headline (the whole caller chain, in large bold type) fills the panel; the report box collapses to a sliver;
the "Return to title" button sits under the key-hint row; the rest of the buttons run off the panel. It reads fine
at a taller window. Pictures (read-only): `/data/projects/ffx-unity/.scratch/owner-2026-12-13c/crash-screen-16x9.png`
and `crash-screen-tall.png`.

## Do

1. Headline: a short plain line ("The game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos)"), at most
   two lines; the full chain belongs in the report box only.
2. The report box scrolls and takes the free height; the buttons and the key hints always stay fully visible and
   never overlap, at 4:3, 16:9, 21:9, short windows (e.g. 1280×600) and UI scale 1.0-1.5. The panel never runs off
   the screen.
3. Keyboard, pad and mouse all reach every button; "Copy report" still copies the full text.
4. Fix the class: check the other full-screen FFXU message panels built the same way (load failure, bug-report
   confirm, other `*View` overlays with a long headline) for the same overflow, and fix any that share it.
5. A self-test or EditMode layout test that fails on the old layout (long chain at 1920×1080: buttons clipped or
   overlapped) and passes now. `GameStoppedSelfTest` exists: extend it with window sizes and a long chain.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "GameStopped|<the other views you touch>"`.
- Live pictures at 1920×1080, 1440×1080, 2520×1080 and 1280×600, Classic and Remastered, with a long chain
  (the self-test's forced stop). Crop and look at each yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/stop-screen tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/stop-screen/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; then the cause, the fix, the other views
checked, the tests (failing without the fix), the pictures and the sweep.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "test only what you touched", "Lua first" where it fits) and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/stop-screen`. Developer
  saves only (never `~/.config/unity3d/` or `.scratch/owner-*` saves). `--exclusive` ≤300 s, windowed. Never touch
  windows on this machine's desktop. Make sure the player is built from your head (`xleft.sh sync`). Clean both
  boxes after.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/stop-screen/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
