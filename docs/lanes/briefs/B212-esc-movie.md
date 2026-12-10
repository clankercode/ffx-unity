# B212 esc-movie: Esc sometimes doesn't open the PC menu during a movie

From `docs/lanes/BACKLOG.md` ("Esc sometimes doesn't open the PC menu during a movie", audio-buses round 4,
2026-12-05; intermittent). Players may see it as an Esc press that does nothing during a movie.

## What is known

- The movie self-test `--media-menu-pause` (save 22, `Runtime/SelfTests/MediaSelfTest.cs`) failed with "the Esc
  menu did not open (route OpenMenu)". Esc was sent and the route said OpenMenu just before and 2 s after, but the
  game didn't pause. One run passed and another failed on the same player.
- Leads:
  - `PauseView` input code: since cutscene-skip (0a38773), an Esc may be eaten while a skip is active (look for
    the skip-cancel branch);
  - `GameInput.OwnKey` / `WithholdUntilReleased` (`Runtime/GameInput.cs:55`, `:278`) may hold Esc;
  - the self-test's synthetic keyboard may not be `Keyboard.current` on the frame `PauseView` polls.

## Do

1. Reproduce: run `--media-menu-pause --devsave=22` several times (at least 10) on ffxu-dev and count failures.
2. Find the cause from the code and the run logs, and fix it for every Esc path (movie, cutscene, skip, battle),
   not just this test.
3. Add an EditMode test for the cause, and a repeat-run check (e.g. a `--repeat=N` or a script in `tools/` that runs
   the self-test N times and counts).
4. Show it: 20 runs after the fix, 0 failures.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Pause|GameInput|Media|CutsceneSkip|FfxuKeys"`.
- The repeat runs above; `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge results from logs, self-test lines, numbers and tests. If a
  picture must be judged, say so in the report and the lead will have it looked at.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-movie`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working. Don't end
  your turn to wait.

## When done

1. Write `.scratch/esc-movie/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each cause and fix (file:line), the evidence paths in `.scratch/`, the checks with numbers, the cost
     (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (or "nothing to
     try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
