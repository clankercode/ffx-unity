# B226 movie-watch: the movie watch's leftovers (B223 follow-ups)

B223 `movie-black` (landed cd9425ff, owner check 214) made FFXU notice a movie whose picture never comes: it asks
for the stock file again at 4 s, restarts the decoder at 3 s (twice), and ends the movie after 10 running seconds
without a picture. Its review left these open (BACKLOG, "Black screen after the Seymour FMV", follow-ups (a)-(f)):

(a) an unskippable movie with no picture stays black, with its sound, for up to 10 s;
(b) a stock import slower than 10 running seconds ends the movie, though the file is only slow;
(c) a decoder that stalls after its first frame is not watched;
(d) the owner's suspected cause (thread-pool starvation) was not reproduced;
(e) the re-ask doubles a slow read;
(f) `MovieView.StockParts` (`Runtime/Media/MovieView.cs:62`) is unused.

## Start from

`tools/wt.sh new movie-watch`. Read `.scratch/landed/movie-black/` (REPORT.md, REVIEW.md) and
`Runtime/Media/MovieView.cs`. The movie self-test is `MovieCloseTest.cs`; developer save 22 plays LCI_us.

## Do

1. **(c) A stalled decoder:** watch the picture after the first frame too. If no new frame arrives for N running
   seconds while the game's movie plays and FFXU is not holding it, use the same restart-then-end path. Say what
   N is and why (the slowest real movie's longest gap between frames, measured).
2. **(b) and (e) Slow imports:** tell "slow" from "lost". While the stock read is still making progress (bytes
   read growing), don't count it against the 10 s and don't re-ask; re-ask only when the read has stopped.
   Never two reads of one file at once.
3. **(a) Unskippable movies:** while there is no picture, show a still: the movie's first decoded frame if there
   is one, else a plain dark card with the movie's name, so the screen is never just black. Sound goes on as now.
4. **(d) Thread-pool starvation:** try to reproduce it: start the movie while the thread pool is saturated (a
   test-only flag that fills it), and see if the import stalls. If it does, move the import off the shared pool
   (its own thread or a dedicated scheduler). Report what you found either way.
5. **(f)** Use `StockParts` in the "no picture" log line, or delete it.
6. Tests for each: stalled decoder, slow-but-progressing read, lost read, no double read, still card.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|CutsceneSkip|SkipFmv|Focus|NoPicture"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-watch tools/xleft.sh sweep 7 15 27` stays exact.
- One live movie run from developer save 22, and one with each planted fault (test flags only).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** you can't open images. Write paths and what each shows; the lead judges them.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-watch`.
  Developer saves only. `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While
  ffx-multiplayer holds x-boss, one FFXU player runs there at a time.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded; wait on exact PIDs.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/movie-watch/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then each follow-up's
   outcome with evidence, each change (file:line), the checks with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Send the lead a 3-line summary and stop.
