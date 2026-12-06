review load-hold: land with follow-ups
ede22ca9

# B95 load-hold: Opus-high review

Reviewed lane head 6589169c (code 4e2e2601). Two review fixes, then merged ffxu-dev (c654fe64) at ede22ca9.

## Findings and fixes

1. **A timed-out hold hid the room for good** (StateView3D.TickLoadHold, `TimedOutRelease`). Fixed in c3748365.
   - Bug: after the 15 s cap, a room still importing was shown with no model (`ShowMap(level, null)`). That set
     `MapLevel`, so `UpdateMap` never showed the real map when it arrived. The room stayed empty until the next
     room change.
   - Fix: on timeout, show only a ready instance or the parked map. Otherwise let the game run and leave the
     reveal to `UpdateMap`, as before the lane.
   - Same commit: the timed-out level is forgotten once the room shows, so a shown room runs no hold check
     each frame. Test `TimedOutRoomRevealedLaterClearsTheTimeoutAndCostsNothing`.
2. **Speculative prefetch ran during cost and shot runs** (`MapPrefetch.IsBenchOrShotArgs`). Fixed in 2b9ef73b.
   - Bug: only a fixed list of flags was matched. `--host-cost`, `--fx-cost`, `--map-shots`, `--look-shot`,
     `--intro-fire-bench` and similar still started background exit imports while timings were taken.
   - Fix: match on the flag's name (`bench`, `cost`, `shot`, `frame-times`). No FFXU flag is a false hit; the
     extra matches are `movie-screenshot` and `selftest-host-cost`, both measuring runs. Tests extended.
3. **The lane's player times used an old native plug-in.** Not a code bug; the numbers below are re-taken.
   - The lane's installed `libffx_unity_core.so.rev` was b89bb7d2, from before a78d8c59 (the parallel `.glb`
     encode). Its "cold" player numbers therefore lack the encode speedup.
   - Rebuilt and installed at 2b9ef73b for every run below.

Checked and fine:
- **Holds release:** owner-keyed hold sets (`PauseHolds`/`AudioPauseHolds`), so the load hold never releases
  Esc, F12 or minimise holds. Release on suppression: movie, SetupFlow cover, `StartupPackPending`, game not
  running, `--no-hold`/`--no-load-hold`. Also released on `OnDestroy`, and by the 15 s cap.
  - A→B→C: a new target restarts the step. A held change to a room that isn't ready keeps the hold, with the
    hold time restarted.
  - Speed above ×1 needs no special case: the hold is wall-clock and the park discount is per hold.
- **No catch-up after a park:** game.rs `discount_hold` moves the limiter, app-paused time and the play-time
  stamp by the held time.
- **No deadlock:** the classic importer is its own worker, not the parked game thread.
- **Texture upload on the main thread:** glTFast resumes `LoadImage` on its main-thread scheduler, so
  `SetPixelData`/`Apply` run there. Only the PNG decode runs on the pool (`Task.Run`, one per texture).
- **PngDecoder:** bounded by `MaxDimension`/`MaxPixels`; 8-bit non-interlaced only, else falls back to
  `ImageConversion`.
- **Native encode:** at most 3 global helpers plus the caller; serial under 4 textures.
- **Prefetch:**
  - A room's prefetch and its real load share `ClassicLibrary._assets[key]`, so one import, not two.
  - A wrong guess is remembered as stale and drained once the shown room settles; the parked/shown map is
    never unloaded.
  - Speculative exits are imported to disk only, one at a time (`library.Path`, never `Load`). The queue is
    rebuilt for each shown room. Only the MapChange destination is loaded into memory, so the in-memory cache
    holds at most one extra map plus its 2D layers.
- **B8 loading screen:** the 0.5 s delay is still keyed on `MapLevel != level`. The save-72 cold hold shows it
  at +0.5 s, fully up at +0.75 s, and lifting with the reveal frame. Prefetched and warm rooms never show it.

## Live runs (x-left, windowed, owner saves 71/72 copied to the run folder, then deleted)

The "without" side is the same build with `--no-load-hold --review-no-prefetch --review-main-decode`. Those
were scratch switches in the review build only, not committed.

| Save → Kilika dock ptkl01 | reveal event frame | sound played under cover (samples) | texture read |
|---|---|---|---|
| 72 cold, without | 89 (~2.7 s into the cutscene) | 135 168 | 1.05 s (86 tex, main thread) |
| 72 cold, with | **8** (parked at ef 8, held 3.09 s) | 2 288 | 0.745 s |
| 71 prefetched, without | 86 | 233 472 | 0.97 s |
| 71 prefetched, with | **13** (hold 244 ms, then 158 ms more, see follow-up 1) | 120 048 | 0.50 s |

- All four self-checks PASS.
- During the 72 hold the game took the one designed setup update (u 146→147), then parked. With the lane, the
  cutscene is seen from its start.
- Pictures: `review/after-72-first-shown-ef8.jpg` vs `review/before-72-first-shown-ef89.jpg` (the first frame
  each run shows the dock).
- Clip frame tables: `review/clips/*/clip-frames.csv`.

## The game's timeline

- `tools/xleft.sh sweep 7 15 27`: 3/3 self-checks PASS, **3 exact map/update matches**, 3/3 within 12/255.
  Median / worst mean RGB difference 6.889 / 9.046.
- Lockstep-like check on the save-72 trace: one update while held (u 146→147, setup tick by design), then the
  game resumes at u 149 with no burst of updates.
- The game clock (`game_time`, absolute) jumps by the held 3.1 s across the park. This is the same for every
  park (Esc too); see follow-up 2.

## Cost

**Normal frame, exclusive x-left Besaid bench** (`--bench=besaid`, 1861×1024 Remastered, RX 5700 XT). Other GPU
users 0.5% on average in both runs.

| | fps | main work mean/p95/p99 | render | GPU |
|---|---|---|---|---|
| with | 297.8 | 3.02 / 4.77 / 5.29 ms | 0.84 / 1.14 / 1.25 | 2.38 / 3.83 / 3.93 |
| without | 293.7 | 3.08 / 4.88 / 5.37 ms | 0.84 / 1.16 / 1.26 | 2.40 / 3.75 / 3.78 |

Zero cost per normal frame (all differences within run-to-run noise). The lane's own pair agrees
(3.12 vs 3.10 ms).

**Room-change worst frames:** main-thread work = end of the present wait to end of PostLateUpdate, as the
bench's `main_work`, minus `Gfx.WaitForPresentOnGfxThread`. Windowed x-left, developer saves, cold first visit.

| run (box CPU busy) | Besaid → Kilika woods: worst / p99 / frames >33 ms | Kilika → Besaid: worst / p99 / >33 ms |
|---|---|---|
| with (54%) | 117 / 42 / 7 | 49 / 22 / 2 |
| without (83%) | 345 / 283 / 46 | 401 / 401 / 48 |
| with, repeat (92%, shader clock pinned 800 MHz) | 600 / 440 / 48 | 662 / 662 / 65 |
| without, repeat (66%) | 184 / 151 / 25 | 343 / 343 / 45 |

- The worst frames swing with x-left's load (other lanes' players were on the box), so these rows are not a
  clean A/B.
- The cleanest pair, run back to back, is the first two rows: worst frames 3-8× lower with the lane.
- Reveal event frames were 8-9 with the lane in every run, 73-101 without.
- Warm room changes show in 0.011-0.196 s from the change with the lane.

## Checks

- `tools/native.sh clippy`: exit 0. `tools/native.sh test`: 292 passed, 0 failed, 3 ignored.
- `.glb` byte-identical, lane vs ffxu-dev encode: sha256 equal for ptkl01, bsil00, klyt00
  (`review/glb-identical.log`). Import 8.29 s → 3.25 s.
- `tools/unity.sh check`: ok at b4d4a26f, at 2b9ef73b, and at the merged head (`review/unity-check-merged.log`).
- Full EditMode at b4d4a26f: 1523 total, 1516 passed, 0 failed, 7 skipped.
- Filtered `LoadHoldTests|LoadingScreenTests|PauseHoldsTests|ClassicWorldTests|BesaidHoldTests`: 59/59 after
  the fixes, and 59/59 again on the merged head ede22ca9 (`review/editmode-filtered-merged.log`).
- Logs: `review/*.out` (x-left run output with each run's log path) and `review/*.log`.

## Follow-ups (not blocking)

1. **The hold can let go before a prefetched room is shown.**
   - On save 71 the hold released at 28.833 s but the room showed at 28.991 s. In between, 6 updates ran with
     sound (ef 7→13) under the old room's picture.
   - Cause: `MayReveal`'s 0.35 s settle window for prefetched maps, which sets `_waitingForFfxuAssets` only from
     `coming > 0`, while all 4 characters were already ready.
   - Holding through the window would park the game while it may still be placing characters, so this needs a
     decision. Options: extend the hold to the settle window, or skip the window when the snapshot's placed
     count already matches the room's first update.
2. **`game_time` jumps by the held time across any park** (load hold, Esc menu).
   - `TicksBetween` turns that into a 9-tick span (its cap) for one update, which the effect blend and
     GameFrames read.
   - It is older than this lane (the Esc park does the same) but now happens on more room changes. The park
     could discount the absolute clock for the snapshot, or `TicksBetween` could treat a park as one tick.
3. **`_loadNames` assumes `LoadImage` runs in probe order** (ClassicTextureLoader). A wrong order only
   mislabels the loading screen's texture names.
4. **Decode concurrency is bounded only by the thread pool** (one `Task.Run` per texture, 86 for ptkl01, up to
   4 MiB RGBA each). On a small machine, consider a semaphore of about the core count, matching the native
   encode's cap.
5. **Room-change worst frames should be re-measured on a quiet box** (exclusive), before and after, to put a
   clean number on follow-up 1 and the decode change. The rows above were taken while other players shared
   x-left.
