ready 96c675138

# B347 movie-ask-stuck

## Cause
If a movie closed while its stock file was still being read, `Close()` set that read aside in `_left`. `AskStock` later dropped `_left` once it ended but never called `_asks.Ended`. `OneAsk.Live` stayed true, so `TakeTurn` refused every later movie in the session. Each one showed only its name card.

## Paths fixed
- The `OneAsk` gate now holds the parked read itself.
  - `Park()` clears `Live` on every close.
  - `TakeTurn` waits only while the parked task is still running (`Busy`).
  - Two closes in a row keep the read that is still running.
  - A faulted read is released and its exception observed.
- An `Import()` that throws now ends its turn (`Ended`).
- **Watchdog** (`WatchAsk`): a movie that has been open for 3 s with no read, no replacement and no decoder logs one warning with the gate's state, then asks for the file.
  - It holds off while a parked read is the reason for the wait (reviewer fix).
  - It never starts a second read of one file.

## Tests
- 5 new `OneAsk` tests in `MovieNoPictureWatchTests`: close mid-read, two closes, a read that throws, a close with no read, the watchdog.
- Before the fix all 5 fail (70/75 pass). (Pre-fix `MovieView` plus a minimal `Park`/`Unstick` stand-in.)
- After the fix: `unity.sh check` reports compile ok, and `test EditMode "Movie|NoPicture|OneAsk"` passes 198/198.

## Live check (x-left, devsave 22, LCI_us)
Self-test with `--movie-slow-import=6 --movie-reload-at=0.5` (reloads the devsave mid-read).
- **Pre-fix player:** FAIL. Open 2 shows "asks 0" and only the name card.
- **Lane player:** PASS. The view closed for the load 0.57 s in, open 2 asked for its file at once, and its picture came 6.09 s later.

## Sweep
`sweep 7 15 27`: 3/3 PASS with exact map and update matches.

## Review
An Opus medium review found no blockers. Its one should-fix (the watchdog fired on a long parked read) is fixed in this commit. Nits left: a twice-throwing `Import` does not set `_failed`; the self-test's failure text names the read, not the gate.

## Owner check
Try in build NNN: quick-load (or load a save) over a movie while it is starting. The next movie must play its picture, not a name card.

## Leftovers
`.scratch/movie-ask-stuck` (1.7 MB: logs, XML, `live.sh`, before/fixed `MovieView`), `.scratch/sweep` (9 MB). x-left cleaned, `.build/player` removed.
