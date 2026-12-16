// FFXU (lane B482, battle-outfit-models): how a retargeted holder (an outfit swap, an HD model) holds the game's gear:
// the weapon sits in the shown hand's grip and the off hand closes on a two-handed weapon where the game's hand holds
// it. Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    internal static class HeldGear
    {
        /// <summary>One arm's game elements (upper arm, forearm, hand), from the game model's rig map.</summary>
        internal readonly struct Arm
        {
            public readonly int Upper, Lower, Hand;
            public Arm(int upper, int lower, int hand) { Upper = upper; Lower = lower; Hand = hand; }
            public bool Valid => Upper >= 0 && Lower >= 0 && Hand >= 0;
        }

        /// <summary>What happens to a prop the game holds (a weapon, Rikku's claw) on its holder.</summary>
        public enum HeldPlan
        {
            /// <summary>Left where the game puts it (no parent bone, or a body override owns the prop).</summary>
            GameDraws,
            /// <summary>Queued for the holder's socket: <c>PlaceOnSockets</c> re-places it on any retargeted holder (outfit,
            /// HD battle or field model, stand-in) after the poses, and leaves it at the game's place on the game's own model.</summary>
            Socket,
        }

        /// <summary>
        /// Lane B482: the one rule for a held prop, for every holder and weapon class. Nothing is hidden for a holder (B302 hid
        /// Rikku's claw on her FFX-2 swaps; the swap's forearm is collapsed instead, see
        /// <see cref="Looks.ModelDetail.ModelDetailSettings.HiddenPartElement"/>), and no swap setting gates the socket (HD
        /// battle models are swaps too). A socket the shown rig has no bone for rides the nearest mapped element
        /// (<see cref="RetargetState.ElementFrame"/>), so no parent bone drops a prop.
        /// </summary>
        public static HeldPlan PlanFor(string? holderVisualModel, int parentBone, bool overrideActive) =>
            parentBone < 0 || overrideActive ? HeldPlan.GameDraws : HeldPlan.Socket;

        private static readonly Dictionary<RigMap, (Arm Left, Arm Right)> ArmCache = new();

        /// <summary>The left and right arms named in <paramref name="map"/> (cached per map). False when either is missing.</summary>
        public static bool Arms(RigMap? map, out Arm left, out Arm right)
        {
            left = right = default;
            if (map == null) return false;
            if (!ArmCache.TryGetValue(map, out var arms))
            {
                int lu = -1, ll = -1, lh = -1, ru = -1, rl = -1, rh = -1;
                foreach (var b in map.Bones)
                {
                    switch (b.Name)
                    {
                        case "LeftUpperArm": lu = b.Element; break;
                        case "LeftLowerArm": ll = b.Element; break;
                        case "LeftHand": lh = b.Element; break;
                        case "RightUpperArm": ru = b.Element; break;
                        case "RightLowerArm": rl = b.Element; break;
                        case "RightHand": rh = b.Element; break;
                    }
                }
                arms = (new Arm(lu, ll, lh), new Arm(ru, rl, rh));
                ArmCache[map] = arms;
            }
            left = arms.Left;
            right = arms.Right;
            return left.Valid && right.Valid;
        }

        /// <summary>The distance from <paramref name="p"/> to the segment <paramref name="a"/>-<paramref name="b"/>.</summary>
        public static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b) => (p - ClosestOnSegment(p, a, b)).magnitude;

        /// <summary>The point of the segment <paramref name="a"/>-<paramref name="b"/> nearest <paramref name="p"/>.</summary>
        public static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 < 1e-12f) return a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
            return a + ab * t;
        }

        /// <summary>Within this many forearm lengths of the weapon's line the game's hand grips it fully.</summary>
        public const float GripNear = 0.6f;
        /// <summary>Beyond this many forearm lengths the hand is not on the weapon (passing by, or let go).</summary>
        public const float GripFar = 1.0f;

        /// <summary>
        /// How much a hand follows the weapon (0..1): fully while the game's hand is within <see cref="GripNear"/>
        /// forearm lengths of the weapon's line (a grip), fading out by <see cref="GripFar"/>.
        /// </summary>
        public static float GripWeight(float lineDistance, float forearm)
        {
            if (!(forearm > 1e-6f) || float.IsNaN(lineDistance)) return 0f;
            float r = lineDistance / forearm;
            if (r <= GripNear) return 1f;
            if (r >= GripFar) return 0f;
            float s = (GripFar - r) / (GripFar - GripNear);
            return s * s * (3f - 2f * s);
        }

        /// <summary>
        /// Where a hand closes: the middle of its direct children (the finger roots), pulled a little back toward the
        /// wrist. A hand with no children is its own grip point.
        /// </summary>
        public static Vector3 GripPoint(Transform hand)
        {
            int n = hand.childCount;
            if (n == 0) return hand.position;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < n; i++) sum += hand.GetChild(i).position;
            return Vector3.Lerp(hand.position, sum / n, 0.8f);
        }

        /// <summary>
        /// Two-bone IK: turns <paramref name="upper"/> and <paramref name="lower"/> so the <paramref name="hand"/> bone
        /// reaches <paramref name="target"/> (blended by <paramref name="weight"/> from where it is), keeping the elbow on
        /// its side, and turns the hand toward <paramref name="handRotation"/>. False when the chain is degenerate.
        /// </summary>
        public static bool SolveTwoBone(Transform upper, Transform lower, Transform hand, Vector3 target,
            Quaternion handRotation, float weight)
        {
            if (!(weight > 0f)) return false;
            weight = Mathf.Min(weight, 1f);
            if (!Finite(target)) return false;
            Vector3 a = upper.position, b = lower.position, c = hand.position;
            float lab = (b - a).magnitude, lcb = (c - b).magnitude;
            if (lab < 1e-5f || lcb < 1e-5f) return false;
            Quaternion handWant = Quaternion.Slerp(hand.rotation, handRotation, weight);
            Vector3 t = Vector3.Lerp(c, target, weight);
            const float eps = 1e-4f;
            float lat = Mathf.Clamp((t - a).magnitude, Mathf.Abs(lab - lcb) + eps, lab + lcb - eps);

            Vector3 ac = c - a, ab = b - a, at = t - a;
            float acab0 = Angle(ac, ab);
            float babc0 = Angle(a - b, c - b);
            float acat0 = Angle(ac, at);
            float acab1 = Mathf.Acos(Mathf.Clamp((lcb * lcb - lab * lab - lat * lat) / (-2f * lab * lat), -1f, 1f));
            float babc1 = Mathf.Acos(Mathf.Clamp((lat * lat - lab * lab - lcb * lcb) / (-2f * lab * lcb), -1f, 1f));

            // the bend plane: the elbow keeps its side; a straight arm bends the way its forearm's own up points
            Vector3 axis0 = Vector3.Cross(ac, ab);
            if (axis0.sqrMagnitude < 1e-10f) axis0 = Vector3.Cross(ac, lower.up);
            if (axis0.sqrMagnitude < 1e-10f) axis0 = Vector3.Cross(ac, lower.forward);
            if (axis0.sqrMagnitude < 1e-10f) return false;
            axis0.Normalize();
            Vector3 axis1 = Vector3.Cross(ac, at);
            Quaternion swing = axis1.sqrMagnitude < 1e-10f
                ? Quaternion.identity
                : Quaternion.AngleAxis(acat0 * Mathf.Rad2Deg, axis1.normalized);

            Quaternion r0 = Quaternion.AngleAxis((acab1 - acab0) * Mathf.Rad2Deg, axis0);
            Quaternion r1 = Quaternion.AngleAxis((babc1 - babc0) * Mathf.Rad2Deg, axis0);
            lower.rotation = r1 * lower.rotation;
            upper.rotation = swing * r0 * upper.rotation;
            hand.rotation = handWant;
            return Finite(hand.position);
        }

        /// <summary>
        /// The gear joints the game poses on its holder's own skeleton (Rikku's claws: gear element k sits on holder
        /// element <paramref name="parentBone"/> + k, as the claw copies c007's arm), from the game's current poses:
        /// a joint joins when its place is within 5% of the holder's segment length of the holder element's. Stops at the
        /// first joint that does not. Fills <paramref name="into"/> with (gear element, holder element) pairs.
        /// </summary>
        public static void MatchFollow(Actor holder, Actor prop, int parentBone, StateView3D.BoneDriver gear,
            List<(int GearElement, int HolderElement)> into)
        {
            into.Clear();
            if (parentBone < 0) return;
            for (int k = 1; k < 16; k++)
            {
                int he = parentBone + k;
                if (gear.ElementTransform(k) == null || k >= prop.Bones.Count || he >= holder.Bones.Count) break;
                if (!StateView3D.GameBonePose(prop, null, 1f, k, out var gp, out _)
                    || !StateView3D.GameBonePose(holder, null, 1f, he, out var hp, out _)
                    || !StateView3D.GameBonePose(holder, null, 1f, he - 1, out var hParent, out _)) break;
                float seg = (hp - hParent).magnitude;
                if ((gp - hp).magnitude > 0.05f * seg + 1e-3f) break;
                into.Add((k, he));
            }
        }

        /// <summary>
        /// Lane B482: puts each matched gear joint on the shown holder's frame of its game element, keeping the game's
        /// joint-to-element relation (<see cref="StateView3D.CarryGrip"/>), so a weapon the game bends along the arm bends
        /// along the shown arm. Joints are set root first (each child follows its parent). Returns how many were set.
        /// </summary>
        public static int PoseFollow(RetargetState st, StateView3D.BoneDriver shown, Actor holder, Actor? holderPrev,
            float alpha, Actor prop, StateView3D.BoneDriver gear, List<(int GearElement, int HolderElement)> pairs)
        {
            int set = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                var (ge, he) = pairs[i];
                var joint = gear.ElementTransform(ge);
                if (joint == null) continue;
                if (!st.ElementFrame(he, shown, holder, holderPrev, shown.Decoded, alpha, out var sockPos, out var sockRot)) continue;
                if (!StateView3D.GameBonePose(holder, null, 1f, he, out var hAt, out var hTurn)) continue;
                if (!StateView3D.GameBonePose(prop, null, 1f, ge, out var gAt, out var gTurn)) continue;
                StateView3D.CarryGrip(hAt, hTurn, sockPos, sockRot, gAt, gTurn, out var at, out var turn);
                joint.SetPositionAndRotation(at, turn);
                set++;
            }
            return set;
        }

        /// <summary>What <see cref="CloseOffHand"/> measured: the off hand's distance to the weapon line in the game,
        /// on the shown model before and after, and the weight it closed with.</summary>
        internal struct GripResult
        {
            public float GameDistance, ShownBefore, ShownAfter, Weight, Forearm;
            /// <summary>How far it got: 0 no off arm, 1 no game pose, 2 no shown bones, 3 measured.</summary>
            public int Stage;
        }

        /// <summary>
        /// Lane B482: the off hand of a holder carrying a weapon closes on it where the game's off hand holds it. The
        /// game's off hand, carried from the game's weapon frame (<paramref name="gameWeaponAt"/>,
        /// <paramref name="gameWeaponTurn"/>) into the shown weapon's (<paramref name="shownWeaponAt"/>,
        /// <paramref name="shownWeaponTurn"/>), is the IK target; the weight is <see cref="GripWeight"/> of the game
        /// hand's distance to the weapon's line (<paramref name="lineA"/>-<paramref name="lineB"/>, world), so a hand that
        /// only passes the weapon is left alone. The game's hand is read as drawn: blended from
        /// <paramref name="previous"/> by <paramref name="alpha"/> (null: the current update), the same blend as the
        /// shown arm and the weapon frame, so a hold starts and ends smoothly at any game speed.
        /// </summary>
        public static bool CloseOffHand(RetargetState st, StateView3D.BoneDriver shown, Actor holder, Actor? previous,
            float alpha, Arm off, Vector3 gameWeaponAt, Quaternion gameWeaponTurn, Vector3 shownWeaponAt, Quaternion shownWeaponTurn,
            Vector3 lineA, Vector3 lineB, out GripResult result)
        {
            result = default;
            if (!off.Valid) return false;
            result.Stage = 1;
            // review (B482): the game's hand as drawn (blended between the last two updates, as the shown arm is), so
            // the grip weight and target ease between updates instead of stepping once an update (a pop at a let-go)
            if (!StateView3D.GameBonePose(holder, previous, alpha, off.Hand, out var gHand, out var gHandTurn)
                || !StateView3D.GameBonePose(holder, previous, alpha, off.Lower, out var gLower, out _)) return false;
            result.Stage = 2;
            int bu = st.ShownBoneOf(off.Upper), bl = st.ShownBoneOf(off.Lower), bh = st.ShownBoneOf(off.Hand);
            if (bu < 0 || bl < 0 || bh < 0 || bu >= shown.BoneCount || bl >= shown.BoneCount || bh >= shown.BoneCount) return false;
            Transform upper = shown.BoneTransform(bu), lower = shown.BoneTransform(bl), hand = shown.BoneTransform(bh);
            if (upper == null || lower == null || hand == null) return false;
            result.Stage = 3;
            var carry = shownWeaponTurn * Quaternion.Inverse(gameWeaponTurn);
            Vector3 target = shownWeaponAt + carry * (gHand - gameWeaponAt);
            Quaternion targetTurn = carry * gHandTurn * (Quaternion)st.Rig.Bones[bh].Offset;
            result.GameDistance = DistanceToSegment(target, lineA, lineB);
            result.ShownBefore = DistanceToSegment(hand.position, lineA, lineB);
            result.Forearm = (gHand - gLower).magnitude;
            result.Weight = GripWeight(result.GameDistance, result.Forearm);
            if (result.Weight <= 0f) { result.ShownAfter = result.ShownBefore; return false; }
            bool solved = SolveTwoBone(upper, lower, hand, target, targetTurn, result.Weight);
            result.ShownAfter = DistanceToSegment(hand.position, lineA, lineB);
            return solved;
        }

        /// <summary>The arm holding the weapon socketed on <paramref name="parentBone"/>: the one whose hand is nearer the
        /// socket in the game's pose; the other is the off arm. False when the map has no two arms.</summary>
        public static bool OffArm(RigMap? map, Actor holder, int parentBone, out Arm off)
        {
            off = default;
            if (!Arms(map, out var left, out var right)) return false;
            if (!StateView3D.GameBonePose(holder, null, 1f, parentBone, out var at, out _)
                || !StateView3D.GameBonePose(holder, null, 1f, left.Hand, out var lh, out _)
                || !StateView3D.GameBonePose(holder, null, 1f, right.Hand, out var rh, out _)) return false;
            off = (at - rh).sqrMagnitude <= (at - lh).sqrMagnitude ? left : right;
            return true;
        }

        private static float Angle(Vector3 u, Vector3 v)
        {
            float d = u.magnitude * v.magnitude;
            return d < 1e-12f ? 0f : Mathf.Acos(Mathf.Clamp(Vector3.Dot(u, v) / d, -1f, 1f));
        }

        private static bool Finite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)
              || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
    }
}
