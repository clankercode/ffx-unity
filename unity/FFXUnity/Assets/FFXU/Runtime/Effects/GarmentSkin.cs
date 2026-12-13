// FFXU (lane B247): the skin a character's cloth hangs by when nothing simulates it, and the hold its own pins keep
// on a surface driven from the game's low-poly cloth. Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// The model's cloth weights bind a free cloth vertex to the legs it hangs over (a skirt's to both lower legs, a
    /// loincloth's corners to the knees). While a simulation moves the vertex that is never seen; drawn by its skin
    /// (a model the party picker stages, a portrait's reserve member, a character the game's camera does not draw), the
    /// garment follows the legs instead of hanging from where it is sewn on. In the Remastered look such a vertex
    /// follows the pin it hangs from: it never hangs from a leg joint deeper than that pin does.
    /// </summary>
    internal static class GarmentSkin
    {
        /// <summary>
        /// For a before-and-after run (<c>--garment-old</c>): the cloth keeps the weights the model came with and its pins
        /// hold nothing.
        /// </summary>
        internal static readonly bool Old = GameSettings.Flag("garment-old") || GameSettings.Arg("garment-old") != null;

        internal const string NodePrefix = "SkeletonNode_";

        /// <summary>The model's thighs in its rig map (<paramref name="left"/>, <paramref name="right"/>: their elements).</summary>
        internal static bool Thighs(Animation.RigMap map, out int left, out int right)
        {
            left = right = -1;
            foreach (var bone in map.Bones)
            {
                if (bone.Name == Animation.CanonicalRig.LeftUpperLeg) left = bone.Element;
                else if (bone.Name == Animation.CanonicalRig.RightUpperLeg) right = bone.Element;
            }
            return left >= 0 && right >= 0;
        }

        /// <summary>
        /// Per bone of a renderer's skeleton: 0 off the legs, 1 a thigh, 2 under one (the bone itself, or a node above
        /// it, is a thigh).
        /// </summary>
        internal static byte[] LegDepth(Transform[] bones, int left, int right)
        {
            var depth = new byte[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                for (var t = bones[i]; t != null; t = t.parent)
                {
                    string n = t.name;
                    if (n.StartsWith(NodePrefix, StringComparison.Ordinal) && int.TryParse(n.AsSpan(NodePrefix.Length), out int element)
                        && (element == left || element == right))
                    { depth[i] = t == bones[i] ? (byte)1 : (byte)2; break; }
                }
            return depth;
        }

        /// <summary>A vertex's weight on leg bones (<see cref="LegDepth"/> of the renderer's bones).</summary>
        internal static float OnLegs(in BoneWeight w, byte[] depth)
        {
            float share = 0f;
            if (w.weight0 > 0f && (uint)w.boneIndex0 < (uint)depth.Length && depth[w.boneIndex0] != 0) share += w.weight0;
            if (w.weight1 > 0f && (uint)w.boneIndex1 < (uint)depth.Length && depth[w.boneIndex1] != 0) share += w.weight1;
            if (w.weight2 > 0f && (uint)w.boneIndex2 < (uint)depth.Length && depth[w.boneIndex2] != 0) share += w.weight2;
            if (w.weight3 > 0f && (uint)w.boneIndex3 < (uint)depth.Length && depth[w.boneIndex3] != 0) share += w.weight3;
            return share;
        }

        /// <summary>A vertex's weight on the bones under a thigh: the knee and below.</summary>
        internal static float BelowThigh(in BoneWeight w, byte[] depth)
        {
            float share = 0f;
            if (w.weight0 > 0f && (uint)w.boneIndex0 < (uint)depth.Length && depth[w.boneIndex0] == 2) share += w.weight0;
            if (w.weight1 > 0f && (uint)w.boneIndex1 < (uint)depth.Length && depth[w.boneIndex1] == 2) share += w.weight1;
            if (w.weight2 > 0f && (uint)w.boneIndex2 < (uint)depth.Length && depth[w.boneIndex2] == 2) share += w.weight2;
            if (w.weight3 > 0f && (uint)w.boneIndex3 < (uint)depth.Length && depth[w.boneIndex3] == 2) share += w.weight3;
            return share;
        }

        /// <summary>How deep into the legs a vertex's weight lies: 0 off them, 1 on a thigh, 2 on a knee, between for a blend.</summary>
        internal static float LegDepthOf(in BoneWeight w, byte[] depth)
        {
            float deep = 0f;
            if (w.weight0 > 0f && (uint)w.boneIndex0 < (uint)depth.Length) deep += w.weight0 * depth[w.boneIndex0];
            if (w.weight1 > 0f && (uint)w.boneIndex1 < (uint)depth.Length) deep += w.weight1 * depth[w.boneIndex1];
            if (w.weight2 > 0f && (uint)w.boneIndex2 < (uint)depth.Length) deep += w.weight2 * depth[w.boneIndex2];
            if (w.weight3 > 0f && (uint)w.boneIndex3 < (uint)depth.Length) deep += w.weight3 * depth[w.boneIndex3];
            return deep;
        }

        /// <summary>Whether a free cloth vertex follows the legs deeper than the pin it hangs from does.</summary>
        internal static bool Deeper(in BoneWeight vertex, in BoneWeight pin, byte[] depth) =>
            BelowThigh(vertex, depth) > BelowThigh(pin, depth) + 0.01f
            || LegDepthOf(vertex, depth) > LegDepthOf(pin, depth) + 0.01f;

        /// <summary>
        /// Lane B258: a cloth surface's submesh and surface layout without keeping a reference to any instance's
        /// <see cref="ClothView.Binding"/> or <see cref="SkinnedMeshRenderer"/>.
        /// </summary>
        internal readonly struct SurfaceBinding
        {
            internal readonly int Submesh;
            internal readonly ClothView.Surface Surface;

            internal SurfaceBinding(int submesh, ClothView.Surface surface)
            {
                Submesh = submesh;
                Surface = surface;
            }
        }

        /// <summary>Collects the skinned cloth surface bindings belonging to <paramref name="skin"/>.</summary>
        internal static SurfaceBinding[] SurfaceBindingsOf(IReadOnlyList<ClothView.Binding> cloth, SkinnedMeshRenderer skin)
        {
            int n = 0;
            for (int i = 0; i < cloth.Count; i++)
                if (cloth[i].Renderer == skin && cloth[i].Submesh >= 0) n++;
            if (n == 0) return Array.Empty<SurfaceBinding>();
            var result = new SurfaceBinding[n];
            int k = 0;
            for (int i = 0; i < cloth.Count; i++)
                if (cloth[i].Renderer == skin && cloth[i].Submesh >= 0)
                    result[k++] = new SurfaceBinding(cloth[i].Submesh, cloth[i].Surface);
            return result;
        }

        /// <summary>
        /// The weights <paramref name="mesh"/>'s cloth surfaces (<paramref name="cloth"/>: the bindings of its renderer)
        /// are drawn by when nothing moves them: a free vertex that follows the legs deeper than the pin it hangs from
        /// (a pin the model marks, the nearest along the cloth as <see cref="ClothFallback"/> finds it) gives its leg
        /// weight to that pin, and every copy of a slot with it. A vertex already within its pin's, and a piece the model
        /// pins nowhere (it hangs where the exporter bound it), are kept. Null when no vertex changes.
        /// </summary>
        internal static BoneWeight[]? Hang(Mesh mesh, IReadOnlyList<ClothView.Binding> cloth, byte[] depth) =>
            Hang(new MeshSource(mesh), cloth, depth);

        /// <summary>
        /// The same from what a hair preparation holds of the mesh (lane B246): its arrays, filled as the mesh's
        /// getters fill their lists, so the worker runs the one arithmetic.
        /// </summary>
        internal static BoneWeight[]? Hang(ISource mesh, IReadOnlyList<ClothView.Binding> cloth, byte[] depth)
        {
            int n = 0;
            for (int i = 0; i < cloth.Count; i++)
                if (cloth[i].Renderer is SkinnedMeshRenderer && cloth[i].Submesh >= 0) n++;
            if (n == 0) return null;
            var surfaces = new SurfaceBinding[n];
            int k = 0;
            for (int i = 0; i < cloth.Count; i++)
                if (cloth[i].Renderer is SkinnedMeshRenderer && cloth[i].Submesh >= 0)
                    surfaces[k++] = new SurfaceBinding(cloth[i].Submesh, cloth[i].Surface);
            return Hang(mesh, surfaces, depth);
        }

        /// <summary>
        /// Lane B258: worker-safe overload taking <see cref="SurfaceBinding"/>s directly (no renderer reference).
        /// </summary>
        internal static BoneWeight[]? Hang(ISource mesh, IReadOnlyList<SurfaceBinding> cloth, byte[] depth)
        {
            var source = mesh.Weights;
            int count = mesh.VertexCount;
            if (source.Length != count || cloth.Count == 0) return null;
            var vertices = new List<Vector3>(count);
            mesh.Vertices(vertices);
            var colours = new List<Color>(count);
            mesh.Colours(colours);
            if (colours.Count != count) return null;
            var bind = mesh.Bindposes;
            var origins = new Vector3[bind.Length];
            for (int b = 0; b < bind.Length; b++) origins[b] = bind[b].inverse.MultiplyPoint3x4(Vector3.zero);
            var weights = source;
            for (int round = 0; round < 4; round++)
            {
                var moved = Pass(mesh, cloth, depth, weights, vertices, colours, origins);
                if (moved == null) break;
                weights = moved;
            }
            return ReferenceEquals(weights, source) ? null : weights;
        }

        /// <summary>
        /// Lane B258: the minimal arrays <see cref="Hang(ISource, IReadOnlyList{SurfaceBinding}, byte[])"/> reads of a
        /// Unity <see cref="Mesh"/>, captured once on the main thread so the garment pass runs on a worker.
        /// </summary>
        internal sealed class MeshArrays : ISource
        {
            private static readonly List<Vector3> ScratchVertices = new(1 << 14);
            private static readonly List<Color> ScratchColours = new(1 << 14);
            private static readonly List<Vector4> ScratchUvs = new(1 << 14);

            private readonly int _vertexCount;
            private readonly int _submeshCount;
            private readonly BoneWeight[] _weights;
            private readonly Matrix4x4[] _bindposes;
            private readonly Vector3[] _vertices;
            private readonly float[] _red;
            private readonly int[]?[] _triangles;
            private readonly Vector4[]?[] _uvs;

            private MeshArrays(
                int vertexCount,
                int submeshCount,
                BoneWeight[] weights,
                Matrix4x4[] bindposes,
                Vector3[] vertices,
                float[] red,
                int[]?[] triangles,
                Vector4[]?[] uvs)
            {
                _vertexCount = vertexCount;
                _submeshCount = submeshCount;
                _weights = weights;
                _bindposes = bindposes;
                _vertices = vertices;
                _red = red;
                _triangles = triangles;
                _uvs = uvs;
            }

            /// <summary>Main thread: reads only the streams needed for <paramref name="cloth"/>. Null when nothing can change.</summary>
            internal static MeshArrays? Capture(Mesh source, IReadOnlyList<SurfaceBinding> cloth)
            {
                if (source == null || !source.isReadable || cloth.Count == 0) return null;
                int count = source.vertexCount;
                int subCount = source.subMeshCount;
                if (count == 0 || subCount == 0) return null;
                ScratchColours.Clear();
                source.GetColors(ScratchColours);
                if (ScratchColours.Count != count) return null;
                var weights = source.boneWeights;
                if (weights.Length != count) return null;
                var bindposes = source.bindposes;
                ScratchVertices.Clear();
                source.GetVertices(ScratchVertices);
                if (ScratchVertices.Count != count) return null;
                var vertices = new Vector3[count];
                ScratchVertices.CopyTo(vertices);
                var red = new float[count];
                for (int i = 0; i < count; i++) red[i] = ScratchColours[i].r;
                var triangles = new int[]?[subCount];
                var uvs = new Vector4[]?[8];
                bool anySurface = false;
                for (int i = 0; i < cloth.Count; i++)
                {
                    var b = cloth[i];
                    if ((uint)b.Submesh >= (uint)subCount) continue;
                    int ch = b.Surface.UV;
                    if ((uint)ch >= 8u) continue;
                    if (uvs[ch] == null)
                    {
                        ScratchUvs.Clear();
                        source.GetUVs(ch, ScratchUvs);
                        if (ScratchUvs.Count == count) uvs[ch] = ScratchUvs.ToArray();
                    }
                    if (uvs[ch] == null) continue;
                    if (triangles[b.Submesh] == null) triangles[b.Submesh] = source.GetTriangles(b.Submesh);
                    anySurface = true;
                }
                if (!anySurface) return null;
                return new MeshArrays(count, subCount, weights, bindposes, vertices, red, triangles, uvs);
            }

            public int VertexCount => _vertexCount;
            public int SubmeshCount => _submeshCount;
            public BoneWeight[] Weights => _weights;
            public Matrix4x4[] Bindposes => _bindposes;

            public void Vertices(List<Vector3> into)
            {
                into.Clear();
                for (int i = 0; i < _vertices.Length; i++) into.Add(_vertices[i]);
            }

            public void Colours(List<Color> into)
            {
                into.Clear();
                for (int i = 0; i < _red.Length; i++) into.Add(new Color(_red[i], 0f, 0f, 0f));
            }

            public void Uvs(int channel, List<Vector4> into)
            {
                into.Clear();
                if ((uint)channel >= 8u || _uvs[channel] == null) return;
                var src = _uvs[channel]!;
                for (int i = 0; i < src.Length; i++) into.Add(src[i]);
            }

            public void Triangles(int submesh, List<int> into)
            {
                into.Clear();
                if ((uint)submesh >= (uint)_triangles.Length || _triangles[submesh] == null) return;
                var src = _triangles[submesh]!;
                for (int i = 0; i < src.Length; i++) into.Add(src[i]);
            }
        }

        /// <summary>
        /// What <see cref="Hang"/> reads of a mesh: a mesh, or the arrays a hair preparation holds. Each fills its
        /// list as the mesh's getter does.
        /// </summary>
        internal interface ISource
        {
            int VertexCount { get; }
            int SubmeshCount { get; }
            BoneWeight[] Weights { get; }
            Matrix4x4[] Bindposes { get; }
            void Vertices(List<Vector3> into);
            void Colours(List<Color> into);
            void Uvs(int channel, List<Vector4> into);
            void Triangles(int submesh, List<int> into);
        }

        private sealed class MeshSource : ISource
        {
            private readonly Mesh _mesh;

            internal MeshSource(Mesh mesh) => _mesh = mesh;

            public int VertexCount => _mesh.vertexCount;
            public int SubmeshCount => _mesh.subMeshCount;
            public BoneWeight[] Weights => _mesh.boneWeights;
            public Matrix4x4[] Bindposes => _mesh.bindposes;
            public void Vertices(List<Vector3> into) => _mesh.GetVertices(into);
            public void Colours(List<Color> into) => _mesh.GetColors(into);
            public void Uvs(int channel, List<Vector4> into) => _mesh.GetUVs(channel, into);
            public void Triangles(int submesh, List<int> into) => _mesh.GetTriangles(into, submesh);
        }

        /// <summary>One pass of <see cref="Hang(ISource, IReadOnlyList{SurfaceBinding}, byte[])"/> over every bound surface; null when it moved nothing.</summary>
        private static BoneWeight[]? Pass(ISource mesh, IReadOnlyList<SurfaceBinding> cloth, byte[] depth, BoneWeight[] weights,
            List<Vector3> vertices, List<Color> colours, Vector3[] origins)
        {
            int count = vertices.Count;
            var uvs = new List<Vector4>(count);
            var triangles = new List<int>(768);
            var slot = new float[count];
            var red = new float[count];
            for (int i = 0; i < count; i++) red[i] = colours[i].r;
            BoneWeight[]? result = null;
            for (int c = 0; c < cloth.Count; c++)
            {
                var binding = cloth[c];
                if (binding.Submesh < 0 || binding.Submesh >= mesh.SubmeshCount) continue;
                uvs.Clear();
                mesh.Uvs(binding.Surface.UV, uvs);
                if (uvs.Count != count) continue;
                for (int i = 0; i < count; i++) slot[i] = uvs[i].x;
                mesh.Triangles(binding.Submesh, triangles);
                var topology = ClothFallback.Build(vertices, slot, red, triangles, weights, binding.Surface.First, binding.Surface.Count, origins);
                if (topology == null || topology.Free == 0) continue;
                // the vertices of each slot: the copies a seam splits a position into share one
                var ofSlot = new List<int>?[binding.Surface.Count];
                foreach (int v in triangles)
                {
                    int k = Mathf.RoundToInt(slot[v]) - binding.Surface.First;
                    if ((uint)k >= (uint)ofSlot.Length || (uint)v >= (uint)count) continue;
                    (ofSlot[k] ??= new List<int>(2)).Add(v);
                }
                for (int k = 0; k < topology.Count; k++)
                {
                    int anchor = topology.Anchor[k];
                    if (topology.Pinned[k] || anchor < 0 || topology.Rep[anchor] < 0 || ofSlot[k] == null) continue;
                    int mark = topology.Rep[anchor];
                    if (red[mark] > 0.3f) continue;   // pinned by the simulation, not sewn on: not a pin of the model
                    var to = weights[mark];
                    foreach (int v in ofSlot[k])
                    {
                        var from = result != null ? result[v] : weights[v];
                        if (!Deeper(from, to, depth)) continue;
                        result ??= (BoneWeight[])weights.Clone();
                        result[v] = OffLegs(from, to, OnLegs(from, depth), depth);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// <paramref name="from"/> with the weight its leg bones (<see cref="LegDepth"/>) carry given to <paramref
        /// name="to"/>: what is left of its own weight, scaled to 1 - <paramref name="share"/>, and <paramref
        /// name="share"/> of <paramref name="to"/>'s, as the four largest influences, adding up to 1.
        /// </summary>
        internal static BoneWeight OffLegs(in BoneWeight from, in BoneWeight to, float share, byte[] depth)
        {
            var bones = new int[8];
            var amounts = new float[8];
            int n = 0;
            void Add(int bone, float weight)
            {
                if (weight <= 0f) return;
                int at = Array.IndexOf(bones, bone, 0, n);
                if (at < 0) { bones[n] = bone; amounts[n] = weight; n++; }
                else amounts[at] += weight;
            }
            float Own(int bone, float weight) =>
                weight > 0f && (uint)bone < (uint)depth.Length && depth[bone] != 0 ? 0f : weight;
            Add(from.boneIndex0, Own(from.boneIndex0, from.weight0)); Add(from.boneIndex1, Own(from.boneIndex1, from.weight1));
            Add(from.boneIndex2, Own(from.boneIndex2, from.weight2)); Add(from.boneIndex3, Own(from.boneIndex3, from.weight3));
            Add(to.boneIndex0, to.weight0 * share); Add(to.boneIndex1, to.weight1 * share);
            Add(to.boneIndex2, to.weight2 * share); Add(to.boneIndex3, to.weight3 * share);
            for (int k = 0; k < 4 && k < n; k++)
            {
                int best = k;
                for (int j = k + 1; j < n; j++) if (amounts[j] > amounts[best]) best = j;
                (bones[k], bones[best]) = (bones[best], bones[k]);
                (amounts[k], amounts[best]) = (amounts[best], amounts[k]);
            }
            int used = Math.Min(4, n);
            float sum = 0f;
            for (int k = 0; k < used; k++) sum += amounts[k];
            var r = new BoneWeight();
            if (sum <= 0f) return r;
            r.boneIndex0 = bones[0]; r.weight0 = amounts[0] / sum;
            if (used > 1) { r.boneIndex1 = bones[1]; r.weight1 = amounts[1] / sum; }
            if (used > 2) { r.boneIndex2 = bones[2]; r.weight2 = amounts[2] / sum; }
            if (used > 3) { r.boneIndex3 = bones[3]; r.weight3 = amounts[3] / sum; }
            return r;
        }

        /// <summary>
        /// How much a surface's own pins hold its slots while the low-poly cloth of the game drives it (<see
        /// cref="Looks.ModelDetail.ClothRetargetMap.SurfaceTransfer"/>): 1 at a pin, one half at a slot an edge of the
        /// surface joins to a pin, else 0. The high-detail garment is sewn to the body along pins the low-poly cloth does
        /// not know: driven point for point it leaves them. <paramref name="slots"/>: each vertex's slot, <paramref
        /// name="pin"/>: whether each vertex is a pin. Null when nothing is held.
        /// </summary>
        internal static float[]? PinHold(IReadOnlyList<int> triangles, IReadOnlyList<int> slots, bool[] pin, int count)
        {
            var hold = new float[count];
            for (int v = 0; v < slots.Count && v < pin.Length; v++)
                if ((uint)slots[v] < (uint)count && pin[v]) hold[slots[v]] = 1f;
            for (int t = 0; t + 2 < triangles.Count; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = triangles[t + e], b = triangles[t + (e + 1) % 3];
                    if ((uint)a >= (uint)slots.Count || (uint)b >= (uint)slots.Count) continue;
                    a = slots[a]; b = slots[b];
                    if ((uint)a >= (uint)count || (uint)b >= (uint)count) continue;
                    if (hold[a] >= 1f && hold[b] <= 0f) hold[b] = 0.5f;
                    else if (hold[b] >= 1f && hold[a] <= 0f) hold[a] = 0.5f;
                }
            foreach (float h in hold) if (h > 0f) return hold;
            return null;
        }
    }
}
