// FFXU (lane R1, fx-remaster): points on a character's body, as it is posed this frame.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// Picks points on a character's surface from its meshes' vertices, skinned by the bones' current transforms (the
    /// same pose the frame shows). Only the picked vertices are skinned, so a fiend costs a few hundred matrix products
    /// once, at its death. Lists are kept between calls: nothing is allocated once they have grown.
    /// </summary>
    internal sealed class BodySampler
    {
        private readonly List<Vector3> _vertices = new(4096);
        private readonly List<BoneWeight> _weights = new(4096);
        private readonly List<Matrix4x4> _binds = new(128);
        private readonly List<SkinnedMeshRenderer> _skins = new(8);
        private float[] _dists = new float[256];
        /// <summary>The points' AABB centre and half-diagonal radius, from the last <see cref="Sample"/>.</summary>
        public Vector3 Centre { get; private set; }
        public float Radius { get; private set; }
        /// <summary>
        /// The sampled surface's vertex centroid and median distance from it. Unlike the AABB half-diagonal
        /// (<see cref="Radius"/>), thin fins, tails, wings or weapons sticking out from a small torso do not
        /// inflate <see cref="BulkRadius"/>.
        /// </summary>
        public Vector3 BulkCentre { get; private set; }
        public float BulkRadius { get; private set; }

        /// <summary>
        /// Lane B173: samples points on the shown model through <see cref="Animation.IRigView"/> (its shown skinned
        /// renderers). Classic rigs with <paramref name="fallbackModel"/> keep the exact classic path (handling rigid
        /// and mixed parts bit-identically); replacements sample their own skinned renderers.
        /// </summary>
        public int Sample(Animation.IRigView rig, Vector3[] into, uint seed, ClassicLibrary.Instance? fallbackModel = null)
        {
            Centre = Vector3.zero; Radius = 0; BulkCentre = Vector3.zero; BulkRadius = 0;
            if (rig == null || into.Length == 0) return 0;
            Animation.RigReadAudit.NoteBodySampler(rig.Mapped);
            if (!rig.Mapped && fallbackModel != null)
                return Sample(fallbackModel, into, seed);

            _skins.Clear();
            rig.SkinnedRenderers(_skins);
            try
            {
                long total = 0;
                for (int i = 0; i < _skins.Count; i++)
                    if (UsableSkin(_skins[i])) total += _skins[i].sharedMesh.vertexCount;
                if (total == 0)
                    return fallbackModel != null ? Sample(fallbackModel, into, seed) : 0;

                int written = 0;
                uint state = seed * 747796405u + 2891336453u;
                for (int i = 0; i < _skins.Count; i++)
                {
                    var skin = _skins[i];
                    if (!UsableSkin(skin) || written >= into.Length) continue;
                    var mesh = skin.sharedMesh;
                    int share = (int)Math.Min(into.Length - written, Math.Max(1, into.Length * (long)mesh.vertexCount / total));
                    mesh.GetVertices(_vertices);
                    if (_vertices.Count == 0) continue;
                    mesh.GetBoneWeights(_weights);
                    mesh.GetBindposes(_binds);
                    var bones = skin.bones;
                    bool skinned = _weights.Count == _vertices.Count && _binds.Count > 0 && bones != null && bones.Length >= _binds.Count;
                    var whole = skin.localToWorldMatrix;
                    for (int k = 0; k < share; k++)
                    {
                        state = state * 1664525u + 1013904223u;
                        int v = (int)((state >> 8) % (uint)_vertices.Count);
                        var p = _vertices[v];
                        Vector3 world;
                        if (skinned)
                        {
                            var w = _weights[v];
                            world = Skinned(bones!, w.boneIndex0, p) * w.weight0;
                            if (w.weight1 > 0) world += Skinned(bones!, w.boneIndex1, p) * w.weight1;
                            if (w.weight2 > 0) world += Skinned(bones!, w.boneIndex2, p) * w.weight2;
                            if (w.weight3 > 0) world += Skinned(bones!, w.boneIndex3, p) * w.weight3;
                            float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                            if (sum > 1e-4f) world /= sum; else world = whole.MultiplyPoint3x4(p);
                        }
                        else world = whole.MultiplyPoint3x4(p);
                        if (float.IsNaN(world.x + world.y + world.z) || float.IsInfinity(world.x + world.y + world.z)) continue;
                        into[written++] = world;
                    }
                }
                if (written == 0) return 0;
                FinishStats(into, written);
                return written;
            }
            finally
            {
                _skins.Clear();
            }
        }

        private static bool UsableSkin(SkinnedMeshRenderer skin) =>
            skin != null && skin.enabled && skin.gameObject.activeInHierarchy && skin.sharedMesh != null && skin.sharedMesh.isReadable;

        /// <summary>
        /// Fills <paramref name="into"/> with world points on <paramref name="model"/>, shared between its parts by
        /// their vertex counts; the number written (0 when it has no readable mesh).
        /// </summary>
        public int Sample(ClassicLibrary.Instance model, Vector3[] into, uint seed)
        {
            Centre = Vector3.zero; Radius = 0; BulkCentre = Vector3.zero; BulkRadius = 0;
            if (model == null || into.Length == 0) return 0;
            long total = 0;
            foreach (var part in model.Parts)
                if (Usable(part)) total += part.Mesh.vertexCount;
            if (total == 0) return 0;
            int written = 0;
            uint state = seed * 747796405u + 2891336453u;
            foreach (var part in model.Parts)
            {
                if (!Usable(part) || written >= into.Length) continue;
                var mesh = part.Mesh;
                int share = (int)Math.Min(into.Length - written, Math.Max(1, into.Length * (long)mesh.vertexCount / total));
                mesh.GetVertices(_vertices);
                if (_vertices.Count == 0) continue;
                var skin = part.Renderer as SkinnedMeshRenderer;
                Transform[] bones = null;
                if (skin != null)
                {
                    mesh.GetBoneWeights(_weights);
                    mesh.GetBindposes(_binds);
                    bones = skin.bones;
                    if (_weights.Count != _vertices.Count || _binds.Count == 0 || bones.Length < _binds.Count) skin = null;
                }
                var whole = part.Renderer.localToWorldMatrix;
                for (int k = 0; k < share; k++)
                {
                    state = state * 1664525u + 1013904223u;
                    int v = (int)((state >> 8) % (uint)_vertices.Count);
                    var p = _vertices[v];
                    Vector3 world;
                    if (skin != null)
                    {
                        var w = _weights[v];
                        world = Skinned(bones, w.boneIndex0, p) * w.weight0;
                        if (w.weight1 > 0) world += Skinned(bones, w.boneIndex1, p) * w.weight1;
                        if (w.weight2 > 0) world += Skinned(bones, w.boneIndex2, p) * w.weight2;
                        if (w.weight3 > 0) world += Skinned(bones, w.boneIndex3, p) * w.weight3;
                        float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                        if (sum > 1e-4f) world /= sum; else world = whole.MultiplyPoint3x4(p);
                    }
                    else world = whole.MultiplyPoint3x4(p);
                    if (float.IsNaN(world.x + world.y + world.z) || float.IsInfinity(world.x + world.y + world.z)) continue;
                    into[written++] = world;
                }
            }
            if (written == 0) return 0;
            FinishStats(into, written);
            return written;
        }

        private void FinishStats(Vector3[] into, int written)
        {
            var min = into[0];
            var max = into[0];
            var sum = into[0];
            for (int i = 1; i < written; i++)
            {
                var p = into[i];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                sum += p;
            }
            Centre = (min + max) * 0.5f;
            Radius = (max - min).magnitude * 0.5f;
            BulkCentre = sum * (1f / written);
            if (_dists.Length < written) _dists = new float[written];
            for (int i = 0; i < written; i++)
                _dists[i] = Vector3.Distance(into[i], BulkCentre);
            SortFloats(_dists, written);
            int mid = written >> 1;
            BulkRadius = (written & 1) == 1 ? _dists[mid] : 0.5f * (_dists[mid - 1] + _dists[mid]);
        }

        // In-place O(n log n) heapsort: avoids Unity Mono's Array.Sort<float> delegate allocation on battle deaths.
        private static void SortFloats(float[] a, int n)
        {
            if (n <= 1) return;
            for (int start = (n >> 1) - 1; start >= 0; start--) SiftDown(a, start, n);
            for (int end = n - 1; end > 0; end--)
            {
                float tmp = a[0]; a[0] = a[end]; a[end] = tmp;
                SiftDown(a, 0, end);
            }
        }

        private static void SiftDown(float[] a, int root, int end)
        {
            while (true)
            {
                int child = (root << 1) + 1;
                if (child >= end) return;
                int swap = root;
                if (a[swap] < a[child]) swap = child;
                if (child + 1 < end && a[swap] < a[child + 1]) swap = child + 1;
                if (swap == root) return;
                float tmp = a[root]; a[root] = a[swap]; a[swap] = tmp;
                root = swap;
            }
        }

        private Vector3 Skinned(Transform[] bones, int bone, Vector3 p)
        {
            if ((uint)bone >= (uint)_binds.Count || bones[bone] == null) return Vector3.zero;
            return bones[bone].localToWorldMatrix.MultiplyPoint3x4(_binds[bone].MultiplyPoint3x4(p));
        }

        private static bool Usable(ClassicLibrary.Part part) =>
            part.Mesh != null && part.Mesh.isReadable && part.Renderer != null && part.Renderer.enabled && part.Renderer.gameObject.activeInHierarchy;
    }
}
