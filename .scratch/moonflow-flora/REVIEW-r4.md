verdict: land with follow-ups

Reviewer: independent, read-only. Scope: 66eae9c3a, plus a check of the merge f61f2633a. No builds or runs.
Nothing blocks landing. Skipping the classifier changes no placed plant, colour or material in Moonflow rooms. It does
change one indirect output (finding 1). SideWork is safe: it cannot deadlock and frees nothing early.

Paths are under unity/FFXUnity/Assets/FFXU/.

1. should-fix: the skip changes `RawRelevant`, which controls the reveal rebuild, so the "changes nothing" claim is
   not quite true. Runtime/Look/Foliage/FoliageRuntime.cs:3480 marks a part relevant when
   `output.Crystal != null && output.SceneKinds != null && GrowsOn(SceneKinds[mi])`. Before this commit, a Moonflow
   room with a non-empty palette got an empty but non-null `output.Crystal` (look is never Lake for Moonflow, and
   FloraMacalania.ComputeData returns `new BuiltData()` for any set other than Macalania), plus SceneKinds. So hidden
   GroundSoil, GroundRock or Mound parts counted as relevant.
   Now both are null. In a Moonflow room, a rock, soil or mound part that starts hidden and appears later (after a
   battle return, a fade or a staged cutscene) no longer triggers a flora rebuild. Its triangles then never reach
   FloraGroundSupport, so no bank copies are placed on it. The reverse is also true: the old trigger was incidental
   (it existed only because of an empty crystal set) and caused rebuilds that added nothing for crystals.
   Fix: choose one of these on purpose. (a) Accept the change and say so in the commit or BACKLOG B578.
   (b) Keep the rebuild for Moonflow by adding a Moonflow bank-ground test at :3480 that does not depend on
   SceneKinds, for example IsClassicMap with ZWrite, which matches what support.AddTriangles takes.
   Then tighten the comment at :1208.

2. should-fix (low): the side work ignores cancellation. FoliageRuntime.cs:1131 calls `FrameWorkers.Run(() => Claim(true))`
   without the token. If the outer worker is cancelled or throws between :3372 and :3446 (any ct check in steps 7-8,
   for example on a room change), ComputeMoonflow still runs to the end. If it was still queued, it runs later. Either
   way it holds a FrameWorkers slot (2-4 threads, shared with floor, texture and room-reveal work) for its full time
   and then throws away the result. It does no harm to data: ComputeMoonflow reads only managed copies
   (FoliageMeshCopy arrays, MatInfos, donors, floor.Field, the support grid), and the GC keeps those alive. It never
   touches the mesh snapshots that DisposeStaged / PendingSnapshotRelease free, and SideWork catches every
   exception, so none goes unobserved.
   Fix: pass `ct` to SideWork, use `FrameWorkers.Run(..., ct)` so a queued item is dropped, and check
   `ct.IsCancellationRequested` at the top of Claim(true).

3. nit: worker allocation accounting in the editor. LaunchWorker's `setup.WorkerBytes` uses AllocCounter. In the
   editor that is GC.GetAllocatedBytesForCurrentThread, so allocations made by the Moonflow copies are no longer
   counted when the work runs on the side worker. Players use Boehm's process-wide total, so they are not affected.
   `WorkerMs` also stops including the Moonflow time, which is the point of the change. Fix: note it in the log line
   (the Moonflow line already prints its own ms), or ignore it.

4. nit: the tests do not cover the case the commit title is about. Tests/EditMode/FoliageSideWorkTests.cs
   - JoinRunsTheWorkItselfWhenNoWorkerTookIt never calls Start(), so it does not test the race between Start and
     Join: Join claims the work first, then the stale queued Claim(true) runs and must do nothing.
   - TheWorksExceptionReachesTheJoin covers only an exception on the inline path, not one thrown on the side worker.
   - The FloraRegionTests case checks only the truth table of ClassifiesScene. Nothing checks that ComputeRegionSet's
     outputs that matter are unchanged for Moonflow (see finding 1).
   Fix: add a test that calls Start(), then Join() at once, then waits a moment and asserts runs == 1. Add one that
   throws after `started.Set()` to cover the exception on the side path.
   Flakiness is low. StartedWorkRunsOnceAndJoinWaitsForIt waits up to 5 s for a free FrameWorker. It fails only if
   the shared pool is fully busy for 5 s during the EditMode run. Once `started` is set, the RanBeside assertion
   always holds.

Checked and fine:
- Every consumer of what the classifier writes, followed for the Moonflow set:
  - FloraLake.IsLakeRoom requires Macalania, and RoomLook never returns Lake for Moonflow, so MatNeedsLakeCopy,
    MatLakeDeep and MatLakeRefusal stayed at their defaults. AddLakePlans still runs and sees all false, as before.
  - VineTint and VineSkin return zero / null for any set other than Macalania, the same as the WorkerOutput defaults,
    so `_vines.Tint` and the vine skin at :3770 are unchanged.
  - Crystal was always empty for Moonflow, so ApplyData case 8 calls `_crystal?.Clear()` either way.
  - The palette is used only by VineTint, VineSkin and Crystal, all gated on Macalania. The "palette 3 leaf + 0
    ground colour(s)" in genk01 changed no look.
  - SceneKinds' only other reader is :3480 (finding 1).
  - Heroes: the skip requires HeroPlacements.Count == 0, and hero tables load only for Macalania (e16ebf442).
  - No tool or test parses the "ffx flora set" or "ffx flora lake" log lines.
  - Default rooms are unchanged: they still return at the earlier Default check.
- What ComputeMoonflow reads while steps 7-8 run:
  - setup.Parts and MatInfos, which are not changed after setup.
  - floor.Field / FieldRect, written only in BakeField.
  - The FloraGroundSupport grid (_tris and _grid), filled at step 6 and only read afterwards. Several threads reading
    a Dictionary with no writer is safe.
  - The donors list, filled at step 3. Families copies it into new lists, and Emit only reads donors.
  - FloraMoonflow.Look is static readonly. The RNG is a local seeded uint.
  - Steps 7-8 write none of these. Enqueuing into FrameWorkers takes a lock, and the event's Set/Wait act as memory
    barriers, so each side sees the other's writes.
- SideWork itself:
  - Interlocked.Exchange makes sure only one thread claims the work.
  - If the pool is full, Join runs the work inline. If a worker already holds it, Join waits on work that is running
    and has no waits of its own. Join from a FrameWorker thread (the outer worker) therefore cannot deadlock.
  - The exception is rethrown with ExceptionDispatchInfo, so the outer task faults and ConsumeWorkerResult logs it.
  - RanBeside and _result are read only after Wait.
  - The ManualResetEventSlim is never disposed, which is fine: it uses Monitor and creates a kernel handle only if
    `.WaitHandle` is read, which SideWork never does, so there is no leak per room.
  - The task returned by FrameWorkers.Run is discarded, but Claim catches everything, so it always succeeds.
- The output is the same on either thread: the seed is fixed, and the code runs the same way wherever it runs.
- Merge f61f2633a: `git diff 66eae9c3a f61f2633a` shows no change to any Foliage, Flora or FrameWorkers file or the
  foliage tests, and the runtime tree has no conflict markers.
