// FFXU (lanes B90, B116): load-time Loop triangle subdivision for character hands with UV-seam welding,
// crack-free Red-Green transitions, NaN-safe top-4 skin-weight blending, UV/color/blend-shape carry-over,
// and cloth submesh locking. Pure C# worker-thread data path + main-thread Unity Mesh snapshot/upload.
// Implements Charles Loop's (1987) subdivision scheme (MIT OR Apache-2.0); no GPL/LGPL libraries.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using FFXU.Runtime.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.ModelDetail
{
    internal static class LoopSubdivider
    {
        /// <summary>
        /// Lane B173: classic low-poly hand smoothing stays classic-only and is skipped on replacement models
        /// (spec 2026-12-07 §4.5).
        /// </summary>
        internal static bool ShouldSmooth(Animation.IRigView? rig, string kind, string name)
        {
            if (rig is { IsReplacement: true })
            {
                Animation.RigReadAudit.NoteLoopSubdividerSkipped();
                return false;
            }
            return ModelDetailSettings.ShouldSmoothModel(kind, name);
        }

        internal sealed class BlendShapeData
        {
            public readonly string Name;
            public readonly float[] FrameWeights;
            public readonly Vector3[][] DeltaVertices;
            public readonly Vector3[][] DeltaNormals;
            public readonly Vector3[][] DeltaTangents;

            public BlendShapeData(string name, float[] weights, Vector3[][] dv, Vector3[][] dn, Vector3[][] dt)
            {
                Name = name;
                FrameWeights = weights;
                DeltaVertices = dv;
                DeltaNormals = dn;
                DeltaTangents = dt;
            }
        }

        /// <summary>Main-thread snapshot of a Unity Mesh for lock-free worker-thread Loop subdivision.</summary>
        internal sealed class MeshSnapshot
        {
            public readonly string Name;
            public readonly Vector3[] Vertices;
            public readonly Vector3[] Normals;
            public readonly Vector4[] Tangents;
            public readonly Color32[] Colors;
            public readonly BoneWeight[] BoneWeights;
            public readonly Matrix4x4[] Bindposes;
            public readonly Vector4[]?[] Uvs; // length 8
            public readonly int[][] SubmeshIndices;
            public readonly BlendShapeData[] BlendShapes;
            public readonly bool[]? ClothSubmeshes;
            public readonly HashSet<int>? HandBoneIndices;

            public MeshSnapshot(
                string name,
                Vector3[] vertices,
                Vector3[] normals,
                Vector4[] tangents,
                Color32[] colors,
                BoneWeight[] boneWeights,
                Matrix4x4[] bindposes,
                Vector4[]?[] uvs,
                int[][] submeshIndices,
                BlendShapeData[] blendShapes,
                bool[]? clothSubmeshes,
                HashSet<int>? handBoneIndices)
            {
                Name = name;
                Vertices = vertices;
                Normals = normals;
                Tangents = tangents;
                Colors = colors;
                BoneWeights = boneWeights;
                Bindposes = bindposes;
                Uvs = uvs;
                SubmeshIndices = submeshIndices;
                BlendShapes = blendShapes;
                ClothSubmeshes = clothSubmeshes;
                HandBoneIndices = handBoneIndices;
            }
        }

        /// <summary>Pure-C# result produced on a worker thread, uploaded to a Unity Mesh on the main thread.</summary>
        internal sealed class SubdividedMeshData
        {
            public readonly string Name;
            public readonly bool Modified;
            public readonly Vector3[] Vertices;
            public readonly Vector3[] Normals;
            public readonly Vector4[]? Tangents;
            public readonly Color32[]? Colors;
            public readonly BoneWeight[]? BoneWeights;
            public readonly Matrix4x4[] Bindposes;
            public readonly Vector4[]?[] Uvs;
            public readonly int[][] SubmeshIndices;
            public readonly BlendShapeData[] BlendShapes;
            public readonly MeshProcessStats Stats;

            public SubdividedMeshData(
                string name,
                bool modified,
                Vector3[] vertices,
                Vector3[] normals,
                Vector4[]? tangents,
                Color32[]? colors,
                BoneWeight[]? boneWeights,
                Matrix4x4[] bindposes,
                Vector4[]?[] uvs,
                int[][] submeshIndices,
                BlendShapeData[] blendShapes,
                MeshProcessStats stats)
            {
                Name = name;
                Modified = modified;
                Vertices = vertices;
                Normals = normals;
                Tangents = tangents;
                Colors = colors;
                BoneWeights = boneWeights;
                Bindposes = bindposes;
                Uvs = uvs;
                SubmeshIndices = submeshIndices;
                BlendShapes = blendShapes;
                Stats = stats;
            }

            /// <summary>Main thread only: constructs the Unity <see cref="Mesh"/> from precomputed buffers.</summary>
            public Mesh BuildMesh()
            {
                var dstMesh = new Mesh { name = Name };
                if (Vertices.Length > 65535) dstMesh.indexFormat = IndexFormat.UInt32;
                dstMesh.vertices = Vertices;
                dstMesh.normals = Normals;
                if (Tangents != null) dstMesh.tangents = Tangents;
                if (Colors != null) dstMesh.colors32 = Colors;
                for (int ch = 0; ch < 8; ch++)
                {
                    if (Uvs[ch] != null) dstMesh.SetUVs(ch, Uvs[ch]!);
                }
                dstMesh.subMeshCount = SubmeshIndices.Length;
                for (int s = 0; s < SubmeshIndices.Length; s++)
                    dstMesh.SetTriangles(SubmeshIndices[s], s, false);
                if (BoneWeights != null) dstMesh.boneWeights = BoneWeights;
                if (Bindposes.Length > 0) dstMesh.bindposes = Bindposes;
                for (int sh = 0; sh < BlendShapes.Length; sh++)
                {
                    var bs = BlendShapes[sh];
                    for (int fr = 0; fr < bs.FrameWeights.Length; fr++)
                    {
                        dstMesh.AddBlendShapeFrame(bs.Name, bs.FrameWeights[fr],
                            bs.DeltaVertices[fr], bs.DeltaNormals[fr], bs.DeltaTangents[fr]);
                    }
                }
                dstMesh.RecalculateBounds();
                return dstMesh;
            }
        }

        private readonly struct EdgeKey : IEquatable<EdgeKey>
        {
            public readonly int A, B;
            public EdgeKey(int u, int v)
            {
                if (u < v) { A = u; B = v; } else { A = v; B = u; }
            }
            public bool Equals(EdgeKey other) => A == other.A && B == other.B;
            public override bool Equals(object? obj) => obj is EdgeKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(A, B);
        }

        private struct EdgeInfo
        {
            public int Face0, Face1;
            public int Opp0, Opp1;
            public int Count;
            public bool Split;
            public Vector3 MidPos;
        }

        private readonly struct CornerEdgeKey : IEquatable<CornerEdgeKey>
        {
            public readonly int Submesh, V0, V1;
            public CornerEdgeKey(int sub, int a, int b)
            {
                Submesh = sub;
                if (a < b) { V0 = a; V1 = b; } else { V0 = b; V1 = a; }
            }
            public bool Equals(CornerEdgeKey other) => Submesh == other.Submesh && V0 == other.V0 && V1 == other.V1;
            public override bool Equals(object? obj) => obj is CornerEdgeKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Submesh, V0, V1);
        }

        private struct TriRef
        {
            public int Submesh;
            public int V0, V1, V2;
            public int C0, C1, C2;
            public bool Selected;
            public bool IsCloth;
        }

        /// <summary>Main thread: extracts raw arrays from <paramref name="source"/> for worker-thread subdivision.</summary>
        internal static MeshSnapshot CaptureSnapshot(
            Mesh source,
            bool[]? clothSubmeshes,
            HashSet<int>? handBoneIndices)
        {
            var verts = source.vertices;
            int vCount = verts.Length;
            var norms = source.normals;
            var tangents = source.tangents;
            var colors = source.colors32;
            var weights = source.boneWeights;
            var binds = source.bindposes;
            int subCount = source.subMeshCount;
            var subIndices = new int[subCount][];
            for (int s = 0; s < subCount; s++)
                subIndices[s] = source.GetTriangles(s);

            var uvs = new Vector4[]?[8];
            var uvScratch = new List<Vector4>(vCount);
            for (int ch = 0; ch < 8; ch++)
            {
                uvScratch.Clear();
                source.GetUVs(ch, uvScratch);
                if (uvScratch.Count == vCount) uvs[ch] = uvScratch.ToArray();
            }

            int shapeCount = source.blendShapeCount;
            var shapes = shapeCount > 0 ? new BlendShapeData[shapeCount] : Array.Empty<BlendShapeData>();
            for (int sh = 0; sh < shapeCount; sh++)
            {
                string name = source.GetBlendShapeName(sh);
                int fc = source.GetBlendShapeFrameCount(sh);
                var fw = new float[fc];
                var dv = new Vector3[fc][];
                var dn = new Vector3[fc][];
                var dt = new Vector3[fc][];
                for (int fr = 0; fr < fc; fr++)
                {
                    fw[fr] = source.GetBlendShapeFrameWeight(sh, fr);
                    dv[fr] = new Vector3[vCount];
                    dn[fr] = new Vector3[vCount];
                    dt[fr] = new Vector3[vCount];
                    source.GetBlendShapeFrameVertices(sh, fr, dv[fr], dn[fr], dt[fr]);
                }
                shapes[sh] = new BlendShapeData(name, fw, dv, dn, dt);
            }

            return new MeshSnapshot(
                source.name, verts, norms, tangents, colors, weights, binds, uvs, subIndices, shapes,
                clothSubmeshes, handBoneIndices);
        }

        /// <summary>Synchronous convenience wrapper (used by EditMode tests).</summary>
        internal static Mesh Subdivide(
            Mesh source,
            bool[]? clothSubmeshes,
            HashSet<int>? handBoneIndices,
            out MeshProcessStats stats)
        {
            var snap = CaptureSnapshot(source, clothSubmeshes, handBoneIndices);
            var data = SubdivideHandsData(snap);
            stats = data.Stats;
            if (!data.Modified)
            {
                var copy = UnityEngine.Object.Instantiate(source);
                copy.name = source.name;
                return copy;
            }
            return data.BuildMesh();
        }

        /// <summary>
        /// Worker-thread-safe pure C# Loop subdivision (1 level) restricted to hand/finger triangles.
        /// Cloth submeshes are locked 100% untouched; transition edges use crack-free Red-Green refinement.
        /// Returns <see cref="SubdividedMeshData.Modified"/> = false if no hand triangles exist.
        /// </summary>
        internal static SubdividedMeshData SubdivideHandsData(MeshSnapshot src, CancellationToken cancel = default)
        {
            cancel.ThrowIfCancellationRequested();
            long t0 = Stopwatch.GetTimestamp();
            var srcVerts = src.Vertices;
            var srcNorms = src.Normals;
            var srcTangents = src.Tangents;
            var srcColors = src.Colors;
            var srcWeights = src.BoneWeights;
            var srcBinds = src.Bindposes;
            int vCount = srcVerts.Length;
            int boneCount = srcBinds.Length;
            int subCount = src.SubmeshIndices.Length;

            int origTris = 0;
            for (int s = 0; s < subCount; s++) origTris += src.SubmeshIndices[s].Length / 3;

            // Only subdivide meshes with detected hand bones (never fall back to subdividing props/weapons).
            if (vCount == 0 || src.HandBoneIndices == null || src.HandBoneIndices.Count == 0 || srcWeights.Length != vCount)
            {
                double skipMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                return new SubdividedMeshData(
                    src.Name, false, srcVerts, srcNorms, null, null, null, srcBinds, src.Uvs, src.SubmeshIndices,
                    src.BlendShapes, new MeshProcessStats(vCount, origTris, vCount, origTris, 0, 0, 0, skipMs));
            }

            var vertIsHand = ComputeHandVertices(srcWeights, src.HandBoneIndices);

            // Weld positions into seam-bridging topological clusters (keeping double-sided cards separate).
            var vertToCluster = NormalSmoother.BuildClusters(srcVerts, srcNorms, out int clusterCount, out int uniquePos, out int splitNormPos);
            cancel.ThrowIfCancellationRequested();
            var clusterPos = new Vector3[clusterCount];
            var clusterCountSum = new int[clusterCount];
            for (int i = 0; i < vCount; i++)
            {
                int c = vertToCluster[i];
                clusterPos[c] += srcVerts[i];
                clusterCountSum[c]++;
            }
            for (int c = 0; c < clusterCount; c++)
                if (clusterCountSum[c] > 0) clusterPos[c] /= clusterCountSum[c];

            // Build flat triangle list and topological edge adjacency across all submeshes.
            var tris = new List<TriRef>(origTris);
            var edges = new Dictionary<EdgeKey, EdgeInfo>(vCount * 2);
            int selectedCount = 0;

            for (int s = 0; s < subCount; s++)
            {
                bool isCloth = src.ClothSubmeshes != null && s < src.ClothSubmeshes.Length && src.ClothSubmeshes[s];
                var idx = src.SubmeshIndices[s];
                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    int v0 = idx[t], v1 = idx[t + 1], v2 = idx[t + 2];
                    int c0 = vertToCluster[v0], c1 = vertToCluster[v1], c2 = vertToCluster[v2];
                    bool degenerate = c0 == c1 || c1 == c2 || c2 == c0;
                    bool pick = !isCloth && !degenerate && (vertIsHand[v0] || vertIsHand[v1] || vertIsHand[v2]);
                    if (pick) selectedCount++;
                    int fi = tris.Count;
                    tris.Add(new TriRef
                    {
                        Submesh = s, V0 = v0, V1 = v1, V2 = v2,
                        C0 = c0, C1 = c1, C2 = c2,
                        Selected = pick, IsCloth = isCloth,
                    });
                    if (degenerate) continue;
                    RegisterEdge(edges, c0, c1, fi, c2);
                    RegisterEdge(edges, c1, c2, fi, c0);
                    RegisterEdge(edges, c2, c0, fi, c1);
                }
            }

            if (selectedCount == 0)
            {
                double noneMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                return new SubdividedMeshData(
                    src.Name, false, srcVerts, srcNorms, null, null, null, srcBinds, src.Uvs, src.SubmeshIndices,
                    src.BlendShapes, new MeshProcessStats(vCount, origTris, vCount, origTris, uniquePos, splitNormPos, 0, noneMs));
            }

            // Lock every edge and vertex touched by a cloth submesh so ClassicCloth's indices stay 100% valid.
            var clothEdges = new HashSet<EdgeKey>();
            var clothClusters = new HashSet<int>();
            for (int fi = 0; fi < tris.Count; fi++)
            {
                if (!tris[fi].IsCloth) continue;
                var tr = tris[fi];
                clothClusters.Add(tr.C0); clothClusters.Add(tr.C1); clothClusters.Add(tr.C2);
                clothEdges.Add(new EdgeKey(tr.C0, tr.C1));
                clothEdges.Add(new EdgeKey(tr.C1, tr.C2));
                clothEdges.Add(new EdgeKey(tr.C2, tr.C0));
            }

            // Mark edges belonging to selected hand triangles as split (unless locked by cloth).
            var edgeKeys = new List<EdgeKey>(edges.Keys);
            var splitClusters = new HashSet<int>();
            var unsplitClusters = new HashSet<int>();
            for (int fi = 0; fi < tris.Count; fi++)
            {
                var tr = tris[fi];
                if (tr.Selected)
                {
                    MarkEdgeSplit(edges, clothEdges, tr.C0, tr.C1);
                    MarkEdgeSplit(edges, clothEdges, tr.C1, tr.C2);
                    MarkEdgeSplit(edges, clothEdges, tr.C2, tr.C0);
                    splitClusters.Add(tr.C0); splitClusters.Add(tr.C1); splitClusters.Add(tr.C2);
                }
                else
                {
                    unsplitClusters.Add(tr.C0); unsplitClusters.Add(tr.C1); unsplitClusters.Add(tr.C2);
                }
            }

            // Loop odd-vertex (edge midpoint) positions: 3/8*(p0+p1) + 1/8*(opp0+opp1) on interior hand edges,
            // linear midpoint 0.5*(p0+p1) on open or transition boundaries.
            foreach (var ek in edgeKeys)
            {
                var info = edges[ek];
                if (!info.Split) continue;
                Vector3 p0 = clusterPos[ek.A], p1 = clusterPos[ek.B];
                bool bothSelected = info.Count == 2
                    && info.Face0 >= 0 && info.Face1 >= 0
                    && tris[info.Face0].Selected && tris[info.Face1].Selected
                    && info.Opp0 >= 0 && info.Opp1 >= 0;
                info.MidPos = bothSelected
                    ? 0.375f * (p0 + p1) + 0.125f * (clusterPos[info.Opp0] + clusterPos[info.Opp1])
                    : 0.5f * (p0 + p1);
                edges[ek] = info;
            }

            // Build 1-ring neighbor sets only for non-pinned clusters (much faster than whole-body allocation).
            var pinned = new bool[clusterCount];
            for (int c = 0; c < clusterCount; c++)
            {
                if (!splitClusters.Contains(c) || unsplitClusters.Contains(c) || clothClusters.Contains(c))
                    pinned[c] = true;
            }
            var neighbors = new HashSet<int>?[clusterCount];
            var boundaryNeighbors = new List<int>?[clusterCount];
            foreach (var kv in edges)
            {
                var ek = kv.Key;
                bool aFree = !pinned[ek.A], bFree = !pinned[ek.B];
                if (!aFree && !bFree) continue;
                var info = kv.Value;
                if (info.Count != 2)
                {
                    if (info.Count == 1)
                    {
                        if (aFree) (boundaryNeighbors[ek.A] ??= new List<int>(2)).Add(ek.B);
                        if (bFree) (boundaryNeighbors[ek.B] ??= new List<int>(2)).Add(ek.A);
                    }
                    else
                    {
                        pinned[ek.A] = true;
                        pinned[ek.B] = true;
                    }
                }
                if (aFree) (neighbors[ek.A] ??= new HashSet<int>()).Add(ek.B);
                if (bFree) (neighbors[ek.B] ??= new HashSet<int>()).Add(ek.A);
            }

            // Loop even-vertex (original vertex) update.
            var newClusterPos = new Vector3[clusterCount];
            var smoothWeightBeta = new float[clusterCount];
            var smoothUseBoundary = new bool[clusterCount];
            for (int c = 0; c < clusterCount; c++)
            {
                if (pinned[c] || neighbors[c] == null || neighbors[c]!.Count == 0)
                {
                    newClusterPos[c] = clusterPos[c];
                    continue;
                }
                var bnd = boundaryNeighbors[c];
                if (bnd != null)
                {
                    if (bnd.Count == 2)
                    {
                        newClusterPos[c] = 0.75f * clusterPos[c] + 0.125f * (clusterPos[bnd[0]] + clusterPos[bnd[1]]);
                        smoothUseBoundary[c] = true;
                    }
                    else
                    {
                        newClusterPos[c] = clusterPos[c];
                        pinned[c] = true;
                    }
                    continue;
                }
                int valence = neighbors[c]!.Count;
                float beta = valence == 3 ? 0.1875f : 0.375f / valence;
                smoothWeightBeta[c] = beta;
                Vector3 sum = Vector3.zero;
                foreach (int nb in neighbors[c]!) sum += clusterPos[nb];
                newClusterPos[c] = (1f - valence * beta) * clusterPos[c] + beta * sum;
            }

            cancel.ThrowIfCancellationRequested();

            // Output vertex buffers (all original vertices remain at 0..vCount-1 so cloth indices stay identical).
            int estCap = vCount + selectedCount * 2;
            var outVerts = new List<Vector3>(estCap);
            var outNorms = new List<Vector3>(estCap);
            var outTangents = srcTangents.Length == vCount ? new List<Vector4>(estCap) : null;
            var outColors = srcColors.Length == vCount ? new List<Color32>(estCap) : null;
            var outWeights = new List<BoneWeight>(estCap);
            var outUvs = new List<Vector4>?[8];
            for (int ch = 0; ch < 8; ch++)
                if (src.Uvs[ch] != null) outUvs[ch] = new List<Vector4>(estCap);

            for (int i = 0; i < vCount; i++)
            {
                int c = vertToCluster[i];
                outVerts.Add(pinned[c] ? srcVerts[i] : newClusterPos[c]);
                outNorms.Add(i < srcNorms.Length ? srcNorms[i] : Vector3.up);
                if (outTangents != null) outTangents.Add(srcTangents[i]);
                if (outColors != null) outColors.Add(srcColors[i]);
                outWeights.Add(SanitizeBoneWeight(srcWeights[i], boneCount));
                for (int ch = 0; ch < 8; ch++)
                    if (outUvs[ch] != null) outUvs[ch]!.Add(src.Uvs[ch]![i]);
            }

            var midpointParents = new List<(int V0, int V1)>(selectedCount * 2);
            var cornerEdgeToMid = new Dictionary<CornerEdgeKey, int>(selectedCount * 3);

            int GetOrCreateMidpoint(int submesh, int va, int vb)
            {
                var ck = new CornerEdgeKey(submesh, va, vb);
                if (cornerEdgeToMid.TryGetValue(ck, out int existing)) return existing;

                int ca = vertToCluster[va], cb = vertToCluster[vb];
                var ek = new EdgeKey(ca, cb);
                Vector3 pos = edges.TryGetValue(ek, out var info)
                    ? info.MidPos
                    : 0.5f * (outVerts[va] + outVerts[vb]);

                int idx = outVerts.Count;
                outVerts.Add(pos);
                Vector3 n = outNorms[va] + outNorms[vb];
                outNorms.Add(n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up);

                if (outTangents != null)
                {
                    Vector4 ta = srcTangents[va], tb = srcTangents[vb];
                    Vector3 t3 = new Vector3(ta.x + tb.x, ta.y + tb.y, ta.z + tb.z);
                    t3 = t3.sqrMagnitude > 1e-8f ? t3.normalized : new Vector3(1f, 0f, 0f);
                    outTangents.Add(new Vector4(t3.x, t3.y, t3.z, ta.w));
                }
                if (outColors != null)
                {
                    Color32 ca32 = srcColors[va], cb32 = srcColors[vb];
                    outColors.Add(new Color32(
                        (byte)((ca32.r + cb32.r) >> 1),
                        (byte)((ca32.g + cb32.g) >> 1),
                        (byte)((ca32.b + cb32.b) >> 1),
                        (byte)((ca32.a + cb32.a) >> 1)));
                }
                outWeights.Add(BlendBoneWeights(srcWeights[va], srcWeights[vb], boneCount));
                for (int ch = 0; ch < 8; ch++)
                    if (outUvs[ch] != null) outUvs[ch]!.Add(0.5f * (src.Uvs[ch]![va] + src.Uvs[ch]![vb]));

                midpointParents.Add((va, vb));
                cornerEdgeToMid[ck] = idx;
                return idx;
            }

            // Emit Red-Green crack-free triangles per submesh.
            var outSubIndices = new List<int>[subCount];
            for (int s = 0; s < subCount; s++)
                outSubIndices[s] = new List<int>(src.SubmeshIndices[s].Length);

            for (int fi = 0; fi < tris.Count; fi++)
            {
                var tr = tris[fi];
                var dst = outSubIndices[tr.Submesh];
                if (tr.IsCloth || tr.C0 == tr.C1 || tr.C1 == tr.C2 || tr.C2 == tr.C0)
                {
                    dst.Add(tr.V0); dst.Add(tr.V1); dst.Add(tr.V2);
                    continue;
                }

                bool s01 = edges.TryGetValue(new EdgeKey(tr.C0, tr.C1), out var e01) && e01.Split;
                bool s12 = edges.TryGetValue(new EdgeKey(tr.C1, tr.C2), out var e12) && e12.Split;
                bool s20 = edges.TryGetValue(new EdgeKey(tr.C2, tr.C0), out var e20) && e20.Split;
                int splits = (s01 ? 1 : 0) + (s12 ? 1 : 0) + (s20 ? 1 : 0);

                if (splits == 0)
                {
                    dst.Add(tr.V0); dst.Add(tr.V1); dst.Add(tr.V2);
                }
                else if (splits == 3)
                {
                    int m01 = GetOrCreateMidpoint(tr.Submesh, tr.V0, tr.V1);
                    int m12 = GetOrCreateMidpoint(tr.Submesh, tr.V1, tr.V2);
                    int m20 = GetOrCreateMidpoint(tr.Submesh, tr.V2, tr.V0);
                    EmitTri(dst, tr.V0, m01, m20);
                    EmitTri(dst, m01, tr.V1, m12);
                    EmitTri(dst, m20, m12, tr.V2);
                    EmitTri(dst, m01, m12, m20);
                }
                else if (splits == 1)
                {
                    if (s01)
                    {
                        int m = GetOrCreateMidpoint(tr.Submesh, tr.V0, tr.V1);
                        EmitTri(dst, tr.V0, m, tr.V2);
                        EmitTri(dst, m, tr.V1, tr.V2);
                    }
                    else if (s12)
                    {
                        int m = GetOrCreateMidpoint(tr.Submesh, tr.V1, tr.V2);
                        EmitTri(dst, tr.V0, tr.V1, m);
                        EmitTri(dst, tr.V0, m, tr.V2);
                    }
                    else
                    {
                        int m = GetOrCreateMidpoint(tr.Submesh, tr.V2, tr.V0);
                        EmitTri(dst, tr.V0, tr.V1, m);
                        EmitTri(dst, m, tr.V1, tr.V2);
                    }
                }
                else
                {
                    int a, b, c;
                    if (!s20) { a = tr.V0; b = tr.V1; c = tr.V2; }
                    else if (!s01) { a = tr.V1; b = tr.V2; c = tr.V0; }
                    else { a = tr.V2; b = tr.V0; c = tr.V1; }
                    int mab = GetOrCreateMidpoint(tr.Submesh, a, b);
                    int mbc = GetOrCreateMidpoint(tr.Submesh, b, c);
                    EmitTri(dst, mab, b, mbc);
                    if ((outVerts[a] - outVerts[mbc]).sqrMagnitude <= (outVerts[c] - outVerts[mab]).sqrMagnitude)
                    {
                        EmitTri(dst, a, mab, mbc);
                        EmitTri(dst, a, mbc, c);
                    }
                    else
                    {
                        EmitTri(dst, a, mab, c);
                        EmitTri(dst, mab, mbc, c);
                    }
                }
            }

            // Recompute welded smooth normals on the subdivided region and preserve original normals on untouched body
            // vertices so non-hand costume creases stay crisp while hands/wrists are completely smooth.
            var outVertArr = outVerts.ToArray();
            var outNormArr = outNorms.ToArray();
            var subIdxArr = new int[subCount][];
            int outTris = 0;
            for (int s = 0; s < subCount; s++)
            {
                subIdxArr[s] = outSubIndices[s].ToArray();
                outTris += subIdxArr[s].Length / 3;
            }
            cancel.ThrowIfCancellationRequested();
            var smoothNormals = NormalSmoother.ComputeWeldedSmoothNormals(outVertArr, outNormArr, subIdxArr, out _, out _);
            var finalNormals = new Vector3[outVertArr.Length];
            for (int i = 0; i < vCount; i++)
            {
                int c = vertToCluster[i];
                finalNormals[i] = splitClusters.Contains(c) && !clothClusters.Contains(c) ? smoothNormals[i] : outNormArr[i];
            }
            for (int i = vCount; i < outVertArr.Length; i++)
                finalNormals[i] = smoothNormals[i];

            var outUvArr = new Vector4[]?[8];
            for (int ch = 0; ch < 8; ch++)
                if (outUvs[ch] != null) outUvArr[ch] = outUvs[ch]!.ToArray();

            // Carry over blend shapes (if any).
            var outShapes = src.BlendShapes.Length > 0 ? new BlendShapeData[src.BlendShapes.Length] : Array.Empty<BlendShapeData>();
            if (src.BlendShapes.Length > 0)
            {
                int newV = outVertArr.Length;
                for (int sh = 0; sh < src.BlendShapes.Length; sh++)
                {
                    var bs = src.BlendShapes[sh];
                    int fc = bs.FrameWeights.Length;
                    var outDv = new Vector3[fc][];
                    var outDn = new Vector3[fc][];
                    var outDt = new Vector3[fc][];
                    for (int fr = 0; fr < fc; fr++)
                    {
                        var dv = new Vector3[newV];
                        var dn = new Vector3[newV];
                        var dt = new Vector3[newV];
                        var srcDv = bs.DeltaVertices[fr];
                        var srcDn = bs.DeltaNormals[fr];
                        var srcDt = bs.DeltaTangents[fr];

                        var cDv = new Vector3[clusterCount];
                        for (int i = 0; i < vCount; i++) cDv[vertToCluster[i]] += srcDv[i];
                        for (int c = 0; c < clusterCount; c++)
                            if (clusterCountSum[c] > 0) cDv[c] /= clusterCountSum[c];

                        for (int i = 0; i < vCount; i++)
                        {
                            int c = vertToCluster[i];
                            if (pinned[c] || neighbors[c] == null || neighbors[c]!.Count == 0)
                                dv[i] = srcDv[i];
                            else if (smoothUseBoundary[c] && boundaryNeighbors[c] is { Count: 2 } bnd)
                                dv[i] = 0.75f * cDv[c] + 0.125f * (cDv[bnd[0]] + cDv[bnd[1]]);
                            else
                            {
                                float beta = smoothWeightBeta[c];
                                int val = neighbors[c]!.Count;
                                Vector3 sum = Vector3.zero;
                                foreach (int nb in neighbors[c]!) sum += cDv[nb];
                                dv[i] = (1f - val * beta) * cDv[c] + beta * sum;
                            }
                            dn[i] = srcDn[i];
                            dt[i] = srcDt[i];
                        }
                        for (int m = 0; m < midpointParents.Count; m++)
                        {
                            var (a, b) = midpointParents[m];
                            int outIdx = vCount + m;
                            dv[outIdx] = 0.5f * (dv[a] + dv[b]);
                            dn[outIdx] = 0.5f * (srcDn[a] + srcDn[b]);
                            dt[outIdx] = 0.5f * (srcDt[a] + srcDt[b]);
                        }
                        outDv[fr] = dv; outDn[fr] = dn; outDt[fr] = dt;
                    }
                    outShapes[sh] = new BlendShapeData(bs.Name, bs.FrameWeights, outDv, outDn, outDt);
                }
            }

            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            var stats = new MeshProcessStats(
                vCount, origTris, outVertArr.Length, outTris,
                uniquePos, splitNormPos, selectedCount, ms);

            return new SubdividedMeshData(
                $"{src.Name} (SmoothHands)", true, outVertArr, finalNormals,
                outTangents?.ToArray(), outColors?.ToArray(), outWeights.ToArray(),
                srcBinds, outUvArr, subIdxArr, outShapes, stats);
        }

        private static void EmitTri(List<int> dst, int a, int b, int c)
        {
            dst.Add(a); dst.Add(b); dst.Add(c);
        }

        private static void RegisterEdge(Dictionary<EdgeKey, EdgeInfo> edges, int u, int v, int face, int opp)
        {
            var key = new EdgeKey(u, v);
            if (!edges.TryGetValue(key, out var info))
            {
                info = new EdgeInfo { Face0 = face, Face1 = -1, Opp0 = opp, Opp1 = -1, Count = 1 };
                edges[key] = info;
            }
            else
            {
                if (info.Count == 1) { info.Face1 = face; info.Opp1 = opp; }
                info.Count++;
                edges[key] = info;
            }
        }

        private static void MarkEdgeSplit(Dictionary<EdgeKey, EdgeInfo> edges, HashSet<EdgeKey> locked, int u, int v)
        {
            var key = new EdgeKey(u, v);
            if (locked.Contains(key)) return;
            if (edges.TryGetValue(key, out var info))
            {
                info.Split = true;
                edges[key] = info;
            }
        }

        private static bool[] ComputeHandVertices(BoneWeight[] weights, HashSet<int> handBones)
        {
            var mask = new bool[weights.Length];
            for (int i = 0; i < weights.Length; i++)
            {
                var bw = weights[i];
                float hw = 0f;
                if (bw.weight0 > 0f && handBones.Contains(bw.boneIndex0)) hw += bw.weight0;
                if (bw.weight1 > 0f && handBones.Contains(bw.boneIndex1)) hw += bw.weight1;
                if (bw.weight2 > 0f && handBones.Contains(bw.boneIndex2)) hw += bw.weight2;
                if (bw.weight3 > 0f && handBones.Contains(bw.boneIndex3)) hw += bw.weight3;
                mask[i] = hw > 0.25f;
            }
            return mask;
        }

        private static float SafeWeight(float w) => float.IsNaN(w) || float.IsInfinity(w) || w <= 0f ? 0f : w;

        private static bool IsValidBoneIndex(int bi, int boneCount) => bi >= 0 && (boneCount <= 0 || bi < boneCount);

        private static int SafeBoneIndex(int bi, int boneCount) => IsValidBoneIndex(bi, boneCount) ? bi : 0;

        internal static BoneWeight SanitizeBoneWeight(BoneWeight bw, int boneCount = 0)
        {
            float w0 = IsValidBoneIndex(bw.boneIndex0, boneCount) ? SafeWeight(bw.weight0) : 0f;
            float w1 = IsValidBoneIndex(bw.boneIndex1, boneCount) ? SafeWeight(bw.weight1) : 0f;
            float w2 = IsValidBoneIndex(bw.boneIndex2, boneCount) ? SafeWeight(bw.weight2) : 0f;
            float w3 = IsValidBoneIndex(bw.boneIndex3, boneCount) ? SafeWeight(bw.weight3) : 0f;
            float sum = w0 + w1 + w2 + w3;
            if (sum <= 1e-6f)
                return new BoneWeight { boneIndex0 = SafeBoneIndex(bw.boneIndex0, boneCount), weight0 = 1f };
            float inv = 1f / sum;
            return new BoneWeight
            {
                boneIndex0 = SafeBoneIndex(bw.boneIndex0, boneCount), weight0 = w0 * inv,
                boneIndex1 = SafeBoneIndex(bw.boneIndex1, boneCount), weight1 = w1 * inv,
                boneIndex2 = SafeBoneIndex(bw.boneIndex2, boneCount), weight2 = w2 * inv,
                boneIndex3 = SafeBoneIndex(bw.boneIndex3, boneCount), weight3 = w3 * inv,
            };
        }

        /// <summary>
        /// Blends two 4-bone skin weights 50/50, merges duplicate bone indices, keeps the top 4 finite in-range
        /// weights, and renormalizes them to sum to 1.0 (never produces NaN, Infinity, or out-of-range indices).
        /// </summary>
        internal static BoneWeight BlendBoneWeights(BoneWeight a, BoneWeight b, int boneCount = 0)
        {
            Span<int> idx = stackalloc int[8];
            Span<float> w = stackalloc float[8];
            int count = 0;

            static void Add(Span<int> indices, Span<float> weights, ref int cnt, int bi, float wt, int maxBones)
            {
                if (!IsValidBoneIndex(bi, maxBones)) return;
                wt = SafeWeight(wt);
                if (wt <= 1e-6f) return;
                for (int k = 0; k < cnt; k++)
                {
                    if (indices[k] == bi) { weights[k] += wt; return; }
                }
                if (cnt < 8) { indices[cnt] = bi; weights[cnt] = wt; cnt++; }
            }

            Add(idx, w, ref count, a.boneIndex0, SafeWeight(a.weight0) * 0.5f, boneCount);
            Add(idx, w, ref count, a.boneIndex1, SafeWeight(a.weight1) * 0.5f, boneCount);
            Add(idx, w, ref count, a.boneIndex2, SafeWeight(a.weight2) * 0.5f, boneCount);
            Add(idx, w, ref count, a.boneIndex3, SafeWeight(a.weight3) * 0.5f, boneCount);
            Add(idx, w, ref count, b.boneIndex0, SafeWeight(b.weight0) * 0.5f, boneCount);
            Add(idx, w, ref count, b.boneIndex1, SafeWeight(b.weight1) * 0.5f, boneCount);
            Add(idx, w, ref count, b.boneIndex2, SafeWeight(b.weight2) * 0.5f, boneCount);
            Add(idx, w, ref count, b.boneIndex3, SafeWeight(b.weight3) * 0.5f, boneCount);

            if (count == 0)
                return new BoneWeight { boneIndex0 = SafeBoneIndex(a.boneIndex0, boneCount), weight0 = 1f };

            for (int i = 0; i < count; i++)
            {
                int best = i;
                for (int j = i + 1; j < count; j++)
                    if (w[j] > w[best]) best = j;
                if (best != i)
                {
                    int ti = idx[i]; idx[i] = idx[best]; idx[best] = ti;
                    float tw = w[i]; w[i] = w[best]; w[best] = tw;
                }
            }

            int keep = Math.Min(count, 4);
            float sum = 0f;
            for (int i = 0; i < keep; i++) sum += w[i];
            float inv = sum > 1e-6f ? 1f / sum : 1f;

            var res = new BoneWeight();
            if (keep > 0) { res.boneIndex0 = idx[0]; res.weight0 = w[0] * inv; }
            if (keep > 1) { res.boneIndex1 = idx[1]; res.weight1 = w[1] * inv; }
            if (keep > 2) { res.boneIndex2 = idx[2]; res.weight2 = w[2] * inv; }
            if (keep > 3) { res.boneIndex3 = idx[3]; res.weight3 = w[3] * inv; }
            return res;
        }

        /// <summary>
        /// Automatically detects bone indices in <paramref name="skin"/>'s palette belonging to the hands/fingers
        /// by finding lateral distal limb clusters relative to the skeleton's median X symmetry plane (handles both
        /// symmetric T/A-pose rigs like <c>c001..c008</c> and asymmetric poses like Auron <c>c103</c>).
        /// </summary>
        internal static HashSet<int> DetectHandBoneIndices(SkinnedMeshRenderer skin, Mesh? sourceMesh = null)
        {
            var result = new HashSet<int>();
            var bones = skin.bones;
            var mesh = sourceMesh != null ? sourceMesh : skin.sharedMesh;
            var binds = mesh != null ? mesh.bindposes : Array.Empty<Matrix4x4>();
            if (bones == null || bones.Length == 0 || binds.Length != bones.Length) return result;

            var pos = new Vector3[bones.Length];
            var xs = new List<float>(bones.Length);
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                var inv = binds[i].inverse;
                pos[i] = new Vector3(inv.m03, inv.m13, inv.m23);
                xs.Add(pos[i].x);
            }
            if (xs.Count < 8) return result;

            FloatSort.Sort(xs); // lane B315: the order of List<float>.Sort(), no comparer a call
            float medX = xs[xs.Count / 2];
            float maxAbsX = 0f;
            for (int i = 0; i < xs.Count; i++)
            {
                float ax = Math.Abs(xs[i] - medX);
                if (ax > maxAbsX) maxAbsX = ax;
            }
            if (maxAbsX < 2.0f) return result; // Not a humanoid T/A-pose character

            float edgeX = maxAbsX * 0.68f;
            var markedTransforms = new HashSet<Transform>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                if (Math.Abs(pos[i].x - medX) >= edgeX)
                {
                    markedTransforms.Add(bones[i]);
                    result.Add(i);
                }
            }
            for (int i = 0; i < bones.Length; i++)
            {
                var t = bones[i];
                for (var p = t != null ? t.parent : null; p != null; p = p.parent)
                {
                    if (markedTransforms.Contains(p)) { result.Add(i); break; }
                }
            }
            return result;
        }
    }
}
