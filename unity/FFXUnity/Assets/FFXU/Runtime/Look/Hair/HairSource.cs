// FFXU (lane B246, hair-cold-prep): the hair preparation's pure work on arrays, for a worker.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.ModelDetail;
using UnityEngine;
using static FFXU.Runtime.Looks.Hair.PartyHairMeshPrep;
using MeshSnapshot = FFXU.Runtime.Looks.ModelDetail.LoopSubdivider.MeshSnapshot;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Lane B246: one way a model's hair is drawn. <see cref="Drape"/>: a swapped high-detail field model, whose
    /// cloth strips hang and whose hair cards follow the low-detail model's cloth. <see cref="Smooth"/>: the smoothed
    /// hand meshes are its base. <see cref="Retarget"/>: the cloth transfer of the pair of models (one object per
    /// pair). <see cref="Sheets"/>: the head's cloth sheets are rebuilt. A model keeps one prepared result per
    /// variant, so two requests for one variant share one preparation.
    /// </summary>
    internal readonly struct HairVariant : IEquatable<HairVariant>
    {
        internal readonly bool Drape, Smooth, Sheets;
        /// <summary>
        /// Lane B247: the garments hang from their pins (the Remastered look). Part of the key: a model whose
        /// Remastered and Classic variants differ in nothing else still draws different weights.
        /// </summary>
        internal readonly bool Garments;
        internal readonly ClothRetargetMap? Retarget;

        internal HairVariant(bool drape, bool smooth, ClothRetargetMap? retarget, bool sheets, bool garments)
        {
            Drape = drape;
            Smooth = smooth;
            Retarget = retarget;
            Sheets = sheets;
            Garments = garments;
        }

        public bool Equals(HairVariant other) =>
            Drape == other.Drape && Smooth == other.Smooth && Sheets == other.Sheets && Garments == other.Garments
            && ReferenceEquals(Retarget, other.Retarget);
        public override bool Equals(object? obj) => obj is HairVariant other && Equals(other);
        public static bool operator ==(HairVariant a, HairVariant b) => a.Equals(b);
        public static bool operator !=(HairVariant a, HairVariant b) => !a.Equals(b);
        public override int GetHashCode() => HashCode.Combine(Drape, Smooth, Sheets, Garments, Retarget?.GetHashCode() ?? 0);
        public override string ToString() =>
            FormattableString.Invariant($"drape={Drape} smooth={Smooth} sheets={Sheets}{(Retarget != null ? " swapped" : "")}{(Garments ? " garments" : "")}");
    }

    /// <summary>
    /// Lane B246: what one hair preparation needs of a model, taken on the main thread from the instance that asked
    /// (no mesh is read for it: only the renderers' materials and bounds and the instance's cloth sheets). The
    /// meshes' arrays are read afterwards, a step at a time (<see cref="HairPartData"/>).
    /// </summary>
    internal sealed class HairSource
    {
        internal sealed class Part
        {
            internal readonly Mesh Source;
            /// <summary>The mesh the preparation starts with: <see cref="Source"/>, or its smoothed copy for a variant that smooths. Set when the job starts.</summary>
            internal Mesh Base;
            internal readonly bool Skinned, Readable;
            internal readonly bool[]? ClothSubmeshes;
            internal readonly int MeshIndex;
            internal readonly int[]? PrimitiveIndices;
            internal readonly int[] MaterialIndices;
            /// <summary>Per submesh of the mesh, <see cref="MaterialNone"/>..<see cref="MaterialCloth"/> as the renderer's materials say.</summary>
            internal readonly byte[] Kinds;
            /// <summary>The same per material of the renderer (the sheet rebuild's pin analysis counts submeshes by material).</summary>
            internal readonly byte[] SheetKinds;
            /// <summary>Per submesh: the material is an alpha cut.</summary>
            internal readonly bool[]? AlphaCut;

            internal Part(Mesh source, bool skinned, bool readable, bool[]? clothSubmeshes, int meshIndex, int[]? primitiveIndices,
                int[] materialIndices, byte[] kinds, byte[] sheetKinds, bool[]? alphaCut)
            {
                Source = source;
                Base = source;
                Skinned = skinned;
                Readable = readable;
                ClothSubmeshes = clothSubmeshes;
                MeshIndex = meshIndex;
                PrimitiveIndices = primitiveIndices;
                MaterialIndices = materialIndices;
                Kinds = kinds;
                SheetKinds = sheetKinds;
                AlphaCut = alphaCut;
            }
        }

        internal readonly HairVariant Variant;
        internal readonly PartyHairProfile Profile;
        internal readonly bool Eligible;
        /// <summary>The lowest point of any part's bounds (-Y is up): the model's crown, told apart from a lower body part's.</summary>
        internal readonly float? ModelMinY;
        internal readonly Part[] Parts;
        /// <summary>The instance's cloth sheets in binding order: which part, which submesh, whether the game drives it as a displacement.</summary>
        internal readonly (int Part, int Submesh, bool Displaced)[] Cloth;

        internal HairSource(HairVariant variant, PartyHairProfile profile, bool eligible, float? modelMinY, Part[] parts,
            (int Part, int Submesh, bool Displaced)[] cloth)
        {
            Variant = variant;
            Profile = profile;
            Eligible = eligible;
            ModelMinY = modelMinY;
            Parts = parts;
            Cloth = cloth;
        }

        /// <summary>
        /// Lane B247 / B258: what the garment hang needs of a part in the Remastered look: the part's cloth surface
        /// descriptors (no renderer/instance references), the UV channels they name and how deep the model's leg bones are.
        /// </summary>
        internal sealed class Garment
        {
            internal readonly Effects.GarmentSkin.SurfaceBinding[] Bindings;
            /// <summary>The distinct UV channels of the bound surfaces, smallest first.</summary>
            internal readonly int[] Channels;
            internal readonly byte[] Depth;

            internal Garment(Effects.GarmentSkin.SurfaceBinding[] bindings, byte[] depth)
            {
                Bindings = bindings;
                Depth = depth;
                var channels = new List<int>();
                foreach (var binding in bindings)
                    if (binding.Submesh >= 0 && !channels.Contains(binding.Surface.UV)) channels.Add(binding.Surface.UV);
                channels.Sort();
                Channels = channels.ToArray();
            }
        }

        /// <summary>Per part (null: the part hangs as it came); the asset sets it when it captures the job's source.</summary>
        internal Garment?[] Garments = Array.Empty<Garment?>();

        /// <summary>Tells each part's arrays what else the first pass reads for the garment hang.</summary>
        internal void Dress(HairPartData[] data)
        {
            for (int i = 0; i < data.Length && i < Garments.Length; i++)
            {
                if (Garments[i] == null) continue;
                data[i].HangGarment = true;
                data[i].GarmentUvs = Garments[i]!.Channels;
            }
        }

        /// <summary>What one part came to after the solve: the channels its mesh gets, and which of its submeshes are hair.</summary>
        internal sealed class PartPlan
        {
            /// <summary>Cloth strips turned down to hang.</summary>
            internal int Strips;
            /// <summary>UV2 for the cloth displacement (two components a vertex), when the transfer moves a submesh of this part.</summary>
            internal Vector2[]? Uv2;
            /// <summary>The solved guides (UV4, UV5) and what the hair driver reads, when the part has hair to weight.</summary>
            internal HairWeights? Weights;
            /// <summary>Every submesh that stops casting: the weighted hair and the displaced hair cards.</summary>
            internal int[]? HairSubmeshes;
            /// <summary>The mesh's name after the drape and the displacement, before the weights.</summary>
            internal string Name = "";

            /// <summary>True when the garment hang (lane B247) re-bound the part: its clone carries the new weights.</summary>
            internal bool Garment;

            /// <summary>True when the part needs a mesh of its own.</summary>
            internal bool Changed => Strips > 0 || Uv2 != null || Weights != null || Garment;
        }

        /// <summary>A part whose sheets were rebuilt.</summary>
        internal sealed class Surface
        {
            internal readonly int Part;
            internal readonly int[] Slots;
            internal readonly HashSet<int> Acquired;
            internal readonly LoopSubdivider.SubdividedMeshData Data;
            /// <summary>Lane B305: the part's hanging strands (null: none).</summary>
            internal readonly HairStrandSet? Strands;
            internal Surface(int part, int[] slots, HashSet<int> acquired, LoopSubdivider.SubdividedMeshData data, HairStrandSet? strands = null)
            { Part = part; Slots = slots; Acquired = acquired; Data = data; Strands = strands; }
        }

        /// <summary>What a material is to the hair analysis (the renderer's materials, as the synchronous path reads them).</summary>
        internal static byte Kind(UnityEngine.Material? mat) => mat == null ? MaterialNone
            : mat.shader != null && string.Equals(mat.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal) ? MaterialCloth
            : mat.HasProperty("_AlphaThreshold") && mat.GetFloat("_AlphaThreshold") > 0.05f ? MaterialCut : MaterialPlain;

        /// <summary>True when the part gets the swapped model's cloth treatment at all.</summary>
        private bool Swaps(HairSource.Part p) => Variant.Drape
            && (p.ClothSubmeshes != null || (Variant.Retarget != null && Variant.Retarget.DisplacementTargets.Count > 0));

        /// <summary>
        /// Worker, first pass: every part in the order the synchronous path changed it. The drape turns the strips in
        /// the arrays, the displacement UVs are found from the turned positions, the weight solve from those, and the
        /// displaced hair cards last: as many clones in the old path, one set of arrays here.
        /// </summary>
        internal PartPlan[] Solve(HairPartData[] data, Func<bool> cancelled)
        {
            var plan = new PartPlan[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                if (cancelled()) throw new OperationCanceledException();
                plan[i] = SolvePart(Parts[i], data[i], i < Garments.Length ? Garments[i] : null);
            }
            return plan;
        }

        private PartPlan SolvePart(HairSource.Part p, HairPartData d, Garment? garment)
        {
            var r = new PartPlan();
            if (Swaps(p) && p.ClothSubmeshes != null)
            {
                long at = HairPrepCost.Mark();
                r.Strips = HighDetailClothDrape.DrapeStrips(d.Vertices, d.Normals, d.Tangents, d.BoneWeights, d.Bindposes, d.Triangles, p.ClothSubmeshes);
                HairPrepCost.Add(HairPrepCost.DrapeCompute, at);
            }
            if (Swaps(p) && Variant.Retarget is { } retarget && p.MeshIndex >= 0 && p.PrimitiveIndices != null)
            {
                bool needed = false;
                int subCount = Math.Min(d.SubmeshCount, p.PrimitiveIndices.Length);
                for (int s = 0; s < subCount; s++)
                    if (retarget.TryGetDisplacementTarget(p.MeshIndex, p.PrimitiveIndices[s], out _)) { needed = true; break; }
                if (needed)
                {
                    long at = HairPrepCost.Mark();
                    r.Uv2 = HighDetailClothRetarget.DisplacementUvs(
                        d.Vertices, d.BoneWeights, d.Bindposes, d.Triangles, p.MeshIndex, p.PrimitiveIndices, retarget, d.Uvs[2]);
                    HairPrepCost.Add(HairPrepCost.DispUvs, at);
                }
            }
            // Lane B247: in the Remastered look a garment drawn by its skin hangs from its pins, not from the legs. The
            // synchronous path re-binds it after the drape and before the hair weights; so does this, on the arrays.
            if (garment != null)
            {
                d.SwappedUv2 = r.Uv2;
                long at = HairPrepCost.Mark();
                var hung = Effects.GarmentSkin.Hang(d, garment.Bindings, garment.Depth);
                if (hung != null)
                {
                    d.BoneWeights = hung;
                    r.Garment = true;
                }
                HairPrepCost.Add(HairPrepCost.Garment, at);
            }
            r.Name = d.Name;
            if (r.Strips > 0) r.Name += " (DrapedCloth)";
            else if (r.Uv2 != null) r.Name += " (SwappedCloth)";
            if (r.Garment) r.Name += " (Garment)";
            if (!p.Skinned) return r;
            var mesh = new HairMeshData(d.Vertices, d.BoneWeights, d.Triangles, p.Kinds, p.ClothSubmeshes);
            var input = ReadWeights(mesh, d.Bindposes, d.Uvs[4], d.Uvs[5]);
            long solve = HairPrepCost.Mark();
            if (input != null) r.Weights = SolveWeights(input, Profile);
            HairPrepCost.Add(HairPrepCost.WeightsSolve, solve);
            long displacedAt = HairPrepCost.Mark();
            var displaced = FindDisplacedHairSubmeshes(d.Vertices, d.Triangles, p.ClothSubmeshes, p.AlphaCut,
                p.MeshIndex, p.PrimitiveIndices, Variant.Retarget, ModelMinY);
            HairPrepCost.Add(HairPrepCost.Displaced, displacedAt);
            r.HairSubmeshes = Combine(r.Weights?.Info.HairSubmeshes, displaced);
            if (r.Weights != null) r.Name += " (PartyHair)";
            return r;
        }

        /// <summary>The renderer whose weights are the hair's: the one with the most weighted vertices.</summary>
        internal int Primary(PartPlan[] plan)
        {
            int primary = -1;
            for (int i = 0; i < plan.Length; i++)
            {
                if (!Parts[i].Skinned || plan[i].Weights?.Info is not { } info) continue;
                if (primary < 0 || info.WeightedVertices > plan[primary].Weights!.Info.WeightedVertices) primary = i;
            }
            return primary;
        }

        /// <summary>The parts whose sheets may be rebuilt and so have their arrays read: the hair renderer and every skinned part with cloth.</summary>
        internal bool MayRebuild(int part, int primary) =>
            part == primary || (Variant.Sheets && primary >= 0 && Parts[part].Skinned && Parts[part].ClothSubmeshes != null);

        /// <summary>
        /// Worker, second pass: the sheets each part takes are chosen and rebuilt, and the strands' roots pinned, as
        /// the synchronous path does (<c>ClassicLibrary.Asset.PlanHairSurfaces</c> and <c>SolveHairSurfaces</c>).
        /// </summary>
        internal Surface[] Build(HairPartData[] data, PartPlan[] plan, int primary, Action cancelled)
        {
            // The blend shapes were read as the run a frame moves; the full arrays are made here, off the main thread.
            for (int i = 0; i < data.Length; i++) data[i].ExpandShapes();
            cancelled();
            var head = plan[primary].Weights!.Info;
            Vector3 origin = head.HeadBindPose.inverse.MultiplyPoint3x4(Vector3.zero);
            var hairPoints = new HashSet<Vector3Int>();
            var hair = data[primary];
            foreach (int slot in head.HairSubmeshes)
                foreach (int i in hair.Triangles[slot])
                    hairPoints.Add(Vector3Int.RoundToInt(hair.Vertices[i] * 1000f));

            var parts = new List<HairSurface.Part>();
            var indices = new List<int>();
            int primaryPlan = -1;
            for (int k = 0; k < data.Length; k++)
            {
                if (!MayRebuild(k, primary) || !data[k].Shapes) continue;
                var p = Parts[k];
                if (!p.Readable) continue;
                var snapshot = Snapshot(p, data[k], plan[k]);
                if (snapshot.Normals.Length != snapshot.Vertices.Length || snapshot.BoneWeights.Length != snapshot.Vertices.Length
                    || head.HeadUnityBone >= snapshot.Bindposes.Length || snapshot.Bindposes[head.HeadUnityBone] != head.HeadBindPose)
                    continue;
                var slots = new List<int>();
                if (k == primary) { slots.AddRange(head.HairSubmeshes); primaryPlan = parts.Count; }
                var acquired = new HashSet<int>();
                var loose = new List<int>();
                foreach (var item in Cloth)
                {
                    if (item.Part != k || slots.Contains(item.Submesh)) continue;
                    if (item.Displaced)
                    {
                        if (plan[k].HairSubmeshes == null || Array.IndexOf(plan[k].HairSubmeshes, item.Submesh) < 0) continue;
                    }
                    else if (!HairSurface.IsHeadSheet(snapshot, item.Submesh, head.HeadUnityBone, origin, head.Profile.HeadColliderRadius, hairPoints))
                    {
                        loose.Add(item.Submesh);
                        continue;
                    }
                    acquired.Add(item.Submesh);
                    slots.Add(item.Submesh);
                }
                // Lane B251: a free card hung from a taken sheet (Rikku's braid feathers) joins the surface.
                HairSurface.AddHungSheets(snapshot, loose, acquired, slots, HairSurface.HungReach * head.Profile.HeadColliderRadius);
                if (slots.Count == 0) continue;
                parts.Add(new HairSurface.Part(snapshot, slots.ToArray(), acquired));
                indices.Add(k);
            }
            var request = parts.ToArray();
            var built = HairSurface.Build(request, head);
            if (primaryPlan >= 0)
            {
                long pins = HairPrepCost.Mark();
                var pinSet = HairSurface.StrandRoots(built[primaryPlan], head, Parts[primary].SheetKinds, Parts[primary].ClothSubmeshes);
                for (int k = 0; k < built.Length; k++)
                {
                    var rebuilt = built[k];
                    foreach (int slot in request[k].Slots)
                        foreach (int i in rebuilt.SubmeshIndices[slot])
                            if (pinSet.Contains(rebuilt.Vertices[i])) rebuilt.Uvs[4]![i] = rebuilt.Uvs[5]![i] = Vector4.zero;
                }
                HairPrepCost.Add(HairPrepCost.Pins, pins);
            }
            long strandsAt = HairPrepCost.Mark();
            var strands = HairSurface.Strands(request, built, head);
            HairPrepCost.Add(HairPrepCost.Strands, strandsAt);
            var surfaces = new Surface[built.Length];
            for (int k = 0; k < built.Length; k++) surfaces[k] = new Surface(indices[k], request[k].Slots, request[k].Acquired, built[k], strands[k]);
            return surfaces;
        }

        /// <summary>
        /// The part as the rebuild reads it: its arrays after the drape, with the displacement UVs and the solved
        /// guides where the old path had written them into clones, as four-component channels read them back.
        /// </summary>
        private static MeshSnapshot Snapshot(HairSource.Part p, HairPartData d, PartPlan plan)
        {
            var uvs = new Vector4[8][];
            for (int ch = 0; ch < 8; ch++) uvs[ch] = d.Uvs[ch];
            if (plan.Uv2 != null) uvs[2] = ToVector4(plan.Uv2);
            if (plan.Weights != null) { uvs[4] = ToVector4(plan.Weights.Uv4); uvs[5] = ToVector4(plan.Weights.Uv5); }
            return new MeshSnapshot(plan.Name, d.Vertices, d.Normals, d.Tangents, d.Colors, d.BoneWeights, d.Bindposes,
                uvs, d.Triangles, d.BlendShapes, p.ClothSubmeshes, null);
        }

        private static Vector4[] ToVector4(Vector2[] v)
        {
            var result = new Vector4[v.Length];
            for (int i = 0; i < v.Length; i++) result[i] = new Vector4(v[i].x, v[i].y, 0f, 0f);
            return result;
        }

        /// <summary>Two hair submesh lists as one sorted list, each submesh once.</summary>
        internal static int[]? Combine(int[]? a, int[]? b)
        {
            if (a == null || a.Length == 0) return b;
            if (b == null || b.Length == 0) return a;
            var set = new List<int>(a.Length + b.Length);
            for (int i = 0; i < a.Length; i++) if (!set.Contains(a[i])) set.Add(a[i]);
            for (int i = 0; i < b.Length; i++) if (!set.Contains(b[i])) set.Add(b[i]);
            set.Sort();
            return set.ToArray();
        }
    }
}
