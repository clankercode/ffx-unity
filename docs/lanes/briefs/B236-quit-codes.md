# B236 quit-codes: every self-test and failure quit keeps its exit code over a movie (B229 review follow-up)

B229 `movie-quit` (landed 894672da9) added `SelfTestExit.Quit(code)`
(`unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/SelfTestExit.cs`). It goes through `MovieView.Quit`, which stops a
playing movie the safe way and keeps the exit code. Only 34 files use it. About 110 raw `Application.Quit(...)`
calls in 107 files under `Runtime/` still quit directly. When a movie is playing, `MovieView`'s quit hook refuses a
raw quit and begins it again, and the code the caller asked for is lost. A `Quit(1)` with no FAIL verdict line in the
log ends with 0 (B229 review, `.scratch/landed/movie-quit/REVIEW.md` in the main tree, "Exit code lost"). Also open:
the stall watchdog's exit and `MediaSelfTest.cs:657`'s 15 s quit fallback thread.

## Start from

`tools/wt.sh new quit-codes`. Read:
- `SelfTestExit.cs`;
- `MovieView.cs`: `Quit`, `WantsToQuit`, `OutsideExitCode`, `IsFailVerdict` (about lines 1960-2060);
- `GameHost.cs:443` (`FailStartupPack`);
- `grep -rn 'Application.Quit(' unity/FFXUnity/Assets/FFXU/Runtime`.

## Do

1. **Fix the class.** Every `Application.Quit` in `Runtime/` (self-tests, benches, `--loadpack` failures,
   `ClassicFrameTimes`, anything else) goes through `SelfTestExit.Quit(code)`, keeping its code. Leave alone:
   - the game's own Quit menu path, which `MovieView` already handles;
   - `MovieView`'s own final call;
   - anything that must run in the editor (`#if !UNITY_EDITOR` blocks stay as they are).

   If a call site can't use it (it runs off the main thread, or before `MovieView` exists), say why and make it safe.
   For example, `MovieView.Quit` with no instance falls back to `Application.Quit(code)`; check this.
2. **The watchdog exits:** the stall watchdog and the 15 s fallback in `MediaSelfTest`. Make them end with the code
   they mean, through `Environment.ExitCode` + `Application.Quit` or the existing path. Say how a hard
   `Environment.Exit`/kill keeps the code.
3. **Guard:** add an EditMode test that scans `Runtime/**/*.cs` and fails on any raw `Application.Quit(` outside a
   short allow-list (each entry with its reason). No new raw quit can come back unseen.
4. **Live proof:** a self-test that fails with `Quit(1)` and no FAIL line, run over a movie (B229's close check or
   `selftest-movie` with a planted failure flag, if one exists; else add a small test-only flag), must now end with
   exit code 1 on the player. Show one before (`ffxu-dev`) and one after.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode` in full. This touches shared code: about 107 files.
- One live run as in item 4, on x-boss (hidden) or x-left.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/quit-codes tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/quit-codes`.
  - Use developer saves only.
  - Never touch windows on this machine's desktop.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:**
  - Run one Unity job at a time.
  - Check `free -g` first, and wait while it shows under 10 GB.
  - `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`.
  3. `python3 -I tools/check-privacy.py`.
  4. Commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/quit-codes/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - the count of call sites changed;
   - the allow-list, with reasons;
   - the watchdog changes;
   - the live before and after exit codes;
   - the checks, with numbers.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop (the lead watches for REPORT.md).
