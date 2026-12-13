// FFXU (lane B166, anim-rig-seam): the canonical rig names of the animation layer (spec 2026-12-07 §4.1, §4.5).
// Pure C# (MIT OR Apache-2.0). No game data: names and the game's attachment-point ids only.
#nullable enable
using System;

namespace FFXU.Runtime.Animation
{
    /// <summary>The three kinds of canonical rig (spec §4.1).</summary>
    internal enum RigKind { Person, Creature, Prop }

    /// <summary>
    /// The names one meaning has across models. People use Unity's <c>HumanBodyBones</c> names (so pack authors can bring
    /// Humanoid clips), creatures part-and-side names, props only <c>Root</c>. Chains and sockets are shared.
    /// </summary>
    internal static class CanonicalRig
    {
        // ---- people (HumanBodyBones names + optional split-pelvis Pelvis, lane B316) ----
        public const string Hips = "Hips", Pelvis = "Pelvis", Spine = "Spine", Chest = "Chest", UpperChest = "UpperChest", Neck = "Neck",
            Head = "Head", Jaw = "Jaw", LeftEye = "LeftEye", RightEye = "RightEye";
        public const string LeftShoulder = "LeftShoulder", LeftUpperArm = "LeftUpperArm", LeftLowerArm = "LeftLowerArm",
            LeftHand = "LeftHand", RightShoulder = "RightShoulder", RightUpperArm = "RightUpperArm",
            RightLowerArm = "RightLowerArm", RightHand = "RightHand";
        public const string LeftUpperLeg = "LeftUpperLeg", LeftLowerLeg = "LeftLowerLeg", LeftFoot = "LeftFoot",
            LeftToes = "LeftToes", RightUpperLeg = "RightUpperLeg", RightLowerLeg = "RightLowerLeg",
            RightFoot = "RightFoot", RightToes = "RightToes";

        /// <summary>Every person bone a map may name (fingers are optional and not written by the importer yet).</summary>
        public static readonly string[] PersonBones =
        {
            Hips, Pelvis, Spine, Chest, UpperChest, Neck, Head, Jaw, LeftEye, RightEye,
            LeftShoulder, LeftUpperArm, LeftLowerArm, LeftHand, RightShoulder, RightUpperArm, RightLowerArm, RightHand,
            LeftUpperLeg, LeftLowerLeg, LeftFoot, LeftToes, RightUpperLeg, RightLowerLeg, RightFoot, RightToes,
        };

        /// <summary>The person bones every person map must have (spec §4.1 step 3: two arms, two legs, a spine to the head).</summary>
        public static readonly string[] PersonRequired =
        {
            Hips, Spine, Chest, Neck, Head, LeftUpperArm, LeftLowerArm, LeftHand, RightUpperArm, RightLowerArm, RightHand,
            LeftUpperLeg, LeftLowerLeg, LeftFoot, RightUpperLeg, RightLowerLeg, RightFoot,
        };

        // ---- creatures ----
        public const string Root = "Root", Body = "Body";
        /// <summary>Creature bone names without a number: <c>Limb.&lt;side&gt;&lt;n&gt;.&lt;segment&gt;</c>, <c>Wing.&lt;side&gt;</c> and <c>Chain.&lt;n&gt;</c> are patterns.</summary>
        public static readonly string[] CreatureFixed = { Root, Hips, Body, Head, Jaw, "Tail" };

        // ---- chains ----
        public const string EyelidL = "Eyelid.L", EyelidR = "Eyelid.R", Tail = "Tail";
        /// <summary>Chain name prefixes (<c>Hair.0</c>, <c>Cloth.1</c>, <c>Eyelid.L</c>, <c>Limb.L0</c>, <c>Chain.2</c>).</summary>
        public static readonly string[] ChainPrefixes = { "Tail", "Hair.", "Cloth.", "Eyelid.", "Chain.", "Limb.", "Wing." };

        // ---- sockets (spec §4.5) ----
        public const string SocketRoot = "Root", SocketHead = "Head", SocketNeck = "Neck", SocketJaw = "Jaw",
            SocketChest = "Chest", SocketHips = "Hips", HandL = "Hand.L", HandR = "Hand.R", WeaponR = "Weapon.R",
            ItemL = "Item.L", FootL = "Foot.L", FootR = "Foot.R", ShoulderR = "Shoulder.R", ShoulderL = "Shoulder.L";

        /// <summary>Socket names and the game's attachment points each one is read from, first found wins (§4.5).</summary>
        public static readonly (string Name, int[] Points)[] Sockets =
        {
            (SocketRoot, new[] { 0x00 }), (SocketHead, new[] { 0x01 }), (SocketNeck, new[] { 0x09 }),
            (SocketJaw, new[] { 0x0d }), (SocketChest, new[] { 0x03, 0x10, 0x11 }), (SocketHips, new[] { 0x06 }),
            (HandL, new[] { 0x04 }), (HandR, new[] { 0x05 }), (WeaponR, new[] { 0x0e }), (ItemL, new[] { 0x0f }),
            (FootL, new[] { 0x07 }), (FootR, new[] { 0x08 }), (ShoulderR, new[] { 0x13 }), (ShoulderL, new[] { 0x14 }),
        };

        public static bool IsSocket(string name)
        {
            foreach (var s in Sockets) if (s.Name == name) return true;
            return false;
        }

        /// <summary>Whether <paramref name="name"/> is a bone a map of <paramref name="kind"/> may name.</summary>
        public static bool IsBone(RigKind kind, string name)
        {
            switch (kind)
            {
                case RigKind.Person: return Array.IndexOf(PersonBones, name) >= 0;
                case RigKind.Prop: return name == Root;
                default:
                    if (Array.IndexOf(CreatureFixed, name) >= 0) return true;
                    return name.StartsWith("Limb.", StringComparison.Ordinal) || name.StartsWith("Wing.", StringComparison.Ordinal)
                        || name.StartsWith("Chain.", StringComparison.Ordinal);
            }
        }

        public static bool IsChain(string name)
        {
            foreach (var p in ChainPrefixes)
                if (name == p || name.StartsWith(p, StringComparison.Ordinal) && name.Length > p.Length) return true;
            return false;
        }

        public static bool TryParseKind(string text, out RigKind kind)
        {
            switch (text)
            {
                case "person": kind = RigKind.Person; return true;
                case "creature": kind = RigKind.Creature; return true;
                case "prop": kind = RigKind.Prop; return true;
                default: kind = RigKind.Prop; return false;
            }
        }
    }
}
