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

    internal static class FireDetector
    {
        /// <summary>
        /// The most fires taken in one room (lane B65: Kilika temple, klyt05, has 12 brazier cards; lane B97: Kilika
        /// dock, ptkl01, has 15 torch cards fp4..fp18 — at 12, three dropped in and out of the cap and churned hidden
        /// cards). A fire past it keeps the game's card: only a detected fire's card is hidden.
        /// </summary>
        internal const int MaxDetected = 16;
        // effects measured per capture before the shape filters (more than are kept, so a glow can't crowd out a fire)
        private const int BucketCapacity = 32;
        /// <summary>The least height over width (of the effect's draws together) taken as a flame, not a glow.</summary>
        internal const float MinFlameAspect = 1.15f;

        private struct Bucket
        {
            public string Id;
            public Vector3 Min;
            public Vector3 Max;
            public int Draws;
            public bool Own;
        }

        private static readonly Bucket[] Buckets = new Bucket[BucketCapacity];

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
                float rSum = 0f, gSum = 0f, bSum = 0f;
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
                    AccumulateDrawVertex(p0, c0, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref valid);
                    AccumulateDrawVertex(p1, c1, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref valid);
                    AccumulateDrawVertex(p2, c2, ref dMin, ref dMax, ref rSum, ref gSum, ref bSum, ref valid);
                }
                if (valid < 3) continue;

                float r = rSum / valid, g = gSum / valid, b = bSum / valid;
                // Must be distinctly warm fire-coloured (orange/amber/gold), not white/blue/green/violet.
                if (r < 0.28f || r <= b * 1.65f || g < b * 1.05f || g > r * 1.05f) continue;

                float spanX = dMax.x - dMin.x;
                float spanY = dMax.y - dMin.y;
                float spanZ = dMax.z - dMin.z;
                float horiz = Mathf.Max(spanX, spanZ);
                // Big flame cards / braziers: exclude tiny sparks and huge room/sky glows.
                // Already-accepted own cards keep tracking through steep camera tilts (shorter projected spanY).
                float minSpanY = isOwn ? 1.5f : 3.5f;
                float minHoriz = isOwn ? 1.5f : 2.2f;
                if (spanY < minSpanY || spanY > 32f || horiz < minHoriz || horiz > 28f) continue;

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
                    Buckets[bIdx] = new Bucket { Id = id, Min = dMin, Max = dMax, Draws = 1, Own = isOwn };
                }
                else
                {
                    var bk = Buckets[bIdx];
                    bk.Min = Vector3.Min(bk.Min, dMin);
                    bk.Max = Vector3.Max(bk.Max, dMax);
                    bk.Draws++;
                    bk.Own |= isOwn;
                    Buckets[bIdx] = bk;
                }
            }

            // Emit already-owned fires first so a room with > MaxDetected fires never churns locked anchors when
            // draw order shifts; remaining slots up to MaxDetected take unowned newcomers.
            for (int pass = 0; pass < 2 && output.Count < MaxDetected; pass++)
            {
                bool wantOwn = pass == 0;
                for (int k = 0; k < bucketCount && output.Count < MaxDetected; k++)
                {
                    var bk = Buckets[k];
                    if (bk.Own != wantOwn) continue;
                    float spanX = bk.Max.x - bk.Min.x;
                    float spanY = bk.Max.y - bk.Min.y;
                    float spanZ = bk.Max.z - bk.Min.z;
                    float horiz = Mathf.Max(spanX, spanZ);
                    // Reject wide scattered particle fields spanning across a whole room.
                    if (horiz > 30f || spanY > 34f) continue;
                    // A flame stands taller than it is wide; a lamp's round glow card is square. The S.S. Liki's deck
                    // lamps (slik04, nine warm additive glows, height/width 1.04) were turned into fires; Kilika
                    // temple's braziers (klyt05) measure 1.22 to 1.74. Once accepted, keep an active fire through steep
                    // camera pitches or brief particle-cycle dips so it never blinks off while its card stays hidden.
                    if (!bk.Own && spanY < horiz * MinFlameAspect) continue;
                    float radius = Mathf.Clamp(horiz * 0.50f, 2.0f, 8.0f);
                    float height = Mathf.Clamp(spanY, 4.0f, 18.0f);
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
            }
            // the buckets hold strings the capture owns: let them go
            for (int k = 0; k < bucketCount; k++) Buckets[k].Id = null!;
        }

        private static void AccumulateDrawVertex(in Vector3 p, in Color c,
            ref Vector3 dMin, ref Vector3 dMax,
            ref float rSum, ref float gSum, ref float bSum, ref int valid)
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
