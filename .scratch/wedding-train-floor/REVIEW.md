do not land
reviewed head 330838949

# B585 wedding-train-floor: review (Opus, high)

Code head e14e7889d plus the REPORT commit 39e8e6428. ffxu-dev f44120ce6 is already merged and did not move during
the review. One fix commit (330838949). The code is safe and the floor rule is a class, but it is too slow to land:
with wedding Yuna drawn at hiku19, B585 adds about 11 ms of main-thread work a frame as it ships (60 → 45 fps), and
still about 7 ms after the review's fix. The lane's own cost table missed this because its bench never drew the cloth.

## Findings

1. **Blocker: B585 is too slow, and the REPORT's cost table did not measure it.** `runs/bench.sh` ran
   `--devsave=107 --mods --bench=field`, and the bundled walk-model mod ships `enabled = false`.
   - Tidus was drawn, so the C# cloth never ticked: none of the 8 bench logs has an `ffx cloth` or `c121` line.
   - `TickReplacementCloth` only runs when `_replacementClothCount > 0`, and it gates both `DrawnFloor.Tick` and
     `LiftForDraw`. The only B585 code those runs executed was `UnliftAll` over an empty list.
   - The column read was `pose/actors_total`. The cloth tick is measured under `pose/cloth`, which sits outside that
     span.
   - The lead asked about maca01's GPU p95 2.21→2.62 and GPU mean +0.13/+0.19. The B585 paths did not run in either
     build, so B585 cannot have caused these. They are box noise and GPU-timer steps, as the lane guessed, but the
     lane's reason ("no draw or vertex added") was not what made them noise.
   - On the code question: the lift moves bone transforms only, after the cloth tick and before skinning. Skinned
     bounds come from the renderer's own `localBounds` (no `updateWhenOffscreen` on these renderers), so culling and
     shadow-caster sets don't change. The skinned vertex count, draws and passes are the same, so the GPU work per frame
     is the same.
   - With wedding Yuna drawn, B585 costs +10.7 ms of cloth and +11 ms of main-thread work at hiku19 against ffxu-dev
     (**Cost** below). After fix 1 it is still +8.4 ms cloth and about +7 ms main.
2. **Lift safety: confirmed by code.**
   - **Frame start.** `StateView3D.LateUpdateCore` calls `ClothChainDriver.UnliftAll()` after `_stoneLook.Read` and
     before `BeforeActors` (ragdoll hand-over, physics), `UpdateActors` (the game's pose, the B36/B146 between-update
     blend), `AfterActors`, `PlaceOnSockets` and `TickReplacementCloth`. So every reader or poser of a joint in the next
     frame sees the simulated pose.
   - **Tick, reset, attach.** `Tick` unlifts first, `Reset` (pool, room change) unlifts, and `Attach` (replace or
     drop a driver) unlifts the old driver.
   - **Destroy.** A destroyed transform is skipped (`t != null`), and `LiftedDrivers` is cleared every frame, so it
     cannot grow or hold a dead driver past one frame.
   - **Frames that return early.** Frames that return before `UnliftAll` (load hold, no snapshot) pose nothing and keep
     the drawn picture. Nothing reads the bones on those frames, so a lift left on is harmless.
   - **Quit.** It drops the whole scene.
   - **F7 (Classic).** It stops the cloth tick, so no new lift is made, and the next frame start takes the old one off.
   - **Readers inside the lifted window.** Between `LiftForDraw` and the next frame start, the readers that run later
     in the same frame see the lifted pose for that frame only: pyrefly BodySampler (order 150), PartyHair (155), camera
     framing (120) and shadows. That is the intended draw-only behaviour: they see what is drawn.
   - **The float compare.** The restore puts the old pose back only if `localPosition` still equals the lifted value
     (`< 1e-12`). If nothing touched the joint, the local-position round trip is exact. If something re-posed it, the
     compare skips the restore, which is correct because the new pose wins.
   - **Could a stale or doubled lift happen?** Only if two chains moved the same transform. That can't happen:
     - a joint with lift −1 gets delta 0 and is skipped;
     - `SetSkinSamples` gives each skin bone to its first chain only;
     - `AddSiblingStrands` and `NamedOrDriven` skip joints that are already driven.
   - **No-tick frames (60 fps over 30 updates).** Each tick unlifts before it simulates, and `UnliftAll` runs at every
     frame start, so the lift is never stacked. The tick at dt 0 re-lifts from the simulated pose, so it is never lost.
     `FramesWithNoTickNeitherLoseNorStackTheLift` covers this.
3. **The floor rule is a class, not a room.**
   - `DrawnFloor` reads every non-sky, non-skinned, opaque part of any 3D map: upward triangles with normal y ≥ 0.65
     (the RagdollFloor rule).
   - Every C# cloth driver uses that floor, which takes in the wedding train, Yuna's FFX-2 skirt, costumes and sword
     tassels. The bind-pose skin radius per joint and the footprint floor are generic too.
   - The new guard (`od < -jointClear`) only refuses a link whose parent is under the tip's floor. Still trains keep
     their shape: `ATrainLyingOnTheFloorLiesStill` stays ≤ 0.02 and the B577, B469 and B438 tests stay green (89/86/0/3
     below).
   - **Built once per room, and bounded.** The build starts when the map's part list changes (another room, or parts
     that arrive later). It runs on a FrameWorkers task from mesh snapshots, and a cancelled build is drained and
     released. The grid is at most 256×256 cells, each holding about 2 triangles.
   - **Per frame.** The per-frame work is one `Refresh` over the pieces (15 at hiku19, 7742 triangles), reading their
     matrices. A piece that moves leaves the grid and is searched by its own bounds.
   - **Battle and title.** In battle, and on the title (`Clear`), the floor is withdrawn.
4. **The [Ignore] and the asserts.**
   - `ATrainOnDeckPlatingOverADropDoesNotJump` is the only ignored case (0.04f/0.07f/0.09f, which are the 3 skips). It
     keeps its limit of 0.05 and has the measured values 0.0713/0.1247/0.1604 in its text.
   - No assert was removed or loosened across the lane's commits, rounds 0, 1 and 2. The only change of shape was the
     `Run` helper's signature.
5. **Allocations and safety of the new paths, by code.** These are clean. The time cost is the problem (finding 1).
   - Where the time goes (per-switch bench): the skin pass's floor searches 4.4 ms (fixed, 330838949), `LiftForDraw`
     4.0 ms (a `FloorUnder` for each of 566 skin samples plus `LinkFloorY` per bone, every tick), the drawn floor
     2.4 ms (`FloorUnder` = a linear scan of the gathered walk tris, then `FloorTris.Highest`), the rest floor 1.6 ms.
     The footprint floor (5 extra `FloorUnder` per link per substep) has no switch and stays on in the "off" run,
     which is why "off" (4.8 ms) is still above ffxu-dev (2.7 ms).
   - `LiftForDraw` allocates nothing per frame: its arrays are made in the `ChainState` constructor and it uses
     `Array.Fill`. `LiftedDrivers` is a static `List(8)`, cleared every frame.
   - `DrawnFloor.Read` makes its one closure only when a new map is seen (the B378 rule).
   - There is no LINQ in the per-frame paths.
   - Grid range math clamps its cells. `FloorTris` guards empty sets and non-finite bounds.
   - The code is IL2CPP-safe: no reflection, no dynamic code, no generic virtual methods.
6. **Would the tests fail without each fix?**
   - **The lift.** Yes. The lane's `runs/redgreen3.sh` (`logs/redgreen3.out`) removed the `LiftForDraw` call, and
     `NoDrawnTrainVertexIsUnderTheDeckPlating` went from 0.0000 to 0.1116 (dragged 0.156/0.186/0.206).
   - **UnliftAll and Reset.** Yes, by code. `TheDrawingLiftComesOffWithoutAnotherTick` asserts that the frame-start
     unlift and the pool's `Reset` each leave every joint within 1e-5 of the run without a lift, with the lift
     measured > 0.01 first. With no unlift, the joints keep the lift (> 0.01). I did not run a mutation for this.
   - **Fix 1 (330838949).** Yes. `TheReportOnlySkinFloorSearchesNoFloorInTheGame` fails with the old gate: 147
     floor searches a tick where it expects 0 (`review/test-red.log`, 1 total / 0 passed / 1 failed).
   - **The parent guard.** Only weakly. The guard is red-then-green only in the ignored deck case: old 3.0058/2.8346
     vs new 0.1849/0.2386 dragged. `AHemIsOnTheFloorEveryFrameItIsDrawn` is green with either guard. So no active test
     goes red if the guard is reverted (follow-up 3).

## Fixes

- **330838949** `review(wedding-train-floor): report-only skin floor searches no floor unless counted`. With
  `SkinFloorTurns` off (as it ships), the skin pass's floor searches only fed `LastSkinUnderFloor`, which nothing in
  the game reads (tests and `--cloth-floor-trace` only log it). They now run only when the skin floor turns links or
  the count is asked for (`SkinUnderCount` = `--cloth-floor-trace`; tests set it). The tip `FloorY` is set only for the
  turning floor, which is its only reader (`SkinCeiling`/`TipFloor`; `LiftForDraw` sets its own). Saves 4.4 ms of
  cloth at hiku19. Test: `TheReportOnlySkinFloorSearchesNoFloorInTheGame` (red without the gate, 147 vs 0).
  - This is not a rebuild-and-bench result. In the game the fixed path is exactly the `--no-skin-floor` path: both
    leave `floor` false in `CollideSkin`, which is the switch's only reader. So the `no-skin-floor` row in the table
    below is the after-fix cost.

## Checks (x-left)

- `FFXU_UNITY_HOST=x-left tools/unity.sh check`: compile ok (`review/check.log`).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "ClothChainRulesTests|ClothSideTests|Rooms3DTests"`: ok. It
  selects all 3 classes.
- `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode "ClothChainRulesTests|ClothSideTests|Rooms3DTests"`:
  **89 total / 86 passed / 0 failed / 3 skipped**, matching the lane. The 3 skips are the deck case
  (`review/editmode-1.xml`).
- After fix 1: compile ok (`review/check2.log`). The same filter gives **90 total / 87 passed / 0 failed / 3
  skipped** (`.scratch/unity-EditMode.KImoVQm7.xml`). The 90th test is the new one, and the 3 skips are still the
  deck case. Red check: 1/0/1 (`review/test-red.log`).
- `FFXU_UNITY_HOST=x-left tools/unity.sh build linux64`: Succeeded (0 errors), head 39e8e6428, synced to
  `/data/shared/ffxu-runs/review-wedding-train-floor`.

## Cost (wedding Yuna drawn)

Bench: x-left `--exclusive`, `--devsave=107` (hiku19), `--mods --mods-dir=<copy of walk-model with enabled = true,
walker yuna-wedding>`, `--bench=field --bench-seconds=20`. Main = main-thread work minus present waits, mean/p95, ms.
The "ffxu-dev" rows are build 281 (6e3517b14; ffxu-dev f44120ce6 adds docs only). Every other row is the review
player at 39e8e6428, with the B585 switches named. Scripts: `review/bench.sh`, `review/bench-split.sh`,
`review/bench-base.sh`; JSON in `review/bench/`; summary `python3 -I review/summ.py review/bench`.

| run | frames | main mean/p95 | GPU mean/p95 | cloth | GC KB/frame |
|---|---|---|---|---|---|
| ffxu-dev 1 | 1164 | 11.41/24.82 | 4.55/5.38 | 2.79 | 63.6 (one GC spike) |
| ffxu-dev 2 | 1189 | 9.50/14.56 | 4.51/4.93 | 2.66 | 4.2 |
| B585 all off 1 | 1193 | 10.77/14.59 | 4.37/5.09 | 4.88 | 4.6 |
| B585 all off 2 | 1189 | 10.63/14.25 | 4.64/5.33 | 4.81 | 4.2 |
| **B585 as shipped 1** | 896 | **21.98/23.99** | 4.71/6.03 | **15.58** | 6.0 |
| **B585 as shipped 2** | 895 | **21.99/24.59** | 4.69/5.89 | **15.53** | 37.3 (one GC spike) |
| `--no-skin-floor` (= after fix 1) | 1149 | 16.95/19.28 | 4.45/5.32 | 11.14 | 4.3 |
| `--no-cloth-draw-lift` | 1102 | 17.76/19.94 | 4.46/5.41 | 11.59 | 4.4 |
| `--no-drawn-floor` | 1026 | 19.14/20.81 | 4.49/5.41 | 13.14 | 4.8 |
| `--no-rest-floor` | 979 | 20.06/21.69 | 4.54/5.75 | 14.00 | 5.0 |

- **As shipped vs ffxu-dev:** cloth +12.8 ms, main +11 ms. 896 frames in 20 s is about 45 fps, against 58-60.
- **After fix 1:** cloth 11.1 ms vs 2.7 ms, main 17.0 vs 9.5-11.4 ms. That is still +6-7 ms a frame, so the lane does
  not land yet.
- **GPU (lead's question):** flat. Wedding Yuna's GPU mean is 4.37-4.71 ms in every row, ffxu-dev included. The
  lane's maca01 p95 2.21 → 2.62 and mean +0.13/+0.19 came from runs where B585 did not run at all (Tidus drawn), so
  they are box noise. By code, the lift moves bones before skinning and changes no bounds, draws, vertices or shadow
  casters. The rows with the lift on and off agree within noise (4.69/4.71 vs 4.46).
- **GC:** flat apart from two single GC spikes (ffxu-dev 1 and as-shipped 2); the other rows are 4.2-6.0 KB/frame.

## Follow-ups

0. **Round 3, cost (blocker for landing).** The cloth at hiku19 must come back near ffxu-dev's 2.7 ms (after fix 1 it
   is 11.1). The candidates, all measured above:
   - `LiftForDraw` (4.0 ms): run the per-sample floor search only for links the tick moved, or reuse the tick's
     `FloorUnder` results per link instead of searching again for each of the 566 samples.
   - The drawn floor (2.4 ms): `WalkFloor.TryPlaneUnderIn` scans every gathered walk triangle (1614 at hiku19) for
     each query. Give the gathered set a grid like `FloorTris`, or cache the floor per link between substeps.
   - The rest floor (1.6 ms): `RestOnFloor` re-queries the floor that the last substep already found.
   - The footprint floor (5 extra `FloorUnder` per link per substep, no switch; the "off" run sits 2.1 ms above ffxu-dev, so about that): sample once per tick,
     not per substep.
   - Bench with the recipe in follow-up 5, against ffxu-dev, before asking for review again.

1. **Round 3, deck bounce.** The deck test's joint bounce: `LastBack` 0.0713/0.1247/0.1604 > 0.05, [Ignore]d with the
   limit kept. This is the simulation, not the floor rule.
2. **Round 3, dark wedge.** One dark wedge mid-train at hiku19 u502.
3. **An active assert for the parent guard.** Today the only red-then-green case is the ignored deck test. Add a
   non-ignored case (for example a dragged train over a single plating step) that fails with
   `ParentGuardOld = true`.
4. **Nested chains could over-lift slightly.** A chain rooted under another chain's lifted joint measures `carried`
   from its own `LiftY0`, taken after the parent's lift. It can then add its own lift on top, a draw-only over-lift of
   at most `DrawLiftMax`. This is low risk: the dress's chains hang from the hips, not from each other. It would be
   worth a test if a costume nests chains.
5. **Bench recipe.** Cost runs for replacement-model cloth must turn the walk-model mod on (a `--mods-dir` copy with
   `enabled = true` and the walker chosen, as `review/bench.sh` does), and must read `probe/pose/cloth` as well as
   `pose/actors_total`. Worth a line in `docs/dev-tools.md` and in RULES.
6. **Round 3, walk clip (lead note).** The walk clip's "travelled 0.0" is B588's stick bug (FieldLoopDriver.Idle,
   fix b9c995e61, not yet on ffxu-dev): every stick-driven self-test has travelled 0 units since 12-18. It is not
   this lane's bug. Round 3 should merge ffxu-dev after b9c995e61 lands, then retake the walk clips.

## Owner check

Not yet: do not land. After round 3 brings the cost back: hiku19 (Airship deck) with the walk model on as "Yuna:
wedding dress". Check the fps there first (it should match Tidus within about 1 ms). Then stand still, then walk across the deck plating
and back. The train should lie on the plating without flicker or clipping through it. One dark wedge mid-train near
the deck's drop is known and left for round 3.
