ready 1993dc44

# B194 hd-sleeves: report

Owner bug (2026-12-10 02:22, kino07, Third camera, Remastered, high-detail on): "Yuna's sleeves are out", i.e. no
cloth physics. The cloth drew in its bind pose (the shape it was modelled in, sticking out stiffly).

## Causes

1. **Characters the game culled for its own camera run no cloth at all.** In FFXU's own camera modes (Third,
   Free, First), FFXU also shows characters that the game's camera does not see (lane B35 camera-cull). The game
   skips cloth for actors it does not draw (`_ClothBase=0`), so those characters' cloth (c00x and swapped c10x alike)
   drew in bind pose. This was the owner's case: in kino07's Third camera, Yuna stands outside the game's frustum.
   This is the cause behind almost every census hit (table below).
2. **Eight c10x cloth parts have no c00x counterpart,** so the game's cloth can never be transferred onto them:
   c102 (Yuna) m0p6/10/11/12/18/19 and c104 (Kimahri) m0p5/10. They were bind pose even when the game draws the
   character. This is kami01's before-census (no culled actors there).

## Fix (class-wide, C# only, no native change)

Line numbers are at 1993dc44.

- **`Runtime/Effects/ClothFallback.cs` (new): a C# position-based cloth** for any cloth surface the game leaves
  unsimulated.
  - Pins: vertices with COLOR_0 red ≤ 0.3 (the game's own pin rule, :176), plus auto-pins at the bone end for pieces
    with no pin (:328).
  - Constraints: edge lengths, tethers to the nearest pin (:309/:960), and capsule collision against the body bones
    (:975), so cloth never goes through the body. 6 iterations (:58), plus an edge pass after collision.
  - Clock: steps on the game clock with substeps of at most 1/60 s and at most 8 a frame (`Advance`, :803), so it is smooth at ×1/×2/×4
    and any frame rate. Pinned slots are interpolated every drawn frame; nothing runs at 30 Hz. It snaps on cuts and
    teleports and settles from the game's last pose.
  - Writes the same atlas texels the game's cloth fills (2n prev / 2n+1 cur), so `ClassicCloth` draws it unchanged.
  - Builds on B198's per-bone pin cache and B201's texel cache (merged, both sides kept).
  - Zero GC per frame: every array is allocated once per surface (`Allocate`, :646).
- **`Runtime/Effects/ClothFallbackJob.cs` (new): the per-frame step as one Burst job over every surface.**
  - The main thread poses each surface (`ClothFallback.PoseNow`, :691: skin matrices, scale, body capsules); one
    `IJobParallelFor` (`StepJob`, :187) skins, tests for warps, integrates, solves and measures all surfaces at once
    (`Run`, :69). Starts, cuts, warps and non-finite results go back through the managed `Start` (`AfterJob`, :841).
  - Native buffers are persistent, grown in powers of two, and freed on quit and assembly reload (:169/:171), so
    the step allocates nothing per frame.
  - EditMode `TheBurstStepMatchesTheManagedStep` checks the job against the managed step (swing, capsule, pause,
    warp: max difference < 0.01); `FortySurfacesStepCheaply` steps 40 surfaces in under 5 ms.
- **`Runtime/Effects/ClothView.cs`: when the C# cloth runs.**
  - Classic surfaces: `(forced || !a.Drawn && GameStateView.OwnCamera) && TryFallback` (ClothView `TickActor`).
  - Swapped c10x surfaces: `(forced || !a.Drawn && GameStateView.OwnCamera || !transfers)` (`TickSwappedActor`).
    `!transfers` is cause 2. Both gates need FFXU's own camera (review item 2), so the game's camera, including
    B159's wider-viewport actors there, runs only the game's cloth.
  - Steps every drawn frame (`StepFallbacks`, :649; called at :368 and :508).
  - **Hand-off without a pop:** when the game starts drawing the character again, the C# pose blends into the
    game's cloth over 6 updates (`ClothView.AfterGame` :611 → `ClothFallback.GameDrew` :484, `BeginHandoff`/`BlendInto` :1084/:1100).
  - `--no-cloth-fallback` turns the C# cloth off. `--cloth-fallback-force=c001,...` forces it on characters the game
    draws (for measuring against the game's own cloth).
  - **Off screen (efabadf2):** a character outside the drawing camera's view is neither posed nor stepped. The test
    is B35's own: `GameStateView.InPaddedFrustum` (a 70-unit box round the actor's root) against the frustum of the
    camera that draws the frame. Meanwhile it draws skinned (unseen) and stops running. The first frame it is back in
    the box starts again in that frame, like a cut or a warp: from the game's last cloth when it is fresh, otherwise
    settled under gravity (36 steps of 1/30 s), with no velocity, so nothing pops or flies. `--no-cloth-cull` turns it
    off for A/B runs. A cut frame never culls.
    - EditMode `ComingBackOnScreenSettlesInOneFrame`: the body walks 30 units while unseen. The first frame back
      restarts (snapped), edges ≤ 1.1×, speed < 1, every slot at the body; the next frame keeps its length.
    - Live: the orbit census (12 camera turns of 30° in Third and Free) counts re-entries and checks no wild slot
      (< 400 units/s) and < 1 % stretched edge-steps while turning away and back.
  - **Stalls (efabadf2):** substeps stay at most 1/60 s. A frame simulates at most 8 substeps (`MaxStepSeconds` =
    8/60 s, `StepSeconds`, `Substeps`, applied in `Advance` and in the job's `Dt`). A longer frame below the 0.35 s
    cut drops the rest (the cloth runs a little slow through the stall); from 0.35 s on it starts again from the
    game's pose, as a cut does.
    - Before: a 0.3 s frame ran 8 substeps of 37 ms.
    - EditMode `AHalfSecondFrameNeverStepsMoreThanASixtieth` (0.5, 0.3, 0.134, 1/30, 1/144 s: every substep
      ≤ 1/60 s, ≤ 8 substeps) and `StallFramesStepAtMostTheSubstepCap` (16 frames of 0.3 s hang within 0.35 units
      of a smooth 60 fps run; the job caps too).
- **`Runtime/Look/ModelDetail/HighDetailClothRetarget.cs`: `FallbackTopologies`,** the census of every c10x cloth
  part as the C# cloth builds it.
- **`Runtime/Cameras/CameraModes.cs`:** a check's `CloseUp` camera now holds over the own camera modes, so close-up
  pictures can be taken in Third (test-only use).
- **Party hair (folded in, cheap):** `Runtime/Look/Hair/PartyHairRuntime.cs:174` skipped `Hidden != 0` characters even
  in own cameras. It now skips them only in the game's camera, so a camera-culled party member's hair moves too.
- **Why C# and not Lua:** this runs every frame over thousands of vertices on the atlas the shader reads. It must
  allocate nothing and is tied to ClothView's texel layout. Lua would add per-frame marshalling and GC for no gain,
  and there is no setting or UI here to mod.

- **Review-round fixes (after r11):**
  - **Coming back on screen restarts from this frame's skin**, not from the game's cloth texels. Those texels date
    from before the cull and may be somewhere else (`ClothView` marks the surface `Reentry`; `AfterJob(…, fresh)`
    lets `Start` use the game's texels only when the game wrote them this update). A cut while drawn still starts from
    the game's cloth up to 3 updates old. On every restart prev = cur (`Write` puts one value in texels 2n and
    2n+1; `Start` copies Skin into SkinPrev).
  - **Hard gates:** in the orbit census, no edge over 1.5× in the frame a surface comes back on screen, and none over
    3× while orbiting; `ComingBackOnScreenSettlesInOneFrame` holds the same 1.5×.
  - **Welded and near-welded edges are left out of the stretch measure** (`ClothFallback.WeldedBind` = 0.01 bind
    units, in `Measure`, in the Burst job's measure and in the trace). r12's 700-1900× orbit peaks were all on
    zero-length edges of c004 (two vertices at one point, 0.003 apart). A first try floored the rest length at 0.1
    instead; c001's shortest real edge is 0.140, so a floor would have hidden real stretch, and it was dropped.
    The solver itself was already safe on such edges: both solvers skip an edge shorter than 1e-7 before dividing,
    the tether and collision steps guard their divides, and nothing normalizes a zero vector
    (`AWeldedPairStaysFiniteForAHundredFrames`).
  - **The warp rule is pin speed over game time** (it was a fixed 40-unit jump). A frame snaps (restarts the surface
    from this frame's skin) when the fastest pin moved more than max(4, 600 × dt) bind units, dt being the frame's
    elapsed game time before the 133 ms step cap; while paused (dt 0), more than 40. 600 units/s is the free slots'
    own speed cap (`MaxSpeedBind`), so anything slower the cloth can follow. One threshold, 600; nothing uses 150.
    Exact rule:
    - `ClothFallback.cs:92` `PinJumpBind(gameDt) = gameDt > 0 ? max(PinJumpMinBind 4, MaxPinSpeedBind 600 × gameDt)
      : TeleportBind 40` (constants :64/:71/:73).
    - Managed: `ClothFallback.cs:816` in `Advance`, `if (st.PinMove > PinJumpBind(dt)) snap = true;`, where `PinMove`
      is the farthest pinned slot's move this frame in bind units and `dt` the uncapped game dt (the step uses
      `StepSeconds(dt)` separately).
    - Burst: `ClothFallbackJob.cs:235` in `StepJob.Execute`, `if (r.PinMove > ClothFallback.PinJumpBind(t.GameDt))`
      → `NeedsStart`, with `GameDt = Math.Max(0f, BatchDt[k])` uncapped at `ClothFallbackJob.cs:129` (`Dt` is the
      capped step).
    - `TheWarpRuleIsPinSpeedOverGameTime` asserts the function's values at the edges and the snap/no-snap outcome on
      each side of the limit in both solvers, and that both read the same `PinMove`; not a side effect.
    - **Stalls over 0.35 s: the stall rule fires first, the warp rule never sees them.** ClothView's clock
      (`FallbackClock`, `ClothView.cs:579`) passes the frame's elapsed game time through `ClothFallback.ClockStep`
      (`ClothFallback.cs:81`): over `CutSeconds` 0.35 s (or backwards) it returns dt 0 and `cut`. The cut goes to
      `StepFallbacks` and marks every surface's task as a start (`ClothView.cs:694`), so the Burst job returns
      `NeedsStart` before its warp test (`ClothFallbackJob.cs:229`, ahead of :235) and the managed `Advance` snaps
      (`snap`, `ClothFallback.cs:818`). On bvyt09's 2.15-2.26 s CdReadSync stall the warp rule alone would allow
      1,290-1,356 units; it is never asked. Between 1/60 s and 0.35 s the warp rule is the only guard (205.8 units at
      343 ms). `AStallOverTheCutLimitRestartsBeforeTheWarpRule` (new) drives the same path: `ClockStep(2.2)` is a cut
      with dt 0 (and 0.34 s is not; −0.01 s is), then a 1,000-unit pin jump restarts both solvers clean at the body.
      The older `AStallWithAPinJumpSnapsInBothSolvers` was replaced by `TheWarpRuleIsPinSpeedOverGameTime` and covered
      only the sub-0.35 s case. Game time, so ×1/×2/×4 alike; a stall's motion is divided by the stall's game time. In
    kino07's 343 ms stall that allows 205.8 units.
  - **The wild-slot check is slip, not speed** (after r18). r18's kino07 ×2 trace showed the 564-576 units/s "wild
    slot" was c002's whole body running in the scene event: every pin moved 72-74 units in each of two 139-142 ms
    updates (about 520 units/s of game time, under that frame's 83-85-unit warp limit, so correctly not a warp).
    The cloth trailed the skin by at most 9.6 units with stretch ≤ 1.5. A slot's absolute speed counts the body's
    motion; `State.MaxSlip` is each free slot's speed against its anchor pin's skin velocity (the same `va` the
    step follows), measured at the end of the step in both solvers (`ClothFallback.cs:938`,
    `ClothFallbackJob.cs:317`/:239). Both numbers for the kino07 ×2 slot: r18 absolute 564-576 units/s (slip was
    not yet measured; the trace shows 72-74-unit pin moves per 139-142 ms update, so the body carried it); r20, same
    run on the new build: absolute 613 units/s, slip 113 units/s, fastest pin 531 of 600. Slip still catches a real
    wild slot: `AFlungSlotWithStillPinsIsAWildSlot` (new) holds the pins still and flings one hem slot 20 units,
    and both solvers read slip far over 400 (numbers in Checks); a 0.2-unit nudge reads under it. The self-test's "no wild slot" checks use it with the same 400 limit
    (`ClothView.FallbackPeakSlip`); the absolute speed stays in the log.
  - **Hand-off re-cull (review item 1):** `ClothFallback.GameDrew` (called from `ClothView.AfterGame`) clears
    `HasGame` when a hand-off starts and records the game's texels only once the game has held the surface through
    all 6 hand-off updates. The game restarts its cloth from the bind pose, so a re-cull inside the hand-off now
    settles from the skin instead of starting from that stiff shape.
  - **Classic and the game's camera (review item 2):** the not-drawn fallback runs only in FFXU's own cameras
    (`GameStateView.OwnCamera`); see Classic.

## Census

EditMode census over all 8 c10x GLBs (`ClothFallbackTests`): 147 cloth parts, 58 via transfer from c00x, all 147
with a C# cloth, 40 pinned at their bone end.

| Model | Before | After |
|---|---|---|
| c101 | 4 parts, 4 via transfer | unchanged |
| c102 | 17 parts, 11 via transfer, **6 none** | 6 on the C# cloth |
| c103 | 5 parts, 5 via transfer | unchanged |
| c104 | 16 parts, 14 via transfer, **2 none** | 2 on the C# cloth |
| c105 | 2 parts, 2 via transfer | unchanged |
| c106 | 7 parts, 7 via transfer | unchanged |
| c107 | 10 parts, 10 via transfer | unchanged |
| c108 | 5 parts, 5 via transfer | unchanged |

All 8 c00x models (5, 17, 8, 13, 4, 16, 13 and 5 parts) are all game cloth, with the C# cloth taking over when
camera-culled.

Edge lengths (bind units) per model, from the same census (`EveryPartyClothPartIsDriven`). Edges shorter than
`WeldedBind` (0.01) are left out of the stretch measure: the solver keeps them, and even stretched to the 3× orbit
gate such an edge opens at most a 0.02-unit gap, under a pixel at any camera.

| Model | Edges | Left out (< 0.01) | of them welded (< 1e-4) | Measured < 0.02 | Shortest measured |
|---|---|---|---|---|---|
| c001 | 320 | 0 | 0 | 0 | 0.1401 |
| c101 | 349 | 0 | 0 | 0 | 0.1401 |
| c002 | 1428 | 0 | 0 | 0 | 0.0304 |
| c102 | 1727 | 0 | 0 | 0 | 0.0621 |
| c003 | 1720 | 0 | 0 | 0 | 0.1060 |
| c103 | 1324 | 0 | 0 | 0 | 0.1060 |
| c004 | 1405 | 0 | 0 | 0 | 0.0696 |
| c104 | 2995 | 52 | 48 | 0 | 0.0383 |
| c005 | 776 | 0 | 0 | 0 | 0.1287 |
| c105 | 317 | 0 | 0 | 0 | 0.1287 |
| c006 | 1237 | 0 | 0 | 0 | 0.0205 |
| c106 | 2015 | 48 | 0 | 280 | 0.0101 |
| c007 | 982 | 0 | 0 | 0 | 0.0496 |
| c107 | 960 | 2 | 0 | 22 | 0.0118 |
| c008 | 992 | 0 | 0 | 0 | 0.0664 |
| c108 | 1326 | 0 | 0 | 0 | 0.0664 |

The orbit's 700-1900× readings in r12 were on c104's 48 welded edges (the trace names the actor's model, c004; only its high-detail model c104 has welded edges). c106 (Lulu's skirt) has a run of short real edges, 48 under 0.01 and 280 under 0.02, so there is no clean gap to cut at; the cut-off's blind spot is bounded instead (above), and the census fails if more than 5 % of a model's edges are left out (c106: 2.4 %).

Live census: x-left, high-detail on, Remastered, a full turn in each own camera mode. It counts surface-frames of
shown characters whose cloth is in bind pose (before = `--no-cloth-fallback`).

| Devsave | Room | Before (bind-pose surface-frames) | After |
|---|---|---|---|
| 44 | kino07 (owner's room) | Third 16568, Free 16720 | 0, 0 |
| 30 | luca01 | 2180 | 0 |
| 29 | lchb08 | 1738 | 0 |
| 52 | kami01 | 3496 (cause 2: c102/c104 parts with no game cloth) | 0 |
| 73 | bvyt09 | Third 11745, Free 11826 | 0, 0 (846/846 and 854/854 culled surface-frames driven) |
| 11 | bsil01 | Third 18228, Free 18354 | 0, 0 |
| 71 | bvyt04 | 0 (2D room, no shown 3D party) | 0 |

Six rooms with 3D characters and one 2D room; every bind-pose hit is gone after the fix.

## Accuracy against the game's own cloth (C# cloth forced on characters the game draws)

Method: `--cloth-fallback-force` runs the C# cloth on characters the game draws and simulates, so both are known
for the same frame. Each sample is the distance (in bind units) of a free cloth slot from where the game's cloth
puts it: once for the C# cloth, once for the bind pose (the bug). Each pass walks left, walks back and stands.

| Run | Speed | C# cloth mean (p95) | Bind pose mean (p95) | Result |
|---|---|---|---|---|
| r6 kino07 (devsave 44) | ×1 | 0.53 (1.90) | 0.72 (3.77) | ok |
| r6 kino07 | ×2 | 0.53 | 0.76 | ok |
| r6 kino07 | ×4 | 0.52 | 0.66 | ok |
| r7 kino07 | ×1 | 1.37 (9.86) | 2.03 (10.25) | mean better, p95 check missed |
| r7 kino07 | ×2 | 1.14 (2.83) | 1.12 (3.17) | equal mean, p95 better |
| r7 bvyt09 (devsave 73) | ×1 | 1.95 (4.76) | 1.48 (4.79) | **worse** |
| r7 bvyt09 | ×2 | 1.57 (3.97) | 1.43 (4.97) | mean worse, p95 better |
| r7 bvyt09 | ×4 | 1.81 (10.36) | 2.66 (10.55) | better |
| r9 kino07 (final build) | ×1 | 1.30 (9.37) | 1.89 (9.79) | mean better, p95 check missed |
| r9 kino07 | ×2 | 1.03 (2.65) | 1.04 (3.49) | ok |
| r9 kino07 | ×4 | no samples | no samples | room event (see below) |

Per character (r7 means, C# cloth vs bind pose):
- **Lulu c006** (long skirt, kino07): 3.15 vs 5.54. Much better; the bug is worst here.
- **Yuna c002** (sleeves, kino07): 0.95 vs 1.41 at ×1, 0.98 vs 1.35 at ×2. Better: this is the owner's case.
- **Yuna c002** (bvyt09): 1.95 vs 1.48 at ×1, but 1.20 vs 1.43 at ×4.
- **Auron c003 and Seymour c008**: 0.85 vs 0.67 and 0.36 vs 0.27. Their cloth barely leaves the bind pose in the game,
  so the C# cloth's own swing reads as a small "miss".

**What this means:** the C# cloth is its own solver, not a copy of the game's. Where the game's cloth moves a lot
(skirts, long sleeves while walking), ours is far nearer than the bind pose. Where the game's cloth barely moves
(short cloth, or bvyt09, where the room ran at 2-20 fps with 100-2800 ms host stalls), it can sit about 0.5 bind
units further from the game's than the bind pose. In those cases the bind pose already looks right, and it is not
the reported bug. The "C# cloth beats the bind pose" self-test check is therefore not met in every room; this is in
Follow-ups. The kino07 ×4 pass got no samples in r7 and again in r9, even with 07d204bf's shorter walk: the room
runs its own event there (voice, a c102 motion load, `Native_SetModel`, host updates at 2-4 fps), so the party is not
on the field for those seconds. ×4 is covered by r6 kino07 and r7 bvyt09 (better than the bind pose at ×4).
r9 per character at kino07 ×1: Yuna 0.96 vs 1.44, Lulu 3.15 vs 5.55, Auron 0.85 vs 0.68, Seymour 0.36 vs 0.27.

## Pictures and clips

All in `.scratch/hd-sleeves/pictures/`, taken on x-left in the Third camera, Remastered, high-detail on.
- **Strips (one picture per character: before / the game's own cloth / after):**
  - `c002-c102-before-game-after.png` (Yuna, kino07, devsave 44: the owner's case)
  - `c001-c101-...` (Tidus), `c003-c103-...` (Auron), `c006-c106-...` (Lulu): kino07, devsave 44
  - `c004-c104-...` (Kimahri): bvyt09, devsave 73
- **Stills, left and right side:** `sleeves44/<model>-{left,right}-{before,game,after}.png` and `sleeves73/...`.
  - "before" is `--no-cloth-fallback` on a camera-culled character: sleeves and skirt stick out stiffly in bind pose.
  - "game" is the game's own cloth, with the character drawn by the game.
  - "after" is the C# cloth: it hangs like the game's.
- **Walk and turn close-up clips, 60 fps:** `sleeves44/<model>-walk-{before,after}.mp4` (frames in the folders of
  the same name), for c001/c002/c003/c006, and `sleeves73/c004-c104-walk-{before,after}.mp4`. Before, the cloth is
  frozen in bind pose; after, it swings with the walk and turn and settles.

## Live switches

The self-test switches high-detail off/on and Classic/Remastered (F7's live-look path) repeatedly while the C# cloth
is forced on every party member, then lets the cloth settle.
- **kino07 (devsave 44, r7):** stretched over 1.3× in 0.08 % of edge-steps (peak 1.42), peak slot speed 13 units/s,
  0 surfaces left skinned afterwards.
- **bvyt09 (devsave 73, r7):** 0.13 % (peak 1.70), peak speed 21 units/s, 24 surfaces on the C# cloth, 0 skinned.

No stale state: every switch rebuilds the cloth bindings (ClothView's revision check), and a new surface starts from
the game's current pose (`Start`, settled). No wild vertices: the "wild slot" limit is 400 units/s, and the peak was
21.

## Cost

x-left, exclusive GPU, devsave 44 (kino07), Third camera, Remastered, high-detail on, full party of 5 shown. The game
culls most of them, so 38 surfaces (2387 free slots) run on the C# cloth. 20 s per pass, alternating off/on
(off = `ClothFallback.Enabled=false`, the bug). Main work is main-thread time minus present waits.

Final build (r9, 6ba4403e):

| Pass | Main work mean (p95) | Render thread mean (p95) | GPU mean (p95) | Cloth tick mean (p95) | Cloth GC B/frame mean (p95) |
|---|---|---|---|---|---|
| off-1 | 4.625 (7.317) | 1.006 (1.422) | 3.911 (4.191) | 0.105 (0.742) | 0 (0) |
| on-1 | 6.927 (8.042) | 1.012 (1.411) | 4.170 (4.212) | 1.837 (1.437) | 0 (0) |
| off-2 | 4.350 (6.872) | 1.022 (1.372) | 3.837 (4.200) | 0.102 (0.706) | 0 (0) |
| on-2 | 4.847 (7.158) | 1.056 (1.378) | 4.147 (4.211) | 0.718 (1.297) | 0 (0) |

All times in ms.
- **Steady state (on-2 against off-2):** main +0.50 ms (p95 +0.29), render +0.03, GPU +0.31 mean (+0.01 p95). The GPU
  cost is the 38 cloth surfaces now drawn moving rather than static. Cloth tick +0.62 ms for 38 surfaces and 2387
  slots.
- **on-1:** the first switch-on starts every surface at once (topologies, settle). Its mean carries that one-off
  spike, but its p95 (cloth 1.437) is in line with on-2. r7 with the same code measured on-1 at main 4.852, cloth
  0.721, so this spike varies from run to run.
- **Before the Burst job (r6, the managed solver):** main 4.09 → 11.68 ms (p95 6.42 → 16.45), cloth tick 7.1 ms.
  The job cut the cloth tick by about 10×.

With the off-screen skip and step cap (r11, efabadf2), same set-up. The Third camera now sees 13 of the 38
surfaces (602 free slots); the rest sit off screen and are skipped:

| Pass | Main work mean (p95) | Render thread mean (p95) | GPU mean (p95) | Cloth tick mean (p95) | Cloth GC B/frame mean (p95) |
|---|---|---|---|---|---|
| off-1 | 3.943 (6.362) | 1.012 (1.341) | 3.605 (4.185) | 0.094 (0.666) | 0 (0) |
| on-1 | 4.279 (6.586) | 1.047 (1.358) | 3.865 (4.212) | 0.405 (0.972) | 0 (0) |
| off-2 | 3.973 (6.352) | 1.029 (1.361) | 3.651 (4.199) | 0.098 (0.687) | 0 (0) |
| on-2 | 4.285 (6.656) | 1.047 (1.370) | 3.883 (4.211) | 0.404 (0.976) | 0 (0) |

- **Steady state (on-2 against off-2):** main +0.31 ms (p95 +0.30), render +0.02, GPU +0.23 (p95 +0.01), cloth
  tick +0.31 ms, 0 B GC. Compared with r9 (+0.50 main), the skip saves about 0.2 ms here. The whole effects + cloth
  tick is now 0 B in every pass, on-1 included.
- **on-1 no longer spikes** (4.279 against r9's 6.927), because the first switch-on starts only the surfaces on
  screen.

**bvyt09: is our cloth behind the low frame rate? No** (lead question). r10, same player, same box (x-left,
exclusive), devsave 73 (bvyt09), Third camera, Remastered, high-detail on, 3 party, 27 C# surfaces (2094 free slots):

| Pass | Main work mean (p95) | Render thread mean (p95) | GPU mean (p95) | Cloth tick mean (p95) | Cloth GC B/frame |
|---|---|---|---|---|---|
| off-1 | 2.679 (4.234) | 0.914 (1.244) | 2.928 (4.359) | 0.058 (0.465) | 0 |
| on-1 | 3.248 (4.752) | 0.923 (1.265) | 3.301 (4.391) | 0.588 (0.980) | 0 |
| off-2 | 2.722 (4.320) | 0.889 (1.240) | 2.964 (4.360) | 0.061 (0.481) | 0 |
| on-2 | 3.273 (4.791) | 0.927 (1.268) | 3.335 (4.391) | 0.591 (0.989) | 0 |

The game ran its steady 30 updates/s in all four passes (`Framerate = 29.97` lines), cloth on or off; the C# cloth
adds +0.55 ms main and +0.37 ms GPU there. The 2-20 fps of the r7/r8 bvyt09 runs comes from the game's own host
stalls while it loads (`CdReadSync`/`Ch_ReadSync`, 2154 ms in r10's update 32; `Native_SetModel`/`TkCh_Allocate2`
in r9 kino07), not from our cloth. Those stalls did feed the old solver 0.1-0.35 s steps in 8 long substeps, which
is likely part of bvyt09's drape gap; the step cap above removes that.

r11 (efabadf2, with the off-screen skip and step cap), same run: all 27 surfaces stay on screen in bvyt09, so the
skip saves nothing there. on-2 against off-2: main +0.61 ms (p95 +0.60), render +0.03, GPU +0.41 (p95 +0.04), 0 B
GC, with the same steady 30 updates/s.

- **GC:** measured around the effects + cloth tick in the player (`AllocCounter`, Boehm total on Mono).
  - **r8 (before the fix):** C# cloth off, mean 7 B (p95 48 B) a frame; on, 48 B (p95 48) every frame.
  - **Suspect:** the atlas upload runs every drawn frame with the C# cloth on, but only once per game update without
    it. The upload now copies into the texture's own `GetPixelData` NativeArray (`ClothView.CopyToTexture`,
    ClothView.cs:554) instead of `SetPixelData(T[])`.
  - **EditMode:** the whole C# step (pose, Burst job, hand-back) allocates 0 B over 20 warm frames of 40 surfaces
    (`FortySurfacesStepCheaply`). `TheAtlasCopyAllocatesNothing`: the copy is 0 B, but so is SetPixelData in the editor,
    so the editor does not confirm the suspect.
  - **Player after the fix (r9):** cloth tick 0 B a frame (mean and p95) in every pass, C# cloth on or off. The
    whole effects + cloth tick is also 0 B, apart from one rare effects-side allocation in on-1 (mean 56, p95 0).
    The 48 B a frame is gone, so the atlas upload was the cause.

## Classic

Classic look (devsave 44, `--look=classic`, high-detail off): before, Third 14858 and Free 14824 bind-pose
surface-frames; after, 0 and 0 (2125/2125 and 2145/2145 surface-frames driven by the C# cloth). Classic in FFXU's own
cameras had the same bug, because the game never simulates cloth for characters it culls.

**Decision:** the C# cloth also runs in Classic, but only for characters the game does not draw, and only in
FFXU's own cameras (`!a.Drawn && GameStateView.OwnCamera`). The own cameras are FFXU's addition, so the game has no
behaviour there to keep. In the game's camera nothing changes for c00x models: the gate is false even for B159's
wider-viewport actors (the review's item 2), so the game's own cloth is all that runs, as before. In Remastered with
high-detail models the game's camera still drives the eight c10x parts that have no c00x counterpart (cause 2,
`!transfers`); Classic has no such parts. `--no-cloth-fallback` restores the old behaviour exactly.

## Checks

- `tools/unity.sh check`: compile ok (r21, on the final code).
- `tools/unity.sh test EditMode "Cloth|HdFaces|ModelDetail|Hair|LookSwitch"` with `FFXU_HD_CENSUS_DIR` set (the
  GLB census tests run): r21 76 tests, 76 passed, 0 failed, 0 skipped.
  - `TheBurstStepMatchesTheManagedStep`: Burst and managed steps agree within 0.01 over 240 frames (swing, capsule,
    pause, warp).
  - `FortySurfacesStepCheaply`: 40 surfaces (2560 free slots), 0.371 ms a frame, 0 B over 20 warm frames.
  - `TheAtlasCopyAllocatesNothing`: 0 B.
  - `ComingBackOnScreenSettlesInOneFrame`: hard gate, max edge ≤ 1.5× in the frame back on screen.
  - `ComingBackOnScreenIgnoresOldGameCloth` (**changed during review**): it first checked "a cut while drawn starts
    from the game's cloth" by distance (more than 50 units from the body, then "leans toward −x"). Both failed for
    the wrong reason: the tethers pull the cloth back to the body within its 4 reconcile steps, so where it ends up
    says little about where it started. It now asserts where the restart started, with `State.StartedFromGame`
    (set in `Start`), in four cases: back on screen with texels 2 updates old → not used (and every slot within
    10 units of the body, stretch ≤ 1.5); a cut while drawn, 2 updates old → used (and held within 10 units by the
    tethers); a cut with texels 4 updates old → not used; back on screen in the update the game wrote them → used.
    This proves the selection rule directly, which the distance checks only inferred.
  - `TheWarpRuleIsPinSpeedOverGameTime` (new): the limits (205.8 at 343 ms, 10 at 1/60 s, 4 at 1 ms, 40 paused),
    then in both solvers, which must agree: a 343 ms stall moving 200 units (583/s) is simulated and 212 units
    (618/s) snaps; one 60 fps frame moving 9.5 units is simulated and 15 (900/s) snaps. Each case first runs 30
    frames of a 400 units/s run (faster than a walk; a chocobo stand-in) that must never snap; a snap must start
    with no stretch.
  - `AWeldedPairStaysFiniteForAHundredFrames` (new): two free slots at one point, 100 frames of swinging in both
    solvers, every slot finite, no restart from a non-finite step.
  - `AZeroLengthEdgeDoesNotReadAsAHugeStretch` (new): a sheet whose last row repeats the one before reads < 3×.
  - `ARecullDuringTheHandoffDoesNotStartFromTheGamesRestart` (new, review item 1): the game draws again with
    bind-pose texels; during the hand-off `HasGame` stays false, and a re-cull 2 updates in restarts from the skin
    (`StartedFromGame` false, every free row hanging). A surface the game held for all 6 updates keeps its texels.
  - `ABodyRunningFastIsNotAWildSlot` (new): a sheet carried at 500 units/s moves at 501 units/s but slips 3.1
    units/s against its pins; both solvers agree on slip each frame.
  - `AFlungSlotWithStillPinsIsAWildSlot` (new): pins still, one hem slot flung 20 units: slip 1071 units/s in
    both solvers (limit 400); a 0.2-unit nudge reads 10 in both.
  - `AStallOverTheCutLimitRestartsBeforeTheWarpRule` (new): a 2.2 s stall is a cut (dt 0) before the warp rule
    (which would allow 1,320 units); a 1,000-unit pin jump restarts both solvers clean at the body.
  - `EveryPartyClothPartIsDriven` (census): per model, the edges left out of the stretch measure and the shortest
    measured edge (table under Census); fails when more than 5 % of a model's edges are left out.
- `tools/xleft.sh sweep 7 15 27`: r20 3/3 PASS (below); r11 3/3 PASS, checkpoint matched, 3 exact map/update matches, mean RGB difference
  9.21 / 6.897 / 6.68 (median 6.897, worst 9.210), all within 12/255. Earlier r7 and r9 runs agree (9.17-9.25).
- Live self-test `--selftest-hd-sleeves` (x-left): census, pictures, switches and cost PASS in kino07 and bvyt09.
  The accuracy check fails in bvyt09, and in kino07 at ×1 (p95) and ×4 (no samples) (see Accuracy and Follow-ups).
  - **r18 (3d5e78f7, devsave 73 bvyt09 and 44 kino07, x-left):** the orbit gates hold in both rooms. In the frame a
    surface comes back on screen the worst edge is 1.12-1.35 (limit 1.5); while orbiting it is 1.35-1.38 (limit 3).
    Re-entries: bvyt09 Third 5 / Free 34, kino07 Third 25 / Free 38. Fastest pin (bind units/s of game time,
    against the warp rule's 600): bvyt09 166 / 156 / 61 and kino07 147 / 526 / 10 at ×1 / ×2 / ×4. The 526 is
    the kino07 ×2 scene-event run: the trace shows c002's pins moving 72.1-74.6 units in two updates of
    0.139-0.142 s against a limit of 83.4-85.3, so no snap. The cloth's fastest slot (576 units/s) was the body's own
    run, with stretch ≤ 1.5 and at most 9.6 units off the skin. That failed the old absolute-speed wild-slot check;
    it is now slip (Fix: review-round fixes). The accuracy failures are as in r11 (Follow-ups).
  - **r20 (adcbef57's code, devsave 44 kino07, x-left):** every gate passes. Orbit: Third 25 re-entries (worst
    edge back on screen 1.35, orbiting 1.37, slip 35 units/s), Free 38 (1.35 / 1.35, slip 1). Census 957/957 and
    390/390 hidden character-frames driven, 0 bind-pose frames of shown characters. No wild slot (slip against the
    pins, limit 400): ×1 219, ×2 113, ×4 19, switches 9 units/s. Absolute speed ×1 179, ×2 613, ×4 23. Fastest
    pin 149 / 531 / 15 units/s of game time against 600. The accuracy check fails as before (×1 mean 1.37 vs 2.02 but
    p95 9.69 vs 10.15 misses the margin; ×2 1.38 vs 0.99; ×4 no samples in the scene event); see Follow-ups.
  - **r20 sweep 7 15 27 (adcbef57's build):** 3/3 PASS, checkpoint matched, 3 exact map/update matches, mean RGB
    difference 9.25 / 6.897 / 6.681 (median 6.897, worst 9.250), all within 12/255; the same as r11 (9.21 / 6.897 /
    6.68).

## Review

Opus (high) review of efabadf2: `.scratch/hd-sleeves/REVIEW.md`. **Verdict: land with follow-ups.** It checked the
texel layout against `ClassicSurface.hlsl`, B201's cache, the Burst job's slot ranges, dt edge cases, NaN guards,
per-frame GC and C# 9/IL2CPP syntax, and found no problem there.

- **Fixed (1, important): re-cull soon after a hand-off restarted from the game's bind-pose texels.** The game
  restarts its cloth from the bind pose when it takes a surface back. `RecordGame` stored those texels, so a re-cull
  within 3 updates started from the stiff shape. Now `ClothFallback.GameDrew` keeps the game's texels only after the
  whole 6-update hand-off (`HasGame` is cleared when one starts). Test: `ARecullDuringTheHandoffDoesNotStartFromTheGamesRestart`.
- **Fixed (2, important, spec): Classic look and the game's camera changed.** Both not-drawn gates now also need
  `GameStateView.OwnCamera`, so in the game's camera (B159 wider-viewport actors included) only the game's cloth runs,
  in Classic and Remastered alike. The only game-camera change left is cause 2 (c10x parts with no c00x counterpart,
  Remastered high-detail only), which is the bug the brief asks to fix. Classic in own cameras keeps the C# cloth
  (see Classic).
- Also fixed after the review, from the lead's notes and r18: the warp rule is pin speed over game time, and the
  wild-slot check is slip (Fix: review-round fixes).
- **Follow-ups (not fixed here):**
  - (3, medium) the 6-update hand-off may be shorter than the game's own spring-back from its bind-pose restart;
    record an un-cull clip and end the blend by distance if it flares.
  - (4, medium) main-thread spikes: `Start` runs managed (36 settle steps) on cuts, room changes and re-entries;
    the first cull of a model runs `BuildFromMesh` per surface. Settle in the job; cache per-mesh arrays.
  - (5) `RecordGame` copies texels for every game-driven surface each update, even with the C# cloth off.
  - (6) the hand-off offset is world space; store it in the dominant bone's space.
  - (7) a slot with no bone weights skins to the world origin; drop it (`Rep=-1`).
  - (8) the camera mode is not a rebuild key; add `GameStateView.OwnCamera`, and clear `HasGame` on room change.
  - (9) displacement-driven hair (Wakka's c105) freezes while culled.
  - (10) the accuracy check accepts 10 % worse than the bind pose, and the census counts "skinned" by flag only.
  - (11) `CameraModes.cs`: a check's `CloseUp` now holds over the own camera modes (test close-ups); the agy review
    should judge it. `ClothFallbackJob.Dispose`'s doc says `ClearCaches` calls it; it does not.
  - PartyHair: the reviewer's answer is that `a.Hidden != 0 && !ownCamera` cannot show event- or script-hidden
    actors. It suggests `!f.Shown` as the simpler test; with item 2 fixed the two agree, so it is left as is.

## Follow-ups

- **Match the game's drape more closely.** The C# cloth is its own solver, not the game's. In rooms where the game's
  cloth barely leaves its modelled shape, ours hangs further. Examples: Yuna in bvyt09, mean 1.95 against 1.48 bind
  units for the bind pose; Auron and Seymour's short cloth. There it sits about 0.5 bind units further from the
  game's than the bind pose does (`pictures/c002-c102-bvyt09-before-game-after.png`: the game's sleeve hugs the arm,
  ours hangs a little out). Next step: tune stiffness and bending per part against the game's cloth with
  `--cloth-fallback-force`, or read the game's own cloth parameters per part. The self-test's "nearer than the bind
  pose" check fails in bvyt09 for this reason.
- **Lift the self-test's accuracy walk out of scene events.** A walk can run into a message window or model loads
  (kino07 ×4 in r7 and r9: the room's own event, not the walk length). Run ×4 first, before the event's
  timer, or retry a pass that got no samples.
- **bvyt09 load stalls (for a separate lane, not caused by the C# cloth).** Six bvyt09 runs today
  (devsave 73, x-left, with the C# cloth on and off) show the same two stalls on the main thread every time the save
  loads:
  - **Update 32, 2.15-2.26 s (6 of 6 runs; 2154.5, 2159.6, 2174.9, 2188.2, 2188.6, 2255.4 ms).** This is a blocking
    disc read at event start: `CdReadSync ← Ch_ReadSync ← Sg_EventjumpCacheChrs ← Sg_EventjumpInit ←
    AtelActorSetUp2 ← AtelEventSetUp`. The event jump caches its characters with a synchronous read on the main
    thread. It happens once per entry into the room/event, not per frame.
  - **Update 1, 428-476 ms (6 of 6 runs).** Phyre mesh/material set-up for dynamic geometry:
    `Phyre_PCluster_allocateInstanceList ← PhyreScene_newMeshInstance ← VFXDynamicGeometry_SetupWithShader` (in one run
    `PEffectVariant_createMaterial`, in another `DynamicMesh_setStreams4`). Also once per load.
  - **Runs of ~100-110 ms updates during the scene event.** Only in the long runs (pictures + accuracy walk:
    10-13 hitches between updates ~1344 and ~1394). The frames wait in `JobScheduleWait_Ch_CalcMiddle_Batch`,
    `Ch_DrawMain`, `Sg_ChrMovePushApart` and `yiCallFieldParticle`, giving 2-12 fps for a few seconds.
    The same pattern shows in kino07: `Native_SetModel/TkCh_Allocate2` takes 350 ms once, then 100-117 ms updates
    while that room's scene event runs.
  - Logs: `.scratch/xleft/20261210-{082933,083009,083521,090440,091118,092319}-*.log` (`ffx-host: hitch:` lines). A
    lane could prefetch the event's characters (`Sg_EventjumpCacheChrs`) off the main thread, or hide the read
    behind the load hold.
- **Fast movers: chocobo, Shoopuf, airship.** The warp rule is pin speed over game time (600 bind units/s, the
  free slots' own cap), so ×4 does not change it; camera pans move no pins. None of the 70 developer saves is on a
  chocobo, the Shoopuf (genk10) or the airship (all are on foot; 48/49 are the Moonflow banks), so no live run rides
  one. The fastest pin speed seen in normal play (×1/×2/×4, kino07 and bvyt09) is in Checks. A run that rides one
  (a save or warp that mounts) should log `fastest pin` against 600 and watch for snaps.
- **NPC cloth.** The class fix covers any surface the game leaves unsimulated, NPCs included, but the census and
  pictures cover party members only.

## Owner check

**B194 hd-sleeves: party cloth in FFXU's own cameras.** Load a save on Mushroom Rock Road (kino07, after
Operation Mi'ihen) or any room with the party. Turn on Remastered and high-detail field models, then switch to the Third camera.
- Yuna's sleeves and skirt, Lulu's skirt, Auron's coat, Tidus's cloth and Kimahri's mane/cape should hang down. They
  should swing as you walk, turn and stop; none should stick out stiffly or pass through the body.
- Try it at ×2 and ×4 speed: still smooth, no jitter.
- Swing the camera so a character leaves and enters the game's own view (Game camera ↔ Third): no pop when the
  game's cloth takes over again.
- Toggle F7 (Classic/Remastered) and the high-detail setting a few times while walking: no wild or stretched
  vertices, and the cloth settles within a moment.
