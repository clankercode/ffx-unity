# B235 pool-black: black window or black capture while the thread pool is filled (B226 follow-up l)

B226 `movie-watch` (landed 19407679e) found that the pictures its check took while `--movie-fill-pool` filled the
.NET thread pool were black. The same moments without the fill showed the movie picture or the missing-movie card.
It never worked out whether the **window** really goes black, or whether only **Unity's capture** (`ScreenCapture` /
the check's read-back) comes back black. See `.scratch/landed/movie-watch/REPORT.md` in the main tree, "Found on the
way, open" item 1, and the `pool/` and `pool-ask/` evidence lines above it. The owner's slow-movie report (B226 (d))
blamed a starved thread pool. If the window goes black whenever the pool is full, players can see it.

## Start from

`tools/wt.sh new pool-black`. Read `Runtime/SelfTests/MovieCloseTest.cs` (`--movie-fill-pool`, about lines 56, 196
and 743), `Runtime/Media/MovieView.cs` (`CardPicture` and how stills are read back), and how the self-tests take
pictures (grep `ScreenCapture`, `ReadPixels`, `AsyncGPUReadback`). Also read `tools/xleft.sh` (`shot` or whatever
grabs the window from outside the player, e.g. an X11 grab).

## Do

1. **Which is black.** Run the B226 `pool` case again (a movie with the pool filled). At the same moments, take two
   pictures:
   - the player's own capture;
   - a capture of the window from outside the player (an X11 grab of the window on the box, through
     `tools/xleft.sh`).

   Report the black/not-black result for each pair, with the times. If xleft.sh has no outside grab, add a small
   one (only for windows the run started, by the PID xleft.sh recorded).
2. **Why.** If only the capture is black, find which call waits on the pool or fails:
   - the read-back's completion (async callbacks on the pool);
   - a `Task` continuation;
   - `WaitForEndOfFrame` (B226 found that `WaitForEndOfFrame` never resumes in the hidden runs).

   If the window is black too, find what in the frame waits on the pool (the movie decoder's callbacks, the stock
   read's continuation, UI Toolkit). Use stack samples or timing logs, not guesses.
3. **Fix the class.** Fix the shared cause wherever it applies:
   - Capture only: move the capture off the pool (its own thread or a main-thread poll), and make the B226
     check judge the black picture instead of saying "not judged".
   - Window: keep frame work off the pool (a dedicated thread for the blocking part, or `ConfigureAwait`
     that comes back to the main thread) and grep for every other frame path that awaits pool work.

   If you can't fix it, explain why with evidence and add a BACKLOG-ready note.
4. **Tests:**
   - EditMode for any logic you add;
   - the B226 `pool` and `pool-ask` cases on a player, before and after, with the pictures' grey levels.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|NoPicture|Quit|Capture|Shot"`.
- The player runs above on x-left (or hidden on x-boss), plus
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pool-black tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run them only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pool-black`.
  - Use developer saves only.
  - `--exclusive` runs last at most 300 s.
  - Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, only one FFXU player runs there at a time; use x-left then.
- **Pictures:** pictures stay in `.scratch/pool-black/`; nothing derived from the game goes into git.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - The game folder, `upstream/` and ffx-rust are read-only.
  - Never read the 20.7 GB VBF whole.
  - No GPL/LGPL code.
- **The machine:**
  - Run one Unity job at a time.
  - Check `free -g` first, and wait while under 10 GB.
  - `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`.
  3. `python3 -I tools/check-privacy.py`.
  4. Commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/pool-black/REPORT.md`. Line 1 is `ready <sha>` (or `blocked <sha>`). Then:
   - which was black (the paired pictures' grey levels and times);
   - the cause, with evidence;
   - each change (file:line);
   - the tests and checks, with numbers;
   - the owner-check text, if the window was black.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop (the lead watches for REPORT.md).
