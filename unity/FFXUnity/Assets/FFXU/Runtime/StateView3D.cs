// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/StateView3D.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: glTFast scenes and Transform-based skinning.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Gd;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Snapshot = FFXU.Api.Snapshot;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(100)]
    public sealed class StateView3D : MonoBehaviour
    {
        private readonly CancellationTokenSource _cancel = new();
        private ClassicLibrary? _library;
        private Camera? _camera;
        private ClassicLibrary.Instance? _map, _parked;
        private string _parkedLevel = "", _loadingLevel = "";
        private Task<ClassicLibrary.Instance?>? _loadingMap;
        private readonly MapLayers _layers = new();
        private readonly MapPrefetch _prefetch = new();
        private readonly Dictionary<(uint, int), List<ClassicLibrary.Part>> _objectNodes = new();
        private readonly Dictionary<uint, SceneObject> _previousObjects = new();
        private static readonly int MorphId = Shader.PropertyToID("_Morph"), UvOffsetId = Shader.PropertyToID("_UvOffset");
        private readonly MaterialPropertyBlock _morphBlock = new();
        private readonly Dictionary<Renderer, (int Kind, Vector2 Last)> _morphs = new();
        private readonly Dictionary<ushort, ActorNode> _actors = new();
        private readonly List<ushort> _missing = new();
        private readonly HashSet<ushort> _liveSlots = new();
        private readonly List<(string Name, ActorNode Node)> _actorPool = new();
        private long _decoded = -1;
        private float _globalTime = -1;
        private BesaidTest? _test;
        private readonly bool _noMorph = GameSettings.Flag("no-morph");
        /// <summary><c>--no-hold</c>: show the map the moment it is ready, as before (the pop-in check's before clip).</summary>
        private readonly bool _noHold = GameSettings.Flag("no-hold");
        private readonly Dictionary<string, List<Task<ClassicLibrary.Instance?>>> _staging = new();
        private readonly List<(string Name, ActorNode Node)> _ready = new();
        private double _wantShow = -1;
        private bool _holdLogged;
        private int _revealFrame = -1;
        private string _revealLevel = "";
        private const double HoldLimit = 8;
        public string MapLevel { get; private set; } = "";
        /// <summary>The classic library (B8's loading showcase reads what it already holds).</summary>
        internal ClassicLibrary? Library => _library;
        public (int Models, int PosedBones) Posed { get; private set; }
        public (int Meshes, int Moved) Morphed { get; private set; }
        public int ObjectsPlaced { get; private set; }
        public int ObjectsUnmatched { get; private set; }
        public int ModelsPending { get; private set; }
        /// <summary>
        /// Characters the game had placed (drawn, with a model) on a room's first frame who were not drawing yet.
        /// Empty when the room waited for them. <c>--no-hold</c> is the old reveal, for the before clip.
        /// </summary>
        public readonly List<string> PopIns = new();
        /// <summary>How long the last reveal waited for characters after the map was otherwise ready, in milliseconds (0: nothing missing).</summary>
        public double RevealHoldMs { get; private set; }
        public static StateView3D? Instance { get; private set; }
        public static Camera? ClassicCamera => Instance?._camera;
        public bool HideCharacters { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var host = GameHost.Instance;
            if (host != null && !GameSettings.Flag("no-game")) host.gameObject.AddComponent<StateView3D>();
        }
        private void Awake()
        {
            Instance = this;
            HideCharacters = GameSettings.Flag("hide-actors");
            _test = GameSettings.Flag("selftest-effects-battle") ? null : BesaidTest.Create(this);
        }
        private void StartCamera()
        {
            // Keep the no-game scaffold in Boot; it is not part of the live world or captures.
            var scaffold = FindFirstObjectByType<Boot>();
            if (scaffold != null) scaffold.gameObject.SetActive(false);
            _camera = Camera.main;
            if (_camera == null) _camera = new GameObject("Classic Camera").AddComponent<Camera>();
            if (BesaidTest.WantsShot && !GameSettings.Flag("selftest-effects-battle"))
            {
                foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                foreach (var document in FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None)) document.enabled = false;
                foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None)) canvas.enabled = false;
            }
            else if (_test == null) gameObject.AddComponent<ClassicFrameTimes>();
            ClassicMaterials.EnsureGlobals();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.nearClipPlane = .5f; // The snapshot exposes far only, as in gd-ffx.
            var additional = _camera.GetUniversalAdditionalCameraData();
            additional.renderPostProcessing = false;
            additional.requiresColorOption = CameraOverrideOption.On;
        }
        private void LateUpdate()
        {
            var host = GameHost.Instance;
            if (host == null) return;
            _test?.Tick(host);
            if (!host.Started || host.Game == null) return;
            if (_library == null)
            {
                // Localized opening text needs the archive before a world snapshot exists.
                if (host.GameDirectory is not string path) return;
                _library = new ClassicLibrary(host.Game, path, Paths.Classic);
            }
            if (host.View.Current is not { } s) return;
            if (_camera == null) StartCamera();
            _library.Poll();
            var view = host.View;
            // The new room's characters start loading with the map, hidden, so the reveal is not waiting on them.
            if (MapLevel != s.World.Level) PrepareIncoming(view);
            UpdateMap(s, view);
            _prefetch.Tick(_library, host.Game, s, MapLevel);
            // Keep the previous world and its camera until the incoming map is ready.
            if (MapLevel != s.World.Level) return;
            var cam = view.Camera();
            if (cam is { } c && _camera != null)
            {
                _camera.transform.SetPositionAndRotation(c.Transform.Origin, c.Transform.Rotation);
                _camera.farClipPlane = Mathf.Clamp(c.Far, 100, 20000);
                _camera.fieldOfView = c.FovY * Mathf.Rad2Deg;
                float squeeze = c.Squeezed ? 4f / 3 : 1;
                float n = _camera.nearClipPlane;
                float h = n * Mathf.Tan(c.FovY / 2) / squeeze, w = h * _camera.aspect;
                float dx = -c.Shift.x * w, dy = -(c.Shift.y * squeeze + (c.Squeezed ? c.OffsetY : 0)) * h;
                _camera.projectionMatrix = Matrix4x4.Frustum(-w + dx, w + dx, -h + dy, h + dy, n, _camera.farClipPlane);
                _layers.Tick(s, _camera.farClipPlane, c);
            }
            if (_decoded != view.Decoded)
            {
                _decoded = view.Decoded;
                ClassicMaterials.SetLook(s.Look);
                if (s.Look.Valid && _camera != null) _camera.backgroundColor = new Color(s.Look.Background.x, s.Look.Background.y, s.Look.Background.z).gamma;
                _previousObjects.Clear();
                if (view.Previous is { } prev && prev.World.Level == s.World.Level)
                    foreach (var obj in prev.Objects) _previousObjects.TryAdd(obj.Id, obj);
            }
            if (!s.Menus.EscMenu || _globalTime < 0) _globalTime = ClassicMaterials.SetTime(view.Previous, s, view.Alpha);
            UpdateObjects(view, s);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            UpdateActors(view);
            NoteReveal(view, s);
            // what placing and posing the characters costs, for the checks (--selftest-pose): an average over a second or so
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            PoseMs = PoseMs <= 0 ? ms : PoseMs + (ms - PoseMs) * .03;
        }

        private void UpdateMap(Snapshot s, GameStateView view)
        {
            var level = s.World.Level;
            if (!MapPrefetch.IsMapLevel(level)) return;
            _layers.Load(_library!, transform, level, _cancel.Token);
            if (_loadingMap?.IsCompleted == true)
            {
                var model = Result(_loadingMap);
                if (level == _loadingLevel && model != null)
                {
                    // Keep the instance until the characters are ready: dropping it would load it again.
                    if (MayReveal(view, level)) { ShowMap(level, model); _loadingMap = null; }
                }
                else
                {
                    if (model != null) { Destroy(model.Root); _library!.Unload("map", _loadingLevel); }
                    _loadingMap = null;
                }
            }
            if (MapLevel == level) return;
            if (level == _parkedLevel)
            {
                if (!MayReveal(view, level)) return;
                var parked = _parked;
                _parked = null;
                ShowMap(level, parked);
                DropStale(level);
                return;
            }
            var task = _library!.Load("map", level, quiet: true);
            if (_loadingMap == null && task?.IsCompleted == true && Result(task) is { } asset)
            {
                _loadingLevel = level;
                _loadingMap = asset.Instantiate(transform, _cancel.Token);
            }
            else if ((_library.Failed("map", level) || task?.IsCompleted == true && Result(task) == null) && _layers.Ready(level))
            {
                if (!MayReveal(view, level)) return;
                ShowMap(level, null);
                DropStale(level);
            }
        }

        /// <summary>A room that revealed without the instance in flight (parked, or layers only) drops that instance.</summary>
        private void DropStale(string level)
        {
            if (_loadingMap == null) return;
            if (_loadingMap.IsCompleted)
            {
                var model = Result(_loadingMap);
                if (model != null) { Destroy(model.Root); if (_loadingLevel != level) _library!.Unload("map", _loadingLevel); }
            }
            else _loadingMap.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } late) UnityEngine.Object.Destroy(late.Root); }, TaskScheduler.FromCurrentSynchronizationContext());
            _loadingMap = null;
        }
        private static T? Result<T>(Task<T?> task) where T : class => task.IsCompletedSuccessfully ? task.Result : null;
        private void ShowMap(string level, ClassicLibrary.Instance? model)
        {
            // the map kept before is dropped with its import (meshes, textures, materials)
            if (_parked != null)
            {
                Destroy(_parked.Root);
                if (_parkedLevel != level && _parkedLevel != MapLevel) _library!.Unload("map", _parkedLevel);
            }
            _parked = _map; _parkedLevel = MapLevel;
            _parked?.Root.SetActive(false);
            _map = model; MapLevel = level;
            if (model != null)
            {
                model.Root.transform.localScale = Vector3.one * ClassicLibrary.MapScale;
                model.Root.SetActive(true);
            }
            _layers.Show(level);
            IndexObjects();
            Debug.Log($"ffx: map {level} shown{(model == null ? " (2D layers only)" : "")} (characters held {RevealHoldMs:F0} ms)");
        }

        /// <summary>
        /// True when every character the game is drawing in <paramref name="view"/> already has an instance (or the
        /// model failed), so revealing now is no slower than revealing the moment the map is ready. A model still
        /// coming holds the previous picture (and the loading screen, once its delay has passed). <c>--no-hold</c>
        /// never holds. After <see cref="HoldLimit"/> the room shows anyway, and the miss is logged.
        /// </summary>
        private bool MayReveal(GameStateView view, string level)
        {
            if (_noHold || IncomingReady(view))
            {
                RevealHoldMs = _wantShow < 0 ? 0 : (Time.realtimeSinceStartupAsDouble - _wantShow) * 1000;
                _wantShow = -1;
                _holdLogged = false;
                return true;
            }
            if (_wantShow < 0) _wantShow = Time.realtimeSinceStartupAsDouble;
            double held = Time.realtimeSinceStartupAsDouble - _wantShow;
            if (held > HoldLimit)
            {
                RevealHoldMs = held * 1000;
                Debug.LogWarning($"ffx: map {level} shown after {HoldLimit:F0}s with characters still coming");
                _wantShow = -1;
                return true;
            }
            if (!_holdLogged)
            {
                _holdLogged = true;
                Debug.Log($"ffx: holding {level} until the characters the game placed are ready to draw");
            }
            return false;
        }

        /// <summary>
        /// The reveal rule, without a scene: nothing still coming, and every placed model is ready or failed.
        /// <paramref name="noHold"/> is the old behaviour.
        /// </summary>
        internal static bool RevealNow(int placed, int ready, int failed, int coming, bool noHold) =>
            noHold || coming == 0 && ready + failed >= placed;

        /// <summary>Models the incoming snapshot draws that do not yet have an instance, and how many do.</summary>
        private (int Placed, int Ready, int Failed, int Coming) Incoming(GameStateView view)
        {
            var need = new Dictionary<string, int>();
            int placed = 0, failed = 0;
            foreach (var f in view.Actors())
            {
                if (!f.Shown || f.Actor.Model.Length == 0) continue;
                placed++;
                if (_library != null && _library.Failed("chr", f.Actor.Model)) { failed++; continue; }
                need.TryGetValue(f.Actor.Model, out int n);
                need[f.Actor.Model] = n + 1;
            }
            int ready = 0, coming = 0;
            foreach (var pair in need)
            {
                int have = Available(pair.Key);
                ready += Math.Min(have, pair.Value);
                int inflight = Inflight(pair.Key);
                int missing = pair.Value - have;
                if (missing > 0) coming += missing;
                else if (inflight > 0) { /* a spare instantiate, not a miss */ }
            }
            return (placed, ready, failed, coming);
        }

        private bool IncomingReady(GameStateView view)
        {
            var c = Incoming(view);
            return RevealNow(c.Placed, c.Ready, c.Failed, c.Coming, false);
        }

        private int Available(string model)
        {
            int n = 0;
            foreach (var p in _actorPool) if (p.Name == model && p.Node.Instance != null) n++;
            foreach (var p in _ready) if (p.Name == model && p.Node.Instance != null) n++;
            foreach (var a in _actors.Values) if (a.Model == model && a.Instance != null) n++;
            return n;
        }

        private int Inflight(string model) => _staging.TryGetValue(model, out var list) ? list.Count : 0;

        /// <summary>
        /// While the new room is not shown, instantiate the models the game is drawing there, hidden, one completion
        /// a frame so the old picture does not hitch. They sit in <see cref="_ready"/> until the reveal claims them.
        /// </summary>
        private void PrepareIncoming(GameStateView view)
        {
            if (_noHold || _library == null) return;
            DrainStaging();
            var need = new Dictionary<string, int>();
            foreach (var f in view.Actors())
            {
                if (!f.Shown || f.Actor.Model.Length == 0 || _library.Failed("chr", f.Actor.Model)) continue;
                need.TryGetValue(f.Actor.Model, out int n);
                need[f.Actor.Model] = n + 1;
            }
            int started = 0;
            foreach (var pair in need)
            {
                // One new instantiate a frame: a room of models must not hitch the picture still showing.
                if (started >= 1) break;
                int missing = pair.Value - Available(pair.Key) - Inflight(pair.Key);
                if (missing > 0) { StartStage(pair.Key); started++; }
            }
        }

        private void StartStage(string model)
        {
            var asset = _library!.Load("chr", model);
            if (asset is not { IsCompletedSuccessfully: true } || asset.Result == null) return;
            if (!_staging.TryGetValue(model, out var list)) _staging[model] = list = new();
            list.Add(asset.Result.Instantiate(transform, _cancel.Token));
        }

        private void DrainStaging()
        {
            var done = new List<string>();
            int parked = 0;
            foreach (var pair in _staging)
            {
                var list = pair.Value;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (!list[i].IsCompleted) continue;
                    if (parked >= 1) continue;
                    var inst = Result(list[i]);
                    list.RemoveAt(i);
                    if (inst != null) { ParkReady(pair.Key, inst); parked++; }
                }
                if (list.Count == 0) done.Add(pair.Key);
            }
            foreach (var name in done) _staging.Remove(name);
        }

        private void ParkReady(string model, ClassicLibrary.Instance inst)
        {
            var root = new GameObject("Actor " + model);
            root.transform.SetParent(transform, false);
            root.SetActive(false);
            inst.Root.transform.SetParent(root.transform, false);
            inst.Root.transform.localRotation = Quaternion.Euler(0, 0, 180);
            inst.Root.SetActive(true);
            var node = new ActorNode(root, 0, model) { Instance = inst, Bones = new BoneDriver(inst) };
            _ready.Add((model, node));
        }

        private void NoteReveal(GameStateView view, Snapshot s)
        {
            if (MapLevel != s.World.Level || MapLevel == _revealLevel && _revealFrame == Time.frameCount) return;
            if (_revealLevel == MapLevel) return;
            _revealLevel = MapLevel;
            _revealFrame = Time.frameCount;
            int placed = 0, drawing = 0;
            foreach (var f in view.Actors())
            {
                if (!f.Shown || f.Actor.Model.Length == 0) continue;
                placed++;
                bool on = _actors.TryGetValue(f.Actor.Slot, out var n) && n.Instance != null && n.Root.activeInHierarchy;
                if (on) drawing++;
                else if (_library == null || !_library.Failed("chr", f.Actor.Model))
                {
                    if (PopIns.Count < 32)
                        PopIns.Add($"{MapLevel} {f.Actor.Model}#{f.Actor.Slot} not drawing on the room's first frame");
                }
            }
            Debug.Log($"ffx: room {MapLevel} first frame: {drawing}/{placed} placed character(s) drawing, hold {RevealHoldMs:F0} ms");
        }
        private void IndexObjects()
        {
            _objectNodes.Clear();
            _morphs.Clear();
            if (_map == null) return;
            var byId = new Dictionary<uint, SortedDictionary<long, List<ClassicLibrary.Part>>>();
            foreach (var part in _map.Parts)
            {
                if (part.Meta.ObjId is not long id || part.Meta.Instance is not long instance) continue;
                if (!byId.TryGetValue((uint)id, out var group)) byId.Add((uint)id, group = new());
                if (!group.TryGetValue(instance, out var list)) group.Add(instance, list = new());
                list.Add(part);
                if (part.Meta.AnimCt.GetValueOrDefault() <= 0) continue;
                int kind = 0;
                if (part.Meta.MimeCt == 1 && part.Mesh.blendShapeCount > 0) kind = 1;
                else foreach (var m in part.Renderer.sharedMaterials)
                {
                    if ((part.Meta.MimeCt == 3 || part.Meta.MimeCt == 4) && (m.IsKeywordEnabled("FFX_UV_MORPH") || m.IsKeywordEnabled("FFX_COLOUR_MORPH"))) { kind = 2; break; }
                    if ((part.Meta.DobjFlag.GetValueOrDefault() & 0x400) != 0 && m.IsKeywordEnabled("FFX_UV_SCROLL")) kind = 3;
                }
                if (kind != 0) _morphs.Add(part.Renderer, (kind, new Vector2(float.NaN, float.NaN)));
            }
            foreach (var pair in byId)
            {
                int k = 0;
                foreach (var meshes in pair.Value.Values) _objectNodes.Add((pair.Key, k++), meshes);
            }
        }
        private void UpdateObjects(GameStateView view, Snapshot s)
        {
            int placed = 0, unmatched = 0, moved = 0;
            if (_map != null)
                foreach (var obj in s.Objects)
                {
                    _previousObjects.TryGetValue(obj.Id, out var prev);
                    for (int k = 0; k < obj.Meshes.Count; k++)
                    {
                        if (!_objectNodes.TryGetValue((obj.Id, k), out var parts)) { unmatched++; continue; }
                        var m = obj.Meshes[k];
                        var pose = ObjectMatrix(m.World);
                        if (!view.Cut && prev != null && k < prev.Meshes.Count)
                        {
                            var old = ObjectMatrix(prev.Meshes[k].World);
                            if (Vector3.Distance(old.Position, pose.Position) < GameStateView.WarpDistance * 4)
                                pose = Pose.Interpolate(old, pose, view.Alpha);
                        }
                        foreach (var part in parts)
                        {
                            var r = part.Renderer;
                            r.enabled = m.Drawn;
                            if (pose.Solid)
                            {
                                var t = r.transform;
                                // Snapshot matrices are world transforms, including map scale.
                                SetLocal(t, new Pose(t.parent.worldToLocalMatrix * pose.Matrix));
                            }
                            if (_morphs.TryGetValue(r, out var morph))
                            {
                                var v = _noMorph || !obj.Dobj ? Vector2.zero : new Vector2(obj.Morph, obj.MorphV);
                                if (!_noMorph && !view.Cut && obj.Dobj && prev?.Dobj == true
                                    && Mathf.Abs(prev.Morph - v.x) < .5f && Mathf.Abs(prev.MorphV - v.y) < .5f)
                                    v = Vector2.Lerp(new Vector2(prev.Morph, prev.MorphV), v, view.Alpha);
                                if (v != Vector2.zero) moved++;
                                if (morph.Last == v) continue;
                                _morphs[r] = (morph.Kind, v);
                                if (morph.Kind == 1 && r is SkinnedMeshRenderer skin)
                                {
                                    int count = part.Mesh.blendShapeCount;
                                    // glTFast creates blend-shape frames at weight 1, not Unity's usual 100.
                                    skin.SetBlendShapeWeight(0, (count == 1 ? v.x : 1 - v.x) * part.Mesh.GetBlendShapeFrameWeight(0, 0));
                                    if (count > 1) skin.SetBlendShapeWeight(1, v.x * part.Mesh.GetBlendShapeFrameWeight(1, 0));
                                }
                                else
                                {
                                    r.GetPropertyBlock(_morphBlock);
                                    if (morph.Kind == 2) _morphBlock.SetFloat(MorphId, v.x);
                                    else _morphBlock.SetVector(UvOffsetId, new Vector4(v.x, v.y, 0, 0));
                                    r.SetPropertyBlock(_morphBlock);
                                }
                            }
                        }
                        placed++;
                    }
                }
            ObjectsPlaced = placed; ObjectsUnmatched = unmatched; Morphed = (_morphs.Count, moved);
        }

        // This layout is shared by the camera and map objects, but an object has no -Z camera convention.
        private static Pose ObjectMatrix(float[] m) => new(Gd.Space.Matrix(new Basis(new Vector3(m[3], m[7], m[11]),
            new Vector3(m[0], m[1], m[2]), new Vector3(m[4], m[5], m[6]))
            .ToMatrix(new Vector3(m[8], m[9], m[10]) * GameStateView.Scale)));
        private static Matrix4x4 RowMajor(float[] m) => Gd.Space.Matrix(new Matrix4x4(new Vector4(m[0],m[1],m[2],0),
            new Vector4(m[4],m[5],m[6],0), new Vector4(m[8],m[9],m[10],0), new Vector4(m[12],m[13],m[14],1)));
        public static Matrix4x4 SplitPose(Matrix4x4 parent, Matrix4x4 global) => parent.inverse * global;
        private static void SetLocal(Transform t, Pose p) { t.SetLocalPositionAndRotation(p.Position, p.Rotation); t.localScale = p.Scale; }
        private readonly struct Pose
        {
            public readonly Vector3 Position, Scale;
            public readonly Quaternion Rotation;
            public readonly bool Solid;
            public Matrix4x4 Matrix => Matrix4x4.TRS(Position, Rotation, Scale);
            public Pose(Matrix4x4 m)
            {
                Position = m.GetColumn(3);
                Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
                var det = Vector3.Dot(Vector3.Cross(x,y),z);
                Solid = Mathf.Abs(det) > 1e-10f;
                var sign = det < 0 ? -1f : 1f;
                Scale = new Vector3(x.magnitude,y.magnitude,z.magnitude) * sign;
                Rotation = Solid ? Quaternion.LookRotation(z * sign,y * sign) : Quaternion.identity;
            }
            private Pose(Vector3 pos, Vector3 scale, Quaternion rot) { Position=pos; Scale=scale; Rotation=rot; Solid=true; }
            public static Pose Interpolate(Pose a, Pose b, float t) => a.Solid && b.Solid ? new(Vector3.Lerp(a.Position,b.Position,t),
                Vector3.Lerp(a.Scale,b.Scale,t),Quaternion.Slerp(a.Rotation,b.Rotation,t)) : b;
        }

        private sealed class ActorNode
        {
            public GameObject Root;
            public ushort Id;
            public string Model;
            public bool Seen;
            public ClassicLibrary.Instance? Instance;
            public Task<ClassicLibrary.Instance?>? Loading;
            public BoneDriver? Bones;
            public ActorNode(GameObject root, ushort id, string model) { Root=root; Id=id; Model=model; }
        }
        private void UpdateActors(GameStateView view)
        {
            int models = 0, posed = 0, pending = 0, attaches = 0;
            // Hand models the new room does not use back first, so its party takes them instead of loading copies.
            RetireUnseen(view);
            foreach (var n in _actors.Values) n.Seen = false;
            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                if (!_actors.TryGetValue(a.Slot, out var n) || n.Id != a.Id || n.Model != a.Model)
                {
                    if (n != null) Pool(n);
                    n = Rent(a.Model, a.Id);
                    _actors[a.Slot] = n;
                }
                n.Seen = true;
                if (n.Instance == null && n.Loading?.IsCompleted == true && attaches < 3)
                {
                    n.Instance = Result(n.Loading);
                    if (n.Instance != null)
                    {
                        n.Instance.Root.transform.localRotation = Quaternion.Euler(0, 0, 180); // exporter FlipXY, not a handedness conversion
                        n.Bones = new BoneDriver(n.Instance);
                        n.Instance.Root.SetActive(true);
                        attaches++;
                    }
                }
                else if (n.Instance != null && !n.Instance.Root.activeSelf)
                    n.Instance.Root.SetActive(true);
                if (n.Instance == null && n.Loading == null && a.Model.Length != 0
                    && _library!.Load("chr", a.Model)?.IsCompletedSuccessfully == true)
                {
                    var asset = _library.Load("chr", a.Model)!.Result;
                    if (asset != null) n.Loading = asset.Instantiate(n.Root.transform, _cancel.Token);
                }
                if (n.Instance == null && a.Model.Length != 0 && !_library!.Failed("chr", a.Model) && f.Shown) pending++;
                n.Root.SetActive(f.Shown && n.Instance != null && !HideCharacters);
                if (!f.Shown || n.Instance == null) continue;
                n.Root.transform.SetPositionAndRotation(f.Root.Origin, f.Root.Rotation);
                // the size the game gives the character in its root matrix (an aeon's: Valefor's is 4)
                var size = RootScale(a.World);
                if (f.Previous != null) size = Vector3.Lerp(RootScale(f.Previous.World), size, f.Alpha);
                n.Root.transform.localScale = size;
                models++;
                posed += n.Bones!.Tick(a, f.Previous, view.Decoded, view.Cut ? 1 : view.Alpha);
            }
            Posed = (models, posed); ModelsPending = pending;
        }

        /// <summary>Actors the snapshot no longer has go back to the pool before the new room rents.</summary>
        private void RetireUnseen(GameStateView view)
        {
            _liveSlots.Clear();
            foreach (var f in view.Actors()) _liveSlots.Add(f.Actor.Slot);
            _missing.Clear();
            foreach (var pair in _actors)
                if (!_liveSlots.Contains(pair.Key)) _missing.Add(pair.Key);
            foreach (var slot in _missing) { Pool(_actors[slot]); _actors.Remove(slot); }
        }
        /// <summary>
        /// The size a character's root matrix carries on top of the game's model scale (its rotation x 0.001): each
        /// row's length x 1000, one a local axis. Most characters' is 1; the game draws an aeon larger this way
        /// (Valefor: 4). <see cref="GameStateView.FieldTransform"/> normalises the axes, so the placement applies
        /// it. One for an axis without a length (a parked object's matrix is all zero, and it is not drawn).
        /// </summary>
        public static Vector3 RootScale(float[] world)
        {
            static float Axis(float[] m, int r)
            {
                float x = m[4 * r], y = m[4 * r + 1], z = m[4 * r + 2];
                float length = Mathf.Sqrt(x * x + y * y + z * z) * 1000f;
                return length > 1e-3f && !float.IsNaN(length) && !float.IsInfinity(length) ? length : 1f;
            }
            return new Vector3(Axis(world, 0), Axis(world, 1), Axis(world, 2));
        }
        /// <summary>The time a frame's character placement and posing takes, in milliseconds (a running average).</summary>
        public double PoseMs { get; private set; }
        public Transform? ActorRoot(ushort slot) => _actors.TryGetValue(slot, out var n) ? n.Root.transform : null;
        /// <summary>
        /// For the checks (<c>--selftest-pose</c>): how the model of the character in <paramref name="a"/>'s slot
        /// takes its bones from the snapshot. False when no model is attached.
        /// </summary>
        internal bool DescribePose(Actor a, System.Text.StringBuilder into)
        {
            if (!_actors.TryGetValue(a.Slot, out var n) || n.Instance == null || n.Bones == null)
            {
                into.Append(a.Model.Length == 0 ? "no model name" : _library != null && _library.Failed("chr", a.Model) ? "model failed to load"
                    : n == null ? "no node" : n.Loading != null ? "model instantiating" : "model loading");
                return false;
            }
            var t = n.Root.transform;
            into.Append($"root {(n.Root.activeSelf ? "on" : "off")} at {t.position:F1} scale {t.lossyScale.x:F3}, ");
            n.Bones.Describe(a, into);
            return true;
        }
        private void Pool(ActorNode n)
        {
            if (n.Instance == null) { Destroy(n.Root); return; }
            n.Root.SetActive(false); n.Bones!.Invalidate();
            _actorPool.Add((n.Model,n));
            if (_actorPool.Count > 16) { _actorPool[0].Node.Instance?.DisposeCloth(); Destroy(_actorPool[0].Node.Root); _actorPool.RemoveAt(0); }
        }
        private ActorNode Rent(string model, ushort id)
        {
            for (int i = _ready.Count - 1; i >= 0; i--)
                if (_ready[i].Name == model)
                {
                    var n = _ready[i].Node; _ready.RemoveAt(i); n.Id = id; return n;
                }
            for (int i = _actorPool.Count - 1; i >= 0; i--)
                if (_actorPool[i].Name == model)
                {
                    var n = _actorPool[i].Node; _actorPool.RemoveAt(i); n.Id = id; return n;
                }
            var root = new GameObject("Actor " + model);
            root.transform.SetParent(transform, false);
            return new ActorNode(root,id,model);
        }
        private sealed class BoneDriver
        {
            private readonly (Transform Target, int Parent, int Element, Matrix4x4 RestMatrix)[] _bones;
            private readonly (Transform Target, int Model, Matrix4x4 ParentInv)[] _rigid;
            private readonly Matrix4x4[] _globals;
            private readonly Pose[] _present, _past;
            private long _decoded = -1;
            public BoneDriver(ClassicLibrary.Instance instance)
            {
                var root = instance.Root.transform;
                var bones = new List<(Transform,int,int,Matrix4x4)>();
                var map = new Dictionary<Transform,int>();
                int Add(Transform t)
                {
                    if (t == root || t == null) return -1;
                    if (map.TryGetValue(t,out int i)) return i;
                    int parent = Add(t.parent);
                    const string prefix = "SkeletonNode_";
                    int element = t.name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(t.name.AsSpan(prefix.Length),out var e) ? e : -1;
                    i = bones.Count; map.Add(t,i);
                    bones.Add((t,parent,element,Matrix4x4.TRS(t.localPosition,t.localRotation,t.localScale)));
                    return i;
                }
                foreach (var p in instance.Parts)
                    if (p.Renderer is SkinnedMeshRenderer skin)
                        foreach (var t in skin.bones) Add(t);
                _bones = bones.ToArray();
                _globals = new Matrix4x4[_bones.Length]; _present = new Pose[_bones.Length]; _past = new Pose[_bones.Length];
                var rigid = new List<(Transform,int,Matrix4x4)>();
                if (_bones.Length == 0)
                    foreach (var p in instance.Parts)
                    {
                        var t = p.Renderer.transform;
                        int id = p.Meta.ModelId is long x && x < int.MaxValue ? (int)x : rigid.Count;
                        rigid.Add((t,id,t.parent.worldToLocalMatrix * root.localToWorldMatrix));
                    }
                _rigid = rigid.ToArray();
            }
            public void Invalidate() => _decoded = -1;
            /// <summary>The driven bones by what the snapshot holds for them (the checks; allocates).</summary>
            public void Describe(Actor a, System.Text.StringBuilder sb)
            {
                int posed = 0, none = 0;
                List<int> identity = new(), zero = new(), outside = new();
                foreach (var (_, _, element, _) in _bones)
                {
                    if (element < 0) { none++; continue; }
                    if (element >= a.Bones.Count) { outside.Add(element); continue; }
                    var global = RowMajor(a.Bones[element].Matrix);
                    if (global == Matrix4x4.identity) identity.Add(element);
                    else if (!new Pose(global).Solid) zero.Add(element);
                    else posed++;
                }
                sb.Append($"driven {_bones.Length} of {a.Bones.Count} element(s): {posed} posed, {none} without an element");
                void List(string name, List<int> list)
                {
                    if (list.Count == 0) return;
                    sb.Append($", {list.Count} {name} [");
                    for (int i = 0; i < list.Count && i < 40; i++) sb.Append(i == 0 ? "" : " ").Append(list[i]);
                    sb.Append(list.Count > 40 ? " ...]" : "]");
                }
                List("identity", identity); List("zero", zero); List("out of range", outside);
                if (_rigid.Length != 0) sb.Append($"; {_rigid.Length} rigid part(s)");
            }
            private void Locals(Actor a, Pose[] into)
            {
                for (int i = 0; i < _bones.Length; i++)
                {
                    var (_, parent, element, rest) = _bones[i];
                    var p = parent < 0 ? Matrix4x4.identity : _globals[parent];
                    into[i] = default;
                    if (element >= 0 && element < a.Bones.Count)
                    {
                        var global = RowMajor(a.Bones[element].Matrix);
                        if (global != Matrix4x4.identity)
                        {
                            var local = new Pose(SplitPose(p,global));
                            if (local.Solid) { into[i] = local; _globals[i] = p * local.Matrix; continue; }
                        }
                    }
                    _globals[i] = p * rest;
                }
            }
            public int Tick(Actor a, Actor? prev, long decoded, float alpha)
            {
                bool blend = prev != null && prev.Bones.Count == a.Bones.Count;
                if (_decoded != decoded)
                {
                    _decoded = decoded;
                    Locals(a,_present);
                    if (blend) Locals(prev!,_past);
                }
                int posed = 0;
                for (int i = 0; i < _bones.Length; i++)
                {
                    if (!_present[i].Solid) continue;
                    SetLocal(_bones[i].Target,blend ? Pose.Interpolate(_past[i],_present[i],alpha) : _present[i]);
                    posed++;
                }
                foreach (var (t,id,inv) in _rigid)
                {
                    if (id >= a.Models.Count || a.Models[id].Skinned) continue;
                    int i = a.Models[id].Base;
                    if (i >= a.Bones.Count) continue;
                    var m = new Pose(inv * RowMajor(a.Bones[i].Matrix));
                    if (blend) m = Pose.Interpolate(new Pose(inv * RowMajor(prev!.Bones[i].Matrix)),m,alpha);
                    if (m.Solid) SetLocal(t,m);
                    // the game hides a part with a zero matrix: gd-ffx's Solid, a tiny scale at its place
                    else { t.localPosition = m.Position; t.localScale = Vector3.one * 1e-4f; }
                    posed++;
                }
                return posed;
            }
        }
        private void OnDestroy()
        {
            foreach (var actor in _actors.Values) actor.Instance?.DisposeCloth();
            foreach (var actor in _actorPool) actor.Node.Instance?.DisposeCloth();
            _cancel.Cancel(); _library?.Dispose(); _cancel.Dispose();
            if (Instance == this) Instance = null;
        }
        // Phase C: plug remastered materials, rebuilt rooms and overrides in at ShowMap / actor attachment.
        internal ClassicLibrary.Instance? ActorModel(ushort slot) => _actors.TryGetValue(slot, out var node) ? node.Instance : null;
        internal TextureFetcher? TextureRequests => _library?.TextureRequests;
    }
}
