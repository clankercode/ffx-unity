land with follow-ups
reviewed head 5ed0d409b (report bd3c8d13d; merged ffxu-dev c13bd40bf; review commits 09a2ce92b, 3c20696e9)

# B507 x2-yuna: Opus-high review

The four FFX-2 Gunner Yuna faults are fixed: the crown lump, the skirt through the left leg, the rope through the right leg, and the tail snapping sides in idle. The skull rule and the skin pass are general: they run for every swapped model, not only x2_c001.

I found one real fault in the new skin pass: it swung whole chains on FFX models. It is fixed below. One FFX regression is left as a follow-up: Lulu's walk depth (c006). The ratchet holds it.

## Findings

1. **Fixed: the skin pass swung chains whose skin sits at the chain's pivot.**
   - Where: `Runtime/Animation/ClothSkinLegs.cs:263-265` at head.
   - Auron (c003) on Tidus's walk has a zero-length first link.
     - Skin weighted to that link sits at its pivot.
     - Pushing that skin out of a thigh turned the link up to 60° per frame and carried the whole coat tail with it.
     - Result: 62 flips a minute, and the tip jumped from 0.15 to 1.58 per frame.
   - The fix (`3c20696e9`) adds `Levered`.
     - A link pushes only skin that is at least `SkinMinLever` (0.2) of its reach (pivot to chain tip) away from its pivot.
     - Skin near the pivot cannot be moved by turning that link, so it is skipped.
   - The test is `09a2ce92b`: `ClothChainRulesTests.SkinNearAChainsPivotDoesNotSwingTheWholeChain`.
     - It swings a thigh ±35° for 240 frames, with skin at the pivot of a chain hanging beside the leg.
     - Before the fix: the tip strays 4.803 (reach 4.8) with 470 link turns, so the test FAILS.
     - After the fix: 0.000 and 0 turns, so it PASSES.
2. **Census gap, fixed in `09a2ce92b`.**
   - The census measured only the models' own motions, while the walk-model (B483/B514) runs FFX party models on Tidus's walk.
   - I added the pairs c002, c003, c006 and c007 on c001 (`Tests/EditMode/ClothChainCensusTests.cs`), so the skin pass is now measured on every party model that walks.
3. **Follow-up (not fixed): Lulu (c006) regresses on Tidus's walk.**
   - Without the skin pass her walk depth is 0.665; with it, 0.938, and the tip jump goes 0.564 → 1.9.
   - Cause: belt skin that has passed the shin's axis is pushed out through the near side.
   - It is held by a c006 WalkDepthLimit of 0.96 (`ClothChainCensusTests.cs:524`).
   - Likely fix: push along the side the sample came from (the last frame's side) rather than the nearest surface.
4. **Skull rule (`ClothChains.cs:729` DropSkullLinks, 1.2 skull radii) is general and does not freeze hanging hair.** Crown error:

   | Model | Before | After |
   |---|---|---|
   | x2_c001 | 0.291 | 0.017 |
   | x2_c201 | 0.906 | 0.022 |
   | x2_c026 | 2.056 | 0.009 |
   | x2_c202 | 2.010 | 0.003 |
   | c006 | 0.564 | 0.002 |

   - c002 has 0 chains, so the B305 braid is unaffected.
   - The c121 wedding crown is 0.013.
   - Follow-ups:
     - c007 drops its braid joints 80-83, so the Hair.0.1 strand loses some swing.
     - x2_c026's ponytail keeps the rigid 97→98 segment.
5. **Unmapped-run rule.** No real cloth is dropped on the census models. Chain counts are unchanged except where the skull rule applies; c006 has 8 and c007 has 5.
6. **WalkDepthLimit ratchet is honest.** Each limit sits just above the measured value after the change, and the old values were well above it:

   | Model | Limit | Measured after | Before |
   |---|---|---|---|
   | x2_c201 | 0.60 | 0.548 | ≈0.93 |
   | x2_c026 | 0.50 | 0.447 | ≈0.94 |
   | x2_c202 | 0.60 | 0.547 | ≈0.93 |
   | c006 (added by this review) | 0.96 | 0.938 | 0.665 (finding 3) |

7. **Guards and skips (read in code).**
   - `SetSkinSamples` returns early on a missing leg bone, a leg radius ≤ 0, or no weights, and caps samples at 768 (`MaxSkinSamples`).
   - `LegNeed` returns early when r ≤ 0 or dist < 1e-5.
   - A NaN skin point makes `dl > PushLen` false, so it never pushes. There is no explicit guard, but it is safe; see follow-ups.
   - The pass runs only when `stepDt > 1e-6`. The cloth tick gives dt = 0 when paused, on the Esc menu, on frozen frames, on cuts, and on gaps ≥ 0.25 s.
   - Culled actors (`!Root.activeInHierarchy`, B35/B218) are skipped, and Classic has no chains.
   - The 60° cap is per pass, but with the lever rule no link reached it in the live clips or the census (0 flips everywhere).
8. **Reset and state.**
   - `Reset()` clears `Initialized` and `LastMaxAngleDeg`.
   - Returning an actor to the pool calls `ClothChains?.Reset()` (StateView3D:3207).
   - The driver is dropped or rebuilt per model on room load, battle swap, F7, costume swap (B482/B483) and walk↔battle (StateView3D 937/947/997/1004/1148).
   - The skin samples belong to the driver, so nothing carries over.

## Checks

- `git merge ffxu-dev` and `tools/unity.sh check`: ok.
- `check-test-filter.py`, then EditMode with the prompt's filter: 299 tests, 275 pass, 0 fail, 24 skip (exit 0).
- Census with `FFXU_HD_CENSUS_DIR`: PASS (exit 0).
  - x2_c001: crown 0.017, walk depth 0.211
  - x2_c201: 0.022 / 0.548
  - x2_c026: 0.009 / 0.447
  - x2_c202: 0.003 / 0.547
  - c121: 0.013 / 0.146
  - c003: walk 0.012, idle 0.003
  - c006: 0.002 / 0.938
  - c007: walk 0
  - 0 flips everywhere.
- Fail-before: the new test FAILS at head (4.803, exit 8 run) and PASSES with the fix.
- Live run, x-boss hidden, devsave 57 with x2_c001 as leader, 60 fps clips. All PASS with 0 exceptions:
  - idle front, 600 frames: crown smooth, no lump.
  - idle from behind, 900 frames at ×2: the tail stays centred in all frames sampled; no side snap.
  - walk side and walk behind, 600 frames each: skirt and rope trail behind the legs; no leg showing through.
  - x2_c026 Rikku walk.
  - Wedding (devsave 105). The body shot is hidden by the save-sphere effect, but the walk-model wedding picture shows the dress whole.
  - Walk-model (devsave 7): Auron, Yuna, wedding Yuna and X-2 Rikku in all three looks, plus mod-off.
- Sweep 7 15 27 on x-left: 3/3 PASS, exact map/update matches, worst mean RGB difference 9.263/255.

## Cost (x-left, exclusive, devsave 57, x2_c001 leader, mcyt02)

| Measure (mean/p95 ms) | Before the lane | With the lane + review fix |
|---|---|---|
| main-thread work minus present wait | 3.540/4.702 | 3.579/4.771 (+0.04) |
| render thread | 0.934/1.182 | 0.943/1.179 |
| GPU | 2.709/3.959 | 2.735/3.990 |
| time between frames (beside it) | 3.860 | 3.907 |

- GC is 0.510 → 0.511 KB/frame, so the skin pass allocates nothing per frame.
- The skin pass is O(samples × 4 legs × 4 passes), with samples ≤ 768 per character. ×1/×2/×4 only change how often it runs, which is once per cloth step.
- The cost is the lane's report figure plus the lever check, which is one sqrMagnitude per candidate push.

## Follow-ups

1. Lulu (c006) on Tidus's walk: walk depth 0.665 → 0.938. Push skin out the side it came from; then lower the c006 ratchet back to about 0.70.
2. c007 braid joints 80-83 are dropped by the skull rule, so the Hair.0.1 strand swings less. Keep joints below the skull's lower half.
3. x2_c026's ponytail: the 97→98 segment stays rigid.
4. No Tick allocation test covers the skin pass. Add one to `AllocationWindowsRuleTests` or the cloth tests.
5. Add an explicit NaN guard on the skin points. It is safe today only because the comparison fails on NaN.
6. The lane census once Failed(Child) from RealDataIsolation while the owner's player changed ffx_000. This is environmental and not a code fault.

## Owner check

B507 FFX-2 Yuna (Gunner): walk Yuna in any room with the FFX-2 model on.

- Her crown is smooth, with no lump.
- Her skirt and rope stay outside her legs when walking, seen from the side and from behind.
- Standing still, the hair tail hangs centred and never jumps to the other shoulder.
- Also walk Auron and Lulu with the walk-model mod:
  - Auron's coat tail should not flick.
  - Lulu's belts may still poke a little on Tidus's walk (known follow-up).

## Implementer quality

- Good: the class-level rules (skull radius, unmapped runs, skin pass) fix all four faults across FFX-2 models, with census numbers and honest ratchets.
- Missed: the walk-model pairs. The skin pass was never measured on FFX party models on Tidus's walk, which hid the Auron coat flips and the Lulu regression.
- Cost and allocation evidence were good.
