ready 41e8b1a29

# B405 sin-clouds-flash: report

Lane commits: e2106851e (fail-first test), 2029b7032 (self-test + README); merged ffxu-dev at 41e8b1a29.

## Cause

The owner's flash is the lane B479 class, already fixed at HEAD. B479 first shipped in build 221; the owner was on
build 195.

- The sins02 cloud puffs (texture 13824_19, draws sins02-fp34..fp43) are 192-vertex SrcAlpha/OneMinusSrcAlpha quad
  draws. They keep both their vertex count and their index count from update to update, but their indices move
  between slots.
- A quad that no index uses holds leftover memory. In devsave 109 at ×4, update 60, sins02-fp37 q00 held colours
  (0.25,1,0.5,1) and (0.5,1,0.75,1), alpha 0.5-1.0. Its UVs were sometimes in range, and its points were ~170 units
  from where the next puff sits.
- In update 61 that quad is drawn as a new puff at alpha 0. Before B479, the effect blend faded it in from the
  leftover alpha 1, and also moved it from the leftover points. On screen this is a straight-edged bright
  (magenta/yellow) quad for a frame or two.
- It is worse at higher speed: ×4 folds four game ticks into one drawn frame, so more new slots appear per frame and
  the fade window shows more of them.
- `GrowthHold.WithholdUndrawn` (B479) makes any vertex that no drawn primitive uses a NeverBlend start. It tests index
  coverage, not vertex count or UV, so it covers this case even when the UV looks valid. Nothing else was needed in
  the runtime.
- Ruled out: flat-UV triangles. A census found 0 in sins02 and several other rooms.

## What changed

- `FxCaptureCostTests.CloudSlotNoIndexUsesIsNotBlendedFromWhenItIsDrawn(0 / 0.5)` reproduces the sins02 shape: 48
  quads, the same vertex and index counts in both updates, a slot no index uses with alpha-1 leftovers and in-range
  UVs, then drawn at alpha 0.
  - It checks that the start alpha is 0, that the blended alpha and position at weight 0 and 0.5 are the puff's own,
    that the other quads still blend, and that exactly 4 vertices are withheld.
  - **Fail first:** with the withhold forced off, both cases failed ("starts at its own alpha 0, not the leftover 1;
    Expected 0, But was 1.0"). They pass at HEAD.
- Dev-only self-test `--selftest-cloud-flash=OUT` (`CloudFlashSelfTest`, devsave 109). It sets the owner's camera
  from the report (scene-space eye/target, 31°) and dumps every cloud quad per capture (drawn or not, alpha, blend
  start, corner colours/UVs) to `quads.txt`, plus a 60 fps clip.
  - `EffectDrawView.FlashQuads` now also counts **hot starts**: drawn quads blended from a start at least 0.9 alpha
    brighter than themselves. The test fails on any.
  - The old "flash" count only looked at capture alpha and reported 0 even when the flash was on screen.
- Effects README: a note on why WithholdUndrawn covers the clouds, and how to reproduce with `--fx-blend-unwritten`.

## Numbers (detector: per-cell luma second difference, 24×24 grid on a fixed crop, spike = > 6/255 both ways)

| run | spikes > 6 | per 100 frames | worst | hot-start quads |
|---|---|---|---|---|
| owner video, start (build 195, ×4) | 9 | 22.50 | 12.51 | n/a |
| owner video, ~0:32 (×1) | 0 | 0 | 2.84 | n/a |
| B479 off (`--fx-blend-unwritten`) ×4, owner camera (old-x4) | 3 | 1.01 | 13.39 (cloud quad pop) | 42 of 36,008 drawn quads |
| B479 off ×1 (old-x1) | 0 | 0 | 0.90 | 0 of 23,600 |
| B479 off ×4, final player (fin-old-x4) | 1 | 0.34 | 6.86 (sparkle streak, not a cloud) | **8** → self-test FAIL |
| HEAD ×4, final player (fin-x4) | 0 | 0 | 4.89 | **0** of 36,408 → PASS |
| HEAD ×1, final player (fin-x1) | 0 | 0 | 0.88 | **0** of 23,840 → PASS |
| HEAD ×4 earlier (cloud-x4c / late ×4 at eventFrame 10087) | 0 / 0 | 0 | — / 4.67 | 0 of 37,856 / 0 of 36,120 |
| HEAD ×1 x-left windowed GPU | 0 | 0 | 1.90 | — |

An earlier HEAD ×4 run had 2 spikes (worst 16.95). Both were a white sparkle streak crossing the sky, which is a
moving particle, not a cloud flash.

## Tests

- `tools/unity.sh check`: compile OK.
- EditMode `Effect|Fx|GameFrames|Flicker|AtOne|Sin|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  **275 total, 271 passed, 0 failed, 4 skipped** (XML `.scratch/unity-EditMode.c9nfhYvL.xml`). This includes both new
  cases.
- Red run (withhold forced off): 2/2 failed as expected (`.scratch/unity-EditMode.YC40IU6Q.xml`).
- Sweep `7 15 27` on x-left (merged player): 3/3 PASS, exact map/update, median/worst mean RGB 6.891 / 9.257.
- Live self-test on the merged player: ×4 PASS, ×1 PASS, ×4 with `--fx-blend-unwritten` FAIL (8 hot starts).

## Pictures (all in `.scratch/sin-clouds-flash/`, not committed)

All JPG clip crops are flipped upright (the clips are stored bottom-up).

- `owner-start-crop-sheet.png`: the owner's video at the start, right-hand sky. Several separate cloud puffs jump
  bright for one frame and drop back. Each one is a hard-edged lighter rectangle, not a soft puff.
- `owner-flash-crop.png`: one of those frames enlarged. The bright patch has straight edges, as a quad would.
- `owner-x4-f100.png`: the owner's frame 100 at ×4, for scale. A tan cloud field over the sea.
- `b479off-x4-spike2.png`: my reproduction with B479 off at ×4, frames 191-194. A straight-edged magenta/yellow quad
  appears in the cloud band, fades over two frames, and is gone. This is the same kind of artefact as the owner's.
- `b479off-x4-spike.png`: an earlier crop of the wrong band (sky only, no artefact). Kept for honesty, not evidence.
- `spike-x4.png`, `late-x4-pair.png`: HEAD ×4. The clouds drift smoothly with no pops. The one detector hit there is
  the white sparkle streak.
- `spike-x1.png`, `xl-x1-pair.png`: HEAD ×1 (x-boss hidden / x-left windowed). Smooth clouds, no pops.
- `spike-owner-x4.png`: HEAD ×4 from the owner's camera. No pops.
- `fin-old-x4-spike.png`: the final player with B479 off, frames 229-232. The detector's only hit is the white
  sparkle streak moving up across the sky (a moving particle, not a flash). The 8 hot-start quads in this run were
  not on screen strongly enough to cross the threshold.

## Owner check

In a build ≥ 221 (B479), load the sins02 save you reported from (or any Sea of Sorrow cloud scene). Watch the clouds
on the right at ×1 for 30 s, then at ×4 for 30 s. Before, individual clouds flashed to a hard-edged bright patch for a
frame, most at ×4 near the start. Now they should only drift and fade softly. If a flash remains, a bug report with a
video at ×4 is the best next input. The dev self-test `--selftest-cloud-flash=OUT` on that save prints the hot-start
count.

## Follow-ups

1. **Cloud colour differs from the owner's.** My sins02 clouds render dark red/maroon, while the owner's are bright tan,
   even on x-left windowed and with the same look values (glow, fog, background, colour scale; story 3205 vs 3210).
   The owner runs Fsr1 upscaling, anti-aliasing 1, render scale 1.00, 2394×1347. This could be a settings or
   time-of-scene difference. It is not the flash, but it is worth a look-parity check.
2. The ×4 white sparkle streak can score as a "spike" in the luma detector. That is a moving particle, not a flash.
   A future detector could track blobs instead of fixed cells.
3. Other rooms could use the cloud self-test too. `--cloud-tex=NAME` points it at any texture, so a census over more
   effect-heavy rooms at ×4 would catch the next case of this class.
