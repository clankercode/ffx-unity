#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using FFXU.Api;
using Camera = UnityEngine.Camera;
using Light = UnityEngine.Light;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// "Preparing the next area": a dark screen with the files being imported (normal size) and those done this wait
    /// (smaller, grey, newest first), and a showcase of a model the library already holds turning slowly. It appears
    /// only once a wait passes <see cref="Delay"/> (a quick room change never flashes), fades in and out, and is
    /// FFXU's own screen: the Classic look does not change it, and automated pictures never show it.
    /// </summary>
    internal sealed class LoadingView
    {
        internal const double Delay = 0.5, Fade = 0.25, ListEvery = 0.2, TurnSeconds = 24;
        private const int ShowcaseLayer = 31, LoadingRoom = 8, LoadedRoom = 14;
        private const float ShowcaseFps = 30;

        private readonly VisualElement _screen, _art, _list, _loading, _loaded;
        private readonly Label _title, _name, _moreLoading, _moreLoaded;
        private readonly List<Label> _loadingRows = new(), _loadedRows = new();
        private double _since = -1, _nextList, _nextFrame, _shownAt;
        private long _firstSeq = long.MaxValue;
        private float _alpha;
        private bool _waiting;
        /// <summary>The screen is (at least partly) up.</summary>
        internal bool Visible => _alpha > 0;

        // The showcase: its own camera, light and root on a layer no other camera draws, rendered into a texture.
        private Camera? _camera;
        private Light? _light;
        private GameObject? _stage;
        private RenderTexture? _target;
        private ClassicLibrary.Instance? _model;
        private string _modelName = "";
        private System.Threading.Tasks.Task<ClassicLibrary.Instance?>? _instancing;
        private CancellationTokenSource _cancel = new();
        private Bounds _bounds;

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
        }

        private static Label Text(VisualElement parent, string classes, string text)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            foreach (var c in classes.Split(' ')) label.AddToClassList(c);
            parent.Add(label);
            return label;
        }

        /// <summary>Called every frame: <paramref name="waiting"/> is true while the next area is not drawn yet.</summary>
        internal void Tick(bool waiting, double now, Func<IReadOnlyList<Actor>> actors, Func<int, string> weaponName, ClassicLibrary? library)
        {
            if (waiting && !_waiting) { _since = now; _firstSeq = long.MaxValue; _nextList = 0; }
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
            if (now >= _nextList) { _nextList = now + ListEvery; Refresh(); }
            if (show && _model == null && _instancing == null && library != null) Choose(actors(), weaponName, library);
            if (_instancing is { IsCompleted: true } done) { _instancing = null; Stage(done.IsCompletedSuccessfully ? done.Result : null); }
            if (_model != null && now >= _nextFrame) Render(now);
        }

        private void Refresh()
        {
            var rows = JsonUtility.FromJson<RecentImports>("{\"rows\":" + FfxGame.ClassicRecentJson() + "}").rows;
            // The wait's imports are those not finished when it began, and every one asked since.
            if (_firstSeq == long.MaxValue)
            {
                _firstSeq = rows.Length == 0 ? 0 : rows[rows.Length - 1].seq + 1;
                foreach (var row in rows) if (!row.Finished && row.seq < _firstSeq) { _firstSeq = row.seq; break; }
            }
            var lists = LoadingList.Split(rows, _firstSeq, LoadingRoom, LoadedRoom);
            Fill(_loadingRows, lists.Loading, _moreLoading, lists.MoreLoading);
            Fill(_loadedRows, lists.Loaded, _moreLoaded, lists.MoreLoaded);
            _title.text = lists.Loading.Count > 0 ? "Preparing the next area…" : "Almost there…";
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

        private void Choose(IReadOnlyList<Actor> actors, Func<int, string> weaponName, ClassicLibrary library)
        {
            // Only what the library already holds: the showcase never adds to the load it waits for.
            var pick = ShowcasePicker.Pick(actors, model => library.Held("chr", model) != null);
            var asset = pick == null ? null : library.Held("chr", pick.Model);
            if (pick == null || asset == null) { _instancing = System.Threading.Tasks.Task.FromResult<ClassicLibrary.Instance?>(null); return; }
            int owner = ShowcasePicker.Owner(pick, actors);
            _modelName = owner >= 0 ? weaponName(owner) : "";
            EnsureStage();
            _instancing = asset.Instantiate(_stage!.transform, _cancel.Token);
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject("FFXU loading showcase") { layer = ShowcaseLayer };
            _stage.transform.position = new Vector3(0, -10000, 0);
            var cameraObject = new GameObject("Showcase camera") { layer = ShowcaseLayer };
            cameraObject.transform.SetParent(_stage.transform, false);
            _camera = cameraObject.AddComponent<Camera>();
            _camera.enabled = false; // rendered on demand, at most ShowcaseFps
            _camera.cullingMask = 1 << ShowcaseLayer;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0, 0, 0, 0);
            _camera.fieldOfView = 24;
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            var lightObject = new GameObject("Showcase key light") { layer = ShowcaseLayer };
            lightObject.transform.SetParent(_stage.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(28, -38, 0);
            _light = lightObject.AddComponent<Light>();
            _light.type = LightType.Directional;
            _light.color = new Color(1f, 0.93f, 0.82f);
            _light.intensity = 1.25f;
            _light.cullingMask = 1 << ShowcaseLayer;
            _light.shadows = LightShadows.None;
        }

        private void Stage(ClassicLibrary.Instance? model)
        {
            if (model == null) return;
            _model = model;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ShowcaseLayer;
            model.Root.transform.localRotation = Quaternion.Euler(0, 0, 180); // the exporter's FlipXY, as StateView3D
            model.Root.SetActive(true);
            _bounds = new Bounds(model.Root.transform.position, Vector3.zero);
            bool any = false;
            foreach (var part in model.Parts)
            {
                if (!any) { _bounds = part.Renderer.bounds; any = true; } else _bounds.Encapsulate(part.Renderer.bounds);
            }
            // Turn about the model's centre: re-centre it on the stage's pivot.
            var pivot = new GameObject("Showcase pivot") { layer = ShowcaseLayer };
            pivot.transform.SetParent(_stage!.transform, false);
            pivot.transform.position = _bounds.center;
            model.Root.transform.SetParent(pivot.transform, true);
            float radius = Mathf.Max(0.01f, _bounds.extents.magnitude);
            float distance = radius / Mathf.Sin(_camera!.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.1f;
            _camera.transform.position = _bounds.center + new Vector3(0, radius * 0.18f, -distance);
            _camera.transform.LookAt(_bounds.center);
            _camera.nearClipPlane = Mathf.Max(0.01f, distance - radius * 2);
            _camera.farClipPlane = distance + radius * 2;
            _name.text = _modelName;
            Ui.Show(_name, _modelName.Length > 0);
        }

        private void Render(double now)
        {
            _nextFrame = now + 1 / ShowcaseFps;
            int h = Mathf.Clamp(Mathf.RoundToInt(UnityEngine.Screen.height * 0.6f), 256, 1440), w = h;
            if (_target == null || _target.height != h)
            {
                if (_target != null) { _target.Release(); UnityEngine.Object.Destroy(_target); }
                _target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "FFXU showcase" };
                _art.style.backgroundImage = Background.FromRenderTexture(_target);
            }
            if (_model!.Root.transform.parent is { } pivot)
                pivot.localRotation = Quaternion.Euler(0, (float)((now - _shownAt) * 360 / TurnSeconds), 0);
            _camera!.targetTexture = _target;
            _camera.Render();
        }

        private void Release()
        {
            _cancel.Cancel();
            _cancel.Dispose();
            _cancel = new CancellationTokenSource();
            if (_model != null) { _model.DisposeCloth(); if (_model.Root.transform.parent is { } p) UnityEngine.Object.Destroy(p.gameObject); }
            _model = null; _instancing = null; _modelName = "";
            Ui.Show(_name, false);
            _art.style.backgroundImage = StyleKeyword.None;
            if (_target != null) { _target.Release(); UnityEngine.Object.Destroy(_target); _target = null; }
        }

        internal void Dispose()
        {
            Release();
            if (_stage != null) UnityEngine.Object.Destroy(_stage);
        }
    }
}
