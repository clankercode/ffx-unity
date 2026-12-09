// FFXU (lane B185, hair): load-time per-vertex 4-chain hair weight preparation (UV4/UV5) for party models.
// Pure deterministic geometry analysis; cached per mesh in ClassicLibrary; zero runtime vertex cost.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>Metadata recorded when a party character mesh is prepared with 4-chain hair weights in UV4/UV5.</summary>
    internal sealed class PartyHairMeshInfo
    {
        public readonly PartyHairProfile Profile;
        public readonly int HeadUnityBone;
        /// <summary>Head bone bindpose matrix (<c>mesh.bindposes[HeadUnityBone]</c>) mapping mesh bind space -> bone space.</summary>
        public readonly Matrix4x4 HeadBindPose;
        /// <summary>Head collision sphere center in mesh bind space (transformed live via <c>head.localToWorld * HeadBindPose</c>).</summary>
        public readonly Vector3 HeadCenterBind;
        /// <summary>Per-chain rest root positions in mesh bind space (Back, Left, Right, Front).</summary>
        public readonly Vector3[] ChainRootsBind;
        /// <summary>Per-chain rest tip positions in mesh bind space (Back, Left, Right, Front).</summary>
        public readonly Vector3[] ChainTipsBind;
        /// <summary>Submesh indices carrying non-zero hair weights.</summary>
        public readonly int[] HairSubmeshes;
        public readonly int WeightedVertices;

        public PartyHairMeshInfo(
            PartyHairProfile profile,
            int headUnityBone,
            Matrix4x4 headBindPose,
            Vector3 headCenterBind,
            Vector3[] chainRootsBind,
            Vector3[] chainTipsBind,
            int[] hairSubmeshes,
            int weightedVertices)
        {
            Profile = profile;
            HeadUnityBone = headUnityBone;
            HeadBindPose = headBindPose;
            HeadCenterBind = headCenterBind;
            ChainRootsBind = chainRootsBind;
            ChainTipsBind = chainTipsBind;
            HairSubmeshes = hairSubmeshes;
            WeightedVertices = weightedVertices;
        }
    }

    internal static class PartyHairMeshPrep
    {
        /// <summary>
        /// Clones <paramref name="source"/> (unless <paramref name="mutateInPlace"/> is true) and writes smooth
        /// 4-chain remastered hair weights into <c>UV4 = (wBack, wLeft)</c> and <c>UV5 = (wRight, wFront)</c> for
        /// qualifying alpha-masked head-bone hair submeshes of party character <paramref name="profile"/>.
        /// Opaque face/skin/eye/bandana/clothing submeshes and non-head vertices stay strictly at 0 weight.
        /// </summary>
        internal static Mesh Prepare(
            Mesh source,
            Material[]? materials,
            bool[]? clothSubmeshes,
            PartyHairProfile profile,
            bool mutateInPlace,
            out PartyHairMeshInfo? info)
        {
            info = null;
            if (source == null || profile == null) return source!;

            var verts = source.vertices;
            int vCount = verts.Length;
            var weights = source.boneWeights;
            var binds = source.bindposes;
            if (vCount == 0 || weights.Length != vCount || binds.Length == 0) return source;

            // Global crown height in mesh bind space (-Y is up in FFX glTF bind pose).
            float globalMinY = float.MaxValue;
            for (int i = 0; i < vCount; i++)
                if (verts[i].y < globalMinY) globalMinY = verts[i].y;

            int subCount = source.subMeshCount;
            var candidateSubs = new List<int>(8);
            var boneTopAccum = new Dictionary<int, float>(16);

            for (int s = 0; s < subCount; s++)
            {
                // Skip PS2 cloth submeshes (already driven by ClothView).
                if (clothSubmeshes != null && s < clothSubmeshes.Length && clothSubmeshes[s]) continue;
                // Only non-cloth alpha-masked hair card submeshes qualify (never opaque face/skin/eyes/bandana,
                // and never submeshes already bound to ClassicCloth displacement transfer such as swapped Wakka c105).
                if (materials != null && s < materials.Length && materials[s] != null)
                {
                    var mat = materials[s];
                    if (mat.shader != null && string.Equals(mat.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal))
                        continue;
                    if (!mat.HasProperty("_AlphaThreshold") || mat.GetFloat("_AlphaThreshold") <= 0.05f)
                        continue;
                }

                var tris = source.GetTriangles(s);
                if (tris.Length < 3) continue;

                float minY = float.MaxValue, maxY = float.MinValue, maxZ = float.MinValue, maxAbsX = 0f;
                int uniqueTop = 0;
                var seen = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !seen.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                    if (p.z > maxZ) maxZ = p.z;
                    float ax = Mathf.Abs(p.x);
                    if (ax > maxAbsX) maxAbsX = ax;
                    if (p.y <= globalMinY + 2.3f)
                    {
                        uniqueTop++;
                        var bw = weights[vi];
                        if (bw.weight0 > 0f) Accum(boneTopAccum, bw.boneIndex0, bw.weight0);
                        if (bw.weight1 > 0f) Accum(boneTopAccum, bw.boneIndex1, bw.weight1);
                        if (bw.weight2 > 0f) Accum(boneTopAccum, bw.boneIndex2, bw.weight2);
                        if (bw.weight3 > 0f) Accum(boneTopAccum, bw.boneIndex3, bw.weight3);
                    }
                }

                if (uniqueTop < 24 || minY > globalMinY + 2.6f) continue;
                // Exclude front-of-face eyewear cards (e.g. Auron's sunglasses: small, narrow, purely in front of eyes).
                if (seen.Count < 140 && (maxY - minY) < 0.65f && maxZ < -1.0f && maxAbsX < 0.75f) continue;
                candidateSubs.Add(s);
            }

            if (candidateSubs.Count == 0 || boneTopAccum.Count == 0) return source;

            // Pick the Head bone: highest-weight bone among top-of-head vertices whose bind position sits near the head.
            int headBone = -1;
            float bestBoneScore = -1f;
            foreach (var kv in boneTopAccum)
            {
                int bi = kv.Key;
                if ((uint)bi >= (uint)binds.Length) continue;
                Matrix4x4 inv = binds[bi].inverse;
                Vector3 bpos = new Vector3(inv.m03, inv.m13, inv.m23);
                // Allow up to 4.6 units below crown (Wakka's upright pompadour extends 3.81 units above his head bone).
                if (Mathf.Abs(bpos.x) > 0.75f || bpos.y > globalMinY + 4.6f) continue;
                if (kv.Value > bestBoneScore)
                {
                    bestBoneScore = kv.Value;
                    headBone = bi;
                }
            }
            if (headBone < 0) return source;

            Matrix4x4 headInvBind = binds[headBone].inverse;
            Vector3 headPosBind = new Vector3(headInvBind.m03, headInvBind.m13, headInvBind.m23);

            // Measure actual hair vertex bounds (strictly vertices weighted >= 0.70 to headBone inside candidateSubs).
            float hairMinY = float.MaxValue, hairMaxY = float.MinValue;
            var qualifyingSubList = new List<int>(candidateSubs.Count);
            var hairVertsBySub = new List<HashSet<int>>(candidateSubs.Count);

            for (int ci = 0; ci < candidateSubs.Count; ci++)
            {
                int s = candidateSubs[ci];
                var tris = source.GetTriangles(s);
                var vset = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount) continue;
                    if (BoneWeightFor(weights[vi], headBone) < 0.70f) continue;
                    Vector3 p = verts[vi];
                    // Exclude stray lower-body/collar verts far below the head (e.g. chest straps or coat hems).
                    if (p.y > headPosBind.y + 3.2f) continue;
                    if (vset.Add(vi))
                    {
                        if (p.y < hairMinY) hairMinY = p.y;
                        if (p.y > hairMaxY) hairMaxY = p.y;
                    }
                }
                if (vset.Count >= 16)
                {
                    qualifyingSubList.Add(s);
                    hairVertsBySub.Add(vset);
                }
            }

            if (qualifyingSubList.Count == 0 || hairMinY >= hairMaxY) return source;

            // Preserve any existing UV4/UV5 channels on non-hair submeshes (e.g. PS2 cloth index UVs on channels 4/5).
            var uv4List = new List<Vector2>(vCount);
            var uv5List = new List<Vector2>(vCount);
            source.GetUVs(4, uv4List);
            source.GetUVs(5, uv5List);
            var uv4 = uv4List.Count == vCount ? uv4List.ToArray() : new Vector2[vCount];
            var uv5 = uv5List.Count == vCount ? uv5List.ToArray() : new Vector2[vCount];
            var visited = new HashSet<int>();
            var chainTipSum = new Vector3[PartyHairProfile.ChainCount];
            var chainTipWeight = new float[PartyHairProfile.ChainCount];
            int weightedVerts = 0;

            for (int ci = 0; ci < hairVertsBySub.Count; ci++)
            {
                foreach (int vi in hairVertsBySub[ci])
                {
                    if (!visited.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    Vector4 w = ComputeVertexWeights(p, headPosBind, hairMinY, hairMaxY, profile);
                    float sum = w.x + w.y + w.z + w.w;
                    if (sum <= 1e-4f)
                    {
                        uv4[vi] = Vector2.zero;
                        uv5[vi] = Vector2.zero;
                        continue;
                    }
                    uv4[vi] = new Vector2(w.x, w.y);
                    uv5[vi] = new Vector2(w.z, w.w);
                    weightedVerts++;

                    // Accumulate weighted tip centroid per chain for accurate bind-space rest tip geometry.
                    if (w.x > 0.05f) { chainTipSum[0] += p * w.x; chainTipWeight[0] += w.x; }
                    if (w.y > 0.05f) { chainTipSum[1] += p * w.y; chainTipWeight[1] += w.y; }
                    if (w.z > 0.05f) { chainTipSum[2] += p * w.z; chainTipWeight[2] += w.z; }
                    if (w.w > 0.05f) { chainTipSum[3] += p * w.w; chainTipWeight[3] += w.w; }
                }
            }

            if (weightedVerts == 0) return source;

            // Convert profile head-space offsets (Y-up) into mesh bind space (-Y is up, X mirrored).
            Vector3 headCenterBind = new Vector3(
                headPosBind.x - profile.HeadColliderOffset.x,
                headPosBind.y - profile.HeadColliderOffset.y,
                headPosBind.z + profile.HeadColliderOffset.z);

            var rootsBind = new Vector3[PartyHairProfile.ChainCount];
            var tipsBind = new Vector3[PartyHairProfile.ChainCount];
            for (int c = 0; c < PartyHairProfile.ChainCount; c++)
            {
                var ch = profile.Chains[c];
                Vector3 rBind = new Vector3(
                    headPosBind.x - ch.RootLocal.x,
                    headPosBind.y - ch.RootLocal.y,
                    headPosBind.z + ch.RootLocal.z);
                Vector3 fallbackTip = rBind + new Vector3(-ch.TipOffsetLocal.x, -ch.TipOffsetLocal.y, ch.TipOffsetLocal.z);
                Vector3 tBind = chainTipWeight[c] > 0.5f ? chainTipSum[c] / chainTipWeight[c] : fallbackTip;
                rootsBind[c] = rBind;
                tipsBind[c] = tBind;
            }

            Mesh dst = mutateInPlace ? source : UnityEngine.Object.Instantiate(source);
            if (!mutateInPlace) dst.name = source.name + " (PartyHair)";
            dst.SetUVs(4, uv4);
            dst.SetUVs(5, uv5);

            info = new PartyHairMeshInfo(
                profile,
                headBone,
                binds[headBone],
                headCenterBind,
                rootsBind,
                tipsBind,
                qualifyingSubList.ToArray(),
                weightedVerts);
            return dst;
        }

        /// <summary>
        /// Pure smooth 4-chain vertex weight function in mesh bind space (<c>-Y</c> up, <c>-Z</c> face front).
        /// Returns <c>(wBack, wLeft, wRight, wFront)</c> with smooth raised-cosine angular blending and a quadratic
        /// cantilever profile anchored at 0 on the scalp/crown/bandana so roots never separate or wobble like jelly.
        /// </summary>
        internal static Vector4 ComputeVertexWeights(
            Vector3 pBind,
            Vector3 headPosBind,
            float hairMinY,
            float hairMaxY,
            PartyHairProfile profile)
        {
            // Relative to head center in glTF/character-front convention:
            // dx > 0 is character's right (since mesh bind X is glTFast-mirrored), dz > 0 is back, dz < 0 is front.
            float dx = -(pBind.x - headPosBind.x);
            float dz = pBind.z - headPosBind.z;
            float horizR = Mathf.Sqrt(dx * dx + dz * dz);

            // Smooth raised-cosine angular lobes around Back (+Z), Left (-X), Right (+X), Front (-Z).
            float nx = horizR > 1e-4f ? dx / horizR : 0f;
            float nz = horizR > 1e-4f ? dz / horizR : 1f;
            float aBack = Mathf.Pow(Mathf.Clamp01(0.5f + 0.5f * nz), 1.5f);
            float aFront = Mathf.Pow(Mathf.Clamp01(0.5f - 0.5f * nz), 1.5f) * profile.FrontWeightScale;
            float aLeft = Mathf.Pow(Mathf.Clamp01(0.5f - 0.5f * nx), 1.5f);
            float aRight = Mathf.Pow(Mathf.Clamp01(0.5f + 0.5f * nx), 1.5f);

            // Upright crown mode (Wakka): hair above the bandana line grows upward (-Y); nape below hangs downward (+Y).
            if (profile.UprightCrown)
            {
                float rootY = headPosBind.y - profile.UprightRootAboveHead;
                if (pBind.y < rootY)
                {
                    float span = Mathf.Max(rootY - hairMinY, 0.5f);
                    float t = Mathf.Clamp01((rootY - pBind.y) / span);
                    float cant = t * t; // Strictly 0 at bandana, smoothly 1 at pompadour tips.
                    float sumU = aLeft + aRight + aFront + 1e-5f;
                    return new Vector4(0f, cant * (aLeft / sumU), cant * (aRight / sumU), cant * (aFront / sumU));
                }
                // Back nape below bandana (only back hemisphere dz > 0.05).
                if (dz > 0.05f && pBind.y > headPosBind.y - 0.2f)
                {
                    float napeSpan = Mathf.Max(hairMaxY - (headPosBind.y - 0.2f), 0.4f);
                    float t = Mathf.Clamp01((pBind.y - (headPosBind.y - 0.2f)) / napeSpan);
                    float backGate = Mathf.Clamp01((dz - 0.05f) / 0.35f);
                    return new Vector4(t * t * backGate, 0f, 0f, 0f);
                }
                return Vector4.zero;
            }

            // Standard hanging hair (Yuna bob/bangs, Tidus/Auron/Rikku spikes, Lulu bangs, Kimahri mane).
            // Anchor strictly at the top crown scalp (hairMinY .. hairMinY + CrownPinDepth).
            float pinY = hairMinY + profile.CrownPinDepth;
            float hangSpan = Mathf.Max(hairMaxY - pinY, 0.5f);
            float tDown = Mathf.Clamp01((pBind.y - pinY) / hangSpan);

            // Also allow outer spiky tips that jut outward from the skull even near upper crown (Tidus/Rikku/Auron)
            // to flex lightly at their very tips without detaching the inner scalp.
            float radialOut = Mathf.Clamp01((horizR - profile.HeadColliderRadius * 1.08f) / 0.55f);
            float cantHang = Mathf.Max(tDown * tDown, 0.35f * radialOut * radialOut * Mathf.Clamp01((pBind.y - hairMinY) / 0.35f));

            // Smoothly blend front bangs (dz < -0.10..-0.40) into the hanging cantilever so temple triangles have C1 continuity.
            float frontZone = SmoothStep(-0.10f, -0.40f, dz);
            float bangRootY = hairMinY + profile.CrownPinDepth * 0.7f;
            float tBang = Mathf.Clamp01((pBind.y - bangRootY) / 1.05f);
            float lowerFade = 1f - SmoothStep(headPosBind.y + 0.35f, headPosBind.y + 0.95f, pBind.y);
            float bangCant = tBang * tBang * lowerFade;
            float frontCant = Mathf.Lerp(cantHang, bangCant, frontZone);

            aBack *= cantHang;
            aLeft *= cantHang;
            aRight *= cantHang;
            float frontMask = aFront * frontCant;

            float total = aBack + aLeft + aRight + frontMask;
            if (total <= 1e-5f) return Vector4.zero;
            // Preserve the overall cantilever amplitude (<= 1.0) while distributing smoothly across the 4 lobes.
            float amp = Mathf.Clamp01(Mathf.Lerp(cantHang, Mathf.Max(cantHang, frontMask), frontZone));
            float norm = amp / total;
            return new Vector4(aBack * norm, aLeft * norm, aRight * norm, frontMask * norm);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float d = edge1 - edge0;
            if (Mathf.Abs(d) < 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / d);
            return t * t * (3f - 2f * t);
        }

        private static void Accum(Dictionary<int, float> map, int bone, float weight)
        {
            map.TryGetValue(bone, out float cur);
            map[bone] = cur + weight;
        }

        private static float BoneWeightFor(BoneWeight bw, int bone)
        {
            float w = 0f;
            if (bw.boneIndex0 == bone) w += bw.weight0;
            if (bw.boneIndex1 == bone) w += bw.weight1;
            if (bw.boneIndex2 == bone) w += bw.weight2;
            if (bw.boneIndex3 == bone) w += bw.weight3;
            return w;
        }
    }
}
