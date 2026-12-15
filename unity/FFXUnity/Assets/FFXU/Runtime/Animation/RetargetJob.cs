// FFXU (lanes B168 anim-retarget, B169 anim-drawn-moment): the per-update element decode and per-frame retarget
// (spec 2026-12-07 §4.2, §4.4) as Burst jobs over characters.
// The method is gd-ffx R6's (upstream/gd-ffx/godot/src/Characters/Retargeter.cs, MIT OR Apache-2.0).
#nullable enable
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace FFXU.Runtime.Animation
{
    /// <summary>Lane B169: one element-buffer decode for a retargeted character on an update frame.</summary>
    internal struct RetargetDecodeTask
    {
        public int ElementStart;
        public int ElementCount;
        public int RawStart;
        public byte WriteToBuf1;
    }

    /// <summary>
    /// Lane B169: decodes each updated retargeted character's mapped game element matrices (row-major 4×4, y-down)
    /// into character-space rotation, position and scale in parallel under Burst, writing into the pose batch's
    /// persistent double-buffered element arrays (<see cref="Buf0"/> / <see cref="Buf1"/>). The main thread only
    /// copies the raw 16-float matrices on update frames (zero work on between-update frames).
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
    internal struct DecodeRetargetElementsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<RetargetDecodeTask> Tasks;
        [ReadOnly] public NativeArray<float> RawMatrices;
        [ReadOnly] public NativeArray<byte> HasElement;
        [NativeDisableParallelForRestriction] public NativeArray<RetargetElement> Buf0;
        [NativeDisableParallelForRestriction] public NativeArray<RetargetElement> Buf1;

        // Matches UnityEngine.Matrix4x4.operator== (per column sqrMagnitude < 9.99999944e-11f), as the classic path tests it.
        private const float IdentityEpsSq = 9.99999944e-11f;

        public void Execute(int index)
        {
            var task = Tasks[index];
            bool toBuf1 = task.WriteToBuf1 != 0;
            for (int k = 0; k < task.ElementCount; k++)
            {
                int rawIdx = task.RawStart + k;
                RetargetElement elem = default;
                if (HasElement[rawIdx] != 0)
                {
                    int r = rawIdx * 16;
                    elem = DecodeMatrix(
                        RawMatrices[r + 0], RawMatrices[r + 1], RawMatrices[r + 2],
                        RawMatrices[r + 4], RawMatrices[r + 5], RawMatrices[r + 6],
                        RawMatrices[r + 8], RawMatrices[r + 9], RawMatrices[r + 10],
                        RawMatrices[r + 12], RawMatrices[r + 13], RawMatrices[r + 14], RawMatrices[r + 15]);
                }
                int dst = task.ElementStart + k;
                if (toBuf1) Buf1[dst] = elem;
                else Buf0[dst] = elem;
            }
        }

        /// <summary>Decodes one game element's row-major 4×4 matrix into character space (the "B update").</summary>
        public static RetargetElement DecodeMatrix(
            float m0, float m1, float m2,
            float m4, float m5, float m6,
            float m8, float m9, float m10,
            float m12, float m13, float m14, float m15)
        {
            // StateView3D.RowMajor: Mirror * G * Mirror, columns
            float3 c0 = new float3(m0, -m1, -m2);
            float3 c1 = new float3(-m4, m5, m6);
            float3 c2 = new float3(-m8, m9, m10);
            float3 c3 = new float3(-m12, m13, m14);
            if (math.lengthsq(c0 - new float3(1f, 0f, 0f)) < IdentityEpsSq
                && math.lengthsq(c1 - new float3(0f, 1f, 0f)) < IdentityEpsSq
                && math.lengthsq(c2 - new float3(0f, 0f, 1f)) < IdentityEpsSq
                && math.lengthsq(c3) < IdentityEpsSq
                && (m15 - 1f) * (m15 - 1f) < IdentityEpsSq)
                return default;
            if (!math.all(math.isfinite(c3))) return default;
            quaternion halfTurnZ = new quaternion(0f, 0f, 1f, 0f);
            float det = math.dot(math.cross(c0, c1), c2);
            if (PoseBlend.IsCollapsed(c0, c1, c2, det))
                return new RetargetElement
                {
                    Rotation = halfTurnZ,
                    Position = math.rotate(halfTurnZ, c3),
                    Scale = new float3(StateView3D.BoneDriver.HiddenScale),
                    Has = 1,
                    Hidden = 1,
                    Snap = 1,
                };
            float sign = det < 0f ? -1f : 1f;
            quaternion r = quaternion.LookRotationSafe(c2 * sign, c1 * sign);
            return new RetargetElement
            {
                Rotation = math.normalize(math.mul(halfTurnZ, r)),
                Position = math.rotate(halfTurnZ, c3),
                Scale = new float3(math.length(c0), math.length(c1), math.length(c2)) * sign,
                Has = 1,
                Hidden = 0,
                Snap = PoseBlend.NeedsSnapDet(det) ? (byte)1 : (byte)0,
            };
        }
    }

    /// <summary>One retargeted character this frame: its bones' slice of the batch and its elements' slice.</summary>
    internal struct RetargetTask
    {
        public int BoneStart;
        public int BoneCount;
        public int ElementStart;
        public int ElementCount;
        public float Alpha;
        public byte PresentInBuf1;
        public byte Blend;
        public byte ShrinkHidden;
        public byte HasFollowers;
        public quaternion AlignRotation;
        public float AlignScale;
        public float3 AlignOffset;
        /// <summary>Lane B173: non-direct BodyOverride slice into OverridePoses (-1: none) and blend weight.</summary>
        public int OverrideOffset;
        public float OverrideWeight;
    }

    /// <summary>
    /// Per character, parents first: the game's element globals blended at the drawn moment (rotation nlerp, position
    /// lerp), then each shown bone posed from them. A mapped bone turns to <c>K⁻¹ R(G_e) O</c>, swung so the mapped bone it
    /// aims at points where the game has that bone's element; it sits at its rest offset under its parent, or on the
    /// game's joint (the Hips, scaled by the legs). An unmapped bone keeps its rest under its parent. The locals go into
    /// the batch's present buffer, which <c>ApplyBonesJob</c> writes to the transforms (change-only) as for every bone.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
    internal struct RetargetJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<RetargetTask> Tasks;
        [ReadOnly] public NativeArray<RetargetBone> Bones;
        [ReadOnly] public NativeArray<RetargetElement> Buf0;
        [ReadOnly] public NativeArray<RetargetElement> Buf1;
        [ReadOnly] public NativeArray<NativePose> OverridePoses;
        [NativeDisableParallelForRestriction] public NativeArray<quaternion> GlobalRotation;
        [NativeDisableParallelForRestriction] public NativeArray<float3> GlobalPosition;
        [NativeDisableParallelForRestriction] public NativeArray<float3> GlobalScale;
        [NativeDisableParallelForRestriction] public NativeArray<NativePose> Output;
        /// <summary>
        /// Lane B203 (review): per batch bone, 1 when it or an ancestor crossed a collapse or a hand flip this frame, so
        /// its descendants snap in lockstep while solid children of a permanently hidden bone still blend. Each task
        /// writes only its own bones' slice, for any skeleton size (a fixed 256-bit register set made every bone past
        /// 256 under a hidden or tiny parent step at the update rate).
        /// </summary>
        [NativeDisableParallelForRestriction] public NativeArray<byte> TransSnap;

        public void Execute(int index)
        {
            var task = Tasks[index];
            quaternion kInv = math.inverse(task.AlignRotation);
            for (int i = 0; i < task.BoneCount; i++)
            {
                int bi = task.BoneStart + i;
                var b = Bones[bi];
                quaternion pr = quaternion.identity;
                float3 pp = float3.zero, ps = new float3(1f);
                bool parentSnapOnly = false;
                bool parentTransSnap = false;
                if (b.Parent >= 0)
                {
                    int p = task.BoneStart + b.Parent;
                    pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                    parentSnapOnly = Output[p].Solid == NativePose.SnapOnly
                        || PoseBlend.NeedsSnapDet(ps.x * ps.y * ps.z);
                    parentTransSnap = TransSnap[p] != 0;
                }
                quaternion rot;
                float3 pos, scale;
                bool boneSnapOnly = parentSnapOnly;
                bool boneTransSnap = parentTransSnap;
                RetargetElement e = default;
                bool hidden = false, elemSnapped = false, elemSnapOnly = false, elemTransSnap = false;
                bool hasElem = b.Slot >= 0
                    && Element(task, b.Slot, parentTransSnap, out e, out hidden, out elemSnapped, out elemSnapOnly, out elemTransSnap);
                if (hasElem)
                {
                    boneSnapOnly |= elemSnapOnly;
                    boneTransSnap |= elemTransSnap;
                }
                if (hasElem && (!hidden || task.ShrinkHidden != 0))
                {
                    if (hidden)
                    {
                        // the classic look of a part the game hides: a point at its place (the identity check only)
                        rot = quaternion.identity;
                        pos = math.rotate(kInv, e.Position - task.AlignOffset) * b.PositionScale;
                        scale = new float3(StateView3D.BoneDriver.HiddenScale);
                    }
                    else
                    {
                        float3 wantC = float3.zero;
                        bool hasAim = b.AimSlot >= 0
                            && AimDirection(task, b.Slot, b.AimSlot, e.Position, elemSnapped || parentTransSnap, out wantC);
                        SolveMappedBone(in b, in e, kInv, task.AlignOffset, pr, pp, ps, hasAim, wantC,
                            out rot, out pos, out scale);
                    }
                }
                else
                {
                    SolveUnmappedBone(in b, pr, pp, ps, out rot, out pos, out scale);
                }
                GlobalRotation[bi] = rot; GlobalPosition[bi] = pos; GlobalScale[bi] = scale;
                TransSnap[bi] = boneTransSnap ? (byte)1 : (byte)0;

                ToLocalPose(pr, pp, ps, rot, pos, scale, out float3 lp, out quaternion lr, out float3 ls);
                Output[bi] = new NativePose
                {
                    Rotation = lr,
                    Position = lp,
                    Scale = ls,
                    Solid = boneSnapOnly ? NativePose.SnapOnly : (byte)1,
                };
            }

            if (task.HasFollowers != 0)
            {
                for (int i = 0; i < task.BoneCount; i++)
                {
                    int bi = task.BoneStart + i;
                    var b = Bones[bi];
                    if (b.FollowBone >= 0)
                    {
                        int fi = task.BoneStart + b.FollowBone;
                        SolveFollowerBone(in b, GlobalRotation[fi], GlobalPosition[fi], GlobalScale[fi],
                            out quaternion rot, out float3 pos, out float3 scale);
                        GlobalRotation[bi] = rot; GlobalPosition[bi] = pos; GlobalScale[bi] = scale;

                        quaternion pr = quaternion.identity;
                        float3 pp = float3.zero, ps = new float3(1f);
                        bool snap = Output[fi].Solid == NativePose.SnapOnly;
                        if (b.Parent >= 0)
                        {
                            int p = task.BoneStart + b.Parent;
                            pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                            snap |= Output[p].Solid == NativePose.SnapOnly || PoseBlend.NeedsSnapDet(ps.x * ps.y * ps.z);
                        }
                        ToLocalPose(pr, pp, ps, rot, pos, scale, out float3 lp, out quaternion lr, out float3 ls);
                        Output[bi] = new NativePose
                        {
                            Rotation = lr,
                            Position = lp,
                            Scale = ls,
                            Solid = snap ? NativePose.SnapOnly : (byte)1,
                        };
                    }
                    else if (b.Slot < 0 && b.Parent >= 0)
                    {
                        int p = task.BoneStart + b.Parent;
                        SolveUnmappedBone(in b, GlobalRotation[p], GlobalPosition[p], GlobalScale[p],
                            out quaternion rot, out float3 pos, out float3 scale);
                        GlobalRotation[bi] = rot;
                        GlobalPosition[bi] = pos;
                        GlobalScale[bi] = scale;
                        if (Output[p].Solid == NativePose.SnapOnly)
                        {
                            var childOut = Output[bi];
                            childOut.Solid = NativePose.SnapOnly;
                            Output[bi] = childOut;
                        }
                    }
                }
            }

            // Lane B173: when a non-direct BodyOverride (e.g. ragdoll return) is active, update job globals to the
            // blended post-override pose so socket reads match the drawn transforms, while Output keeps the pure game pose.
            if (task.OverrideOffset >= 0 && task.OverrideWeight > 0f)
            {
                for (int i = 0; i < task.BoneCount; i++)
                {
                    int bi = task.BoneStart + i;
                    var b = Bones[bi];
                    NativePose blended = NativePose.Interpolate(Output[bi], OverridePoses[task.OverrideOffset + i], task.OverrideWeight);
                    quaternion pr = quaternion.identity;
                    float3 pp = float3.zero, ps = new float3(1f);
                    if (b.Parent >= 0)
                    {
                        int p = task.BoneStart + b.Parent;
                        pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                    }
                    GlobalRotation[bi] = math.normalize(math.mul(pr, blended.Rotation));
                    GlobalPosition[bi] = pp + math.rotate(pr, blended.Position * ps);
                    GlobalScale[bi] = ps * blended.Scale;
                }
            }
        }

        /// <summary>The element in <paramref name="slot"/> at the drawn moment: the two updates blended at Alpha when both
        /// have it and share a solid hand, else snapped to the nearer update (lane B203).</summary>
        private bool Element(in RetargetTask task, int slot, bool forceSnap, out RetargetElement e, out bool hidden,
            out bool snapped, out bool snapOnly, out bool transSnap)
        {
            int idx = task.ElementStart + slot;
            var present = task.PresentInBuf1 != 0 ? Buf1[idx] : Buf0[idx];
            if (present.Has == 0)
            {
                e = default; hidden = false; snapped = false; snapOnly = forceSnap; transSnap = forceSnap;
                return false;
            }
            if (task.Blend != 0)
            {
                var past = task.PresentInBuf1 != 0 ? Buf0[idx] : Buf1[idx];
                if (past.Has != 0)
                {
                    e = Blend(past, present, task.Alpha, forceSnap, out snapped);
                    hidden = e.Hidden != 0;
                    bool bothHidden = past.Hidden != 0 && present.Hidden != 0;
                    snapOnly = forceSnap || snapped || past.Hidden != 0 || past.Snap != 0 || present.Hidden != 0 || present.Snap != 0;
                    // True whenever the element snapped unless it was permanently hidden on both updates.
                    transSnap = forceSnap || (snapped && !bothHidden);
                    return true;
                }
            }
            e = present;
            hidden = present.Hidden != 0;
            snapped = false;
            snapOnly = forceSnap || present.Snap != 0 || hidden;
            transSnap = forceSnap;
            return true;
        }

        /// <summary>
        /// Lane B169 / B203: unit-or-scaled aim direction in character space from <paramref name="slot"/> to
        /// <paramref name="aimSlot"/> at the drawn moment. For normal steps (&lt; ~26°), uses the direct position
        /// difference <c>aim(Alpha) - e(Alpha)</c>. When a limb swings far in one update (e.g. ×4 folding 9 ticks),
        /// spherically interpolates the unit direction from <c>past</c> to <c>present</c> so the chord cannot collapse
        /// near zero and whip the limb mid-update. Never slerps across a snapped hand flip or collapse.
        /// </summary>
        private bool AimDirection(in RetargetTask task, int slot, int aimSlot, float3 blendedPos, bool forceSnap, out float3 dirC)
        {
            dirC = float3.zero;
            if (!Element(task, aimSlot, forceSnap, out var aim, out bool aimHidden, out bool aimSnapped, out _, out _) || aimHidden)
                return false;
            if (task.Blend != 0 && !forceSnap && !aimSnapped)
            {
                int eIdx = task.ElementStart + slot;
                int aIdx = task.ElementStart + aimSlot;
                var curE = task.PresentInBuf1 != 0 ? Buf1[eIdx] : Buf0[eIdx];
                var pastE = task.PresentInBuf1 != 0 ? Buf0[eIdx] : Buf1[eIdx];
                var curA = task.PresentInBuf1 != 0 ? Buf1[aIdx] : Buf0[aIdx];
                var pastA = task.PresentInBuf1 != 0 ? Buf0[aIdx] : Buf1[aIdx];
                if (curE.Has != 0 && curE.Hidden == 0 && pastE.Has != 0 && pastE.Hidden == 0
                    && curA.Has != 0 && curA.Hidden == 0 && pastA.Has != 0 && pastA.Hidden == 0
                    && !PoseBlend.ShouldSnap(pastE.Scale, curE.Scale, pastE.Snap != 0, curE.Snap != 0)
                    && !PoseBlend.ShouldSnap(pastA.Scale, curA.Scale, pastA.Snap != 0, curA.Snap != 0))
                {
                    float3 d0 = pastA.Position - pastE.Position;
                    float3 d1 = curA.Position - curE.Position;
                    float l0 = math.lengthsq(d0), l1 = math.lengthsq(d1);
                    if (l0 > 1e-12f && l1 > 1e-12f)
                    {
                        float3 u0 = d0 * math.rsqrt(l0);
                        float3 u1 = d1 * math.rsqrt(l1);
                        float dot = math.dot(u0, u1);
                        if (dot < 0.9f)
                        {
                            // Slerp unit direction u0 -> u1 at Alpha (constant angular velocity, no chord collapse)
                            float t = math.saturate(task.Alpha);
                            quaternion arc = Arc(u0, u1);
                            quaternion step = math.slerp(quaternion.identity, arc, t);
                            dirC = math.rotate(step, u0);
                            return true;
                        }
                    }
                }
            }
            if (task.Blend != 0 && aimSnapped && !forceSnap)
            {
                int eIdx = task.ElementStart + slot;
                var curE = task.PresentInBuf1 != 0 ? Buf1[eIdx] : Buf0[eIdx];
                var pastE = task.PresentInBuf1 != 0 ? Buf0[eIdx] : Buf1[eIdx];
                if (curE.Has != 0 && pastE.Has != 0)
                {
                    dirC = aim.Position - (PoseBlend.PickFirst(task.Alpha) ? pastE.Position : curE.Position);
                    return true;
                }
            }
            dirC = aim.Position - blendedPos;
            return true;
        }

        /// <summary>
        /// Spec §4.4 + lanes B169 / B203: delegates to <see cref="PoseBlend.BlendTRS"/>. Same-hand non-snap elements
        /// mix rotation (nlerp at |dot| &gt;= 0.95, slerp on larger turns) and lerp position and scale; opposite-hand
        /// or collapsed/snap-only elements snap as a whole to the nearer update (<c>t &lt; 0.5f ? a : b</c>).
        /// </summary>
        public static RetargetElement Blend(RetargetElement a, RetargetElement b, float t) =>
            Blend(a, b, t, forceSnap: false, out _);

        public static RetargetElement Blend(RetargetElement a, RetargetElement b, float t, bool forceSnap, out bool snapped)
        {
            if (a.Has == 0 || b.Has == 0) { snapped = false; return b; }
            bool snapA = forceSnap || a.Snap != 0 || a.Hidden != 0;
            bool snapB = forceSnap || b.Snap != 0 || b.Hidden != 0;
            PoseBlend.BlendTRS(
                a.Position, a.Rotation, a.Scale, snapA,
                b.Position, b.Rotation, b.Scale, snapB,
                t, out var pos, out var rot, out var scale, out snapped);
            if (snapped) return PoseBlend.PickFirst(t) ? a : b;
            return new RetargetElement
            {
                Rotation = rot,
                Position = pos,
                Scale = scale,
                Has = 1,
                Hidden = 0,
                Snap = 0,
            };
        }

        /// <summary>The shortest turn from unit <paramref name="from"/> to unit <paramref name="to"/> (gd-ffx's Arc).</summary>
        public static quaternion Arc(float3 from, float3 to)
        {
            float d = math.dot(from, to);
            if (d > 0.999999f) return quaternion.identity;
            if (d < -0.999999f)
            {
                float3 axis = math.cross(from, new float3(1f, 0f, 0f));
                if (math.lengthsq(axis) < 1e-6f) axis = math.cross(from, new float3(0f, 1f, 0f));
                return quaternion.AxisAngle(math.normalize(axis), math.PI);
            }
            float3 c = math.cross(from, to);
            return math.normalize(new quaternion(c.x, c.y, c.z, 1f + d));
        }

        /// <summary>
        /// Review B382: shared per-bone retargeting math used by both Burst <see cref="RetargetJob.Execute"/> and
        /// managed <see cref="RetargetClipPose.Evaluate"/> so live actors and offscreen clip stages can never drift.
        /// </summary>
        public static void SolveMappedBone(
            in RetargetBone b,
            in RetargetElement e,
            quaternion kInv,
            float3 alignOff,
            quaternion pr,
            float3 pp,
            float3 ps,
            bool hasAim,
            float3 aimWantC,
            out quaternion rot,
            out float3 pos,
            out float3 scale)
        {
            rot = math.mul(math.mul(kInv, e.Rotation), b.Offset);
            if (hasAim)
            {
                float3 want = math.rotate(kInv, aimWantC);
                float3 have = math.rotate(rot, b.AimLocal);
                if (math.lengthsq(want) > 1e-12f && math.lengthsq(have) > 1e-12f)
                    rot = math.mul(Arc(math.normalize(have), math.normalize(want)), rot);
            }
            rot = math.normalize(rot);
            pos = b.PositionFromGame != 0
                ? math.rotate(kInv, e.Position - alignOff) * b.PositionScale
                : pp + math.rotate(pr, b.RestPosition * ps);
            scale = b.ScaleFromGame != 0 ? e.Scale : new float3(1f);
        }

        public static void SolveUnmappedBone(
            in RetargetBone b,
            quaternion pr,
            float3 pp,
            float3 ps,
            out quaternion rot,
            out float3 pos,
            out float3 scale)
        {
            rot = math.normalize(math.mul(pr, b.RestRotation));
            pos = pp + math.rotate(pr, b.RestPosition * ps);
            scale = ps * b.RestScale;
        }

        public static void SolveFollowerBone(
            in RetargetBone b,
            quaternion fr,
            float3 fp,
            float3 fs,
            out quaternion rot,
            out float3 pos,
            out float3 scale)
        {
            rot = math.normalize(math.mul(fr, b.FollowRotOffset));
            pos = fp + math.rotate(fr, b.FollowPosOffset * fs);
            scale = fs * b.RestScale;
        }

        public static void ToLocalPose(
            quaternion pr,
            float3 pp,
            float3 ps,
            quaternion rot,
            float3 pos,
            float3 scale,
            out float3 lp,
            out quaternion lr,
            out float3 ls)
        {
            quaternion prInv = math.inverse(pr);
            float3 safePs = new float3(
                math.abs(ps.x) > 1e-6f ? ps.x : 1f,
                math.abs(ps.y) > 1e-6f ? ps.y : 1f,
                math.abs(ps.z) > 1e-6f ? ps.z : 1f);
            lp = math.rotate(prInv, pos - pp) / safePs;
            lr = math.normalize(math.mul(prInv, rot));
            ls = scale / safePs;
        }
    }
}
