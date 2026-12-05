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
        public float Intensity;
        public float LightPower;
        public uint Seed;
    }

    internal static class FireDetector
    {
        internal const int MaxDetected = 10;

        private struct Bucket
        {
            public string Id;
            public Vector3 Min;
            public Vector3 Max;
            public int Draws;
        }

        private static readonly Bucket[] Buckets = new Bucket[MaxDetected];

        /// <summary>
        /// Computes exact bounds of a single effect id (e.g. <c>znkd06-fp0</c>) from the capture so the campfire
        /// sits directly on the game's fire pit logs at the right width and height.
        /// </summary>
        internal static bool MeasureEffect(EffectDrawView.Frame frame, Func<int, string?> idOf, string targetId, out Vector3 basePos, out float radius, out float height)
        {
            basePos = default;
            radius = 5.5f;
            height = 14f;
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            bool found = false;

            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices == 0) continue;
                if (!string.Equals(idOf(i), targetId, StringComparison.Ordinal)) continue;
                int end = Math.Min(d.First + d.Vertices, frame.Positions.Length);
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    if (!EffectDrawView.ValidPoint(p)) continue;
                    if (p.x < min.x) min.x = p.x;
                    if (p.y < min.y) min.y = p.y;
                    if (p.z < min.z) min.z = p.z;
                    if (p.x > max.x) max.x = p.x;
                    if (p.y > max.y) max.y = p.y;
                    if (p.z > max.z) max.z = p.z;
                    found = true;
                }
            }

            if (!found) return false;
            float spanX = max.x - min.x;
            float spanY = max.y - min.y;
            float spanZ = max.z - min.z;
            height = Mathf.Clamp(spanY, 7f, 22f);
            radius = Mathf.Clamp(Mathf.Max(spanX, spanZ) * 0.55f, 3.2f, 9.5f);
            basePos = new Vector3((min.x + max.x) * 0.5f, min.y + spanY * 0.14f, (min.z + max.z) * 0.5f);
            return true;
        }

        /// <summary>
        /// Scans <paramref name="frame"/> for big warm additive flame cards (braziers, torches) in the current room.
        /// Explicitly skips <see cref="AlwaysAtOne"/> entries (temple candles), already-registered replacements,
        /// non-field-program draws, and cool/oversized/tiny effects. Allocates zero bytes.
        /// </summary>
        internal static void DetectExtraFires(EffectDrawView.Frame frame, Func<int, string?> idOf, List<FireSource> output)
        {
            output.Clear();
            int bucketCount = 0;

            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass != EffectDrawView.PassMain || d.LineList || d.Vertices < 4 || d.IndexCount < 6) continue;
                string? id = idOf(i);
                if (id == null || id.IndexOf("-fp", StringComparison.Ordinal) < 0) continue;
                if (AlwaysAtOne.Effect(id) || EffectReplacements.IsRegistered(id)) continue;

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
                    if (bucketCount >= MaxDetected) continue;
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

            for (int k = 0; k < bucketCount; k++)
            {
                var bk = Buckets[k];
                float spanX = bk.Max.x - bk.Min.x;
                float spanY = bk.Max.y - bk.Min.y;
                float spanZ = bk.Max.z - bk.Min.z;
                float horiz = Mathf.Max(spanX, spanZ);
                // Reject wide scattered particle fields spanning across a whole room.
                if (horiz > 30f || spanY > 34f) continue;
                float radius = Mathf.Clamp(horiz * 0.50f, 2.0f, 8.0f);
                float height = Mathf.Clamp(spanY, 4.0f, 18.0f);
                output.Add(new FireSource
                {
                    Base = new Vector3((bk.Min.x + bk.Max.x) * 0.5f, bk.Min.y + spanY * 0.12f, (bk.Min.z + bk.Max.z) * 0.5f),
                    Radius = radius,
                    Height = height,
                    LightRadius = Mathf.Clamp(radius * 7.5f, 22f, 56f),
                    Intensity = 0.65f,
                    LightPower = 0.45f,
                    Seed = HashId(bk.Id)
                });
            }
        }

        internal static uint HashId(string id)
        {
            uint h = 2166136261u;
            for (int i = 0; i < id.Length; i++) h = unchecked((h ^ id[i]) * 16777619u);
            return h == 0 ? 1u : h;
        }
    }
}
