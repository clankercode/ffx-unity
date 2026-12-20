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
    /// (<c>R_low^-1 * R_high</c> in Unity character space) for joints whose local axes differ (jaw, fingers),
    /// and neutral rest-pose rotation repairs for unmatched face bones exported rolled in bind pose (e.g. Kimahri eyes).
    /// </summary>
    internal sealed class SkeletonRetargetMap
    {
        public readonly string LowModel, HighModel;
        /// <summary>High skeleton element -> low snapshot element (-1: leave at high model's rest pose).</summary>
        public readonly Dictionary<int, int> HighToLowElement = new();
        /// <summary>High skeleton element -> Unity-space offset matrix O_U = R_low_U^-1 * R_high_U (only when non-identity).</summary>
        public readonly Dictionary<int, Matrix4x4> HighOffsets = new();
        /// <summary>High skeleton element -> Unity-space local rest rotation override for unmatched bones with rolled bind pose.</summary>
        public readonly Dictionary<int, Quaternion> RestRotationOverrides = new();
        /// <summary>High skeleton element -> match kind ("exact", "chain", "jaw", "finger") for census and diagnostics.</summary>
        public readonly Dictionary<int, string> MatchKinds = new();
        /// <summary>Lane B176: high skeleton bind poses in game space (used when turning matches into a canonical <see cref="Animation.RigMap"/>).</summary>
        public readonly Dictionary<int, (Vector3 Position, Quaternion Rotation, bool Skinned)> HighBindPoses = new();
        public int HighBoneCount;
        public int HeadHighElement = -1, HeadLowElement = -1;
        public int JawHighElement = -1, JawLowElement = -1;
        public Quaternion LowJawRestLocal = Quaternion.identity;
        public Quaternion HighJawRestLocal = Quaternion.identity;
        public int ExactMatches, ChainMatches, FingerMatches, JawMatches, EyeballRestFixes, UnmatchedSkinned;
        /// <summary>
        /// Lane B570: whether the high model's skin carries the parts of each of the low model's pose sets
        /// (<see cref="HiddenParts.PoseParts"/>): a high bone mapped from a low bone only that set's parts weight is in the
        /// skin. Null for a low model without pose sets. HD Auron (<c>c103</c>): battle false (the free arm is bones only),
        /// field true (the arm tucked in his coat).
        /// </summary>
        public bool? BattleSetSkinned, FieldSetSkinned;

        /// <summary>
        /// Lane B570: the one pose set the high model's mesh carries, when it carries exactly one (a field-only HD Auron);
        /// null when it carries both, neither, or the low model has no pose sets: it then follows the pose it plays.
        /// </summary>
        public WalkModel.PoseSet? FixedPoseSet =>
            BattleSetSkinned == true && FieldSetSkinned == false ? WalkModel.PoseSet.Battle
            : BattleSetSkinned == false && FieldSetSkinned == true ? WalkModel.PoseSet.Field
            : null;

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
        internal readonly struct GltfBone
        {
            public readonly int Element;
            public readonly int ParentElement;
            public readonly Vector3 LocalTranslation;
            public readonly Quaternion LocalRotation;
            public readonly Matrix4x4 Local;
            public readonly Matrix4x4 World;
            public readonly bool Skinned;

            public GltfBone(int element, int parentElement, Vector3 localT, Quaternion localR, Matrix4x4 local, Matrix4x4 world, bool skinned)
            {
                Element = element;
                ParentElement = parentElement;
                LocalTranslation = localT;
                LocalRotation = localR;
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
                ulong poseParts = HiddenParts.PoseParts(lowModel);
                if (poseParts != 0UL)
                {
                    // lane B570: which pose set's parts the high model's skin carries (read once per pair, low models
                    // with pose sets only: Auron)
                    ulong battleParts = poseParts & ~HiddenParts.BattleDefault(lowModel);
                    ulong fieldParts = poseParts & HiddenParts.BattleDefault(lowModel);
                    // review B570: a skin this reader cannot take (a mod's glb) leaves the sets unknown (null: the walker
                    // follows the clip it plays), never the whole bone match null
                    try { SetPoseSetsSkinned(map, ReadSkinBonesByModel(lowGlbPath), battleParts, fieldParts); }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"ffx model-detail: retarget {lowModel}->{highModel}: pose sets unread: {e.Message}");
                    }
                }
                Debug.Log(
                    $"ffx model-detail: retarget {lowModel}->{highModel}: exact={map.ExactMatches}, chain={map.ChainMatches}, " +
                    $"fingers={map.FingerMatches}, jaw={map.JawMatches} (H[{map.JawHighElement}]<-L[{map.JawLowElement}]), " +
                    $"eye_rest_fix={map.EyeballRestFixes}, unmatched_skinned={map.UnmatchedSkinned}" +
                    (map.BattleSetSkinned != null
                        ? $", pose sets skinned battle={map.BattleSetSkinned} field={map.FieldSetSkinned} fixed={map.FixedPoseSet?.ToString() ?? "none"}"
                        : ""));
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

        internal static SkeletonRetargetMap BuildFromBones(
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
                    map.MatchKinds[h] = "exact";
                    usedLow.Add(bestLow);
                    map.ExactMatches++;
                }
            }

            // Pass 2: structural child-chain match (solves Auron c003->c103 left shoulder and Seymour c008->c108 head/hair
            // chains whose parent differs by a bind rotation while downstream bone lengths and local axes match).
            // Lane B158: require compatible local orientation (rotDot > 0.95) so 90-180 deg flipped thumb/finger roots
            // are never stolen without rest-frame offsets.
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
                        if (rotDot < 0.95f) continue;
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
                        map.MatchKinds[h] = "chain";
                        usedLow.Add(bestLow);
                        map.ChainMatches++;
                        progress = true;
                    }
                }
            }

            // Pass 3: Detect head + face root, repair rolled eyeball bind-pose rotations (e.g. Kimahri c104 45/49),
            // and map the high-poly jaw bone to the low-poly jaw bone (option point 13).
            int headHigh = FindHeadHigh(map, highBones, highChildren, highOrder);
            int faceRoot = -1;
            if (headHigh >= 0)
            {
                map.HeadHighElement = headHigh;
                map.HeadLowElement = map.HighToLowElement[headHigh];
                faceRoot = FindFaceRoot(headHigh, map, highBones, highChildren);
                if (faceRoot >= 0)
                    TryRepairEyeballRest(map, faceRoot, highBones, highChildren);
                if (retargetJaw)
                    TryMapJaw(map, headHigh, faceRoot, lowBones, highBones, lowChildren, highChildren, usedLow);
            }

            // Pass 4 (optional): Chain-coherent finger retargeting for both hands (excluding the head subtree).
            if (retargetFingers)
                TryMapFingers(map, headHigh, lowBones, highBones, lowChildren, highChildren, highOrder);

            foreach (var kv in highBones)
            {
                if (kv.Key + 1 > map.HighBoneCount) map.HighBoneCount = kv.Key + 1;
                map.HighBindPoses[kv.Key] = (WorldPos(kv.Value.World), kv.Value.World.rotation, kv.Value.Skinned);
                if (kv.Value.Skinned && !map.HighToLowElement.ContainsKey(kv.Key))
                    map.UnmatchedSkinned++;
            }

            return map;
        }

        /// <summary>
        /// Lane B176: turns <see cref="ModelRetarget"/>'s <c>c00x -&gt; c10x</c> matches into a validated canonical
        /// <see cref="Animation.RigMap"/> for the <c>c10x</c> model (the same type and checks as <c>&lt;model&gt;.rig.json</c>).
        /// Preserves B158's midline <c>faceRoot</c> Head and Jaw (never a legacy dummy jaw), maps sockets, and carries
        /// over <c>Eyelid.*</c> / <c>Tail</c> / <c>Hair.*</c> / <c>Cloth.*</c> chains when <paramref name="importedHighMap"/>
        /// is available.
        /// </summary>
        internal static Animation.RigMap? BuildRigMap(
            SkeletonRetargetMap map,
            Animation.RigMap gameMap,
            Animation.RigMap? importedHighMap,
            out string error)
        {
            error = "";
            if (map == null || gameMap == null) { error = "missing match or game rig map"; return null; }

            int boneCount = Math.Max(map.HighBoneCount, importedHighMap != null ? importedHighMap.BoneCount : 0);
            if (boneCount <= 0)
            {
                foreach (var kv in map.HighToLowElement)
                    if (kv.Key + 1 > boneCount) boneCount = kv.Key + 1;
            }
            if (boneCount <= 0) { error = "no high skeleton elements"; return null; }

            // Reverse lookup: low element -> best matched high element (exact > chain > jaw > finger, skinned preferred, lowest id).
            var lowToHigh = new Dictionary<int, int>();
            var lowToRank = new Dictionary<int, int>();
            foreach (var kv in map.HighToLowElement)
            {
                int h = kv.Key, l = kv.Value;
                if (h < 0 || h >= boneCount) continue;
                int rank = MatchRank(map, h);
                if (!lowToHigh.TryGetValue(l, out int curH) || rank > lowToRank[l] || (rank == lowToRank[l] && h < curH))
                {
                    lowToHigh[l] = h;
                    lowToRank[l] = rank;
                }
            }

            var bones = new List<Animation.RigMap.Bone>(gameMap.Bones.Length + 2);
            var addedBones = new HashSet<string>(StringComparer.Ordinal);
            foreach (var gb in gameMap.Bones)
            {
                int h = -1;
                if (gb.Name == Animation.CanonicalRig.Head && map.HeadHighElement >= 0 && map.HeadHighElement < boneCount)
                    h = map.HeadHighElement;
                else if (gb.Name == Animation.CanonicalRig.Jaw && map.JawHighElement >= 0 && map.JawHighElement < boneCount)
                    h = map.JawHighElement;
                else if (lowToHigh.TryGetValue(gb.Element, out int mh))
                    h = mh;

                if (h >= 0)
                {
                    Vector3 pos = gb.RestPosition;
                    Quaternion rot = gb.RestRotation;
                    if (map.HighBindPoses.TryGetValue(h, out var bp)) { pos = bp.Position; rot = bp.Rotation; }
                    else if (importedHighMap != null && importedHighMap.TryBone(gb.Name, out var ihb) && ihb.Element == h)
                    { pos = ihb.RestPosition; rot = ihb.RestRotation; }
                    bones.Add(new Animation.RigMap.Bone(gb.Name, h, pos, rot));
                    addedBones.Add(gb.Name);
                }
                else if (importedHighMap != null && importedHighMap.TryBone(gb.Name, out var fallback)
                    && fallback.Element >= 0 && fallback.Element < boneCount)
                {
                    bones.Add(fallback);
                    addedBones.Add(gb.Name);
                }
            }
            if (importedHighMap != null)
            {
                foreach (var hb in importedHighMap.Bones)
                {
                    if (!addedBones.Contains(hb.Name) && hb.Element >= 0 && hb.Element < boneCount)
                    {
                        bones.Add(hb);
                        addedBones.Add(hb.Name);
                    }
                }
            }

            var sockets = new List<Animation.RigMap.Socket>(gameMap.Sockets.Length + 2);
            var addedSockets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var gs in gameMap.Sockets)
            {
                if (gs.Name == Animation.CanonicalRig.SocketJaw && map.JawHighElement >= 0 && map.JawHighElement < boneCount)
                {
                    Vector3 off = importedHighMap != null && importedHighMap.TrySocket(gs.Name, out var ihs) ? ihs.Offset : gs.Offset;
                    int kind = importedHighMap != null && importedHighMap.TrySocket(gs.Name, out var ihs2) ? ihs2.Kind : gs.Kind;
                    sockets.Add(new Animation.RigMap.Socket(gs.Name, gs.Point, kind, map.JawHighElement, off));
                    addedSockets.Add(gs.Name);
                }
                else if (importedHighMap != null && importedHighMap.TrySocket(gs.Name, out var hs)
                    && hs.Element >= 0 && hs.Element < boneCount)
                {
                    sockets.Add(hs);
                    addedSockets.Add(gs.Name);
                }
                else if (gs.Name == Animation.CanonicalRig.SocketHead && map.HeadHighElement >= 0 && map.HeadHighElement < boneCount)
                {
                    sockets.Add(new Animation.RigMap.Socket(gs.Name, gs.Point, gs.Kind, map.HeadHighElement, gs.Offset));
                    addedSockets.Add(gs.Name);
                }
                else if (lowToHigh.TryGetValue(gs.Element, out int sh))
                {
                    sockets.Add(new Animation.RigMap.Socket(gs.Name, gs.Point, gs.Kind, sh, gs.Offset));
                    addedSockets.Add(gs.Name);
                }
            }
            if (importedHighMap != null)
            {
                foreach (var hs in importedHighMap.Sockets)
                {
                    if (!addedSockets.Contains(hs.Name) && hs.Element >= 0 && hs.Element < boneCount)
                    {
                        sockets.Add(hs);
                        addedSockets.Add(hs.Name);
                    }
                }
            }

            Animation.RigMap.Chain[] chains;
            if (importedHighMap != null && importedHighMap.Chains.Length > 0)
            {
                var validChains = new List<Animation.RigMap.Chain>(importedHighMap.Chains.Length);
                foreach (var c in importedHighMap.Chains)
                {
                    bool ok = c.Elements.Length > 0;
                    for (int i = 0; ok && i < c.Elements.Length; i++)
                        if (c.Elements[i] < 0 || c.Elements[i] >= boneCount) ok = false;
                    if (ok) validChains.Add(c);
                }
                chains = validChains.ToArray();
            }
            else
            {
                var mappedChains = new List<Animation.RigMap.Chain>(gameMap.Chains.Length);
                foreach (var gc in gameMap.Chains)
                {
                    var elems = new List<int>(gc.Elements.Length);
                    foreach (int le in gc.Elements)
                        if (lowToHigh.TryGetValue(le, out int he)) elems.Add(he);
                    if (elems.Count > 0) mappedChains.Add(new Animation.RigMap.Chain(gc.Name, elems.ToArray()));
                }
                chains = mappedChains.ToArray();
            }

            float height = importedHighMap != null && importedHighMap.Height > 0f ? importedHighMap.Height : gameMap.Height;
            float feetY = importedHighMap != null ? importedHighMap.FeetY : gameMap.FeetY;
            float hipsHeight = importedHighMap != null && importedHighMap.HipsHeight > 0f ? importedHighMap.HipsHeight : gameMap.HipsHeight;
            return Animation.RigMap.Create(
                map.HighModel, gameMap.Kind, "model-retarget", boneCount,
                height, feetY, hipsHeight, bones.ToArray(), chains, sockets.ToArray(), out error);
        }

        private static int MatchRank(SkeletonRetargetMap map, int highElem)
        {
            int kindRank = 0;
            if (map.MatchKinds.TryGetValue(highElem, out var kind))
            {
                kindRank = kind switch
                {
                    "exact" => 40,
                    "chain" => 30,
                    "jaw" => 20,
                    "finger" => 10,
                    _ => 0,
                };
            }
            bool skinned = map.HighBindPoses.TryGetValue(highElem, out var bp) && bp.Skinned;
            return kindRank + (skinned ? 1 : 0);
        }

        private static int FindHeadHigh(
            SkeletonRetargetMap map,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> highChildren,
            List<int> highOrder)
        {
            // Head is midline (|x| < 0.6), non-root, and directly parents the rich facial rig (faceRoot owning
            // >= 20 unmatched skinned descendants; wrists and torso bones are never mistaken for the head).
            int headHigh = -1;
            foreach (int h in highOrder)
            {
                if (!map.HighToLowElement.ContainsKey(h)) continue;
                if (highBones[h].ParentElement < 0) continue;
                if (Mathf.Abs(WorldPos(highBones[h].World).x) > 0.6f) continue;
                if (FindFaceRoot(h, map, highBones, highChildren) < 0) continue;
                int cnt = CountUnmatchedSkinnedDescendants(h, highBones, highChildren, map.HighToLowElement);
                if (cnt >= 24)
                    headHigh = h;
            }
            return headHigh;
        }

        private static int FindFaceRoot(
            int headHigh,
            SkeletonRetargetMap map,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> highChildren)
        {
            if (!highChildren.TryGetValue(headHigh, out var kids)) return -1;
            int best = -1;
            int bestCount = 19;
            foreach (int k in kids)
            {
                if (map.HighToLowElement.ContainsKey(k) || !highBones[k].Skinned) continue;
                int cnt = CountUnmatchedSkinnedDescendants(k, highBones, highChildren, map.HighToLowElement);
                if (cnt > bestCount)
                {
                    bestCount = cnt;
                    best = k;
                }
            }
            return best;
        }

        /// <summary>
        /// Lane B158: FFX high-detail eyeball gimbals share the pattern <c>faceRoot -> eyeYaw -> eyePitch -> eyeball</c>,
        /// where <c>eyePitch</c> sits at zero translation with a ~90 deg Y local rotation and neutral <c>eyeYaw</c> is its
        /// exact inverse. When a model is exported with <c>eyeYaw</c> rolled in bind pose (Kimahri <c>c104</c> elements
        /// 45/49, rolled 129.3 deg around X so pupils face into the skull until animated), override its rest rotation back
        /// to neutral look-forward.
        /// </summary>
        private static void TryRepairEyeballRest(
            SkeletonRetargetMap map,
            int faceRoot,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> highChildren)
        {
            if (!highChildren.TryGetValue(faceRoot, out var kids)) return;
            foreach (int a in kids)
            {
                if (map.HighToLowElement.ContainsKey(a)) continue;
                if (!highChildren.TryGetValue(a, out var akids) || akids.Count != 1) continue;
                int b = akids[0];
                var bb = highBones[b];
                if (bb.LocalTranslation.magnitude > 0.02f) continue;
                if (!highChildren.TryGetValue(b, out var bkids)) continue;
                bool hasSkinnedEye = false;
                for (int i = 0; i < bkids.Count; i++)
                {
                    if (highBones[bkids[i]].Skinned) { hasSkinnedEye = true; break; }
                }
                if (!hasSkinnedEye) continue;

                Quaternion qb = bb.LocalRotation;
                if (Mathf.Abs(qb.x) >= 0.05f || Mathf.Abs(qb.z) >= 0.05f
                    || Mathf.Abs(qb.y) <= 0.65f || Mathf.Abs(qb.w) <= 0.65f)
                    continue;

                Quaternion invQb = Quaternion.Inverse(qb);
                if (Quaternion.Angle(highBones[a].LocalRotation, invQb) > 10f)
                {
                    map.RestRotationOverrides[a] = MirrorX(invQb);
                    map.EyeballRestFixes++;
                }
            }
        }

        private static void TryMapJaw(
            SkeletonRetargetMap map,
            int headHigh,
            int faceRoot,
            Dictionary<int, GltfBone> lowBones,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> lowChildren,
            Dictionary<int, List<int>> highChildren,
            HashSet<int> usedLow)
        {
            int headLow = map.HighToLowElement[headHigh];

            // Low-model jaw (option point 13) is a midline skinned leaf descendant of headLow.
            // Allow candidates even if Pass 1/2 matched them to a legacy dummy bone outside faceRoot (Auron 47, Kimahri 18, Lulu 177).
            var lowJawCandidates = new List<int>();
            var lowHeadDesc = new List<int>();
            CollectDescendants(headLow, lowChildren, lowHeadDesc);
            foreach (int l in lowHeadDesc)
            {
                if (l == headLow || !lowBones[l].Skinned) continue;
                if (lowChildren.TryGetValue(l, out var lkids) && lkids.Count > 0) continue;
                if (Mathf.Abs(WorldPos(lowBones[l].World).x) > 0.3f) continue;
                lowJawCandidates.Add(l);
            }
            if (lowJawCandidates.Count == 0) return;

            // High-model jaw is a midline skinned child of faceRoot that owns >= 2 skinned descendants (lower lip/chin/teeth).
            var highJawCandidates = new List<int>();
            if (faceRoot >= 0 && highChildren.TryGetValue(faceRoot, out var fkids))
            {
                foreach (int hj in fkids)
                {
                    if (map.HighToLowElement.ContainsKey(hj) || !highBones[hj].Skinned) continue;
                    if (Mathf.Abs(WorldPos(highBones[hj].World).x) > 0.15f) continue;
                    if (CountUnmatchedSkinnedDescendants(hj, highBones, highChildren, map.HighToLowElement) >= 2)
                        highJawCandidates.Add(hj);
                }
            }
            if (highJawCandidates.Count == 0)
            {
                var fallback = new List<int>();
                CollectDescendants(headHigh, highChildren, fallback);
                foreach (int hj in fallback)
                {
                    if (hj == headHigh || map.HighToLowElement.ContainsKey(hj) || !highBones[hj].Skinned) continue;
                    if (Mathf.Abs(WorldPos(highBones[hj].World).x) <= 0.15f)
                        highJawCandidates.Add(hj);
                }
            }

            int bestHigh = -1;
            int bestLow = -1;
            float bestDist = 0.60f;
            foreach (int hj in highJawCandidates)
            {
                Vector3 hp = WorldPos(highBones[hj].World);
                foreach (int lj in lowJawCandidates)
                {
                    float d = Vector3.Distance(hp, WorldPos(lowBones[lj].World));
                    if (d < bestDist && MinAxisDot(lowBones[lj].World, highBones[hj].World) < -0.5f)
                    {
                        bestDist = d;
                        bestHigh = hj;
                        bestLow = lj;
                    }
                }
            }

            if (bestHigh >= 0 && bestLow >= 0)
            {
                // Release any legacy dummy bone outside faceRoot that stole bestLow in Pass 1/2.
                if (faceRoot >= 0)
                {
                    var faceSet = new HashSet<int>();
                    var faceList = new List<int>();
                    CollectDescendants(faceRoot, highChildren, faceList);
                    for (int i = 0; i < faceList.Count; i++) faceSet.Add(faceList[i]);

                    var stale = new List<int>();
                    foreach (var kv in map.HighToLowElement)
                    {
                        if (kv.Value == bestLow && !faceSet.Contains(kv.Key))
                            stale.Add(kv.Key);
                    }
                    foreach (int oldH in stale)
                    {
                        if (map.MatchKinds.TryGetValue(oldH, out var mk))
                        {
                            if (mk == "exact") map.ExactMatches--;
                            else if (mk == "chain") map.ChainMatches--;
                        }
                        map.HighToLowElement.Remove(oldH);
                        map.HighOffsets.Remove(oldH);
                        map.MatchKinds.Remove(oldH);
                    }
                }

                map.HighToLowElement[bestHigh] = bestLow;
                map.MatchKinds[bestHigh] = "jaw";
                map.JawHighElement = bestHigh;
                map.JawLowElement = bestLow;
                map.LowJawRestLocal = MirrorX((lowBones[headLow].World.inverse * lowBones[bestLow].World).rotation);
                map.HighJawRestLocal = MirrorX(highBones[bestHigh].LocalRotation);
                usedLow.Add(bestLow);
                // Compute jaw rest offset in head-local space (mirroring TryMapFingers' wrist-local offset) so models
                // whose high/low heads differ slightly in bind pose (e.g. Seymour c008->c108: 10.55 deg) keep 0.0 deg
                // jaw-to-faceRoot rest error.
                Matrix4x4 lowInHead = lowBones[headLow].World.inverse * lowBones[bestLow].World;
                Matrix4x4 highInHead = highBones[headHigh].World.inverse * highBones[bestHigh].World;
                SetOffsetIfNeeded(map, bestHigh, lowInHead, highInHead);
                map.JawMatches++;
            }
        }

        private static void TryMapFingers(
            SkeletonRetargetMap map,
            int headHigh,
            Dictionary<int, GltfBone> lowBones,
            Dictionary<int, GltfBone> highBones,
            Dictionary<int, List<int>> lowChildren,
            Dictionary<int, List<int>> highChildren,
            List<int> highOrder)
        {
            var wrists = new List<(int HighWrist, int LowWrist)>();
            foreach (int h in highOrder)
            {
                if (!map.HighToLowElement.TryGetValue(h, out int l)) continue;
                if (headHigh >= 0 && (h == headHigh || IsDescendant(h, headHigh, highBones))) continue;

                int unmatchedHigh = CountUnmatchedSkinnedDescendants(h, highBones, highChildren, map.HighToLowElement);
                if (unmatchedHigh < 12 || unmatchedHigh > 28) continue;

                bool childHasAll = false;
                int fingerChainRoots = 0;
                if (highChildren.TryGetValue(h, out var kids))
                {
                    foreach (int k in kids)
                    {
                        if (map.HighToLowElement.ContainsKey(k))
                        {
                            if (CountUnmatchedSkinnedDescendants(k, highBones, highChildren, map.HighToLowElement) == unmatchedHigh)
                            { childHasAll = true; break; }
                        }
                        else if (highBones[k].Skinned)
                        {
                            int chainCount = 1 + CountUnmatchedSkinnedDescendants(k, highBones, highChildren, map.HighToLowElement);
                            if (chainCount >= 2) fingerChainRoots++;
                        }
                    }
                }
                if (childHasAll || fingerChainRoots < 4) continue;
                wrists.Add((h, l));
            }

            // Build set of low bones already matched to a SKINNED high bone (e.g. Kimahri grip bones 35..39 / 62..66)
            // so finger chains never mix with weapon-grip bones.
            var lowMatchedToSkinnedHigh = new HashSet<int>();
            foreach (var kv in map.HighToLowElement)
            {
                if (highBones.TryGetValue(kv.Key, out var hb) && hb.Skinned)
                    lowMatchedToSkinnedHigh.Add(kv.Value);
            }

            foreach (var (hw, lw) in wrists)
            {
                var lowDescAll = new List<int>();
                CollectDescendants(lw, lowChildren, lowDescAll);

                var lowFingerSet = new HashSet<int>();
                foreach (int x in lowDescAll)
                {
                    if (x == lw || !lowBones[x].Skinned || lowMatchedToSkinnedHigh.Contains(x)) continue;
                    // Exclude intermediate palm hub that splits into >= 3 skinned finger chains (Auron 56/104).
                    int skKids = 0;
                    if (lowChildren.TryGetValue(x, out var lkids))
                    {
                        for (int i = 0; i < lkids.Count; i++)
                            if (lowBones[lkids[i]].Skinned) skKids++;
                    }
                    if (skKids >= 3) continue;
                    lowFingerSet.Add(x);
                }

                var lowChains = new List<List<int>>();
                foreach (int l in lowDescAll)
                {
                    if (!lowFingerSet.Contains(l) || lowFingerSet.Contains(lowBones[l].ParentElement)) continue;
                    var chain = new List<int> { l };
                    int cur = l;
                    while (lowChildren.TryGetValue(cur, out var nextKids))
                    {
                        int next = -1;
                        for (int i = 0; i < nextKids.Count; i++)
                        {
                            if (lowFingerSet.Contains(nextKids[i])) { next = nextKids[i]; break; }
                        }
                        if (next < 0) break;
                        chain.Add(next);
                        cur = next;
                    }
                    lowChains.Add(chain);
                }
                if (lowChains.Count == 0) continue;

                Matrix4x4 lowWristInv = lowBones[lw].World.inverse;
                Matrix4x4 highWristInv = highBones[hw].World.inverse;

                if (!highChildren.TryGetValue(hw, out var hkids)) continue;
                foreach (int k in hkids)
                {
                    if (map.HighToLowElement.ContainsKey(k) || !highBones[k].Skinned) continue;
                    var sub = new List<int>();
                    CollectDescendants(k, highChildren, sub);
                    var highChain = new List<int>();
                    foreach (int h in highOrder)
                    {
                        if (sub.Contains(h) && highBones[h].Skinned && !map.HighToLowElement.ContainsKey(h))
                            highChain.Add(h);
                    }
                    if (highChain.Count < 2) continue;

                    // Pair this entire high finger chain to the closest low finger chain at the knuckle/root.
                    Vector3 hp0 = WorldPos(highWristInv * highBones[highChain[0]].World);
                    List<int>? bestLowChain = null;
                    float bestRootDist = float.MaxValue;
                    for (int ci = 0; ci < lowChains.Count; ci++)
                    {
                        var lc = lowChains[ci];
                        float d = Vector3.Distance(hp0, WorldPos(lowWristInv * lowBones[lc[0]].World));
                        if (d < bestRootDist)
                        {
                            bestRootDist = d;
                            bestLowChain = lc;
                        }
                    }
                    if (bestLowChain == null) continue;

                    // Map phalanxes monotonically along the paired low chain so no finger ever folds back or mixes chains.
                    int minLowIdx = 0;
                    for (int hi = 0; hi < highChain.Count; hi++)
                    {
                        int h = highChain[hi];
                        Matrix4x4 highInWrist = highWristInv * highBones[h].World;
                        int li = 0;
                        if (bestLowChain.Count > 1 && hi > 1)
                        {
                            Vector3 hp = WorldPos(highInWrist);
                            float bestD = float.MaxValue;
                            li = minLowIdx;
                            for (int idx = minLowIdx; idx < bestLowChain.Count; idx++)
                            {
                                float d = Vector3.Distance(hp, WorldPos(lowWristInv * lowBones[bestLowChain[idx]].World));
                                if (d < bestD) { bestD = d; li = idx; }
                            }
                            if (li > minLowIdx) minLowIdx = li;
                        }

                        int l = bestLowChain[li];
                        Matrix4x4 lowInWrist = lowWristInv * lowBones[l].World;
                        map.HighToLowElement[h] = l;
                        map.MatchKinds[h] = "finger";
                        SetOffsetIfNeeded(map, h, lowInWrist, highInWrist);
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

        /// <summary>Conjugates a quaternion by Mirror = diag(-1, 1, 1, 1), matching glTFast's glTF-to-Unity axis flip.</summary>
        internal static Quaternion MirrorX(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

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
            foreach (var list in children.Values) list.Sort();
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

        internal static Dictionary<int, GltfBone> ReadGltfSkeleton(string glbPath) =>
            ReadGltfSkeletonJson(ReadGlbJson(glbPath));

        internal static Dictionary<int, GltfBone> ReadGltfSkeletonJson(string json) =>
            ReadGltfSkeleton(JObject.Parse(json));

        private static Dictionary<int, GltfBone> ReadGltfSkeleton(JObject root)
        {
            var nodes = root["nodes"] as JArray;
            if (nodes == null || nodes.Count == 0) return new Dictionary<int, GltfBone>();

            int count = nodes.Count;
            var parentIdx = new int[count];
            for (int i = 0; i < count; i++) parentIdx[i] = -1;
            var locals = new Matrix4x4[count];
            var localTrans = new Vector3[count];
            var localRots = new Quaternion[count];
            var elems = new int[count];
            var primaries = new bool[count];

            for (int i = 0; i < count; i++)
            {
                elems[i] = -1;
                localRots[i] = Quaternion.identity;
                if (nodes[i] is not JObject obj) { locals[i] = Matrix4x4.identity; continue; }
                string? name = GltfExtras.Str(obj["name"]);
                if (StateView3D.BoneDriver.TryParseSkeletonElement(name, out int e, out bool primary))
                {
                    elems[i] = e;
                    primaries[i] = primary;
                }

                locals[i] = ReadNodeLocalMatrix(obj, out localTrans[i], out localRots[i]);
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
            var chosenPrimary = new Dictionary<int, bool>();
            for (int i = 0; i < count; i++)
            {
                if (elems[i] < 0) continue;
                int elem = elems[i];
                bool isPrimary = primaries[i];
                bool isSkinned = skinnedNodes.Contains(i);
                if (result.TryGetValue(elem, out var existing))
                {
                    bool existingPrimary = chosenPrimary[elem];
                    if (existingPrimary && !isPrimary) continue;
                    if (existingPrimary == isPrimary && (existing.Skinned || !isSkinned)) continue;
                }
                int pe = -1;
                for (int p = parentIdx[i]; p >= 0; p = parentIdx[p])
                {
                    if (elems[p] >= 0) { pe = elems[p]; break; }
                }
                result[elem] = new GltfBone(elem, pe, localTrans[i], localRots[i], locals[i], worlds[i], isSkinned);
                chosenPrimary[elem] = isPrimary;
            }
            return result;
        }

        private static Matrix4x4 ReadNodeLocalMatrix(JObject obj, out Vector3 trans, out Quaternion rot)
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
                rot = m.rotation;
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
            rot = r;
            return Matrix4x4.TRS(t, r, s);
        }

        /// <summary>
        /// Lane B570: records on <paramref name="map"/> whether the high model's skin carries each pose set's parts. A set's
        /// parts are the low models in its mask; its own bones are those only its parts weigh (in
        /// <paramref name="lowBonesByModel"/>: low model id to the elements its skin weights, none of another model's). The
        /// set is skinned when a high bone mapped from one of them is in the high model's skin; unknown (null) when the set
        /// has no bones of its own.
        /// </summary>
        internal static void SetPoseSetsSkinned(SkeletonRetargetMap map, Dictionary<int, HashSet<int>> lowBonesByModel,
            ulong battleParts, ulong fieldParts)
        {
            map.BattleSetSkinned = SetSkinned(map, lowBonesByModel, battleParts);
            map.FieldSetSkinned = SetSkinned(map, lowBonesByModel, fieldParts);
        }

        private static bool? SetSkinned(SkeletonRetargetMap map, Dictionary<int, HashSet<int>> lowBonesByModel, ulong parts)
        {
            if (parts == 0UL) return null;
            var own = new HashSet<int>();
            foreach (var kv in lowBonesByModel)
                if (kv.Key >= 0 && kv.Key < 64 && (parts & (1UL << kv.Key)) != 0UL)
                    own.UnionWith(kv.Value);
            foreach (var kv in lowBonesByModel)
                if (!(kv.Key >= 0 && kv.Key < 64 && (parts & (1UL << kv.Key)) != 0UL))
                    own.ExceptWith(kv.Value);
            if (own.Count == 0) return null;
            foreach (var kv in map.HighToLowElement)
                if (own.Contains(kv.Value) && map.HighBindPoses.TryGetValue(kv.Key, out var bp) && bp.Skinned)
                    return true;
            return false;
        }

        /// <summary>
        /// Lane B570: the elements each model id (<c>ffx_model_id</c> of a primitive) of <paramref name="glbPath"/> weighs
        /// in its skin. Empty when the file has none.
        /// </summary>
        internal static Dictionary<int, HashSet<int>> ReadSkinBonesByModel(string glbPath)
        {
            var result = new Dictionary<int, HashSet<int>>();
            HighDetailClothRetarget.ReadGlb(glbPath, out JObject root, out byte[] bin);
            if (root["nodes"] is not JArray nodes || root["meshes"] is not JArray meshes || root["skins"] is not JArray skins)
                return result;
            foreach (var nv in nodes)
            {
                if (nv is not JObject node) continue;
                int meshIdx = GltfExtras.Integer(node["mesh"], -1), skinIdx = GltfExtras.Integer(node["skin"], -1);
                if ((uint)meshIdx >= (uint)meshes.Count || (uint)skinIdx >= (uint)skins.Count) continue;
                if (skins[skinIdx]?["joints"] is not JArray joints || meshes[meshIdx]?["primitives"] is not JArray prims) continue;
                var jointElements = new int[joints.Count];
                for (int j = 0; j < joints.Count; j++)
                {
                    int ni = GltfExtras.Integer(joints[j], -1);
                    jointElements[j] = (uint)ni < (uint)nodes.Count
                        && StateView3D.BoneDriver.TryParseSkeletonElement(GltfExtras.Str(nodes[ni]?["name"]), out int e) ? e : -1;
                }
                foreach (var pv in prims)
                {
                    if (pv is not JObject prim || prim["attributes"] is not JObject attrs) continue;
                    int model = GltfExtras.Integer(prim["extras"]?["ffx_model_id"], -1);
                    if (model < 0) continue;
                    var jts = HighDetailClothRetarget.ReadJoints4(root, bin, GltfExtras.Integer(attrs["JOINTS_0"], -1));
                    var wts = HighDetailClothRetarget.ReadVec4(root, bin, GltfExtras.Integer(attrs["WEIGHTS_0"], -1));
                    if (jts.Length != 4 * wts.Length) continue;
                    if (!result.TryGetValue(model, out var set)) result[model] = set = new HashSet<int>();
                    for (int v = 0; v < wts.Length; v++)
                        for (int k = 0; k < 4; k++)
                        {
                            if (!(wts[v][k] > 0f)) continue;
                            int j = jts[4 * v + k];
                            if ((uint)j < (uint)jointElements.Length && jointElements[j] >= 0) set.Add(jointElements[j]);
                        }
                }
            }
            return result;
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
