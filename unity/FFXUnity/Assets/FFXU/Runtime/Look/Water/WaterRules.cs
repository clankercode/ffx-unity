// FFXU (lane R11, water): the Remastered water's rules: the setting, how clear the water is by depth, the reflection
// plane of a room. Pure functions (EditMode tests); the shader (ClassicSurface.hlsl, FFXU_WATER_CLEAR) does the same
// arithmetic per pixel.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.Water
{
    /// <summary>Settings › Graphics › Water: the game's water, clear water, or clear water with real reflections.</summary>
    public enum WaterLook { Classic = 0, Clear = 1, ClearReflections = 2 }

    /// <summary>How the reflections are made: a mirrored view of the room (planar) or the picture itself (screen space).</summary>
    public enum WaterReflectionMethod { Planar = 0, ScreenSpace = 1 }

    public static class WaterRules
    {
        /// <summary>World units in a metre (the game's scale; foliage and ragdolls use the same).</summary>
        public const float UnitsPerMetre = 10;

        /// <summary><c>--water=classic|clear|reflections</c> (and synonyms), else null.</summary>
        public static WaterLook? Parse(string? arg) => arg?.ToLowerInvariant() switch
        {
            "classic" or "off" or "game" => WaterLook.Classic,
            "clear" => WaterLook.Clear,
            "reflections" or "clear-reflections" or "on" or "remastered" => WaterLook.ClearReflections,
            _ => null,
        };

        /// <summary><c>--water-reflect=planar|ssr</c>, else null.</summary>
        public static WaterReflectionMethod? ParseMethod(string? arg) => arg?.ToLowerInvariant() switch
        {
            "planar" or "mirror" => WaterReflectionMethod.Planar,
            "ssr" or "screen" or "screen-space" => WaterReflectionMethod.ScreenSpace,
            _ => null,
        };

        public static string Label(WaterLook look) => look switch
        {
            WaterLook.Classic => "Classic",
            WaterLook.Clear => "Clear",
            _ => "Clear with reflections",
        };

        public static WaterLook Next(WaterLook look, int d) => (WaterLook)(((int)look + (d < 0 ? 2 : 1)) % 3);

        /// <summary>
        /// The water's clarity: how far light goes through it before the game's own water colour takes over.
        /// <c>Length</c> is the e-folding length in world units along the view ray; <c>Most</c> the most of the scene
        /// behind that ever shows (shallows never vanish entirely); <c>Floor</c> the path beyond which the scene behind
        /// counts as no floor (the game's look stays).
        /// </summary>
        public readonly struct Clarity
        {
            public readonly float Length, Most, Floor;
            public Clarity(float length, float most, float floor) { Length = length; Most = most; Floor = floor; }
            /// <summary>The default: about 3 m of clear water before the colour takes over.</summary>
            public static readonly Clarity Default = new Clarity(30, .82f, 900);
            /// <summary>The gallery's clearer step: about 6 m.</summary>
            public static readonly Clarity Clearer = new Clarity(60, .9f, 900);
            public Vector4 ToShader() => new Vector4(1f / Mathf.Max(Length, .01f), Most, Floor, 0);
        }

        /// <summary>
        /// Schlick's Fresnel for water (normal reflectance 0.02): the share of light reflected for a view at
        /// <paramref name="cosView"/> (the cosine between the view ray and the surface's normal; 1 looking straight down).
        /// </summary>
        public static float Fresnel(float cosView)
        {
            float c = Mathf.Clamp01(cosView), k = 1 - c;
            return .02f + .98f * k * k * k * k * k;
        }

        /// <summary>
        /// How much of the scene behind the surface shows (0: the game's water colour alone, up to
        /// <see cref="Clarity.Most"/>): light lost along <paramref name="path"/> world units of water (Beer-Lambert),
        /// and the share reflected away at this angle. A path of 0 or less (the surface in front of nothing nearer), or
        /// beyond the clarity's <see cref="Clarity.Floor"/> (no floor modelled under the water, the sky behind), is 0:
        /// the game's look stays.
        /// </summary>
        public static float Transmission(float path, float cosView, in Clarity clarity)
        {
            if (!(path > 0) || path > clarity.Floor || float.IsNaN(cosView)) return 0;
            float through = Mathf.Exp(-path / Mathf.Max(clarity.Length, .01f));
            // fade out over the last fifth before the floor limit, so no edge shows where it starts
            float edge = Mathf.Clamp01((clarity.Floor - path) / (clarity.Floor * .2f));
            return clarity.Most * through * (1 - Fresnel(cosView)) * edge;
        }

        /// <summary>
        /// The water's length along the view ray, from the eye depths of the surface and of the scene behind it at the
        /// same pixel (<paramref name="rayPerDepth"/>: the view ray's length per unit of eye depth at this pixel, 1 at the
        /// centre of the view). Infinity when the scene behind is the sky (no depth).
        /// </summary>
        public static float Path(float surfaceDepth, float sceneDepth, float rayPerDepth, bool sky)
        {
            if (sky || float.IsInfinity(sceneDepth)) return float.PositiveInfinity;
            return (sceneDepth - surfaceDepth) * Mathf.Max(rayPerDepth, 1);
        }

        /// <summary>A water surface of the room: its bounds in the world.</summary>
        public readonly struct Surface
        {
            public readonly Bounds Bounds;
            public Surface(Bounds bounds) { Bounds = bounds; }
            /// <summary>Flat: at most 5% as tall as it is wide (skies and falls are not mirrors).</summary>
            public bool Level => Bounds.size.y < .05f * Mathf.Max(Bounds.size.x, Bounds.size.z) && Bounds.size.y < 20;
            public float Area => Bounds.size.x * Bounds.size.z;
        }

        /// <summary>The plane a planar reflection mirrors about: its height and the area of the water at that height.</summary>
        public readonly struct Plane
        {
            public readonly float Height;
            public readonly Rect Area;
            public readonly float Covered;
            public Plane(float height, Rect area, float covered) { Height = height; Area = area; Covered = covered; }
            /// <summary>Whether a water surface lies on this plane (its top within <paramref name="tolerance"/>).</summary>
            public bool Holds(Bounds b, float tolerance = 5) => Mathf.Abs(b.max.y - Height) <= tolerance;
        }

        /// <summary>
        /// The room's reflection plane: the height whose level water surfaces cover the most ground (sibling meshes at
        /// the same height within 5 units count together), at their top (the waves' crests). Null when the room has no
        /// level water. Only one plane is mirrored per room; water at other heights keeps the game's cube.
        /// </summary>
        public static Plane? FindPlane(IReadOnlyList<Surface> surfaces, float tolerance = 5)
        {
            Plane? best = null;
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (!surfaces[i].Level) continue;
                float h = surfaces[i].Bounds.max.y, covered = 0;
                float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
                for (int j = 0; j < surfaces.Count; j++)
                {
                    var b = surfaces[j].Bounds;
                    if (!surfaces[j].Level || Mathf.Abs(b.max.y - h) > tolerance) continue;
                    covered += surfaces[j].Area;
                    minX = Mathf.Min(minX, b.min.x); minZ = Mathf.Min(minZ, b.min.z);
                    maxX = Mathf.Max(maxX, b.max.x); maxZ = Mathf.Max(maxZ, b.max.z);
                }
                // ties go to the higher surface (the sea over a pool under it)
                if (best == null || covered > best.Value.Covered + 1e-3f || Math.Abs(covered - best.Value.Covered) <= 1e-3f && h > best.Value.Height)
                    best = new Plane(h, Rect.MinMaxRect(minX, minZ, maxX, maxZ), covered);
            }
            return best;
        }

        /// <summary>The matrix that mirrors the world about the horizontal plane y = <paramref name="height"/>.</summary>
        public static Matrix4x4 Mirror(float height)
        {
            var m = Matrix4x4.identity;
            m.m11 = -1;
            m.m13 = 2 * height;
            return m;
        }

        /// <summary>
        /// The reflection's render size for a view of <paramref name="width"/> × <paramref name="height"/> at
        /// <paramref name="scale"/> (0.5 high, 0.25 low), at least 64 pixels each way.
        /// </summary>
        public static Vector2Int ReflectionSize(int width, int height, float scale) =>
            new Vector2Int(Mathf.Max(64, Mathf.RoundToInt(width * scale)), Mathf.Max(64, Mathf.RoundToInt(height * scale)));
    }
}
