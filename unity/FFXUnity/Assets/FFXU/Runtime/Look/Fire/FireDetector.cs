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
        /// The most fires taken in one room (lane B65: Kilika temple, klyt05, has 12 brazier cards; at 10 the last two
        /// stayed the game's). A fire past it keeps the game's card: only a detected fire's card is hidden.
        /// </summary>
        internal const int MaxDetected = 12;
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
        }

        private static readonly Bucket[] Buckets = new Bucket[BucketCapacity];

        /// <summary>
        /// Computes bounds of a single effect id (e.g. <c>znkd06-fp0</c>) from the capture. Prefers additive
        /// flame draws (which sit directly on the logs) over alpha-blended rising smoke so the campfire is
        /// centered and scaled to the log bed rather than the wide smoke plume.
        /// </summary>
        internal static bool MeasureEffect(EffectDrawView.Frame frame, Func<int, string?> idOf, string targetId, out Vector3 basePos, out float radius, out float height)
        {
            basePos = default;
            radius = 2.6f;
            height = 6.2f;
            Vector3 addMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 addMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            Vector3 allMin = addMin;
            Vector3 allMax = addMax;
            bool foundAdd = false, foundAll = false;

            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices == 0) continue;
                if (!string.Equals(idOf(i), targetId, StringComparison.Ordinal)) continue;
                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);

                int end = Math.Min(d.First + d.Vertices, frame.Positions.Length);
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    if (!EffectDrawView.ValidPoint(p)) continue;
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
            }

            if (!foundAll) return false;
            Vector3 min = foundAdd ? addMin : allMin;
            Vector3 max = foundAdd ? addMax : allMax;
            float spanX = max.x - min.x;
            float spanY = max.y - min.y;
            float spanZ = max.z - min.z;
            radius = Mathf.Clamp(Mathf.Max(spanX, spanZ) * 0.32f, 1.9f, 3.1f);
            height = Mathf.Clamp(spanY * 0.50f, 4.2f, 6.8f);
            basePos = new Vector3((min.x + max.x) * 0.5f, min.y + spanY * 0.08f, (min.z + max.z) * 0.5f);
            return true;
        }

        /// <summary>
        /// Scans <paramref name="frame"/> for big warm additive flame cards (braziers, torches) in the current room.
        /// Explicitly skips <see cref="AlwaysAtOne"/> entries (temple candles), already-registered replacements
        /// (except the fire's own hidden cards, <paramref name="ownCard"/>: lane B65), non-field-program draws, and
        /// cool/oversized/tiny effects. <paramref name="ids"/> gets each kept fire's effect id, in the same order.
        /// Allocates zero bytes.
        /// </summary>
        internal static void DetectExtraFires(EffectDrawView.Frame frame, Func<int, string?> idOf, List<FireSource> output,
            List<string>? ids = null, Func<string, bool>? ownCard = null)
        {
            output.Clear();
            ids?.Clear();
            int bucketCount = 0;

            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass != EffectDrawView.PassMain || d.LineList || d.Vertices < 4 || d.IndexCount < 6) continue;
                string? id = idOf(i);
                if (id == null || id.IndexOf("-fp", StringComparison.Ordinal) < 0) continue;
                if (AlwaysAtOne.Effect(id)) continue;
                if (EffectReplacements.IsRegistered(id) && (ownCard == null || !ownCard(id))) continue;

                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool additive = (d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add);
                if (!additive) continue;

                int end = Math.Min(d.First + d.Vertices, frame.Positions.Length);
                Vector3 dMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 dMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                float rSum = 0f, gSum = 0f, bSum = 0f;
                int valid = 0;
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    if (!EffectDrawView.ValidPoint(p)) continue;
                    var c = frame.Colours[v];
                    if (EffectDrawView.Unset(c)) continue;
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
                if (valid < 3) continue;

                float r = rSum / valid, g = gSum / valid, b = bSum / valid;
                // Must be distinctly warm fire-coloured (orange/amber/gold), not white/blue/green/violet.
                if (r < 0.28f || r <= b * 1.65f || g < b * 1.05f || g > r * 1.05f) continue;

                float spanX = dMax.x - dMin.x;
                float spanY = dMax.y - dMin.y;
                float spanZ = dMax.z - dMin.z;
                float horiz = Mathf.Max(spanX, spanZ);
                // Big flame cards / braziers: exclude tiny sparks (< 2.5u) and huge room/sky glows (> 32u).
                if (spanY < 3.5f || spanY > 32f || horiz < 2.2f || horiz > 28f) continue;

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
                    Buckets[bIdx] = new Bucket { Id = id, Min = dMin, Max = dMax, Draws = 1 };
                }
                else
                {
                    var bk = Buckets[bIdx];
                    bk.Min = Vector3.Min(bk.Min, dMin);
                    bk.Max = Vector3.Max(bk.Max, dMax);
                    bk.Draws++;
                    Buckets[bIdx] = bk;
                }
            }

            for (int k = 0; k < bucketCount && output.Count < MaxDetected; k++)
            {
                var bk = Buckets[k];
                float spanX = bk.Max.x - bk.Min.x;
                float spanY = bk.Max.y - bk.Min.y;
                float spanZ = bk.Max.z - bk.Min.z;
                float horiz = Mathf.Max(spanX, spanZ);
                // Reject wide scattered particle fields spanning across a whole room.
                if (horiz > 30f || spanY > 34f) continue;
                // A flame stands taller than it is wide; a lamp's round glow card is square. The S.S. Liki's deck
                // lamps (slik04, nine warm additive glows, height/width 1.04) were turned into fires; Kilika
                // temple's braziers (klyt05) measure 1.22 to 1.74.
                if (spanY < horiz * MinFlameAspect) continue;
                float radius = Mathf.Clamp(horiz * 0.50f, 2.0f, 8.0f);
                float height = Mathf.Clamp(spanY, 4.0f, 18.0f);
                output.Add(new FireSource
                {
                    Base = new Vector3((bk.Min.x + bk.Max.x) * 0.5f, bk.Min.y + spanY * 0.12f, (bk.Min.z + bk.Max.z) * 0.5f),
                    Radius = radius,
                    Height = height,
                    LightRadius = Mathf.Clamp(radius * 7.5f, 22f, 56f),
                    // lane B65: the pass stops short, as the campfire's does (the cube covered the screen near a brazier)
                    LightReach = Mathf.Min(Mathf.Clamp(radius * 7.5f, 22f, 56f), FireReplacement.DetectedLightReachMax),
                    Intensity = 0.65f,
                    LightPower = 0.45f,
                    Seed = HashId(bk.Id)
                });
                ids?.Add(bk.Id);
            }
            // the buckets hold strings the capture owns: let them go
            for (int k = 0; k < bucketCount; k++) Buckets[k].Id = null!;
        }

        internal static uint HashId(string id)
        {
            uint h = 2166136261u;
            for (int i = 0; i < id.Length; i++) h = unchecked((h ^ id[i]) * 16777619u);
            return h == 0 ? 1u : h;
        }
    }
}
