ready eb6349768

# B296 water-looks report

Branch `lane/water-looks`. Lane commits: 98a7cb854, 1ec04296d, ef0655845 (ffxu-dev merge), 3d33aa286, 7a218fb29,
37a5a5a8b, 89abaffe4, 26509dc46, eb6349768 (ffxu-dev merge), and this report. Pictures and clips are in
`.scratch/water-looks/pics/`, nothing is in git. Every run used a developer save or a warp, never an owner save.

## Report 1: bika00 Oasis water doesn't reflect its trees (Remastered)

**Cause.** The game draws its own reflection for the oasis: an upside-down copy of the palms, built into the room
below the water line. Classic shows that copy. In Remastered, R11's planar mirror hid every such baked copy
(`WaterRuntime.Sync`: `if (planar) HideMirrored()`), on the idea that the mirror would draw the real reflection. It
can't here, for two reasons:
- the game's camera looks steeply down on the pool, where the water reflects only its Fresnel F0 share (about 4%);
- the ledge stands between the water and the palms, so the mirror camera can't see the palms.

So Remastered drew neither the game's reflection nor a real one.

**Change** (98a7cb854). The baked copy now stays drawn in every look. The water already fades what is under it by
its own reflection share, so at grazing views the planar mirror takes over without a doubled image. The rule is one
function, `WaterRules.HidesBakedReflection(planarMirror, legacyHide)`, and `WaterRuntime.Sync` calls only that.
`--water-hide-baked` (dev builds only) brings the old hiding back for A/B tests. The water self-test now checks that
the parts stay drawn (0 of N hidden).

**Class.** Every Remastered room where the game ships a baked reflection. B159's audit of all 240 3D maps found
real ones only in klyt00, bika00, znkd07 and znkd10. Rooms without one (ptkl02, bvyt10, genk01 …) have nothing to
hide, and B159's bounds and share rules already keep their scenery drawn. Census below.

**Pictures.**
- `pics/bika-before-after-classic.jpg`: the same view before, after, and in Classic. Before, the pool shows no
  palms. After, the palms' reflection is there as in Classic, under the Remastered water.
- Before-fix crops: `pics/before/bika-crops.png`.
- Live check after the fix (run 20261214-045621-464587, devsave 62): `reflections: … the game's mirrored parts 2
  (hidden 0)`, `PASS (water: switch, x1/x2/x4, pictures)`. Classic run: 0.00% of pixels differ from before.

## Reports 2 and 3: flashing water clouds at the waterfall feet, bvyt00 (205, at 1×) and bvyt10 (195, at 2×)

**Cause.** It wasn't the falls, the water plane, or z-fighting. It was FFXU's `GrowthHold` (B248/B261).
- The splash sprites at the falls' feet are game effects: texture 13888; bvyt10 `fp1-3`, bvyt00 `fp2-4` and
  `fp9-12`.
- They cross-fade their flipbook frames quad by quad. Each quad is drawn twice, in adjacent slots, at the same
  place with the same colours. So each draw's size cycles 32 → 60 → 36 → 64 vertices.
- GrowthHold holds every growth for one update. That guards against B248's stale tail slots. Here it held the second
  copy of every quad, so only 32 of 60 (or 36 of 64) vertices were drawn on every other update.
- The splash lost half its light every other update. The per-vertex dumps (`--falling-water-probe-dump`) show a
  median 92% change in light from one update to the next; drawn whole it is 2%.
- GrowthHold runs in both looks, so Classic flashed too. The flashing is FFXU's, not the game's.
- At 1× an update lasts 2 frames. At 2× it lasts 1 frame, which flashes faster, as the owner saw in bvyt10.
- The wild colours seen earlier sit on 1-3 leftover vertices that no index uses, so they are never drawn.

**Change** (3d33aa286). `GrowthHold.PairedQuads` adds one exception: a growth is drawn whole when every new quad's
four corners sit on its neighbour quad's corners (within 2% of the quad's size) with exactly equal colours. B248's
stale slots never pass, because their colours differ from their neighbour's. The B271 exception and all B248/B261
tests are unchanged. `--fx-hold-last-only` turns this exception off too, which gives a same-build "before".

**Class.** Every game effect, in both looks, that cross-fades by doubling its quads. It isn't tied to Bevelle or to
falls. The census below lists which effects the rule reaches in each room.

**Smoothness.** Nothing new steps at 30 Hz. The fix only stops a half draw, and the splash's own frames blend
through the existing `EffectBlend` at every speed.

**Measured** (flicker.py on 60 fps clips of the foot boxes; same build, held = `--fx-hold-last-only`):
- |d1|: mean change of light between successive updates.
- |d2|: mean change over 2 updates.
- alt: correlation of successive changes. −1 means it flashes on and off.

| Room, box | Look, speed | Held \|d1\| / \|d2\| / alt | Fixed \|d1\| / \|d2\| / alt |
| --- | --- | --- | --- |
| bvyt10 195, foot | Remastered ×1 | 7.33 / 1.21 / −0.95 | 0.33 / 0.45 / −0.44 |
| bvyt10 195, foot | Classic ×1 | 6.59 / 1.57 / −0.92 | 0.40 / 0.47 / −0.55 |
| bvyt10 195, foot | Remastered ×2 | 7.48 / 0.78 / −0.99 | 0.46 / 0.59 / −0.47 |
| bvyt10 195, foot | Classic ×2 | 7.74 / 0.68 / −0.99 | 0.37 / 0.44 / −0.47 |
| bvyt00 205, upper | Remastered ×1 | 1.48 / 0.19 / −0.99 | 0.11 / 0.21 / +0.65 |
| bvyt00 205, upper | Classic ×1 | 1.41 / 0.26 / −0.96 | 0.11 / 0.21 / +0.75 |
| bvyt00 205, upper | Remastered ×2 | 1.45 / 0.19 / −0.99 | 0.10 / 0.20 / +0.81 |
| bvyt00 205, upper | Classic ×2 | 1.48 / 0.18 / −0.99 | 0.12 / 0.22 / +0.76 |
| bvyt00 205, foot | Remastered ×1 | 5.64 / 0.94 / −0.98 | 0.39 / 0.59 / −0.35 |
| bvyt00 205, foot | Classic ×1 | 6.27 / 1.40 / −0.94 | 0.58 / 0.83 / −0.39 |
| bvyt00 205, foot | Remastered ×2 | 5.65 / 0.98 / −0.97 | 0.52 / 0.75 / −0.42 |
| bvyt00 205, foot | Classic ×2 | 6.28 / 0.96 / −0.98 | 0.50 / 0.74 / −0.36 |

Held, the change across one update is 5-11× the change across two: it flashes back and forth. Fixed, it is below
the change across two: the splash moves smoothly.

**Pictures and clips** (I looked at each one; the 60 fps frames are in the run folders under
`/data/shared/ffxu-runs/water-looks/.scratch/<run>/data/wl-trace-*/<look>-x<speed>/`):
- `pics/sheet-before-195-rem-x1.jpg` and `pics/sheet-after-195-rem-x1.jpg`. Before, the bvyt10 splash goes grey,
  bright, grey, bright across successive frames. After, it stays steady.
- `pics/sheet-before-205-rem-x1.jpg` and `pics/sheet-after-205-rem-x1.jpg`. In bvyt00 the foot spray used to vanish
  and come back; after the fix it stays.
- `pics/zoom-205-foot-before-top-after-bottom.jpg`: a close-up of the bvyt00 foot, held on top, fixed below.
- `pics/owner/`: the owner's screenshots, for reference.

## Census

Player built at 26509dc46, hidden on x-boss, from developer saves and warps (never owner saves). Logs are in
`.scratch/water-looks/census2/`.

**Falls and splash effects** (`--falling-water-probe-ids='*' --falling-water-probe-trace=60`, 60 updates of every
effect in the room). GrowthHold runs in both looks, so one look gives the counts for both. Every run reached its
room and its self-test passed.

| Room | Effect ids | Draws the pair rule drew whole | Changes? |
| --- | --- | --- | --- |
| bvyt00 (205) | 11 | 350: fp2, fp3, fp4, fp9, fp10, fp11, fp12 26 each; fp14 168 | yes |
| bvyt10 (195) | 15 | 87: fp1, fp2, fp3 29 each | yes |
| bvyt09 | 9 | 0 | no |
| bsil05 (Besaid falls) | 34 | 0 | no |
| bsil01 | 15 | 0 | no |
| klyt00 | 37 | 0 | no |
| klyt01 | 13 | 0 | no |
| ptkl01 | 4 | 0 | no |
| lchb05 | 11 | 0 | no |
| mcyt00 | 28 | 0 | no |
| mcfr04 | 22 | 0 | no |
| kino01 | 9 | 0 | no |
| djyt01 | 8 | 0 | no |
| nagi00 | 3 | 0 | no |
| bika00 | 4 | 0 | no |
| znkd10 | 37 | 0 | no |

So the rule reaches only the two rooms in the owner's reports. bvyt00 `fp14` is a third cross-fading sprite, not
one the owner named: 48 sprites on texture 13888 spread over the foot water (223×54×184). It swapped between 192
vertices at alpha 0.37 and 384 at alpha 0.18, the same doubled-quad class, so it flashed too and the fix covers it.
No other effect in these 16 rooms grows by doubled quads, so the rule changes nothing there; B248's stale-tail holds
stay as they were (the "held" counts are unchanged).

**Water rooms and the game's baked reflection** (`--selftest-water --water-warp=ROOM`, both looks). The self-test
reports how many of the game's mirrored parts exist and how many are hidden (it now wants 0 hidden).

| Room | Baked reflection | Remastered | Classic |
| --- | --- | --- | --- |
| bika00 | yes | 2 parts, 0 hidden, PASS | PASS |
| klyt00 | yes | 2 parts, 0 hidden, PASS | PASS |
| znkd10 | yes | 4 parts, 0 hidden, PASS | PASS |
| znkd07 | yes | not reached: warp timed out (from saves 8 and 98) | not reached |
| ptkl02 | no | 0 parts, PASS | PASS |
| lchb05 | no | 0 parts, PASS | PASS |
| bsil05 | no | 0 parts, PASS | PASS |
| bvyt10 | no | warp timed out (falls census above reached it) | warp timed out |

znkd07 and bvyt10 weren't reached by the water self-test's warp. The map jump runs, but the room's own scene keeps
control away until the 240 s run ends. The falls census reached bvyt10 because it doesn't wait for control.
The change has no per-room code: one rule decides for every room, so znkd07's parts are drawn the same way as
those in the other three rooms. Left for later: a znkd07 live check with a save pack of that room.

Rooms with a baked reflection change in Remastered only: the game's reflection is now drawn there under the
Remastered water (znkd10: the posts' and the boat's reflections now show as in Classic). Rooms without one have
nothing to hide, so they don't change. Classic never hid the parts, so it doesn't change (the bika00 Classic
picture is 0.00% different from before).

## Tests

`tools/unity.sh check`: FFXU compile ok at 26509dc46 (`check-6.log`) and at the ffxu-dev merge eb6349768 (`check-7.log`).
`tools/unity.sh test EditMode "FxCaptureCost|Water|FallingWater|Reflection"`: 105/105 passed at 89abaffe4. The
code that changed after that commit is runtime-only probe code.

Each new test fails without its change (`.scratch/water-looks/test-without.log` and `without/`):

| Test | Change taken out | Result without it |
| --- | --- | --- |
| `FxCaptureCostTests.ASplashCrossFadingQuadByQuadIsNotHeld` | the `PairedQuads` call in `GrowthHold.Visible` | fails: "update 151: 60 drawn whole. Expected: 60 But was: 32" |
| `FxCaptureCostTests.PairedQuadsNeedFourPointsOnANeighbour` | (a pure rule test of the new function) | n/a |
| `FxCaptureCostTests.ThePairRuleSaysWhichDrawsItDrewWhole` | `LastPaired = true` | fails: "the cross-fade growth: drawn whole by the pair rule. Expected: True But was: False" |
| `WaterRulesTests.BakedReflectionStaysDrawnUnderThePlanarMirror` | `HidesBakedReflection` back to `planarMirror` | fails: "Expected: False But was: True" |
| `WaterRulesTests.WaterRuntimeHidesTheBakedReflectionOnlyByTheRule` | `Sync` back to `if (planar) HideMirrored()` | fails: "the mirror alone must not hide the game's reflection" |

The B248/B261/B271 GrowthHold tests still pass unchanged.

## Cost

x-left, 1861×1024, Vulkan, `--exclusive`, Remastered, `--bench=field` for 20 s. The fixed build is compared with
the same build under `--fx-hold-last-only`. Frame work, render thread and GPU, mean / p95 in ms.

| Room, round | Fixed: work / render / GPU | Held: work / render / GPU |
| --- | --- | --- |
| bvyt10 195, 1 | 2.62/3.52, 0.94/1.22, 2.16/2.62 | 2.61/3.43, 0.95/1.22, 2.16/2.59 |
| bvyt10 195, 2 | 2.62/3.52, 0.95/1.21, 2.17/2.63 | 2.59/3.45, 0.94/1.22, 2.15/2.51 |
| bvyt00 205, 1 | 2.53/3.46, 0.77/1.08, 1.99/2.56 | 2.50/3.35, 0.77/1.06, 1.96/2.45 |
| bvyt00 205, 2 | 2.68/3.65, 0.77/1.10, 2.07/2.81 | 2.51/3.38, 0.77/1.06, 1.97/2.43 |
| bvyt00 205, 3 (interleaved) | 3.27/4.76, 0.84/1.17, 2.35/3.79 | 3.29/4.86, 0.85/1.19, 2.38/3.81 |
| bvyt00 205, 4 (interleaved) | 3.26/4.69, 0.84/1.16, 2.33/3.76 | 3.33/4.89, 0.86/1.20, 2.40/3.81 |

Fixed minus held is within ±0.05 ms mean on every thread, which is inside the 0.1 ms budget. The fix draws the
splash's own vertices whole: up to 28 more vertices per draw, nothing else. Round 2 at 205 showed +0.17 ms work. Rounds
3 and 4 ran fixed and held interleaved, while the x-left GPU was shared with another program at 5-7%, which raised
both. There the fix came out equal or slightly faster, so I read round 2 as noise. p95 differences follow the
same pattern (+0.03 to +0.11 in rounds 1-2, −0.02 to −0.20 in rounds 3-4).

## Sweep

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/water-looks tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, all 3 exact (same map and update), mean RGB difference 9.221 / 6.896 / 6.68.

## Owner checks

1. **Oasis reflections (bika00).** Remastered look. Stand by the oasis pool and look at the water below the palms.
   The palms' upside-down reflection should now show in the water, as it does in Classic, under the Remastered
   ripples. Press F7 to compare with Classic; it should look the same as before.
2. **Tower of Light falls (bvyt00, map 205).** At 1×, watch the white spray where the falls meet the water. It
   should stay on screen and move smoothly, never vanishing and coming back every other frame. Check both looks
   (F7): Classic flashed as well before.
3. **The Two Fates falls (bvyt10, map 195).** At 2×, watch the splash clouds where the falls drop into the lower
   water. They should stay steady and soft, with no bright/dark flashing. Check at 1× and in Classic too.

## Left for later

- The fix lets the game's whole cross-fade through. R10's falling-water look (the Besaid sheets) doesn't touch
  these Bevelle sprites, so they keep the game's own look in Remastered, now steady.
- `--water-hide-baked` and `--fx-hold-last-only` stay as dev A/B flags.
