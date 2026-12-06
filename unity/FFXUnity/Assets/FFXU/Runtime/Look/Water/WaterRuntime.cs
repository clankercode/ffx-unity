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
    /// <para>The reflections are a planar mirror: a second camera, mirrored about the room's main water plane
    /// (<see cref="WaterRules.FindPlane"/>), draws the room at half (High) or a quarter (Low) of the view's size before
    /// the world camera, and the water reads it at its own screen position. Screen-space reflections (a march over the
    /// depth buffer) are kept for comparison (<c>--water-reflect=ssr</c>). Where the game draws its own upside-down copy
    /// of the land under the water (Kilika woods' river), that copy is hidden while the mirror replaces it, so nothing is
    /// doubled.</para>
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
        /// <summary><c>--water-quality=low|high</c> for this run, else null.</summary>
        public static readonly int? ForcedQuality = GameSettings.Arg("water-quality")?.ToLowerInvariant() switch
        {
            "low" or "0" => 0,
            "high" or "1" => 1,
            _ => null,
        };
        /// <summary><c>--water-clarity=default|clearer</c> for this run (the gallery's two clarity levels).</summary>
        public static readonly bool ForcedClearer = GameSettings.Arg("water-clarity")?.ToLowerInvariant() == "clearer";

        /// <summary>The setting as it takes effect: Classic under the Classic look, else the run's, else the user's.</summary>
        public static WaterLook Effective(UserSettings settings) =>
            LiveLook.Classic ? WaterLook.Classic : Forced ?? settings.Water;
        /// <summary>The Settings row's value.</summary>
        public static string Label(UserSettings settings) =>
            LiveLook.Classic ? "Classic (classic look)"
            : Forced is { } f ? WaterRules.Label(f) + " (this run)" : WaterRules.Label(settings.Water);
        /// <summary>The reflection quality row's value: High draws the mirror at half the view's size, Low a quarter.</summary>
        public static string QualityLabel(UserSettings settings) =>
            LiveLook.Classic ? "- (classic look)"
            : (ForcedQuality ?? settings.WaterQuality) == 0 ? "Low (quarter size)" + (ForcedQuality != null ? " (this run)" : "")
            : "High (half size)" + (ForcedQuality != null ? " (this run)" : "");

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
        public int Quality => QualityOverride ?? ForcedQuality ?? Mathf.Clamp(UserSettings.Current.WaterQuality, 0, 1);
        public WaterRules.Clarity Clarity => ClarityOverride ?? (ForcedClearer ? WaterRules.Clarity.Clearer : WaterRules.Clarity.Default);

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
        internal Vector2Int MirrorSize => _rt != null ? new Vector2Int(_rt.width, _rt.height) : Vector2Int.zero;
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
            ReflectionId = Shader.PropertyToID("_FfxuWaterReflection"), PlaneId = Shader.PropertyToID("_FfxuWaterPlane"),
            ReflectId = Shader.PropertyToID("_FfxuWaterReflect"), ClearId = Shader.PropertyToID("_FfxuWaterClear"),
            MirrorId = Shader.PropertyToID("_FfxuWaterMirror"), ShadowId = Shader.PropertyToID("_FfxuShadow"),
            DepthId = Shader.PropertyToID("_FfxuWaterDepth"), DepthSrcId = Shader.PropertyToID("_FfxuWaterDepthSrc");
        internal const string Keyword = "FFXU_WATER_CLEAR";

        private readonly List<Material> _materials = new();
        private readonly List<Renderer> _mirrored = new();
        private readonly List<Renderer> _hiddenMirrored = new();
        private readonly List<WaterRules.Surface> _surfaces = new();
        private readonly List<Rect> _planeAreas = new();
        private WaterRules.Plane? _plane;
        private string _level = "";
        private int _parts = -1;
        private IReadOnlyList<ClassicLibrary.Part>? _partsRef;
        private bool _mirroredScanned, _renderingMirror;
        private (WaterLook Look, WaterRules.Clarity Clarity, int Debug) _applied = ((WaterLook)(-1), default, -1);

        private Camera? _mirror;
        private UniversalAdditionalCameraData? _mirrorData;
        private RenderTexture? _rt;
        private UniversalRenderPipeline.SingleCameraRequest? _request;
        private Material? _depthMat;
        private DepthCopyPass? _depthPass;
        private readonly Vector4[] _clipA = new Vector4[16], _clipB = new Vector4[16];
        private readonly UnityEngine.Rendering.ProfilingSampler _sampler = new UnityEngine.Rendering.ProfilingSampler("FFXU water mirror");
        private UnityEngine.Events.UnityAction _beforeRender = null!;
        private Action<ScriptableRenderContext, Camera> _beginCamera = null!;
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
            _beforeRender = BeforeRender;
            _beginCamera = BeginCamera;
            _lookChanged = OnLookChanged;
            Application.onBeforeRender += _beforeRender;
            RenderPipelineManager.beginCameraRendering += _beginCamera;
            LiveLook.Changed += _lookChanged;
            Shader.SetGlobalFloat(MirrorId, 0);
            Shader.SetGlobalTexture(ReflectionId, Texture2D.blackTexture);
            Shader.SetGlobalTexture(DepthId, EmptyDepthTexture());
            var depthShader = Resources.Load<Shader>("WaterDepthCopy");
            if (depthShader != null)
            {
                _depthMat = CoreUtils.CreateEngineMaterial(depthShader);
                _depthPass = new DepthCopyPass(_depthMat);
            }
            SetGlobals(false, false);
        }

        private static Texture2D EmptyDepthTexture() =>
            SystemInfo.usesReversedZBuffer ? Texture2D.blackTexture : Texture2D.whiteTexture;

        private void OnDestroy()
        {
            Application.onBeforeRender -= _beforeRender;
            RenderPipelineManager.beginCameraRendering -= _beginCamera;
            LiveLook.Changed -= _lookChanged;
            ClearRoom();
            if (_mirror != null) Destroy(_mirror.gameObject);
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
            CoreUtils.Destroy(_depthMat);
            _depthMat = null;
            _depthPass = null;
            Shader.SetGlobalFloat(MirrorId, 0);
            Shader.SetGlobalTexture(ReflectionId, Texture2D.blackTexture);
            Shader.SetGlobalTexture(DepthId, EmptyDepthTexture());
            Shader.SetGlobalTexture(DepthSrcId, EmptyDepthTexture());
            SetGlobals(false, false);
            if (Instance == this) Instance = null;
        }

        // ---- the room ---------------------------------------------------------------------------------------------------

        private void ClearRoom()
        {
            ShowMirrored();
            foreach (var m in _materials) if (m != null) m.DisableKeyword(Keyword);
            _materials.Clear();
            _mirrored.Clear();
            _surfaces.Clear();
            _planeAreas.Clear();
            _plane = null;
            _level = "";
            _parts = -1;
            _partsRef = null;
            _mirroredScanned = false;
            _applied = ((WaterLook)(-1), default, -1);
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
                        added++;
                    }
                    if (added == 0) _surfaces.Add(new WaterRules.Surface(p.Renderer.bounds));
                }
                else _surfaces.Add(new WaterRules.Surface(p.Renderer.bounds));
            }
            _plane = WaterRules.FindPlane(_surfaces);
            if (_plane is { } plane)
            {
                for (int i = 0; i < _surfaces.Count; i++)
                {
                    var s = _surfaces[i];
                    if (!s.Level || !plane.Holds(s.Bounds)) continue;
                    var b = s.Bounds;
                    _planeAreas.Add(Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z));
                }
            }
        }

        /// <summary>
        /// The game's own upside-down copies of the land under the plane (lane B65's test): found the first time the
        /// mirror is wanted in the room, so rooms without reflections pay nothing.
        /// </summary>
        private void ScanMirrored(StateView3D world)
        {
            _mirroredScanned = true;
            if (_plane is not { } plane) return;
            var parts = world.MapParts;
            HashSet<long>? above = null;
            foreach (var p in parts)
            {
                var r = p.Renderer;
                if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                var b = r.bounds;
                if (b.min.y > plane.Height - 2.5f || !plane.Area.Overlaps(new Rect(b.min.x, b.min.z, b.size.x, b.size.z))) continue;
                bool waterPart = false;
                foreach (var m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name == "FFXU/Classic/Water") waterPart = true;
                if (waterPart) continue;
                above ??= Flora.FloraUnderwater.VerticesAbove(parts, plane.Height);
                var verts = p.Mesh.vertices;
                var norms = p.Mesh.normals;
                int seabed = 0;
                float mirrored = 0;
                for (int s = 0; s < p.Mesh.subMeshCount; s++)
                {
                    var tris = p.Mesh.GetTriangles(s);
                    float share = Flora.FloraUnderwater.MirroredShare(verts, norms, tris, r.localToWorldMatrix, plane.Height, plane.Area, above);
                    if (share > 0) { mirrored += share; seabed++; }
                }
                if (seabed > 0 && mirrored / seabed >= MirroredAt) _mirrored.Add(r);
            }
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
            if (planar && !_mirroredScanned) ScanMirrored(world);
            if (planar) HideMirrored(); else ShowMirrored();
            SetGlobals(look != WaterLook.Classic, look == WaterLook.ClearReflections && !underwater);
        }

        /// <summary>Sets or clears the keyword and the clarity on the room's water materials.</summary>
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
        }

        /// <summary>The material's blend as Water.hlsl reads it: 0 premultiplied, 1 by alpha, 2 any other.</summary>
        internal static float BlendMode(Material m)
        {
            int src = Mathf.RoundToInt(m.GetFloat("_SrcBlend")), dst = Mathf.RoundToInt(m.GetFloat("_DstBlend"));
            return BlendMode(src, dst);
        }

        internal static float BlendMode(int src, int dst) =>
            dst == (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha
                ? src == (int)UnityEngine.Rendering.BlendMode.One ? 0 : src == (int)UnityEngine.Rendering.BlendMode.SrcAlpha ? 1 : 2
                : 2;

        private void SetGlobals(bool clear, bool reflections)
        {
            float method = !reflections ? 0 : Method == WaterReflectionMethod.ScreenSpace ? 2 : 1;
            // y (drawn) is set by BeforeRender when the mirror is drawn this frame: never an old picture
            Shader.SetGlobalVector(PlaneId, new Vector4(_plane?.Height ?? 0, 0, PlaneReach, 1));
            Shader.SetGlobalVector(ReflectId, new Vector4(method, Ripple, F0Override ?? F0, DebugView));
            Shader.SetGlobalVector(ClearId, new Vector4(clear ? 1 : 0, Tint, 0, 0));
        }

        // ---- the mirror ---------------------------------------------------------------------------------------------------

        private void BeforeRender()
        {
            if (_renderingMirror || MirrorFrame == Time.frameCount) return;
            // re-sync in case F7 or a UI Toolkit click changed the setting after LateUpdate
            Sync();
            if (!OnDemandRendering.willCurrentFrameRender) return;
            if (Media.MovieView.Instance is { PictureVisible: true } || IsUnderwater) return;
            var main = StateView3D.ClassicCamera;
            if (_plane is not { } plane || Look != WaterLook.ClearReflections || Method != WaterReflectionMethod.Planar
                || main == null || !main.isActiveAndEnabled || main.pixelWidth <= 0 || main.pixelHeight <= 0 || MirrorHeld) return;
            if (!Wanted(main, plane)) return;
            bool rendered;
            using (new ProfilingScope(_sampler))
                rendered = RenderMirror(main, plane);
            // the water may read it this frame only if the mirror actually drew
            if (rendered) Shader.SetGlobalVector(PlaneId, new Vector4(plane.Height, 1, PlaneReach, 1));
        }

        /// <summary>Whether the mirror is worth drawing: the eye above the water and a visible share of the plane in view.</summary>
        private bool Wanted(Camera main, WaterRules.Plane plane)
        {
            if (main.transform.position.y <= plane.Height + .5f) return false;
            var vp = main.projectionMatrix * main.worldToCameraMatrix;
            float coverage = 0;
            for (int i = 0; i < _planeAreas.Count; i++)
            {
                coverage += WaterRules.ScreenCoverage(vp, _planeAreas[i], plane.Height, _clipA, _clipB);
                if (coverage >= WaterRules.MinScreenCoverage) return true;
            }
            return false;
        }

        private bool RenderMirror(Camera main, WaterRules.Plane plane)
        {
            float scale = Quality == 0 ? .25f : .5f;
            var size = WaterRules.ReflectionSize(main.pixelWidth, main.pixelHeight, scale);
            if (_rt == null || _rt.width != size.x || _rt.height != size.y)
            {
                if (_rt != null) { Shader.SetGlobalTexture(ReflectionId, Texture2D.blackTexture); _rt.Release(); Destroy(_rt); }
                _rt = new RenderTexture(new RenderTextureDescriptor(size.x, size.y, GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.D24_UNorm_S8_UInt))
                    { name = "FFXU water mirror", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                _rt.Create();
                _request = null;
            }
            var cam = MirrorCamera();
            cam.cullingMask = main.cullingMask;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = main.backgroundColor;
            cam.nearClipPlane = main.nearClipPlane;
            cam.farClipPlane = main.farClipPlane;
            cam.fieldOfView = main.fieldOfView;
            cam.aspect = main.aspect;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            var mirror = WaterRules.Mirror(plane.Height);
            var view = main.worldToCameraMatrix * mirror;
            var eye = main.transform.position;
            cam.transform.SetPositionAndRotation(new Vector3(eye.x, 2 * plane.Height - eye.y, eye.z), main.transform.rotation);
            cam.worldToCameraMatrix = view;
            var proj = main.projectionMatrix;
            cam.projectionMatrix = proj;
            // the near plane on the water: nothing under the surface shows in the mirror
            var cpos = view.MultiplyPoint(new Vector3(0, plane.Height, 0));
            var cnormal = view.MultiplyVector(Vector3.up).normalized;
            cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(cnormal.x, cnormal.y, cnormal.z, -Vector3.Dot(cpos, cnormal)));
            cam.cullingMatrix = proj * view;
            _request ??= new UniversalRenderPipeline.SingleCameraRequest { destination = _rt };
            if (!RenderPipeline.SupportsRenderRequest(cam, _request)) return false;
            // the mirror flips the view's handedness, so the other faces are culled; no SSAO and no shadows in the
            // mirror (renderShadows = false leaves the main shadow map untouched, so zero _FfxuShadow too)
            var ssao = Ssao();
            bool ssaoOn = ssao != null && ssao.isActive;
            var savedShadow = Shader.GetGlobalVector(ShadowId);
            bool savedInvert = GL.invertCulling;
            _renderingMirror = true;
            if (ssaoOn) ssao!.SetActive(false);
            // Set and reset global mirror state around the request itself: URP's endCameraRendering runs after
            // SubmitRenderRequest's context.Submit(), so any reset queued there would leak to later cameras.
            Shader.SetGlobalVector(ShadowId, Vector4.zero);
            Shader.SetGlobalFloat(MirrorId, 1);
            GL.invertCulling = true;
            try { RenderPipeline.SubmitRenderRequest(cam, _request); }
            finally
            {
                GL.invertCulling = savedInvert;
                Shader.SetGlobalFloat(MirrorId, 0);
                Shader.SetGlobalVector(ShadowId, savedShadow);
                if (ssaoOn) ssao!.SetActive(true);
                _renderingMirror = false;
            }
            Shader.SetGlobalTexture(ReflectionId, _rt);
            MirrorFrame = Time.frameCount;
            return true;
        }

        private ScriptableRendererFeature? _ssao;
        private RenderPipelineAsset? _ssaoPipeline;
        private bool _ssaoFound;

        /// <summary>The active pipeline's SSAO feature (switched off while the mirror draws), refreshed if the pipeline changes.</summary>
        private ScriptableRendererFeature? Ssao()
        {
            var current = GraphicsSettings.currentRenderPipeline;
            if (_ssaoFound && ReferenceEquals(_ssaoPipeline, current)) return _ssao;
            _ssaoPipeline = current;
            _ssaoFound = true;
            _ssao = null;
            if (current is UniversalRenderPipelineAsset asset)
                foreach (var data in asset.rendererDataList)
                    if (data != null)
                        foreach (var f in data.rendererFeatures)
                            if (f is ScreenSpaceAmbientOcclusion) { _ssao = f; return f; }
            return null;
        }

        private Camera MirrorCamera()
        {
            if (_mirror != null) return _mirror;
            var go = new GameObject("FFXU water mirror camera") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _mirror = go.AddComponent<Camera>();
            _mirror.enabled = false;
            _mirror.cameraType = CameraType.Reflection;
            _mirrorData = _mirror.GetUniversalAdditionalCameraData();
            _mirrorData.renderShadows = false;
            _mirrorData.renderPostProcessing = false;
            _mirrorData.requiresColorOption = CameraOverrideOption.Off;
            _mirrorData.requiresDepthOption = CameraOverrideOption.Off;
            _mirrorData.antialiasing = AntialiasingMode.None;
            return _mirror;
        }

        // the mirror view leaves the water and the 2D layers out (ClassicSurface.hlsl): set in order with its draws,
        // ensure every other camera sees normal culling and MirrorId = 0, and copy opaque scene depth before
        // transparents on the main camera whenever Remastered water is active in the room
        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            bool isMirror = _mirror != null && camera == _mirror;
            if (_mirror != null)
            {
                var cmd = CommandBufferPool.Get();
                cmd.SetGlobalFloat(MirrorId, isMirror ? 1 : 0);
                if (!isMirror) cmd.SetInvertCulling(false);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
            if (!isMirror && camera == StateView3D.ClassicCamera && !LiveLook.Classic && Look != WaterLook.Classic
                && _materials.Count > 0 && _depthPass != null && Media.MovieView.Instance is not { PictureVisible: true })
            {
                camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_depthPass);
            }
        }

        /// <summary>
        /// Copies <c>activeDepthTexture</c> into a 1× <c>R32_SFloat</c> texture (<c>_FfxuWaterDepth</c>) right before
        /// transparents so Clear water and screen-space reflections read real opaque scene depth (including wading
        /// characters and underwater flora). Needed because <c>PC_Renderer</c>'s SSAO triggers a DepthNormals prepass
        /// that FFXU's classic shaders do not implement, leaving URP's <c>_CameraDepthTexture</c> empty.
        /// </summary>
        private sealed class DepthCopyPass : ScriptableRenderPass
        {
            private readonly Material _material;

            internal DepthCopyPass(Material material)
            {
                _material = material;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                requiresIntermediateTexture = true;
            }

            private sealed class Data
            {
                public Material Material = null!;
                public TextureHandle Source;
                public int PassIndex;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                var depth = resources.activeDepthTexture;
                if (!depth.IsValid()) return;
                var srcDesc = graph.GetTextureDesc(depth);
                var copy = graph.CreateTexture(new TextureDesc(srcDesc.width, srcDesc.height)
                {
                    name = "FFXU water depth",
                    format = GraphicsFormat.R32_SFloat,
                    msaaSamples = MSAASamples.None,
                    bindTextureMS = false,
                    clearBuffer = false,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                });
                int passIndex = !srcDesc.bindTextureMS ? 0
                    : srcDesc.msaaSamples == MSAASamples.MSAA2x ? 1
                    : srcDesc.msaaSamples == MSAASamples.MSAA4x ? 2
                    : srcDesc.msaaSamples == MSAASamples.MSAA8x ? 3 : 0;
                using var builder = graph.AddRasterRenderPass<Data>("FFXU water depth", out var pass);
                pass.Material = _material;
                pass.Source = depth;
                pass.PassIndex = passIndex;
                builder.SetRenderAttachment(copy, 0, AccessFlags.WriteAll);
                builder.UseTexture(depth, AccessFlags.Read);
                builder.SetGlobalTextureAfterPass(copy, DepthId);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(DepthSrcId, p.Source);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, p.PassIndex, MeshTopology.Triangles, 3, 1);
                });
            }
        }
    }
}
