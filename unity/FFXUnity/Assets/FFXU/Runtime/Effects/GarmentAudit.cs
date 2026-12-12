// FFXU (lane B247): a drawn character's cloth surfaces, measured the way ClassicSurface.hlsl draws them.
// Pure C# (MIT OR Apache-2.0). For the checks: it allocates.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// For each cloth surface of a character: where its vertices are drawn (<c>lerp(skinned, atlas, w)</c>, with the
    /// renderer's own <c>_ClothBase</c> and the atlas as it stands) against its bind pose: how far its edges are
    /// stretched, how far vertices that share a bind position (a seam, inside a surface or between two) are drawn
    /// apart, and how far its pins left their own skin. Distances are in bind units.
    /// </summary>
    internal static class GarmentAudit
    {
        internal struct Surface
        {
            public int Submesh, Piece, Slots, Vertices;
            /// <summary>The atlas base the renderer draws with (int.MinValue: skinned, no driver).</summary>
            public int Base;
            /// <summary>Vertices the atlas moves (w &gt; 0.001) and those held part way (0.001 &lt; w &lt; 0.999).</summary>
            public int Weighted, Fractional, Pins;
            public float MaxStretch, MinStretch, MaxSeam, PinOff;
            public int StretchA, StretchB, SeamA, SeamB;
        }

        /// <summary>Two vertices this close in the bind pose share a position.</summary>
        internal const float Same = 0.02f;

        private static Mesh? _bake;
        private static readonly MaterialPropertyBlock Block = new();
        private static readonly List<Vector3> Buffer = new(), Skin = new(), Drawn = new(), Mine = new();
        private static readonly List<Vector4> Uvs = new();
        private static readonly List<int> Tris = new(), ClothSubs = new(), Partners = new();
        private static BoneWeight[] _weights = Array.Empty<BoneWeight>();
        private static Color32[] _colours = Array.Empty<Color32>();
        private static bool[] _inSub = Array.Empty<bool>(), _pin = Array.Empty<bool>();
        private static int[] _seen = Array.Empty<int>();
        private static float[] _w = Array.Empty<float>();
        private static readonly Dictionary<long, List<int>> At = new();
        private static long Key(Vector3 p) =>
            (long)Math.Round(p.x / Same) * 4000003L + (long)Math.Round(p.y / Same) * 4001L + (long)Math.Round(p.z / Same);

        /// <summary>
        /// Measures the cloth surfaces of <paramref name="model"/>'s enabled skinned renderers: one <see cref="Surface"/> each,
        /// appended to <paramref name="into"/>. <paramref name="cloth"/> is the model's bindings
        /// (<see cref="ClassicLibrary.Instance.Cloth"/>), <paramref name="texels"/> the atlas the shader reads (null: none),
        /// blended at <paramref name="alpha"/>. Returns how many surfaces it measured.
        /// </summary>
        internal static int Measure(ClassicLibrary.Instance model, IReadOnlyList<ClothView.Binding> cloth, Vector4[]? texels, float alpha, List<Surface> into)
        {
            int n = 0;
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer smr || smr.sharedMesh is not { isReadable: true } mesh || !smr.enabled) continue;
                ClothSubs.Clear();
                for (int b = 0; b < cloth.Count; b++)
                    if (cloth[b].Renderer == smr && cloth[b].Submesh >= 0 && cloth[b].Submesh < mesh.subMeshCount) ClothSubs.Add(b);
                if (ClothSubs.Count == 0) continue;
                _bake ??= new Mesh { name = "GarmentAudit" };
                _bake.Clear();
                smr.BakeMesh(_bake, true);
                // BakeMesh(useScale) writes the renderer's local space with its scale applied
                var toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                mesh.GetVertices(Buffer);
                _bake.GetVertices(Drawn);
                int count = Math.Min(Buffer.Count, Drawn.Count);
                if (count == 0) continue;
                Skin.Clear();
                for (int i = 0; i < count; i++) Skin.Add(toWorld.MultiplyPoint3x4(Drawn[i]));
                var bind = Buffer;
                _weights = mesh.boneWeights;
                _colours = mesh.colors32;
                float scale = ScaleOf(mesh, Skin, count);
                Grow(count);
                // every vertex as the surface that uses it draws it (a vertex no cloth surface uses: its skin)
                for (int i = 0; i < count; i++) Drawn[i] = Skin[i];
                foreach (int b in ClothSubs) DrawVertices(mesh, cloth[b], Skin, texels, alpha, count, Drawn);
                At.Clear();
                for (int v = 0; v < count; v++)
                {
                    long key = Key(bind[v]);
                    if (!At.TryGetValue(key, out var list)) At[key] = list = new List<int>(2);
                    list.Add(v);
                }
                foreach (int b in ClothSubs)
                {
                    var binding = cloth[b];
                    smr.GetPropertyBlock(Block, binding.Submesh);
                    var cb = Block.GetVector(ClothView.BaseProperty);
                    Uvs.Clear();
                    mesh.GetUVs(binding.Surface.UV, Uvs);
                    bool on = cb.y > 0.5f && texels != null && Uvs.Count >= count;
                    var f = new Surface { Submesh = binding.Submesh, Piece = binding.Surface.Piece, Slots = binding.Surface.Count, Base = on ? (int)cb.x : int.MinValue, MinStretch = float.MaxValue };
                    mesh.GetTriangles(Tris, binding.Submesh);
                    f.Vertices = Tris.Count;
                    Array.Clear(_inSub, 0, count);
                    foreach (int v in Tris) { _inSub[v] = true; _w[v] = 0f; }
                    Mine.Clear();
                    for (int i = 0; i < count; i++) Mine.Add(Skin[i]);
                    var mine = Mine;
                    if (on) DrawVertices(mesh, binding, Skin, texels, alpha, count, mine);
                    for (int t = 0; t + 2 < Tris.Count; t += 3)
                        for (int e = 0; e < 3; e++)
                        {
                            int a = Tris[t + e], c = Tris[t + (e + 1) % 3];
                            if ((uint)c >= (uint)count || (uint)a >= (uint)count) continue;
                            float rest = Vector3.Distance(bind[a], bind[c]) * scale;
                            if (rest < 0.05f) continue;
                            float ratio = Vector3.Distance(mine[a], mine[c]) / rest;
                            if (ratio > f.MaxStretch) { f.MaxStretch = ratio; f.StretchA = a; f.StretchB = c; }
                            if (ratio < f.MinStretch) f.MinStretch = ratio;
                        }
                    for (int t = 0; t < Tris.Count; t++)
                    {
                        int v = Tris[t];
                        if ((uint)v >= (uint)count || _seen[v] == n + 1) continue;
                        _seen[v] = n + 1;
                        float w = _w[v];
                        if (w > 0.001f) f.Weighted++;
                        if (w > 0.001f && w < 0.999f) f.Fractional++;
                        if (_pin[v])
                        {
                            f.Pins++;
                            f.PinOff = Mathf.Max(f.PinOff, Vector3.Distance(mine[v], Skin[v]) / scale);
                        }
                        Partners.Clear();
                        if (At.TryGetValue(Key(bind[v]), out var list))
                            foreach (int u in list)
                                if (u != v && (uint)u < (uint)count && (bind[u] - bind[v]).sqrMagnitude < Same * Same) Partners.Add(u);
                        foreach (int u in Partners)
                        {
                            float gap = Vector3.Distance(mine[v], _inSub[u] ? mine[u] : Drawn[u]) / scale;
                            if (gap > f.MaxSeam) { f.MaxSeam = gap; f.SeamA = v; f.SeamB = u; }
                        }
                    }
                    into.Add(f);
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// The vertices of <paramref name="binding"/>'s submesh as the shader draws them, over <paramref name="into"/> (their
        /// skin elsewhere), and the atlas weight each was given (<see cref="_w"/>). Whether the surface is driven is read
        /// again from the renderer (a surface with no base keeps its skin).
        /// </summary>
        private static void DrawVertices(Mesh mesh, ClothView.Binding binding, List<Vector3> skin, Vector4[]? texels, float alpha, int count, List<Vector3> into)
        {
            binding.Renderer.GetPropertyBlock(Block, binding.Submesh);
            var cb = Block.GetVector(ClothView.BaseProperty);
            if (cb.y <= 0.5f || texels == null) return;
            Uvs.Clear();
            mesh.GetUVs(binding.Surface.UV, Uvs);
            if (Uvs.Count < count) return;
            mesh.GetTriangles(Tris, binding.Submesh);
            int first = (int)cb.x;
            for (int t = 0; t < Tris.Count; t++)
            {
                int v = Tris[t];
                if ((uint)v >= (uint)count) continue;
                int slot = first + Mathf.RoundToInt(Uvs[v].x);
                if (slot < 0 || 2 * slot + 1 >= texels.Length) continue;
                var c = Vector4.Lerp(texels[2 * slot], texels[2 * slot + 1], alpha);
                if (!Finite(c)) continue;
                float w = Mathf.Clamp01(c.w);
                into[v] = w <= 0f ? skin[v] : Vector3.LerpUnclamped(skin[v], new Vector3(c.x, c.y, c.z), w);
                _w[v] = w;
            }
        }

        private static bool Finite(Vector4 c) => !(float.IsNaN(c.x + c.y + c.z + c.w) || float.IsInfinity(c.x + c.y + c.z + c.w));

        /// <summary>
        /// World units per bind unit: the mean over the mesh's edges whose two ends are rigid to one bone.
        /// </summary>
        private static float ScaleOf(Mesh mesh, List<Vector3> skin, int count)
        {
            double sum = 0; int n = 0;
            var w = _weights;
            if (w.Length == count)
                for (int s = 0; s < mesh.subMeshCount && n < 400; s++)
                {
                    mesh.GetTriangles(Tris, s);
                    for (int t = 0; t + 2 < Tris.Count && n < 400; t += 3)
                        for (int e = 0; e < 3 && n < 400; e++)
                        {
                            int a = Tris[t + e], b = Tris[t + (e + 1) % 3];
                            if ((uint)a >= (uint)count || (uint)b >= (uint)count || w[a].weight0 < 0.99f || w[b].weight0 < 0.99f || w[a].boneIndex0 != w[b].boneIndex0) continue;
                            float rest = Vector3.Distance(Buffer[a], Buffer[b]);
                            if (rest < 0.05f) continue;
                            sum += Vector3.Distance(skin[a], skin[b]) / rest; n++;
                        }
                }
            if (n > 0) return (float)(sum / n);
            return 1f;
        }

        private static void Grow(int count)
        {
            int size = Math.Max(count, Math.Max(_inSub.Length, 64));
            if (_inSub.Length < count)
            {
                _inSub = new bool[size * 2]; _pin = new bool[size * 2]; _seen = new int[size * 2]; _w = new float[size * 2];
            }
            Array.Clear(_seen, 0, count);
            for (int i = 0; i < count; i++) _pin[i] = _colours.Length == count && _colours[i].r <= 76;
        }

        /// <summary>One line for a report.</summary>
        internal static string Describe(in Surface f)
        {
            var sb = new StringBuilder(240);
            Append(sb, in f);
            return sb.ToString();
        }

        internal static void Append(StringBuilder sb, in Surface f)
        {
            sb.Append("sub ").Append(f.Submesh).Append(" piece ").Append(f.Piece).Append(" x").Append(f.Slots);
            sb.Append(f.Base == int.MinValue ? " skinned (no driver)" : " base " + f.Base);
            sb.Append(": ").Append(f.Vertices / 3).Append(" triangle(s), moved by the atlas ").Append(f.Weighted).Append(", part way ").Append(f.Fractional)
              .Append(", pin(s) ").Append(f.Pins).Append(" off their skin ").Append(f.PinOff.ToString("F2"));
            if (f.Vertices != 0)
                sb.Append("; edge stretch max ").Append(f.MaxStretch.ToString("F2")).Append(" (v").Append(f.StretchA).Append("-v").Append(f.StretchB).Append("), min ")
                  .Append(f.MinStretch.ToString("F2"));
            sb.Append("; seam gap max ").Append(f.MaxSeam.ToString("F2")).Append(" (v").Append(f.SeamA).Append("-v").Append(f.SeamB).Append(')');
        }
    }
}
