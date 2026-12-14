#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
    /// Lane B191 / B203: single shared bone-transform blend rule used by every pose path
    /// (<see cref="NativePose"/>, <see cref="StateView3D.Pose"/>, <see cref="Animation.RetargetJob"/>,
    /// <see cref="Animation.RetargetState"/>, <see cref="Animation.RetargetRigView"/>, and <see cref="ReserveIdle"/>).
    /// Same-hand non-snap poses lerp position/scale and mix rotation; opposite-hand poses (a bone mirrored between
    /// updates so signed scale would pass through zero and rotation would jump ~180°) or collapsed/near-singular
    /// poses and their children snap as a whole to the nearer update (<c>t &lt; 0.5f ? a : b</c>).
    /// </summary>
    internal static class PoseBlend
    {
        /// <summary>Minimum global determinant for safe local-space or element blending (matching upstream gd-ffx).</summary>
        internal const float BlendMinDet = 1e-6f;

        /// <summary>Minimum determinant below which a matrix is considered collapsed/degenerate.</summary>
        internal const float MinDet = 1e-10f;

        /// <summary>Sheared-flat threshold: |det| &lt; ShearMinRatio * |x||y||z| collapses to HiddenScale.</summary>
        internal const float ShearMinRatio = 1e-4f;

        /// <summary>
        /// Whether a game global 3x3 matrix is collapsed/degenerate — non-finite, tiny determinant (&lt;= 1e-10), or
        /// sheared flat (|det| &lt; 1e-4 of its column-length box, where column decomposition inflates volume and flips
        /// determinant sign from float32 cancellation).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsCollapsed(float3 x, float3 y, float3 z, float det)
        {
            if (!math.isfinite(det)) return true;
            float absDet = math.abs(det);
            if (absDet <= MinDet) return true;
            float box = math.length(x) * math.length(y) * math.length(z);
            return absDet < ShearMinRatio * box;
        }

        /// <summary>Whether a determinant is non-finite or too close to singular to blend safely (|det| &lt;= <see cref="BlendMinDet"/>).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool NeedsSnapDet(float det) =>
            !math.isfinite(det) || math.abs(det) <= BlendMinDet;

        /// <summary>
        /// Whether two signed scales have opposite handedness (one negative determinant, one positive). No linear
        /// scale blend between them keeps the bone's size: signed scale crosses zero halfway.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool OtherHand(float3 scaleA, float3 scaleB) =>
            (scaleA.x * scaleA.y * scaleA.z < 0f) != (scaleB.x * scaleB.y * scaleB.z < 0f);

        /// <summary>
        /// Whether any scale axis flips sign between <paramref name="scaleA"/> and <paramref name="scaleB"/>
        /// (strict superset of <see cref="OtherHand"/>: catches both odd-axis reflections and even-axis sign flips in
        /// raw TRS clips such as <see cref="ReserveIdle"/> that would otherwise lerp two axes through zero).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool ScaleAxisFlips(float3 scaleA, float3 scaleB) =>
            (scaleA.x < 0f) != (scaleB.x < 0f)
            || (scaleA.y < 0f) != (scaleB.y < 0f)
            || (scaleA.z < 0f) != (scaleB.z < 0f);

        /// <summary>Whether blending between two poses must snap to the nearer update instead of interpolating.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool ShouldSnap(float3 scaleA, float3 scaleB, bool snapA = false, bool snapB = false) =>
            snapA || snapB || ScaleAxisFlips(scaleA, scaleB);

        /// <summary>Whether a snapped blend at <paramref name="t"/> picks the first (older) pose rather than the second.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool PickFirst(float t) => t < 0.5f;

        /// <summary>
        /// Shortest-path rotation blend matching Unity's <c>Quaternion.Slerp</c>: nlerp when |dot| &gt;= 0.95 (&lt; ~36°),
        /// exact slerp for larger single-update turns (×2/×4 folded ticks).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static quaternion MixRotation(quaternion a, quaternion b, float t)
        {
            float4 qa = a.value, qb = b.value;
            float dot = math.dot(qa, qb);
            if (dot < 0f) { dot = -dot; qb = -qb; }
            return dot >= 0.95f
                ? math.normalize(new quaternion(math.lerp(qa, qb, t)))
                : math.slerp(new quaternion(qa), new quaternion(qb), t);
        }

        /// <summary>
        /// Shared Burst-safe TRS pose blend: same-hand non-snap poses lerp position/scale and mix rotation;
        /// opposite-hand or snap-only poses snap as a whole to <c>t &lt; 0.5f ? a : b</c>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void BlendTRS(
            float3 posA, quaternion rotA, float3 scaleA, bool snapA,
            float3 posB, quaternion rotB, float3 scaleB, bool snapB,
            float t,
            out float3 pos, out quaternion rot, out float3 scale, out bool snapped)
        {
            if (ShouldSnap(scaleA, scaleB, snapA, snapB))
            {
                snapped = true;
                if (PickFirst(t)) { pos = posA; rot = rotA; scale = scaleA; }
                else { pos = posB; rot = rotB; scale = scaleB; }
                return;
            }
            snapped = false;
            t = math.saturate(t);
            pos = math.lerp(posA, posB, t);
            rot = MixRotation(rotA, rotB, t);
            scale = math.lerp(scaleA, scaleB, t);
        }
    }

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

        /// <summary>
        /// Lane B191 review: <see cref="Solid"/> value for a posed bone whose game global matrix was collapsed/near-zero
        /// (|det| &lt;= <see cref="BlendMinDet"/> or sheared flat) or whose parent was. Posed as normal, but
        /// <see cref="Interpolate"/> snaps to the nearer pose so parent and child stay in lockstep instead of exploding
        /// by the parent's inverse <c>HiddenScale</c>.
        /// </summary>
        public const byte SnapOnly = 2;

        /// <summary>
        /// Minimum global determinant for safe local-space blending (matching upstream gd-ffx <c>StateView3D.Locals</c>).
        /// </summary>
        internal const float BlendMinDet = PoseBlend.BlendMinDet;

        /// <summary>Delegates to <see cref="PoseBlend.IsCollapsed"/>.</summary>
        internal static bool IsCollapsed(float3 x, float3 y, float3 z, float det) =>
            PoseBlend.IsCollapsed(x, y, z, det);

        /// <summary>Delegates to <see cref="PoseBlend.OtherHand"/>.</summary>
        public static bool OtherHand(NativePose a, NativePose b) =>
            PoseBlend.OtherHand(a.Scale, b.Scale);

        public static NativePose Interpolate(NativePose a, NativePose b, float t)
        {
            if (a.Solid == 0 || b.Solid == 0) return b;
            PoseBlend.BlendTRS(
                a.Position, a.Rotation, a.Scale, a.Solid == SnapOnly,
                b.Position, b.Rotation, b.Scale, b.Solid == SnapOnly,
                t, out var pos, out var rot, out var scale, out bool snapped);
            if (snapped) return PoseBlend.PickFirst(t) ? a : b;
            return new NativePose
            {
                Position = pos,
                Scale = scale,
                Rotation = rot,
                Solid = 1,
            };
        }
    }

    internal struct NativeBoneDesc
    {
        public int Parent;
        public int Element;
        public float4x4 RestMatrix;
        public NativePose RestPose;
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
        [WriteOnly] public NativeArray<byte> MirroredFlags;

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
            byte mirrored = 0;

            for (int i = 0; i < task.BoneCount; i++)
            {
                int descIdx = descBase + i;
                NativeBoneDesc desc = Descs[descIdx];
                bool hasParent = desc.Parent >= 0;
                float4x4 p = hasParent ? GlobalsScratch[scratchBase + desc.Parent] : float4x4.identity;
                bool parentSnap = hasParent && (toBuf1 ? Buf1[descBase + desc.Parent].Solid : Buf0[descBase + desc.Parent].Solid) == NativePose.SnapOnly;
                if (!parentSnap && hasParent)
                {
                    float pDet = math.dot(math.cross(p.c0.xyz, p.c1.xyz), p.c2.xyz);
                    parentSnap = PoseBlend.NeedsSnapDet(pDet);
                }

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
                        bool collapsed = PoseBlend.IsCollapsed(c0.xyz, c1.xyz, c2.xyz, gDet);
                        float3 gx, gy, gz;
                        float3 gt = c3.xyz;
                        if (!collapsed)
                        {
                            gx = c0.xyz;
                            gy = c1.xyz;
                            gz = c2.xyz;
                        }
                        else
                        {
                            // GameGlobal hidden (zero or sheared-flat) bone: tiny scale at its place, identity rotation.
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
                            if (collapsed || parentSnap || PoseBlend.NeedsSnapDet(gDet))
                                local.Solid = NativePose.SnapOnly;
                            if (gDet < 0f || local.Scale.x * local.Scale.y * local.Scale.z < 0f)
                                mirrored = 1;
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
                {
                    float3 rs = desc.RestPose.Scale;
                    if (rs.x * rs.y * rs.z < 0f) mirrored = 1;
                    GlobalsScratch[scratchBase + i] = math.mul(p, desc.RestMatrix);
                }
            }

            SolidCounts[taskIndex] = solidCount;
            MirroredFlags[taskIndex] = mirrored;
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
            /// <summary>Lane B172: pack clips may pose it (a registration covers its motion, not in Classic).</summary>
            public bool Clips;
            /// <summary>Lane B172: game ticks between the two updates (<see cref="GameStateView.Span"/>).</summary>
            public float Span;
        }

        private struct PendingDecode
        {
            public StateView3D.BoneDriver Driver;
            public Actor Source;
            public bool WriteToBuf1;
            public bool IsPresent;
        }

        private struct PendingRetargetDecode
        {
            public Animation.RetargetState State;
            public Actor Source;
            public bool WriteToBuf1;
        }

        private readonly List<FrameItem> _frame = new(32);
        private readonly List<StateView3D.BoneDriver> _roster = new(32);
        // lane B168: each roster driver's retarget when the roster was built (a change rebuilds it)
        private readonly List<Animation.RetargetState?> _rosterRetarget = new(32);
        private readonly List<PendingDecode> _pendingDecodes = new(64);
        private readonly List<PendingRetargetDecode> _pendingRetargetDecodes = new(32);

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
        private NativeArray<byte> _mirroredFlags;
        private NativeArray<NativePose> _overridePoses;

        // Lane B168/B169: the retarget pass, created only once a retargeted character is in the roster (never in Classic).
        private NativeArray<Animation.RetargetBone> _retargetBones;
        private NativeArray<Animation.RetargetTask> _retargetTasks;
        private NativeArray<Animation.RetargetElement> _retargetElemBuf0, _retargetElemBuf1;
        private NativeArray<Animation.RetargetDecodeTask> _retargetDecodeTasks;
        private NativeArray<float> _retargetRawMatrices;
        private NativeArray<byte> _retargetHasElement;
        private NativeArray<quaternion> _retargetRot;
        private NativeArray<float3> _retargetPos, _retargetScale;
        // lane B203 review: per batch bone, whether it or an ancestor snapped across a hand flip or collapse this frame
        private NativeArray<byte> _retargetTransSnap;
        private bool _rosterHasRetarget;
        private int _totalRetargetElements;
        /// <summary>For the checks: characters the last frame retargeted.</summary>
        internal int LastRetargeted { get; private set; }
        /// <summary>Lane B169 (for tests): element decode tasks scheduled by the last retarget frame (0 on between-update frames).</summary>
        internal int LastRetargetDecodes { get; private set; }

        // Lane B172: the clip layer (pack clips by motion id), created only once a registration covers a retargeted
        // character; with no registration and no fade left (ClipOverrides.Count 0) none of it is touched.
        private NativeArray<Animation.ClipLayerTask> _clipTasks;
        private NativeArray<int> _clipTrack;
        private NativeArray<quaternion> _clipGlobal, _clipLast, _clipFrom, _clipEmpty;
        private NativeArray<byte> _clipFlags;
        private int _clipEpoch;
        /// <summary>For the checks: characters the clip layer posed in the last frame.</summary>
        internal int LastClipLayered { get; private set; }

        private int _totalBones;
        private bool _disposed;

        public void BeginFrame()
        {
            _frame.Clear();
        }

        public void Enqueue(StateView3D.BoneDriver driver, Actor current, Actor? previous, long decoded, float alpha, StateView3D.BodyOverride? over,
            bool retarget = false, bool clips = false, float span = 1f)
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
                Clips = clips,
                Span = span,
            });
        }

        public NativePose ReadPresent(int index, bool presentInBuf1) => presentInBuf1 ? _buf1[index] : _buf0[index];

        /// <summary>Lane B169: reads the last retarget job's shown bone global pose (in instance-root space) without touching Transforms.</summary>
        internal bool TryReadRetargetGlobal(int boneIndex, out float3 position, out quaternion rotation)
        {
            if (_rosterHasRetarget && _retargetPos.IsCreated && _retargetRot.IsCreated
                && boneIndex >= 0 && boneIndex < _retargetPos.Length)
            {
                position = _retargetPos[boneIndex];
                rotation = _retargetRot[boneIndex];
                return true;
            }
            position = default;
            rotation = quaternion.identity;
            return false;
        }

        /// <summary>Lane B169: reads a retargeted character's already-decoded present and past game element from the batch buffers.</summary>
        internal bool TryReadRetargetElement(int elemIndex, bool presentInBuf1, out Animation.RetargetElement present, out Animation.RetargetElement past)
        {
            if (_rosterHasRetarget && _retargetElemBuf0.IsCreated && _retargetElemBuf1.IsCreated
                && elemIndex >= 0 && elemIndex < _retargetElemBuf0.Length)
            {
                present = presentInBuf1 ? _retargetElemBuf1[elemIndex] : _retargetElemBuf0[elemIndex];
                past = presentInBuf1 ? _retargetElemBuf0[elemIndex] : _retargetElemBuf1[elemIndex];
                return true;
            }
            present = default;
            past = default;
            return false;
        }

        public int Execute()
        {
            if (_disposed) return 0;
            for (int i = _frame.Count - 1; i >= 0; i--)
                if (!_frame[i].Driver.IsAlive) _frame.RemoveAt(i);
            if (_frame.Count == 0)
            {
                if (_roster.Count > 0 || _transforms.isCreated) ClearRoster();
                LastRetargeted = 0;
                LastRetargetDecodes = 0;
                return 0;
            }

            bool probe = BenchProbe.On;
            long tTotal = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

            if (!RosterMatches()) RebuildRoster();
            if (_totalBones == 0)
            {
                LastRetargeted = 0;
                LastRetargetDecodes = 0;
                return 0;
            }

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
                // lane B168/B169: a switch between the retarget and the classic locals starts the decode afresh
                if (item.Retarget != d.RetargetActive)
                {
                    d.RetargetActive = item.Retarget;
                    d.Decoded = -1;
                    d.PresentOf = null;
                    d.Retarget?.ResetDecoded();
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
                        bool tmpMir = d.PastHasMirroredBone;
                        d.PastHasMirroredBone = d.PresentHasMirroredBone;
                        d.PresentHasMirroredBone = tmpMir;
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
                EnsureCapacity(ref _mirroredFlags, taskCount);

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
                    MirroredFlags = _mirroredFlags,
                };
                localsJob.Schedule(taskCount, 1).Complete();

                for (int t = 0; t < taskCount; t++)
                {
                    var pd = _pendingDecodes[t];
                    if (pd.IsPresent)
                    {
                        pd.Driver.PresentSolidCount = _solidCounts[t];
                        pd.Driver.PresentHasMirroredBone = _mirroredFlags[t] != 0;
                    }
                    else
                    {
                        pd.Driver.PastSolidCount = _solidCounts[t];
                        pd.Driver.PastHasMirroredBone = _mirroredFlags[t] != 0;
                    }
                }

                if (probe)
                {
                    long now = System.Diagnostics.Stopwatch.GetTimestamp();
                    BenchProbe.AddTicks("pose/locals.pack", tPackEnd - tLocals);
                    BenchProbe.AddTicks("pose/locals.job", now - tPackEnd);
                    BenchProbe.AddTicks("pose/locals", now - tLocals);
                }
            }

            EnsureCapacity(ref _overridePoses, Math.Max(1, overrideBonesNeeded));
            int overrideCursor = 0;
            for (int i = 0; i < actorCount; i++)
            {
                var item = _frame[i];
                var d = item.Driver;
                var over = item.Override;
                bool direct = over is { Direct: true };
                d.DirectOverride = direct;
                int overrideOffset = -1;
                float overrideWeight = 0f;
                bool overrideMirrored = false;
                if (!direct && over != null && over.Weight > 0f && over.Position.Length == d.BoneCount)
                {
                    overrideOffset = overrideCursor;
                    overrideWeight = over.Weight;
                    int count = d.BoneCount;
                    for (int b = 0; b < count; b++)
                    {
                        float3 s = over.Scale[b];
                        float det = s.x * s.y * s.z;
                        if (det < 0f) overrideMirrored = true;
                        var op = new NativePose(over.Position[b], s, over.Rotation[b]);
                        if (PoseBlend.NeedsSnapDet(det)) op.Solid = NativePose.SnapOnly;
                        _overridePoses[overrideCursor + b] = op;
                    }
                    overrideCursor += count;
                }
                d.OverrideHasMirroredBone = overrideMirrored;
                _actorParams[i] = new ActorApplyParams
                {
                    BoneStart = d.BatchOffset,
                    Alpha = item.Alpha,
                    PresentInBuf1 = d.PresentInBuf1 ? (byte)1 : (byte)0,
                    Blend = 0,
                    SkipApply = direct ? (byte)1 : (byte)0,
                    OverrideOffset = overrideOffset,
                    OverrideWeight = overrideWeight,
                };
            }

            if (retargets > 0) RunRetarget(retargets, probe);
            else LastRetargetDecodes = 0;
            LastRetargeted = retargets;

            int posed = 0;
            bool anyApply = false;

            for (int i = 0; i < actorCount; i++)
            {
                var item = _frame[i];
                var d = item.Driver;
                var ap = _actorParams[i];
                bool direct = ap.SkipApply != 0;
                bool blend = item.Previous != null && item.Previous.Bones.Count == item.Current.Bones.Count;
                if (!direct)
                {
                    anyApply = true;
                    posed += d.PresentSolidCount;
                }
                ap.PresentInBuf1 = d.PresentInBuf1 ? (byte)1 : (byte)0;
                // lane B168: the retarget blended the game's globals at the drawn moment already
                ap.Blend = blend && !item.Retarget ? (byte)1 : (byte)0;
                _actorParams[i] = ap;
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
        /// Lane B168/B169: poses this frame's retargeted characters (spec §4.2, §4.4): on update frames the main thread
        /// copies only the raw 16-float matrices for mapped elements and schedules <see cref="Animation.DecodeRetargetElementsJob"/>
        /// under Burst into the persistent double-buffered element arrays (zero copies and zero decodes on between-update
        /// frames); then <see cref="Animation.RetargetJob"/> chains directly after it and writes each bone's local into
        /// <see cref="_buf0"/> for <see cref="ApplyBonesJob"/>.
        /// </summary>
        private void RunRetarget(int count, bool probe)
        {
            long t0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            EnsureCapacity(ref _retargetTasks, count);
            _pendingRetargetDecodes.Clear();
            int rawElemsNeeded = 0;
            int t = 0;
            for (int i = 0; i < _frame.Count; i++)
            {
                var item = _frame[i];
                if (!item.Retarget) continue;
                var d = item.Driver;
                var st = d.Retarget!;
                var rig = st.Rig;
                int n = rig.Elements.Length;
                bool blend = Animation.RetargetState.Blends(item.Current, item.Previous);
                if (st.Decoded != item.Decoded || !ReferenceEquals(st.PresentOf, item.Current))
                {
                    bool reuse = blend && st.Decoded >= 0 && item.Decoded == st.Decoded + 1 && ReferenceEquals(item.Previous, st.PresentOf);
                    st.LastReusedPast = reuse;
                    st.Decoded = item.Decoded;
                    if (reuse) st.PresentInBuf1 = !st.PresentInBuf1;
                    if (n > 0)
                    {
                        _pendingRetargetDecodes.Add(new PendingRetargetDecode
                        {
                            State = st,
                            Source = item.Current,
                            WriteToBuf1 = st.PresentInBuf1,
                        });
                        rawElemsNeeded += n;
                        if (blend && !reuse)
                        {
                            _pendingRetargetDecodes.Add(new PendingRetargetDecode
                            {
                                State = st,
                                Source = item.Previous!,
                                WriteToBuf1 = !st.PresentInBuf1,
                            });
                            rawElemsNeeded += n;
                        }
                    }
                    st.PastValid = blend;
                    st.PresentOf = item.Current;
                }
                bool canBlend = blend && st.PastValid;
                bool blendNow = canBlend && item.Alpha < 1f;
                st.LastAlpha = canBlend ? math.saturate(item.Alpha) : 1f;
                st.LastBlend = canBlend;
                _retargetTasks[t++] = new Animation.RetargetTask
                {
                    BoneStart = d.BatchOffset,
                    BoneCount = d.BoneCount,
                    ElementStart = st.BatchElementOffset,
                    ElementCount = n,
                    Alpha = item.Alpha,
                    PresentInBuf1 = st.PresentInBuf1 ? (byte)1 : (byte)0,
                    Blend = blendNow ? (byte)1 : (byte)0,
                    ShrinkHidden = rig.ShrinkHidden ? (byte)1 : (byte)0,
                    HasFollowers = rig.HasFollowers ? (byte)1 : (byte)0,
                    AlignRotation = rig.AlignRotation,
                    AlignScale = rig.AlignScale,
                    AlignOffset = rig.AlignOffset,
                    OverrideOffset = _actorParams[i].OverrideOffset,
                    OverrideWeight = _actorParams[i].OverrideWeight,
                };
                d.PresentInBuf1 = false;
                d.Decoded = item.Decoded;
                d.PresentSolidCount = d.BoneCount;
            }

            int decodeCount = _pendingRetargetDecodes.Count;
            LastRetargetDecodes = decodeCount;
            if (decodeCount > 0)
            {
                EnsureCapacity(ref _retargetDecodeTasks, decodeCount);
                EnsureCapacity(ref _retargetRawMatrices, rawElemsNeeded * 16);
                EnsureCapacity(ref _retargetHasElement, rawElemsNeeded);
                int rawCursor = 0;
                for (int k = 0; k < decodeCount; k++)
                {
                    var pd = _pendingRetargetDecodes[k];
                    var st = pd.State;
                    var elements = st.Rig.Elements;
                    int n = elements.Length;
                    var bones = pd.Source.Bones;
                    int boneListCount = bones.Count;
                    for (int eIdx = 0; eIdx < n; eIdx++)
                    {
                        int elem = elements[eIdx];
                        int rawIdx = rawCursor + eIdx;
                        if (elem >= 0 && elem < boneListCount && bones[elem].Matrix is { Length: >= 16 } mat)
                        {
                            _retargetHasElement[rawIdx] = 1;
                            NativeArray<float>.Copy(mat, 0, _retargetRawMatrices, rawIdx * 16, 16);
                        }
                        else
                        {
                            _retargetHasElement[rawIdx] = 0;
                        }
                    }
                    _retargetDecodeTasks[k] = new Animation.RetargetDecodeTask
                    {
                        ElementStart = st.BatchElementOffset,
                        ElementCount = n,
                        RawStart = rawCursor,
                        WriteToBuf1 = pd.WriteToBuf1 ? (byte)1 : (byte)0,
                    };
                    rawCursor += n;
                }
            }

            long tClip = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int clipCount = LastClipLayered > 0 || Animation.ClipOverrides.Count > 0 ? PlanClipLayer(count) : 0;
            LastClipLayered = clipCount;

            long tPack = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            JobHandle dep = default;
            if (decodeCount > 0)
            {
                var decodeJob = new Animation.DecodeRetargetElementsJob
                {
                    Tasks = _retargetDecodeTasks,
                    RawMatrices = _retargetRawMatrices,
                    HasElement = _retargetHasElement,
                    Buf0 = _retargetElemBuf0,
                    Buf1 = _retargetElemBuf1,
                };
                dep = decodeJob.Schedule(decodeCount, 1);
            }
            var job = new Animation.RetargetJob
            {
                Tasks = _retargetTasks,
                Bones = _retargetBones,
                Buf0 = _retargetElemBuf0,
                Buf1 = _retargetElemBuf1,
                OverridePoses = _overridePoses,
                GlobalRotation = _retargetRot,
                GlobalPosition = _retargetPos,
                GlobalScale = _retargetScale,
                Output = _buf0,
                TransSnap = _retargetTransSnap,
            };
            var handle = job.Schedule(count, 1, dep);
            if (clipCount > 0)
            {
                var clipJob = new Animation.ClipLayerJob
                {
                    Tasks = _clipTasks,
                    Bones = _retargetBones,
                    Clips = Animation.ClipOverrides.Count > 0 ? Animation.ClipOverrides.Native : _clipEmpty,
                    Track = _clipTrack,
                    ClipGlobal = _clipGlobal,
                    Last = _clipLast,
                    From = _clipFrom,
                    Flags = _clipFlags,
                    Output = _buf0,
                    OverridePoses = _overridePoses,
                    GlobalRotation = _retargetRot,
                    GlobalPosition = _retargetPos,
                    GlobalScale = _retargetScale,
                };
                handle = clipJob.Schedule(clipCount, 1, handle);
            }
            handle.Complete();
            if (probe)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (clipCount > 0) BenchProbe.AddTicks("pose/clip.plan", tPack - tClip);
                BenchProbe.AddTicks("pose/retarget.pack", tPack - t0);
                BenchProbe.AddTicks("pose/retarget.job", now - tPack);
                BenchProbe.AddTicks("pose/retarget", now - t0);
            }
        }

        /// <summary>
        /// Lane B172 (spec §4.3): which retargeted characters the clip layer poses this frame and how (clip frame, fade).
        /// Per character a dictionary lookup and a few numbers; the per-bone track slice is copied only when the
        /// registration or the batch layout changes. Returns the task count for <see cref="Animation.ClipLayerJob"/>.
        /// </summary>
        private int PlanClipLayer(int retargets)
        {
            int n = 0;
            bool any = Animation.ClipOverrides.Count > 0;
            if (any) Animation.ClipOverrides.EnsureNative();
            for (int i = 0; i < _frame.Count; i++)
            {
                var item = _frame[i];
                if (!item.Retarget) continue;
                var d = item.Driver;
                var st = d.Retarget!;
                var cl = st.Clip;
                var reg = any && item.Clips ? Animation.ClipOverrides.For(item.Current.Motion) : null;
                if (reg == null && (cl == null || !cl.Active)) { if (cl != null) cl.Epoch = -1; continue; }
                if (!item.Clips) { cl?.Reset(); continue; }  // the Classic look: never an override, no fade
                if (cl == null) st.Clip = cl = new Animation.ClipLayerState();
                var task = new Animation.ClipLayerTask();
                if (!cl.Plan(reg, item.Current, item.Previous, item.Decoded, item.Alpha, item.Previous == null, item.Span, ref task))
                {
                    cl.Epoch = -1;
                    continue;
                }
                if (n == 0) EnsureClipArrays();
                task.BoneStart = d.BatchOffset;
                task.BoneCount = d.BoneCount;
                task.LastValid = cl.Epoch == _clipEpoch ? (byte)1 : (byte)0;
                task.HasFollowers = st.Rig.HasFollowers ? (byte)1 : (byte)0;
                task.ClipAlign = st.Rig.ClipAlign;
                task.OverrideOffset = _actorParams[i].OverrideOffset;
                task.OverrideWeight = _actorParams[i].OverrideWeight;
                if (cl.Reg is { } r)
                {
                    task.ClipStart = r.Start;
                    if (!ReferenceEquals(cl.TracksOf, r) || cl.TracksEpoch != _clipEpoch)
                    {
                        var tracks = Animation.ClipOverrides.TracksFor(r, st.Rig);
                        NativeArray<int>.Copy(tracks, 0, _clipTrack, d.BatchOffset, Math.Min(tracks.Length, d.BoneCount));
                        cl.TracksOf = r;
                        cl.TracksEpoch = _clipEpoch;
                    }
                }
                cl.Epoch = _clipEpoch;
                EnsureCapacity(ref _clipTasks, n + 1);
                _clipTasks[n++] = task;
                if (n >= retargets) break;
            }
            return n;
        }

        /// <summary>Lane B172: the clip layer's per-bone arrays, sized to the roster (a new size starts a new epoch: what
        /// the layer drew before is gone).</summary>
        private void EnsureClipArrays()
        {
            int total = Math.Max(1, _totalBones);
            if (_clipGlobal.IsCreated && _clipGlobal.Length == total) return;
            EnsureExact(ref _clipGlobal, total);
            EnsureExact(ref _clipLast, total);
            EnsureExact(ref _clipFrom, total);
            EnsureExact(ref _clipTrack, total);
            if (_clipFlags.IsCreated) _clipFlags.Dispose();
            _clipFlags = new NativeArray<byte>(total, Allocator.Persistent);
            if (!_clipEmpty.IsCreated) _clipEmpty = new NativeArray<quaternion>(1, Allocator.Persistent);
            _clipEpoch++;
        }

        private void ClearRoster()
        {
            SaveRosterToDrivers();
            if (_transforms.isCreated) _transforms.Dispose();
            _roster.Clear();
            _rosterRetarget.Clear();
            _rosterHasRetarget = false;
            _totalBones = 0;
            _totalRetargetElements = 0;
        }

        private void RebuildRoster()
        {
            ClearRoster();

            int total = 0;
            int totalRetargetElems = 0;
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
                if (d.Retarget != null)
                {
                    _rosterHasRetarget = true;
                    totalRetargetElems += d.Retarget.Rig.Elements.Length;
                }
                total += d.BoneCount;
                i++;
            }
            _totalBones = total;
            _totalRetargetElements = totalRetargetElems;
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
                EnsureExact(ref _retargetTransSnap, total);
                int elemCap = Math.Max(1, totalRetargetElems);
                EnsureExact(ref _retargetElemBuf0, elemCap);
                EnsureExact(ref _retargetElemBuf1, elemCap);
            }

            int offset = 0;
            int elemOffset = 0;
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
                if (d.Retarget is { } st)
                {
                    st.BatchElementOffset = elemOffset;
                    int en = st.Rig.Elements.Length;
                    if (en > 0)
                    {
                        if (st.PresentInBuf1)
                        {
                            NativeArray<Animation.RetargetElement>.Copy(st.Present, 0, _retargetElemBuf1, elemOffset, en);
                            NativeArray<Animation.RetargetElement>.Copy(st.Past, 0, _retargetElemBuf0, elemOffset, en);
                        }
                        else
                        {
                            NativeArray<Animation.RetargetElement>.Copy(st.Present, 0, _retargetElemBuf0, elemOffset, en);
                            NativeArray<Animation.RetargetElement>.Copy(st.Past, 0, _retargetElemBuf1, elemOffset, en);
                        }
                    }
                    elemOffset += en;
                }
                offset += count;
            }

            // lane B172: the clip layer's last drawn poses and held fades move with their characters
            _clipEpoch++;
            bool restored = false;
            for (int a = 0; a < _roster.Count; a++)
            {
                if (_roster[a].Retarget?.Clip is not { Active: true, Saved: true } cl) continue;
                if (!restored) { EnsureClipArrays(); restored = true; }
                var d = _roster[a];
                cl.Restore(_clipLast, _clipFrom, _clipFlags, d.BatchOffset, d.BoneCount);
                cl.Epoch = _clipEpoch;
            }
        }

        private void SaveRosterToDrivers()
        {
            if (!_buf0.IsCreated || !_buf1.IsCreated) return;
            bool saveElems = _rosterHasRetarget && _retargetElemBuf0.IsCreated && _retargetElemBuf1.IsCreated;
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
                if (saveElems && a < _rosterRetarget.Count && _rosterRetarget[a] is { } st)
                {
                    int en = st.Rig.Elements.Length;
                    if (en > 0 && st.BatchElementOffset + en <= _retargetElemBuf0.Length)
                    {
                        if (st.PresentInBuf1)
                        {
                            NativeArray<Animation.RetargetElement>.Copy(_retargetElemBuf1, st.BatchElementOffset, st.Present, 0, en);
                            NativeArray<Animation.RetargetElement>.Copy(_retargetElemBuf0, st.BatchElementOffset, st.Past, 0, en);
                        }
                        else
                        {
                            NativeArray<Animation.RetargetElement>.Copy(_retargetElemBuf0, st.BatchElementOffset, st.Present, 0, en);
                            NativeArray<Animation.RetargetElement>.Copy(_retargetElemBuf1, st.BatchElementOffset, st.Past, 0, en);
                        }
                    }
                }
                if (a < _rosterRetarget.Count && _rosterRetarget[a]?.Clip is { Active: true } cl
                    && cl.Epoch == _clipEpoch && _clipLast.IsCreated && offset + count <= _clipLast.Length)
                {
                    cl.Save(_clipLast, _clipFrom, _clipFlags, offset, count);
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
            _rosterRetarget.Clear();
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
            if (_mirroredFlags.IsCreated) _mirroredFlags.Dispose();
            if (_overridePoses.IsCreated) _overridePoses.Dispose();
            if (_retargetBones.IsCreated) _retargetBones.Dispose();
            if (_retargetTasks.IsCreated) _retargetTasks.Dispose();
            if (_retargetElemBuf0.IsCreated) _retargetElemBuf0.Dispose();
            if (_retargetElemBuf1.IsCreated) _retargetElemBuf1.Dispose();
            if (_retargetDecodeTasks.IsCreated) _retargetDecodeTasks.Dispose();
            if (_retargetRawMatrices.IsCreated) _retargetRawMatrices.Dispose();
            if (_retargetHasElement.IsCreated) _retargetHasElement.Dispose();
            if (_retargetRot.IsCreated) _retargetRot.Dispose();
            if (_retargetPos.IsCreated) _retargetPos.Dispose();
            if (_retargetScale.IsCreated) _retargetScale.Dispose();
            if (_retargetTransSnap.IsCreated) _retargetTransSnap.Dispose();
            if (_clipTasks.IsCreated) _clipTasks.Dispose();
            if (_clipTrack.IsCreated) _clipTrack.Dispose();
            if (_clipGlobal.IsCreated) _clipGlobal.Dispose();
            if (_clipLast.IsCreated) _clipLast.Dispose();
            if (_clipFrom.IsCreated) _clipFrom.Dispose();
            if (_clipEmpty.IsCreated) _clipEmpty.Dispose();
            if (_clipFlags.IsCreated) _clipFlags.Dispose();
        }
    }
}
