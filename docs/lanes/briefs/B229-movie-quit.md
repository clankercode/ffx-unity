# B229 movie-quit: every way out of the game during a movie ends it (B226 follow-ups g, h, k)

B226 `movie-watch` (landed 19407679e, build 131, owner check 216) found that Unity 6000.3.29f1 spins forever in
its exit path when the player quits while a VideoPlayer seek is in flight. It added `MovieView.Quit`
(`Runtime/Media/MovieView.cs`, about line 1856): over a movie it waits for the seek (at most 1 s), stops the
decoder, and quits on the next frame. Only the pause menu's quit, the stopped view's restart and the check use it.
Its review left these open (BACKLOG, "Black screen after the Seymour FMV", **Landed 19407679e** note):

(g) closing the window, a stop signal (SIGTERM/SIGINT) and about 140 self-test exits still quit the raw way
    (`Application.Quit`); there is no `Application.wantsToQuit` hook;
(h) a seek slower than 1 s (a slow machine) is given up on, and the quit may then hang;
(k) the unwatched `ffxu_import_movie` is not registered with the watched reads, so "never two reads of one file at
    once" holds only for the watched path.

## Start from

`tools/wt.sh new movie-quit`. Read `.scratch/landed/movie-watch/` in the main tree (REPORT.md, REVIEW.md) and
`Runtime/Media/MovieView.cs` (`Quit`, `QuitOverMovie`, `QuitWait`, `SeekInFlight`, `QuitSettle`). The movie
self-test is `MovieCloseTest.cs`; developer save 22 plays LCI_us. B226's quit repro scripts are in
`.scratch/landed/movie-watch/tools/`.

## Do

1. **(g) Window close.** Hook `Application.wantsToQuit`: while a movie's decoder is busy, refuse the first quit,
   run the same `QuitOverMovie` path, and let its own `Application.Quit` through. With no movie, quitting is
   exactly as now. Guard against a second close while the first is under way, and against the hook refusing
   forever (a quit always ends within the existing bound). Prove it live: a window close during a movie on x-boss
   (hidden player; use whatever the box offers to close the window, e.g. `xdotool windowclose` or a WM_DELETE
   from the run script; never touch this machine's desktop), at least 10 runs, all end.
2. **(g) Signals.** Find out what Unity's Linux player does on SIGTERM and SIGINT (does it call the quit path and
   `wantsToQuit`, or exit at once?). Measure it with a movie playing. If a signal can hang the player, route it
   through the same safe path. Say what you found either way.
3. **(g) Self-test exits.** Don't change all ~140. Add one helper (for example `SelfTestExit.Quit(code)`) that
   goes through `MovieView.Quit`, use it in the self-tests that can run over a movie (find them: those that load
   a save or room where a movie may play), and list the rest in the report.
4. **(h) Slow seeks.** Measure the longest real seek on both boxes. If a slow seek can exceed 1 s, make the wait
   follow the seek's progress (or lengthen it with a hard cap) so a slow but landing seek is waited for, and the
   quit still always ends. Tests for the rule.
5. **(k) One read per file.** Register the unwatched `ffxu_import_movie` with the same per-file registry as the
   watched reads (native, `ffx-import/src/lib.rs` and `abi/media.rs`), or route it through the watched path. A
   native test: two reads of one file at once never run together.
6. Tests for each rule (EditMode and native).

## Checks

- `tools/native.sh clippy`, `tools/native.sh build`, `tools/native.sh install-unity`, `tools/native.sh test`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|CutsceneSkip|SkipFmv|Focus|NoPicture|Quit"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-quit tools/xleft.sh sweep 7 15 27` stays exact.
- Live: window close over a movie ×10, each signal over a movie ×5, the pause-menu quit ×5, quit with no movie ×3.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** you can't open images. Judge from logs, numbers and tests.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-quit`.
  Developer saves only. `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While
  ffx-multiplayer holds x-boss, one FFXU player runs there at a time.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Signal only PIDs you started and recorded (the
  player your run launched); wait on exact PIDs.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/movie-quit/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then each follow-up's
   outcome with evidence, each change (file:line), the checks with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Send the lead a 3-line summary and stop.
