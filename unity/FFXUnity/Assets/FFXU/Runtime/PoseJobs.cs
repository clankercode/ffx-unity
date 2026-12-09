#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B77: blittable local pose for Burst character posing jobs, matching <c>StateView3D.Pose</c>.
    /// </summary>
    internal struct NativePose
    {
        public float3 Position;
        public float3 Scale;
        public quaternion Rotation;
        public byte Solid;

        public NativePose(float3 position, float3 scale, quaternion rotation)
        {
            Position = position;
            Scale = scale;
            Rotation = rotation;
            Solid = 1;
        }

        public static NativePose FromMatrix(float4x4 m) =>
            FromColumns(m.c0.xyz, m.c1.xyz, m.c2.xyz, m.c3.xyz);

        public static NativePose FromColumns(float3 x, float3 y, float3 z, float3 position)
        {
            float det = math.dot(math.cross(x, y), z);
            float sign = det < 0f ? -1f : 1f;
            float3 scale = new float3(math.length(x), math.length(y), math.length(z)) * sign;
            bool solid = math.isfinite(det) && math.abs(det) > 1e-10f
                && math.all(math.isfinite(position)) && math.all(math.isfinite(scale));
            quaternion rot = solid ? quaternion.LookRotationSafe(z * sign, y * sign) : quaternion.identity;
            return new NativePose
            {
                Position = position,
                Scale = scale,
                Rotation = rot,
                Solid = solid ? (byte)1 : (byte)0,
            };
        }

        public static NativePose Interpolate(NativePose a, NativePose b, float t)
        {
            if (a.Solid != 0 && b.Solid != 0)
            {
                t = math.saturate(t);
                return new NativePose
                {
                    Position = math.lerp(a.Position, b.Position, t),
                    Scale = math.lerp(a.Scale, b.Scale, t),
                    Rotation = SlerpLikeUnity(a.Rotation, b.Rotation, t),
                    Solid = 1,
                };
            }
            return b;
        }

        // Matches UnityEngine.Quaternion.Slerp (nlerp when |dot| >= 0.95, avoiding acos/sin on typical 30 Hz bone steps).
        private static quaternion SlerpLikeUnity(quaternion a, quaternion b, float t)
        {
            float dt = math.dot(a, b);
            if (dt < 0f) { dt = -dt; b.value = -b.value; }
            if (dt >= 0.95f) return math.normalize(new quaternion(math.lerp(a.value, b.value, t)));
            return math.slerp(a, b, t);
        }
    }

    internal struct NativeBoneDesc
    {
        public int Parent;
        public int Element;
        public float4x4 RestMatrix;
        public NativePose RestPose;
        // lanes B90/B116: optional bind-frame offset (R_low^-1 * R_high in Unity space) for retargeted c10x joints
        public float4x4 RetargetOffset;
        public byte HasRetargetOffset;
    }

    internal struct LocalsTask
    {
        public int DescStart;
        public int BoneCount;
        public int RawStart;
        public int ScratchStart;
        public byte WriteToBuf1;
    }

    internal struct ActorApplyParams
    {
        public int BoneStart;
        public float Alpha;
        public byte PresentInBuf1;
        public byte Blend;
        public byte SkipApply;
        public int OverrideOffset;
        public float OverrideWeight;
    }

    /// <summary>
    /// Lane B77: computes parent-relative bone poses (<c>BoneDriver.Locals</c>) for all updated characters in parallel
    /// under Burst. Each task owns one character skeleton in strict parent-before-child order and writes to a disjoint
    /// slice of <see cref="Buf0"/> or <see cref="Buf1"/> and <see cref="GlobalsScratch"/>.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
    internal struct ComputeLocalsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<LocalsTask> Tasks;
        [ReadOnly] public NativeArray<NativeBoneDesc> Descs;
        [ReadOnly] public NativeArray<float> RawMatrices;
        [ReadOnly] public NativeArray<byte> HasElement;
        [NativeDisableParallelForRestriction] public NativeArray<float4x4> GlobalsScratch;
        [NativeDisableParallelForRestriction] public NativeArray<NativePose> Buf0;
        [NativeDisableParallelForRestriction] public NativeArray<NativePose> Buf1;
        [WriteOnly] public NativeArray<int> SolidCounts;

        // Matches UnityEngine.Matrix4x4.operator== (Vector4.operator== uses sqrMagnitude < 9.99999944e-11f per column).
        private const float IdentityEpsSq = 9.99999944e-11f;

        public void Execute(int taskIndex)
        {
            LocalsTask task = Tasks[taskIndex];
            int descBase = task.DescStart;
            int rawBase = task.RawStart;
            int scratchBase = task.ScratchStart;
            bool toBuf1 = task.WriteToBuf1 != 0;
            int solidCount = 0;

            for (int i = 0; i < task.BoneCount; i++)
            {
                int descIdx = descBase + i;
                NativeBoneDesc desc = Descs[descIdx];
                bool hasParent = desc.Parent >= 0;
                float4x4 p = hasParent ? GlobalsScratch[scratchBase + desc.Parent] : float4x4.identity;

                NativePose outPose = default;
                bool posed = false;

                if (HasElement[rawBase + i] != 0)
                {
                    int r = (rawBase + i) * 16;
                    // RowMajor + Gd.Space.Matrix (Mirror * G * Mirror where Mirror = diag(-1, 1, 1, 1)).
                    float4 c0 = new float4(RawMatrices[r + 0], -RawMatrices[r + 1], -RawMatrices[r + 2], 0f);
                    float4 c1 = new float4(-RawMatrices[r + 4], RawMatrices[r + 5], RawMatrices[r + 6], 0f);
                    float4 c2 = new float4(-RawMatrices[r + 8], RawMatrices[r + 9], RawMatrices[r + 10], 0f);
                    float4 c3 = new float4(-RawMatrices[r + 12], RawMatrices[r + 13], RawMatrices[r + 14], 1f);

                    bool isIdentity =
                        math.lengthsq(c0 - new float4(1f, 0f, 0f, 0f)) < IdentityEpsSq &&
                        math.lengthsq(c1 - new float4(0f, 1f, 0f, 0f)) < IdentityEpsSq &&
                        math.lengthsq(c2 - new float4(0f, 0f, 1f, 0f)) < IdentityEpsSq &&
                        math.lengthsq(c3 - new float4(0f, 0f, 0f, 1f)) < IdentityEpsSq;

                    if (!isIdentity)
                    {
                        float gDet = math.dot(math.cross(c0.xyz, c1.xyz), c2.xyz);
                        float3 gx, gy, gz;
                        float3 gt = c3.xyz;
                        if (math.abs(gDet) > 1e-10f)
                        {
                            gx = c0.xyz;
                            gy = c1.xyz;
                            gz = c2.xyz;
                            if (desc.HasRetargetOffset != 0)
                            {
                                float4x4 gMat = math.mul(
                                    new float4x4(new float4(gx, 0f), new float4(gy, 0f), new float4(gz, 0f), new float4(gt, 1f)),
                                    desc.RetargetOffset);
                                gx = gMat.c0.xyz;
                                gy = gMat.c1.xyz;
                                gz = gMat.c2.xyz;
                                gt = gMat.c3.xyz;
                            }
                        }
                        else
                        {
                            // GameGlobal hidden (zero-matrix) bone: tiny scale at its place, identity rotation.
                            const float hidden = StateView3D.BoneDriver.HiddenScale;
                            gx = new float3(hidden, 0f, 0f);
                            gy = new float3(0f, hidden, 0f);
                            gz = new float3(0f, 0f, hidden);
                        }

                        NativePose local;
                        if (!hasParent)
                        {
                            local = NativePose.FromColumns(gx, gy, gz, gt);
                        }
                        else
                        {
                            // p is affine (bottom row 0,0,0,1): invert upper 3x3 and apply to g's columns and translation delta.
                            float3x3 pInv = math.inverse(new float3x3(p.c0.xyz, p.c1.xyz, p.c2.xyz));
                            float3 lx = math.mul(pInv, gx);
                            float3 ly = math.mul(pInv, gy);
                            float3 lz = math.mul(pInv, gz);
                            float3 lt = math.mul(pInv, gt - p.c3.xyz);
                            local = NativePose.FromColumns(lx, ly, lz, lt);
                        }

                        if (local.Solid != 0)
                        {
                            outPose = local;
                            GlobalsScratch[scratchBase + i] = math.mul(p, float4x4.TRS(local.Position, local.Rotation, local.Scale));
                            solidCount++;
                            posed = true;
                        }
                    }
                }

                if (toBuf1) Buf1[descIdx] = outPose;
                else Buf0[descIdx] = outPose;

                if (!posed)
                    GlobalsScratch[scratchBase + i] = math.mul(p, desc.RestMatrix);
            }

            SolidCounts[taskIndex] = solidCount;
        }
    }

    /// <summary>
    /// Lane B77: interpolates per-bone poses and writes changed local TRS components into Unity's transform buffers
    /// in parallel across all active skinned characters.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
    internal struct ApplyBonesJob : IJobParallelForTransform
    {
        [ReadOnly] public NativeArray<int> BoneToActor;
        [ReadOnly] public NativeArray<ActorApplyParams> Actors;
        [ReadOnly] public NativeArray<NativeBoneDesc> Descs;
        [ReadOnly] public NativeArray<NativePose> Buf0;
        [ReadOnly] public NativeArray<NativePose> Buf1;
        [ReadOnly] public NativeArray<NativePose> OverridePoses;

        public void Execute(int index, TransformAccess transform)
        {
            int actorIdx = BoneToActor[index];
            ActorApplyParams ap = Actors[actorIdx];
            if (ap.SkipApply != 0) return;

            NativePose present = ap.PresentInBuf1 != 0 ? Buf1[index] : Buf0[index];
            NativePose pose;
            if (present.Solid == 0)
            {
                pose = Descs[index].RestPose;
            }
            else if (ap.Blend != 0)
            {
                NativePose past = ap.PresentInBuf1 != 0 ? Buf0[index] : Buf1[index];
                pose = NativePose.Interpolate(past, present, ap.Alpha);
            }
            else
            {
                pose = present;
            }

            if (ap.OverrideOffset >= 0)
            {
                NativePose ov = OverridePoses[ap.OverrideOffset + (index - ap.BoneStart)];
                pose = NativePose.Interpolate(pose, ov, ap.OverrideWeight);
            }

            Vector3 curPos = transform.localPosition;
            Vector3 newPos = pose.Position;
            if (curPos.x != newPos.x || curPos.y != newPos.y || curPos.z != newPos.z)
                transform.localPosition = newPos;

            Quaternion curRot = transform.localRotation;
            Quaternion newRot = pose.Rotation;
            if (curRot.x != newRot.x || curRot.y != newRot.y || curRot.z != newRot.z || curRot.w != newRot.w)
                transform.localRotation = newRot;

            Vector3 curScale = transform.localScale;
            Vector3 newScale = pose.Scale;
            if (curScale.x != newScale.x || curScale.y != newScale.y || curScale.z != newScale.z)
                transform.localScale = newScale;
        }
    }

    /// <summary>
    /// Lane B77: owns the persistent native buffers and <see cref="TransformAccessArray"/> shared by all active skinned
    /// <see cref="StateView3D.BoneDriver"/>s in a scene, scheduling one Burst locals pass (on update frames) and one
    /// parallel transform apply pass per frame.
    /// </summary>
    internal sealed class PoseBatch : IDisposable
    {
        private struct FrameItem
        {
            public StateView3D.BoneDriver Driver;
            public Actor Current;
            public Actor? Previous;
            public long Decoded;
            public float Alpha;
            public StateView3D.BodyOverride? Override;
            /// <summary>Lane B168: posed by its retarget this frame (a replacement), not by the classic locals.</summary>
            public bool Retarget;
        }

        private struct PendingDecode
        {
            public StateView3D.BoneDriver Driver;
            public Actor Source;
            public bool WriteToBuf1;
            public bool IsPresent;
        }

        private readonly List<FrameItem> _frame = new(32);
        private readonly List<StateView3D.BoneDriver> _roster = new(32);
        // lane B168: each roster driver's retarget when the roster was built (a change rebuilds it)
        private readonly List<Animation.RetargetState?> _rosterRetarget = new(32);
        private readonly List<PendingDecode> _pendingDecodes = new(64);

        private TransformAccessArray _transforms;
        private NativeArray<NativeBoneDesc> _descs;
        private NativeArray<int> _boneToActor;
        private NativeArray<NativePose> _buf0, _buf1;
        private NativeArray<ActorApplyParams> _actorParams;

        // Per-update scratch buffers, grown on demand and reused without allocations.
        private NativeArray<LocalsTask> _tasks;
        private NativeArray<float> _rawMatrices;
        private NativeArray<byte> _hasElement;
        private NativeArray<float4x4> _globalsScratch;
        private NativeArray<int> _solidCounts;
        private NativeArray<NativePose> _overridePoses;

        // Lane B168: the retarget pass, created only once a retargeted character is in the roster (never in Classic).
        private NativeArray<Animation.RetargetBone> _retargetBones;
        private NativeArray<Animation.RetargetTask> _retargetTasks;
        private NativeArray<Animation.RetargetElement> _retargetPresent, _retargetPast;
        private NativeArray<quaternion> _retargetRot;
        private NativeArray<float3> _retargetPos, _retargetScale;
        private bool _rosterHasRetarget;
        /// <summary>For the checks: characters the last frame retargeted.</summary>
        internal int LastRetargeted { get; private set; }

        private int _totalBones;
        private bool _disposed;

        public void BeginFrame()
        {
            _frame.Clear();
        }

        public void Enqueue(StateView3D.BoneDriver driver, Actor current, Actor? previous, long decoded, float alpha, StateView3D.BodyOverride? over,
            bool retarget = false)
        {
            if (driver.BoneCount == 0 || !driver.IsAlive) return;
            _frame.Add(new FrameItem
            {
                Driver = driver,
                Current = current,
                Previous = previous,
                Decoded = decoded,
                Alpha = alpha,
                Override = over,
                Retarget = retarget && driver.Retarget != null,
            });
        }

        public NativePose ReadPresent(int index, bool presentInBuf1) => presentInBuf1 ? _buf1[index] : _buf0[index];

        public int Execute()
        {
            if (_disposed) return 0;
            for (int i = _frame.Count - 1; i >= 0; i--)
                if (!_frame[i].Driver.IsAlive) _frame.RemoveAt(i);
            if (_frame.Count == 0)
            {
                if (_roster.Count > 0 || _transforms.isCreated) ClearRoster();
                return 0;
            }

            bool probe = BenchProbe.On;
            long tTotal = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

            if (!RosterMatches()) RebuildRoster();
            if (_totalBones == 0) return 0;

            int actorCount = _frame.Count;
            EnsureCapacity(ref _actorParams, actorCount);

            _pendingDecodes.Clear();
            int rawBonesNeeded = 0;
            int overrideBonesNeeded = 0;
            int retargets = 0;

            for (int i = 0; i < actorCount; i++)
            {
                var item = _frame[i];
                var d = item.Driver;
                bool blend = item.Previous != null && item.Previous.Bones.Count == item.Current.Bones.Count;
                // lane B168: a switch between the retarget and the classic locals starts the classic decode afresh
                if (item.Retarget != d.RetargetActive)
                {
                    d.RetargetActive = item.Retarget;
                    d.Decoded = -1;
                    d.PresentOf = null;
                }
                if (item.Retarget)
                {
                    retargets++;
                    var over0 = item.Override;
                    if (over0 != null && !over0.Direct && over0.Weight > 0f && over0.Position.Length == d.BoneCount)
                        overrideBonesNeeded += d.BoneCount;
                    continue;
                }
                if (d.Decoded != item.Decoded)
                {
                    bool reuse = blend && d.Decoded >= 0 && item.Decoded == d.Decoded + 1 && ReferenceEquals(item.Previous, d.PresentOf);
                    d.LastReusedPast = reuse;
                    d.Decoded = item.Decoded;
                    if (reuse)
                    {
                        d.PresentInBuf1 = !d.PresentInBuf1;
                        int tmp = d.PastSolidCount;
                        d.PastSolidCount = d.PresentSolidCount;
                        d.PresentSolidCount = tmp;
                    }
                    _pendingDecodes.Add(new PendingDecode
                    {
                        Driver = d,
                        Source = item.Current,
                        WriteToBuf1 = d.PresentInBuf1,
                        IsPresent = true,
                    });
                    rawBonesNeeded += d.BoneCount;
                    if (blend && !reuse)
                    {
                        _pendingDecodes.Add(new PendingDecode
                        {
                            Driver = d,
                            Source = item.Previous!,
                            WriteToBuf1 = !d.PresentInBuf1,
                            IsPresent = false,
                        });
                        rawBonesNeeded += d.BoneCount;
                    }
                    d.PresentOf = item.Current;
                }

                var over = item.Override;
                if (over != null && !over.Direct && over.Weight > 0f && over.Position.Length == d.BoneCount)
                    overrideBonesNeeded += d.BoneCount;
            }

            int taskCount = _pendingDecodes.Count;
            if (taskCount > 0)
            {
                long tLocals = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                EnsureCapacity(ref _tasks, taskCount);
                EnsureCapacity(ref _rawMatrices, rawBonesNeeded * 16);
                EnsureCapacity(ref _hasElement, rawBonesNeeded);
                EnsureCapacity(ref _globalsScratch, rawBonesNeeded);
                EnsureCapacity(ref _solidCounts, taskCount);

                int rawCursor = 0;
                for (int t = 0; t < taskCount; t++)
                {
                    var pd = _pendingDecodes[t];
                    var d = pd.Driver;
                    int count = d.BoneCount;
                    var descs = d.Descs;
                    var bones = pd.Source.Bones;
                    int boneListCount = bones.Count;
                    for (int b = 0; b < count; b++)
                    {
                        int elem = descs[b].Element;
                        int rawIdx = rawCursor + b;
                        if (elem >= 0 && elem < boneListCount && bones[elem].Matrix is { Length: >= 16 } mat)
                        {
                            _hasElement[rawIdx] = 1;
                            NativeArray<float>.Copy(mat, 0, _rawMatrices, rawIdx * 16, 16);
                        }
                        else
                        {
                            _hasElement[rawIdx] = 0;
                        }
                    }
                    _tasks[t] = new LocalsTask
                    {
                        DescStart = d.BatchOffset,
                        BoneCount = count,
                        RawStart = rawCursor,
                        ScratchStart = rawCursor,
                        WriteToBuf1 = pd.WriteToBuf1 ? (byte)1 : (byte)0,
                    };
                    rawCursor += count;
                }

                long tPackEnd = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                var localsJob = new ComputeLocalsJob
                {
                    Tasks = _tasks,
                    Descs = _descs,
                    RawMatrices = _rawMatrices,
                    HasElement = _hasElement,
                    GlobalsScratch = _globalsScratch,
                    Buf0 = _buf0,
                    Buf1 = _buf1,
                    SolidCounts = _solidCounts,
                };
                localsJob.Schedule(taskCount, 1).Complete();

                for (int t = 0; t < taskCount; t++)
                {
                    var pd = _pendingDecodes[t];
                    if (pd.IsPresent) pd.Driver.PresentSolidCount = _solidCounts[t];
                    else pd.Driver.PastSolidCount = _solidCounts[t];
                }

                if (probe)
                {
                    long now = System.Diagnostics.Stopwatch.GetTimestamp();
                    BenchProbe.AddTicks("pose/locals.pack", tPackEnd - tLocals);
                    BenchProbe.AddTicks("pose/locals.job", now - tPackEnd);
                    BenchProbe.AddTicks("pose/locals", now - tLocals);
                }
            }

            if (retargets > 0) RunRetarget(retargets, probe);
            LastRetargeted = retargets;

            EnsureCapacity(ref _overridePoses, Math.Max(1, overrideBonesNeeded));
            int overrideCursor = 0;
            int posed = 0;
            bool anyApply = false;

            for (int i = 0; i < actorCount; i++)
            {
                var item = _frame[i];
                var d = item.Driver;
                var over = item.Override;
                bool direct = over is { Direct: true };
                bool blend = item.Previous != null && item.Previous.Bones.Count == item.Current.Bones.Count;
                int overrideOffset = -1;
                float overrideWeight = 0f;
                if (!direct)
                {
                    anyApply = true;
                    posed += d.PresentSolidCount;
                    if (over != null && over.Weight > 0f && over.Position.Length == d.BoneCount)
                    {
                        overrideOffset = overrideCursor;
                        overrideWeight = over.Weight;
                        int count = d.BoneCount;
                        for (int b = 0; b < count; b++)
                            _overridePoses[overrideCursor + b] = new NativePose(over.Position[b], over.Scale[b], over.Rotation[b]);
                        overrideCursor += count;
                    }
                }
                _actorParams[i] = new ActorApplyParams
                {
                    BoneStart = d.BatchOffset,
                    Alpha = item.Alpha,
                    PresentInBuf1 = d.PresentInBuf1 ? (byte)1 : (byte)0,
                    // lane B168: the retarget blended the game's globals at the drawn moment already
                    Blend = blend && !item.Retarget ? (byte)1 : (byte)0,
                    SkipApply = direct ? (byte)1 : (byte)0,
                    OverrideOffset = overrideOffset,
                    OverrideWeight = overrideWeight,
                };
            }

            if (anyApply)
            {
                long tApply = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                var applyJob = new ApplyBonesJob
                {
                    BoneToActor = _boneToActor,
                    Actors = _actorParams,
                    Descs = _descs,
                    Buf0 = _buf0,
                    Buf1 = _buf1,
                    OverridePoses = _overridePoses,
                };
                applyJob.Schedule(_transforms).Complete();
                if (probe) BenchProbe.AddTicks("pose/apply_bones", System.Diagnostics.Stopwatch.GetTimestamp() - tApply);
            }

            if (probe) BenchProbe.AddTicks("pose/bones_total", System.Diagnostics.Stopwatch.GetTimestamp() - tTotal);
            return posed;
        }

        private bool RosterMatches()
        {
            if (_roster.Count != _frame.Count || !_transforms.isCreated) return false;
            for (int i = 0; i < _roster.Count; i++)
            {
                var d = _frame[i].Driver;
                if (!ReferenceEquals(_roster[i], d) || !d.IsAlive || !ReferenceEquals(_rosterRetarget[i], d.Retarget)) return false;
            }
            return true;
        }

        /// <summary>
        /// Lane B168: poses this frame's retargeted characters (spec §4.2): the game's elements decoded per update on the
        /// main thread (cheap: a rotation and a place per mapped element), then one Burst job over the characters, which
        /// writes each bone's local into the present buffer for <see cref="ApplyBonesJob"/>.
        /// </summary>
        private void RunRetarget(int count, bool probe)
        {
            long t0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int elements = 0;
            for (int i = 0; i < _frame.Count; i++)
                if (_frame[i].Retarget) elements += _frame[i].Driver.Retarget!.Rig.Elements.Length;
            EnsureCapacity(ref _retargetTasks, count);
            EnsureCapacity(ref _retargetPresent, Math.Max(1, elements));
            EnsureCapacity(ref _retargetPast, Math.Max(1, elements));
            int t = 0, cursor = 0;
            for (int i = 0; i < _frame.Count; i++)
            {
                var item = _frame[i];
                if (!item.Retarget) continue;
                var d = item.Driver;
                var st = d.Retarget!;
                bool blend = Animation.RetargetState.Blends(item.Current, item.Previous);
                st.Update(item.Current, item.Previous, item.Decoded, blend);
                int n = st.Rig.Elements.Length;
                if (n > 0)
                {
                    NativeArray<Animation.RetargetElement>.Copy(st.Present, 0, _retargetPresent, cursor, n);
                    NativeArray<Animation.RetargetElement>.Copy(st.Past, 0, _retargetPast, cursor, n);
                }
                bool blendNow = blend && st.PastValid && item.Alpha < 1f;
                st.LastAlpha = blendNow ? item.Alpha : 1f;
                st.LastBlend = blendNow;
                var rig = st.Rig;
                _retargetTasks[t++] = new Animation.RetargetTask
                {
                    BoneStart = d.BatchOffset,
                    BoneCount = d.BoneCount,
                    ElementStart = cursor,
                    ElementCount = n,
                    Alpha = item.Alpha,
                    Blend = blendNow ? (byte)1 : (byte)0,
                    ShrinkHidden = rig.Identity ? (byte)1 : (byte)0,
                    AlignRotation = rig.AlignRotation,
                    AlignScale = rig.AlignScale,
                    AlignOffset = rig.AlignOffset,
                };
                cursor += n;
                d.PresentInBuf1 = false;
                d.Decoded = item.Decoded;
                d.PresentSolidCount = d.BoneCount;
            }
            long tPack = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var job = new Animation.RetargetJob
            {
                Tasks = _retargetTasks,
                Bones = _retargetBones,
                Present = _retargetPresent,
                Past = _retargetPast,
                GlobalRotation = _retargetRot,
                GlobalPosition = _retargetPos,
                GlobalScale = _retargetScale,
                Output = _buf0,
            };
            job.Schedule(count, 1).Complete();
            if (probe)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                BenchProbe.AddTicks("pose/retarget.pack", tPack - t0);
                BenchProbe.AddTicks("pose/retarget.job", now - tPack);
                BenchProbe.AddTicks("pose/retarget", now - t0);
            }
        }

        private void ClearRoster()
        {
            SaveRosterToDrivers();
            if (_transforms.isCreated) _transforms.Dispose();
            _roster.Clear();
            _rosterRetarget.Clear();
            _rosterHasRetarget = false;
            _totalBones = 0;
        }

        private void RebuildRoster()
        {
            ClearRoster();

            int total = 0;
            for (int i = 0; i < _frame.Count; )
            {
                var d = _frame[i].Driver;
                if (!d.AllBonesAlive())
                {
                    _frame.RemoveAt(i);
                    continue;
                }
                _roster.Add(d);
                _rosterRetarget.Add(d.Retarget);
                if (d.Retarget != null) _rosterHasRetarget = true;
                total += d.BoneCount;
                i++;
            }
            _totalBones = total;
            if (total == 0) return;

            _transforms = new TransformAccessArray(total);
            EnsureExact(ref _descs, total);
            EnsureExact(ref _boneToActor, total);
            EnsureExact(ref _buf0, total);
            EnsureExact(ref _buf1, total);
            if (_rosterHasRetarget)
            {
                EnsureExact(ref _retargetBones, total);
                EnsureExact(ref _retargetRot, total);
                EnsureExact(ref _retargetPos, total);
                EnsureExact(ref _retargetScale, total);
            }

            int offset = 0;
            for (int a = 0; a < _roster.Count; a++)
            {
                var d = _roster[a];
                d.AttachBatch(this, offset);
                int count = d.BoneCount;
                var descs = d.Descs;
                var savedPresent = d.SavedPresent;
                var savedPast = d.SavedPast;
                bool presentInBuf1 = d.PresentInBuf1;
                for (int b = 0; b < count; b++)
                {
                    int idx = offset + b;
                    _transforms.Add(d.BoneTransform(b));
                    _descs[idx] = descs[b];
                    _boneToActor[idx] = a;
                    if (_rosterHasRetarget)
                        _retargetBones[idx] = d.Retarget != null ? d.Retarget.Rig.Bones[b] : default;
                    if (presentInBuf1)
                    {
                        _buf1[idx] = savedPresent[b];
                        _buf0[idx] = savedPast[b];
                    }
                    else
                    {
                        _buf0[idx] = savedPresent[b];
                        _buf1[idx] = savedPast[b];
                    }
                }
                offset += count;
            }
        }

        private void SaveRosterToDrivers()
        {
            if (!_buf0.IsCreated || !_buf1.IsCreated) return;
            for (int a = 0; a < _roster.Count; a++)
            {
                var d = _roster[a];
                int offset = d.BatchOffset;
                int count = d.BoneCount;
                var savedPresent = d.SavedPresent;
                var savedPast = d.SavedPast;
                bool presentInBuf1 = d.PresentInBuf1;
                for (int b = 0; b < count; b++)
                {
                    int idx = offset + b;
                    if (presentInBuf1)
                    {
                        savedPresent[b] = _buf1[idx];
                        savedPast[b] = _buf0[idx];
                    }
                    else
                    {
                        savedPresent[b] = _buf0[idx];
                        savedPast[b] = _buf1[idx];
                    }
                }
                d.DetachBatch();
            }
        }

        private static void EnsureCapacity<T>(ref NativeArray<T> array, int needed) where T : struct
        {
            if (needed <= 0) return;
            if (array.IsCreated && array.Length >= needed) return;
            int next = array.IsCreated ? Math.Max(needed, array.Length * 2) : Math.Max(needed, 64);
            if (array.IsCreated) array.Dispose();
            array = new NativeArray<T>(next, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private static void EnsureExact<T>(ref NativeArray<T> array, int length) where T : struct
        {
            if (array.IsCreated && array.Length == length) return;
            if (array.IsCreated) array.Dispose();
            array = new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            SaveRosterToDrivers();
            _roster.Clear();
            _frame.Clear();
            if (_transforms.isCreated) _transforms.Dispose();
            if (_descs.IsCreated) _descs.Dispose();
            if (_boneToActor.IsCreated) _boneToActor.Dispose();
            if (_buf0.IsCreated) _buf0.Dispose();
            if (_buf1.IsCreated) _buf1.Dispose();
            if (_actorParams.IsCreated) _actorParams.Dispose();
            if (_tasks.IsCreated) _tasks.Dispose();
            if (_rawMatrices.IsCreated) _rawMatrices.Dispose();
            if (_hasElement.IsCreated) _hasElement.Dispose();
            if (_globalsScratch.IsCreated) _globalsScratch.Dispose();
            if (_solidCounts.IsCreated) _solidCounts.Dispose();
            if (_overridePoses.IsCreated) _overridePoses.Dispose();
            if (_retargetBones.IsCreated) _retargetBones.Dispose();
            if (_retargetTasks.IsCreated) _retargetTasks.Dispose();
            if (_retargetPresent.IsCreated) _retargetPresent.Dispose();
            if (_retargetPast.IsCreated) _retargetPast.Dispose();
            if (_retargetRot.IsCreated) _retargetRot.Dispose();
            if (_retargetPos.IsCreated) _retargetPos.Dispose();
            if (_retargetScale.IsCreated) _retargetScale.Dispose();
        }
    }
}
