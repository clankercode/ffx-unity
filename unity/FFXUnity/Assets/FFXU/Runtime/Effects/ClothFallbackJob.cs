// FFXU (lane B194, hd-sleeves): the C# cloth's per-frame step as one Burst job over every surface it drives.
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B194: the running step of <see cref="ClothFallback.Advance"/> (skin, warp test, integrate, finite test,
    /// measure) for many surfaces at once, Burst-compiled and spread over the job workers.
    /// <para>
    /// Lane B243: a surface's simulation state lives here, in <see cref="Memory"/>: ranges of persistent native buffers
    /// (its topology's constants, its places and velocities, its skin, its texels) that the job reads and writes in
    /// place. A surface takes them when it first steps and gives them back when it stops (<see cref="Release"/>), on a
    /// room change (<see cref="ReleaseAll"/>), on quit and when the view is disposed (<see cref="Dispose"/>; review B243:
    /// <c>ClothView.Dispose</c> is what frees it, which the effects runtime's <c>OnDestroy</c> calls: a runtime that is
    /// only disabled keeps it until then). Between, a frame brings the job only what changed: the bones as drawn (each
    /// renderer's read once and copied once, <see cref="Pack"/>), the step's time and kind. The pose is the job's too:
    /// it skins every slot, takes the surface's scale and places the body's capsules.
    /// </para>
    /// <para>
    /// The managed arrays of <see cref="ClothFallback.State"/> stay the twin the tests compare with (<see cref="Run"/>
    /// and <see cref="ReadState"/> copy the state into them for whoever reads it). The game's path, <see cref="Pack"/>,
    /// <see cref="Schedule"/>, <see cref="Complete"/>, copies nothing back. A surface that must start again (first frame,
    /// cut, warp, non-finite result) is reported, as before. Same maths as the managed step (EditMode test
    /// <c>TheBurstStepMatchesTheManagedStep</c>).
    /// </para>
    /// </summary>
    internal static class ClothFallbackJob
    {
        internal const int SkinBad = 1, Started = 2, NotFinite = 4, StartedFromGame = 8;
        internal const int NeedsStart = Started;

        internal struct Task
        {
            /// <summary>Lane B243: the surface's place in the slot arena (<see cref="Memory.Slot"/>), and its edges' and capsules'.</summary>
            public int Slot, Count, Edge, EdgeCount, Cap, CapCount, Matrix, MatrixCount;
            /// <summary>Lane B551: the surface's place in the box arena (<see cref="Memory.Box"/>) and how many boxes it holds.</summary>
            public int Box, BoxCount;
            public int Rigid, Running, CanFromGame, CanFromGameOnNotFinite;
            public float Dt;
            /// <summary>
            /// The game time between the skin the surface's pins are tested against (<see cref="ClothFallback.State.SkinPrev"/>:
            /// the state's moment) and this frame's: the frame's before the <see cref="ClothFallback.StepSeconds"/> cap (the
            /// warp rule); on a held frame or a far step, since the last step ended.
            /// </summary>
            public float GameDt;
            public float FollowDamping, TerminalGravity, AirDamping, CompressStiffness, SkinRetention;
            /// <summary>
            /// Lane B241: the surface's step this frame (<see cref="ClothFallback.StepKind"/>): 0 a full one;
            /// <see cref="FarStep"/> one step for two frames (over their time); <see cref="FarHold"/> no step (the frame
            /// is drawn ahead of the last; unless a pin jumps: then it begins again, like any other); <see cref="LeaveFar"/>
            /// the step that ends the half rate, over the time the held frames owed it; entering it is a full one.
            /// </summary>
            public int Far;
            /// <summary>
            /// Lane B241: on a hold, the seconds between the step's state and the end of this frame: the cloth is drawn
            /// that far ahead of the state, at the state's velocity (<see cref="ClothFallback.LagAt"/>). 0 on any step.
            /// </summary>
            public float Lag;
            /// <summary>Lane B534: 1 when a start ends with the body (<see cref="ClothFallback.BodyLast"/>).</summary>
            public int BodyLast;
        }

        internal struct Result
        {
            public int Status, Edges, Stretched;
            public float MaxStretch, MaxSpeed;
            /// <summary>Fastest free slot against its anchor pin's skin (bind units/s; <see cref="ClothFallback.State.MaxSlip"/>).</summary>
            public float MaxSlip;
            /// <summary>Farthest a pin moved this frame (bind units).</summary>
            public float PinMove;
            /// <summary>
            /// Lane B243: the surface's scale this frame, as the job took it from the bones as drawn (<see cref="ClothFallback.State.Scale"/>);
            /// 0 when the skin was bad.
            /// </summary>
            public float Scale;
        }

        // ---- the memory of the surfaces (lane B243) ------------------------------------------------------------------
        // Three arenas, each a set of buffers that grow together: a surface holds a range of the slot arena's (its slots,
        // at one place in every buffer: constants, state, texels), of the edge arena's and of the capsule arena's, from
        // the step that takes it to its stop. Nothing of a surface moves while it holds its ranges.
        private static NativeArray<float3> _rest, _x, _v, _p, _skin, _now;
        private static NativeArray<BoneWeight> _weights;
        private static NativeArray<byte> _flags;
        private static NativeArray<int> _anchor, _edgeA, _edgeB, _capBone;
        private static NativeArray<float> _tether, _edgeLen, _capR, _capWr;
        private static NativeArray<Vector4> _gameCur, _texels;
        private static NativeArray<float3> _capA, _capB, _capWa, _capWb;
        /// <summary>Lane B551: the body's boxes in bind space (centre, unit axes, the surface's half extents) and in world space (with the margin).</summary>
        private static NativeArray<int> _boxBone;
        private static NativeArray<float3> _boxC, _boxU, _boxV, _boxW, _boxH, _boxWc, _boxWu, _boxWv, _boxWw, _boxWh;
        private static readonly Ranges Slots = new(), Edges = new(), Capsules = new(), Boxes = new();
        private static readonly List<Memory> _live = new(), _retired = new();
        private static readonly Stack<Memory> _spare = new();
        // per frame: the surfaces' tasks and results, and the bones as drawn (a renderer's skin matrices, once each)
        private static NativeArray<Task> _tasks;
        private static NativeArray<Result> _results;
        private static NativeArray<float4x4> _matrices;
        private static bool _hooked;

        /// <summary>
        /// Lane B243: what a surface holds in the job's memory: its slots (<see cref="Slot"/>: the same place in every
        /// buffer of the slot arena), its edges and the body's capsules it collides with.
        /// </summary>
        internal sealed class Memory
        {
            internal ClothFallback.State? Owner;
            internal int Slot, Count, Edge, EdgeCount, Cap, CapCount;
            /// <summary>Lane B551: its boxes' place in the box arena and how many it holds.</summary>
            internal int Box, BoxCount;
            /// <summary>A rigid surface's one matrix in the frame's staging (<see cref="Pack"/>).</summary>
            internal int Matrix;
        }

        /// <summary>
        /// Lane B243: the ranges the surfaces hold in one arena, in the order of their places. <see cref="Take"/> gives
        /// the first gap that fits and notes the arena's <see cref="Capacity"/> when none does (the caller fits every
        /// buffer of the arena to it); <see cref="Give"/> returns one.
        /// </summary>
        private sealed class Ranges
        {
            private readonly List<int> _at = new(), _size = new();
            public int Capacity { get; private set; }
            /// <summary>Entries held.</summary>
            public int Held { get; private set; }
            public int Count => _at.Count;

            public int Take(int n)
            {
                // review B243: nothing to hold (a surface without edges) takes no entry, so every entry's place is its own, as
                // Give's search needs: a second entry at a place would let it give back the other's range
                if (n <= 0) return 0;
                int start = 0, i = 0;
                while (i < _at.Count && _at[i] - start < n) start = _at[i] + _size[i++];
                if (start + n > Capacity) Capacity = Math.Max(256, Mathf.NextPowerOfTwo(start + n));
                _at.Insert(i, start);
                _size.Insert(i, n);
                Held += n;
                return start;
            }

            public void Give(int at)
            {
                int i = _at.BinarySearch(at);
                if (i < 0) return;
                Held -= _size[i];
                _at.RemoveAt(i);
                _size.RemoveAt(i);
            }

            public void Clear()
            {
                _at.Clear();
                _size.Clear();
                Capacity = 0;
                Held = 0;
            }
        }

        /// <summary>Lane B243 (the checks): surfaces holding memory.</summary>
        internal static int LiveBlocks => _live.Count;
        /// <summary>Lane B243 (the checks): a renderer's skin matrices copied into the job's memory, one a renderer a frame.</summary>
        internal static int FrameCopies;

        internal static bool HasBuffers => _tasks.IsCreated;

        /// <summary>
        /// Lane B241: the main thread's parts of the last <see cref="Run"/>, in ms: the pose (<see cref="PoseMs"/>: lane
        /// B243, the bones read and copied into the job's memory, once a renderer), packing what changed into the tasks
        /// (<see cref="PackMs"/>), the Burst step from its schedule to its completion (<see cref="StepMs"/>) and what the
        /// main thread stood still for it (<see cref="WaitMs"/>); <see cref="BackMs"/> is what the completion did after
        /// the wait (lane B243: the results and the memory given back: no state is copied). Clock reads only.
        /// </summary>
        internal static double PackMs, PoseMs, StepMs, WaitMs, BackMs;
        private static double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        private static double MsSince(long from) => Ms(System.Diagnostics.Stopwatch.GetTimestamp() - from);

        /// <summary>
        /// Lane B241 (checks, <c>--cloth-job=</c>): how the step runs. <c>scheduled</c>: the job over the workers (B194).
        /// <c>run</c>: at once on the main thread, through the job's Burst-compiled entry point. <c>abab</c>: scheduled on
        /// even frames and run on odd ones, so one run measures both (<see cref="LastScheduled"/> says which ran last).
        /// </summary>
        internal static readonly string Mode = (GameSettings.Arg("cloth-job") ?? "scheduled").ToLowerInvariant();
        private static int _frames;
        /// <summary>The last <see cref="Run"/> scheduled the job (false: it ran the step on the main thread).</summary>
        internal static bool LastScheduled = true;
        /// <summary>The job system's worker threads (Burst's steps are spread over them when the job is scheduled).</summary>
        internal static readonly int Workers = JobsUtility.JobWorkerCount;
        private static bool TakeScheduled() => ModeOverride >= 0 ? ModeOverride == 1 : Mode switch { "run" => false, "abab" => (_frames++ & 1) == 0, _ => true };
        /// <summary>Tests choose how the next steps run (1: scheduled, 0: on the main thread; -1: the run's mode).</summary>
        internal static int ModeOverride = -1;

        /// <summary>Surfaces of this frame (filled by the caller, then <see cref="Run"/>).</summary>
        internal static readonly List<ClothFallback.State> Batch = new();
        internal static readonly List<float> BatchDt = new();
        internal static readonly List<bool> BatchStart = new();
        internal static readonly List<bool> BatchFresh = new();
        /// <summary>
        /// Lane B241: per surface the step it takes (<see cref="Task.Far"/>, as <see cref="ClothFallback.StepKind"/>: EnterFar
        /// is a full one) and the state's lag in seconds (<see cref="Task.Lag"/>). One entry a surface, read only while
        /// <see cref="HalfRate"/> is set: a list an earlier step left behind is never read for one that knows nothing of it.
        /// </summary>
        internal static readonly List<int> BatchFar = new();
        internal static readonly List<float> BatchLag = new();
        /// <summary>
        /// True from the caller that filled <see cref="BatchFar"/> and <see cref="BatchLag"/> for the step it is about
        /// to pack; the completion clears it. A list an earlier step left behind is thus never read for one that knows
        /// nothing of the half rate.
        /// </summary>
        internal static bool HalfRate;
        internal const int FarStep = (int)ClothFallback.StepKind.FarStep, FarHold = (int)ClothFallback.StepKind.FarHold, LeaveFar = (int)ClothFallback.StepKind.LeaveFar;
        private static int _count;
        private static long _scheduledAt;
        private static double _runMs;
        /// <summary><c>--cloth-job=noflush</c> (an A/B run): the scheduled job is left in the batch until the main thread syncs.</summary>
        private static readonly bool Flush = GameSettings.Arg("cloth-job") != "noflush";
        private static Unity.Jobs.JobHandle _pending;
        /// <summary>True while a scheduled step is in flight (<see cref="Schedule"/> ran, <see cref="Complete"/> not yet).</summary>
        internal static bool Pending => _count != 0 && !_pending.IsCompleted;
        /// <summary>
        /// Lane B243: true from a scheduled <see cref="Schedule"/> to its <see cref="Complete"/> (or <see cref="Dispose"/>),
        /// whether or not the workers have finished: the job's handle is completed and memory released meanwhile is given
        /// back at the end of that, never before (Unity's safety checks want the handle completed before a buffer it
        /// names is freed, and a finished job is still in flight until then).
        /// </summary>
        private static bool InFlight;

        /// <summary>
        /// Steps every surface of <see cref="Batch"/> (whose bones are posed for this frame) by its dt: skins it,
        /// runs its integration or Burst settle (on start/cut/warp/non-finite), and measures it. Returns, per surface,
        /// the status bits; a surface with <see cref="SkinBad"/> has no usable skin this frame. Then, for the tests and
        /// the checks, copies each surface's stepped state into its managed arrays (<see cref="ReadState"/>). The three
        /// parts at once: <see cref="Pack"/>, <see cref="Schedule"/>, <see cref="Complete"/>.
        /// </summary>
        internal static void Run(List<Result> results, uint update = 0, int room = 0)
        {
            if (Pack(update, room) == 0) { results.Clear(); return; }
            Schedule();
            Complete(results);
            for (int k = 0; k < Batch.Count; k++) ReadState(Batch[k]);
        }

        /// <summary>
        /// For the tests: <see cref="ReadState"/> for every surface of the last step (the game's step leaves its state in
        /// the job's memory; a test that reads a surface's arrays asks for its copy).
        /// </summary>
        internal static void ReadBatch()
        {
            for (int k = 0; k < Batch.Count; k++) ReadState(Batch[k]);
        }

        /// <summary>
        /// Lane B241: the main thread's part before the step; lane B243: it brings the job only what changed. Reads each
        /// renderer's bones once for all of its cloth surfaces and copies its skin matrices into the job's memory once
        /// (<see cref="PoseMs"/>); a rigid surface brings its own matrix. Then a task a surface (<see cref="PackMs"/>):
        /// where its memory is, the step's time and kind, and the game's texels a start may take. A surface without
        /// memory (its first step, or one since it stopped) takes it here (<see cref="Acquire"/>). Returns the number of
        /// surfaces (0: nothing to step). Then <see cref="Schedule"/>, any other main-thread work (the job runs on the
        /// workers meanwhile), then <see cref="Complete"/>. The buffers and <see cref="Batch"/> are the job's in between.
        /// </summary>
        internal static int Pack(uint update, int room)
        {
            int n = Batch.Count;
            if (n == 0) return 0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Hook();
            // a step left in flight is waited for first: its buffers are about to be this step's
            if (InFlight) { _pending.Complete(); InFlight = false; }
            if (_retired.Count != 0) Retire();
            Fit(ref _tasks, n);
            Fit(ref _results, n);
            bool farListed = HalfRate && BatchFar.Count == n, blendListed = HalfRate && BatchLag.Count == n;

            // ---- the pose: a renderer's bones are read once for all of its surfaces (B241's one-read frame) ----
            int serial = ClothFallback.NextPoseSerial();
            for (int k = 0; k < n; k++)
            {
                var st = Batch[k];
                if (st.Mem == null || !Fits(st)) Acquire(st);
                if (st.Bones != null) ClothFallback.ReadBones(st, serial);
            }
            // ---- ... and each renderer's skin matrices go into the job's memory once; a rigid surface brings its own ----
            var m4 = _matrices.Reinterpret<Matrix4x4>();
            int mats = 0;
            for (int k = 0; k < n; k++)
            {
                var st = Batch[k];
                var frame = st.Bones != null ? ClothFallback.FrameOf(st) : null;
                int bones = frame != null ? frame.Bones.Length : 1;
                if (frame != null && frame.Serial == serial) continue;
                if (frame != null) frame.Serial = serial;
                Fit(ref _matrices, mats + bones);
                m4 = _matrices.Reinterpret<Matrix4x4>();
                if (frame != null)
                {
                    frame.Place = mats;
                    NativeArray<Matrix4x4>.Copy(frame.M, 0, m4, mats, bones);
                    FrameCopies++;
                }
                else
                {
                    m4[mats] = st.Rigid != null ? st.Rigid.localToWorldMatrix : Matrix4x4.identity;
                    st.Mem!.Matrix = mats;
                }
                mats += bones;
            }
            long posed = System.Diagnostics.Stopwatch.GetTimestamp();
            PoseMs = Ms(posed - t0);

            // ---- a task a surface: nothing of its state is copied ----
            var gc = _gameCur.Reinterpret<Vector4>();
            for (int k = 0; k < n; k++)
            {
                var st = Batch[k];
                var cp = st.Params;
                var mem = st.Mem!;
                int far = farListed ? BatchFar[k] : 0;
                bool hold = far == FarHold;
                bool fresh = k < BatchFresh.Count && BatchFresh[k];
                bool hasGameBase = st.HasGame && st.GameRoom == room && st.GameCur.Length == mem.Count && update >= st.GameUpdate;
                bool canFromGame = hasGameBase && update - st.GameUpdate <= (fresh ? 0u : 3u);
                bool canFromGameOnNotFinite = hasGameBase && update == st.GameUpdate;
                // the game's own texels, for a start that may take them (the only state a frame brings along)
                if (canFromGame || canFromGameOnNotFinite) NativeArray<Vector4>.Copy(st.GameCur, 0, gc, mem.Slot, mem.Count);
                var frame = st.Frame;
                _tasks[k] = new Task
                {
                    Slot = mem.Slot, Count = mem.Count, Edge = mem.Edge, EdgeCount = mem.EdgeCount, Cap = mem.Cap, CapCount = mem.CapCount,
                    Box = mem.Box, BoxCount = mem.BoxCount,
                    Matrix = frame != null ? frame.Place : mem.Matrix, MatrixCount = frame != null ? frame.Bones.Length : 1,
                    Rigid = frame != null ? 0 : 1, Running = BatchStart[k] ? 0 : 1,
                    CanFromGame = canFromGame ? 1 : 0, CanFromGameOnNotFinite = canFromGameOnNotFinite ? 1 : 0,
                    // the game time its pins move in (their skin since the state's moment): the step's; a held frame's, the
                    // time its cloth is drawn ahead (its warp test)
                    Dt = ClothFallback.StepSeconds(BatchDt[k]),
                    GameDt = Math.Max(0f, hold ? (blendListed ? BatchLag[k] : st.FarClock) : BatchDt[k]),
                    FollowDamping = cp.FollowDamping, TerminalGravity = cp.TerminalGravity, AirDamping = cp.AirDamping,
                    CompressStiffness = cp.CompressStiffness, SkinRetention = cp.SkinRetention,
                    Far = far, Lag = blendListed ? BatchLag[k] : 0f,
                    BodyLast = ClothFallback.BodyLast ? 1 : 0,
                };
            }
            _count = n;
            PackMs = MsSince(posed);
            return n;
        }

        /// <summary>
        /// Lane B241: starts the packed surfaces' Burst step on the job system's workers and returns at once;
        /// <see cref="Complete"/> waits for it. <c>--cloth-job=run</c> steps on the main thread here instead.
        /// </summary>
        internal static void Schedule()
        {
            var job = new StepJob
            {
                Tasks = _tasks, Results = _results, Matrices = _matrices, GameCur = _gameCur,
                Rest = _rest, Weights = _weights, Flags = _flags, Anchor = _anchor, TetherLen = _tether,
                EdgeA = _edgeA, EdgeB = _edgeB, EdgeLen = _edgeLen, CapBone = _capBone, CapA = _capA, CapB = _capB, CapR = _capR,
                CapWa = _capWa, CapWb = _capWb, CapWr = _capWr, X = _x, V = _v, P = _p, Skin = _skin, Now = _now, Texels = _texels,
                BoxBone = _boxBone, BoxC = _boxC, BoxU = _boxU, BoxV = _boxV, BoxW = _boxW, BoxH = _boxH,
                BoxWc = _boxWc, BoxWu = _boxWu, BoxWv = _boxWv, BoxWw = _boxWw, BoxWh = _boxWh,
            };
            LastScheduled = TakeScheduled();
            long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (LastScheduled)
            {
                _pending = job.Schedule(_count, 1);
                InFlight = true;
                // a scheduled job waits in the job system's batch until the main thread flushes it or syncs: without this
                // call the workers began the step only when the main thread came back for it, which then stood still for
                // its whole run (0.39 ms a frame in the hall)
                if (Flush) Unity.Jobs.JobHandle.ScheduleBatchedJobs();
            }
            else { job.Run(_count); _pending = default; _runMs = MsSince(s0); }
            _scheduledAt = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Waits for the scheduled step and returns the status bits in <paramref name="results"/>. Lane B243: the stepped
        /// state stays where the job wrote it, in each surface's memory; nothing is copied back (<see cref="BackMs"/> is
        /// the results and the memory given back since the schedule). <see cref="WaitMs"/> is the time the main thread
        /// stood still for the job.
        /// </summary>
        internal static void Complete(List<Result> results)
        {
            results.Clear();
            int n = _count;
            if (n == 0) return;
            long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _pending.Complete();
            InFlight = false;
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int k = 0; k < n; k++) results.Add(_results[k]);
            // lane B243: memory released while the step was in flight is given back now that nothing writes it
            if (_retired.Count != 0) Retire();
            // each part between its own two clock reads (the first build read all three at the end: "pack" was the whole run)
            if (LastScheduled) { StepMs = Ms(t2 - _scheduledAt); WaitMs = Ms(t2 - c0); }
            else { StepMs = _runMs; WaitMs = _runMs; }
            BackMs = MsSince(t2);
            HalfRate = false;
        }

        /// <summary>
        /// Lane B241: copies the texels the job wrote for surface <paramref name="b"/> of the last <see cref="Run"/> into
        /// the managed atlas at <paramref name="at"/> (one copy; the main thread writes no texel itself). Nothing for a
        /// surface whose skin was bad (the caller clears its slots).
        /// </summary>
        internal static void CopyTexels(int b, Vector4[] texels, int at)
        {
            var t = _tasks[b];
            NativeArray<Vector4>.Copy(_texels, 2 * t.Slot, texels, 2 * at, 2 * t.Count);
        }

        /// <summary>For the checks: the texels the last <see cref="Run"/> wrote for surface <paramref name="b"/>.</summary>
        internal static Vector4[] TexelsOf(int b)
        {
            var t = _tasks[b];
            var r = new Vector4[2 * t.Count];
            NativeArray<Vector4>.Copy(_texels, 2 * t.Slot, r, 0, r.Length);
            return r;
        }

        // ---- the memory (lane B243) ----------------------------------------------------------------------------------

        /// <summary>
        /// Gives <paramref name="st"/> its ranges in the arenas and fills them: its topology's constants and its body's
        /// capsules once; its state (<see cref="WriteState"/>) from the managed arrays, which are a fresh surface's zeros
        /// or the managed twin's (a test that steps a surface by hand and then by the job). The arenas grow when no gap
        /// fits; a step in flight is waited for first, as it is writing them.
        /// </summary>
        internal static Memory Acquire(ClothFallback.State st)
        {
            var t = st.Topo!;
            var radii = st.CapsuleRadius;
            int caps = 0;
            for (int c = 0; c < radii.Length; c++) if (radii[c] > 0f) caps++;
            var halves = st.BoxHalf;
            int boxes = 0;
            for (int c = 0; c < halves.Length; c++) if (halves[c].x > 0f) boxes++;
            // review B243: rebuilt for another topology while it still held memory (the pack's Fits): the old ranges go back first
            if (st.Mem != null) Release(st);
            if (InFlight) { _pending.Complete(); InFlight = false; }
            if (!_spare.TryPop(out var mem)) mem = new Memory();
            mem.Owner = st;
            mem.Count = t.Count;
            mem.EdgeCount = t.EdgeA.Length;
            mem.CapCount = caps;
            mem.Slot = Slots.Take(mem.Count);
            mem.Edge = mem.EdgeCount > 0 ? Edges.Take(mem.EdgeCount) : 0;
            mem.Cap = caps > 0 ? Capsules.Take(caps) : 0;
            mem.BoxCount = boxes;
            mem.Box = boxes > 0 ? Boxes.Take(boxes) : 0;
            FitArenas();
            int slot = mem.Slot, edge = mem.Edge;
            NativeArray<Vector3>.Copy(t.Rest, 0, _rest.Reinterpret<Vector3>(), slot, mem.Count);
            NativeArray<BoneWeight>.Copy(t.Weights, 0, _weights, slot, mem.Count);
            NativeArray<byte>.Copy(ClothFallback.Flags(t), 0, _flags, slot, mem.Count);
            NativeArray<int>.Copy(t.Anchor, 0, _anchor, slot, mem.Count);
            NativeArray<float>.Copy(t.TetherLen, 0, _tether, slot, mem.Count);
            NativeArray<int>.Copy(t.EdgeA, 0, _edgeA, edge, mem.EdgeCount);
            NativeArray<int>.Copy(t.EdgeB, 0, _edgeB, edge, mem.EdgeCount);
            NativeArray<float>.Copy(t.EdgeLen, 0, _edgeLen, edge, mem.EdgeCount);
            var capsules = st.Capsules;
            for (int c = 0, n = 0; c < capsules.Length; c++)
            {
                if (radii[c] <= 0f) continue;
                _capBone[mem.Cap + n] = capsules[c].Bone;
                _capA[mem.Cap + n] = capsules[c].A;
                _capB[mem.Cap + n] = capsules[c].B;
                _capR[mem.Cap + n] = radii[c];
                n++;
            }
            var boxList = st.Boxes;
            for (int c = 0, n = 0; c < boxList.Length; c++)
            {
                if (halves[c].x <= 0f) continue;
                _boxBone[mem.Box + n] = boxList[c].Bone;
                _boxC[mem.Box + n] = st.BoxCenter[c];
                _boxU[mem.Box + n] = boxList[c].U;
                _boxV[mem.Box + n] = boxList[c].V;
                _boxW[mem.Box + n] = boxList[c].W;
                _boxH[mem.Box + n] = halves[c];
                n++;
            }
            st.Mem = mem;
            _live.Add(mem);
            WriteState(st);
            return mem;
        }

        /// <summary>True when <paramref name="st"/>'s memory is still its topology's (a state rebuilt for another mesh takes new memory).</summary>
        private static bool Fits(ClothFallback.State st)
        {
            var mem = st.Mem!;
            var t = st.Topo!;
            if (mem.Count != t.Count || mem.EdgeCount != t.EdgeA.Length) return false;
            int caps = 0;
            var radii = st.CapsuleRadius;
            for (int c = 0; c < radii.Length; c++) if (radii[c] > 0f) caps++;
            int boxes = 0;
            var halves = st.BoxHalf;
            for (int c = 0; c < halves.Length; c++) if (halves[c].x > 0f) boxes++;
            return mem.CapCount == caps && mem.BoxCount == boxes;
        }

        private static void FitArenas()
        {
            int slots = Slots.Capacity, edges = Edges.Capacity, caps = Capsules.Capacity, boxes = Boxes.Capacity;
            Fit(ref _rest, slots); Fit(ref _x, slots); Fit(ref _v, slots); Fit(ref _p, slots); Fit(ref _skin, slots); Fit(ref _now, slots);
            Fit(ref _weights, slots); Fit(ref _flags, slots); Fit(ref _anchor, slots); Fit(ref _tether, slots); Fit(ref _gameCur, slots);
            Fit(ref _texels, 2 * slots);
            Fit(ref _edgeA, edges); Fit(ref _edgeB, edges); Fit(ref _edgeLen, edges);
            Fit(ref _capBone, caps); Fit(ref _capA, caps); Fit(ref _capB, caps); Fit(ref _capR, caps);
            Fit(ref _capWa, caps); Fit(ref _capWb, caps); Fit(ref _capWr, caps);
            Fit(ref _boxBone, boxes); Fit(ref _boxC, boxes); Fit(ref _boxU, boxes); Fit(ref _boxV, boxes); Fit(ref _boxW, boxes); Fit(ref _boxH, boxes);
            Fit(ref _boxWc, boxes); Fit(ref _boxWu, boxes); Fit(ref _boxWv, boxes); Fit(ref _boxWw, boxes); Fit(ref _boxWh, boxes);
        }

        /// <summary>Grows <paramref name="a"/> to hold <paramref name="capacity"/> entries, keeping what it had (zero elsewhere).</summary>
        private static void Fit<T>(ref NativeArray<T> a, int capacity) where T : struct
        {
            if (a.IsCreated && a.Length >= capacity) return;
            var grown = new NativeArray<T>(Math.Max(64, Mathf.NextPowerOfTwo(capacity)), Allocator.Persistent, NativeArrayOptions.ClearMemory);
            if (a.IsCreated) { NativeArray<T>.Copy(a, grown, a.Length); a.Dispose(); }
            a = grown;
        }

        /// <summary>
        /// Lane B243: the surface stopped (off screen, its renderer gone, a bad skin, the game's cloth driving it,
        /// <see cref="ClothFallback.Stop"/>): its memory is given back. While a step is in flight the ranges are handed
        /// back when it completes (<see cref="Complete"/>), so no other surface is given what it is still writing.
        /// </summary>
        internal static void Release(ClothFallback.State? st)
        {
            var mem = st?.Mem;
            if (mem == null) return;
            st!.Mem = null;
            mem.Owner = null;
            _retired.Add(mem);
            if (!InFlight) Retire();
        }

        /// <summary>Lane B243: a room change: every surface begins again in the room, so none keeps its memory.</summary>
        internal static void ReleaseAll()
        {
            for (int i = 0; i < _live.Count; i++)
            {
                var mem = _live[i];
                // review B243: one released since the step was scheduled (Release: it waits to be given back) is not taken twice,
                // or its block would be in the spare list twice and two surfaces would hold one range
                if (mem.Owner == null) continue;
                mem.Owner.Mem = null;
                mem.Owner = null;
                _retired.Add(mem);
            }
            if (!InFlight) Retire();
        }

        private static void Retire()
        {
            for (int i = 0; i < _retired.Count; i++)
            {
                var mem = _retired[i];
                // what it took is given back, range for range (nothing of no length took an entry: review B243)
                if (mem.Count > 0) Slots.Give(mem.Slot);
                if (mem.EdgeCount > 0) Edges.Give(mem.Edge);
                if (mem.CapCount > 0) Capsules.Give(mem.Cap);
                if (mem.BoxCount > 0) Boxes.Give(mem.Box);
                _live.Remove(mem);
                _spare.Push(mem);
            }
            _retired.Clear();
        }

        /// <summary>
        /// Lane B243: copies <paramref name="st"/>'s state from the job's memory into its managed arrays: its places and
        /// velocities, and (unless <paramref name="skin"/> is false) its skin, the state's moment (the skin of the step
        /// that ran last: the hand-off takes its places with the skin <see cref="ClothFallback.SkinNow"/> just drew).
        /// For the tests and whatever the main thread reads of a state after <see cref="Complete"/> (the hand-off, the
        /// checks' measures, the trace); the game's step itself reads none. Nothing for a surface without memory.
        /// </summary>
        internal static void ReadState(ClothFallback.State st, bool skin = true)
        {
            var mem = st.Mem;
            if (mem == null) return;
            int n = Math.Min(mem.Count, st.X.Length);
            if (n <= 0) return;
            int at = mem.Slot;
            NativeArray<Vector3>.Copy(_x.Reinterpret<Vector3>(), at, st.X, 0, n);
            NativeArray<Vector3>.Copy(_v.Reinterpret<Vector3>(), at, st.V, 0, n);
            if (!skin) return;
            var s = _skin.Reinterpret<Vector3>();
            NativeArray<Vector3>.Copy(s, at, st.Skin, 0, n);
            if (st.SkinPrev.Length >= n) NativeArray<Vector3>.Copy(s, at, st.SkinPrev, 0, n);
        }

        /// <summary>
        /// Lane B243: copies <paramref name="st"/>'s state the other way, from its managed arrays into the job's memory:
        /// what <see cref="Acquire"/> starts a surface from, and how a test pokes a slot of a surface the job steps.
        /// The skin the job tests the pins against (<see cref="ClothFallback.State.SkinPrev"/>, the state's moment) is
        /// the managed <see cref="ClothFallback.State.SkinPrev"/>.
        /// </summary>
        internal static void WriteState(ClothFallback.State st)
        {
            var mem = st.Mem;
            if (mem == null) return;
            int n = Math.Min(mem.Count, st.X.Length);
            if (n <= 0) return;
            int at = mem.Slot;
            NativeArray<Vector3>.Copy(st.X, 0, _x.Reinterpret<Vector3>(), at, n);
            NativeArray<Vector3>.Copy(st.V, 0, _v.Reinterpret<Vector3>(), at, n);
            if (st.Skin.Length < n) return;
            NativeArray<Vector3>.Copy(st.Skin, 0, _now.Reinterpret<Vector3>(), at, n);
            if (st.SkinPrev.Length >= n) NativeArray<Vector3>.Copy(st.SkinPrev, 0, _skin.Reinterpret<Vector3>(), at, n);
        }

        /// <summary>
        /// For the checks: the body's capsules of <paramref name="st"/> as the last step placed them (world ends, radius
        /// with its margin), empty for a surface without memory or capsules.
        /// </summary>
        internal static (Vector3 A, Vector3 B, float R)[] CapsulesOf(ClothFallback.State st)
        {
            var mem = st.Mem;
            if (mem == null || mem.CapCount == 0) return Array.Empty<(Vector3, Vector3, float)>();
            var r = new (Vector3, Vector3, float)[mem.CapCount];
            for (int c = 0; c < r.Length; c++) r[c] = (_capWa[mem.Cap + c], _capWb[mem.Cap + c], _capWr[mem.Cap + c]);
            return r;
        }

        /// <summary>
        /// Review B534 (diagnostics): <see cref="ClothFallback.Deepest"/> against the capsules as the job posed them for
        /// the state's last step, with nothing allocated (the walk self-test asks every drawn frame). The positions must
        /// be current (<see cref="ReadState"/>).
        /// </summary>
        internal static float Deepest(ClothFallback.State st)
        {
            var mem = st.Mem;
            var t = st.Topo;
            if (mem == null || t == null || !_capWa.IsCreated || st.X.Length < t.Count) return 0f;
            float worst = 0f;
            for (int c = 0; c < mem.CapCount; c++)
            {
                Vector3 a = _capWa[mem.Cap + c], b = _capWb[mem.Cap + c];
                float r = _capWr[mem.Cap + c];
                if (!(r > 1e-6f)) continue;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    float d = (r - ClothFallback.DistanceToSegment(st.X[i], a, b)) / r;
                    if (d > worst) worst = d;
                }
            }
            return worst;
        }

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Application.quitting += Dispose;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            UnityEditor.EditorApplication.quitting += Dispose;
#endif
        }

        /// <summary>
        /// Frees everything the job holds (on quit, before a domain reload, and when the caches are cleared: quit and
        /// <c>ClothView.Dispose</c>, which the effects runtime's <c>OnDestroy</c> calls). Every surface lets go of its memory and begins
        /// again in the frame one of them steps. A step in flight is waited for first; its completion then returns
        /// nothing (review B241).
        /// </summary>
        internal static void Dispose()
        {
            if (InFlight) { _pending.Complete(); InFlight = false; }
            _count = 0;
            HalfRate = false;
            _retired.Clear();
            foreach (var mem in _live)
            {
                if (mem.Owner != null) mem.Owner.Mem = null;
                mem.Owner = null;
            }
            _live.Clear();
            _spare.Clear();
            Slots.Clear();
            Edges.Clear();
            Capsules.Clear();
            Boxes.Clear();
            Free(ref _tasks); Free(ref _results); Free(ref _matrices);
            Free(ref _rest); Free(ref _x); Free(ref _v); Free(ref _p); Free(ref _skin); Free(ref _now); Free(ref _weights); Free(ref _flags);
            Free(ref _anchor); Free(ref _tether); Free(ref _gameCur); Free(ref _texels); Free(ref _edgeA); Free(ref _edgeB); Free(ref _edgeLen);
            Free(ref _capBone); Free(ref _capA); Free(ref _capB); Free(ref _capR); Free(ref _capWa); Free(ref _capWb); Free(ref _capWr);
            Free(ref _boxBone); Free(ref _boxC); Free(ref _boxU); Free(ref _boxV); Free(ref _boxW); Free(ref _boxH);
            Free(ref _boxWc); Free(ref _boxWu); Free(ref _boxWv); Free(ref _boxWw); Free(ref _boxWh);
        }

        private static void Free<T>(ref NativeArray<T> a) where T : struct { if (a.IsCreated) a.Dispose(); a = default; }

        [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
        private struct StepJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Task> Tasks;
            [ReadOnly] public NativeArray<float3> Rest;
            [ReadOnly] public NativeArray<BoneWeight> Weights;
            [ReadOnly] public NativeArray<byte> Flags;
            [ReadOnly] public NativeArray<int> Anchor, EdgeA, EdgeB, CapBone, BoxBone;
            [ReadOnly] public NativeArray<float> TetherLen, EdgeLen, CapR;
            /// <summary>The body's capsules in bind space (an end a buffer) and the surface's radius for each.</summary>
            [ReadOnly] public NativeArray<float3> CapA, CapB;
            [ReadOnly] public NativeArray<float4x4> Matrices;
            [ReadOnly] public NativeArray<Vector4> GameCur;
            [NativeDisableParallelForRestriction] public NativeArray<Result> Results;
            /// <summary>
            /// Lane B243: the surface's state, in place. <see cref="X"/>, <see cref="V"/>: its places and velocities.
            /// <see cref="Skin"/>: the skin of its state's moment (the step that ran last: the next step's pins move from
            /// it). <see cref="Now"/>: this frame's skin, skinned here at the start of a step and, when the step ran,
            /// become the state's (<see cref="Skin"/>) at its end; a held frame skins its pins into it and keeps the
            /// state. <see cref="P"/>: a step's predicted places, a held frame's drawn places.
            /// </summary>
            [NativeDisableParallelForRestriction] public NativeArray<float3> X, V, P, Skin, Now;
            /// <summary>Lane B243: the capsules' world ends and radii (with the margin), placed at the start of each step.</summary>
            [NativeDisableParallelForRestriction] public NativeArray<float3> CapWa, CapWb;
            [NativeDisableParallelForRestriction] public NativeArray<float> CapWr;
            /// <summary>Lane B551: the body's boxes in bind space (centre, unit axes, the surface's half extents) and in world space (with the margin).</summary>
            [ReadOnly] public NativeArray<float3> BoxC, BoxU, BoxV, BoxW, BoxH;
            [NativeDisableParallelForRestriction] public NativeArray<float3> BoxWc, BoxWu, BoxWv, BoxWw, BoxWh;
            /// <summary>Lane B241: the surface's atlas texels (its own slots only): both texels of each slot.</summary>
            [NativeDisableParallelForRestriction] public NativeArray<Vector4> Texels;

            /// <summary>The surface's scale this frame (<see cref="Scale"/>).</summary>
            private float _scale;

            private static float3 Mul(float4x4 m, float3 p) => m.c0.xyz * p.x + m.c1.xyz * p.y + m.c2.xyz * p.z + m.c3.xyz;
            /// <summary>A direction through a matrix, as <c>Matrix4x4.MultiplyVector</c>, then unit length (zero when it has none).</summary>
            private static float3 Axis(float4x4 m, float3 d)
            {
                float3 a = m.c0.xyz * d.x + m.c1.xyz * d.y + m.c2.xyz * d.z;
                float len = math.length(a);
                return len > 1e-5f ? a / len : float3.zero;
            }
            private static bool Fin(float3 p) => math.all(math.isfinite(p));
            private static bool Fin4(float4 p) => math.all(math.isfinite(p));

            public void Execute(int k)
            {
                var t = Tasks[k];
                var r = new Result();
                int o = t.Slot;
                // ---- lane B243: the surface's scale from its bones as drawn, and the body's capsules where this frame puts
                // them (ClothFallback.Pose's, in the job). A surface with no usable scale draws skinned: nothing of its
                // state is touched ----
                _scale = Scale(t);
                if (!(_scale > 1e-6f) || !math.isfinite(_scale)) { r.Status = SkinBad; Results[k] = r; return; }
                r.Scale = _scale;
                Place(t);
                // ---- skin (a hold, lane B241, needs it for its pins: its free slots draw ahead of the last step). Review B241:
                // a hold that begins again skins them too, below, as a step's are ----
                bool hold = t.Far == FarHold;
                if (!SkinSlots(t, hold, ref r)) { Results[k] = r; return; }
                bool doStart = t.Running == 0;
                bool useGame = t.CanFromGame != 0;
                // ---- a pin too fast for the cloth (a warp, or a stall's motion in a capped step) snaps. A held frame tests its
                // pins too (review B241), against the skin of the step it is held from: a teleport is never drawn a frame late ----
                if (!doStart)
                {
                    float pin2 = 0f;
                    for (int i = 0; i < t.Count; i++)
                        if ((Flags[o + i] & 3) == 3) pin2 = math.max(pin2, math.lengthsq(Now[o + i] - Skin[o + i]));
                    r.PinMove = math.sqrt(pin2) / _scale;
                    if (r.PinMove > ClothFallback.PinJumpBind(t.GameDt)) doStart = true;
                }
                if (hold && !doStart)
                {
                    // lane B241: the frame between two half-rate steps draws the cloth at this frame's pins without stepping
                    // its state: a free slot its state's ahead by Task.Lag, at that step's velocity. Review B241: the step's
                    // constraints hold over what it draws (Hold): drawn as it came, the cloth followed a pin that had moved
                    // since the last step only by the old velocity, and its edges to it stretched
                    Hold(t, ref r);
                    Results[k] = r;
                    return;
                }
                if (hold && !SkinSlots(t, false, ref r)) { Results[k] = r; return; }   // it begins again: this frame's skin
                if (!doStart)
                {
                    if (t.Dt > 0f)
                    {
                        float slip = Integrate(t, t.Dt, false);
                        r.MaxSlip = slip / _scale;
                        for (int i = 0; i < t.Count; i++)
                        {
                            if ((Flags[o + i] & 1) != 0 && !Fin(X[o + i]))
                            {
                                r.Status |= NotFinite;
                                doStart = true;
                                useGame = t.CanFromGameOnNotFinite != 0;
                                break;
                            }
                        }
                    }
                    else
                    {
                        for (int i = 0; i < t.Count; i++) if ((Flags[o + i] & 3) == 3) X[o + i] = Now[o + i];
                    }
                }
                if (doStart)
                {
                    r.Status |= Started;
                    if (useGame) r.Status |= StartedFromGame;
                    r.MaxSlip = 0f;
                    SettleStart(t, useGame);
                }
                // ---- measure ----
                float stretch = Measure(t, false, true, ref r);
                float speed = 0f;
                for (int i = 0; i < t.Count; i++) if ((Flags[o + i] & 3) == 1) speed = math.max(speed, math.length(V[o + i]));
                r.MaxStretch = stretch;
                r.MaxSpeed = speed / _scale;
                // ---- lane B243: the step ran: this frame's skin is the state's (the next step's pins move from it) ----
                for (int i = 0; i < t.Count; i++) Skin[o + i] = Now[o + i];
                WriteTexels(t, false);
                Results[k] = r;
            }

            /// <summary>
            /// Lane B243: the surface's scale in world units a bind unit, as the managed pose takes it (<see cref="ClothFallback.Pose"/>):
            /// the first column of a bone's matrix, over up to four used slots' first bone; a rigid surface's own.
            /// </summary>
            private float Scale(Task t)
            {
                if (t.Rigid != 0) return math.length(Matrices[t.Matrix].c0.xyz);
                float scale = 0f;
                int o = t.Slot, k = 0;
                for (int i = 0; i < t.Count && k < 4; i++)
                {
                    if ((Flags[o + i] & 1) == 0) continue;
                    var w = Weights[o + i];
                    if (w.weight0 <= 0f || (uint)w.boneIndex0 >= (uint)t.MatrixCount) continue;
                    scale += math.length(Matrices[t.Matrix + w.boneIndex0].c0.xyz);
                    k++;
                }
                return k > 0 ? scale / k : 1f;
            }

            /// <summary>
            /// Lane B243: the body's capsules this frame: their bind-space ends through their bone's matrix, the radius
            /// with the surface's scale and margin. A capsule whose bone the surface's skeleton lacks is left out.
            /// </summary>
            private void Place(Task t)
            {
                float margin = ClothFallback.CollisionMargin * _scale;
                for (int c = 0; c < t.CapCount; c++)
                {
                    int at = t.Cap + c, bone = CapBone[at];
                    bool on = (uint)bone < (uint)t.MatrixCount;
                    var m = on ? Matrices[t.Matrix + bone] : float4x4.identity;
                    CapWa[at] = Mul(m, CapA[at]);
                    CapWb[at] = Mul(m, CapB[at]);
                    CapWr[at] = on ? CapR[at] * _scale + margin : 0f;
                }
                for (int c = 0; c < t.BoxCount; c++)
                {
                    int at = t.Box + c, bone = BoxBone[at];
                    bool on = (uint)bone < (uint)t.MatrixCount;
                    var m = on ? Matrices[t.Matrix + bone] : float4x4.identity;
                    BoxWc[at] = Mul(m, BoxC[at]);
                    BoxWu[at] = Axis(m, BoxU[at]);
                    BoxWv[at] = Axis(m, BoxV[at]);
                    BoxWw[at] = Axis(m, BoxW[at]);
                    BoxWh[at] = on ? BoxH[at] * _scale + margin : float3.zero;
                }
            }

            /// <summary>
            /// Skins the surface's slots into <see cref="Now"/> with the bones as drawn this frame. <paramref name="pinsOnly"/>
            /// (a held frame): its pins only, its free slots being drawn from their state; a skinned slot that is not
            /// finite is a bad skin (false).
            /// </summary>
            private bool SkinSlots(Task t, bool pinsOnly, ref Result r)
            {
                int o = t.Slot, n = t.Count;
                for (int i = 0; i < n; i++)
                {
                    byte f = Flags[o + i];
                    if ((f & 1) == 0 || (pinsOnly && (f & 2) == 0)) continue;
                    float3 rest = Rest[o + i];
                    float3 s;
                    if (t.Rigid != 0) s = Mul(Matrices[t.Matrix], rest);
                    else
                    {
                        var w = Weights[o + i];
                        float3 p = float3.zero;
                        float sum = 0f;
                        if (w.weight0 > 0 && (uint)w.boneIndex0 < (uint)t.MatrixCount) { p += Mul(Matrices[t.Matrix + w.boneIndex0], rest) * w.weight0; sum += w.weight0; }
                        if (w.weight1 > 0 && (uint)w.boneIndex1 < (uint)t.MatrixCount) { p += Mul(Matrices[t.Matrix + w.boneIndex1], rest) * w.weight1; sum += w.weight1; }
                        if (w.weight2 > 0 && (uint)w.boneIndex2 < (uint)t.MatrixCount) { p += Mul(Matrices[t.Matrix + w.boneIndex2], rest) * w.weight2; sum += w.weight2; }
                        if (w.weight3 > 0 && (uint)w.boneIndex3 < (uint)t.MatrixCount) { p += Mul(Matrices[t.Matrix + w.boneIndex3], rest) * w.weight3; sum += w.weight3; }
                        s = sum > 1e-4f ? p / sum : p;
                    }
                    if (!Fin(s)) { r.Status = SkinBad; return false; }
                    Now[o + i] = s;
                }
                return true;
            }

            /// <summary>
            /// A held frame (<see cref="ClothFallback.StepKind.FarHold"/>) as it is drawn: in <see cref="P"/>, a pin at this
            /// frame's skin and a free slot its state's ahead by <see cref="Task.Lag"/> at its velocity, then the step's
            /// constraints over them (a substep's passes: edges, tethers, the body), so the cloth keeps to a pin that moved
            /// since the last step. Measured and written as drawn (<see cref="Measure"/>, <see cref="WriteTexels"/>); the
            /// surface's state (<see cref="X"/>, <see cref="V"/>, <see cref="Skin"/>) is not moved: the next step starts
            /// from where it was.
            /// </summary>
            private void Hold(Task t, ref Result r)
            {
                int o = t.Slot;
                for (int i = 0; i < t.Count; i++)
                {
                    byte f = Flags[o + i];
                    P[o + i] = (f & 3) == 1 ? X[o + i] + V[o + i] * t.Lag : (f & 2) != 0 ? Now[o + i] : X[o + i];
                }
                for (int it = 0; it < ClothFallback.Iterations; it++) { Edges(t); Tether(t, 1f); }
                Collide(t);
                Edges(t);
                Tether(t, 1f);
                r.MaxStretch = Measure(t, true, false, ref r);
                WriteTexels(t, true);
            }

            /// <summary>
            /// The atlas texels (ClothFallback.Write's): a free slot at its place (weight 1), a pin skinned (0); a slot with
            /// no mesh vertex, or a non-finite one, draws skinned from the origin. <paramref name="drawn"/> (a held frame):
            /// the places the frame draws, in <see cref="P"/> (<see cref="Hold"/>); else the stepped state.
            /// </summary>
            private void WriteTexels(Task t, bool drawn)
            {
                var texels = Texels.Reinterpret<float4>();
                int o = t.Slot, n = t.Count;
                for (int i = 0; i < n; i++)
                {
                    byte f = Flags[o + i];
                    float4 v = (f & 1) == 0 ? float4.zero : (f & 2) != 0 ? new float4(Now[o + i], 0f) : new float4(drawn ? P[o + i] : X[o + i], 1f);
                    if (!Fin4(v)) v = float4.zero;
                    texels[2 * (o + i)] = v;
                    texels[2 * (o + i) + 1] = v;
                }
            }

            /// <summary>
            /// The surface's edges as drawn: how many, how many over <see cref="ClothFallback.StretchedRatio"/>, and the
            /// most stretched, against the longer of its rest length and the skinned mesh's own edge (<paramref
            /// name="skinned"/>: false on a held frame, whose free slots are not skinned). <paramref name="drawn"/>: the
            /// places a held frame draws (<see cref="P"/>), else the stepped state.
            /// </summary>
            private float Measure(Task t, bool drawn, bool skinned, ref Result r)
            {
                int o = t.Slot;
                float stretch = 0f;
                for (int e = 0; e < t.EdgeCount; e++)
                {
                    int a = o + EdgeA[t.Edge + e], b = o + EdgeB[t.Edge + e];
                    if ((Flags[a] & 2) != 0 && (Flags[b] & 2) != 0 || EdgeLen[t.Edge + e] < ClothFallback.WeldedBind) continue;
                    float rest = EdgeLen[t.Edge + e] * _scale;
                    if (skinned) rest = math.max(rest, math.distance(Now[a], Now[b]));
                    if (rest <= 1e-6f) continue;
                    float3 pa = drawn ? P[a] : X[a], pb = drawn ? P[b] : X[b];
                    float q = math.distance(pa, pb) / rest;
                    stretch = math.max(stretch, q);
                    r.Edges++;
                    if (q > ClothFallback.StretchedRatio) r.Stretched++;
                }
                return stretch;
            }

            /// <summary>Lane B208: Burst-compiled equivalent of managed <c>ClothFallback.Start</c> (4 or 36 settle steps).</summary>
            private void SettleStart(Task t, bool useGame)
            {
                int o = t.Slot, n = t.Count;
                for (int i = 0; i < n; i++)
                {
                    V[o + i] = float3.zero;
                    float4 g = useGame ? (float4)GameCur[o + i] : float4.zero;
                    bool pinned = (Flags[o + i] & 2) != 0;
                    X[o + i] = useGame && !pinned && g.w > 0.5f && Fin4(g) ? g.xyz : Now[o + i];
                }
                if (!useGame) OwnSide(t);
                int steps = useGame ? 4 : ClothFallback.SettleSteps;
                for (int s = 0; s < steps; s++) Integrate(t, 1f / 30f, true);
                for (int i = 0; i < n; i++) P[o + i] = (Flags[o + i] & 3) == 3 ? Now[o + i] : X[o + i];
                for (int it = 0; it < 4; it++) { Collide(t); Edges(t); Tether(t, 1f); }
                // review B534: the first frame after a cut, a warp, a load or a room change is drawn from this
                if (t.BodyLast != 0) Collide(t);
                bool allFin = true;
                for (int i = 0; i < n; i++)
                {
                    if ((Flags[o + i] & 1) != 0) X[o + i] = P[o + i];
                    V[o + i] = float3.zero;
                    if ((Flags[o + i] & 1) != 0 && !Fin(X[o + i])) allFin = false;
                }
                if (!allFin)
                {
                    for (int i = 0; i < n; i++) { X[o + i] = Now[o + i]; V[o + i] = float3.zero; }
                }
            }

            /// <summary>Lane B620: the twin of <c>ClothFallback.OwnSide</c>: a start's slots leave a limb on their own side.</summary>
            private void OwnSide(Task t)
            {
                int o = t.Slot;
                for (int c = 0; c < t.CapCount; c++)
                {
                    int at = t.Cap + c;
                    float rad = CapWr[at];
                    if (rad <= 0f) continue;
                    var m = Matrices[t.Matrix + CapBone[at]];
                    float3 a = CapWa[at], ab = CapWb[at] - a, a0 = CapA[at], ab0 = CapB[at] - a0;
                    float ab2 = math.lengthsq(ab), ab02 = math.lengthsq(ab0);
                    if (ab2 <= 1e-10f || ab02 <= 1e-10f) continue;
                    for (int i = 0; i < t.Count; i++)
                    {
                        if ((Flags[o + i] & 3) != 1) continue;
                        float3 p = X[o + i], q = a + ab * math.saturate(math.dot(p - a, ab) / ab2);
                        if (math.lengthsq(p - q) >= rad * rad) continue;
                        float3 rest = Rest[o + i] - a0;
                        float3 side = Axis(m, rest - ab0 * (math.dot(rest, ab0) / ab02));
                        if (math.lengthsq(side) > 0.5f) X[o + i] = q + side * rad;
                    }
                }
            }

            /// <summary>Steps the surface; returns the fastest free slot against its anchor pin's skin (world units/s).</summary>
            private float Integrate(Task t, float dt, bool settle)
            {
                int o = t.Slot, n = t.Count;
                float scale = _scale;
                // lane B241: a half-rate step covers two frames in one substep (a full one never steps over MaxSubstep)
                float maxSub = t.Far == FarStep ? ClothFallback.FarStep : ClothFallback.MaxSubstep;
                int steps = settle ? 1 : math.clamp((int)math.ceil(dt / maxSub - 1e-4f), 1, ClothFallback.MaxSubsteps);
                float h = dt / steps;
                float damp = settle ? math.max(12f, t.FollowDamping) : t.FollowDamping;
                float follow = math.exp(-damp * h);
                float air = math.exp(-t.AirDamping * h);
                float3 gStep = new float3(0f, -t.TerminalGravity * scale * (1f - follow), 0f);
                float skinK = t.SkinRetention > 0f ? 1f - math.exp(-t.SkinRetention * ClothFallback.SkinRetentionRate * h) : 0f;
                float maxSpeed = ClothFallback.MaxSpeedBind * scale;
                float invDt = settle ? 0f : 1f / dt;
                int iters = settle ? 6 : ClothFallback.Iterations;
                for (int s = 0; s < steps; s++)
                {
                    float a = settle ? 1f : (s + 1f) / steps;
                    for (int i = 0; i < n; i++)
                    {
                        byte f = Flags[o + i];
                        if ((f & 1) == 0) continue;
                        if ((f & 2) != 0) { P[o + i] = math.lerp(Skin[o + i], Now[o + i], a); continue; }
                        int an = Anchor[o + i];
                        float3 va = an >= 0 ? (Now[o + an] - Skin[o + an]) * invDt : float3.zero;
                        float3 vel = (va + (V[o + i] - va) * follow + gStep) * air;
                        float sq = math.lengthsq(vel);
                        if (sq > maxSpeed * maxSpeed) vel *= maxSpeed / math.sqrt(sq);
                        V[o + i] = vel;
                        float3 p = X[o + i] + vel * h;
                        if (skinK > 0f)
                        {
                            float3 target = math.lerp(Skin[o + i], Now[o + i], a);
                            p += (target - p) * skinK;
                        }
                        P[o + i] = p;
                    }
                    for (int it = 0; it < iters; it++) { Edges(t); Tether(t, a); }
                    Collide(t);
                    Edges(t);
                    Tether(t, a);
                    float invH = 1f / h;
                    Collide(t);   // lane B534: the body wins last, so the closing tether pass cannot pull a skirt back into a leg
                    // review B534: kept. Without it the drawn skirt sits up to 0.93 of a radius inside a leg; the speed its
                    // push gives (depth / h) is a follow-up (the review's notes)
                    for (int i = 0; i < n; i++)
                    {
                        byte f = Flags[o + i];
                        if ((f & 1) == 0) continue;
                        if ((f & 2) == 0) V[o + i] = (P[o + i] - X[o + i]) * invH;
                        X[o + i] = P[o + i];
                    }
                }
                if (settle) return 0f;
                float slip2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    if ((Flags[o + i] & 3) != 1) continue;
                    int an = Anchor[o + i];
                    float3 va = an >= 0 ? (Now[o + an] - Skin[o + an]) * invDt : float3.zero;
                    slip2 = math.max(slip2, math.lengthsq(V[o + i] - va));
                }
                return math.sqrt(slip2);
            }

            private void Edges(Task t)
            {
                int o = t.Slot;
                float comp = t.CompressStiffness;
                for (int e = 0; e < t.EdgeCount; e++)
                {
                    int ia = o + EdgeA[t.Edge + e], ib = o + EdgeB[t.Edge + e];
                    float wa = (Flags[ia] & 2) != 0 ? 0f : 1f, wb = (Flags[ib] & 2) != 0 ? 0f : 1f;
                    float wsum = wa + wb;
                    if (wsum <= 0f) continue;
                    float3 d = P[ib] - P[ia];
                    float len = math.length(d);
                    if (len < 1e-7f) continue;
                    float err = len - EdgeLen[t.Edge + e] * _scale;
                    if (err < 0f)
                    {
                        if (comp <= 0f) continue;
                        err *= comp;
                    }
                    float k = err / (len * wsum);
                    P[ia] += d * (wa * k);
                    P[ib] -= d * (wb * k);
                }
            }

            private void Tether(Task t, float a)
            {
                int o = t.Slot;
                for (int i = 0; i < t.Count; i++)
                {
                    int an = Anchor[o + i];
                    if (an < 0 || (Flags[o + i] & 2) != 0) continue;
                    float3 pin = math.lerp(Skin[o + an], Now[o + an], a);
                    float3 d = P[o + i] - pin;
                    float max = TetherLen[o + i] * _scale * ClothFallback.TetherSlack;
                    float len2 = math.lengthsq(d);
                    if (len2 > max * max) P[o + i] = pin + d * (max / math.sqrt(len2));
                }
            }

            private void Collide(Task t)
            {
                if (t.CapCount == 0 && t.BoxCount == 0) return;
                int o = t.Slot;
                // lane B551: the boxes of the bones that are no tube: a slot inside one goes out through its nearest face
                for (int c = 0; c < t.BoxCount; c++)
                {
                    int at = t.Box + c;
                    float3 h = BoxWh[at];
                    if (h.x <= 0f) continue;
                    float3 centre = BoxWc[at], u = BoxWu[at], v = BoxWv[at], w = BoxWw[at];
                    float3 ext = math.abs(u) * h.x + math.abs(v) * h.y + math.abs(w) * h.z;
                    for (int i = 0; i < t.Count; i++)
                    {
                        if ((Flags[o + i] & 3) != 1) continue;
                        float3 d = P[o + i] - centre;
                        if (math.any(math.abs(d) > ext)) continue;
                        float x = math.dot(d, u), y = math.dot(d, v), z = math.dot(d, w);
                        float px = h.x - math.abs(x), py = h.y - math.abs(y), pz = h.z - math.abs(z);
                        if (px <= 0f || py <= 0f || pz <= 0f) continue;
                        if (px <= py && px <= pz) x = x >= 0f ? h.x : -h.x;
                        else if (py <= pz) y = y >= 0f ? h.y : -h.y;
                        else z = z >= 0f ? h.z : -h.z;
                        P[o + i] = centre + u * x + v * y + w * z;
                    }
                }
                for (int c = 0; c < t.CapCount; c++)
                {
                    float rad = CapWr[t.Cap + c];
                    if (rad <= 0f) continue;
                    float3 a = CapWa[t.Cap + c], b = CapWb[t.Cap + c];
                    float3 ab = b - a;
                    float ab2 = math.lengthsq(ab);
                    float3 lo = math.min(a, b) - rad, hi = math.max(a, b) + rad;
                    for (int i = 0; i < t.Count; i++)
                    {
                        if ((Flags[o + i] & 3) != 1) continue;
                        float3 p = P[o + i];
                        if (math.any(p < lo) || math.any(p > hi)) continue;
                        float u = ab2 > 1e-10f ? math.saturate(math.dot(p - a, ab) / ab2) : 0f;
                        float3 q = a + ab * u;
                        float3 d = p - q;
                        float d2 = math.lengthsq(d);
                        if (d2 >= rad * rad) continue;
                        float len = math.sqrt(d2);
                        P[o + i] = len > 1e-6f ? q + d * (rad / len) : q + new float3(0f, 0f, 1f) * rad;
                    }
                }
            }
        }
    }
}
