// FFXU (lane B168, anim-retarget): the rig a retargeted character is posed by (spec 2026-12-07 §4.2, §4.4, §8).
// The method is gd-ffx R6's (upstream/gd-ffx/godot/src/Characters/Retargeter.cs, MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// One shown bone as <see cref="RetargetJob"/> poses it, in the driver's bone order (parents first). Spaces: "skel" is
    /// the shown instance root's own space (the bones hang under it); "C" is the character's space, the node root the
    /// classic model is placed under (<c>StateView3D.GameBone</c> without <c>GameRoot</c>).
    /// </summary>
    internal struct RetargetBone
    {
        /// <summary>Parent bone within the character (-1: under the instance root).</summary>
        public int Parent;
        /// <summary>The game element's slot in the character's element list (-1: unmapped, keeps its rest).</summary>
        public int Slot;
        /// <summary>The element slot of the mapped bone this one aims at (-1: none).</summary>
        public int AimSlot;
        /// <summary>The aimed bone's rest position in this bone's rest frame (skel units).</summary>
        public float3 AimLocal;
        /// <summary>The rest offset O = R(G_e,rest)⁻¹ · K·R(bone,rest), both in C.</summary>
        public quaternion Offset;
        /// <summary>The bone's rest pose under its parent.</summary>
        public float3 RestPosition;
        public quaternion RestRotation;
        public float3 RestScale;
        /// <summary>1: placed on the game's joint (the Hips; every bone of an identity rig), else at its rest offset.</summary>
        public byte PositionFromGame;
        /// <summary>The game joint (C, less the alignment's offset) to skel: the leg ratio on the Hips, 1/scale otherwise.</summary>
        public float PositionScale;
        /// <summary>1: the bone takes the element's scale (the identity rig), else unit scale.</summary>
        public byte ScaleFromGame;
    }

    /// <summary>The game's element in C for one update: a rotation and a position (the prototype's "B update").</summary>
    internal struct RetargetElement
    {
        public quaternion Rotation;
        public float3 Position;
        /// <summary>The element's own scale (sign carried for a reflection); the identity rig keeps it, others drop it.</summary>
        public float3 Scale;
        public byte Has;
        /// <summary>A zero matrix: the game hides the part (Position is still its place).</summary>
        public byte Hidden;
    }

    /// <summary>How a replacement's Hips are placed (spec §8: by leg length; height is kept for the comparison).</summary>
    internal enum HipsScaling { LegLength, Height }

    /// <summary>
    /// A shown skeleton's retarget, built once per attached instance and only for a replacement (or the identity check):
    /// per bone its <see cref="RetargetBone"/>, the game elements it reads, and the alignment K (skel → C). Classic builds
    /// none of this.
    /// </summary>
    internal sealed class RetargetRig
    {
        public readonly RetargetBone[] Bones;
        /// <summary>The game elements read, in slot order.</summary>
        public readonly int[] Elements;
        /// <summary>K: skel → C, a rotation, a uniform scale and an offset.</summary>
        public readonly quaternion AlignRotation;
        public readonly float AlignScale;
        public readonly float3 AlignOffset;
        public readonly int Mapped;
        /// <summary>Identity rigs (the check): every element-driven bone on its own element, placed on the game's joints.</summary>
        public readonly bool Identity;
        /// <summary>The shown bone index per mapped canonical name (empty for identity).</summary>
        public readonly Dictionary<string, int> ByName;
        /// <summary>The Hips' game-joint scale (skel per C unit), for the log.</summary>
        public float HipsScale => ByName.TryGetValue(CanonicalRig.Hips, out int h) ? Bones[h].PositionScale : 0f;

        private RetargetRig(RetargetBone[] bones, int[] elements, quaternion rotation, float scale, float3 offset, int mapped,
            bool identity, Dictionary<string, int> byName)
        {
            Bones = bones; Elements = elements; AlignRotation = rotation; AlignScale = scale; AlignOffset = offset;
            Mapped = mapped; Identity = identity; ByName = byName;
        }

        /// <summary>
        /// The identity rig over a classic driver (the game's own skeleton shown): each bone with an element takes the
        /// element's rotation and joint; the rest keep theirs. Null when the driver carries B90 retarget offsets.
        /// </summary>
        public static RetargetRig? IdentityOf(NativeBoneDesc[] descs, Quaternion alignRotation)
        {
            var bones = new RetargetBone[descs.Length];
            var elements = new List<int>();
            var slots = new Dictionary<int, int>();
            int mapped = 0;
            for (int i = 0; i < descs.Length; i++)
            {
                var d = descs[i];
                if (d.HasRetargetOffset != 0) return null;
                var rest = d.RestPose;
                bones[i] = new RetargetBone
                {
                    Parent = d.Parent, Slot = -1, AimSlot = -1, Offset = quaternion.identity,
                    RestPosition = rest.Position, RestRotation = rest.Rotation, RestScale = rest.Scale, PositionScale = 1f,
                };
                if (d.Element < 0) continue;
                if (!slots.TryGetValue(d.Element, out int slot)) { slot = elements.Count; elements.Add(d.Element); slots.Add(d.Element, slot); }
                bones[i].Slot = slot;
                bones[i].PositionFromGame = 1;
                bones[i].ScaleFromGame = 1;
                mapped++;
            }
            return new RetargetRig(bones, elements.ToArray(), alignRotation, 1f, float3.zero, mapped, true,
                new Dictionary<string, int>());
        }

        /// <summary>What each mapped canonical bone aims at, nearest first (the first one mapped on both sides and not at
        /// the same place in the game's rest wins: the party's Chest and Neck share a joint).</summary>
        private static readonly (string Bone, string[] Aims)[] AimOrder =
        {
            (CanonicalRig.Hips, new[] { CanonicalRig.Spine, CanonicalRig.Chest, CanonicalRig.Neck }),
            (CanonicalRig.Spine, new[] { CanonicalRig.Chest, CanonicalRig.UpperChest, CanonicalRig.Neck, CanonicalRig.Head }),
            (CanonicalRig.Chest, new[] { CanonicalRig.UpperChest, CanonicalRig.Neck, CanonicalRig.Head }),
            (CanonicalRig.UpperChest, new[] { CanonicalRig.Neck, CanonicalRig.Head }),
            (CanonicalRig.Neck, new[] { CanonicalRig.Head }),
            (CanonicalRig.LeftShoulder, new[] { CanonicalRig.LeftUpperArm }),
            (CanonicalRig.LeftUpperArm, new[] { CanonicalRig.LeftLowerArm }),
            (CanonicalRig.LeftLowerArm, new[] { CanonicalRig.LeftHand }),
            (CanonicalRig.RightShoulder, new[] { CanonicalRig.RightUpperArm }),
            (CanonicalRig.RightUpperArm, new[] { CanonicalRig.RightLowerArm }),
            (CanonicalRig.RightLowerArm, new[] { CanonicalRig.RightHand }),
            (CanonicalRig.LeftUpperLeg, new[] { CanonicalRig.LeftLowerLeg }),
            (CanonicalRig.LeftLowerLeg, new[] { CanonicalRig.LeftFoot }),
            (CanonicalRig.LeftFoot, new[] { CanonicalRig.LeftToes }),
            (CanonicalRig.RightUpperLeg, new[] { CanonicalRig.RightLowerLeg }),
            (CanonicalRig.RightLowerLeg, new[] { CanonicalRig.RightFoot }),
            (CanonicalRig.RightFoot, new[] { CanonicalRig.RightToes }),
        };

        /// <summary>
        /// A replacement's rig: <paramref name="shownNames"/> gives each shown bone's canonical name (null: none) in the
        /// driver's order, <paramref name="descs"/> its rest. The game side is <paramref name="game"/>'s bones (their
        /// rests in C by <see cref="RigMap.UnityRotation"/>). K is the shown instance root's place under the node root.
        /// </summary>
        public static RetargetRig Build(RigMap game, IReadOnlyList<string?> shownNames, NativeBoneDesc[] descs,
            Quaternion alignRotation, float alignScale, Vector3 alignOffset, HipsScaling hips = HipsScaling.LegLength)
        {
            int n = descs.Length;
            var bones = new RetargetBone[n];
            // rest globals in skel
            var gRot = new quaternion[n];
            var gPos = new float3[n];
            for (int i = 0; i < n; i++)
            {
                var d = descs[i];
                var rest = d.RestPose;
                quaternion pr = d.Parent >= 0 ? gRot[d.Parent] : quaternion.identity;
                float3 pp = d.Parent >= 0 ? gPos[d.Parent] : float3.zero;
                gRot[i] = math.normalize(math.mul(pr, rest.Rotation));
                gPos[i] = pp + math.rotate(pr, rest.Position);
                bones[i] = new RetargetBone
                {
                    Parent = d.Parent, Slot = -1, AimSlot = -1, Offset = quaternion.identity,
                    RestPosition = rest.Position, RestRotation = rest.Rotation, RestScale = rest.Scale,
                    PositionScale = 1f / Mathf.Max(alignScale, 1e-6f),
                };
            }
            var byName = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < n && i < shownNames.Count; i++)
                if (shownNames[i] is { Length: > 0 } name && game.TryBone(name, out _) && !byName.ContainsKey(name))
                    byName.Add(name, i);

            quaternion rA = math.normalize((quaternion)alignRotation);
            var elements = new List<int>();
            var slots = new Dictionary<int, int>();
            int Slot(int element)
            {
                if (!slots.TryGetValue(element, out int s)) { s = elements.Count; elements.Add(element); slots.Add(element, s); }
                return s;
            }
            int mapped = 0;
            foreach (var kv in byName)
            {
                game.TryBone(kv.Key, out var gb);
                int b = kv.Value;
                quaternion restC = math.normalize((quaternion)RigMap.UnityRotation(gb.RestRotation));
                quaternion boneC = math.mul(rA, gRot[b]);
                bones[b].Slot = Slot(gb.Element);
                bones[b].Offset = math.normalize(math.mul(math.inverse(restC), boneC));
                mapped++;
            }
            // aims: the first canonical target mapped on both sides whose game rest is not on this bone's joint
            float eps = Mathf.Max(1e-3f, game.Height * 1e-3f);
            foreach (var (name, aims) in AimOrder)
            {
                if (!byName.TryGetValue(name, out int b) || !game.TryBone(name, out var gb)) continue;
                foreach (var aim in aims)
                {
                    if (!byName.TryGetValue(aim, out int a) || !game.TryBone(aim, out var ga)) continue;
                    if (Vector3.Distance(gb.RestPosition, ga.RestPosition) < eps) continue;
                    if (!IsAncestor(descs, b, a)) continue;
                    float3 local = math.rotate(math.inverse(gRot[b]), gPos[a] - gPos[b]);
                    if (math.lengthsq(local) < 1e-12f) continue;
                    bones[b].AimSlot = Slot(ga.Element);
                    bones[b].AimLocal = local;
                    break;
                }
            }
            // the Hips on the game's joint, scaled by leg length (spec §8) or by the alignment (height, for comparison)
            if (byName.TryGetValue(CanonicalRig.Hips, out int hipsBone) && game.TryBone(CanonicalRig.Hips, out var gh))
            {
                bones[hipsBone].PositionFromGame = 1;
                // Measured from the ankles, not the model roots: some game people stand on their root, others (most
                // NPCs) hang from it at the hips. The shown ankles land where the game's are, scaled about them.
                if (byName.TryGetValue(CanonicalRig.LeftFoot, out int sl) && byName.TryGetValue(CanonicalRig.RightFoot, out int sr)
                    && game.TryBone(CanonicalRig.LeftFoot, out var gfl) && game.TryBone(CanonicalRig.RightFoot, out var gfr))
                {
                    float3 gAnkle = ((float3)RigMap.UnityPosition(gfl.RestPosition) + (float3)RigMap.UnityPosition(gfr.RestPosition)) * 0.5f;
                    float3 gHips = RigMap.UnityPosition(gh.RestPosition);
                    float3 sAnkle = math.rotate(rA, (gPos[sl] + gPos[sr]) * 0.5f);
                    float3 sHips = math.rotate(rA, gPos[hipsBone]);
                    float ratio = 0f;
                    if (hips == HipsScaling.LegLength)
                    {
                        float gameLeg = gHips.y - gAnkle.y, shownLeg = sHips.y - sAnkle.y;
                        if (gameLeg > 1e-4f && shownLeg > 1e-6f) ratio = shownLeg / gameLeg;
                    }
                    else
                    {
                        float shownHeight = 0f;
                        for (int i = 0; i < n; i++) shownHeight = math.max(shownHeight, math.rotate(rA, gPos[i]).y);
                        if (game.Height > 1e-4f && shownHeight > 1e-6f) ratio = shownHeight / game.Height;
                    }
                    if (ratio > 0f)
                    {
                        bones[hipsBone].PositionScale = ratio;
                        // rotate(K⁻¹, game − offset)·ratio puts the game's ankle on the shown ankle
                        alignOffset = gAnkle - sAnkle / ratio;
                        return new RetargetRig(bones, elements.ToArray(), rA, alignScale, alignOffset, mapped, false, byName);
                    }
                }
                if (hips == HipsScaling.LegLength)
                {
                    // the game hips above the character's root (its floor), against the shown hips above the shown floor
                    // (the instance root), in skel: the feet keep the ground whatever the two models' proportions
                    float gameLeg = RigMap.UnityPosition(gh.RestPosition).y;
                    float shownLeg = math.rotate(rA, gPos[hipsBone]).y;
                    if (gameLeg > 1e-4f && shownLeg > 1e-6f) bones[hipsBone].PositionScale = shownLeg / gameLeg;
                }
                else
                {
                    // spec §8's risk, kept for the comparison: scaled by the two models' whole heights
                    float shownHeight = 0f;
                    for (int i = 0; i < n; i++) shownHeight = math.max(shownHeight, math.rotate(rA, gPos[i]).y);
                    if (game.Height > 1e-4f && shownHeight > 1e-6f)
                        bones[hipsBone].PositionScale = shownHeight / game.Height;
                }
            }
            return new RetargetRig(bones, elements.ToArray(), rA, alignScale, alignOffset, mapped, false, byName);
        }

        private static bool IsAncestor(NativeBoneDesc[] descs, int ancestor, int bone)
        {
            for (int p = descs[bone].Parent; p >= 0; p = descs[p].Parent)
                if (p == ancestor) return true;
            return false;
        }

        // ---- the per-update decode (the "B update") ----

        private static readonly quaternion HalfTurnZ = new quaternion(0f, 0f, 1f, 0f);
        // Matches UnityEngine.Matrix4x4.operator== (per column sqrMagnitude < 9.99999944e-11f), as the classic path tests it.
        private const float IdentityEpsSq = 9.99999944e-11f;

        /// <summary>
        /// The game's element <paramref name="element"/> of <paramref name="a"/> in C: K·RowMajor(G) taken apart into a
        /// rotation and a position. Not posed (Has 0) when outside the skeleton, the identity (unposed) or without size (a
        /// hidden part: a replacement shrinks nothing, spec §4.2).
        /// </summary>
        public static RetargetElement Decode(Actor a, int element)
        {
            if (element < 0 || element >= a.Bones.Count || a.Bones[element].Matrix is not { Length: >= 16 } m) return default;
            // StateView3D.RowMajor: Mirror * G * Mirror, columns
            float3 c0 = new float3(m[0], -m[1], -m[2]);
            float3 c1 = new float3(-m[4], m[5], m[6]);
            float3 c2 = new float3(-m[8], m[9], m[10]);
            float3 c3 = new float3(-m[12], m[13], m[14]);
            if (math.lengthsq(c0 - new float3(1, 0, 0)) < IdentityEpsSq && math.lengthsq(c1 - new float3(0, 1, 0)) < IdentityEpsSq
                && math.lengthsq(c2 - new float3(0, 0, 1)) < IdentityEpsSq && math.lengthsq(c3) < IdentityEpsSq
                && math.abs(m[15] - 1f) * math.abs(m[15] - 1f) < IdentityEpsSq)
                return default;
            if (!math.all(math.isfinite(c3))) return default;
            float det = math.dot(math.cross(c0, c1), c2);
            if (!math.isfinite(det) || math.abs(det) <= 1e-10f)
                return new RetargetElement { Rotation = HalfTurnZ, Position = math.rotate(HalfTurnZ, c3), Scale = new float3(1f), Has = 1, Hidden = 1 };
            float sign = det < 0f ? -1f : 1f;
            quaternion r = quaternion.LookRotationSafe(c2 * sign, c1 * sign);
            return new RetargetElement
            {
                Rotation = math.normalize(math.mul(HalfTurnZ, r)),
                Position = math.rotate(HalfTurnZ, c3),
                Scale = new float3(math.length(c0), math.length(c1), math.length(c2)) * sign,
                Has = 1,
            };
        }

        public void DecodeAll(Actor a, RetargetElement[] into)
        {
            for (int k = 0; k < Elements.Length; k++) into[k] = Decode(a, Elements[k]);
        }
    }

    /// <summary>
    /// A retargeted character's per-driver state (lives on its <c>BoneDriver</c>): the rig and the two updates' decoded
    /// elements, swapped rather than decoded again when the new update's past is the one decoded before (as lane B71).
    /// </summary>
    internal sealed class RetargetState
    {
        public readonly RetargetRig Rig;
        public RetargetElement[] Present, Past;
        public long Decoded = -1;
        public Actor? PresentOf;
        public bool PastValid;
        /// <summary>For the checks and the report: the last frame's blend (1: snapped).</summary>
        public float LastAlpha = 1f;
        public bool LastBlend;
        /// <summary>The live check's numbers (<c>--anim-report</c> only).</summary>
        public RetargetReport.Numbers? Report;
        /// <summary>The game model's rig map (a replacement's feet); null for identity.</summary>
        public RigMap? GameMap;

        public RetargetState(RetargetRig rig)
        {
            Rig = rig;
            Present = new RetargetElement[Math.Max(1, rig.Elements.Length)];
            Past = new RetargetElement[Present.Length];
        }

        // review: the shown bone each read game element drives (first wins), and the element an unmapped one rides
        private Dictionary<int, int>? _boneOfElement;
        private readonly Dictionary<int, int> _via = new Dictionary<int, int>();

        /// <summary>The shown bone the game's <paramref name="element"/> poses (-1: none).</summary>
        public int ShownBoneOf(int element)
        {
            if (_boneOfElement == null)
            {
                _boneOfElement = new Dictionary<int, int>();
                for (int b = 0; b < Rig.Bones.Length; b++)
                {
                    int slot = Rig.Bones[b].Slot;
                    if (slot >= 0 && slot < Rig.Elements.Length && !_boneOfElement.ContainsKey(Rig.Elements[slot]))
                        _boneOfElement.Add(Rig.Elements[slot], b);
                }
            }
            return _boneOfElement.TryGetValue(element, out int i) ? i : -1;
        }

        /// <summary>
        /// The shown frame (world, unit scale) of the game's <paramref name="element"/> on a retargeted model, so a prop
        /// gripped in the game element's frame hangs from the shown limb (spec §4.5, B166's sockets): a mapped element is
        /// its shown bone turned back by the rest offset (<c>R_shown · O⁻¹ = R(G_e)</c> before the aim swing); an unmapped
        /// one (an attach point) rides the mapped element nearest it in the game's pose, picked once, carried by their
        /// relation this update. The game's elements are read as drawn (<c>StateView3D.GameBonePose</c>).
        /// </summary>
        public bool ElementFrame(int element, StateView3D.BoneDriver shown, Actor a, Actor? previous, float alpha, out Matrix4x4 frame)
        {
            if (MappedFrame(element, shown, out frame)) return true;
            if (!StateView3D.GameBonePose(a, previous, alpha, element, out var at, out var turn)) return false;
            if (!_via.TryGetValue(element, out int via))
            {
                via = -1;
                float least = float.MaxValue;
                for (int k = 0; k < Rig.Elements.Length; k++)
                {
                    int e = Rig.Elements[k];
                    if (e == element || ShownBoneOf(e) < 0 || !StateView3D.GameBonePose(a, previous, alpha, e, out var p, out _)) continue;
                    float d = (p - at).sqrMagnitude;
                    if (d < least) { least = d; via = e; }
                }
                if (via < 0) return false;
                _via[element] = via;
            }
            if (!MappedFrame(via, shown, out var viaShown)
                || !StateView3D.GameBonePose(a, previous, alpha, via, out var viaAt, out var viaTurn)) return false;
            frame = viaShown * (Matrix4x4.TRS(viaAt, viaTurn, Vector3.one).inverse * Matrix4x4.TRS(at, turn, Vector3.one));
            return true;
        }

        private bool MappedFrame(int element, StateView3D.BoneDriver shown, out Matrix4x4 frame)
        {
            frame = Matrix4x4.identity;
            int b = ShownBoneOf(element);
            if (b < 0 || b >= shown.BoneCount || shown.BoneTransform(b) is not { } t) return false;
            var offset = (Quaternion)Rig.Bones[b].Offset;
            frame = Matrix4x4.TRS(t.position, t.rotation * Quaternion.Inverse(offset), Vector3.one);
            return true;
        }

        /// <summary>
        /// The two updates for this frame (main thread, on update frames only). <paramref name="blend"/> says whether the
        /// past is the character an update before (no cut, no warp, no motion change without the game's own blend).
        /// </summary>
        public void Update(Actor current, Actor? previous, long decoded, bool blend)
        {
            if (Decoded == decoded) return;
            bool reuse = blend && Decoded >= 0 && decoded == Decoded + 1 && ReferenceEquals(previous, PresentOf);
            Decoded = decoded;
            if (reuse) (Past, Present) = (Present, Past);
            Rig.DecodeAll(current, Present);
            if (blend && !reuse) Rig.DecodeAll(previous!, Past);
            PastValid = blend;
            PresentOf = current;
        }

        /// <summary>
        /// Whether a frame blends its two updates: the previous update must be this character's (the view gives null at a
        /// cut or a warp), and a motion change the game does not blend (no hokan) snaps, as a cut does.
        /// </summary>
        public static bool Blends(Actor current, Actor? previous) =>
            previous != null && previous.Bones.Count == current.Bones.Count
            && !(previous.Motion != current.Motion && current.MotionHokan == 0);
    }
}
