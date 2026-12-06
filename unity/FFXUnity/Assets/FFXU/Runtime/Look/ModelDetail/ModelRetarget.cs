// FFXU (lanes B90, B116): automatic bind-pose skeleton retargeting from low-poly gameplay
// models (c001..c008) to high-poly cutscene models (c101..c108).
// Pure C# implementation (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime.Looks.ModelDetail
{
    /// <summary>
    /// Maps each bone index of a high-poly <see cref="StateView3D.BoneDriver"/> to the corresponding snapshot
    /// element index of the game's low-poly actor, plus an optional rigid rest-frame offset matrix
    /// (<c>R_low^-1 * R_high</c> in Unity character space) for joints whose local axes differ (jaw, fingers).
    /// </summary>
    internal sealed class SkeletonRetargetMap
    {
        public readonly string LowModel, HighModel;
        /// <summary>High skeleton element -> low snapshot element (-1: leave at high model's rest pose).</summary>
        public readonly Dictionary<int, int> HighToLowElement = new();
        /// <summary>High skeleton element -> Unity-space offset matrix O_U = R_low_U^-1 * R_high_U (only when non-identity).</summary>
        public readonly Dictionary<int, Matrix4x4> HighOffsets = new();
        public int ExactMatches, ChainMatches, FingerMatches, JawMatches, UnmatchedSkinned;

        public SkeletonRetargetMap(string lowModel, string highModel)
        {
            LowModel = lowModel;
            HighModel = highModel;
        }

        public bool TryMap(int highElement, out int lowElement, out Matrix4x4 offset, out bool hasOffset)
        {
            if (HighToLowElement.TryGetValue(highElement, out lowElement))
            {
                if (HighOffsets.TryGetValue(highElement, out offset))
                {
                    hasOffset = true;
                    return true;
                }
                offset = Matrix4x4.identity;
                hasOffset = false;
                return true;
            }
            lowElement = -1;
            offset = Matrix4x4.identity;
            hasOffset = false;
            return false;
        }
    }

    internal static class ModelRetarget
    {
        private readonly struct GltfBone
        {
            public readonly int Element;
            public readonly int ParentElement;
            public readonly Vector3 LocalTranslation;
            public readonly Matrix4x4 Local;
            public readonly Matrix4x4 World;
            public readonly bool Skinned;

            public GltfBone(int element, int parentElement, Vector3 localT, Matrix4x4 local, Matrix4x4 world, bool skinned)
            {
                Element = element;
                ParentElement = parentElement;
                LocalTranslation = localT;
                Local = local;
                World = world;
                Skinned = skinned;
            }
        }

        private static readonly Dictionary<(string Low, string High, bool Fingers, bool Jaw), SkeletonRetargetMap?> Cache = new();

        internal static void ClearCache() => Cache.Clear();

        /// <summary>
        /// Builds (and caches) a retarget map from <paramref name="lowGlbPath"/> to <paramref name="highGlbPath"/>
        /// by reading only the JSON chunk of both GLBs (sub-millisecond, zero glTFast instantiation).
        /// </summary>
        internal static SkeletonRetargetMap? Build(
            string lowModel,
            string lowGlbPath,
            string highModel,
            string highGlbPath,
            bool retargetFingers,
            bool retargetJaw)
        {
            var key = (lowModel, highModel, retargetFingers, retargetJaw);
            if (Cache.TryGetValue(key, out var cached)) return cached;

            try
            {
                var lowBones = ReadGltfSkeleton(lowGlbPath);
                var highBones = ReadGltfSkeleton(highGlbPath);
                if (lowBones.Count == 0 || highBones.Count == 0)
                {
                    Cache[key] = null;
                    return null;
                }

                var map = BuildFromBones(lowModel, lowBones, highModel, highBones, retargetFingers, retargetJaw);
                Debug.Log(
                    $"ffx model-detail: retarget {lowModel}->{highModel}: exact={map.ExactMatches}, chain={map.ChainMatches}, " +
                    $"fingers={map.FingerMatches}, jaw={map.JawMatches}, unmatched_skinned={map.UnmatchedSkinned}");
                Cache[key] = map;
                return map;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ffx model-detail: retarget {lowModel}->{highModel} failed: {e.Message}");
                Cache[key] = null;
                return null;
            }
        }

        private static SkeletonRetargetMap BuildFromBones(
            string lowModel,
            Dictionary<int, GltfBone> lowBones,
            string highModel,
            Dictionary<int, GltfBone> highBones,
            bool retargetFingers,
            bool retargetJaw)
        {
            var map = new SkeletonRetargetMap(lowModel, highModel);
            var usedLow = new HashSet<int>();

            var lowChildren = BuildChildLists(lowBones);
            var highChildren = BuildChildLists(highBones);
            var highOrder = TopologicalOrder(highBones);

            // Pass 1: exact world bind-pose position + orientation match (pos < 0.05, min axis dot > 0.98).
            foreach (int h in highOrder)
            {
                var hb = highBones[h];
                Vector3 hp = WorldPos(hb.World);
                int bestLow = -1;
                float bestScore = float.MaxValue;
                foreach (var kv in lowBones)
                {
                    int l = kv.Key;
                    var lb = kv.Value;
                    float d = Vector3.Distance(hp, WorldPos(lb.World));
                    if (d > 0.05f) continue;
                    float ad = MinAxisDot(hb.World, lb.World);
                    if (ad < 0.98f) continue;

                    float score = d + (1f - ad) * 0.5f;
                    if (hb.ParentElement >= 0 && map.HighToLowElement.TryGetValue(hb.ParentElement, out int mappedPar))
                    {
                        if (lb.ParentElement == mappedPar) score -= 0.02f;
                    }
                    if (lb.Skinned == hb.Skinned) score -= 0.005f;
                    if (usedLow.Contains(l)) score += 0.01f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestLow = l;
                    }
                }
                if (bestLow >= 0)
                {
                    map.HighToLowElement[h] = bestLow;
                    usedLow.Add(bestLow);
                    map.ExactMatches++;
                }
            }

            // Pass 2: structural child-chain match (solves Auron c003->c103 whose left shoulder bone 48 vs 88
            // differs by a single bind rotation while all downstream bone lengths and local axes match bit-for-bit).
            bool progress = true;
            for (int iter = 0; iter < 16 && progress; iter++)
            {
                progress = false;
                foreach (int h in highOrder)
                {
                    if (map.HighToLowElement.ContainsKey(h)) continue;
                    var hb = highBones[h];
                    if (hb.ParentElement < 0 || !map.HighToLowElement.TryGetValue(hb.ParentElement, out int lowPar))
                        continue;
                    if (!lowChildren.TryGetValue(lowPar, out var lkids) || lkids.Count == 0)
                        continue;

                    int bestLow = -1;
                    float bestScore = float.MaxValue;
                    bool soleHighChild = highChildren.TryGetValue(hb.ParentElement, out var hkids) && hkids.Count == 1;
                    int unmatchedLowKids = 0;
                    foreach (int lk in lkids) if (!usedLow.Contains(lk)) unmatchedLowKids++;

                    foreach (int lk in lkids)
                    {
                        if (usedLow.Contains(lk)) continue;
                        var lb = lowBones[lk];
                        float tDiff = Vector3.Distance(hb.LocalTranslation, lb.LocalTranslation);
                        float rotDot = MinAxisDot(hb.Local, lb.Local);
                        bool matchByLength = hb.LocalTranslation.magnitude > 0.25f && tDiff < 0.025f;
                        bool matchBySoleJoint = soleHighChild && unmatchedLowKids == 1 && tDiff < 0.02f;
                        bool matchByLocalFrame = tDiff < 0.02f && rotDot > 0.99f && hb.LocalTranslation.magnitude < 0.02f;
                        if (!matchByLength && !matchBySoleJoint && !matchByLocalFrame) continue;

                        float score = tDiff + (1f - rotDot) * 0.1f;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestLow = lk;
                        }
                    }

                    if (bestLow >= 0)
                    {
                        map.HighToLowElement[h] = bestLow;
                        usedLow.Add(bestLow);
                        map.ChainMatches++;
                        progress = true;
                    }
                }
            }

            // Pass 3: close-position match for joints with slightly rotated local frames (e.g. Wakka wrists/hands),
            // carrying the exact rest-frame offset O_U = S * (R_low^-1 * R_high) * S.
            foreach (int h in highOrder)
            {
                if (map.HighToLowElement.ContainsKey(h)) continue;
                var hb = highBones[h];
                if (!hb.Skinned) continue;
                Vector3 hp = WorldPos(hb.World);
                int bestLow = -1;
                float bestDist = 0.08f;
                foreach (var kv in lowBones)
                {
                    int l = kv.Key;
                    if (usedLow.Contains(l)) continue;
                    var lb = kv.Value;
                    if (!lb.Skinned) continue;
                    float d = Vector3.Distance(hp, WorldPos(lb.World));
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestLow = l;
                    }
                }
                if (bestLow >= 0)
                {
                    map.HighToLowElement[h] = bestLow;
                    usedLow.Add(bestLow);
                    SetOffsetIfNeeded(map, h, lowBones[bestLow].World, hb.World);
                    map.ExactMatches++;
                }
            }

            // Pass 4 (optional): Jaw retargeting.
            if (retargetJaw)
                TryMapJaw(map, lowBones, highBones, lowChildren, highChildren, usedLow);

            // Pass 5 (optional): Finger retargeting.
            if (retargetFingers)
                TryMapFingers(map, lowBones, highBones, lowChildren, highChildren, highOrder);

            foreach (var kv in highBones)
            {
                if (kv.Value.Skinned && !map.HighToLowElement.ContainsKey(kv.Key))
                    map.UnmatchedSkinned++;
            }

            return map;
        }

        private static void TryMapJaw(
            SkeletonRetargetMap map,
            Dictionary<int, GltfBone> lowBones,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> lowChildren,
            Dictionary<int, List<int>> highChildren,
            HashSet<int> usedLow)
        {
            int headHigh = -1;
            int mostFace = 14;
            foreach (var kv in map.HighToLowElement)
            {
                int h = kv.Key;
                int cnt = CountUnmatchedSkinnedDescendants(h, highBones, highChildren, map.HighToLowElement);
                if (cnt >= 15 && (headHigh < 0 || IsDescendant(h, headHigh, highBones)))
                {
                    headHigh = h;
                    mostFace = cnt;
                }
            }
            if (headHigh < 0 || mostFace < 15) return;
            int headLow = map.HighToLowElement[headHigh];

            var lowJawCandidates = new List<int>();
            CollectDescendants(headLow, lowChildren, lowJawCandidates);
            lowJawCandidates.RemoveAll(l => l == headLow || usedLow.Contains(l) || !lowBones[l].Skinned);
            if (lowJawCandidates.Count == 0) return;

            var highFace = new List<int>();
            CollectDescendants(headHigh, highChildren, highFace);
            highFace.RemoveAll(h => h == headHigh || map.HighToLowElement.ContainsKey(h) || !highBones[h].Skinned);

            foreach (int lj in lowJawCandidates)
            {
                Vector3 lp = WorldPos(lowBones[lj].World);
                int bestHigh = -1;
                float bestDist = 0.50f;
                foreach (int hj in highFace)
                {
                    float d = Vector3.Distance(lp, WorldPos(highBones[hj].World));
                    if (d < bestDist && MinAxisDot(lowBones[lj].World, highBones[hj].World) < -0.5f)
                    {
                        bestDist = d;
                        bestHigh = hj;
                    }
                }
                if (bestHigh >= 0)
                {
                    map.HighToLowElement[bestHigh] = lj;
                    usedLow.Add(lj);
                    SetOffsetIfNeeded(map, bestHigh, lowBones[lj].World, highBones[bestHigh].World);
                    map.JawMatches++;
                    break;
                }
            }
        }

        private static void TryMapFingers(
            SkeletonRetargetMap map,
            Dictionary<int, GltfBone> lowBones,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> lowChildren,
            Dictionary<int, List<int>> highChildren,
            List<int> highOrder)
        {
            var wrists = new List<(int HighWrist, int LowWrist)>();
            foreach (var kv in map.HighToLowElement)
            {
                int h = kv.Key, l = kv.Value;
                int unmatchedHigh = CountUnmatchedSkinnedDescendants(h, highBones, highChildren, map.HighToLowElement);
                if (unmatchedHigh < 4 || unmatchedHigh > 24) continue;

                bool childHasAll = false;
                if (highChildren.TryGetValue(h, out var kids))
                {
                    foreach (int k in kids)
                    {
                        if (map.HighToLowElement.ContainsKey(k)
                            && CountUnmatchedSkinnedDescendants(k, highBones, highChildren, map.HighToLowElement) == unmatchedHigh)
                        { childHasAll = true; break; }
                    }
                }
                if (childHasAll) continue;

                var lowDesc = new List<int>();
                CollectDescendants(l, lowChildren, lowDesc);
                lowDesc.RemoveAll(x => x == l || !lowBones[x].Skinned);
                if (lowDesc.Count >= 2 && lowDesc.Count <= 10)
                    wrists.Add((h, l));
            }

            foreach (var (hw, lw) in wrists)
            {
                var lowHandBones = new List<int>();
                CollectDescendants(lw, lowChildren, lowHandBones);
                lowHandBones.RemoveAll(x => x == lw || !lowBones[x].Skinned);
                if (lowHandBones.Count == 0) continue;

                Matrix4x4 lowWristInv = lowBones[lw].World.inverse;
                Matrix4x4 highWristInv = highBones[hw].World.inverse;

                var highDesc = new List<int>();
                CollectDescendants(hw, highChildren, highDesc);
                foreach (int h in highOrder)
                {
                    if (!highDesc.Contains(h) || h == hw || map.HighToLowElement.ContainsKey(h)) continue;
                    var hb = highBones[h];
                    if (!hb.Skinned) continue;

                    Matrix4x4 highInWrist = highWristInv * hb.World;
                    Vector3 hp = WorldPos(highInWrist);
                    int bestLow = -1;
                    Matrix4x4 bestLowInWrist = Matrix4x4.identity;
                    float bestDist = float.MaxValue;
                    foreach (int l in lowHandBones)
                    {
                        Matrix4x4 lowInWrist = lowWristInv * lowBones[l].World;
                        float d = Vector3.Distance(hp, WorldPos(lowInWrist));
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestLow = l;
                            bestLowInWrist = lowInWrist;
                        }
                    }
                    if (bestLow >= 0)
                    {
                        map.HighToLowElement[h] = bestLow;
                        SetOffsetIfNeeded(map, h, bestLowInWrist, highInWrist);
                        map.FingerMatches++;
                    }
                }
            }
        }

        private static void SetOffsetIfNeeded(SkeletonRetargetMap map, int highElem, Matrix4x4 lowWorldGltf, Matrix4x4 highWorldGltf)
        {
            if (Vector3.Distance(WorldPos(lowWorldGltf), WorldPos(highWorldGltf)) < 1e-3f
                && MinAxisDot(lowWorldGltf, highWorldGltf) > 0.9995f)
                return;

            Matrix4x4 oGltf = lowWorldGltf.inverse * highWorldGltf;
            Matrix4x4 oUnity = MirrorX(oGltf);
            map.HighOffsets[highElem] = oUnity;
        }

        /// <summary>Conjugates a matrix by Mirror = diag(-1, 1, 1, 1), matching glTFast's glTF-to-Unity axis flip.</summary>
        internal static Matrix4x4 MirrorX(Matrix4x4 m)
        {
            m.m01 = -m.m01; m.m02 = -m.m02; m.m03 = -m.m03;
            m.m10 = -m.m10; m.m20 = -m.m20; m.m30 = -m.m30;
            return m;
        }

        private static Dictionary<int, List<int>> BuildChildLists(Dictionary<int, GltfBone> bones)
        {
            var children = new Dictionary<int, List<int>>();
            foreach (var kv in bones)
            {
                int p = kv.Value.ParentElement;
                if (p < 0) continue;
                if (!children.TryGetValue(p, out var list)) children[p] = list = new List<int>();
                list.Add(kv.Key);
            }
            return children;
        }

        private static List<int> TopologicalOrder(Dictionary<int, GltfBone> bones)
        {
            var result = new List<int>(bones.Count);
            var visited = new HashSet<int>();
            void Visit(int e)
            {
                if (!visited.Add(e) || !bones.TryGetValue(e, out var b)) return;
                if (b.ParentElement >= 0 && bones.ContainsKey(b.ParentElement)) Visit(b.ParentElement);
                result.Add(e);
            }
            var keys = new List<int>(bones.Keys);
            keys.Sort();
            foreach (int k in keys) Visit(k);
            return result;
        }

        private static void CollectDescendants(int root, Dictionary<int, List<int>> children, List<int> into)
        {
            into.Add(root);
            if (!children.TryGetValue(root, out var kids)) return;
            for (int i = 0; i < kids.Count; i++) CollectDescendants(kids[i], children, into);
        }

        private static int CountUnmatchedSkinnedDescendants(
            int root,
            Dictionary<int, GltfBone> bones,
            Dictionary<int, List<int>> children,
            Dictionary<int, int> matched)
        {
            var desc = new List<int>();
            CollectDescendants(root, children, desc);
            int count = 0;
            for (int i = 0; i < desc.Count; i++)
            {
                int e = desc[i];
                if (e != root && bones.TryGetValue(e, out var b) && b.Skinned && !matched.ContainsKey(e))
                    count++;
            }
            return count;
        }

        private static bool IsDescendant(int node, int ancestor, Dictionary<int, GltfBone> bones)
        {
            int cur = node;
            for (int guard = 0; guard < 128 && bones.TryGetValue(cur, out var b); guard++)
            {
                if (b.ParentElement == ancestor) return true;
                if (b.ParentElement < 0 || b.ParentElement == cur) break;
                cur = b.ParentElement;
            }
            return false;
        }

        private static Vector3 WorldPos(Matrix4x4 m) => new Vector3(m.m03, m.m13, m.m23);

        private static float MinAxisDot(Matrix4x4 a, Matrix4x4 b)
        {
            float minDot = 1f;
            for (int col = 0; col < 3; col++)
            {
                Vector3 va = a.GetColumn(col);
                Vector3 vb = b.GetColumn(col);
                float la = va.magnitude, lb = vb.magnitude;
                if (la > 1e-5f && lb > 1e-5f)
                    minDot = Mathf.Min(minDot, Vector3.Dot(va / la, vb / lb));
            }
            return minDot;
        }

        private static Dictionary<int, GltfBone> ReadGltfSkeleton(string glbPath)
        {
            string json = ReadGlbJson(glbPath);
            var root = JObject.Parse(json);
            var nodes = root["nodes"] as JArray;
            if (nodes == null || nodes.Count == 0) return new Dictionary<int, GltfBone>();

            int count = nodes.Count;
            var parentIdx = new int[count];
            for (int i = 0; i < count; i++) parentIdx[i] = -1;
            var locals = new Matrix4x4[count];
            var localTrans = new Vector3[count];
            var elems = new int[count];

            const string prefix = "SkeletonNode_";
            for (int i = 0; i < count; i++)
            {
                elems[i] = -1;
                if (nodes[i] is not JObject obj) { locals[i] = Matrix4x4.identity; continue; }
                string? name = GltfExtras.Str(obj["name"]);
                if (name != null && name.StartsWith(prefix, StringComparison.Ordinal)
                    && int.TryParse(name.AsSpan(prefix.Length), out int e))
                    elems[i] = e;

                locals[i] = ReadNodeLocalMatrix(obj, out localTrans[i]);
                if (obj["children"] is JArray kids)
                {
                    foreach (var kv in kids)
                    {
                        int c = GltfExtras.Integer(kv, -1);
                        if (c >= 0 && c < count) parentIdx[c] = i;
                    }
                }
            }

            var skinnedNodes = new HashSet<int>();
            if (root["skins"] is JArray skins)
            {
                foreach (var sk in skins)
                {
                    if (sk?["joints"] is JArray joints)
                        foreach (var jv in joints)
                            skinnedNodes.Add(GltfExtras.Integer(jv, -1));
                }
            }

            var worlds = new Matrix4x4[count];
            var computed = new bool[count];
            Matrix4x4 ComputeWorld(int idx)
            {
                if (computed[idx]) return worlds[idx];
                computed[idx] = true;
                int p = parentIdx[idx];
                worlds[idx] = p >= 0 ? ComputeWorld(p) * locals[idx] : locals[idx];
                return worlds[idx];
            }
            for (int i = 0; i < count; i++) ComputeWorld(i);

            var result = new Dictionary<int, GltfBone>();
            for (int i = 0; i < count; i++)
            {
                if (elems[i] < 0) continue;
                int pe = -1;
                for (int p = parentIdx[i]; p >= 0; p = parentIdx[p])
                {
                    if (elems[p] >= 0) { pe = elems[p]; break; }
                }
                result[elems[i]] = new GltfBone(elems[i], pe, localTrans[i], locals[i], worlds[i], skinnedNodes.Contains(i));
            }
            return result;
        }

        private static Matrix4x4 ReadNodeLocalMatrix(JObject obj, out Vector3 trans)
        {
            if (obj["matrix"] is JArray mat && mat.Count == 16)
            {
                var m = new Matrix4x4();
                for (int col = 0; col < 4; col++)
                    m.SetColumn(col, new Vector4(
                        (float)(GltfExtras.Number(mat[col * 4 + 0]) ?? 0),
                        (float)(GltfExtras.Number(mat[col * 4 + 1]) ?? 0),
                        (float)(GltfExtras.Number(mat[col * 4 + 2]) ?? 0),
                        (float)(GltfExtras.Number(mat[col * 4 + 3]) ?? 0)));
                trans = new Vector3(m.m03, m.m13, m.m23);
                return m;
            }
            Vector3 t = Vector3.zero, s = Vector3.one;
            Quaternion r = Quaternion.identity;
            if (obj["translation"] is JArray ta && ta.Count == 3)
                t = new Vector3((float)(GltfExtras.Number(ta[0]) ?? 0), (float)(GltfExtras.Number(ta[1]) ?? 0), (float)(GltfExtras.Number(ta[2]) ?? 0));
            if (obj["rotation"] is JArray ra && ra.Count == 4)
                r = new Quaternion((float)(GltfExtras.Number(ra[0]) ?? 0), (float)(GltfExtras.Number(ra[1]) ?? 0), (float)(GltfExtras.Number(ra[2]) ?? 0), (float)(GltfExtras.Number(ra[3]) ?? 1));
            if (obj["scale"] is JArray sa && sa.Count == 3)
                s = new Vector3((float)(GltfExtras.Number(sa[0]) ?? 1), (float)(GltfExtras.Number(sa[1]) ?? 1), (float)(GltfExtras.Number(sa[2]) ?? 1));
            trans = t;
            return Matrix4x4.TRS(t, r, s);
        }

        private static string ReadGlbJson(string path)
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            if (reader.ReadUInt32() != 0x46546C67) return File.ReadAllText(path);
            if (reader.ReadUInt32() != 2) throw new InvalidDataException("Unsupported GLB version");
            long total = reader.ReadUInt32();
            int length = checked((int)reader.ReadUInt32());
            if (reader.ReadUInt32() != 0x4E4F534A || length > total - 20 || total != reader.BaseStream.Length)
                throw new InvalidDataException("Invalid GLB JSON chunk");
            return Encoding.UTF8.GetString(reader.ReadBytes(length));
        }
    }
}
