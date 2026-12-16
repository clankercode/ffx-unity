// FFXU (lane B438, costume-cloth): a costume swap's fingers follow the game's finger bones. A swap posed through the
// canonical rig (FFX-2 Yuna and Rikku, the wedding dress) mapped only the body: its fingers kept their rest and stayed
// flat and open in battle, the staff hanging in an open hand. The high-detail models' own retarget
// (ModelRetarget.TryMapFingers) pairs finger chains by the knuckle's place in the wrist; this is the same pairing for
// the canonical path, read from both models' skeletons.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.Looks.ModelDetail;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    internal static class RetargetFingers
    {
        /// <summary>One side's skeleton as the model file has it (element → bone, rest world in glTF space).</summary>
        internal sealed class Skeleton
        {
            public readonly Dictionary<int, ModelRetarget.GltfBone> Bones;
            public readonly Dictionary<int, List<int>> Children = new();

            public Skeleton(Dictionary<int, ModelRetarget.GltfBone> bones)
            {
                Bones = bones;
                foreach (var kv in bones)
                {
                    int p = kv.Value.ParentElement;
                    if (p < 0) continue;
                    if (!Children.TryGetValue(p, out var list)) Children[p] = list = new List<int>();
                    list.Add(kv.Key);
                }
                foreach (var list in Children.Values) list.Sort();
            }

            private static readonly Dictionary<string, Skeleton?> Read_ = new();

            /// <summary>Reads a model's skeleton from its glb once per session (null: no file or no skeleton).</summary>
            public static Skeleton? Read(string? glbPath)
            {
                if (string.IsNullOrEmpty(glbPath)) return null;
                if (Read_.TryGetValue(glbPath!, out var known)) return known;
                Skeleton? s = null;
                if (System.IO.File.Exists(glbPath))
                {
                    try
                    {
                        var bones = ModelRetarget.ReadGltfSkeleton(glbPath!);
                        if (bones.Count > 0) s = new Skeleton(bones);
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogWarning($"ffx rig: fingers not mapped, {System.IO.Path.GetFileName(glbPath)} unreadable: {e.Message}");
                    }
                }
                Read_[glbPath!] = s;
                return s;
            }
        }

        /// <summary>
        /// The finger chains under a hand: chains of skinned bones below it, leaving out grip helpers (unskinned) and a
        /// palm hub. A finger never branches, so a bone with two or more skinned children is a palm (Auron's splits
        /// into three, a mitten hand into two). Each chain runs knuckle to tip.
        /// </summary>
        internal static List<List<int>> Chains(Skeleton s, int hand)
        {
            var all = new List<int>();
            Collect(s, hand, all);
            var fingers = new HashSet<int>();
            foreach (int x in all)
            {
                if (x == hand || !s.Bones[x].Skinned) continue;
                int skinnedKids = 0;
                if (s.Children.TryGetValue(x, out var kids))
                    foreach (int k in kids) if (s.Bones[k].Skinned) skinnedKids++;
                if (skinnedKids >= 2) continue; // a palm hub, not a finger
                fingers.Add(x);
            }
            var chains = new List<List<int>>();
            foreach (int x in all)
            {
                if (!fingers.Contains(x) || fingers.Contains(s.Bones[x].ParentElement)) continue;
                var chain = new List<int> { x };
                int cur = x;
                while (s.Children.TryGetValue(cur, out var kids))
                {
                    int next = -1;
                    foreach (int k in kids) if (fingers.Contains(k)) { next = k; break; }
                    if (next < 0) break;
                    chain.Add(next);
                    cur = next;
                }
                chains.Add(chain);
            }
            return chains;
        }

        private static void Collect(Skeleton s, int root, List<int> into)
        {
            into.Add(root);
            if (!s.Children.TryGetValue(root, out var kids)) return;
            foreach (int k in kids) Collect(s, k, into);
        }

        private static Vector3 Pos(Matrix4x4 m) => new Vector3(m.m03, m.m13, m.m23);

        /// <summary>
        /// Pairs each shown finger bone under <paramref name="shownHand"/> with a game finger bone under
        /// <paramref name="gameHand"/>: a chain with the game chain whose knuckle is nearest in the wrist's frame (the
        /// thumb with the thumb), then down the chain in order, never back up it. Returns (shown, game) element pairs.
        /// </summary>
        internal static List<(int Shown, int Game)> Pair(Skeleton game, int gameHand, Skeleton shown, int shownHand)
        {
            var pairs = new List<(int, int)>();
            if (!game.Bones.ContainsKey(gameHand) || !shown.Bones.ContainsKey(shownHand)) return pairs;
            var gChains = Chains(game, gameHand);
            var sChains = Chains(shown, shownHand);
            if (gChains.Count == 0 || sChains.Count == 0) return pairs;
            Matrix4x4 gWristInv = game.Bones[gameHand].World.inverse;
            Matrix4x4 sWristInv = shown.Bones[shownHand].World.inverse;
            foreach (var sc in sChains)
            {
                Vector3 knuckle = Pos(sWristInv * shown.Bones[sc[0]].World);
                List<int>? best = null;
                float bestD = float.MaxValue;
                foreach (var gc in gChains)
                {
                    float d = Vector3.Distance(knuckle, Pos(gWristInv * game.Bones[gc[0]].World));
                    if (d < bestD) { bestD = d; best = gc; }
                }
                if (best == null) continue;
                // down the chain: the shown chain's share of its own length picks the game joint at the same share
                float sLen = ChainLength(shown, sc), gLen = ChainLength(game, best);
                int gi = 0;
                for (int k = 0; k < sc.Count; k++)
                {
                    float t = sLen > 1e-6f ? Along(shown, sc, k) / sLen : (sc.Count > 1 ? k / (float)(sc.Count - 1) : 0f);
                    while (gi + 1 < best.Count
                        && Mathf.Abs(Along(game, best, gi + 1) / Mathf.Max(gLen, 1e-6f) - t)
                            <= Mathf.Abs(Along(game, best, gi) / Mathf.Max(gLen, 1e-6f) - t))
                        gi++;
                    pairs.Add((sc[k], best[gi]));
                }
            }
            return pairs;
        }

        private static float ChainLength(Skeleton s, List<int> chain) => Along(s, chain, chain.Count - 1);

        private static float Along(Skeleton s, List<int> chain, int upTo)
        {
            float len = 0f;
            for (int k = 1; k <= upTo && k < chain.Count; k++)
                len += Vector3.Distance(Pos(s.Bones[chain[k - 1]].World), Pos(s.Bones[chain[k]].World));
            return len;
        }

        /// <summary>
        /// Maps the shown fingers in <paramref name="bones"/> onto the game's finger elements: each paired bone takes its
        /// game finger's turn from rest, the same offset rule the body uses (O = R(game rest)⁻¹ · K·R(bone rest), both in
        /// C), and stays at its own rest place under its parent. Returns how many bones were mapped.
        /// </summary>
        internal static int Map(
            RetargetBone[] bones,
            quaternion[] gRot,
            IReadOnlyDictionary<int, int> shownBoneOfElement,
            quaternion rA,
            Skeleton game,
            Skeleton shown,
            (int Game, int Shown)[] hands,
            System.Func<int, int> slot)
        {
            int mapped = 0;
            foreach (var (gHand, sHand) in hands)
            {
                foreach (var (sElem, gElem) in Pair(game, gHand, shown, sHand))
                {
                    if (!shownBoneOfElement.TryGetValue(sElem, out int b) || bones[b].Slot >= 0) continue;
                    if (!game.Bones.TryGetValue(gElem, out var gb)) continue;
                    // the game's rest in C: its glTF world turned into the model's Unity space (mirror X, half about z),
                    // the same conversion the rig map's rests take
                    quaternion restC = math.normalize((quaternion)RigMap.UnityRotation(GameRotation(gb.World)));
                    quaternion boneC = math.mul(rA, gRot[b]);
                    bones[b].Slot = slot(gElem);
                    bones[b].Offset = math.normalize(math.mul(math.inverse(restC), boneC));
                    bones[b].PositionFromGame = 0;
                    mapped++;
                }
            }
            return mapped;
        }

        /// <summary>A glTF rest world's rotation in game space (the glb holds the game's skeleton as the rig map does).</summary>
        private static Quaternion GameRotation(Matrix4x4 world) => world.rotation;
    }
}
