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
        // lane B19: the shown 3D map's texture animations (null: it has none), and both kinds for the checks
        private TextureAnimations? _mapAnimations;
        internal TextureAnimations? MapAnimations => _mapAnimations;
        internal TextureAnimations? LayerAnimations => _layers.Animations;
        private readonly MapPrefetch _prefetch = new();
        private readonly Dictionary<(uint, int), List<ClassicLibrary.Part>> _objectNodes = new();
        private readonly Dictionary<uint, SceneObject> _previousObjects = new();
        private static readonly int MorphId = Shader.PropertyToID("_Morph"), UvOffsetId = Shader.PropertyToID("_UvOffset");
        private readonly MaterialPropertyBlock _morphBlock = new();
        private readonly Dictionary<Renderer, (int Kind, Vector2 Last)> _morphs = new();
        private readonly Dictionary<ushort, ActorNode> _actors = new();
        private readonly List<ushort> _missing = new();
        private readonly List<(string Name, ActorNode Node)> _actorPool = new();
        private long _decoded = -1;
        private float _globalTime = -1;
        private BesaidTest? _test;
        private readonly bool _noMorph = GameSettings.Flag("no-morph");
        public string MapLevel { get; private set; } = "";
        /// <summary>The classic library (B8's loading showcase reads what it already holds).</summary>
        internal ClassicLibrary? Library => _library;
        public (int Models, int PosedBones) Posed { get; private set; }
        public (int Meshes, int Moved) Morphed { get; private set; }
        public int ObjectsPlaced { get; private set; }
        public int ObjectsUnmatched { get; private set; }
        public int ModelsPending { get; private set; }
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
            UpdateMap(s);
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
            // lane B19: the layers' and the map's texture animations take the frames the game shows
            // (the update drawn; held under the menu exactly as the materials' time above is)
            bool animationsHeld = s.Menus.EscMenu;
            _layers.Animate(host.Game, view.Decoded, s.Update, animationsHeld);
            _mapAnimations?.Tick(host.Game, view.Decoded, s.Update, animationsHeld, _library.TextureRequests);
            UpdateObjects(view, s);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            BeforeActors?.Invoke(this, view);
            UpdateActors(view);
            AfterActors?.Invoke(this, view);
            // what placing and posing the characters costs, for the checks (--selftest-pose): an average over a second or so
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            PoseMs = PoseMs <= 0 ? ms : PoseMs + (ms - PoseMs) * .03;
        }

        private void UpdateMap(Snapshot s)
        {
            var level = s.World.Level;
            if (!MapPrefetch.IsMapLevel(level)) return;
            _layers.Load(_library!, transform, level, _cancel.Token);
            if (_loadingMap?.IsCompleted == true)
            {
                var model = Result(_loadingMap);
                if (level == _loadingLevel && model != null) ShowMap(level, model);
                else if (model != null) { Destroy(model.Root); _library!.Unload("map", _loadingLevel); }
                _loadingMap = null;
            }
            if (MapLevel == level) return;
            if (level == _parkedLevel)
            {
                var parked = _parked;
                _parked = null;
                ShowMap(level, parked);
                return;
            }
            var task = _library!.Load("map", level, quiet: true);
            if (_loadingMap == null && task?.IsCompleted == true && Result(task) is { } asset)
            {
                _loadingLevel = level;
                _loadingMap = asset.Instantiate(transform, _cancel.Token);
            }
            else if ((_library.Failed("map", level) || task?.IsCompleted == true && Result(task) == null) && _layers.Ready(level))
                ShowMap(level, null);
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
            // lane B19: the map left gets its own textures back; the one shown plays its animations
            _mapAnimations?.Dispose();
            _mapAnimations = model != null ? TextureAnimations.Load(_library!, "map", level) : null;
            _layers.Show(level);
            IndexObjects();
            Debug.Log($"ffx: map {level} shown{(model == null ? " (2D layers only)" : "")}");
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
            public Pose(Vector3 pos, Vector3 scale, Quaternion rot) { Position=pos; Scale=scale; Rotation=rot; Solid=true; }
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
            public BodyOverride? Override;
            public ActorNode(GameObject root, ushort id, string model) { Root=root; Id=id; Model=model; }
        }
        private void UpdateActors(GameStateView view)
        {
            int models = 0, posed = 0, pending = 0, attaches = 0;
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
                if (n.Instance == null && n.Loading == null && a.Model.Length != 0
                    && _library!.Load("chr", a.Model)?.IsCompletedSuccessfully == true)
                {
                    var asset = _library.Load("chr", a.Model)!.Result;
                    if (asset != null) n.Loading = asset.Instantiate(n.Root.transform, _cancel.Token);
                }
                if (n.Instance == null && a.Model.Length != 0 && !_library!.Failed("chr", a.Model) && f.Shown) pending++;
                // lane R5: a body someone else poses (a ragdoll) may stay drawn while the game hides it, at its own place
                var over = n.Override;
                bool shown = f.Shown || over is { KeepShown: true };
                n.Root.SetActive(shown && n.Instance != null && !HideCharacters);
                if (!shown || n.Instance == null) continue;
                if (over is { OwnsRoot: true }) n.Root.transform.SetPositionAndRotation(over.RootPosition, over.RootRotation);
                else n.Root.transform.SetPositionAndRotation(f.Root.Origin, f.Root.Rotation);
                // the size the game gives the character in its root matrix (an aeon's: Valefor's is 4)
                var size = RootScale(a.World);
                if (f.Previous != null) size = Vector3.Lerp(RootScale(f.Previous.World), size, f.Alpha);
                n.Root.transform.localScale = size;
                models++;
                posed += n.Bones!.Tick(a, f.Previous, view.Decoded, view.Cut ? 1 : view.Alpha, over);
            }
            _missing.Clear();
            foreach (var pair in _actors) if (!pair.Value.Seen) _missing.Add(pair.Key);
            foreach (var slot in _missing) { Pool(_actors[slot]); _actors.Remove(slot); }
            // lane B19: a room whose 2D layers are not shown yet, or whose animations' frame textures are still
            // read, is not complete either (a held picture taken before shows the room without its layers, or the
            // materials' own textures, by load timing)
            if (_layers.Pending(MapLevel) || _mapAnimations?.Loading == true || _layers.Animations?.Loading == true) pending++;
            Posed = (models, posed); ModelsPending = pending;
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

        // ---- lane R5 (ragdolls): a body posed by someone other than the game ----

        /// <summary>
        /// A character's body in someone else's hands (lane R5's ragdolls). The game's pose is still decoded every
        /// update; what is drawn is the owner's pose, blended with the game's by <see cref="Weight"/>. A character
        /// without one costs a null check a frame.
        /// </summary>
        internal sealed class BodyOverride
        {
            /// <summary>The owner sets the bones' transforms itself (after the characters are posed): the game's pose is not written.</summary>
            public bool Direct;
            /// <summary>
            /// Without <see cref="Direct"/>: each bone is the game's pose blended towards <see cref="Position"/>,
            /// <see cref="Rotation"/> and <see cref="Scale"/> (its parent's space, one entry per driven bone) by this
            /// much. 0: the game's pose; 1: the owner's.
            /// </summary>
            public float Weight;
            /// <summary>The body is placed at <see cref="RootPosition"/> and <see cref="RootRotation"/>, not at the game's place.</summary>
            public bool OwnsRoot;
            /// <summary>The body stays drawn while the game hides the character.</summary>
            public bool KeepShown;
            public Vector3 RootPosition;
            public Quaternion RootRotation = Quaternion.identity;
            /// <summary>Where what is drawn on the character goes (a target marker, a damage number): the body's place on the ground.</summary>
            public Vector3 Anchor;
            public Vector3[] Position = Array.Empty<Vector3>(), Scale = Array.Empty<Vector3>();
            public Quaternion[] Rotation = Array.Empty<Quaternion>();
        }

        /// <summary>Called each frame a world is drawn, before and after the characters are placed and posed (lane R5).</summary>
        internal static Action<StateView3D, GameStateView>? BeforeActors, AfterActors;

        /// <summary>The body override of the character in <paramref name="slot"/> (null: the game poses it).</summary>
        internal BodyOverride? OverrideOf(ushort slot) => _actors.TryGetValue(slot, out var n) ? n.Override : null;

        /// <summary>
        /// Hands the character in <paramref name="slot"/> to <paramref name="over"/>, or back to the game (null: the
        /// bones the game does not pose go back to rest). False when no model is attached there. Called from
        /// <see cref="BeforeActors"/>, the change shows in the same frame.
        /// </summary>
        internal bool SetOverride(ushort slot, BodyOverride? over)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null) return false;
            if (over == null && n.Override != null) n.Bones.Rest();
            n.Override = over;
            return true;
        }

        /// <summary>
        /// The driven bones of the character in <paramref name="slot"/>, in the order a <see cref="BodyOverride"/>'s
        /// arrays take: each bone, its parent's index (-1 none; a parent comes before its children) and its element
        /// in the snapshot (-1 none), and its rest matrix in its parent's space. False when no model is attached there.
        /// </summary>
        internal bool Skeleton(ushort slot, List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests)
        {
            bones.Clear(); parents.Clear(); elements.Clear(); rests.Clear();
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null) return false;
            n.Bones.List(bones, parents, elements, rests);
            return true;
        }

        /// <summary>
        /// The game's pose of the character in <paramref name="slot"/> at the newest update, bone by bone in its
        /// parent's space, in <see cref="Skeleton"/>'s order. False when no model is attached there.
        /// </summary>
        internal bool GamePose(ushort slot, Vector3[] position, Quaternion[] rotation, Vector3[] scale)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null) return false;
            n.Bones.Present(position, rotation, scale);
            return true;
        }

        /// <summary>Where the game has the character: its root's place, rotation and size, as a model is placed without an override.</summary>
        internal static Matrix4x4 GameRoot(Actor a)
        {
            var root = GameStateView.FieldTransform(a.World);
            return Matrix4x4.TRS(root.Origin, root.Rotation, RootScale(a.World));
        }

        /// <summary>Where the game has element <paramref name="element"/> of a character (what a weapon is bound to), in the world.</summary>
        internal static Matrix4x4 GameBone(Actor a, int element) =>
            GameRoot(a) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180)) * RowMajor(a.Bones[element].Matrix);

        /// <summary>
        /// Lane R5: the part of the model in <paramref name="a"/>'s slot nearest its root that the game poses this update
        /// (<see cref="BoneDriver.Tick"/>): with a skeleton, the bone highest in it whose element <paramref name="a"/> has a
        /// solid matrix for; without one, the first rigid part. Null: none.
        /// </summary>
        internal Transform? PosedPart(Actor a)
        {
            if (!_actors.TryGetValue(a.Slot, out var n) || n.Instance == null || n.Bones == null) return null;
            return n.Bones.PosedPart(a, n.Root.transform);
        }

        /// <summary>
        /// Lane R5: where the game has element <paramref name="element"/> of a character in the world, as a place and a
        /// turn taken apart as the drawing takes a bone's matrix apart, between <paramref name="previous"/> (null: none)
        /// and <paramref name="a"/> by <paramref name="alpha"/>, as the characters are drawn. False when the element is
        /// not posed (outside the skeleton, or a matrix without size).
        /// </summary>
        internal static bool GameBonePose(Actor a, Actor? previous, float alpha, int element, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (element < 0 || element >= a.Bones.Count) return false;
            var now = new Pose(GameBone(a, element));
            if (!now.Solid) return false;
            if (previous != null && element < previous.Bones.Count)
            {
                var before = new Pose(GameBone(previous, element));
                if (before.Solid) now = Pose.Interpolate(before, now, alpha);
            }
            position = now.Position; rotation = now.Rotation;
            return true;
        }

        /// <summary>Where a character is drawn: its body's place while someone else poses it, else the game's position.</summary>
        internal static Vector3 BodyPoint(Actor a) =>
            Instance is { } world && world._actors.TryGetValue(a.Slot, out var n) && n.Override is { OwnsRoot: true } over
                ? over.Anchor : GameStateView.FieldPoint(a.Position);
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
            if (n.Override != null) { n.Override = null; n.Bones!.Rest(); }
            n.Root.SetActive(false); n.Bones!.Invalidate();
            _actorPool.Add((n.Model,n));
            if (_actorPool.Count > 16) { _actorPool[0].Node.Instance?.DisposeCloth(); Destroy(_actorPool[0].Node.Root); _actorPool.RemoveAt(0); }
        }
        private ActorNode Rent(string model, ushort id)
        {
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
            /// <summary>
            /// Lane R5: the part nearest <paramref name="root"/> that <see cref="Tick"/> poses for <paramref name="a"/> (null:
            /// none), by Tick's own tests: a bone whose local pose the last decode found solid (<see cref="Locals"/>), or a
            /// rigid part whose matrix is solid (a zero matrix hides it).
            /// </summary>
            public Transform? PosedPart(Actor a, Transform root)
            {
                Transform? best = null; int least = int.MaxValue;
                if (_bones.Length != 0)
                {
                    if (_decoded < 0) return null;
                    for (int i = 0; i < _bones.Length; i++)
                    {
                        if (!_present[i].Solid) continue;
                        int depth = 0;
                        for (var t = _bones[i].Target; t != null && t != root; t = t.parent) depth++;
                        if (depth < least) { least = depth; best = _bones[i].Target; }
                    }
                    return best;
                }
                foreach (var (t, id, inv) in _rigid)
                {
                    if (id >= a.Models.Count || a.Models[id].Skinned) continue;
                    int i = a.Models[id].Base;
                    if (i < a.Bones.Count && new Pose(inv * RowMajor(a.Bones[i].Matrix)).Solid) return t;
                }
                return null;
            }
            /// <summary>
            /// The bones the game does not pose back at the model's rest pose (after an override; the next
            /// <see cref="Tick"/> poses the others). Call it before the characters are posed, or the frame shows them.
            /// </summary>
            public void Rest()
            {
                for (int i = 0; i < _bones.Length; i++)
                    if (!_present[i].Solid || _decoded < 0) SetLocal(_bones[i].Target, new Pose(_bones[i].RestMatrix));
            }
            /// <summary>The game's pose of the newest update, bone by bone in its parent's space (rest where the game has none).</summary>
            public void Present(Vector3[] position, Quaternion[] rotation, Vector3[] scale)
            {
                for (int i = 0; i < _bones.Length && i < position.Length; i++)
                {
                    var p = _present[i].Solid ? _present[i] : new Pose(_bones[i].RestMatrix);
                    position[i] = p.Position; rotation[i] = p.Rotation; scale[i] = p.Scale;
                }
            }
            public void List(List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests)
            {
                foreach (var (target, parent, element, rest) in _bones) { bones.Add(target); parents.Add(parent); elements.Add(element); rests.Add(rest); }
            }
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
            public int Tick(Actor a, Actor? prev, long decoded, float alpha, BodyOverride? over = null)
            {
                bool blend = prev != null && prev.Bones.Count == a.Bones.Count;
                if (_decoded != decoded)
                {
                    _decoded = decoded;
                    Locals(a,_present);
                    if (blend) Locals(prev!,_past);
                }
                int posed = 0;
                // lane R5: a direct override keeps the bones (its owner sets them); another is mixed in by its weight
                if (over is { Direct: true }) return 0;
                bool mix = over != null && over.Weight > 0f && over.Position.Length == _bones.Length;
                for (int i = 0; i < _bones.Length; i++)
                {
                    if (!_present[i].Solid)
                    {
                        if (mix) SetLocal(_bones[i].Target, Pose.Interpolate(new Pose(_bones[i].RestMatrix), new Pose(over!.Position[i], over.Scale[i], over.Rotation[i]), over.Weight));
                        continue;
                    }
                    var pose = blend ? Pose.Interpolate(_past[i],_present[i],alpha) : _present[i];
                    if (mix) pose = Pose.Interpolate(pose, new Pose(over!.Position[i], over.Scale[i], over.Rotation[i]), over.Weight);
                    SetLocal(_bones[i].Target,pose);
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
            _mapAnimations?.Dispose(); _layers.Dispose(); // lane B19: the frames' textures
            _cancel.Cancel(); _library?.Dispose(); _cancel.Dispose();
            if (Instance == this) Instance = null;
        }
        // Phase C: plug remastered materials, rebuilt rooms and overrides in at ShowMap / actor attachment.
        internal ClassicLibrary.Instance? ActorModel(ushort slot) => _actors.TryGetValue(slot, out var node) ? node.Instance : null;
        internal TextureFetcher? TextureRequests => _library?.TextureRequests;
    }
}
