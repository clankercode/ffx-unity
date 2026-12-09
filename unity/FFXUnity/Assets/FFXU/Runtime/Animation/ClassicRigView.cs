// FFXU (lane B166, anim-rig-seam): the classic side of the rig seam, a pure read over StateView3D.BoneDriver.
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// A drawn character as the readers saw it before the seam: the game's elements, the driven bones, the shown skin.
    /// <c>StateView3D</c>'s actor node is one (no object, map or job is built for it), so Classic and Remastered without
    /// a replacement answer with exactly today's numbers. The named lookups find nothing here: <see cref="Mapped"/> is
    /// false, and each reader keeps its classic path.
    /// </summary>
    internal class ClassicRigView : IRigView
    {
        public GameObject Root;
        public ClassicLibrary.Instance? Instance;
        public StateView3D.BoneDriver? Bones;

        public ClassicRigView(GameObject root) { Root = root; }

        public bool Mapped => false;
        public RigMap? GameMap => null;
        public RigMap? ShownMap => null;
        public Transform? Bone(string name) => null;
        public int ChainNodes(string name, List<Transform> into) => 0;
        public bool SocketFrame(string name, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            return false;
        }

        public int SkinnedRenderers(List<SkinnedMeshRenderer> into)
        {
            if (Root == null) return 0;
            int before = into.Count;
            Root.GetComponentsInChildren(true, Scratch);
            into.AddRange(Scratch);
            Scratch.Clear();
            return into.Count - before;
        }

        /// <summary>
        /// Lane B41's rule, moved here unchanged (it was <c>CameraModes.SkinnedElements</c>): an element counts when a
        /// skin under the node's root binds the node that element poses (the retarget's map on a swapped model, else the
        /// <c>SkeletonNode_&lt;element&gt;</c> name).
        /// </summary>
        public bool[]? SkinnedElements(int count)
        {
            if (Root == null) return null;
            Root.GetComponentsInChildren(true, Scratch);
            var used = new bool[count];
            int found = 0;
            foreach (var skin in Scratch)
                foreach (var t in skin.bones)
                    if (t != null && ResolveElement(t, out int e) && e >= 0 && e < used.Length && !used[e])
                    { used[e] = true; found++; }
            Scratch.Clear();
            return found == 0 ? null : used;
        }

        /// <summary>The game element <paramref name="bone"/> is posed from (<c>StateView3D.TryResolveSnapshotElement</c>).</summary>
        public bool ResolveElement(Transform? bone, out int element)
        {
            if (bone != null && Bones != null && Bones.TryMappedElement(bone, out element))
                return element >= 0;
            const string prefix = "SkeletonNode_";
            if (bone != null && bone.name.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(bone.name.AsSpan(prefix.Length), out element))
                return true;
            element = -1;
            return false;
        }

        public bool Skeleton(List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests)
        {
            bones.Clear(); parents.Clear(); elements.Clear(); rests.Clear();
            if (Instance == null || Bones == null) return false;
            Bones.List(bones, parents, elements, rests);
            return true;
        }

        public bool GameElementPose(Actor a, Actor? previous, float alpha, int element, out Vector3 position, out Quaternion rotation) =>
            StateView3D.GameBonePose(a, previous, alpha, element, out position, out rotation);

        // main thread only (every reader runs there)
        private static readonly List<SkinnedMeshRenderer> Scratch = new List<SkinnedMeshRenderer>();
    }
}
