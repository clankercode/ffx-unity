// FFXU (lanes B41, B104, B115): feeds SeeThrough.hlsl the on-screen fade circle for the third-person camera.
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// The see-through fade's shader globals, set for each camera as it renders: the pixel-round on-screen circle for
    /// the world camera while Third person draws with "Scenery in the way: see through", radius 0 (off) for every other
    /// camera and the rest of the time. So Game mode, the room map, portraits and reflections draw as before.
    /// </summary>
    internal static class SeeThroughFade
    {
        private static readonly int From = Shader.PropertyToID("_ffxu_see_from"),
            Right = Shader.PropertyToID("_ffxu_see_right"),
            Up = Shader.PropertyToID("_ffxu_see_up"),
            Fwd = Shader.PropertyToID("_ffxu_see_fwd"),
            Depth = Shader.PropertyToID("_ffxu_see_depth"),
            Params = Shader.PropertyToID("_ffxu_see_params");
        private static bool _hooked, _on;
        private static ThirdPersonView.SeeThroughFrame _frame;
        private static Camera? _camera;
        private static int _logged;
        private static CommandBuffer? _cmd;

        /// <summary>Whether the fade was on for the last frame (for the self-check and the cost).</summary>
        internal static bool On => _on;
        /// <summary>For the self-check: the fade held off for the renders in between (its before-and-after).</summary>
        internal static bool Suppressed;

        /// <summary>The <c>_ffxu_see_from</c> value that applies to <paramref name="camera"/> on the current frame.</summary>
        internal static Vector4 ValueFor(Camera? camera) =>
            _on && !Suppressed && camera == _camera ? _frame.From : Vector4.zero;

        /// <summary>Records setting <c>_ffxu_see_from</c> for <paramref name="camera"/> on <paramref name="cmd"/>.</summary>
        internal static void RecordForCamera(CommandBuffer cmd, Camera? camera) =>
            cmd.SetGlobalVector(From, ValueFor(camera));

        /// <summary>The fade for this frame: a pixel-round on-screen circle centred on <paramref name="chest"/>, keeping
        /// upward-facing ground near or below <paramref name="feetY"/> whole.</summary>
        internal static void Set(Camera camera, Vector3 eye, Vector3 chest, float feetY, float leaderHeight, SeeThroughSize size)
        {
            Hook();
            _camera = camera;
            var t = camera.transform;
            _frame = ThirdPersonView.MakeSeeThrough(eye, t.right, t.up, t.forward,
                camera.fieldOfView, camera.aspect, chest, feetY, leaderHeight, size);
            _on = _frame.From.w > 0;
            Shader.SetGlobalVector(Right, _frame.Right);
            Shader.SetGlobalVector(Up, _frame.Up);
            Shader.SetGlobalVector(Fwd, _frame.Fwd);
            Shader.SetGlobalVector(Depth, _frame.Depth);
            Shader.SetGlobalVector(Params, _frame.Params);
            if (!_on) Shader.SetGlobalVector(From, Vector4.zero);
        }

        internal static void Off() { _on = false; Shader.SetGlobalVector(From, Vector4.zero); }

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Shader.SetGlobalVector(Params, new Vector4(ThirdPersonView.SeeKeep, ThirdPersonView.SeeEdge,
                ThirdPersonView.SeeFloorUpMin, ThirdPersonView.SeeFloorUpMax));
            RenderPipelineManager.beginCameraRendering += (context, camera) =>
            {
                var value = ValueFor(camera);
                bool mine = value.w > 0f;
                // lane B207 review: keep the immediate global current for Shader.GetGlobalVector readers (e.g.
                // WaterRuntime.RecordRenderGraph) AND record it on context so it runs after any beginContextRendering
                // command buffers (OffscreenRoomClip.End), which read _ffxu_see_from before beginCameraRendering and
                // would otherwise overwrite value with a stale or zero vector at context.Submit().
                Shader.SetGlobalVector(From, value);
                _cmd ??= new CommandBuffer { name = "FFXU see-through" };
                _cmd.Clear();
                _cmd.SetGlobalVector(From, value);
                context.ExecuteCommandBuffer(_cmd);
                if (mine && _logged < 3)
                {
                    _logged++;
                    Debug.Log($"ffx cameras: see-through for {camera.name}: from {_frame.From}, fwd {_frame.Fwd}, depth {_frame.Depth}");
                }
            };
            RenderPipelineManager.beginContextRendering += (_, _) => { if (!_on) Shader.SetGlobalVector(From, Vector4.zero); };
        }
    }
}
