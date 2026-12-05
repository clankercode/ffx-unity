// FFXU (lane B63, anti-aliasing): anti-aliasing modes, parsing, clamping, and Classic-look rule.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.AntiAliasing
{
    /// <summary>
    /// Anti-aliasing mode for the 3D world in Remastered. Classic (<c>--look=classic</c>) always forces <see cref="Off"/>.
    /// Integer values map directly to <see cref="UserSettings.AntiAliasing"/>.
    /// </summary>
    public enum AntiAliasingMode
    {
        Off = 0,
        Fxaa = 1,
        Smaa = 2,
        Msaa2x = 3,
        Msaa4x = 4,
    }

    /// <summary>
    /// Settings helpers for Settings › Graphics › Anti-aliasing (<see cref="UserSettings.AntiAliasing"/>,
    /// <c>--aa=off|fxaa|smaa|msaa2|msaa4</c>). Remastered only: Classic keeps the game's picture unchanged.
    /// </summary>
    public static class AntiAliasingSettings
    {
        public static readonly string[] ModeNames =
        {
            "Off",
            "FXAA",
            "SMAA",
            "MSAA 2×",
            "MSAA 4×",
        };

        /// <summary>Maximum valid enum value for clamping persisted settings.</summary>
        public const int MaxMode = (int)AntiAliasingMode.Msaa4x;

        /// <summary>Number of selectable modes in the Settings row.</summary>
        public static int ModeCount => ModeNames.Length;

        /// <summary>
        /// True when hardware MSAA depth+stencil resolve is available so depth-sampling look passes
        /// (<c>GroundShadowView</c>, <c>Footprints</c>, <c>UnderwaterRuntime</c>) stay intact under MSAA.
        /// Matches URP's <c>RenderingUtils.MultisampleDepthResolveSupported()</c>.
        /// </summary>
        public static bool SupportsMsaa(bool resolveDepth, bool resolveStencil, RuntimePlatform platform) =>
            resolveDepth && resolveStencil
            && platform != RuntimePlatform.OSXPlayer && platform != RuntimePlatform.OSXEditor;

        /// <summary>Whether MSAA 2×/4× works with all FFXU look passes on the active graphics device.</summary>
        public static bool MsaaSupported =>
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
            && SupportsMsaa(SystemInfo.supportsMultisampleResolveDepth, SystemInfo.supportsMultisampleResolveStencil, Application.platform);

        /// <summary>Number of modes offered in Settings › Graphics › Anti-aliasing on this device.</summary>
        public static int AvailableModeCount(bool msaaSupported) => msaaSupported ? ModeCount : 3;

        /// <summary>Maps MSAA modes to <see cref="AntiAliasingMode.Smaa"/> when hardware depth resolve is unavailable.</summary>
        public static AntiAliasingMode ResolveForDevice(AntiAliasingMode mode, bool msaaSupported) =>
            !msaaSupported && MsaaSampleCount(mode) > 1 ? AntiAliasingMode.Smaa : mode;

        /// <summary>
        /// Steps the saved setting by <paramref name="delta"/> (+1 / -1) starting from its resolved index on the
        /// current device, so stepping a saved MSAA choice on OpenGL Core moves cleanly from SMAA to Off / FXAA.
        /// </summary>
        public static int Step(int setting, int delta, bool msaaSupported)
        {
            int count = AvailableModeCount(msaaSupported);
            int cur = (int)ResolveForDevice((AntiAliasingMode)Clamp(setting), msaaSupported);
            int dir = delta < 0 ? -1 : 1;
            return (cur + dir + count) % count;
        }

        /// <summary>Default mode in Remastered (chosen after measuring pictures and cost).</summary>
        public const AntiAliasingMode DefaultMode = AntiAliasingMode.Smaa;

        /// <summary>Clamps a raw integer setting value into the valid mode range.</summary>
        public static int Clamp(int value) => Mathf.Clamp(value, 0, MaxMode);

        /// <summary>Returns the effective mode for a setting under the active look: Classic is always Off.</summary>
        public static AntiAliasingMode Effective(int setting, bool classic) =>
            classic ? AntiAliasingMode.Off : (AntiAliasingMode)Clamp(setting);

        /// <summary>Returns the hardware MSAA sample count (1, 2, or 4) required by <paramref name="mode"/>.</summary>
        public static int MsaaSampleCount(AntiAliasingMode mode)
        {
            switch (mode)
            {
                case AntiAliasingMode.Msaa2x: return 2;
                case AntiAliasingMode.Msaa4x: return 4;
                default: return 1;
            }
        }

        /// <summary>True when <paramref name="mode"/> runs a full-screen pass on <see cref="LookPasses"/>.</summary>
        public static bool UsesPostPass(AntiAliasingMode mode) =>
            mode == AntiAliasingMode.Fxaa || mode == AntiAliasingMode.Smaa;

        /// <summary>Display name for <paramref name="mode"/>.</summary>
        public static string NameOf(AntiAliasingMode mode) =>
            ModeNames[Clamp((int)mode)];

        /// <summary>Label for Settings › Graphics › Anti-aliasing.</summary>
        public static string Label(int setting, bool classic, bool commandLine, bool msaaSupported = true)
        {
            if (classic) return "Off (Classic look)";
            var requested = (AntiAliasingMode)Clamp(setting);
            var resolved = ResolveForDevice(requested, msaaSupported);
            string suffix = commandLine ? " (this run)" : "";
            return resolved != requested
                ? $"{NameOf(resolved)} (MSAA unavailable){suffix}"
                : $"{NameOf(resolved)}{suffix}";
        }

        /// <summary>Parses a <c>--aa=...</c> value; returns false for null, empty, or unknown tokens.</summary>
        public static bool TryParse(string? value, out AntiAliasingMode mode)
        {
            mode = AntiAliasingMode.Off;
            if (string.IsNullOrWhiteSpace(value)) return false;
            switch (value.Trim().ToLowerInvariant())
            {
                case "off":
                case "none":
                case "0":
                case "false":
                    mode = AntiAliasingMode.Off;
                    return true;
                case "fxaa":
                case "1":
                    mode = AntiAliasingMode.Fxaa;
                    return true;
                case "smaa":
                case "2":
                    mode = AntiAliasingMode.Smaa;
                    return true;
                case "msaa2":
                case "msaa2x":
                case "2x":
                case "msaa-2":
                case "msaa-2x":
                    mode = AntiAliasingMode.Msaa2x;
                    return true;
                case "msaa4":
                case "msaa4x":
                case "4x":
                case "msaa-4":
                case "msaa-4x":
                    mode = AntiAliasingMode.Msaa4x;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Parses <paramref name="value"/> or returns <paramref name="fallback"/> when absent or invalid.</summary>
        public static AntiAliasingMode Parse(string? value, AntiAliasingMode fallback) =>
            TryParse(value, out var parsed) ? parsed : fallback;

        /// <summary>Short CLI slug for logs and screenshot filenames.</summary>
        public static string Slug(AntiAliasingMode mode)
        {
            switch (mode)
            {
                case AntiAliasingMode.Fxaa: return "fxaa";
                case AntiAliasingMode.Smaa: return "smaa";
                case AntiAliasingMode.Msaa2x: return "msaa2";
                case AntiAliasingMode.Msaa4x: return "msaa4";
                default: return "off";
            }
        }
    }
}
