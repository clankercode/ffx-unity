blocked 7fb328f75

# B585 wedding-train-floor: report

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
