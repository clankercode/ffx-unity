// FFXU (lane B63, anti-aliasing): lazy material and SMAA lookup-texture loader.
#nullable enable
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AntiAliasing
{
    /// <summary>
    /// Lazily loads the FXAA and SMAA materials from <c>Resources/</c> and borrows URP's built-in SMAA area/search
    /// lookup textures from the loaded <see cref="PostProcessData"/> asset referenced by the active URP renderer.
    /// </summary>
    internal static class AntiAliasingResources
    {
        private static bool _shadersLoaded;
        private static int _lutSearchAttempts;
        private const int MaxLutSearchAttempts = 4;
        private static Material? _fxaa;
        private static Material? _smaa;
        private static Texture2D? _smaaAreaTex;
        private static Texture2D? _smaaSearchTex;
        private static GraphicsFormat _smaaEdgeFormat = GraphicsFormat.None;

        public static readonly int IdSource = Shader.PropertyToID("_AaSource");
        public static readonly int IdSourceSize = Shader.PropertyToID("_AaSourceSize");
        public static readonly int IdInputLinear = Shader.PropertyToID("_AaInputLinear");
        public static readonly int IdBlendTex = Shader.PropertyToID("_AaBlendTex");
        public static readonly int IdAreaTex = Shader.PropertyToID("_AaAreaTex");
        public static readonly int IdSearchTex = Shader.PropertyToID("_AaSearchTex");
        public static readonly int IdMetrics = Shader.PropertyToID("_AaMetrics");

        public static Material? Fxaa { get { EnsureShaders(); return _fxaa; } }
        public static Material? Smaa { get { EnsureShaders(); return _smaa; } }
        public static Texture2D? SmaaAreaTex { get { EnsureSmaaLuts(); return _smaaAreaTex; } }
        public static Texture2D? SmaaSearchTex { get { EnsureSmaaLuts(); return _smaaSearchTex; } }

        /// <summary>Best supported render-target format for SMAA's 2-channel edge texture.</summary>
        public static GraphicsFormat SmaaEdgeFormat
        {
            get
            {
                if (_smaaEdgeFormat == GraphicsFormat.None)
                {
                    _smaaEdgeFormat = SystemInfo.IsFormatSupported(GraphicsFormat.R8G8_UNorm, GraphicsFormatUsage.Render)
                        ? GraphicsFormat.R8G8_UNorm
                        : GraphicsFormat.R8G8B8A8_UNorm;
                }
                return _smaaEdgeFormat;
            }
        }

        /// <summary>True when sampling <paramref name="format"/> in HLSL yields linear values.</summary>
        public static bool IsLinearSampled(GraphicsFormat format) =>
            GraphicsFormatUtility.IsSRGBFormat(format)
            || GraphicsFormatUtility.IsFloatFormat(format)
            || GraphicsFormatUtility.IsHalfFormat(format);

        public static bool IsSupported(AntiAliasingMode mode)
        {
            switch (mode)
            {
                case AntiAliasingMode.Off:
                    return true;
                case AntiAliasingMode.Fxaa:
                    EnsureShaders();
                    return _fxaa != null;
                case AntiAliasingMode.Smaa:
                    EnsureShaders();
                    EnsureSmaaLuts();
                    return _smaa != null && _smaaAreaTex != null && _smaaSearchTex != null;
                case AntiAliasingMode.Msaa2x:
                case AntiAliasingMode.Msaa4x:
                    return AntiAliasingSettings.MsaaSupported;
                default:
                    return false;
            }
        }

        private static void EnsureShaders()
        {
            if (_shadersLoaded) return;
            _shadersLoaded = true;
            _fxaa = LoadMaterial("FfxuFxaa");
            _smaa = LoadMaterial("FfxuSmaa");
        }

        private static void EnsureSmaaLuts()
        {
            if (_smaaAreaTex != null && _smaaSearchTex != null) return;
            if (_lutSearchAttempts >= MaxLutSearchAttempts) return;
            if (GraphicsSettings.currentRenderPipeline != null) _lutSearchAttempts++;
            // PC_Renderer.asset holds a serialized reference to URP's PostProcessData asset, so it is always
            // loaded in memory alongside the active pipeline without duplicating the binary LUT files.
            var all = Resources.FindObjectsOfTypeAll<PostProcessData>();
            for (int i = 0; i < all.Length; i++)
            {
                var tex = all[i]?.textures;
                if (tex != null && tex.smaaAreaTex != null && tex.smaaSearchTex != null)
                {
                    _smaaAreaTex = tex.smaaAreaTex;
                    _smaaSearchTex = tex.smaaSearchTex;
                    return;
                }
            }
        }

        private static Material? LoadMaterial(string resourceName)
        {
            var shader = Resources.Load<Shader>(resourceName);
            if (shader == null || !shader.isSupported) return null;
            return new Material(shader) { name = resourceName, hideFlags = HideFlags.HideAndDontSave };
        }
    }
}
