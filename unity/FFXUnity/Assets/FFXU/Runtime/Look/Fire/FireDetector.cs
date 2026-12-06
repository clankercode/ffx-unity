// FFXU (lane B59, intro-fire): detects environmental braziers and big warm additive flame cards
// in field rooms so the Remastered fire look helps them too, while leaving AlwaysAtOne temple candles alone.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Fire
{
    internal struct FireSource
    {
        public Vector3 Base;
        public float Radius;
        public float Height;
        public float LightRadius;
        /// <summary>Lane B65: how far the light pass reaches (0: the whole <see cref="LightRadius"/>).</summary>
        public float LightReach;
        public float Intensity;
        public float LightPower;
        public uint Seed;
    }

    /// <summary>Per-draw summary used by <see cref="MeasureCataloguedFire"/> (zero allocation).</summary>
    internal struct FireDrawStat
    {
        public int DrawIndex;
        public bool Additive;
        public bool Warm;
        public bool Visible;
        public bool MultiQuad;
        public bool OversizedHalo;
        public bool DisplacedSingle;
        public bool RelativeHalo;
        public float DHoriz;
        public float SpanY;
    }

    internal static class FireDetector
    {
        private const int MaxMeasureDraws = 64;
        private const int MaxMeasureTris = 512;
        private static readonly FireDrawStat[] MeasureDraws = new FireDrawStat[MaxMeasureDraws];
        private static readonly Vector3[] MeasureP0 = new Vector3[MaxMeasureTris];
        private static readonly Vector3[] MeasureP1 = new Vector3[MaxMeasureTris];
        private static readonly Vector3[] MeasureP2 = new Vector3[MaxMeasureTris];
        private static readonly float[] MeasureCx = new float[MaxMeasureTris];
        private static readonly float[] MeasureCy = new float[MaxMeasureTris];
        private static readonly float[] MeasureCz = new float[MaxMeasureTris];
        private static readonly float[] MeasureSort = new float[MaxMeasureTris];

        /// <summary>
        /// Lane B122: radius-to-horizontal-diameter ratio for Classic flame draws.
        /// Accounts for FireReplacement's 5-quad radial spread (~2.5x Radius total width) vs Classic's soft billboard margin.
        /// </summary>
        internal const float MeasuredRadiusFactor = 0.30f;
        /// <summary>
        /// Lane B122: height-to-vertical-span ratio for Classic flame draws.
        /// Accounts for FireReplacement's 1.12-1.20x quad height vs Classic's faded top/bottom particle envelope.
        /// </summary>
        internal const float MeasuredHeightFactor = 0.65f;
        /// <summary>Lane B122: vertical base inset as a fraction of Classic draw spanY (clears bottom billboard skirt).</summary>
        internal const float MeasuredBaseFraction = 0.18f;
        // Lane B122: named thresholds for MeasureCataloguedFire (one shared rule across every room).
        private const float MeasureMinAlpha = 0.05f;             // skips near-invisible heat shimmer / faded particles
        private const float MeasureWarmMinR = 0.30f;             // rejects dark smoke and dim neutral puffs
        private const float MeasureWarmRedOverBlue = 1.20f;      // warm orange/amber bias over blue
        private const float MeasureWarmMaxGreenOverRed = 1.15f;  // excludes green/cyan flames and halos
        private const float MeasureOversizedHaloMaxAspect = 1.10f; // single-quad glow wider than MaxFlameHoriz and squat
        private const float MeasureFlatRingMinHoriz = 30f;       // room-wide flat ring/floor glow width floor
        private const float MeasureFlatRingMaxAspect = 1f / 3f;  // room-wide flat ring/floor glow height/width cap
        private const float MeasureDisplacedMinDist = 6f;        // single-quad camera-projected lens flare offset floor
        private const float MeasureDisplacedHorizRatio = 0.75f;  // single-quad flare offset vs its own horizontal span
        private const float MeasureRelativeHaloMinHoriz = 0.1f;  // ignores degenerate single-quad reference draws
        private const float MeasureRelativeHaloRatio = 2.0f;     // wide ambient halo vs smallest co-located single-quad flame
        private const float MeasureRelativeHaloMaxAspect = 1.35f; // ambient halo stays squatter than a tall flame column
        private const float MeasureCoreMinXZ = 2.5f;             // minimum horizontal core radius when trimming sparks
        private const float MeasureCoreMedRatioXZ = 2.5f;        // horizontal spark trim multiplier on median core distance
        private const float MeasureCoreMinY = 6.0f;              // minimum vertical core half-span when trimming sparks
        private const float MeasureCoreMedRatioY = 3.0f;         // vertical spark trim multiplier on median vertical distance
        private const float MeasureMinValidSpan = 0.05f;         // rejects collapsed zero-size draws
        private const float MeasureCollapsedAxis = 0.25f;        // edge-on quad axis floor before aspect fallback
        private const float MeasureFallbackWidthRatio = 0.45f;   // width/height ratio if horizontal axis collapsed edge-on
        private const float MeasureFallbackHeightRatio = 1.4f;   // height/width ratio if vertical axis collapsed flat
        /// <summary>
        /// The most fires taken in one room (lane B65: Kilika temple, klyt05; lane B97: Kilika dock, ptkl01, 15 torches;
        /// lane B110: raised to 32 so big rooms such as Kilika temple courtyard, klyt03, with 16 braziers never crowd
        /// out or churn). A fire past it keeps the game's card: only a detected fire's card is hidden.
        /// </summary>
        internal const int MaxDetected = 32;
        // effects measured per capture before the shape/colour filters (holds every additive -fp program in a room)
        private const int BucketCapacity = 64;
        /// <summary>The least height over width (of the effect's draws together, or a multi-draw flame's core draw) taken as a flame, not a glow.</summary>
        internal const float MinFlameAspect = 1.15f;
        /// <summary>Combined height/width floor when a multi-draw effect already has a tall flame draw (&gt;= <see cref="MinFlameAspect"/>).</summary>
        internal const float MinMultiDrawFlameAspect = 0.85f;
        /// <summary>Upper bounds of a single brazier/niche flame (covers Kilika temple's tall niche flames while excluding room-wide glows).</summary>
        internal const float MaxFlameSpanY = 120f;
        internal const float MaxFlameHoriz = 64f;
        /// <summary>Minimum mean vertex alpha of a warm additive flame draw (skips 2–4% opacity heat-shimmer overlays such as klyt01-fp13/14).</summary>
        internal const float MinFlameAlpha = 0.08f;
        /// <summary>Dev-only census flag (<c>--fire-census-legacy</c>): reproduces pre-B110 detection/cap/expiry rules for exact before/after census comparisons.</summary>
        internal static bool LegacyDetection;

        private struct Bucket
        {
            public string Id;
            public Vector3 Min;
            public Vector3 Max;
            public int WarmDraws;
            public int WarmVerts;
            public float MaxWarmDrawAspect;
            public float AllR;
            public float AllG;
            public float AllB;
            public float AllA;
            public int AllVerts;
            public bool Own;
        }

        private static readonly Bucket[] Buckets = new Bucket[BucketCapacity];
        private static readonly int[] Order = new int[BucketCapacity];
        private static readonly float[] EmittedCx = new float[MaxDetected];
        private static readonly float[] EmittedCz = new float[MaxDetected];
        private static readonly float[] EmittedMinY = new float[MaxDetected];
        private static readonly float[] EmittedMaxY = new float[MaxDetected];
        private static readonly float[] EmittedHoriz = new float[MaxDetected];

        /// <summary>
        /// Computes bounds of a single effect id (e.g. <c>znkd06-fp0</c>) from the capture. Prefers additive
        /// flame draws (which sit directly on the logs) over alpha-blended rising smoke so the campfire is
        /// centered and scaled to the log bed rather than the wide smoke plume.
        /// </summary>
        internal static bool MeasureEffect(EffectDrawView.Frame frame, Func<int, string?> idOf, string targetId, out Vector3 basePos, out float radius, out float height)
        {
            if (MeasureEffect(frame, idOf, targetId, out FireObservation obs))
            {
                basePos = obs.Base;
                radius = obs.Radius;
                height = obs.Height;
                return true;
            }
            basePos = default;
            radius = 2.6f;
            height = 6.2f;
            return false;
        }

        /// <summary>
        /// Lane B97: full observation (bounds bottom, base offset, radius, height) for <see cref="FireAnchor"/>.
        /// Ignores unset-colour and degenerate-triangle particle slots so culled slots cannot pull bounds to the origin.
        /// </summary>
        internal static bool MeasureEffect(EffectDrawView.Frame frame, Func<int, string?> idOf, string targetId, out FireObservation observation)
        {
            observation = default;
            Vector3 addMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 addMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            Vector3 allMin = addMin;
            Vector3 allMax = addMax;
            bool foundAdd = false, foundAll = false;

            int vertLimit = Math.Min(frame.Positions.Length, frame.Colours.Length);
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices == 0 || d.First < 0) continue;
                if (!string.Equals(idOf(i), targetId, StringComparison.Ordinal)) continue;
                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);

                int idxEnd = d.IndexFirst >= 0 ? Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length) : 0;
                if (!d.LineList && d.IndexCount >= 3 && d.IndexFirst >= 0 && idxEnd >= d.IndexFirst + 3)
                {
                    for (int k = d.IndexFirst; k + 2 < idxEnd; k += 3)
                    {
                        int i0 = frame.Indices[k], i1 = frame.Indices[k + 1], i2 = frame.Indices[k + 2];
                        if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                        if ((uint)i0 >= (uint)d.Vertices || (uint)i1 >= (uint)d.Vertices || (uint)i2 >= (uint)d.Vertices) continue;
                        int v0 = d.First + i0, v1 = d.First + i1, v2 = d.First + i2;
                        if ((uint)v0 >= (uint)vertLimit || (uint)v1 >= (uint)vertLimit || (uint)v2 >= (uint)vertLimit) continue;
                        var p0 = frame.Positions[v0]; var p1 = frame.Positions[v1]; var p2 = frame.Positions[v2];
                        if (!EffectDrawView.ValidPoint(p0) || !EffectDrawView.ValidPoint(p1) || !EffectDrawView.ValidPoint(p2)) continue;
                        if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                        if (EffectDrawView.Unset(frame.Colours[v0]) || EffectDrawView.Unset(frame.Colours[v1]) || EffectDrawView.Unset(frame.Colours[v2])) continue;
                        AccumulateBounds(p0, additive, ref allMin, ref allMax, ref addMin, ref addMax, ref foundAll, ref foundAdd);
                        AccumulateBounds(p1, additive, ref allMin, ref allMax, ref addMin, ref addMax, ref foundAll, ref foundAdd);
                        AccumulateBounds(p2, additive, ref allMin, ref allMax, ref addMin, ref addMax, ref foundAll, ref foundAdd);
                    }
                }
                else
                {
                    int end = Math.Min(d.First + d.Vertices, vertLimit);
                    for (int v = d.First; v < end; v++)
                    {
                        var p = frame.Positions[v];
                        if (!EffectDrawView.ValidPoint(p) || EffectDrawView.Unset(frame.Colours[v])) continue;
                        AccumulateBounds(p, additive, ref allMin, ref allMax, ref addMin, ref addMax, ref foundAll, ref foundAdd);
                    }
                }
            }

            if (!foundAll) return false;
            Vector3 min = foundAdd ? addMin : allMin;
            Vector3 max = foundAdd ? addMax : allMax;
            float spanX = max.x - min.x;
            float spanY = max.y - min.y;
            float spanZ = max.z - min.z;
            float radius = Mathf.Clamp(Mathf.Max(spanX, spanZ) * 0.32f, 1.9f, 3.1f);
            float height = Mathf.Clamp(spanY * 0.50f, 4.2f, 6.8f);
            observation = FireObservation.FromBounds(min, max, 0.08f, radius, height);
            return true;
        }

        /// <summary>
        /// Lane B122: measures a catalogued fire's size and vertical base offset from its own Classic draws
        /// (<paramref name="targetId"/>, plus optional <paramref name="mirroredId"/> for mirrored dual-half emitters
        /// such as <c>guad03 fp3/fp4</c>). Prefers multi-quad flame particle draws over single-quad glow/lens-flare
        /// billboards (excluding dark smoke, camera-projected flares, oversized halos, and relative wide halos),
        /// trims outlier downwind sparks by median core distance, and computes a camera-yaw-invariant horizontal
        /// diameter. Zero allocations.
        /// </summary>
        internal static bool MeasureCataloguedFire(EffectDrawView.Frame frame, Func<int, string?> idOf,
            string targetId, Vector3 entryPos, out FireMeasuredSize measured, string? mirroredId = null)
        {
            measured = default;
            int vertLimit = Math.Min(frame.Positions.Length, frame.Colours.Length);
            int drawCount = 0;

            float minSingleAddHoriz = float.MaxValue;
            float minSingleAnyHoriz = float.MaxValue;

            for (int i = 0; i < frame.Draws.Count && drawCount < MaxMeasureDraws; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices == 0 || d.First < 0) continue;
                string? id = idOf(i);
                if (!string.Equals(id, targetId, StringComparison.Ordinal)
                    && (mirroredId == null || !string.Equals(id, mirroredId, StringComparison.Ordinal)))
                    continue;

                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);

                Vector3 dMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 dMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                float rSum = 0f, gSum = 0f, bSum = 0f, aSum = 0f;
                int valid = 0;

                int idxEnd = d.IndexFirst >= 0 ? Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length) : 0;
                if (!d.LineList && d.IndexCount >= 3 && d.IndexFirst >= 0 && idxEnd >= d.IndexFirst + 3)
                {
                    for (int k = d.IndexFirst; k + 2 < idxEnd; k += 3)
                    {
                        int i0 = frame.Indices[k], i1 = frame.Indices[k + 1], i2 = frame.Indices[k + 2];
                        if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                        if ((uint)i0 >= (uint)d.Vertices || (uint)i1 >= (uint)d.Vertices || (uint)i2 >= (uint)d.Vertices) continue;
                        int v0 = d.First + i0, v1 = d.First + i1, v2 = d.First + i2;
                        if ((uint)v0 >= (uint)vertLimit || (uint)v1 >= (uint)vertLimit || (uint)v2 >= (uint)vertLimit) continue;
                        var p0 = frame.Positions[v0]; var p1 = frame.Positions[v1]; var p2 = frame.Positions[v2];
                        if (!ValidMeasurePoint(p0) || !ValidMeasurePoint(p1) || !ValidMeasurePoint(p2)) continue;
                        if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                        var c0 = frame.Colours[v0]; var c1 = frame.Colours[v1]; var c2 = frame.Colours[v2];
                        if (EffectDrawView.Unset(c0) || EffectDrawView.Unset(c1) || EffectDrawView.Unset(c2)) continue;
                        AccumulateDrawVertex(p0, c0, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                        AccumulateDrawVertex(p1, c1, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                        AccumulateDrawVertex(p2, c2, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                    }
                }
                else
                {
                    int end = Math.Min(d.First + d.Vertices, vertLimit);
                    for (int v = d.First; v < end; v++)
                    {
                        var p = frame.Positions[v];
                        var c = frame.Colours[v];
                        if (!ValidMeasurePoint(p) || EffectDrawView.Unset(c)) continue;
                        AccumulateDrawVertex(p, c, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                    }
                }
                if (valid < 3) continue;

                float r = rSum / valid, g = gSum / valid, b = bSum / valid, a = aSum / valid;
                float spanX = dMax.x - dMin.x;
                float spanY = dMax.y - dMin.y;
                float spanZ = dMax.z - dMin.z;
                float dHoriz = Mathf.Sqrt(spanX * spanX + spanZ * spanZ);
                float dcx = (dMin.x + dMax.x) * 0.5f;
                float dcz = (dMin.z + dMax.z) * 0.5f;
                float offX = dcx - entryPos.x;
                float offZ = dcz - entryPos.z;
                float offXZ = Mathf.Sqrt(offX * offX + offZ * offZ);

                bool visible = a >= MeasureMinAlpha;
                bool warm = r >= MeasureWarmMinR && r > b * MeasureWarmRedOverBlue && g <= r * MeasureWarmMaxGreenOverRed;
                bool multiQuad = d.Vertices > 4;
                bool halo = (!multiQuad && dHoriz > MaxFlameHoriz && spanY < dHoriz * MeasureOversizedHaloMaxAspect)
                    || (dHoriz > MeasureFlatRingMinHoriz && spanY < dHoriz * MeasureFlatRingMaxAspect);
                bool displacedSingle = !multiQuad && offXZ > Mathf.Max(MeasureDisplacedMinDist, dHoriz * MeasureDisplacedHorizRatio);

                MeasureDraws[drawCount++] = new FireDrawStat
                {
                    DrawIndex = i,
                    Additive = additive,
                    Warm = warm,
                    Visible = visible,
                    MultiQuad = multiQuad,
                    OversizedHalo = halo,
                    DisplacedSingle = displacedSingle,
                    RelativeHalo = false,
                    DHoriz = dHoriz,
                    SpanY = spanY,
                };

                if (!multiQuad && visible && !halo && !displacedSingle && dHoriz > MeasureRelativeHaloMinHoriz)
                {
                    if (dHoriz < minSingleAnyHoriz) minSingleAnyHoriz = dHoriz;
                    if (additive && dHoriz < minSingleAddHoriz) minSingleAddHoriz = dHoriz;
                }
            }
            if (drawCount == 0) return false;

            float singleRefHoriz = minSingleAddHoriz < float.MaxValue ? minSingleAddHoriz : minSingleAnyHoriz;
            bool anyT1 = false; // multi-quad + additive + visible + warm + !halo
            bool anyT2 = false; // multi-quad + visible + warm + !halo (e.g. alpha-blended multi-quad candles)
            bool anyT3 = false; // multi-quad + additive + visible + !halo (neutral-tinted flame textures)
            bool anyT4 = false; // single-quad + additive + visible + warm + !halo + !displaced + !relativeHalo
            bool anyT5 = false; // single-quad + additive + visible + !halo + !displaced + !relativeHalo
            bool anyT6 = false; // additive + !displaced

            for (int di = 0; di < drawCount; di++)
            {
                var st = MeasureDraws[di];
                if (!st.MultiQuad && singleRefHoriz < float.MaxValue
                    && st.DHoriz > singleRefHoriz * MeasureRelativeHaloRatio && st.SpanY < st.DHoriz * MeasureRelativeHaloMaxAspect)
                {
                    st.RelativeHalo = true;
                    MeasureDraws[di] = st;
                }

                if (st.MultiQuad && st.Visible && !st.OversizedHalo)
                {
                    if (st.Additive && st.Warm) anyT1 = true;
                    if (st.Warm) anyT2 = true;
                    if (st.Additive) anyT3 = true;
                }
                if (st.Additive && !st.DisplacedSingle)
                {
                    anyT6 = true;
                    if (st.Visible && !st.OversizedHalo && !st.RelativeHalo)
                    {
                        anyT5 = true;
                        if (st.Warm) anyT4 = true;
                    }
                }
            }

            int tier = anyT1 ? 1 : (anyT2 ? 2 : (anyT3 ? 3 : (anyT4 ? 4 : (anyT5 ? 5 : (anyT6 ? 6 : 7)))));
            int triCount = 0;

            for (int di = 0; di < drawCount && triCount < MaxMeasureTris; di++)
            {
                var st = MeasureDraws[di];
                bool keep = tier switch
                {
                    1 => st.MultiQuad && st.Additive && st.Visible && st.Warm && !st.OversizedHalo,
                    2 => st.MultiQuad && st.Visible && st.Warm && !st.OversizedHalo,
                    3 => st.MultiQuad && st.Additive && st.Visible && !st.OversizedHalo,
                    4 => st.Additive && st.Visible && st.Warm && !st.OversizedHalo && !st.DisplacedSingle && !st.RelativeHalo,
                    5 => st.Additive && st.Visible && !st.OversizedHalo && !st.DisplacedSingle && !st.RelativeHalo,
                    6 => st.Additive && !st.DisplacedSingle,
                    _ => true,
                };
                if (!keep) continue;

                var d = frame.Draws[st.DrawIndex];
                int idxEnd = d.IndexFirst >= 0 ? Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length) : 0;
                if (!d.LineList && d.IndexCount >= 3 && d.IndexFirst >= 0 && idxEnd >= d.IndexFirst + 3)
                {
                    for (int k = d.IndexFirst; k + 2 < idxEnd && triCount < MaxMeasureTris; k += 3)
                    {
                        int i0 = frame.Indices[k], i1 = frame.Indices[k + 1], i2 = frame.Indices[k + 2];
                        if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                        if ((uint)i0 >= (uint)d.Vertices || (uint)i1 >= (uint)d.Vertices || (uint)i2 >= (uint)d.Vertices) continue;
                        int v0 = d.First + i0, v1 = d.First + i1, v2 = d.First + i2;
                        if ((uint)v0 >= (uint)vertLimit || (uint)v1 >= (uint)vertLimit || (uint)v2 >= (uint)vertLimit) continue;
                        var p0 = frame.Positions[v0]; var p1 = frame.Positions[v1]; var p2 = frame.Positions[v2];
                        if (!ValidMeasurePoint(p0) || !ValidMeasurePoint(p1) || !ValidMeasurePoint(p2)) continue;
                        if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                        if (EffectDrawView.Unset(frame.Colours[v0]) || EffectDrawView.Unset(frame.Colours[v1]) || EffectDrawView.Unset(frame.Colours[v2])) continue;
                        MeasureP0[triCount] = p0;
                        MeasureP1[triCount] = p1;
                        MeasureP2[triCount] = p2;
                        MeasureCx[triCount] = (p0.x + p1.x + p2.x) * (1f / 3f);
                        MeasureCy[triCount] = (p0.y + p1.y + p2.y) * (1f / 3f);
                        MeasureCz[triCount] = (p0.z + p1.z + p2.z) * (1f / 3f);
                        triCount++;
                    }
                }
                else if (!d.LineList && d.Vertices >= 3)
                {
                    int end = Math.Min(d.First + d.Vertices, vertLimit);
                    for (int v = d.First; v + 2 < end && triCount < MaxMeasureTris; v += 3)
                    {
                        var p0 = frame.Positions[v]; var p1 = frame.Positions[v + 1]; var p2 = frame.Positions[v + 2];
                        if (!ValidMeasurePoint(p0) || !ValidMeasurePoint(p1) || !ValidMeasurePoint(p2)) continue;
                        if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                        if (EffectDrawView.Unset(frame.Colours[v]) || EffectDrawView.Unset(frame.Colours[v + 1]) || EffectDrawView.Unset(frame.Colours[v + 2])) continue;
                        MeasureP0[triCount] = p0;
                        MeasureP1[triCount] = p1;
                        MeasureP2[triCount] = p2;
                        MeasureCx[triCount] = (p0.x + p1.x + p2.x) * (1f / 3f);
                        MeasureCy[triCount] = (p0.y + p1.y + p2.y) * (1f / 3f);
                        MeasureCz[triCount] = (p0.z + p1.z + p2.z) * (1f / 3f);
                        triCount++;
                    }
                }
            }
            if (triCount == 0) return false;

            // Trim downwind outlier sparks/puffs using median horizontal & vertical core distance (for multi-quad plumes).
            float coreLimitSq = float.MaxValue;
            float coreLimitY = float.MaxValue;
            float medX = 0f, medY = 0f, medZ = 0f;
            if (triCount > 4)
            {
                Array.Copy(MeasureCx, MeasureSort, triCount);
                medX = MedianInPlace(MeasureSort, triCount);
                Array.Copy(MeasureCy, MeasureSort, triCount);
                medY = MedianInPlace(MeasureSort, triCount);
                Array.Copy(MeasureCz, MeasureSort, triCount);
                medZ = MedianInPlace(MeasureSort, triCount);
                for (int t = 0; t < triCount; t++)
                {
                    float dx = MeasureCx[t] - medX;
                    float dz = MeasureCz[t] - medZ;
                    MeasureSort[t] = Mathf.Sqrt(dx * dx + dz * dz);
                }
                float medDist = MedianInPlace(MeasureSort, triCount);
                float coreLimit = Mathf.Max(MeasureCoreMinXZ, medDist * MeasureCoreMedRatioXZ);
                coreLimitSq = coreLimit * coreLimit;

                for (int t = 0; t < triCount; t++)
                    MeasureSort[t] = Mathf.Abs(MeasureCy[t] - medY);
                float medAbsY = MedianInPlace(MeasureSort, triCount);
                coreLimitY = Mathf.Max(MeasureCoreMinY, medAbsY * MeasureCoreMedRatioY);
            }

            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            int keptTris = 0;
            for (int t = 0; t < triCount; t++)
            {
                if (triCount > 4)
                {
                    float dx = MeasureCx[t] - medX;
                    float dz = MeasureCz[t] - medZ;
                    if (dx * dx + dz * dz > coreLimitSq || Mathf.Abs(MeasureCy[t] - medY) > coreLimitY) continue;
                }
                min = Vector3.Min(min, Vector3.Min(MeasureP0[t], Vector3.Min(MeasureP1[t], MeasureP2[t])));
                max = Vector3.Max(max, Vector3.Max(MeasureP0[t], Vector3.Max(MeasureP1[t], MeasureP2[t])));
                keptTris++;
            }
            if (keptTris == 0) return false;

            float cx = (min.x + max.x) * 0.5f;
            float cz = (min.z + max.z) * 0.5f;
            float maxRSq = 0f;
            for (int t = 0; t < triCount; t++)
            {
                if (triCount > 4)
                {
                    float dx = MeasureCx[t] - medX;
                    float dz = MeasureCz[t] - medZ;
                    if (dx * dx + dz * dz > coreLimitSq || Mathf.Abs(MeasureCy[t] - medY) > coreLimitY) continue;
                }
                UpdateMaxRadiusSq(MeasureP0[t], cx, cz, ref maxRSq);
                UpdateMaxRadiusSq(MeasureP1[t], cx, cz, ref maxRSq);
                UpdateMaxRadiusSq(MeasureP2[t], cx, cz, ref maxRSq);
            }

            float horiz = 2f * Mathf.Sqrt(maxRSq);
            float spanYVal = max.y - min.y;
            if (horiz < MeasureMinValidSpan && spanYVal < MeasureMinValidSpan) return false;
            // Reject room-wide flat rings/floors so BuildSource keeps archetype fallback.
            if (horiz > MeasureFlatRingMinHoriz && spanYVal < horiz * MeasureFlatRingMaxAspect) return false;
            // Degenerate flat or needle draw fallback: keep reasonable aspect if one axis collapsed.
            if (horiz < MeasureCollapsedAxis) horiz = spanYVal * MeasureFallbackWidthRatio;
            if (spanYVal < MeasureCollapsedAxis) spanYVal = horiz * MeasureFallbackHeightRatio;

            measured = new FireMeasuredSize
            {
                Radius = horiz * MeasuredRadiusFactor,
                Height = spanYVal * MeasuredHeightFactor,
                OffsetY = (min.y + spanYVal * MeasuredBaseFraction) - entryPos.y,
                RawHoriz = horiz,
                RawSpanY = spanYVal,
                RawMinY = min.y,
            };
            return true;
        }

        private static bool ValidMeasurePoint(in Vector3 p) =>
            EffectDrawView.ValidPoint(p)
            && Mathf.Abs(p.x) <= 1e5f && Mathf.Abs(p.y) <= 1e5f && Mathf.Abs(p.z) <= 1e5f;

        private static void UpdateMaxRadiusSq(in Vector3 p, float cx, float cz, ref float maxRSq)
        {
            float dx = p.x - cx;
            float dz = p.z - cz;
            float r2 = dx * dx + dz * dz;
            if (r2 > maxRSq) maxRSq = r2;
        }

        internal static float MedianInPlace(float[] buf, int count)
        {
            if (count <= 0) return 0f;
            Array.Sort(buf, 0, count);
            int mid = count >> 1;
            return (count & 1) != 0 ? buf[mid] : (buf[mid - 1] + buf[mid]) * 0.5f;
        }

        private static void AccumulateBounds(in Vector3 p, bool additive,
            ref Vector3 allMin, ref Vector3 allMax, ref Vector3 addMin, ref Vector3 addMax,
            ref bool foundAll, ref bool foundAdd)
        {
            allMin = Vector3.Min(allMin, p);
            allMax = Vector3.Max(allMax, p);
            foundAll = true;
            if (additive)
            {
                addMin = Vector3.Min(addMin, p);
                addMax = Vector3.Max(addMax, p);
                foundAdd = true;
            }
        }

        /// <summary>
        /// Scans <paramref name="frame"/> for big warm additive flame cards (braziers, torches) in the current room.
        /// Explicitly skips <see cref="AlwaysAtOne"/> entries (temple candles), already-registered replacements
        /// (except the fire's own hidden cards, <paramref name="ownCard"/>: lane B65), non-field-program draws, and
        /// cool/oversized/tiny effects. <paramref name="ids"/> gets each kept fire's effect id, and
        /// <paramref name="observations"/> gets each fire's raw capture bounds, in the same order.
        /// Allocates zero bytes.
        /// </summary>
        internal static void DetectExtraFires(EffectDrawView.Frame frame, Func<int, string?> idOf, List<FireSource> output,
            List<string>? ids = null, Func<string, bool>? ownCard = null, List<FireObservation>? observations = null)
        {
            output.Clear();
            ids?.Clear();
            observations?.Clear();
            int bucketCount = 0;

            int vertLimit = Math.Min(frame.Positions.Length, frame.Colours.Length);
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass != EffectDrawView.PassMain || d.LineList || d.Vertices < 4 || d.IndexCount < 6 || d.First < 0 || d.IndexFirst < 0) continue;
                string? id = idOf(i);
                if (id == null || id.IndexOf("-fp", StringComparison.Ordinal) < 0) continue;
                if (AlwaysAtOne.Effect(id)) continue;
                bool isOwn = ownCard != null && ownCard(id);
                if (EffectReplacements.IsRegistered(id) && !isOwn) continue;

                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);
                if (!additive) continue;

                Vector3 dMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 dMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                float rSum = 0f, gSum = 0f, bSum = 0f, aSum = 0f;
                int valid = 0;
                int idxEnd = Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length);
                for (int k = d.IndexFirst; k + 2 < idxEnd; k += 3)
                {
                    int i0 = frame.Indices[k], i1 = frame.Indices[k + 1], i2 = frame.Indices[k + 2];
                    if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                    if ((uint)i0 >= (uint)d.Vertices || (uint)i1 >= (uint)d.Vertices || (uint)i2 >= (uint)d.Vertices) continue;
                    int v0 = d.First + i0, v1 = d.First + i1, v2 = d.First + i2;
                    if ((uint)v0 >= (uint)vertLimit || (uint)v1 >= (uint)vertLimit || (uint)v2 >= (uint)vertLimit) continue;
                    var p0 = frame.Positions[v0]; var p1 = frame.Positions[v1]; var p2 = frame.Positions[v2];
                    if (!EffectDrawView.ValidPoint(p0) || !EffectDrawView.ValidPoint(p1) || !EffectDrawView.ValidPoint(p2)) continue;
                    if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                    var c0 = frame.Colours[v0]; var c1 = frame.Colours[v1]; var c2 = frame.Colours[v2];
                    if (EffectDrawView.Unset(c0) || EffectDrawView.Unset(c1) || EffectDrawView.Unset(c2)) continue;
                    AccumulateDrawVertex(p0, c0, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                    AccumulateDrawVertex(p1, c1, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                    AccumulateDrawVertex(p2, c2, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref aSum, ref valid);
                }
                if (valid < 3) continue;

                int bIdx = -1;
                for (int k = 0; k < bucketCount; k++)
                {
                    if (string.Equals(Buckets[k].Id, id, StringComparison.Ordinal))
                    {
                        bIdx = k;
                        break;
                    }
                }
                if (bIdx < 0)
                {
                    if (bucketCount >= BucketCapacity) continue;
                    bIdx = bucketCount++;
                    Buckets[bIdx] = new Bucket { Id = id, Own = isOwn };
                }

                // Lane B110: accumulate additive vertex colour across ALL draws of this field program so a
                // predominantly green or neutral effect (e.g. green wall sconces or white spark bursts) never flickers
                // into Remastered orange fire when one draw briefly shifts warmer.
                var bk = Buckets[bIdx];
                bk.AllR += rSum;
                bk.AllG += gSum;
                bk.AllB += bSum;
                bk.AllA += aSum;
                bk.AllVerts += valid;
                bk.Own |= isOwn;

                bool legacy = LegacyDetection;
                float r = rSum / valid, g = gSum / valid, b = bSum / valid, a = aSum / valid;
                // Must be distinctly warm fire-coloured (orange/amber/gold) and visible, not white/blue/green/violet or
                // near-invisible heat-shimmer puffs.
                if ((!legacy && a < MinFlameAlpha) || r < 0.28f || r <= b * 1.65f || g < b * 1.05f || g > r * 1.05f)
                {
                    Buckets[bIdx] = bk;
                    continue;
                }

                float spanX = dMax.x - dMin.x;
                float spanY = dMax.y - dMin.y;
                float spanZ = dMax.z - dMin.z;
                float horiz = Mathf.Max(spanX, spanZ);
                // Big flame cards / braziers: exclude tiny sparks and huge room/sky glows.
                // Already-accepted own cards keep tracking through steep camera tilts and tall plume peaks.
                float minSpanY = isOwn ? 1.5f : 3.5f;
                float minHoriz = isOwn ? 1.5f : 2.2f;
                float maxSpanY = legacy ? 32f : (isOwn ? 140f : MaxFlameSpanY);
                float maxHoriz = legacy ? 28f : MaxFlameHoriz;
                if (spanY < minSpanY || spanY > maxSpanY || horiz < minHoriz || horiz > maxHoriz)
                {
                    Buckets[bIdx] = bk;
                    continue;
                }

                float drawAspect = horiz > 1e-4f ? spanY / horiz : 0f;
                if (bk.WarmDraws == 0)
                {
                    bk.Min = dMin;
                    bk.Max = dMax;
                    bk.MaxWarmDrawAspect = drawAspect;
                }
                else
                {
                    bk.Min = Vector3.Min(bk.Min, dMin);
                    bk.Max = Vector3.Max(bk.Max, dMax);
                    if (drawAspect > bk.MaxWarmDrawAspect) bk.MaxWarmDrawAspect = drawAspect;
                }
                bk.WarmDraws++;
                bk.WarmVerts += valid;
                Buckets[bIdx] = bk;
            }

            // Stable insertion sort on bucket indices: already-owned fires first (so a room past MaxDetected never
            // churns locked anchors when draw order shifts), then richest warm geometry first (WarmVerts descending)
            // so primary multi-quad braziers always beat co-located single-quad glow helpers or spark bursts while
            // equal-sized fires preserve exact capture order.
            bool legacyEmit = LegacyDetection;
            int cap = legacyEmit ? 16 : MaxDetected;
            for (int k = 0; k < bucketCount; k++) Order[k] = k;
            for (int i = 1; i < bucketCount; i++)
            {
                int idx = Order[i];
                var cur = Buckets[idx];
                int j = i - 1;
                while (j >= 0 && BucketPrecedes(in cur, in Buckets[Order[j]], legacyEmit))
                {
                    Order[j + 1] = Order[j];
                    j--;
                }
                Order[j + 1] = idx;
            }

            int emitted = 0;
            for (int o = 0; o < bucketCount && output.Count < cap; o++)
            {
                var bk = Buckets[Order[o]];
                if (bk.WarmDraws == 0 || bk.AllVerts <= 0) continue;

                // Bucket-wide colour hue & opacity check: reject predominantly green/cyan/neutral effects or faint
                // 2–4% opacity heat-shimmer bursts even if one sub-draw momentarily dipped into the warm window.
                if (!legacyEmit)
                {
                    float allR = bk.AllR / bk.AllVerts;
                    float allG = bk.AllG / bk.AllVerts;
                    float allB = bk.AllB / bk.AllVerts;
                    float allA = bk.AllA / bk.AllVerts;
                    if (allA < MinFlameAlpha || allG > allR * 1.05f || allR <= allB * 1.30f) continue;
                }

                float spanX = bk.Max.x - bk.Min.x;
                float spanY = bk.Max.y - bk.Min.y;
                float spanZ = bk.Max.z - bk.Min.z;
                float horiz = Mathf.Max(spanX, spanZ);
                // Reject wide scattered particle fields spanning across a whole room.
                float maxBucketSpanY = legacyEmit ? 34f : (bk.Own ? 140f : MaxFlameSpanY);
                float maxBucketHoriz = legacyEmit ? 30f : MaxFlameHoriz;
                if (horiz > maxBucketHoriz || spanY > maxBucketSpanY) continue;

                // A flame stands taller than it is wide; a lamp's round glow card is square (slik04: 1.04) and a flat
                // fire pit is wide (klyt03-fp16: 0.33). Multi-draw braziers whose tight core flame is tall (>= 1.15)
                // but whose surrounding particle plume widens the merged AABB to ~0.9-1.1 still count when combined
                // aspect >= 0.85. Once accepted, keep an active fire through steep camera pitches or brief cycles.
                bool tallEnough = spanY >= horiz * MinFlameAspect
                    || (!legacyEmit && bk.WarmDraws >= 2 && bk.MaxWarmDrawAspect >= MinFlameAspect && spanY >= horiz * MinMultiDrawFlameAspect);
                if (!bk.Own && !tallEnough) continue;

                // Spatial deduplication (lane B110): skip co-located helper effects (e.g. separate glow/ember-ring
                // field programs sitting on the same brazier, or intermittent spark bursts cycling over braziers).
                float cx = (bk.Min.x + bk.Max.x) * 0.5f;
                float cz = (bk.Min.z + bk.Max.z) * 0.5f;
                if (!legacyEmit)
                {
                    bool duplicate = false;
                    for (int e = 0; e < emitted; e++)
                    {
                        float xzThresh = Mathf.Clamp(EmittedHoriz[e] * 0.65f, 6.0f, 14.0f);
                        float dx = cx - EmittedCx[e];
                        float dz = cz - EmittedCz[e];
                        if (dx * dx + dz * dz <= xzThresh * xzThresh
                            && bk.Min.y <= EmittedMaxY[e] + 4.0f
                            && bk.Max.y >= EmittedMinY[e] - 4.0f)
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (duplicate) continue;
                }

                EmittedCx[emitted] = cx;
                EmittedCz[emitted] = cz;
                EmittedMinY[emitted] = bk.Min.y;
                EmittedMaxY[emitted] = bk.Max.y;
                EmittedHoriz[emitted] = horiz;
                emitted++;

                float radius = legacyEmit ? Mathf.Clamp(horiz * 0.50f, 2.0f, 8.0f) : Mathf.Clamp(horiz * 0.42f, 2.0f, 16.0f);
                float height = legacyEmit ? Mathf.Clamp(spanY, 4.0f, 18.0f) : Mathf.Clamp(spanY, 4.0f, 72.0f);
                var obs = FireObservation.FromBounds(bk.Min, bk.Max, 0.12f, radius, height);
                output.Add(new FireSource
                {
                    Base = obs.Base,
                    Radius = radius,
                    Height = height,
                    LightRadius = LightRadiusFor(radius),
                    // lane B65: the pass stops short, as the campfire's does (the cube covered the screen near a brazier)
                    LightReach = LightReachFor(radius),
                    Intensity = 0.65f,
                    LightPower = 0.45f,
                    Seed = HashId(bk.Id)
                });
                ids?.Add(bk.Id);
                observations?.Add(obs);
            }
            // the buckets hold strings the capture owns: let them go
            for (int k = 0; k < bucketCount; k++) Buckets[k].Id = null!;
        }

        private static bool BucketPrecedes(in Bucket a, in Bucket b, bool legacy)
        {
            if (a.Own != b.Own) return a.Own;
            if (legacy) return false;
            return a.WarmVerts > b.WarmVerts;
        }

        private static void AccumulateDrawVertex(in Vector3 p, in Color c,
            ref Vector3 dMin, ref Vector3 dMax,
            ref float rSum, ref float gSum, ref float bSum, ref float aSum, ref int valid)
        {
            if (p.x < dMin.x) dMin.x = p.x;
            if (p.y < dMin.y) dMin.y = p.y;
            if (p.z < dMin.z) dMin.z = p.z;
            if (p.x > dMax.x) dMax.x = p.x;
            if (p.y > dMax.y) dMax.y = p.y;
            if (p.z > dMax.z) dMax.z = p.z;
            rSum += c.r;
            gSum += c.g;
            bSum += c.b;
            aSum += c.a;
            valid++;
        }

        internal static float LightRadiusFor(float radius) => Mathf.Clamp(radius * 7.5f, 22f, 56f);

        internal static float LightReachFor(float radius) => Mathf.Min(LightRadiusFor(radius), FireReplacement.DetectedLightReachMax);

        internal static uint HashId(string id)
        {
            uint h = 2166136261u;
            for (int i = 0; i < id.Length; i++) h = unchecked((h ^ id[i]) * 16777619u);
            return h == 0 ? 1u : h;
        }
    }
}
