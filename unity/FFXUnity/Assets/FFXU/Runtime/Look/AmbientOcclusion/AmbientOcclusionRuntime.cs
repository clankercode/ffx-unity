// FFXU (lane B124, ssao-normals): live URP ScreenSpaceAmbientOcclusion toggle bridged from Settings and LiveLook.
#nullable enable
using System;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AmbientOcclusion
{
    /// <summary>
    /// Controls URP's <see cref="ScreenSpaceAmbientOcclusion"/> renderer feature from
    /// <see cref="UserSettings.AmbientOcclusion"/> and <see cref="LiveLook.Classic"/>. Uses only public URP APIs
    /// (<see cref="ScriptableRendererFeature.SetActive"/>) so it is IL2CPP-safe with zero reflection.
    /// <para><c>PC_Renderer.asset</c> keeps the feature active at build time so URP retains its shader resources,
    /// and <see cref="Apply"/> switches it off before the first frame whenever Classic or AO Off is selected.</para>
    /// </summary>
    public static class AmbientOcclusionRuntime
    {
        private static readonly int ApplySlot = LiveLookProfile.Register("FFXU.LiveLook.AmbientOcclusion");
        private static bool? _override;
        private static bool _configured = AmbientOcclusionSettings.DefaultEnabled;
        private static UniversalRenderPipelineAsset? _lastUrp;

        /// <summary>Whether SSAO is active right now (always false in Classic).</summary>
        public static bool Active { get; private set; }

        /// <summary>Fired when <see cref="Active"/> changes.</summary>
        public static event Action<bool>? Changed;

        /// <summary>Finds the <see cref="ScreenSpaceAmbientOcclusion"/> feature on <paramref name="urp"/> (or the current pipeline).</summary>
        public static ScreenSpaceAmbientOcclusion? FindFeature(UniversalRenderPipelineAsset? urp = null)
        {
            var asset = urp != null ? urp : GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return null;
            var list = asset.rendererDataList;
            if (list == null) return null;
            for (int i = 0; i < list.Length; i++)
            {
                var data = list[i];
                if (data == null) continue;
                var features = data.rendererFeatures;
                if (features == null) continue;
                for (int j = 0; j < features.Count; j++)
                {
                    if (features[j] is ScreenSpaceAmbientOcclusion ssao) return ssao;
                }
            }
            return null;
        }

        /// <summary>Applies <paramref name="s"/> (and <see cref="LiveLook.Classic"/>) to the pipeline's SSAO feature.</summary>
        public static bool Apply(UserSettings s, UniversalRenderPipelineAsset? urp = null)
        {
            using (LiveLookProfile.Enter(ApplySlot))
            {
                if (urp != null) _lastUrp = urp;
                _configured = s.AmbientOcclusion;
                return ApplyActive(urp ?? _lastUrp);
            }
        }

        /// <summary>Temporary runtime override for self-tests and benchmarks (null restores the user/CLI setting).</summary>
        internal static void SetOverride(bool? enabled, UniversalRenderPipelineAsset? urp = null)
        {
            _override = enabled;
            ApplyActive(urp ?? _lastUrp);
        }

        /// <summary>Tests: resets static state without touching persisted settings.</summary>
        internal static void ResetForTest()
        {
            _override = null;
            _configured = AmbientOcclusionSettings.DefaultEnabled;
            _lastUrp = null;
            Active = false;
            Changed = null;
        }

        private static bool ApplyActive(UniversalRenderPipelineAsset? urp)
        {
            bool want = AmbientOcclusionSettings.Effective(_override ?? _configured, LiveLook.Classic);
            var feature = FindFeature(urp);
            if (feature != null && feature.isActive != want)
                feature.SetActive(want);
            bool prev = Active;
            Active = want;
            if (prev != want) Changed?.Invoke(want);
            return want;
        }
    }
}
