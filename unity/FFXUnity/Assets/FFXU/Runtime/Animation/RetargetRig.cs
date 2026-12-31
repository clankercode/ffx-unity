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
        /// <summary>1: the bone takes the element's scale (the identity rig or matched c10x), else unit scale.</summary>
        public byte ScaleFromGame;
        /// <summary>Lane B172: the bone's rest rotation in skel (its parents' rests composed), for pack clips.</summary>
        public quaternion RestGlobal;
        /// <summary>Lane B176: for an unmapped helper bone with no mapped ancestor (and not cloth-driven), the nearest
        /// mapped bone index it follows rigidly (-1: normal hierarchy).</summary>
        public int FollowBone;
        /// <summary>Lane B176: rest position of this helper in <see cref="FollowBone"/>'s rest frame (skel units).</summary>
        public float3 FollowPosOffset;
        /// <summary>Lane B176: rest rotation of this helper in <see cref="FollowBone"/>'s rest frame (skel space).</summary>
        public quaternion FollowRotOffset;
    }

    /// <summary>The game's element in C for one update: a rotation and a position (the prototype's "B update").</summary>
    internal struct RetargetElement
    {
        public quaternion Rotation;
        public float3 Position;
        /// <summary>The element's own scale (sign carried for a reflection); the identity rig keeps it, others drop it.</summary>
        public float3 Scale;
        public byte Has;
        /// <summary>A zero or sheared-flat matrix: the game hides the part (Position is still its place).</summary>
        public byte Hidden;
        /// <summary>Lane B203: 1 when collapsed/hidden or |det| &lt;= PoseBlend.BlendMinDet; snaps with its children.</summary>
        public byte Snap;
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
        /// <summary>Whether a zero-matrix (hidden) game element shrinks its shown bone to <c>HiddenScale</c> (identity and matched c10x).</summary>
        public readonly bool ShrinkHidden;
        /// <summary>Lane B176: number of detached unmapped helper roots bound to follow their nearest mapped bone.</summary>
        public readonly int HelperFollowers;
        /// <summary>Whether any bone in this rig uses <see cref="RetargetBone.FollowBone"/>.</summary>
        public bool HasFollowers => HelperFollowers > 0;
        /// <summary>The shown bone index per mapped canonical name (empty for identity).</summary>
        public readonly Dictionary<string, int> ByName;
        /// <summary>Lane B172: skel → the canonical clip frame of pack clips (y up, facing +z, right +x: the stand-in's
        /// own space). Identity for the stand-in; a game model comes in y-down under an instance root turned half about
        /// z, so its bones' frame is the canonical one turned half about x.</summary>
        public readonly quaternion ClipAlign;
        /// <summary>The Hips' game-joint scale (skel per C unit), for the log.</summary>
        public float HipsScale => ByName.TryGetValue(CanonicalRig.Hips, out int h) ? Bones[h].PositionScale : 0f;

        private RetargetRig(RetargetBone[] bones, int[] elements, quaternion rotation, float scale, float3 offset, int mapped,
            bool identity, bool shrinkHidden, Dictionary<string, int> byName, int helperFollowers)
        {
            Bones = bones; Elements = elements; AlignRotation = rotation; AlignScale = scale; AlignOffset = offset;
            Mapped = mapped; Identity = identity; ShrinkHidden = shrinkHidden; ByName = byName; HelperFollowers = helperFollowers;
            // both shown spaces (skel, and the stand-in's) sit in C through their alignment: skel → C → the stand-in's
            ClipAlign = math.normalize(math.mul(math.inverse((quaternion)StandInHumanoid.Alignment), rotation));
        }

        /// <summary>
        /// The identity rig over a classic driver (the game's own skeleton shown): each bone with an element takes the
        /// element's rotation and joint; the rest keep theirs.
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
                var rest = d.RestPose;
                bones[i] = new RetargetBone
                {
                    Parent = d.Parent, Slot = -1, AimSlot = -1, Offset = quaternion.identity,
                    RestPosition = rest.Position, RestRotation = rest.Rotation, RestScale = rest.Scale, PositionScale = 1f,
                    RestGlobal = math.normalize(math.mul(d.Parent >= 0 ? bones[d.Parent].RestGlobal : quaternion.identity, rest.Rotation)),
                    FollowBone = -1, FollowRotOffset = quaternion.identity,
                };
                if (d.Element < 0) continue;
                if (!slots.TryGetValue(d.Element, out int slot)) { slot = elements.Count; elements.Add(d.Element); slots.Add(d.Element, slot); }
                bones[i].Slot = slot;
                bones[i].PositionFromGame = 1;
                bones[i].ScaleFromGame = 1;
                mapped++;
            }
            return new RetargetRig(bones, elements.ToArray(), alignRotation, 1f, float3.zero, mapped, true, true,
                new Dictionary<string, int>(), 0);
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

        private static bool IsFoot(string name) =>
            name == CanonicalRig.LeftFoot || name == CanonicalRig.RightFoot;

        /// <summary>
        /// Lane B481: a foot is aimed with the game's own rest ankle→toe line carried in the shown foot's rest frame, not
        /// the shown toe joint, so the aim is a no-op at the game's rest and only passes on how the game's toe line turns
        /// from there. A shoe keeps the pitch its mesh was made with: aiming the shown toe joint at the game's laid a
        /// heeled shoe (Yuna's wedding heels, FFX-2 boots: 19-20° steeper than c002's flat foot) flat on its heel and
        /// lifted its toe 0.3-0.5 units off the floor, or sank the heel. A same-shoed swap's two lines agree, so it is
        /// unchanged.
        /// </summary>
        private static float3 FootAimLocal(quaternion shownRest, quaternion rA, RigMap.Bone foot, RigMap.Bone toe)
        {
            float3 gameC = (float3)RigMap.UnityPosition(toe.RestPosition) - (float3)RigMap.UnityPosition(foot.RestPosition);
            // C (the node's space) → skel is K⁻¹; then into the shown foot's rest frame
            return math.rotate(math.inverse(shownRest), math.rotate(math.inverse(rA), gameC));
        }

        /// <summary>
        /// Review B382: shared canonical person rig builder used by both live <c>StateView3D.AttachX2Canonical</c> and
        /// offscreen <see cref="RetargetClipPose.TryCreate"/> so both paths map the exact same canonical bones and hips scaling.
        /// </summary>
        public static RetargetRig? TryBuildCanonical(
            RigMap? gameMap,
            RigMap? shownMap,
            NativeBoneDesc[] descs,
            Quaternion alignRotation,
            HipsScaling hips = HipsScaling.LegLength,
            RetargetFingers.Skeleton? gameSkeleton = null,
            RetargetFingers.Skeleton? shownSkeleton = null)
        {
            if (gameMap == null || shownMap == null || descs.Length == 0
                || gameMap.Kind != RigKind.Person || shownMap.Kind != RigKind.Person)
                return null;
            var shownNames = new string?[descs.Length];
            for (int i = 0; i < descs.Length; i++)
            {
                int elem = descs[i].Element;
                if (elem >= 0)
                {
                    string name = shownMap.BoneOn(elem);
                    if (name.Length > 0) shownNames[i] = name;
                }
            }
            // Lane B438: the fingers follow the game's fingers (both hands), not only the body
            (int, int)[]? hands = null;
            if (gameSkeleton != null && shownSkeleton != null
                && gameMap.TryBone(CanonicalRig.LeftHand, out var gl) && shownMap.TryBone(CanonicalRig.LeftHand, out var sl)
                && gameMap.TryBone(CanonicalRig.RightHand, out var gr) && shownMap.TryBone(CanonicalRig.RightHand, out var sr))
                hands = new[] { (gl.Element, sl.Element), (gr.Element, sr.Element) };
            var rig = Build(gameMap, shownNames, descs, alignRotation, 1f, Vector3.zero, hips, null,
                hands != null ? (gameSkeleton!, shownSkeleton!, hands) : null);
            return rig.Mapped > 0 ? rig : null;
        }

        /// <summary>
        /// A replacement's rig: <paramref name="shownNames"/> gives each shown bone's canonical name (null: none) in the
        /// driver's order, <paramref name="descs"/> its rest. The game side is <paramref name="game"/>'s bones (their
        /// rests in C by <see cref="RigMap.UnityRotation"/>). K is the shown instance root's place under the node root.
        /// </summary>
        public static RetargetRig Build(RigMap game, IReadOnlyList<string?> shownNames, NativeBoneDesc[] descs,
            Quaternion alignRotation, float alignScale, Vector3 alignOffset, HipsScaling hips = HipsScaling.LegLength,
            IReadOnlyList<(string ChainName, int[] BoneIndices)>? shownChains = null,
            (RetargetFingers.Skeleton Game, RetargetFingers.Skeleton Shown, (int Game, int Shown)[] Hands)? fingers = null)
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
                    PositionScale = 1f / Mathf.Max(alignScale, 1e-6f), RestGlobal = gRot[i],
                    FollowBone = -1, FollowRotOffset = quaternion.identity,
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
            // Lane B173: optional chain mapping (e.g. Tail, Hair.0, Cloth.0) when both the shown model and game map carry the chain.
            if (shownChains != null)
            {
                float chainEps = Mathf.Max(1e-3f, game.Height * 1e-3f);
                for (int c = 0; c < shownChains.Count; c++)
                {
                    var (chainName, indices) = shownChains[c];
                    if (!game.TryChain(chainName, out var gChain) || gChain.Elements.Length == 0
                        || gChain.RestRotations.Length != gChain.Elements.Length) continue;
                    int count = Math.Min(indices.Length, gChain.Elements.Length);
                    for (int k = 0; k < count; k++)
                    {
                        int b = indices[k];
                        if (b < 0 || b >= n || bones[b].Slot >= 0) continue;
                        quaternion restC = math.normalize((quaternion)RigMap.UnityRotation(gChain.RestRotations[k]));
                        quaternion boneC = math.mul(rA, gRot[b]);
                        bones[b].Slot = Slot(gChain.Elements[k]);
                        bones[b].Offset = math.normalize(math.mul(math.inverse(restC), boneC));
                        mapped++;
                        if (k + 1 < count && indices[k + 1] >= 0 && indices[k + 1] < n
                            && gChain.RestPositions.Length == gChain.Elements.Length
                            && Vector3.Distance(gChain.RestPositions[k], gChain.RestPositions[k + 1]) >= chainEps
                            && IsAncestor(descs, b, indices[k + 1]))
                        {
                            float3 local = math.rotate(math.inverse(gRot[b]), gPos[indices[k + 1]] - gPos[b]);
                            if (math.lengthsq(local) >= 1e-12f)
                            {
                                bones[b].AimSlot = Slot(gChain.Elements[k + 1]);
                                bones[b].AimLocal = local;
                            }
                        }
                    }
                }
            }
            if (fingers is { } f)
            {
                var boneOfElement = new Dictionary<int, int>(n);
                for (int i = 0; i < n; i++)
                    if (descs[i].Element >= 0 && !boneOfElement.ContainsKey(descs[i].Element)) boneOfElement.Add(descs[i].Element, i);
                mapped += RetargetFingers.Map(bones, gRot, boneOfElement, rA, f.Game, f.Shown, f.Hands, Slot);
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
                    float3 local = IsFoot(name)
                        ? FootAimLocal(gRot[b], rA, gb, ga)
                        : math.rotate(math.inverse(gRot[b]), gPos[a] - gPos[b]);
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
                bool anchoredFromAnkles = false;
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
                        // Lane B618: a shown model that hangs from its root (Jecht, Braska) driven by one that stands on
                        // its root: its own clips would lift that root, the leader's do not. Its soles go to the root.
                        if (Hangs(sHips.y, sAnkle.y) && !Hangs(gHips.y, gAnkle.y))
                        {
                            float sole = math.min(math.rotate(rA, gPos[sl]).y, math.rotate(rA, gPos[sr]).y);
                            if (byName.TryGetValue(CanonicalRig.LeftToes, out int tl)) sole = math.min(sole, math.rotate(rA, gPos[tl]).y);
                            if (byName.TryGetValue(CanonicalRig.RightToes, out int tr)) sole = math.min(sole, math.rotate(rA, gPos[tr]).y);
                            sAnkle.y -= sole;
                        }
                        // rotate(K⁻¹, game − offset)·ratio puts the game's ankle on the shown ankle
                        alignOffset = gAnkle - sAnkle / ratio;
                        anchoredFromAnkles = true;
                    }
                }
                if (!anchoredFromAnkles)
                {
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

                // Lane B316: split-pelvis rigs (Softimage/FFX/FFX-2) branch the lower pelvis (legs, shorts, skirts)
                // from a common COG node independently of Hips. Drive Pelvis from the game's Pelvis element with the
                // same ankle-anchored leg ratio so upper body and pelvis/legs stay locked across every motion
                // (low HP crouch, KO, jumps, attacks, victory, escape) while preserving independent pelvis rotation.
                float hipsRatio = bones[hipsBone].PositionScale;
                if (byName.TryGetValue(CanonicalRig.Pelvis, out int pelvisBone)
                    && pelvisBone != hipsBone && !IsAncestor(descs, hipsBone, pelvisBone))
                {
                    bones[pelvisBone].PositionFromGame = 1;
                    bones[pelvisBone].PositionScale = hipsRatio;
                }
                // Class-wide guard: if any primary body branch (legs or spine) on a split-pelvis shown rig still has
                // no PositionFromGame ancestor (e.g. a split-pelvis shown rig paired with a game map lacking Pelvis),
                // bind its COG-co-located sibling root to follow Hips so torso and legs can never detach.
                BindDetachedBodyBranches(bones, descs, byName, gPos, gRot, hipsBone, gh, rA, alignScale, hipsRatio, eps, ref mapped);
            }
            int followers = BindUnmappedHelpers(bones, gPos, gRot, null, null);
            return new RetargetRig(bones, elements.ToArray(), rA, alignScale, alignOffset, mapped, false, false, byName, followers);
        }

        /// <summary>
        /// Lane B176: builds a <see cref="RetargetRig"/> for a swapped high-detail <c>c10x</c> model from
        /// <see cref="Looks.ModelDetail.ModelRetarget"/>'s matches and its canonical <see cref="RigMap"/>, so <c>c10x</c>
        /// moves through the exact same <see cref="RetargetJob"/> / drawn-moment layer as every other replacement:
        /// exact and chain matches take the game's joint pose; jaw (head-local offset, dummy jaws released) and 40 finger
        /// phalanxes apply their rest-frame offsets while staying anchored at their anatomical rest positions under their
        /// parent; rolled eyeball rest overrides (<c>c104</c>) live in <see cref="NativeBoneDesc.RestPose"/>; and detached
        /// unmapped helpers (not cloth-driven) follow their nearest mapped bone.
        /// </summary>
        public static RetargetRig BuildFromMatch(
            NativeBoneDesc[] descs,
            int[] rawElements,
            Looks.ModelDetail.SkeletonRetargetMap match,
            RigMap? shownMap,
            Quaternion alignRotation,
            HashSet<int>? clothElements = null)
        {
            int n = descs.Length;
            var bones = new RetargetBone[n];
            var gRot = new quaternion[n];
            var gPos = new float3[n];
            var elements = new List<int>();
            var slots = new Dictionary<int, int>();
            int Slot(int element)
            {
                if (!slots.TryGetValue(element, out int s)) { s = elements.Count; elements.Add(element); slots.Add(element, s); }
                return s;
            }
            var elemToBone = new Dictionary<int, int>(n);
            int mapped = 0;
            for (int i = 0; i < n; i++)
            {
                var d = descs[i];
                var rest = d.RestPose;
                quaternion pr = d.Parent >= 0 ? gRot[d.Parent] : quaternion.identity;
                float3 pp = d.Parent >= 0 ? gPos[d.Parent] : float3.zero;
                gRot[i] = math.normalize(math.mul(pr, rest.Rotation));
                gPos[i] = pp + math.rotate(pr, rest.Position);
                int rawElem = i < rawElements.Length ? rawElements[i] : -1;
                if (rawElem >= 0 && !elemToBone.ContainsKey(rawElem)) elemToBone.Add(rawElem, i);

                var rb = new RetargetBone
                {
                    Parent = d.Parent, Slot = -1, AimSlot = -1, Offset = quaternion.identity,
                    RestPosition = rest.Position, RestRotation = rest.Rotation, RestScale = rest.Scale,
                    PositionScale = 1f, FollowBone = -1, FollowRotOffset = quaternion.identity, RestGlobal = gRot[i],
                };
                if (rawElem >= 0 && match.TryMap(rawElem, out int lowElem, out Matrix4x4 offsetMat, out bool hasOffset))
                {
                    rb.Slot = Slot(lowElem);
                    if (!hasOffset)
                    {
                        rb.PositionFromGame = 1;
                        rb.ScaleFromGame = 1;
                    }
                    else
                    {
                        rb.Offset = math.normalize((quaternion)offsetMat.rotation);
                        rb.PositionFromGame = 0;
                        rb.ScaleFromGame = 0;
                    }
                    mapped++;
                }
                bones[i] = rb;
            }

            var byName = new Dictionary<string, int>(StringComparer.Ordinal);
            if (shownMap != null)
            {
                foreach (var b in shownMap.Bones)
                    if (elemToBone.TryGetValue(b.Element, out int bi) && !byName.ContainsKey(b.Name))
                        byName.Add(b.Name, bi);
            }
            int followers = BindUnmappedHelpers(bones, gPos, gRot, rawElements, clothElements);
            quaternion rA = math.normalize((quaternion)alignRotation);
            return new RetargetRig(bones, elements.ToArray(), rA, 1f, float3.zero, mapped, false, true, byName, followers);
        }

        /// <summary>
        /// Lane B176 (follow-up 5): binds any detached unmapped helper root (a bone with no mapped ancestor, no mapped
        /// descendant, and not driven by cloth) to follow its nearest mapped bone rigidly in rest-pose distance. Unmapped
        /// bones that already hang under a mapped bone (facial rig under Head, fingers under Hand, ponytail under Head)
        /// already follow their mapped ancestor via their rest pose and are left untouched.
        /// </summary>
        internal static int BindUnmappedHelpers(
            RetargetBone[] bones,
            float3[] gPos,
            quaternion[] gRot,
            int[]? rawElements,
            HashSet<int>? clothElements)
        {
            int n = bones.Length;
            if (n == 0) return 0;
            var hasMappedAnc = new bool[n];
            var hasMappedDesc = new bool[n];
            var isCloth = new bool[n];
            for (int i = 0; i < n; i++)
            {
                int p = bones[i].Parent;
                bool mapped = bones[i].Slot >= 0;
                hasMappedAnc[i] = mapped || (p >= 0 && hasMappedAnc[p]);
                hasMappedDesc[i] = mapped;
                bool clothSelf = clothElements != null && rawElements != null && i < rawElements.Length
                    && clothElements.Contains(rawElements[i]);
                isCloth[i] = clothSelf || (p >= 0 && isCloth[p]);
            }
            for (int i = n - 1; i >= 0; i--)
            {
                if (hasMappedDesc[i] && bones[i].Parent >= 0)
                    hasMappedDesc[bones[i].Parent] = true;
            }

            var boundFollower = new bool[n];
            int followers = 0;
            for (int i = 0; i < n; i++)
            {
                int p = bones[i].Parent;
                if (p >= 0 && boundFollower[p]) { boundFollower[i] = true; continue; }
                if (bones[i].Slot >= 0 || hasMappedAnc[i] || hasMappedDesc[i] || isCloth[i]) continue;

                int best = -1;
                float bestDistSq = float.MaxValue;
                for (int m = 0; m < n; m++)
                {
                    if (bones[m].Slot < 0) continue;
                    float dSq = math.lengthsq(gPos[m] - gPos[i]);
                    if (dSq < bestDistSq) { bestDistSq = dSq; best = m; }
                }
                if (best < 0) continue;

                quaternion invM = math.inverse(gRot[best]);
                bones[i].FollowBone = best;
                bones[i].FollowPosOffset = math.rotate(invM, gPos[i] - gPos[best]);
                bones[i].FollowRotOffset = math.normalize(math.mul(invM, gRot[i]));
                boundFollower[i] = true;
                followers++;
            }
            return followers;
        }

        /// <summary>Whether a rest with these heights over its model root hangs from the root (nearer its hips than its ankles).</summary>
        private static bool Hangs(float hips, float ankles) => math.abs(hips) < math.abs(ankles);

        private static bool IsAncestor(NativeBoneDesc[] descs, int ancestor, int bone)
        {
            for (int p = descs[bone].Parent; p >= 0; p = descs[p].Parent)
                if (p == ancestor) return true;
            return false;
        }

        private static bool HasPositionRoot(NativeBoneDesc[] descs, RetargetBone[] bones, int bone)
        {
            for (int cur = bone; cur >= 0; cur = descs[cur].Parent)
                if (bones[cur].PositionFromGame != 0) return true;
            return false;
        }

        private static int LowestCommonAncestor(NativeBoneDesc[] descs, int a, int b)
        {
            for (int pa = a; pa >= 0; pa = descs[pa].Parent)
            {
                for (int pb = b; pb >= 0; pb = descs[pb].Parent)
                    if (pa == pb) return pa;
            }
            return -1;
        }

        private static readonly string[] PrimaryBodyBranches =
        {
            CanonicalRig.LeftUpperLeg,
            CanonicalRig.RightUpperLeg,
            CanonicalRig.Spine,
        };

        /// <summary>
        /// Lane B316: safety fallback for split-pelvis shown skeletons when the game map lacks a separate
        /// <see cref="CanonicalRig.Pelvis"/> bone. Any primary body branch (legs or spine) that does not descend from
        /// a <c>PositionFromGame</c> bone gets its COG-co-located sibling root bound to <c>Hips</c>.
        /// </summary>
        private static void BindDetachedBodyBranches(
            RetargetBone[] bones,
            NativeBoneDesc[] descs,
            Dictionary<string, int> byName,
            float3[] gPos,
            quaternion[] gRot,
            int hipsBone,
            RigMap.Bone gameHips,
            quaternion rA,
            float alignScale,
            float hipsRatio,
            float eps,
            ref int mapped)
        {
            int hipsSlot = bones[hipsBone].Slot;
            if (hipsSlot < 0) return;
            quaternion restHipsC = math.normalize((quaternion)RigMap.UnityRotation(gameHips.RestRotation));
            // Convert game-unit tolerance to shown-skeleton space (e.g. alignScale=10 for metre-scale glTF rigs).
            float invScale = 1f / math.max(alignScale, 1e-6f);
            float colocTol = math.max(eps * 10f * invScale, 0.05f * invScale);
            for (int k = 0; k < PrimaryBodyBranches.Length; k++)
            {
                if (!byName.TryGetValue(PrimaryBodyBranches[k], out int limb)) continue;
                if (HasPositionRoot(descs, bones, limb)) continue;
                int cog = LowestCommonAncestor(descs, hipsBone, limb);
                if (cog < 0) continue;
                // Walk strict ancestors on the path cog -> limb (highest first) so only a bone on this body branch
                // can be chosen — never an unrelated decoy sibling (weapon/cloth root) hanging off cog.
                int target = -1;
                for (int cur = descs[limb].Parent; cur >= 0 && cur != cog; cur = descs[cur].Parent)
                {
                    if (bones[cur].Slot < 0 && math.length(gPos[cur] - gPos[hipsBone]) <= colocTol)
                        target = cur;
                }
                if (target < 0 && bones[cog].Slot < 0 && math.length(gPos[cog] - gPos[hipsBone]) <= colocTol)
                {
                    target = cog;
                }
                if (target < 0) continue;
                quaternion boneC = math.mul(rA, gRot[target]);
                bones[target].Slot = hipsSlot;
                bones[target].Offset = math.normalize(math.mul(math.inverse(restHipsC), boneC));
                bones[target].PositionFromGame = 1;
                bones[target].PositionScale = hipsRatio;
                mapped++;
            }
        }

        // ---- the per-update decode (the "B update") ----

        /// <summary>
        /// The game's element <paramref name="element"/> of <paramref name="a"/> in C: K·RowMajor(G) taken apart into a
        /// rotation and a position. Not posed (Has 0) when outside the skeleton, the identity (unposed) or without size (a
        /// hidden part: a replacement shrinks nothing, spec §4.2). Delegates to <see cref="DecodeRetargetElementsJob.DecodeMatrix"/>
        /// so managed callers and the Burst job share one implementation.
        /// </summary>
        public static RetargetElement Decode(Actor a, int element)
        {
            if (element < 0 || element >= a.Bones.Count || a.Bones[element].Matrix is not { Length: >= 16 } m) return default;
            return DecodeRetargetElementsJob.DecodeMatrix(
                m[0], m[1], m[2],
                m[4], m[5], m[6],
                m[8], m[9], m[10],
                m[12], m[13], m[14], m[15]);
        }

        public void DecodeAll(Actor a, RetargetElement[] into)
        {
            for (int k = 0; k < Elements.Length; k++) into[k] = Decode(a, Elements[k]);
        }
    }

    /// <summary>
    /// A retargeted character's per-driver state (lives on its <c>BoneDriver</c>): the rig and the two updates' decoded
    /// elements, swapped rather than decoded again when the new update's past is the one decoded before (as lane B71).
    /// Lane B169: element decoding runs in Burst (<see cref="DecodeRetargetElementsJob"/>) into the pose batch's
    /// double-buffered native element arrays; <see cref="Present"/> and <see cref="Past"/> keep the saved snapshot across
    /// roster rebuilds.
    /// </summary>
    internal sealed class RetargetState
    {
        public readonly RetargetRig Rig;
        public RetargetElement[] Present, Past;
        public long Decoded = -1;
        public Actor? PresentOf;
        public bool PastValid;
        /// <summary>Lane B169: slice offset into the pose batch's element buffers, and which buffer holds Present.</summary>
        public int BatchElementOffset;
        public bool PresentInBuf1;
        /// <summary>For tests: whether the last update reused Present as Past instead of decoding Previous.</summary>
        public bool LastReusedPast;
        /// <summary>For the checks and the report: the last frame's blend (1: snapped).</summary>
        public float LastAlpha = 1f;
        public bool LastBlend;
        /// <summary>The live check's numbers (<c>--anim-report</c> only).</summary>
        public RetargetReport.Numbers? Report;
        /// <summary>The game model's rig map (a replacement's feet); null for identity.</summary>
        public RigMap? GameMap;
        /// <summary>Lane B172: the clip layer (pack clips by motion id), made when a registration first covers it.</summary>
        public ClipLayerState? Clip;

        public RetargetState(RetargetRig rig)
        {
            Rig = rig;
            Present = new RetargetElement[Math.Max(1, rig.Elements.Length)];
            Past = new RetargetElement[Present.Length];
        }

        /// <summary>Clears cached decode state (on pooling or toggling the retarget path off and on).</summary>
        public void ResetDecoded()
        {
            Decoded = -1;
            PresentOf = null;
            PastValid = false;
            LastReusedPast = false;
            LastBlend = false;
            LastAlpha = 1f;
            Clip?.Reset();
            _via.Clear();
        }

        // review (B168) + lane B169: shown bone per game element, and per-update cached attach-point relation
        private Dictionary<int, int>? _boneOfElement;
        private Dictionary<int, int>? _slotOfElement;

        private struct ViaCache
        {
            public int Via;
            public int ViaSlot;
            public long Decoded;
            public Actor? CurOf;
            public RetargetElement CurElem, PrevElem;
            public RetargetElement CurVia, PrevVia;
            public Vector3 CurRelPos, PrevRelPos;
            public Quaternion CurRelRot, PrevRelRot;
            public bool HasCur, HasPrev;
        }
        private readonly Dictionary<int, ViaCache> _via = new Dictionary<int, ViaCache>();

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

        /// <summary>The element slot in <see cref="RetargetRig.Elements"/> for game <paramref name="element"/> (-1: none).</summary>
        public int SlotOf(int element)
        {
            if (_slotOfElement == null)
            {
                _slotOfElement = new Dictionary<int, int>();
                for (int s = 0; s < Rig.Elements.Length; s++)
                    if (!_slotOfElement.ContainsKey(Rig.Elements[s])) _slotOfElement.Add(Rig.Elements[s], s);
            }
            return _slotOfElement.TryGetValue(element, out int slot) ? slot : -1;
        }

        /// <summary>
        /// Lane B169: the game's element <paramref name="element"/> in world space at the drawn moment, matching the
        /// retarget job's own blend (<see cref="RetargetJob.Blend"/>). Reads from the batch's decoded element buffers
        /// when the element is in <see cref="RetargetRig.Elements"/> or from the per-update attach cache, avoiding
        /// redundant matrix decodes on between-update frames.
        /// </summary>
        public bool GameElementWorldPose(int element, StateView3D.BoneDriver shown, Transform holderRoot,
            Actor a, Actor? previous, long decoded, float alpha, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            RetargetElement elem;
            int slot = SlotOf(element);
            bool batchFresh = Decoded == decoded && ReferenceEquals(PresentOf, a);
            if (batchFresh && slot >= 0 && shown.TryReadRetargetElement(slot, out var cur, out var past))
            {
                if (cur.Has == 0 || cur.Hidden != 0) return false;
                elem = previous != null && PastValid && alpha < 1f && past.Has != 0 && past.Hidden == 0
                    ? RetargetJob.Blend(past, cur, alpha) : cur;
            }
            else if (_via.TryGetValue(element, out var cached) && cached.Decoded == decoded && ReferenceEquals(cached.CurOf, a) && cached.HasCur)
            {
                elem = previous != null && cached.HasPrev && alpha < 1f && cached.PrevElem.Has != 0 && cached.PrevElem.Hidden == 0
                    ? RetargetJob.Blend(cached.PrevElem, cached.CurElem, alpha) : cached.CurElem;
            }
            else
            {
                var curDec = RetargetRig.Decode(a, element);
                if (curDec.Has == 0 || curDec.Hidden != 0) return false;
                if (previous != null && alpha < 1f)
                {
                    var prevDec = RetargetRig.Decode(previous, element);
                    if (prevDec.Has != 0 && prevDec.Hidden == 0) curDec = RetargetJob.Blend(prevDec, curDec, alpha);
                }
                elem = curDec;
            }
            position = holderRoot.TransformPoint(elem.Position);
            rotation = holderRoot.rotation * (Quaternion)elem.Rotation;
            return true;
        }

        /// <summary>
        /// The shown frame (world, unit scale) of the game's <paramref name="element"/> on a retargeted model, so a prop
        /// gripped in the game element's frame hangs from the shown limb (spec §4.5, B166's sockets): a mapped element is
        /// its shown bone read directly from the Burst job's output (<see cref="StateView3D.BoneDriver.TryReadRetargetGlobal"/>)
        /// turned back by the rest offset (<c>R_shown · O⁻¹ = R(G_e)</c> before the aim swing); an unmapped attach point
        /// rides the mapped element nearest it in the game's pose, with their character-space relation cached once per update.
        /// </summary>
        public bool ElementFrame(int element, StateView3D.BoneDriver shown, Actor a, Actor? previous, long decoded, float alpha,
            out Vector3 position, out Quaternion rotation)
        {
            if (MappedFrame(element, shown, out position, out rotation)) return true;
            bool batchFresh = Decoded == decoded && ReferenceEquals(PresentOf, a);
            if (!_via.TryGetValue(element, out var cache))
            {
                var at = RetargetRig.Decode(a, element);
                if (at.Has == 0 || at.Hidden != 0) return false;
                int via = -1, viaSlot = -1;
                float least = float.MaxValue;
                for (int k = 0; k < Rig.Elements.Length; k++)
                {
                    int e = Rig.Elements[k];
                    if (e == element || ShownBoneOf(e) < 0) continue;
                    RetargetElement p;
                    if (!batchFresh || !shown.TryReadRetargetElement(k, out p, out _)) p = RetargetRig.Decode(a, e);
                    if (p.Has == 0 || p.Hidden != 0) continue;
                    float d = math.lengthsq(p.Position - at.Position);
                    if (d < least) { least = d; via = e; viaSlot = k; }
                }
                if (via < 0) return false;
                cache = new ViaCache { Via = via, ViaSlot = viaSlot, Decoded = -1 };
            }
            if (cache.Decoded != decoded || !ReferenceEquals(cache.CurOf, a))
            {
                bool reuse = previous != null && cache.HasCur && cache.Decoded >= 0 && decoded == cache.Decoded + 1
                    && ReferenceEquals(previous, cache.CurOf);
                if (reuse)
                {
                    cache.PrevElem = cache.CurElem;
                    cache.PrevVia = cache.CurVia;
                    cache.PrevRelPos = cache.CurRelPos;
                    cache.PrevRelRot = cache.CurRelRot;
                    cache.HasPrev = true;
                }
                else
                {
                    cache.HasPrev = false;
                }
                var curElem = RetargetRig.Decode(a, element);
                RetargetElement curVia;
                if (!batchFresh || cache.ViaSlot < 0 || !shown.TryReadRetargetElement(cache.ViaSlot, out curVia, out _))
                    curVia = RetargetRig.Decode(a, cache.Via);
                cache.HasCur = curElem.Has != 0 && curElem.Hidden == 0 && curVia.Has != 0 && curVia.Hidden == 0;
                if (cache.HasCur)
                {
                    cache.CurElem = curElem;
                    cache.CurVia = curVia;
                    RelativePose(curVia, curElem, out cache.CurRelPos, out cache.CurRelRot);
                }
                if (previous != null && !reuse)
                {
                    var prevElem = RetargetRig.Decode(previous, element);
                    RetargetElement prevVia;
                    if (!batchFresh || !PastValid || cache.ViaSlot < 0 || !shown.TryReadRetargetElement(cache.ViaSlot, out _, out prevVia))
                        prevVia = RetargetRig.Decode(previous, cache.Via);
                    cache.HasPrev = prevElem.Has != 0 && prevElem.Hidden == 0 && prevVia.Has != 0 && prevVia.Hidden == 0;
                    if (cache.HasPrev)
                    {
                        cache.PrevElem = prevElem;
                        cache.PrevVia = prevVia;
                        RelativePose(prevVia, prevElem, out cache.PrevRelPos, out cache.PrevRelRot);
                    }
                }
                cache.Decoded = decoded;
                cache.CurOf = a;
                _via[element] = cache;
            }
            else if (previous != null && !cache.HasPrev)
            {
                var prevElem = RetargetRig.Decode(previous, element);
                RetargetElement prevVia;
                if (!batchFresh || !PastValid || cache.ViaSlot < 0 || !shown.TryReadRetargetElement(cache.ViaSlot, out _, out prevVia))
                    prevVia = RetargetRig.Decode(previous, cache.Via);
                cache.HasPrev = prevElem.Has != 0 && prevElem.Hidden == 0 && prevVia.Has != 0 && prevVia.Hidden == 0;
                if (cache.HasPrev)
                {
                    cache.PrevElem = prevElem;
                    cache.PrevVia = prevVia;
                    RelativePose(prevVia, prevElem, out cache.PrevRelPos, out cache.PrevRelRot);
                }
                _via[element] = cache;
            }
            if (!cache.HasCur || !MappedFrame(cache.Via, shown, out var viaPos, out var viaRot)) return false;
            Vector3 relPos;
            Quaternion relRot;
            if (previous != null && cache.HasPrev && alpha < 1f)
            {
                bool snap = PoseBlend.ShouldSnap(cache.PrevElem.Scale, cache.CurElem.Scale, cache.PrevElem.Snap != 0, cache.CurElem.Snap != 0)
                    || PoseBlend.ShouldSnap(cache.PrevVia.Scale, cache.CurVia.Scale, cache.PrevVia.Snap != 0, cache.CurVia.Snap != 0);
                if (snap)
                {
                    bool first = PoseBlend.PickFirst(alpha);
                    relPos = first ? cache.PrevRelPos : cache.CurRelPos;
                    relRot = first ? cache.PrevRelRot : cache.CurRelRot;
                }
                else
                {
                    relPos = Vector3.Lerp(cache.PrevRelPos, cache.CurRelPos, alpha);
                    relRot = Quaternion.Slerp(cache.PrevRelRot, cache.CurRelRot, alpha);
                }
            }
            else
            {
                relPos = cache.CurRelPos;
                relRot = cache.CurRelRot;
            }
            var holderRoot = shown.InstanceRoot != null ? shown.InstanceRoot.parent : null;
            if (holderRoot != null)
            {
                Vector3 localOffset = (Quaternion.Inverse(holderRoot.rotation) * viaRot) * relPos;
                position = viaPos + holderRoot.TransformVector(localOffset);
            }
            else
            {
                position = viaPos + viaRot * relPos;
            }
            rotation = viaRot * relRot;
            return true;
        }

        /// <summary>Compatibility overload returning a unit-scale <see cref="Matrix4x4"/>.</summary>
        public bool ElementFrame(int element, StateView3D.BoneDriver shown, Actor a, Actor? previous, float alpha, out Matrix4x4 frame)
        {
            if (ElementFrame(element, shown, a, previous, shown.Decoded, alpha, out var pos, out var rot))
            {
                frame = Matrix4x4.TRS(pos, rot, Vector3.one);
                return true;
            }
            frame = Matrix4x4.identity;
            return false;
        }

        internal static void RelativePose(in RetargetElement via, in RetargetElement elem, out Vector3 relPos, out Quaternion relRot)
        {
            quaternion invVia = math.inverse(via.Rotation);
            relPos = math.rotate(invVia, elem.Position - via.Position);
            relRot = math.normalize(math.mul(invVia, elem.Rotation));
        }

        private bool MappedFrame(int element, StateView3D.BoneDriver shown, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            int b = ShownBoneOf(element);
            if (b < 0 || b >= shown.BoneCount) return false;
            var invOffset = Quaternion.Inverse((Quaternion)Rig.Bones[b].Offset);
            if (shown.TryReadRetargetGlobal(b, out var skelPos, out var skelRot) && shown.InstanceRoot != null)
            {
                var root = shown.InstanceRoot;
                position = root.TransformPoint(skelPos);
                rotation = root.rotation * (skelRot * invOffset);
                return true;
            }
            if (shown.BoneTransform(b) is not { } t) return false;
            position = t.position;
            rotation = t.rotation * invOffset;
            return true;
        }

        /// <summary>
        /// The two updates for this frame (managed fallback when not decoded by <see cref="DecodeRetargetElementsJob"/>).
        /// </summary>
        public void Update(Actor current, Actor? previous, long decoded, bool blend)
        {
            if (Decoded == decoded && ReferenceEquals(PresentOf, current)) return;
            bool reuse = blend && Decoded >= 0 && decoded == Decoded + 1 && ReferenceEquals(previous, PresentOf);
            LastReusedPast = reuse;
            Decoded = decoded;
            if (reuse) (Past, Present) = (Present, Past);
            Rig.DecodeAll(current, Present);
            if (blend && !reuse) Rig.DecodeAll(previous!, Past);
            PastValid = blend;
            PresentOf = current;
        }

        /// <summary>
        /// Whether a frame blends its two updates: the previous update must be this character's (the view gives null at a
        /// cut, battle transition, or warp beyond <see cref="GameStateView.Span"/>), the character was visible and sized
        /// on the previous update, and a motion or clip-span change the game does not blend (<c>MotionHokan &lt;= 1</c>:
        /// 0 and 1 both step 1/1 in a single update with no interpolation, lane B157) snaps, while a blended motion change
        /// (<c>MotionHokan &gt; 1</c>) blends smoothly at every speed.
        /// </summary>
        public static bool Blends(Actor current, Actor? previous)
        {
            if (previous == null || previous.Bones.Count != current.Bones.Count) return false;
            if (previous.Alpha <= 0f || GameStateView.ZeroSize(previous.World)) return false;
            if (previous.Motion != current.Motion) return current.MotionHokan > 1;
            if (current.MotionLength > 0f && previous.MotionLength > 0f
                && (Mathf.Abs(current.MotionStart - previous.MotionStart) > 1e-3f
                    || Mathf.Abs(current.MotionLength - previous.MotionLength) > 1e-3f))
                return current.MotionHokan > 1;
            return true;
        }
    }
}
