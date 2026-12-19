#nullable enable
// FFXU (lane B548, macalania-lake): Macalania's frozen lake on its own ice and snow. Swaps the lake rooms' opaque
// ice, snow and bank materials to FFXU/Flora/LakeMap (which wraps ClassicSurface.hlsl untouched): deep ice with
// fracture planes seen down into it, snow that sparkles and lifts cold in the shade, and snow blowing low over the
// ground in gusts. Which rooms and which materials are chosen by the scene classifier's kinds and the textures' own
// colour, never by a list of rooms or material ids. Remastered look only.
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraLake : IDisposable
    {
        private static readonly int ParamsId = Shader.PropertyToID("_FloraLakeParams");
        private static readonly int ViewId = Shader.PropertyToID("_FloraLakeView");
        internal static readonly int MatId = Shader.PropertyToID("_FloraLakeMat");

        /// <summary>A frozen lake has at least this much level ice (triangles of <see cref="SceneKind.GroundIce"/>).</summary>
        internal const int MinIceTriangles = 800;

        private readonly Shader? _shader;
        private readonly List<Material> _created = new List<Material>();

        public int MaterialCount { get; private set; }
        public int DeepCount { get; private set; }
        public int TriangleCount { get; private set; }

        public FloraLake() => _shader = Resources.Load<Shader>("FloraLakeMap");

        public bool Supported => _shader != null && _shader.isSupported;

        /// <summary>
        /// Whether a room of the region's flora set is a frozen lake: Macalania's set, a lake's worth of level ice, and no
        /// crystal trees (the crystal forest keeps the B404 set; the temple road and the woods' edges have little ice).
        /// </summary>
        public static bool IsLakeRoom(FloraSet set, int groundIceTriangles, int crystalTreeMaterials) =>
            set == FloraSet.Macalania && groundIceTriangles >= MinIceTriangles && crystalTreeMaterials == 0;

        /// <summary>
        /// Whether a material of a lake room wears the lake: an unlit surface of ice, snow, banks or ice blocks that writes
        /// depth (the shader then changes only its cool ice-blue and snow-white texels, so soil, roots, wood and stone in
        /// the same texture keep the game's colour). Never water, sky, light cards, plants or crystal cards.
        /// </summary>
        public static bool IsCandidate(SceneKind kind, in FoliageMeasures m, float dstBlend, float zWrite, Vector4 emissiveness) =>
            Refusal(kind, m, dstBlend, zWrite, emissiveness) == null;

        /// <summary>The blend factor of ordinary alpha blending (<see cref="BlendMode.OneMinusSrcAlpha"/>).</summary>
        private const float AlphaBlendDst = (float)BlendMode.OneMinusSrcAlpha;

        /// <summary>
        /// Why a material of a lake room keeps the game's look (null: it wears the lake). Logged per material.
        /// The lake's own sheets are often the game's soft-edged layers (alpha blended over the bed and writing depth, or
        /// alpha cut at the shore): ground of ice, crystal, rock, banks and walls wears the lake with its own alpha and
        /// blend kept (the shader changes colour only). Cut or blended props and cards, additive or multiplied blends, and
        /// anything without a depth write keep the game's look.
        /// </summary>
        public static string? Refusal(SceneKind kind, in FoliageMeasures m, float dstBlend, float zWrite, Vector4 emissiveness)
        {
            if (m.Triangles == 0) return "empty";
            if (m.Water) return "water";
            bool ground = IsLakeGround(kind);
            bool blended = dstBlend > .5f;
            if (blended && (!ground || Mathf.Abs(dstBlend - AlphaBlendDst) > .5f)) return "blended";
            if (m.Cut && !ground) return "cut";
            if (zWrite < .5f) return "no depth write";
            if (Mathf.Max(emissiveness.x, Mathf.Max(emissiveness.y, emissiveness.z)) > .25f) return "glows";
            if (ground) return null;
            // ice blocks and drifts at the banks (cool texture); never the machina, tents or signs
            if (kind == SceneKind.Prop) return IsCool(m) ? null : "warm prop";
            return "kind";
        }

        /// <summary>
        /// Lane B558 (review finding 4): the least share of a material's texels the shader's cool mask must touch for it to
        /// wear the lake. Warm ground the mask never touches (soil, roots, wood in a lake room's ground sheets) would pay
        /// the shader's cost for nothing, so it keeps the game's own material.
        /// </summary>
        internal const float MinMaskShare = .002f;

        /// <summary>The brightness the game's light may take on a material beside its sampled vertex light (cutscene light, fades).</summary>
        private static readonly float[] MaskBrightness = { .7f, 1f, 1.4f };

        /// <summary>
        /// Lane B558: the share of a material's texels the shader's ice or snow mask touches (<c>iceW + snowW &gt; .01</c> in
        /// FloraLakeSurface.hlsl, the test that leaves every other texel the game's colour), from its texture's probe copy
        /// (<paramref name="size"/>², as stored), the material colour, the room's colour scale and samples of the baked
        /// vertex light, each at three brightnesses. A texel counts when any light makes it ice or snow. Stops early once
        /// the share reaches <paramref name="stopAt"/>. No texture: 1 (the shader decides).
        /// </summary>
        public static float MaskShare(Color32[]? texels, int size, float cutoff, Vector4 materialColour, Vector3 colourScale,
            IReadOnlyList<Color>? lights, float stopAt = float.PositiveInfinity)
        {
            int n = size * size;
            if (texels == null || n <= 0 || texels.Length < n) return 1f;
            byte cut = (byte)Mathf.Clamp(Mathf.RoundToInt(cutoff * 255), 0, 255);
            int lightCount = lights == null || lights.Count == 0 ? 1 : lights.Count;
            int kept = 0;
            for (int i = 0; i < n; i++) if (texels[i].a >= cut) kept++;
            if (kept == 0) return 0f;
            int hits = 0, seen = 0;
            for (int i = 0; i < n; i++)
            {
                var t = texels[i];
                if (t.a < cut) continue;
                seen++;
                float tr = t.r / 255f * materialColour.x * colourScale.x;
                float tg = t.g / 255f * materialColour.y * colourScale.y;
                float tb = t.b / 255f * materialColour.z * colourScale.z;
                bool hit = false;
                for (int l = 0; l < lightCount && !hit; l++)
                {
                    var c = lights == null || lights.Count == 0 ? Color.white : lights[l];
                    for (int k = 0; k < MaskBrightness.Length && !hit; k++)
                    {
                        float b = MaskBrightness[k];
                        hit = MaskWeight(tr * c.r * b, tg * c.g * b, tb * c.b * b) > .01f;
                    }
                }
                if (hit) hits++;
                if (hits >= stopAt * kept) return hits / (float)kept;
            }
            return hits / (float)kept;
        }

        /// <summary>
        /// Lane B558: the shader's ice + snow mask weight for the game's colour before the tone curve (texture × vertex
        /// light × material colour × colour scale), exactly as FloraLakeSurface.hlsl computes <c>iceW + snowW</c>.
        /// </summary>
        public static float MaskWeight(float r, float g, float b)
        {
            r = Mathf.Clamp01(Curve(r)); g = Mathf.Clamp01(Curve(g)); b = Mathf.Clamp01(Curve(b));
            float cMax = Mathf.Max(r, Mathf.Max(g, b)), cMin = Mathf.Min(r, Mathf.Min(g, b));
            float sat = (cMax - cMin) / Mathf.Max(cMax, 1e-3f);
            float luma = .299f * r + .587f * g + .114f * b;
            float cool = Smooth(-.02f, .06f, b - r);
            float ice = Smooth(.50f, .66f, sat) * (1 - Smooth(.30f, .46f, luma)) * cool;
            float snow = Smooth(.26f, .42f, luma) * (1 - Smooth(.56f, .70f, sat)) * cool;
            return ice + snow;
        }

        /// <summary>ClassicSurface.hlsl's tone curve.</summary>
        private static float Curve(float x) => Mathf.Min(x, .4f) * 2.1f + Mathf.Clamp(x, .4f, .58f) * 1.08f - .47f;

        /// <summary>The ground kinds a lake wears: ice, crystal floor, rock, snow banks and walls.</summary>
        public static bool IsLakeGround(SceneKind kind) =>
            kind == SceneKind.GroundIce || kind == SceneKind.GroundCrystal || kind == SceneKind.GroundRock
            || kind == SceneKind.Mound || kind == SceneKind.Wall;

        /// <summary>The texture's mean colour leans blue or lilac (ice or snow in the shade), not warm or green.</summary>
        public static bool IsCool(in FoliageMeasures m) => m.TextureMeasured && m.MeanB > m.MeanR + .01f && m.MeanB >= m.MeanG - .02f;

        /// <summary>
        /// Whether a material may carry the lake's deep cracks: cool ice or crystal ground. Which texels get them is the
        /// shader's call, per texel (the lake's dark saturated blue, level), never the texture's mean: the lake's big
        /// ground sheets paint snow and ice in one texture, often grey until the game's vertex colour tints them blue,
        /// so a mean-colour gate left the nearest ice uncracked and cut cracks off at the sheets' seams. Mounds, walls
        /// and blocks keep the sheen, sparkle and wind but no cracks.
        /// </summary>
        public static bool IsDeepIce(SceneKind kind, in FoliageMeasures m) =>
            (kind == SceneKind.GroundIce || kind == SceneKind.GroundCrystal) && IsCool(m);

        /// <summary>Deep cracks are whole up to this height above the nearest walk floor (world units, 10 = 1 m).</summary>
        internal const float DeepFullAboveFloor = 5f;

        /// <summary>
        /// No deep cracks from this height above the nearest walk floor (world units). The lake's own ice lies level with
        /// the floor walked on or below it (maca00's far lake 1.2 m under it); a snow ridge across the lake rises 2-4 m
        /// above it, its shaded faces the same dark blue as the ice (r8 masks: maca00's far ridge, a median 3.4 m up).
        /// </summary>
        internal const float DeepNoneAboveFloor = 20f;

        /// <summary>Within this distance of the walk floor (world units) ice tilted up to <see cref="DeepFlatNearUp"/> may crack.</summary>
        internal const float DeepFlatNear = 60f;

        /// <summary>From this distance of the walk floor (world units) only ice lying flat (<see cref="DeepFlatUp"/>) may.</summary>
        internal const float DeepFlatFar = 300f;

        /// <summary>The surface's up (normal y) ice near the walk floor needs to carry deep cracks: within about 28 degrees.</summary>
        internal const float DeepFlatNearUp = .88f;

        /// <summary>The surface's up (normal y) far ice needs to carry deep cracks: within about 10 degrees of level.</summary>
        internal const float DeepFlatUp = .985f;

        /// <summary>
        /// How much of the deep cracks a texel of deep ice may carry by where it lies against the room's walk floor (the
        /// shader's <c>LakeFloorFade</c>, from the walk-mesh floor field). The lake's cracks lie in its own ice, level
        /// with the floor walked on, so ground rising above it (a mountain's faces, a far ridge, a raised bank) keeps
        /// the sheen, sparkle and wind but no cracks; and the further from the floor, the flatter the ice must lie (a
        /// frozen lake is level to a degree or two, a mountain's foot or a far drift at the floor's height is not).
        /// Ice below the floor keeps them. <paramref name="away"/> is the distance from the walk floor, <paramref name="up"/>
        /// the surface normal's y.
        /// </summary>
        public static float DeepFloorFade(float aboveFloor, float away = 0f, float up = 1f)
        {
            if (float.IsNaN(aboveFloor)) return 1f;
            float height = 1f - Smooth(DeepFullAboveFloor, DeepNoneAboveFloor, aboveFloor);
            float need = Mathf.Lerp(DeepFlatNearUp, DeepFlatUp, Smooth(DeepFlatNear, DeepFlatFar, float.IsNaN(away) ? 0f : away));
            return height * Smooth(need - .02f, need + .005f, float.IsNaN(up) ? 1f : up);
        }

        private static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Lane B559 (lake-polish): the shipped strengths, the owner's "New, subtle" pick on the B548 gallery (deep ice,
        /// wind, snow). <c>--flora-lake=new</c> (or <c>1,1,1</c>) draws B548's full-strength look for A/B.
        /// </summary>
        public static readonly Vector3 DefaultStrengths = new Vector3(.6f, .55f, .65f);

        /// <summary>The lake's strengths for a value of <c>--flora-lake=</c> (deep ice, wind, snow; each 0..2).</summary>
        public static Vector3 ParseStrengths(string? value)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            switch (v)
            {
                case "subtle": return DefaultStrengths;
                case "new": return Vector3.one;
                case "strong": return new Vector3(1.45f, 1.6f, 1.35f);
                case "ice": return new Vector3(1f, 0f, 0f);
                case "wind": return new Vector3(0f, 1f, 0f);
                case "snow": return new Vector3(0f, 0f, 1f);
            }
            var parts = v.Split(',');
            if (parts.Length == 3
                && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float a)
                && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float b)
                && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float c)
                && float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c))
                return new Vector3(Mathf.Clamp(a, 0f, 2f), Mathf.Clamp(b, 0f, 2f), Mathf.Clamp(c, 0f, 2f));
            return DefaultStrengths;
        }

        /// <summary>
        /// Whether a value of <c>--flora-lake=</c> leaves the game's own surfaces (<c>off</c>, or <c>classic</c> for the
        /// Classic/B548/B559 A/B pictures; any case).
        /// </summary>
        public static bool IsOff(string? value)
        {
            var v = (value ?? "").Trim();
            return string.Equals(v, "off", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "classic", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether a value of <c>--flora-lake=</c> asks for the mask view (red ice, green snow, blue deep cracks).</summary>
        public static bool IsMaskView(string? value) => string.Equals((value ?? "").Trim(), "masks", StringComparison.OrdinalIgnoreCase);

        /// <summary>The strengths this run draws (<c>--flora-lake=subtle|new|strong|ice|wind|snow|a,b,c</c>; default <see cref="DefaultStrengths"/>, the subtle look).</summary>
        internal static Vector3 Strengths = ParseStrengths(GameSettings.Arg("flora-lake"));

        /// <summary>This run draws the masks instead of the look (<c>--flora-lake=masks</c>, for the census pictures).</summary>
        internal static bool MaskView = IsMaskView(GameSettings.Arg("flora-lake"));

        /// <summary>
        /// Whether a value of <c>--flora-lake=</c> asks for the place view: each deep-ice texel by where it lies against the
        /// walk floor (red its height above it over 5 m, green its distance from it over 40 m, blue its tilt from level),
        /// the rest grey. It shows why a texel keeps or loses its cracks.
        /// </summary>
        public static bool IsPlaceView(string? value) => string.Equals((value ?? "").Trim(), "place", StringComparison.OrdinalIgnoreCase);

        /// <summary>This run draws the place view (<c>--flora-lake=place</c>).</summary>
        internal static bool PlaceView = IsPlaceView(GameSettings.Arg("flora-lake"));

        /// <summary>
        /// Lane B558: <c>--lake-cuts=off</c> draws the long crack's veil and the warp's fine octaves at every distance, as
        /// before the lane's cost cuts (a developer A/B; the shader reads <c>_FloraLakeView.w</c>).
        /// </summary>
        internal static bool CutsOff = string.Equals(GameSettings.Arg("lake-cuts"), "off", StringComparison.OrdinalIgnoreCase);

        public Material? CreateCopy(Material classic, int triangles, bool deepIce)
        {
            if (_shader == null) return null;
            var copy = new Material(_shader) { name = classic.name + " (lake)", hideFlags = HideFlags.DontSave };
            copy.CopyPropertiesFromMaterial(classic);
            copy.shaderKeywords = classic.shaderKeywords;
            copy.renderQueue = classic.renderQueue;
            copy.SetShaderPassEnabled("ShadowCaster", classic.GetShaderPassEnabled("ShadowCaster"));
            copy.SetVector(MatId, new Vector4(deepIce ? 1f : 0f, 0f, 0f, 0f));
            _created.Add(copy);
            MaterialCount++;
            if (deepIce) DeepCount++;
            TriangleCount += triangles;
            return copy;
        }

        /// <summary>
        /// The lake's globals: master strength by the foliage quality (0 while off), then deep ice, wind and snow; and
        /// whether the room's walk-mesh floor field is uploaded (<paramref name="hasFloorField"/>: the moss's
        /// <c>_FloraWalkField</c>, which lake rooms upload too), so deep cracks keep to the floor's height.
        /// </summary>
        public void UpdateGlobals(bool enabled, FoliageQuality quality, bool hasFloorField)
        {
            float master = !enabled || quality == FoliageQuality.Off || MaterialCount == 0 ? 0f : (quality == FoliageQuality.High ? 1f : .8f);
            var s = Strengths;
            Shader.SetGlobalVector(ParamsId, new Vector4(master, s.x, s.y, s.z));
            Shader.SetGlobalVector(ViewId, new Vector4(MaskView && master > 0f ? 1f : 0f, hasFloorField ? 1f : 0f, PlaceView && master > 0f ? 1f : 0f, CutsOff ? 1f : 0f));
        }

        public void Clear()
        {
            for (int i = 0; i < _created.Count; i++)
                if (_created[i] != null) CoreUtils.Destroy(_created[i]);
            _created.Clear();
            MaterialCount = 0;
            DeepCount = 0;
            TriangleCount = 0;
        }

        public void Dispose() => Clear();
    }
}
