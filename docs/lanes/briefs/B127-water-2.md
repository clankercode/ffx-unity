# Lane B127 `water-2`: the water gallery re-taken, and the mirror only where it shows

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance" and "Cost budgets are guides".
- `docs/lanes/BACKLOG.md`, the entry "Water, after R11 `water` landed 205aac67".
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Water/README.md`, then `WaterRuntime.cs`, `WaterRules.cs`,
  `WaterSelfTest.cs` and `Water.hlsl` in the same folder.
- R11's report and review, `.scratch/landed/water/REPORT.md` and `.scratch/landed/water/REVIEW.md` (main tree), and
  the scripts R11 used to fill the gallery: `.scratch/landed/water/{shots,final,fill,costtable}.*`.

Write in English. One commit per step (or more).

## The problem

1. **The owner's water gallery shows the wrong pictures.** `~/served-html/ffxu/water/` (listed in
   `~/served-html/ffxu/galleries.html`) asks the owner two questions: how clear the water should be (the game's,
   Clear 3 m, Clearer 6 m) and which reflections (planar High, Low, stronger, or screen-space). Its stills and clips
   were taken before R11's review fixed the scene depth (it was empty in every room) and Clear's depth ray (20× too
   short). So Clear, Clearer and screen-space showed no depth and a dark Besaid shoreline. The owner looks at the
   galleries tomorrow; they need the pictures of the water as it is now.
2. **The mirror draws where it can't be seen.** At Luca's Number 5 Dock (`lchb05`) the camera stands over an opaque
   deck with a huge harbour plane below it: the screen-coverage test passes, so the whole scene is drawn a second time
   for a mirror the deck hides. Any room with water under a floor or deck has the same waste.
3. **Low reflection quality saves almost nothing.** The mirror's cost is drawing the scene (about 0.7 ms of main-thread
   work), not pixels, so Low (quarter size) costs about what High (half size) does.

## What to do

1. **Re-take the gallery** with the player built from your branch, same views, same options, same sizes as before:
   Kilika dock (R11 used `--loadpack=` with a copy of the save the owner handed over for this view; that copy is
   gone from the shared runs folder, so copy `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/
   ffx_071-kilika` to `/data/shared/ffxu-runs/water-2/saves/` read-only, use only that, delete it when done, and never
   open the owner's own save folder), Besaid lagoon and Luca Number 5 Dock (`--devsave=7 --water-warp=...`). Stills from
   `--water-shots`, 60 fps clips from `--water-clip`, cost tables from `--water-cost` on x-left `--exclusive`. Replace
   the files in `~/served-html/ffxu/water/assets/` and rebuild `manifest.json` with R11's `fill.py` (adapt its paths
   to your worktree). Keep every question and option id the same: the owner may already have notes keyed by them.
   Check first whether `answers.json` or `answers-draft.json` exist there; if they do, leave them untouched. Add one
   line to the manifest's `summary` saying the pictures were re-taken on 2026-12-07 after the depth fixes. Mark the
   gallery's line in `galleries.html` "re-taken 2026-12-07" (lines of 120 characters or fewer).
2. **Skip the mirror when the water is hidden**, by one rule for every room: a cheap visibility test of the water
   plane against the scene's depth (an occlusion query, or a coarse depth read-back a frame late with hysteresis so
   the mirror doesn't flicker on and off). When the water reappears, the reflection must be right on its first visible
   frame, or fade in; never a stale or black mirror. Census: for each room in the README's table, mirror frames before
   and after over the same camera path, and the main-thread work saved where it is hidden.
3. **Make Low worth having**: on Low the mirror pass draws less (no shadows, a nearer far plane or a coarser cull;
   pick what saves the most for the least visible change), so Low costs clearly less than High. If nothing saves
   enough, say so in the report, and the Settings row goes away instead (one row: Reflections On/Off).
4. Fix the README's wrong line about `slik00` and `lchb18` (`README.md:43`).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode 'Water'` plus tests for the visibility rule (hidden, partly
  hidden, reappearing) and the Low settings.
- `--selftest-water` at Kilika dock, Besaid and Luca (`lchb05`): PASS at ×1, ×2, ×4.
- Cost on x-left `--exclusive`, Kilika dock and `lchb05`, mirror High and Low, before and after: main-thread work,
  render thread and GPU, mean and p95/p99.
- `tools/xleft.sh sweep 7 15 27` stays exact.
- Open the re-taken gallery in a headless browser and check every still and clip loads (no 404s, no black frames).

## When done

Write `.scratch/water-2/REPORT.md` in the worktree, first line `ready <sha>`: what changed, the census, the cost
before and after, the gallery's new files and a short look at what the new pictures show (depth, shoreline). Commit
it with `git add -f` as the last commit, clean your run folders on both boxes, and stop.
