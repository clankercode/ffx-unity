// FFXU (lane B63, anti-aliasing): live AA state bridging Settings/CLI, URP MSAA, ClassicCamera, and AntiAliasingPass.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AntiAliasing
{
    /// <summary>
    /// Process-wide live anti-aliasing state. Applies changes immediately without reloading or blanking frames:
    /// full-screen modes (FXAA, SMAA) register <see cref="AntiAliasingPass"/> on <see cref="LookPasses"/>;
    /// MSAA modes (2×, 4×) set <c>allowMSAA</c> on <see cref="StateView3D.ClassicCamera"/> and <c>msaaSampleCount</c>
    /// on the runtime copy of the URP asset. In the Classic look (<see cref="LiveLook"/>), AA is always Off; lane B67:
    /// <see cref="Apply"/> runs again on a look switch, so the mode follows on the frame of the press.
    /// </summary>
    public static class AntiAliasingRuntime
    {
        private static AntiAliasingMode _configured = AntiAliasingMode.Off;
        private static AntiAliasingMode? _override;
        private static UniversalRenderPipelineAsset? _runtimeUrp;
        private static bool _loggedMsaaFallback;
        private static bool _hasLastActive;
        private static AntiAliasingMode _lastActive;

        /// <summary>Effective AA mode currently active (always Off in Classic; falls back to SMAA if MSAA depth resolve is unsupported).</summary>
        public static AntiAliasingMode ActiveMode
        {
            get
            {
                if (LiveLook.Classic) return AntiAliasingMode.Off;
                var wanted = _override ?? _configured;
                return AntiAliasingSettings.ResolveForDevice(wanted, AntiAliasingSettings.MsaaSupported);
            }
        }

        /// <summary>Hardware MSAA sample count (1, 2, or 4) for the active mode.</summary>
        public static int MsaaSamples => AntiAliasingSettings.MsaaSampleCount(ActiveMode);

        /// <summary>Fired whenever <see cref="ActiveMode"/> changes.</summary>
        public static event Action<AntiAliasingMode>? Changed;

        /// <summary>True when <paramref name="s"/> requires the runtime copy of the URP asset for MSAA.</summary>
        public static bool ChangesPipeline(UserSettings s)
        {
            if (LiveLook.Classic) return false;
            var wanted = _override ?? AntiAliasingSettings.Effective(s.AntiAliasing, false);
            var mode = AntiAliasingSettings.ResolveForDevice(wanted, AntiAliasingSettings.MsaaSupported);
            return AntiAliasingSettings.MsaaSampleCount(mode) > 1;
        }

        private static readonly int ApplySlot = LiveLookProfile.Register("FFXU.LiveLook.AntiAliasing");

        /// <summary>Applies user/CLI settings and updates the URP runtime copy, ClassicCamera, and LookPasses.</summary>
        public static void Apply(UserSettings s, UniversalRenderPipelineAsset? urp)
        {
            using (LiveLookProfile.Enter(ApplySlot))
            {
                if (urp != null) _runtimeUrp = urp;
                _configured = AntiAliasingSettings.Effective(s.AntiAliasing, false);
                ApplyActive(urp ?? _runtimeUrp);
            }
        }

        /// <summary>
        /// Sets or clears a temporary runtime override (used by <c>--selftest-aa</c> without touching saved prefs).
        /// Calls through <paramref name="ensurePipeline"/> when MSAA requires a runtime copy of the URP asset.
        /// </summary>
        internal static void SetOverride(AntiAliasingMode? mode, Action<UserSettings>? ensurePipeline = null)
        {
            _override = mode;
            if (ensurePipeline != null)
            {
                ensurePipeline(UserSettings.Effective());
                return;
            }
            ApplyActive(_runtimeUrp);
        }

        /// <summary>Synchronises <paramref name="camera"/>'s <c>allowMSAA</c> with the active mode.</summary>
        public static void SyncCamera(Camera? camera)
        {
            if (camera == null) return;
            bool wantMsaa = MsaaSamples > 1;
            if (camera.allowMSAA != wantMsaa) camera.allowMSAA = wantMsaa;
        }

        private static void ApplyActive(UniversalRenderPipelineAsset? urp)
        {
            var wanted = LiveLook.Classic ? AntiAliasingMode.Off : (_override ?? _configured);
            var active = ActiveMode;
            if (wanted != active && !_loggedMsaaFallback)
            {
                _loggedMsaaFallback = true;
                Debug.Log($"ffx: anti-aliasing: {wanted} requires hardware MSAA depth resolve (unavailable on {SystemInfo.graphicsDeviceType}); using {active}");
            }
            int samples = AntiAliasingSettings.MsaaSampleCount(active);
            if (urp != null && urp.msaaSampleCount != samples)
                urp.msaaSampleCount = samples;
            SyncCamera(StateView3D.ClassicCamera);
            AntiAliasingPass.Sync(active);
            if (!_hasLastActive || _lastActive != active)
            {
                _hasLastActive = true;
                _lastActive = active;
                Changed?.Invoke(active);
            }
        }
    }
}
