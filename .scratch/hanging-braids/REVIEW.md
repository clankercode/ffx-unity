# B305 hanging-braids: review

Reviewed `git diff 3e3e3012e 117758fee -- unity/` (Opus, review-and-fix). Fixes are in bf1c06f5a.

**Verdict: land with follow-ups.**

## Findings fixed (bf1c06f5a)

1. **Strand normals and tangents did not turn with the hair (shader).**
   - The strand branch in `ClassicSurface.hlsl` moved `o.world` by each segment's rotation and translation.
   - `o.normal` and `o.tangent` stayed the skinned, authored ones.
   - Hair that re-hangs (up to 180 degrees lying down or upside down) was lit, shadow-biased (`FfxuShadowCasterClip`)
     and written to the SSAO depth-normals as if it still pointed the authored way. Lying down, the braids would be lit
     upside down.
   - Fix: `FfxuStrandDir` (rotation rows only), with the same blend as the position; C# mirror
     `HairStrandSolver.ApplyDir`.
   - Test: `AHangingSegmentTurnsItsNormalsWithIt` (fails on the old shader).
   - Test: `TheCharacterShadersStillCompile` (ClassicCharacter and ClassicCloth, no errors).
2. **Strands trailed behind a moving character (solver; same at every look, depends on frame rate).**
   - The spring damped the nodes' world velocity, so a steady walk or run acted as a steady headwind.
   - At 6 units/s the tip sat 1.17 units off its authored shape at 30 fps, with no tilt at all.
   - The spring also pulled towards the target at the end of each substep, which kept the strand a substep ahead of a
     moving body. That residual was 0.10 at 30 fps and smaller at 240 fps, so it depended on frame rate.
   - Fix: damping now acts on velocity relative to the target's own velocity. The spring pulls towards the target at
     the start of the substep (the node's own time).
   - Test: `WalkingAtASteadySpeedKeepsTheAuthoredShape` (30, 60 and 240 fps; fails 1.17 before the fix and 0.10 with
     the damping change alone).
   - The existing gravity, rest, x1-x8 and 30-240 fps settle, teleport and head-collision tests all still pass.
3. **The first step after a pause kicked the strand.**
   - The paused path (`dt <= 0`) carried the nodes with the root but left `PrevTarget` at its pre-pause value.
   - The first substep after resuming lerped the root from the pre-pause place.
   - Fix: copy `Target` to `PrevTarget` on the paused path.
   - Test: an extra assertion in `PausedTheStrandHoldsItsShapeOnItsRoot` (fails without the fix).

## Checks

- `tools/unity.sh check`: ok.
- `test EditMode "HairStrandTests"`: 19/19.
- `test EditMode "HairStrand|PartyHair|HairLane|CharKeyShadowBias|AmbientOcclusion"`: 51 passed, 0 failed, 2 skipped
  (53 in all).
- Mutations: each fix reverted on its own fails its own test (logs `review-t1.log`, `review-t2.log` and
  `review-t4.log`).
- No player was run. The solver change alters live motion, so the live pictures need re-taking (follow-up 1).

## Checked, no defect

- **Row layout.** C# `(s*5+j)*3`, 120 rows, matches the shader (`FFXU_STRAND_ROWS 120`, `strand*5*3 + k*3`). `Apply`
  mirrors the shader blend. A `uv4.z` of 0 means no strand, and `_FfxuStrandCount` gates garbage values.
- **Other characters.** `uv4` is now `float4`, so 2-component channels read `z = 0` (no strand). `_FfxuStrandCount`
  stays 0 unless a strand draw sets it, and `DisableBlocks` zeroes it.
- **Cloth UV.** The cloth UV select reads `.xy` only.
- **Classic.** `PartyHairSettings.Enabled` is false in Classic, which clears every block (`_FfxuHairActive` 0). The
  shader's strand branch is gated by `_FfxuHairActive` too.
- **Resets.** These cases reset to rest:
  - a room change (ClearAll, new state);
  - a cut, or a game-time gap over 0.35 s (`snapActor`);
  - a new HairDraws or model (BindStrands makes new states);
  - a head jump over 10 units, or a node more than 3 strand lengths from its target;
  - strands off or unskinned (`Initialized = false`).
- **Frame rate and game speed.** Steps are drawn game time with substeps of at most 1/60 s (at most 16). The targets
  lerp across substeps.
- **Allocation.** No per-frame allocation (a test checks it). `SetVectorArray` is a fixed 120 and does not allocate.
- **Thread safety.** The worker-side `Solve` touches only its own arrays and the part snapshot; `HairPrepCost` is
  per-thread. The `HairStrandSet` cache is shared and read-only at runtime.
- **IL2CPP.** No reflection or emit. `SortedSet<(float,int)>` uses the default comparer of a value tuple of
  primitives, which is fine under AOT.

## Follow-ups (not fixed)

1. **Live re-check after bf1c06f5a.** Re-take Rikku lying (azit04-like `--pose-lie=90`) and HD Rikku, Yuna and
   Kimahri running, both looks. The brief asked for running pictures and the lane took none; the trailing fixed above
   would have shown there.
2. **Battle idle is partly re-hung.**
   - The lane's own logs give hang .36-.52 for Yuna and Kimahri in battle stance: the stance tilts the head 30-35
     degrees.
   - The largest offset there is 1.0-1.3 units, against the brief's "standing still the hair looks as it does today".
   - Physically defensible, but it should be an owner check, or `TiltStart` should rise (around 35 degrees).
3. **`WriteRows` near 180 degrees.**
   - `Quaternion.FromToRotation(rest, sim)` picks an arbitrary roll when a segment is almost exactly reversed.
   - Neighbouring segments on either side of that cone can get different rolls, so the card twists for a frame.
   - Rare (only an exactly inverted head). A parallel-transported frame per strand would remove it.
4. **Culling.** Re-hung strands move vertices up to one strand length (Kimahri's mane is 4.8 bind units) outside the
   skinned bounds. They may pop at screen edges when lying. Pad the hair renderer's bounds by the longest strand if it
   shows.
5. **`PoseSelfTest` with `--pose-lie` and `--pose-head` together.** The pose-head branch replaces `_stopTracking`
   without chaining the lie clean-up, so the lie override is not removed afterwards. Dev tool only.
6. **No runtime glue test.** Nothing tests the `PartyHairRuntime` strand path (StrandCount zeroed in
   Classic/Disable, the `Initialized` reset when off). It is covered only live.
