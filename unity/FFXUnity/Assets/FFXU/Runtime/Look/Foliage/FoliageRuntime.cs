#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Looks.Flora;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// Lane R6: the Remastered look's foliage. When a room is shown, every material is measured once (its cut, its
    /// texture's colour and edge, the shape of its meshes) and <see cref="FoliageRules"/> say which are plants. Each
    /// plant part then draws with a copy of its material on <c>FFXU/Foliage/Map</c> (the classic surface with wind,
    /// an underwater current and leaf shading) and a copy of its mesh that carries each vertex's bend weight. Ground
    /// that the rules call grassy gets generated grass (<see cref="FoliageGrass"/>). Nothing here reads a list of the
    /// game's files: the same rules run in every room.
    /// <para>Pinned Classic (<c>--look=classic</c>, the sweep) never gets here: the room keeps the game's materials
    /// and meshes untouched. A live Classic (F7, lane B67) keeps the room's foliage built and hands the game's own
    /// materials and meshes back (<see cref="Apply"/>(false)); the switch back puts the copies in again.</para>
    /// </summary>
    [DefaultExecutionOrder(160)] // after StateView3D (100) and ShadowView (150): prop shadow casters are classified on Classic/Map before materials swap
    public sealed class FoliageRuntime : MonoBehaviour
    {
        public static FoliageRuntime? Instance { get; private set; }

        /// <summary>The setting as it takes effect now: <c>--foliage=off|on|low|high</c>, else the user's, and Off in
        /// the Classic look.</summary>
        public static FoliageQuality Effective(UserSettings settings) =>
            LiveLook.Classic ? FoliageQuality.Off : Forced ?? settings.Foliage;
        /// <summary>
        /// Lane B67: the quality the room is built at. In a run that can switch look, the room's foliage is built for
        /// the Remastered setting whatever the look and only switched on or off (<see cref="Apply"/>), so F7 costs no
        /// set-up; pinned Classic (<c>--look=classic</c>) builds none.
        /// </summary>
        public static FoliageQuality Built(UserSettings settings) =>
            LiveLook.ClassicOnly ? FoliageQuality.Off : Forced ?? settings.Foliage;
        public static readonly FoliageQuality? Forced = Parse(GameSettings.Arg("foliage"));
        public static FoliageQuality? Parse(string? arg) => arg switch
        {
            "off" or "classic" or "false" => FoliageQuality.Off,
            "low" => FoliageQuality.Low,
            "on" or "high" or "true" => FoliageQuality.High,
            _ => null,
        };
        public static string Label(UserSettings settings) =>
            LiveLook.Classic ? "Off (classic look)"
            : Forced is { } f ? f + " (this run)" : settings.Foliage.ToString();

        // Lane R12 (kilika-woods): live-switchable Path detail setting (--path-detail=on|off).
        public static readonly bool? ForcedPathDetail = ParseBool(GameSettings.Arg("path-detail"));
        public static bool? ParseBool(string? arg) => arg?.ToLowerInvariant() switch
        {
            "on" or "true" or "1" or "remastered" => true,
            "off" or "false" or "0" or "classic" => false,
            _ => null,
        };
        public static bool PathDetailEffective(UserSettings settings) =>
            !LiveLook.Classic && (ForcedPathDetail ?? (Forced == FoliageQuality.Off ? false : settings.PathDetail));
        public static bool PathDetailBuilt(UserSettings settings) =>
            !LiveLook.ClassicOnly && (ForcedPathDetail ?? (Forced == FoliageQuality.Off ? false : settings.PathDetail));
        public static string PathDetailLabel(UserSettings settings) =>
            LiveLook.Classic ? "Off (classic look)"
            : ForcedPathDetail is { } f ? (f ? "On" : "Off") + " (this run)" : (settings.PathDetail ? "On" : "Off");

        // ---- what the room has ----------------------------------------------------------------------------------------

        private sealed class Swap
        {
            public Renderer Renderer = null!;
            public Material[] Classic = null!, Active = null!;
            public Material[]? Foliage, WithMoss, PathMats;
            public Mesh? ClassicMesh, FoliageMesh;
            public MeshFilter? Filter;
            public SkinnedMeshRenderer? Skin;
            /// <summary>The submeshes drawn as foliage.</summary>
            public readonly List<int> Submeshes = new();
            public bool HasPlants, HasMoss, HasPath;
        }

        private readonly Dictionary<Material, (FoliageKind Kind, Material? Look, FoliageMeasures Measures, float MinY, float MaxY)> _materials = new();
        private readonly Dictionary<Material, Material> _mossMaterials = new();
        private readonly Dictionary<Material, (Color32[] Texels, PathTextureMeasures Measures)> _pathProbes = new();
        private readonly Dictionary<Renderer, Swap> _swapByRenderer = new();
        private readonly List<string> _waterLog = new();
        private Vector4 _lastLight;
        private readonly List<Swap> _swaps = new();
        private readonly List<FoliageGrass.Ground> _ground = new();
        private readonly List<FoliageRules.PlantIsland> _plantIslands = new();
        private readonly List<Vector3> _treeCanopies = new();
        private FoliageGrass? _grass;
        private FloraDrawPass? _floraPass;
        private FloraMoss? _moss;
        private FloraPathDetail? _pathDetail;
        private FloraGroundCover? _cover;
        private FloraBushes? _bushes;
        private FloraUnderwater? _underwater;
        private FloraDetail? _detail;
        private string _room = "";
        private FoliageQuality _applied = FoliageQuality.Off;
        private bool _appliedPathBuilt;
        private bool _on, _pathActive, _shown = true, _pathShown = true;
        private Shader? _shader;
        private RenderTexture? _probe;
        private Texture2D? _probeRead;

        /// <summary>What the rules found in the room shown (the checks and the log).</summary>
        public int Plants { get; private set; }
        public int PlantTriangles { get; private set; }
        public int GroundParts => _ground.Count;
        public int Blades => _grass?.Blades ?? 0;
        public int CoverCount => _cover?.Total ?? 0;
        public int MossMaterials => _moss?.MaterialCount ?? 0;
        public int PathMaterials => _pathDetail?.MaterialCount ?? 0;
        public int PavedStoneMaterials => _pathDetail?.PavedStoneCount ?? 0;
        public int OvergrownPathMaterials => _pathDetail?.OvergrownPathCount ?? 0;
        public double PathBakeMs => _pathDetail?.BakeMs ?? 0;
        public int BushCount => _bushes?.Total ?? 0;
        public int UnderwaterCount => _underwater?.Total ?? 0;
        public int DetailCount => _detail?.Total ?? 0;
        public int FloraPassFrames => _floraPass?.PassFrames ?? 0;
        public string Census { get; private set; } = "";
        /// <summary>The main thread's time to set a room up, ms.</summary>
        public double SetupMs { get; private set; }
        public double BuildGrassMs { get; private set; }
        public bool SetupComplete => !_grassPending && !_pathPending;

        // ---- the clock and the wind ------------------------------------------------------------------------------------

        private double _clock;
        private long _lastUpdate = -1;
        private float _lastAlpha;
        private static readonly int WindId = Shader.PropertyToID("_FoliageWind"), WindCalmId = Shader.PropertyToID("_FoliageWindCalm"),
            WaterId = Shader.PropertyToID("_FoliageWater"),
            LightId = Shader.PropertyToID("_FoliageLight"), LookId = Shader.PropertyToID("_FoliageLook"),
            WaterAreaId = Shader.PropertyToID("_FoliageWaterArea");
        /// <summary>The wind's direction (degrees from +x towards +z), strength 0..1, flutter 0..1, and drift speed. A check may set them.</summary>
        public float WindAngle = 35, WindStrength = .55f, WindFlutter = 1f, WindSpeed = 1f;
        /// <summary>The room's area wind profile from <see cref="FoliageWindTable"/>.</summary>
        public FoliageWindProfile AreaWind { get; private set; } = FoliageWindTable.Default;
        /// <summary>The room's water surface height (world units), when the room has a water surface.</summary>
        public float? WaterLevel { get; private set; }
        /// <summary>The water surface's extent over the ground (world x, z): only plants under it are under water.</summary>
        public Rect WaterArea { get; private set; }
        /// <summary>The room's floor (the walk mesh), once read; the grass and the check's views keep to it.</summary>
        internal RoomMap.WalkGeometry? Floor { get; private set; }

        /// <summary>Whether a point is under the room's water: below its surface and within its extent.</summary>
        internal bool UnderWater(Vector3 at, float depth = 3) =>
            WaterLevel is { } w && at.y < w - depth && WaterArea.Contains(new Vector2(at.x, at.z));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance == null || Instance != null) return;
            var go = new GameObject("FFXU foliage");
            DontDestroyOnLoad(go);
            go.AddComponent<FoliageRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            _shader = Resources.Load<Shader>("FoliageMap");
            if (!LiveLook.ClassicOnly) FloraTextures.StartPrebuild();
            if (FoliageSelfTest.Wanted) gameObject.AddComponent<FoliageSelfTest>();
        }

        private void OnDestroy()
        {
            Restore();
            _grass?.Dispose();
            _floraPass?.Dispose();
            _moss?.Dispose();
            _pathDetail?.Dispose();
            _cover?.Dispose();
            _bushes?.Dispose();
            _underwater?.Dispose();
            _detail?.Dispose();
            FloraTextures.Dispose();
            foreach (var m in _materials.Values) if (m.Look != null) Destroy(m.Look);
            _materials.Clear();
            _mossMaterials.Clear();
            _pathProbes.Clear();
            _swapByRenderer.Clear();
            if (_probe != null) { _probe.Release(); Destroy(_probe); }
            if (_probeRead != null) Destroy(_probeRead);
            if (Instance == this) Instance = null;
        }

        /// <summary>The quality the run asks for now (a check may override it).</summary>
        public FoliageQuality? Override;
        /// <summary>Runtime override for Path detail (used by self-checks for before/after pictures &amp; cost).</summary>
        public bool? PathDetailOverride;

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var settings = UserSettings.Current;
            var quality = Override ?? Built(settings);
            bool pathBuilt = PathDetailOverride ?? PathDetailBuilt(settings);
            string room = world != null ? world.MapLevel : "";
            // lane B67: shown or handed back with the look (and the setting's Off), never rebuilt for it
            bool show = Override != null || Effective(settings) != FoliageQuality.Off;
            bool showPath = PathDetailOverride ?? PathDetailEffective(settings);
            if (room != _room || quality != _applied || (pathBuilt && !_appliedPathBuilt))
            {
                // a new room: its parts are new objects; the old room's copies go with it
                Restore();
                DropRoom();
                _room = room;
                _applied = quality;
                _appliedPathBuilt = pathBuilt;
                if ((quality != FoliageQuality.Off || pathBuilt) && world != null && room.StartsWith("/map/", StringComparison.Ordinal))
                    SetRoom(world);
                _shown = show;
                _pathShown = showPath;
                Apply(show, showPath);
            }
            else if (show != _shown || showPath != _pathShown)
            {
                _shown = show;
                _pathShown = showPath;
                Apply(show, showPath);
            }
            Tick(host);
        }

        private float _density;
        private bool _grassPending, _pathPending;
        private System.Threading.Tasks.Task<RoomMap.WalkGeometry?>? _floor;

        /// <summary>
        /// Whether a place is the room's ground: within reach of the walk mesh's floor, no higher above the nearest floor
        /// than a slope rising from it would be (a hillside keeps its grass; a canopy or a roof over the floor doesn't).
        /// </summary>
        internal static bool OnGround(RoomMap.WalkGeometry floor, Vector3 at)
        {
            var f = floor.SampleField(at.x, at.z);
            // the field clamps to its edge cells: add the distance from the field's rectangle, so a point far outside
            // it is not read as beside the floor
            var r = floor.FieldRect;
            float dx = Mathf.Max(0, Mathf.Max(r.x - at.x, at.x - (r.x + r.z)));
            float dz = Mathf.Max(0, Mathf.Max(r.y - at.z, at.z - (r.y + r.w)));
            float away = f.x + Mathf.Sqrt(dx * dx + dz * dz), height = f.y;
            // within 8 m of where the party can walk; a gentle slope up from the floor's edge, a steeper one down
            if (away > 80) return false;
            return at.y <= height + 12 + away * .8f && at.y >= height - 30 - away * 1.2f;
        }

        private void BuildGrass()
        {
            if (!_grassPending) return;
            if (_floor == null)
            {
                // the grass grows on the floor and the slopes up from it: the walk mesh, read off the main thread, once
                // the game's own state names this room (its map number follows the drawn level by a frame or so)
                if (GameHost.Instance?.Game is not { } game || GameHost.Instance.View.Current is not { } snap) return;
                if (snap.World.Level != _room) return;
                string level = _room;
                int map = snap.World.Map;
                _floor = System.Threading.Tasks.Task.Run(() =>
                {
                    var data = RoomMap.MapData.Parse(game.ClassicMapGameData(level), map);
                    return data?.Walk != null ? RoomMap.WalkGeometry.Build(data.Walk, null, 192) : null;
                });
                return;
            }
            if (!_floor.IsCompleted) return;
            var buildSw = System.Diagnostics.Stopwatch.StartNew();
            _grassPending = false;
            var floor = _floor is { IsCompletedSuccessfully: true } done ? done.Result : null;
            if (_floor is { IsFaulted: true } failed)
                Debug.LogWarning($"ffx foliage: {_room}: the walk mesh could not be read ({failed.Exception?.GetBaseException().Message}); the grass grows unfiltered");
            _floor = null;
            Floor = floor;
            bool high = _applied == FoliageQuality.High;
            if (_moss != null && _moss.MaterialCount > 0) _moss.SetWalkField(floor);
            var edges = _ground.Count > 0 ? new FloraEdgeMap(floor) : null;
            var world = StateView3D.Instance;
            if (edges != null && world != null)
            {
                var posBuf = new List<Vector3>();
                var idxBuf = new List<int>();
                foreach (var p in world.MapParts)
                {
                    if (p.Renderer == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                    posBuf.Clear();
                    p.Mesh.GetVertices(posBuf);
                    var toWorld = p.Renderer.localToWorldMatrix;
                    var shared = p.Renderer.sharedMaterials;
                    for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                    {
                        var m = shared[s];
                        if (m == null || m.IsKeywordEnabled("FFX_ALPHA_TEST") || m.GetFloat("_DstBlend") > .5f) continue;
                        idxBuf.Clear();
                        p.Mesh.GetTriangles(idxBuf, s);
                        edges.AddWalls(posBuf, idxBuf, toWorld);
                    }
                }
            }
            Func<Vector3, bool>? groundFilter = floor != null ? (Func<Vector3, bool>)(at => OnGround(floor, at)) : null;
            Func<Vector3, bool>? bushGroundFilter = floor != null ? (Func<Vector3, bool>)(at =>
            {
                var f = floor.SampleField(at.x, at.z);
                var r = floor.FieldRect;
                float dx = Mathf.Max(0, Mathf.Max(r.x - at.x, at.x - (r.x + r.z)));
                float dz = Mathf.Max(0, Mathf.Max(r.y - at.z, at.z - (r.y + r.w)));
                float away = f.x + Mathf.Sqrt(dx * dx + dz * dz);
                return away <= 60f && at.y <= f.y + 8f + away * .45f && at.y >= f.y - 25f - away * .8f;
            }) : null;
            // build ground-level bushes & ferns now that walk mesh is known (never floating in mid-air palm/tree crowns)
            if (_plantIslands.Count > 0)
            {
                _bushes ??= new FloraBushes();
                _bushes.MaxDistance = high ? 420 : 240;
                _bushes.Build(_plantIslands, high, bushGroundFilter);
            }
            else _bushes?.Clear();
            if (_ground.Count == 0)
            {
                _grass?.Clear();
                _cover?.Clear();
            }
            else
            {
                _grass ??= new FoliageGrass();
                _grass.MaxDistance = high ? 400 : 220;
                _grass.MaxBlades = high ? 60000 : 25000;
                _cover ??= new FloraGroundCover();
                _cover.MaxDistance = high ? 300 : 180;
                _cover.MaxItems = high ? 14000 : 5000;
                _grass.Build(_ground, _density, groundFilter, edges!.EdgeBoost);
                _cover.Build(_ground, high ? 18f : 7f, groundFilter, edges);
            }
            if (high && world != null && (_ground.Count > 0 || _treeCanopies.Count > 0))
            {
                _detail ??= new FloraDetail();
                _detail.MaxDistance = 175;
                _detail.Build(_ground, world.MapParts, _treeCanopies, groundFilter, WaterLevel);
            }
            else
                _detail?.Clear();
            double walkMs = _moss?.WalkFieldUploadMs ?? 0;
            BuildGrassMs = buildSw.Elapsed.TotalMilliseconds;
            // Stagger path normal/height baking onto the next frame so room setup never stacks into one hitch (B83)
            _pathPending = _appliedPathBuilt && _pathProbes.Count > 0;
            Debug.Log($"ffx foliage: {_room}: {Blades} blade(s) in {(_grass?.BuildMilliseconds ?? 0f):F1} ms (total {BuildGrassMs:F1} ms, walkField {walkMs:F1} ms, atlas px {FloraTextures.PixelBuildMs:F1} ms / up {FloraTextures.UploadMs:F1} ms), "
                + $"{(_cover?.Ferns ?? 0)} fern(s) + {(_cover?.Clovers ?? 0)} clover(s), {(_bushes?.BushCount ?? 0)} bush(es) + {(_bushes?.FernCount ?? 0)} bush-fern(s), "
                + $"{(_detail?.Flowers ?? 0)} flower(s) + {(_detail?.SeedHeads ?? 0)} seed(s) + {(_detail?.FallenLeaves ?? 0)} fallen leaf(s); "
                + (floor != null && _grass != null ? $"{_grass.Lifted} off-ground left out [{string.Join(", ", _grass.Parts)}]" : "no walk mesh"));
        }

        /// <summary>Lane R12: runs one frame after BuildGrass to classify walk-touching paving materials and bake relief maps.</summary>
        private void BuildPathDetail()
        {
            if (!_pathPending) return;
            _pathPending = false;
            var world = StateView3D.Instance;
            if (world == null || !_appliedPathBuilt || _pathProbes.Count == 0) { _pathProbes.Clear(); return; }
            _pathDetail ??= new FloraPathDetail();
            if (!_pathDetail.Supported) { _pathProbes.Clear(); return; }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var parts = world.MapParts;
            // Measure walk-mesh contact per candidate floor material
            var walkCounts = new Dictionary<Material, (int OnWalk, int Total)>();
            var posBuf = new List<Vector3>();
            var idxBuf = new List<int>();
            var floor = Floor;
            if (floor != null)
            {
                var r = floor.FieldRect;
                for (int pi = 0; pi < parts.Count; pi++)
                {
                    var p = parts[pi];
                    var ren = p.Renderer;
                    if (ren == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                    var shared = ren.sharedMaterials;
                    bool anyCand = false;
                    for (int s = 0; s < shared.Length; s++)
                        if (shared[s] != null && _pathProbes.ContainsKey(shared[s])) { anyCand = true; break; }
                    if (!anyCand) continue;
                    posBuf.Clear(); p.Mesh.GetVertices(posBuf);
                    var toWorld = ren.localToWorldMatrix;
                    for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                    {
                        var m = shared[s];
                        if (m == null || !_pathProbes.ContainsKey(m)) continue;
                        idxBuf.Clear(); p.Mesh.GetTriangles(idxBuf, s);
                        walkCounts.TryGetValue(m, out var acc);
                        for (int t = 0; t + 2 < idxBuf.Count; t += 3)
                        {
                            var va = toWorld.MultiplyPoint3x4(posBuf[idxBuf[t]]);
                            var vb = toWorld.MultiplyPoint3x4(posBuf[idxBuf[t + 1]]);
                            var vc = toWorld.MultiplyPoint3x4(posBuf[idxBuf[t + 2]]);
                            var cross = Vector3.Cross(vb - va, vc - va);
                            float mag = cross.magnitude;
                            if (mag < 1e-4f || Mathf.Abs(cross.y) / mag < .55f) continue;
                            acc.Total++;
                            var ctr = (va + vb + vc) * (1f / 3f);
                            var f = floor.SampleField(ctr.x, ctr.z);
                            float dx = Mathf.Max(0f, Mathf.Max(r.x - ctr.x, ctr.x - (r.x + r.z)));
                            float dz = Mathf.Max(0f, Mathf.Max(r.y - ctr.z, ctr.z - (r.y + r.w)));
                            float away = f.x + Mathf.Sqrt(dx * dx + dz * dz);
                            if (away <= 24f && Mathf.Abs(ctr.y - f.y) <= 14f) acc.OnWalk++;
                        }
                        walkCounts[m] = acc;
                    }
                }
            }

            var pathMatsByClassic = new Dictionary<Material, FloraPathDetail.PathSurface>();
            foreach (var kv in _pathProbes)
            {
                var m = kv.Key;
                if (m == null || !_materials.TryGetValue(m, out var info)) continue;
                bool opaqueDepth = m.GetFloat("_DstBlend") < .5f && m.GetFloat("_ZWrite") > .5f;
                bool emissive = m.HasProperty("_Emissiveness") &&
                    Mathf.Max(m.GetVector("_Emissiveness").x, Mathf.Max(m.GetVector("_Emissiveness").y, m.GetVector("_Emissiveness").z)) > .25f;
                float walkShare = floor == null ? -1f
                    : (walkCounts.TryGetValue(m, out var wc) && wc.Total > 0 ? wc.OnWalk / (float)wc.Total : 0f);
                var kind = PathPavingRules.Classify(info.Measures, kv.Value.Measures, opaqueDepth, emissive, info.MaxY - info.MinY, walkShare);
                if (kind == PathKind.None) continue;
                var surf = _pathDetail.GetOrCreate(m, kind, kv.Value.Texels, ProbeSize, info.Measures.Triangles);
                if (surf != null) pathMatsByClassic[m] = surf;
            }
            _pathProbes.Clear();
            if (pathMatsByClassic.Count == 0) return;

            // Attach path material overrides to existing Swap entries (or add new Swap entries for path-only renderers)
            for (int pi = 0; pi < parts.Count; pi++)
            {
                var p = parts[pi];
                var ren = p.Renderer;
                if (ren == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                Material[] classic = _swapByRenderer.TryGetValue(ren, out var existing) ? existing.Classic : ren.sharedMaterials;
                Material[]? pathMats = null;
                for (int i = 0; i < classic.Length; i++)
                {
                    var cm = classic[i];
                    if (cm != null && pathMatsByClassic.TryGetValue(cm, out var surf))
                    {
                        pathMats ??= (Material[])classic.Clone();
                        pathMats[i] = surf.PathMat;
                    }
                }
                if (pathMats == null) continue;
                if (existing != null)
                {
                    existing.PathMats = pathMats;
                    existing.HasPath = true;
                }
                else
                {
                    var swap = new Swap
                    {
                        Renderer = ren, Classic = classic, Active = (Material[])classic.Clone(),
                        PathMats = pathMats, ClassicMesh = p.Mesh, HasPath = true,
                    };
                    _swaps.Add(swap);
                    _swapByRenderer[ren] = swap;
                }
            }
            Apply(_on, _pathActive);
            Debug.Log($"ffx foliage: {_room}: path detail {_pathDetail.MaterialCount} mat(s) ({_pathDetail.PavedStoneCount} stone, {_pathDetail.OvergrownPathCount} overgrown) in {sw.Elapsed.TotalMilliseconds:F1} ms (bake {_pathDetail.BakeMs:F1} ms)");
        }

        private readonly List<Vector4> _lightDirs = new List<Vector4>(), _lightColours = new List<Vector4>();

        private void Tick(GameHost? host)
        {
            // Off and Classic: nothing of the foliage or path detail is drawn, so nothing to set
            if (_applied == FoliageQuality.Off && !_appliedPathBuilt) return;
            if (_grassPending) BuildGrass(); // built while hidden too, so a switch to Remastered finds it ready
            else if (_pathPending) BuildPathDetail();
            if (!_shown && !_pathShown)
            {
                _moss?.UpdateGlobals(false, _applied);
                _pathDetail?.UpdateGlobals(false);
                return;
            }
            // the game's clock, drawn between updates: still while the game is held, faster at x2
            if (host?.View.Current is { } s)
            {
                long update = s.Update;
                float alpha = host.View.Alpha;
                if (_lastUpdate >= 0 && !s.Menus.EscMenu)
                {
                    double step = (update - _lastUpdate) + (alpha - _lastAlpha);
                    // a load or a jump is not a gust; sheltered canopies drift slower while preserving the seamless 1024 s wrap
                    if (step > 0 && step < 30) _clock += step / 30.0 * Mathf.Max(.05f, WindSpeed);
                }
                _lastUpdate = update; _lastAlpha = alpha;
            }
            _clock %= 1024.0;
            float rad = WindAngle * Mathf.Deg2Rad;
            Shader.SetGlobalVector(WindId, new Vector4(Mathf.Cos(rad), Mathf.Sin(rad), WindStrength, (float)_clock));
            float calm = 1f - Mathf.Clamp01(WindFlutter);
            Shader.SetGlobalVector(WindCalmId, new Vector4(calm, calm * .9f, 0f, 0f));
            Shader.SetGlobalVector(WaterId, WaterLevel is { } w ? new Vector4(w, 1, 1, 0) : Vector4.zero);
            Shader.SetGlobalVector(WaterAreaId, new Vector4(WaterArea.xMin, WaterArea.yMin, WaterArea.xMax, WaterArea.yMax));
            Shader.GetGlobalVectorArray("_ffx_light_dirs", _lightDirs);
            Shader.GetGlobalVectorArray("_ffx_light_colours", _lightColours);
            var dirs = _lightDirs; var cols = _lightColours;
            Vector3 toLight = dirs.Count > 0 && dirs[0].sqrMagnitude > 1e-6f ? ((Vector3)dirs[0]).normalized : new Vector3(.4f, .8f, -.45f).normalized;
            float level = cols.Count > 0 ? Mathf.Clamp01(Mathf.Max(cols[0].x, Mathf.Max(cols[0].y, cols[0].z))) : .6f;
            Shader.SetGlobalVector(LightId, new Vector4(toLight.x, toLight.y, toLight.z, Mathf.Lerp(.5f, 1, level)));
            bool high = _applied == FoliageQuality.High;
            _lastLight = new Vector4(toLight.x, toLight.y, toLight.z, Mathf.Lerp(.5f, 1, level));
            Shader.SetGlobalVector(LookId, new Vector4(MotionScale * WindScale, (high ? .6f : .4f) * TranslucencyScale, VariationScale, MotionScale * CurrentScale));
            Shader.SetGlobalFloat(GrassDebugId, GrassDebug ? 1 : 0);
            if (_on || _pathActive) FollowTextures();
            _moss?.UpdateGlobals(_on && MossOn, _applied);
            _pathDetail?.UpdateGlobals(_pathActive);
            if (StateView3D.ClassicCamera is { } camera)
            {
                if (_grass != null && (_on || _grassSolo) && GrassOn) _grass.Draw(camera);
                if (_on && _floraPass != null)
                {
                    _floraPass.BeginFrame(camera);
                    if (CoverOn) _cover?.QueueDraws(_floraPass);
                    if (BushesOn) _bushes?.QueueDraws(_floraPass);
                    if (UnderwaterOn) _underwater?.QueueDraws(_floraPass);
                    if (DetailOn && high) _detail?.QueueDraws(_floraPass);
                    _floraPass.Submit();
                }
            }
        }

        private static readonly int TexId = Shader.PropertyToID("_Tex");

        /// <summary>
        /// The game's texture animations (lane B19) set a new texture on the game's material; the copy follows. A
        /// renderer's own morph values are in its property block, which the swap keeps.
        /// </summary>
        private void FollowTextures()
        {
            foreach (var kv in _materials)
            {
                if (kv.Value.Look == null || kv.Key == null) continue;
                var t = kv.Key.GetTexture(TexId);
                if (kv.Value.Look.GetTexture(TexId) != t) kv.Value.Look.SetTexture(TexId, t);
            }
            foreach (var kv in _mossMaterials)
            {
                if (kv.Value == null || kv.Key == null) continue;
                var t = kv.Key.GetTexture(TexId);
                if (kv.Value.GetTexture(TexId) != t) kv.Value.SetTexture(TexId, t);
            }
            _pathDetail?.FollowTextures();
        }

        private static readonly int GrassDebugId = Shader.PropertyToID("_FoliageGrassDebug");
        /// <summary><c>--foliage-grass-debug</c>: every generated clump drawn, magenta (dev builds).</summary>
        private static readonly bool GrassDebug = BuildFlavor.IsDev && GameSettings.Flag("foliage-grass-debug");

        /// <summary>Whether the generated grass draws (<c>--foliage-grass=off</c> leaves only the game's own plants upgraded).</summary>
        public bool GrassOn = GameSettings.Arg("foliage-grass") != "off";
        /// <summary>Per-layer switches for lane R9 flora (command-line overrides for checks &amp; per-kind cost benchmarks).</summary>
        public bool CoverOn = GameSettings.Arg("flora-cover") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool MossOn = GameSettings.Arg("flora-moss") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool BushesOn = GameSettings.Arg("flora-bushes") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool UnderwaterOn = GameSettings.Arg("flora-underwater") != "off" && !GameSettings.Flag("flora-r6-only");
        public bool DetailOn = GameSettings.Arg("flora-detail") != "off" && !GameSettings.Flag("flora-r6-only");
        internal bool _grassSolo;

        /// <summary>Switches lane R9's flora layers live and updates moss material bindings immediately.</summary>
        public void SetFloraLayers(bool cover, bool moss, bool bushes, bool underwater, bool detail)
        {
            CoverOn = cover; MossOn = moss; BushesOn = bushes; UnderwaterOn = underwater; DetailOn = detail;
            Apply(_on);
        }

        /// <summary>A check may still the motion (0) for a still picture with the look's shading only.</summary>
        public float MotionScale = 1;
        /// <summary>Per-feature scales for isolation checks (default 1 = all active).</summary>
        public float WindScale = 1, CurrentScale = 1, TranslucencyScale = 1, VariationScale = 1;

        // ---- a room ----------------------------------------------------------------------------------------------------

        private void SetRoom(StateView3D world)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            // lane R12 (still air): apply the area's wind profile from the map-family table
            AreaWind = FoliageWindTable.ForRoom(_room);
            WindAngle = AreaWind.Angle;
            WindStrength = AreaWind.Strength;
            WindFlutter = AreaWind.Flutter;
            WindSpeed = AreaWind.Speed;
            if (_shader == null) { Debug.LogWarning("ffx foliage: the FoliageMap shader is missing"); return; }
            var parts = world.MapParts;
            // the room's water: the highest level water surface's height (merging sibling water meshes at the same height)
            WaterLevel = null;
            _waterLog.Clear();
            var levelWaters = new List<Bounds>();
            foreach (var p in parts)
            {
                if (p.Renderer == null) continue;
                foreach (var m in p.Renderer.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "FFXU/Classic/Water")
                    {
                        var b = p.Renderer.bounds;
                        bool level = b.size.y < .05f * Mathf.Max(b.size.x, b.size.z);
                        if (level) levelWaters.Add(b);
                        bool picked = level && (WaterLevel == null || b.max.y > WaterLevel);
                        if (picked) WaterLevel = b.max.y;
                        _waterLog.Add($"water {p.Renderer.name}: y=[{b.min.y:F1},{b.max.y:F1}] x=[{b.min.x:F0},{b.max.x:F0}] z=[{b.min.z:F0},{b.max.z:F0}] level={level}");
                    }
            }
            if (WaterLevel is { } topWater)
            {
                bool first = true;
                float minX = 0, minZ = 0, maxX = 0, maxZ = 0;
                foreach (var b in levelWaters)
                {
                    if (Mathf.Abs(b.max.y - topWater) > 5f) continue;
                    if (first) { minX = b.min.x; minZ = b.min.z; maxX = b.max.x; maxZ = b.max.z; first = false; }
                    else { minX = Mathf.Min(minX, b.min.x); minZ = Mathf.Min(minZ, b.min.z); maxX = Mathf.Max(maxX, b.max.x); maxZ = Mathf.Max(maxZ, b.max.z); }
                }
                if (!first) WaterArea = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
            }
            // pre-accumulate mesh shape and world bounds per unique Classic/Map material across ALL parts (matching foliage-census.py)
            var shapeByMat = new Dictionary<Material, (FoliageMeasures M, float MinY, float MaxY, float SumX, float SumZ, int Verts)>();
            var posBuf = new List<Vector3>();
            var idxBuf = new List<int>();
            foreach (var p in parts)
            {
                var r = p.Renderer;
                if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                var shared = r.sharedMaterials;
                posBuf.Clear();
                p.Mesh.GetVertices(posBuf);
                var toWorld = r.localToWorldMatrix;
                float shapeScale = r.transform.lossyScale.y * .1f;
                for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                {
                    var m = shared[s];
                    if (m == null || m.shader == null || m.shader.name != "FFXU/Classic/Map") continue;
                    if (!shapeByMat.TryGetValue(m, out var acc))
                        acc = (new FoliageMeasures(), float.PositiveInfinity, float.NegativeInfinity, 0, 0, 0);
                    idxBuf.Clear();
                    p.Mesh.GetTriangles(idxBuf, s);
                    FoliageRules.MeasureShape(posBuf, idxBuf, shapeScale, ref acc.M);
                    for (int k = 0; k < idxBuf.Count; k++)
                    {
                        var wp = toWorld.MultiplyPoint3x4(posBuf[idxBuf[k]]);
                        if (wp.y < acc.MinY) acc.MinY = wp.y;
                        if (wp.y > acc.MaxY) acc.MaxY = wp.y;
                        acc.SumX += wp.x; acc.SumZ += wp.z; acc.Verts++;
                    }
                    shapeByMat[m] = acc;
                }
            }
            var counts = new Dictionary<FoliageKind, int>();
            int plants = 0, triangles = 0;
            _reads = 0;
            bool high = _applied == FoliageQuality.High;
            float density = high ? 120 : 50;
            _floraPass ??= new FloraDrawPass();
            _moss ??= new FloraMoss();
            _plantIslands.Clear();
            _treeCanopies.Clear();
            int totalPlantTris = 0, plantMatCount = 0, groundMatCount = 0;
            foreach (var m in shapeByMat.Keys)
            {
                var (k, _, meas, _, _) = Classify(m, shapeByMat);
                if (k is FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond or FoliageKind.SeaPlant)
                {
                    plantMatCount++;
                    totalPlantTris += meas.Triangles;
                }
                else if (k == FoliageKind.Ground) groundMatCount++;
            }
            bool foliageBuilt = _applied != FoliageQuality.Off;
            bool allowMoss = foliageBuilt && _moss.Supported && FloraMoss.RoomWetness(WaterLevel != null, plantMatCount, totalPlantTris, groundMatCount) > 0f;
            foreach (var p in parts)
            {
                var r = p.Renderer;
                if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                var shared = r.sharedMaterials;
                Material[]? look = null;
                Material[]? withMoss = null;
                var kinds = new FoliageKind[p.Mesh.subMeshCount];
                var texMeans = new Vector4[p.Mesh.subMeshCount];
                bool hasPlants = false, hasMoss = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    var m = shared[i];
                    if (m == null) continue;
                    var (kind, made, measures, minY, maxY) = Classify(m, shapeByMat);
                    if (!foliageBuilt) continue;
                    if (kind == FoliageKind.Ground && i < p.Mesh.subMeshCount)
                        _ground.Add(new FoliageGrass.Ground { Renderer = r, Mesh = p.Mesh, Submesh = i, Material = m });
                    if (made != null)
                    {
                        look ??= (Material[])shared.Clone();
                        look[i] = made;
                        if (i < kinds.Length)
                        {
                            kinds[i] = kind;
                            var mc = m.HasProperty("_MaterialColour") ? m.GetVector("_MaterialColour") : Vector4.one;
                            texMeans[i] = new Vector4(Mathf.Max(.08f, measures.MeanR * mc.x), Mathf.Max(.10f, measures.MeanG * mc.y), Mathf.Max(.06f, measures.MeanB * mc.z), 1f);
                        }
                        counts[kind] = counts.TryGetValue(kind, out int n) ? n + 1 : 1;
                        hasPlants = true;
                    }
                    else if (allowMoss && kind == FoliageKind.None && FloraMoss.IsCandidate(measures, m, maxY - minY))
                    {
                        if (!_mossMaterials.TryGetValue(m, out var mossMat))
                        {
                            mossMat = _moss.CreateCopy(m, measures.Triangles)!;
                            if (mossMat != null) _mossMaterials[m] = mossMat;
                        }
                        if (mossMat != null)
                        {
                            withMoss ??= (Material[])shared.Clone();
                            withMoss[i] = mossMat;
                            hasMoss = true;
                        }
                    }
                }
                if (!hasPlants && !hasMoss) continue;
                Mesh? mesh = hasPlants ? WithWeights(p.Mesh, kinds, texMeans, r.transform.lossyScale.y, r.localToWorldMatrix, _plantIslands, WaterLevel, WaterArea) : null;
                var swap = new Swap
                {
                    Renderer = r, Classic = shared, Active = (Material[])shared.Clone(),
                    Foliage = look, WithMoss = withMoss,
                    ClassicMesh = p.Mesh, FoliageMesh = mesh, HasPlants = hasPlants, HasMoss = hasMoss,
                };
                if (r is SkinnedMeshRenderer skin) swap.Skin = skin;
                else swap.Filter = r.GetComponent<MeshFilter>();
                _swaps.Add(swap);
                _swapByRenderer[r] = swap;
                if (hasPlants && look != null)
                {
                    plants++;
                    for (int s = 0; s < p.Mesh.subMeshCount; s++)
                        if (s < look.Length && look[s] != shared[s]) { triangles += (int)(p.Mesh.GetIndexCount(s) / 3); swap.Submeshes.Add(s); }
                }
            }
            Plants = plants; PlantTriangles = triangles;
            _moss.SetRoomWetness(WaterLevel != null, plants, triangles, _ground.Count);
            // record tall tree canopy footprints for fallen leaves (bushes build once walk-mesh floor is ready)
            foreach (var isl in _plantIslands)
                if (!isl.UnderWater && (isl.Kind == FoliageKind.Leaf || isl.Kind == FoliageKind.Frond) && isl.HeightWorld >= 38f)
                    _treeCanopies.Add(isl.Middle);
            // build underwater sea grass, kelp ribbons, corals & drifting plant matter whenever the room has water
            if (foliageBuilt && WaterLevel is { } wl)
            {
                _underwater ??= new FloraUnderwater();
                _underwater.MaxDistance = high ? 460 : 280;
                _underwater.Build(parts, wl, WaterArea, high);
            }
            else _underwater?.Clear();
            Apply(foliageBuilt);
            _density = density;
            _grassPending = true;
            _pathPending = false;
            _floor = null;
            SetupMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var text = new System.Text.StringBuilder();
            foreach (var kv in counts) text.Append(text.Length > 0 ? ", " : "").Append(kv.Key).Append(' ').Append(kv.Value);
            Census = text.ToString();
            Debug.Log($"ffx foliage: {_room} ({_applied}): {plants} plant part(s), {triangles} triangles [{Census}]; "
                + $"{_ground.Count} grassy ground part(s); moss {_moss.MaterialCount} mat(s), "
                + $"underwater {(_underwater?.SeaGrassCount ?? 0)} seagrass + {(_underwater?.KelpCount ?? 0)} kelp + {(_underwater?.CoralCount ?? 0)} coral + {(_underwater?.MoteCount ?? 0)} motes; "
                + $"wind {WindStrength:F2} ({AreaWind.Preset}); water {(WaterLevel is { } w ? w.ToString("F1") : "none")}; set up in {SetupMs:F1} ms (texture reads {_reads})");
        }

        /// <summary>
        /// Where the room's upgraded plants stand (world space): every <paramref name="every"/>th vertex of each foliage
        /// submesh. The self-check aims its views with them.
        /// </summary>
        internal void PlantPoints(List<Vector3> into, int every = 4)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            foreach (var s in _swaps)
            {
                if (s.Renderer == null || s.ClassicMesh == null) continue;
                vertices.Clear();
                s.ClassicMesh.GetVertices(vertices);
                var toWorld = s.Renderer.localToWorldMatrix;
                foreach (int sub in s.Submeshes)
                {
                    indices.Clear();
                    s.ClassicMesh.GetIndices(indices, sub);
                    for (int i = 0; i < indices.Count; i += every * 3) into.Add(toWorld.MultiplyPoint3x4(vertices[indices[i]]));
                }
            }
        }

        /// <summary>Lane B75: exposes both classic and foliage/moss materials for progressive look-switch shader warm-up.</summary>
        internal void CollectWarmMaterials(HashSet<Material> into)
        {
            foreach (var kv in _materials)
            {
                if (kv.Key != null) into.Add(kv.Key);
                if (kv.Value.Look != null) into.Add(kv.Value.Look);
            }
            foreach (var kv in _mossMaterials)
            {
                if (kv.Key != null) into.Add(kv.Key);
                if (kv.Value != null) into.Add(kv.Value);
            }
            if (_pathDetail != null)
            {
                foreach (var kv in _pathDetail.Surfaces)
                {
                    if (kv.Key != null) into.Add(kv.Key);
                    if (kv.Value.PathMat != null) into.Add(kv.Value.PathMat);
                }
            }
        }

        /// <summary>Where the generated grass stands (world space, a sample of the blades).</summary>
        internal IReadOnlyList<Vector3> GrassPoints => (IReadOnlyList<Vector3>?)_grass?.Samples ?? Array.Empty<Vector3>();

        private static readonly int ApplySlot = LiveLookProfile.Register("FFXU.LiveLook.Foliage");

        /// <summary>Shows the foliage look (true) or the game's own materials and meshes (false), in the room as set.</summary>
        public void Apply(bool on) => Apply(on, on && _pathShown);

        /// <summary>Switches foliage and path-detail material overrides independently with zero allocations (lane B67/R12).</summary>
        public void Apply(bool on, bool pathDetailOn)
        {
            using (LiveLookProfile.Enter(ApplySlot))
            {
                _on = on;
                bool pathOn = pathDetailOn && _appliedPathBuilt;
                _pathActive = pathOn;
                foreach (var s in _swaps)
                {
                    if (s.Renderer == null) continue;
                    if (!on && !pathOn)
                    {
                        s.Renderer.sharedMaterials = s.Classic;
                    }
                    else
                    {
                        var dst = s.Active;
                        var classic = s.Classic;
                        var plants = on && s.HasPlants ? s.Foliage : null;
                        var paths = pathOn && s.HasPath ? s.PathMats : null;
                        var moss = on && MossOn && s.HasMoss ? s.WithMoss : null;
                        for (int i = 0; i < classic.Length; i++)
                        {
                            var cm = classic[i];
                            if (plants != null && plants[i] != cm) dst[i] = plants[i];
                            else if (paths != null && paths[i] != cm) dst[i] = paths[i];
                            else if (moss != null && moss[i] != cm) dst[i] = moss[i];
                            else dst[i] = cm;
                        }
                        s.Renderer.sharedMaterials = dst;
                    }
                    if (s.HasPlants)
                    {
                        var mesh = on ? s.FoliageMesh : s.ClassicMesh;
                        if (s.Filter != null) s.Filter.sharedMesh = mesh;
                        else if (s.Skin != null) s.Skin.sharedMesh = mesh;
                    }
                }
            }
        }

        private void Restore()
        {
            _pathShown = false;
            Apply(false, false);
            foreach (var s in _swaps) if (s.FoliageMesh != null) Destroy(s.FoliageMesh);
            _swaps.Clear();
            _swapByRenderer.Clear();
        }

        private void DropRoom()
        {
            foreach (var m in _materials.Values) if (m.Look != null) Destroy(m.Look);
            _materials.Clear();
            _mossMaterials.Clear();
            _pathProbes.Clear();
            _moss?.Clear();
            _pathDetail?.Clear();
            _cover?.Clear();
            _bushes?.Clear();
            _underwater?.Clear();
            _detail?.Clear();
            _ground.Clear();
            _plantIslands.Clear();
            _treeCanopies.Clear();
            _grass?.Clear();
            _grassPending = false;
            _pathPending = false;
            _floor = null;
            Floor = null;
            WaterArea = default;
            Plants = PlantTriangles = 0;
            Census = "";
            WaterLevel = null;
            _waterLog.Clear();
        }

        /// <summary>Detailed audit of what the rules caught, what drew with FFXU/Foliage/Map, and near-misses (Step 1).</summary>
        internal string AuditSummary()
        {
            var sb = new System.Text.StringBuilder();
            var byKind = new Dictionary<FoliageKind, int>();
            var trisByKind = new Dictionary<FoliageKind, int>();
            foreach (var kv in _materials)
            {
                var k = kv.Value.Kind;
                byKind[k] = byKind.TryGetValue(k, out int n) ? n + 1 : 1;
                trisByKind[k] = trisByKind.TryGetValue(k, out int t) ? t + kv.Value.Measures.Triangles : kv.Value.Measures.Triangles;
            }
            int drawnRenderers = 0, totalSwaps = _swaps.Count;
            var drawnMats = new HashSet<Material>();
            foreach (var s in _swaps)
            {
                if (s.Renderer == null) continue;
                bool active = s.Renderer.enabled && s.Renderer.gameObject.activeInHierarchy;
                if (active) drawnRenderers++;
                foreach (var sm in s.Renderer.sharedMaterials)
                    if (active && sm != null && sm.shader != null && sm.shader.name == "FFXU/Foliage/Map") drawnMats.Add(sm);
            }
            sb.AppendLine($"  audit unique materials ({_materials.Count}): Leaf={byKind.GetValueOrDefault(FoliageKind.Leaf)} ({trisByKind.GetValueOrDefault(FoliageKind.Leaf)}t), "
                + $"Grass={byKind.GetValueOrDefault(FoliageKind.Grass)} ({trisByKind.GetValueOrDefault(FoliageKind.Grass)}t), "
                + $"Frond={byKind.GetValueOrDefault(FoliageKind.Frond)} ({trisByKind.GetValueOrDefault(FoliageKind.Frond)}t), "
                + $"SeaPlant={byKind.GetValueOrDefault(FoliageKind.SeaPlant)} ({trisByKind.GetValueOrDefault(FoliageKind.SeaPlant)}t), "
                + $"Ground={byKind.GetValueOrDefault(FoliageKind.Ground)} ({trisByKind.GetValueOrDefault(FoliageKind.Ground)}t), "
                + $"None={byKind.GetValueOrDefault(FoliageKind.None)}");
            sb.AppendLine($"  audit drawn with FFXU/Foliage/Map: {drawnMats.Count} unique mat(s) across {drawnRenderers}/{totalSwaps} enabled swap renderer(s)");
            sb.AppendLine($"  audit light: dir=({_lastLight.x:F2},{_lastLight.y:F2},{_lastLight.z:F2}) level={_lastLight.w:F2}; water={(WaterLevel is { } wl ? wl.ToString("F1") : "none")} area=({WaterArea.xMin:F0},{WaterArea.yMin:F0})..({WaterArea.xMax:F0},{WaterArea.yMax:F0})");
            foreach (var w in _waterLog) sb.AppendLine("  audit " + w);
            if (_grass != null && _grass.Parts.Count > 0)
                sb.AppendLine($"  audit grass parts: {string.Join("; ", _grass.Parts)} (lifted={_grass.Lifted}, kept={_grass.Blades})");
            foreach (var kv in _materials)
            {
                var (k, _, x, minY, maxY) = kv.Value;
                bool nearMiss = k == FoliageKind.None && x.Triangles > 0 && ((x.Cut && x.CutShare > .08f) || (!x.Cut && x.YellowGreenShare > .25f));
                if (k == FoliageKind.None && !nearMiss) continue;
                bool under = WaterLevel is { } wlvl && minY < wlvl - 1f;
                sb.AppendLine($"  audit mat {(nearMiss ? "MISS" : k.ToString()),-6} tris={x.Triangles,4} cut={(x.Cut ? 1 : 0)} 2s={(x.TwoSided ? 1 : 0)} csh={x.CutShare:F2} rag={x.Ragged:F1} g={x.GreenShare:F2} yg={x.YellowGreenShare:F2} sat={x.Saturation:F2} up={x.UprightShare:F2} h={x.Height:F1} y=[{minY:F0},{maxY:F0}] uw={(under ? 1 : 0)} {kv.Key.name}");
            }
            return sb.ToString();
        }

        /// <summary>One material's class (measured once per room over all its parts) and its foliage copy (null: drawn as it is).</summary>
        private (FoliageKind, Material?, FoliageMeasures, float, float) Classify(Material m,
            Dictionary<Material, (FoliageMeasures M, float MinY, float MaxY, float SumX, float SumZ, int Verts)> shapeByMat)
        {
            if (_materials.TryGetValue(m, out var known)) return known;
            var x = new FoliageMeasures();
            string family = m.shader != null ? m.shader.name : "";
            if (family != "FFXU/Classic/Map") return _materials[m] = (FoliageKind.None, null, x, 0, 0);
            float minY = 0, maxY = 0;
            if (shapeByMat.TryGetValue(m, out var acc) && acc.Verts > 0)
            {
                x = acc.M;
                minY = acc.MinY;
                maxY = acc.MaxY;
                Vector2 avgXZ = new Vector2(acc.SumX / acc.Verts, acc.SumZ / acc.Verts);
                x.UnderWater = WaterLevel is { } w && maxY < w + 2f && minY < w - 2f && WaterArea.Contains(avgXZ);
            }
            bool alphaTest = m.IsKeywordEnabled("FFX_ALPHA_TEST");
            bool blend = m.GetFloat("_DstBlend") > .5f;
            bool depth = m.GetFloat("_ZWrite") > .5f;
            x.Cut = alphaTest || blend && depth;
            x.TwoSided = m.GetFloat("_Cull") < .5f;
            var tex = m.HasProperty("_Tex") ? m.GetTexture("_Tex") : null;
            Color32[]? probeTexels = null;
            if (tex != null && ReadSmall(tex) is { } texels)
            {
                probeTexels = texels;
                FoliageRules.MeasureTexture(texels, ProbeSize, alphaTest ? Mathf.Max(.02f, m.GetFloat("_AlphaThreshold")) : .5f, ref x);
            }
            if (_appliedPathBuilt && probeTexels != null && !x.Cut && !x.Water && !blend && depth && x.Triangles >= 10
                && x.UprightShare < PathPavingRules.MaxUpright && (maxY - minY) <= PathPavingRules.MaxHeightWorld)
            {
                // Keep a copy of the 64x64 probe (ReadSmall reuses Texture2D buffer) for zero-readback path analysis
                var copy = (Color32[])probeTexels.Clone();
                _pathProbes[m] = (copy, PathPavingRules.MeasureTexture(copy, ProbeSize));
            }
            var kind = FoliageRules.Classify(x);
            Material? look = null;
            if (_applied != FoliageQuality.Off && kind is FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond or FoliageKind.SeaPlant)
            {
                // a copy on the foliage shader: every property and keyword of the game's material carried over
                look = new Material(_shader) { name = m.name + " (foliage)", hideFlags = HideFlags.DontSave };
                look.CopyPropertiesFromMaterial(m);
                look.shaderKeywords = m.shaderKeywords;
                look.renderQueue = m.renderQueue;
                look.SetShaderPassEnabled("ShadowCaster", m.GetShaderPassEnabled("ShadowCaster"));
                if (QualitySettings.antiAliasing > 1 && m.IsKeywordEnabled("FFX_ALPHA_TEST"))
                    look.SetFloat("_AlphaToMask", 1f);
            }
            return _materials[m] = (kind, look, x, minY, maxY);
        }

        private const int ProbeSize = 64;
        private int _reads;

        /// <summary>A texture's 32 x 32 copy, read back once per material (the game's textures are not readable).</summary>
        private Color32[]? ReadSmall(Texture texture)
        {
            _probe ??= new RenderTexture(ProbeSize, ProbeSize, 0, GraphicsFormat.R8G8B8A8_UNorm) { name = "Foliage probe", hideFlags = HideFlags.HideAndDontSave };
            _probeRead ??= new Texture2D(ProbeSize, ProbeSize, TextureFormat.RGBA32, false, true) { name = "Foliage probe read", hideFlags = HideFlags.HideAndDontSave };
            _reads++;
            var active = RenderTexture.active;
            Graphics.Blit(texture, _probe);
            RenderTexture.active = _probe;
            _probeRead.ReadPixels(new Rect(0, 0, ProbeSize, ProbeSize), 0, 0, false);
            RenderTexture.active = active;
            return _probeRead.GetPixels32();
        }

        /// <summary>
        /// A copy of the mesh with each vertex's bend weight, seed, sway and kind in TEXCOORD7, worked out per plant
        /// submesh with its own kind: a tuft that touches the ground in the same mesh is still anchored at its own
        /// base, and the ground's vertices keep weight 0.
        /// </summary>
        private static Mesh WithWeights(Mesh source, FoliageKind[] kinds, Vector4[] texMeans, float scale,
            Matrix4x4 localToWorld, List<FoliageRules.PlantIsland> islands, float? waterLevel, Rect waterArea)
        {
            var mesh = Instantiate(source);
            mesh.name = source.name + " (foliage)";
            mesh.hideFlags = HideFlags.DontSave;
            var positions = new List<Vector3>();
            var colours = new List<Color>();
            source.GetVertices(positions);
            source.GetColors(colours);
            var weights = new Vector4[positions.Count];
            var part = new Vector4[positions.Count];
            var indices = new List<int>();
            for (int s = 0; s < source.subMeshCount && s < kinds.Length; s++)
            {
                if (kinds[s] is not (FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond or FoliageKind.SeaPlant)) continue;
                indices.Clear();
                source.GetTriangles(indices, s);
                Array.Clear(part, 0, part.Length);
                FoliageRules.Weights(positions, indices, kinds[s], scale, part, islands, localToWorld,
                    colours.Count == positions.Count ? colours : null, s < texMeans.Length ? texMeans[s] : Vector4.one,
                    waterLevel, waterArea);
                foreach (int v in indices) weights[v] = part[v];
            }
            mesh.SetUVs(7, weights);
            mesh.UploadMeshData(false);
            return mesh;
        }
    }

    public enum FoliageQuality { Off = 0, Low = 1, High = 2 }
}
