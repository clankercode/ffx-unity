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
        private Matrix4x4 _view, _projection;
        private readonly List<(Renderer Renderer, Material Material, int Submesh, int Pass)> _draws = new();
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
        internal void Tick(bool waiting, double now, ClassicLibrary? library, ShowcaseMemory memory)
        {
            if (waiting && !_waiting) Begin(now, library);
            _waiting = waiting;
            bool show = waiting && now - _since >= Delay;
            float target = show ? 1 : 0;
            if (_alpha != target)
            {
                _alpha = Mathf.MoveTowards(_alpha, target, (float)(Time.unscaledDeltaTime / Fade));
                _screen.style.opacity = _alpha;
                Ui.Show(_screen, _alpha > 0);
                if (show && _shownAt <= 0) _shownAt = now;
                if (_alpha == 0) { _shownAt = 0; Release(); }
            }
            if (_alpha <= 0) return;
            if (now >= _nextList) { _nextList = now + ListEvery; Refresh(now, library); }
            if (show && !_chosen && library != null && !NoShowcase) Choose(library, memory, now);
            if (_instancing is { IsCompleted: true } done) { _instancing = null; Stage(done.IsCompletedSuccessfully ? done.Result : null, now); }
            if (_model != null && now >= _nextFrame && now - _stagedAt >= 0.15) Render(now);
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
            if (memory.Pick(model => library.Held("chr", model) != null) is not { } pick) return;
            if (library.Held("chr", pick.Model) is not { } asset) return;
            (_modelName, _modelLabel) = (pick.Model, pick.Name);
            EnsureStage();
            _instancing = asset.Instantiate(_stage!.transform, _cancel.Token);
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
            _projection = Matrix4x4.Perspective(Fov, 1, Mathf.Max(0.01f, distance - radius * 1.5f), distance + radius * 1.5f);
            var right = Vector3.Cross(Vector3.up, direction).normalized;
            _studioDirs[0] = (direction + .55f * Vector3.up + .45f * right).normalized;
            _studioDirs[1] = (-direction + .30f * Vector3.up - .60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            // the draws, once: each part's sub-meshes with their own materials
            _draws.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    if (_materials[i] is not { } material) continue;
                    int pass = material.FindPass("UniversalForward");
                    _draws.Add((part.Renderer, material, i, pass < 0 ? 0 : pass));
                }
            }
            _materials.Clear();
            HideFromWorld();
            model.Root.SetActive(true);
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
            cmd.SetViewProjectionMatrices(_view, _projection);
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
            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                if (d.Renderer != null && d.Renderer.enabled && d.Renderer.gameObject.activeInHierarchy)
                    cmd.DrawRenderer(d.Renderer, d.Material, d.Submesh, d.Pass);
            }
            cmd.SetGlobalFloat(LinearOut, 0);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            cmd.SetGlobalVector(ColourScale, scale);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
            var active = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = active;
            if (ShowcaseShown.Length == 0)
            {
                ShowcaseShown = _modelName;
                _name.text = _modelLabel;
                Ui.Show(_name, _modelLabel.Length > 0);
            }
        }

        private void Release()
        {
            _cancel.Cancel();
            _cancel.Dispose();
            _cancel = new CancellationTokenSource();
            // an instance that finished as the wait ended is dropped when it arrives
            _instancing?.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } late) { late.DisposeCloth(); UnityEngine.Object.Destroy(late.Root); } },
                TaskScheduler.FromCurrentSynchronizationContext());
            if (_model != null) _model.DisposeCloth();
            if (_pivot != null) UnityEngine.Object.Destroy(_pivot.gameObject);
            _model = null; _pivot = null; _instancing = null; _chosen = false;
            _modelName = _modelLabel = ""; ShowcaseShown = "";
            _draws.Clear();
            Ui.Show(_name, false);
            _art.style.backgroundImage = StyleKeyword.None;
            if (_target != null) { _target.Release(); UnityEngine.Object.Destroy(_target); _target = null; }
        }

        internal void Dispose()
        {
            Release();
            _commands?.Release(); _commands = null;
            if (_stage != null) UnityEngine.Object.Destroy(_stage);
        }
    }
}
