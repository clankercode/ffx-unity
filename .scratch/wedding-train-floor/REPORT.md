ready 8842968f8

# B585 wedding-train-floor: round 3b (owner hiku19 notes, wings, rest carry)

Lead's order for round 3: merge ffxu-dev, re-take the pairs, the owner's two notes (the tail on the floor, the wings at
rest) at x1 and x2, then the deck bounce and the u502 wedge. Items 1 and 2 are done. The deck bounce and u502 are
named follow-ups below.

## Commits this round

1. **f88755ef9.** Merge of ffxu-dev.
2. **b0fc9af68.** Two cloth changes:
   - **Wings (SmoothRestPush).** The feather chains (`Cloth.0`, `Cloth.0.1`) were thrown each time the body's
     rest push shrank in one tick. A push that grows is still taken whole, so nothing goes into the body. A
     push that shrinks is now let go over τ = 0.06 s. The old behaviour is `--cloth-spray-push-old`, and the
     time is `--cloth-spray-push-tau`.
   - **Rest carry (RestOnFloor).** When the floor pass lifts a tip, the joints after it now rise with the lift.
     Before, they swung up as a lever. The old behaviour is `--cloth-rest-carry-old`.
3. **8842968f8.** Tests:
   - New live guard `ALiftedTipDoesNotThrowTheJointsAfterIt` at 0.07 and 0.09. It is not ignored.
   - The 0.05 deck case stays `[Ignore]`, with the new numbers in its reason.

## Owner note 1: the tail lies on the drawn floor and drags

- **The old pairs never walked.** The pb/pa and pa2 clips of rounds 1-2, and the ffxu-dev base player
  (39e8e6428), all show `travelled 0.0`, because they predate the B588 stick fix. Their "u502" is a standing
  frame.
- **pa3 (lane player, merged head) is the first real walking clip.** At x1 and x2 the train lies on the plating
  and drags behind her: wa1/wa2 and pa3 sheets `r3/look/pa3-walk.jpg`, `pa3-f26-40.jpg`.
- **x2 tail on the lane player (wn2)**: lies on the plating at f0/f580, drags behind her at f40/f620, no plate through it (`r3/look/wn2-tail.jpg`).
- **po3 is the walking "before".** It is the same player with all four lane fixes switched off
  (`--cloth-parent-guard-old --cloth-rest-carry-old --cloth-spray-push-old --no-cloth-draw-lift`).
  - Both clips walk (`travelled` > 0).
  - Same updates, side by side (`r3/look/po3-pa3.jpg`): at u494-495 the old train is flung up off the deck in a wide
    flare, with her boot showing through it. On the lane it lies on the plating and trails behind her.
  - Whole-clip flicker is about the same (po3 mean 2.04, p99 7.81, max 10.10; pa3 2.05 / 7.90 / 8.48). On a walk the
    moving camera dominates this measure. The two worst po3 updates are u494-495, the flare above.

## Owner note 2: the back wings twitch at rest

Jump trace of the feather chains (`--cloth-jump-trace=0.03`) on the lane player, old push (wo) against new (wn).
The same run has a stand, a walk, then a stand again.

| run | window | ticks over 0.1 | over 0.2 | max |
|---|---|---|---|---|
| x1 old (wo1) | standing, before the walk | 20 | 11 | 0.497 |
| x1 new (wn1) | standing, before the walk | 2 | 0 | 0.139 |
| x2 old (wo2) | standing, before the walk | 23 | 14 | 0.536 |
| x2 old (wo2) | standing, after the walk | 16 | 8 | 0.555 |
| x2 new (wn2) | standing, before the walk | 4 | 1 | 0.226 |
| x2 new (wn2) | standing, after the walk | 6 | 1 | 0.238 |

- Walking is unchanged by design. x1 over 0.2: 15 (wo1) against 25 (wn1), with a max of 1.31 against 1.28. The
  wings swing with her steps.
- x2 walking, f320-450: over 0.2 is 79 (wo2) against 58 (wn2), max 1.08 against 1.29.
- Stills: `r3/look/wing-x1-old-new.jpg`. A twitch is a one-tick kick, so the table is the evidence, not the
  stills.

## Deck bounce (follow-up, named)

- `ATrainOnDeckPlatingOverADropDoesNotJump`, `LastBack` at 0.04 / 0.07 / 0.09:
  - before the carry: 0.071 / 0.125 / 0.160;
  - with the carry: **0.066 / 0.055 / 0.090**.
  - Still over 0.05, so the test stays `[Ignore]` with these numbers in its reason.
- One more try was made: the next link aimed back at the joint it reached. It gave 0.066 / 0.035 / 0.090 and was
  not kept. The 0.04 case reads the same with the old parent guard, so its bounce comes from somewhere else.
- **Live guard for the carry.** `ALiftedTipDoesNotThrowTheJointsAfterIt`, plates 0.07 and 0.09:
  - Passes when `LastBack` ≤ 0.10 with the carry, and when it is > 0.10 under `--cloth-rest-carry-old`.
  - Measured (x-left): plates 0.07: old lever 0.1249 -> carry 0.0549; plates 0.09: 0.1607 -> 0.0897. Deepest skin
    stays above the plating.
  - 0.04 is left out, since the old 0.071 would pass at 0.10.

## u502 wedge (follow-up, named)

- On the walking pair, at u502 (`r3/look/po3-pa3.jpg`, bottom row), a detached light piece of the lane train shows at
  the lower left beside the console, apart from the rest of the train. The round-2 wedge was at the same spot.
- Cause not traced in this round. Kept as a named follow-up.

## Cost

Bench: hiku19, wedding Yuna, x-left `--exclusive`, ABAB, 2 rounds (`r3/bench.sh r3b 2`). The lane player is built
from b0fc9af68; 8842968f8 adds only tests. Each lane run shows "wedding cloth seen".

| run | frames | cloth `probe/pose/cloth` | main thread (work) | render | GPU mean | GC KB/frame |
|---|---|---|---|---|---|---|
| ffxu-dev base 1 | 1190 | 2.64 | 9.76 | 1.18 | 4.61 | 4.14 |
| ffxu-dev base 2 (disturbed) | 1039 | 3.55 | 15.69 | 2.04 | 4.41 | 6.40 |
| lane 1 | 1186 | 3.39 | 9.96 | 1.12 | 4.47 | 4.14 |
| lane 2 | 1192 | 3.31 | 9.94 | 1.17 | 4.36 | 5.97 |
| **lane mean vs clean base** | | **3.35 vs 2.64 (+0.71)** | **9.95 vs 9.76 (+0.19)** | flat | flat | |

- Base run 2 was disturbed (1039 frames, main 15.7 ms), so the clean base is run 1 alone. Against the round-3 base
  mean (2.65 / 9.36) the lane is cloth +0.70 and main +0.59.
- So this round's two changes add nothing measurable on top of a4661bbba (3.43 / 9.97 then, 3.35 / 9.95 now).
- GC on lane 2 reads 5.97 KB against 4.14 on lane 1, which is the same build. Base runs read 4.14-6.40 too. The
  new code paths allocate nothing per frame (fixed arrays, no closures), so this is run-to-run noise.
- Raw data: `r3/bench/r3b-{base,lane}-{1,2}.json`, log `r3/bb-r3b.log`.

## Tests

- `ClothChainRulesTests|ClothSideTests|Rooms3DTests` on 8842968f8 (x-left): 97 total, 94 passed, 0 failed, 3 skipped.
  The 3 skipped are the `[Ignore]`d 0.04/0.07/0.09 cases of `ATrainOnDeckPlatingOverADropDoesNotJump`.

## Named follow-ups

1. **Deck bounce at 0.05.** `ATrainOnDeckPlatingOverADropDoesNotJump` stays `[Ignore]`, with `LastBack` 0.066 / 0.055 /
   0.090 at 0.04 / 0.07 / 0.09. The limit is unchanged. The 0.04 case does not come from the lever, so it needs its
   own trace.
2. **u502 piece.** In the walking pair, a light piece of the lane train shows detached beside the console at the
   lower left. The cause is not traced.
3. **Round-2 pairs.** The pa2 pair clips in round 2 below never walked (`travelled 0.0`, before the B588 stick fix).
   Their walking claims are replaced by the pa3/po3 clips above.


---

# Round 3a (cost, kept)

The cost against ffxu-dev is now within the round-3 targets. Bench: hiku19, wedding Yuna, x-left `--exclusive`, ABAB.

| build | cloth `probe/pose/cloth` | main thread | vs ffxu-dev |
|---|---|---|---|
| ffxu-dev (build 281) | 2.65 | 9.36 | |
| review head, before round 3 (REVIEW 837fa0b27 + fix 330838949) | 11.1 | about 17.0 | cloth +8.4, main about +7 |
| a8c790378 walk-triangle grid | 4.82 | 10.70 | +2.2 / +1.4 |
| c1b7c7897 footprint once a link a tick, lift skip | 3.93 | 10.20 | +1.3 / +0.9 |
| **a4661bbba final (merged head, clean build)** | **3.43** | **9.97** | **+0.78 / +0.61** |

- Target was cloth within about 1 ms of ffxu-dev and main within about 1 ms. Both are met.
- The final row is the mean of the clean runs: base runs 1 and 3, lane runs 2 and 3, with 1187-1193 frames each.
  - Base run 2 was disturbed: main 12.5 ms, 1117 frames, cloth 3.08.
  - Lane run 1 is the usual hot first run: main 11.6, cloth 3.39.
- Each lane run shows "wedding cloth seen".
- Other columns, lane vs base:
  - GPU is flat (4.46-4.51 vs 4.46-4.64).
  - GC is 4.1-4.6 KB/frame on the lane and 4.2-4.8 on base.
  - `pose/actors_total` is 0.99-1.01 vs 1.02-1.05.
- Raw data: `r3/bench/final-{base,lane}-{1,2,3}.json`; logs `r3/bb-final.log` and `r3/bb-final3.log`.
  Earlier rows: `r3/bench/{grid,foot,probe}-*.json`.

## Round 3 commits

1. **a8c790378 (NearTris).** The cloth driver's gathered walk triangles now sit in an XZ grid.
   A floor look-up costs one cell, about 11 triangles, not the whole gather. The rule is the one
   `WalkFloor.TryPlaneUnderIn` uses: each cell keeps gather order, so the same first-highest triangle wins.
2. **c1b7c7897.** Three changes:
   - The footprint floor is worked out once per link per tick (`FootTick`, keyed to `_floorTick`, so nothing
     carries over between ticks).
   - `LiftForDraw` skips a sample that is already a clearance over both this tick's ceiling and the root plane. A
     floor found is never above the ceiling, so the skip cannot hide anything.
   - `ParentGuardOld` test is active again. The bench recipe is in docs/dev-tools.md.
3. **6c2491c0d.** The drawn floor keeps a list of its moving pieces. A query walks that list, not every piece in
   the room. hiku19 has none.
4. **b93290221.** Merge of ffxu-dev (B588 stick fix). It brought no cloth files.
5. **a4661bbba.** Two changes:
   - `LiftForDraw` no longer looks up a tip floor for every skin-bone entry up front. A link's floor is looked up
     when a sample first asks for it, once for all the entries that share that link (`Key`). It uses this tick's
     transforms, which do not move while the samples are read.
   - Both floor grids keep each triangle's footprint box, so a point outside the box is passed without reading
     the triangle's corners. It is the same comparison on the same floats as the height test makes first, so
     search results are unchanged.
   - In the probe builds, lift went 0.98 → 0.82 ms and its searches 0.58 → 0.39 ms.

## Where the remaining 0.78 ms of cloth goes

From the TEMP-probe build of the lazy-floor code. The probes are now removed (`git diff` was clean before each commit).
Their timers add a little, so the stages sum to 4.31, not the 3.43 above:

| stage | ms/frame |
|---|---|
| step | 2.59 |
| skin | 0.57 |
| rest | 0.11 |
| lift | 0.82 (search 0.39, ceiling 0.12) |

The base has no lift. Per frame, the lift skins 566 samples. 275 of them reach past the root-plane test and 137
need a floor search, which finds about 29 link floors.

## Clipping checks after the caches

- `NoDrawnTrainVertexIsUnderTheDeckPlating`: still 0.0000 and dragged 0.0000 at 0.04, 0.07 and 0.09.
  - Without the lift it reads 0.1116 still and 0.156-0.206 dragged, so the test still catches the fault.
- `ClothChainRulesTests|ClothSideTests|Rooms3DTests` on a4661bbba (x-left): 90 passed, 0 failed, 3 skipped. The 3
  skipped are `ATrainOnDeckPlatingOverADropDoesNotJump`, already marked `[Ignore]` with its measured values.
- **5-shot pairs not re-taken.** Walk clips are on hold until the lead says go. The merge for the B588 stick fix is
  in (b93290221), so the round-2 pair recipe (`runs/pair.sh`) can run as soon as it is allowed.

## Still open

Superseded by round 3b above: the deck bounce and the u502 piece are named follow-ups there.

---

# Round 2 (kept)

# B585 wedding-train-floor: report (round 2, final)

Lane `lane/wedding-train-floor`, Opus (high). Owner report (build 277, hiku19, map 374): "yuna's wedding dress
tail/end does interact with the ground, but it's flickering a lot and clips into the ground a lot."

## Summary

- **Round 1 (kept, 9faefe16c).** One guard in the cloth floor pass let joints fall through the deck plating and jump
  back. The fix removed those falls: the live trace went from 79 there-and-back events to 3. The panels between
  joints still dipped under the plates.
- **Round 2 (9abfa6a0e + 180d0f4c3): a draw-only skin lift.** After each cloth tick, the joints of any panel whose
  drawn skin is under the floor are moved up for drawing only. The simulation never sees it. The lift comes off
  before anything else poses or simulates in the next frame.
  - New test `NoDrawnTrainVertexIsUnderTheDeckPlating`: red at 0.11-0.21 without the lift, green at 0.0000 with it.
    The limit stays ≤ 0.02.
  - The five still-train cases stay at 0.0000.
- **The lead's three risks** (no-tick frames, readers between lift and restore, toggles mid-run) are covered by two
  new tests and a list of readers. Checking them found one real gap: a driver that was not ticked again kept its
  lift. It is fixed in 180d0f4c3 by `UnliftAll` at frame start, plus `Reset` and `Attach` unlifts.
- **Live hiku19, judged by eye:** u361, u362, u363 and u503 show no plate cutting through the train; before, every
  one of them did. **u502 still shows one dark wedge mid-train.** Flicker p99 went from 2.09 to 1.56, and updates
  over 2 from 6 to 1.
- **Partial** (lead's call, 12-22): a clear improvement, to be reviewed and landed now. Two items are left for
  round 3:
  1. The u502 wedge.
  2. The deck test's `LastBack ≤ 0.05`, still red (0.071 / 0.125 / 0.160). This round's per-joint trace shows a
     real mid-air bounce on a single plate top, not a plate-edge crossing, so I cannot argue that the limit is
     wrong.
  - The limit is unchanged. Only that test is marked `[Ignore("B585 round 3: ...")]`, with the measured values in
    the message, so the suite is green and the red stays visible in the code.
  - The skin lift does not touch the simulation, so it cannot close the bounce. What is left, and why, is under
    "What is left".
- Sweep 7 15 27 is exact. Cost: see the cost section.

## What the hem test's −0.100 measures

`AHemIsOnTheFloorEveryFrameItIsDrawn` (ClothSideTests) reads `WorstUnderFloor`: over every drawn frame, the deepest
panel **joint** below the floor under it, as `floor height − joint height`, at scale 1.
- Sign: **positive = under the floor**, negative = above it.
- Limit: **≤ 0.02** (a joint may sit at most 0.02 × scale under the floor).
- −0.100 means the deepest joint in the run rests 0.100 **above** the 1.4 plate. That is exactly `FloorClearance`
  (0.1 × scale), the height the floor rule keeps joints at. So it is a pass, not a sink. On 0ca85ef47 the same test
  read +0.332: joint 6 was 0.332 under the plate.
- The test measures joints only, not the skinned vertices between them. The skin is what the owner sees cut by the
  plates, so this round adds a second test for drawn vertices (below).

Still from the shipping clip (`pa-hiku19w`, parent-guard fix, no draw lift), update 363, frame 351, flipped upright:
`pics/hem-on-deck-pa-u363-f351.jpg`. The hem lies on the deck plating with no gap, but one plate still shows
through the panel near the lower left. That is the skin dip the draw lift is meant to remove.

## Round 2: the drawn train lifted onto the floor (follow-up 1)

### Design (9abfa6a0e)

`ClothChainDriver.LiftForDraw` (ClothSkinLegs.cs) runs at the end of every cloth tick, after the joint rule
(`OnFloorCapsule` with the parent guard), the skin pass and the end-of-tick rest. For each CPU skin sample (≤ 768,
the set the skin floor already uses):
- The sample is skinned from the bones' current matrices.
- Its floor is found the way the skin floor finds it: `FloorUnder` (walk-mesh tris gathered this tick + the drawn
  floor grid `WalkFloor.TryDrawnAbove` + the root plane), with the ceiling `SkinCeiling`. That ceiling is the
  highest floor under the sample's carrying links' tips plus `SkinStepTolerance` (0.1 × scale), so a sample beside
  a plate it is not over is never put on it. No raycasts: the grid answers.
- A sample under floor + `FloorClearance` (0.1 × scale) asks each chain joint it is skinned to for `need / weight`,
  capped at `DrawLiftMax` (0.5 × scale; deeper than that is a joint the floor rule lost, not cloth between joints).
  Each joint is drawn at the largest lift its samples ask. Joints with no asking samples keep their ancestors' lift.
- Only the transforms move, straight up. The chain's state (CurTip, PrevTip, the floor contacts) is untouched, and
  `UnliftForDraw` puts every moved joint back at the start of the next world frame (180d0f4c3: `UnliftAll` before
  the ragdolls and the pose; see the risks section), before anything poses or simulates from it. A joint posed
  by someone else in between (localPosition no longer what the lift left) is not touched.
- Every draw of the train (colour, depth, shadow, outline) uses those bones, so all of them see the lift.
- Buffers are per chain and made once (`Lift`, `LiftFrom`, `LiftTo`, `LiftY0`, `LiftMoved`): no per-frame
  allocation. `--no-cloth-draw-lift` turns it off.

Why the CPU bones and not the shader: the character shader (ClassicSurface.hlsl Vert under FFX_CHARACTER/FFX_CLOTH)
has no free per-vertex channel on this mesh (uv4/uv5 carry the hair weights, uv6/uv7 the cloth set), so a per-vertex
floor height could not be handed to the GPU without a new vertex stream.

### Tests that fail first

`NoDrawnTrainVertexIsUnderTheDeckPlating` (new): the deck-plating train (strips 0.8 wide, plates `deck` higher,
a floor 50 below), lying still and dragged at walking speed. It measures the deepest drawn cloth vertex under the
floor under it (positive = under), after the train has settled. Limit ≤ 0.02 × scale, unchanged.

| deck plates | lift off: still | lift off: dragged | lift on: still | lift on: dragged | limit |
|---|---|---|---|---|---|
| 0.04 | 0.1116 FAIL | 0.1562 FAIL | 0.0000 PASS | 0.0000 PASS | ≤ 0.02 |
| 0.07 | 0.1116 FAIL | 0.1859 FAIL | 0.0000 PASS | 0.0000 PASS | ≤ 0.02 |
| 0.09 | 0.1116 FAIL | 0.2057 FAIL | 0.0000 PASS | 0.0000 PASS | ≤ 0.02 |

The five still-train cases (`ATrainLyingOnTheFloorLiesStill`, ribs 0/0.15/0.8 × thickness 0/0.3): joint step 0.0000
and skin step 0.0000 in all five, with the lift on (the default).

Red then green on x-left (`ClothChainRulesTests|ClothSideTests|Rooms3DTests`, 87 tests; `runs/redgreen3.sh`, logs
`logs/red-lift.log` and `logs/green-lift.log`):

| run | passed / total | failed |
|---|---|---|
| red: 9abfa6a0e with the `LiftForDraw()` call taken out by hand | 81 / 87 | the 3 new drawn-vertex cases (0.1116 each), the 3 deck `LastBack` cases |
| green: 9abfa6a0e as committed | 84 / 87 | only the 3 deck `LastBack` cases (0.0713 / 0.1247 / 0.1604, the same as red) |

The hem test (`AHemIsOnTheFloorEveryFrameItIsDrawn`) passes in both at −0.100, and the five still cases are 0.0000
in both.

### The deck test's 0.05: still red, and the limit stands

`ATrainOnDeckPlatingOverADropDoesNotJump` asserts three things. Two pass: the lying train does not move (0.0000)
and nothing sinks through the plating (deepest skin −0.14 to −0.19, i.e. above it). The third, `LastBack ≤ 0.05`,
fails at 0.0713 / 0.1247 / 0.1604 (plates 0.04 / 0.07 / 0.09). That is the same as round 1, and the same with the
lift off. The lift does not touch the simulation, so it cannot change these numbers.

Round 1 guessed that this was a joint crossing a plate edge: up onto the plate, then back. This round ran a
per-joint trace to check (the test, plus a temporary log of where `LastBack` happens; not committed;
`logs/deck-trace.keep.log`). The trace rules that guess out:

| plates | frame | joint | move up, then back (y) | floor under the joint (before / between / after) | joint height over the plate |
|---|---|---|---|---|---|
| 0.04 | 133 | SkeletonNode_32 | +0.071, −0.080 | 0.04 / 0.04 / 0.04 | 0.35 |
| 0.07 | 226 | SkeletonNode_32 | +0.123, −0.139 | 0.07 / 0.07 / 0.07 | 0.34 |
| 0.09 | 226 | SkeletonNode_32 | +0.159, −0.179 | 0.09 / 0.09 / 0.09 | 0.34 |

- The floor under the joint stays the same plate top for all three updates, so no edge is crossed.
- The joint is 0.34 above the plate, well clear of it and of the 0.1 clearance. It goes up and comes back in mid-air.
- The bounce grows with the plate height, at about 1.8 × the plate. So the plating drives it, but through something
  other than the floor under this joint. Two suspects: the footprint floor of a neighbouring link, which sees the
  highest plate under its disc, or the skin pass.

So the 0.05 limit is **not** shown to be wrong. This is a real there-and-back of a simulated joint, larger than the
limit, on the deck plating. I did not loosen the test. Its stage-by-stage cause (pose, physics, skin, rest) was not
traced this round, because the jump trace is a start-up flag the EditMode test cannot turn on. That trace is the
next step (follow-up 1 below).

### The lift-then-restore risks (lead, round 2)

The draw lift moves cloth joint transforms up after the cloth tick, so the drawn train lies on the plating. The
simulation never sees the lift. Three risks were checked: frames with no tick, readers between lift and restore,
and the tick or the lift being turned off mid-run. Checking them found one real gap, now fixed in 180d0f4c3:
- Before the fix, the lift came off only at the start of that driver's next tick.
- A driver that was not ticked again kept its lift. That happened in the Classic look (F7), when the actor was not
  posed, when it was pooled at a room change, and when an attach replaced or dropped the driver.
- In the next frame, the game's pose, its between-update blend and the ragdolls also saw the lifted joints first.

The fix:
- `ClothChainDriver.UnliftAll()` runs once per world frame in `StateView3D.LateUpdateCore`. It runs just before
  `BeforeActors` (the ragdolls) and `UpdateActors` (the game's pose and its blend). Every driver that lifted anything
  is on a small static list. The lift comes off whether or not that driver is ticked again.
- `ClothChainDriver.Reset()` (the pool) unlifts first.
- `Attach` unlifts the old driver before a new `BoneDriver` reads the bones.
- A lift now lasts from the end of the cloth tick to the end of that frame's drawing, and no longer.

**(1) Frames with no tick (60 fps over 30 updates).**
- `TickReplacementCloth` runs on every drawn frame. On a frame with no new game time it ticks with dt 0 rather than
  skipping, so there is no frame without a tick while the cloth is shown.
- On each frame the order is:
  1. UnliftAll: last frame's lift comes off.
  2. The game's pose and the between-update blend write the bones.
  3. The cloth tick turns the chain joints from its own state (CurTip, PrevTip). It never reads a joint's
     localPosition. The lift has already come off when step 1 ran.
  4. LiftForDraw lifts the joints again, from scratch.
- This rules out all three failure modes:
  - **Lost:** every drawn frame is lifted.
  - **Applied twice:** each lift is computed from the unlifted pose.
  - **Blended into the next pose:** the blend only writes the game skeleton. It never reads a cloth joint, and it
    runs after the unlift.
- The restore puts a joint back only if its localPosition is still what the lift left. A joint that someone else
  posed since then is not touched.
- Test `FramesWithNoTickNeitherLoseNorStackTheLift`: the deck-plating train is dragged at walking speed, drawn at two
  frames per update, with every other tick at dt 0. Results:
  - drawn vertex under the floor: 0.0000 (limit 0.02);
  - last lift: 0.2181 (no more than one lift, at most `DrawLiftMax`);
  - simulated joints after the unlift against a run with no lift at all: 0.000000 (limit 1e-5).

**(2) What reads cloth joints between the lift and the restore.**

| Reader | When | Reads | Sees the lift? | OK? |
|---|---|---|---|---|
| Skinned mesh draw: colour, depth, shadow caster, outline (`SkinnedMeshRenderer` bones) | render, after LateUpdate | cloth joints | yes | wanted: this is what the lift is for |
| Pyrefly / stone-crumble emitters (`BodySampler`, CPU skinning from `skin.bones`) | LateUpdate (EffectsRuntime), after the cloth tick | all bones, cloth included | yes | yes: they start on the drawn surface |
| Ragdolls (`RagdollDirector` BeforeActors/AfterActors) | before UpdateActors | the body rig's bones | no: UnliftAll runs first | yes |
| Game pose and between-update blend (`RetargetClipPose`, `BoneDriver`) | UpdateActors | game skeleton, written onto the shown rig | no: runs after the unlift | yes |
| Sockets and attachments (`PlaceOnSockets`, held gear) | after AfterActors, before the cloth tick | hand/back sockets on the body | no | yes |
| Cameras and close-up / KO framing (`CameraModes` 120, `KoFraming`) | LateUpdate | the snapshot's game skeleton (`GameStateView.BonePoint`), not Unity transforms | no | yes |
| Blob ground shadows (`GroundShadowView` 160) | LateUpdate | feet, pelvis, torso and head bones | no (no cloth joint) | yes |
| Party hair (`PartyHairRuntime` 155) | LateUpdate | skips replacement models (their hair is a cloth chain) | no | yes |
| Look-at / head turn | in the pose (UpdateActors) | head and neck | no | yes |
| Menu figures (`MenuFigure`) | own tick | pass no actor root, so `_hasFloor` is false and there is no lift | no | yes |
| Cloth self-tests (`WalkerDrapeAngleDeg`, `LastFloorContacts`) | read stored values | the chain's own state | no | yes |

Everything that reads a cloth joint between the lift and the restore is drawing or sampling the drawn surface. Both
should see the lifted train. Nothing that poses or simulates reads it.

**(3) The tick or the lift turned off mid-run.**
- Room change: the node is pooled. `Pool` calls `ClothChains.Reset()`, which now unlifts. UnliftAll at the next
  frame start would also catch it.
- Ragdoll handover: the ragdoll's `Override` takes the root while the cloth tick continues (`Ragdolled`). The
  ragdolls run in BeforeActors, which is after UnliftAll, so they never see a lift.
- F7 to Classic: `_replacementClothCount` is 0, so the cloth is not ticked. Before the fix, the last lift stayed on.
  Now UnliftAll restores it on the next frame.
- An attach that replaces or drops the driver unlifts it first. AttachStandIn destroys the instance, so there is
  nothing left to restore.
- Culled actors or reserve holders that are not ticked: UnliftAll restores them.
- `--no-cloth-draw-lift`, or turning `DrawLift` off at run time: there is no new lift, and UnliftAll restores the
  last one.

Test `TheDrawingLiftComesOffWithoutAnotherTick`: the dragged deck train ends with the lift on (lift 0.2181; joints
moved 0.2181). Then:
- UnliftAll alone, with no further tick: joints match the run without the lift to within 0.000000; drivers left
  lifted: 0.
- Reset (the pool path) alone: joints match to within 0.000000.

Run on x-left (`ClothChainRulesTests|ClothSideTests|Rooms3DTests`, 180d0f4c3, `logs/risks-test.log`):
**89 tests, 86 passed, 3 failed**. The 3 failures are the deck `LastBack` cases, the same as before the fix. Both new
risk tests pass. All 84 earlier passes still pass.

## Live: hiku19 pair clips and pair sheets (round 2)

All clips use the same exclusive x-left hiku19 wedding walk: devsave 107, `--mods`,
`--selftest-walk-model=wall --walk-rest=1.5`, 60 fps capture. `runs/flicker_upd.py` scores one picture per game
update, so the capture rate does not change the score.

| clip | player | fps | updates scored | flicker mean | p95 | p99 | max | updates > 2 |
|---|---|---|---|---|---|---|---|---|
| `pb-hiku19w` (round 1) | 0ca85ef47, before this lane's guard fix | 43.5 | 478 | 0.383 | 1.235 | 2.092 | – | 6 |
| `pa-hiku19w` (round 1) | 9faefe16c, guard fix, no lift | 43.1 | 479 | 0.430 | 1.750 | 2.153 | – | 9 |
| `pn2-hiku19w` | 9abfa6a0e with `--no-cloth-draw-lift` | 27.2 | 251 | 0.375 | 1.565 | 1.929 | 2.547 | 1 |
| **`pa2-hiku19w`** | **9abfa6a0e, draw lift on** | 34.8 | 469 | **0.338** | **1.180** | **1.562** | 2.151 | **1** |

- The lift gives the lowest mean, p95 and p99 of the four clips.
- `pb2` (0ca85ef47 again) did not record this round. On x-left, `mkdir -p` fails on the symlinked `classic` folder in
  the before copy, so the run never made `data/out`. The folder is fixed on the box and in `runs/round2.sh`. The
  round-1 `pb-hiku19w` clip comes from the same player with the same arguments, so it is the "before" clip in the
  sheet below.
- The clips use the 9abfa6a0e player. 180d0f4c3 only moves the restore to the start of the frame. In this walk Yuna's
  cloth is ticked on every frame and nothing else poses her cloth joints, so the drawn picture is unchanged. It was
  not recorded again.

**Judged by eye.** The bar is "no plate cutting through the train". Each sheet shows the same updates side by side,
the train crop flipped upright:
- `pics/r2-pair-pb-pa2-u361-363-502-503.jpg`: before (0ca85ef47) on the left, lift on the right.
- `pics/r2-pair-nolift-lift-u361-363-502-503.jpg`: the same build without and with the lift. Its left column has no
  picture at u361 and u363, because that clip ran at 27 fps and those updates were never drawn. u362, u502 and u503
  are there.

| update | before / no lift | lift |
|---|---|---|
| u361 | plates cut through the panels (pb) | train whole on the plating: **pass** |
| u362 | panels in strips with deck plates between them (pb and pn2) | train whole: **pass** |
| u363 | plates cut through (pb) | train whole: **pass** |
| u502 | several plates cut across the train (pn2: three strips) | **one** dark wedge mid-train, between two panel strips: **not a pass** |
| u503 | the same strips | train whole: **pass** |

`pics/r2-pa2-f444-453-u498-506.jpg` follows that wedge in the lift clip across u498-u506 (frames 444-453). It sits
in the same place for about 8 updates and changes shape between them, and the green floor strip shows through it at
f448 and f451. By eye I cannot tell whether a plate pokes up through a panel or the floor shows through a gap
between two panels. The second seems more likely: one straight edge runs along a panel's side, and the floor shows
through it. It is the only plate-like cut left in the shots I checked. Before the lift there were several on every
one of these updates.

## maca01 (round 2)

`r2-maca01` (9abfa6a0e, devsave 67, `--walk-jump=215,0`): `pics/r2-maca01-sheet.jpg`, 9 frames across 611. The train
lies whole on the floor in every frame, and the B577 frames 314-315 look the same as in round 1. No regression.

## Cost (round 2)

The bench ran on x-left with `--exclusive`, in 20 s windows, with before and after interleaved (B A B A) and two rounds
per room (`runs/bench.sh`, summary from `runs/bench-sum.py bench`).
- **Before:** 0ca85ef47, the base player with no B585 change.
- **After:** 9abfa6a0e, round 1's guard fix plus the draw lift. 180d0f4c3 only moves the restore to frame start, a
  list walk over the drivers that lifted (one here), so it was not benched again.
- **Rooms:** hiku19 (devsave 107, wedding Yuna standing on the deck) and maca01 (devsave 67, warp 215,0).

Main is main-thread work minus sleeps and waits. Times are in ms and are the means of the two rounds. GC is managed
allocation per frame (1 KB = 1024 B).

| room | build | main mean | main p95 | render mean | GPU mean | GPU p95 | cloth pose/actors_total | GC B/frame |
|---|---|---|---|---|---|---|---|---|
| hiku19 | before | 7.63 | 16.72 | 1.53 | 4.38 | 5.20 | 0.565 | 5053 |
| hiku19 | after | 7.18 | 15.07 | 1.43 | 4.51 | 5.19 | 0.552 | 5028 |
| maca01 | before | 5.18 | 7.55 | 0.95 | 2.21 | 2.21 | 0.441 | 4342 |
| maca01 | after | 5.02 | 7.41 | 0.93 | 2.40 | 2.62 | 0.421 | 4311 |

- **Main thread and GC:** no cost shows. After is 0.15-0.45 ms lower on main, and GC is the same to within about
  30 B/frame. Both are run-to-run noise.
  - hiku19's first round was noisy on both builds: main p95 was 20.9 before and 17.8 after. In the second round it
    was 12.6 and 12.3.
  - The lift allocates nothing per frame. The driver list grows once, when a driver first lifts.
- **GPU:** the lift adds no draw, pass or vertex, because it only moves joint transforms before skinning. Even so, GPU
  reads in steps on this box: maca01's percentiles only ever land on 2.20 or 2.62.
  - maca01's after-runs put more frames on the upper step, giving +0.19 ms mean.
  - hiku19 is +0.13 mean with a flat p95.
  - I read both as the timer's steps and box noise, not as a cost of the lift. A longer GPU-only run would settle
    it if the reviewer wants that.
- **Cloth probe (`pose/actors_total`):** 0.565→0.552 ms on hiku19 and 0.441→0.421 ms on maca01. The lift's extra
  per-joint floor look-up, done only for panels whose skin is under the floor, does not show above the noise.

## What is left, and why (round 3)

1. **The deck test's joint bounce (`LastBack` 0.071 / 0.125 / 0.160 > 0.05).** This is the simulation, not the
   drawing. The trace above shows one joint 0.34 over a single plate top, going up and coming back down by about
   1.8 × the plate height in the dragged train. The lift does not touch the simulation, so it cannot close this.
   Next step: run the dragged deck case with the per-stage jump trace (pose / physics / skin / rest, already in
   `--cloth-jump-trace`) driven from the test. Then find which stage makes the bounce, and whether a neighbour's
   footprint floor or the skin pass drives it.
2. **u502 in the live hiku19 walk:** one dark wedge mid-train, steady for about 8 updates (u498-u506). The green
   floor shows through it, and it lies along a panel's side. It looks like a gap between two panels, not a plate
   pushing through, but I could not show which. The drawn-vertex test checks for skin under the floor, not for gaps
   between panels. A check that the panels meet, and a per-vertex dump at u502, are the way to settle it.
3. The walk self-test reports "travelled 0.0 units" (rc=1 on every walk clip, before this lane too).

## Decisions (with reasons)

- **Partial, not ready or blocked** (lead, 12-22). Four of the five checked shots pass the brief's bar ("no plate
  cutting through the train", by eye). u502 still shows one wedge, and the deck test is red with no proof that its
  limit is wrong. Both go to round 3.
- **The deck test is `[Ignore]`d, not loosened** (lead). The 0.05 limit stays, and the measured values are in the
  ignore message and the comment above it.
- **The deck test's 0.05 limit is unchanged.** Round 1 argued that the limit was wrong (plate-edge crossings). This
  round's trace disproved that, so that argument is withdrawn.
- **The lift moves the bones, not the shader.** The character shader has no free per-vertex channel on this mesh.
  Moving bones means every draw (colour, depth, shadow, outline) sees the lift, with no shader change.
- **`UnliftAll` runs at frame start, rather than relying on each driver unlifting at the start of its own next
  tick.** A driver that is not ticked again (Classic look, pooled, culled, replaced) would otherwise keep its lift,
  and the pose and ragdolls would see lifted joints.
- **The clips were not recorded again on 180d0f4c3.** It changes only when the restore happens. In this walk the
  cloth is ticked on every frame, so the drawn picture is the same.
- **No merge needed:** ffxu-dev is still at f44120ce6, which 7fb328f75 already merged.
- **No Opus review here; the lead starts it.**

## Commits (round 2)

- e14e7889d test: the deck case is `[Ignore]`d for round 3, with its measured values; the limit is unchanged.
  Run on x-left (`ClothChainRulesTests|ClothSideTests|Rooms3DTests`, `logs/ignore-test.log`): 89 tests, 86 passed,
  0 failed, 3 skipped (the three deck cases).
- 180d0f4c3 fix: the draw lift comes off at frame start for every lifted driver (no-tick, Classic, pool, attach);
  tests `TheDrawingLiftComesOffWithoutAnotherTick`, `FramesWithNoTickNeitherLoseNorStackTheLift`.
- 9abfa6a0e cloth: draw-only skin lift onto the floor; test `NoDrawnTrainVertexIsUnderTheDeckPlating`.
- Round 1: 8175334a3 (report), 7fb328f75 (merge), 9faefe16c (guard fix + jump trace), e9c4cf6ae (deck tests).

## Pictures (round 2)

All are in `.scratch/wedding-train-floor/pics/` (lane scratch, not tracked):
- `pics/hem-on-deck-pa-u363-f351.jpg`: the hem test's −0.100 case in the game. It shows the guard fix with no lift.
- `pics/r2-pair-pb-pa2-u361-363-502-503.jpg`: before (0ca85ef47) vs lift, at the same updates.
- `pics/r2-pair-nolift-lift-u361-363-502-503.jpg`: the same build with the lift off vs on.
- `pics/r2-pa2-f444-453-u498-506.jpg`: the u502 wedge across 8 updates.
- `pics/r2-maca01-sheet.jpg`: maca01 with the lift, 9 frames.

# Round 1 report (kept as it was at 8175334a3)

## Round 1

Lane `lane/wedding-train-floor`, Opus (high). Owner report (build 277, hiku19, map 374): "yuna's wedding dress
tail/end does interact with the ground, but it's flickering a lot and clips into the ground a lot."

## Summary

- The flicker and clipping on hiku19 come from one guard in the cloth floor pass (`OnFloorCapsule`). A link whose
  parent rests on a deck plate was refused when the plate under its tip was a little higher. The tip then fell
  through the plating to the floor about 52 units below, and the end-of-tick rest pass lifted it back 4-12 units the
  next update. A per-update jump trace proves this (below).
- Fix: the guard now refuses a link only when its parent is really under the tip's floor (`od < -clearance`, was
  `od < 0.5 × clearance`). The whole class is covered: every cloth chain, every walkable floor (walk mesh and drawn
  floor), every path through the floor pass.
- The earlier rounds in this lane (drawn floor, highest-first, every-path rest, single floor owner, bind-pose thickness
  and footprint floor) stay. Their history is kept at the end of this report.
- **Blocked:** the in-game train still clips into the deck plating and flickers (judged by eye on matched before and
  after clips). The joint fault is gone (live trace: 79 there-and-back events → 3), and the plate-edge hem test now
  passes (0.332 → −0.100). The skin between joints still dips under the plates, and no rule so far lifts it
  without fighting the joint rule. The new deck-plating test still fails (0.07/0.12/0.16 > 0.05).
- The fix is safe to land on its own (cost flat, sweep exact, maca01 unchanged), but it does not settle the owner's
  report. The lead decides.

## Root cause, proven by the per-update jump trace

`--cloth-jump-trace[=T]` (ClothChains `JumpTrace`) logs every cloth joint that moves more than T (default 0.1 × scale)
against its chain root in one game update. Each line records:
- the stage that moved it: pose, physics with its floor, skin pass, and the end-of-tick rest pass;
- the link's footprint rise;
- the height over the floor the pass sees, the highest floor within 20 units, and the parent's height over its own
  floor.

Two exclusive hiku19 wedding walks were traced: `logs/ex-t-hiku19w.player.log` (2671 lines) and
`logs/ex-t2-hiku19w.player.log` (3110 lines). `runs/backforth.py` counts there-and-back events, where a joint moves
≥ 1.0 in one update and at least half of that back in the next. Trace 2 has 135 such events; trace 1 has 79. The
footprint rise (the first suspect) explains only 7 of trace 1's events, and its rises of about 55 units are floor
gaps under the tip, not steps.

The trace at Cloth.2, updates 70-80, shows what happens:

```
u71 j7 ... seen 46.089 hi -9.373 od 51.641     j7 is 9.4 under the deck; the floor pass sees only the floor 46 below
u76 j6 dy 4.127 rest 4.567                     the end-of-tick pass lifts j6 4.1 in one update
u76 j7 dy 9.960 rest 12.237                    ... and j7 10
u77 j6 dy -2.403 ... over 53.015               physics drops them again the next update
```

Joint j5 rests 0.208 over its own deck plate, but the plate under its child j6 is about 0.19 higher. So j5 is only
0.018 over the tip's floor. That is under the floor pass's guard in `OnFloorCapsule`
(`if (od < jointClear * 0.5f) return false;`), so the link is refused. The tip's floor query then finds only the floor
about 52 units under the bridge, and the tip sinks through the plate. The joints after it follow, because their floor
ceiling is the joint they hang from. The rest pass at the end of the tick lifts them back 4-12 units, and physics drops
them again: the owner's flicker and clipping. The plate-edge EditMode failure (`AHemIsOnTheFloorEveryFrameItIsDrawn`,
0.332, joint 6 with its parent 0.05 over a 1.4 plate) is the same guard.

## Fix

`OnFloorCapsule` now refuses a link only when its parent joint is genuinely under the tip's floor:
`od < -jointClear`, where it was `od < 0.5 × jointClear`. The tip's floor is never above the parent (the ceiling of
the query is the parent's height), so a parent a little over that floor rests on it, and its link climbs onto the
plate instead of falling through it. `--cloth-parent-guard-old` (`ClothChainDriver.ParentGuardOld`) brings the old
guard back, for the before clip and the tests that log it.

## Red then green: the parent guard

`runs/redgreen.sh`: the guard line is put back by hand to the 0ca85ef47 form (`od < jointClear * 0.5f`), the
filtered classes (`ClothChainRulesTests|ClothSideTests|Rooms3DTests`) run on x-left, the file is restored and the
same classes run again. Logs: `logs/red-deck2.log`, `logs/green-deck2.log`, `logs/redgreen2.out`.

| test | old guard (red) | fix (green) | limit |
|---|---|---|---|
| AHemIsOnTheFloorEveryFrameItIsDrawn (deepest joint under the floor) | 0.332 FAIL | −0.100 PASS | ≤ 0.02 |
| ATrainOnDeckPlatingOverADropDoesNotJump 0.04 (there-and-back) | 0.0713 FAIL | 0.0713 FAIL | ≤ 0.05 |
| ATrainOnDeckPlatingOverADropDoesNotJump 0.07 | 2.198 FAIL (skin 4.13 deep) | 0.1247 FAIL (skin 0.118) | ≤ 0.05 |
| ATrainOnDeckPlatingOverADropDoesNotJump 0.09 | 2.231 FAIL (skin 4.15 deep) | 0.1604 FAIL (skin 0.118) | ≤ 0.05 |
| ATrainDraggedPastAStepEdgeDoesNotJump (step a frame) | 0.0232 PASS | 0.0232 PASS | ≤ 0.1 |
| ATrainLyingOnTheFloorLiesStill, all 5 cases | 0.0000 PASS | 0.0000 PASS | ≤ 0.02 |
| **counts** | **84 total, 80 passed, 4 failed** | **84 total, 81 passed, 3 failed** | |

The fix removes the deep fall (train through the deck plating to the floor below, 4.1 deep, back 2.2 a frame) and
the plate-edge hem fault. The deck test still fails: the dragged train's joints still step 0.12-0.16 up and back as
they cross the plate edges. The 0.04 case fails equally under both guards, so it is not this guard. The 0.02 and
0.05 limits are unchanged.

`ATrainDraggedPastAStepEdgeDoesNotJump` (step ≤ 0.1 × scale per update) does not fail on 0ca85ef47. Its first
version did (0.1539) only because the drag started at full speed in one frame; with a 30-frame ramp it reads 0.0232
under both guards (plain floor 0.0153). A train dragged beside one 1.0 step was never the fault. The deck-plating
test (strips 0.8 wide over a floor 50 below) is the case that fails first, and it is kept as the red test.

## Live: before and after on hiku19, back to back

`runs/pair.sh`: one x-left build of the fix, then three exclusive hiku19 wedding walks in a row (devsave 107,
`--mods`, `--selftest-walk-model=wall --walk-rest=1.5`). `runs/flicker_upd.py` scores one picture per simulated
update (the first drawn frame showing it), so the fps does not change the score. `runs/backforth.py` counts trace
events where a joint moves ≥ 1.0 in one update and at least half of it back in the next.

| run | player | fps | updates scored | flicker mean | p95 | p99 | updates > 2 | trace there-and-back |
|---|---|---|---|---|---|---|---|---|
| `pb-hiku19w` | 0ca85ef47 | 43.5 | 478 | 0.383 | 1.235 | 2.092 | 6 | (no trace) |
| `po-hiku19w` | fix build, `--cloth-parent-guard-old` | 25.6 | 195 | 0.379 | 1.178 | 1.928 | 2 | 79 |
| `pa-hiku19w` | fix build | 43.1 | 479 | 0.430 | 1.750 | 2.153 | 9 | **3** |

pb and pa ran at matching fps. The traced old-guard run (po) is slow because of the trace and scored only 195
updates; its trace count is the comparison that matters (79 → 3).

**Judged by eye** (`pics/pair-pb-pa-u361-363-502.jpg`, before left, after right, same updates; and
`pics/pair-pb-hiku19w-worst.jpg`, `pics/pair-po-hiku19w-worst.jpg`, `pics/pair-pa-hiku19w-worst.jpg`): the after
clip still shows the train cut by the deck plates. Parts of the panels sit under the raised plates and show through
in patches that change from update to update, as in the before clip. The joint fall the trace found is gone, but
the owner's picture, a train that flickers and clips into the plating, is still there. The pixel score agrees: it
did not fall.

What is left is the skin, not the joints. Since 0ca85ef47 the skin floor only reports (`SkinFloorTurns = false`) and
does not lift anything. Between two joints that rest on the plating the panel dips under the plate tops. The deck
test's deepest skin reads 0.118 under both guards; in the room the plates are uneven and close together, and the dip
crosses plate edges as the train moves. Every attempt to make the skin floor push (attempts A-D, single owner) made
it fight the joint rule. That is the open problem.

## B577 maca01 frames 314-315

`fin-maca01` (devsave 67, `--walk-jump=215,0`, the fix build): frames 313-316 show the train lying whole on the
floor, steady from frame to frame (`pics/fin-maca01-312-317.jpg`, `pics/fin-maca01-313-316-train.jpg`). No
regression from B577.

## Sweep 7 15 27

`logs/sweep-fin.log` (fix build, x-left): 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255;
median / worst mean RGB difference 6.895 / 9.260.

## Cost (cloth `pose/actors_total`, paired, interleaved before/after, x-left exclusive, 20 s windows)

`runs/bench.sh`, `runs/bench-sum.py`, `bench/*.json`. Before = 0ca85ef47, after = 9faefe16c.

| room | before (ms, 2 runs) | after (ms, 2 runs) | main work minus waits mean (before / after) | GPU mean (before / after) |
|---|---|---|---|---|
| hiku19 (devsave 107) | 0.520, 0.499 → **0.510** | 0.519, 0.503 → **0.511** | 6.65, 6.46 / 6.67, 6.50 | 4.57, 4.61 / 4.43, 4.35 |
| maca01 (devsave 67) | 0.434, 0.438 → **0.436** | 0.429, 0.421 → **0.425** | 5.08, 5.07 / 5.12, 4.94 | 2.26, 2.32 / 2.44, 2.19 |

Flat: the guard is a comparison already made; the jump trace costs nothing when off. GC 4.2-4.4 KB a frame both
sides (one before run 6.0).

## Decisions (with reasons)

- **Blocked, not ready.** The lead asked for clips judged by eye. The after clip still shows the train clipping
  into the plating in the same places as the before clip. Tests and the trace show a real fix, but it does not
  settle the owner's report.
- **Kept the parent-guard fix (9faefe16c).** It is proven by the trace, it is red-then-green on the hem test, it
  removes the 4-12 unit falls through the plating, and it costs nothing. `--cloth-parent-guard-old` keeps the old
  guard reachable for comparisons.
- **Deck test asserts there-and-back, not the raw step.** A joint that climbs 0.21-0.27 onto a plate and stays
  there is not flicker. The raw step is still logged. The limit 0.05 is stricter than the step-edge limit
  (0.1 × scale) and was not loosened when the fix failed it.
- **Step-edge test kept although it is not red.** It was asked for and guards the drag case; with the 30-frame
  ramp it never failed on any guard. Recorded here, not hidden.
- **Removed the footprint step-cut trial.** Mode 2 changed nothing; mode 1 broke the 0.8 rib case (0.5922).
- **bench.sh uses `--mods`.** `--yuna-outfit=wedding` is not a flag; the first benches ran without cloth and are
  in `bench-old/`, unused.
- **0.02 and 0.05 limits unchanged; no test narrowed.**
- **Opus review not run here.** The lead starts it.
- **ffxu-dev merged (7fb328f75)**, no conflicts; no cloth, StateView3D or WalkFloor files came in.

## Follow-ups

1. Skin under the plating between resting joints: the skin floor needs to hold the panel up without moving the
   joints. One route: a skin-only lift applied after the joint rule and never fed back (the draw follows, the
   simulation does not). It must keep the five still-train cases at 0 and bring the deck test under 0.05.
2. The 0.04 deck case reads 0.0713 under both guards: a small plate-edge rock that is not this guard.
3. The walk self-test reports "travelled 0.0 units" (rc=1 on every walk clip, before this lane too).

## Earlier rounds in this lane (kept)

### Cause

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

### Fix (the class: every walkable floor, every cloth)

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


### The flicker after that fix: two floors pulling against each other (single floor owner)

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

#### Red then green: `ATrainLyingOnTheFloorLiesStill` (4a0c2b225)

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

### The flicker left after the single floor owner: the cloth has thickness (skin drop)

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

#### Red then green: `ATrainLyingOnTheFloorLiesStill`, cloth thickness cases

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

### One rule (kept, 0ca85ef47): thickness fixed from the bind pose, footprint floor, skin floor only reports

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

#### Results (`ClothChainRulesTests|ClothSideTests` on x-left, 55 tests, limit 0.02 unchanged)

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

#### Rib-height census (does a 0.8 rise happen in game?)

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

#### Live clip on the kept rule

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
- `pics/ex-k-worst-upd.jpg`
- `pics/ex-t-worst.jpg`
- `pics/fin-maca01-312-317.jpg`
- `pics/fin-maca01-313-316-train.jpg`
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
- `pics/pair-pa-hiku19w-worst.jpg`
- `pics/pair-pb-hiku19w-worst.jpg`
- `pics/pair-pb-pa-u361-363-502.jpg`
- `pics/pair-po-hiku19w-worst.jpg`
- `pics/probe-107-feet-0200.jpg`

## Commits

- 7fb328f75 merge ffxu-dev.
- 9faefe16c fix: the floor pass refuses a link only when its parent is under the tip's floor; `--cloth-jump-trace`.
- e9c4cf6ae test: deck plating over a drop, step-edge drag, old parent guard logged.
- Earlier: c0c64d604, 0ca85ef47, b668ee0fc, a366aece5, 4a0c2b225 (above).
