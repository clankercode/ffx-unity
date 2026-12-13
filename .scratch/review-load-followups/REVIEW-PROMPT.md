# Independent review of B287 load-followups, already landed (medium effort)

B287 `load-followups` (brief `docs/lanes/briefs/B287-load-followups.md`) was done by an agy lane, self-checked, and
landed without an independent review as `a065dc3c8` (lane head 6bfd16f38; report in
`/data/projects/ffx-unity/.scratch/landed/load-followups/REPORT.md` if present, else `git show a065dc3c8:.scratch/
load-followups/REPORT.md`). You review it after the fact, in this worktree
`/data/projects/ffx-unity-wt/review-load-followups` (branch `lane/review-load-followups`, from current `ffxu-dev`).
The change: `git diff a065dc3c8^1 a065dc3c8` (9 files, +479/-30): `LoadingScreen.cs`, `LoadingView.cs`,
`LoadingModel.cs` (clear on `host.GameStopped`, commit fde2dea29), `ResultsLoadFlashTest.cs` (wait for the foliage
reveal's done signal, cap 6 s, commit 13c1790b1), and tests `LoadingScreenTests.cs`, `ResultsLoadFlashTests.cs`.

## Do

1. **GameStopped clear.** Check the loading screen and every hold it owns (B95 load hold, B106 results grace, B279
   load audio pause, any input/time hold) are released on `GameStopped`, exactly once, with no event leak (subscribe
   and unsubscribe balanced, also on destroy and on a second start). Check a load that finishes *after*
   `GameStopped` (or a start right after a stop: quit to title, then Load) cannot bring a stale screen back or clear
   the new one.
2. **Self-test wait.** The reveal's done signal: is it the real end of the reveal (not a frame early), can it never
   fire (no flora in the room, Classic look, foliage off) and so always burn the 6 s cap or fail? The cap must end
   with a clear failure line, not a pass.
3. **Tests.** Each new test fails without its change: run one mutation yourself.
4. Fix what you find, each as its own commit with a test.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "LoadingScreen|ResultsLoadFlash|LoadAudio|Foliage"`.
- Live once on x-boss: `--selftest-results-load-flash` (see `docs/dev-tools.md`) with a developer save, from your head
  (`xleft.sh sync`), `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-load-followups`. Read the log yourself.

## Finish

Write `.scratch/review-load-followups/REVIEW.md`:
- line 1 the verdict: `fine` (nothing to land), `land` (fixes to land) or `fixes needed` (problems you couldn't fix);
- line 2 `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups.

Commit it last (`git add -f`) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-load-followups`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. Windowed; never touch windows on
  this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
