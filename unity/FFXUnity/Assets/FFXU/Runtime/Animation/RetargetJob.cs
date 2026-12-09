// FFXU (lane B168, anim-retarget): the per-frame retarget (spec 2026-12-07 §4.2, §4.4) as a Burst job over characters.
// The method is gd-ffx R6's (upstream/gd-ffx/godot/src/Characters/Retargeter.cs, MIT OR Apache-2.0).
#nullable enable
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace FFXU.Runtime.Animation
{
    /// <summary>One retargeted character this frame: its bones' slice of the batch and its elements' slice.</summary>
    internal struct RetargetTask
    {
        public int BoneStart;
        public int BoneCount;
        public int ElementStart;
        public int ElementCount;
        public float Alpha;
        public byte Blend;
        public byte ShrinkHidden;
        public quaternion AlignRotation;
        public float AlignScale;
        public float3 AlignOffset;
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
        [ReadOnly] public NativeArray<RetargetElement> Present;
        [ReadOnly] public NativeArray<RetargetElement> Past;
        [NativeDisableParallelForRestriction] public NativeArray<quaternion> GlobalRotation;
        [NativeDisableParallelForRestriction] public NativeArray<float3> GlobalPosition;
        [NativeDisableParallelForRestriction] public NativeArray<float3> GlobalScale;
        [NativeDisableParallelForRestriction] public NativeArray<NativePose> Output;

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
                if (b.Parent >= 0)
                {
                    int p = task.BoneStart + b.Parent;
                    pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                }
                quaternion rot;
                float3 pos, scale;
                if (b.Slot >= 0 && Element(task, b.Slot, out var e, out bool hidden) && (!hidden || task.ShrinkHidden != 0))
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
                        rot = math.mul(math.mul(kInv, e.Rotation), b.Offset);
                        if (b.AimSlot >= 0 && Element(task, b.AimSlot, out var aim, out bool aimHidden) && !aimHidden)
                        {
                            float3 want = math.rotate(kInv, aim.Position - e.Position);
                            float3 have = math.rotate(rot, b.AimLocal);
                            if (math.lengthsq(want) > 1e-12f && math.lengthsq(have) > 1e-12f)
                                rot = math.mul(Arc(math.normalize(have), math.normalize(want)), rot);
                        }
                        rot = math.normalize(rot);
                        pos = b.PositionFromGame != 0
                            ? math.rotate(kInv, e.Position - task.AlignOffset) * b.PositionScale
                            : pp + math.rotate(pr, b.RestPosition * ps);
                        scale = b.ScaleFromGame != 0 ? e.Scale : new float3(1f);
                    }
                }
                else
                {
                    rot = math.normalize(math.mul(pr, b.RestRotation));
                    pos = pp + math.rotate(pr, b.RestPosition * ps);
                    scale = ps * b.RestScale;
                }
                GlobalRotation[bi] = rot; GlobalPosition[bi] = pos; GlobalScale[bi] = scale;

                quaternion prInv = math.inverse(pr);
                Output[bi] = new NativePose
                {
                    Rotation = math.normalize(math.mul(prInv, rot)),
                    Position = math.rotate(prInv, pos - pp) / ps,
                    Scale = scale / ps,
                    Solid = 1,
                };
            }
        }

        /// <summary>The element in <paramref name="slot"/> at the drawn moment: the two updates blended at Alpha when both
        /// have it, else the newest.</summary>
        private bool Element(in RetargetTask task, int slot, out RetargetElement e, out bool hidden)
        {
            e = Present[task.ElementStart + slot];
            hidden = e.Hidden != 0;
            if (e.Has == 0) return false;
            if (task.Blend != 0 && !hidden)
            {
                var past = Past[task.ElementStart + slot];
                if (past.Has != 0 && past.Hidden == 0) e = Blend(past, e, task.Alpha);
            }
            return true;
        }

        /// <summary>Spec §4.4: rotation nlerp (the shorter way), position lerp.</summary>
        public static RetargetElement Blend(RetargetElement a, RetargetElement b, float t)
        {
            t = math.saturate(t);
            float4 qa = a.Rotation.value, qb = b.Rotation.value;
            if (math.dot(qa, qb) < 0f) qb = -qb;
            return new RetargetElement
            {
                Rotation = math.normalize(new quaternion(math.lerp(qa, qb, t))),
                Position = math.lerp(a.Position, b.Position, t),
                Scale = math.lerp(a.Scale, b.Scale, t),
                Has = 1,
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
    }
}
