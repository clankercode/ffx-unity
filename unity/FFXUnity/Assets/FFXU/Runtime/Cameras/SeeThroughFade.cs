// FFXU (lane B41, third-person-view): feeds SeeThrough.hlsl the cone from the third-person camera to the leader.
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// The see-through fade's shader globals, set for each camera as it renders: the cone for the world camera while
    /// Third person draws with "Scenery in the way: see through", radius 0 (off) for every other camera and the rest
    /// of the time. So Game mode, the room map, portraits and reflections draw as before.
    /// </summary>
    internal static class SeeThroughFade
    {
        private static readonly int From = Shader.PropertyToID("_ffxu_see_from"), To = Shader.PropertyToID("_ffxu_see_to"),
            Params = Shader.PropertyToID("_ffxu_see_params");
        private static bool _hooked, _on;
        private static Vector4 _from, _to;
        private static Camera? _camera;

        /// <summary>Whether the fade was on for the last frame (for the self-check and the cost).</summary>
        internal static bool On => _on;

        /// <summary>The cone for this frame: from <paramref name="eye"/> to <paramref name="chest"/>.</summary>
        internal static void Set(Camera camera, Vector3 eye, Vector3 chest, float leaderHeight)
        {
            Hook();
            _camera = camera;
            _from = new Vector4(eye.x, eye.y, eye.z, leaderHeight * ThirdPersonView.SeeRadiusHeights);
            _to = new Vector4(chest.x, chest.y, chest.z, leaderHeight * ThirdPersonView.SeeMarginHeights);
            _on = true;
        }

        internal static void Off() { _on = false; Shader.SetGlobalVector(From, Vector4.zero); }

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Shader.SetGlobalVector(Params, new Vector4(ThirdPersonView.SeeKeep, ThirdPersonView.SeeEdge, 0, 0));
            RenderPipelineManager.beginCameraRendering += (_, camera) =>
                Shader.SetGlobalVector(From, _on && camera == _camera ? _from : Vector4.zero);
            RenderPipelineManager.beginContextRendering += (_, _) => { if (!_on) Shader.SetGlobalVector(From, Vector4.zero); };
        }
    }
}
