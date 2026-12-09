// FFXU (lane B168, anim-retarget): live numbers for the retarget's checks (spec 2026-12-07 §7, §8). Pure C#.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// <c>--anim-report</c>: every second, a log line per retargeted character with
    /// <list type="bullet">
    /// <item>identity rigs: the largest angle and distance between a drawn bone and the game's element in the
    /// character's space (spec §7: under 0.05°);</item>
    /// <item>replacements: the foot slide (spec §8), the drawn foot's travel along the ground while the game's foot is
    /// planted, per planted second and against the drawn character's height.</item>
    /// </list>
    /// Off: nothing is measured.
    /// </summary>
    internal static class RetargetReport
    {
        public static bool On => _on ??= GameSettings.Flag("anim-report") || GameSettings.Arg("anim-report") != null;
        private static bool? _on;
        internal static void SetForTest(bool? on) => _on = on;

        /// <summary>A game foot moving slower than this (game units a second, along the ground) is planted.</summary>
        public const float PlantedSpeed = 2.5f;

        /// <summary>One foot's running numbers.</summary>
        internal struct Foot
        {
            public Vector3 LastGame, LastDrawn;
            public bool Seen;
            public double PlantedSeconds, Slide, GameTravel, DrawnTravel;

            /// <summary>Adds a frame: the game's foot and the drawn foot, both in the character's space.</summary>
            public void Add(Vector3 game, Vector3 drawn, float dt)
            {
                if (Seen && dt > 0f)
                {
                    var g = game - LastGame; g.y = 0;
                    var d = drawn - LastDrawn; d.y = 0;
                    GameTravel += g.magnitude; DrawnTravel += d.magnitude;
                    if (g.magnitude / dt < PlantedSpeed) { PlantedSeconds += dt; Slide += d.magnitude; }
                }
                LastGame = game; LastDrawn = drawn; Seen = true;
            }
        }

        /// <summary>The per-character numbers (on its <see cref="RetargetState"/>).</summary>
        internal sealed class Numbers
        {
            public Foot Left, Right;
            public float MaxAngle, MaxDistance, SumAngle, MaxSlerpDiff;
            public bool SlerpPeakLogged;
            public int Bones, Frames;
            public float NextLog;

            public void Clear() { Left = default; Right = default; MaxAngle = MaxDistance = SumAngle = MaxSlerpDiff = 0; SlerpPeakLogged = false; Bones = Frames = 0; }

            /// <summary>Slide per planted second, in game units (both feet).</summary>
            public double SlidePerSecond =>
                Left.PlantedSeconds + Right.PlantedSeconds > 0
                    ? (Left.Slide + Right.Slide) / (Left.PlantedSeconds + Right.PlantedSeconds) : 0;
        }

        /// <summary>The angle in degrees and distance between two poses.</summary>
        public static (float Angle, float Distance) Error(Matrix4x4 drawn, Matrix4x4 game)
        {
            var a = drawn.rotation; var b = game.rotation;
            return (Quaternion.Angle(a, b), Vector3.Distance(drawn.GetColumn(3), game.GetColumn(3)));
        }

        public static string Line(string model, bool identity, Numbers n, float height)
        {
            if (identity)
                return FormattableString.Invariant(
                    $"ffx retarget report: {model} identity frames={n.Frames} bones={n.Bones} max={n.MaxAngle:F4}deg mean={(n.Bones > 0 ? n.SumAngle / n.Bones : 0):F4}deg maxSlerp={n.MaxSlerpDiff:F4}deg maxDist={n.MaxDistance:F5}");
            double slide = n.SlidePerSecond;
            return FormattableString.Invariant(
                $"ffx retarget report: {model} standin frames={n.Frames} planted={n.Left.PlantedSeconds + n.Right.PlantedSeconds:F2}s slide={slide:F3}u/s ({(height > 0 ? slide / height * 100 : 0):F2}% height/s) gameTravel={n.Left.GameTravel + n.Right.GameTravel:F2} drawnTravel={n.Left.DrawnTravel + n.Right.DrawnTravel:F2}");
        }
    }

    /// <summary>
    /// Lane B169 (spec §4.4, §7): per-drawn-frame smoothness checker for retargeted characters, driven by
    /// <c>--selftest-game-frames</c> (zero cost when off). For every active retargeted character and mapped bone:
    /// <list type="bullet">
    /// <item>counts repeated poses while the game moved (and separately frames where <c>Alpha</c> stayed clamped at 1.0
    /// waiting for the next host update);</item>
    /// <item>counts backward steps within an update or backward update numbers;</item>
    /// <item>measures each frame's drawn bone step against the game's own motion over that interval and records the
    /// worst frame (and any jump exceeding the game's motion);</item>
    /// <item>counts cuts, blended motion changes (<c>MotionHokan &gt; 1</c>), and unblended motion snaps (<c>MotionHokan &lt;= 1</c>).</item>
    /// </list>
    /// </summary>
    internal sealed class RetargetSmoothness
    {
        private sealed class ActorTrack
        {
            public string Model = "";
            public int BoneCount;
            public long PrevDecoded = -1;
            public uint PrevUpdate;
            public uint PrevMotion;
            public float PrevAlpha;
            public bool PrevValid;
            public Vector3 PrevHips;
            public Vector3 UpdateStartHips, UpdateEndHips;
            public Quaternion[] PrevDrawn = Array.Empty<Quaternion>();
            public Quaternion[] PrevGame = Array.Empty<Quaternion>();
            public bool[] HasPrevBone = Array.Empty<bool>();
            public Vector3[] PrevAimDir = Array.Empty<Vector3>();
            public bool[] HasPrevAim = Array.Empty<bool>();
            public Quaternion[] UpdateStartRot = Array.Empty<Quaternion>();
            public Quaternion[] UpdateEndRot = Array.Empty<Quaternion>();
            public bool[] HasUpdateBounds = Array.Empty<bool>();
            public bool HasHipsBounds;
        }

        private readonly Dictionary<ushort, ActorTrack> _tracks = new Dictionary<ushort, ActorTrack>();

        public int ActorFrames { get; private set; }
        public int MovingFrames { get; private set; }
        public int RepeatFrames { get; private set; }
        public int AlphaClampedFrames { get; private set; }
        public int BackwardSteps { get; private set; }
        public int JumpFrames { get; private set; }
        public int Cuts { get; private set; }
        public int HokanBlends { get; private set; }
        public int UnblendedMotionSnaps { get; private set; }

        public float WorstExcessDeg { get; private set; }
        public float WorstDrawnDeg { get; private set; }
        public float WorstGameDeg { get; private set; }
        public int WorstFrame { get; private set; } = -1;
        public string WorstModel { get; private set; } = "";
        public string WorstBone { get; private set; } = "";

        public float MaxFrameStepDeg { get; private set; }
        public float MaxFrameGameDeg { get; private set; }
        public int MaxStepFrame { get; private set; } = -1;

        /// <summary>Records one active retargeted character on drawn frame <paramref name="frameIndex"/>.</summary>
        public void Record(ushort slot, string model, StateView3D.BoneDriver driver, Actor a, uint update, long decoded, bool cut, int frameIndex)
        {
            if (driver.Retarget is not { } st || !driver.RetargetActive) return;
            var rig = st.Rig;
            int n = rig.Bones.Length;
            if (n == 0) return;

            if (!_tracks.TryGetValue(slot, out var tr) || tr.Model != model || tr.BoneCount != n)
            {
                tr = new ActorTrack
                {
                    Model = model,
                    BoneCount = n,
                    PrevDrawn = new Quaternion[n],
                    PrevGame = new Quaternion[n],
                    HasPrevBone = new bool[n],
                    PrevAimDir = new Vector3[n],
                    HasPrevAim = new bool[n],
                    UpdateStartRot = new Quaternion[n],
                    UpdateEndRot = new Quaternion[n],
                    HasUpdateBounds = new bool[n],
                };
                _tracks[slot] = tr;
            }

            ActorFrames++;
            bool blended = st.LastBlend;
            float alpha = st.LastAlpha;
            bool newUpdate = !tr.PrevValid || tr.PrevDecoded != decoded;
            bool motionChanged = tr.PrevValid && !cut && tr.PrevDecoded != decoded && a.Motion != tr.PrevMotion;
            if (motionChanged)
            {
                if (blended) HokanBlends++;
                else UnblendedMotionSnaps++;
            }
            bool snapped = !tr.PrevValid || cut || !blended;
            if (tr.PrevValid && snapped && tr.PrevDecoded != decoded) Cuts++;
            if (tr.PrevValid && update < tr.PrevUpdate && !cut) BackwardSteps++;

            int hipsBone = rig.ByName.TryGetValue(CanonicalRig.Hips, out int hb) ? hb : -1;
            Vector3 curHips = Vector3.zero;
            bool hasCurHips = hipsBone >= 0 && driver.TryReadRetargetGlobal(hipsBone, out curHips, out _);

            if (newUpdate)
            {
                tr.HasHipsBounds = false;
                if (hipsBone >= 0 && rig.Bones[hipsBone].Slot >= 0
                    && driver.TryReadRetargetElement(rig.Bones[hipsBone].Slot, out var hp, out var hpast)
                    && hp.Has != 0 && hp.Hidden == 0 && hpast.Has != 0 && hpast.Hidden == 0 && blended)
                {
                    quaternion kInv = math.inverse(rig.AlignRotation);
                    float hs = rig.Bones[hipsBone].PositionScale;
                    tr.UpdateStartHips = (Vector3)(math.rotate(kInv, hpast.Position - rig.AlignOffset) * hs);
                    tr.UpdateEndHips = (Vector3)(math.rotate(kInv, hp.Position - rig.AlignOffset) * hs);
                    tr.HasHipsBounds = true;
                }
            }

            float frameMaxGameDeg = 0f;
            float frameMaxDrawnDeg = 0f;
            float frameWorstExcess = float.NegativeInfinity;
            float frameWorstDrawn = 0f;
            float frameWorstGame = 0f;
            int frameWorstBone = -1;
            bool frameBackward = false;

            quaternion kInvQ = math.inverse(rig.AlignRotation);

            for (int b = 0; b < n; b++)
            {
                var rb = rig.Bones[b];
                if (rb.Slot < 0) continue;
                if (!driver.TryReadRetargetGlobal(b, out _, out var drawnRot)
                    || !driver.TryReadRetargetElement(rb.Slot, out var curElem, out var pastElem)
                    || curElem.Has == 0 || curElem.Hidden != 0)
                {
                    tr.HasPrevBone[b] = false;
                    tr.HasPrevAim[b] = false;
                    continue;
                }

                bool blendThis = blended && alpha < 1f && pastElem.Has != 0 && pastElem.Hidden == 0;
                bool elemSnapped = false;
                var blendedElem = blendThis ? RetargetJob.Blend(pastElem, curElem, alpha, false, out elemSnapped) : curElem;
                Quaternion curGameRot = blendedElem.Rotation;

                bool hasAim = false;
                Vector3 curAimDir = Vector3.zero;
                RetargetElement aimCur = default, aimPast = default;
                bool hasAimPast = false;
                if (rb.AimSlot >= 0 && driver.TryReadRetargetElement(rb.AimSlot, out aimCur, out aimPast)
                    && aimCur.Has != 0 && aimCur.Hidden == 0)
                {
                    hasAimPast = aimPast.Has != 0 && aimPast.Hidden == 0;
                    bool aimWouldSnap = elemSnapped || (hasAimPast && PoseBlend.ShouldSnap(aimPast.Scale, aimCur.Scale, aimPast.Snap != 0, aimCur.Snap != 0));
                    float3 diff = float3.zero;
                    bool usedSlerpAim = false;
                    if (blendThis && hasAimPast && !aimWouldSnap)
                    {
                        float3 d0 = aimPast.Position - pastElem.Position;
                        float3 d1 = aimCur.Position - curElem.Position;
                        float l0 = math.lengthsq(d0), l1 = math.lengthsq(d1);
                        if (l0 > 1e-12f && l1 > 1e-12f)
                        {
                            float3 u0 = d0 * math.rsqrt(l0), u1 = d1 * math.rsqrt(l1);
                            if (math.dot(u0, u1) < 0.9f)
                            {
                                quaternion step = math.slerp(quaternion.identity, RetargetJob.Arc(u0, u1), math.saturate(alpha));
                                diff = math.rotate(kInvQ, math.rotate(step, u0));
                                usedSlerpAim = true;
                            }
                        }
                    }
                    if (!usedSlerpAim)
                    {
                        bool aimSnapped = false;
                        var aimElem = blendThis && hasAimPast ? RetargetJob.Blend(aimPast, aimCur, alpha, elemSnapped, out aimSnapped) : aimCur;
                        float3 basePos = blendThis && aimSnapped && !elemSnapped
                            ? (PoseBlend.PickFirst(alpha) ? pastElem.Position : curElem.Position)
                            : blendedElem.Position;
                        diff = math.rotate(kInvQ, aimElem.Position - basePos);
                    }
                    if (math.lengthsq(diff) > 1e-10f)
                    {
                        curAimDir = math.normalize(diff);
                        hasAim = true;
                    }
                }

                if (newUpdate)
                {
                    tr.HasUpdateBounds[b] = false;
                    if (blended && pastElem.Has != 0 && pastElem.Hidden == 0)
                    {
                        tr.UpdateStartRot[b] = ComputeBoneGlobal(rb, kInvQ, pastElem, hasAimPast, aimPast);
                        tr.UpdateEndRot[b] = ComputeBoneGlobal(rb, kInvQ, curElem, rb.AimSlot >= 0 && aimCur.Has != 0 && aimCur.Hidden == 0, aimCur);
                        tr.HasUpdateBounds[b] = true;
                    }
                }

                if (!snapped && tr.HasPrevBone[b])
                {
                    float rotDeg = ExactAngle(tr.PrevGame[b], curGameRot);
                    float aimDeg = hasAim && tr.HasPrevAim[b] ? Vector3.Angle(tr.PrevAimDir[b], curAimDir) : 0f;
                    float gameDeg = hasAim ? Mathf.Max(rotDeg, aimDeg) : rotDeg;
                    // For an aimed bone, simultaneous twist + aim swing can combine up to sqrt(rot^2 + aim^2)
                    float boundDeg = hasAim ? Mathf.Sqrt(rotDeg * rotDeg + aimDeg * aimDeg) : rotDeg;
                    float drawnDeg = ExactAngle(tr.PrevDrawn[b], drawnRot);
                    if (gameDeg > frameMaxGameDeg) frameMaxGameDeg = gameDeg;
                    if (drawnDeg > frameMaxDrawnDeg) frameMaxDrawnDeg = drawnDeg;

                    float excess = drawnDeg - boundDeg;
                    if (frameWorstBone < 0 || excess > frameWorstExcess)
                    {
                        frameWorstExcess = excess;
                        frameWorstDrawn = drawnDeg;
                        frameWorstGame = boundDeg;
                        frameWorstBone = b;
                    }

                    // Backward check within the same update when alpha advanced strictly forward
                    if (!newUpdate && alpha > tr.PrevAlpha + 1e-4f && tr.HasUpdateBounds[b])
                    {
                        float spanDeg = ExactAngle(tr.UpdateStartRot[b], tr.UpdateEndRot[b]);
                        if (spanDeg > 0.5f)
                        {
                            float prevRem = ExactAngle(tr.PrevDrawn[b], tr.UpdateEndRot[b]);
                            float curRem = ExactAngle(drawnRot, tr.UpdateEndRot[b]);
                            if (curRem > prevRem + 0.15f) frameBackward = true;
                        }
                    }
                }

                tr.PrevDrawn[b] = drawnRot;
                tr.PrevGame[b] = curGameRot;
                tr.HasPrevBone[b] = true;
                tr.PrevAimDir[b] = curAimDir;
                tr.HasPrevAim[b] = hasAim;
            }

            if (!snapped)
            {
                if (!newUpdate && alpha > tr.PrevAlpha + 1e-4f && hasCurHips && tr.HasHipsBounds)
                {
                    Vector3 span = tr.UpdateEndHips - tr.UpdateStartHips;
                    if (span.sqrMagnitude > 1e-6f && Vector3.Dot(curHips - tr.PrevHips, span) < -1e-4f)
                        frameBackward = true;
                }
                if (frameBackward) BackwardSteps++;

                if (!newUpdate && alpha >= 0.9999f && tr.PrevAlpha >= 0.9999f)
                {
                    AlphaClampedFrames++;
                }
                else if (frameMaxGameDeg > 0.05f)
                {
                    MovingFrames++;
                    if (frameMaxDrawnDeg < 1e-3f) RepeatFrames++;
                }

                // Jump check: drawn step must stay within the game's motion bound over that interval
                if (frameWorstBone >= 0 && frameWorstDrawn > frameWorstGame * 1.25f + 1.5f)
                    JumpFrames++;

                if (frameWorstBone >= 0 && (WorstFrame < 0 || frameWorstExcess > WorstExcessDeg))
                {
                    WorstExcessDeg = frameWorstExcess;
                    WorstDrawnDeg = frameWorstDrawn;
                    WorstGameDeg = frameWorstGame;
                    WorstFrame = frameIndex;
                    WorstModel = model;
                    WorstBone = driver.BoneTransform(frameWorstBone)?.name ?? $"bone{frameWorstBone}";
                }
                if (frameMaxDrawnDeg > MaxFrameStepDeg)
                {
                    MaxFrameStepDeg = frameMaxDrawnDeg;
                    MaxFrameGameDeg = frameMaxGameDeg;
                    MaxStepFrame = frameIndex;
                }
            }

            if (hasCurHips) tr.PrevHips = curHips;
            tr.PrevDecoded = decoded;
            tr.PrevUpdate = update;
            tr.PrevMotion = a.Motion;
            tr.PrevAlpha = alpha;
            tr.PrevValid = true;
        }

        private static Quaternion ComputeBoneGlobal(in RetargetBone rb, quaternion kInv, in RetargetElement e, bool hasAim, in RetargetElement aim)
        {
            quaternion rot = math.mul(math.mul(kInv, e.Rotation), rb.Offset);
            if (hasAim)
            {
                float3 want = math.rotate(kInv, aim.Position - e.Position);
                float3 have = math.rotate(rot, rb.AimLocal);
                if (math.lengthsq(want) > 1e-12f && math.lengthsq(have) > 1e-12f)
                    rot = math.mul(RetargetJob.Arc(math.normalize(have), math.normalize(want)), rot);
            }
            return math.normalize(rot);
        }

        /// <summary>Exact angular difference in degrees via 4*atan2 (never clamps angles below 0.16 deg to 0 as Unity's Quaternion.Angle does).</summary>
        internal static float ExactAngle(Quaternion a, Quaternion b)
        {
            double ax = a.x, ay = a.y, az = a.z, aw = a.w;
            double an = Math.Sqrt(ax * ax + ay * ay + az * az + aw * aw);
            if (an > 0) { ax /= an; ay /= an; az /= an; aw /= an; }
            double bx = b.x, by = b.y, bz = b.z, bw = b.w;
            double bn = Math.Sqrt(bx * bx + by * by + bz * bz + bw * bw);
            if (bn > 0) { bx /= bn; by /= bn; bz /= bn; bw /= bn; }
            if (ax * bx + ay * by + az * bz + aw * bw < 0) { bx = -bx; by = -by; bz = -bz; bw = -bw; }
            double dx = ax - bx, dy = ay - by, dz = az - bz, dw = aw - bw;
            double sx = ax + bx, sy = ay + by, sz = az + bz, sw = aw + bw;
            return (float)(4.0 * Math.Atan2(Math.Sqrt(dx * dx + dy * dy + dz * dz + dw * dw), Math.Sqrt(sx * sx + sy * sy + sz * sz + sw * sw)) * (180.0 / Math.PI));
        }

        public string Summary()
        {
            if (ActorFrames == 0) return "";
            return FormattableString.Invariant(
                $" retarget: actors={ActorFrames} moving={MovingFrames} repeats={RepeatFrames} alphaClamped={AlphaClampedFrames} backwards={BackwardSteps} jumps={JumpFrames} cuts={Cuts} hokanBlends={HokanBlends} unblendedSnaps={UnblendedMotionSnaps} worstExcess={WorstExcessDeg:F3}deg (drawn={WorstDrawnDeg:F2}deg game={WorstGameDeg:F2}deg at f={WorstFrame} {WorstModel}/{WorstBone}) maxStep={MaxFrameStepDeg:F2}deg (game={MaxFrameGameDeg:F2}deg at f={MaxStepFrame});");
        }
    }
}
