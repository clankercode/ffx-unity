# B347 movie-ask-stuck: after one movie closes mid-read, no later movie is ever asked for

Owner reports (build 179, Sin / Overdrive Sin, 2026-12-14 21:37-21:41): "BMB_us.webm, so it's missing?", "if we don't
have a webm we should always fall back to the game's normal FMVs", "sin didn't animate after the fight with overdrive
sin and then another missing movie file". The files are not missing.

## Cause (found by the lead from the owner's Player.log)

- Open 3 `SIN_us.webm`: a quick load skipped it at 0.5 s, before its stock read had finished. `MovieView.Close()`
  hands a running read to `_left` (`if (_stock != null) { StopRead(); _left = _stock; }`).
- `AskStock()` later drops `_left` once it completes, but never calls `_asks.Ended(...)`. `OneAsk.Live` stays true
  for the rest of the session; `OneAsk.NewMovie()` keeps `Live` as documented.
- So every later movie logs "the stock file not asked for, the decoder not asked to prepare", shows the name card,
  and is ended at 10 s (opens 4 and 5: `BMB_us`, `SIN_us`). The game's own movie code is untouched; FFXU's view just
  never asks for its picture.
- From lane B226 movie-watch (2871994f9, 2026-12-11); in every build since then.

## Do

1. Fix the gate's life: when the read parked in `_left` ends (or whatever replaces that hand-off), the one-ask gate
   is freed. Check every other path that sets `_stock = null` or `_ask = null` without `_asks.Ended` (the
   `OnError` replacement → stock path, the skip-refused path that resets `_revision`/`_requested`, `Close()` with no
   read running, the game stopping, the window hidden). Fix the class: no path may leave `Live` stuck.
2. A watchdog belt: a movie that has been open for more than a few seconds with no stock ask, no replacement and
   no decoder logs one warning naming the gate's state and asks anyway. Never two reads of one file at a time.
3. EditMode tests that fail before the fix: `OneAsk` plus the view's hand-off, modelled without Unity objects
   (close during a running read → next movie asks within a frame of the parked read ending; two closes in a row;
   a read that throws).
4. Live: a check that reproduces it. Open a movie, skip or quick-load over it while its read runs
   (`--movie-slow-import=S` / `--movie-import-delay=S` exist for this), then open another and require its picture.
   Fold it into the existing movie self-test if one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|NoPicture|OneAsk"`.
- The live check on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck`), developer saves only, failing
  on `ffxu-dev` and passing on the lane.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/movie-ask-stuck/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the cause, every path fixed, tests
(fail before / pass after), the live check, and an owner-check line ("try in build NNN: …"). Commit it last with
`git add -f`.
