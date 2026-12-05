// FFXU (lane R10, falling-water): which of the game's draws are falling water.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Lane R10: the rule that finds falling water. Two kinds, as the survey found them (README):
    /// <list type="bullet">
    /// <item><b>Effect strips</b>: map effects (field programs) that draw a fall's sheets, strips and splashes. They
    /// are listed by stable id (<c>level-fpN</c>, <c>EffectOwners.IdAt</c>), one row per map, in <see cref="Effects"/>.
    /// The game's own effect ids carry no meaning, so a fall is listed only once a picture shows it.</item>
    /// <item><b>Map surfaces</b>: a map material whose texture scrolls (the game's UV-animation or water shader)
    /// on faces that stand upright. Found by <see cref="IsFallSurface"/> from the material and the mesh: no list.</item>
    /// </list>
    /// Nothing here is the game's data: only ids and measures.
    /// </summary>
    public static class FallingWaterRules
    {
        /// <summary>What a listed effect draws.</summary>
        public enum Part
        {
            /// <summary>A sheet of falling water (the body of the fall).</summary>
            Sheet,
            /// <summary>A thin strip of falling water (a side stream, a trickle).</summary>
            Strip,
            /// <summary>Foam or spray where the water lands.</summary>
            Splash,
        }

        public readonly struct Entry
        {
            public readonly string Id;
            public readonly Part Part;
            public Entry(string id, Part part) { Id = id; Part = part; }
        }

        /// <summary>
        /// The game's falling-water effects, by stable id. Besaid's falls from the field (<c>bsil05</c>) and in the
        /// Valefor and Garuda battle (<c>bsil05_a</c>), as lane B43 measured them and this lane's pictures showed.
        /// Not <c>bsil05-fp17</c> (the frame buffer's ripple), <c>fp46</c> or <c>fp48</c> (not water).
        /// </summary>
        public static readonly Entry[] Effects =
        {
            // the field (bsil05): the main fall's sheets
            new Entry("bsil05-fp0", Part.Sheet), new Entry("bsil05-fp4", Part.Sheet), new Entry("bsil05-fp16", Part.Sheet),
            // its strips (one texture, 256x128)
            new Entry("bsil05-fp2", Part.Strip), new Entry("bsil05-fp7", Part.Strip), new Entry("bsil05-fp6", Part.Strip), new Entry("bsil05-fp8", Part.Strip), new Entry("bsil05-fp9", Part.Strip),
            new Entry("bsil05-fp10", Part.Strip), new Entry("bsil05-fp14", Part.Strip), new Entry("bsil05-fp15", Part.Strip),
            new Entry("bsil05-fp18", Part.Strip), new Entry("bsil05-fp19", Part.Strip), new Entry("bsil05-fp20", Part.Strip),
            new Entry("bsil05-fp21", Part.Strip), new Entry("bsil05-fp22", Part.Strip), new Entry("bsil05-fp23", Part.Strip),
            new Entry("bsil05-fp24", Part.Strip), new Entry("bsil05-fp25", Part.Strip), new Entry("bsil05-fp26", Part.Strip),
            new Entry("bsil05-fp30", Part.Strip), new Entry("bsil05-fp31", Part.Strip), new Entry("bsil05-fp32", Part.Strip),
            new Entry("bsil05-fp33", Part.Strip), new Entry("bsil05-fp34", Part.Strip), new Entry("bsil05-fp37", Part.Strip),
            new Entry("bsil05-fp38", Part.Strip), new Entry("bsil05-fp39", Part.Strip), new Entry("bsil05-fp40", Part.Strip),
            new Entry("bsil05-fp41", Part.Strip),
            // its splashes
            new Entry("bsil05-fp3", Part.Splash), new Entry("bsil05-fp11", Part.Splash), new Entry("bsil05-fp27", Part.Splash),
            new Entry("bsil05-fp28", Part.Splash), new Entry("bsil05-fp42", Part.Splash), new Entry("bsil05-fp43", Part.Splash),
            new Entry("bsil05-fp44", Part.Splash), new Entry("bsil05-fp45", Part.Splash),
            // the battle (bsil05_a): the falls' sheets, strips and spray
            new Entry("bsil05_a-fp0", Part.Sheet), new Entry("bsil05_a-fp1", Part.Sheet), new Entry("bsil05_a-fp8", Part.Sheet),
            new Entry("bsil05_a-fp2", Part.Strip), new Entry("bsil05_a-fp3", Part.Strip), new Entry("bsil05_a-fp4", Part.Strip),
            new Entry("bsil05_a-fp5", Part.Strip), new Entry("bsil05_a-fp6", Part.Splash),
        };

        private static Dictionary<string, Part>? _byId;

        /// <summary>Whether the effect <paramref name="id"/> is falling water, and what part of a fall it draws.</summary>
        public static bool Effect(string? id, out Part part)
        {
            part = Part.Sheet;
            if (id == null) return false;
            if (_byId == null)
            {
                var map = new Dictionary<string, Part>(StringComparer.Ordinal);
                foreach (var e in Effects) map[e.Id] = e.Part;
                _byId = map;
            }
            return _byId.TryGetValue(id, out part);
        }

        public static bool Effect(string? id) => Effect(id, out _);

        /// <summary>The least share of a surface's area that must stand upright (faces within 45° of vertical).</summary>
        public const float UprightShare = .6f;
        /// <summary>The least area (square units) for a map surface to count: small trims and edges don't.</summary>
        public const float MinArea = 2000;
        /// <summary>
        /// The widest a fall surface spans across (x or z, units). The survey's scrolling skies and seas are domes
        /// and rings around the whole room, 4,500 to 20,000 across, with upright rims; a fall is a few hundred.
        /// </summary>
        public const float MaxSpan = 3000;

        /// <summary>
        /// A map surface is falling water when its texture scrolls (the game's UV-animation shader, or its water
        /// shader) and most of its area stands upright. A flat pool with a water shader is not; nor is a slow
        /// cloud band: a scrolling sky or sea is a dome or ring around the whole room, wider than <see cref="MaxSpan"/>.
        /// </summary>
        public static bool IsFallSurface(bool scrolls, float upright, float area, float span) =>
            scrolls && area >= MinArea && upright >= UprightShare && span <= MaxSpan;

        /// <summary>
        /// The upright share of a mesh's area: faces whose normal is within 45° of horizontal, weighted by area.
        /// <paramref name="positions"/> in the space the mesh stands in (y up).
        /// </summary>
        public static (float Upright, float Area) Measure(IReadOnlyList<Vector3> positions, IReadOnlyList<int> triangles)
        {
            double area = 0, upright = 0;
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                var a = positions[triangles[i]];
                var n = Vector3.Cross(positions[triangles[i + 1]] - a, positions[triangles[i + 2]] - a);
                double twice = n.magnitude;
                if (twice <= 0 || double.IsNaN(twice)) continue;
                area += twice / 2;
                if (Math.Abs(n.y) / twice < .7071) upright += twice / 2;
            }
            return (area > 0 ? (float)(upright / area) : 0, (float)area);
        }
    }
}
