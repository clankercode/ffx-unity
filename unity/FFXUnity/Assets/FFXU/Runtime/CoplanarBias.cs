#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B503 (decal-flicker): ordered coplanar drawing. The game's rooms carry stacked decal layers —
    /// wall glyphs, carvings, floor marks — that sit 1e-5..1e-3 units apart, under two 24-bit depth steps at
    /// real camera distances (the omeg00 glyph wall: 0.31-0.62 steps at 52 m with near 1; census steps-table).
    /// The game resolves them by its draw order (MeshExtras.RenderOrder →
    /// <see cref="ClassicMaterials.EffectiveRenderOrder"/> → the render queue), which Unity honours for
    /// blending but not for depth: with depth writes on the later layer still loses wherever the depth test
    /// disagrees, and near-coplanar layers swap per pixel (flicker).
    /// The fix gives every renderer in a near-coplanar cluster a small depth offset toward the camera
    /// (the map shader's <c>_CoplanarBias</c>: rank × 1 mm, applied in the depth-tested passes only), so
    /// depth agrees with the game's layer order whatever the camera's depth precision. Rank is the layer's
    /// place among the distinct effective render orders that share a quantized world-space plane (the
    /// census quantization: canonical normal sign, 2 dp normal, 0.1 m offset bucket); clusters that span one
    /// order keep no offset. Applied once at map instantiate over readable parts (the RoomColliders
    /// precedent); a part that touches several ranked clusters takes its smallest rank, so a part never
    /// hides a lower layer it also carries.
    /// </summary>
    internal static class CoplanarBias
    {
        /// <summary>1 mm per rank: 6.20 depth steps at 52 m with near 1, 3.10 with near 0.5 (steps-table).</summary>
        internal const float BiasPerRank = 0.001f;
        internal const string Property = "_CoplanarBias";

        /// <summary>
        /// The census's plane quantization as one key: the normal rounded to 2 dp with its sign canonicalised
        /// (first non-zero rounded component positive), the plane offset in 0.1 m buckets. Near-coplanar layer
        /// gaps (the census's 1e-4..5e-4 widest) always share one bucket; the 1 mm bias is 100× smaller than
        /// the bucket, so ranking inside a cluster never inverts real separations.
        /// </summary>
        internal static long PlaneKey(Vector3 normal, float offset)
        {
            float len = normal.magnitude;
            if (!(len > 1e-12f)) return 0;
            int nx = Mathf.RoundToInt(normal.x / len * 100f);
            int ny = Mathf.RoundToInt(normal.y / len * 100f);
            int nz = Mathf.RoundToInt(normal.z / len * 100f);
            // canonical sign: the first non-zero rounded component is positive
            int lead = nx != 0 ? nx : ny != 0 ? ny : nz;
            if (lead < 0) { nx = -nx; ny = -ny; nz = -nz; }
            long bucket = Mathf.RoundToInt(offset * 10f);
            const long bucketSpan = 80_000; // room planes sit within ±8e3 units of the origin
            // manual clamp: Mathf.Clamp's long arguments would resolve to its float overload (CS0266)
            if (bucket < -bucketSpan) bucket = -bucketSpan;
            else if (bucket >= bucketSpan) bucket = bucketSpan - 1;
            const long nScale = 201; // rounded components span -100..100
            long packed = ((nx + 100) * nScale + (ny + 100)) * nScale + (nz + 100);
            return packed * (bucketSpan * 2) + (bucket + bucketSpan);
        }

        /// <summary>
        /// Per-item bias for items already grouped by <see cref="PlaneKey"/>: within a cluster that spans
        /// two or more distinct orders, each item takes rank(order) × <see cref="BiasPerRank"/>; a
        /// single-order cluster, and items on unshared planes, take 0.
        /// </summary>
        internal static float[] Biases(long[] planeKeys, long[] orders)
        {
            // Stub for the fail-first commit: the ranking lands with the fix — the tests fail until then.
            return new float[planeKeys.Length];
#pragma warning disable CS0162
            var biases = new float[planeKeys.Length];
            var clusters = new Dictionary<long, List<int>>();
            for (int i = 0; i < planeKeys.Length; i++)
            {
                if (!clusters.TryGetValue(planeKeys[i], out var members)) clusters[planeKeys[i]] = members = new List<int>();
                members.Add(i);
            }
            var distinct = new List<long>();
            foreach (var members in clusters.Values)
            {
                if (members.Count < 2) continue;
                distinct.Clear();
                foreach (int i in members)
                    if (!distinct.Contains(orders[i])) distinct.Add(orders[i]);
                if (distinct.Count < 2) continue;
                distinct.Sort();
                foreach (int i in members)
                    biases[i] = (distinct.IndexOf(orders[i]) + 1) * BiasPerRank;
            }
            return biases;
        }
#pragma warning restore CS0162

        /// <summary>Applies the offsets to a freshly instantiated classic map (main thread, once).</summary>
        internal static void Apply(ClassicLibrary.Instance instance)
        {
            var matrix = new Matrix4x4();
            var keys = new List<long>();
            var orders = new List<long>();
            var partOf = new List<int>();
            var partMinRank = new Dictionary<int, int>();
            var a = new Vector3[3];
            for (int p = 0; p < instance.Parts.Count; p++)
            {
                var part = instance.Parts[p];
                if (part.Mesh == null || !part.Mesh.isReadable) continue;
                var renderer = part.Renderer;
                if (renderer == null) continue;
                long order = ClassicMaterials.EffectiveRenderOrder(part.Meta.RenderOrder ?? 0, part.Meta.DobjKind ?? 0);
                matrix = renderer.transform.localToWorldMatrix;
                var verts = part.Mesh.vertices;
                int sampled = 0;
                for (int s = 0; s < part.Mesh.subMeshCount; s++)
                {
                    int[] tris;
                    try { tris = part.Mesh.GetTriangles(s, true); }
                    catch { continue; }
                    int count = tris.Length / 3;
                    if (count == 0) continue;
                    // cap per part: coplanar decal layers are large; 2048 sampled triangles still find them
                    int stride = Mathf.Max(1, Mathf.CeilToInt(count / 2048f));
                    for (int t = 0; t < count; t += stride)
                    {
                        a[0] = matrix.MultiplyPoint3x4(verts[tris[t * 3]]);
                        a[1] = matrix.MultiplyPoint3x4(verts[tris[t * 3 + 1]]);
                        a[2] = matrix.MultiplyPoint3x4(verts[tris[t * 3 + 2]]);
                        var n = Vector3.Cross(a[1] - a[0], a[2] - a[0]);
                        if (!(n.sqrMagnitude > 1e-20f)) continue;
                        n.Normalize();
                        keys.Add(PlaneKey(n, Vector3.Dot(n, a[0])));
                        orders.Add(order);
                        partOf.Add(p);
                        sampled++;
                    }
                }
                _ = sampled; // a part with no sampleable triangles simply takes no offset
            }
            var biases = Biases(keys.ToArray(), orders.ToArray());
            for (int i = 0; i < biases.Length; i++)
            {
                if (biases[i] <= 0f) continue;
                int p = partOf[i];
                int rank = Mathf.RoundToInt(biases[i] / BiasPerRank);
                if (!partMinRank.TryGetValue(p, out int cur) || rank < cur) partMinRank[p] = rank;
            }
            var block = new MaterialPropertyBlock();
            foreach (var kv in partMinRank)
            {
                var part = instance.Parts[kv.Key];
                if (part.Renderer == null) continue;
                part.Renderer.GetPropertyBlock(block);
                block.SetFloat(Property, kv.Value * BiasPerRank);
                part.Renderer.SetPropertyBlock(block);
            }
        }
    }
}
