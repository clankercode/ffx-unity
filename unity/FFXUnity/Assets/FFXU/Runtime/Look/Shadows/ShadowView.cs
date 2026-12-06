// FFXU (lane R7, shadows): each frame, the light that casts follows the room's key light, and the shaders' globals.
#nullable enable
using System.Collections.Generic;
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
        private static readonly int LateUpdateSlot = LiveLookProfile.Register("FFXU.LiveLook.ShadowView");

        [DefaultExecutionOrder(150)]
        private sealed class Driver : MonoBehaviour
        {
            private void LateUpdate()
            {
                using (LiveLookProfile.Enter(LateUpdateSlot))
                {
                    if (!ShadowSettings.On) { DisableShadows(WorldCamera()); return; }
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
                    Tick(world.MapLevel, toward, key, ambient, WorldCamera(), Time.unscaledDeltaTime);
                }
            }
        }

        private static Camera? WorldCamera() => StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera : Camera.main;

        /// <summary>Turns shadows off right away when the setting becomes Off or Classic, without creating a light.</summary>
        internal static void ApplyOff() => DisableShadows(WorldCamera());

        private static void DisableShadows(Camera? world)
        {
            if (_keyword || Shader.IsKeywordEnabled(Keyword)) { Shader.SetKeyword(Keyword, false); _keyword = false; }
            Shader.SetGlobalVector(ShadowId, Vector4.zero);
            if (world != null)
            {
                var camData = CameraData(world);
                if (camData.renderShadows) camData.renderShadows = false;
            }
            var light = ExistingLight();
            if (light != null && light.shadows != LightShadows.None) light.shadows = LightShadows.None;
            _level = "";
        }

        /// <summary>Lane B75: in a switchable run starting in Classic, pre-classifies map shadow casters and caches the inactive light so the first switch to Remastered does no scan.</summary>
        internal static void WarmRoom(string level, IReadOnlyList<ClassicLibrary.Part>? parts)
        {
            if (!LiveLook.Switchable || parts == null || parts.Count == 0 || ReferenceEquals(parts, _trimmedParts)) return;
            _trimmedParts = parts;
            int kept = ShadowSettings.ApplyMapCasters(parts, out int dropped);
            var light = Light();
            if (light != null && !ShadowSettings.On) light.shadows = LightShadows.None;
            Debug.Log($"ffx shadows: {ShadowRule.Key(level)} (warm): {kept} map props cast, {dropped} map parts too big to cast");
        }

        /// <summary>Lane B75: caches the inactive directional shadow light at startup in switchable Classic runs.</summary>
        internal static void WarmLight()
        {
            var light = Light();
            if (light != null && !ShadowSettings.On) light.shadows = LightShadows.None;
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
        private static UniversalAdditionalLightData? _lightData;
        private static Camera? _cachedCam;
        private static UniversalAdditionalCameraData? _camData;
        private static bool _lightConfigured;
        private static string _level = "";
        private static Vector3 _travel = Vector3.down;
        private static float _strength;
        private static bool _keyword, _logged;
        private static IReadOnlyList<ClassicLibrary.Part>? _trimmedParts;

        /// <summary>The light now (after easing): for the self-check and the log.</summary>
        public static ShadowLight Current => new ShadowLight(_travel, _strength);

        /// <summary>Eases a look change within a room over this long (s); a room change snaps.</summary>
        public const float Ease = .5f;

        /// <param name="towardLight">The characters' key light (<c>_ffx_light_dirs[0]</c>: towards the light, world).</param>
        public static void Tick(string level, Vector3 towardLight, Vector3 keyColour, Vector3 ambient, Camera? world, float dt)
        {
            bool on = ShadowSettings.On && world != null;
            if (!on) { DisableShadows(world); return; }
            var light = Light();
            if (light == null) return;
            var want = ShadowRule.For(level, towardLight, keyColour, ambient);
            // classify the shown room's map parts immediately (after StateView3D has scaled and placed them)
            var parts = StateView3D.Instance?.MapParts;
            if (parts != null && parts.Count > 0 && !ReferenceEquals(parts, _trimmedParts))
            {
                _trimmedParts = parts;
                int kept = ShadowSettings.ApplyMapCasters(parts, out int dropped);
                Debug.Log($"ffx shadows: {ShadowRule.Key(level)}: {kept} map props cast, {dropped} map parts too big to cast");
            }
            if (level != _level)
            {
                _travel = want.Travel; _strength = want.Strength; _level = level; _logged = false;
            }
            else
            {
                float t = dt <= 0 ? 1 : Mathf.Clamp01(dt / Ease);
                var slerped = Vector3.Slerp(_travel, want.Travel, t);
                _travel = slerped.sqrMagnitude > 1e-6f ? slerped.normalized : want.Travel;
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
            bool cast = _strength > .001f;
            if (cast != _keyword) { Shader.SetKeyword(Keyword, cast); _keyword = cast; }
            var camData = CameraData(world!);
            if (camData.renderShadows != cast) camData.renderShadows = cast;
            var wantShadows = cast ? LightShadows.Soft : LightShadows.None;
            if (light.shadows != wantShadows) light.shadows = wantShadows;
            if (light.shadowStrength != 1f) light.shadowStrength = 1f;
            var data = LightData(light);
            if (data.softShadowQuality != ShadowSettings.Soft) data.softShadowQuality = ShadowSettings.Soft;
            light.transform.rotation = Quaternion.LookRotation(_travel, Mathf.Abs(_travel.y) > .99f ? Vector3.forward : Vector3.up);
            // the classic shaders light themselves: the light only casts (its colour reaches no FFXU shader)
            Shader.SetGlobalVector(ShadowId, cast ? new Vector4(_strength, 1, 0, 0) : Vector4.zero);
            Shader.SetGlobalVector(ToLightId, -_travel);
        }

        private static UniversalAdditionalCameraData CameraData(Camera cam)
        {
            if (_cachedCam != cam || _camData == null) { _cachedCam = cam; _camData = cam.GetUniversalAdditionalCameraData(); }
            return _camData;
        }

        private static UniversalAdditionalLightData LightData(Light light)
        {
            if (_light != light || _lightData == null) _lightData = light.GetUniversalAdditionalLightData();
            return _lightData;
        }

        private static Light? ExistingLight()
        {
            if (_light != null) return _light;
            _lightConfigured = false;
            _lightData = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { _light = l; break; }
            return _light;
        }

        private static Light? Light()
        {
            if (ExistingLight() == null)
            {
                var go = new GameObject("FFXU shadow light");
                Object.DontDestroyOnLoad(go);
                _light = go.AddComponent<Light>();
                _light.type = LightType.Directional;
                _lightConfigured = false;
                _lightData = null;
            }
            if (!_lightConfigured)
            {
                _lightConfigured = true;
                _light!.shadowResolution = LightShadowResolution.FromQualitySettings;
                LightData(_light).usePipelineSettings = true;
                RenderSettings.sun = _light;
            }
            return _light;
        }
    }
}
