// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicLibrary.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: share glTFast imports, instantiate on the main thread.
#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using FFXU.Interop;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    public sealed class ClassicLibrary : IDisposable
    {
        public const float MapScale = 10;
        private readonly FfxGame _game;
        private readonly Dictionary<(string, string), string> _paths = new();
        private readonly HashSet<(string, string)> _pending = new(), _errors = new(), _quiet = new();
        private readonly Dictionary<(string, string), Task<Asset?>> _assets = new();
        private readonly CancellationTokenSource _cancel = new();
        private readonly TextureFetcher _textures;
        internal TextureFetcher TextureRequests => _textures;
        /// <summary>The textures this library reads as it loads a model (B8's loading screen lists them). Main thread.</summary>
        internal Setup.LoadLog Log { get; } = new();
        public bool Open { get; }
        public (int Ready, int Failed, int Waiting) Counts => (_paths.Count, _errors.Count, _pending.Count);

        public ClassicLibrary(FfxGame game, string gameDir, string cacheDir)
        {
            _game = game;
            _textures = new TextureFetcher(game);
            Open = game.ClassicOpen(gameDir, cacheDir);
        }

        public void Poll()
        {
            _textures.Poll();
            if (_pending.Count == 0) return;
            foreach (var d in _game.ClassicFinished())
            {
                var key = (d.kind, d.name);
                _pending.Remove(key);
                if (!string.IsNullOrEmpty(d.path))
                {
                    _paths[key] = d.path;
                    if (d.kind == "map") Debug.Log($"ffx: classic map {d.name} imported at {Time.realtimeSinceStartupAsDouble:F2}s");
                }
                else
                {
                    _errors.Add(key);
                    if (!_quiet.Contains(key)) Debug.LogWarning($"ffx: classic {d.kind} {d.name}: {d.error}");
                }
            }
        }
        public string? Path(string kind, string name, bool quiet = false)
        {
            var key = (kind, name);
            if (_paths.TryGetValue(key, out var path)) return path;
            if (!Open || _errors.Contains(key) || !_pending.Add(key)) return null;
            if (quiet) _quiet.Add(key);
            if (!_game.ClassicRequest(kind, name)) { _pending.Remove(key); _errors.Add(key); }
            return null;
        }
        public bool Failed(string kind, string name) => _errors.Contains((kind, name));

        /// <summary>The loaded model <c>kind name</c> if this library already holds it; never starts an import (B8's showcase).</summary>
        internal Asset? Held(string kind, string name) =>
            _assets.TryGetValue((kind, name), out var task) && task.IsCompletedSuccessfully ? task.Result : null;

        internal Task<Asset?>? Load(string kind, string name, bool quiet = false)
        {
            var key = (kind, name);
            if (_assets.TryGetValue(key, out var task)) return task;
            var path = Path(kind, name, quiet);
            if (path == null) return null;
            return _assets[key] = LoadFile(path, kind, name, _cancel.Token);
        }

        /// <summary>
        /// Drops a loaded map's import (its meshes, textures and materials) once no instance of it
        /// is shown or kept (gd-ffx frees a map's scene with its resources when it is dropped). The
        /// characters' imports stay: their models are pooled across maps.
        /// </summary>
        internal void Unload(string kind, string name)
        {
            var key = (kind, name);
            if (!_assets.TryGetValue(key, out var task) || !task.IsCompleted) return;
            _assets.Remove(key);
            if (task.IsCompletedSuccessfully) task.Result?.Dispose();
        }

        private async Task<Asset?> LoadFile(string path, string kind, string name, CancellationToken cancel)
        {
            GltfImport? import = null;
            Asset? asset = null;
            string?[] names = Array.Empty<string?>();
            // the screen lists Unity's read of the model too (its glTF and pictures), after the native import
            Log.Note(kind, name, "running");
            double began = Time.realtimeSinceStartupAsDouble;
            try
            {
                var extras = await Task.Run(() => GltfExtras.Read(path), cancel);
                names = TextureNames(extras, kind, name);
                foreach (var n in names) if (n != null) Log.Note("texture", n, "asked");
                import = new GltfImport();
                if (!await import.Load(new Uri(path), new ImportSettings { NodeNameMethod = NameImportMethod.Original }, cancel))
                    throw new InvalidDataException("glTFast could not load the model");
                asset = new Asset(import, extras, kind, name, _textures);
                using var file = new BinaryReader(File.OpenRead(path));
                for (int i = 0; i < extras.TextureImages.Length; i++)
                {
                    var image = extras.TextureImages[i];
                    if (image < 0 || image >= extras.Images.Length || extras.ImageBytes(file, image) is not { } png) { Note(names, i, "failed"); continue; }
                    Note(names, i, "running");
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
                    if (!ImageConversion.LoadImage(tex, png, true)) { UnityEngine.Object.Destroy(tex); Note(names, i, "failed"); continue; }
                    Note(names, i, "done");
                    var source = import.GetTexture(i);
                    if (source != null) { tex.wrapModeU = source.wrapModeU; tex.wrapModeV = source.wrapModeV; tex.filterMode = source.filterMode; }
                    tex.anisoLevel = 4;
                    asset.Textures.Add(i, tex);
                    if (i % 8 == 7) await Awaitable.NextFrameAsync(cancel);
                }
                Log.Note(kind, name, "done");
                if (kind == "map")
                    Debug.Log($"ffx: classic map {name} read in {Time.realtimeSinceStartupAsDouble - began:F2}s ({asset.Textures.Count} textures) at {Time.realtimeSinceStartupAsDouble:F2}s");
                return asset;
            }
            catch (Exception e)
            {
                // the textures not read are not coming
                for (int i = 0; i < names.Length; i++) if (names[i] is { } n && Log.Unfinished("texture", n)) Log.Note("texture", n, "failed");
                Log.Note(kind, name, "failed");
                if (asset != null) asset.Dispose(); else import?.Dispose();
                if (e is not OperationCanceledException) Debug.LogError($"ffx: cannot load classic {kind} {name}: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Each glTF texture's game path for the loading screen: a material's base texture path (its first
        /// <c>ffx_textures</c> entry), else the model's name and the texture's number.
        /// </summary>
        private static string?[] TextureNames(GltfExtras extras, string kind, string name)
        {
            var names = new string?[extras.TextureImages.Length];
            for (int m = 0; m < extras.Materials.Length && m < extras.BaseTextures.Length; m++)
            {
                int t = extras.BaseTextures[m];
                if (t < 0 || t >= names.Length || names[t] != null) continue;
                foreach (var texture in extras.Materials[m].Textures.Values) { names[t] = texture; break; }
            }
            for (int t = 0; t < names.Length; t++) names[t] ??= $"{(kind == "chr" ? "chr/" : "")}{name.Trim('/')}/texture {t}";
            return names;
        }

        private void Note(string?[] names, int index, string state)
        {
            if (index < names.Length && names[index] is { } n) Log.Note("texture", n, state);
        }

        internal sealed class Asset : IDisposable
        {
            private readonly GltfImport _import;
            private readonly GltfExtras _extras;
            private readonly string _kind, _name;
            private readonly TextureFetcher _fetch;
            private readonly Dictionary<(int, long), Material> _materials = new();
            internal readonly Dictionary<int, Texture2D> Textures = new();
            internal Asset(GltfImport import, GltfExtras extras, string kind, string name, TextureFetcher fetch)
            { _import = import; _extras = extras; _kind = kind; _name = name; _fetch = fetch; }

            private Material MaterialFor(int index, long order)
            {
                if (_kind != "map") order = 0;
                if (_materials.TryGetValue((index, order), out var m)) return m;
                bool valid = index >= 0 && index < _extras.Materials.Length;
                var x = valid ? _extras.Materials[index] : new MaterialExtras();
                Textures.TryGetValue(valid ? _extras.BaseTextures[index] : -1, out var tex);
                m = ClassicMaterials.Apply(x, tex, order, _kind == "chr", _kind == "map2d");
                Looks.ShadowSettings.Material(m, _kind); // lane R7: casts and receives (Remastered only)
                if (ClassicMaterials.IsWater(x)) _fetch.BindWater(m, x, _name);
                return _materials[(index, order)] = m;
            }

            /// <summary>Lane B19: adds the materials made so far for glTF material <paramref name="index"/> (a 3D map has one per render order).</summary>
            internal void MaterialsOf(int index, List<Material> into)
            {
                foreach (var made in _materials) if (made.Key.Item1 == index) into.Add(made.Value);
            }

            internal async Task<Instance?> Instantiate(Transform parent, CancellationToken cancel)
            {
                var root = new GameObject(_kind + " " + _name);
                root.SetActive(false);
                root.transform.SetParent(parent, false);
                var result = new Instance(root);
                var inst = new GameObjectInstantiator(_import, root.transform, settings: new InstantiationSettings {
                    Mask = GLTFast.ComponentType.Mesh, SceneObjectCreation = SceneObjectCreation.Never,
                    SkinUpdateWhenOffscreen = true
                });
                inst.MeshAdded += (go, node, name, mesh, joints, jointRoot, weights, number) => {
                    var r = go.GetComponent<Renderer>();
                    var meta = _extras.Meshes[mesh.meshIndex];
                    // lane B110: stray Maya primitives and shadow-only blockers with no COLOR_0 vertex stream under
                    // D3D11 alpha-to-coverage draw 0 pixels in the game; suppress them in both looks and keep them out
                    // of Parts so colliders, foliage and shadows do not see them.
                    if (_kind == "map" && mesh.materialIndices.Length > 0 && mesh.mesh != null
                        && !mesh.mesh.HasVertexAttribute(VertexAttribute.Color))
                    {
                        bool allInvisible = true;
                        for (int i = 0; i < mesh.materialIndices.Length; i++)
                        {
                            int mi = mesh.materialIndices[i];
                            if (mi < 0 || mi >= _extras.Materials.Length
                                || !ClassicMaterials.IsUncoloredAlphaToCoverage(false, _extras.Materials[mi]))
                            {
                                allInvisible = false;
                                break;
                            }
                        }
                        if (allInvisible)
                        {
                            r.forceRenderingOff = true;
                            r.shadowCastingMode = ShadowCastingMode.Off;
                            return;
                        }
                    }
                    var mats = new Material[mesh.materialIndices.Length];
                    long order = ClassicMaterials.EffectiveRenderOrder(meta.RenderOrder ?? 0, meta.DobjKind ?? 0);
                    for (int i = 0; i < mats.Length; i++) mats[i] = MaterialFor(mesh.materialIndices[i], order);
                    r.sharedMaterials = mats;
                    if (_kind == "chr") Effects.ClothView.Bind(result, r, meta, mats, _extras.Cloth[mesh.meshIndex], mesh.primitiveIndices);
                    Looks.ShadowSettings.Renderer(r, _kind, meta.ObjId); // lane R7: casters (Remastered only)
                    // lane B22: each submesh's game model id (submesh i is primitive primitiveIndices[i])
                    var ids = mesh.meshIndex < _extras.PrimitiveModelIds.Length ? _extras.PrimitiveModelIds[mesh.meshIndex] : Array.Empty<int>();
                    var submeshModels = new int[mesh.primitiveIndices.Length];
                    for (int i = 0; i < submeshModels.Length; i++)
                    {
                        int p = mesh.primitiveIndices[i];
                        submeshModels[i] = p >= 0 && p < ids.Length ? ids[p] : -1;
                    }
                    result.Parts.Add(new Part(r, mesh.mesh, meta, node, number, submeshModels));
                };
                try
                {
                    if (await _import.InstantiateMainSceneAsync(inst, cancel)) return result;
                }
                catch (OperationCanceledException) { }
                catch (Exception e) { Debug.LogError($"ffx: cannot instantiate classic {_name}: {e.Message}"); }
                result.DisposeCloth();
                UnityEngine.Object.Destroy(root);
                return null;
            }
            public void Dispose()
            {
                foreach (var m in _materials.Values) UnityEngine.Object.Destroy(m);
                foreach (var t in Textures.Values) UnityEngine.Object.Destroy(t);
                _import.Dispose();
            }
        }
        internal sealed class Instance
        {
            public readonly GameObject Root;
            public readonly List<Part> Parts = new();
            internal readonly List<Effects.ClothView.Binding> Cloth = new();
            public Instance(GameObject root) => Root = root;
            internal void DisposeCloth() => Effects.ClothView.Unbind(Cloth);
        }
        internal readonly struct Part
        {
            public readonly Renderer Renderer;
            public readonly Mesh Mesh;
            public readonly MeshExtras Meta;
            public readonly uint Node;
            public readonly int Number;
            /// <summary>Lane B22: each submesh's game model id (-1 none): the game hides a character's parts by model.</summary>
            public readonly int[] SubmeshModels;
            public Part(Renderer renderer, Mesh mesh, MeshExtras meta, uint node, int number, int[]? submeshModels = null)
            { Renderer = renderer; Mesh = mesh; Meta = meta; Node = node; Number = number; SubmeshModels = submeshModels ?? Array.Empty<int>(); }
        }
        public void Dispose()
        {
            _cancel.Cancel();
            foreach (var task in _assets.Values)
                if (task.IsCompletedSuccessfully) task.Result?.Dispose();
            _textures.Dispose();
            _cancel.Dispose();
        }
    }
}
