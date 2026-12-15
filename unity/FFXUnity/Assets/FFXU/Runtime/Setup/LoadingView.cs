#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// "Preparing the next area": a dark screen with the files being imported (normal size) and those done this wait
    /// (smaller, grey, newest first), and a showcase of a model the library already holds turning slowly. It appears
    /// only once a wait passes <see cref="Delay"/> (a quick room change never flashes), fades in and out, and is
    /// FFXU's own screen: the Classic look does not change it, and automated pictures never show it.
    ///
    /// The showcase is drawn as the battle portraits are: the model's renderers with their own materials under a
    /// studio camera's matrices, into a texture, with a soft key light and no room fog. Its instance sits on a layer
    /// the world's camera skips. It is redrawn at most <see cref="ShowcaseFps"/> times a second, with no allocation.
    /// </summary>
    internal sealed class LoadingView
    {
        internal const double Delay = 0.5, Fade = 0.25, ListEvery = 0.2, ListAtLeast = 0.6, TurnSeconds = 24;
        /// <summary><c>--no-showcase</c>: the list alone (the load-time check's baseline).</summary>
        private static readonly bool NoShowcase = GameSettings.Flag("no-showcase");
        /// <summary>
        /// The rows that fit the list's box (ffxu-setup.uss): its 504 units (70% of the panel's 720, which Expand keeps
        /// at any aspect from 16:9 wider; narrower screens are taller) hold the title (42), 8 rows (8 x 24), the
        /// "more" line (18), the gap (10), 12 done rows (12 x 17) and theirs (18): 484. The check fails on overflow.
        /// </summary>
        internal const int LoadingRoom = 8, LoadedRoom = 12;
        /// <summary>Lane B280: the largest panel scale the list's box holds its rows at (484 of 504 units at 1; the
        /// Interface scale's top, 1.3, would need 629). The screen's text follows the setting up to it.</summary>
        internal const float MaxPanelScale = 1f;
        private const int ShowcaseLayer = 31;
        private const float ShowcaseFps = 30, Fov = 24, Tilt = 22;

        private readonly VisualElement _screen, _art, _list, _loading, _loaded;
        private readonly Label _title, _name, _moreLoading, _moreLoaded;
        private readonly List<Label> _loadingRows = new(), _loadedRows = new();
        private double _since = -1, _nextList, _listedAt, _nextFrame, _shownAt, _stagedAt;
        // this wait's rows from the native ring and the library's own log
        private readonly LoadingWait _wait = new();
        private static readonly IReadOnlyList<RecentImport> NoRows = Array.Empty<RecentImport>();
        private ulong _asked = ulong.MaxValue, _finished = ulong.MaxValue;
        private long _logVersion = -1;
        private float _alpha;
        private bool _waiting;
        /// <summary>The screen is (at least partly) up.</summary>
        internal bool Visible => _alpha > 0;
        /// <summary>Current opacity (0..1), for diagnostics and self-checks.</summary>
        internal float Alpha => _alpha;
        /// <summary>Whether the last Tick saw waiting == true, for diagnostics and self-checks.</summary>
        internal bool Waiting => _waiting;
        /// <summary>The screen is fully up (for the check's pictures).</summary>
        internal bool FullyShown => _alpha >= 1;
        /// <summary>The showcase's model, once it has been drawn this wait; empty before.</summary>
        internal string ShowcaseShown { get; private set; } = "";
        /// <summary>The rows listed now: loading and loaded, and the "and N more" counts (for the check's log).</summary>
        internal (int Loading, int MoreLoading, int Loaded, int MoreLoaded) Listed { get; private set; }

        /// <summary>Whether a shown part of the list reaches past its box (the check's layout test; reads the last layout).</summary>
        internal bool Overflows
        {
            get
            {
                float bottom = _list.layout.height;
                if (float.IsNaN(bottom) || bottom <= 0) return false;
                for (int i = 0; i < _list.childCount; i++)
                {
                    var part = _list[i];
                    if (part.resolvedStyle.display == DisplayStyle.Flex && part.layout.yMax > bottom + 0.5f) return true;
                }
                return false;
            }
        }

        // The showcase: its instance under a stage on its own layer, drawn by a command buffer into a texture.
        private GameObject? _stage;
        private Transform? _pivot;
        private RenderTexture? _target;
        private CommandBuffer? _commands;
        private ClassicLibrary.Instance? _model;
        private string _modelName = "", _modelLabel = "";
        private Task<ClassicLibrary.Instance?>? _instancing;
        private CancellationTokenSource _cancel = new();
        private bool _chosen;
        // The next showcase, instantiated and hidden during play (at most one). The screen adopts it, so the first
        // frame already has the picture. --no-showcase-spare is the old path, for the before clip.
        private static readonly bool NoSpare = GameSettings.Flag("no-showcase-spare");
        private string _spareName = "", _spareLabel = "";
        private Task<ClassicLibrary.Instance?>? _spareTask;
        private ClassicLibrary.Instance? _spare;
        private Transform? _sparePivot;
        private bool _spareStaged, _spareDrawn;
        private double _spareStagedAt;
        private CancellationTokenSource _spareCancel = new();
        private readonly List<(Renderer Renderer, Material Material, int Submesh, int Pass)> _spareDraws = new();
        private Matrix4x4 _spareView, _spareProjection;
        private Vector3 _spareEye;
        private float _spareNear = 0.01f, _spareFar = 100f;
        /// <summary>The spare's model, once it is staged (empty before).</summary>
        internal string SpareReady => _spareStaged ? _spareName : "";
        /// <summary>What staging and the first draw of the spare cost, on the frame they ran.</summary>
        internal double SpareMs { get; private set; }
        /// <summary>Managed memory after the spare was staged, and the rise from before its instantiate.</summary>
        internal long SpareBytes { get; private set; }
        internal long SpareDelta { get; private set; }
        /// <summary>True when the screen's first visible frame already had the model's picture.</summary>
        internal bool ModelOnFirstFrame { get; private set; }
        private long _spareBefore;
        private Matrix4x4 _view, _projection;
        private Vector3 _eye;
        private float _near = 0.01f, _far = 100f;
        private readonly List<(Renderer Renderer, Material Material, int Submesh, int Pass)> _draws = new();
        private readonly List<int> _drawQueues = new();
        private SkinMirrorCull _mirrorCull = new(), _spareMirrorCull = new();
        private int _mirrorRevision, _spareMirrorRevision;
        private readonly List<Material> _materials = new();
        private readonly List<Vector4> _roomDirs = new(), _roomColours = new();
        private readonly Vector4[] _studioDirs = new Vector4[3];

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out"), FogId = Shader.PropertyToID("_ffx_fog"),
            AmbientId = Shader.PropertyToID("_ffx_ambient"), LightDirs = Shader.PropertyToID("_ffx_light_dirs"),
            LightColours = Shader.PropertyToID("_ffx_light_colours"), ColourScale = Shader.PropertyToID("_ffx_colour_scale");
        private static readonly Vector4 NoFog = new(65536, 65537, 1, 0);
        // As the battle portraits: a soft key light over the camera's shoulder, a dim rim from behind, an even ambient.
        private static readonly Vector4 StudioAmbient = new(.46f, .46f, .48f, 0);
        private static readonly Vector4[] StudioColours = { new(.80f, .76f, .68f, 0), new(.24f, .28f, .34f, 0), Vector4.zero };
        /// <summary>The screen's own background (.loading-screen, #05090c), as the texture's linear clear.</summary>
        private static readonly Color Backdrop = new Color32(5, 9, 12, 255);

        internal LoadingView(VisualElement root)
        {
            _screen = new VisualElement { pickingMode = PickingMode.Ignore };
            _screen.AddToClassList("loading-screen");
            root.Add(_screen);
            _art = new VisualElement { pickingMode = PickingMode.Ignore };
            _art.AddToClassList("loading-art");
            _screen.Add(_art);
            _name = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            _name.AddToClassList("loading-name");
            _screen.Add(_name);
            _list = new VisualElement { pickingMode = PickingMode.Ignore };
            _list.AddToClassList("loading-list");
            _screen.Add(_list);
            _title = Text(_list, "loading-title", "Preparing the next area…");
            _loading = new VisualElement(); _list.Add(_loading);
            _moreLoading = Text(_list, "loading-more", "");
            _loaded = new VisualElement(); _loaded.AddToClassList("loading-done-group"); _list.Add(_loaded);
            _moreLoaded = Text(_list, "loading-more loading-more-done", "");
            for (int i = 0; i < LoadingRoom; i++) _loadingRows.Add(Text(_loading, "loading-row", ""));
            for (int i = 0; i < LoadedRoom; i++) _loadedRows.Add(Text(_loaded, "loading-row loading-row-done", ""));
            _screen.style.opacity = 0;
            Ui.Show(_screen, false);
            Ui.Show(_name, false);
        }

        private static Label Text(VisualElement parent, string classes, string text)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            foreach (var c in classes.Split(' ')) label.AddToClassList(c);
            parent.Add(label);
            return label;
        }

        /// <summary>Called every frame: <paramref name="waiting"/> is true while the next area is not drawn yet.</summary>
        /// <param name="immediate">Show without <see cref="Delay"/> (lane B148: a load that leaves a battle or a scene
        /// covers it from the first frame).</param>
        internal void Tick(bool waiting, double now, ClassicLibrary? library, ShowcaseMemory memory, bool immediate = false, float? deltaTime = null)
        {
            MaintainSpare(library, memory, now, waiting);
            if (waiting && !_waiting) Begin(now, library);
            _waiting = waiting;
            bool show = waiting && (immediate || now - _since >= Delay);
            float target = show ? 1 : 0;
            if (_alpha != target)
            {
                float dt = deltaTime ?? Time.unscaledDeltaTime;
                _alpha = show && immediate ? 1 : Mathf.MoveTowards(_alpha, target, (float)(dt / Fade));
                _screen.style.opacity = _alpha;
                Ui.Show(_screen, _alpha > 0);
                if (show && _shownAt <= 0) _shownAt = now;
                if (_alpha == 0) { _shownAt = 0; Release(); }
            }
            if (_alpha <= 0) return;
            if (now >= _nextList) { _nextList = now + ListEvery; Refresh(now, library); }
            if (show && !_chosen && library != null && !NoShowcase) Choose(library, memory, now);
            if (_instancing is { IsCompleted: true } done) { _instancing = null; Stage(done.IsCompletedSuccessfully ? done.Result : null, now); }
            if (_model != null)
            {
                StageDetailSync.Sync(_model, out bool detailSwapped);
                _mirrorCull.Sync(_model, maybeBoneMirrored: false);
                bool mirrorChanged = _mirrorRevision != _mirrorCull.LocalRevision;
                if (detailSwapped || mirrorChanged) { _mirrorRevision = _mirrorCull.LocalRevision; CollectDraws(_model); _nextFrame = 0; }
            }
            if (_model != null && now >= _nextFrame && now - _stagedAt >= 0.15) Render(now);
        }

        /// <summary>
        /// Lane B287: clears the loading screen immediately (no fade) and releases its active showcase or pending
        /// work, the same way finishing a load does once its opacity reaches zero.
        /// </summary>
        internal void Clear()
        {
            bool active = _alpha > 0f || _chosen || _instancing != null || _waiting;
            _waiting = false;
            _since = -1;
            _shownAt = 0;
            if (!active) return;
            _alpha = 0f;
            _screen.style.opacity = 0f;
            Ui.Show(_screen, false);
            Listed = default;
            Release();
        }

        // A wait's files: the imports not finished when it began, and every one asked since (both sources).
        private void Begin(double now, ClassicLibrary? library)
        {
            _since = now; _nextList = 0;
            _asked = _finished = ulong.MaxValue; _logVersion = -1;
            _wait.Begin(NativeRows(), library?.Log.Rows ?? NoRows);
            Listed = default;
        }

        private static RecentImport[] NativeRows() => JsonUtility.FromJson<RecentImports>("{\"rows\":" + FfxGame.ClassicRecentJson() + "}").rows;

        private void Refresh(double now, ClassicLibrary? library)
        {
            // The rows change when a file is asked or ends; read them then (and now and then for the running ones).
            var (asked, finished, _) = FfxGame.ClassicProgress();
            long version = library?.Log.Version ?? 0;
            if (asked == _asked && finished == _finished && version == _logVersion && now - _listedAt < ListAtLeast) return;
            (_asked, _finished, _logVersion, _listedAt) = (asked, finished, version, now);
            var lists = LoadingList.Split(_wait.Rows(NativeRows(), library?.Log.Rows ?? NoRows), LoadingRoom, LoadedRoom);
            Fill(_loadingRows, lists.Loading, _moreLoading, lists.MoreLoading);
            Fill(_loadedRows, lists.Loaded, _moreLoaded, lists.MoreLoaded);
            Ui.Show(_loaded, lists.Loaded.Count > 0);
            Listed = (lists.Loading.Count, lists.MoreLoading, lists.Loaded.Count, lists.MoreLoaded);
        }

        private static void Fill(List<Label> labels, IReadOnlyList<RecentImport> rows, Label more, int extra)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                bool used = i < rows.Count;
                if (used)
                {
                    var row = rows[i];
                    string text = $"{row.KindLabel}  ·  {row.Path}{(row.state == "failed" ? "  (not available)" : "")}";
                    if (labels[i].text != text) labels[i].text = text;
                }
                Ui.Show(labels[i], used);
            }
            more.text = extra > 0 ? $"and {extra:N0} more" : "";
            Ui.Show(more, extra > 0);
        }

        // ---- the showcase -----------------------------------------------------------------------------------------

        private void Choose(ClassicLibrary library, ShowcaseMemory memory, double now)
        {
            _chosen = true;
            // Only what the library already holds: the showcase never adds to the load it waits for.
            if (memory.PickHeld(library) is not { } pick) return;
            if (library.Held("chr", pick.Model) is not { } asset) return;
            (_modelName, _modelLabel) = (pick.Model, pick.Name);
            EnsureStage();
            if (_spareName == pick.Model && (_spare != null || _spareTask != null))
            {
                AdoptSpare(now);
                return;
            }
            _instancing = asset.Instantiate(_stage!.transform, _cancel.Token);
        }

        /// <summary>
        /// The model to hold in advance: the one the screen would turn, or the next one once that is on screen.
        /// Null when the screen is already turning it and no other held model is known. Asked on every frame of the
        /// screen: the picks are <see cref="ShowcaseMemory.PickHeld"/>, which makes nothing on a call.
        /// </summary>
        private string? WantSpare(ClassicLibrary library, ShowcaseMemory memory, out string label)
        {
            label = "";
            var best = memory.PickHeld(library);
            if (best == null) return null;
            if (ShowcaseShown.Length > 0 && best.Model == _modelName)
            {
                var next = memory.PickHeld(library, _modelName);
                if (next == null) return null;
                label = next.Name;
                return next.Model;
            }
            if (best.Model == _modelName || best.Model == _spareName) return null;
            label = best.Name;
            return best.Model;
        }

        private void MaintainSpare(ClassicLibrary? library, ShowcaseMemory memory, double now, bool waiting)
        {
            if (NoShowcase || NoSpare || library == null) return;
            if (_spareTask is { IsCompleted: true } done)
            {
                _spareTask = null;
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                var inst = done.IsCompletedSuccessfully ? done.Result : null;
                if (inst != null) StageSpare(inst, now);
                else _spareName = _spareLabel = "";
                SpareMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                SpareBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                SpareDelta = _spareBefore > 0 ? SpareBytes - _spareBefore : 0;
                Debug.Log($"ffx showcase spare: {(_spareStaged ? _spareName : "failed")} staged in {SpareMs:F1} ms, "
                    + $"{_spareDraws.Count} draw(s), memory {SpareBytes / 1048576.0:F1} MB (delta {SpareDelta / 1048576.0:F1} MB)");
            }
            if (_spare != null)
            {
                StageDetailSync.Sync(_spare, out bool spareSwapped);
                _spareMirrorCull.Sync(_spare, maybeBoneMirrored: false);
                bool mirrorChanged = _spareMirrorRevision != _spareMirrorCull.LocalRevision;
                if (spareSwapped || mirrorChanged)
                {
                    _spareMirrorRevision = _spareMirrorCull.LocalRevision;
                    CollectDraws(_spare, _spareDraws);
                    _spareDrawn = false;
                }
            }
            // The first draw (a texture and a shader compile) waits for the screen: doing it during play was a
            // 30 ms frame. The screen adopts a staged spare and draws it on the frame it appears.
            // Don't replace the spare the screen is about to adopt.
            // While a screen is up, or in the second after it hides, keep the spare: replacing it instantiates on
            // the frames the new room appears.
            if (waiting || _alpha > 0) return;
            if (WantSpare(library, memory, out var label) is not { } want) return;
            if (want == _spareName || want == _modelName) return;
            DropSpare();
            if (library.Held("chr", want) is not { } asset) return;
            EnsureStage();
            _spareName = want;
            _spareLabel = label;
            _spareBefore = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            _spareTask = asset.Instantiate(_stage!.transform, _spareCancel.Token);
        }

        private void StageSpare(ClassicLibrary.Instance model, double now)
        {
            if (_spare != null && _spare != model)
            {
                _spareMirrorCull.Dispose();
                _spareMirrorRevision = 0;
                _spare.DisposeCloth();
                if (_sparePivot != null) UnityEngine.Object.Destroy(_sparePivot.gameObject);
                _sparePivot = null;
            }
            _spare = model;
            _spareStagedAt = now;
            _spareStaged = true;
            // Stage writes the shown model's fields. Park those, stage the spare, then park the spare's fields.
            var savedModel = _model;
            var savedPivot = _pivot;
            var savedMirrorCull = _mirrorCull;
            int savedMirrorRev = _mirrorRevision;
            var savedDraws = new List<(Renderer, Material, int, int)>(_draws);
            var savedView = _view;
            var savedProjection = _projection;
            var savedEye = _eye;
            var savedNear = _near;
            var savedFar = _far;
            var savedStaged = _stagedAt;
            _model = model;
            _pivot = null;
            _mirrorCull = _spareMirrorCull;
            _mirrorRevision = _spareMirrorRevision;
            Stage(model, now);
            _sparePivot = _pivot;
            _spareMirrorCull = _mirrorCull;
            _spareMirrorRevision = _mirrorRevision;
            _spareDraws.Clear();
            _spareDraws.AddRange(_draws);
            _spareView = _view;
            _spareProjection = _projection;
            _spareEye = _eye;
            _spareNear = _near;
            _spareFar = _far;
            _model = savedModel;
            _pivot = savedPivot;
            _mirrorCull = savedMirrorCull;
            _mirrorRevision = savedMirrorRev;
            _draws.Clear();
            _draws.AddRange(savedDraws);
            _view = savedView;
            _projection = savedProjection;
            _eye = savedEye;
            _near = savedNear;
            _far = savedFar;
            _stagedAt = savedStaged;
            HideFromWorld();
        }

        private void DrawSpare(double now)
        {
            if (_spare == null || _sparePivot == null) return;
            // Draw through the shown path for one frame, then put it back. The screen is hidden, so this only warms
            // the texture. The cost is the frame this runs on (logged with the stage).
            var savedModel = _model;
            var savedPivot = _pivot;
            var savedDraws = new List<(Renderer, Material, int, int)>(_draws);
            var savedView = _view;
            var savedProjection = _projection;
            var savedEye = _eye;
            var savedNear = _near;
            var savedFar = _far;
            var savedName = _modelName;
            var savedLabel = _modelLabel;
            var savedShown = ShowcaseShown;
            var savedStaged = _stagedAt;
            _model = _spare;
            _pivot = _sparePivot;
            _draws.Clear();
            _draws.AddRange(_spareDraws);
            _view = _spareView;
            _projection = _spareProjection;
            _eye = _spareEye;
            _near = _spareNear;
            _far = _spareFar;
            _modelName = _spareName;
            _modelLabel = _spareLabel;
            _stagedAt = _spareStagedAt - 1;
            ShowcaseShown = " ";
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            Render(now);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            SpareMs += ms;
            _model = savedModel;
            _pivot = savedPivot;
            _draws.Clear();
            _draws.AddRange(savedDraws);
            _view = savedView;
            _projection = savedProjection;
            _eye = savedEye;
            _near = savedNear;
            _far = savedFar;
            _modelName = savedName;
            _modelLabel = savedLabel;
            _stagedAt = savedStaged;
            ShowcaseShown = savedShown;
            _spareDrawn = true;
            Debug.Log($"ffx showcase spare: first draw {ms:F1} ms (stage+draw {SpareMs:F1} ms)");
        }

        private void AdoptSpare(double now)
        {
            if (_spareTask != null)
            {
                _instancing = _spareTask;
                _spareTask = null;
                _spareName = "";
                return;
            }
            if (_spare == null) return;
            _mirrorCull.Dispose();
            var emptyCull = _mirrorCull;
            _mirrorCull = _spareMirrorCull;
            _mirrorRevision = _spareMirrorRevision;
            _spareMirrorCull = emptyCull;
            _spareMirrorRevision = 0;
            _model = _spare;
            _pivot = _sparePivot;
            _draws.Clear();
            _draws.AddRange(_spareDraws);
            _view = _spareView;
            _projection = _spareProjection;
            _eye = _spareEye;
            _near = _spareNear;
            _far = _spareFar;
            _modelName = _spareName;
            _modelLabel = _spareLabel;
            _stagedAt = _spareStagedAt;
            _spare = null;
            _sparePivot = null;
            _spareDraws.Clear();
            _spareStaged = false;
            bool drawn = _spareDrawn;
            _spareDrawn = false;
            _spareName = "";
            if (drawn && _draws.Count > 0)
            {
                ModelOnFirstFrame = true;
                if (ShowcaseShown.Length == 0) ShowcaseShown = _modelName;
                if (_modelLabel.Length > 0) { _name.text = _modelLabel; Ui.Show(_name, true); }
            }
            else if (now - _stagedAt >= 0.15) { /* Render this frame: the gate below sees _stagedAt */ }
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject("FFXU loading showcase") { layer = ShowcaseLayer };
            _commands = new CommandBuffer { name = "FFXU loading showcase" };
        }

        private void Stage(ClassicLibrary.Instance? model, double now)
        {
            if (model == null) return;
            _model = model;
            _stagedAt = now;
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ShowcaseLayer;
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.Euler(0, 0, 180); // the exporter's FlipXY, as StateView3D
            // A long model (a sword, a staff) stands up, leaning a little, as on a stand.
            var bounds = Bounds(model);
            var size = bounds.size;
            int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            float second = longest == 0 ? Mathf.Max(size.y, size.z) : longest == 1 ? Mathf.Max(size.x, size.z) : Mathf.Max(size.x, size.y);
            if (size[longest] > 1.6f * second)
            {
                var axis = longest == 0 ? Vector3.right : longest == 1 ? Vector3.up : Vector3.forward;
                root.localRotation = Quaternion.FromToRotation(axis, Quaternion.Euler(0, 0, -Tilt) * Vector3.up) * root.localRotation;
                bounds = Bounds(model);
            }
            // Turn about the model's centre: a pivot there, the model under it.
            var pivot = new GameObject("Showcase pivot") { layer = ShowcaseLayer }.transform;
            pivot.SetParent(_stage!.transform, false);
            pivot.localPosition = bounds.center;
            root.SetParent(pivot, true);
            _pivot = pivot;
            // Frame the sphere the turning model sweeps, from a little above.
            var e = bounds.extents;
            float radius = Mathf.Max(0.01f, Mathf.Sqrt(e.x * e.x + e.z * e.z + e.y * e.y));
            float distance = radius / Mathf.Sin(Fov * 0.5f * Mathf.Deg2Rad) * 1.04f;
            var direction = new Vector3(0, .16f, -1).normalized;
            var centre = _stage.transform.TransformPoint(bounds.center);
            var eye = centre + direction * distance;
            _view = Matrix4x4.TRS(eye, Quaternion.LookRotation(centre - eye, Vector3.up), Vector3.one).inverse;
            _view.SetRow(2, -_view.GetRow(2)); // a camera looks along -z
            _eye = eye;
            _near = Mathf.Max(0.01f, distance - radius * 1.5f);
            _far = distance + radius * 1.5f;
            _projection = Matrix4x4.Perspective(Fov, 1, _near, _far);
            var right = Vector3.Cross(Vector3.up, direction).normalized;
            _studioDirs[0] = (direction + .55f * Vector3.up + .45f * right).normalized;
            _studioDirs[1] = (-direction + .30f * Vector3.up - .60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            // the draws, once: each part's sub-meshes with their own materials (after mirror cull sync)
            _mirrorCull.Sync(model, maybeBoneMirrored: false);
            _mirrorRevision = _mirrorCull.LocalRevision;
            CollectDraws(model);
            HideFromWorld();
            model.Root.SetActive(true);
        }

        /// <summary>Each part's sub-meshes with the materials its renderer has now, into <see cref="_draws"/>.</summary>
        private void CollectDraws(ClassicLibrary.Instance model) => CollectDraws(model, _draws);

        private void CollectDraws(ClassicLibrary.Instance model, List<(Renderer Renderer, Material Material, int Submesh, int Pass)> into)
        {
            into.Clear();
            _drawQueues.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    if (ClassicMaterials.TryGetCardCorePass(material, out int corePass))
                    {
                        into.Add((part.Renderer, material, i, corePass));
                        _drawQueues.Add(ClassicMaterials.CardCoreQueue);
                    }
                    into.Add((part.Renderer, material, i, pass < 0 ? 0 : pass));
                    _drawQueues.Add(material.renderQueue);
                }
            }
            _materials.Clear();
            // Review (B336): sort by renderQueue (stable insertion sort, zero allocation) so all opaque (2000) and
            // card core (2450) draws complete before any non-depth-writing card fringe (3020..3099) blends over them.
            for (int i = 1; i < into.Count; i++)
            {
                var key = into[i];
                int q = _drawQueues[i];
                int j = i - 1;
                while (j >= 0 && _drawQueues[j] > q)
                {
                    into[j + 1] = into[j];
                    _drawQueues[j + 1] = _drawQueues[j];
                    j--;
                }
                into[j + 1] = key;
                _drawQueues[j + 1] = q;
            }
            _drawQueues.Clear();
        }
        private static readonly System.Func<(Renderer Renderer, Material Material, int Submesh, int Pass), Renderer?> DrawRendererOf = d => d.Renderer;
        private static readonly System.Func<(Renderer Renderer, Material Material, int Submesh, int Pass), Material?> DrawMaterialOf = d => d.Material;

        /// <summary>Rebuilds <see cref="_draws"/> at once when any kept renderer or material was destroyed.</summary>
        private void RefreshDraws()
        {
            if (!CachedDraws.Stale(_draws, DrawRendererOf, DrawMaterialOf)) return;
            CachedDraws.CountRebuild("loading showcase");
            if (_model != null && _model.Root != null) CollectDraws(_model); else _draws.Clear();
        }

        /// <summary>For the checks: the kept showcase draw list of <paramref name="model"/> as <see cref="Render"/> draws it.</summary>
        internal IReadOnlyList<(Renderer Renderer, Material Material, int Submesh, int Pass)> DrawsForTest(ClassicLibrary.Instance model)
        {
            if (!ReferenceEquals(_model, model)) { _model = model; CollectDraws(model); }
            else RefreshDraws();
            return _draws;
        }

        /// <summary>Tests (lane B258): opens the view with a pre-instantiated showcase model so Tick exercises detail sync.</summary>
        internal void StageForTest(ClassicLibrary.Instance model, double now = 100.0)
        {
            _waiting = true;
            _alpha = 1f;
            _chosen = true;
            _nextList = double.MaxValue;
            EnsureStage();
            Stage(model, now);
        }

        /// <summary>The world's camera never draws the showcase's layer (before its model first shows, and after).</summary>
        private static void HideFromWorld()
        {
            if (StateView3D.ClassicCamera is { } world) world.cullingMask &= ~(1 << ShowcaseLayer);
        }

        /// <summary>The art square's side in pixels (the texture is drawn 1:1); 68% of the height until laid out.</summary>
        private int TextureSize()
        {
            float panel = _screen.layout.height, side = Mathf.Min(_art.layout.width, _art.layout.height);
            float pixels = panel > 0 && side > 0 ? side * UnityEngine.Screen.height / panel : UnityEngine.Screen.height * 0.68f;
            return Mathf.Clamp(Mathf.RoundToInt(pixels), 256, 2048);
        }

        /// <summary>The model's meshes as they rest, in the stage's space.</summary>
        private Bounds Bounds(ClassicLibrary.Instance model)
        {
            var toStage = _stage!.transform.worldToLocalMatrix;
            var bounds = new Bounds();
            bool any = false;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                var m = toStage * part.Renderer.transform.localToWorldMatrix;
                var b = part.Mesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; } else bounds.Encapsulate(p);
                }
            }
            return bounds;
        }

        private void Render(double now)
        {
            _nextFrame = now + 1 / ShowcaseFps;
            int size = TextureSize();
            if (_target == null || _target.height != size)
            {
                if (_target != null) { _target.Release(); UnityEngine.Object.Destroy(_target); }
                // no alpha: the texture's clear is the screen's own background
                _target = new RenderTexture(size, size, 24, GraphicsFormat.B10G11R11_UFloatPack32)
                { name = "FFXU loading showcase", antiAliasing = 4, useMipMap = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                _target.Create();
                _art.style.backgroundImage = Background.FromRenderTexture(_target);
            }
            _pivot!.localRotation = Quaternion.Euler(0, (float)((now - _shownAt) * 360 / TurnSeconds), 0);
            HideFromWorld();
            var cmd = _commands!;
            cmd.Clear();
            cmd.SetRenderTarget(_target, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.StoreAndResolve,
                RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cmd.ClearRenderTarget(true, true, Backdrop.linear);
            var globals = OffscreenCameraGlobals.Perspective(_view, _projection, _eye, _near, _far,
                _target.width, _target.height, _target.antiAliasing);
            OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
            // the classic shaders write linear values here (the UI reads the texture as any picture), unfogged and
            // studio-lit; the room's values come back after the draws
            var fog = Shader.GetGlobalVector(FogId);
            var ambient = Shader.GetGlobalVector(AmbientId);
            var scale = Shader.GetGlobalVector(ColourScale);
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);
            cmd.SetGlobalFloat(LinearOut, 1);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(AmbientId, StudioAmbient);
            cmd.SetGlobalVector(ColourScale, Vector4.one);
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            cmd.SetGlobalVectorArray(LightColours, StudioColours);
            // lane B207: the room's see-through circle and 2D scenery clip are not this stage's
            var roomClip = OffscreenRoomClip.Begin(cmd);
            // lane B130 (CachedDraws): the draws were collected when the model was staged; a material or renderer
            // destroyed since (a look switch, cloth rebinding) is collected again from the model, never drawn
            RefreshDraws();
            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                if (!CachedDraws.Gone(d.Renderer, d.Material) && d.Renderer.enabled && d.Renderer.gameObject.activeInHierarchy)
                    cmd.DrawRenderer(d.Renderer, d.Material, d.Submesh, d.Pass);
            }
            cmd.SetGlobalFloat(LinearOut, 0);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            cmd.SetGlobalVector(ColourScale, scale);
            OffscreenRoomClip.End(cmd, in roomClip);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
            var active = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = active;
            if (ShowcaseShown.Length == 0)
            {
                ShowcaseShown = _modelName;
                if (_shownAt > 0 && Math.Abs(now - _shownAt) < 0.001) ModelOnFirstFrame = true;
                _name.text = _modelLabel;
                Ui.Show(_name, _modelLabel.Length > 0);
            }
        }

        private void Release()
        {
            _cancel.Cancel();
            _cancel.Dispose();
            _cancel = new CancellationTokenSource();
            // A spare still instantiating must not arrive later and replace the model we park here.
            if (_spareTask != null)
            {
                var late = _spareTask;
                _spareTask = null;
                _spareCancel.Cancel();
                _spareCancel.Dispose();
                _spareCancel = new CancellationTokenSource();
                late.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } made) { made.DisposeCloth(); UnityEngine.Object.Destroy(made.Root); } },
                    TaskScheduler.FromCurrentSynchronizationContext());
                // The name belonged to the task we just cancelled. Leaving it set makes WantSpare skip that model.
                if (_spare == null) { _spareName = _spareLabel = ""; _spareStaged = false; }
            }
            // an instance that finished as the wait ended is dropped when it arrives
            _instancing?.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } late) { late.DisposeCloth(); UnityEngine.Object.Destroy(late.Root); } },
                TaskScheduler.FromCurrentSynchronizationContext());
            // Park the model just shown as the spare, so the next screen adopts it instead of instantiating it
            // again on the frames the room appears.
            if (_model != null && _pivot != null)
            {
                if (_spare != null && _spare != _model)
                {
                    _spareMirrorCull.Dispose();
                    _spare.DisposeCloth();
                    if (_sparePivot != null) DestroyObject(_sparePivot.gameObject);
                }
                var parkedCull = _spareMirrorCull;
                _spareMirrorCull = _mirrorCull;
                _spareMirrorRevision = _mirrorRevision;
                _mirrorCull = parkedCull;
                _mirrorRevision = 0;
                _spare = _model; _sparePivot = _pivot; _spareName = _modelName; _spareLabel = _modelLabel;
                _spareView = _view; _spareProjection = _projection; _spareEye = _eye; _spareNear = _near; _spareFar = _far; _spareStagedAt = _stagedAt;
                _spareDraws.Clear(); _spareDraws.AddRange(_draws);
                _spareStaged = true; _spareDrawn = _draws.Count > 0;
            }
            else
            {
                _mirrorCull.Dispose();
                _mirrorRevision = 0;
                if (_pivot != null) DestroyObject(_pivot.gameObject);
            }
            _model = null; _pivot = null; _instancing = null; _chosen = false;
            _modelName = _modelLabel = ""; ShowcaseShown = "";
            ModelOnFirstFrame = false;
            _draws.Clear();
            Ui.Show(_name, false);
            _art.style.backgroundImage = StyleKeyword.None;
            if (_target != null) { _target.Release(); DestroyObject(_target); _target = null; }
        }

        private void DropSpare()
        {
            _spareCancel.Cancel();
            _spareCancel.Dispose();
            _spareCancel = new CancellationTokenSource();
            _spareTask?.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } late) { late.DisposeCloth(); DestroyObject(late.Root); } },
                TaskScheduler.FromCurrentSynchronizationContext());
            _spareMirrorCull.Dispose();
            _spareMirrorRevision = 0;
            if (_spare != null) _spare.DisposeCloth();
            if (_sparePivot != null) DestroyObject(_sparePivot.gameObject);
            else if (_spare != null) DestroyObject(_spare.Root);
            _spare = null; _sparePivot = null; _spareTask = null;
            _spareName = _spareLabel = "";
            _spareStaged = _spareDrawn = false;
            _spareDraws.Clear();
        }

        private static void DestroyObject(UnityEngine.Object? obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        internal void Dispose()
        {
            Release();
            DropSpare();
            _commands?.Release(); _commands = null;
            if (_stage != null) DestroyObject(_stage);
        }
    }
}
