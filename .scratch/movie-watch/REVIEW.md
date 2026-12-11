review movie-watch: land with follow-ups
reviewed head 6cbf0300e

# B226 movie-watch: review

The lane's watch is sound: a healthy movie is not ended by the stall watch, the slow-or-lost split or the still,
the native read is told correctly and cancelled at its blocks, and nothing is added per frame without a movie. The
review found three defects in places the lane's runs never went (a cancel that came before the read began, a seek
that never lands at a quit, the stopped view's restart) and two gaps in its evidence (the ffx-import test that pins
the cancel never ran; the quit was only ever the check's own call). Fixed in four commits on `lane/movie-watch`,
the last `d960498eb`; every check below ran on that head, a clean tree.

`ffxu-dev` had not moved (`b889fc145` is still the merge base).

## Findings and fixes

Line numbers are those of `d960498eb`. "Live" means a hidden run on x-left from developer save 22 (`LCI_us.webm`).

1. **A cancel that came before the read began was dropped** (bug, native, `6cbf0300e`). `Classic::read_movie`
   makes the ask known and then calls the importer (`native/ffx-unity-core/src/classic.rs:611`). In between,
   `ffxu_movie_read_cancel` finds the ask and answers 1 (`:597`), but `import_movie_watched` cleared `cancel` at its
   start (`native/ffx-import/src/lib.rs:838`), and the read ran on to its end. The player's `StopRead`
   (`Runtime/Media/MovieView.cs:1520`) has only that flag for a read under way, and its thread stays busy to the end
   (no other stock read begins before it: `_left`).
   Fix `3fc2655be`: the flag is not cleared (`lib.rs:838`); the lane's own test pins it
   (`a_stock_movie_is_read_block_by_block_and_can_be_stopped`, `lib.rs:2142`). That test had never run: see 5.

2. **A seek that never landed took the way that did not end the player** (bug, the lane's named residual,
   `6cbf0300e`). If `_seekAt` is never cleared, the lane's wait ended at the seek's own 1 s and then stopped the
   decoder with the seek still in flight and quit on the next frame: exactly the lane's 0-of-4 configuration
   ("decoder stopped with a seek in flight, quit on the next frame"), which its report says "can still fail on a
   slower box".
   Fix `d960498eb`: such a quit runs on 0.25 s after the stop (`QuitSettle` `:1887`, the lane's 10-of-10 wait). The
   wait is `QuitWait` (`:1898`, no Unity objects): whether the seek landed is told by the decoder's own reports
   (a count of landings, `_seekLands` `:1874`, `:1710`), not by `_seekAt` alone, which `Close()` forgets whether the
   seek landed or the movie went meanwhile. So a quit over a movie is held by the view at most 1.25 s and frames.
   Tests `ASeekInFlightWhenThePlayerQuitsIsWaitedForAndTheQuitFollowsTheNextFrame`,
   `ASeekTheDecoderNeverReportsLandedEndsTheWaitAndThePlayerSettlesAfterTheStop`,
   `WithNoSeekAskedForTheDecoderIsStoppedAtOnce` (`Tests/EditMode/MovieNoPictureWatchTests.cs:864-907`); the first
   draft of the fix failed one of them (its rule asked `SeekInFlight` after the wait, which is false by then).
   Live: the way was run 3 times with a seek only noted as asked for (`--movie-quit-seek-unlanded`, run u): 3 of 3
   waited 1.01 s, then ended. With a real seek in flight it is from the lane's numbers (no fault makes one stay in
   flight over a second).

3. **A second ask cut the first one's settle** (bug, `d960498eb`'s own first state). Two quits in a row started two
   coroutines; the second found the seek forgotten and quit on the next frame, inside the first one's settle.
   Fix, same commit: `QuitUnderWay` (`:1922`) leaves an ask to the first for at most a seek's time, the settle and a
   tenth, and no longer (an ask whose wait never ended cannot keep a later one from quitting); `_quitting` (`:1870`)
   lasts to the quit, so no seek is asked for and no decoder started in that time. Test
   `ASecondQuitIsLeftToTheFirstForAsLongAsItsWaitCanLastAndNoLonger` (`:910`).

4. **The stopped view's restart still called `Application.Quit`** (bug, `6cbf0300e`). The lane's doc said the stopped
   view goes through `MovieView.Quit`; its code did not.
   Fix `53e31364d`: `Runtime/UI/GameStoppedView.cs:196`, one line. From code: no run reaches it.

5. **ffx-import's game-gated tests pass unseen** (evidence gap, no fix). Its tests that need the game return early
   without `FFX_GAME_DIR` and count as passed (the lane's new one among them). The lane's "ffx-import test OK" was 64 tests in 0.00 s with no game folder,
   so the test of finding 1 passed while the code failed it. With the game (`tools/find-game.sh`): on the lane's head
   63 passed, 1 failed (`lib.rs:2161`); on `d960498eb` 64 passed, 0 failed, 7.12 s. Follow-up 1.

6. **The quit was only ever the check's own call, and the log did not say which way it went** (check gap,
   `6cbf0300e`). All the lane's quits were `MovieView.Quit` from the check, never the pause menu's; a player that did
   not end left no line saying so.
   Fix `6c69e4cc8`: `QuitOverMovie` names the way in one line (`ffx: movies: quitting over NAME: ...`, `:1925`);
   `--movie-quit-menu=S` has the check open the Esc menu as Escape does and confirm Quit to desktop S seconds later
   through the menu's own input (`Runtime/SelfTests/MovieCloseTest.cs:554`); the view tells the check whether a seek
   is in flight (`DecoderBusy`, `SeekInFlightNow`, `:1834-1836`); `docs/dev-tools.md:145-163`.
   Live on the final build: menu opened with a seek in flight, confirmed 1.5 s later: 5 of 5 ended (run m2); confirmed
   0.1 s later: 3 of 3 (m3: the seek landed within the menu's walk, so a paused decoder completes a seek); picture at
   once: 5 of 5 (m).

## What was looked at and found sound

- **The quit path.** No busy decoder: `Application.Quit(exitCode)` at once, the same call as before (`:1854`). The
  coroutine is unaffected by `Time.timeScale` (real time throughout); MovieView is never disabled or destroyed before
  the app quits; a pause menu open means the game is paused, so no movie event closes the view during the wait; a
  hidden or minimized window only changes how much work a frame does (B69, B81), and the wait is bounded by real
  time, so late frames end it no later than the first frame after the seek's own second. Live on the final build, 27
  of 27 quits ended: the repro (seek in flight, landed after 0.04 s) 5 of 5; no seek in flight, 3 s and 0.1 s after
  the picture, 3 of 3 and 3 of 3; through the menu 13 of 13; the third way 3 of 3.
- **Every other `Application.Quit` in `Assets/FFXU`** (147 sites). After fix 4 the player's own ways all go through
  `MovieView.Quit`: the pause menu's Quit row (`PauseView.cs:858`), quick save and quit (`Ui.cs:865`), quit from the
  stopped view (`Ui.cs:1260`), the stopped view's restart. The rest: six sites in five files of starts and tools where no movie plays
  (`Boot.cs:56` batch quit, `GameHost.cs:443` a failed `--loadpack`, `Setup/SetupSea.cs:149` a still generator,
  `ClassicFrameTimes.cs:55/57`, `Shadow/ShadowHarness.cs:227`) and about 140 self-test exits (follow-up 2).
- **The native read watch.** Cancel before the read: honoured (fix 1). During: honoured between two 64 KiB blocks; a
  read stuck inside one block cannot be ended (follow-up 4). After: answered 1 while the ask is not yet marked
  ended, with nothing left to end; the player then drops the answer and asks once more at most. Twice: the second
  is refused natively, and the player never sends it (`_stockStopped`). Relaxed atomics are right for three single
  numbers nothing is published through. FFI: every entry runs under `boundary()` (a panic is an error, not an
  abort); `MovieReading`'s Drop marks the ask ended and counts the read out even when the body panics; the mutexes
  are taken through `lock()`, which survives poison. No buffer and no struct crosses the ABI: `ffxu_movie_read`
  writes its text into the caller's buffer (at most 86 bytes of 96, `abi/media.rs:193`) and the player parses it in
  place; `ulong ask` meets `u64`.
- **"Never two reads of one file at once"** is kept by the player (`OneAsk`, one ask at a time across movies, and
  `_left`, which waits for a closed movie's thread) and natively among watched asks by movie name (`classic.rs:621`).
  The unwatched `ffxu_import_movie` is not registered (follow-up 5).
- **Stall watch, slow or lost, still, card.** The movie's time grows only while the game's movie frame moves (so a
  pause, a hold, the last frame and a hidden window take none), at the same wall limits for ×2 and ×4. A picture is
  "still" only when its decoder frame stood 2 s with nothing holding it; a seek excuses at most one seek's time in
  all; a restart is at most twice, then the movie ends 10 s after the frame stood, with a kept frame showing. A read
  is lost only with no byte for 4 running seconds, so a disk that keeps bringing bytes is waited for whatever its
  speed. I found no path that ends a healthy movie.
- **Cost.** Without a movie `LateUpdate` returns before any of the lane's code (`:499`). With one: no per-frame
  managed allocation (the read's text is parsed in place; its strings are built for log lines at the limits only);
  `ffxu_movie_read` is called only while a stock read runs; one 1280×720 texture is kept per movie for the still and
  blitted twice a second while it shows.

## Checks (all on `d960498eb`, clean tree)

- Native, through `tools/native.sh` (shared target): clippy OK; `build linux` OK; `install-unity linux` OK;
  `test`: 521 passed, 0 failed, 2 ignored (605 / 0 / 4 over all core binaries).
- ffx-import, `cargo test -p ffx-import` under the same locks: 64 passed, 0 failed, without the game (0.00 s) and
  with it (7.12 s; the movie read test among them).
- `tools/unity.sh check`: compile ok. `tools/unity.sh test EditMode "Movie|CutsceneSkip|SkipFmv|Focus|NoPicture"`:
  241 passed, 0 failed, 0 skipped (`MovieNoPictureWatchTests` 52 of 52; with `|GameStopped` 250 of 250 on the same
  content before its commit). `tools/unity.sh build linux64`: Succeeded (0 errors).
- Live on x-left, developer save 22, the player synced from `d960498eb`:
  - `tools/xleft.sh sweep 7 15 27`: 3 of 3 self-checks PASS, 3 exact map/update matches, 3 of 3 within 12/255;
    median and worst mean RGB difference 6.891 and 9.263.
  - The lane's eight fault runs, all PASS with exit 0: lost, slow, pool-ask, plain, lost-refuse, stall-back,
    stall-dead, pool.
  - Quits: 27 of 27 ended (above).
- The same chains on the lane's head `6cbf0300e` before any fix, for the baseline: all green (EditMode 237 of 237,
  the watch tests 48 of 48; quit repro 5 of 5; plain quits 3 of 3 and 3 of 3).

## Judged from code only

- The third way with a real seek in flight (the stand-in runs the way, not the hang), and whether 0.25 s is enough
  on a slower box: it is the lane's measurement on x-left.
- The stopped view's restart.
- The hang's own cause inside UnityPlayer: the lane's probe, not re-taken.
- A minimized window at a quit: not run.
- The still's and the card's looks: no picture was opened.

## Follow-ups

1. ffx-import's tests with the game: each prints that it skips when `FFX_GAME_DIR` is unset, which `cargo test`
   shows only for a failing test, and `tools/native.sh test` does not run the crate. A lane's checks could run
   `cargo test -p ffx-import` with the game folder, as this review did.
2. Quits that do not pass `MovieView.Quit`: the window manager's close and signals (there is no
   `Application.wantsToQuit` hook) and about 140 self-test exits, some over a movie (`MediaSelfTest`,
   `SkipFmvSelfTest`, `CutsceneSkipSelfTest`, `F11MovieFillSelfTest`, `MovieFrameGenSelfTest`), most with their own
   watchdog. One hook could route them all through the wait; it needs a live run of a window close over a movie.
   A last-resort self-kill after a bound is the lead's decision (not added).
3. A movie that closes by itself with a seek in flight and a quit within 0.25 s of it: the decoder is no longer
   busy, so the quit is at once. Only automation can be that quick.
4. A read stuck inside one 64 KiB block holds `_left`: no stock file of a later movie is asked for until its thread
   ends. No timeout on the native read.
5. The unwatched `ffxu_import_movie` (TextureVideo's `*_480` files, self-tests) is not registered with the watched
   ones, so nothing stops it from reading a file a watched ask is reading.
6. `ASeekThatLandedIsNotInFlightHoweverSoonThePlayerQuits` (`MovieNoPictureWatchTests.cs:831`) re-assigns a local
   and restates `SeekInFlight`; the other 51 drive the real classes.

Evidence: `.scratch/movie-watch/review/` (logs `native-final.log`, `unity-final.log`, `import-game-gf.log`,
`live-final.log`, `sweep-final.log`, `quit-final.log`, `plain3-final.log`, `plain01-final.log`, `menu-final*.log`,
`unlanded-final.log`, and the scripts under `tools/`).
