// FFXU (lane B173, anim-readers-2): the IRigView implementation for a retargeted replacement model
// (StandInHumanoid or a content-pack replacement). Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// The <see cref="IRigView"/> of a replacement model driven by <see cref="RetargetState"/> (such as
    /// <see cref="StandInHumanoid"/> or a future content-pack model). Answers canonical bone lookups, sockets
    /// (<c>Socket.&lt;name&gt;</c> transforms when authored, else the canonical bone), chains, skinned renderers,
    /// ragdoll skeleton/grip/return targets and game-pose reads without referencing classic <c>SkeletonNode_</c> names.
    /// Built once when a replacement is attached; never built for Classic.
    /// </summary>
    internal sealed class RetargetRigView : IRigView
    {
        private readonly ClassicRigView _classic;
        private readonly StateView3D.BoneDriver _driver;
        private readonly RetargetState _state;
        private readonly Dictionary<string, Transform> _sockets = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private readonly Dictionary<string, Transform[]> _chains = new Dictionary<string, Transform[]>(StringComparer.Ordinal);

        public bool Mapped => true;
        public bool IsReplacement => true;
        public Transform? RootTransform => _classic.RootTransform;
        public RigMap? GameMap => _state.GameMap;
        public RigMap? ShownMap => null;

        public RetargetRigView(ClassicRigView classic, StateView3D.BoneDriver driver, RetargetState state)
        {
            _classic = classic;
            _driver = driver;
            _state = state;
            if (driver.InstanceRoot != null)
            {
                // spec §4.2: optional explicit socket transforms named Socket.<name>
                foreach (var t in driver.InstanceRoot.GetComponentsInChildren<Transform>(true))
                {
                    const string prefix = "Socket.";
                    if (t.name.StartsWith(prefix, StringComparison.Ordinal) && t.name.Length > prefix.Length)
                    {
                        string name = t.name.Substring(prefix.Length);
                        if (!_sockets.ContainsKey(name)) _sockets.Add(name, t);
                    }
                }
            }
        }

        /// <summary>Registers a discovered or configured chain on this replacement model so <see cref="ChainNodes"/> returns it.</summary>
        internal void RegisterChain(string name, Transform[] nodes)
        {
            if (name.Length > 0 && nodes.Length > 0) _chains[name] = nodes;
        }

        public Transform? Bone(string name)
        {
            if (_state.Rig.ByName.TryGetValue(name, out int idx) && idx >= 0 && idx < _driver.BoneCount)
                return _driver.BoneTransform(idx);
            return null;
        }

        public Transform? PosedSocketNode(string socket, string bone)
        {
            if (_sockets.TryGetValue(socket, out var s) && s != null) return s;
            if (SocketToBone(socket) is { } mapped && Bone(mapped) is { } sb) return sb;
            return Bone(bone);
        }

        public int ChainNodes(string name, List<Transform> into)
        {
            if (!_chains.TryGetValue(name, out var nodes)) return 0;
            int added = 0;
            for (int i = 0; i < nodes.Length; i++)
                if (nodes[i] != null) { into.Add(nodes[i]); added++; }
            return added;
        }

        public bool SocketFrame(string name, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (_sockets.TryGetValue(name, out var sock) && sock != null)
            {
                position = sock.position;
                rotation = sock.rotation;
                return true;
            }
            string? boneName = SocketToBone(name) ?? name;
            if (_state.Rig.ByName.TryGetValue(boneName, out int idx) && idx >= 0 && idx < _driver.BoneCount)
            {
                if (_driver.TryReadRetargetGlobal(idx, out var skelPos, out var skelRot) && _driver.InstanceRoot != null)
                {
                    position = _driver.InstanceRoot.TransformPoint(skelPos);
                    rotation = _driver.InstanceRoot.rotation * skelRot;
                    return true;
                }
                if (_driver.BoneTransform(idx) is { } t && t != null)
                {
                    position = t.position;
                    rotation = t.rotation;
                    return true;
                }
            }
            return false;
        }

        public int SkinnedRenderers(List<SkinnedMeshRenderer> into) => _classic.SkinnedRenderers(into);

        public bool[]? SkinnedElements(int count)
        {
            if (count <= 0 || _state.Rig.Elements.Length == 0) return null;
            var used = new bool[count];
            int found = 0;
            var elements = _state.Rig.Elements;
            for (int i = 0; i < elements.Length; i++)
            {
                int e = elements[i];
                if (e >= 0 && e < count && !used[e]) { used[e] = true; found++; }
            }
            return found == 0 ? null : used;
        }

        public bool Skeleton(List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests)
        {
            if (!_classic.Skeleton(bones, parents, elements, rests)) return false;
            var rigBones = _state.Rig.Bones;
            var rigElements = _state.Rig.Elements;
            int n = Math.Min(elements.Count, rigBones.Length);
            for (int i = 0; i < n; i++)
            {
                int slot = rigBones[i].Slot;
                elements[i] = slot >= 0 && slot < rigElements.Length ? rigElements[slot] : -1;
            }
            return true;
        }

        public bool GamePose(Vector3[] position, Quaternion[] rotation, Vector3[] scale) =>
            _classic.GamePose(position, rotation, scale);

        public Transform? PosedPart(Actor a) => _classic.PosedPart(a);

        public bool GameElementPose(Actor a, Actor? previous, float alpha, int element, out Vector3 position, out Quaternion rotation) =>
            StateView3D.GameBonePose(a, previous, alpha, element, out position, out rotation);

        public int BoneIndexForElement(int element, IReadOnlyList<int> bodyElements)
        {
            int direct = _state.ShownBoneOf(element);
            if (direct >= 0 && direct < bodyElements.Count) return direct;
            if (_state.GameMap is { } map)
            {
                string name = RigSeam.NameOn(map, element);
                if (name.Length > 0)
                {
                    string? boneName = SocketToBone(name) ?? name;
                    if (boneName != null && _state.Rig.ByName.TryGetValue(boneName, out int idx)
                        && idx >= 0 && idx < bodyElements.Count)
                        return idx;
                }
            }
            return _classic.BoneIndexForElement(element, bodyElements);
        }

        public bool RagdollGameGrip(Actor holder, Actor? previous, float alpha, int parentBone, int handElement,
            Transform handBone, Vector3 gameWeaponPos, Quaternion gameWeaponRot, out Vector3 gripAt, out Quaternion gripTurn)
        {
            gripAt = default;
            gripTurn = Quaternion.identity;
            int b = _state.ShownBoneOf(handElement);
            if (b < 0 || b >= _driver.BoneCount || !ReferenceEquals(_driver.BoneTransform(b), handBone))
            {
                b = -1;
                for (int i = 0; i < _driver.BoneCount; i++)
                    if (ReferenceEquals(_driver.BoneTransform(i), handBone)) { b = i; break; }
            }
            if (b < 0 || _state.Rig.Bones[b].Slot < 0)
                return _classic.RagdollGameGrip(holder, previous, alpha, parentBone, handElement, handBone, gameWeaponPos, gameWeaponRot, out gripAt, out gripTurn);

            int viaElem = _state.Rig.Elements[_state.Rig.Bones[b].Slot];
            int targetElem = parentBone >= 0 ? parentBone : viaElem;
            if (!GameElementPose(holder, previous, alpha, targetElem, out var gameHandAt, out var gameHandTurn))
            {
                targetElem = viaElem;
                if (!GameElementPose(holder, previous, alpha, targetElem, out gameHandAt, out gameHandTurn))
                    return false;
            }
            Quaternion invOffset = Quaternion.Inverse((Quaternion)_state.Rig.Bones[b].Offset);
            Vector3 viaPos = handBone.position;
            Quaternion viaRot = handBone.rotation * invOffset;
            Vector3 sockPos = viaPos;
            Quaternion sockRot = viaRot;
            if (targetElem != viaElem
                && TryRelativeElementPose(holder, previous, alpha, viaElem, targetElem, out var relPos, out var relRot))
            {
                Vector3 scale = _driver.InstanceRoot != null && _driver.InstanceRoot.parent != null
                    ? _driver.InstanceRoot.parent.lossyScale : Vector3.one;
                float avgScale = (Mathf.Abs(scale.x) + Mathf.Abs(scale.y) + Mathf.Abs(scale.z)) / 3f;
                sockPos = viaPos + viaRot * (relPos * (avgScale > 1e-5f ? avgScale : 1f));
                sockRot = viaRot * relRot;
            }
            StateView3D.CarryGrip(gameHandAt, gameHandTurn, sockPos, sockRot, gameWeaponPos, gameWeaponRot, out var wPos, out var wRot);
            Quaternion invHand = Quaternion.Inverse(handBone.rotation);
            gripAt = invHand * (wPos - handBone.position);
            gripTurn = invHand * wRot;
            return true;
        }

        public bool WeaponReturnTarget(Actor holder, Actor? previous, float alpha, int parentBone,
            Vector3 gameWeaponPos, Quaternion gameWeaponRot, out Vector3 targetPos, out Quaternion targetRot)
        {
            targetPos = gameWeaponPos;
            targetRot = gameWeaponRot;
            if (_driver.InstanceRoot == null) return true;
            if (!GameElementPose(holder, previous, alpha, parentBone, out var gameHandAt, out var gameHandTurn))
                return true;

            int viaBone = _state.ShownBoneOf(parentBone);
            int viaElem = parentBone;
            bool unmapped = viaBone < 0;
            if (unmapped)
            {
                if (!FindNearestMappedBone(holder, parentBone, out viaBone, out viaElem)) return true;
            }
            if (viaBone < 0 || !_driver.TryReadPreOverrideGlobal(viaBone, out var skelPos, out var skelRot))
                return true;

            var rootTf = GameStateView.FieldTransform(holder.World);
            Vector3 gameRootPos = rootTf.Origin;
            Quaternion gameRootRot = rootTf.Rotation;
            Vector3 gameRootScale = StateView3D.RootScale(holder.World);
            if (previous != null && alpha < 1f)
            {
                var prevTf = GameStateView.FieldTransform(previous.World);
                var prevScale = StateView3D.RootScale(previous.World);
                gameRootPos = Vector3.Lerp(prevTf.Origin, gameRootPos, alpha);
                gameRootRot = Quaternion.Slerp(prevTf.Rotation, gameRootRot, alpha);
                gameRootScale = PoseBlend.OtherHand(prevScale, gameRootScale)
                    ? (PoseBlend.PickFirst(alpha) ? prevScale : gameRootScale)
                    : Vector3.Lerp(prevScale, gameRootScale, alpha);
            }

            // InstanceRoot sits under the actor root with its alignment TRS (e.g. Euler(0, 180, 0), scale 10)
            var instRoot = _driver.InstanceRoot;
            Vector3 charPos = instRoot.localPosition + instRoot.localRotation * Vector3.Scale(skelPos, instRoot.localScale);
            Quaternion charRot = instRoot.localRotation * skelRot;
            Vector3 viaPos = gameRootPos + gameRootRot * Vector3.Scale(charPos, gameRootScale);
            Quaternion invOffset = Quaternion.Inverse((Quaternion)_state.Rig.Bones[viaBone].Offset);
            Quaternion viaRot = gameRootRot * (charRot * invOffset);

            Vector3 sockPos = viaPos;
            Quaternion sockRot = viaRot;
            if (unmapped && TryRelativeElementPose(holder, previous, alpha, viaElem, parentBone, out var relPos, out var relRot))
            {
                Vector3 localOffset = (Quaternion.Inverse(gameRootRot) * viaRot) * relPos;
                sockPos = viaPos + gameRootRot * Vector3.Scale(localOffset, gameRootScale);
                sockRot = viaRot * relRot;
            }
            StateView3D.CarryGrip(gameHandAt, gameHandTurn, sockPos, sockRot, gameWeaponPos, gameWeaponRot, out targetPos, out targetRot);
            return true;
        }

        private bool FindNearestMappedBone(Actor a, int element, out int bone, out int viaElem)
        {
            bone = -1; viaElem = -1;
            var at = RetargetRig.Decode(a, element);
            if (at.Has == 0 || at.Hidden != 0) return false;
            float least = float.MaxValue;
            var elements = _state.Rig.Elements;
            for (int k = 0; k < elements.Length; k++)
            {
                int e = elements[k];
                int b = _state.ShownBoneOf(e);
                if (b < 0) continue;
                var p = RetargetRig.Decode(a, e);
                if (p.Has == 0 || p.Hidden != 0) continue;
                float d = math.lengthsq(p.Position - at.Position);
                if (d < least) { least = d; bone = b; viaElem = e; }
            }
            return bone >= 0;
        }

        private static bool TryRelativeElementPose(Actor a, Actor? previous, float alpha, int viaElem, int targetElem,
            out Vector3 relPos, out Quaternion relRot)
        {
            relPos = Vector3.zero;
            relRot = Quaternion.identity;
            var curVia = RetargetRig.Decode(a, viaElem);
            var curTgt = RetargetRig.Decode(a, targetElem);
            if (curVia.Has == 0 || curVia.Hidden != 0 || curTgt.Has == 0 || curTgt.Hidden != 0) return false;
            quaternion invCur = math.inverse(curVia.Rotation);
            relPos = math.rotate(invCur, curTgt.Position - curVia.Position);
            relRot = math.normalize(math.mul(invCur, curTgt.Rotation));
            if (previous != null && alpha < 1f)
            {
                var prevVia = RetargetRig.Decode(previous, viaElem);
                var prevTgt = RetargetRig.Decode(previous, targetElem);
                if (prevVia.Has != 0 && prevVia.Hidden == 0 && prevTgt.Has != 0 && prevTgt.Hidden == 0)
                {
                    quaternion invPrev = math.inverse(prevVia.Rotation);
                    Vector3 pPos = math.rotate(invPrev, prevTgt.Position - prevVia.Position);
                    Quaternion pRot = math.normalize(math.mul(invPrev, prevTgt.Rotation));
                    bool snap = PoseBlend.ShouldSnap(prevVia.Scale, curVia.Scale, prevVia.Snap != 0, curVia.Snap != 0)
                        || PoseBlend.ShouldSnap(prevTgt.Scale, curTgt.Scale, prevTgt.Snap != 0, curTgt.Snap != 0);
                    if (snap)
                    {
                        bool first = PoseBlend.PickFirst(alpha);
                        relPos = first ? pPos : relPos;
                        relRot = first ? pRot : relRot;
                    }
                    else
                    {
                        relPos = Vector3.Lerp(pPos, relPos, alpha);
                        relRot = Quaternion.Slerp(pRot, relRot, alpha);
                    }
                }
            }
            return true;
        }

        /// <summary>Default canonical bone for a named socket when the replacement has no explicit <c>Socket.&lt;name&gt;</c> node.</summary>
        internal static string? SocketToBone(string socket) => socket switch
        {
            CanonicalRig.SocketHead => CanonicalRig.Head,
            CanonicalRig.SocketNeck => CanonicalRig.Neck,
            CanonicalRig.SocketJaw => CanonicalRig.Jaw,
            CanonicalRig.SocketChest => CanonicalRig.Chest,
            CanonicalRig.SocketHips => CanonicalRig.Hips,
            CanonicalRig.HandL => CanonicalRig.LeftHand,
            CanonicalRig.HandR => CanonicalRig.RightHand,
            CanonicalRig.WeaponR => CanonicalRig.RightHand,
            CanonicalRig.ItemL => CanonicalRig.LeftHand,
            CanonicalRig.FootL => CanonicalRig.LeftFoot,
            CanonicalRig.FootR => CanonicalRig.RightFoot,
            CanonicalRig.ShoulderR => CanonicalRig.RightShoulder,
            CanonicalRig.ShoulderL => CanonicalRig.LeftShoulder,
            _ => null,
        };
    }
}
