// Remastered only. Solve the topology in bind space, not in the renderer's UV index space.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.ModelDetail;
using UnityEngine;
using Snapshot = FFXU.Runtime.Looks.ModelDetail.LoopSubdivider.MeshSnapshot;

namespace FFXU.Runtime.Looks.Hair
{
    internal static class HairSurface
    {
        internal readonly struct Draw
        {
            internal readonly SkinnedMeshRenderer Skin;
            internal readonly int[] Slots;
            /// <summary>Lane B305: the hanging strands of the sheets this draw rebuilt (null: none).</summary>
            internal readonly HairStrandSet? Strands;
            internal Draw(SkinnedMeshRenderer skin, int[] slots, HairStrandSet? strands = null) { Skin = skin; Slots = slots; Strands = strands; }
        }

        // A UV cut, a reverse-wound back and a separate cloth draw can all describe one physical edge.
        // Keep all their corners, but only one position, guide sample and tangent plane per knot.
        private sealed class Knot
        {
            internal Vector3 Point, Plane;
            internal Vector4 Guide;
            internal bool Fixed, HasGuide;
        }

        internal sealed class Part
        {
            internal readonly Snapshot Data;
            internal readonly int[] Slots;
            internal readonly HashSet<int> Acquired;
            internal Part(Snapshot data, int[] slots, HashSet<int> acquired)
            { Data = data; Slots = slots; Acquired = acquired; }
        }

        internal static bool Supports(PartyHairProfile profile) =>
            profile == PartyHairProfile.Yuna || profile == PartyHairProfile.Rikku || profile == PartyHairProfile.Kimahri;

        // Only take whole head-supported cards. The exporter marks fixed rows with red <= .3. The
        // lower mane also has neck influences, so test the attachment, not the dominant tip bone.
        internal static bool IsHeadSheet(Snapshot src, int sub, int head, Vector3 origin, float radius, HashSet<Vector3Int>? hair = null)
        {
            if (src.Colors.Length != src.Vertices.Length || src.BoneWeights.Length != src.Vertices.Length) return false;
            var indices = src.SubmeshIndices[sub];
            bool anchor = false, free = false, attached = false;
            float left = float.MaxValue, right = float.MinValue, back = float.MinValue, front = float.MaxValue;
            foreach (int i in indices)
            {
                Vector3 p = (src.Vertices[i] - origin) / radius;
                if (Mathf.Abs(p.x) > 2.1f || Mathf.Abs(p.y) > 3.5f || p.z < -1.2f || p.z > 3.1f) return false;
                left = Mathf.Min(left, p.x); right = Mathf.Max(right, p.x);
                front = Mathf.Min(front, p.z); back = Mathf.Max(back, p.z);
                if (src.Colors[i].r > 76) free = true;
                else if (src.BoneWeights[i].boneIndex0 == head)
                {
                    anchor |= p.z > -.1f;
                    // Front fringe can be entirely ahead of the head. Require a real card contact there:
                    // the same envelope also contains earrings and glasses.
                    attached |= hair != null && hair.Contains(Vector3Int.RoundToInt(src.Vertices[i] * 1000f));
                }
            }
            return free && right - left > .45f && (attached || (anchor && back > .35f && front > -.55f));
        }

        // Share of the head radius within which a free card counts as hung from a taken sheet. The c107 braid
        // feathers sit .018 from the braid tip (radius .84); separate cards on the same head are further apart.
        internal const float HungReach = .04f;

        // A card with no fixed row of its own (Rikku's braid feathers) hangs from whatever it touches. If that
        // sheet is taken into the surface and the card is not, the card stays on the low-cloth transfer, follows
        // whichever low piece was nearest and parts from the tip it hangs from. Take such cards with the sheet,
        // transitively. Cards with their own pins keep their own anchor and are left alone.
        internal static int AddHungSheets(Snapshot src, IReadOnlyList<int> candidates, HashSet<int> acquired, List<int> slots, float reach)
        {
            if (acquired.Count == 0 || candidates.Count == 0 || src.Colors.Length != src.Vertices.Length) return 0;
            float reachSq = reach * reach;
            var cells = new Dictionary<Vector3Int, List<Vector3>>();
            Vector3Int Cell(Vector3 p) => Vector3Int.FloorToInt(p / reach);
            void Mark(int sub)
            {
                foreach (int i in src.SubmeshIndices[sub])
                {
                    var key = Cell(src.Vertices[i]);
                    if (!cells.TryGetValue(key, out var list)) cells.Add(key, list = new List<Vector3>());
                    list.Add(src.Vertices[i]);
                }
            }
            bool Free(int sub)
            {
                var indices = src.SubmeshIndices[sub];
                if (indices.Length == 0) return false;
                foreach (int i in indices) if (src.Colors[i].r <= 76) return false;
                return true;
            }
            bool Touches(int sub)
            {
                foreach (int i in src.SubmeshIndices[sub])
                {
                    Vector3 p = src.Vertices[i]; var c = Cell(p);
                    for (int x = -1; x <= 1; x++)
                        for (int y = -1; y <= 1; y++)
                            for (int z = -1; z <= 1; z++)
                                if (cells.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list))
                                    foreach (var q in list) if ((q - p).sqrMagnitude <= reachSq) return true;
                }
                return false;
            }
            foreach (int sub in acquired) Mark(sub);
            int added = 0;
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (int sub in candidates)
                {
                    if (acquired.Contains(sub) || slots.Contains(sub) || !Free(sub) || !Touches(sub)) continue;
                    acquired.Add(sub); slots.Add(sub); Mark(sub);
                    added++; grew = true;
                }
            }
            return added;
        }

        internal static Vector3 Curve(Vector3 a, Vector3 b, Vector3 na, Vector3 nb)
        {
            Vector3 d = b - a;
            // Cubic Hermite at 1/2 with endpoint tangents projected onto the two tangent planes.
            // Reversing either normal leaves the projection unchanged (two-sided cards).
            Vector3 lift = (nb * Vector3.Dot(d, nb) - na * Vector3.Dot(d, na)) * .125f;
            return (a + b) * .5f + Vector3.ClampMagnitude(lift, Mathf.Min(.055f, d.magnitude * .10f));
        }

        private static bool IsPin(Part part, int sub, Color32[]? colors, Vector4[]? transfer, int i) =>
            part.Data.ClothSubmeshes is { } mask && sub < mask.Length && mask[sub]
                ? colors![i].r <= 76 : transfer == null || transfer[i].y <= .001f;

        // A cloth sheet without colours has no pin rows to read: none of it is pinned (no strand, B185's offsets stay).
        private static bool IsPinOrUnknown(Part part, int sub, Color32[]? colors, Vector4[]? transfer, int i) =>
            part.Data.ClothSubmeshes is { } mask && sub < mask.Length && mask[sub] && colors == null
                ? false : IsPin(part, sub, colors, transfer, i);

        internal static LoopSubdivider.SubdividedMeshData[] Build(Part[] parts, PartyHairMeshInfo info)
        {
            long costKnots = HairPrepCost.Mark();
            Vector3 origin = info.HeadBindPose.inverse.MultiplyPoint3x4(Vector3.zero);
            float radius = info.Profile.HeadColliderRadius;
            var byPoint = new Dictionary<Vector3Int, Knot>();
            var attachments = new HashSet<Vector3>();
            var maps = new Knot?[parts.Length][];
            for (int k = 0; k < parts.Length; k++)
            {
                var part = parts[k]; var src = part.Data;
                var map = maps[k] = new Knot?[src.Vertices.Length];
                foreach (int sub in part.Slots)
                {
                    bool acquired = part.Acquired.Contains(sub);
                    foreach (int i in src.SubmeshIndices[sub])
                    {
                        if (map[i] != null) continue;
                        Vector3 p = src.Vertices[i];
                        var skin = src.BoneWeights[i];
                        if (!acquired && (skin.boneIndex0 != info.HeadUnityBone || skin.weight0 < .7f ||
                            (p - origin).sqrMagnitude > 12f * radius * radius)) continue;
                        var key = Vector3Int.RoundToInt(p * 1000f);
                        if (!byPoint.TryGetValue(key, out var knot))
                            byPoint.Add(key, knot = new Knot { Point = p, Plane = src.Normals[i].normalized });
                        map[i] = knot;
                        if (!acquired)
                        {
                            var a = src.Uvs[4]![i]; var b = src.Uvs[5]![i];
                            knot.Guide = new Vector4(a.x, a.y, b.x, b.y);
                            knot.HasGuide = true;
                            knot.Fixed |= knot.Guide.sqrMagnitude < 1e-10f;
                        }
                        else if (IsPin(part, sub, src.Colors, src.Uvs[2], i))
                        {
                            knot.Fixed = true;
                            attachments.Add(knot.Point);
                        }
                    }
                }
            }
            // The old card field knows nothing about fixed rows on other sheets. A full-strength
            // sample alongside one of these pins makes a hinge across the grain. Clamp the bend
            // quadratically in physical space, including overlapping cards not connected by an edge.
            var pins = new List<Vector3>(attachments);
            // Leave the tips of short fringes free; ease to zero slope at both ends.
            float span = .65f * radius;
            float spanSq = span * span;
            foreach (var knot in byPoint.Values)
            {
                if (knot.Fixed) { knot.Guide = Vector4.zero; continue; }
                if (!knot.HasGuide)
                {
                    var rel = (knot.Point - info.HeadCenterBind) / radius;
                    float reach = Mathf.Clamp01(Mathf.Max(rel.y * .45f, (rel.magnitude - 1.12f) * .68f));
                    knot.Guide = PartyHairMeshPrep.ComputeStrandVertexWeights(knot.Point, origin, reach * reach, false, info.Profile);
                }
                float nearestSq = spanSq;
                foreach (var pin in pins) nearestSq = Mathf.Min(nearestSq, (pin - knot.Point).sqrMagnitude);
                knot.Guide *= Mathf.SmoothStep(0f, 1f, Mathf.Sqrt(nearestSq / spanSq));
            }
            HairPrepCost.Add(HairPrepCost.Knots, costKnots);
            long costRefine = HairPrepCost.Mark();
            var result = new LoopSubdivider.SubdividedMeshData[parts.Length];
            // Interpolating a mask and thresholding it is not the same as interpolating
            // already-pinned guides. Resolve new fixed samples before the mesh upload.
            attachments.Clear();
            for (int k = 0; k < parts.Length; k++)
            {
                var part = parts[k];
                var data = result[k] = Refine(part, maps[k]);
                foreach (int sub in part.Acquired)
                    foreach (int i in data.SubmeshIndices[sub])
                        if (i >= maps[k].Length && IsPin(part, sub, data.Colors, data.Uvs[2], i))
                            attachments.Add(data.Vertices[i]);
            }
            // Fix every UV/renderer copy, not just the one carrying the mask.
            if (attachments.Count != 0)
                for (int k = 0; k < parts.Length; k++)
                {
                    var data = result[k];
                    foreach (int sub in parts[k].Slots)
                        foreach (int i in data.SubmeshIndices[sub])
                            if (attachments.Contains(data.Vertices[i])) data.Uvs[4]![i] = data.Uvs[5]![i] = Vector4.zero;
                }
            HairPrepCost.Add(HairPrepCost.Refine, costRefine);
            return result;
        }

        /// <summary>
        /// Lane B305: the hanging strands of each rebuilt part's acquired sheets (run after the roots are pinned). Writes
        /// UV4.zw on the strand vertices; null where a part has none.
        /// Lane B514: a model whose sheets give no strand at all takes them from its own hair slots instead
        /// (<see cref="HairStrands.SolveOwnHair"/>): the FFX-2 wedding Yuna (c121) has her loose locks cut into the hair
        /// mesh itself, with no cloth sheet, and otherwise only nodded with the head. Models whose sheets hang (c002,
        /// c043, c102, c107, ...) keep exactly their sheets' strands.
        /// </summary>
        internal static HairStrandSet?[] Strands(Part[] parts, LoopSubdivider.SubdividedMeshData[] built, PartyHairMeshInfo info)
        {
            var result = new HairStrandSet?[built.Length];
            bool any = false;
            for (int k = 0; k < built.Length && k < parts.Length; k++)
            {
                var part = parts[k];
                var data = built[k];
                if (part.Acquired.Count == 0) continue;
                result[k] = HairStrands.Solve(data, part.Acquired,
                    (sub, i) => IsPinOrUnknown(part, sub, data.Colors, data.Uvs[2], i), info.Profile.HeadColliderRadius,
                    info.HeadCenterBind);
                any |= result[k] != null;
            }
            if (any) return result;
            var own = new List<int>();
            for (int k = 0; k < built.Length && k < parts.Length; k++)
            {
                own.Clear();
                foreach (int sub in parts[k].Slots) if (!parts[k].Acquired.Contains(sub)) own.Add(sub);
                if (own.Count != 0)
                    result[k] = HairStrands.SolveOwnHair(built[k], own, info.Profile.HeadColliderRadius, info.HeadCenterBind);
            }
            return result;
        }

        /// <summary>
        /// Lane B246: scalp-contact pin roots over the rebuilt hair renderer's arrays before they are a mesh
        /// (<see cref="ClassicLibrary.Asset.SolveHairSurfaces"/> patches them there, on the worker).
        /// </summary>
        internal static HashSet<Vector3> StrandRoots(LoopSubdivider.SubdividedMeshData primary, PartyHairMeshInfo head,
            byte[] materials, bool[]? clothSubmeshes)
        {
            var data = new PartyHairMeshPrep.HairMeshData(primary.Vertices, primary.BoneWeights!, primary.SubmeshIndices,
                materials, clothSubmeshes);
            var strands = PartyHairMeshPrep.AnalyzeStrandsCore(data, head.HeadUnityBone,
                head.HeadBindPose.inverse.MultiplyPoint3x4(Vector3.zero), head.HairSubmeshes, head.Profile,
                buildComponents: true, includeGeometry: false, out _, out _, out _, out _);
            var pins = new HashSet<Vector3>();
            foreach (var strand in strands)
                foreach (int i in strand.RootVertices) pins.Add(primary.Vertices[i]);
            return pins;
        }

        private static LoopSubdivider.SubdividedMeshData Refine(Part part, Knot?[] map)
        {
            var src = part.Data;
            int count = map.Length;
            src.Uvs[4] ??= new Vector4[count]; src.Uvs[5] ??= new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                if (map[i] is not { } knot) continue;
                src.Vertices[i] = knot.Point;
                var w = knot.Guide;
                src.Uvs[4]![i] = new Vector4(w.x, w.y, 0, 0);
                src.Uvs[5]![i] = new Vector4(w.z, w.w, 0, 0);
            }
            var edges = new Dictionary<(int, int), int>();
            var parents = new List<(int A, int B)>();
            int Mid(int a, int b)
            {
                if (map[a] == null || map[b] == null || (src.Vertices[a] - src.Vertices[b]).sqrMagnitude < .0121f) return -1;
                var key = a < b ? (a, b) : (b, a);
                if (edges.TryGetValue(key, out int index)) return index;
                index = count + parents.Count;
                edges.Add(key, index); parents.Add(key);
                return index;
            }
            foreach (int s in part.Slots)
            {
                int[] indices = src.SubmeshIndices[s];
                var output = new List<int>(indices.Length * 2);
                void Tri(int a, int b, int c) { output.Add(a); output.Add(b); output.Add(c); }
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    if (ab >= 0 && bc >= 0 && ca >= 0)
                    { Tri(a, ab, ca); Tri(ab, b, bc); Tri(ca, bc, c); Tri(ab, bc, ca); }
                    else if (ab < 0 && bc < 0 && ca < 0) Tri(a, b, c);
                    else
                    {
                        // Rotate so AB is split and CA is not. The second split, if any, is BC.
                        if (bc >= 0 && ab < 0) { (a,b,c) = (b,c,a); (ab,bc) = (bc,ca); }
                        else if (ca >= 0 && bc < 0) { (a,b,c) = (c,a,b); (ab,bc) = (ca,ab); }
                        Tri(a, ab, c);
                        if (bc < 0) Tri(ab, b, c);
                        else { Tri(ab, b, bc); Tri(ab, bc, c); }
                    }
                }
                src.SubmeshIndices[s] = output.ToArray();
            }
            T[] Expand<T>(T[] input, Func<T,T,T> average)
            {
                if (input.Length != count) return input;
                var result = new T[count + parents.Count]; Array.Copy(input, result, count);
                for (int j = 0; j < parents.Count; j++)
                {
                    var (a,b) = parents[j]; result[count+j] = average(input[a], input[b]);
                }
                return result;
            }
            Vector3[] Linear(Vector3[] values) => Expand(values, (a,b) => (a+b)*.5f);
            var vertices = Linear(src.Vertices);
            for (int j = 0; j < parents.Count; j++)
            {
                var (a,b) = parents[j]; var ka = map[a]!; var kb = map[b]!;
                if (!ka.Fixed || !kb.Fixed) vertices[count+j] = Curve(ka.Point, kb.Point, ka.Plane, kb.Plane);
            }
            for (int ch = 0; ch < 8; ch++)
                if (src.Uvs[ch] is { } uv) src.Uvs[ch] = Expand(uv, (a,b) => (a+b)*.5f);
            foreach (var shape in src.BlendShapes)
                for (int f = 0; f < shape.FrameWeights.Length; f++)
                {
                    shape.DeltaVertices[f] = Linear(shape.DeltaVertices[f]);
                    shape.DeltaNormals[f] = Linear(shape.DeltaNormals[f]);
                    shape.DeltaTangents[f] = Linear(shape.DeltaTangents[f]);
                }
            return new LoopSubdivider.SubdividedMeshData(src.Name + " (HairSurface)", true, vertices,
                Expand(src.Normals, (a,b) => (a+b).normalized),
                src.Tangents.Length == count ? Expand(src.Tangents, (a,b) => (a+b)*.5f) : null,
                src.Colors.Length == count ? Expand(src.Colors, (a,b) => Color32.Lerp(a,b,.5f)) : null,
                Expand(src.BoneWeights, (a,b) => LoopSubdivider.BlendBoneWeights(a,b,src.Bindposes.Length)),
                src.Bindposes, src.Uvs, src.SubmeshIndices, src.BlendShapes, default);
        }
    }
}
