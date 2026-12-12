blocked 04ad9a4a3

# B246 hair-cold-prep: report

**State.** All work is committed on `lane/hair-cold-prep` (tip 04ad9a4a3; ffxu-dev aa9eb25fc merged at 93dc0d9a6).
Gates are green and the six live runs pass, but the goal is not met in the three high-detail cases: a garbage
collection that begins inside one mesh read still holds the main thread for 18 to 70 ms. That needs a decision
before this is called done.

## Changes (under `unity/FFXUnity/Assets/FFXU/`)

- `Runtime/Look/Hair/HairMeshArrays.cs`: a mesh as arrays, read a step at a time (`HairPartData` :21,
  `ReadStep` :90, `ReadShapeStep` :139); blend shapes read into one buffer and kept as the run a frame moves
  (:188), made full on the worker (:207); `HairMeshWriter` writes back a step at a time (:292).
- `Runtime/Look/Hair/HairSource.cs`: the synchronous chain on arrays, for the worker (`SolvePart` :204), with
  B247's garment hang in its place (:233). `HairVariant` :19 carries the garment flag.
- `Runtime/Look/Hair/HairPrepBudget.cs`: a frame's share (1 ms, 0.25 ms for a prewarm) and a swap's share (:63).
- `Runtime/Look/Hair/HairPrepCost.cs`: steps, the frame line, `SessionMs`/`WorkerMs` (:301/:195) for tests.
- `Runtime/ClassicLibrary.Hair.cs`: one job a variant, a queue of two, a cache of eight, plain meshes until
  ready, one swap a frame (`ApplyInstanceMeshes` :153, `AskHair` :337, `StartHairJob` :611, `StepHairJob` :659,
  `FinishHairJob` :847, `WaitHairAsync` :375, `PrewarmHair` :402, `DropHairJobs` :602).
- B247 after the merge: garments hang on the worker path too, and on the base-mesh path for models whose hair is
  not rebuilt (`ApplyBaseMeshes` :191, `GarmentsWanted` :478, `CaptureGarments` :493;
  `Runtime/Effects/GarmentSkin.cs` `ISource` :136).
- `Runtime/ClassicLibrary.cs`: `HairPlain` :1322; the old path stays as `ApplyInstanceMeshesSync` :647 (`--hair-sync`).
- Tests: `Tests/EditMode/HairColdPrepTests.cs` (three), `HairStackTests.cs` :49, `ClothGarmentTests.cs` :539.
  `docs/dev-tools.md` :497.

## Before and after: worst main-thread hair frame (ms)

| case | before | a2 | a3 | final |
|---|---|---|---|---|
| first room load | 41.9 | 2.1 | 3.8 | 2.5 |
| room load, high detail | 176.6 | 6.4 | 61.5 | 69.6 |
| F7 Classic to Remastered | 191.8 | 14.2 | 3.5 | 3.5 |
| F7, high detail | 195.1 | 10.1 | 11.1 | 42.1 |
| battle start | none (warm) | 5.9 | 4.2 | 1.2 |
| battle, high detail | 54.0 | 3.1 | 17.4 | 17.8 |

Before: B245's synchronous path. a2, a3, final: the same six runs on x-boss, hidden, devsave 52 (a2 and a3 before
ffxu-dev was merged). Hair work a variant, final: main thread 0.3 to 4.2 ms (before, c102: 112.9 ms), worker 2 to 264 ms.

## Tests (EditMode `Hair|Pose|Cloth|HdFaces|ModelDetail`: 236 of 236)

- `WorkerPathDrawsWhatTheSynchronousPathDraws`: six models, three looks, every mesh channel compared exactly.
  With UV5 not written back: fails "c002 sheets off part 0 uv5 count | Expected: 0 | But was: 7811".
- `TwoRequestsForOneVariantShareOneJob`. With a second job asked while one runs: fails "two requests for one
  variant ask for one job | Expected: 1 | But was: 2".
- `TheMainThreadSolvesNothing`. With the work done on the calling thread: fails "the main thread solved no
  weights | Expected: less than 1E-06 | But was: 39.08".

## Checks

- `tools/unity.sh check` ok. Sweep 7/15/27 on x-left: 3 exact (mean RGB difference 9.262 / 6.891 / 6.681).
- Six live runs PASS; `look-switch-mesh` switches=36, badSkin=0, badCloth=0, badVisual=0.
- Once prepared: driver 0.052 and 0.051 ms (seven actors), 0.048 ms (six, high detail), 0 B a frame.

## Open

- The 18 to 70 ms frames are collections beginning inside a read (`read bindposes (gc) 68.64 ms`). They vary run
  to run: a2 had 6.4 ms in the same case. The reads allocate as the old path did, and each actor's worker
  allocates at the same time. Candidates: one worker at a time across actors, less garbage in the hang, preparing
  while the loading screen is up.
- The first swap on an instance costs 1.4 to 16.8 ms in `ApplyHairCasting` (B245's); later swaps 0.03 ms.
- Not verified: the profiler's GC time reads 0.00 in every frame, and the runtime reports no bytes for a thread.
- Models whose hair is not rebuilt keep the base-mesh path; B247's census covers them, the equality test does not.

## Owner check (B246)

With Remastered on, load save 52, press F7 both ways, start a battle. Hair comes in a moment after the actor
does (plain, then swapped in one frame) and looks as before. Garments still hang from their pins.
