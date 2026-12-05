// FFXU (lane R7, shadows): each frame, the light that casts follows the room's key light, and the shaders' globals.
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Owns the shadow light (the scene's directional light, made if there is none) and the globals the classic shaders
    /// read (<c>FFXU_SHADOWS</c>, <c>_FfxuShadow</c>, <c>_FfxuShadowToLight</c>). The world view calls
    /// <see cref="Tick"/> once a frame with the room's level and the key light the characters are lit by.
    /// </summary>
    public static class ShadowView
    {
        /// <summary>Runs <see cref="Tick"/> after the world view each frame (a component of its own: StateView3D is
        /// another lane's file).</summary>
        [DefaultExecutionOrder(150)]
        private sealed class Driver : MonoBehaviour
        {
            private void LateUpdate()
            {
                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                if (host == null || world == null || !host.Started || host.View.Current is not { } s) return;
                Vector3 toward = Vector3.zero, key = Vector3.zero;
                if (s.Look is { Valid: true } look && look.Lights.Count > 0)
                {
                    var l = look.Lights[0];
                    toward = KeyLightDirection(l);
                    key = l.Colour * Mathf.Max(l.Level, 0);
                }
                var ambient = s.Look is { Valid: true } a ? a.Ambient + a.CharacterAmbient : Vector3.one * .42f;
                Tick(world.MapLevel, toward, key, ambient, Camera.main, Time.unscaledDeltaTime);
            }
        }

        /// <summary>The key light's vector as the characters' shader takes it (ClassicMaterials.SetLook's formula: the
        /// map's pitch and yaw, then render space; towards the light).</summary>
        public static Vector3 KeyLightDirection(Api.Light x) =>
            -Gd.Space.Direction(Quaternion.AngleAxis(x.Pitch, Vector3.right) * (Quaternion.AngleAxis(x.Yaw, Vector3.up) * x.Direction.normalized));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode && !GameSettings.Flag("shadows-batch")) return;
            var go = new GameObject("FFXU shadows") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
        }

        private static readonly GlobalKeyword Keyword = GlobalKeyword.Create("FFXU_SHADOWS");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow"), ToLightId = Shader.PropertyToID("_FfxuShadowToLight");
        private static Light? _light;
        private static string _level = "";
        private static Vector3 _travel = Vector3.down;
        private static float _strength;
        private static bool _keyword, _logged;
        private static int _candidates = -1, _trimIn;
        private static string _trimLevel = "";

        /// <summary>The light now (after easing): for the self-check and the log.</summary>
        public static ShadowLight Current => new ShadowLight(_travel, _strength);

        /// <summary>Eases a look change within a room over this long (s); a room change snaps.</summary>
        public const float Ease = .5f;

        /// <param name="towardLight">The characters' key light (<c>_ffx_light_dirs[0]</c>: towards the light, world).</param>
        public static void Tick(string level, Vector3 towardLight, Vector3 keyColour, Vector3 ambient, Camera? world, float dt)
        {
            bool on = ShadowSettings.On && world != null;
            if (on != _keyword) { Shader.SetKeyword(Keyword, on); _keyword = on; }
            var light = Light();
            if (world != null)
                world.GetUniversalAdditionalCameraData().renderShadows = on;
            if (light == null) return;
            if (!on)
            {
                light.shadows = LightShadows.None;
                Shader.SetGlobalVector(ShadowId, Vector4.zero);
                _level = "";
                return;
            }
            var want = ShadowRule.For(level, towardLight, keyColour, ambient);
            // map parts placed since the last look: trimmed once they have stood placed for a few frames
            if (ShadowSettings.MapCandidates != _candidates || level != _trimLevel)
            { _candidates = ShadowSettings.MapCandidates; _trimLevel = level; _trimIn = 30; }
            if (_trimIn > 0 && --_trimIn == 0)
            {
                int kept = ShadowSettings.TrimMapCasters(out int dropped);
                Debug.Log($"ffx shadows: {ShadowRule.Key(level)}: {kept} map props cast, {dropped} map parts too big to cast");
            }
            if (level != _level)
            {
                _travel = want.Travel; _strength = want.Strength; _level = level; _logged = false;
            }
            else
            {
                float t = dt <= 0 ? 1 : Mathf.Clamp01(dt / Ease);
                _travel = Vector3.Slerp(_travel, want.Travel, t).normalized;
                _strength = Mathf.Lerp(_strength, want.Strength, t);
            }
            if (!_logged && level.Length > 0)
            {
                _logged = true;
                var raw = towardLight.sqrMagnitude > 1e-8f ? -towardLight.normalized : Vector3.zero;
                float fromCamera = world != null && raw != Vector3.zero ? Vector3.Angle(raw, world.transform.forward) : float.NaN;
                Debug.Log(System.FormattableString.Invariant(
                    $"ffx shadows: {ShadowRule.Key(level)} {ShadowSettings.Quality}: {Current}; the game's key light elevation {ShadowRule.Elevation(raw):F0}°, {fromCamera:F0}° from the camera's view"));
            }
            light.shadows = _strength > .001f ? LightShadows.Soft : LightShadows.None;
            light.shadowStrength = 1;
            var data = light.GetUniversalAdditionalLightData();
            if (data.softShadowQuality != ShadowSettings.Soft) data.softShadowQuality = ShadowSettings.Soft;
            light.transform.rotation = Quaternion.LookRotation(_travel, Mathf.Abs(_travel.y) > .99f ? Vector3.forward : Vector3.up);
            // the classic shaders light themselves: the light only casts (its colour reaches no FFXU shader)
            Shader.SetGlobalVector(ShadowId, new Vector4(_strength, 1, 0, 0));
            Shader.SetGlobalVector(ToLightId, -_travel);
        }

        private static Light? Light()
        {
            if (_light != null) return _light;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { _light = l; break; }
            if (_light == null)
            {
                var go = new GameObject("FFXU shadow light");
                Object.DontDestroyOnLoad(go);
                _light = go.AddComponent<Light>();
                _light.type = LightType.Directional;
            }
            _light.shadowResolution = LightShadowResolution.FromQualitySettings;
            _light.GetUniversalAdditionalLightData().usePipelineSettings = true;
            RenderSettings.sun = _light;
            return _light;
        }
    }
}
