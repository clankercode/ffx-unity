// FFXU (lane B116, hands-smooth): safe gravity-draped rest pose for unsimulated single-bone horizontal
// cloth strips on swapped high-detail field models (c00x -> c10x).
// Pure C# implementation (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ModelDetail
{
    /// <summary>
    /// On swapped <c>c00x -&gt; c10x</c> field models, <see cref="Effects.ClothView"/> falls back to rigid skinning
    /// because <c>c00x</c>'s PS2 cloth simulation buffers do not match <c>c10x</c>'s cloth submeshes. Most cloth parts
    /// (skirts, coats, multi-bone hair/scarf chains) already hang or animate via bones, but narrow rigid strips modeled
    /// sticking straight out horizontally along ±Z expecting cloth gravity (e.g. Yuna <c>c102</c>'s earring and obi
    /// feather tassels, Auron <c>c103</c>'s coat straps) stick outward rigidly.
    /// <para>
    /// This pass produces a cached mesh clone for swapped <c>c10x</c> actors only (native cutscene <c>c10x</c> keeps
    /// its untouched mesh and live cloth simulation) that pivots qualifying single-bone horizontal strips downward
    /// toward +Y (mesh-space gravity) around their body-side attachment root, keeping slight outward clearance.
    /// </para>
    /// <para>
    /// Lane B246: the rule is two pure steps over arrays (<see cref="FindStrips"/>, <see cref="Rotate"/>), so the
    /// worker path of the hair preparation runs it off the main thread; <see cref="DrapeHorizontalClothStrips"/> is
    /// the synchronous mesh form of the same two steps.
    /// </para>
    /// </summary>
    internal static class HighDetailClothDrape
    {
        /// <summary>Drape pitch toward +Y (gravity in FFX mesh space): 78 deg leaves ~12 deg outward clearance.</summary>
        private const float DrapeAngleRad = 78f * Mathf.Deg2Rad;

        private sealed class Strip
        {
            internal readonly HashSet<int> Verts;
            internal readonly Vector3 Anchor;
            internal readonly float DirSign;
            internal Strip(HashSet<int> verts, Vector3 anchor, float dirSign) { Verts = verts; Anchor = anchor; DirSign = dirSign; }
        }

        /// <summary>
        /// Clones <paramref name="source"/> with horizontal protruding single-bone cloth strips draped downward,
        /// or returns <paramref name="source"/> itself if no submesh qualifies.
        /// </summary>
        internal static Mesh DrapeHorizontalClothStrips(
            Mesh source,
            bool[]? clothSubmeshes,
            out int drapedSubmeshes)
        {
            drapedSubmeshes = 0;
            if (source == null || clothSubmeshes == null || clothSubmeshes.Length == 0)
                return source!;

            long read = Hair.HairPrepCost.Mark();
            var verts = source.vertices;
            int vCount = verts.Length;
            if (vCount == 0) return source;

            var weights = source.boneWeights;
            var binds = source.bindposes;
            if (weights.Length != vCount || binds.Length == 0) return source;
            Hair.HairPrepCost.Add(Hair.HairPrepCost.DrapeRead, read);

            int subCount = Math.Min(source.subMeshCount, clothSubmeshes.Length);
            // Only a cloth submesh's triangles are read (a null entry is any other submesh).
            var triangles = new int[subCount][];
            for (int s = 0; s < subCount; s++)
            {
                if (!clothSubmeshes[s]) continue;
                read = Hair.HairPrepCost.Mark();
                triangles[s] = source.GetTriangles(s);
                Hair.HairPrepCost.Add(Hair.HairPrepCost.DrapeRead, read);
            }

            var strips = FindStrips(verts, weights, binds, subCount, clothSubmeshes, triangles);
            if (strips.Count == 0)
                return source;

            long cloneAt = Hair.HairPrepCost.Mark();
            var clone = UnityEngine.Object.Instantiate(source);
            clone.name = source.name + " (DrapedCloth)";
            var outVerts = clone.vertices;
            var outNorms = clone.normals;
            var outTangents = clone.tangents;
            bool hasNorms = outNorms.Length == vCount;
            bool hasTangents = outTangents.Length == vCount;
            long arraysAt = Hair.HairPrepCost.Mark();
            Hair.HairPrepCost.Add(Hair.HairPrepCost.DrapeClone, cloneAt);

            Rotate(strips, outVerts, outNorms, outTangents);

            long writeAt = Hair.HairPrepCost.Mark();
            Hair.HairPrepCost.Add(Hair.HairPrepCost.DrapeCompute, arraysAt);
            clone.vertices = outVerts;
            if (hasNorms) clone.normals = outNorms;
            if (hasTangents) clone.tangents = outTangents;
            long boundsAt = Hair.HairPrepCost.Mark();
            Hair.HairPrepCost.Add(Hair.HairPrepCost.DrapeWrite, writeAt);
            clone.RecalculateBounds();
            Hair.HairPrepCost.Add(Hair.HairPrepCost.DrapeBounds, boundsAt);
            drapedSubmeshes = strips.Count;
            return clone;
        }

        /// <summary>
        /// Lane B246, worker: <see cref="DrapeHorizontalClothStrips"/> over arrays already read. The strips are rotated
        /// in place in <paramref name="verts"/>, <paramref name="norms"/> and <paramref name="tangents"/> (a normals or
        /// tangents array that is not one per vertex is left alone, as a mesh without them is). Returns how many
        /// strips were draped (0: nothing was changed).
        /// </summary>
        internal static int DrapeStrips(
            Vector3[] verts, Vector3[] norms, Vector4[] tangents, BoneWeight[] weights, Matrix4x4[] binds,
            int[][] triangles, bool[]? clothSubmeshes)
        {
            int vCount = verts.Length;
            if (clothSubmeshes == null || clothSubmeshes.Length == 0 || vCount == 0) return 0;
            if (weights.Length != vCount || binds.Length == 0) return 0;
            var strips = FindStrips(verts, weights, binds, Math.Min(triangles.Length, clothSubmeshes.Length), clothSubmeshes, triangles);
            if (strips.Count == 0) return 0;
            Rotate(strips, verts, norms, tangents);
            return strips.Count;
        }

        /// <summary>
        /// The long, narrow, flat-in-Y horizontal single-bone strips among the cloth submeshes, each with the hinge it
        /// turns on. <paramref name="triangles"/>[s] is read only where <paramref name="clothSubmeshes"/>[s] is set.
        /// </summary>
        private static List<Strip> FindStrips(
            Vector3[] verts, BoneWeight[] weights, Matrix4x4[] binds, int subCount,
            bool[] clothSubmeshes, int[][] triangles)
        {
            int vCount = verts.Length;
            var strips = new List<Strip>();
            var boneAccum = new Dictionary<int, float>(8);

            for (int s = 0; s < subCount; s++)
            {
                if (!clothSubmeshes[s]) continue;
                var idx = triangles[s];
                if (idx == null || idx.Length < 3) continue;

                var vset = new HashSet<int>(idx.Length / 2);
                Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int i = 0; i < idx.Length; i++)
                {
                    int vi = idx[i];
                    if ((uint)vi >= (uint)vCount || !vset.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.x < mn.x) mn.x = p.x; if (p.x > mx.x) mx.x = p.x;
                    if (p.y < mn.y) mn.y = p.y; if (p.y > mx.y) mx.y = p.y;
                    if (p.z < mn.z) mn.z = p.z; if (p.z > mx.z) mx.z = p.z;
                }
                if (vset.Count < 3) continue;

                float extX = mx.x - mn.x;
                float extY = mx.y - mn.y;
                float extZ = mx.z - mn.z;
                // Must be a long, narrow, flat-in-Y horizontal protrusion along Z.
                if (extZ < 1.2f || extZ <= 2.2f * Math.Max(extY, 0.05f) || extZ <= 2.0f * Math.Max(extX, 0.05f))
                    continue;

                // Must be dominated by a single bone (>65% weight) so multi-bone animated chains (Lulu braids,
                // Rikku scarf tails) are left untouched.
                boneAccum.Clear();
                float totalW = 0f;
                foreach (int vi in vset)
                {
                    var bw = weights[vi];
                    if (bw.weight0 > 0f) { AddBone(boneAccum, bw.boneIndex0, bw.weight0); totalW += bw.weight0; }
                    if (bw.weight1 > 0f) { AddBone(boneAccum, bw.boneIndex1, bw.weight1); totalW += bw.weight1; }
                    if (bw.weight2 > 0f) { AddBone(boneAccum, bw.boneIndex2, bw.weight2); totalW += bw.weight2; }
                    if (bw.weight3 > 0f) { AddBone(boneAccum, bw.boneIndex3, bw.weight3); totalW += bw.weight3; }
                }
                if (totalW <= 1e-4f) continue;

                int domBone = -1;
                float domWeight = 0f;
                foreach (var kv in boneAccum)
                {
                    if (kv.Value > domWeight) { domWeight = kv.Value; domBone = kv.Key; }
                }
                if (domBone < 0 || domBone >= binds.Length || domWeight / totalW < 0.65f)
                    continue;

                // Exclude arm/sleeve bones (lateral |x| >= 2.5 in T-pose) so sleeves stay in their natural arm pose.
                var invBind = binds[domBone].inverse;
                Vector3 bonePos = new Vector3(invBind.m03, invBind.m13, invBind.m23);
                if (Math.Abs(bonePos.x) >= 2.5f)
                    continue;

                // Anchor is the Z end closer to the dominant bone / body center; strip extends along dirSign * +Z.
                float distMin = Math.Abs(mn.z - bonePos.z);
                float distMax = Math.Abs(mx.z - bonePos.z);
                float anchorZ = distMin <= distMax ? mn.z : mx.z;
                float dirSign = distMin <= distMax ? 1f : -1f;

                // Compute average (x, y) near the anchor end for a clean hinge pivot.
                float band = Math.Max(0.25f, extZ * 0.15f);
                Vector3 anchorSum = Vector3.zero;
                int anchorCount = 0;
                foreach (int vi in vset)
                {
                    if (Math.Abs(verts[vi].z - anchorZ) <= band)
                    {
                        anchorSum += verts[vi];
                        anchorCount++;
                    }
                }
                Vector3 anchor = anchorCount > 0
                    ? new Vector3(anchorSum.x / anchorCount, anchorSum.y / anchorCount, anchorZ)
                    : new Vector3(0.5f * (mn.x + mx.x), 0.5f * (mn.y + mx.y), anchorZ);

                strips.Add(new Strip(vset, anchor, dirSign));
            }
            return strips;
        }

        /// <summary>Turns every strip down toward +Y around its hinge, in place.</summary>
        private static void Rotate(List<Strip> strips, Vector3[] verts, Vector3[] norms, Vector4[] tangents)
        {
            int vCount = verts.Length;
            bool hasNorms = norms.Length == vCount;
            bool hasTangents = tangents.Length == vCount;
            float c = Mathf.Cos(DrapeAngleRad);
            float sSin = Mathf.Sin(DrapeAngleRad);

            var touched = new HashSet<int>();
            foreach (var strip in strips)
            {
                Vector3 anchor = strip.Anchor;
                // Proper rigid 2D rotation in (Y, Z) sending (0, 0, dirSign) -> (0, +sin, dirSign * cos),
                // i.e. pivoting the protruding strip downward toward +Y (gravity in FFX mesh space).
                float sgnS = strip.DirSign * sSin;
                foreach (int vi in strip.Verts)
                {
                    if (!touched.Add(vi)) continue;
                    Vector3 rel = verts[vi] - anchor;
                    float ny = rel.y * c + rel.z * sgnS;
                    float nz = -rel.y * sgnS + rel.z * c;
                    verts[vi] = new Vector3(anchor.x + rel.x, anchor.y + ny, anchor.z + nz);

                    if (hasNorms)
                    {
                        Vector3 n = norms[vi];
                        norms[vi] = new Vector3(n.x, n.y * c + n.z * sgnS, -n.y * sgnS + n.z * c);
                    }
                    if (hasTangents)
                    {
                        Vector4 t = tangents[vi];
                        tangents[vi] = new Vector4(t.x, t.y * c + t.z * sgnS, -t.y * sgnS + t.z * c, t.w);
                    }
                }
            }
        }

        private static void AddBone(Dictionary<int, float> map, int bone, float weight)
        {
            map.TryGetValue(bone, out float cur);
            map[bone] = cur + weight;
        }
    }
}
