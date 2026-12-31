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
        // Lane B568: the shown character's own clip on its own skeleton: per shown bone, the clip track that poses it
        // where the canonical rig leaves it unmapped (-1: none), and the rest-frame turns around that track's local
        // rotation (the HD model's bones sit turned against the standard model's: inverse(parent offset), own offset).
        private int[]? _ownTrack;
        private quaternion[]? _ownPre, _ownPost;
        private bool _ownClipPositions;
        private float3[]? _ownLocalPos;
        private quaternion[]? _ownLocalRot;
        private bool[]? _ownPosed;
        // Lane B618: bones the placed body hangs under (the model's root): another motion put the body where it is against
        // their rest, so that motion's own-bone pass leaves them alone (Jecht's own clips lift his root 11 units).
        private bool[]? _carriesBody;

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
        /// Lane B568: the clip's own tracks for the shown bones the canonical rig leaves unmapped (a tail, an arm kept in a
        /// coat, fingers), when the clip is the shown character's own: <paramref name="track"/> per shown bone (-1: none),
        /// <paramref name="pre"/>/<paramref name="post"/> the turns around the clip's local rotation (null: none) and
        /// whether the clip's positions apply (the same model) or the shown rest's (an HD model, other bone lengths).
        /// The canonical rig carries only the bones every member shares, so before this those bones sat at their bind
        /// pose: Auron's tucked hand hung by his hip, his fingers splayed and Kimahri's tail stuck out straight.
        /// </summary>
        public void SetOwnTracks(int[]? track, quaternion[]? pre, quaternion[]? post, bool clipPositions)
        {
            int n = Rig.Bones.Length;
            if (track == null || track.Length != n) { _ownTrack = null; return; }
            _ownTrack = track;
            _ownPre = pre != null && pre.Length == n ? pre : null;
            _ownPost = post != null && post.Length == n ? post : null;
            _ownClipPositions = clipPositions;
            _ownLocalPos ??= new float3[n];
            _ownLocalRot ??= new quaternion[n];
            _ownPosed ??= new bool[n];
            if (_carriesBody != null) return;
            _carriesBody = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (Rig.Bones[i].PositionFromGame == 0) continue;
                for (int p = Rig.Bones[i].Parent; p >= 0 && !_carriesBody[p]; p = Rig.Bones[p].Parent) _carriesBody[p] = true;
            }
        }

        /// <summary>Lane B568: shown bones posed from the clip's own tracks (0 without <see cref="SetOwnTracks"/>).</summary>
        public int OwnTrackCount
        {
            get
            {
                if (_ownTrack == null) return 0;
                int c = 0;
                for (int i = 0; i < _ownTrack.Length; i++) if (_ownTrack[i] >= 0) c++;
                return c;
            }
        }

        /// <summary>Lane B568: bone <paramref name="i"/>'s local pose from its own track at <paramref name="seconds"/>, or false.</summary>
        private bool OwnLocal(ReserveIdle.Clip clip, float seconds, int i, in RetargetBone b, out float3 lp, out quaternion lr)
        {
            lp = default;
            lr = quaternion.identity;
            int e = _ownTrack![i];
            if (e < 0 || e >= clip.Bones || b.Slot >= 0 || b.FollowBone >= 0) return false;
            clip.Sample(e, seconds, out var p, out var r, out _);
            if (!IsFinite(p) || !IsFinite(r)) return false;
            quaternion q = math.normalizesafe((quaternion)r, quaternion.identity);
            if (_ownPre != null) q = math.mul(_ownPre[i], q);
            if (_ownPost != null) q = math.mul(q, _ownPost[i]);
            lr = math.normalize(q);
            lp = _ownClipPositions ? (float3)p : b.RestPosition;
            return math.all(math.isfinite(lp)) && math.all(math.isfinite(lr.value));
        }

        /// <summary>
        /// Lane B568: poses only the own-track bones (<see cref="SetOwnTracks"/>) from <paramref name="clip"/> at
        /// <paramref name="seconds"/> over the driver's current pose (their parents already posed, by the leader's
        /// retargeted motion), local transform writes only. The bones the body hangs under stay as that motion left them
        /// (lane B618). Returns the bones written. Zero heap allocations.
        /// </summary>
        public int PoseOwnBones(ReserveIdle.Clip clip, float seconds, StateView3D.BoneDriver driver)
        {
            if (_ownTrack == null || clip == null || clip.Frames <= 0 || clip.Bones <= 0) return 0;
            var bones = Rig.Bones;
            int bCount = Math.Min(bones.Length, driver.BoneCount);
            int posed = 0;
            for (int i = 0; i < bCount; i++)
            {
                if (_ownTrack[i] < 0 || _carriesBody![i]) continue;
                if (!OwnLocal(clip, seconds, i, in bones[i], out var lp, out var lr)) continue;
                var target = driver.BoneTransform(i);
                if (target == null) continue;
                target.SetLocalPositionAndRotation(lp, lr);
                posed++;
            }
            if (posed > 0) driver.Invalidate();
            return posed;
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
            if (_ownPosed != null) Array.Clear(_ownPosed, 0, _ownPosed.Length);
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
                else if (_ownTrack != null && _ownTrack[i] >= 0 && clipOk
                    && OwnLocal(clip!, seconds, i, in b, out var olp, out var olr))
                {
                    // lane B568: the clip's own track (the shown character's own clip on its own skeleton)
                    _ownLocalPos![i] = olp;
                    _ownLocalRot![i] = olr;
                    _ownPosed![i] = true;
                    rot = math.normalize(math.mul(pr, olr));
                    pos = pp + math.rotate(pr, olp * ps);
                    scale = ps * b.RestScale;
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
                        quaternion rot;
                        float3 pos, scale;
                        if (_ownPosed != null && _ownPosed[i])
                        {
                            // lane B568: an own-track bone keeps its clip pose under its (follower-moved) parent
                            var ppr = _shownRot[b.Parent];
                            rot = math.normalize(math.mul(ppr, _ownLocalRot![i]));
                            pos = _shownPos[b.Parent] + math.rotate(ppr, _ownLocalPos![i] * _shownScale[b.Parent]);
                            scale = _shownScale[b.Parent] * b.RestScale;
                        }
                        else RetargetJob.SolveUnmappedBone(in b, _shownRot[b.Parent], _shownPos[b.Parent], _shownScale[b.Parent],
                            out rot, out pos, out scale);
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
