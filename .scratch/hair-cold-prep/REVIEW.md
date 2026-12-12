land with follow-ups
reviewed head 31f17f669

# B246 hair-cold-prep: review (Opus, high)

Code head 39baf11f3; 31f17f669 only merges ffxu-dev c75cc2b3c, which changes docs alone (the B255 brief).
All final numbers come from player 39baf11f3. It was built and synced to x-left by chain-r13, and the sha in
`r13-sync.log` was checked.

## Threading and design: what was wrong, what changed

I reviewed it myself and also had an Opus subagent review it with no view of mine
(`review/` notes; findings verified in the code).

Checked and fine:
- The worker only touches arrays (`HairPartData`, `HairSource.Part`). No main-thread-only Unity API is reached
  from it.
- Static constructors that first run on the worker only read the command line.
- `ClothRetargetMap` is read only after it is published.
- `Uses` counting and eviction skip variants that are in use.
- Dispose checks `_disposed` and `Cancelled`.

Fixed:
- **9a72a3517: drop pruned and pre-empted jobs, no re-apply.**
  - Before: a background job pre-empted by a foreground ask was put back on the queue half done. Its `Part`,
    `Writer` and `Plan` survived the restart, so parts went unread or a stale writer's mesh was drawn on part 0.
    It is now dropped: meshes destroyed, worker stopped, the prewarm asks again.
  - Before: a pruned job (actor gone mid-job) leaked its meshes. It is now dropped.
  - Before: an instance stayed in the waiting list of the job it had asked for earlier (F7 twice).
  - Before: a cancelled job's worker exception cached the variant as plain.
  - Before: every actor's hair was applied again each frame while any actor waited. Each time it made new sheet
    draws (hair snapped to rest), re-ran the casting rule and raised the cloth revision. Live room-hd went from
    483 applies to 23.
- **1e5187d5c, 2ca40df00, 26825dca6, 39baf11f3: cloth on plain meshes.**
  - The bug: the plain-then-swap step draws high-detail models on plain meshes, which have no UV 2. ClothView
    still turned their displacement groups, swapped surfaces and classic surfaces on. The live F7 self-test
    showed it as `BAD CLOTH c007#6 ... missing cloth UV channel 2`. The lane's own runs never hit it.
  - The fix: groups and surfaces stay skinned on a mesh without their UVs. Every mesh swap moves the cloth
    revision (`ClassicLibrary.MeshSwaps`). A swap drops bases its new mesh cannot read
    (`ClothView.DropBasesWithoutUvs`), so a paused frame, which does not rebuild the list, never draws a stale
    base.
- **364444621: instrumentation.** Step lines now name the CPU, run queue, allocated bytes and box hold. The
  `ffx hair gc:` watcher reports stops before each hair frame. This instrumentation is what made the cause
  measurable. It is log-only, and off unless hair-cost logging is on.
- **Removed:** a one-worker gate I had tried. It held a shared FrameWorkers thread, which room loads also use,
  and changed nothing in measurements (r3).

Not changed (follow-ups below): prepared variants keep large arrays; load waits under the in-play budget;
`FailHairJob` caches plain forever; `Build` checks for cancellation only once; dead code.

## The high-detail spikes: measured cause

**Before (B245's synchronous path, `--hair-sync`).** All hair preparation ran on the main thread, and the worst
frame is that work itself:
- `weightsSolve` up to 299 ms
- `pins` up to 421 ms
- `refine` up to 54 ms
- `dispUvs` up to 48 ms

The worker path moves all of it off the main thread.

**The lane's leftover 18–70 ms high-detail frames ("collections inside reads") do not reproduce on x-left.**
- They were measured on hidden x-boss runs (`a*-*.out`: "x-boss run").
- The same lane player (124e0a931) on x-left (r5, r9, r11) gave 2.5–7.6 ms, with one 12.6 ms load-phase apply.
- On x-left the GC is Boehm incremental with a 3 ms time limit (`ffx hair gc: Boehm time limit 3 ms,
  incremental True`). The longest stop seen in r13 was 3.67 ms.

**What still costs main-thread time:**
1. A collection that begins inside a main-thread mesh read. `Mesh.boneWeights` and the other getters allocate;
   the worst is r13c c103 capture, `read boneWeights (gc) 7.68 ms`.
2. The first apply of a variant on an instance: the casting rule (next section), and for sheets, the first
   sheet build (r13 c104 sheets 7.0 ms, with a collection inside).

Both are rare, single frames, and well under the old 35–545 ms.

**The first-swap cost** (`ApplyHairCasting`, split get/mark/rule/set in the log):
- On a model's first apply, the slot rule (`StopHairCasting`) takes 1.1–3.5 ms; the other parts take ≤0.5 ms.
- Later applies take 0.02–0.05 ms.
- The 12–17 ms figures all had a collection starting inside.

The job already precomputes the marks and copies in its Materials stage (`BeginHairMaterials`), so the apply's
rule repeats that work. It is bounded and runs once per instance and variant. I left it as it is; moving the
per-slot assignment into the job is a follow-up.

## Before and after: worst main-thread hair frame (ms), x-left, devsave 52

Phases: "load" means under the load cover; "play" means after the field room shows; F7 and battle are their own
phases.

Before:
- b1 and b2 used player 124e0a931 with `--hair-sync`, which is B245's path; the lane changed nothing in it.
- b1 ran all six cases. b2 repeated only room-hd, f7-hd and battle-hd, so room, f7 and battle have one "before"
  run each.

After:
- r13 ran all six cases; r13b repeated the four marked ones; r13c ran f7 once more.
- All on player 39baf11f3.

| case | before b1 | before b2 | after r13 | after r13b | after r13c |
|---|---|---|---|---|---|
| room (load / play) | 76.8 / 67.9 | – | 2.6 / 2.1 | – | – |
| room, high detail | 35.0 / 352.5 | 142.8 / 545.2 | 6.7 / 9.4 (gc) | 3.6 / 2.1 | – |
| F7 (load / play / F7) | 90.3 / 44.6 / 330.7 | – | 7.4 / 1.1 / 3.6 | 2.8 / 1.0 / 3.1 | 3.9 / 1.2 / 8.4 (gc) |
| F7, high detail | 92.2 / 298.5 / 439.3 | 292.0 / 147.4 / 402.6 | 2.9 / 3.5 / 2.3 | 4.7 / 2.0 / 1.7 | – |
| battle (load / play / battle) | 156.3 / 16.5 / – | – | 3.3 / 1.1 / 2.0 | – | – |
| battle, high detail | 81.2 / 109.0 / – | 52.8 / 69.2 / – | 3.1 / 1.2 / 1.3 | 2.2 / 1.0 / 1.1 | – |

Notes on the table:
- "(gc)": a collection began inside that frame's step (lines above).
- r13 f7 load 7.4 ms is c005's first apply (casting rule 3.2 ms).
- 22 of the 26 after-phases are ≤4.7 ms; the outliers are 6.7–9.4 ms.
- All 13 after runs PASS.
- `look-switch-mesh` passed 5 of 5 with switches=36, badSkin=0, badCloth=0, badVisual=0. Before fix 4, r12 had
  BAD CLOTH lines on paused frames.
- Logs: `review/r13*-*.log`. Phases: `python3 -I review/phases.py <logs>`.

Prepared (self-test `cost on`, x-left):
- Driver 0.093 ms (p99 0.147), 7 field actors.
- 0.092 ms, 6 high-detail actors.
- 0.050–0.051 ms, battle with 3 actors.
- 0 B over 891–1041 frames.
- Before (b1): 0.103 / 0.095 / 0.056 ms, 0 B.

## Pictures

`review/pics2/sbs-c10{2,6,7}-t{000,180}.png`: before on top (`--hair-sync`), after below, pose close-ups.
- Taken with player 124e0a931, which is the lane's worker path. The review fixes after it change only which
  frames are re-applied and cloth on the plain meshes, not the prepared look.
- `WorkerPathDrawsWhatTheSynchronousPathDraws` and the exact sweep on 39baf11f3 cover that.
- I looked at them: hair, sheets and B247's garments are the same and still hang from their pins.
- Pixel difference is 0.15–1.1%, from cloth and spring phase.

## Tests, and how each fails with its rule broken

Lane tests (spot-checked, `mutations.txt`):
- a. UV5 not written back: `WorkerPathDrawsWhatTheSynchronousPathDraws` "c002 sheets off part 0 uv5 count
  Expected 0 But was 7811".
- b. A second job for one variant: `TwoRequestsForOneVariantShareOneJob` "Expected 1 But was 2".
- c. The work done on the calling thread: `TheMainThreadSolvesNothing` "Expected <1e-06 But was 39.08".

Review tests in `HairColdPrepTests.cs` (`review/mutations-review.txt`):
- d. Re-apply allowed: `SyncingAVariantAnInstanceDrawsKeepsItsSheets` "the same sheet draws: the hair keeps its
  motion".
- e. A pruned job not dropped: `AJobWhoseInstanceIsGoneDestroysItsMeshes` "mesh 0 of 2 destroyed Expected True
  But was False".
- f. A pre-empted job put back: `APrewarmThatGivesWayStartsOverAndDrawsTheSame` "mesh 0 of 2 destroyed".
- g. A stale waiter kept: `AVariantNobodyWaitsForAnyMoreIsNotFinished` "Expected 1 But was 2".

Review tests in `ClothListTests.cs` (`review/mutations-cloth.txt`):
- h. Groups and swapped surfaces on without UV 2: `AHairGroupStaysOff…` "Expected -2147483648 But was 2" and
  `ASwappedSurfaceStaysOff…` "But was 0".
- j. Classic surface on: `AClassicSurfaceStaysOff…` "Expected -2147483648 But was 0".
- i. Swap without a revision: `AMeshSwapMovesTheClothRevision` "Expected 1 But was 0".
- k. Swap keeps the base: `ASwapToAMeshWithoutTheUvsDropsTheSurfaceBaseAtOnce` "Expected -2147483648 But was 7".

## Checks

- `tools/unity.sh check` on 39baf11f3: compile ok.
- `FFXU_HD_CENSUS_DIR=… tools/unity.sh test EditMode "Hair|Pose|Cloth|HdFaces|ModelDetail"`: 246/246 pass.
- 31f17f669 adds docs only, so the gate was not rerun.
- `FFXU_XLEFT_DIR=… tools/xleft.sh sweep 7 15 27` on 39baf11f3: 3/3 PASS, 3 exact map/update matches. Mean RGB
  difference 9.228 / 6.921 / 6.683. For comparison, r12 gave 9.186 / 6.918 / 6.683.
- 13 live runs on x-left (the table above). Prepared: driver ≈0.05 ms per 3 actors, 0 B GC per frame.

## Process note

`measure.sh` runs whatever player was last synced, and `xleft.sh run` does not sync. Because of that, r9–r11 ran
the lane's original 124e0a931 and r12 ran e05a7848b. Only r13, which synced explicitly and checked the sha, counts
for "after". The b1/b2 "before" runs are valid: they use B245's path through `--hair-sync`. A run script should
sync, or refuse a player older than HEAD.

## Follow-ups

1. **Rare 5–9 ms first frames.**
   - A collection beginning inside a main-thread mesh read during capture: read through
     `Mesh.AcquireReadOnlyMeshData`, or pooled `GetBoneWeights`/`GetVertices(List<>)`.
   - The first apply's casting rule: assign the slots from the job's precomputed marks and copies.
   - The first sheet build.
2. Prepared variants keep their full arrays (surface data, expanded blend shapes, UV2/4/5, the first instance's
   `ClothView.Binding[]`) for the whole session, up to 8 per model. Only the meshes and slots are needed after
   upload.
3. Loads wait under the 1 ms in-play budget. `PartyPickerStage`, `LoadingView` and `SpoilsModelStage` never call
   `SyncDetailMeshes`, so after a timed-out wait a model there stays plain.
4. One worker exception caches the variant as plain, with no drape or garment hang, for the session; it is never
   retried.
5. `Build` checks for cancellation once; `HairSurface.Build` cannot be stopped and holds a FrameWorkers thread.
6. Dead code and test-only state in runtime: `HairSurface.PinContacts`, `CastSplit`, the timing fields on
   `HairPrepared`, `LastHairPrepared`, `HairJobsAsked`/`HairJobsStarted`, and `HairJob.Token`. Also the
   instrumentation in hot paths: the alloc counter per step and `--hair-gc-watch`.
7. In the plain-mesh window, high-detail cloth stays skinned (correct, but no drape for that moment), then the
   swap shows it.
8. Have the player-run scripts sync the player or check its sha (see the process note).

## Owner check

Use devsave 52 with Remastered and high-detail field models on (F12). Load kami01, press F7 to Classic and back
twice, then start a battle (34). Watch Yuna's, Rikku's and Lulu's hair and the garments as each model appears and
on each F7. You should see no hitch, at most a one-frame swap from plain to prepared hair, garments still hanging
from their pins, and no flicker of cloth on the plain meshes.
