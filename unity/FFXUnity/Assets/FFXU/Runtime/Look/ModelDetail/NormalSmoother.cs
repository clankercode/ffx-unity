// FFXU (lanes B90, B116): position-welded angle-weighted smooth normals.
// Pure C# implementation (MIT OR Apache-2.0); thread-safe (no UnityEngine.Object calls in cluster/normal math).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ModelDetail
{
    internal readonly struct MeshProcessStats
    {
        public readonly int OriginalVertices, OriginalTriangles;
        public readonly int OutputVertices, OutputTriangles;
        public readonly int WeldedPositions, SplitNormalPositions, SubdividedTriangles;
        public readonly double ElapsedMs;

        public MeshProcessStats(
            int origV, int origT, int outV, int outT,
            int weldedPos, int splitNormPos, int subTris, double elapsedMs)
        {
            OriginalVertices = origV;
            OriginalTriangles = origT;
            OutputVertices = outV;
            OutputTriangles = outT;
            WeldedPositions = weldedPos;
            SplitNormalPositions = splitNormPos;
            SubdividedTriangles = subTris;
            ElapsedMs = elapsedMs;
        }
    }

    /// <summary>
    /// Builds position-welded vertex clusters that bridge UV and shading seams while keeping opposite-facing
    /// double-sided hair/cloth cards separate (dot &lt; <see cref="BackfaceDotCutoff"/>).
    /// </summary>
    internal static class NormalSmoother
    {
        /// <summary>Quantization scale (1e-4 model units; a character is ~17.5 units tall).</summary>
        internal const float QuantScale = 10000f;

        /// <summary>
        /// Two coincident vertices with original normals below this dot product stay in separate clusters so
        /// double-sided hair cards and thin cloth sheets do not cancel their normals to zero (~105 degrees).
        /// </summary>
        internal const float BackfaceDotCutoff = -0.25f;

        internal readonly struct QuantKey : IEquatable<QuantKey>
        {
            public readonly int X, Y, Z;
            public QuantKey(Vector3 p)
            {
                X = (int)Math.Round(p.x * QuantScale);
                Y = (int)Math.Round(p.y * QuantScale);
                Z = (int)Math.Round(p.z * QuantScale);
            }
            public bool Equals(QuantKey other) => X == other.X && Y == other.Y && Z == other.Z;
            public override bool Equals(object? obj) => obj is QuantKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        }

        /// <summary>
        /// Assigns each vertex index to a welded cluster index (<c>0..clusterCount-1</c>). Coincident vertices are
        /// merged into the same cluster unless their original normals point nearly opposite (double-sided sheets).
        /// Thread-safe.
        /// </summary>
        internal static int[] BuildClusters(
            Vector3[] positions,
            Vector3[] normals,
            out int clusterCount,
            out int uniquePositions,
            out int splitNormalPositions)
        {
            int n = positions.Length;
            var vertToCluster = new int[n];
            var buckets = new Dictionary<QuantKey, List<int>>(n);
            var clusterRepNormals = new List<Vector3>(n);
            int splitCount = 0;

            for (int i = 0; i < n; i++)
            {
                var key = new QuantKey(positions[i]);
                Vector3 ni = i < normals.Length && normals[i].sqrMagnitude > 1e-8f
                    ? normals[i].normalized
                    : Vector3.up;

                if (!buckets.TryGetValue(key, out var list))
                {
                    int cid = clusterRepNormals.Count;
                    clusterRepNormals.Add(ni);
                    list = new List<int>(2) { cid };
                    buckets.Add(key, list);
                    vertToCluster[i] = cid;
                }
                else
                {
                    int bestCid = -1;
                    float bestDot = BackfaceDotCutoff;
                    for (int k = 0; k < list.Count; k++)
                    {
                        int cid = list[k];
                        float d = Vector3.Dot(clusterRepNormals[cid], ni);
                        if (d > bestDot)
                        {
                            bestDot = d;
                            bestCid = cid;
                        }
                    }
                    if (bestCid >= 0)
                    {
                        vertToCluster[i] = bestCid;
                    }
                    else
                    {
                        int cid = clusterRepNormals.Count;
                        clusterRepNormals.Add(ni);
                        list.Add(cid);
                        vertToCluster[i] = cid;
                    }
                }
            }

            // Count how many unique positions originally had split normals (dot < 0.999)
            var firstNorm = new Dictionary<QuantKey, Vector3>(buckets.Count);
            var markedSplit = new HashSet<QuantKey>();
            for (int i = 0; i < n; i++)
            {
                var key = new QuantKey(positions[i]);
                Vector3 ni = i < normals.Length && normals[i].sqrMagnitude > 1e-8f
                    ? normals[i].normalized
                    : Vector3.up;
                if (!firstNorm.TryGetValue(key, out var fn))
                    firstNorm.Add(key, ni);
                else if (Vector3.Dot(fn, ni) < 0.999f && markedSplit.Add(key))
                    splitCount++;
            }

            clusterCount = clusterRepNormals.Count;
            uniquePositions = buckets.Count;
            splitNormalPositions = splitCount;
            return vertToCluster;
        }

        /// <summary>
        /// Computes angle-weighted smooth normals across all submeshes using welded clusters. Thread-safe.
        /// </summary>
        internal static Vector3[] ComputeWeldedSmoothNormals(
            Vector3[] positions,
            Vector3[] origNormals,
            int[][] submeshIndices,
            out int uniquePositions,
            out int splitNormalPositions)
        {
            int n = positions.Length;
            var clusters = BuildClusters(positions, origNormals, out int clusterCount, out uniquePositions, out splitNormalPositions);
            var accum = new Vector3[clusterCount];

            for (int s = 0; s < submeshIndices.Length; s++)
            {
                var tris = submeshIndices[s];
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if ((uint)i0 >= (uint)n || (uint)i1 >= (uint)n || (uint)i2 >= (uint)n) continue;
                    Vector3 p0 = positions[i0], p1 = positions[i1], p2 = positions[i2];
                    Vector3 e01 = p1 - p0, e02 = p2 - p0;
                    Vector3 face = Vector3.Cross(e01, e02);
                    float area2 = face.magnitude;
                    if (area2 < 1e-10f) continue;
                    Vector3 fn = face / area2;

                    Vector3 e12 = p2 - p1;
                    float l01 = e01.magnitude, l02 = e02.magnitude, l12 = e12.magnitude;
                    float a0 = l01 > 1e-8f && l02 > 1e-8f ? (float)Math.Acos(Math.Clamp(Vector3.Dot(e01, e02) / (l01 * l02), -1f, 1f)) : 1f;
                    float a1 = l01 > 1e-8f && l12 > 1e-8f ? (float)Math.Acos(Math.Clamp(Vector3.Dot(-e01, e12) / (l01 * l12), -1f, 1f)) : 1f;
                    float a2 = Math.Max(0.01f, (float)Math.PI - a0 - a1);

                    accum[clusters[i0]] += fn * a0;
                    accum[clusters[i1]] += fn * a1;
                    accum[clusters[i2]] += fn * a2;
                }
            }

            var result = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 v = accum[clusters[i]];
                if (v.sqrMagnitude > 1e-10f)
                    result[i] = v.normalized;
                else if (i < origNormals.Length && origNormals[i].sqrMagnitude > 1e-10f)
                    result[i] = origNormals[i].normalized;
                else
                    result[i] = Vector3.up;
            }
            return result;
        }
    }
}
