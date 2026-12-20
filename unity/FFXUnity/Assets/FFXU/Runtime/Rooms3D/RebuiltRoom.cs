// FFXU (lane R13, rooms-3d): a painted 2D room rebuilt in 3D at run time, for the Remastered look. After gd-ffx
// (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/RebuiltRoom.cs (R7b). Copyright (c) the
// gd-ffx contributors. Licensed under MIT OR Apache-2.0 (see THIRD-PARTY-NOTICES.md). Changes for Unity: built from
// MapLayers' renderers and the game data off the load frame; planes with projective UVs; the floor as depth and
// shadow only; content's own meshes per layer (the dressing hook); drawn only while the game's camera is the scene's.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Runtime.Looks.AmbientOcclusion;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Rooms3D
{
    /// <summary>
    /// One rebuilt room (design 7.4, brief R13). Each of the room's 2D layers becomes a plane: its own mesh with every
    /// vertex unprojected from its 2D scene's fixed camera to the depth the layer pass draws it at (<c>10 z</c>), the
    /// picture mapped projectively, so from the game's camera the plane covers exactly the pixels the flat layer did.
    /// The planes draw in the opaque range in the flat layers' order (farther first) with their blend, cut and depth
    /// write, so characters go behind nearer layers as before, and the depth prepass, SSAO and the shadows see them.
    /// The floor is the walk page of the shown scene, drawn after the planes (so it never hides them): its depth (the
    /// scene depth URP copies after the opaques, which SSAO, water and the ground shadows read) and the real-time shadow
    /// multiplied into the painting where it is the surface in view. The flat renderers stay (B51's side fill captures them) on a layer
    /// the camera does not draw.
    /// </summary>
    internal sealed class RebuiltRoom : IDisposable
    {
        /// <summary>The Unity layer the flat renderers move to while the rebuild draws (culled by the world camera).</summary>
        internal const int FlatLayer = 28;
        /// <summary>The first opaque queue a rebuilt plane takes (2501+ as flat layers; the map's opaque parts are 2000).</summary>
        internal const int PlaneQueue = 2010;
        /// <summary>The floor's shadow pass draws after the planes and before transparents.</summary>
        internal const int FloorQueue = 2450;
        /// <summary>Main-thread time a frame the build may take (ms); the rest waits for the next frame.</summary>
        internal static double BuildBudgetMs = 1.0;
        /// <summary>Checks only: draw the flat layers whatever the camera (the rebuilt/flat comparison in one frame).</summary>
        internal static bool ForceFlat;

        private static readonly int TexId = Shader.PropertyToID("_Tex"), SceneViewId = Shader.PropertyToID("_SceneView"),
            SceneTanId = Shader.PropertyToID("_SceneTan"), LayerRectId = Shader.PropertyToID("_LayerRect"),
            LayerUvId = Shader.PropertyToID("_LayerUV"), MapPanYId = Shader.PropertyToID("_MapPanY"),
            ShadowReceiveId = Shader.PropertyToID("_ShadowReceive"), AlphaId = Shader.PropertyToID("_AlphaThreshold"),
            ZWriteId = Shader.PropertyToID("_ZWrite"), SrcId = Shader.PropertyToID("_SrcBlend"), DstId = Shader.PropertyToID("_DstBlend"),
            CullId = Shader.PropertyToID("_Cull"), ZTestId = Shader.PropertyToID("_ZTest"), ColourId = Shader.PropertyToID("_MaterialColour"),
            VertexColourId = Shader.PropertyToID("_VertexColour");

        /// <summary>A flat layer as MapLayers holds it.</summary>
        internal readonly struct Source
        {
            public readonly Renderer Renderer;
            public readonly Mesh Mesh;
            public readonly int Scene, Id;
            public Source(Renderer renderer, Mesh mesh, int scene, int id) { Renderer = renderer; Mesh = mesh; Scene = scene; Id = id; }
        }

        private sealed class Plane
        {
            public Source Flat;
            public GameObject Go = null!;
            public MeshRenderer Renderer = null!;
            public Mesh Mesh = null!;
            public Material[] Materials = Array.Empty<Material>();
            /// <summary>The flat renderer's materials at build time (synced on show, animation ticks, and map changes).</summary>
            public Material?[] FlatMaterials = Array.Empty<Material?>();
            public Texture?[] Textures = Array.Empty<Texture?>();
            public float[] Cuts = Array.Empty<float>();
            public int FlatLayer;
            public bool Shown;
            /// <summary>Content's own mesh (the dressing hook): its picture projected from the scene camera by rectangle.</summary>
            public bool Dressed;
        }

        private readonly List<Plane> _planes = new List<Plane>();
        private readonly Dictionary<Renderer, Plane> _byFlat = new Dictionary<Renderer, Plane>();
        private readonly Dictionary<int, Quaternion> _sceneRotations = new Dictionary<int, Quaternion>();
        private readonly Dictionary<int, (GameObject Go, Mesh Mesh, MeshRenderer Renderer)> _floors =
            new Dictionary<int, (GameObject, Mesh, MeshRenderer)>();
        private readonly HashSet<int> _floorsTried = new HashSet<int>();
        /// <summary>Lane B514: each scene's walkable floor triangles in world space (three corners each), for cloth.</summary>
        private readonly Dictionary<int, Vector3[]> _floorTris = new Dictionary<int, Vector3[]>();
        /// <summary>Lane B577: the floor alpha from which the floor counts for cloth: the inner collar's, the cut the
        /// under-floor depth pass makes (FfxuRoomFloor.shader, <c>clip(i.edgeAlpha - .849)</c>).</summary>
        internal const float FloorCut = RoomGeometry.FloorInnerAlpha - 0.001f;
        private readonly Transform _root;
        private readonly List<Source> _pending = new List<Source>();
        private readonly List<Vector3> _vertices = new List<Vector3>(), _normals = new List<Vector3>(), _planeVertices = new List<Vector3>();
        private readonly List<Color> _floorColors = new List<Color>();
        private readonly List<Vector2> _uvs = new List<Vector2>();
        private readonly List<int> _triangles = new List<int>();
        private readonly List<Vector2> _uvA = new List<Vector2>(), _uvB = new List<Vector2>();
        private Material? _floorMaterial;
        private static Shader? _projectedShader, _floorShader;
        private Task<RoomGameData?>? _loading;
        private RoomGameData? _data;
        private bool _squeezed, _drawing, _failed;
        private float _mapPan, _farMax;
        private int _map, _skipTicks;

        /// <summary>The level this rebuild is for.</summary>
        public readonly string Level;
        /// <summary>Whether every plane and floor is built (the rebuild can draw).</summary>
        public bool Built { get; private set; }
        /// <summary>Whether the rebuild is drawing this frame (Remastered, built, the game's camera on the scene's).</summary>
        public bool Drawing => _drawing;
        /// <summary>Why it is not drawing (for the log and the checks); empty while drawing.</summary>
        public string Why { get; private set; } = "loading the game data";
        /// <summary>The live camera's last difference from the shown scene's (world units, degrees, degrees of fov).</summary>
        public (float Distance, float Angle, float Fov) LastDifference { get; private set; }
        /// <summary>The scene the floor and planes follow now.</summary>
        public int Scene { get; private set; } = -1;
        public int PlaneCount => _planes.Count;
        public int DressedCount { get; private set; }
        /// <summary>The time the build took on the main thread, summed over its frames (ms).</summary>
        public double BuildMs { get; private set; }
        /// <summary>The longest single frame's share of the build (ms): what a room load can add to one frame.</summary>
        public double BuildStepMaxMs { get; private set; }
        /// <summary>The frames the build was spread over.</summary>
        public int BuildFrames { get; private set; }
        public RoomGameData? Data => _data;
        /// <summary>The game data are still being read (tests wait on it).</summary>
        internal bool Loading => _loading != null && !_loading.IsCompleted;
        /// <summary>The plane made for a flat layer's renderer (tests), or null.</summary>
        internal MeshRenderer? PlaneOf(Renderer flat) => _byFlat.TryGetValue(flat, out var p) ? p.Renderer : null;
        /// <summary>Lane B514 (tests): the walkable floor triangles of a 2D scene in world space, or null.</summary>
        internal Vector3[]? FloorTrianglesOf(int scene) => _floorTris.TryGetValue(scene, out var t) ? t : null;
        /// <summary>The floor drawn for a 2D scene (tests), or null.</summary>
        internal MeshRenderer? FloorOf(int scene) => _floors.TryGetValue(scene, out var f) ? f.Renderer : null;
        /// <summary>Lane B149: true while the rebuild is drawing and the shown 2D scene has an active walk-mesh floor.</summary>
        internal bool HasActiveFloor => _drawing && _floors.TryGetValue(Scene, out var f) && f.Renderer != null && f.Renderer.enabled;
        /// <summary>
        /// Lane B352: active walk-mesh floor mesh and transform while the rebuild is drawing, so
        /// <see cref="Looks.GroundShadowView"/> can project soft shadows directly onto the walk-mesh floor without
        /// writing walk-mesh depth into <c>activeDepthTexture</c>.
        /// </summary>
        internal bool TryGetActiveFloor(out Mesh mesh, out Matrix4x4 localToWorld)
        {
            if (_drawing && _floors.TryGetValue(Scene, out var f) && f.Renderer != null && f.Renderer.enabled && f.Mesh != null)
            {
                mesh = f.Mesh;
                localToWorld = f.Renderer.localToWorldMatrix;
                return true;
            }
            mesh = null!;
            localToWorld = Matrix4x4.identity;
            return false;
        }
        /// <summary>Lane B149: census/test audit of all built plane materials.</summary>
        internal void AuditPlanes(out int undressedReceiving, out int undressedDepthNormals, out int maskDepthPrepass)
        {
            undressedReceiving = 0;
            undressedDepthNormals = 0;
            maskDepthPrepass = 0;
            for (int i = 0; i < _planes.Count; i++)
            {
                var p = _planes[i];
                for (int k = 0; k < p.Materials.Length; k++)
                {
                    var m = p.Materials[k];
                    if (m == null) continue;
                    bool writes = m.GetFloat(ZWriteId) > 0.5f;
                    if (!p.Dressed && m.GetFloat(ShadowReceiveId) > 0.5f) undressedReceiving++;
                    if (!p.Dressed && m.GetShaderPassEnabled("DepthNormals")) undressedDepthNormals++;
                    if (!writes && (m.GetShaderPassEnabled("DepthOnly") || m.GetShaderPassEnabled("DepthNormals"))) maskDepthPrepass++;
                }
            }
        }

        /// <summary>Pre-loads the two rebuild shaders and initializes their material property sheets once at boot so the first painted room pays no hitch.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void PrewarmShaders()
        {
            if (Looks.LiveLook.ClassicOnly || MapLayers.RebuildOff) return;
            _projectedShader ??= Resources.Load<Shader>("ClassicProjectedLayer");
            _floorShader ??= Resources.Load<Shader>("FfxuRoomFloor");
            if (_projectedShader != null) Kill(new Material(_projectedShader));
            if (_floorShader != null) Kill(new Material(_floorShader));
        }

        internal RebuiltRoom(string level, int map, IReadOnlyList<Source> layers, FFXU.Interop.FfxGame game)
            : this(level, map, layers, () => game.ClassicMapGameData(level)) { }

        /// <summary>A rebuild from <paramref name="gameData"/> (the level's game-data JSON; called off the main thread).</summary>
        internal RebuiltRoom(string level, int map, IReadOnlyList<Source> layers, Func<string> gameData)
        {
            Level = level;
            _map = map;
            // world space, unparented: the planes and the floor are placed where the game's camera sees the painting
            _root = new GameObject("Rebuilt room " + level).transform;
            _pending.AddRange(layers);
            // the game data are parsed off the main thread (the walk pages and cameras of one map file)
            _loading = FrameWorkers.Run(() => RoomGameData.Parse(gameData(), map));
        }

        /// <summary>
        /// Advances the build (a few planes a frame, never on the frame the room loads) and decides whether the rebuild
        /// draws: Remastered, built, a camera for the scene shown, and the game's live camera on it.
        /// </summary>
        public void Tick(Api.Snapshot s, GameStateView.CameraFrame c, Camera? camera, bool classic, float far, bool layersDrawn = true)
        {
            if (_failed) { SetDrawing(false, Why); return; }
            if (_loading != null)
            {
                if (!_loading.IsCompleted) { SetDrawing(false, "loading the game data"); return; }
                _data = _loading.IsCompletedSuccessfully ? _loading.Result : null;
                if (_data == null || _data.Cameras.Count == 0)
                {
                    _failed = true;
                    _pending.Clear();
                    SetDrawing(false, _data == null ? "no game data" : "no scene camera (an overlay room)");
                    Debug.Log($"ffx rooms-3d: {Level}: not rebuilt ({Why})");
                    _loading = null;
                    return;
                }
                _loading = null;
                _sceneRotations.Clear();
                foreach (var kv in _data.Cameras)
                    _sceneRotations[kv.Key] = RoomProjector.LookAt(kv.Value.Eye, kv.Value.Target, kv.Value.Up);
                _squeezed = s.Camera.Squeezed;
                _mapPan = s.Camera.MapPan;
                _farMax = far * .99f;
                _skipTicks = 1; // never on the frame the data arrive: the build starts on the next
            }
            if (!Built)
            {
                if (_skipTicks > 0) _skipTicks--;
                else BuildSome();
                if (!Built) { SetDrawing(false, "building"); return; }
            }
            if (classic) { SetDrawing(false, "Classic look"); return; }
            if (ForceFlat) { SetDrawing(false, "flat forced (a check)"); return; }
            if (!layersDrawn) { SetDrawing(false, "2D layers hidden"); return; }
            int scene = s.Layers.Valid ? s.Layers.Scene : 0;
            if (_data == null || !_data.Cameras.TryGetValue(scene, out var sc)) { SetDrawing(false, $"no camera for scene {scene}"); return; }
            if (s.Camera.Squeezed != _squeezed || Mathf.Abs(s.Camera.MapPan - _mapPan) > 1e-4f)
            { SetDrawing(false, "the window's squeeze or pan changed"); return; }
            // the planes were made with the scene camera: from any other view they would not be the painting
            var rot = _sceneRotations.TryGetValue(scene, out var cached) ? cached : RoomProjector.LookAt(sc.Eye, sc.Target, sc.Up);
            var d = (Vector3.Distance(c.Transform.Origin, sc.Eye), Quaternion.Angle(c.Transform.Rotation, rot),
                Mathf.Abs(c.FovY - sc.VerticalFov) * Mathf.Rad2Deg);
            LastDifference = d;
            if (!RoomGeometry.Matches(d)) { SetDrawing(false, "the game's camera is not the scene's"); return; }
            if (scene != Scene) ShowScene(scene);
            SetDrawing(true, "");
        }

        /// <summary>
        /// Review (lane B341): turns off an already-drawing rebuild (planes, walk-mesh floor, flat-layer reassignment,
        /// and SSAO suppression) without advancing load/build work, used when 2D layers hide on a camera-less or
        /// UI-overlay frame where <see cref="Tick"/> is not called.
        /// </summary>
        internal void Hide(string why) => SetDrawing(false, why);

        /// <summary>The plane of each flat layer follows the flat one's shown flag (O(1), zero C++ material reads at rest).</summary>
        public void Follow(Renderer flat, bool on)
        {
            if (!_byFlat.TryGetValue(flat, out var p)) return;
            bool show = on && _drawing;
            if (p.Shown == show) return;
            p.Shown = show;
            if (p.Renderer != null) p.Renderer.enabled = show;
            if (show) SyncPlane(p, syncCut: true);
        }

        /// <summary>Syncs animated textures on visible planes right after <see cref="TextureAnimations.Tick"/>.</summary>
        public void SyncTextures()
        {
            if (!_drawing) return;
            for (int i = 0; i < _planes.Count; i++)
            {
                var p = _planes[i];
                if (p.Shown) SyncPlane(p, syncCut: false);
            }
        }

        /// <summary>Syncs alpha cut thresholds after <see cref="ClassicMaterials.LayerPass"/> updates a room's map pass.</summary>
        public void SyncCuts()
        {
            for (int i = 0; i < _planes.Count; i++) SyncPlane(_planes[i], syncCut: true);
        }

        private static void SyncPlane(Plane p, bool syncCut)
        {
            var mats = p.FlatMaterials;
            for (int k = 0; k < p.Materials.Length && k < mats.Length; k++)
            {
                var src = mats[k];
                if (src == null) continue;
                var tex = src.GetTexture(TexId);
                if (!ReferenceEquals(p.Textures[k], tex))
                {
                    p.Textures[k] = tex;
                    p.Materials[k].SetTexture(TexId, tex);
                }
                if (syncCut)
                {
                    float cut = src.GetFloat(AlphaId);
                    if (p.Cuts[k] != cut)
                    {
                        p.Cuts[k] = cut;
                        p.Materials[k].SetFloat(AlphaId, cut);
                    }
                    // review (B249): and the texture's cut of the map's pass (preTransparent: the layer's own threshold)
                    p.Materials[k].SetFloat(ClassicMaterials.TexCutId, src.GetFloat(ClassicMaterials.TexCutId));
                }
            }
        }

        /// <summary>Sets the planes' order from the flat layers' (farther first), as MapLayers sorts them.</summary>
        public void Order(IReadOnlyList<Renderer> farFirst)
        {
            for (int i = 0; i < farFirst.Count; i++)
                if (_byFlat.TryGetValue(farFirst[i], out var p))
                    foreach (var m in p.Materials) m.renderQueue = PlaneQueue + i;
        }

        private void SetDrawing(bool on, string why)
        {
            Why = why;
            if (on == _drawing) return;
            _drawing = on;
            foreach (var p in _planes)
            {
                if (!on)
                {
                    p.Shown = false;
                    if (p.Renderer != null) p.Renderer.enabled = false;
                }
                // the flat renderers leave the camera's sight while the planes draw (the side fill still captures them)
                if (p.Flat.Renderer != null) p.Flat.Renderer.gameObject.layer = on ? FlatLayer : p.FlatLayer;
            }
            foreach (var kv in _floors)
                if (kv.Value.Renderer != null) kv.Value.Renderer.enabled = on && kv.Key == Scene;
            PublishFloor();
            // lane B149: suppress URP DepthNormals SSAO while an undressed painted 2D room is drawn (avoids depth-card grime
            // on archways/pillars/crates and lets CopyDepth supply real floor depth to Remastered water)
            AmbientOcclusionRuntime.SetRoomSuppressed(on && DressedCount == 0);
            Debug.Log(on ? $"ffx rooms-3d: {Level}: rebuilt room drawn (scene {Scene}, {_planes.Count} planes, {DressedCount} dressed, built in {BuildMs:F1} ms)"
                : $"ffx rooms-3d: {Level}: flat layers drawn ({why})");
        }

        private void ShowScene(int scene)
        {
            Scene = scene;
            foreach (var kv in _floors)
                if (kv.Value.Renderer != null) kv.Value.Renderer.enabled = _drawing && kv.Key == scene;
            PublishFloor();
        }

        /// <summary>
        /// Lane B514: the shown scene's floor while the rebuild draws, for what must stay above it (the walk floor hides
        /// what goes below it, <see cref="RoomUnderFloor"/>; cloth rests on it, <see cref="WalkFloor"/>); withdrawn
        /// otherwise. Off with <c>--no-under-floor</c> (the before picture).
        /// </summary>
        private void PublishFloor()
        {
            if (_drawing && !WalkFloor.Off && _floors.TryGetValue(Scene, out var f) && f.Renderer != null && f.Mesh != null)
            {
                RoomUnderFloor.Set(this, f.Mesh, f.Renderer.localToWorldMatrix);
                if (_floorTris.TryGetValue(Scene, out var tris)) WalkFloor.Set(this, tris, tris.Length);
                else WalkFloor.Clear(this);
                return;
            }
            RoomUnderFloor.Clear(this);
            WalkFloor.Clear(this);
        }

        /// <summary>Builds planes for at most ~1 ms a frame, then the floors.</summary>
        private void BuildSome()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _projectedShader ??= Resources.Load<Shader>("ClassicProjectedLayer");
            if (_projectedShader == null) { _failed = true; _pending.Clear(); Why = "the projected-layer shader is missing"; return; }
            while (_pending.Count > 0 && watch.Elapsed.TotalMilliseconds < BuildBudgetMs)
            {
                var src = _pending[_pending.Count - 1];
                _pending.RemoveAt(_pending.Count - 1);
                if (src.Renderer == null || src.Mesh == null || _data == null) continue;
                if (!_data.Cameras.TryGetValue(src.Scene, out var cam)) continue;
                var projector = RoomProjector.For(cam, _squeezed, _mapPan);
                var plane = MakePlane(src, projector);
                if (plane != null) { _planes.Add(plane); _byFlat[src.Renderer] = plane; }
            }
            if (_pending.Count == 0 && _data != null)
            {
                // floors one at a time inside the same budget: a room with several scenes (and its first floor's
                // shader load) must not land on the frame that just built planes
                foreach (var scene in _data.Cameras.Keys)
                {
                    if (_floors.ContainsKey(scene) || _floorsTried.Contains(scene)) continue;
                    if (watch.Elapsed.TotalMilliseconds >= BuildBudgetMs) { Finish(watch); return; }
                    _floorsTried.Add(scene);
                    if (_data.PageFor(scene) is { } page) MakeFloor(scene, page);
                }
                Built = true;
                int dressed = 0;
                foreach (var p in _planes) if (p.Dressed) dressed++;
                DressedCount = dressed;
            }
            Finish(watch);
        }

        private void Finish(System.Diagnostics.Stopwatch watch)
        {
            double ms = watch.Elapsed.TotalMilliseconds;
            BuildMs += ms;
            BuildFrames++;
            if (ms > BuildStepMaxMs) BuildStepMaxMs = ms;
        }

        private Plane? MakePlane(Source src, in RoomProjector projector)
        {
            var mesh = src.Mesh;
            if (!mesh.isReadable) return null;
            _vertices.Clear(); _uvs.Clear(); _triangles.Clear();
            mesh.GetVertices(_vertices);
            mesh.GetUVs(0, _uvs);
            if (_vertices.Count < 3 || _uvs.Count != _vertices.Count) return null;
            var fit = RoomGeometry.Fit(_vertices, _uvs);
            if (!fit.Valid) return null;
            var view = projector.View;
            var tan = projector.Tan;
            Mesh built;
            bool dressed = false;
            var own = RoomDressing.Find(Level, src.Scene, src.Id);
            if (own != null)
            {
                // the dressing hook: content's mesh (room space) takes the layer's picture projected by the scene camera
                built = UnityEngine.Object.Instantiate(own);
                built.name = $"dressed scene{src.Scene}layer{src.Id}";
                dressed = true;
            }
            else
            {
                RoomGeometry.Plane(_vertices, projector, _farMax, _planeVertices, _normals);
                // projective UVs: (u d, v d) and d per vertex, divided per pixel, so the picture is exact from the scene camera
                RoomGeometry.ProjectiveUvs(_vertices, _uvs, _farMax, _uvA, _uvB);
                built = new Mesh { name = $"rebuilt scene{src.Scene}layer{src.Id}" };
                built.SetVertices(_planeVertices);
                built.SetNormals(_normals);
                built.SetUVs(0, _uvA);
                built.SetUVs(1, _uvB);
                built.subMeshCount = mesh.subMeshCount;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    mesh.GetTriangles(_triangles, sub);
                    built.SetTriangles(_triangles, sub, false);
                }
                built.RecalculateBounds();
                built.UploadMeshData(true);
            }
            var go = new GameObject(built.name);
            go.transform.SetParent(_root, false);
            go.layer = src.Renderer.gameObject.layer;
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = built;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = false;
            var flats = src.Renderer.sharedMaterials;
            var mats = new Material[flats.Length];
            var textures = new Texture?[flats.Length];
            var cuts = new float[flats.Length];
            for (int k = 0; k < flats.Length; k++)
            {
                var flat = flats[k];
                var m = new Material(_projectedShader) { name = "rebuilt " + (flat != null ? flat.name : "layer") };
                if (flat != null)
                {
                    var tex = flat.GetTexture(TexId);
                    float cut = flat.GetFloat(AlphaId);
                    textures[k] = tex;
                    cuts[k] = cut;
                    m.SetTexture(TexId, tex);
                    m.SetVector(ColourId, flat.GetVector(ColourId));
                    m.SetVector(VertexColourId, Vector4.one);
                    m.SetFloat(SrcId, flat.GetFloat(SrcId));
                    m.SetFloat(DstId, flat.GetFloat(DstId));
                    m.SetFloat(ZWriteId, flat.GetFloat(ZWriteId));
                    m.SetFloat(AlphaId, cut);
                    m.SetFloat(ClassicMaterials.TexCutId, flat.GetFloat(ClassicMaterials.TexCutId));
                }
                m.SetFloat(CullId, (float)CullMode.Off);
                m.SetFloat(ZTestId, (float)CompareFunction.LessEqual);
                m.SetMatrix(SceneViewId, view);
                m.SetVector(SceneTanId, tan);
                m.SetFloat(MapPanYId, projector.MapPanY);
                // a plane keeps its own (projective) UVs: an empty rectangle; dressing projects by the layer's rectangle
                m.SetVector(LayerRectId, dressed ? fit.Rect : Vector4.zero);
                m.SetVector(LayerUvId, fit.Uv);
                m.SetFloat(ShadowReceiveId, dressed ? 1 : 0);
                // lane B149: MASK_DEPTH / additive glow planes (_ZWrite == 0) never join DepthOnly or DepthNormals;
                // undressed flat billboard planes never join DepthNormals (prevents SSAO grime on painted layers).
                bool writesDepth = m.GetFloat(ZWriteId) > 0.5f;
                m.SetShaderPassEnabled("DepthOnly", writesDepth);
                m.SetShaderPassEnabled("DepthNormals", writesDepth && dressed);
                m.renderQueue = PlaneQueue;
                mats[k] = m;
            }
            renderer.sharedMaterials = mats;
            return new Plane { Flat = src, Go = go, Renderer = renderer, Mesh = built, Materials = mats, FlatMaterials = flats,
                Textures = textures, Cuts = cuts, FlatLayer = src.Renderer.gameObject.layer, Dressed = dressed };
        }

        private void MakeFloor(int scene, WalkPage page)
        {
            RoomGeometry.Floor(page, _vertices, _normals, _floorColors, _triangles);
            if (_triangles.Count == 0) return;
            if (_floorMaterial == null)
            {
                _floorShader ??= Resources.Load<Shader>("FfxuRoomFloor");
                if (_floorShader == null) return;
                _floorMaterial = new Material(_floorShader) { name = "rebuilt room floor", renderQueue = FloorQueue };
            }
            var mesh = new Mesh { name = $"rebuilt floor page {page.Page}" };
            mesh.indexFormat = _vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(_vertices);
            mesh.SetNormals(_normals);
            mesh.SetColors(_floorColors);
            mesh.SetTriangles(_triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var go = new GameObject($"floor#{scene}");
            go.transform.SetParent(_root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _floorMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.enabled = false;
            _floors[scene] = (go, mesh, r);
            // lane B514: the walkable triangles in world space, for cloth to rest on. Lane B577: the walk mesh and its inner
            // collar, the same region the under-floor depth pass hides cloth below (FloorCut); with the core alone the
            // collar hid a train's edge that nothing held up (maca01's dark wedges).
            int core = 0;
            for (int i = 0; i + 2 < _triangles.Count; i += 3)
                if (_floorColors[_triangles[i]].a >= FloorCut && _floorColors[_triangles[i + 1]].a >= FloorCut
                    && _floorColors[_triangles[i + 2]].a >= FloorCut) core += 3;
            var tris = new Vector3[core];
            var toWorld = go.transform.localToWorldMatrix;
            for (int i = 0, k = 0; i + 2 < _triangles.Count; i += 3)
            {
                if (_floorColors[_triangles[i]].a < FloorCut || _floorColors[_triangles[i + 1]].a < FloorCut
                    || _floorColors[_triangles[i + 2]].a < FloorCut) continue;
                tris[k++] = toWorld.MultiplyPoint3x4(_vertices[_triangles[i]]);
                tris[k++] = toWorld.MultiplyPoint3x4(_vertices[_triangles[i + 1]]);
                tris[k++] = toWorld.MultiplyPoint3x4(_vertices[_triangles[i + 2]]);
            }
            _floorTris[scene] = tris;
        }

        private static void Kill(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        public void Dispose()
        {
            SetDrawing(false, "disposed");
            RoomUnderFloor.Clear(this);
            WalkFloor.Clear(this);
            _pending.Clear();
            foreach (var p in _planes)
            {
                if (p.Flat.Renderer != null) p.Flat.Renderer.gameObject.layer = p.FlatLayer;
                foreach (var m in p.Materials) Kill(m);
                Kill(p.Mesh);
            }
            _planes.Clear();
            _byFlat.Clear();
            _sceneRotations.Clear();
            foreach (var f in _floors.Values) Kill(f.Mesh);
            _floors.Clear();
            _floorsTried.Clear();
            _floorTris.Clear();
            if (_floorMaterial != null) Kill(_floorMaterial);
            _floorMaterial = null;
            if (_root != null) Kill(_root.gameObject);
        }
    }
}
