ready e1883b354

# Lane B226 movie-watch: report (after the lead's reading)

Branch `lane/movie-watch`, 12 commits on `b889fc145` (ffxu-dev merged in 6a0b4afda; it has not moved since):
b44dfc713, 629c7003c, 2871994f9, 866d81f77, 6a0b4afda, de7a49d4b, 4272c6b6f, d3c108a37, 893c1507c, 50daa24bb (the
first report), df6b2ebd9, e1883b354, and this report's own commit after them.
The brief's follow-ups (a) to (f) are done and checked (outcomes carried below from the first report). This round
answers the lead's three asks: the card is dark with the movie's name, and the check fails when it is not; the quit
hang is fixed, and a probe says what held the player; the stale count is the true one.

## Decisions for the lead
1. **The quit over a movie waits for the seek in flight to land, then stops the decoder and quits on the next
   frame.** There is no fixed sleep in it. The one fixed time left is the seek's own (1 s, the gate's bound), after
   which the player quits even if the seek has not landed.
2. N, the stall limit, is 2 s; the still is the movie's latest kept frame; a seek in flight holds the stall watch for
   1 s in all. Unchanged from the first report.
3. Nothing is exposed to Lua; the import stays on its own thread. Unchanged.
4. Open, under "Found on the way": three other ways to end the player do not go through `MovieView.Quit`; a black
   window while the thread pool is filled; `WaitForEndOfFrame` in hidden runs.

## Ask 1: the card
- Cause of the white card: its byte colours went into `new Color(r, g, b, a)`, which takes floats from 0 to 1 and
  clamps each to 1. They go through `Color32` now (`CardBack`, `CardTop`, `CardSide`, `CardText`).
- The check reads the card back off the window half a second after it came (`MovieView.CardPicture`, rules only)
  and fails the run when its text is empty, when its box is light (mean grey 128 or more over the box, 4 px in from
  its edge), or when under 40 pixels of writing are on it (grey 64 or more from the box's own grey). A picture that
  is black all over is not judged while `--movie-fill-pool` fills the pool, only said. 8 EditMode tests pin the
  colours and the reading.
- Live, on the final build (11:06-11:11): every run that shows the card passed its reading (`lost`, `lost-refuse`,
  `slow`; `pool-ask` is the filled pool, said and not judged). My own reading of `lost/LCI_us.webm-still-Card.png`
  (11:11): the card's box 247 x 76 px at x 517-764, y 322-398 of 1280 x 720; mean grey 41.5 over it, its own grey
  30, 1074 px of writing; colours (13,34,43) the card, (132,200,186) its top edge, (66,106,112) its other edges,
  (244,245,236) the letters, and a 2-pixels-to-a-character drawing of the box shows the name's letters. The same
  file as the one the lead read at 10:23.
- The first card pictures I had judged by the mean grey of the whole window (5.2), which cannot show a white card
  on black. The card's box and its letters are what is read now.

## Ask 2: the quit hang
### What changed (e1883b354)
`MovieView.Quit(exitCode)`: with no busy decoder (no movie shows, the decoder neither playing nor prepared) it is
`Application.Quit` at once. Over a movie it starts `QuitOverMovie`:
1. `_quitting` is set, and `LateUpdate` returns at its top: no other seek is asked for (one asked for as another
   lands would keep the player waiting for good).
2. It waits frame by frame while `SeekInFlight(_seekAt, now)`. `_seekAt` is the wall time the last seek was asked
   for, and `OnSeekCompleted` clears it. So the wait ends when the seek lands, or when its own time is over
   (`SeekGate.InFlight`, 1 s).
3. `Close()` (the movie closed, the decoder stopped), `Mute(true)`, one frame, `Application.Quit`.
Call sites: `Ui.cs` (quick-save-then-quit, `QuitFromStopped`), `PauseView.cs` (its Quit row), and the check's
`QuitNow` and `Exit`.

### The runs
Developer save 22 on x-left. `--movie-slow-import=5` makes the picture come late, so the view seeks the decoder
(0.00 s to 5.28 s) the moment the picture comes; `--movie-quit-after-picture=0.1` asks for the quit 0.1 s later,
with that seek in flight.

| what the player did when asked to quit, a seek in flight | ended |
| --- | --- |
| `Application.Quit` at once (before the fix) | 1 of 7 |
| decoder stopped, quit on the next frame | 0 of 4 (3 on the first build, 1 more for the probe) |
| decoder stopped, quit 0.25 s later | 10 of 10 |
| decoder stopped, quit after the seek's remaining time (about 0.9 s) | 1 of 1 |
| decoder stopped, quit after 0.25 s and the seek's remaining time | 5 of 5 |
| the final code: the seek waited for, decoder stopped, quit on the next frame | 5 of 5 |

With no seek in flight, the decoder stopped and the quit on the next frame (3 s after the picture, and 0.1 s after
a picture that came at once): 6 of 6 ended before the final code, and 6 of 6 on it. So the seek in flight is what
makes the difference: not how late the picture was, nor how young the decode was. None of the 11 final runs said
the player was still running 5 s after the quit.

### What holds the process at exit
Nothing holds it. The main thread is not blocked on a thread, a lock or a call that does not return: it runs on in
Unity's own teardown, round a list that does not get shorter, while every other thread sleeps. Such a player took a
core for as long as it was left (up to the run's timeout).
Evidence, from one probe of such a player (decoder stopped with a seek in flight, quit on the next frame, on the
build before the final one; 44 s after its start; the full output is in
`.scratch/movie-watch/runs/hang-seek.probe.txt`, 1180 lines; the player was stopped by its own PID afterwards):
- 74 threads. The main thread is the only one not asleep: `3418365 FFXUnity.x86_64 R 0`, against 73 lines like
  `3418366 AssetGarbageCol S futex_do_wait`.
- Its kernel stack is empty: it is in user code. In 3 s of strace (futex, poll, select, nanosleep, read, write) it
  made no call; a timer thread woke every 0.5 s, and one pool worker ended.
- gdb, thread 1 (the library has no symbols): `#0 0x2128bc0`, `#1 0x2129f28`, `#2 0x212ab2e`, `#3 0x213d9d2`,
  `#4 0x14429e7` (offsets into `UnityPlayer.so`), `#5 PlayerMain`. So the quit was asked and answered: the player
  is in its exit path.
- The instruction pointer stands right after a `lock cmpxchg16b 0x40(%rdi)`, the pop of a lock-free list (a
  16-byte head: a counter and a pointer). `rdx`, the counter, is 0x10d53cfd: 282,410,237. That many changes of
  that head in 44 s is about 6 million a second: a loop, not one slow call.
- The code at those offsets, read in the same library file: `0x14429e7` is in a function that walks a list and
  calls each node's function pointer (the list of exit handlers); `0x213d9d2` calls the first virtual method of an
  object held in a global (a destructor); `0x212ab2e` is `while ([this+0x48] != 0) { obj = head; obj->vtbl[0x118]();
  sub(obj) }`; `0x2129f28` calls `obj->vtbl[0x150]`; that is `0x2128bc0`: it takes a 32 KiB block from that
  lock-free list and calls another object. I could not name the list or the class. That it is the decoder's follows
  from the runs, not from the probe.

### Is the 0.25 s after the stop still needed?
- With the decoder stopped first, yes. Stopped and quit on the next frame: 0 of 4 ended. 0.25 s later: 10 of 10. A
  stop is not finished when `Stop()` returns, and the quit on its heels lands in the loop above.
- With the seek waited for first, no. Nothing waits after the stop in the final code, and it ended 5 of 5. The stop
  is then the stop every movie's end makes, with no seek in flight.
- So the two waits are one, and it is not a sleep: it ends on the decoder's own report that the seek landed. The
  fixed 0.25 s and `--movie-quit-settle` are gone from the tree.
- What can still fail on a slower box: a seek that takes over 1 s. The view then stops the decoder with the seek
  still in flight and quits on the next frame, which is the case that did not end. The bound is the gate's own: by
  then the gate would be asking for another seek as well. Not met on x-left.

## Ask 3: the stale count
"The player did not end in 6 of 7 runs", in `MovieCloseTest.cs` (class doc, `QuitNow`) and `docs/dev-tools.md`
(df6b2ebd9). Both now also say what the quit does and that stopping the decoder and quitting on the next frame did
not end in 3 of 3 runs.

## Where the changes are (for the reviewer)
Line ranges of every hunk against b889fc145 are in `.scratch/movie-watch/refs.txt` (168 lines).
- Native (unchanged this round): `native/ffx-import/src/lib.rs` 86-89 (`Cancelled`), 100, 116-131 (`MovieRead`),
  810-824 (`import_movie_watched`), 837-903 (`read_movie`), 2134-2179 (tests);
  `native/ffx-unity-core/src/abi/media.rs` 167-220 (`ffxu_import_movie_watched`), 243-269 (test);
  `native/ffx-unity-core/src/classic.rs` 230-301 (`MovieReads`), 545-654, 1202-1305 (tests);
  `native/include/ffx_unity_media.h` 36-48. Managed: `Interop/FfxGame.Content.cs` 182-209, 512-560
  (`MovieReadProgress`), `Interop/NativeMethods.cs` 350-358, `Interop/README.md` 72-79.
- `Runtime/Media/MovieView.cs`: the card 107-108 (`CardName`, `CardBox`), 245-251 (its colours) and
  1872-1931 (`CardPicture`: `Read`, `Fault`); the quit 241 (`_seekAt`), 500 (`if (_quitting) return;`), 743 (the
  seek asked for), 1706 (`OnSeekCompleted`), 1833 (`DecoderBusy`), 1835-1849 (`Quit` with its doc), 1852 (`_quitting`), 1856
  (`SeekInFlight`), 1859-1868 (`QuitOverMovie`); the stall watch, the still and the close as in the first report.
- `Runtime/UI/Ui.cs` 865, 1260 and `Runtime/UI/PauseView.cs` 858: `MovieView.Quit()`.
- `Runtime/SelfTests/MovieCloseTest.cs`: 85 and 538-566 (`CheckCard`, the card's fault), 522 (`QuitNow`), 911.
- `Tests/EditMode/MovieNoPictureWatchTests.cs`: 48 tests (37 of the first round, 8 of the card, 3 of the seek).
- `docs/dev-tools.md`: 119-152 (the flags of the check).

## Outcomes (a) to (f), carried from the first report
- **(c) Stalled decoder watched after the first frame.** No new decoder frame for 2 s of running movie time, with
  nothing of the view holding the picture, restarts the decoder with the stock file (at most 2 restarts); one that
  brings no picture ends the movie by the 10 s limit. N is 2 s because the stock movies' longest gap between
  frames is 34 ms. A seek in flight holds the watch for 1 s in all.
- **(b), (e) Slow from lost.** The native read is watched by its ask number (`ffxu_import_movie_watched`,
  `ffxu_movie_read_cancel`). A read that brought no byte for 4 s is stopped once and asked for again only once the
  stopped one has ended: never two reads of one file at once.
- **(a) Unskippable movies show a still.** The movie's latest kept frame at once; without any frame a dark card
  with the movie's name, from 1 s.
- **(d) Thread pool.** The import has run on a thread of its own since B223 and is not held by a filled pool (the
  picture at 0.11 s with the pool filled, 0.10 s without). The control on the pool starves, and is treated as a
  lost read.
- **(f) `StockParts`** deleted.

## Checks
- On the final code (e1883b354): `tools/unity.sh check` OK 11:01:30; `tools/unity.sh test EditMode
  "Movie|CutsceneSkip|SkipFmv|Focus|NoPicture"` OK 11:01:56, 237 total / 237 passed / 0 failed / 0 skipped;
  `tools/unity.sh build linux64` OK 11:02:41.
- The eight fault runs on the final build, developer save 22, all PASS with exit 0: lost 11:06:31, slow 11:07:20,
  pool-ask 11:08:00, plain 11:08:48, lost-refuse 11:09:20, stall-back 11:10:09, stall-dead 11:10:39, pool
  11:11:42.
- The quit repro on the final build: r1 to r5 exit 0 in 19, 19, 19, 20 and 19 s (11:03-11:04). With no seek in
  flight: 3 of 3 at 3 s after the picture, 3 of 3 at 0.1 s after an early one (11:04-11:05).
- Sweep on the final build, `tools/xleft.sh sweep 7 15 27` (11:12): 3/3 self-checks PASS, 3 exact map/update
  matches, 3/3 within 12/255, means 9.263 / 6.893 / 6.681.
- Native, on b44dfc713 (not changed since): clippy OK, build OK, core tests 605 passed / 0 failed / 4 ignored,
  ffx-import test OK.
- Privacy check clean on both commits of this round. ffxu-dev is still at b889fc145.
- Both boxes cleaned (11:13): the lane's folder is gone from x-left (459 MB, the probe's script and output with
  it) and was never on x-boss; the probed player's PID is gone.

## Pictures (the lead judges them)
In `.scratch/movie-watch/shots/<run>/`. What I can read of a picture: its size, the greys of any box of it, and
characters drawn as characters.
- `lost/LCI_us.webm-still-Card.png` and `slow/LCI_us.webm-still-Card.png` (16.4 kB each): the dark teal card with
  the light top edge and `LCI_us.webm` in light letters, centred on black (the lead's reading of 10:23).
- `plain/LCI_us.webm-picture.png` (1.0 s; 1.1 MB): the movie's own picture, no card.
- `slow/LCI_us.webm-picture-after-the-still.png` (6.6 s; 1.1 MB): the card gone, the movie's picture.
- `stall-back/` and `stall-dead/`: `LCI_us.webm-picture.png` (1.0 s) and `LCI_us.webm-still-Frame.png` (7.6 s;
  1.1 MB): the picture, then the movie's frame from about 5 s standing still, no card.
- `pool/LCI_us.webm-picture.png` (1.0 s, pool filled; black) and `pool/after-the-fill.png` (26.7 s; 1.0 MB):
  black, then the picture (finding 1).
- `pool-ask/LCI_us.webm-still-Card.png` (12.2 kB; black all over): the card while the pool is filled, not judged.

## Found on the way, open
1. **Black while the pool is filled.** Pictures taken while `--movie-fill-pool` fills the pool are black, where the
   same moments without the fill show the picture or the card. The window, or only Unity's capture: not told.
2. **`WaitForEndOfFrame` never resumes in the hidden x-left runs.** The check's pictures are taken without it.
3. **Three ways to end the player do not go through `MovieView.Quit`:** the stopped view's restart
   (`GameStoppedView`: the new process is started, then `Application.Quit(0)`), the window manager's close, and a
   signal. With a seek in flight they may end in the loop above. None was run. The first is one line to change.
4. **The loop is in UnityPlayer 6000.3.29f1**, not in FFXU: it is worked around, not fixed.

## Lua
Nothing is exposed to Lua, as in the first report: the stills and the watches are state of the Unity view (its UI
Toolkit elements, the decoder, the stock read), which must work while the movie machinery is failing, and the quit
is a call of the player's own menus. No game state changed.

## Not verified
- A real decoder that never lands a seek, a real slow disk, and a pool filled by the game's own work: all stand-ins.
- A seek that takes over 1 s (a slower box).
- The three raw quits of finding 3; the IL2CPP build; movie names outside ASCII on the card.
- The quit was driven by the check's call, 11 runs, not by a hand on the pause menu.

## Owner check (for docs/lanes/OWNER-CHECKS.md)
- B226 movie-watch: start a movie on a slow moment. After a second without its picture a dark card with the
  movie's name stands there, never a white one and never plain black; then the picture comes and the card is gone.
  Skip FMV and Esc work as before. Quit from the pause menu during a movie a few times, also right after a seek
  (a skip that was refused, or the moment a late picture came): the game ends each time, within about a second.
