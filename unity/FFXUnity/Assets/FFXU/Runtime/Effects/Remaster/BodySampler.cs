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
        /// <summary>The points' centre and the radius that holds them, from the last <see cref="Sample"/>.</summary>
        public Vector3 Centre { get; private set; }
        public float Radius { get; private set; }

        /// <summary>
        /// Lane B173: samples points on the shown model through <see cref="Animation.IRigView"/> (its shown skinned
        /// renderers). Classic rigs with <paramref name="fallbackModel"/> keep the exact classic path (handling rigid
        /// and mixed parts bit-identically); replacements sample their own skinned renderers.
        /// </summary>
        public int Sample(Animation.IRigView rig, Vector3[] into, uint seed, ClassicLibrary.Instance? fallbackModel = null)
        {
            Centre = Vector3.zero; Radius = 0;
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
                var min = into[0]; var max = into[0];
                for (int i = 1; i < written; i++) { min = Vector3.Min(min, into[i]); max = Vector3.Max(max, into[i]); }
                Centre = (min + max) * 0.5f;
                Radius = (max - min).magnitude * 0.5f;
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
            Centre = Vector3.zero; Radius = 0;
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
            var min = into[0]; var max = into[0];
            for (int i = 1; i < written; i++) { min = Vector3.Min(min, into[i]); max = Vector3.Max(max, into[i]); }
            Centre = (min + max) * 0.5f;
            Radius = (max - min).magnitude * 0.5f;
            return written;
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
