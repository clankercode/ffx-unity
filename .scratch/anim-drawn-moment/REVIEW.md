review anim-drawn-moment: land with follow-ups
71f88e45 (reviewed; review commits a0fbc72c, 5a6cfbc2 on top)

# Review of lane B169 anim-drawn-moment (Opus high)

The reviewer is Opus at high effort. The lane is the agy (Gemini) build of animation layer lane 5. I reviewed head
`71f88e45` (report commit; code `596bfb36`). I added two commits: one fix with its test, and one regression test.

## Findings and fixes

### F1 (fixed, a0fbc72c): the battle flag alone cut Classic mid-field

- `GameStateView.cs:192`: the lane added `|| p.World.Battle != c.World.Battle` to `IsCut`.
- What the game does: `g_BtlStatus` (0x0112_a8e0) turns non-zero (8/10, `MsBtlReadFile`, upstream
  `ffx-battle/src/read.rs:476`) while the battle file is read. The field level is still loaded and drawn then. The
  battle map loads later (status 9, `read.rs:672`), and its level change (`/map/...` → `/btlmap/...`) is already a cut.
- Effect: the flag flip cut one extra update in the middle of the field picture. Every `view.Cut` reader then snapped
  in both looks: the Classic camera and actors, cloth, effects, ragdolls and FallingWater. That breaks "Classic exact".
  The sweep could not see it, because its saves are field stills.
- Fix: a cut needs a map or level change, as before the lane. The real battle start and end still cut.
- Test: `GameFramesTests.TheBattleFlagAloneIsNoCut`. It covers the flag on the same level at ×1 and ×4, the flag off,
  the battle map loaded, and the return to the field. It was red on the lane code ("the battle flag on the same level,
  x1", `.scratch/unity-EditMode.82YS0FaB.xml`) and is green after the fix.
- `RetargetTests.cs` `CutsAndHokanAtSpeedSnapOrBlendAsTheGameDoes`: the field/battle snapshots now use distinct levels
  (`/map/bsvr/bsvr00/` vs `/btlmap/bsvr/bsvr00_a/`), as the game has them. The test passed before and after the fix.

### F2 (no bug, regression test 5a6cfbc2): the held f099 sits 14-15 units from the game's place

- Logs: the lane's warp runs printed `f099 held by n050 on element 77 placed on socket Weapon.R, 14.023 / 13.934 units
  from the game's place` (×1 / ×4). My ×4 warp printed 15.173. Battle props sit at 0.4-1.7 units.
- The offset is the same at ×1 and ×4, so it comes from geometry, not timing. n050 is a large NPC (hips LegLength
  ×0.1312). Its stand-in hand is not where the game's hand is, and the log line measures the distance between the two
  roots, not a detachment.
- New test `RetargetTests.AnUnmappedSocketOnAScaledTurnedHolderMatchesTheMatrixReference`: the job-globals
  `ElementFrame` (via cache, `rootScale`, `MappedFrame` from `TryReadRetargetGlobal`) on a holder that is turned 135°,
  moved and scaled 0.0895. It is checked against B168's matrix rule (`viaShown · TRS(via)⁻¹ · TRS(point)`). The rule is
  built from the bone Transforms and the test's own row-major decode, so it shares no code with the path. It matches
  within 1e-3 units and 0.05°.
- Follow-up 1 below covers the n050/f099 case itself.

### Other notes (no change)

- `StateView3D.cs:2008-2011`: `blendProp` adds `prop.FramePrevious != null`, but `ElementFrame` gets
  `holder.FramePrevious` under `LastBlend && LastAlpha < 1` alone. When the prop has no previous frame, the socket
  blends but the grip is measured at t=1. The gap is under 1 frame of motion and appears only on a prop's first update.
  Nit.
- `RetargetRig.cs:510`: `rootScale` uses `InstanceRoot.parent.lossyScale.x` (uniform scale). The game's root scale is
  uniform per axis (`RootScale`), so this is fine. A non-uniform aeon scale would skew it; noted for lane 8.

## Checks

1. **Classic exact and same cost.**
   - `RunRetarget` runs only when a retarget is enrolled. The element buffers are made only when `_rosterHasRetarget`.
     `SampleRetargetSmoothness` runs only under `--selftest-game-frames`. Classic schedules no new job.
   - `IsCut` change: see F1 (fixed).
   - Sweep 7 15 27 on x-left: 3/3 PASS, 3 exact map/update matches, median/worst 6.895/9.248 at `71f88e45`; again
     after F1 at `5a6cfbc2`: 3/3 PASS exact, 6.897/9.210.
   - Classic Luca bench: 390.2 fps; work 2.40/3.72/4.27 ms, render 0.57/0.78/0.86 ms, GPU 1.25/1.33/1.35 ms
     (mean/p95/p99); 9.7 KB GC a frame. The lane's figures: 385.5 fps, 2.435/3.743/4.318 ms, 9.786 KB.
2. **Job safety.**
   - `RunRetarget` (`PoseJobs.cs`) completes the decode→retarget chain before any main-thread read, so there are no
     reads during a write.
   - The `PresentInBuf1` flip happens on the main thread between `Complete()` calls.
   - `RebuildRoster` saves the buffers to the drivers' managed arrays (`SaveRosterToDrivers`) before it resizes.
   - `Dispose` frees every new NativeArray. Room change, F7 and pooling go through `BoneDriver.Invalidate` →
     `ResetDecoded` (clears `_via`).
   - EditMode run: no "has not been disposed" lines, "Found no leaked weakptrs".
3. **Smoothness and cuts** (x-boss ×4, `--anim-standin=all --selftest-game-frames`, `71f88e45`):

   | case | actors | moving | repeats | clamp | back | jumps | worst excess |
   |---|---:|---:|---:|---:|---:|---:|---:|
   | field ×4/60 | 1440 | 1427 | 0 | 0 | 0 | 0 | 0.015° |
   | field ×4/144 | 3462 | 3440 | 0 | 0 | 0 | 0 | 0.037° |
   | battle ×4/60 | 685 | 442 | 0 | 11 | 0 | 0 | 0.676° |
   | battle ×4/144 | 1731 | 730 | 0 | 68 | 0 | 0 | 0.721° |

   - The battle ×4/60 run had 35 cuts, 6 hokan blends and 18 unblended snaps.
   - Clamp: `AlphaClampedFrames` (`RetargetReport.cs:127,332`) counts drawn frames where alpha is held at 1 on the
     same update twice. This means the host update came late (battle `update_ms` mean/p95 22.8/49.6 at 60 fps and
     15.3/31.9 at 144 fps, against a 33.3 ms update at ×1 and 8.3 ms at ×4).
   - During a clamp, the camera, roots and retargeted bones all hold together. Nothing moves against anything else, so
     it is a held frame, not a pop. The camera was still in 29/51 and 35/52 moving frames. It is not the retarget's
     doing (follow-up 3).
   - 26° spherical aim (`RetargetJob.cs:240`): below a 0.9 dot of the unit bone directions, the aim slerps the
     direction at alpha instead of lerping the endpoint. Both curves start and end at the same directions. At the
     threshold the two differ by at most the chord sag of a 26° arc (about 0.6% of the bone length), so no visible pop.
     The lane's 150° one-update swing test shows no back/jump. Field worst excess is 0.015-0.037°.
   - `Blend` (`RetargetJob.cs:265`) switches nlerp→slerp at 0.95 |dot|. This matches `NativePose.SlerpLikeUnity`.
   - Hokan follows B157. Weight is `1 − left / max(1, hokan)`, and 1 once the done bit is set. Hokan 0 and 1 both step
     1/1 in one update, so `MotionHokan <= 1` snaps. Hokan > 1 blends from the past pose. There is no blend past alpha
     1.
4. **Identity test** `AnIdentityRigMatchesIndependentSlerpReferenceAtSmallAngles`: it builds its reference from
   `Matrix4x4`, `StateView3D.Pose` and `Quaternion.Slerp` through the test's own `StateView3DRowMajor`. It never calls
   `Decode`, `Blend` or the job, so it is independent.
5. **Sockets.**
   - Room warp ×4 (x-boss devsave 7, `--selftest-room-warp --speed=4`): PASS, 70→17 walked 45.1 u, →104 walked 93.8 u,
     f099 placed on n050 `Weapon.R`.
   - The first try (wrong flag, ×1) failed with the known devsave-7 "leader did not walk"; the next try passed.
   - `ViaCache` is keyed by element. It refreshes when `decoded` or the actor changes and is cleared by `ResetDecoded`
     (`Invalidate`: pooling, room change, look toggle).
   - A change of attach parent changes the holder's driver and so its `RetargetState`. The cache belongs to that state,
     so the new holder starts with no cached relation.
   - Battle start/end on the fixed player (`5a6cfbc2`, x-boss devsave 7 `--battle=6,0,0
     --selftest-results-load-flash`):
     - 4 battle starts and ends at ×1 with 0 flash frames. w041/w066/w002 were placed on `Weapon.R`/`Item.L` at 1.746,
       1.705 and 0.310 units, in line with B168's 0.4-4.4.
     - The run reached its 280 s cap (exit 124) before the self-test's ×4 battle. The lane's ×1+×4 PASS at
       `a5e5e11e` covers ×4. F1 removes a cut and adds none, and the battle-map level change still cuts.
6. **Cost** (x-left `--exclusive`, Luca, `71f88e45`):
   - Stand-in: 471.5 fps; work 1.98/3.13/3.51 ms, render 0.53/0.75/0.81 ms, GPU 1.30/1.45/1.47 ms (mean/p95/p99);
     8.1 KB GC a frame.
   - Classic: 390.2 fps; 2.40/3.72/4.27 ms, 0.57/0.78/0.86 ms, 1.25/1.33/1.35 ms; 9.7 KB GC a frame.
   - Stand-in main-thread work is −0.42 ms mean / −0.76 ms p99 against Classic. The lane reported −0.428/−0.700.
   - `retarget.pack` p99 0.43→0.06 ms: the lane's before/after JSONs (`bench-before/`, `bench-after/`) show it. This
     review's runs wrote no bench JSON to fetch, so I compared the PASS lines only. They agree with the lane's after
     row within 2%.
7. **Tests.** F1 has a test that was red before the fix. F2 is a regression test for the new path.
8. **Commands.**
   - `tools/unity.sh check`: ok.
   - `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Camera|GroundShadow|Blink|Ragdoll|Motion|UpdateCursor|GameFrames"`:
     265 total, 265 passed, 0 failed, 1 ignored (after F1).
   - Socket filter: 21/21 (after F2).
   - Native unchanged, so no native checks.

## Follow-ups (lanes 6-8)

1. **Lane 7 (IK/contacts): the hand socket on big NPCs.** On n050 the stand-in hand is 14-15 units from the game's.
   That is right for the stand-in's proportions, but the weapon is drawn far from where the game swings it. Lane 7's
   hand IK should pull the stand-in hand to the game's grip for held props. Check n050/f099 in Luca (map 104).
2. **Lane 8 (ragdoll/BodyOverride): sockets read pre-override globals.** This is the lane's own follow-up 4. Also check
   a non-uniform root scale in `RetargetRig.cs:510`.
3. **Host cadence (not animation):** battle ×4 has late host updates (clamp 11/68, `update_ms` p95 32-50 ms).
   Everything drawn holds together, so nothing pops, but the motion stutters. This needs a host or native look, not a
   retarget change.
4. **Lane 6 (clips/foot slide):** n050 slide 0.24-0.26 u/s (1.35-1.44% height/s) in warps; the lane's report has the
   numbers per case.
5. Nit: `StateView3D.cs:2008` passes `holder.FramePrevious` to `ElementFrame` without the `prop.FramePrevious` guard
   (see the other notes above).
6. Self-test: the devsave-7 room-warp "leader did not walk after warp 1" flake (seen once in two runs).
