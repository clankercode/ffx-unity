# B287 load-followups: two leftovers from B279 load-audio

Lane B279 `load-audio` (landed 798bd7982; review `.scratch/landed/load-audio/REVIEW.md`) left two follow-ups in
`docs/lanes/BACKLOG.md` ("Audio pauses during loads"). Do each as its own commit.

1. **`LoadingScreen` clears on `host.GameStopped`.** Today the loading screen (`UI/LoadingScreen.cs`, lanes B95/B106/
   B279) can stay up if the game stops while a load is pending (quit to title, a failed load, a crash restart).
   Clear it, and its holds, when the host raises `GameStopped`, the same way it clears on a finished load. Test: a
   loading screen shown, then `GameStopped`, is gone with no hold left (fails without the change).
2. **`ResultsLoadFlashTest` waits for foliage reveals over 1 s.** The self-test
   (`Runtime/SelfTests/ResultsLoadFlashTest.cs`) can read a frame while a long foliage reveal still holds the
   picture, and so fail on a slow box. Make it wait for the reveal to finish (the reveal's own done signal, with a
   cap), not a fixed time. Run it live (developer save, `docs/dev-tools.md`) on x-boss twice and show it passes.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "LoadingScreen|ResultsLoadFlash|LoadAudio|Foliage"`.
- The self-test live twice on x-boss (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-followups tools/xleft.sh --host
  x-boss ...`); no sweep needed.

## Report

`.scratch/load-followups/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; each item's change and test (failing
without it), the live runs; an owner-check text if the owner can see a difference. Commit it with `git add -f`
last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-followups`; developer
  saves only (never `~/.config/unity3d/` or `.scratch/owner-*`); never touch windows on this machine's desktop;
  player built from your head (`xleft.sh sync`); clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; never end your
  turn to wait.
- Nothing derived from the game in git. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
