ready b2e670ee

# B209 load-prefetch

## Causes and fixes
1. **Cloth bind (main thread, largest stall left).** `InsideTriangle` made millions of `Exec::call` round trips to
   pure helpers (20-105 ms per cloth character). Now `cloth_bind.rs:161` runs the upstream port with the helpers
   called directly (only while they are plain ports, :60). Save 90: 279 → 91 ms.
2. **Loader-thread inflate.** VBF read+inflate is only ~20% of the `CdReadSync` wait (save 90: 76 of 384 ms); the
   rest is cluster parsing, so a prefetch or block cache would win little and wasn't built. Fix 5 now inflates with
   `zlib-rs` straight from the arena (`load_stalls.rs:995`, :1037), with a flate2 fallback for error codes. vfile
   −25-30% (save 90: 75.7 → 54.7 ms).
3. **B206 follow-ups.**
   - `verify=N/M` once at quit (:423, `game.rs:1089`).
   - `UpdateMenu` latch (:946).
   - Fix 1 poll verify (:486).
   - Cube maps need no toggle (doc :879).
   - zlib verify (:1005).

## Census
31 rooms; worst update ms, before → after:
- median 262.2 → 242.9
- mean 291.6 → 253.8
- max 572.9 → 451.2
- total 9039 → 7868 (−13%)

Per save: 90 573→406, 72 508→294, 46 477→280, 82 560→413.

## x-left `--exclusive`
Cold loads; B206 review → now:
- bvyt09: 1576 → 1115 ms
- kino07: 638 → 576 ms; actors 268+139 → 218+97 ms

## Cost
Mean/p95 ms; flat, 0 log errors.

| | before | now |
|---|---|---|
| bvyt09 work | 4.29/6.80 | 4.23/6.64 |
| bvyt09 render | 0.99/1.30 | 1.00/1.34 |
| bvyt09 GPU | 4.02/4.07 | 4.03/4.05 |
| kino07 work | 4.75/7.50 | 4.61/6.98 |
| kino07 render | 0.98/1.24 | 0.98/1.26 |
| kino07 GPU | 4.05/4.08 | 4.06/4.08 |

## Checks
- **Native.**
  - clippy 0.
  - build/install (plug-in strings checked).
  - test 508/0/4.
- **Unity.**
  - compile ok.
  - EditMode `FastLoad|LoadHold` 26/26.
- **Verify.** Boot + 6 saves: `verify=45005/0`; polls 31, callback-in-step 0.
- **Sweep 7 15 27.** 3/3 PASS, exact. Save 7 rerun gave 9.261 against 9.262.
- **Merge.** ffxu-dev merged.

Evidence: `.scratch/load-prefetch/`.

## Owner check
**B209:** room loads with cloth characters are faster (Bevelle bvyt09, Mushroom Rock Road kino07). Go through
several room changes. Cloth, menus and music should be unchanged. `--fast-load-verify` should print `verify=N/0`
at quit.
