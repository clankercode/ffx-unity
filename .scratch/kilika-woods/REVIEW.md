review kilika-woods: land with follow-ups
3fa7bb92

Reviewer: Opus (high), 2026-12-06 18:00-19:00. Reviewed `lane/kilika-woods` at 3fa7bb92 (code at 69368bfe; the head
moved from 23b16774 to 3fa7bb92 for REPORT.md only). `git log HEAD..ffxu-dev` was empty at the start: no merge.
By the end ffxu-dev had moved 57 commits (incl. B104's landing); `git merge-tree` with it is clean. Three fix
commits on top, one each; this file is the last commit.

## Findings and fixes

1. **Path detail darkened the paving (fixed, 228c9bda).** `FloraPathSurface.hlsl` took the bevel ratio's N·L from
   the *normalised* bumped normal. Normalising shrinks N·L by 1/sqrt(1+slope²) on every texel, so the whole path came
   out darker: klyt00 (save 86) mean luminance over the changed pixels 88.1 → 72.3 (×0.82), klyt01 91.5 → 86.6.
   The bumped N·L is now the flat N·L plus the slope terms (linear in the relief's zero-mean slopes); specular still
   uses the normalised normal. After the fix, klyt00 save 86 on x-left: 87.4 → 91.7 (×1.05) over 288k changed pixels,
   with the stones' relief intact (`review/pictures/klyt00-owner86-{before-r12,path-only}.png`).
2. **A clay pot's top was "paving" in Besaid's hut (fixed, 8d88f491).** bsvr02 (devsave 8): 3 materials picked as
   paved stone and 7 joint plants; the only changed pixels in view were the top of a clay pot. The walk-contact test
   only asked for a *share* of level triangles within 2.4 m / 1.4 m of the walk mesh, and a prop sitting on the
   floor passes that. `PathPavingRules.Classify` now also needs 4 m² of level area on the walk mesh
   (`MinWalkAreaM2`), summed in `FoliageRuntime`'s walk loop; KilikaWoodsTests covers a prop top (0.6 m², rejected)
   and a path (60 m², kept). After: bsvr02 1 material (out of view), 0 pixels changed; klyt00 unchanged (2 stone
   materials, the same 3724 joint plants).
3. **The foliage self-test failed rooms whose R12 picks are out of view (fixed, 6821d032).** R12 widened the check's
   "expected in view" to any path material or vine, so bsvr02 after fix 2 (one stone floor behind the camera) FAILed.
   Before fix 2 it passed only because the pot was in view. Back to R6's rule; the report notes "R12 paving or vines
   here, none in view".

Not fixed, for follow-ups (see the end):
- **Djose highroad (djyt01, devsave 46) natural rock floor is "paving".** 9 stone materials, 447 joint plants; the
  smooth rock gets a harsh crinkled relief, and one neighbouring material that isn't picked leaves a hard straight seam
  (`review/pictures/djyt01-dev46-*.png`). Not wrong by the rules (level, isotropic, stone tones, on the walk mesh), but
  not "paving". A judgment call for the owner: tighten (block/joint regularity, a ValleyShare floor) or allow-list.
- **Room-setup frames are above B83's ~2.5 ms.** klyt00 save 86 on x-left: set up 41.6 ms over 61 frames, worst
  7.8 ms/f; R12's main-thread uploads in it: vines 2.42 ms, joints 0.69 ms, relief bake 0.4 ms (the lane's own runs:
  vines 2.15-6.04 ms). mcfr00 vines 1.60-5.17 ms. The vine upload alone reaches B83's level; split it over frames.
- **Path detail beats moss** on the same material (FoliageRuntime.Apply: plants > paths > moss), so an R9 moss floor
  that is also picked as paving loses its moss. Fine for klyt00; worth a line in the README.
- **FollowTextures re-bakes** a paved material's relief (GPU blit + new RT) every time its `_Tex` swaps. No paved
  material with a texture animation was seen; if one appears it re-bakes per swap. Cache by texture.
- REPORT.md says the paving height cap is 120; the code's `PathPavingRules.MaxHeightWorld` is 350.

## What was checked

1. **Classic exact.** `ClassicSurface.hlsl`/`ClassicMap.shader` are untouched; path materials are *copies* on
   `FFXU/Flora/PathMap`, made only in Remastered with Path detail on. `Foliage.hlsl`'s new `_FoliageWindCalm` is
   0 = the old maths (Besaid's Coastal breeze is .55/1/1/35°, the old constants), so the grass/plant shaders are
   inert with the default. Vines and joint plants are their own draws. Sweep 7 15 27: 3/3 PASS, exact checkpoints,
   mean RGB 9.277 / 6.904 / 6.669 (matches the landed history).
2. **Paving picks outside Kilika** (hidden x-boss runs, `--foliage-r12 --foliage-no-views`):
   | room | save | picks | joint plants | in view |
   |---|---|---|---|---|
   | bsvr02 Besaid hut | dev 8 | 3 stone before fix 2 → 1 after | 7 | pot top → nothing |
   | djyt01 Djose highroad | dev 46 | 9 stone | 447 | rock floor, see above |
   | maca01 Lake Macalania | dev 56 | 0 | 0 | nothing |
   | mcfr00 Macalania woods | dev 54 | 0 (307 vines) | 0 | vines only |
   | Luca | dev 30 | not reached: the save starts in lchb05 and never settled in 230 s | | |
   No wall, wood, roof, water or sand was picked anywhere seen. Wood is rejected by anisotropy (planks 1.9-3.1 vs the
   1.55 limit), walls by the upright share, water by the water flag, sand by the warm share.
   Relief alignment: the relief is baked from the same texture and sampled with the same UV (incl. `FFX_UV_ANIM`
   scroll), with a screen-space cotangent frame (no vertex tangents needed, invariant to Vulkan/GL Y and mirrored UVs);
   the bake's mip chain is generated, and the probe's Y check reads `uvStartsAtTop=True` with matching rows. The
   pictures show bevels on the painted stones. Parallax: 2 steps, view slope clamped to 1.8 and |V·N| ≥ .42, faded out
   by 95-185 units, so grazing views don't tear; at klyt00's camera no swimming in the orbit clip.
3. **Vines.** Headroom rule in `FloraVines.MinSafeHangingY`: 3.6 m within 2.6 m of the walk mesh, blending to 1.2 m by
   4.2 m, plus 0.8 m over water; strands are shortened or dropped, catenaries' sag is capped at 5 samples. Families
   off: ptkl, luca, lchb, bltz, slik, swin, hiku, azit, bvyt, stbv, bsvr, and any room with wind strength > .30 or
   ≤ .05 (beaches, harbours, ships, indoors). Low quality halves the hanging count (210 → 100). klyt00 save 86: 402
   vines (210 hanging, 52 catenaries, 140 climbing) hanging from branches and trunks, clear of the path
   (`review/pictures/klyt00-owner86-vines-*.png`).
4. **Joint plants.** Placed from the relief map only where height ≤ .44 and joint ≥ .42, and only joint ≥ .60 in the
   walking centre (no ferns there). klyt00: 3724 (2166 tufts, 1052 moss, 506 ferns), upload 0.69 ms; bsvr02 7 → those
   were on the pot; djyt01 447.
5. **Wind table.** Besaid (bsil/bsvr/bsyt) = Coastal breeze .55/1/1/35°, the old fixed values; a room not in the
   table falls back to `Default` = the same. klyt/mcfr Still canopy .10; Djose/Moonflow/Zanarkand Sheltered valley
   .26; Lake Macalania .52; Thunder Plains .72. Sensible.
6. **Live switching and room changes.** Rows Vines / Path detail are live and greyed in Classic (B67 pattern);
   `FloraPathDetail.Clear()` releases its RTs and materials, vines/joints buffers are released with the room. The
   worker builds placement from a snapshot and is cancelled by the room's token (`ct.ThrowIfCancellationRequested`).
   Hitch: see the setup follow-up above.
7. **Overlap.** B100 `kilika-flora` (b8db0425): `git merge-tree` conflicts in `FoliageRuntime.cs` and
   `FoliageSelfTest.cs` (both edit the same apply/self-test blocks); whichever lands second resolves. B104
   `see-through-size` (1e6b47dc): merges cleanly; it keeps the 2-argument `SeeThroughClip` overload that R12's
   shaders call.
8. **Cost** (x-left `--exclusive`, klyt00 save 86 copy, 1861×1024 window, 6 s × 2 rounds a phase, uncapped,
   n 2920-3092; others on the GPU 0.6 %):
   | phase | main work | render | GPU |
   |---|---|---|---|
   | classic | 2.335 (p95 5.399, p99 5.965) | 0.755 (1.047, 1.250) | 2.513 (2.724, 2.736) |
   | before R12 | 2.409 (5.523, 5.952) | 0.824 (1.153, 1.268) | 2.676 (3.622, 3.642) |
   | + path detail | 2.497 (5.560, 6.134) | 0.848 (1.193, 1.304) | 2.732 (3.757, 3.781) |
   | + vines (all R12) | 2.466 (5.489, 5.906) | 0.853 (1.210, 1.331) | 2.711 (3.779, 3.791) |
   R12 total: main +0.058, render +0.029, GPU +0.035 ms (the report: +0.014 / +0.055 / +0.057 at 1920×1080). Both
   are within noise and well under 0.1 ms. Room setup: 41.6 ms over 61 frames, worst 7.8 ms/f (see follow-ups).

## Checks

- `tools/unity.sh check`: FFXU compile ok (at 3fa7bb92, and after each fix).
- `tools/unity.sh test EditMode` (full): at 3fa7bb92 1500 total, 1493 passed, 0 failed, 7 skipped.
  At 6821d032 (after the fixes): 1500 total, 1492 passed, 1 failed, 7 skipped; the one failure was the known
  flake `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos`, which passed on its rerun (1/1).
  Filtered `KilikaWoodsTests|FoliageRulesTests|FloraTests|FoliageTests` after fixes 1-2: 35/35.
- `tools/xleft.sh sweep 7 15 27` (player at 23b16774's code): 3/3 PASS, exact, 9.277 / 6.904 / 6.669.
- Player build at 8d88f491: 0 errors; foliage self-test klyt00 save 86 PASS; bsvr02 PASS after fix 3 ("R12 paving or vines here, none in view").

## Pictures (`.scratch/kilika-woods/review/pictures/`)

- klyt00, owner's save 86, x-left: `klyt00-owner86-{classic,before-r12,path-only,after-r12}.png` (Path detail off =
  before-r12, on = path-only), `-vines-{before,after}-r12.png` (Vines off/on), `-plants-*.png`.
- klyt01 (another woods room, devsave 17, x-boss): `klyt01-dev17-{classic,before-r12,path-only,after-r12}.png`
  (Path detail off/on), `-vines-{before,after}-r12.png` (Vines off/on), `-plants-*.png`. 18 stone materials,
  608 joint plants, 314 vines; set up 72.4 ms over 66 frames, worst 19.1 ms/f (follow-up 2).
- Besaid unchanged (bsil00, devsave 6): `bsil00-dev6-{classic,before-r12,after-r12,plants-*}.png`: 0 pixels differ
  after-R12 vs before-R12 (2 path materials picked, out of view; no vines, no joint plants; Coastal breeze).
- djyt01 (Djose highroad, devsave 46): `djyt01-dev46-{before-r12,path-only,after-r12}.png`.
- bsvr02 (Besaid hut, devsave 8) before and after fix 2: `bsvr02-dev8-{before,after}-fix-*.png`.

## Follow-ups

1. Paving on natural rock (djyt01): owner's call whether that is wanted; if not, tighten the stone rule (joint
   regularity) or allow-list families; at least avoid the hard seam between picked and unpicked neighbours.
2. Spread the vine upload (and joint upload) over frames so no room-setup frame adds more than ~2.5 ms.
3. Cache baked reliefs by source texture in `FollowTextures`.
4. Path detail vs R9 moss priority: document, or blend moss into the path shader.
5. Luca paving not seen (devsave 30 starts in lchb05 and never settled): check luca01 when a save is at hand.
6. Land after or before B100 with the FoliageRuntime/FoliageSelfTest conflict resolved by the second lane.
7. REPORT.md's paving height cap (120) vs the code (350).
