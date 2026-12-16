land with follow-ups
reviewed head 51cea08a1

# B469 wedding-dress-cloth: review (Opus, high)

The lane is ready at ceb3405e3, with its report at c1e47aa02. The review added three commits on top.

## Findings

1. **The cost was not flat. Fixed in 51cea08a1.**
   - The one leg rule ran the thigh, shin and foot capsule tests for every link of every chain, every 120 Hz substep and every body pass. That includes waist-high ornaments, sleeves and hair, which can never reach a leg.
   - The report measured "+0.06 ms main". An exclusive A/B on kino07 (x-left, several cloth characters) shows more:
     - `probe/pose/cloth` went from 0.547–0.555 ms to 0.899–0.912 ms;
     - main-thread work minus waits went from 5.50–5.56 ms to 5.85–5.89 ms (+0.35 ms);
     - render and GPU were flat.
   - The fix is a broad phase: `CanReach` is a segment-against-bounding-sphere check in front of each leg part.
     - Every leg test moves a link only when the link is within `LegKeepSide` radii of the part. The check therefore changes no joint.
     - `TheLegBroadPhaseChangesNoJoint` (×1 and ×4) runs a panel kick with the gate on and off and compares every joint.
   - After the fix, cloth is 0.658–0.661 ms and main work minus waits is 5.56–5.67 ms. Of the extra cost, 0.11 ms is left, and it is the real leg work for the dress.
2. **The side rule holds.**
   - No case was found where a link locks on the wrong side, after:
     - spawn;
     - a cut mid-kick (the new test, ×1 and ×4);
     - a hitch, through the clamped substep count;
     - F7, room load and battle start, all through the existing snap/reset path.
   - `SideOf` keeps no state between frames. Each link takes the side of its parent joint (the origin, already placed this substep) when that joint is clear of the bone, and the authored side when it is not.
   - Chains start from a pinned root, so the side passes down from a placed anchor. A bad frame cannot latch it.
   - A link pushed through in one hitch is pushed out to its parent's side on the next substep. The ×4 cut-mid-kick test shows this.
3. **The foot capsule is smaller than the HD foot mesh.**
   - `footR` is 0.57–0.60 against a mesh p90 of 0.86–0.90 (`FootRadiusOfShin` 0.7).
   - In the run/stop clips nothing passes through the dress, because the panel rests far enough out. A thinner hem or a heeled swap (B481) could still show a toe through it.
   - Behaviour at the capsule ends is good: segment clamping and the capsule caps keep the push continuous, with no jitter over 300 frames at ×1 or ×4.
   - Follow-up only.
4. **Hair profile for c043/c121.** In the face and body pictures, the wedding hair sways like her usual outfit and stays out of the face.
5. **No other chain got worse.**
   - The real-model census passed 337/337 (cloth, hair, model-detail and KO-body censuses) with format-3 rig maps.
   - Live, Rikku's FFX-2 outfit in battle (c007/c005) and the default Yuna drape were both fine.
6. **FFX-2 Yuna's field swap never happens on devsave 73 / bvyt09.**
   - There is no `x2-models: retarget` line, and the drawn model is c002.
   - Rikku's swap works in the same build. This is older than the lane, so it is a follow-up.

## Fixes (each with a test that failed first)

- 21aa8d6eb `test a panel cut mid-kick stays off the shin`. This is a probe test of the side rule at ×1 and ×4. It passed on the lane's code, so it guards the rule rather than fixing anything.
- 23af37940 `--md-clip-view follows the actor's feet up close`. This adds `--md-clip-view=feet|body|face` for model-detail clips; the report asked for a closer camera.
- 51cea08a1 `leg tests only for links that can reach a leg`. This is the broad phase.
  - `ADrapeFarAboveTheLegsRunsNoLegTests` failed first: it expected 0 but was 5406 with the gate off.
  - `TheLegBroadPhaseChangesNoJoint` checks it at ×1 and ×4.
  - It also adds a docs/cloth.md bullet.

## Checks

- `tools/unity.sh check` on 51cea08a1:
  - FFXU compile ok
- `tools/unity.sh test EditMode "Cloth|ClothSide|ModelDetail|HdHair|Hair|Ragdoll|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`, with `FFXU_HD_CENSUS_DIR` set to a format-3 census cache:
  - 357 total, 357 passed, 0 failed, 0 skipped (Passed); `.scratch/unity-EditMode.TC8lNyKU.xml`
- Real-model census, before the final run:
  - 337/337 passed
  - `.scratch/unity-EditMode.guDOfbU1.xml`
- Sweep `7 15 27` on x-left (player built from 51cea08a1's tree):
  - 3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.428 (0–255)
- Bench: kino07, exclusive on x-left, 3 × before (lane parent), 2 × lane head, 2 × fix. GPU during the run, others: 0.5–0.6% on average, 1.2% at most (gnome-shell).
  - before-1:
    - main-w 5.496 / p95 6.472 / p99 6.981
    - render 1.581
    - GPU 4.018
    - cloth 0.547
    - GC 1.00 KB/frame
  - before-2:
    - main-w 5.560 / 6.510 / 7.042
    - render 1.579
    - GPU 4.021
    - cloth 0.555
    - GC 1.02 KB/frame
  - before-3:
    - main-w 5.511 / 6.478 / 6.983
    - render 1.557
    - GPU 4.015
    - cloth 0.551
    - GC 0.99 KB/frame
  - lane-1:
    - main-w 5.850 / 6.841 / 7.425
    - render 1.573
    - GPU 4.045
    - cloth 0.912
    - GC 1.02 KB/frame
  - lane-2:
    - main-w 5.894 / 6.797 / 7.272
    - render 1.551
    - GPU 4.050
    - cloth 0.899
    - GC 1.01 KB/frame
  - fix-1:
    - main-w 5.668 / 6.682 / 7.203
    - render 1.613
    - GPU 4.044
    - cloth 0.661
    - GC 1.00 KB/frame
  - fix-2:
    - main-w 5.564 / 6.540 / 7.037
    - render 1.621
    - GPU 4.038
    - cloth 0.658
    - GC 1.01 KB/frame
  - GC is about 1 KB per frame on every side, including before the lane. It does not come from the cloth (0 B per frame there); see the follow-ups.
- Live pictures on x-left (all `RUN OK`, log-scan 0 exception/error lines):
  - feet ×1 and ×4: run/stop clips with `--md-clip-view=feet`;
  - body ×1;
  - face / body / feet stills;
  - the wedding victory stance in battle (devsave 105, `--battle=34,0,0`);
  - FFX-2 Rikku in battle;
  - FFX-2 Yuna in the field.
  - The heel never comes through the back panel. Both waist sprays settle together within about a second of each stop. In the victory stance the dress stays outside the legs.

## Follow-ups

From the lane's report:
- The coupled-link scarf is still loose at ×4 (existing B438 follow-up).
- Heeled feet are B481.
- Model-detail clips come out upside down; use `vflip` until it is fixed (B438 follow-up).
- The `--fps-cap=60` self-test clips record at 42.6–53.2 fps on x-left.
- `--md-victory --md-clip` writes the victory PNGs but no clip folder.
- The closer camera for run/stop clips is done here (`--md-clip-view`).

From this review:
- The foot capsule (`FootRadiusOfShin` 0.7, footR 0.57–0.60) is thinner than the HD foot mesh (p90 0.86–0.90). Size it from the mesh when B481 measures heeled feet.
- The sibling-strand twin only covers the wedding sprays. Other branching models (ornaments with forked chains) have not been checked for the same lag.
- Frame 0 of a `--md-clip-view` clip is still the game camera, because the close-up camera starts on the next frame.
- About 1 KB per frame of GC on kino07 predates the lane. Find its owner.
- FFX-2 Yuna's field swap does not happen live (devsave 73 / bvyt09: no `x2-models: retarget` line). Rikku's swap works.
- The main-tree importer and the shared census caches still write and hold rig map format 2, while this build reads format 3. Census tests fail with `format 2, this build reads 3` until the caches are rebuilt with a current `ffx-import ... rig-maps`.
- The kino07 leg cost after the fix is +0.11 ms. More is possible by caching each chain's reach once per frame instead of per pass.

## Owner check

In a build with this lane:
1. Load a save with Yuna leading and the wedding dress on (Esc › outfit).
2. Run in circles and stop sharply at game speed ×1, then ×2 and ×4.
   - Her heel should never come through the back panel.
   - The waist feathers should settle back to rest within about a second of each stop, both sprays together.
3. Do the same in battle: idle, attack and the victory pose.
   - The dress should stay outside her legs.
4. Her hair should sway gently when she turns, like her usual outfit.
5. In a busy room with several cloth characters (Luca or Kilika), the frame rate should be the same as without the dress.
