// FFXU (lane B382): retargets an FFX ReserveIdle.Clip onto a canonically-mapped replacement skeleton
// (such as FFX-2 Yuna x2_c001 / Rikku x2_c026) and resolves FFX weapon/armour attachment frames on it.
// Pure C#, IL2CPP-safe, zero per-frame allocations.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.ModelDetail;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// Cached bone parent hierarchy and rest bone lengths of a game skeleton (read once from its GLB JSON chunk),
    /// used to run forward kinematics on a <see cref="ReserveIdle.Clip"/> for canonical retargeting.
    /// </summary>
    internal sealed class GameSkeletonTopology
    {
        public readonly int[] Parents;
        public readonly int[] Order;
        public readonly float[] BoneLengths;

        private static readonly Dictionary<string, GameSkeletonTopology?> Cache =
            new Dictionary<string, GameSkeletonTopology?>(StringComparer.OrdinalIgnoreCase);

        public GameSkeletonTopology(int[] parents, int[] order, float[] boneLengths)
        {
            Parents = parents;
            Order = order;
            BoneLengths = boneLengths;
        }

        public static GameSkeletonTopology? Load(string gameModel, string? glbPath)
        {
            if (string.IsNullOrEmpty(gameModel)) return null;
            if (Cache.TryGetValue(gameModel, out var cached)) return cached;
            if (string.IsNullOrEmpty(glbPath)) return null;
            try
            {
                var bones = ModelRetarget.ReadGltfSkeleton(glbPath!);
                if (bones.Count == 0)
                {
                    Cache[gameModel] = null;
                    return null;
                }
                var topo = FromGltfBones(bones);
                Cache[gameModel] = topo;
                return topo;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ffx retarget-clip: could not read skeleton for {gameModel}: {e.Message}");
                Cache[gameModel] = null;
                return null;
            }
        }

        public static GameSkeletonTopology FromGltfBones(Dictionary<int, ModelRetarget.GltfBone> bones)
        {
            int maxElem = -1;
            foreach (var kv in bones)
                if (kv.Key > maxElem) maxElem = kv.Key;
            int count = maxElem + 1;
            var parents = new int[count];
            var lengths = new float[count];
            for (int i = 0; i < count; i++) parents[i] = -1;
            foreach (var kv in bones)
            {
                int e = kv.Key;
                if (e < 0 || e >= count) continue;
                int p = kv.Value.ParentElement;
                parents[e] = p >= 0 && p < count && p != e ? p : -1;
                lengths[e] = kv.Value.LocalTranslation.magnitude;
            }
            return FromParents(parents, lengths);
        }

        public static GameSkeletonTopology FromParents(int[] parents, float[]? boneLengths = null)
        {
            int count = parents.Length;
            var lengths = boneLengths != null && boneLengths.Length == count ? boneLengths : new float[count];
            var state = new byte[count]; // 0=unvisited, 1=visiting, 2=visited
            var order = new List<int>(count);

            void Visit(int e)
            {
                if ((uint)e >= (uint)count || state[e] != 0) return;
                state[e] = 1;
                int p = parents[e];
                if (p >= 0 && p < count && state[p] == 0) Visit(p);
                state[e] = 2;
                order.Add(e);
            }

            for (int e = 0; e < count; e++) Visit(e);
            return new GameSkeletonTopology(parents, order.ToArray(), lengths);
        }

        internal static void ResetForTest() => Cache.Clear();
    }

    /// <summary>
    /// Evaluates an FFX <see cref="ReserveIdle.Clip"/> through a <see cref="RetargetRig"/> onto a replacement model
    /// (<c>x2_c001</c>, <c>x2_c026</c>, etc.) and resolves FFX weapon/armour attachment frames on the posed skeleton.
    /// Shared by <see cref="UI.PartyPicker.PartyPickerStage"/> and <see cref="StateView3D"/> reserve swap portraits.
    /// </summary>
    internal sealed class RetargetClipPose
    {
        private const float FollowLengthTolerance = 0.05f;
        private static readonly quaternion HalfTurnZ = new quaternion(0f, 0f, 1f, 0f);

        public readonly RetargetRig Rig;
        public readonly GameSkeletonTopology Topology;

        private readonly Vector3[] _gamePos;
        private readonly Quaternion[] _gameRot;
        private readonly Vector3[] _gameScale;
        private readonly bool[] _gameValid;
        private readonly RetargetElement[] _elements;
        private readonly float3[] _shownPos;
        private readonly quaternion[] _shownRot;
        private readonly float3[] _shownScale;
        private readonly Dictionary<int, int> _boneOfElement;
        private readonly Dictionary<int, int> _viaCache = new Dictionary<int, int>();
        private bool _evaluated;

        public RetargetClipPose(RetargetRig rig, GameSkeletonTopology topology)
        {
            Rig = rig;
            Topology = topology;
            int gCount = topology.Parents.Length;
            _gamePos = new Vector3[gCount];
            _gameRot = new Quaternion[gCount];
            _gameScale = new Vector3[gCount];
            _gameValid = new bool[gCount];
            _elements = new RetargetElement[rig.Elements.Length];
            int bCount = rig.Bones.Length;
            _shownPos = new float3[bCount];
            _shownRot = new quaternion[bCount];
            _shownScale = new float3[bCount];
            _boneOfElement = new Dictionary<int, int>(rig.Elements.Length);
            for (int b = 0; b < bCount; b++)
            {
                int slot = rig.Bones[b].Slot;
                if (slot >= 0 && slot < rig.Elements.Length)
                {
                    int elem = rig.Elements[slot];
                    if (!_boneOfElement.ContainsKey(elem)) _boneOfElement.Add(elem, b);
                }
            }
        }

        /// <summary>
        /// Builds a <see cref="RetargetRig"/> and <see cref="RetargetClipPose"/> from <paramref name="gameModel"/> onto
        /// <paramref name="visualModel"/> using their imported <c>.rig.json</c> maps (as <c>StateView3D.AttachX2Canonical</c>).
        /// </summary>
        public static RetargetClipPose? TryCreate(
            string gameModel,
            string visualModel,
            StateView3D.BoneDriver driver,
            ClassicLibrary? library,
            out RigMap? shownMap)
        {
            shownMap = null;
            if (library == null || driver.BoneCount == 0 || driver.InstanceRoot == null) return null;
            string? gamePath = library.Path("chr", gameModel, quiet: true);
            string? visualPath = library.Path("chr", visualModel, quiet: true);
            if (gamePath == null || visualPath == null) return null;
            var gameMap = RigMaps.For(gameModel, gamePath);
            shownMap = RigMaps.For(visualModel, visualPath);
            var rig = RetargetRig.TryBuildCanonical(gameMap, shownMap, driver.Descs, driver.InstanceRoot.localRotation,
                HipsScaling.LegLength, RetargetFingers.Skeleton.Read(gamePath), RetargetFingers.Skeleton.Read(visualPath));
            if (rig == null) return null;
            var topo = GameSkeletonTopology.Load(gameModel, gamePath);
            if (topo == null) return null;
            return new RetargetClipPose(rig, topo);
        }

        /// <summary>Wraps an existing <see cref="RetargetRig"/> (e.g. from <c>StateView3D.AttachX2Canonical</c>).</summary>
        public static RetargetClipPose? TryCreate(string gameModel, RetargetRig rig, ClassicLibrary? library)
        {
            if (library == null || rig.Mapped <= 0) return null;
            string? gamePath = library.Path("chr", gameModel, quiet: true);
            var topo = GameSkeletonTopology.Load(gameModel, gamePath);
            return topo != null ? new RetargetClipPose(rig, topo) : null;
        }

        /// <summary>
        /// Collects unmapped <c>Cloth.*</c> and <c>Hair.*</c> bone chains from <paramref name="shownMap"/> so static
        /// offscreen stages (party chooser, reserve portraits) can drape accessories like Rikku's scarf under gravity.
        /// </summary>
        public static Transform[][] UnmappedRigChains(
            RigMap shownMap,
            IReadOnlyDictionary<int, Transform> allBones,
            StateView3D.BoneDriver driver,
            RetargetRig rig)
        {
            if (shownMap.Chains.Length == 0 || driver.BoneCount == 0) return Array.Empty<Transform[]>();
            var elemToBone = new Dictionary<int, int>(driver.BoneCount);
            for (int i = 0; i < driver.BoneCount; i++)
            {
                int elem = driver.Descs[i].Element;
                if (elem >= 0 && !elemToBone.ContainsKey(elem)) elemToBone[elem] = i;
            }
            var result = new List<Transform[]>(shownMap.Chains.Length);
            var chain = new List<Transform>(16);
            for (int ci = 0; ci < shownMap.Chains.Length; ci++)
            {
                var c = shownMap.Chains[ci];
                if (!c.Name.StartsWith("Cloth", StringComparison.OrdinalIgnoreCase)
                    && !c.Name.StartsWith("Hair", StringComparison.OrdinalIgnoreCase))
                    continue;
                var elems = c.Elements;
                if (elems == null || elems.Length < 2) continue;
                chain.Clear();
                Transform? prev = null;
                for (int k = 0; k < elems.Length; k++)
                {
                    int elem = elems[k];
                    if (elemToBone.TryGetValue(elem, out int bi) && bi < rig.Bones.Length && rig.Bones[bi].Slot >= 0)
                        break;
                    if (!allBones.TryGetValue(elem, out var tr) || tr == null) break;
                    if (prev != null && tr.parent != prev) break;
                    chain.Add(tr);
                    prev = tr;
                }
                if (chain.Count >= 2) result.Add(chain.ToArray());
            }
            return result.Count > 0 ? result.ToArray() : Array.Empty<Transform[]>();
        }

        /// <summary>
        /// Evaluates <paramref name="clip"/> at <paramref name="seconds"/> through <see cref="Rig"/> and applies the
        /// retargeted local poses directly to <paramref name="driver"/>'s transforms. Zero heap allocations.
        /// </summary>
        public int Evaluate(ReserveIdle.Clip clip, float seconds, StateView3D.BoneDriver driver)
        {
            var parents = Topology.Parents;
            var order = Topology.Order;
            int gCount = parents.Length;
            Array.Clear(_gameValid, 0, gCount);

            // 1. Forward kinematics on the FFX clip in glTFast skel space (parents first).
            bool clipOk = clip != null && clip.Frames > 0 && clip.Bones > 0 && clip.Values != null
                && clip.Values.Length >= (long)clip.Frames * clip.Bones * ReserveIdle.Clip.Stride;
            int clipBones = clipOk ? clip!.Bones : 0;
            if (clipOk)
            {
                for (int k = 0; k < order.Length; k++)
                {
                    int e = order[k];
                    if ((uint)e >= (uint)clipBones) continue;
                    int p = parents[e];
                    // If a non-root bone's parent track is missing or invalid (NaN), leave this bone invalid so the
                    // shown skeleton falls back to its clean rest pose instead of treating a local offset as world root.
                    if (p >= 0 && ((uint)p >= (uint)gCount || !_gameValid[p])) continue;

                    clip!.Sample(e, seconds, out var lp, out var lr, out var ls);
                    if (!IsFinite(lp) || !IsFinite(lr) || !IsFinite(ls)) continue;
                    float qLenSq = lr.x * lr.x + lr.y * lr.y + lr.z * lr.z + lr.w * lr.w;
                    if (!(qLenSq > 1e-12f)) continue;
                    float invQLen = 1f / Mathf.Sqrt(qLenSq);
                    lr = new Quaternion(lr.x * invQLen, lr.y * invQLen, lr.z * invQLen, lr.w * invQLen);

                    // Unskinned weapon sockets often store (0,0,0) rest scale; preserve non-zero scale per axis.
                    if (Mathf.Abs(ls.x) < 1e-4f) ls.x = 1f;
                    if (Mathf.Abs(ls.y) < 1e-4f) ls.y = 1f;
                    if (Mathf.Abs(ls.z) < 1e-4f) ls.z = 1f;

                    if (p >= 0)
                    {
                        var pr = _gameRot[p];
                        var ps = _gameScale[p];
                        var gp = _gamePos[p] + pr * Vector3.Scale(ps, lp);
                        var gr = pr * lr;
                        var gs = Vector3.Scale(ps, ls);
                        if (!IsFinite(gp) || !IsFinite(gr) || !IsFinite(gs)) continue;
                        _gamePos[e] = gp;
                        _gameRot[e] = gr;
                        _gameScale[e] = gs;
                    }
                    else
                    {
                        _gamePos[e] = lp;
                        _gameRot[e] = lr;
                        _gameScale[e] = ls;
                    }
                    _gameValid[e] = true;
                }
            }

            // 2. Lift the elements Rig reads into character space C (K = HalfTurnZ).
            var rigElements = Rig.Elements;
            for (int s = 0; s < rigElements.Length; s++)
            {
                int e = rigElements[s];
                if ((uint)e < (uint)gCount && _gameValid[e])
                {
                    quaternion rotC = math.normalize(math.mul(HalfTurnZ, (quaternion)_gameRot[e]));
                    float3 posC = math.rotate(HalfTurnZ, (float3)_gamePos[e]);
                    float3 scaleC = (float3)_gameScale[e];
                    if (math.all(math.isfinite(rotC.value)) && math.all(math.isfinite(posC)) && math.all(math.isfinite(scaleC)))
                    {
                        _elements[s] = new RetargetElement
                        {
                            Rotation = rotC,
                            Position = posC,
                            Scale = scaleC,
                            Has = 1,
                            Hidden = 0,
                            Snap = 0,
                        };
                        continue;
                    }
                }
                _elements[s] = default;
            }

            // 3. Retarget every shown bone using the shared RetargetJob math.
            var bones = Rig.Bones;
            int bCount = Math.Min(bones.Length, driver.BoneCount);
            quaternion kInv = math.inverse(Rig.AlignRotation);
            float3 alignOff = Rig.AlignOffset;
            int posed = 0;

            for (int i = 0; i < bCount; i++)
            {
                var b = bones[i];
                quaternion pr = quaternion.identity;
                float3 pp = float3.zero, ps = new float3(1f);
                if (b.Parent >= 0 && b.Parent < bCount)
                {
                    pr = _shownRot[b.Parent];
                    pp = _shownPos[b.Parent];
                    ps = _shownScale[b.Parent];
                }

                quaternion rot;
                float3 pos, scale;
                if (b.Slot >= 0 && b.Slot < _elements.Length && _elements[b.Slot].Has != 0 && _elements[b.Slot].Hidden == 0)
                {
                    var e = _elements[b.Slot];
                    bool hasAim = b.AimSlot >= 0 && b.AimSlot < _elements.Length
                        && _elements[b.AimSlot].Has != 0 && _elements[b.AimSlot].Hidden == 0;
                    float3 aimWantC = hasAim ? _elements[b.AimSlot].Position - e.Position : float3.zero;
                    RetargetJob.SolveMappedBone(in b, in e, kInv, alignOff, pr, pp, ps, hasAim, aimWantC,
                        out rot, out pos, out scale);
                }
                else
                {
                    RetargetJob.SolveUnmappedBone(in b, pr, pp, ps, out rot, out pos, out scale);
                }

                if (!math.all(math.isfinite(rot.value)) || !math.all(math.isfinite(pos)) || !math.all(math.isfinite(scale)))
                    RetargetJob.SolveUnmappedBone(in b, pr, pp, ps, out rot, out pos, out scale);

                _shownRot[i] = rot;
                _shownPos[i] = pos;
                _shownScale[i] = scale;

                var target = driver.BoneTransform(i);
                if (target != null)
                {
                    RetargetJob.ToLocalPose(pr, pp, ps, rot, pos, scale, out float3 lp, out quaternion lr, out float3 ls);
                    if (math.all(math.isfinite(lp)) && math.all(math.isfinite(lr.value)) && math.all(math.isfinite(ls)))
                    {
                        target.SetLocalPositionAndRotation(lp, lr);
                        target.localScale = ls;
                        posed++;
                    }
                }
            }

            // 4. Detached unmapped helper followers using the shared RetargetJob math.
            if (Rig.HasFollowers)
            {
                for (int i = 0; i < bCount; i++)
                {
                    var b = bones[i];
                    if (b.FollowBone >= 0 && b.FollowBone < bCount)
                    {
                        int fi = b.FollowBone;
                        RetargetJob.SolveFollowerBone(in b, _shownRot[fi], _shownPos[fi], _shownScale[fi],
                            out quaternion rot, out float3 pos, out float3 scale);
                        if (!math.all(math.isfinite(rot.value)) || !math.all(math.isfinite(pos)) || !math.all(math.isfinite(scale)))
                            continue;
                        _shownRot[i] = rot;
                        _shownPos[i] = pos;
                        _shownScale[i] = scale;

                        quaternion pr = quaternion.identity;
                        float3 pp = float3.zero, ps = new float3(1f);
                        if (b.Parent >= 0 && b.Parent < bCount)
                        {
                            pr = _shownRot[b.Parent];
                            pp = _shownPos[b.Parent];
                            ps = _shownScale[b.Parent];
                        }
                        var target = driver.BoneTransform(i);
                        if (target != null)
                        {
                            RetargetJob.ToLocalPose(pr, pp, ps, rot, pos, scale, out float3 lp, out quaternion lr, out float3 ls);
                            if (math.all(math.isfinite(lp)) && math.all(math.isfinite(lr.value)) && math.all(math.isfinite(ls)))
                            {
                                target.SetLocalPositionAndRotation(lp, lr);
                                target.localScale = ls;
                            }
                        }
                    }
                    else if (b.Slot < 0 && b.Parent >= 0 && b.Parent < bCount)
                    {
                        RetargetJob.SolveUnmappedBone(in b, _shownRot[b.Parent], _shownPos[b.Parent], _shownScale[b.Parent],
                            out quaternion rot, out float3 pos, out float3 scale);
                        if (math.all(math.isfinite(rot.value)) && math.all(math.isfinite(pos)) && math.all(math.isfinite(scale)))
                        {
                            _shownRot[i] = rot;
                            _shownPos[i] = pos;
                            _shownScale[i] = scale;
                        }
                    }
                }
            }

            _evaluated = true;
            driver.Invalidate();
            return posed;
        }

        /// <summary>
        /// Resolves the shown world frame (unit scale, game element orientation) for FFX <paramref name="gameElement"/>
        /// after <see cref="Evaluate"/>, so FFX weapons and armour sit cleanly on the replacement model's hands/arms.
        /// </summary>
        public bool TryElementFrame(int gameElement, StateView3D.BoneDriver driver, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (!_evaluated || driver.InstanceRoot == null || gameElement < 0) return false;
            if (TryMappedFrame(gameElement, driver, out position, out rotation)) return true;
            if ((uint)gameElement >= (uint)_gameValid.Length || !_gameValid[gameElement]) return false;

            int via = ResolveVia(gameElement);
            if (via < 0 || (uint)via >= (uint)_gameValid.Length || !_gameValid[via]
                || !TryMappedFrame(via, driver, out var viaPos, out var viaRot))
                return false;

            var viaElem = new RetargetElement
            {
                Position = math.rotate(HalfTurnZ, (float3)_gamePos[via]),
                Rotation = math.normalize(math.mul(HalfTurnZ, (quaternion)_gameRot[via])),
            };
            var targetElem = new RetargetElement
            {
                Position = math.rotate(HalfTurnZ, (float3)_gamePos[gameElement]),
                Rotation = math.normalize(math.mul(HalfTurnZ, (quaternion)_gameRot[gameElement])),
            };
            RetargetState.RelativePose(in viaElem, in targetElem, out var relPos, out var relRot);

            position = viaPos + viaRot * relPos;
            rotation = viaRot * relRot;
            return IsFinite(position) && IsFinite(rotation);
        }

        /// <summary>
        /// Matches a skinned weapon's joint chain (such as Rikku's claws, joints 1..N) against the game skeleton's
        /// elements below <paramref name="attachElement"/>, so <see cref="PoseFollowJoints"/> can bend the weapon along
        /// the retargeted arm.
        /// </summary>
        public void MatchFollowElements(
            IReadOnlyDictionary<int, Transform> gearNodes,
            int attachElement,
            List<(Transform Gear, int GameElement)> into)
        {
            into.Clear();
            if (attachElement < 0 || !gearNodes.TryGetValue(0, out var gearRoot) || gearRoot == null) return;
            var parents = Topology.Parents;
            var lengths = Topology.BoneLengths;
            if (attachElement >= parents.Length) return;
            bool anyLength = false;
            Transform gearParent = gearRoot;
            for (int k = 1; ; k++)
            {
                int ge = attachElement + k;
                if (!gearNodes.TryGetValue(k, out var gj) || gj == null || gj.parent != gearParent) break;
                if (ge >= parents.Length || parents[ge] != ge - 1) { into.Clear(); return; }
                float gl = gj.localPosition.magnitude;
                float hl = lengths[ge];
                if (Mathf.Abs(gl - hl) > FollowLengthTolerance) { into.Clear(); return; }
                if (gl > FollowLengthTolerance) anyLength = true;
                into.Add((gj, ge));
                int kids = 0;
                for (int c = 0; c < gj.childCount; c++)
                    if (StateView3D.BoneDriver.TryParseSkeletonElement(gj.GetChild(c).name, out _)) kids++;
                if (kids != 1) break;
                gearParent = gj;
            }
            if (!anyLength) into.Clear();
        }

        /// <summary>Applies retargeted world frames to a matched skinned weapon's joints (zero allocations).</summary>
        public void PoseFollowJoints(List<(Transform Gear, int GameElement)> pairs, StateView3D.BoneDriver driver)
        {
            for (int i = 0; i < pairs.Count; i++)
            {
                var (gear, gameElem) = pairs[i];
                if (gear != null && TryElementFrame(gameElem, driver, out var pos, out var rot))
                    gear.SetPositionAndRotation(pos, rot);
            }
        }

        private bool TryMappedFrame(int gameElement, StateView3D.BoneDriver driver, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (!_boneOfElement.TryGetValue(gameElement, out int b) || b < 0 || b >= _shownPos.Length) return false;
            var root = driver.InstanceRoot;
            if (root == null) return false;
            var invOffset = Quaternion.Inverse((Quaternion)Rig.Bones[b].Offset);
            position = root.TransformPoint(_shownPos[b]);
            rotation = root.rotation * ((Quaternion)_shownRot[b] * invOffset);
            return IsFinite(position) && IsFinite(rotation);
        }

        private int ResolveVia(int gameElement)
        {
            if (_viaCache.TryGetValue(gameElement, out int cached)
                && (uint)cached < (uint)_gameValid.Length && _gameValid[cached])
                return cached;
            // Walk up game parents first so a weapon/armour socket rides its own limb bone.
            int cur = Topology.Parents[gameElement];
            int guard = Topology.Parents.Length;
            bool missingMappedAncestor = false;
            while (cur >= 0 && cur < Topology.Parents.Length && guard-- > 0)
            {
                if (_boneOfElement.ContainsKey(cur))
                {
                    if (_gameValid[cur])
                    {
                        _viaCache[gameElement] = cur;
                        return cur;
                    }
                    missingMappedAncestor = true;
                }
                cur = Topology.Parents[cur];
            }
            // Fallback: nearest mapped game element in the current clip pose.
            int best = -1;
            float least = float.MaxValue;
            Vector3 at = _gamePos[gameElement];
            for (int s = 0; s < Rig.Elements.Length; s++)
            {
                int e = Rig.Elements[s];
                if (e == gameElement || (uint)e >= (uint)_gameValid.Length || !_gameValid[e] || !_boneOfElement.ContainsKey(e))
                    continue;
                float d = (_gamePos[e] - at).sqrMagnitude;
                if (d < least) { least = d; best = e; }
            }
            if (best >= 0 && !missingMappedAncestor) _viaCache[gameElement] = best;
            return best;
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        private static bool IsFinite(Quaternion q) => float.IsFinite(q.x) && float.IsFinite(q.y) && float.IsFinite(q.z) && float.IsFinite(q.w);
    }
}
