blocked 0ca85ef47

# B585 wedding-train-floor: report

Lane `lane/wedding-train-floor`, Opus (high). Owner report (build 277, hiku19, map 374): "yuna's wedding dress
tail/end does interact with the ground, but it's flickering a lot and clips into the ground a lot."

## Cause

hiku19 is a rebuilt 3D room. The cloth's floor was the walk mesh (WalkMeshFloor → WalkFloor.SetBase), and on the
Airship bridge the walk mesh lies under the drawn floor plating. The train rested on the walk mesh, so it sat under
the plating. Because the plating is uneven, the train showed through it in patches that changed from frame to frame,
and that is the flicker (picture `pics/before-hiku19w-feet-300.jpg`).

Three more faults in the same class made it worse:

- The floor held only in the Verlet substep. A cut, a sleeping chain, a paused (dt 0) tick and the skin pass each
  drew a frame with no floor.
- A link kept the last triangle it had met (the hint) while that triangle was still under it, even when a higher
  floor was under it too.
- A joint resting exactly at the clearance did not carry its link along the floor (OnFloor guard `od <= clear`).

## Fix (the class: every walkable floor, every cloth)

1. Drawn floor: `DrawnFloor` + `FloorTris` grid. The room's opaque upward triangles are published beside the walk
   mesh through `WalkFloor.SetDrawn`. A rebuilt room's own floor wins over it. Switches: `WalkFloor.UseDrawn`, and
   `--no-drawn-floor` (DrawnFloor.Off) for before pictures.
2. Highest first: a link's floor is the highest triangle under it. The hint only breaks ties within 0.01
   (`WalkFloor.HighestFirst`).
3. Every path: `RestOnFloor` runs at the end of every tick (cuts, sleep, paused ticks), and `CollideSkin` takes the
   floor too (`FloorNeed`, capped by the single floor owner below). Switches: `ClothChainDriver.FloorEveryPath`, and
   `--no-rest-floor` / `--no-skin-floor` for diagnosis.
4. OnFloor guard `od < clear*0.5`: a joint resting at the clearance carries its link along the floor.

The floor is still found from the actor root (top = root.y + StepUp 1.5). A link's floor is capped at the height of
the joint it hangs from. FloorClearance = 0.1 × worldScale.

## Tests: red then green

Filter: `Cloth|Hair|WeddingOutfit|Retarget|ModelDetail|WalkModel|Rooms3D|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
`check-test-filter.py` ok: it selects all 3 grown classes (ClothChainRulesTests, ClothSideTests, Rooms3DTests).

Red: the fix code was reverted in the working tree and left uncommitted (`runs/mutate.py`: all 5 pieces). B585's 8
tests (11 cases) were run on x-left: **5 passed, 6 failed** (`logs/mutant.log`, `logs/mutant-results.xml`).

| test | without fix | with fix |
|---|---|---|
| TheHemPastTheLastJointRestsOnTheFloor (edge under floor, ≤ .05) | 0.756 FAIL | −0.051 PASS |
| AHemIsOnTheFloorEveryFrameItIsDrawn (deepest joint, ≤ .02) | 0.688 FAIL | −0.100 PASS |
| AHemRestsOnTheDrawnFloorAboveTheWalkMesh x1 (lowest over plate 1.4, ≥ 1.38) | 0.867 FAIL | 1.500 PASS |
| AHemRestsOnTheDrawnFloorAboveTheWalkMesh x4 | 0.867 FAIL | 1.500 PASS |
| ALinksFloorIsTheHighestUnderItNotTheLastItMet | got 0, want 3 FAIL | PASS |
| TheDrawnFloorStandsBesideTheWalkMeshAndARebuiltRoomsFloorWins | FAIL | PASS |
| ADressHemRestsOnTheWalkFloorAndTrails x1/x4 (B577, walk floor) | PASS | PASS |
| AHemRestsOnTheFloorUnderItNotThePlaneUnderTheFeet x1/x4 (B577) | PASS | PASS |
| TheDrawnFloorIsTheRoomsOpaqueUpwardTriangles (picker, not mutated) | PASS | PASS |

The 5 that still pass without the fix test things that were already right or that the mutation does not touch. The
two every-path tests fail on today's rule and pass with the fix.

Green on b668ee0fc (full filter, x-left): **487 total, 457 passed, 0 failed** (30 skipped; `logs/gate-test.log`).
After merging ffxu-dev (906aa3ac9), `tools/unity.sh check` reports compile ok.

## The flicker after that fix: two floors pulling against each other (single floor owner)

The first after clips (b668ee0fc) still flickered on hiku19: train panels turned up and over from one frame to the
next. Live A/B runs on x-left isolated it (`--no-skin-floor`, `--no-rest-floor`, `--no-drawn-floor`; picture
`pics/hiku19w-diag-296-306-rows-all-noskin-norest-nodrawn.jpg`): with the skin floor off the train lay still. The skin
pass's `FloorNeed` took any floor within StepUp (1.5) above a skin sample. With the drawn floor in, the plating ribs
under the skin between two resting joints lifted whole panels every frame, and the joint rule pulled them back.

Fix (a366aece5): one floor rule for joints and skin. Each pass computes every skin bone's link-tip floor the way the
joint rule finds it (`LinkFloorY`: `FloorUnder` capped at the link pivot's height). A skin sample may only be pushed
up to the highest floor of the links that carry it, plus `SkinStepTolerance` (0.1 × scale). So the skin floor only
pushes where the joints' own floor is, and the two can no longer work against each other. Census switch
`--cloth-floor-trace` logs how far skin samples sit above their joints' floor.

### Red then green: `ATrainLyingOnTheFloorLiesStill` (4a0c2b225)

A 3-panel × 6-link train resting on a floor with ribs (0.4 wide, every 1.2 along z); after frame 120 no joint and no
skin sample may move more than 0.02 a frame, with both floors on. Cases: ribs 0, 0.15, 0.8 high.

| code | ribs 0 | ribs 0.15 | ribs 0.8 | log |
|---|---|---|---|---|
| a366aece5's parent (FloorNeed to StepUp) | 0.009 pass | 0.013 pass | joint 1.7531 FAIL | `logs/still-red-committed.txt` |
| tried first: ceiling at the link pivot | 0.009 pass | 0.013 pass | joint 1.7486 FAIL | `logs/still-red-pivotceiling.txt` |
| single floor owner (kept) | 0.009 pass | 0.009 pass | 0.009 pass | `logs/still4.log` |

The 0.02 limit and the 0.8 case are unchanged: the kept rule passes the worst case, so no census was needed to
narrow the test. The census line still runs for the record (below).

Gate on 4a0c2b225 (x-left, same filter, `logs/gate.out`): **490 total, 460 passed, 0 failed** (30 skipped); x-left
player build succeeded.

## The flicker left after the single floor owner: the cloth has thickness (skin drop)

Exclusive x-left clips at HEAD 4a0c2b225 (`runs/excl.sh`, hiku19 wedding walk, devsave 107, same run back to back):

| run | frames | fps | flicker mean | p95 | p99 | frames > 2 |
|---|---|---|---|---|---|---|
| `ex-on-hiku19w` (all floors) | 557 | 34.6 | 1.966 | 5.111 | 7.014 | 227 |
| `ex-off-hiku19w` (`--no-skin-floor`) | 951 | 59.3 | 0.249 | 0.690 | 1.142 | 1 |

Flicker metric (`runs/flicker.py`): for frames f-1, f, f+1 on the train crop, (d(f-1,f) + d(f,f+1) − d(f-1,f+1)) / 2,
mean |RGB| (0-255). Smooth motion scores near 0; a frame that jumps and comes back scores high. The on-clip still
flipped a whole panel up for one frame and back (update 264, `pics/hiku19w-ex-on-upd263-265.jpg`). The off-clip is
calm only because the train is under the plating again (`pics/hiku19w-ex-off-300-600-900.jpg`): the original fault.
So the skin floor is needed, and it still fought the joint rule.

Cause: the EditMode train's skin lay exactly on the bone lines. Real cloth has thickness: its skin lies off the bone
line, so a panel lying flat has its underside below its joints. The joint rule rested the tips at the clearance; the
skin under them was below the floor; the skin floor turned the links up to lift it; the joint rule laid them down
again. Two rules, two heights, every frame.

Tried first (one height, attempts A-D below, none kept): the skin pass notes, for each link, how far its skin hangs below the line from the link's pivot
through its tip (`NoteSkinDrop`, at most half the link's length; hanging, the offset is sideways and nothing changes).
The joint rule rests that link's tip that much higher (`OnFloor` clearance + `LinkSkinDrop`). Both rules want the same
height, so the skin floor has nothing left to push on a lying train.

### Red then green: `ATrainLyingOnTheFloorLiesStill`, cloth thickness cases

The test gained a `thick` parameter: each skin sample on both faces of the panel (±0.3 in z in the bind pose). Limit
unchanged (0.02 a frame for every joint and skin sample after frame 120).

Worst joint step a frame (limit 0.02), both floors on, `ClothChainRulesTests|ClothSideTests` on x-left (55 tests):

| code | ribs 0 | ribs 0.15 | ribs 0.8 | ribs 0 thick 0.3 | ribs 0.8 thick 0.3 | suite | log |
|---|---|---|---|---|---|---|---|
| committed 4a0c2b225 (single owner) | 0.009 | 0.009 | 0.009 | **0.1407 FAIL** | **1.0676 FAIL** | 3/5 cases | `logs/still-thick-red.*` |
| A: skin drop, blended point | 0.0000 | 0.0000 | **0.1069 FAIL** | 0.0000 | **1.7003 FAIL** | 53/55 | `logs/still-thick-green.*` |
| B: skin drop, each bone's rigid copy | **0.1921 FAIL** | **0.2330 FAIL** | **0.6499 FAIL** | **0.2147 FAIL** | **1.0367 FAIL** | 50/55 | `logs/still-thick-green2.*` |
| C: joints hold, skin floor steps aside | 0.0023 | 0.0023 | **0.5922 FAIL** | **0.0779 FAIL** | **0.6926 FAIL** | 52/55 | `logs/still-held.*` |
| D: skin drop, held max, slow fall | 0.0008 | 0.0025 | **1.3160 FAIL** | 0.0000 | **1.0807 FAIL** | 53/55 | `logs/still-drophold.*` |

No kept rule passes every case. A and D settle the real fault (a thick train lying on a flat or lightly ribbed
floor: 0.1407 → 0.0000) but feed the pose back into the rest height over tall ribs. C is the lead's "skin floor only
where the drawn floor isn't already holding the vertex"; it fails the tall ribs because the joint rule alone moves
0.59 there (the joint-only row of every run: rest True skinFloor False 0.5922), so it can't settle that case
whichever way the skin floor goes.

Live clip for C (built from the working tree, exclusive, `logs/excl-c.out`): `ex-c-hiku19w` 444 frames at 27.6 fps,
flicker mean 2.020, p95 5.951, p99 7.433, 174 frames > 2. The committed rule scored 1.966 at 34.6 fps. Not kept. The
fps differ, so the two scores can't be compared closely (see follow-ups).

## One rule (kept, 0ca85ef47): thickness fixed from the bind pose, footprint floor, skin floor only reports

The lead's steer, built as written:

1. Thickness per joint, measured once (`ClothSkinLegs.MeasureSkinRadii`). For each cloth joint, the skin vertices
   it owns (weight ≥ 0.5) are taken in bind space around the line to its child. A 2×2 covariance across that line
   gives the panel's thin axis. The joint's radius `ChainState.SkinR` is the largest offset along the thin axis,
   capped at half the link length. The last joint also gets `SkinReach`, how far its skin runs past the joint along
   the line (capped at the last link's length). Nothing is fed back from the pose, so the rest height can't chase
   itself.
2. The joint floor is the floor plus that radius (`OnFloorCapsule`: clearance = FloorClearance + max radius of the
   link's two joints). The floor is the highest floor under the joint's footprint (`FootprintAbove`): the link
   midpoint and the tip ± r along and across the link. r is never less than `FootprintMin` 0.2 × scale (2 ×
   clearance), because a footprint as thin as the radius rocked on the 0.15 ribs (0.32). The last link carries
   the hem past the last joint as a capsule `SkinReach` longer, so the hem isn't left hanging under the floor.
   The joint-under-floor guard still uses the plain clearance (`od < clearance*0.5`). Using clearance + radius sank
   the train 1.99 under a flat floor.
3. The skin floor never turns links (`ClothSkinLegs.SkinFloorTurns = false`). It counts skin samples more than 0.02
   × scale under the floor (`LastSkinUnderFloor`). `ATrainLyingOnTheFloorLiesStill` reports that count as `Under`
   and doesn't assert on it.

### Results (`ClothChainRulesTests|ClothSideTests` on x-left, 55 tests, limit 0.02 unchanged)

Worst joint step a frame after frame 120, both rest and skin floor on:

| variant | ribs 0 | ribs 0.15 | ribs 0.8 | ribs 0 thick 0.3 | ribs 0.8 thick 0.3 | suite | log |
|---|---|---|---|---|---|---|---|
| committed 4a0c2b225 | 0.009 | 0.009 | 0.009 | **0.1407 FAIL** | **1.0676 FAIL** | — | `logs/still-thick-red.*` |
| radius, as worded (midpoint + r, no reach) | 0 | **0.3046 FAIL** | 0 | 0 | 0 | 53/55 + hem 0.756 FAIL | `logs/still-radius.log` |
| + last-link reach, no footprint minimum | 0 | **0.3200 FAIL** | 0 | 0 | 0 | 54/55 | `logs/still-radius-final2.*` |
| **kept: + footprint ≥ 0.2 × scale** | **0** | **0** | **0** | **0** | **0** | **54/55** | `logs/still-radius-final3.*` |

Every still-train case passes, including both 0.8 rib cases, and the skin step passes too (≤ 0.02). One older test
fails: `ClothSideTests.AHemIsOnTheFloorEveryFrameItIsDrawn`, deepest joint **0.332** under the floor (limit 0.02;
0.661 → 0.332 over 123 drawn frames, joint 6). It is joint 6 at the edge of the raised plate. The 0.2 footprint
there reaches the plate top while the tip is still over the low floor, and the guard lets a joint whose own point
is under the plate edge stay. Before this rule the skin floor lifted it. Skin-under-floor counts (report only) for
the five cases: 12 / 7 / 6 / 8 / 4 samples.

So the lane is **blocked**: the still-train cases are settled, the every-frame hem test at a plate edge regressed, and the
live flicker score barely moved (below).
I didn't loosen the 0.02 limit or the test. The lead said not to spend more rounds on it.

### Rib-height census (does a 0.8 rise happen in game?)

`--cloth-floor-trace` on the kept player, the hiku19 wedding walk (devsave 107, --mods; `runs/census2.sh`,
`logs/census2-hiku19.player.log`). For each joint test it logs how far the footprint's highest floor rises over the
floor under the tip:

| rise (× scale) | < 0.02 | < 0.05 | < 0.1 | < 0.2 | < 0.4 | < 0.8 | ≥ 0.8 |
|---|---|---|---|---|---|---|---|
| joint tests (of 182686) | 171350 | 1029 | 2135 | 4764 | 3185 | 0 | 223 (0.12%) |

Max rise 1.789. So rises of 0.8 and more do occur in game: rarely (0.12%), and with nothing between 0.4 and 0.8.
That suggests real steps (plate edges, the bridge lip), not ribs. The 0.8 cases matter, and they are the same
plate-edge shape as the one failing test. The first census (`runs/census.sh`) logged nothing: `--yuna-outfit` isn't a
real flag, so no cloth ran. census2 uses `--mods`.

### Live clip on the kept rule

Exclusive x-left clip on the kept player (`runs/excl-k.sh`, same walk as above, `logs/excl-k.out`):

| run | frames | fps | flicker mean | p95 | p99 | frames > 2 |
|---|---|---|---|---|---|---|
| `ex-on-hiku19w` (4a0c2b225) | 557 | 34.6 | 1.966 | 5.111 | 7.014 | 227 |
| `ex-c-hiku19w` (C) | 444 | 27.6 | 2.020 | 5.951 | 7.433 | 174 |
| **`ex-k-hiku19w` (kept, 0ca85ef47)** | 570 | 35.4 | 1.901 | 4.765 | 6.608 | 239 |

At almost the same fps as the committed run, the kept rule lowers p95 and p99 a little, but the mean is about the same
and more frames score over 2. The in-game flicker is **not settled** by this rule. The EditMode still-train cases
pass, so whatever still flickers in game is something they don't model: plate edges (the failing test and the ≥ 0.8
census rises point there), the walk itself, or the per-frame score counting real motion. I didn't take a frame sheet
of the kept clip because the lane stops here; the clip frames are in `clips/ex-k-hiku19w/` (worst 180, 239, 284).

## Decisions (with reasons)

- **Kept final3 (footprint minimum 0.2) over final2.** final3 passes all five still-train cases. final2 rocks at
  0.32 on 0.15 ribs, which is the shape of the owner's flicker. final3's one failure is a plate-edge sink, not a
  flicker.
- **FootprintMin = 0.2 × scale (2 × clearance).** A footprint as thin as the measured radius rocked on 0.15 ribs. At
  2 × clearance, one rib is always under the footprint.
- **Skin floor reports only.** This is step 3 of the lead's steer. Two floors on one link fought in every attempt
  (A-D). The count stays in the test so a regression shows.
- **Joint-under-floor guard on the plain clearance.** With clearance + radius, a resting train counted itself
  "under the floor" and sank 1.99.
- **Last-link reach is gated on FloorEveryPath**, like the radius. Without the gate, the "without fix" half of the hem
  test broke.
- **Limit unchanged at 0.02, no test narrowed.** Per the lead.
- **Cost, B577 maca01 frames 314-315 and the 7 15 27 sweep are not run.** The lane is blocked, and the lead said
  "send blocked with the table; don't spend more rounds". The cost of the kept rule is up to 5 extra `FloorUnder`
  calls per joint test, plus a one-off bind-pose pass at chain setup. Measure it once the plate-edge case is settled.
- **Opus review not run here.** The lead starts it.

## Pictures

Every picture is in `.scratch/wedding-train-floor/pics/` (lane scratch, not tracked; nothing of the game is in the repo):
- `pics/after-hiku19w-feet-300.jpg`
- `pics/after-hiku19w-feet-600.jpg`
- `pics/b577-maca01-0314-full.jpg`
- `pics/b577-maca01-310-319-train.jpg`
- `pics/b577-maca01-311-318-yuna.jpg`
- `pics/b577-maca01-312-317.jpg`
- `pics/b577-maca01-overview.jpg`
- `pics/before-hiku19w-feet-300.jpg`
- `pics/before-hiku19w-feet-600.jpg`
- `pics/before-hiku19w-feet-880.jpg`
- `pics/before-hiku19w-sheet.jpg`
- `pics/before-maca01-sheet.jpg`
- `pics/hiku19-feet-300-305-before-top-after-bottom.jpg`
- `pics/hiku19w-ceil-296-306-rows-all-ceil-nodrawn.jpg`
- `pics/hiku19w-diag-296-306-rows-all-noskin-norest-nodrawn.jpg`
- `pics/hiku19w-ex-off-300-600-900.jpg`
- `pics/hiku19w-ex-on-upd263-265.jpg`
- `pics/hiku19w-train-300-305-before-top-after-bottom.jpg`
- `pics/hiku19w-upd300-320-before-top-after-bottom.jpg`
- `pics/hiku19w-upd325-345-rows-b668-singlefloor.jpg`
- `pics/maca01-310-319-rows-before-singlefloor.jpg`
- `pics/owner-shot-crop.jpg`
- `pics/owner-shot-small.jpg`
- `pics/owner-shot-zoom.png`
- `pics/probe-107-feet-0200.jpg`

## Follow-ups

1. Plate edge: `AHemIsOnTheFloorEveryFrameItIsDrawn` at 0.332. Possible routes:
   - Let the guard compare against the footprint floor, not the tip's.
   - Or shrink the footprint across a step taller than the clearance.
   Either route must keep the 0.15-rib case at 0.
2. The walk selftest reports "travelled 0.0 units" in every run, including runs from before this lane. Its selftest
   FAIL comes from that and was there before B585.
3. The flicker score rises when fps drops. Compare clips only at matching fps, or score per simulated update
   instead of per drawn frame.
4. Cost (`pose/actors_total`, paired runs), B577 maca01 314-315 and the sweep, once 1 is done.

## Commits

- c0c64d604 test: the thick-train cases and the skin-under-floor count.
- 0ca85ef47 fix: the one rule (kept).
- Earlier: b668ee0fc, a366aece5, 4a0c2b225 (above).

