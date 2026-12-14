land
reviewed head 5e709bd95

# Review of B347 `movie-ask-stuck`

Reviewed implementer head `96c675138` (`MovieView.cs`, `MovieCloseTest.cs`, `MovieNoPictureWatchTests.cs`, `docs/dev-tools.md`) and fixed three issues on branch `lane/movie-ask-stuck` through `5e709bd95`.

## Findings

1. **`OneAsk` gate and stock/replacement path audit (`MovieView.cs`):**
   - **Never two reads of one file at once:** Every read starts only in `AskStock()` after `_asks.TakeTurn()`, which requires `!Live && (_left == null || _left.IsCompleted)` and sets `Live = true`. `Live` is only cleared when `_stock.IsCompleted` (`Ended`/`Satisfied`), when `Import()` throws before starting a thread (`StockStartFailed` -> `Ended`), in `Close()` via `Park(_stock, MovieName)` (which moves any still-running `_stock` into `_left`, keeping `Busy == true` until `_left.IsCompleted`, and keeps an older running `_left` when `read == null`), or in `WatchAsk()` via `Unstick()` (guarded by `_stock == null` and never clearing `_left`). Native `ImportMovieWatched` also rejects concurrent reads of the same file.
   - **No path leaves the gate shut for good:** Audited `Close()`, `AskStock()`, `ImportStock()`, `OnError()`, `GiveUp()`, the skip-refused path (`state.skip_rejected`), game change/stop (`LateUpdate` lines 487–493), `QuitOverMovie()`, and hidden window (`BackgroundPower.State == WindowState.Hidden`). Every movie end or game change/stop calls `Close()` -> `StopRead()` + `_asks.Park(_stock, MovieName)` + `_asks.NewMovie()`, clearing `Live`, cancelling the running read, and observing faults via `Forget()` once completed. Hidden windows still run the stock completion, `AskStock()`, and `Close()` paths.
   - **Found & fixed (redundant second read on skip-refused / replacement-fallback mid-read):** When `state.skip_rejected` reset `_revision = -1; _requested = false;` or `OnError`/`GiveUp` fell back from a replacement while this movie's own unstopped `_stock` read was still running, `ImportStock()` called `_asks.Want()` (leaving `_wanted = true` while `Live == true`). When `_stock` then succeeded and prepared `_video`, `_asks.Ended(false)` kept `_wanted = true`, so `AskStock()` on the same frame launched a redundant second read and a second `VideoPlayer.Prepare()`. `ClearPicture()` also cleared `_watch._askedAt` without re-arming it on the still-running read. Fixed in `5e709bd95`.
   - **Found & fixed (implementer nit 1 — twice-failing `Import()` + watchdog interaction):** In `96c675138`, `AskStock()`'s catch block called `_asks.Ended(again: _watch.AskAgain())` without setting `_failed = true` when the second start attempt failed. That left `_failed == false`, so at 3 s `WatchAsk()` falsely fired and retried a third time. Fixed in `a4b94567b`.
   - **Found & fixed (implementer nit 2 — self-test failure text):** On `LastStockAsks == 0`, `MovieCloseTest` blamed a slow read being interrupted (`"a read that keeps bringing bytes is left alone"`) instead of the ask gate staying shut. Fixed in `07c612a3d`.

2. **Watchdog (`WatchAsk` / `OneAsk.WaitsOnParked` / `OneAsk.Unstick`):**
   - **Holds off on a long parked read:** `WatchAsk()` returns before setting `_askWatched` whenever `_asks.WaitsOnParked` is true (`Settle(); return !Live && _left != null;`). Once the parked read ends, `AskStock()` runs immediately before `WatchAsk()` on the next frame, starting the new read with no false warning; if `_wanted` was somehow false, `_askWatched` was not burned and `WatchAsk()` still catches it.
   - **Logs at most once per movie:** `_askWatched = true` is set before logging and reset only in `Close()`.
   - **Zero idle cost:** When no movie is open (`_active == null`), `LateUpdate()` returns before `WatchAsk()`. When a movie is reading or playing normally (`_stock != null`, `_stockPath != null`, `_replacement != null`, or `_prepareDeadline > 0`), `WatchAsk()` short-circuits on plain C# field checks before touching `_video.isPrepared` or `Time`, with zero allocations.

## Fixes (each with a test that failed before it)

- `a4b94567b` — `lane(movie-ask-stuck): mark movie failed when stock read fails to start twice`
  - Extracted `MovieView.StockStartFailed(OneAsk, NoPictureWatch)` and set `_failed = true` when `Import()` throws twice (preventing a false 3rd attempt from `WatchAsk()`).
  - Test `AStockReadThatFailsToStartTwiceFailsTheMovieAndLeavesTheGateOpen`: failed before fix (0/1), passed after (1/1).
- `07c612a3d` — `lane(movie-ask-stuck): blame ask gate on zero stock asks in self-test`
  - Extracted `MovieCloseTest.StockAskFault` so `asks == 0` after a reload or under `--movie-slow-import` blames the ask gate staying shut while preserving the slow-read message for `asks > 1 || stops != 0`.
  - Test `MovieCloseTestZeroStockAsksBlamesTheGateNotTheRead`: failed before fix (0/1, printed slow-read text), passed after (1/1).
- `5e709bd95` — `lane(movie-ask-stuck): do not start redundant stock read after one succeeds`
  - Guarded `MovieView.ImportStock()` when `_stock != null && !_stockStopped` (re-arming `_watch.Asked()`), and added `OneAsk.Satisfied()` so a delivered stock file clears any queued `_wanted`.
  - Test `ASuccessfulReadSatisfiesAnyQueuedWantInsteadOfStartingARedundantRead`: failed before fix (0/1, `TakeTurn()` started a 2nd read), passed after (1/1).

## Checks (at reviewed head `5e709bd95`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "Movie|NoPicture|OneAsk"`: **201/201 passed, 0 failed, 0 skipped** (`.scratch/movie-ask-stuck/review-evidence/editmode-final.xml`).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- Live check on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck-review`, synced from `5e709bd95`):
  - `tools/xleft.sh --host x-left run --headless --timeout 200 -- --devsave=22 --language=en --assume-focus --selftest-movie-close --movie-trace --selftest-timeout=150 --movie-slow-import=6 --movie-reload-at=0.5 --movie-shots=/data/shared/ffxu-runs/movie-ask-stuck-review/.scratch`
  - **PASS** (exit 0; `log-scan: ok`, 0 exceptions/errors; 0 watchdog warnings). Open 1 (`LCI_us.webm`) closed mid-read at 0.50 s (`2.5 of 32.4 MB`, `asks 1`); open 2 asked immediately (`asks 1`, `0 read(s) ended`, `at most 1 at once`), showed the still card from 1.02 s for 5.1 s, received the stock file at 6.01 s (`the whole 32.4 MB`), prepared at 6.08 s, showed picture at 6.09 s, and closed cleanly at 33.0 s with game running on (update 1071 to 1081).
  - Visually inspected both fetched pictures in `.scratch/movie-ask-stuck/review-evidence/`:
    - `LCI_us.webm-still-Card.png` (+1.6 s): clean centered dark teal card with light top border and crisp white `LCI_us.webm` text on black (mean grey 41, own grey 30, 1074 px of writing).
    - `LCI_us.webm-picture-after-the-still.png` (+6.6 s): clean full-frame 16:9 Luca Stadium FMV (Tidus at the boat rail facing the blitzball dome), no stuck still card or artifacts.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck-review tools/xleft.sh --host x-left sweep 7 15 27`:
  - `7: PASS, checkpoint matched=True, mean=9.302, 20.4 s`
  - `15: PASS, checkpoint matched=True, mean=6.895, 23.3 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 21.2 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.302 (0–255).`
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Box & disk cleanup: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck-review tools/xleft.sh --host x-left clean --all` (`Removed /data/shared/ffxu-runs/movie-ask-stuck-review (371M)`), `.build/player` and temporary `.scratch/xleft` / intermediate Unity logs removed.

## Follow-ups

None blocking. (Minor observation: if a replacement mod hot-reloads in while a movie is waiting on a parked `_left` read, `_wanted` stays true and `AskStock()` will do one harmless background read whose result is dropped on completion because `_replacement != null`; gate stays open and playback is unaffected.)

## Owner check

Try in build NNN: quick-load (or load a save) over a movie while it is starting. The next movie must play its picture, not a name card.

## Leftovers

`.scratch/movie-ask-stuck/review-evidence/` (1.6 MB: live player log, `LCI_us.webm-still-Card.png`, `LCI_us.webm-picture-after-the-still.png`, `editmode-final.xml`), implementer's `.scratch/movie-ask-stuck/` files, and `.scratch/sweep/` (9 MB).
