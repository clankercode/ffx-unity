# B559 lake-polish: ship the owner's "New, subtle" lake, polished

The owner picked **"New, subtle"** on the Lake Macalania gallery (2026-12-19 19:22) and wrote: "this probably needs a bit
more polish, but just polish it and go with it. No more feedback after this. One thing to look out for: it looks
like ridges or ripples along the road path. We want to make sure we're going to the effort of making it actually
good and an improvement. Making the snow more snowy, that kind of thing."

No more owner rounds on this: polish, check it yourself against Classic and B548, and ship. Visual only (owner,
12-18): no colliders, walk mesh, camera collision, map or game state.

## Read first

- `docs/lanes/briefs/B548-macalania-lake.md`, `B558-lake-gpu-cuts.md`; `.scratch/landed/macalania-lake/` and
  `.scratch/landed/lake-gpu-cuts/REPORT.md` (read only, main tree).
- Code: `Runtime/Look/Flora/FloraLake.cs` (`ParseStrengths`: "subtle" = 0.6, 0.55, 0.65), `FloraLakeSurface.hlsl`,
  `Resources/FloraLakeMap.shader`, `FloraMacalania.cs`.
- The gallery: `~/served-html/ffxu/macalania-lake/` (manifest + assets; the subtle option's shots).

## Do

1. **Make subtle the default**: the shipped strengths are subtle's (no command-line flag needed); keep
   `--flora-lake=` for A/B. Keep Classic unchanged.
2. **Find and fix the ridges/ripples along the road path** (maca00/maca02 walk path across the ice): take shots at
   the game cameras and low along the path; find which layer makes them (detail normal, warp, crack trace, snow
   lift, mip/derivative seams, or the path shader meeting the lake). Fix the class for every lake room (maca00,
   maca02-05), not one spot. Show before/after crops at 1:1 and 2x.
3. **Snowier snow**: snow on the ice and banks should read as soft, bright, powdery snow (gentle drift shapes,
   soft sparkle, cool blue shadowing), not grey noise or wet ice. Tune within the existing passes; keep the cost
   about where it is (budgets are guides).
4. Judge it yourself with a high aesthetic bar: a before/after page (served-html, `~/served-html/ffxu/lake-polish/`,
   compare viewer per shot: Classic, B548 subtle as shipped, polished) at maca00, maca02, maca04 game cameras, plus a
   60 fps clip of maca00. This is for the record and the owner's later look, not a question.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FloraLake|FloraMacalania|Flora|AllocationWindowsRuleTests|UiOrderTests"`
  with `tools/check-test-filter.py`.
- Sweep `7 15 27`; cost on x-left `--exclusive` (≤300 s) at maca00 and maca02 before/after (GPU mean/p95/p99, main).
- Live runs: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lake-polish`, developer saves only.

## When done

`.scratch/lake-polish/REPORT.md`, first line `ready <sha>` or `blocked <sha>`: what made the ridges and the fix,
snow changes, crops, cost table, page URL, sweep, tests.
