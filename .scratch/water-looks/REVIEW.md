land with follow-ups
reviewed head 8310cfdfd

# B296 water-looks: independent review (Opus, high)

Reviewed `lane/water-looks` from the implementer's `eb6349768` through `24cdddc2d`. I then merged `ffxu-dev`
(5efa84b95) as `8310cfdfd`. The merge was clean and touched no effect or water file. I found no code bugs, so there
are **no fix commits**. The follow-ups are about wording and a pre-existing self-test limit.

## Findings

### 1. `GrowthHold.PairedQuads` (shared by every effect)

- **It can't match a non-cross-fade, and it can't draw both halves where the game draws one.**
  - The rule runs only on a growth that would otherwise be held (`visible < vertices`).
  - It needs every new quad to repeat a neighbour quad: all 4 corners within 2% of the quad's size, and exactly
    equal colours.
  - B248's stale tail slots hold leftover memory, so their colours never equal a live neighbour's. In the azit03
    dump, update 203 shows exactly that kind of stale tail: colours like `-15.775,169.739,…` and zero rows. It
    fails the colour test.
  - Mutation: I commented out the colour check (`colours[a + k] != colours[b + k]`). Two tests then fail:
    `ASplashCrossFadingQuadByQuadIsNotHeld` ("on their neighbours, other colours: held") and
    `PairedQuadsNeedFourPointsOnANeighbour` ("one colour not its neighbour's"). The run was 30 tests, 28 passed,
    2 failed. I restored the file afterwards, and the diff is clean.
- **Offline census over other effect kinds.** I replayed the rule (`review/pair_census.py`) over B271's mcyt06
  summon dumps: 12 runs, 4682 growths, 2271 with every vertex dumped.
  - The rule draws 1630 growths whole. All of them are on two textures: 15456 (Shiva's cold air, 1559) and 14752
    (an Anima sprite, 71).
  - **All 1630 also match B271's overlap shape**, so 0 are outside B271's class.
  - All but 5 carry the next flipbook cell's UVs, which marks them as cross-fades.
  - 629 of them were held by the dump's build only because B271's "recent drawn-whole high" condition failed.
  - So B296 extends B271's cross-fade release to the first appearance of each size. It adds no stale-slot release.
- **Live non-water effect room: azit03, the 24 smoky fires (devsave 66), Remastered and Classic clips.**
  - 58 effect ids were traced for 90 updates. With the rule, 1 draw was drawn whole by it. Held, 0 were.
  - The one release, `azit03-fp16` at update 205, was confirmed with `--falling-water-probe-dump`. All 7 quads were
    freshly written at the same spot, with real UVs and colours. The new 7th quad is an exact copy of the 6th, and the
    game's own index count (42) draws all 7. So it matches what the game draws, not a stale slot.
  - The other 31 holds of fp16 (24 → 28 with a stale tail) stay held.
- **bvyt00 (205), both looks, `bvyt00-*` ids, 40 updates.**
  - With the rule, the splash ids fp2, fp10, fp11 and fp12 hold 1 draw each, and fp14 holds 0 (246 drawn whole).
  - Held (`--fx-hold-last-only`), they hold 19 each and fp14 holds 840. That matches the lane's census.
  - My 640×360 clips are too far out to judge the splash by eye. The lane's close-up
    (`pics/zoom-205-foot-before-top-after-bottom.jpg`) shows the spray dropping out every other update before the
    fix and steady after it.
- **Cost.** An effect without growth pays only `LastPaired = false` plus the existing size check. Per update, `Apply`
  adds one `List<int>.Clear()` and an `Add` only for released draws; the list is pre-sized to 16. `PairedQuads` runs
  only on held growths and returns at the first unmatched quad. The lane's interleaved bench shows ±0.05 ms. I did
  not re-bench.
- **Docs wording (follow-up a).** The scratch `REPORT.md` says "the rule reaches only the two rooms in the owner's
  reports". It also reaches mcyt06 summon effects (Shiva, Anima) and azit03-fp16, all of them B271-shape
  cross-fades. The committed Effects README makes no such claim, so nothing in git is wrong.

### 2. Baked reflection kept: no doubled or offset copy

- **Shader.** In `Water.hlsl` mode 0 the planar mirror and the scene below are complementary weights,
  `P = R·mirror + (1−R)·P`, so they never add.
- **Mirror camera.** It uses an oblique near plane at the water, so it never draws the under-water baked copy. The
  only way to double would be a real object that the mirror sees and that also has a baked copy. Then the copy would
  show at weight (1−R) under the mirror's R. The lane's cause analysis explains why bika00 isn't such a case: a steep
  view, F0 at about 4%, and the ledge between.
- **Live, Remastered, kept vs `--water-hide-baked`, same view:**

  | Room | Kept | Hidden |
  | --- | --- | --- |
  | bika00 | 2 parts, 0 hidden, PASS | 2 parts, 2 hidden, PASS |
  | znkd10 | 4 parts, 0 hidden, PASS | 4 parts, 4 hidden, PASS |
  | klyt00 | 2 parts, 0 hidden, PASS | 2 parts, 2 hidden, PASS |

- **Pictures.** In bika00 `reflections-planar-high`, kept shows one palm reflection where Classic has it, with no
  second, offset copy. Hidden shows none, which is the bug. znkd10 kept shows one copy of the boat and lights.
- **Rooms without baked parts.** ptkl02, lchb05 and bsil05 have 0 parts (lane census), so nothing changes there.
- **Classic.** `WaterRuntime` touches baked parts only when `planar` is true. bika00 Classic passed.

### 3. znkd07 and bvyt10 warp timeouts: pre-existing, not this lane's

- Same command on build 164 (ffxu-dev 28b3f0f7, no B296): `--selftest-water --water-warp=...`.
  - znkd07 (devsave 8, x-boss): "warp to znkd07: timed out".
  - bvyt10 (devsave 102, x-left): "warp to bvyt10: timed out" after "map 195 … The Two Fates".
- Cause: `WaterSelfTest.Warp` waits for `FallingWaterPlace.Settled`, which wants `PlayerControl` unless the
  falling-water warp flag (`_jumped`) is set. These rooms open in a cutscene, so control never arrives.
- B296's `--falling-water-warp` path already settles on "room shown"; the water self-test doesn't use it (follow-up b).

### 4. Tests and mutation

- The colour mutation above fails both of the new GrowthHold tests that depend on it.
- The REPORT's table covers the other two mutations: `PairedQuads` call → 60 vs 32; `LastPaired` → False.
- `WaterRulesTests.BakedReflectionStaysDrawnUnderThePlanarMirror` pins the rule.
  `WaterRuntimeHidesTheBakedReflectionOnlyByTheRule` pins that `WaterRuntime` calls only the rule. Both are read
  and they pass.

## Fixes

None. No code defect was found that needed one.

## Checks (reviewer-run)

- Native build and install, at 24cdddc2d and again at 8310cfdfd: OK.
- `tools/unity.sh check`: "FFXU compile ok", at both heads.
- `tools/unity.sh test EditMode "Water|FallingWater|GrowthHold|Effect|FxCapture|Fire|PyreSmoke"`: 328 total,
  324 passed, 0 failed, 4 skipped, at both heads.
- Player build linux64 at 8310cfdfd: Succeeded (0 errors), synced to x-left.
- Live (player 24cdddc2d, hidden on x-left), all self-tests PASS, logs clean:
  - bika00, znkd10, klyt00 kept and hidden;
  - bika00 Classic;
  - bvyt00 fixed and held, both looks, 3 s clips;
  - azit03 fixed and held, both looks;
  - azit03-fp16 dump.
- Sweep `7 15 27`:
  - player 24cdddc2d: 3/3 PASS, 3 exact (map and update), mean 9.257 / 6.895 / 6.681;
  - player 8310cfdfd: 3/3 PASS, 3 exact, mean 9.259 / 6.893 / 6.681; bika00 kept water self-test PASS again
    (2 parts, 0 hidden).
- Baseline (build 164): the znkd07 and bvyt10 water warps both time out, as above.

## Cost

Unchanged from the lane's measure. The new work runs only on held growths, and fixed vs held is within ±0.05 ms on
main, render and GPU. Nothing new runs per frame for effects that don't grow.

## Follow-ups

a. REPORT wording: the pair rule also reaches B271-class summon cross-fades (mcyt06 Shiva 15456, Anima 14752) and
   azit03-fp16. Note it in the BACKLOG entry, not in the docs.
b. `WaterSelfTest.Warp` should settle on "room shown" after a jump, as `--falling-water-warp` does, so that znkd07
   and bvyt10 can be reached. This is pre-existing on ffxu-dev.
c. Optional: a live owner look at a Shiva/Anima summon in both looks. These effects now draw whole on their first
   size step, where before they were held for one update.

## Owner check text

1. **Oasis reflections (bika00), Remastered.** Look at the pool under the palms. The palms' upside-down reflection
   shows in the water, once, with no second, shifted copy. F7 to Classic: it looks as before.
2. **Bevelle falls (bvyt00 map 205 at 1×, bvyt10 map 195 at 2×), both looks.** The white spray where the falls meet
   the water stays on screen and moves smoothly, with no flashing every other frame.
3. **Summons (any Shiva or Anima), both looks.** The effects look as before, with no stray or stretched triangles.
