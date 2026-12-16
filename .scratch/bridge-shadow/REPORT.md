ready 0d8f99f48

# B474 bridge-shadow: report

Branch `lane/bridge-shadow`, three commits on 58c8923f4:

- e17c84cb6 cut map surfaces cast; overhead caster planner
- 616f5063a draw overhead casters into the shadow map
- 0d8f99f48 caster draws allocate nothing (kept material list)

## Cause (with evidence)

On HEAD, the Oldroad bridge (mihn05, map 116) casts only its struts' shadow. The deck and rails cast nothing.

- HEAD's mihn05 log: `0 map props cast, 12 map parts too big to cast`.
  - `ApplyMapCasters` turns off casting for every room-sized part (over PropSize 45).
  - The bridge deck is in a room-sized part, so it never reaches the shadow map.
- Cut (alpha-tested) map materials had no ShadowCaster pass.
  - These are SrcAlpha/OneMinusSrcAlpha with cut > 0 and ZWrite, which covers the deck planks and the rails.
  - So even a small cut part could not cast.
- The only shadow on the path came from foliage's B401 `DrawPlantShadows` (plant cards).
  - That is the strut shadow seen in the owner's report.
- Before picture: `pics/before0/matrix-s7-01-m116.png` (Remastered). It shows the strut shadow only.

## Rule changed, and why

The class rule is now: opaque or alpha-tested room meshes above the walk mesh cast. Cut surfaces cast clipped by their cut, and are two-sided where the game draws them two-sided.

- **Cut map materials** get the ShadowCaster pass, which clips by the same cut.
  - A whole part still casts only when `HasMapShadowMaterial && IsSolid`.
  - So a part made only of cut cards does not cast whole; foliage keeps casting those.
- **Overhead casters** (`Runtime/Look/Shadows/OverheadCasters.cs`):
  - For each room-sized part, the planner picks its overhead triangles. A triangle is overhead when walk-mesh floor lies at least Clearance 18 below it.
    - The centroid counts.
    - A corner also counts, unless the triangle is steep.
  - Only those triangles are cast, so a whole room shell never darkens itself.
  - The planner runs on a worker. `OverheadCasterView` draws the triangles each frame with `Graphics.RenderMesh` (ShadowsOnly).
  - Guards:
    - Part share over PartMax 0.25 is a ceiling or dome, so it is dropped.
    - Room share over RoomMax 0.5 marks an indoor or roofed room, so nothing is cast there.
    - Sky parts, skinned or blendShape parts, and plant submeshes that foliage already casts are skipped.
- **Classic** is unchanged.
- **Dev flag** `--shadows-no-overhead` (`ShadowSettings.LegacyOverhead`) restores the old rule for A/B tests.

Why this rule: the bug is not one room. Every room whose overhead geometry (bridges, arches, awnings, canopies) sits inside a room-sized part had the same gap. The fix is the shared caster rule, checked by an all-rooms census.

## Census (all rooms, before / after)

Source: `census/run3.txt`, summarised with `tools/after.py census/run3.txt 0.25 0.5`. The count is uncast overhead triangles above the walk mesh.

| | before | after |
|---|---|---|
| uncast overhead triangles | 382,936 | 253,231 |
| rooms with any uncast | 196 | 117 |
| mihn05 uncast | 1,887 | 0 |

- 123 rooms gain casters.
- 68 rooms are roofed (room share > 0.5): nothing is cast there by design, and those triangles stay "uncast".
- Top gainers (triangles):
  - bjyt05 21138
  - ptkl00 19907
  - cdsp07 13824
  - bvyt10 11535
  - bvyt11 11382
  - guad07 10577
  - bvyt05 10169
  - bsil04 9916
- Live planner lines (player on 616f5063a):
  - `mihn05: overhead casters: 5 parts, 1803 triangles cast of 1803 overhead in 25 room-sized parts; room share 0.028; take 0.17 ms, plan 126.2 ms (worker)`
  - `bvyt10: overhead casters: 8 parts, 10387 triangles cast of 11535 overhead in 10 room-sized parts; room share 0.388; take 0.09 ms, plan 44.4 ms (worker)`
  - `bsil00: overhead casters: 0 parts, 0 triangles cast of 13 overhead in 19 room-sized parts; room share 0.000`

## Tests that failed first

**Run on the e17c84cb6 tests before the rule change** (`checks/failfirst.log`, `checks/failfirst.xml`): 56 total, 52 passed, 4 failed.

- Two failed against the old rule:
  - `ACutMapSurfaceHasTheCasterPassButAPartOfCutCardsAloneDoesNotCastWhole`: "a cut map surface casts (clipped by its cut) Expected: True But was: False".
  - `BlendedCutGrassCardsReceiveAndTheirFoliageCopyCasts`: "a cut card has the caster pass Expected: True But was: False".
- Two were fixture arithmetic misses in the new planner tests. I corrected the fixtures to count footprint by 8-unit bbox cells, the same as the census:
  - `ABridgeDeckOverThePathCasts`: 0.0624 vs 0.04-0.06.
  - `ARoomRoofedByManySmallPartsCastsNothingOverhead`: 0.26 vs ≤ 0.25.
- The HairBlend test that pinned the old "cut casts nothing" rule was updated to the new rule.

**GC regression fail-first** (`checks/alloc.sh`). `DrawingTheCastersEachFrameAllocatesNothing` was run with the old `Renderer.sharedMaterials` draw:

- Message: "64 frames of caster draws allocated 4096 bytes, Expected: 0 But was: 4096".
- Result: 1 total / 0 passed / 1 failed.
- It passes with `GetSharedMaterials` into a kept list (0d8f99f48).

## Checks (result lines)

- `tools/unity.sh check`: `STEP OK check` (`checks/alloc-check.log`, on 0d8f99f48).
- Brief filter, `tools/unity.sh test EditMode "Shadow|RoomShadow|Caster|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  - 124 total / 124 passed / 0 failed / 0 skipped (`.scratch/unity-EditMode.0pzbRo5K.xml`, 0d8f99f48).
- Wide filter (brief + OverheadCaster|HairBlend|HairStack|Foliage):
  - 234 / 232 / 0 / 2 skipped (`.scratch/unity-EditMode.crDkfpxx.xml`).
- Sweep `7 15 27` on x-left (616f5063a player; the later commit only changes the draw's material list):
  - Summary: "3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.891 / 9.259".
  - Per save: 7 PASS 9.259; 15 PASS 6.891; 27 PASS 6.68.

## Live pictures (developer save 7, map jump to 116; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bridge-shadow`)

I looked at all four.

- `.scratch/bridge-shadow/pics/before0/matrix-s7-01-m116.png`: HEAD, Remastered. Only the strut shadow is on the path.
- `.scratch/bridge-shadow/pics/after1/matrix-s7-01-m116.png`: lane, Remastered. The deck casts a shadow band across the path with plank gaps, and the rails show at its edge.
- `.scratch/bridge-shadow/pics/before0c/matrix-s7-01-m116.png` and `.scratch/bridge-shadow/pics/after1c/matrix-s7-01-m116.png`: Classic before and after.
  - They are identical apart from noise: 0.045% of pixels differ by more than 8/255.

## Cost (x-left `--exclusive`, field bench, devsave 7, `--bench-warp=MAP,0`, Remastered, shadows high, 20 s windows)

Main is main-thread work minus present waits. Render is the render thread; GPU is GPU frame time. Values are mean / p95 / p99 in ms. "old" is the same player with `--shadows-no-overhead` (= HEAD's rule).

**After the GC fix (0d8f99f48 player):**

| run | main | render | GPU | GC KB/frame |
|---|---|---|---|---|
| old 116 | 3.864 / 4.613 / 5.227 | 1.355 / 1.847 / 2.062 | 3.293 / 3.327 / 3.861 | 0.481 |
| new 116 | 3.985 / 4.779 / 5.386 | 1.334 / 1.834 / 2.041 | 3.307 / 3.413 / 3.956 | 0.430 |
| old 195 | 3.472 / 5.374 / 6.116 | 1.099 / 1.402 / 1.641 | 2.775 / 4.210 / 4.636 | 2.205 |
| new 195 | 3.509 / 5.406 / 5.980 | 1.082 / 1.392 / 1.596 | 2.772 / 4.161 / 4.641 | 2.208 |

GPU during each run (`cost/bench-fix-*.out`):

- old 116: "GPU during the run: others 0.4% on average, 1.2% at most … GPU busy 60% on average"
- new 116: "others 0.5% on average, 1.2% at most … GPU busy 59%"
- old 195: "others 0.4% on average, 1.2% at most … GPU busy 57%"
- new 195: "others 0.5% on average, 1.2% at most … GPU busy 59%"

Mean time between frames, beside the work numbers: 116 old 4.341 vs new 4.409 ms; 195 old 3.887 vs new 3.890 ms.

**Earlier A B A B on 616f5063a (before the GC fix).** `cost.log`, `cost/bench-{old,new}-{116,195}-{1,2}.*`:

- Main: +0.03 to +0.10 ms.
- GPU: within ±0.03 ms.
- Render: flat.
- GC: new was +0.58 / +0.66 KB/frame, which 0d8f99f48 removed.
- Run old-116-1 had another GPU client: "others 3.7% on average, 52.9% at most". Weigh round 2 instead.

**Summary:**

- Main: +0.04 to +0.12 ms on mihn05, +0.04 ms on bvyt10.
- GPU: +0.01 ms on mihn05, flat on bvyt10.
- Render: flat.
- GC: no change.
- The planner (44-126 ms) runs on a worker at room load. The main-thread take is 0.09-0.17 ms once.

## Follow-ups

1. bvyt10 (map 195) live pictures are blocked. From devsave 7, an event holds control on arrival: "stalled after 5 s … leader did not regain control". The planner log line and the bench are the evidence; pictures need a save in Bevelle.
2. The planner takes up to 126 ms (mihn05) on a worker. It does not touch the main thread, but a cache by room would make re-entry free.
3. Footprint is counted by 8-unit bbox cells, the same as the census. A true triangle-area footprint would be more exact for long thin parts.
4. 117 rooms still have uncast overhead triangles. Most are roofed rooms (by design) or ceilings and domes over PartMax. Worth a picture pass on the largest remaining rooms.
5. `Runtime/Look/Shadows/README.md` line 57 is over 120 characters. This predates the lane.
6. The old-116-1 bench had GPU contention from another client. It is noted above, and the later runs are clean.

## Owner-check text

In Remastered with shadows on, go to the Oldroad bridge (Mi'ihen, mihn05).

- The bridge deck and its rails should now cast a shadow onto the path below, with gaps between the planks. Before, only the struts cast.
- Classic should look the same as before.
- Also look at Bevelle (bvyt05/bvyt10/bvyt11), Bikanel (bjyt05) and Djose (ptkl00): they gained the most overhead shadow. Report any shadow that looks wrong, such as a dark patch with nothing above it, or a room going dark.

## Why C#, not Lua

This is engine-side rendering. It covers shadow-map draws (`Graphics.RenderMesh` ShadowsOnly), shader caster passes, mesh snapshots and a worker-thread planner over walk-mesh data. All of it runs every frame in the URP pipeline with zero allocation. The Lua mod API has no access to render passes or meshes, and none is needed for this rule.
