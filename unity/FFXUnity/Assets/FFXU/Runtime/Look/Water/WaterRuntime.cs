// FFXU (lane R11, water): clear water and real reflections in the Remastered look.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.Water
{
    /// <summary>
    /// Lane R11: the room's water in the Remastered look. The game's water materials (<c>FFXU/Classic/Water</c>) get the
    /// local keyword <c>FFXU_WATER_CLEAR</c> (Look/Water/Water.hlsl): the game's water as it draws, then the scene
    /// under the surface by depth (Clear) and real reflections (Clear with reflections), rippled by the game's own normal
    /// maps and strongest at grazing angles.
    /// <para>The reflections are a planar mirror: an in-RenderGraph pass (<c>MirrorPass</c>) on
    /// <see cref="StateView3D.ClassicCamera"/>, mirrored about the room's main water plane
    /// (<see cref="WaterRules.FindPlane"/>), draws the room at half (High) or a quarter (Low) of the view's size before
    /// the world camera's main passes, and the water reads it at its own screen position. Screen-space reflections (a
    /// march over the depth buffer) are kept for comparison (<c>--water-reflect=ssr</c>). Where the game draws its own
    /// upside-down copy of the land under the water (Kilika woods' river), that copy is hidden while the mirror replaces
    /// it, so nothing is doubled.</para>
    /// <para>Classic (the setting, a live F7 Classic) clears the keyword: the game's water draws exactly as before, the
    /// next frame. Classic for the whole run (<c>--look=classic</c>, the sweep) never makes this.</para>
    /// </summary>
    [DefaultExecutionOrder(162)] // after StateView3D (100): the room's parts and the camera are set for the frame
    public sealed class WaterRuntime : MonoBehaviour
    {
        public static WaterRuntime? Instance { get; private set; }

        /// <summary><c>--water=classic|clear|reflections</c> for this run, else null.</summary>
        public static readonly WaterLook? Forced = WaterRules.Parse(GameSettings.Arg("water"));
        /// <summary><c>--water-reflect=planar|ssr</c> for this run (the gallery's comparison), else planar.</summary>
        public static readonly WaterReflectionMethod? ForcedMethod = WaterRules.ParseMethod(GameSettings.Arg("water-reflect"));
        /// <summary><c>--water-quality=low|high</c> for this run (the gallery's Low still), else null: High.</summary>
        public static readonly int? ForcedQuality = GameSettings.Arg("water-quality")?.ToLowerInvariant() switch
        {
            "low" or "0" => 0,
            "high" or "1" => 1,
            _ => null,
        };
        /// <summary><c>--water-clarity=default|clearer</c> for this run (the gallery's two clarity levels).</summary>
        public static readonly bool ForcedClearer = GameSettings.Arg("water-clarity")?.ToLowerInvariant() == "clearer";
        /// <summary>Lane B142: <c>--water-sea=balanced|deep|bright</c> for the water-3 gallery, else balanced.</summary>
        public static readonly WaterSeaStyle? ForcedSea = WaterRules.ParseSea(GameSettings.Arg("water-sea"));

        /// <summary>The setting as it takes effect: Classic under the Classic look, else the run's, else the user's.</summary>
        public static WaterLook Effective(UserSettings settings) =>
            LiveLook.Classic ? WaterLook.Classic : Forced ?? settings.Water;
        /// <summary>The Settings row's value.</summary>
        public static string Label(UserSettings settings) =>
            LiveLook.Classic ? "Classic (classic look)"
            : Forced is { } f ? WaterRules.Label(f) + " (this run)" : WaterRules.Label(settings.Water);

        /// <summary>A check may force the look (null: <see cref="Effective"/>).</summary>
        public WaterLook? Override;
        /// <summary>A check may force the method (null: the run's, else planar).</summary>
        public WaterReflectionMethod? MethodOverride;
        /// <summary>A check may force the quality (0 low, 1 high; null: the run's, else the user's).</summary>
        public int? QualityOverride;
        /// <summary>A check may force the clarity (null: <see cref="WaterRules.Clarity.Default"/>, or clearer by flag).</summary>
        public WaterRules.Clarity? ClarityOverride;
        /// <summary>A check may force the reflectance looking straight down (null: <see cref="F0"/>).</summary>
        public float? F0Override;
        /// <summary>Lane B142: a check may force the open-sea reflection balance (null: the run's, else balanced).</summary>
        public WaterSeaStyle? SeaOverride;
        /// <summary>
        /// Lane B127: skip the mirror while the visibility test finds the water hidden (a deck, a floor, a wall in front of
        /// it). <c>--water-vis=off</c> turns it off for the run (the census's "before"); a check may set it.
        /// </summary>
        public bool VisibilityGate = GameSettings.Arg("water-vis")?.ToLowerInvariant() is not ("off" or "0");
        /// <summary>Lane B127, for the cost runs: 1 draws the mirror with nothing in it (the camera's fixed cost alone).</summary>
        internal int Probe;
        /// <summary>
        /// Lane B127: Low's coarser cull: the mirror leaves out map parts smaller than this many pixels of its own picture
        /// (<c>--water-low-cull=PX</c>; 0 keeps everything). High keeps everything.
        /// </summary>
        internal static readonly float LowCullPixels = GameSettings.Arg("water-low-cull") is { } lc && float.TryParse(lc,
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float lcv) ? Mathf.Max(0, lcv) : 4;
        /// <summary>For the checks: 0 normal, 1 the floor's share, 2 the reflection's share (grey).</summary>
        public int DebugView = GameSettings.Arg("water-debug")?.ToLowerInvariant() switch
        {
            "floor" or "1" => 1,
            "reflection" or "2" => 2,
            _ => 0,
        };

        /// <summary>The look now.</summary>
        public WaterLook Look => Override ?? Effective(UserSettings.Current);
        public WaterReflectionMethod Method => MethodOverride ?? ForcedMethod ?? WaterReflectionMethod.Planar;
        // lane B127: High (half size) unless a check or the run asks for Low; there is no Settings row for it
        public int Quality => QualityOverride ?? ForcedQuality ?? 1;
        public WaterRules.Clarity Clarity => ClarityOverride ?? (ForcedClearer ? WaterRules.Clarity.Clearer : WaterRules.Clarity.Default);
        public WaterSeaStyle Sea => SeaOverride ?? ForcedSea ?? WaterSeaStyle.Balanced;

        /// <summary>For the checks: the room's water materials, its plane, the game's mirrored parts hidden.</summary>
        internal int Materials => _materials.Count;
        /// <summary>For the checks: the room's water materials that have the Remastered keyword now.</summary>
        internal int KeyedMaterials
        {
            get
            {
                int n = 0;
                foreach (var m in _materials) if (m != null && m.IsKeywordEnabled(Keyword)) n++;
                return n;
            }
        }
        internal WaterRules.Plane? MirrorPlane => _plane;
        internal int MirroredParts => _mirrored.Count;
        internal int MirroredHidden => _hiddenMirrored.Count;
        /// <summary>The frame the mirror was last drawn, and its size.</summary>
        internal int MirrorFrame { get; private set; } = -1;
        /// <summary>
        /// Set by the self-test from the start of the run until it has its first Classic picture, so that picture comes
        /// from a run in which no mirror was ever drawn: what Classic after the mirror must still look like.
        /// </summary>
        internal static bool MirrorHeld;
        internal Vector2Int MirrorSize => _mirrorSize;
        /// <summary>Lane B127: the last frame the visibility test kept the mirror from drawing (the water is hidden).</summary>
        internal int HiddenFrame { get; private set; } = -1;
        /// <summary>Lane B127: the last visibility result (the share of the view where water shows; -1 none yet).</summary>
        internal float VisibleShare { get; private set; } = -1;
        /// <summary>Lane B127: the visibility test's state (shown, and hidden results in a row).</summary>
        internal WaterRules.Visibility VisibilityState => _vis;
        /// <summary>Lane B127: the mirror's strength this frame (its fade-in after the water reappears).</summary>
        internal float MirrorStrength { get; private set; } = 1;
        /// <summary>Lane B127: main-thread work of the last mirror drawn (ms) and the map parts Low's cull left out.</summary>
        internal double MirrorMs { get; private set; }
        internal int LowCulled { get; private set; }
        /// <summary>Lane B127: visibility results received (for the checks: the test runs).</summary>
        internal int VisibilityResults { get; private set; }
        internal string Room => _level;

        /// <summary>The share of a part's seabed triangles mirrored onto the land at which it is the game's reflection.</summary>
        internal const float MirroredAt = Flora.FloraUnderwater.ReflectionShare;
        /// <summary>The ripple: the reflection's screen shift per unit of normal-map tilt.</summary>
        internal const float Ripple = .06f;
        /// <summary>Reflectance looking straight down (Fresnel's F0): water's 0.02, raised a little for the game's light.</summary>
        internal static readonly float F0 = GameSettings.Arg("water-f0") is { } f0 && float.TryParse(f0,
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : .04f;
        /// <summary>How much the water's own colour tints what lies deeper.</summary>
        internal const float Tint = .7f;
        /// <summary>How close to the plane (world units) a water surface must lie to use the mirror.</summary>
        internal const float PlaneReach = 8;

        private static readonly int ClarityId = Shader.PropertyToID("_WaterClarity"),
            OuterSeaId = Shader.PropertyToID("_WaterOuterSea"),
            ReflectionId = Shader.PropertyToID("_FfxuWaterReflection"), PlaneId = Shader.PropertyToID("_FfxuWaterPlane"),
            ReflectId = Shader.PropertyToID("_FfxuWaterReflect"), ClearId = Shader.PropertyToID("_FfxuWaterClear"),
            SeaId = Shader.PropertyToID("_FfxuWaterSea"), BoundsId = Shader.PropertyToID("_FfxuWaterBounds"),
            SeaExtraId = Shader.PropertyToID("_FfxuWaterSeaExtra"),
            MirrorId = Shader.PropertyToID("_FfxuWaterMirror"), ShadowId = Shader.PropertyToID("_FfxuShadow"),
            SeeFromId = Shader.PropertyToID("_ffxu_see_from");
        internal const string Keyword = "FFXU_WATER_CLEAR";

        private readonly List<Material> _materials = new();
        private readonly List<Renderer> _mirrored = new();
        private readonly List<Renderer> _hiddenMirrored = new();
        // lane B127: parts that are only water (the mirror leaves them out in the shader: skipped before submission)
        private readonly HashSet<Renderer> _waterOnly = new();
        private readonly List<WaterRules.Surface> _surfaces = new();
        // lane B164: owner renderer + submesh index (-1 for whole renderer) paired 1:1 with _surfaces
        private readonly List<(Renderer Renderer, int Submesh)> _surfaceOwners = new();
        private readonly List<(Renderer Renderer, int Submesh)> _outerSea = new();
        private readonly MaterialPropertyBlock _outerSeaBlock = new();
        private readonly List<Rect> _planeAreas = new();
        private WaterRules.Plane? _plane;
        private Vector4 _featheredBounds = new Vector4(-WaterRules.OpenBound, -WaterRules.OpenBound, WaterRules.OpenBound, WaterRules.OpenBound);
        private string _level = "";
        private int _parts = -1;
        private IReadOnlyList<ClassicLibrary.Part>? _partsRef;
        private bool _mirroredScanned;
        private (WaterLook Look, WaterRules.Clarity Clarity, int Debug) _applied = ((WaterLook)(-1), default, -1);

        private Camera? _mirror;
        private Vector2Int _mirrorSize;
        private MirrorPass? _mirrorPass;
        private MirrorGlobalsProbePass? _globalsProbePass;
        private Action<Vector4[]>? _globalsProbeCallback;
        private Camera? _mainCam;
        private UniversalAdditionalCameraData? _mainCamData;
        private bool _mainDepthRequested;
        // lane B127: the visibility test (is the water seen at all?), its read-back and the mirror's fade-in
        private Material? _visMat;
        private VisibilityPass? _visPass;
        private WaterRules.Visibility _vis = WaterRules.Visibility.Unknown;
        private int _visGeneration, _visPending;
        private bool _visWanted, _wasPlanar;
        private int _lastPixelW, _lastPixelH;
        private Vector3 _lastEye, _lastFwd;
        private bool _hadEye;
        private float _shownSince = float.NaN;
        private bool _fadeIn;
        private readonly Vector4[] _visAreas = new Vector4[VisibilityPass.MaxAreas];
        private int _visAreaCount;
        private Action<AsyncGPUReadbackRequest> _visDone = null!;
        private Vector4 _rect;
        private readonly Vector4[] _clipA = new Vector4[16], _clipB = new Vector4[16];
        private readonly UnityEngine.Rendering.ProfilingSampler _sampler = new UnityEngine.Rendering.ProfilingSampler("FFXU water mirror");
        private Action<ScriptableRenderContext, Camera> _beginCamera = null!, _endCamera = null!;
        private Action<bool> _lookChanged = null!;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance == null || Instance != null || LiveLook.ClassicOnly) return;
            var go = new GameObject("FFXU water");
            DontDestroyOnLoad(go);
            go.AddComponent<WaterRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            _beginCamera = BeginCamera;
            _endCamera = (_, camera) =>
            {
                if (camera != StateView3D.ClassicCamera) return;
                RequestVisibility();
                if (_globalsProbeCallback != null && _globalsProbePass != null && _globalsProbePass.TakeDrawn())
                {
                    var cb = _globalsProbeCallback;
                    _globalsProbeCallback = null;
                    _globalsProbePass.RequestReadback(cb);
                }
            };
            _lookChanged = OnLookChanged;
            _visDone = OnVisibility;
            RenderPipelineManager.beginCameraRendering += _beginCamera;
            RenderPipelineManager.endCameraRendering += _endCamera;
            LiveLook.Changed += _lookChanged;
            Shader.SetGlobalFloat(MirrorId, 0);
            Shader.SetGlobalTexture(ReflectionId, Texture2D.blackTexture);
            _mirrorPass = new MirrorPass(_sampler);
            var visShader = Resources.Load<Shader>("WaterVisibility");
            if (visShader != null && SystemInfo.supportsAsyncGPUReadback)
            {
                _visMat = CoreUtils.CreateEngineMaterial(visShader);
                _visPass = new VisibilityPass(this, _visMat);
            }
            SetGlobals(false, false);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= _beginCamera;
            RenderPipelineManager.endCameraRendering -= _endCamera;
            LiveLook.Changed -= _lookChanged;
            SyncCameraDepth(false);
            ClearRoom();
            if (_mirror != null) Destroy(_mirror.gameObject);
            _mirrorPass = null;
            _globalsProbePass?.Dispose();
            _globalsProbePass = null;
            _globalsProbeCallback = null;
            CoreUtils.Destroy(_visMat);
            _visMat = null;
            _visPass?.Dispose();
            _visPass = null;
            Shader.SetGlobalFloat(MirrorId, 0);
            Shader.SetGlobalTexture(ReflectionId, Texture2D.blackTexture);
            SetGlobals(false, false);
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Lane B124: requests URP's shared <c>_CameraDepthTexture</c> copy (AfterSkybox, 1x resolved, including
        /// AfterRenderingOpaques underwater flora) on <see cref="StateView3D.ClassicCamera"/> only while Remastered
        /// water is active in the room. Shared with SSAO (Source: Depth) with zero duplicate copy pass, and off in
        /// Classic or dry rooms.
        /// </summary>
        private void SyncCameraDepth(bool needDepth)
        {
            var cam = StateView3D.ClassicCamera;
            if (cam == null) return;
            if (cam != _mainCam)
            {
                _mainCam = cam;
                _mainCamData = cam.GetUniversalAdditionalCameraData();
                _mainDepthRequested = false;
            }
            if (_mainCamData == null) return;
            var opt = needDepth ? CameraOverrideOption.On : CameraOverrideOption.Off;
            if (_mainCamData.requiresDepthOption != opt || _mainDepthRequested != needDepth)
            {
                _mainCamData.requiresDepthOption = opt;
                _mainDepthRequested = needDepth;
            }
        }

        // ---- the room ---------------------------------------------------------------------------------------------------

        private void ClearRoom()
        {
            ShowMirrored();
            ApplyOuterSea(false);
            foreach (var m in _materials) if (m != null) m.DisableKeyword(Keyword);
            _materials.Clear();
            _mirrored.Clear();
            _waterOnly.Clear();
            _surfaces.Clear();
            _surfaceOwners.Clear();
            _outerSea.Clear();
            _planeAreas.Clear();
            _plane = null;
            _featheredBounds = new Vector4(-WaterRules.OpenBound, -WaterRules.OpenBound, WaterRules.OpenBound, WaterRules.OpenBound);
            _level = "";
            _parts = -1;
            _partsRef = null;
            _mirroredScanned = false;
            _applied = ((WaterLook)(-1), default, -1);
            _wasPlanar = false;
            _visWanted = false;
            _mirrorSize = Vector2Int.zero;
            ResetVisibility();
        }

        /// <summary>Finds the room's water materials and its mirror plane (once per room; the parts list is built then).</summary>
        private void ScanRoom(StateView3D world)
        {
            ClearRoom();
            _level = world.MapLevel;
            var parts = world.MapParts;
            _parts = parts.Count;
            _partsRef = parts;
            var seen = new HashSet<Material>();
            foreach (var p in parts)
            {
                if (p.Renderer == null) continue;
                var shared = p.Renderer.sharedMaterials;
                bool water = false, nonWater = false;
                for (int s = 0; s < shared.Length; s++)
                {
                    var m = shared[s];
                    if (m != null && m.shader != null && m.shader.name == "FFXU/Classic/Water")
                    {
                        water = true;
                        if (seen.Add(m)) _materials.Add(m);
                    }
                    else nonWater = true;
                }
                if (!water) continue;
                if (!nonWater) _waterOnly.Add(p.Renderer);
                // mixed meshes (water + taller walls/props on one renderer, e.g. bvyt09) use each water submesh's bounds
                if (nonWater && p.Mesh != null)
                {
                    int added = 0, count = Mathf.Min(p.Mesh.subMeshCount, shared.Length);
                    var toWorld = p.Renderer.localToWorldMatrix;
                    for (int s = 0; s < count; s++)
                    {
                        var m = shared[s];
                        if (m == null || m.shader == null || m.shader.name != "FFXU/Classic/Water") continue;
                        var sub = p.Mesh.GetSubMesh(s);
                        if (sub.indexCount <= 0) continue;
                        _surfaces.Add(new WaterRules.Surface(WaterRules.TransformBounds(sub.bounds, toWorld)));
                        _surfaceOwners.Add((p.Renderer, s));
                        added++;
                    }
                    if (added == 0)
                    {
                        _surfaces.Add(new WaterRules.Surface(p.Renderer.bounds));
                        _surfaceOwners.Add((p.Renderer, -1));
                    }
                }
                else
                {
                    _surfaces.Add(new WaterRules.Surface(p.Renderer.bounds));
                    _surfaceOwners.Add((p.Renderer, -1));
                }
            }
            _plane = WaterRules.FindPlane(_surfaces);
            if (_plane is { } plane)
            {
                _featheredBounds = WaterRules.FeatheredBounds(plane, _surfaces);
                for (int i = 0; i < _surfaces.Count; i++)
                {
                    var s = _surfaces[i];
                    bool onPlane = s.Level && plane.Holds(s.Bounds);
                    bool outer = !onPlane && WaterRules.IsOuterSea(s, plane);
                    if (!onPlane && !outer) continue;
                    if (outer) _outerSea.Add(_surfaceOwners[i]);
                    var b = s.Bounds;
                    _planeAreas.Add(Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z));
                }
                _visAreaCount = 0;
                for (int i = 0; i < _planeAreas.Count && _visAreaCount < _visAreas.Length; i++)
                {
                    var a = _planeAreas[i];
                    _visAreas[_visAreaCount++] = new Vector4(a.xMin, a.yMin, a.xMax, a.yMax);
                }
                // more sheets than the shader takes: one rectangle around the rest (never hides water that is there)
                if (_planeAreas.Count > _visAreas.Length)
                {
                    var u = _visAreas[_visAreas.Length - 1];
                    for (int i = _visAreas.Length; i < _planeAreas.Count; i++)
                    {
                        var a = _planeAreas[i];
                        u = new Vector4(Mathf.Min(u.x, a.xMin), Mathf.Min(u.y, a.yMin), Mathf.Max(u.z, a.xMax), Mathf.Max(u.w, a.yMax));
                    }
                    _visAreas[_visAreas.Length - 1] = u;
                }
            }
        }

        /// <summary>
        /// Lane B159 diagnostic A/B: <c>--missing-geo-legacy</c> restores the pre-B159 mirrored scan for matched before/after captures.
        /// </summary>
        internal static bool LegacyMirroredScan = GameSettings.Flag("missing-geo-legacy");
        /// <summary>Lane B296 diagnostic A/B (dev only): <c>--water-hide-baked</c> hides the game's baked reflection under the planar mirror again.</summary>
        internal static bool HideBaked = BuildFlavor.IsDev && GameSettings.Flag("water-hide-baked");
        /// <summary>Lane B204 diagnostic A/B (dev only): <c>--mirror-legacy-globals</c> skips <see cref="OffscreenCameraGlobals"/> in <see cref="MirrorPass"/>.</summary>
        internal static readonly bool LegacyMirrorGlobals = BuildFlavor.IsDev && GameSettings.Flag("mirror-legacy-globals");

        /// <summary>
        /// The game's own upside-down copies of the land under the plane (lane B65's test, tightened by lane B159):
        /// found the first time the mirror is wanted in the room, so rooms without reflections pay nothing.
        /// </summary>
        private void ScanMirrored(StateView3D world)
        {
            _mirroredScanned = true;
            if (_plane is not { } plane) return;
            var parts = world.MapParts;
            HashSet<long>? above = null;
            bool legacy = LegacyMirroredScan;
            foreach (var p in parts)
            {
                var r = p.Renderer;
                if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                var b = r.bounds;
                if (b.min.y > plane.Height - 2.5f || !plane.Area.Overlaps(new Rect(b.min.x, b.min.z, b.size.x, b.size.z))) continue;
                if (!legacy && b.max.y > plane.Height + WaterRules.MaxReflectionAboveWater) continue;
                bool waterPart = false;
                foreach (var m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name == "FFXU/Classic/Water") waterPart = true;
                if (waterPart) continue;
                above ??= Flora.FloraUnderwater.VerticesAbove(parts, plane.Height);
                var verts = p.Mesh.vertices;
                var norms = p.Mesh.normals;
                if (legacy)
                {
                    int seabedSubs = 0;
                    float mirroredSum = 0;
                    for (int s = 0; s < p.Mesh.subMeshCount; s++)
                    {
                        var tris = p.Mesh.GetTriangles(s);
                        float share = Flora.FloraUnderwater.MirroredShare(verts, norms, tris, r.localToWorldMatrix, plane.Height, plane.Area, above);
                        if (share > 0) { mirroredSum += share; seabedSubs++; }
                    }
                    if (seabedSubs > 0 && mirroredSum / seabedSubs >= MirroredAt) _mirrored.Add(r);
                }
                else
                {
                    int seabed = 0, mirrored = 0;
                    for (int s = 0; s < p.Mesh.subMeshCount; s++)
                    {
                        var tris = p.Mesh.GetTriangles(s);
                        var counts = Flora.FloraUnderwater.MirroredCounts(verts, norms, tris, r.localToWorldMatrix, plane.Height, plane.Area, above);
                        seabed += counts.Seabed;
                        mirrored += counts.Mirrored;
                    }
                    if (WaterRules.IsBakedReflection(b, plane.Height, seabed, mirrored, MirroredAt)) _mirrored.Add(r);
                }
            }
        }

        /// <summary>Lane B159: forces a rescan of baked reflection renderers (used when toggling legacy mode in checks).</summary>
        internal void RescanMirrored()
        {
            ShowMirrored();
            _mirrored.Clear();
            _mirroredScanned = false;
        }

        private void HideMirrored()
        {
            if (_hiddenMirrored.Count > 0) return;
            foreach (var r in _mirrored)
                if (r != null && !r.forceRenderingOff) { r.forceRenderingOff = true; _hiddenMirrored.Add(r); }
        }

        private void ShowMirrored()
        {
            if (_hiddenMirrored.Count == 0) return;
            foreach (var r in _hiddenMirrored) if (r != null) r.forceRenderingOff = false;
            _hiddenMirrored.Clear();
        }

        private static bool IsUnderwater => Underwater.UnderwaterRuntime.Instance is { Sense: { Under: true } };

        private void OnLookChanged(bool classic) => Sync();

        private void LateUpdate() => Sync();

        private void Sync()
        {
            var world = StateView3D.Instance;
            if (world == null || string.IsNullOrEmpty(world.MapLevel))
            {
                if (_level.Length > 0) ClearRoom();
                SyncCameraDepth(false);
                SetGlobals(false, false);
                return;
            }
            if (world.MapLevel != _level || world.MapParts.Count != _parts || !ReferenceEquals(world.MapParts, _partsRef))
                ScanRoom(world);
            var look = Look;
            var clarity = Clarity;
            if (_applied.Look != look || !_applied.Clarity.Equals(clarity) || _applied.Debug != DebugView) Apply(look, clarity);
            bool underwater = IsUnderwater;
            bool planar = look == WaterLook.ClearReflections && Method == WaterReflectionMethod.Planar
                && _plane != null && !underwater && !MirrorHeld;
            // lane B296: the game's baked reflection stays drawn under the mirror (WaterRules.HidesBakedReflection)
            bool hideBaked = WaterRules.HidesBakedReflection(planar, HideBaked);
            if (planar && !_mirroredScanned) ScanMirrored(world);
            if (hideBaked) HideMirrored(); else ShowMirrored();
            if (!planar) _visWanted = false;
            bool needDepth = !LiveLook.Classic && look != WaterLook.Classic && _materials.Count > 0
                && Media.MovieView.Instance is not { PictureVisible: true };
            SyncCameraDepth(needDepth);
            SetGlobals(look != WaterLook.Classic, look == WaterLook.ClearReflections && !underwater);
        }

        /// <summary>Sets or clears the keyword, clarity, and outer-sea surround tags on the room's water.</summary>
        private void Apply(WaterLook look, WaterRules.Clarity clarity)
        {
            _applied = (look, clarity, DebugView);
            foreach (var m in _materials)
            {
                if (m == null) continue;
                if (look == WaterLook.Classic) { m.DisableKeyword(Keyword); continue; }
                var c = clarity.ToShader();
                c.w = BlendMode(m);
                m.SetVector(ClarityId, c);
                m.EnableKeyword(Keyword);
            }
            ApplyOuterSea(look != WaterLook.Classic);
        }

        /// <summary>Lane B164: tags outer open-sea cylinders/bowls so Water.hlsl extends planar reflections to the horizon.</summary>
        private void ApplyOuterSea(bool active)
        {
            float value = active ? 1f : 0f;
            for (int i = 0; i < _outerSea.Count; i++)
            {
                var (r, sub) = _outerSea[i];
                if (r == null) continue;
                if (sub < 0)
                {
                    r.GetPropertyBlock(_outerSeaBlock);
                    _outerSeaBlock.SetFloat(OuterSeaId, value);
                    r.SetPropertyBlock(_outerSeaBlock);
                }
                else
                {
                    r.GetPropertyBlock(_outerSeaBlock, sub);
                    _outerSeaBlock.SetFloat(OuterSeaId, value);
                    r.SetPropertyBlock(_outerSeaBlock, sub);
                }
            }
        }

        /// <summary>The material's blend as Water.hlsl reads it: 0 premultiplied, 1 by alpha, 2 any other.</summary>
        internal static float BlendMode(Material m)
        {
            int src = Mathf.RoundToInt(m.GetFloat("_SrcBlend")), dst = Mathf.RoundToInt(m.GetFloat("_DstBlend"));
            return BlendMode(src, dst);
        }

        /// <summary>
        /// Lane B201 review: the mirror texture's clear colour. A camera's <see cref="Camera.backgroundColor"/> is an sRGB
        /// value (StateView3D stores the look's background as <c>.gamma</c>), and URP turns it to the active colour space
        /// before clearing (<c>CoreUtils.ConvertSRGBToActiveColorSpace</c>), as it did for the old mirror camera. A
        /// RenderGraph texture's <c>clearColor</c> is written as given, so the pass must convert it the same way.
        /// </summary>
        internal static Color MirrorClear(Color background, ColorSpace space) =>
            space == ColorSpace.Linear ? background.linear : background;

        internal static float BlendMode(int src, int dst) =>
            dst == (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha
                ? src == (int)UnityEngine.Rendering.BlendMode.One ? 0 : src == (int)UnityEngine.Rendering.BlendMode.SrcAlpha ? 1 : 2
                : 2;

        private void SetGlobals(bool clear, bool reflections)
        {
            float method = !reflections ? 0 : Method == WaterReflectionMethod.ScreenSpace ? 2 : 1;
            var sea = WaterRules.SeaTuning.For(Sea);
            // y (drawn) is set by PrepareMirrorPass when the mirror is enqueued this frame: never an old picture
            Shader.SetGlobalVector(PlaneId, new Vector4(_plane?.Height ?? 0, 0, PlaneReach, 1));
            Shader.SetGlobalVector(ReflectId, new Vector4(method, Ripple, F0Override ?? F0, DebugView));
            Shader.SetGlobalVector(ClearId, new Vector4(clear ? 1 : 0, Tint, 0, 0));
            Shader.SetGlobalVector(SeaId, sea.ToSeaVector());
            Shader.SetGlobalVector(BoundsId, _featheredBounds);
            Shader.SetGlobalVector(SeaExtraId, sea.ToExtraVector());
        }

        // ---- the mirror (lane B201: in-RenderGraph pass on ClassicCamera, eliminating SubmitRenderRequest) ------------

        private bool PrepareMirrorPass(ScriptableRenderContext context, Camera main, UniversalAdditionalCameraData mainData)
        {
            if (_mirrorPass == null) return false;
            // re-sync in case F7 or a UI Toolkit click changed the setting after LateUpdate
            Sync();
            _visWanted = false;
            if (!OnDemandRendering.willCurrentFrameRender) return false;
            if (Media.MovieView.Instance is { PictureVisible: true } || IsUnderwater)
            {
                _wasPlanar = false;
                return false;
            }
            if (_plane is not { } plane || Look != WaterLook.ClearReflections || Method != WaterReflectionMethod.Planar
                || !main.isActiveAndEnabled || main.pixelWidth <= 0 || main.pixelHeight <= 0 || MirrorHeld)
            {
                _wasPlanar = false;
                return false;
            }
            if (!_wasPlanar || main.pixelWidth != _lastPixelW || main.pixelHeight != _lastPixelH)
            {
                ResetVisibility();
                _wasPlanar = true;
                _lastPixelW = main.pixelWidth;
                _lastPixelH = main.pixelHeight;
            }
            if (!Wanted(main, plane)) { _visWanted = false; return false; }
            // lane B127: the visibility test runs with the world camera this frame; its result comes back a frame or two
            // late. A camera cut starts over (drawn), so a new view's first frame has its mirror.
            _visWanted = _visPass != null && VisibilityGate;
            var eye = main.transform.position;
            var fwd = main.transform.forward;
            if (_hadEye && WaterRules.CameraCut(_lastEye, _lastFwd, eye, fwd)) ResetVisibility();
            _lastEye = eye; _lastFwd = fwd; _hadEye = true;
            if (VisibilityGate && !_vis.Shown)
            {
                HiddenFrame = Time.frameCount;
                _shownSince = float.NaN;
                _fadeIn = true;
                return false;
            }
            // back after being hidden: fade in from the game's own look (never a stale or black mirror)
            _shownSince = WaterRules.ShownSince(_shownSince, _fadeIn, Time.unscaledTime);
            _fadeIn = true;
            MirrorStrength = WaterRules.Fade(Time.unscaledTime - _shownSince);

            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            bool enqueued = EnqueueMirror(context, main, mainData, plane);
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            MirrorMs = elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            // the water may read it this frame only if the mirror pass was enqueued
            if (enqueued) Shader.SetGlobalVector(PlaneId, new Vector4(plane.Height, 1, PlaneReach, MirrorStrength));
            else MirrorStrength = 1;
            return enqueued;
        }

        private bool EnqueueMirror(ScriptableRenderContext context, Camera main, UniversalAdditionalCameraData mainData, WaterRules.Plane plane)
        {
            float scale = Quality == 0 ? .25f : .5f;
            var size = WaterRules.ReflectionSize(main.pixelWidth, main.pixelHeight, scale);
            var cam = MirrorCamera();
            int mask = Probe == 1 ? 0 : main.cullingMask;
            cam.cullingMask = mask;
            cam.nearClipPlane = main.nearClipPlane;
            cam.farClipPlane = main.farClipPlane;
            cam.fieldOfView = main.fieldOfView;
            cam.aspect = main.aspect;
            var mirror = WaterRules.Mirror(plane.Height);
            var view = main.worldToCameraMatrix * mirror;
            var eye = main.transform.position;
            var mirrorEye = new Vector3(eye.x, 2 * plane.Height - eye.y, eye.z);
            cam.transform.SetPositionAndRotation(mirrorEye, main.transform.rotation);
            cam.worldToCameraMatrix = view;
            var proj = main.projectionMatrix;
            cam.projectionMatrix = proj;
            // the near plane on the water: nothing under the surface shows in the mirror
            var cpos = view.MultiplyPoint(new Vector3(0, plane.Height, 0));
            var cnormal = view.MultiplyVector(Vector3.up).normalized;
            var oblique = cam.CalculateObliqueMatrix(new Vector4(cnormal.x, cnormal.y, cnormal.z, -Vector3.Dot(cpos, cnormal)));
            cam.projectionMatrix = oblique;
            // lane B127: cull to the part of the view the water covers (what can show in it, with the ripple's margin)
            cam.cullingMatrix = WaterRules.CullingFor(_rect, proj) * view;

            if (!cam.TryGetCullingParameters(out var cullParams)) return false;
            // Mirror draws no shadows and no lighting probes: skip shadow-caster culling.
            cullParams.cullingOptions &= ~CullingOptions.ShadowCasters;

            LowCulled = Probe == 1 ? 0 : CullSmall(main, plane, size.y, Quality == 0 ? LowCullPixels : 0);
            CullingResults cullResults;
            try { cullResults = context.Cull(ref cullParams); }
            finally
            {
                for (int i = 0; i < _culled.Count; i++) if (_culled[i] != null) _culled[i].forceRenderingOff = false;
                _culled.Clear();
            }

            _mirrorSize = size;
            _mirrorPass!.Prepare(cam, cullResults, mask, size, MirrorClear(main.backgroundColor, QualitySettings.activeColorSpace),
                view, oblique, mirrorEye);
            mainData.scriptableRenderer.EnqueuePass(_mirrorPass);
            if (_globalsProbeCallback != null && _visMat != null)
            {
                _globalsProbePass ??= new MirrorGlobalsProbePass(_visMat);
                _globalsProbePass.Arm();
                mainData.scriptableRenderer.EnqueuePass(_globalsProbePass);
            }
            MirrorFrame = Time.frameCount;
            return true;
        }

        /// <summary>Lane B204 dev check: schedules a one-shot GPU readback of the URP camera globals active right after <see cref="MirrorPass"/>.</summary>
        internal bool RequestMirrorGlobalsProbe(Action<Vector4[]> onSample)
        {
            if (_visMat == null || !SystemInfo.supportsAsyncGPUReadback) return false;
            _globalsProbeCallback = onSample;
            return true;
        }

        /// <summary>Lane B127: the visibility test starts over (a new room, a camera cut): the mirror draws at once.</summary>
        private void ResetVisibility()
        {
            _vis = WaterRules.Visibility.Unknown;
            _visGeneration++;
            _hadEye = false;
            _shownSince = float.NaN;
            _fadeIn = false;
            MirrorStrength = 1;
            VisibleShare = -1;
        }

        /// <summary>Lane B127: one read-back of the visibility grid (a frame or two late; dropped after a cut or room change).</summary>
        private void OnVisibility(AsyncGPUReadbackRequest request)
        {
            _visPending = Math.Max(0, _visPending - 1);
            int generation = _visPass?.Completed() ?? -1;
            if (_visPass == null || generation != _visGeneration) return;
            if (request.hasError || request.layerDataSize <= 0)
            {
                _vis = WaterRules.NextVisibility(_vis, float.NaN);
                return;
            }
            var data = request.GetData<byte>();
            int seen = 0;
            for (int i = 0; i < data.Length; i++) if (data[i] > 127) seen++;
            float share = data.Length > 0 ? (float)seen / data.Length : float.NaN;
            VisibleShare = share;
            VisibilityResults++;
            _vis = WaterRules.NextVisibility(_vis, share);
        }

        /// <summary>Whether the mirror is worth drawing: the eye above the water and a visible share of the plane in view.</summary>
        private bool Wanted(Camera main, WaterRules.Plane plane)
        {
            if (main.transform.position.y <= plane.Height + .5f) return false;
            var vp = main.projectionMatrix * main.worldToCameraMatrix;
            float coverage = 0;
            // lane B127: and the part of the view the water covers, which the mirror's culling keeps to
            _rect = WaterRules.EmptyRect;
            for (int i = 0; i < _planeAreas.Count; i++)
            {
                coverage += WaterRules.ScreenCoverage(vp, _planeAreas[i], plane.Height, _clipA, _clipB);
                WaterRules.ScreenRect(vp, _planeAreas[i], plane.Height, ref _rect, _clipA, _clipB);
            }
            return coverage >= WaterRules.MinScreenCoverage;
        }

        private readonly List<Renderer> _culled = new();

        /// <summary>
        /// Lane B127: the mirror's own cull. Map parts wholly under the water, and on Low those smaller than
        /// <paramref name="minPixels"/> in the mirror's picture (<paramref name="mirrorHeight"/> pixels high), are kept
        /// from drawing for the mirror only, then shown again; parts something else hid stay as they were.
        /// </summary>
        private int CullSmall(Camera main, WaterRules.Plane plane, int mirrorHeight, float minPixels)
        {
            var world = StateView3D.Instance;
            if (world == null) return 0;
            var parts = world.MapParts;
            var eye = main.transform.position;
            float pixelsPerUnit = mirrorHeight / (2 * Mathf.Tan(main.fieldOfView * .5f * Mathf.Deg2Rad));
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null || r.forceRenderingOff || !r.enabled) continue;
                if (_waterOnly.Contains(r)) { r.forceRenderingOff = true; _culled.Add(r); continue; }
                var b = r.bounds;
                if (WaterRules.MirrorSkips(b.center, b.extents.magnitude, eye, plane.Height, pixelsPerUnit, minPixels))
                {
                    r.forceRenderingOff = true;
                    _culled.Add(r);
                }
            }
            return _culled.Count;
        }

        private Camera MirrorCamera()
        {
            if (_mirror != null) return _mirror;
            var go = new GameObject("FFXU water mirror camera") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _mirror = go.AddComponent<Camera>();
            _mirror.enabled = false;
            _mirror.cameraType = CameraType.Reflection;
            return _mirror;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != StateView3D.ClassicCamera) return;
            if (_mainCam != camera || _mainCamData == null)
            {
                _mainCam = camera;
                _mainCamData = camera.GetUniversalAdditionalCameraData();
            }
            var camData = _mainCamData;
            if (camData == null) return;
            PrepareMirrorPass(context, camera, camData);
            // lane B127: the visibility test, with the world camera, while the mirror is wanted this frame
            if (_visWanted && _visPass != null && _plane is { } plane && _visPending < 3)
            {
                _visPass.Prepare(plane.Height, _visAreas, _visAreaCount, _visGeneration);
                camData.scriptableRenderer.EnqueuePass(_visPass);
            }
        }

        /// <summary>
        /// Lane B201: renders the planar reflection directly inside <see cref="StateView3D.ClassicCamera"/>'s URP
        /// RenderGraph instead of calling <c>RenderPipeline.SubmitRenderRequest</c> on a second camera (which paid a
        /// full second RenderGraph compile, <c>context.Submit()</c>, and SSAO toggle on the main thread every frame).
        /// </summary>
        private sealed class MirrorPass : ScriptableRenderPass
        {
            private static readonly ShaderTagId[] ShaderTags =
            {
                new ShaderTagId("UniversalForward"),
                new ShaderTagId("UniversalForwardOnly"),
                new ShaderTagId("SRPDefaultUnlit"),
            };
            private static readonly ShaderTagId CardCoreTag = new ShaderTagId(ClassicMaterials.CardCorePassName);

            private Camera _mirrorCam = null!;
            private CullingResults _cullResults;
            private int _cullingMask;
            private Vector2Int _size;
            private Color _background;
            private Matrix4x4 _mirrorView, _mirrorProj;
            private Vector3 _mirrorEye;
            private bool _ready;
            private readonly Plane[] _frustumPlanes = new Plane[6];
            private readonly Vector4[] _clipPlanes = new Vector4[6];

            internal MirrorPass(ProfilingSampler sampler)
            {
                profilingSampler = sampler;
                // Runs right before URP's SetupRenderGraphCameraProperties (UniversalRendererRenderGraph.cs), so
                // URP unconditionally restores all main-camera matrices, y-flip, and shader globals before shadows,
                // prepasses, and opaques — whether ClassicCamera targets an intermediate RT or the backbuffer.
                renderPassEvent = RenderPassEvent.BeforeRendering;
            }

            internal void Prepare(
                Camera mirrorCam,
                CullingResults cullResults,
                int cullingMask,
                Vector2Int size,
                Color background,
                Matrix4x4 mirrorView,
                Matrix4x4 mirrorProj,
                Vector3 mirrorEye)
            {
                _mirrorCam = mirrorCam;
                _cullResults = cullResults;
                _cullingMask = cullingMask;
                _size = size;
                _background = background;
                _mirrorView = mirrorView;
                _mirrorProj = mirrorProj;
                _mirrorEye = mirrorEye;
                _ready = true;
            }

            private sealed class Data
            {
                public TextureHandle Color;
                public RendererListHandle OpaqueList;
                public RendererListHandle CardCoreList;
                public RendererListHandle TransparentList;
                public OffscreenCameraGlobals.Params Globals;
                public Plane[] FrustumPlanes = null!;
                public Vector4[] ClipPlanes = null!;
                public Vector4 SavedShadow, SavedSeeFrom;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                if (!_ready || _size.x <= 0 || _size.y <= 0) return;
                _ready = false;

                var cameraData = frameData.Get<UniversalCameraData>();
                var color = graph.CreateTexture(new TextureDesc(_size.x, _size.y)
                {
                    colorFormat = GraphicsFormat.R8G8B8A8_UNorm,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = true,
                    clearColor = _background,
                    name = "FFXU water mirror",
                });
                var depth = graph.CreateTexture(new TextureDesc(_size.x, _size.y)
                {
                    format = GraphicsFormatUtility.GetDepthStencilFormat(24),
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = true,
                    clearColor = Color.clear,
                    name = "FFXU water mirror depth",
                });

                var opaqueDraw = new DrawingSettings(ShaderTags[0], new SortingSettings(_mirrorCam) { criteria = cameraData.defaultOpaqueSortFlags })
                {
                    enableDynamicBatching = false,
                    enableInstancing = true,
                    perObjectData = PerObjectData.None,
                };
                var transpDraw = new DrawingSettings(ShaderTags[0], new SortingSettings(_mirrorCam) { criteria = SortingCriteria.CommonTransparent })
                {
                    enableDynamicBatching = false,
                    enableInstancing = true,
                    perObjectData = PerObjectData.None,
                };
                for (int i = 1; i < ShaderTags.Length; i++)
                {
                    opaqueDraw.SetShaderPassName(i, ShaderTags[i]);
                    transpDraw.SetShaderPassName(i, ShaderTags[i]);
                }

                var opaqueFilter = new FilteringSettings(RenderQueueRange.opaque, _cullingMask);
                var transpFilter = new FilteringSettings(RenderQueueRange.transparent, _cullingMask);
                var coreDraw = new DrawingSettings(CardCoreTag, new SortingSettings(_mirrorCam) { criteria = cameraData.defaultOpaqueSortFlags })
                {
                    enableDynamicBatching = false,
                    enableInstancing = true,
                    perObjectData = PerObjectData.None,
                };

                var opaqueParams = new RendererListParams(_cullResults, opaqueDraw, opaqueFilter);
                var coreParams = new RendererListParams(_cullResults, coreDraw, transpFilter);
                var transpParams = new RendererListParams(_cullResults, transpDraw, transpFilter);

                using var builder = graph.AddRasterRenderPass<Data>("FFXU water mirror", out var pass, profilingSampler);
                pass.Color = color;
                pass.OpaqueList = graph.CreateRendererList(opaqueParams);
                pass.CardCoreList = graph.CreateRendererList(coreParams);
                pass.TransparentList = graph.CreateRendererList(transpParams);
                pass.Globals = OffscreenCameraGlobals.Perspective(
                    _mirrorView, _mirrorProj, _mirrorEye,
                    _mirrorCam.nearClipPlane, _mirrorCam.farClipPlane,
                    _size.x, _size.y, msaaSamples: 1);
                pass.FrustumPlanes = _frustumPlanes;
                pass.ClipPlanes = _clipPlanes;
                pass.SavedShadow = Shader.GetGlobalVector(ShadowId);
                pass.SavedSeeFrom = Shader.GetGlobalVector(SeeFromId);

                builder.UseRendererList(pass.OpaqueList);
                builder.UseRendererList(pass.CardCoreList);
                builder.UseRendererList(pass.TransparentList);
                builder.SetRenderAttachment(color, 0, AccessFlags.WriteAll);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.WriteAll);
                builder.SetGlobalTextureAfterPass(color, ReflectionId);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    bool yFlipped = SystemInfo.graphicsUVStartsAtTop
                        && ctx.GetTextureUVOrigin(p.Color) == TextureUVOrigin.BottomLeft;
                    cmd.SetGlobalFloat(MirrorId, 1f);
                    cmd.SetGlobalVector(ShadowId, Vector4.zero);
                    cmd.SetGlobalVector(SeeFromId, Vector4.zero);
                    // Lane B204: set the full URP per-camera shader globals for the mirror target so shaders never read
                    // the previous camera's _ScaledScreenParams, _ProjectionParams, _ZBufferParams, _GlobalMipBias,
                    // unity_OrthoParams, inverse matrices or _Time. URP's SetupRenderGraphCameraProperties restores
                    // camera variables, matrices and time right after BeforeRendering, and DrawObjectsPass restores
                    // _ScaleBiasRt and _AlphaToMaskAvailable before opaques and transparents.
                    if (LegacyMirrorGlobals)
                    {
                        cmd.SetGlobalVector(OffscreenCameraGlobals.WorldSpaceCameraPosId,
                            new Vector4(p.Globals.Eye.x, p.Globals.Eye.y, p.Globals.Eye.z, 0f));
                        cmd.SetViewProjectionMatrices(p.Globals.View, p.Globals.Projection);
                    }
                    else
                    {
                        OffscreenCameraGlobals.Apply(cmd, in p.Globals, yFlipped, p.FrustumPlanes, p.ClipPlanes);
                    }
                    cmd.SetInvertCulling(true);

                    cmd.DrawRendererList(p.OpaqueList);
                    cmd.DrawRendererList(p.CardCoreList);
                    cmd.DrawRendererList(p.TransparentList);

                    cmd.SetInvertCulling(false);
                    cmd.SetGlobalFloat(MirrorId, 0f);
                    cmd.SetGlobalVector(ShadowId, p.SavedShadow);
                    cmd.SetGlobalVector(SeeFromId, p.SavedSeeFrom);
                });
            }
        }

        /// <summary>Lane B127: after the frame's world camera drew the grid, ask for it back (read on a later frame).</summary>
        private void RequestVisibility()
        {
            if (_visPass == null || !_visPass.TakeDrawn(out int generation)) return;
            _visPending++;
            if (!_visPass.Request(generation, _visDone))
            {
                _visPending = Math.Max(0, _visPending - 1);
                if (generation == _visGeneration) _vis = WaterRules.NextVisibility(_vis, float.NaN);
            }
        }

        /// <summary>
        /// Lane B127: the visibility test. After the opaque scene (with the world camera), a coarse grid of the view
        /// (<see cref="Width"/> × <see cref="Height"/> cells, R8) marks where the water plane lies in front of the scene's
        /// depth inside one of the room's level water sheets (<c>Resources/WaterVisibility.shader</c>; the rule per ray is
        /// <see cref="WaterRules.WaterSeen"/>). The grid is read back after the camera has drawn, a frame or two late, and
        /// <see cref="WaterRules.NextVisibility"/> keeps the mirror from drawing while the water is hidden.
        /// </summary>
        private sealed class VisibilityPass : ScriptableRenderPass, IDisposable
        {
            internal const int Width = 128, Height = 72, MaxAreas = 32;
            private static readonly int AreasId = Shader.PropertyToID("_FfxuVisAreas"),
                ParamsId = Shader.PropertyToID("_FfxuVisParams"), GridId = Shader.PropertyToID("_FfxuVisGrid"),
                DepthId = Shader.PropertyToID("_FfxuVisDepth");
            private readonly WaterRuntime _owner;
            private readonly Material _material;
            private readonly RenderTexture _grid;
            private readonly RTHandle _handle;
            private readonly List<int> _requested = new(4);
            private int _generation, _drawnGeneration = -1;

            internal VisibilityPass(WaterRuntime owner, Material material)
            {
                _owner = owner;
                _material = material;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                _grid = new RenderTexture(new RenderTextureDescriptor(Width, Height, GraphicsFormat.R8_UNorm, GraphicsFormat.None))
                    { name = "FFXU water visibility", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _grid.Create();
                _handle = RTHandles.Alloc(_grid);
            }

            internal void Prepare(float height, Vector4[] areas, int count, int generation)
            {
                _material.SetVectorArray(AreasId, areas);
                _material.SetVector(ParamsId, new Vector4(height, count, 1, 0));
                _material.SetVector(GridId, new Vector4(Width, Height, 0, 0));
                _generation = generation;
            }

            /// <summary>The grid was drawn this frame (and for which generation of the state); clears the mark.</summary>
            internal bool TakeDrawn(out int generation)
            {
                generation = _drawnGeneration;
                _drawnGeneration = -1;
                return generation >= 0;
            }

            internal bool Request(int generation, Action<AsyncGPUReadbackRequest> done)
            {
                if (!_grid.IsCreated()) return false;
                _requested.Add(generation);
                int countBefore = _requested.Count;
                try
                {
                    AsyncGPUReadback.Request(_grid, 0, TextureFormat.R8, done);
                    return true;
                }
                catch
                {
                    if (_requested.Count == countBefore) _requested.RemoveAt(_requested.Count - 1);
                    return false;
                }
            }

            /// <summary>The generation of the oldest read-back still out (read-backs complete in order).</summary>
            internal int Completed()
            {
                if (_requested.Count == 0) return -1;
                int g = _requested[0];
                _requested.RemoveAt(0);
                return g;
            }

            private sealed class Data
            {
                public Material Material = null!;
                public TextureHandle Depth;
                public int PassIndex;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                // Prefer URP's 1x resolved _CameraDepthTexture (copied AfterOpaques for Remastered water & SSAO) so we
                // do not break activeDepthTexture out of depth-attachment layout before transparents.
                var depth = resources.cameraDepthTexture.IsValid() ? resources.cameraDepthTexture : resources.activeDepthTexture;
                if (!depth.IsValid()) return;
                if (!_grid.IsCreated() && !_grid.Create()) return;
                var desc = graph.GetTextureDesc(depth);
                int passIndex = !desc.bindTextureMS ? 0
                    : desc.msaaSamples == MSAASamples.MSAA2x ? 1
                    : desc.msaaSamples == MSAASamples.MSAA4x ? 2
                    : desc.msaaSamples == MSAASamples.MSAA8x ? 3 : 0;
                var target = graph.ImportTexture(_handle);
                using var builder = graph.AddRasterRenderPass<Data>("FFXU water visibility", out var pass);
                pass.Material = _material;
                pass.Depth = depth;
                pass.PassIndex = passIndex;
                builder.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
                builder.UseTexture(depth, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(DepthId, p.Depth);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, p.PassIndex, MeshTopology.Triangles, 3, 1);
                });
                _drawnGeneration = _generation;
            }

            public void Dispose()
            {
                _handle.Release();
                _grid.Release();
                UnityEngine.Object.Destroy(_grid);
            }
        }

        /// <summary>
        /// Lane B204 dev-only probe: enqueued at <see cref="RenderPassEvent.BeforeRendering"/> immediately after
        /// <see cref="MirrorPass"/> (and before URP's <c>SetupRenderGraphCameraProperties</c>) on a single requested
        /// frame during <c>--selftest-water</c> to read back the live GPU camera globals.
        /// </summary>
        private sealed class MirrorGlobalsProbePass : ScriptableRenderPass, IDisposable
        {
            private readonly Material _material;
            private readonly RenderTexture _rt;
            private readonly RTHandle _handle;
            private bool _armed, _drawn;

            internal MirrorGlobalsProbePass(Material material)
            {
                _material = material;
                renderPassEvent = RenderPassEvent.BeforeRendering;
                _rt = new RenderTexture(new RenderTextureDescriptor(4, 1, GraphicsFormat.R32G32B32A32_SFloat, GraphicsFormat.None))
                    { name = "FFXU mirror globals probe", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _rt.Create();
                _handle = RTHandles.Alloc(_rt);
            }

            internal void Arm() { _armed = true; _drawn = false; }
            internal bool TakeDrawn() { if (!_drawn) return false; _drawn = false; return true; }

            internal void RequestReadback(Action<Vector4[]> onSample)
            {
                if (!_rt.IsCreated()) return;
                AsyncGPUReadback.Request(_rt, 0, TextureFormat.RGBAFloat, req =>
                {
                    if (req.hasError) { onSample(Array.Empty<Vector4>()); return; }
                    var data = req.GetData<Vector4>();
                    var copy = new Vector4[data.Length];
                    data.CopyTo(copy);
                    onSample(copy);
                });
            }

            private sealed class Data { public Material Material = null!; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                if (!_armed) return;
                _armed = false;
                if (!_rt.IsCreated() && !_rt.Create()) return;
                var target = graph.ImportTexture(_handle);
                using var builder = graph.AddRasterRenderPass<Data>("FFXU mirror globals probe", out var pass);
                pass.Material = _material;
                builder.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 4, MeshTopology.Triangles, 3, 1);
                });
                _drawn = true;
            }

            public void Dispose()
            {
                _handle.Release();
                _rt.Release();
                UnityEngine.Object.Destroy(_rt);
            }
        }
    }
}
