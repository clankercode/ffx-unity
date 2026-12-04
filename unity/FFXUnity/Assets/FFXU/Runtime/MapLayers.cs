// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/MapLayers.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: renderers and async glTF scenes.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime
{
    internal sealed class MapLayers
    {
        public static readonly int[] BlendedMaps = { 0xa0, 0xa1, 0x101, 0x16c };
        private static readonly Regex LayerName = new(@"scene(\d+)layer(\d+)", RegexOptions.CultureInvariant);
        private string _wanted = "", _pending = "", _ready = "", _shown = "";
        private Task<ClassicLibrary.Instance?>? _task;
        private ClassicLibrary.Instance? _readyModel, _model;
        private readonly List<(Renderer Renderer, int Scene, int Id, float Depth)> _layers = new();
        private int _map = -1;
        // lane B19: the shown layers' texture animations (null: this room's layers have none)
        private TextureAnimations? _animations;
        private ClassicLibrary? _lib;
        internal TextureAnimations? Animations => _animations;
        internal bool Ready(string level) => level == _ready;
        /// <summary>
        /// Lane B19: the layers of <paramref name="level"/> are still imported or read, or are read and not shown yet.
        /// A room is not complete before: a held picture taken then shows it without its layers.
        /// </summary>
        internal bool Pending(string level) => IsPending(level, _ready, _readyModel != null, _readyModel == _model);
        /// <summary>The rule behind <see cref="Pending"/>: not ready for this level, or read and not the one shown.</summary>
        internal static bool IsPending(string level, string ready, bool hasReadyModel, bool readyIsShown) =>
            level != ready || hasReadyModel && !readyIsShown;
        /// <summary>Lane B19: the layers' texture animations take the frames the game shows (nothing in a room without them).</summary>
        internal void Animate(FFXU.Interop.FfxGame game, long decoded, long update, bool held) =>
            _animations?.Tick(game, decoded, update, held, _lib?.TextureRequests);
        internal void Dispose() { _animations?.Dispose(); _animations = null; }
        internal void Load(ClassicLibrary lib, Transform parent, string level, CancellationToken cancel)
        {
            _lib = lib;
            if (_wanted != level)
            {
                _wanted = level; _ready = "";
                if (_readyModel != null && _readyModel != _model) UnityEngine.Object.Destroy(_readyModel.Root);
                _readyModel = null;
            }
            if (_task?.IsCompleted == true)
            {
                var result = _task.IsCompletedSuccessfully ? _task.Result : null;
                if (_pending == level) { _readyModel = result; _ready = level; }
                else if (result != null) UnityEngine.Object.Destroy(result.Root);
                _task = null;
            }
            if (level == _ready || _task != null) return;
            if (!level.StartsWith("/map/", StringComparison.Ordinal) || lib.Failed("map2d", level)) { _ready = level; return; }
            var asset = lib.Load("map2d", level, quiet: true);
            if (asset?.IsCompleted != true) return;
            if (asset.IsCompletedSuccessfully && asset.Result is { } a)
            { _pending = level; _task = a.Instantiate(parent, cancel); }
            else _ready = level;
        }
        internal void Show(string level)
        {
            if (level == _shown && (_readyModel == null || _readyModel == _model)) return;
            if (_model != null) UnityEngine.Object.Destroy(_model.Root);
            // the materials are the import's and outlive the model: they get their own textures back
            _animations?.Dispose(); _animations = null;
            _shown = level; _layers.Clear(); _map = -1;
            _model = level == _ready ? _readyModel : null;
            if (_model == null) return;
            _model.Root.SetActive(true);
            foreach (var part in _model.Parts)
            {
                var match = LayerName.Match(part.Renderer.name);
                if (!match.Success) continue;
                part.Renderer.bounds = new Bounds(Vector3.zero, Vector3.one * 2e6f);
                // each layer's blend and depth write by its effect variant (gd-ffx's FixLayers)
                foreach (var mat in part.Renderer.sharedMaterials)
                    if (mat != null) ClassicMaterials.LayerVariant(mat, mat.name, GameHost.Instance?.Game);
                _layers.Add((part.Renderer, int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), part.Mesh.bounds.center.z));
            }
            _layers.Sort((a,b) => b.Depth.CompareTo(a.Depth));
            if (_lib != null) _animations = TextureAnimations.Load(_lib, "map2d", level);
        }
        internal void Tick(Snapshot s, float far, GameStateView.CameraFrame c)
        {
            if (_ready == _shown && _readyModel != null && _readyModel != _model) Show(_shown);
            if (_layers.Count == 0) return;
            if (_map != s.World.Map)
            {
                _map = s.World.Map;
                bool atc = Array.IndexOf(BlendedMaps, _map) < 0;
                for (int i = 0; i < _layers.Count; i++)
                    foreach (var mat in _layers[i].Renderer.sharedMaterials) ClassicMaterials.LayerPass(mat, atc, 2501 + i);
            }
            Shader.SetGlobalFloat("_ffx_layer_far", far * .99f);
            Shader.SetGlobalVector("_ffx_layer_window", c.Squeezed
                ? new Vector4(.33333337f - 2*c.Pan,4f/3,c.Shift.x,c.Shift.y) : new Vector4(0,1,c.Shift.x,c.Shift.y));
            var live = s.Layers.Valid ? s.Layers : null;
            foreach (var (r, scene, id, _) in _layers)
            {
                bool shown = true;
                if (live != null)
                    foreach (var e in live.Entries) if (e.Scene == scene && e.Id == id) shown = e.Shown;
                r.enabled = shown && scene == (live?.Scene ?? 0) && (live?.Drawn ?? true);
            }
        }
    }
}
