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

    /// <summary>Lane B142 (water-3): open-sea reflection balance for the gallery (<c>--water-sea=balanced|deep|bright</c>).</summary>
    public enum WaterSeaStyle { Balanced = 0, Deep = 1, Bright = 2 }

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

        /// <summary>Lane B142: <c>--water-sea=balanced|deep|bright</c>, else null.</summary>
        public static WaterSeaStyle? ParseSea(string? arg) => arg?.ToLowerInvariant() switch
        {
            "balanced" or "default" or "natural" => WaterSeaStyle.Balanced,
            "deep" or "subtle" => WaterSeaStyle.Deep,
            "bright" or "sheen" => WaterSeaStyle.Bright,
            _ => null,
        };

        /// <summary>
        /// Lane B142: open-sea reflection parameters: rough-water grazing reflectance cap (<see cref="MaxReflect"/>),
        /// planar distance fade (<see cref="DistStart"/>..<see cref="DistEnd"/> toward <see cref="FarFloor"/>),
        /// wave-normal weight in Fresnel (<see cref="NormalWeight"/>), and outer sheet-edge feather width
        /// (<see cref="SheetFeather"/>) where a level sheet meets non-level water beyond it.
        /// </summary>
        public readonly struct SeaTuning : IEquatable<SeaTuning>
        {
            public readonly float MaxReflect, DistStart, DistEnd, FarFloor, NormalWeight, SheetFeather;
            public SeaTuning(float maxReflect, float distStart, float distEnd, float farFloor, float normalWeight, float sheetFeather)
            {
                MaxReflect = maxReflect; DistStart = distStart; DistEnd = distEnd;
                FarFloor = farFloor; NormalWeight = normalWeight; SheetFeather = sheetFeather;
            }
            public static readonly SeaTuning Balanced = new SeaTuning(.56f, 450f, 1800f, .16f, .55f, 450f);
            public static readonly SeaTuning Deep = new SeaTuning(.42f, 350f, 1300f, 0f, .65f, 450f);
            public static readonly SeaTuning Bright = new SeaTuning(.70f, 550f, 2200f, .28f, .50f, 450f);
            public static SeaTuning For(WaterSeaStyle style) => style switch
            {
                WaterSeaStyle.Deep => Deep,
                WaterSeaStyle.Bright => Bright,
                _ => Balanced,
            };
            public Vector4 ToSeaVector() => new Vector4(MaxReflect, DistStart, DistEnd, FarFloor);
            public Vector4 ToExtraVector() => new Vector4(NormalWeight, SheetFeather, 0, 0);
            public bool Equals(SeaTuning o) => MaxReflect.Equals(o.MaxReflect) && DistStart.Equals(o.DistStart)
                && DistEnd.Equals(o.DistEnd) && FarFloor.Equals(o.FarFloor) && NormalWeight.Equals(o.NormalWeight)
                && SheetFeather.Equals(o.SheetFeather);
            public override bool Equals(object? obj) => obj is SeaTuning o && Equals(o);
            public override int GetHashCode() => HashCode.Combine(MaxReflect, DistStart, DistEnd, FarFloor, NormalWeight, SheetFeather);
        }

        public static string Label(WaterLook look) => look switch
        {
            WaterLook.Classic => "Classic",
            WaterLook.Clear => "Clear",
            _ => "Clear with reflections",
        };

        public static WaterLook Next(WaterLook look, int d)
        {
            int cur = (((int)look % 3) + 3) % 3;
            return (WaterLook)((cur + (d < 0 ? 2 : 1)) % 3);
        }

        /// <summary>
        /// The water's clarity: how far light goes through it before the game's own water colour takes over.
        /// <c>Length</c> is the e-folding length in world units along the view ray; <c>Most</c> the most of the scene
        /// behind that ever shows (shallows never vanish entirely); <c>Floor</c> the path beyond which the scene behind
        /// counts as no floor (the game's look stays).
        /// </summary>
        public readonly struct Clarity : IEquatable<Clarity>
        {
            public readonly float Length, Most, Floor;
            public Clarity(float length, float most, float floor) { Length = length; Most = most; Floor = floor; }
            /// <summary>The default: about 3 m of clear water before the colour takes over.</summary>
            public static readonly Clarity Default = new Clarity(30, .82f, 900);
            /// <summary>The gallery's clearer step: about 6 m.</summary>
            public static readonly Clarity Clearer = new Clarity(60, .9f, 900);
            public Vector4 ToShader() => new Vector4(1f / Mathf.Max(Length, .01f), Most, Floor, 0);
            public bool Equals(Clarity other) => Length.Equals(other.Length) && Most.Equals(other.Most) && Floor.Equals(other.Floor);
            public override bool Equals(object? obj) => obj is Clarity other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Length, Most, Floor);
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
        /// Lane B142: rough-water Schlick Fresnel capped at <paramref name="maxReflect"/> so grazing open seas keep
        /// their wave texture and deep colour instead of turning into a 100% flat mirror of bright clouds.
        /// </summary>
        public static float RoughFresnel(float cosView, float f0, float maxReflect)
        {
            float c = Mathf.Clamp01(cosView), k = 1 - c;
            float k2 = k * k;
            return f0 + Mathf.Max(maxReflect - f0, 0) * k2 * k2 * k;
        }

        /// <summary>
        /// Lane B142: the game's fog share at eye depth <paramref name="depth"/> (matching ClassicSurface.hlsl's
        /// <c>Fog</c>), used to fade water reflections cleanly into room fog so foggy mesh edges never cut through.
        /// </summary>
        public static float FogFactor(float depth, float near, float far, float curve, float limit, float effect)
        {
            if (effect <= 0 || limit <= 0) return 0;
            float t = Mathf.Clamp01((depth - near) / Mathf.Max(far - near, .01f));
            return Mathf.Min(Mathf.Pow(t, Mathf.Max(curve, .001f)), limit) * effect;
        }

        /// <summary>
        /// Lane B142: smooth distance fade for planar reflections from 1 (near/mid architecture, docks, cliffs) at
        /// <paramref name="start"/> down to <paramref name="farFloor"/> at <paramref name="end"/>.
        /// </summary>
        public static float DistanceFade(float depth, float start, float end, float farFloor)
        {
            if (end <= start) return depth <= start ? 1 : farFloor;
            float t = Mathf.Clamp01((depth - start) / (end - start));
            t = t * t * (3 - 2 * t);
            return Mathf.Lerp(1, farFloor, t);
        }

        /// <summary>Open bound sentinel: a side of the mirror plane with no non-level water beyond it is never feathered.</summary>
        public const float OpenBound = 1e6f;

        /// <summary>
        /// Lane B164 (water-edges): whether a non-level water surface is an open-sea surround (outer cylinder/bowl
        /// wrapping or extending past the room's level water sheet, e.g. swin02, slik00, bsil00, lchb01/02,
        /// ptkl02/06/13/16, cdsp02, bsil05_a). Excludes elevated pools, waterfalls and sky domes.
        /// </summary>
        public static bool IsOuterSea(Surface surface, Plane plane, float margin = 50f)
        {
            if (surface.Level) return false;
            var b = surface.Bounds;
            if (b.min.y > plane.Height + 5f || b.max.y > plane.Height + 80f) return false;
            bool extendsPast = b.min.x < plane.Area.xMin - margin || b.max.x > plane.Area.xMax + margin
                || b.min.z < plane.Area.yMin - margin || b.max.z > plane.Area.yMax + margin;
            return extendsPast || Mathf.Max(b.size.x, b.size.z) >= 1000f;
        }

        /// <summary>
        /// Lane B164: virtual eye-space depth where view ray <paramref name="viewDir"/> (unit vector from camera to
        /// pixel) intersects the horizontal sea plane at <paramref name="planeHeight"/>, continuous across the inner
        /// level sheet and outer sea cylinder. Returns infinity when the eye is at/below the plane or the ray aims
        /// at/above the horizon.
        /// </summary>
        public static float OuterSeaPlaneDepth(float eyeY, float planeHeight, Vector3 viewDir, Vector3 camForward)
        {
            float eyeAbove = eyeY - planeHeight;
            if (eyeAbove <= 0f || viewDir.y >= -1e-5f) return float.PositiveInfinity;
            float rayDist = eyeAbove / Mathf.Max(-viewDir.y, 1e-4f);
            return rayDist * Mathf.Max(Vector3.Dot(viewDir, camForward), 0.05f);
        }

        /// <summary>
        /// Lane B164: smooth horizon fade for planar reflections on an outer sea cylinder (1 below the horizon, 0
        /// at/above eye level so reflections never invert above the horizon).
        /// </summary>
        public static float OuterSeaHorizonFade(float eyeY, float planeHeight, float viewDirY)
        {
            if (eyeY <= planeHeight || viewDirY >= 0f) return 0f;
            float t = Mathf.Clamp01(-viewDirY / 0.004f);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Lane B164: SrcAlpha/OneMinusSrcAlpha (<c>mode == 1</c>) water layer blend of classic colour and planar
        /// reflection over <paramref name="backdrop"/>. Keeping output alpha equal to <paramref name="cAlpha"/> while
        /// blending <paramref name="baseR"/> inside the layer makes overlapping inner/outer sea sheets exact
        /// (energy-conserving, zero seam or halo at any <paramref name="cAlpha"/> in 0..1).
        /// </summary>
        public static float BlendAlphaWater(float classicRgb, float mirrorRgb, float baseR, float cAlpha, float backdrop)
        {
            float layer = baseR * mirrorRgb + (1f - baseR) * classicRgb;
            return cAlpha * layer + (1f - cAlpha) * backdrop;
        }

        /// <summary>
        /// Lane B142: sides of <paramref name="planeArea"/> where non-level water extends past the level sheet by more
        /// than <paramref name="margin"/> units. Sides without outer non-level water keep <see cref="OpenBound"/> so
        /// near-shore docks never fade.
        /// </summary>
        public static Vector4 FeatheredBounds(Rect planeArea, IReadOnlyList<Surface> surfaces, float margin = 50f) =>
            FeatheredBounds(planeArea, surfaces, null, margin);

        /// <summary>
        /// Lane B164: <see cref="FeatheredBounds(Rect, IReadOnlyList{Surface}, float)"/> excluding outer open-sea
        /// surrounds (<see cref="IsOuterSea"/>) that now receive continuous planar reflections all the way to the
        /// horizon, so inner sea disks do not fade to Classic water around the boat.
        /// </summary>
        public static Vector4 FeatheredBounds(Plane plane, IReadOnlyList<Surface> surfaces, float margin = 50f) =>
            FeatheredBounds(plane.Area, surfaces, plane, margin);

        private static Vector4 FeatheredBounds(Rect planeArea, IReadOnlyList<Surface> surfaces, Plane? plane, float margin)
        {
            bool hasNonLevel = false;
            float nMinX = float.MaxValue, nMinZ = float.MaxValue, nMaxX = float.MinValue, nMaxZ = float.MinValue;
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (surfaces[i].Level) continue;
                if (plane is { } p && IsOuterSea(surfaces[i], p, margin)) continue;
                var b = surfaces[i].Bounds;
                hasNonLevel = true;
                nMinX = Mathf.Min(nMinX, b.min.x); nMinZ = Mathf.Min(nMinZ, b.min.z);
                nMaxX = Mathf.Max(nMaxX, b.max.x); nMaxZ = Mathf.Max(nMaxZ, b.max.z);
            }
            if (!hasNonLevel) return new Vector4(-OpenBound, -OpenBound, OpenBound, OpenBound);
            return new Vector4(
                nMinX < planeArea.xMin - margin ? planeArea.xMin : -OpenBound,
                nMinZ < planeArea.yMin - margin ? planeArea.yMin : -OpenBound,
                nMaxX > planeArea.xMax + margin ? planeArea.xMax : OpenBound,
                nMaxZ > planeArea.yMax + margin ? planeArea.yMax : OpenBound);
        }

        /// <summary>
        /// Lane B142: smooth fade to 0 over the outer <paramref name="feather"/> units of any feathered side of
        /// <paramref name="bounds"/> (<see cref="FeatheredBounds"/>), eliminating hard seams where a level lagoon
        /// sheet meets a non-level open-sea cylinder.
        /// </summary>
        public static float SheetEdgeFade(Vector2 xz, Vector4 bounds, float feather)
        {
            if (feather <= 0) return 1;
            float d = Mathf.Min(
                Mathf.Min(xz.x - bounds.x, bounds.z - xz.x),
                Mathf.Min(xz.y - bounds.y, bounds.w - xz.y));
            float t = Mathf.Clamp01(d / feather);
            return t * t * (3 - 2 * t);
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

        /// <summary>Transforms a local-space bounding box into a tight world-space axis-aligned bounding box.</summary>
        public static Bounds TransformBounds(Bounds local, Matrix4x4 localToWorld)
        {
            var center = localToWorld.MultiplyPoint3x4(local.center);
            var e = local.extents;
            var x = localToWorld.GetColumn(0);
            var y = localToWorld.GetColumn(1);
            var z = localToWorld.GetColumn(2);
            var extents = new Vector3(
                Mathf.Abs(x.x) * e.x + Mathf.Abs(y.x) * e.y + Mathf.Abs(z.x) * e.z,
                Mathf.Abs(x.y) * e.x + Mathf.Abs(y.y) * e.y + Mathf.Abs(z.y) * e.z,
                Mathf.Abs(x.z) * e.x + Mathf.Abs(y.z) * e.y + Mathf.Abs(z.z) * e.z);
            return new Bounds(center, extents * 2f);
        }

        /// <summary>Minimum unoccluded screen share below which the planar mirror is skipped (0.2% of the viewport).</summary>
        public const float MinScreenCoverage = .002f;

        // ---- lane B159: baked upside-down reflection detection (never hide above-water scenery) -----------------------

        /// <summary>
        /// Maximum height above the water plane (world units) a baked upside-down reflection renderer may reach.
        /// Genuine baked reflections (klyt00, znkd07, znkd10) sit wholly at or below the water plane; real buildings,
        /// ships, docks and bridges extend well above it and must never be hidden.
        /// </summary>
        public const float MaxReflectionAboveWater = 2f;

        /// <summary>Minimum underwater seabed triangles required before hiding a renderer as a baked reflection.</summary>
        public const int MinReflectionTriangles = 8;

        /// <summary>
        /// Lane B159: whether a non-water map renderer is the game's baked upside-down reflection under
        /// <paramref name="planeHeight"/> (to hide while the planar mirror replaces it). Requires the renderer's whole
        /// bounds to stay at or below the water plane, a minimum count of underwater triangles, and a triangle-weighted
        /// mirrored share across all submeshes at or above <paramref name="minShare"/>.
        /// </summary>
        public static bool IsBakedReflection(Bounds bounds, float planeHeight, int seabedTriangles, int mirroredTriangles,
            float minShare = .6f)
        {
            if (bounds.min.y > planeHeight - 2.5f) return false;
            if (bounds.max.y > planeHeight + MaxReflectionAboveWater) return false;
            if (seabedTriangles < MinReflectionTriangles || mirroredTriangles <= 0) return false;
            return mirroredTriangles >= seabedTriangles * minShare;
        }

        /// <summary>
        /// Lane B296: whether the game's baked upside-down reflection (<see cref="IsBakedReflection"/>) is hidden. Before
        /// B296 the planar mirror hid it, but the game's cameras look steeply down, where the mirror is only Fresnel's
        /// F0 strong (about 4%), and the mirror cannot see what the artists painted in: at the bika00 oasis the ledge stands
        /// between the water and the palms, so the palms' reflection was lost. The copy now stays drawn under every look;
        /// the water fades it by its own reflection share, so at grazing views the planar mirror takes over without a
        /// double. <paramref name="legacyHide"/> (<c>--water-hide-baked</c>, dev A/B) keeps the old rule.
        /// </summary>
        public static bool HidesBakedReflection(bool planarMirror, bool legacyHide) => planarMirror && legacyHide;

        // ---- lane B127: is the water seen at all (a deck, a floor or a wall in front of it)? --------------------------

        /// <summary>
        /// Whether the mirror is drawn, from the visibility test's results (the share of a coarse grid of the view where
        /// the water plane lies in front of the scene's depth; read back a frame or two late). <see cref="HiddenRun"/>:
        /// results in a row that saw too little water.
        /// </summary>
        public readonly struct Visibility
        {
            public readonly bool Shown;
            public readonly int HiddenRun;
            public Visibility(bool shown, int hiddenRun) { Shown = shown; HiddenRun = hiddenRun; }
            /// <summary>The start in a room, after a camera cut or with no result yet: drawn (never a missing mirror).</summary>
            public static readonly Visibility Unknown = new Visibility(true, 0);
        }

        /// <summary>Results in a row with too little water before the mirror stops (about 0.15 s at 60 fps).</summary>
        public const int HideAfter = 8;

        /// <summary>
        /// One visibility result. Enough water (<see cref="MinScreenCoverage"/>) shows the mirror at once. Under half of
        /// that counts as hidden, and the mirror stops after <see cref="HideAfter"/> such results in a row. Between the two
        /// (a sliver) keeps the state, so a deck's edge does not switch the mirror on and off.
        /// </summary>
        public static Visibility NextVisibility(in Visibility v, float share, int hideAfter = HideAfter)
        {
            if (float.IsNaN(share) || share >= MinScreenCoverage) return new Visibility(true, 0);
            if (share >= MinScreenCoverage * .5f) return new Visibility(v.Shown, 0);
            int run = v.HiddenRun + 1;
            return new Visibility(v.Shown && run < hideAfter, run);
        }

        /// <summary>
        /// Whether the camera jumped between two frames (a cut, a room's new view): the old results say nothing about the
        /// new view, so the state goes back to <see cref="Visibility.Unknown"/>.
        /// </summary>
        public static bool CameraCut(Vector3 fromPos, Vector3 fromFwd, Vector3 toPos, Vector3 toFwd) =>
            (toPos - fromPos).sqrMagnitude > CutMove * CutMove || Vector3.Dot(fromFwd.normalized, toFwd.normalized) < CutTurn;

        /// <summary>A cut: the eye moved more than 3 m, or turned more than about 18°, in one frame.</summary>
        public const float CutMove = 30, CutTurn = .95f;

        /// <summary>How long the mirror takes to fade in when it starts again after being skipped (seconds).</summary>
        public const float FadeIn = .25f;

        /// <summary>
        /// The timestamp at which the mirror began showing (for <see cref="Fade"/>): <see cref="float.NaN"/> while
        /// hidden; on the first visible frame after a room load or camera cut (<paramref name="fadeIn"/> false),
        /// <see cref="float.NegativeInfinity"/> (full strength immediately, kept on subsequent frames); on the first
        /// visible frame after being hidden (<paramref name="fadeIn"/> true), <paramref name="now"/> (fades in from 0).
        /// </summary>
        public static float ShownSince(float current, bool fadeIn, float now) =>
            float.IsNaN(current) ? (fadeIn ? now : float.NegativeInfinity) : current;

        /// <summary>The mirror's strength <paramref name="seconds"/> after it started again (0 to 1, smooth).</summary>
        public static float Fade(float seconds)
        {
            float t = Mathf.Clamp01(seconds / FadeIn);
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// The visibility test's question for one view ray: is the water plane (height <paramref name="height"/>) in
        /// front of the scene point <paramref name="scene"/> seen from <paramref name="eye"/>, and inside one of the water
        /// sheets <paramref name="areas"/> there? The sky (no depth) hides nothing. A scene point at the plane counts as the
        /// water's own (<paramref name="tolerance"/> units). The shader does the same per grid cell.
        /// </summary>
        public static bool WaterSeen(Vector3 eye, Vector3 scene, bool sky, float height, IReadOnlyList<Rect> areas,
            float tolerance = 1)
        {
            var dir = scene - eye;
            if (eye.y <= height || dir.y >= 0) return false;
            if (!sky && scene.y > height + tolerance) return false;
            float t = (height - eye.y) / dir.y;
            var hit = eye + dir * t;
            var p = new Vector2(hit.x, hit.z);
            for (int i = 0; i < areas.Count; i++) if (areas[i].Contains(p)) return true;
            return false;
        }

        /// <summary>
        /// Unoccluded fraction (0..1) of the viewport covered by the horizontal rectangle <paramref name="area"/> at
        /// world height <paramref name="height"/> under <paramref name="viewProjection"/>. Clips the 4 corners in
        /// homogeneous clip space against all 6 frustum planes before perspective divide, so sheets extending behind
        /// the camera are exact. Pass reusable length-16 scratch arrays for zero per-frame allocation.
        /// </summary>
        public static float ScreenCoverage(Matrix4x4 viewProjection, Rect area, float height,
            Vector4[]? scratchA = null, Vector4[]? scratchB = null)
        {
            if (area.width <= 0 || area.height <= 0) return 0;
            var a = scratchA != null && scratchA.Length >= 16 ? scratchA : new Vector4[16];
            var b = scratchB != null && scratchB.Length >= 16 ? scratchB : new Vector4[16];
            a[0] = viewProjection * new Vector4(area.xMin, height, area.yMin, 1);
            a[1] = viewProjection * new Vector4(area.xMax, height, area.yMin, 1);
            a[2] = viewProjection * new Vector4(area.xMax, height, area.yMax, 1);
            a[3] = viewProjection * new Vector4(area.xMin, height, area.yMax, 1);
            int n = 4;
            for (int plane = 0; plane < 6; plane++)
            {
                n = ClipPlane(a, n, b, plane);
                if (n < 3) return 0;
                var tmp = a; a = b; b = tmp;
            }
            float twice = 0;
            for (int i = 0; i < n; i++)
            {
                var p = a[i];
                var q = a[(i + 1) % n];
                if (p.w <= 1e-6f || q.w <= 1e-6f) return 0;
                float px = p.x / p.w, py = p.y / p.w;
                float qx = q.x / q.w, qy = q.y / q.w;
                twice += px * qy - qx * py;
            }
            // NDC spans [-1, 1] x [-1, 1] (area 4); |twice| is 2 * NDC area
            return Mathf.Clamp01(Mathf.Abs(twice) * .125f);
        }

        /// <summary>
        /// Lane B127: the part of the view (NDC, -1..1 each way: xMin, yMin, xMax, yMax) the horizontal rectangle
        /// <paramref name="area"/> at <paramref name="height"/> covers, clipped to the view; widened into
        /// <paramref name="into"/> (start it with <see cref="EmptyRect"/>). False when nothing of it is in view.
        /// </summary>
        public static bool ScreenRect(Matrix4x4 viewProjection, Rect area, float height, ref Vector4 into,
            Vector4[]? scratchA = null, Vector4[]? scratchB = null)
        {
            if (area.width <= 0 || area.height <= 0) return false;
            var a = scratchA != null && scratchA.Length >= 16 ? scratchA : new Vector4[16];
            var b = scratchB != null && scratchB.Length >= 16 ? scratchB : new Vector4[16];
            a[0] = viewProjection * new Vector4(area.xMin, height, area.yMin, 1);
            a[1] = viewProjection * new Vector4(area.xMax, height, area.yMin, 1);
            a[2] = viewProjection * new Vector4(area.xMax, height, area.yMax, 1);
            a[3] = viewProjection * new Vector4(area.xMin, height, area.yMax, 1);
            int n = 4;
            for (int plane = 0; plane < 6; plane++)
            {
                n = ClipPlane(a, n, b, plane);
                if (n < 3) return false;
                var tmp = a; a = b; b = tmp;
            }
            for (int i = 0; i < n; i++)
            {
                var p = a[i];
                if (p.w <= 1e-6f) continue;
                float x = Mathf.Clamp(p.x / p.w, -1, 1), y = Mathf.Clamp(p.y / p.w, -1, 1);
                into = new Vector4(Mathf.Min(into.x, x), Mathf.Min(into.y, y), Mathf.Max(into.z, x), Mathf.Max(into.w, y));
            }
            return into.z > into.x && into.w > into.y;
        }

        /// <summary>
        /// Lane B127, Low's coarser cull: whether a map part (bounding sphere at <paramref name="center"/>, radius
        /// <paramref name="radius"/>) is left out of the mirror. A part wholly under the water never shows in it (the
        /// mirror's near plane is the water); a part smaller than <paramref name="minPixels"/> in the mirror's picture
        /// (<paramref name="pixelsPerUnit"/>: the picture's height over twice the tangent of half the field of view, so a
        /// unit at distance 1) is too small to matter in a rippled reflection.
        /// </summary>
        public static bool MirrorSkips(Vector3 center, float radius, Vector3 eye, float height, float pixelsPerUnit, float minPixels)
        {
            if (center.y + radius < height) return true;
            if (minPixels <= 0) return false;
            var mirrored = new Vector3(center.x, 2 * height - center.y, center.z);
            float distance = Mathf.Max((mirrored - eye).magnitude - radius, 1e-3f);
            return 2 * radius * pixelsPerUnit / distance < minPixels;
        }

        /// <summary>The start of <see cref="ScreenRect"/>'s union: nothing.</summary>
        public static readonly Vector4 EmptyRect = new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);

        /// <summary>How far past the water's own part of the view the mirror still draws (NDC): the ripple's shift.</summary>
        public const float RectMargin = .15f;

        /// <summary>
        /// The mirror's culling: a projection that keeps only the part of the view <paramref name="rect"/> (NDC, widened
        /// by <see cref="RectMargin"/> and clamped to the view) covers, so the mirror draws only what can show in the
        /// water. Its own picture keeps the whole view's projection; only the culling uses this.
        /// </summary>
        public static Matrix4x4 CullingFor(Vector4 rect, Matrix4x4 projection)
        {
            float x0 = Mathf.Max(-1, rect.x - RectMargin), y0 = Mathf.Max(-1, rect.y - RectMargin);
            float x1 = Mathf.Min(1, rect.z + RectMargin), y1 = Mathf.Min(1, rect.w + RectMargin);
            if (x1 - x0 < 1e-3f || y1 - y0 < 1e-3f) return projection;
            var s = Matrix4x4.identity;
            s.m00 = 2 / (x1 - x0); s.m03 = -(x1 + x0) / (x1 - x0);
            s.m11 = 2 / (y1 - y0); s.m13 = -(y1 + y0) / (y1 - y0);
            return s * projection;
        }

        private static int ClipPlane(Vector4[] src, int count, Vector4[] dst, int plane)
        {
            int outCount = 0;
            var prev = src[count - 1];
            float prevD = ClipDist(prev, plane);
            for (int i = 0; i < count; i++)
            {
                var curr = src[i];
                float currD = ClipDist(curr, plane);
                bool prevIn = prevD >= 0, currIn = currD >= 0;
                if (prevIn != currIn)
                {
                    float t = prevD / (prevD - currD);
                    if (outCount < dst.Length) dst[outCount++] = prev + (curr - prev) * t;
                }
                if (currIn && outCount < dst.Length) dst[outCount++] = curr;
                prev = curr;
                prevD = currD;
            }
            return outCount;
        }

        private static float ClipDist(in Vector4 v, int plane) => plane switch
        {
            0 => v.x + v.w, // left
            1 => v.w - v.x, // right
            2 => v.y + v.w, // bottom
            3 => v.w - v.y, // top
            4 => v.z + v.w, // near
            _ => v.w - v.z, // far
        };
    }
}
