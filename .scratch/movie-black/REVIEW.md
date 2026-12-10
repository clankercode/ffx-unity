review movie-black: land with follow-ups
reviewed head 2e7663a9

# B223 movie-black: review

The lane's watch is sound in its bones and its evidence holds (the import-held A/B, the census). Around it the review
found six real defects, all in places the lane's runs never went: what the watch does at its limits (a replacement
movie, a movie the game lets nobody skip, a picture lost after the first one), a thread writing the view, and two in
the check. Fixed in five commits, each compiled before it was committed; the last state is the one built and run.

`ffxu-dev` had not moved (1ab3e6d2 is still the merge base).

## Findings and fixes

Line numbers are those of the last commit. "Live" means a run on x-boss from developer save 22 (`LCI_us.webm`).

1. **The decoder restart played only the stock file** (bug, `bee9579c`). After `Black()` stopped the decoder, the
   restart re-prepared `_stockPath` and nothing else: for a movie with a replacement the decoder stayed stopped, with
   the game's sound still muted, until the watch ended the movie at 10 s.
   Fix `0b06c2ad`: `RestartDecoder` (`Runtime/Media/MovieView.cs:1107`) starts what the movie plays
   (`NoPictureWatch.SourceToStart`, `:760`). Test `AStartedAgainDecoderPlaysWhatTheMoviePlays`. The restart ran
   live with the stock file (runs a3, a4); the replacement branch is from code (no replacement movie in the test data).

2. **The give-up latched `_failed`** (bug, `bee9579c`). (a) On a movie the game forbids skipping (`no_skip`, set on
   map 0xb8: ffx-rust `h4_m3.rs:154`; read by the gate `native/ffx-unity-core/src/media.rs:998`) `request_skip`
   refuses before it touches audio, so the skip never applied and the view stood failed to the end of the movie: a
   stock file that came late was ignored and a picture that was merely slow could never show. (b) A replacement that
   gave no picture was ended, instead of giving way to the stock movie as `OnError` does for one that cannot be
   decoded.
   Fix `0b06c2ad`: `GiveUp` (`:1127`) asks the game to end the movie at once and again each second while it refuses
   (`EndDue` `:804`, `RefusedEnd` `:812`; one native call a second, one log line), and never fails the view; a
   replacement gives way to the stock movie (`EndOf` `:765`) with every stage watched again (`Again` `:796`).
   Tests `AtTheLimitAReplacementGivesWayToTheStockMovieAndTheGameIsAskedOnlyForAStockOne`,
   `TheGameIsAskedToEndTheMovieAtOnceThenEachSecondWhileItRefuses`. Live: the accepted skip (a4, b5). The refusal is
   from code: no unskippable movie is reachable from a developer save.

3. **A picture lost was never watched again** (bug, `bee9579c`). The watch ran until the movie's first picture and
   never again. A picture that goes while its movie plays (a replacement changed or failed: `OnError`; a skip the game
   refused after accepting it: `skip_rejected`) restarted the decoder with no watch: a stage that hung there was the
   owner's black movie once more, now to the movie's end.
   Fix `0b06c2ad`: `ClearPicture` (`:1220`) clears the flag and starts the watch again; `FirstPicture` (`:1066`)
   keeps the movie's first-picture time apart from the present source's. Test
   `ASecondSourceIsWatchedAgainFromItsOwnBegin`. From code: no run reaches it.

4. **The import thread wrote the view** (race, `bee9579c`). The lane's own thread wrote `_stockWait` and `_stockRead`
   and read Unity's `Time` there. A task that outlived its movie (the movie ended, the room changed mid-import) wrote
   its times into the next movie's stages.
   Fix `45632615`: the thread brings the cache path and its read's seconds back in its task (`StockImport` `:66`,
   `Import` `:1085`, timed by a `Stopwatch`) and touches nothing else; the view takes them at `:451` when it polls.

5. **The check's fault run passed on any close** (bug in the self-test, `bee9579c`). With a fault it passed as soon
   as the view was closed and ten updates followed, whatever the close time and whether the game's movie had gone: a
   view that closed over its own still-playing movie (the false ending the lane must never make) passed. The picture
   time it printed was `view.PictureAfter`, which `Close()` has reset to -1.
   Fix `a517f786` (`Runtime/SelfTests/MovieCloseTest.cs:234-267`): the game's movie must have gone with the view
   (same player and open: not playing, ended or skipped), and a fault's close must be by the limit (9.5 to 14 s; the
   check's own Skip FMV click aside). Live: two faults planted, one build each (below).

6. **The check's faults were live in every run** (`bee9579c`). `--movie-import-delay=S` and `--movie-no-watch`
   acted in any run that had them on its command line: a player's own run could be made to hold its stock import or
   to lose its watch.
   Fix `858390e3`: `CloseCheck` (`MovieView.cs:154`): they act only in a run of `--selftest-movie-close`. Live: run
   b8, under `--selftest-movie` with all three fault flags, picture at 0.06 s.

7. **The restart had never run live** (test gap). No fault stood in for a decoder that is started and gives no first
   frame (the lane's import fault stops before the decoder is asked).
   Fix `858390e3`: `--movie-hold-first-frame=S`, also only in that check (`HoldsFirstFrame` `:1102`, the block at
   `:499`): the view acts as such a decoder until S running seconds into the movie. Live: a3 (S = 4: restarted at
   3 s, picture at 4.0 s, plays to its end) and a4 (S = 30: restarted at 3 s and 6 s, ended at 10 s).

8. **The close line could be read two ways** (diagnostics). `closed X (open 1; picture shown False)` meant "not up at
   the close", so a movie skipped after its picture was up read as never shown, and the lane's report argues from
   that line.
   Fix `0b06c2ad` (`:1253`): `picture shown True from 0.12 s after the open`. In the owner's logs the picture was
   indeed never shown: neither report has a "the picture came" line, and in the second the game's one-per-second
   `Framerate` line stands 69 times between the open and the close. The lane's reading stands.

9. **Docs** (`ed0ee83b`): `docs/dev-tools.md` said the movie trace logs every 2 s (the lane made it each second), and
   did not say that the faults exist only in the check; the check's class doc had the fault sentences spliced into
   the middle of another sentence.

Not changed: `MovieView.StockParts` (`:62`) has no users (the lane's leftover).

## What the player sees and hears

- **A movie with a picture:** nothing changes. The watch is off while a picture shows.
- **10 running seconds without a picture** (pauses, holds and a hidden window take none): one line in the log
  ("ending the movie"), then what Skip FMV does: black, the movie's sound silenced and the queued mix dropped in that
  frame, the game's own skip writes end the movie, the view closes with it, the game goes on (a4, b5: skip applied,
  closed 10.1 and 10.0 s). Lip sync and the sound queue are not touched after that: the movie is over.
- **A movie the game lets nobody skip:** the request is refused before it touches audio, so nothing changes for the
  sound: black with the game's movie sound to the movie's end (as before the lane), the picture shows if it comes,
  one line says the game does not end it. The black-with-sound case is the BACKLOG's known follow-up.
- **A replacement with its own soundtrack that gives no picture in 10 s:** "playing the stock movie instead": the
  game's sound is back at once, the stock movie is imported and watched again from zero; no picture in 10 more
  seconds: ended.

Running seconds are counted only between two moves of the game's movie frame less than a second apart, and not while
the window is hidden. A pause, an Esc hold, the bug report's hold, a skip in progress and a hidden window add none;
every game speed is the same (tests `APauseOrAHoldTakesNoTime`, `AHiddenWindowTakesNoTime`,
`TheTimeIsTheMoviesRunningWallSecondsAtEverySpeed`; live at ×1 and ×2). The old failed-movie path and the watch
agree: both end the movie through `Skip()`, and the view closes only in `Close()`, from `LateUpdate`'s one flow (the
movie's event, the game naming another movie or none for 1 s, a skip done within 2 s, the movie ended). The watch
never closes the view.

Cost: with a picture up the watch costs one `Look` (a compare against the last frame, `:375`) and a flag check a
frame; no string is built except on an event, with `--movie-trace` or in a self-test.

## The re-ask and the restart

From code, except the runs named.

- **Threads.** Each ask for the stock file has a thread of its own (`Import`, `:1085`): the first when the movie opens,
  and at most one more, the re-ask at 4 s, which only starts while the first is still reading (`ImportStock`,
  `:1155`). So a movie has at most two such threads, and only while its stock file is slow (0.00 to 0.07 s on x-boss).
  Each ends with its read. `Close()` drops both (`:1262`, `:1268`), so a task that outlives its movie, a skip or a
  room change writes nothing and is collected with its result.
- **`FfxGame.Content.cs`.** `ImportMovieNow` is the lane's synchronous entry: one native call on the calling thread
  and no field of its own. Two asks at once are safe on the native side (`import_movie`: each read writes to a
  temporary name of its own and renames it into place; `ReadText` rents its buffer per call).
- **The restart.** `RestartDecoder` (`:1107`) runs at most `MaxRestarts` (2) times per source. `Black()` (`:1201`)
  stops the decoder, drops its images and releases the working render textures of the side fill, the upscaler and the
  frame generator: the same release every movie close does. Then the decoder is prepared again on the source the
  movie plays and told to play. Live: a3 (once) and a4 (twice), FSR 3 frame generation on, no exception or error
  line. No memory figure was taken.

## Checks

The EditMode filter is `Movie|CutsceneSkip|SkipFmv|Focus|NoPicture`.

| Check | Result |
| --- | --- |
| `tools/unity.sh check` | compile ok at the reviewed head, at each of the five commits, and at the last tree |
| `tools/unity.sh test EditMode <filter>` | 204/204 at the reviewed head; 208/208 at the last tree |
| of those, `MovieNoPictureWatchTests` | 15 at the reviewed head; 19 at the last tree |
| `tools/unity.sh build linux64` | Succeeded (0 errors) |
| `tools/xleft.sh --host x-left sweep 7 15 27` | 3/3 PASS, 3 exact map/update matches |
| the sweep's mean RGB difference | 9.261 / 6.891 / 6.681 |

Runs, x-boss hidden, developer save 22, `--selftest-movie-close --movie-trace --assume-focus`, FSR 3 frame generation
on (the setting's default), no exception or error line in any log:

| Run | Flags | Result |
| --- | --- | --- |
| a1 | x1 | PASS: picture 0.12 s, closed with the movie |
| b2 | x2, focus away from the talking for 13 s | PASS: picture 0.06 s |
| a3 | x1, `--movie-hold-first-frame=4` | PASS: restarted at 3 s, picture 4.02 s, closed with the movie |
| a4 | x1, `--movie-hold-first-frame=30` | PASS: restarted at 3 s and 6 s, ended at 10 s, closed 10.1 s, skip applied |
| b5 | x2, `--movie-import-delay=30` | PASS: re-asked at 4 s, closed 10.0 s, skip applied |
| b6 | x2, `--movie-import-delay=30 --movie-no-watch` | FAIL as meant: "the view stood 15.0 s after the open over it" |
| a7 | x2, `--movie-import-delay=30 --movie-skip=3` | PASS: Skip FMV ended it, closed 3.2 s |
| b8 | x1, `--selftest-movie` and the three fault flags | PASS: picture 0.06 s, the flags acted nowhere |

Planted faults (one build each, restored and rebuilt after; never committed; the player on x-boss is the committed
one again):

- **A: the view closes itself 6 s after the open, whatever the game plays** (a false ending). The check FAILS: "the
  view closed 6.0 s after the open while its own movie still plays in the game (player 32e4f4d8 open 1 playing True
  ended False skip applied False): it must stand until its movie went".
- **B: the view ends the movie at 6 running seconds without a picture**, sooner than the limit. With the stock file
  held 30 s the check FAILS: "the stock file was held 30 s, and the view closed 6.0 s after the open, not by the 10 s
  limit: a movie that is merely slow must not be ended sooner, nor a black one much later".
- A first attempt at B (the watch's own give-up moved from 10 s to 6 s) changed nothing, and the check rightly passed
  it: the view asks the limit once more (`EndDue`, `:804`) before it ends a movie, so that movie was still ended at
  10.0 s.

## Judged from code only

- A replacement movie's restart and its fallback to the stock movie (1, 2b).
- A movie the game refuses to end (2a): the ask, the refusal, the asking again.
- A picture lost after the first one (3).
- Render textures and FSR 3 state across a restart: the release is the one every movie close does; the restart ran
  twice in a4 with no error line, but no memory figure was taken.
- No picture was looked at; none had to be.
- The owner's own movie (PRO_us, the hall of guad06) was not run: it starts from a save that is not a developer
  save. LCI_us stands in, as in the lane's census.

## Follow-ups

1. A movie the game lets nobody skip, with no picture: black with sound to its end. The BACKLOG's fallback to the
   game's own decoder picture closes it.
2. A stock import slower than 10 running seconds ends the movie. The whole film is read from the classic archive and
   written (0.00 to 0.07 s on x-boss); a cold or slow disk could take longer. If an owner log says "still importing
   after 10 s ... ending the movie", the import stage needs a wait of its own.
3. The watch covers the first picture of each source. A decoder that gives a frame and then stops is not watched
   (as before the lane).
4. The owner's cause is not reproduced. The stock import sat on the shared thread pool for about a minute; the lane's
   thread of its own removes that stage, and whatever stage stands now is named in the log. The owner's next report
   of that hall is the proof.
5. `MovieView.StockParts` is unused.
6. The re-ask starts a second read of the same file while the first is still running. It is harmless (each read
   writes to a temporary name of its own and renames it into place), and on x-boss the read took 0.00 to 0.07 s; but
   on a slow disk it doubles the work of the stage that is already slow. A read that is merely slow, not stuck, has
   no wait of its own.
7. No memory figure was taken across the decoder restarts with FSR 3 frame generation on.
