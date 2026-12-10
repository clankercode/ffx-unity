# B223 movie-black: a black screen after the Seymour movie, with Skip FMV still shown

Owner (2026-12-10 14:08, build 119, report `guad06` 1408): in the Guadosalam mansion's Great Hall (map 141
`guad06`, story 1104, event `gu/guad0600`), at ×2 game speed, "after seymour FMV showing zanarkand in guadosalam,
i've just got a black screen. 'skip fmv' button still shows up. will try pressing it." The report's snapshot was
taken in "a movie" mode at EventFrame 14101, PlayerControl False. The movie was `PRO_us.webm` (open 1; "plays at
most at ×2 (asked ×4)"). The window lost and regained focus twice while the movie played (frames 186164-187045
and 193977-194530). The log ends with "slow: update 85191 has run for 10 s", with the game's main thread in
`FFXApplication_animate` and the video reading thread waiting. Window 3440×1440, Remastered.

An older bug looked like this one: B42 `resume-control` (2026-12-05) fixed "the movie view's black backdrop stayed
up after a long unfocused pause during the movie" (`Runtime/Media/MovieView.cs` ~295-330: "no longer the game's
movie", "stopped before its picture showed"). Either a path is still open, or the game itself is stuck (the slow
update line) and FFXU only shows it.

## Start from

`tools/wt.sh new movie-black`. The owner's report folder (read-only) is
`/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_1408_guad06/`: `report.md`,
`snapshot.txt`, `player-log-tail.txt` (read the whole movie stretch, from "start to play video"). The owner's
quick save Q-68 from just before the scene (map 141) is copied into your worktree at
`.scratch/movie-black/saves/guad06-q68` (git-ignored). The owner: from the save you walk forward about 2 m and the
scene starts; the movie comes after the talk. Load it with `--loadpack=<path>`; copy it into your run folder for player
runs, delete it from both boxes when you clean up, and never commit it. Never open `~/.config/unity3d/` or use any
other owner save.

## Do

1. **Reproduce.** Run the save at ×2 (the owner's speed) and ×1 through the scene into the movie and past its end
   (`--pose-watch=S --pose-tap` or the self-test taps for the talk). Then repeat with the window unfocused once or
   twice during the movie: find how the self-tests fake a focus loss (`Application.isFocused`, B34 focus-audio,
   B61 background-power, B20 window-focus). Log what MovieView, the game's movie state (playing/ended, player,
   open seq), the Skip FMV button and the game's update counter do each second around the end.
2. **Find the cause.** Is FFXU's view standing over a game that moved on (the backdrop or Skip FMV button outliving
   the movie), or did the game stop (no updates, the "slow update" line: a wait in the host's video thread)? If the
   game is stuck, find what it waits for (the host's video read thread, an event flag that FFXU's movie path
   should signal, a pause or hold that never lifts after a focus change).
3. **Fix the class.** Any movie, any room, any speed, with or without focus changes: the view and the Skip FMV
   button close when the game's movie ends, and the game never waits on FFXU. Say whether Skip FMV would have got
   the owner out, and make it work if it doesn't.
4. **Census.** Two or three other movies (developer saves near a movie, e.g. Luca, Kilika's sending) with a focus
   loss during the movie, at ×1 and ×2.
5. **Tests.** EditMode tests for the rule you fix, and a self-test line that fails before and passes after.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|CutsceneSkip|SkipFmv|Focus|<your filter>"`.
- If you touch native code: `tools/native.sh clippy`, `build`, `install-unity`, `test`.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge from logs, numbers and tests; the lead looks at any picture.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-black`.
  `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While ffx-multiplayer holds
  x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/movie-black/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then the cause with
   evidence, each change (file:line), the before/after evidence, the census, the checks
   with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), and
   confirm the save copies are gone.
4. Stop.
