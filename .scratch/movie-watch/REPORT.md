ready 893c1507c

# Lane B226 movie-watch: report

Branch `lane/movie-watch`, 9 commits on `b889fc145` (ffxu-dev is merged in 6a0b4afda; it has not moved since):
b44dfc713, 629c7003c, 2871994f9, 866d81f77, 6a0b4afda, de7a49d4b, 4272c6b6f, d3c108a37, 893c1507c.
The brief's follow-ups (a) to (f) are done and checked. Three things found on the way are open, under "Found on the
way": one of them (the player not ending on quit) is a player bug outside this lane.

## Decisions for the lead
1. **N, the stall limit, is 2 s** of movie time without a new decoder frame (measured below).
2. **The still is the movie's latest kept frame, not its first.** The brief says "first decoded frame if there is one".
3. **A seek in flight holds the stall watch for one seek's time (1 s) in all**, and no longer.
4. Nothing was exposed to Lua (under "Lua").
5. The import stays on its own thread (since B223): the pool experiment gave no reason to move it.
6. One known stale number in the tree: the comment in `MovieCloseTest.cs` and the `docs/dev-tools.md` line say the
   player did not end in "5 of 6" runs. They were written before the seventh run of that kind. The total is 6 of 7.
   I tried to correct it after the checks; the doc's wording differed from what I expected, so I left the tree as
   checked. A one-line fix on landing.

## Outcomes

### (c) Stalled decoder: watched after the first frame
- `MovieView.StallWatch`: no new decoder frame for `FrameStallLimit` running seconds of the movie, while the game's
  movie plays and nothing of the view holds the picture (a pause, the movie's last frame, a picture ahead of its
  sound), is a stall. The decoder is started again with the stock file (at most 2 restarts). A restarted decoder that
  brings no picture ends the movie by the same 10 s limit as one that never gave a first frame.
- **N = 2 s, and why.** Measured on the stock movies (`.scratch/movie-watch/movies-gaps.txt`, 95 `.webm` files with
  frames): every one runs at 29.966-29.971 fps, the longest gap between two frames is 34.0 ms in every file (the
  longest of all is in `end_asia.webm`), and no file has a gap over 100 ms. A healthy decoder never stands still for a
  tenth of a second. 2 s is 60 frames, so it is far from anything healthy, and twice the 1 s a seek may take (next
  point). It is short enough that a frozen picture does not sit there.
- **A seek in flight.** The first stand-in for a stalled decoder gave no stall at all, live: it only stopped the
  decoder's frames, the sound ran on, the view asked the decoder to seek, and every seek moved the decoder's frame
  number, which read as a new frame. A real hung decoder that still answers seeks would have been missed the same
  way. Now a seek in flight holds the watch for 1 s (`SeekGate.InFlight`) in all, counted from the frame's last
  change.
- Live, `--movie-stall-frame=5:8` (no frame and no completed seek from 5 s to 8 s): "the picture stood still for 2 s,
  7 s into the movie (decoder frame 145, paused); starting it again with the stock file (1 of 2)", a kept frame shown
  from 7.01 s for 1.0 s, the picture back at 8.0 s, on to the movie's end at 33.0 s. PASS.
- Live, `--movie-stall-frame=5`: the same stall at 7 s (frame 146), the kept frame from 7.01 s for 7.9 s, the movie
  ended at 15.1 s, which is 10 s after S. PASS.

### (b) and (e) Slow from lost; no double read
- The native read is watched by its ask number: `ffxu_import_movie_watched` and `ffxu_movie_read_cancel`, with
  `MovieReadProgress` saying of one read whether it began, whether it ended, its bytes and whether it was cancelled.
  The view asks once and reads those numbers; it never waits on the task.
- A read whose bytes grew within the last 4 s (`ImportLimit`) is progressing: it is not counted and not asked for
  again. A read that brought no byte for 4 s is stopped once (the native read sees the cancel between its chunks) and
  asked for again only once the stopped one has ended. So there are never two reads of one file at once; the runs
  below count them ("at most 1 at once").
- Live, a lost read (`--movie-import-delay=12`): "the stock file asked for 2 time(s), 1 read(s) ended, at most 1 at
  once", the card from 1.0 s for 9.0 s, the movie closed 10.1 s after its open by the limit, skip applied. PASS.
- Live, a slow read (`--movie-slow-import=6`): "asked for 1 time(s), 0 read(s) ended", the card from 1.0 s for 5.1 s,
  the picture at 6.12 s, the movie played to its end at 33.0 s. PASS. The slow read was never stopped or re-asked.
- Live, a lost read and the game refusing to end the movie (`--movie-import-delay=12 --movie-refuse-end
  --movie-skip=16`): the card from 1.0 s for 15.1 s, the Skip FMV click at 16 s ended it (closed 16.2 s). PASS.
  The verdict says "the picture 16.15 s after the open": the delayed import arrived as the skip went. A nit of the
  check, left.

### (a) Unskippable movies show a still
- While the game's movie plays without its picture: the movie's latest kept frame at once (a render texture kept from
  the decoder while the picture plays). Without any frame, a dark card with the movie's name over black, from 1 s
  (`StillShowsAfter`). The sound is as it was.
- **Decision 2.** The latest frame is kept, not the first: when a picture the player has been watching stands still or
  goes, the frame to hold is the one they were just looking at. The first frame would jump back. A movie that never
  had a picture has no frame either way and gets the card.
- The card's name is in the panel's own font, as Skip FMV has it: the view no longer makes a font asset of its own
  (commit d3c108a37).
- Live: the plain run shows no still at all (the picture came 0.10 s after the open); every run without a picture at
  1 s shows the card; the two stall runs show the kept frame.

### (d) Thread-pool starvation: what was found
- **The import is not held by a filled pool.** It has run on a thread of its own since B223. With the pool filled
  from 15.3 s before the movie opened (`--movie-fill-pool=40`: at most 96 of the pool's workers busy with the fill,
  104 of its tasks waiting), the picture came at 0.11 s, as in the plain run (0.10 s): 1 ask, no still, the movie to
  its end. PASS. Nothing to move.
- **The control does starve** (`--movie-import-on-pool`: the file asked for on the pool, as before B223). The ask
  never began while the pool was filled. No byte for 4 s, the read ended once, no second read while the first never
  began ("asked for 1 time(s), 1 read(s) ended, at most 0 at once"), the card from 1.0 s for 9.0 s, the movie ended
  by the limit at 10.1 s. PASS: a starved ask is treated as a lost read, which is the right outcome for the movie,
  and it is a real stall of a pool task.
- **Mono's pool here is much smaller than it says.** During the fill it had some 50 to 96 worker threads (it adds one
  or two a second), while `ThreadPool.GetAvailableThreads` reported some 1550 free: that number is the most it may
  have, less its busy threads. The check's first fill queued a task for each of those (1.5 million tasks) before I
  made it bounded (64 busy, 40 waiting).
- **Others that ask the shared pool** and would wait behind a filled one (a grep, not a run): `ClassicLibrary` (gltf
  extras, model decode, hand subdivision), `ReserveIdle` loading, `RoomColliders` (physics bake), `RoomGraphData`,
  `RoomGraphView`, `CameraModes` (walk loading), `FloraTextures` (atlas prebuild), `SaveThumbnail`,
  `SaveController`.

### (f) `StockParts`
Deleted. Nothing used it once the "no picture" log line says the same of a read.

### Tests
`MovieNoPictureWatchTests` has 37 tests: the stalled picture (2 s; held by a pause; held by a seek for one seek's
time and no longer), slow against lost (a progressing read is spared, a silent one stopped once), the restart, the
still (the card after its second, a kept frame for a stalled picture, none without a fault), one ask at a time.
Native tests cover `ffxu_import_movie_watched`, `MovieReads` (ask numbers, cancel) and ffx-import's `read_movie`.

## Checks
- Native, on b44dfc713: clippy OK, build OK, core tests 605 passed / 0 failed / 4 ignored, ffx-import test OK.
- Unity, on the final code: `tools/unity.sh check` "FFXU compile ok" (run again after the last commit, and once more
  just before this report). The chain before the last commit (the same code plus one line of the check):
  check OK 09:55:11, EditMode `Movie|CutsceneSkip|SkipFmv|Focus|NoPicture` 226 total / 226 passed / 0 failed
  (09:55:37), `FFXU build linux64: Succeeded (0 errors)` (09:56:22), exit 0.
- Sweep on x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-watch tools/xleft.sh sweep 7 15 27`: 3/3 self-checks
  PASS, 3 exact map/update matches, 3/3 within 12/255, means 9.184 / 6.896 / 6.681.
- Live, developer save 22 (its movie is LCI_us), one run with each planted fault, on two players (built at
  4272c6b6f, and built from the code that was then amended into d3c108a37: same code, corrected comments). All
  PASS with exit 0: plain, lost, lost-refuse, slow, stall-back, stall-dead, pool, pool-ask. The `pool` run once more
  on the final code, from the build of 09:56: PASS, 2 pictures.
- ffxu-dev: merged at b889fc145, no commit on it since.

## Pictures (the lead judges them)
Copies are in this worktree's `.scratch/movie-watch/shots/<run>/`; the run folders on the boxes are cleaned. What I
can read of a picture is its size and its mean grey (0-255), which is all the descriptions rest on.
- `plain/LCI_us.webm-picture.png` (1.0 s after the open; 1114 kB, 126.5): should be the movie's own picture, no card.
- `lost/LCI_us.webm-still-Card.png` and `lost-refuse/LCI_us.webm-still-Card.png` (1.5 s; 12.8 kB, 5.2): should be
  black with the small dark card in the middle, "LCI_us.webm" on it.
- `slow/LCI_us.webm-still-Card.png` (1.5 s; the card) and `slow/LCI_us.webm-picture-after-the-still.png` (6.6 s;
  1167 kB, 122.2): the card, then the card gone and the movie's picture.
- `stall-back/LCI_us.webm-picture.png` (1.0 s; 1114 kB) and `stall-back/LCI_us.webm-still-Frame.png` (7.5 s;
  1151 kB, 123.0): the picture, then the movie's frame from about 5 s standing still, with no card.
- `stall-dead/LCI_us.webm-picture.png` and `stall-dead/LCI_us.webm-still-Frame.png` (1.0 s and 7.5 s; 1117 kB and
  1150 kB): the same two.
- `slow5q/LCI_us.webm-still-Card.png` and `slow5q1/LCI_us.webm-still-Card.png` (1.5 s; the card);
  `slow5q1/LCI_us.webm-picture-after-the-still.png` (6.6 s; 1179 kB, 123.5): the picture after it.
- `pool/LCI_us.webm-picture.png` (1.0 s, the pool filled; 14.5 kB, **0.0: black**) and `pool/after-the-fill.png`
  (26.7 s, 2 s after the fill ended; 1035 kB, 141.6): the movie's picture, then black, then the picture again.
- `pool-ask/LCI_us.webm-still-Card.png` and `quit-starved/LCI_us.webm-still-Card.png` (1.5 s, the pool filled;
  12.2 kB, **0.0: black**): should show the card; nothing is to be seen.

## Found on the way, open
1. **Black while the pool is filled.** The three pictures taken while the pool was filled are uniformly black, where
   the same moments without the fill show the picture (1.0 s) or the card (1.5 s); 2 s after the fill ended the
   picture is there. The view itself said the picture was shown the whole time (`shown True`), and the frame rate was
   the same (29-30 fps). So either the window is black while Mono's pool is saturated, or only Unity's own capture
   is; I could not tell which from inside the run. A capture from outside the player during a filled run would tell.
   With the pool filled the player had also drawn 2900 frames by the movie's first second, against 488 in the plain
   run: something in the boot's pacing asks the pool too. Not chased.
2. **The player does not end when asked to quit right after a late picture** (outside this lane; a backlog entry or
   a fix is for the lead to decide). Asked 0.1 s after a picture that came late (after a second without one, when the
   view seeks the decoder to the sound), the player never ended in 6 of 7 runs. Asked 0.1 s after a picture that came
   at once: 0 of 2. Asked 1 s after a late one: 0 of 1. Its main thread waits in the player's own code, before any
   quit callback runs: gdb shows only `UnityPlayer.so` frames under `PlayerMain`, in a mutex-lock loop, with every
   other thread idle; strace shows it alive and waking job workers; no managed frame, no `OnApplicationQuit`.
   Closing the window afterwards still ends it. It is not the pool (it happens without the fill) and not the card's
   font (it happens with the panel's font too). A seek in flight at the quit is my guess, not shown. A way out may
   be to close the movie view before `Application.Quit`. Repro: `--devsave=22 --selftest-movie-close
   --movie-slow-import=5 --movie-quit-after-picture=0.1` hangs; with `--movie-quit-after-picture=1` it ends.
3. **`WaitForEndOfFrame` never resumes in the hidden x-left runs.** The check's pictures are taken without it now
   (de7a49d4b). Other self-tests that wait for it there may hang the same way.

## Lua
Nothing is exposed to Lua. The stills and the watches are state of the Unity view (its UI Toolkit elements, the
decoder, the stock read), which has to work while the movie machinery itself is failing, so it stays in C#. No game
state changed, and nothing of it is something a mod sets.

## Changes
Line ranges of every hunk against b889fc145 are in `.scratch/movie-watch/refs.txt` (156 lines).
- `native/ffx-import/src/lib.rs`: 86-131 (a cancelled read), 810-824 (`import_movie_watched`), 837-903 (`read_movie`
  with the cancel flag and the byte count), 2134-2179 (tests).
- `native/ffx-unity-core/src/abi/media.rs`: 167-220 (`ffxu_import_movie_watched`), 243-269 (test);
  `native/ffx-unity-core/src/classic.rs`: 230-301 (`MovieReads`), 545-654, 1202-1305 (tests);
  `native/include/ffx_unity_media.h`: 36-48.
- `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Content.cs`: 182-209, 512-560 (`MovieReadProgress`);
  `NativeMethods.cs`: 350-358; `README.md`: 72-79.
- `unity/FFXUnity/Assets/FFXU/Runtime/Media/MovieView.cs`: 39-86, 147-156, 174-193 (`FrameStallLimit` at 183),
  209-246, 332-357, 420-421, 439-447, 548-635, 712-755, 842-845, and the stall watch, the stall and give-up paths,
  the still and the close further down the file.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/MovieCloseTest.cs`: the check's faults, verdicts and pictures.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MovieNoPictureWatchTests.cs`: 37 tests.
- `docs/dev-tools.md`: 119-144 (the flags of the check).
- The flags are test-only, used with `--selftest-movie-close --devsave=22`: `--movie-slow-import=S`,
  `--movie-import-delay=S`, `--movie-import-on-pool`, `--movie-fill-pool=S`, `--movie-stall-frame=S[:E]`,
  `--movie-refuse-end`, `--movie-skip=S`, `--movie-quit-after-picture=S`, `--movie-shots=<folder>`.

## Not verified
- A real stalled decoder, a real slow disk and a pool filled by the game's own work: all three are the check's
  stand-ins. The other pool users are from a grep, not from a run.
- Which is black while the pool is filled (finding 1), and the cause of the quit hang (finding 2).
- The IL2CPP build (the lane builds Mono); movie names outside ASCII on the card; a minimized or hidden window
  during a stall (the watch is off there by design).
- The sweep and the eight live runs ran on the build before the last two commits, which changed the card's font
  (run on the second player), comments, docs, and one extra picture of the check. Only the `pool` run and the
  compile ran on the final commit.

## Owner check (for docs/lanes/OWNER-CHECKS.md)
- B226 movie-watch: start a movie on a slow moment (the first movie after a boot). After a second without its
  picture a dark card with the movie's name stands there, never a black screen; then the picture comes and the card
  is gone. Skip FMV and Esc work as before. Quit, or close the window, during a movie a few times: the game ends
  each time.
