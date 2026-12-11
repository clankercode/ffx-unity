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
    /// measure) for many surfaces at once, Burst-compiled and spread over the job workers. The managed arrays of each
    /// <see cref="ClothFallback.State"/> stay the state: they are packed into shared native buffers, stepped, and copied
    /// back. A surface that must start again (first frame, cut, warp, non-finite result) is reported, and the managed
    /// path starts it (<see cref="ClothFallback.Advance"/>), as before. Same maths as the managed step (EditMode test
    /// <c>TheBurstStepMatchesTheManagedStep</c>).
    /// </summary>
    internal static class ClothFallbackJob
    {
        internal const int SkinBad = 1, Started = 2, NotFinite = 4, StartedFromGame = 8;
        internal const int NeedsStart = Started;

        internal struct Task
        {
            public int Slot, Count, Edge, EdgeCount, Cap, CapCount, Matrix, MatrixCount;
            public int Rigid, Running, CanFromGame, CanFromGameOnNotFinite;
            public float Dt, Scale;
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
        }

        internal struct Result
        {
            public int Status, Edges, Stretched;
            public float MaxStretch, MaxSpeed;
            /// <summary>Fastest free slot against its anchor pin's skin (bind units/s; <see cref="ClothFallback.State.MaxSlip"/>).</summary>
            public float MaxSlip;
            /// <summary>Farthest a pin moved this frame (bind units).</summary>
            public float PinMove;
        }

        // flags per slot: bit 0 used (Rep >= 0), bit 1 pinned
        private static NativeArray<Task> _tasks;
        private static NativeArray<Result> _results;
        private static NativeArray<float3> _rest, _x, _v, _p, _skin, _skinPrev, _capA, _capB;
        private static NativeArray<float4> _gameCur;
        private static NativeArray<BoneWeight> _weights;
        private static NativeArray<byte> _flags;
        private static NativeArray<int> _anchor, _edgeA, _edgeB;
        private static NativeArray<float> _tether, _edgeLen, _capR;
        private static NativeArray<float4x4> _matrices;
        /// <summary>Lane B241: the atlas texels of the batch's surfaces, written by the job (2 per slot, as the atlas).</summary>
        private static NativeArray<Vector4> _texels;
        private static bool _hooked;
        // the topologies packed last time, in order: their constants are not copied again while the list holds
        private static readonly List<ClothFallback.Topology> _packed = new();

        internal static bool HasBuffers => _tasks.IsCreated;
        internal static void ClearPacked() => _packed.Clear();

        /// <summary>
        /// Lane B241: the main thread's parts of the last <see cref="Run"/>, in ms: packing the surfaces into the shared
        /// buffers (<see cref="PackMs"/>), the Burst step from its schedule to its completion (<see cref="StepMs"/>) and
        /// copying the stepped state back (<see cref="BackMs"/>); with the step scheduled and completed apart
        /// (<see cref="Schedule"/>, <see cref="Complete"/>), the job's time in flight (<see cref="StepMs"/>) and what the
        /// main thread stood still for it (<see cref="WaitMs"/>). Clock reads only; nothing per surface.
        /// </summary>
        internal static double PackMs, StepMs, WaitMs, BackMs;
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
        /// Steps every surface of <see cref="Batch"/> (whose bones are posed for this frame) by its dt: skins it,
        /// runs its integration or Burst settle (on start/cut/warp/non-finite), and measures it. Returns, per surface,
        /// the status bits; a surface with <see cref="SkinBad"/> has no usable skin this frame. The three parts at once:
        /// <see cref="Pack"/>, <see cref="Schedule"/>, <see cref="Complete"/>.
        /// </summary>
        internal static void Run(List<Result> results, uint update = 0, int room = 0)
        {
            if (Pack(update, room) == 0) { results.Clear(); return; }
            Schedule();
            Complete(results);
        }

        /// <summary>
        /// Lane B241: the main thread's part before the step. Copies this frame's surfaces into the shared buffers and
        /// returns their number (0: nothing to step). Then <see cref="Schedule"/>, any other main-thread work (the job
        /// runs on the workers meanwhile), then <see cref="Complete"/>. The buffers and <see cref="Batch"/> are the
        /// job's in between.
        /// </summary>
        internal static int Pack(uint update, int room)
        {
            int n = Batch.Count;
            if (n == 0) return 0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Hook();
            int slots = 0, edges = 0, caps = 0, mats = 0;
            for (int k = 0; k < n; k++)
            {
                var st = Batch[k];
                var t = st.Topo!;
                slots += t.Count; edges += t.EdgeA.Length; caps += st.CapCount; mats += Math.Max(1, st.SkinM.Length);
            }
            Ensure(ref _tasks, n); Ensure(ref _results, n);
            bool grown = Ensure(ref _rest, slots) | Ensure(ref _weights, slots) | Ensure(ref _flags, slots) | Ensure(ref _anchor, slots)
                | Ensure(ref _tether, slots) | Ensure(ref _edgeA, edges) | Ensure(ref _edgeB, edges) | Ensure(ref _edgeLen, edges);
            Ensure(ref _x, slots); Ensure(ref _v, slots); Ensure(ref _p, slots); Ensure(ref _skin, slots); Ensure(ref _skinPrev, slots);
            Ensure(ref _gameCur, slots);
            Ensure(ref _capA, Math.Max(1, caps)); Ensure(ref _capB, Math.Max(1, caps)); Ensure(ref _capR, Math.Max(1, caps));
            Ensure(ref _matrices, Math.Max(1, mats));
            Ensure(ref _texels, 2 * slots);

            bool same = !grown && _packed.Count == n;
            for (int k = 0; same && k < n; k++) same = ReferenceEquals(_packed[k], Batch[k].Topo);
            if (!same) _packed.Clear();
            bool farListed = HalfRate && BatchFar.Count == n, blendListed = HalfRate && BatchLag.Count == n;

            var x = _x.Reinterpret<Vector3>(); var v = _v.Reinterpret<Vector3>(); var sp = _skinPrev.Reinterpret<Vector3>();
            var gc = _gameCur.Reinterpret<Vector4>();
            var m4 = _matrices.Reinterpret<Matrix4x4>();
            int slot = 0, edge = 0, cap = 0, mat = 0;
            for (int k = 0; k < n; k++)
            {
                var st = Batch[k];
                var t = st.Topo!;
                var cp = st.Params;
                int count = t.Count, ec = t.EdgeA.Length;
                int far = farListed ? BatchFar[k] : 0;
                bool hold = far == FarHold;
                if (!same)
                {
                    var flags = ClothFallback.Flags(t);
                    NativeArray<Vector3>.Copy(t.Rest, 0, _rest.Reinterpret<Vector3>(), slot, count);
                    NativeArray<BoneWeight>.Copy(t.Weights, 0, _weights, slot, count);
                    NativeArray<byte>.Copy(flags, 0, _flags, slot, count);
                    NativeArray<int>.Copy(t.Anchor, 0, _anchor, slot, count);
                    NativeArray<float>.Copy(t.TetherLen, 0, _tether, slot, count);
                    NativeArray<int>.Copy(t.EdgeA, 0, _edgeA, edge, ec);
                    NativeArray<int>.Copy(t.EdgeB, 0, _edgeB, edge, ec);
                    NativeArray<float>.Copy(t.EdgeLen, 0, _edgeLen, edge, ec);
                    _packed.Add(t);
                }
                bool start = BatchStart[k];
                bool fresh = k < BatchFresh.Count && BatchFresh[k];
                bool hasGameBase = st.HasGame && st.GameRoom == room && st.GameCur.Length == count && update >= st.GameUpdate;
                bool canFromGame = hasGameBase && update - st.GameUpdate <= (fresh ? 0u : 3u);
                bool canFromGameOnNotFinite = hasGameBase && update == st.GameUpdate;
                if (canFromGame || canFromGameOnNotFinite)
                    NativeArray<Vector4>.Copy(st.GameCur, 0, gc, slot, count);
                if (!start)
                {
                    // lane B241: a hold brings its place and velocity, and the skin of the step it is held from: no step
                    // runs on it, but its pins are tested for a warp as a step's are, and what it draws is held to a
                    // step's constraints (review B241). A step, far or not, pins from the skin of its state's moment: the
                    // view keeps that one over the held frames
                    NativeArray<Vector3>.Copy(st.X, 0, x, slot, count);
                    NativeArray<Vector3>.Copy(st.V, 0, v, slot, count);
                    NativeArray<Vector3>.Copy(st.SkinPrev, 0, sp, slot, count);
                }
                int capCount = st.CapCount;   // a held frame's constraints collide too (its pins bring the capsules' frame)
                for (int c = 0; c < capCount; c++) { _capA[cap + c] = st.CapA[c]; _capB[cap + c] = st.CapB[c]; _capR[cap + c] = st.CapR[c]; }
                int mc;
                if (st.Rigid != null && st.Bones == null) { m4[mat] = st.SkinM.Length > 0 ? st.SkinM[0] : Matrix4x4.identity; mc = 1; }
                else { mc = st.SkinM.Length; if (mc > 0) NativeArray<Matrix4x4>.Copy(st.SkinM, 0, m4, mat, mc); }
                _tasks[k] = new Task
                {
                    Slot = slot, Count = count, Edge = edge, EdgeCount = ec, Cap = cap, CapCount = capCount,
                    Matrix = mat, MatrixCount = mc, Rigid = st.Bones == null ? 1 : 0, Running = start ? 0 : 1,
                    CanFromGame = canFromGame ? 1 : 0, CanFromGameOnNotFinite = canFromGameOnNotFinite ? 1 : 0,
                    // the game time its pins move in (their skin since the state's moment): the step's; a held frame's, the
                    // time its cloth is drawn ahead (its warp test)
                    Dt = ClothFallback.StepSeconds(BatchDt[k]),
                    GameDt = Math.Max(0f, hold ? (blendListed ? BatchLag[k] : st.FarClock) : BatchDt[k]), Scale = st.Scale,
                    FollowDamping = cp.FollowDamping, TerminalGravity = cp.TerminalGravity, AirDamping = cp.AirDamping,
                    CompressStiffness = cp.CompressStiffness, SkinRetention = cp.SkinRetention,
                    Far = far, Lag = blendListed ? BatchLag[k] : 0f,
                };
                slot += count; edge += ec; cap += capCount; mat += Math.Max(1, mc);
            }
            _count = n;
            PackMs = MsSince(t0);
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
                Tasks = _tasks, Results = _results, Rest = _rest, Weights = _weights, Flags = _flags, Anchor = _anchor,
                TetherLen = _tether, EdgeA = _edgeA, EdgeB = _edgeB, EdgeLen = _edgeLen, CapA = _capA, CapB = _capB, CapR = _capR,
                Matrices = _matrices, GameCur = _gameCur, X = _x, V = _v, P = _p, Skin = _skin, SkinPrev = _skinPrev,
                Texels = _texels,
            };
            LastScheduled = TakeScheduled();
            long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (LastScheduled)
            {
                _pending = job.Schedule(_count, 1);
                // a scheduled job waits in the job system's batch until the main thread flushes it or syncs: without this
                // call the workers began the step only when the main thread came back for it, which then stood still for
                // its whole run (0.39 ms a frame in the hall)
                if (Flush) Unity.Jobs.JobHandle.ScheduleBatchedJobs();
            }
            else { job.Run(_count); _pending = default; _runMs = MsSince(s0); }
            _scheduledAt = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Waits for the scheduled step, copies each surface's skin and stepped state back, and returns the status bits
        /// in <paramref name="results"/>. <see cref="WaitMs"/> is the time the main thread stood still for the job.
        /// </summary>
        internal static void Complete(List<Result> results)
        {
            results.Clear();
            int n = _count;
            if (n == 0) return;
            long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _pending.Complete();
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            var skin = _skin.Reinterpret<Vector3>();
            var x = _x.Reinterpret<Vector3>(); var v = _v.Reinterpret<Vector3>();
            for (int k = 0; k < n; k++)
            {
                var st = Batch[k];
                var task = _tasks[k];
                var r = _results[k];
                results.Add(r);
                if ((r.Status & SkinBad) != 0) continue;
                // lane B241: a hold stepped nothing: its skin and state are this frame's already (its texels are written),
                // unless its pins jumped and it began again: that one's new state is copied back like a step's
                if (task.Far == FarHold && (r.Status & Started) == 0) continue;
                NativeArray<Vector3>.Copy(skin, task.Slot, st.Skin, 0, task.Count);
                NativeArray<Vector3>.Copy(x, task.Slot, st.X, 0, task.Count);
                NativeArray<Vector3>.Copy(v, task.Slot, st.V, 0, task.Count);
            }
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

        private static bool Ensure<T>(ref NativeArray<T> a, int needed) where T : struct
        {
            if (a.IsCreated && a.Length >= needed) return false;
            int size = Math.Max(64, Mathf.NextPowerOfTwo(Math.Max(1, needed)));
            if (a.IsCreated) a.Dispose();
            a = new NativeArray<T>(size, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            return true;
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
        /// Frees the shared buffers (on quit, before a domain reload, and when the caches are cleared). A step in flight is
        /// waited for first; its completion then returns nothing (review B241).
        /// </summary>
        internal static void Dispose()
        {
            if (Pending) _pending.Complete();
            _count = 0;
            HalfRate = false;
            _packed.Clear();
            Free(ref _tasks); Free(ref _results); Free(ref _rest); Free(ref _x); Free(ref _v); Free(ref _p); Free(ref _skin);
            Free(ref _skinPrev); Free(ref _gameCur); Free(ref _capA); Free(ref _capB); Free(ref _weights); Free(ref _flags); Free(ref _anchor);
            Free(ref _edgeA); Free(ref _edgeB); Free(ref _tether); Free(ref _edgeLen); Free(ref _capR); Free(ref _matrices);
            Free(ref _texels);
        }

        private static void Free<T>(ref NativeArray<T> a) where T : struct { if (a.IsCreated) a.Dispose(); a = default; }

        [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
        private struct StepJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Task> Tasks;
            [ReadOnly] public NativeArray<float3> Rest;
            [ReadOnly] public NativeArray<BoneWeight> Weights;
            [ReadOnly] public NativeArray<byte> Flags;
            [ReadOnly] public NativeArray<int> Anchor, EdgeA, EdgeB;
            [ReadOnly] public NativeArray<float> TetherLen, EdgeLen, CapR;
            [ReadOnly] public NativeArray<float3> CapA, CapB;
            [ReadOnly] public NativeArray<float4x4> Matrices;
            [ReadOnly] public NativeArray<float4> GameCur;
            [NativeDisableParallelForRestriction] public NativeArray<Result> Results;
            [NativeDisableParallelForRestriction] public NativeArray<float3> X, V, P, Skin, SkinPrev;
            /// <summary>Lane B241: the surface's atlas texels (its own slots only): both texels of each slot.</summary>
            [NativeDisableParallelForRestriction] public NativeArray<Vector4> Texels;

            private static float3 Mul(float4x4 m, float3 p) => m.c0.xyz * p.x + m.c1.xyz * p.y + m.c2.xyz * p.z + m.c3.xyz;
            private static bool Fin(float3 p) => math.all(math.isfinite(p));
            private static bool Fin4(float4 p) => math.all(math.isfinite(p));

            public void Execute(int k)
            {
                var t = Tasks[k];
                var r = new Result();
                bool hold = t.Far == FarHold;
                // ---- skin (a hold, lane B241, needs it for its pins: its free slots draw ahead of the last step). Review B241:
                // a hold that begins again skins them too, below, as a step's are ----
                if (!SkinSlots(t, hold, ref r)) { Results[k] = r; return; }
                bool doStart = t.Running == 0;
                bool useGame = t.CanFromGame != 0;
                // ---- a pin too fast for the cloth (a warp, or a stall's motion in a capped step) snaps. A held frame tests its
                // pins too (review B241), against the skin of the step it is held from: a teleport is never drawn a frame late ----
                if (!doStart)
                {
                    float pin2 = 0f;
                    for (int i = 0; i < t.Count; i++)
                        if ((Flags[t.Slot + i] & 3) == 3) pin2 = math.max(pin2, math.lengthsq(Skin[t.Slot + i] - SkinPrev[t.Slot + i]));
                    r.PinMove = t.Scale > 0f ? math.sqrt(pin2) / t.Scale : 0f;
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
                        r.MaxSlip = t.Scale > 0f ? slip / t.Scale : slip;
                        for (int i = 0; i < t.Count; i++)
                        {
                            if ((Flags[t.Slot + i] & 1) != 0 && !Fin(X[t.Slot + i]))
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
                        for (int i = 0; i < t.Count; i++) if ((Flags[t.Slot + i] & 3) == 3) X[t.Slot + i] = Skin[t.Slot + i];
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
                for (int i = 0; i < t.Count; i++) if ((Flags[t.Slot + i] & 3) == 1) speed = math.max(speed, math.length(V[t.Slot + i]));
                r.MaxStretch = stretch;
                r.MaxSpeed = t.Scale > 0 ? speed / t.Scale : speed;
                Results[k] = r;
                WriteTexels(t, false);
            }

            /// <summary>
            /// Skins the surface's slots with the bones as drawn this frame. <paramref name="pinsOnly"/> (a held frame):
            /// its pins only, its free slots being drawn from their state; a skinned slot that is not finite is a bad
            /// skin (false).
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
                    Skin[o + i] = s;
                }
                return true;
            }

            /// <summary>
            /// A held frame (<see cref="ClothFallback.StepKind.FarHold"/>) as it is drawn: in <see cref="P"/>, a pin at this
            /// frame's skin and a free slot its state's ahead by <see cref="Task.Lag"/> at its velocity, then the step's
            /// constraints over them (a substep's passes: edges, tethers, the body), so the cloth keeps to a pin that moved
            /// since the last step. Measured and written as drawn (<see cref="Measure"/>, <see cref="WriteTexels"/>); the
            /// surface's state (<see cref="X"/>, <see cref="V"/>) is not moved: the next step starts from where it was.
            /// </summary>
            private void Hold(Task t, ref Result r)
            {
                int o = t.Slot;
                for (int i = 0; i < t.Count; i++)
                {
                    byte f = Flags[o + i];
                    P[o + i] = (f & 3) == 1 ? X[o + i] + V[o + i] * t.Lag : (f & 2) != 0 ? Skin[o + i] : X[o + i];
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
                    float4 v = (f & 1) == 0 ? float4.zero : (f & 2) != 0 ? new float4(Skin[o + i], 0f) : new float4(drawn ? P[o + i] : X[o + i], 1f);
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
                    float rest = EdgeLen[t.Edge + e] * t.Scale;
                    if (skinned) rest = math.max(rest, math.distance(Skin[a], Skin[b]));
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
                    SkinPrev[o + i] = Skin[o + i];
                    float4 g = useGame ? GameCur[o + i] : float4.zero;
                    bool pinned = (Flags[o + i] & 2) != 0;
                    X[o + i] = useGame && !pinned && g.w > 0.5f && Fin4(g) ? g.xyz : Skin[o + i];
                }
                int steps = useGame ? 4 : ClothFallback.SettleSteps;
                for (int s = 0; s < steps; s++) Integrate(t, 1f / 30f, true);
                for (int i = 0; i < n; i++) P[o + i] = (Flags[o + i] & 3) == 3 ? Skin[o + i] : X[o + i];
                for (int it = 0; it < 4; it++) { Collide(t); Edges(t); Tether(t, 1f); }
                bool allFin = true;
                for (int i = 0; i < n; i++)
                {
                    if ((Flags[o + i] & 1) != 0) X[o + i] = P[o + i];
                    V[o + i] = float3.zero;
                    if ((Flags[o + i] & 1) != 0 && !Fin(X[o + i])) allFin = false;
                }
                if (!allFin)
                {
                    for (int i = 0; i < n; i++) { X[o + i] = Skin[o + i]; V[o + i] = float3.zero; }
                }
            }

            /// <summary>Steps the surface; returns the fastest free slot against its anchor pin's skin (world units/s).</summary>
            private float Integrate(Task t, float dt, bool settle)
            {
                int o = t.Slot, n = t.Count;
                float scale = t.Scale;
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
                        if ((f & 2) != 0) { P[o + i] = math.lerp(SkinPrev[o + i], Skin[o + i], a); continue; }
                        int an = Anchor[o + i];
                        float3 va = an >= 0 ? (Skin[o + an] - SkinPrev[o + an]) * invDt : float3.zero;
                        float3 vel = (va + (V[o + i] - va) * follow + gStep) * air;
                        float sq = math.lengthsq(vel);
                        if (sq > maxSpeed * maxSpeed) vel *= maxSpeed / math.sqrt(sq);
                        V[o + i] = vel;
                        float3 p = X[o + i] + vel * h;
                        if (skinK > 0f)
                        {
                            float3 target = math.lerp(SkinPrev[o + i], Skin[o + i], a);
                            p += (target - p) * skinK;
                        }
                        P[o + i] = p;
                    }
                    for (int it = 0; it < iters; it++) { Edges(t); Tether(t, a); }
                    Collide(t);
                    Edges(t);
                    Tether(t, a);
                    float invH = 1f / h;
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
                    float3 va = an >= 0 ? (Skin[o + an] - SkinPrev[o + an]) * invDt : float3.zero;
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
                    float err = len - EdgeLen[t.Edge + e] * t.Scale;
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
                    float3 pin = math.lerp(SkinPrev[o + an], Skin[o + an], a);
                    float3 d = P[o + i] - pin;
                    float max = TetherLen[o + i] * t.Scale * ClothFallback.TetherSlack;
                    float len2 = math.lengthsq(d);
                    if (len2 > max * max) P[o + i] = pin + d * (max / math.sqrt(len2));
                }
            }

            private void Collide(Task t)
            {
                if (t.CapCount == 0) return;
                int o = t.Slot;
                float margin = ClothFallback.CollisionMargin * t.Scale;
                for (int c = 0; c < t.CapCount; c++)
                {
                    float3 a = CapA[t.Cap + c], b = CapB[t.Cap + c];
                    float rad = CapR[t.Cap + c] + margin;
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
