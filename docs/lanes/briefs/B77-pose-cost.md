# Lane B77 `pose-cost`: character posing and map objects off the update frame's critical path

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

FFXU must hold its frame rate (REQUIREMENTS: above 100 fps everywhere; 160 fps Classic on the owner's machine) and
the 1% low is the miss. B71 `frame-audit` (`docs/performance.md`, "Unity's frame at HEAD (lane B71)") showed every
scene is bound by the main thread, and the frames that take a game update carry 7.5-9 ms of work against about 3 ms
for the frames between. After the effects capture (lane B76, running), the next share is **character posing**:
`StateView3D.cs` BoneDriver, 1-2 ms of each update frame (probe p99: Classic Besaid 1.12, Classic kami01 2.12,
Remastered Besaid 1.26 ms, before B71's reuse fix 257f0e1a, which removed one of the two `Locals` passes). Second,
smaller: **map objects placed every frame** (`UpdateObjects`, 0.17 ms mean, 0.39 p99 at Besaid; 43 of 73 parts at
Besaid never move). Follow-ups 2 and 5 in `docs/lanes/BACKLOG.md` ("Frame-audit follow-ups").

## What to do

1. **Measure first, on the frames that matter.** Use B71's bench (`--bench`, `BenchProbe` spans; read
   `docs/performance.md` for the method) on Classic Besaid (developer save 7), Classic kami01 (save 52, the busiest
   posing room), Remastered Besaid and a battle (save 7 `--battle=8,0,4`). Split BoneDriver into `Locals` (with
   `GameGlobal`, `RowMajor`, `SplitPose`), the per-bone interpolate and `SetLocal`, and the rigid parts; and
   `UpdateObjects` into matrix work and transform writes. Report main-thread work (not the gap between frames), mean,
   p95 and p99, update frames apart from the frames between.
2. **Cut posing.** Candidates; take the ones the numbers back:
   - `Locals` for every character as one Burst job (`Unity.Burst`, `Unity.Mathematics` and `Unity.Collections` are
     already referenced by `FFXU.Runtime`), reading the decoded bone matrices into a native array once per update;
   - writing bone transforms through a `TransformAccessArray` (`IJobParallelForTransform`) instead of one
     `SetLocalPositionAndRotation` + `localScale` per bone on the main thread; skip `localScale` when it hasn't changed;
   - a cheaper `SplitPose` (the decomposition) if the probe names it.
   Note: the next update's bones aren't known before it arrives, so "work it out on the frames between" only applies
   to work that doesn't need the new snapshot. Don't add a frame of latency.
3. **Cut map objects.** Skip a part whose world matrix (and morph) equals the last one it was given; keep the B27
   interpolation and the cut handling exactly as they are.
4. **Keep the picture exactly the same.** The blend between updates (B27), ×2/×4 speed, cuts and warps, the reuse of
   the last update's locals (`LastReusedPast`), `BodyOverride`, rigid parts, Remastered models (R-lanes' swaps),
   cloth (`ClothView` reads bone transforms after posing), blob shadows (`GroundShadowView` reads bone positions),
   click-to-move picks (B70) and the F7 live look (B67/B75).
5. **Say what's left** with numbers, and what the next cut would be.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` (0 failed; EditMode tests for the job path: its locals equal the
  current C# `Locals` for recorded bone sets, within float rounding, and a part skipped by the map-object check is
  never one that moved), `python3 -I tools/check-privacy.py`.
- The sweep `tools/xleft.sh sweep 7 15 27` exact; `--selftest-devsave --devsave=7` PASS; a ×2 and ×4 battle and a
  walk at Besaid show no snap, no stuck limb and no missing part (B71's review shows how:
  `.scratch/landed/frame-audit/REVIEW.md`).
- Before/after on x-left `--exclusive` (at most 300 s each, two runs each): Classic Besaid, Classic kami01, Remastered
  Besaid and the battle; fps, main-thread work mean/p95/p99, update frames mean/p99, render thread and GPU. Done when
  posing's share of an update frame is at most half of today's in those scenes, with the picture unchanged.

## Files you own

`Runtime/StateView3D.cs` (BoneDriver, `UpdateObjects`) and new files beside it (e.g. `Runtime/PoseJobs.cs`); bench
probes in `Runtime/Debug/BenchSamples.cs` (`BenchProbe`) and `Runtime/SelfTests/BenchTest.cs` (B71's code: add, don't
rename). Not the native plug-in (if a native change would help, name it in the report).

Other lanes now: B76 fx-capture-cost (`Runtime/Effects/EffectDrawView*.cs`, `EffectBlend.cs`; also adds bench probes:
if it lands first, keep both), B11 viewport in review (`Ui.cs`, `Viewport.cs`, the projection in `StateView3D.cs`:
keep both sides), B75 look-switch in review, C1 shadow-harness, R10 falling-water. Merge `ffxu-dev` before you start
and before you say ready.

## When done

Write `.scratch/pose-cost/REPORT.md` in the worktree: the split before/after (per step, mean/p95/p99), what you
changed and why, the before/after table, what's left, the checks with their numbers. Commit on `lane/pose-cost`
(REPORT.md with `git add -f`; `.scratch` is ignored).
