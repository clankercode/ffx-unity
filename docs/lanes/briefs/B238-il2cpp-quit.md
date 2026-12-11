# B238 il2cpp-quit: quit over a movie on an IL2CPP player and from a minimized window (B229 follow-ups)

B229 `movie-quit` (landed 894672da9) and B236 `quit-codes` (landed c06c7c5e7) made a quit during a movie stop the
movie first and keep the exit code. Two cases were never run (BACKLOG, the B229 **Landed** note):
- **an IL2CPP player.** `MovieView.AskedThrough()` builds a `StackTrace` inside Unity's `wantsToQuit` hook to tell
  FFXU's own quit from an outside one. Under IL2CPP, stack frames can be stripped or inlined, so this check may
  misread every quit as an outside one, or none.
- **closing a minimized window** during a movie (B81/B69 pause and throttle the player while it is minimized).

## Start from

`tools/wt.sh new il2cpp-quit`. Read:
- `docs/lanes/RULES.md` ("IL2CPP-safe code"), `tools/unity.sh` (`FFXU_BACKEND=il2cpp ... build linux64`);
- `Runtime/Media/MovieView.cs` (`Quit`, `QuitNow`, `WantsToQuit`, `AskedThrough`, `OutsideExitCode`);
- `Runtime/SelfTests/SelfTestExit.cs`, `Runtime/SelfTests/MovieCloseTest.cs` (B226/B229's close checks);
- `.scratch/landed/movie-quit/REPORT.md` and `REVIEW.md`, and `.scratch/landed/quit-codes/REPORT.md` in the main
  tree, for the exact commands and flags of the live runs.

## Do

1. **IL2CPP.** Build an IL2CPP Linux player (`FFXU_BACKEND=il2cpp tools/unity.sh build linux64`, into your own
   output folder). On it, repeat the B229/B236 live checks:
   - a close from outside over a movie (3 runs): the player ends within about a second, as on Mono;
   - FFXU's own `SelfTestExit.Quit(1)` over a movie: exit code 1;
   - a passing self-test: exit code 0.

   If `AskedThrough()` misreads under IL2CPP, replace the stack walk with an explicit flag set by FFXU's own quit
   path (works on both backends), and say which one it was with the log lines.
2. **Minimized close.** On a Mono player, minimize the window while a movie plays (the run's own window only, by
   the PID `xleft.sh` recorded; e.g. `xdotool windowminimize` on x-left), then close it from outside. It must end
   within about 2 s with the usual quit lines. If it hangs, find why (throttled loop, paused decoder) and fix it.
3. **Tests:** EditMode for any logic you change (e.g. the quit-origin flag).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|Quit|SelfTestExit"`.
- The live runs above on x-left (windowed) or x-boss (hidden), with their exit codes and times in the report.
- No sweep unless something drawn changes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/il2cpp-quit`.
  - Use developer saves only. Never touch windows on this machine's desktop; on x-left, touch only windows of
    players you started.
  - While ffx-multiplayer holds x-boss, only one FFXU player runs there at a time.
- **Images:** don't open or read images. Judge from logs, exit codes and times.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB. An
  IL2CPP build is long: run it in the background, wait on its PID, keep working.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.

## When done

1. Write `.scratch/il2cpp-quit/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then the IL2CPP results
   (exit codes, times, the origin log lines), the minimized-close result, each change (file:line), and the checks.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`) and
   delete your IL2CPP build output.
4. Stop and reply with line 1 of REPORT.md.
