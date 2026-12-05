// FFXU (lane R7, shadows): the Shadows setting's levels, the casters and receivers, and the light that casts.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Settings › Graphics › Shadows (<see cref="UserSettings.Shadows"/>, <c>--shadows=off|low|high</c>). Never on in the
    /// Classic look (<c>--look=classic</c>): there the light casts nothing, no renderer is a caster, the keyword is off.
    /// </summary>
    public static class ShadowSettings
    {
        /// <summary>The level drawn now (Off in Classic, whatever the setting says).</summary>
        public static ShadowLevel Quality { get; private set; }
        public static bool On => Quality != ShadowLevel.Off;

        /// <summary>The level for a setting value under a look: Classic is always Off.</summary>
        public static ShadowLevel Effective(int setting, bool classic) =>
            classic ? ShadowLevel.Off : (ShadowLevel)Mathf.Clamp(setting, 0, 2);

        public static string Label(int setting, bool classic, bool commandLine) => classic
            ? "Off (Classic look)"
            : ((ShadowLevel)Mathf.Clamp(setting, 0, 2)).ToString() + (commandLine ? " (this run)" : "");

        /// <summary>The pipeline values of a level (the asset's runtime copy).</summary>
        public readonly struct Level
        {
            public readonly int Resolution, Cascades;
            public readonly float Distance;
            public readonly SoftShadowQuality Soft;
            public Level(int resolution, int cascades, float distance, SoftShadowQuality soft)
            { Resolution = resolution; Cascades = cascades; Distance = distance; Soft = soft; }
        }

        /// <summary>Low and High (game units: a person is about 18 tall).</summary>
        public static Level For(ShadowLevel q) => q == ShadowLevel.High
            ? new Level(2048, 4, 900, SoftShadowQuality.High)
            : new Level(1024, 2, 500, SoftShadowQuality.Low);

        /// <summary>Whether a level needs the pipeline asset changed (a runtime copy; Off changes nothing).</summary>
        public static bool ChangesPipeline(UserSettings s) => Effective(s.Shadows, GameSettings.ForceClassic) != ShadowLevel.Off;

        /// <summary>The shipped URP asset's shadow fields, restored when switching back to Off.</summary>
        private readonly struct PipelineShadows
        {
            public readonly int Resolution, Cascades;
            public readonly float Distance, Cascade2Split, CascadeBorder, DepthBias, NormalBias;
            public readonly Vector3 Cascade4Split;
            public PipelineShadows(UniversalRenderPipelineAsset u)
            {
                Resolution = u.mainLightShadowmapResolution;
                Cascades = u.shadowCascadeCount;
                Distance = u.shadowDistance;
                Cascade2Split = u.cascade2Split;
                Cascade4Split = u.cascade4Split;
                CascadeBorder = u.cascadeBorder;
                DepthBias = u.shadowDepthBias;
                NormalBias = u.shadowNormalBias;
            }
            public void Restore(UniversalRenderPipelineAsset u)
            {
                u.mainLightShadowmapResolution = Resolution;
                u.shadowCascadeCount = Cascades;
                u.shadowDistance = Distance;
                u.cascade2Split = Cascade2Split;
                u.cascade4Split = Cascade4Split;
                u.cascadeBorder = CascadeBorder;
                u.shadowDepthBias = DepthBias;
                u.shadowNormalBias = NormalBias;
            }
        }
        private static PipelineShadows? _shipped;

        /// <summary>
        /// Applies the level: the runtime copy of the pipeline asset (<paramref name="urp"/>, null while none was made:
        /// Off) gets the level's size, cascades and distance, and restores its shipped values on Off. The light and the
        /// keyword follow in <see cref="ShadowView"/> (Off turns them off immediately).
        /// </summary>
        public static void Apply(UserSettings s, UniversalRenderPipelineAsset? urp)
        {
            Quality = Effective(s.Shadows, GameSettings.ForceClassic);
            if (urp != null) _shipped ??= new PipelineShadows(urp);
            if (Quality == ShadowLevel.Off)
            {
                if (urp != null && _shipped.HasValue) _shipped.Value.Restore(urp);
                ShadowView.ApplyOff();
                return;
            }
            if (urp == null) return;
            var l = For(Quality);
            urp.mainLightShadowmapResolution = l.Resolution;
            urp.shadowCascadeCount = l.Cascades;
            urp.shadowDistance = l.Distance;
            urp.cascade2Split = .2f;
            urp.cascade4Split = new Vector3(.067f, .2f, .467f);
            urp.cascadeBorder = .1f;
            urp.shadowDepthBias = 1f;
            urp.shadowNormalBias = 1f;
            Soft = l.Soft;
        }

        internal static SoftShadowQuality Soft { get; private set; } = SoftShadowQuality.High;

        // ---- casters and receivers (ClassicLibrary calls these) ------------------------------------------------------

        private static readonly int Receive = Shader.PropertyToID("_ShadowReceive");

        /// <summary>
        /// A classic material: receives (map surfaces drawn opaque or cut out, and characters) and casts (opaque or cut
        /// out, of characters and the map's objects). Blended materials (glows, shafts, the baked shadow films, cloth
        /// fringes drawn blended) neither cast nor receive. Classic: nothing.
        /// </summary>
        public static void Material(Material m, string kind)
        {
            bool solid = Mathf.Approximately(m.GetFloat("_SrcBlend"), (float)BlendMode.One)
                && Mathf.Approximately(m.GetFloat("_DstBlend"), (float)BlendMode.Zero);
            bool used = !GameSettings.ForceClassic && solid && (kind == "chr" || kind == "map");
            if (m.HasProperty(Receive)) m.SetFloat(Receive, used ? 1 : 0);
            m.SetShaderPassEnabled("ShadowCaster", used);
        }

        /// <summary>
        /// A classic renderer: characters, fiends and their weapons cast, and the map's objects (a part with an object
        /// id); the map's fixed geometry does not (its shade is baked; README "Casters"). Unity's own receive flag is
        /// unused (the classic shaders read <c>_ShadowReceive</c>).
        /// </summary>
        public static void Renderer(Renderer r, string kind, long? objectId)
        {
            bool casts = !GameSettings.ForceClassic && (kind == "chr" || kind == "map" && objectId.HasValue);
            r.shadowCastingMode = casts ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (casts && kind == "map") MapCandidates++;
        }

        /// <summary>A map part casts only when it is prop-sized: its placed bounds under this many game units across
        /// (a person is about 18). Every map part carries an object id, cliffs and walls included; their shade is baked.</summary>
        public const float PropSize = 45;
        internal static int MapCandidates;

        /// <summary>Once a room is placed: map parts bigger than <see cref="PropSize"/> stop casting (returns those kept).</summary>
        public static int TrimMapCasters(out int dropped)
        {
            dropped = 0;
            int kept = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (r.shadowCastingMode == ShadowCastingMode.Off) continue;
                var m = r.sharedMaterial;
                if (m == null || m.shader == null || m.shader.name != "FFXU/Classic/Map") continue;
                var size = r.bounds.size;
                if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) > PropSize) { r.shadowCastingMode = ShadowCastingMode.Off; dropped++; }
                else kept++;
            }
            return kept;
        }
    }
}
