#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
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
    /// <para>The Classic look (<c>--look=classic</c>, the sweep) never gets here: the room keeps the game's materials
    /// and meshes untouched.</para>
    /// </summary>
    [DefaultExecutionOrder(110)] // after StateView3D (100): a room is set up the frame it is shown
    public sealed class FoliageRuntime : MonoBehaviour
    {
        public static FoliageRuntime? Instance { get; private set; }

        /// <summary>The setting as it takes effect for this run: <c>--foliage=off|on|low|high</c>, else the user's, and
        /// Off under <c>--look=classic</c>.</summary>
        public static FoliageQuality Effective(UserSettings settings) =>
            GameSettings.ForceClassic ? FoliageQuality.Off : Forced ?? settings.Foliage;
        public static readonly FoliageQuality? Forced = Parse(GameSettings.Arg("foliage"));
        public static FoliageQuality? Parse(string? arg) => arg switch
        {
            "off" or "classic" or "false" => FoliageQuality.Off,
            "low" => FoliageQuality.Low,
            "on" or "high" or "true" => FoliageQuality.High,
            _ => null,
        };
        public static string Label(UserSettings settings) =>
            GameSettings.ForceClassic ? "Off (classic look)"
            : Forced is { } f ? f + " (this run)" : settings.Foliage.ToString();

        // ---- what the room has ----------------------------------------------------------------------------------------

        private sealed class Swap
        {
            public Renderer Renderer = null!;
            public Material[] Classic = null!, Foliage = null!;
            public Mesh? ClassicMesh, FoliageMesh;
            public MeshFilter? Filter;
            public SkinnedMeshRenderer? Skin;
            /// <summary>The submeshes drawn as foliage.</summary>
            public readonly List<int> Submeshes = new();
        }

        private readonly Dictionary<Material, (FoliageKind Kind, Material? Look)> _materials = new();
        private readonly List<Swap> _swaps = new();
        private readonly List<FoliageGrass.Ground> _ground = new();
        private FoliageGrass? _grass;
        private string _room = "";
        private FoliageQuality _applied = FoliageQuality.Off;
        private bool _on;
        private Shader? _shader;
        private RenderTexture? _probe;
        private Texture2D? _probeRead;

        /// <summary>What the rules found in the room shown (the checks and the log).</summary>
        public int Plants { get; private set; }
        public int PlantTriangles { get; private set; }
        public int GroundParts => _ground.Count;
        public int Blades => _grass?.Blades ?? 0;
        public string Census { get; private set; } = "";
        /// <summary>The main thread's time to set a room up, ms.</summary>
        public double SetupMs { get; private set; }

        // ---- the clock and the wind ------------------------------------------------------------------------------------

        private double _clock;
        private long _lastUpdate = -1;
        private float _lastAlpha;
        private static readonly int WindId = Shader.PropertyToID("_FoliageWind"), WaterId = Shader.PropertyToID("_FoliageWater"),
            LightId = Shader.PropertyToID("_FoliageLight"), LookId = Shader.PropertyToID("_FoliageLook"),
            WaterAreaId = Shader.PropertyToID("_FoliageWaterArea");
        /// <summary>The wind's direction (degrees from +x towards +z) and strength 0..1. A check may set them.</summary>
        public float WindAngle = 35, WindStrength = .55f;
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
            if (FoliageSelfTest.Wanted) gameObject.AddComponent<FoliageSelfTest>();
        }

        private void OnDestroy()
        {
            Restore();
            _grass?.Dispose();
            foreach (var m in _materials.Values) if (m.Look != null) Destroy(m.Look);
            _materials.Clear();
            if (_probe != null) { _probe.Release(); Destroy(_probe); }
            if (_probeRead != null) Destroy(_probeRead);
            if (Instance == this) Instance = null;
        }

        /// <summary>The quality the run asks for now (a check may override it).</summary>
        public FoliageQuality? Override;

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var quality = Override ?? Effective(UserSettings.Current);
            string room = world != null ? world.MapLevel : "";
            if (room != _room || quality != _applied)
            {
                // a new room: its parts are new objects; the old room's copies go with it
                Restore();
                DropRoom();
                _room = room;
                _applied = quality;
                if (quality != FoliageQuality.Off && world != null && room.StartsWith("/map/", StringComparison.Ordinal))
                    SetRoom(world);
            }
            Tick(host);
        }

        private float _density;
        private bool _grassPending;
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
            _grassPending = false;
            var floor = _floor is { IsCompletedSuccessfully: true } done ? done.Result : null;
            if (_floor is { IsFaulted: true } failed)
                Debug.LogWarning($"ffx foliage: {_room}: the walk mesh could not be read ({failed.Exception?.GetBaseException().Message}); the grass grows unfiltered");
            _floor = null;
            Floor = floor;
            _grass ??= new FoliageGrass();
            _grass.MaxDistance = _applied == FoliageQuality.High ? 400 : 220;
            _grass.MaxBlades = _applied == FoliageQuality.High ? 60000 : 25000;
            if (_ground.Count == 0) { _grass.Clear(); return; }
            if (floor != null) _grass.Build(_ground, _density, at => OnGround(floor, at));
            else _grass.Build(_ground, _density);
            Debug.Log($"ffx foliage: {_room}: {Blades} generated blade(s) in {_grass.BuildMilliseconds:F1} ms; "
                + (floor != null ? $"{_grass.Lifted} off the ground left out [{string.Join(", ", _grass.Parts)}]" : "no walk mesh, every grassy part grows"));
        }

        private readonly List<Vector4> _lightDirs = new List<Vector4>(), _lightColours = new List<Vector4>();

        private void Tick(GameHost? host)
        {
            // Off and Classic: nothing of the foliage is drawn, so nothing to set (and nothing set for others to see)
            if (_applied == FoliageQuality.Off) return;
            BuildGrass();
            // the game's clock, drawn between updates: still while the game is held, faster at x2
            if (host?.View.Current is { } s)
            {
                long update = s.Update;
                float alpha = host.View.Alpha;
                if (_lastUpdate >= 0 && !s.Menus.EscMenu)
                {
                    double step = (update - _lastUpdate) + (alpha - _lastAlpha);
                    // a load or a jump is not a gust
                    if (step > 0 && step < 30) _clock += step / 30.0;
                }
                _lastUpdate = update; _lastAlpha = alpha;
            }
            _clock %= 1024.0;
            float rad = WindAngle * Mathf.Deg2Rad;
            Shader.SetGlobalVector(WindId, new Vector4(Mathf.Cos(rad), Mathf.Sin(rad), WindStrength, (float)_clock));
            Shader.SetGlobalVector(WaterId, WaterLevel is { } w ? new Vector4(w, 1, 1, 0) : Vector4.zero);
            Shader.SetGlobalVector(WaterAreaId, new Vector4(WaterArea.xMin, WaterArea.yMin, WaterArea.xMax, WaterArea.yMax));
            Shader.GetGlobalVectorArray("_ffx_light_dirs", _lightDirs);
            Shader.GetGlobalVectorArray("_ffx_light_colours", _lightColours);
            var dirs = _lightDirs; var cols = _lightColours;
            Vector3 toLight = dirs.Count > 0 && dirs[0].sqrMagnitude > 1e-6f ? ((Vector3)dirs[0]).normalized : new Vector3(.4f, .8f, -.45f).normalized;
            float level = cols.Count > 0 ? Mathf.Clamp01(Mathf.Max(cols[0].x, Mathf.Max(cols[0].y, cols[0].z))) : .6f;
            Shader.SetGlobalVector(LightId, new Vector4(toLight.x, toLight.y, toLight.z, Mathf.Lerp(.5f, 1, level)));
            bool high = _applied == FoliageQuality.High;
            Shader.SetGlobalVector(LookId, new Vector4(MotionScale, high ? .6f : .4f, 1, 0));
            Shader.SetGlobalFloat(GrassDebugId, GrassDebug ? 1 : 0);
            if (_on) FollowTextures();
            if (_grass != null && StateView3D.ClassicCamera is { } camera && _on && GrassOn) _grass.Draw(camera);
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
        }

        private static readonly int GrassDebugId = Shader.PropertyToID("_FoliageGrassDebug");
        /// <summary><c>--foliage-grass-debug</c>: every generated clump drawn, magenta (dev builds).</summary>
        private static readonly bool GrassDebug = BuildFlavor.IsDev && GameSettings.Flag("foliage-grass-debug");

        /// <summary>Whether the generated grass draws (<c>--foliage-grass=off</c> leaves only the game's own plants upgraded).</summary>
        public bool GrassOn = GameSettings.Arg("foliage-grass") != "off";

        /// <summary>A check may still the motion (0) for a still picture with the look's shading only.</summary>
        public float MotionScale = 1;

        // ---- a room ----------------------------------------------------------------------------------------------------

        private void SetRoom(StateView3D world)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_shader == null) { Debug.LogWarning("ffx foliage: the FoliageMap shader is missing"); return; }
            var parts = world.MapParts;
            // the room's water: the highest level water surface's height
            WaterLevel = null;
            foreach (var p in parts)
            {
                if (p.Renderer == null) continue;
                foreach (var m in p.Renderer.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "FFXU/Classic/Water")
                    {
                        var b = p.Renderer.bounds;
                        // a sea that reaches the horizon, or a pool: a level surface
                        if (b.size.y < .05f * Mathf.Max(b.size.x, b.size.z) && (WaterLevel == null || b.max.y > WaterLevel))
                        { WaterLevel = b.max.y; WaterArea = new Rect(b.min.x, b.min.z, b.size.x, b.size.z); }
                    }
            }
            var counts = new Dictionary<FoliageKind, int>();
            int plants = 0, triangles = 0;
            _reads = 0;
            float density = _applied == FoliageQuality.High ? 120 : 50;
            foreach (var p in parts)
            {
                var r = p.Renderer;
                if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                var shared = r.sharedMaterials;
                Material[]? look = null;
                var kinds = new FoliageKind[p.Mesh.subMeshCount];
                for (int i = 0; i < shared.Length; i++)
                {
                    var m = shared[i];
                    if (m == null) continue;
                    var (kind, made) = Classify(m, p.Mesh, r);
                    if (kind == FoliageKind.Ground && i < p.Mesh.subMeshCount)
                        _ground.Add(new FoliageGrass.Ground { Renderer = r, Mesh = p.Mesh, Submesh = i, Material = m });
                    if (made == null) continue;
                    look ??= (Material[])shared.Clone();
                    look[i] = made;
                    if (i < kinds.Length) kinds[i] = kind;
                    counts[kind] = counts.TryGetValue(kind, out int n) ? n + 1 : 1;
                }
                if (look == null) continue;
                var mesh = WithWeights(p.Mesh, kinds, r.transform.lossyScale.y);
                var swap = new Swap { Renderer = r, Classic = shared, Foliage = look, ClassicMesh = p.Mesh, FoliageMesh = mesh };
                if (r is SkinnedMeshRenderer skin) swap.Skin = skin;
                else swap.Filter = r.GetComponent<MeshFilter>();
                _swaps.Add(swap);
                plants++;
                for (int s = 0; s < p.Mesh.subMeshCount; s++)
                    if (s < look.Length && look[s] != shared[s]) { triangles += (int)(p.Mesh.GetIndexCount(s) / 3); swap.Submeshes.Add(s); }
            }
            Plants = plants; PlantTriangles = triangles;
            Apply(true);
            _density = density;
            _grassPending = true;
            _floor = null;
            SetupMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var text = new System.Text.StringBuilder();
            foreach (var kv in counts) text.Append(text.Length > 0 ? ", " : "").Append(kv.Key).Append(' ').Append(kv.Value);
            Census = text.ToString();
            Debug.Log($"ffx foliage: {_room} ({_applied}): {plants} plant part(s), {triangles} triangles [{Census}]; "
                + $"{_ground.Count} grassy ground part(s), {Blades} generated blade(s); water {(WaterLevel is { } w ? w.ToString("F1") : "none")}; set up in {SetupMs:F1} ms (texture reads {_reads}; the grass follows when the floor is read)");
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

        /// <summary>Where the generated grass stands (world space, a sample of the blades).</summary>
        internal IReadOnlyList<Vector3> GrassPoints => (IReadOnlyList<Vector3>?)_grass?.Samples ?? Array.Empty<Vector3>();

        /// <summary>Shows the foliage look (true) or the game's own materials and meshes (false), in the room as set.</summary>
        public void Apply(bool on)
        {
            _on = on;
            foreach (var s in _swaps)
            {
                if (s.Renderer == null) continue;
                s.Renderer.sharedMaterials = on ? s.Foliage : s.Classic;
                var mesh = on ? s.FoliageMesh : s.ClassicMesh;
                if (s.Filter != null) s.Filter.sharedMesh = mesh;
                else if (s.Skin != null) s.Skin.sharedMesh = mesh;
            }
        }

        private void Restore()
        {
            Apply(false);
            foreach (var s in _swaps) if (s.FoliageMesh != null) Destroy(s.FoliageMesh);
            _swaps.Clear();
        }

        private void DropRoom()
        {
            foreach (var m in _materials.Values) if (m.Look != null) Destroy(m.Look);
            _materials.Clear();
            _ground.Clear();
            _grass?.Clear();
            _grassPending = false;
            _floor = null;
            Floor = null;
            WaterArea = default;
            Plants = PlantTriangles = 0;
            Census = "";
            WaterLevel = null;
        }

        /// <summary>One material's class (measured once per room) and its foliage copy (null: drawn as it is).</summary>
        private (FoliageKind, Material?) Classify(Material m, Mesh mesh, Renderer r)
        {
            if (_materials.TryGetValue(m, out var known)) return known;
            var x = new FoliageMeasures();
            string family = m.shader != null ? m.shader.name : "";
            if (family != "FFXU/Classic/Map") return _materials[m] = (FoliageKind.None, null);
            bool alphaTest = m.IsKeywordEnabled("FFX_ALPHA_TEST");
            bool blend = m.GetFloat("_DstBlend") > .5f;
            bool depth = m.GetFloat("_ZWrite") > .5f;
            x.Cut = alphaTest || blend && depth;
            x.TwoSided = m.GetFloat("_Cull") < .5f;
            // the shape over every part that uses it would be best; the first part's is close enough to classify
            var positions = new List<Vector3>();
            var indices = new List<int>();
            mesh.GetVertices(positions);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (s >= r.sharedMaterials.Length || r.sharedMaterials[s] != m) continue;
                indices.Clear();
                mesh.GetTriangles(indices, s);
                FoliageRules.MeasureShape(positions, indices, r.transform.lossyScale.y * .1f, ref x);
            }
            var tex = m.HasProperty("_Tex") ? m.GetTexture("_Tex") : null;
            if (tex != null && ReadSmall(tex) is { } texels)
                FoliageRules.MeasureTexture(texels, ProbeSize, alphaTest ? Mathf.Max(.02f, m.GetFloat("_AlphaThreshold")) : .5f, ref x);
            var kind = FoliageRules.Classify(x);
            Material? look = null;
            if (kind is FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond)
            {
                // a copy on the foliage shader: every property and keyword of the game's material carried over
                look = new Material(_shader) { name = m.name + " (foliage)", hideFlags = HideFlags.DontSave };
                look.CopyPropertiesFromMaterial(m);
                look.shaderKeywords = m.shaderKeywords;
                look.renderQueue = m.renderQueue;
            }
            return _materials[m] = (kind, look);
        }

        private const int ProbeSize = 32;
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
        private static Mesh WithWeights(Mesh source, FoliageKind[] kinds, float scale)
        {
            var mesh = Instantiate(source);
            mesh.name = source.name + " (foliage)";
            mesh.hideFlags = HideFlags.DontSave;
            var positions = new List<Vector3>();
            source.GetVertices(positions);
            var weights = new Vector4[positions.Count];
            var part = new Vector4[positions.Count];
            var indices = new List<int>();
            for (int s = 0; s < source.subMeshCount && s < kinds.Length; s++)
            {
                if (kinds[s] is not (FoliageKind.Leaf or FoliageKind.Grass or FoliageKind.Frond)) continue;
                indices.Clear();
                source.GetTriangles(indices, s);
                Array.Clear(part, 0, part.Length);
                FoliageRules.Weights(positions, indices, kinds[s], scale, part);
                foreach (int v in indices) weights[v] = part[v];
            }
            mesh.SetUVs(7, weights);
            mesh.UploadMeshData(false);
            return mesh;
        }
    }

    public enum FoliageQuality { Off = 0, Low = 1, High = 2 }
}
