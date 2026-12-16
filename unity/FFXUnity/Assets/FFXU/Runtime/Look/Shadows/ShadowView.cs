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
                    if (s.Look is not { Valid: true } look)
                    {
                        // Hold the current room's shadow state across transient invalid-Look frames so fallback cannot pop.
                        if (_level.Length > 0 && world.MapLevel == _level) return;
                        Tick(world.MapLevel, Vector3.zero, Vector3.zero, Vector3.one * .42f, WorldCamera(), Time.unscaledDeltaTime, false, !world.HasShadowFloor, world.RoomRebuilt);
                        return;
                    }
                    Vector3 toward = Vector3.zero, key = Vector3.zero;
                    if (look.Lights.Count > 0)
                    {
                        var l = look.Lights[0];
                        toward = KeyLightDirection(l);
                        key = l.Colour * Mathf.Max(l.Level, 0);
                    }
                    var ambient = look.Ambient + look.CharacterAmbient;
                    bool hasClearKey = ShadowRule.HasClearKeyLight(toward, key, ambient);
                    Tick(world.MapLevel, toward, key, ambient, WorldCamera(), Time.unscaledDeltaTime, hasClearKey, !world.HasShadowFloor, world.RoomRebuilt);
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
            FallbackActive = false;
            _layersOnly = false;
            _rebuiltRoom = false;
            _fallbackPending = 0;
            _level = "";
            ShadowSettings.ResetFloorCache();
            OverheadCasterView.Clear();
        }

        /// <summary>Lane B75: in a switchable run starting in Classic, pre-classifies map shadow casters and caches the inactive light so the first switch to Remastered does no scan.</summary>
        internal static void WarmRoom(string level, IReadOnlyList<ClassicLibrary.Part>? parts)
        {
            if (!LiveLook.Switchable || parts == null || parts.Count == 0 || ReferenceEquals(parts, _trimmedParts)) return;
            _trimmedParts = parts;
            int kept = ShadowSettings.ApplyMapCasters(parts, out int dropped);
            var light = Light();
            if (light != null && !ShadowSettings.On) light.shadows = LightShadows.None;
            Debug.Log($"ffx shadows: {ShadowRule.Key(level)} (warm): {kept} map props cast, {dropped - ShadowSettings.LastCards} map parts too big to cast, {ShadowSettings.LastCards} flat cards");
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

        /// <summary>
        /// Lane B401: <c>--shadows-sun=DEG</c> (dev builds) holds the shadow light at this elevation, the room's bearing
        /// kept, for pictures with the sun low and high (5-85°).
        /// </summary>
        internal static readonly float? SunElevation =
            BuildFlavor.IsDev && GameSettings.Arg("shadows-sun") is { Length: > 0 } s &&
            float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float deg) &&
            float.IsFinite(deg) ? Mathf.Clamp(deg, 5, 85) : (float?)null;

        private static readonly GlobalKeyword Keyword = GlobalKeyword.Create("FFXU_SHADOWS");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow"), ToLightId = Shader.PropertyToID("_FfxuShadowToLight");
        private static Light? _light;
        private static Light? _cachedLight;
        private static UniversalAdditionalLightData? _lightData;
        private static Camera? _cachedCam;
        private static UniversalAdditionalCameraData? _camData;
        private static string _level = "";
        private static Vector3 _travel = Vector3.down;
        private static float _strength, _fallbackPending;
        private static bool _keyword, _logged, _layersOnly, _rebuiltRoom;
        private static IReadOnlyList<ClassicLibrary.Part>? _trimmedParts;

        /// <summary>The light now (after easing): for the self-check and the log.</summary>
        public static ShadowLight Current => new ShadowLight(_travel, _strength);

        /// <summary>
        /// True in Remastered (Shadows Low/High) when the current room cannot read well with real-time shadows
        /// (no clear key light, 2D-layer-only room, or negligible strength) so <see cref="GroundShadowView"/> takes over
        /// with B57 soft ground shadows instead of drawing nothing.
        /// </summary>
        public static bool FallbackActive { get; private set; }

        /// <summary>Eases a look change within a room over this long (s); a room change snaps.</summary>
        public const float Ease = .5f;

        /// <param name="towardLight">The characters' key light (<c>_ffx_light_dirs[0]</c>: towards the light, world).</param>
        public static void Tick(
            string level, Vector3 towardLight, Vector3 keyColour, Vector3 ambient, Camera? world, float dt,
            bool hasClearKeyLight = true, bool layersOnly = false, bool rebuiltRoom = false)
        {
            bool on = ShadowSettings.On && world != null;
            if (!on) { DisableShadows(world); return; }
            var light = Light();
            if (light == null) return;
            var want = ShadowRule.For(level, towardLight, keyColour, ambient, rebuiltRoom);
            if (SunElevation is float sunEl) want = new ShadowLight(ShadowRule.WithElevation(want.Travel, sunEl), want.Strength);
            // classify the shown room's map parts immediately (after StateView3D has scaled and placed them)
            var parts = StateView3D.Instance?.MapParts;
            if (parts != null && parts.Count > 0 && !ReferenceEquals(parts, _trimmedParts))
            {
                _trimmedParts = parts;
                int kept = ShadowSettings.ApplyMapCasters(parts, out int dropped);
                Debug.Log($"ffx shadows: {ShadowRule.Key(level)}: {kept} map props cast, {dropped - ShadowSettings.LastCards} map parts too big to cast, {ShadowSettings.LastCards} flat cards");
            }
            bool roomChanged = level != _level;
            bool snapFallback = roomChanged || layersOnly != _layersOnly;
            bool hasTableStrength = ShadowRule.Table.TryGetValue(ShadowRule.Key(level), out var entry) && entry.Strength.HasValue;
            bool prevFallback = FallbackActive;
            bool fallback = ShadowRule.UpdateFallback(
                prevFallback, ref _fallbackPending, snapFallback,
                ShadowSettings.Quality, LiveLook.Classic, layersOnly,
                towardLight, keyColour, ambient, want.Strength, dt, hasTableStrength);
            if (snapFallback && !hasClearKeyLight && !hasTableStrength && !LiveLook.Classic && ShadowSettings.Quality != ShadowLevel.Off)
                fallback = true;
            FallbackActive = fallback;
            _layersOnly = layersOnly;
            bool snapLight = roomChanged || rebuiltRoom != _rebuiltRoom;
            _rebuiltRoom = rebuiltRoom;
            float targetStrength = (!fallback && !hasTableStrength && want.Strength < ShadowRule.MinStrength)
                ? ShadowRule.MinStrength
                : want.Strength;
            if (snapLight)
            {
                _travel = want.Travel; _strength = targetStrength; _level = level; _logged = false;
            }
            else
            {
                if (prevFallback && !fallback) _strength = 0;
                float t = dt <= 0 ? 1 : Mathf.Clamp01(dt / Ease);
                var slerped = Vector3.Slerp(_travel, want.Travel, t);
                _travel = slerped.sqrMagnitude > 1e-6f ? slerped.normalized : want.Travel;
                _strength = Mathf.Lerp(_strength, targetStrength, t);
            }
            if (!_logged && level.Length > 0)
            {
                _logged = true;
                var raw = towardLight.sqrMagnitude > 1e-8f ? -towardLight.normalized : Vector3.zero;
                float fromCamera = world != null && raw != Vector3.zero ? Vector3.Angle(raw, world.transform.forward) : float.NaN;
                Debug.Log(System.FormattableString.Invariant(
                    $"ffx shadows: {ShadowRule.Key(level)} {ShadowSettings.Quality}: {Current}{(fallback ? " (blob fallback)" : "")}; the game's key light elevation {ShadowRule.Elevation(raw):F0}°, {fromCamera:F0}° from the camera's view"));
            }
            bool cast = !fallback && _strength > .001f;
            // lane B474: the room-sized parts' triangles over the walk mesh (a bridge deck over the path) cast too
            OverheadCasterView.Tick(level, parts, cast);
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
            if (_cachedLight != light || _lightData == null) { _cachedLight = light; _lightData = light.GetUniversalAdditionalLightData(); }
            return _lightData;
        }

        private static Light? ExistingLight()
        {
            if (_light != null) return _light;
            _cachedLight = null;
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
                _cachedLight = null;
                _lightData = null;
            }
            if (_light!.shadowResolution != LightShadowResolution.FromQualitySettings)
                _light.shadowResolution = LightShadowResolution.FromQualitySettings;
            var data = LightData(_light);
            if (!data.usePipelineSettings) data.usePipelineSettings = true;
            if (RenderSettings.sun != _light) RenderSettings.sun = _light;
            return _light;
        }
    }
}
