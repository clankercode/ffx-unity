using System;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime.Looks.Upscale
{
    /// <summary>GPU upscaler algorithm.</summary>
    public enum UpscalerKind
    {
        Off = 0,
        Lanczos = 1,
        Fsr1 = 2,
        Nis = 3,
        Anime4k = 4,
    }

    /// <summary>What the chosen upscaler applies to.</summary>
    public enum UpscaleScope
    {
        MoviesOnly = 0,
        MoviesAndGame = 1,
    }

    /// <summary>Anime4K CNN model size (bloc97 v3.2 x2 S vs M).</summary>
    public enum Anime4kVariant
    {
        Fast = 0,
        Quality = 1,
    }

    /// <summary>
    /// Settings for the Upscalers section under Settings › Graphics. JSON-friendly (serialized inside UserSettings).
    /// </summary>
    [Serializable]
    public sealed class UpscaleSettings
    {
        public static readonly string[] UpscalerNames =
        {
            "Off (bilinear)",
            "Lanczos",
            "AMD FSR 1",
            "NVIDIA NIS",
            "Anime4K",
        };

        public static readonly string[] ScopeNames =
        {
            "Movies only",
            "Movies and the game",
        };

        public static readonly string[] Anime4kVariantNames =
        {
            "Fast (S)",
            "Quality (M)",
        };

        /// <summary>Maximum RCAS sharpness stops (matches Unity Core RP FSRUtils.kMaxSharpnessStops).</summary>
        public const float FsrMaxSharpnessStops = 2.5f;

        /// <summary>Default sharpness (0..1) for FSR 1 RCAS and NVIDIA NIS.</summary>
        public const float DefaultSharpness = 0.8f;

        /// <summary>Default upscaler for movies: AMD FSR 1 (EASU + RCAS, 80% sharpness, Movies only).</summary>
        public const UpscalerKind DefaultKind = UpscalerKind.Fsr1;

        public UpscalerKind Kind = DefaultKind;
        public float Sharpness = DefaultSharpness;
        public Anime4kVariant Anime4kQuality = Anime4kVariant.Fast;
        public UpscaleScope Scope = UpscaleScope.MoviesOnly;

        public static bool UsesSharpness(UpscalerKind kind) =>
            kind == UpscalerKind.Fsr1 || kind == UpscalerKind.Nis;

        public static bool UsesAnime4kVariant(UpscalerKind kind) =>
            kind == UpscalerKind.Anime4k;

        public bool AppliesToMovies => Kind != UpscalerKind.Off;
        public bool AppliesToGame => Kind != UpscalerKind.Off && Scope == UpscaleScope.MoviesAndGame;

        public string ShortName => UpscalerNames[Mathf.Clamp((int)Kind, 0, UpscalerNames.Length - 1)];

        public void Clamp()
        {
            if (Kind < UpscalerKind.Off || Kind > UpscalerKind.Anime4k) Kind = DefaultKind;
            if (float.IsNaN(Sharpness) || float.IsInfinity(Sharpness)) Sharpness = DefaultSharpness;
            Sharpness = Mathf.Clamp01(Sharpness);
            if (Anime4kQuality != Anime4kVariant.Fast && Anime4kQuality != Anime4kVariant.Quality)
                Anime4kQuality = Anime4kVariant.Fast;
            if (Scope != UpscaleScope.MoviesOnly && Scope != UpscaleScope.MoviesAndGame)
                Scope = UpscaleScope.MoviesOnly;
        }

        public UpscaleSettings Clone()
        {
            return new UpscaleSettings
            {
                Kind = Kind,
                Sharpness = Sharpness,
                Anime4kQuality = Anime4kQuality,
                Scope = Scope,
            };
        }

        /// <summary>
        /// Returns a copy with command-line overrides applied for one run:
        /// --upscaler=off|bilinear|lanczos|fsr|fsr1|nis|anime4k|anime4k-s|anime4k-m
        /// --upscaler-sharpness=0..1
        /// --upscaler-variant=fast|quality|s|m
        /// --upscale-game (flag) or --upscale-game=on|off
        /// </summary>
        public UpscaleSettings WithOverrides(Func<string, string> arg, Func<string, bool> flag)
        {
            var copy = Clone();
            string upscalerArg = arg != null ? arg("upscaler") : null;
            if (TryParseKind(upscalerArg, out var parsedKind, out var parsedVariant))
            {
                copy.Kind = parsedKind;
                if (parsedVariant.HasValue) copy.Anime4kQuality = parsedVariant.Value;
            }

            string sharpArg = arg != null ? arg("upscaler-sharpness") : null;
            if (sharpArg != null && float.TryParse(sharpArg, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSharp)
                && !float.IsNaN(parsedSharp) && !float.IsInfinity(parsedSharp))
            {
                copy.Sharpness = Mathf.Clamp01(parsedSharp);
            }

            string variantArg = arg != null ? arg("upscaler-variant") : null;
            if (TryParseVariant(variantArg, out var variant))
            {
                copy.Anime4kQuality = variant;
            }

            if (flag != null && flag("upscale-game"))
            {
                copy.Scope = UpscaleScope.MoviesAndGame;
            }
            else if (arg != null && arg("upscale-game") is string gameArg)
            {
                if (TryParseBool(gameArg, out bool upscaleGame))
                    copy.Scope = upscaleGame ? UpscaleScope.MoviesAndGame : UpscaleScope.MoviesOnly;
            }

            copy.Clamp();
            return copy;
        }

        public static bool TryParseKind(string value, out UpscalerKind kind, out Anime4kVariant? variant)
        {
            kind = UpscalerKind.Off;
            variant = null;
            if (string.IsNullOrEmpty(value)) return false;
            switch (value.Trim().ToLowerInvariant())
            {
                case "off":
                case "none":
                case "bilinear":
                    kind = UpscalerKind.Off;
                    return true;
                case "lanczos":
                case "lanczos2":
                case "bicubic":
                    kind = UpscalerKind.Lanczos;
                    return true;
                case "fsr":
                case "fsr1":
                case "fsr-1":
                case "amd-fsr":
                case "amd-fsr1":
                    kind = UpscalerKind.Fsr1;
                    return true;
                case "nis":
                case "nvidia":
                case "nvidia-nis":
                    kind = UpscalerKind.Nis;
                    return true;
                case "anime4k":
                case "a4k":
                    kind = UpscalerKind.Anime4k;
                    return true;
                case "anime4k-s":
                case "anime4k-fast":
                case "a4k-s":
                    kind = UpscalerKind.Anime4k;
                    variant = Anime4kVariant.Fast;
                    return true;
                case "anime4k-m":
                case "anime4k-quality":
                case "a4k-m":
                    kind = UpscalerKind.Anime4k;
                    variant = Anime4kVariant.Quality;
                    return true;
                default:
                    return false;
            }
        }

        public static bool TryParseVariant(string value, out Anime4kVariant variant)
        {
            variant = Anime4kVariant.Fast;
            if (string.IsNullOrEmpty(value)) return false;
            switch (value.Trim().ToLowerInvariant())
            {
                case "fast":
                case "s":
                case "small":
                    variant = Anime4kVariant.Fast;
                    return true;
                case "quality":
                case "m":
                case "medium":
                    variant = Anime4kVariant.Quality;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryParseBool(string value, out bool result)
        {
            result = false;
            if (string.IsNullOrEmpty(value)) return false;
            switch (value.Trim().ToLowerInvariant())
            {
                case "on":
                case "true":
                case "1":
                case "yes":
                    result = true;
                    return true;
                case "off":
                case "false":
                case "0":
                case "no":
                    result = false;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Returns true when destination is strictly larger than source in at least one axis.</summary>
        public static bool ShouldUpscale(int srcWidth, int srcHeight, int dstWidth, int dstHeight)
        {
            return srcWidth > 0 && srcHeight > 0 && dstWidth > 0 && dstHeight > 0
                && (dstWidth > srcWidth || dstHeight > srcHeight);
        }

        /// <summary>
        /// Lane B395, named rule "2D screens at native resolution": a room with no 3D map is not upscaled. Menus and
        /// other UI Toolkit screens already draw at native resolution; this is the game picture under them. A 3D map
        /// room, including the airship NavMap, is not a 2D screen.
        /// </summary>
        public static bool SkipGameUpscale(bool has3dMap) => !has3dMap;

        /// <summary>The render scale a room should use: 1 on a 2D screen, the setting on a 3D map room.</summary>
        public static float EffectiveRenderScale(float renderScale, bool has3dMap) =>
            SkipGameUpscale(has3dMap) ? 1f : renderScale;

        /// <summary>
        /// Returns true when Anime4K's native 2x Depth-to-Space output (<c>2*src</c>) does not match
        /// (<paramref name="dstWidth"/>, <paramref name="dstHeight"/>) and needs a sharp Lanczos-2 resample pass.
        /// </summary>
        public static bool Anime4kNeedsResample(int srcWidth, int srcHeight, int dstWidth, int dstHeight)
        {
            return dstWidth != srcWidth * 2 || dstHeight != srcHeight * 2;
        }

        /// <summary>
        /// Computes the pixel size of a 16:9 movie rectangle fitted inside a display of size
        /// (<paramref name="displayWidth"/>, <paramref name="displayHeight"/>), matching MovieView.Resize.
        /// </summary>
        public static Vector2Int MovieTargetSize(int displayWidth, int displayHeight)
        {
            if (displayWidth <= 0 || displayHeight <= 0) return Vector2Int.zero;
            float w = Mathf.Min(displayWidth, displayHeight * (16f / 9f));
            int pw = Mathf.Max(1, Mathf.RoundToInt(w));
            int ph = Mathf.Max(1, Mathf.RoundToInt(w * (9f / 16f)));
            return new Vector2Int(pw, ph);
        }

        /// <summary>
        /// Computes AMD FSR 1 EASU constants (matching FsrEasuCon in ffx_fsr1.hlsl and Unity FSRUtils).
        /// </summary>
        public static void ComputeFsrEasuConstants(
            int srcWidth, int srcHeight, int dstWidth, int dstHeight,
            out Vector4 con0, out Vector4 con1, out Vector4 con2, out Vector4 con3)
        {
            float sw = Mathf.Max(1, srcWidth);
            float sh = Mathf.Max(1, srcHeight);
            float dw = Mathf.Max(1, dstWidth);
            float dh = Mathf.Max(1, dstHeight);

            con0 = new Vector4(
                sw / dw,
                sh / dh,
                0.5f * sw / dw - 0.5f,
                0.5f * sh / dh - 0.5f);
            con1 = new Vector4(
                1.0f / sw,
                1.0f / sh,
                1.0f / sw,
                -1.0f / sh);
            con2 = new Vector4(
                -1.0f / sw,
                2.0f / sh,
                1.0f / sw,
                2.0f / sh);
            con3 = new Vector4(
                0.0f,
                4.0f / sh,
                0.0f,
                0.0f);
        }

        /// <summary>
        /// Computes AMD FSR 1 RCAS constant vector from linear sharpness in [0, 1] (0 least sharp, 1 most sharp),
        /// matching FsrRcasCon in ffx_fsr1.hlsl and Unity FSRUtils.SetRcasConstantsLinear.
        /// </summary>
        public static Vector4 ComputeFsrRcasConstants(float sharpnessLinear)
        {
            float clamped = Mathf.Clamp01(sharpnessLinear);
            float stops = (1.0f - clamped) * FsrMaxSharpnessStops;
            float linear = Mathf.Pow(2.0f, -stops);
            ushort half = Mathf.FloatToHalf(linear);
            int packed = half | (half << 16);
            float packedFloat = BitConverter.Int32BitsToSingle(packed);
            return new Vector4(linear, packedFloat, 0.0f, 0.0f);
        }

        /// <summary>Packs settings into a value equality tuple for change detection without allocation.</summary>
        public int StateHash()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)Kind;
                h = h * 31 + Mathf.RoundToInt(Sharpness * 1000f);
                h = h * 31 + (int)Anime4kQuality;
                h = h * 31 + (int)Scope;
                return h;
            }
        }
    }
}
