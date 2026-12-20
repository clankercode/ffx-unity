land with follow-ups
reviewed head b30bcb3b8

# Review B577 cloth-round (Opus, high)

Scope: `git diff ffxu-dev...HEAD`. The code is c9946924d, plus the REPORT (e6a677ac4), two merges of moved ffxu-dev (ea2e79276, b30bcb3b8: docs and a REPORT only, no code), and one review fix.

## Fixes

1. 9144bd30a `test(cloth-round): the ragdoll speed-cap test fails without the cap`.
   - `ARagdollsClothIsSpeedCapped` allowed the cap ×2.5 (100/s).
   - On the ffxu-dev rules (no cap) the worst link is 55.2/s, so the test passed without the feature it guards.
   - It now allows the cap ×1.25 (50/s). HEAD gives 35.9/s and passes; the ffxu-dev rules plus the shim fail it (0/1 passed).
   - The test changed; runtime did not, so there were no new player runs.

## Findings by question

1. Per-link floor (788d34b0a, 74bb77cb1): sound.
   - **Rooms with no walk mesh**: `WalkMeshFloor` reads `data?.Walk`. With null or fewer than 3 triangles nothing is published, so the cloth uses the root plane, as on ffxu-dev.
   - **Battle stages and the title**: `Tick(…, battle)` calls `Clear()`. Ragdolls in battle use the plane through the root (ragdoll path).
   - **2D rooms**: the rebuilt room's own floor (`WalkFloor.Set`) wins over the base floor in `Resolve()`. `FloorCut` = `FloorInnerAlpha − 0.001` keeps the cloth floor and the depth-pass clip (`.849`) on one cut; the `TheRebuiltRoomsClothFloorReachesTheCollarTheDepthPassCuts` test pins this.
   - **Stairs and overlapping floors**: `TryPlaneUnderIn` takes the highest triangle at or below the hanging joint's y. `GatherNear` only keeps triangles between root.y − reach and root.y + 1.5 (StepUp). A floor above the joint is never used, and a deck far below doesn't pull the hem down.
   - **Underwater**: the walk mesh is the seabed or path under the swimmer. `OnFloor` only acts when a link reaches the plane, so cloth hanging above it is unaffected. No change from ffxu-dev for swimmers. Not run live, by the no-new-runs rule.
   - **Triangle changes**: the hint triangle is re-checked by `TryTriangleHeightAt` on every call. A link that steps off it gets the next triangle at that x/z. Neighbouring walk triangles share edges, so the height is continuous: no pop. Over a gap, `AHemOverAGapInTheWalkMeshKeepsTheRootFloor` holds the root plane, so nothing snaps through.
   - **Stale triangles**: every level or map change goes through `WalkMeshFloor.Clear`, which calls `ClearBase` and bumps `Version`. Rebuilt-room `Set`/`Clear` also bump `Version`. A `_nearVersion` mismatch forces a regather and resets the `FloorTri` hints.
     - A warp or load in the same room further than ¼ reach also regathers.
     - A warp inside ¼ reach stays inside the gathered area (1.25 × reach), and the hints are re-validated.
     - A load into the same room id still goes through the room teardown. In short: no stale triangle.
   - **0 allocations per frame**, from reading the code:
     - `_nearTris` grows only when a gather needs more room (`Max(48, ×2)`), and `Array.Fill` reuses it.
     - `Tick` passes the existing `cur.World.Level` string.
     - The walk-mesh read allocates once per room, on a FrameWorkers task.
     - No LINQ, lambdas or boxing on the per-frame path (the task lambda lives in its own per-room method).
     - Not measured in a player: no runtime change, no new runs.
   - **IL2CPP**: no reflection, `Emit` or `dynamic`. One local function in setup code. Safe.
2. Bend cap and lever pushes: no new energy.
   - The 45° `ClampCone` runs before collide and floor in each substep, and the velocity is then re-derived from position. A capped link loses the cut-off motion and gains none, so it can't ring.
   - `ADressPanelBendsAsOneSheetWhileSheRuns`: fold p95 90.9 → 61.1° (×1) and 87.6 → 45.0° (×4). Swing 23.1 → 25.2 and 21.6 → 24.8: no extra swing energy.
   - `WalkDepthLimit("c121 ") = 0.55` applies to c121 only. Its comment names the follow-up: the back panel between both shins (8 passes 0.534, 16 passes 0.839).
   - No other limit was loosened: x2_c201 0.60, x2_c026 0.50, x2_c202 0.60, c006 0.96 and `DepthLimit` 0.25 are unchanged.
   - Assertions: `git diff ffxu-dev...HEAD -- '*Tests*'` removes one line, `foreach (var cv in clothVerts)`, rewritten as an index loop. None was weakened; the new census `ArmDepth` is report-only.
   - **New finding (follow-up, not loosened)**: Lulu (c006) legs walk rose from 0.888 (ffxu-dev) to 0.959, against its 0.96 ceiling. It moved 0.888 → 0.931 → 0.959 across the lane's 18:46-19:29 runs, the window in which the bend cap, arm clear and skull rule were added. It passes by 0.001. The REPORT doesn't mention it.
3. Ragdoll scarf: the cap and sleep don't freeze a chain that should move.
   - The 40/s cap applies to velocity relative to the link's origin joint, and only while `Ragdolled`. A falling body carries the whole chain with it, so free fall is not capped; only the flick against the body is.
   - Sleep needs the body still (hips and chest under 0.5/s × scale) and every link under 4/s, for 0.25 s together.
   - A new hit or a body that is still sliding makes `_bodyStill` false, and the chain wakes in the same tick.
   - `ARagdollsScarfLiesOnItsBodyAndSettles`: before, it stayed at 114/s and 0.27 below ground. After, it is 0.00/s and 0.00 below ground.
4. Braids (`SkullLowDepth` 0.25): can't push hair into the face or neck.
   - The rule only decides which leading joints stay rigid with the head. Below 0.25 skull radii under the head joint, a joint counts as head only inside the skull radius rather than the 1.2× hug reach.
   - So it can only release low joints, which sit outside the skull and away from the face; it can't move rest positions.
   - Census crown is unchanged for every outfit: x2_c001 0.017, x2_c201 0.022, x2_c026 0.003/0.004, x2_c202 0.003, c121 0.013, c002 0.031, c003 0.035, c006 0.002, c007 0.000, c004 0.033, c005 0.002.
   - Only c007 (Rikku) gains a chain (5 → 6, braid from 83). Yuna, Lulu, FFX-2 Rikku and HD keep their chain counts.
5. Cost: the like-load comparison is not fair evidence of a gain.
   - main−waits fell 8.34 → 5.19 ms while the build added cloth work. Render and GPU are flat (1.06/1.05, 2.10/2.08).
   - `pose/actors_total`, which holds the cloth, is 0.41 / 0.47 / 0.37 ms: flat within noise.
   - Each build had one run on a shared box, and the REPORT says the second runs track load. The 3 ms drop is load or timing noise.
   - The reading is "no measurable cost change", not "faster". Not re-measured, because no fix changes runtime.
6. Pictures:
   - `sheets/maca01-left-edge-3way.jpg`: partly.
     - Before and old-after show the train's left edge cut or chunked between frames. New-after shows the edge whole.
     - But the pose differs (facing the camera, mid-turn), as the REPORT admits.
     - In the last two new-after frames (314-315) part of the train draws darker or greyed, like a translucent patch. That deserves an owner look (owner check below).
   - `sheets/x1-before-after.jpg`: no. The frames are small and dark and the camera paths differ, so feathers against arms can't be judged. The arm claim rests on `ASwingingArmNeverPassesThroughASprayLink` (whole link 0.15 → 1.00 radii) and the census arms walk (x2_c026 0.322 → 0.286, x2_c202 0.435 → 0.368).
   - `sheets/ragdoll-b6-scarf-before-after.jpg`: yes. Before, the scarf stands up stiff and fanned at 2000 ms and at rest. After, it lies along and beside the body.
   - `census/c121-hem-shin-x1-body.jpg`: roughly. Fewer frames show the shins through the hem seam, but the panels between the legs remain (the follow-up). It agrees with 0.959 → 0.536 but doesn't prove it alone.
7. Fail-first: the REPORT's claim is inaccurate, though the real result is stronger.
   - "65/67, two tests" came from run jf8MQtZz (19:29). In that run c121 was already 0.536, so the lever-up change was in, and only the 0.55 ceiling and the lever test's baseline were missing. It was not a before run.
   - The true fail-first: rule files (ClothChains.cs, ClothSkinLegs.cs, FfxuRoomFloor.shader, StateView3D.cs, RebuiltRoom.cs) reverted to ffxu-dev locally. An inert shim declared the new knobs so the tests compile, and `FloorCut` was set to .999 (the old core-only floor).
   - Result: **346 total, 336 passed, 10 failed, 0 skipped** (xml o6zlLiny). The 10 failures:
     - census `OutfitChainsKeep…` (c121 0.971 > 0.55; c007 braid starts below 83)
     - `SkinBelowAShortLinkIsPushedByTheLinkAbove`
     - `ADressPanelBendsAsOneSheetWhileSheRuns` ×2
     - `AHemRestsOnTheFloorUnderItNotThePlaneUnderTheFeet` ×2
     - `ARagdollsScarfLiesOnItsBodyAndSettles`
     - `ASwingingArmNeverPassesThroughASprayLink`
     - `TheRebuiltRoomsClothFloorReachesTheCollarTheDepthPassCuts`
     - `TheRoomFloorHasAnUnderFloorDepthPassAndStillNoSceneDepth`
   - `ARagdollsClothIsSpeedCapped` passed there, which led to fix 1. After the fix it fails on the old rules too.
   - Tree restored with `git checkout HEAD`; the shim was deleted.

## Checks (local, `nice -n 15`, census cache set; 15-18 GB available)

- At e6a677ac4: `tools/unity.sh check`: FFXU compile ok. `check-test-filter --base ffxu-dev`: ok, selects all 5. EditMode "Cloth|WalkModel|Ragdoll|Wedding|Rooms3D": **346 total / 346 passed / 0 failed / 0 skipped** (xml 7XQEjyqZ).
- After fix 1 (9144bd30a, before the docs-only merge b30bcb3b8): check: FFXU compile ok; filter: ok, selects all 5; EditMode **346 total / 346 passed / 0 failed / 0 skipped** (xml 694vYGwP).
- Fail-first, old rules: 346 / 336 / 10 / 0 (above). Speed-cap test alone on the old rules after fix 1: 1 / 0 / 1 / 0.
- Census needs `FFXU_HD_CENSUS_DIR`, which `unity.sh` doesn't forward to x-left (`remote_env`). On x-left the census test skips, so these runs were local. One x-left check queued behind another lane's BuildLinux64 and was stopped.
- No player runs: no fix changes runtime.

## Follow-ups

1. Lulu (c006) legs walk 0.959 against the 0.96 ceiling (up from 0.888). Find which of bend cap, arm clear or skull rule moved it, and win back the margin.
2. c121 back panel between both shins (the lane's own follow-up; ceiling 0.55).
3. maca01 new-after frames 314-315: part of the train draws darker or greyed. Check whether that is the under-floor depth pass clipping or a shading change.
4. `tools/unity.sh` `remote_env` should forward `FFXU_HD_CENSUS_DIR`, or x-left should get the cache, so census tests stop silently skipping there.
5. Cost: re-measure with paired, interleaved runs at matched load before quoting any main-thread gain; quote `pose/actors_total` for cloth.
6. The lane's other follow-ups stand: the walk self-test leader never moves; the hiku02 hem.
7. Process: a fail-first should be run against the base branch's rules, not a mid-lane tree.

## Owner check

In a build, try these:
- Macalania (maca01): walk Yuna in the wedding dress along the left edge. The train edge should stay whole, with no flicker and no dark patch.
- Bevelle: run with the feathered outfit. Feathers should stay out of the swinging arms.
- Battle: let Rikku get KO'd. Her scarf should lie on her body and settle, not stand up.
- Zanarkand or anywhere with Rikku: her braids should hang and swing from below the head.
- Lulu walking: her skirt shouldn't cut her shins more than before.
