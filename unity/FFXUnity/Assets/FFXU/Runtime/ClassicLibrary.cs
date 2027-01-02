// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicLibrary.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: share glTFast imports, instantiate on the main thread.
#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using FFXU.Runtime.Looks.Hair;
using GLTFast;
using GLTFast.Addons;
using GLTFast.Logging;
using GLTFast.Materials;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    public sealed partial class ClassicLibrary : IDisposable
    {
        public const float MapScale = 10;
        private readonly FfxGame _game;
        private readonly Dictionary<(string, string), string> _paths = new();
        private readonly HashSet<(string, string)> _pending = new(), _errors = new(), _quiet = new();
        private readonly Dictionary<(string, string), Task<Asset?>> _assets = new();
        private readonly CancellationTokenSource _cancel = new();
        private readonly TextureFetcher _textures;
        private bool _disposed;
        internal TextureFetcher TextureRequests => _textures;
        /// <summary>The textures this library reads as it loads a model (B8's loading screen lists them). Main thread.</summary>
        internal Setup.LoadLog Log { get; } = new();
        /// <summary>Optional diagnostics hook for map load stages (null outside self-checks).</summary>
        internal static Action<string, string, string>? MapTrace;
        private static readonly bool LogTexSizes = GameSettings.Flag("log-tex-sizes");
        public bool Open { get; }
        public (int Ready, int Failed, int Waiting) Counts => (_paths.Count, _errors.Count, _pending.Count);

        public ClassicLibrary(FfxGame game, string gameDir, string cacheDir)
        {
            _game = game;
            _textures = new TextureFetcher(game);
            Open = game.ClassicOpen(gameDir, cacheDir);
        }

        /// <summary>EditMode tests: a library that holds assets without opening the game archive.</summary>
        internal static ClassicLibrary ForTest() => new(test: true);

        private ClassicLibrary(bool test)
        {
            if (!test) throw new InvalidOperationException("test library");
            _game = null!;
            _textures = new TextureFetcher(null!);
        }

        /// <summary>EditMode tests: the library already holds <paramref name="asset"/> (a completed load).</summary>
        internal void HoldForTest(string kind, string name, Asset asset) =>
            _assets[(kind, name)] = Task.FromResult<Asset?>(asset);

        internal bool Disposed => _disposed;

        /// <summary>
        /// Lane B246: steps every loaded model's hair job. A job an instance is waiting for goes first and has the
        /// frame's share (<see cref="Looks.Hair.HairPrepBudget"/>); one nobody waits for is stepped after it, with
        /// what is left.
        /// </summary>
        private void PollHair()
        {
            if (_assets.Count == 0) return;
            for (int pass = 0; pass < 2; pass++)
                foreach (var pair in _assets.Values)
                    if (pair.IsCompletedSuccessfully && pair.Result != null) pair.Result.PollHair(backgroundPass: pass == 1);
        }

        public void Poll()
        {
            _textures.Poll();
            PollHair();
            if (_pending.Count == 0) return;
            foreach (var d in _game.ClassicFinished())
            {
                var key = (d.kind, d.name);
                _pending.Remove(key);
                if (!string.IsNullOrEmpty(d.path))
                {
                    _paths[key] = d.path;
                    if (d.kind == "map")
                    {
                        Debug.Log($"ffx: classic map {d.name} imported at {Time.realtimeSinceStartupAsDouble:F2}s");
                        MapTrace?.Invoke("imported", d.name, d.path);
                    }
                }
                else
                {
                    _errors.Add(key);
                    if (!_quiet.Contains(key)) Debug.LogWarning($"ffx: classic {d.kind} {d.name}: {d.error}");
                    // review (B302): an FFX-2 swap whose model failed falls back to the FFX model everywhere
                    if (d.kind == "chr") Looks.ModelDetail.ModelDetailSettings.MarkX2Failed(d.name);
                }
            }
        }
        public string? Path(string kind, string name, bool quiet = false)
        {
            var key = (kind, name);
            if (_paths.TryGetValue(key, out var path)) return path;
            if (!Open || _errors.Contains(key) || !_pending.Add(key)) return null;
            if (quiet) _quiet.Add(key);
            if (kind == "map") MapTrace?.Invoke("import-request", name, "");
            if (!_game.ClassicRequest(kind, name))
            {
                _pending.Remove(key);
                _errors.Add(key);
                if (kind == "chr") Looks.ModelDetail.ModelDetailSettings.MarkX2Failed(name);
            }
            return null;
        }
        public bool Failed(string kind, string name) => _errors.Contains((kind, name));
        internal bool HasPath(string kind, string name) => _paths.ContainsKey((kind, name));
        internal bool HasPending(string kind, string name) => _pending.Contains((kind, name));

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
        /// As <see cref="Load"/>, but a copy the library does not hold (lane mp-fiends-host): it is the caller's to dispose, and
        /// no other view of the same model loses its meshes and textures then. Null while the file is being made, and when it failed.
        /// </summary>
        internal Task<Asset?>? LoadOwn(string kind, string name, bool quiet = false) =>
            Path(kind, name, quiet) is { } path ? LoadFile(path, kind, name, _cancel.Token) : null;

        /// <summary>
        /// Drops a loaded map's import (its meshes, textures and materials) once no instance of it
        /// is shown or kept (gd-ffx frees a map's scene with its resources when it is dropped). The
        /// characters' imports stay: their models are pooled across maps. An instantiate still in
        /// flight keeps the import: disposing it under that await faults the room that is about to show.
        /// </summary>
        internal bool Unload(string kind, string name)
        {
            if (_disposed) return true;
            var key = (kind, name);
            if (!_assets.TryGetValue(key, out var task)) return true;
            if (!task.IsCompleted) return false;
            var asset = task.IsCompletedSuccessfully ? task.Result : null;
            if (asset is { Instantiating: > 0 }) return false;
            _assets.Remove(key);
            if (kind == "chr") GameStateView.UnregisterModelBounds(name);
            asset?.Dispose();
            return true;
        }

        /// <summary>Re-registers already-computed bind-pose bounds for every loaded character asset (zero recomputation).</summary>
        internal void RegisterLoadedActorBounds()
        {
            foreach (var kv in _assets)
            {
                if (kv.Key.Item1 != "chr") continue;
                if (kv.Value.IsCompletedSuccessfully && kv.Value.Result is { HasLocalBounds: true } asset)
                    GameStateView.RegisterModelBounds(kv.Key.Item2, asset.LocalBounds);
            }
        }

        private async Task<Asset?> LoadFile(string path, string kind, string name, CancellationToken cancel)
        {
            GltfImport? import = null;
            Asset? asset = null;
            string?[] names = Array.Empty<string?>();
            // the screen lists Unity's read of the model too (its glTF and pictures), after the native import
            Log.Note(kind, name, "running");
            double began = Time.realtimeSinceStartupAsDouble;
            if (kind == "map") MapTrace?.Invoke("read-start", name, "");
            try
            {
                var extras = await FrameWorkers.Run(() => GltfExtras.Read(path), cancel);
                names = TextureNames(extras, kind, name);
                foreach (var n in names) if (n != null) Log.Note("texture", n, "asked");
                var defer = new BudgetDeferAgent(kind == "map" || kind == "map2d" ? 0.014 : 0.004) { InlineDurationDefer = true };
                import = new GltfImport(deferAgent: defer, materialGenerator: NoopMaterialGenerator.Instance);
                import.AddImportAddonInstance(new ClassicTextureLoader(Log, names, extras.Images.Length));
                var settings = new ImportSettings
                {
                    NodeNameMethod = NameImportMethod.Original,
                    GenerateMipMaps = true,
                    AnisotropicFilterLevel = 4,
                };
                bool loaded;
                try
                {
                    loaded = await import.Load(new Uri(path), settings, cancel);
                }
                finally
                {
                    defer.InlineDurationDefer = false;
                }
                if (!loaded)
                    throw new InvalidDataException("glTFast could not load the model");
                int loadedTextures = 0;
                for (int i = 0; i < names.Length; i++)
                {
                    var tex = import.GetTexture(i);
                    bool has = tex != null;
                    if (has) loadedTextures++;
                    if (has && LogTexSizes)
                        Debug.Log($"ffxu tex-audit: unity classic {kind} {name} tex={names[i]} w={tex!.width} h={tex.height} mips={tex.mipmapCount}");
                    if (names[i] is { } n && Log.Unfinished("texture", n))
                        Log.Note("texture", n, has ? "done" : "failed");
                }
                asset = new Asset(import, extras, kind, name, _textures);
                asset.GlbPath = path;
                Log.Note(kind, name, "done");
                if (kind == "map")
                {
                    double took = Time.realtimeSinceStartupAsDouble - began;
                    Debug.Log($"ffx: classic map {name} read in {took:F2}s ({loadedTextures} textures) at {Time.realtimeSinceStartupAsDouble:F2}s");
                    MapTrace?.Invoke("read-done", name, $"{took:F3}s ({loadedTextures} textures)");
                }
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

        private sealed class BudgetDeferAgent : IDeferAgent
        {
            private readonly double _budgetSeconds;
            private int _frame = -1;
            private double _start;
            /// <summary>Lane B235: while true (<see cref="GltfImport.Load"/>), duration-predicted defers return false
            /// so glTFast parses GLB streams and JSON inline rather than calling <c>Task.Run</c> on the shared .NET
            /// thread pool (which stalls room reveal if the pool is filled). Per-frame <see cref="ShouldDefer()"/> and
            /// <see cref="BreakPoint()"/> still enforce the frame budget.</summary>
            internal bool InlineDurationDefer;

            internal BudgetDeferAgent(double budgetSeconds) => _budgetSeconds = budgetSeconds;

            private double Elapsed()
            {
                int f = Time.frameCount;
                double now = Time.realtimeSinceStartupAsDouble;
                if (f != _frame) { _frame = f; _start = now; }
                return now - _start;
            }

            public bool ShouldDefer() => Application.isPlaying && Elapsed() >= _budgetSeconds;
            public bool ShouldDefer(float duration) => !InlineDurationDefer && Application.isPlaying && Elapsed() + duration >= _budgetSeconds;
            public Task BreakPoint() => ShouldDefer() ? YieldOnce() : Task.CompletedTask;
            public Task BreakPoint(float duration) => (Application.isPlaying && Elapsed() + duration >= _budgetSeconds) ? YieldOnce() : Task.CompletedTask;

            private static async Task YieldOnce() => await Task.Yield();
        }

        private sealed class NoopMaterialGenerator : IMaterialGenerator
        {
            internal static readonly NoopMaterialGenerator Instance = new();
            public UnityEngine.Material GetDefaultMaterial(bool pointsSupport = false) => null!;
            public UnityEngine.Material GenerateMaterial(GLTFast.Schema.MaterialBase gltfMaterial, IGltfReadable gltf, bool pointsSupport = false) => null!;
            public void SetLogger(ICodeLogger logger) { }
        }

        private sealed class NoopTextureLoader : ImportAddonInstance, ITextureImageLoader
        {
            public override bool SupportsGltfExtension(string extensionName) => false;
            public override void Inject(GltfImportBase gltfImport) { }
            public override void Inject(IInstantiator instantiator) { }
            public override void Dispose() { }
            public bool IsAbleToLoad(GLTFast.Schema.TextureBase texture, out int imageIndex)
            {
                imageIndex = texture.source;
                return true;
            }
            public bool IsAbleToLoad(ReadOnlySpan<byte> data) => true;
            public Task<ImageResult> LoadImage(
                NativeArray<byte>.ReadOnly data,
                bool linear,
                bool readable,
                bool generateMipMaps,
                CancellationToken cancellationToken) => Task.FromResult(ImageResult.Null);
        }

        /// <summary>
        /// Lane B230: loads a cached GLB through the player's own <see cref="GltfImport"/> and <see cref="Asset"/>
        /// pipeline without decoding embedded PNGs, so EditMode tests see the player's renderer split and materials.
        /// </summary>
        internal static async Task<Asset?> LoadForTestAsync(string path, string kind, string name, CancellationToken cancel)
        {
            GltfImport? import = null;
            try
            {
                var extras = GltfExtras.Read(path);
                import = new GltfImport(deferAgent: new UninterruptedDeferAgent(), materialGenerator: NoopMaterialGenerator.Instance);
                import.AddImportAddonInstance(new NoopTextureLoader());
                var settings = new ImportSettings
                {
                    NodeNameMethod = NameImportMethod.Original,
                    GenerateMipMaps = false,
                };
                if (!await import.LoadGltfBinary(File.ReadAllBytes(path), new Uri(path), settings, cancel))
                {
                    import.Dispose();
                    return null;
                }
                var loaded = new Asset(import, extras, kind, name, null);
                loaded.GlbPath = path;
                return loaded;
            }
            catch
            {
                import?.Dispose();
                throw;
            }
        }

        private readonly struct DecodedImage
        {
            internal readonly int Width, Height;
            internal readonly byte[]? Rgba;
            /// <summary>Lane B459: the image's alpha histogram (256 counts), read on the decode worker.</summary>
            internal readonly int[]? Alphas;
            internal DecodedImage(int width, int height, byte[] rgba)
            { Width = width; Height = height; Rgba = rgba; Alphas = ClassicMaterials.AlphasOf(rgba); }
        }

        /// <summary>
        /// Lane B95: decodes embedded glTF PNGs once, in parallel on worker threads into linear RGBA32 textures,
        /// removing both glTFast's throwaway sRGB decode and the second main-thread ImageConversion pass.
        /// </summary>
        private sealed class ClassicTextureLoader : ImportAddonInstance, ITextureImageLoader
        {
            private readonly Setup.LoadLog _log;
            private readonly string?[] _names;
            private readonly int _imageCount;
            private readonly HashSet<int> _seenImages = new();
            private readonly Queue<string?> _loadNames = new();
            private int _probeIndex;

            internal ClassicTextureLoader(Setup.LoadLog log, string?[] names, int imageCount)
            {
                _log = log;
                _names = names;
                _imageCount = imageCount;
            }

            public override bool SupportsGltfExtension(string extensionName) => false;
            public override void Inject(GltfImportBase gltfImport) { }
            public override void Inject(IInstantiator instantiator) { }
            public override void Dispose() { }

            public bool IsAbleToLoad(GLTFast.Schema.TextureBase texture, out int imageIndex)
            {
                imageIndex = texture.source;
                int texIndex = _probeIndex++;
                if (imageIndex < 0 || imageIndex >= _imageCount) return false;
                if (_seenImages.Add(imageIndex))
                    _loadNames.Enqueue(texIndex < _names.Length ? _names[texIndex] : null);
                return true;
            }

            public bool IsAbleToLoad(ReadOnlySpan<byte> data) => false;

            public async Task<ImageResult> LoadImage(
                NativeArray<byte>.ReadOnly data,
                bool linear,
                bool readable,
                bool generateMipMaps,
                CancellationToken cancellationToken)
            {
                string? texName = _loadNames.Count > 0 ? _loadNames.Dequeue() : null;
                if (texName != null) _log.Note("texture", texName, "running");
                byte[] bytes = data.AsReadOnlySpan().ToArray();
                var decoded = await FrameWorkers.Run(() =>
                {
                    if (PngDecoder.TryDecodeRgbaBottomUp(bytes, out int w, out int h, out byte[] rgba))
                        return new DecodedImage(w, h, rgba);
                    return default;
                }, cancellationToken);

                if (cancellationToken.IsCancellationRequested)
                {
                    if (texName != null) _log.Note("texture", texName, "failed");
                    return ImageResult.Null;
                }

                Texture2D? tex;
                bool ok;
                if (decoded.Rgba != null)
                {
                    var flags = TextureCreationFlags.DontUploadUponCreate | TextureCreationFlags.DontInitializePixels;
                    if (generateMipMaps) flags |= TextureCreationFlags.MipChain;
                    tex = new Texture2D(decoded.Width, decoded.Height, GraphicsFormat.R8G8B8A8_UNorm, flags);
                    try
                    {
                        tex.SetPixelData(decoded.Rgba, 0);
                        tex.Apply(generateMipMaps, !readable);
                        if (decoded.Alphas != null) ClassicMaterials.NoteAlphas(tex, decoded.Alphas);
                        ok = true;
                    }
                    catch
                    {
                        UnityEngine.Object.Destroy(tex);
                        throw;
                    }
                }
                else
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, generateMipMaps, true);
                    ok = ImageConversion.LoadImage(tex, bytes, !readable);
                    if (!ok) { UnityEngine.Object.Destroy(tex); tex = null; }
                }

                if (texName != null) _log.Note("texture", texName, ok ? "done" : "failed");
                return ok && tex != null ? new ImageResult(tex, isYFlipped: false) : ImageResult.Null;
            }
        }

        internal sealed partial class Asset : IDisposable
        {
            /// <summary>The model's glb file (lane B247: its rig map lies beside it).</summary>
            internal string? GlbPath;
            private readonly GltfImport? _import;
            private readonly GltfExtras _extras;
            private readonly string _kind, _name;
            private readonly TextureFetcher? _fetch;
            private readonly Dictionary<(int, long), UnityEngine.Material> _materials = new();
            // lane B225: per glTF material its rank among the model's cards (blended soft-edge materials), -1 when none
            private int[]? _cardRanks;
            private int _cardCount;
            // lane B116: cached per-source-mesh smooth-hands and swapped-c10x draped-cloth meshes (owned by Asset).
            private readonly Dictionary<Mesh, Mesh> _smoothedMeshes = new();
            private readonly Dictionary<Mesh, Task<Mesh?>> _smoothingTasks = new();
            private readonly Dictionary<Mesh, Mesh> _drapedMeshes = new();
            // lane B185: cached per-target-mesh remastered party hair UV4/UV5 clones (owned by Asset).
            private readonly Dictionary<Mesh, (Mesh Mesh, Looks.Hair.PartyHairMeshInfo? Info)> _hairMeshes = new();
            private readonly Dictionary<(Mesh Primary, bool Swapped, bool Smooth),
                (int Part, Mesh Mesh, int[] Slots, HashSet<int> Acquired, Looks.Hair.HairStrandSet? Strands)[]> _hairSurfaces = new();
            private readonly CancellationTokenSource _assetCancel = new();
            private bool _disposed;
            // An abandoned instantiate must not dispose this import while another Instantiate is in the await,
            // or after a newer one has started (its generation moved).
            private int _instantiating, _instantiateGeneration;
            internal int Instantiating => _instantiating;
            internal int InstantiateGeneration => _instantiateGeneration;
            internal bool Disposed => _disposed;

            /// <summary>EditMode tests: an instantiate is in flight, as <see cref="Instantiate"/> counts one.</summary>
            internal void NoteInstantiateForTest(int delta)
            {
                if (delta > 0) { _instantiateGeneration += delta; _instantiating += delta; }
                else _instantiating = Math.Max(0, _instantiating + delta);
            }
            // lane B231: bind-pose extent in actor-root space (after FlipXY Euler(0,0,180), unit root scale), computed once per chr asset
            private bool _boundsComputed, _hasLocalBounds;
            private Bounds _localBounds;
            internal bool HasLocalBounds => _hasLocalBounds && !_disposed;
            internal Bounds LocalBounds => _localBounds;
            internal Asset(GltfImport? import, GltfExtras extras, string kind, string name, TextureFetcher? fetch)
            { _import = import; _extras = extras; _kind = kind; _name = name; _fetch = fetch; }
            internal Asset(GltfExtras extras, string kind, string name) : this(null, extras, kind, name, null) { }

            /// <summary>
            /// Lane B225: the model's cards ranked in model order, each after the one before it in the draw order
            /// (<see cref="ClassicMaterials.IsOrderedCard"/>: lenses are not counted, they draw at 3100 as before).
            /// </summary>
            private int CardRank(int index, out int count)
            {
                if (_cardRanks == null)
                {
                    _cardRanks = new int[_extras.Materials.Length];
                    for (int i = 0; i < _cardRanks.Length; i++)
                        _cardRanks[i] = ClassicMaterials.IsOrderedCard(_extras.Materials[i]) ? _cardCount++ : -1;
                }
                count = _cardCount;
                return index >= 0 && index < _cardRanks.Length ? _cardRanks[index] : -1;
            }

            /// <summary>Lane B227: the glTF materials that only hair submeshes draw with (set once the hair weights are
            /// prepared); their shadow caster is off.</summary>
            private readonly HashSet<int> _hairMaterials = new();

            /// <summary>
            /// Lane B227: an asset-owned copy of a material that hair and non-hair submeshes of one renderer draw with, for
            /// the hair submeshes alone (<see cref="StopHairCasting(SkinnedMeshRenderer, int[], int[])"/>); destroyed with
            /// the other materials.
            /// </summary>
            private readonly Dictionary<int, UnityEngine.Material> _hairCopies = new();

            internal UnityEngine.Material MaterialFor(int index, long order)
            {
                if (_kind != "map") order = 0;
                if (_materials.TryGetValue((index, order), out var m)) return m;
                bool valid = index >= 0 && index < _extras.Materials.Length;
                bool hair = _hairMaterials.Contains(index);
                var x = valid ? _extras.Materials[index] : new MaterialExtras();
                int texIndex = valid && index < _extras.BaseTextures.Length ? _extras.BaseTextures[index] : -1;
                var tex = texIndex >= 0 ? _import?.GetTexture(texIndex) : null;
                int rank = -1, cards = 0;
                if (_kind == "chr") rank = CardRank(index, out cards);
                m = ClassicMaterials.Apply(x, tex, order, _kind == "chr", _kind == "map2d", rank, cards);
                // lane R7: casts and receives (Remastered only); a character's cards (B225 review) cast with their body
                // and take the shadow with it. Hair keeps that state: the caster pass alone goes, one line below, so a
                // hair material made after the hair was analysed ends as one MarkHairMaterials finds (review).
                Looks.ShadowSettings.Material(m, _kind, valid && ClassicMaterials.IsOrderedCard(x));
                // lane B227: a material only hair draws with stops casting as a whole, opaque submeshes too
                if (hair && !Looks.ShadowSettings.CastsCard(true, true)) m.SetShaderPassEnabled("ShadowCaster", false);
                if (ClassicMaterials.IsWater(x)) _fetch?.BindWater(m, x, _name);
                return _materials[(index, order)] = m;
            }

            /// <summary>
            /// Lane B19 / B230: adds the materials made so far for glTF material <paramref name="index"/> (a 3D map has
            /// one per render order; a shared character material whose hair submeshes took <see cref="HairCopy"/> adds
            /// that copy too so texture animations drive both).
            /// </summary>
            internal void MaterialsOf(int index, List<UnityEngine.Material> into)
            {
                foreach (var made in _materials) if (made.Key.Item1 == index) into.Add(made.Value);
                if (_hairCopies.TryGetValue(index, out var hairCopy)) into.Add(hairCopy);
            }

            internal async Task<Instance?> Instantiate(
                Transform parent,
                CancellationToken cancel,
                bool drapeCloth = false,
                ClothRetargetMap? clothRetarget = null,
                bool waitHair = true,
                bool prewarm = false)
            {
                if (_import == null || _disposed) return null;
                _instantiateGeneration++;
                _instantiating++;
                try
                {
                    return await InstantiateBody(parent, cancel, drapeCloth, clothRetarget, waitHair, prewarm);
                }
                finally { _instantiating--; }
            }

            private async Task<Instance?> InstantiateBody(
                Transform parent,
                CancellationToken cancel,
                bool drapeCloth,
                ClothRetargetMap? clothRetarget,
                bool waitHair,
                bool prewarm)
            {
                if (_import == null || _disposed) return null;
                var root = new GameObject(_kind + " " + _name);
                root.SetActive(false);
                root.transform.SetParent(parent, false);
                var result = new Instance(root, this, drapeCloth, clothRetarget) { BackgroundHair = prewarm };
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
                    var mats = new UnityEngine.Material[mesh.materialIndices.Length];
                    long order = ClassicMaterials.EffectiveRenderOrder(meta.RenderOrder ?? 0, meta.DobjKind ?? 0);
                    for (int i = 0; i < mats.Length; i++) mats[i] = MaterialFor(mesh.materialIndices[i], order);
                    r.sharedMaterials = mats;
                    var clothSurfaces = mesh.meshIndex < _extras.Cloth.Length ? _extras.Cloth[mesh.meshIndex] : Array.Empty<Effects.ClothView.Surface>();
                    if (_kind == "chr")
                    {
                        Effects.ClothView.Bind(result, r, meta, mats, clothSurfaces, mesh.primitiveIndices);
                        if (clothRetarget != null && clothRetarget.DisplacementTargets.Count > 0)
                            Effects.ClothView.BindDisplacement(result, r, meta, mats, mesh.meshIndex, mesh.primitiveIndices, clothRetarget);
                    }
                    Looks.ShadowSettings.Renderer(r, _kind, meta.ObjId); // lane R7: casters (Remastered only)
                    // lane B22: each submesh's game model id (submesh i is primitive primitiveIndices[i])
                    var ids = mesh.meshIndex < _extras.PrimitiveModelIds.Length ? _extras.PrimitiveModelIds[mesh.meshIndex] : Array.Empty<int>();
                    var submeshModels = new int[mesh.primitiveIndices.Length];
                    for (int i = 0; i < submeshModels.Length; i++)
                    {
                        int p = mesh.primitiveIndices[i];
                        submeshModels[i] = p >= 0 && p < ids.Length ? ids[p] : -1;
                    }
                    bool[]? clothMask = null;
                    if (_kind == "chr" && clothSurfaces.Length > 0)
                    {
                        clothMask = new bool[mesh.primitiveIndices.Length];
                        for (int i = 0; i < mesh.primitiveIndices.Length; i++)
                        {
                            int pi = mesh.primitiveIndices[i];
                            if (pi >= 0 && pi < clothSurfaces.Length && clothSurfaces[pi].Count > 0)
                                clothMask[i] = true;
                        }
                    }
                    result.Parts.Add(new Part(r, mesh.mesh, meta, node, number, submeshModels, clothMask, mesh.meshIndex, mesh.primitiveIndices, mesh.materialIndices));
                };
                try
                {
                    bool ok = await _import.InstantiateMainSceneAsync(inst, cancel);
                    // Dispose may have dropped the import during the await. Do not touch it again.
                    if (ok && !_disposed && !cancel.IsCancellationRequested)
                    {
                        if (_kind == "chr")
                        {
                            if (!_boundsComputed)
                            {
                                _boundsComputed = true;
                                _hasLocalBounds = TryComputeActorLocalBounds(result, out _localBounds);
                            }
                            result.HasLocalBounds = _hasLocalBounds;
                            result.LocalBounds = _localBounds;
                            if (_hasLocalBounds)
                                GameStateView.RegisterModelBounds(_name, _localBounds);
                        }
                        if (_kind == "chr" && !LiveLook.ClassicOnly)
                            await PrepareInstanceMeshesAsync(result, ModelDetailSettings.SmoothHandsEnabled, drapeCloth, waitHair, cancel);
                        if (!_disposed && !cancel.IsCancellationRequested) return result;
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception e) { Debug.LogError($"ffx: cannot instantiate classic {_name}: {e.Message}"); }
                result.DisposeCloth();
                CoreUtils.Destroy(root);
                return null;
            }

            /// <summary>
            /// Ensures smooth-hands meshes (built once per source mesh on a worker thread) and optional draped-cloth
            /// meshes (for swapped high-detail field models) are ready and bound to <paramref name="instance"/>.
            /// Lane B246: with <paramref name="waitHair"/>, the rebuilt hair too (<see cref="WaitHairAsync"/>); without
            /// it the instance is returned on the plain meshes and takes its hair when it is ready.
            /// </summary>
            internal async Task PrepareInstanceMeshesAsync(Instance instance, bool wantSmooth, bool drapeCloth, bool waitHair, CancellationToken cancel)
            {
                if (_disposed) return;
                bool eligible = ModelDetailSettings.ShouldSmoothModel(_kind, _name);
                if (wantSmooth && eligible)
                {
                    for (int i = 0; i < instance.Parts.Count; i++)
                    {
                        var part = instance.Parts[i];
                        if (part.Mesh == null || part.Renderer is not SkinnedMeshRenderer skin) continue;
                        await EnsureSmoothedAsync(part.Mesh, skin, part.ClothSubmeshes, cancel);
                    }
                }
                if (_disposed || cancel.IsCancellationRequested || instance.Root == null) return;
                // Lane B258: for models without a hair profile, run garment rebinding on a worker before applying
                // (hair-profile models run garments inside HairSource.SolvePart on the hair worker).
                if (!HasHairProfile && !SyncHairPath && GarmentsWanted())
                {
                    bool curSmooth = ModelDetailSettings.SmoothHandsEnabled;
                    for (int i = 0; i < instance.Parts.Count; i++)
                    {
                        var part = instance.Parts[i];
                        if (part.Mesh == null || part.ClothSubmeshes == null || part.Renderer is not SkinnedMeshRenderer skin) continue;
                        Mesh baseMesh = part.Mesh;
                        if (curSmooth && eligible && _smoothedMeshes.TryGetValue(part.Mesh, out var sm)) baseMesh = sm;
                        bool wantSwappedMesh = drapeCloth && (part.ClothSubmeshes != null
                            || (instance.ClothRetarget != null && instance.ClothRetarget.DisplacementTargets.Count > 0));
                        Mesh target = wantSwappedMesh
                            ? GetOrCreateDraped(baseMesh, part.ClothSubmeshes, part.MeshIndex, part.PrimitiveIndices, instance.ClothRetarget)
                            : baseMesh;
                        await EnsureGarmentAsync(target, skin, instance, cancel);
                    }
                }
                if (_disposed || cancel.IsCancellationRequested || instance.Root == null) return;
                // Re-read SmoothHandsEnabled after awaiting worker work so a live toggle or F7 mid-load is honored.
                ApplyInstanceMeshes(instance, ModelDetailSettings.SmoothHandsEnabled, drapeCloth);
                await WaitHairAsync(instance, ModelDetailSettings.SmoothHandsEnabled, drapeCloth, waitHair, cancel);
            }

            internal bool WantsHairSurface => _kind == "chr" && PartyHairSettings.Enabled
                && PartyHairProfile.ForModel(_name) is { } profile && HairSurface.Supports(profile)
                && PartyHairSettings.Includes(profile) && !(BuildFlavor.IsDev && GameSettings.Flag("hair-old-surface"));

            /// <summary>
            /// The synchronous path (lane B245), kept as the reference for lane B246's worker path
            /// (<see cref="ApplyInstanceMeshes"/>; a dev player's <c>hair-sync</c> flag takes it): cached
            /// smooth/original (and draped) meshes, the hair weights, the shadow casters and the rebuilt sheets, all
            /// made on the main thread as they are first wanted. Returns true if every part's desired mesh was already
            /// cached; false if a background worker build was started (and will apply once done).
            /// </summary>
            internal bool ApplyInstanceMeshesSync(Instance instance, bool wantSmooth, bool drapeCloth)
            {
                if (_disposed || instance.Root == null) return true;
                ForgetHair(instance);
                bool eligible = ModelDetailSettings.ShouldSmoothModel(_kind, _name);
                var hairProfile = _kind == "chr" && !LiveLook.ClassicOnly ? Looks.Hair.PartyHairProfile.ForModel(_name) : null;
                bool allReady = true;
                instance.HairDraws = null;
                foreach (var item in instance.Cloth) item.HairSurface = false;
                instance.HairInfo = null;
                instance.HairRenderer = null;
                var partHairSubs = hairProfile != null ? new int[]?[instance.Parts.Count] : null;
                bool anyHair = false;
                double drapedMs = 0;
                instance.HairSubmeshesByRenderer?.Clear();
                // Review B230: use the model-wide crown height (-Y is up) across all renderers so a lower-body
                // split renderer without head vertices cannot mistake a non-head displaced part for head hair.
                float? modelMinY = null;
                if (hairProfile != null && instance.ClothRetarget != null && instance.ClothRetarget.DisplacementTargets.Count > 0)
                {
                    float minY = float.MaxValue;
                    for (int i = 0; i < instance.Parts.Count; i++)
                    {
                        var m = instance.Parts[i].Mesh;
                        if (m != null && m.vertexCount > 0 && m.bounds.size.sqrMagnitude > 0f && m.bounds.min.y < minY)
                            minY = m.bounds.min.y;
                    }
                    if (minY < float.MaxValue) modelMinY = minY;
                }
                for (int i = 0; i < instance.Parts.Count; i++)
                {
                    var part = instance.Parts[i];
                    if (part.Renderer == null || part.Mesh == null) continue;
                    Mesh baseMesh = part.Mesh;
                    if (wantSmooth && eligible && part.Renderer is SkinnedMeshRenderer skin)
                    {
                        if (_smoothedMeshes.TryGetValue(part.Mesh, out var sm))
                            baseMesh = sm;
                        else
                        {
                            allReady = false;
                            // Kick off worker-thread subdivision once; next sync picks it up automatically.
                            _ = EnsureSmoothedAsync(part.Mesh, skin, part.ClothSubmeshes, CancellationToken.None);
                        }
                    }
                    bool wantSwappedMesh = drapeCloth && (part.ClothSubmeshes != null
                        || (instance.ClothRetarget != null && instance.ClothRetarget.DisplacementTargets.Count > 0));
                    long draped = HairPrepCost.Mark();
                    Mesh target = wantSwappedMesh
                        ? GetOrCreateDraped(baseMesh, part.ClothSubmeshes, part.MeshIndex, part.PrimitiveIndices, instance.ClothRetarget)
                        : baseMesh;
                    if (wantSwappedMesh && hairProfile != null)
                    {
                        HairPrepCost.Add(HairPrepCost.Draped, draped);
                        drapedMs += (System.Diagnostics.Stopwatch.GetTimestamp() - draped) * 1000d / System.Diagnostics.Stopwatch.Frequency;
                    }
                    if (part.Renderer is SkinnedMeshRenderer smr)
                    {
                        // lane B247: in the Remastered look a garment drawn by its skin hangs from its pins, not from the legs
                        if (!LiveLook.Classic && !Effects.GarmentSkin.Old && part.ClothSubmeshes != null)
                            target = GetOrCreateGarment(target, smr, instance);
                        Looks.Hair.PartyHairMeshInfo? hairInfo = null;
                        if (hairProfile != null)
                        {
                            target = GetOrCreateHairWeighted(target, smr.sharedMaterials, part.ClothSubmeshes, hairProfile, out hairInfo);
                            long displaced = HairPrepCost.Mark();
                            var displacedHair = Looks.Hair.PartyHairMeshPrep.FindDisplacedHairSubmeshes(
                                target, smr.sharedMaterials, part.ClothSubmeshes,
                                part.MeshIndex, part.PrimitiveIndices, instance.ClothRetarget, modelMinY);
                            HairPrepCost.Add(HairPrepCost.Displaced, displaced);
                            var combined = CombineHairSubmeshes(hairInfo?.HairSubmeshes, displacedHair);
                            if (combined.Length > 0)
                            {
                                partHairSubs![i] = combined;
                                (instance.HairSubmeshesByRenderer ??= new Dictionary<Renderer, int[]>())[smr] = combined;
                                anyHair = true;
                            }
                        }
                        // Merge B185 + B188: the hair driver only binds a renderer whose swap to the weighted mesh landed.
                        long swap = HairPrepCost.Mark();
                        bool swappedIn = SwapSkinnedMesh(smr, target);
                        if (hairProfile != null) HairPrepCost.Add(HairPrepCost.Apply, swap);
                        if (swappedIn && hairInfo != null
                            && (instance.HairInfo == null || hairInfo.WeightedVertices > instance.HairInfo.WeightedVertices))
                        {
                            instance.HairInfo = hairInfo;
                            instance.HairRenderer = smr;
                        }
                    }
                    else if (part.Renderer.TryGetComponent<MeshFilter>(out var mf))
                    {
                        if (target != null && !ReferenceEquals(mf.sharedMesh, target)) mf.sharedMesh = target;
                    }
                }
                if (anyHair)
                {
                    long cast = HairPrepCost.Mark();
                    ApplyHairCasting(instance.Parts, partHairSubs!);
                    HairPrepCost.Add(HairPrepCost.Cast, cast);
                }
                if (BuildFlavor.IsDev && drapedMs >= HairPrepCost.ReportMs)
                    Debug.Log(System.FormattableString.Invariant($"ffx hair prep: draped {_name} {drapedMs:F3} ms"));
                bool wantsHair = WantsHairSurface;
                if (allReady && wantsHair && instance.HairInfo is { } head && instance.HairRenderer != null)
                    ApplyHairSurfaces(instance, head, instance.HairRenderer, wantSmooth);
                instance.AppliedSmooth = wantSmooth && allReady;
                instance.AppliedHairSurfaceSetting = wantsHair && allReady;
                instance.BaseDetailPending = !allReady;
                instance.StampDetailState();
                return allReady;
            }

            private void ApplyHairSurfaces(Instance model, PartyHairMeshInfo head, SkinnedMeshRenderer primary, bool smooth)
            {
                var key = (primary.sharedMesh, model.DrapeCloth, smooth);
                var started = HairPrepCost.Snapshot();
                if (!_hairSurfaces.TryGetValue(key, out var surfaces))
                {
                    var request = PlanHairSurfaces(model, head, primary);
                    var built = SolveHairSurfaces(request, head, out var strands);
                    surfaces = UploadHairSurfaces(request, built, strands, head);
                    _hairSurfaces.Add(key, surfaces);
                    if (BuildFlavor.IsDev)
                        Debug.Log($"ffx hair surface prep: {_name} draped={model.DrapeCloth} smooth={smooth} ({HairPrepCost.Since(started)})");
                }
                long attach = HairPrepCost.Mark();
                var draws = new List<HairSurface.Draw>();
                foreach (var surface in surfaces)
                {
                    if (model.Parts[surface.Part].Renderer is not SkinnedMeshRenderer skin || !SwapSkinnedMesh(skin, surface.Mesh)) continue;
                    foreach (var item in model.Cloth)
                        if (item.Renderer == skin && surface.Acquired.Contains(item.Submesh)) item.HairSurface = true;
                    draws.Add(new HairSurface.Draw(skin, surface.Slots, surface.Strands));
                }
                HairPrepCost.Add(HairPrepCost.Apply, attach);
                if (draws.Count != 0) model.HairDraws = draws.ToArray();
            }

            /// <summary>
            /// Lane B246: what one hair surface build needs, captured on the main thread: each part's snapshot with the
            /// slots it rebuilds and the cloth sheets it acquires, and what pins the primary's strands afterwards.
            /// </summary>
            private sealed class HairSurfaceRequest
            {
                internal readonly HairSurface.Part[] Parts;
                /// <summary>The instance part each of <see cref="Parts"/> came from.</summary>
                internal readonly int[] Indices;
                /// <summary>The entry of <see cref="Parts"/> that is the hair renderer itself (-1: it rebuilds nothing).</summary>
                internal readonly int Primary;
                /// <summary>The hair renderer's materials, per submesh (<see cref="PartyHairMeshPrep.MaterialNone"/>..).</summary>
                internal readonly byte[] PrimaryMaterials;
                internal readonly bool[]? PrimaryCloth;

                internal HairSurfaceRequest(HairSurface.Part[] parts, int[] indices, int primary, byte[] primaryMaterials, bool[]? primaryCloth)
                { Parts = parts; Indices = indices; Primary = primary; PrimaryMaterials = primaryMaterials; PrimaryCloth = primaryCloth; }
            }

            /// <summary>Main thread: snapshots the parts and selects the sheets to rebuild.</summary>
            private HairSurfaceRequest PlanHairSurfaces(Instance model, PartyHairMeshInfo head, SkinnedMeshRenderer primary)
            {
                var plans = new List<HairSurface.Part>();
                var indices = new List<int>();
                int primaryPlan = -1;
                Vector3 origin = head.HeadBindPose.inverse.MultiplyPoint3x4(Vector3.zero);
                long read = HairPrepCost.Mark();
                var hairPoints = new HashSet<Vector3Int>();
                var points = primary.sharedMesh.vertices;
                foreach (int slot in head.HairSubmeshes)
                    foreach (int i in primary.sharedMesh.GetTriangles(slot))
                        hairPoints.Add(Vector3Int.RoundToInt(points[i] * 1000f));
                HairPrepCost.Add(HairPrepCost.ReadPoints, read);
                for (int k = 0; k < model.Parts.Count; k++)
                {
                    var part = model.Parts[k];
                    if (part.Renderer is not SkinnedMeshRenderer skin || skin.sharedMesh is not { isReadable: true } source) continue;
                    if (skin != primary && part.ClothSubmeshes == null) continue;
                    read = HairPrepCost.Mark();
                    var data = LoopSubdivider.CaptureSnapshot(source, part.ClothSubmeshes, null);
                    HairPrepCost.Add(HairPrepCost.ReadSnapshot, read);
                    if (data.Normals.Length != data.Vertices.Length || data.BoneWeights.Length != data.Vertices.Length
                        || head.HeadUnityBone >= data.Bindposes.Length || data.Bindposes[head.HeadUnityBone] != head.HeadBindPose) continue;
                    var slots = new List<int>();
                    if (skin == primary) { slots.AddRange(head.HairSubmeshes); primaryPlan = plans.Count; }
                    var acquired = new HashSet<int>();
                    var loose = new List<int>();
                    long select = HairPrepCost.Mark();
                    foreach (var item in model.Cloth)
                    {
                        if (item.Renderer != skin || slots.Contains(item.Submesh)) continue;
                        if (item.DisplacementGroup != null)
                        {
                            if (model.HairSubmeshesByRenderer == null || !model.HairSubmeshesByRenderer.TryGetValue(skin, out var hair)
                                || Array.IndexOf(hair, item.Submesh) < 0) continue;
                        }
                        else if (!HairSurface.IsHeadSheet(data, item.Submesh, head.HeadUnityBone, origin, head.Profile.HeadColliderRadius, hairPoints))
                        {
                            loose.Add(item.Submesh);
                            continue;
                        }
                        acquired.Add(item.Submesh);
                        slots.Add(item.Submesh);
                    }
                    // Lane B251: a free card hung from a taken sheet (Rikku's braid feathers) joins the surface.
                    HairSurface.AddHungSheets(data, loose, acquired, slots, HairSurface.HungReach * head.Profile.HeadColliderRadius);
                    HairPrepCost.Add(HairPrepCost.Select, select);
                    if (slots.Count == 0) continue;
                    plans.Add(new HairSurface.Part(data, slots.ToArray(), acquired));
                    indices.Add(k);
                }
                byte[]? materials = null;
                bool[]? cloth = null;
                if (primaryPlan >= 0)
                {
                    var shared = primary.sharedMaterials;
                    materials = new byte[shared.Length];
                    for (int s = 0; s < shared.Length; s++)
                    {
                        var mat = shared[s];
                        if (mat == null) continue;
                        materials[s] = mat.shader != null && string.Equals(mat.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal)
                            ? PartyHairMeshPrep.MaterialCloth
                            : mat.HasProperty("_AlphaThreshold") && mat.GetFloat("_AlphaThreshold") > 0.05f ? PartyHairMeshPrep.MaterialCut : PartyHairMeshPrep.MaterialPlain;
                    }
                    cloth = model.Parts[indices[primaryPlan]].ClothSubmeshes;
                }
                return new HairSurfaceRequest(plans.ToArray(), indices.ToArray(), primaryPlan, materials ?? Array.Empty<byte>(), cloth);
            }

            /// <summary>Pure work on arrays (runs on a worker): rebuilds the sheets, then pins the strands' roots.</summary>
            private static LoopSubdivider.SubdividedMeshData[] SolveHairSurfaces(HairSurfaceRequest request, PartyHairMeshInfo head,
                out Looks.Hair.HairStrandSet?[] strands)
            {
                var built = HairSurface.Build(request.Parts, head);
                if (request.Primary >= 0)
                {
                    long pins = HairPrepCost.Mark();
                    var pinSet = HairSurface.StrandRoots(built[request.Primary], head, request.PrimaryMaterials, request.PrimaryCloth);
                    for (int k = 0; k < built.Length; k++)
                    {
                        var data = built[k];
                        foreach (int slot in request.Parts[k].Slots)
                            foreach (int i in data.SubmeshIndices[slot])
                                if (pinSet.Contains(data.Vertices[i])) data.Uvs[4]![i] = data.Uvs[5]![i] = Vector4.zero;
                    }
                    HairPrepCost.Add(HairPrepCost.Pins, pins);
                }
                // Lane B305: the hanging strands, after the pins (as HairSource.Build does).
                long strandsAt = HairPrepCost.Mark();
                strands = HairSurface.Strands(request.Parts, built, head);
                HairPrepCost.Add(HairPrepCost.Strands, strandsAt);
                return built;
            }

            /// <summary>Main thread: uploads the rebuilt sheets as Unity meshes.</summary>
            private (int, Mesh, int[], HashSet<int>, Looks.Hair.HairStrandSet?)[] UploadHairSurfaces(HairSurfaceRequest request,
                LoopSubdivider.SubdividedMeshData[] built, Looks.Hair.HairStrandSet?[] strands, PartyHairMeshInfo head)
            {
                var surfaces = new (int, Mesh, int[], HashSet<int>, Looks.Hair.HairStrandSet?)[built.Length];
                for (int i = 0; i < built.Length; i++)
                {
                    var plan = request.Parts[i];
                    long mesh = HairPrepCost.Mark();
                    var uploaded = built[i].BuildMesh();
                    HairPrepCost.Add(HairPrepCost.Mesh, mesh);
                    surfaces[i] = (request.Indices[i], uploaded, plan.Slots, plan.Acquired, strands[i]);
                    Debug.Log($"ffx hair surface: {_name} part {request.Indices[i]} slots [{string.Join(",", plan.Slots)}] acquired [{string.Join(",", plan.Acquired)}] verts {plan.Data.Vertices.Length}->{built[i].Vertices.Length}"
                        + (strands[i] is { } set ? " " + set.Describe() + set.Geometry(head.HeadCenterBind, head.Profile.HeadColliderRadius) : ""));
                }
                return surfaces;
            }

            private Task<Mesh?> EnsureSmoothedAsync(Mesh source, SkinnedMeshRenderer skin, bool[]? clothMask, CancellationToken cancel)
            {
                if (_disposed || cancel.IsCancellationRequested)
                    return Task.FromResult<Mesh?>(null);
                if (_smoothedMeshes.TryGetValue(source, out var cached))
                    return Task.FromResult<Mesh?>(cached);
                if (!_smoothingTasks.TryGetValue(source, out var inflight))
                {
                    var handBones = LoopSubdivider.DetectHandBoneIndices(skin, source);
                    if (handBones.Count == 0)
                    {
                        _smoothedMeshes[source] = source;
                        return Task.FromResult<Mesh?>(source);
                    }

                    // Snapshot mesh buffers on main thread (~0.5 ms), then run Loop subdivision on a worker thread.
                    var snapshot = LoopSubdivider.CaptureSnapshot(source, clothMask, handBones);
                    inflight = RunSmoothWorkerAsync(source, snapshot, _assetCancel.Token);
                    if (!inflight.IsCompleted) _smoothingTasks[source] = inflight;
                }
                return cancel.CanBeCanceled ? AwaitWithCancellation(inflight, cancel) : inflight;
            }

            private static async Task<Mesh?> AwaitWithCancellation(Task<Mesh?> task, CancellationToken cancel)
            {
                if (task.IsCompleted || !cancel.CanBeCanceled) return await task;
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var reg = cancel.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetResult(true), tcs);
                var winner = await Task.WhenAny(task, tcs.Task);
                if (winner != task || cancel.IsCancellationRequested) return null;
                return await task;
            }

            private async Task<Mesh?> RunSmoothWorkerAsync(Mesh source, LoopSubdivider.MeshSnapshot snapshot, CancellationToken cancel)
            {
                try
                {
                    var data = await FrameWorkers.Run(() => LoopSubdivider.SubdivideHandsData(snapshot, cancel), cancel);
                    if (_disposed || cancel.IsCancellationRequested)
                    {
                        _smoothingTasks.Remove(source);
                        return null;
                    }
                    Mesh resultMesh = data.Modified ? data.BuildMesh() : source;
                    _smoothedMeshes[source] = resultMesh;
                    _smoothingTasks.Remove(source);
                    if (data.Modified)
                    {
                        var st = data.Stats;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx hands-smooth: {0} [{1}] verts {2}->{3} tris {4}->{5} handTris={6} worker={7:F2} ms",
                            _name, source.name, st.OriginalVertices, st.OutputVertices,
                            st.OriginalTriangles, st.OutputTriangles, st.SubdividedTriangles, st.ElapsedMs));
                    }
                    return resultMesh;
                }
                catch (OperationCanceledException)
                {
                    _smoothingTasks.Remove(source);
                    return null;
                }
                catch (Exception e)
                {
                    _smoothingTasks.Remove(source);
                    Debug.LogWarning($"ffx hands-smooth: {_name} failed ({e.Message}); keeping original mesh");
                    _smoothedMeshes[source] = source;
                    return source;
                }
            }

            private Mesh GetOrCreateDraped(
                Mesh baseMesh,
                bool[]? clothMask,
                int meshIndex,
                int[]? primitiveIndices,
                ClothRetargetMap? clothRetarget)
            {
                if (_drapedMeshes.TryGetValue(baseMesh, out var cached)) return cached;
                var draped = clothMask != null
                    ? HighDetailClothDrape.DrapeHorizontalClothStrips(baseMesh, clothMask, out int count)
                    : baseMesh;
                if (clothMask != null && !ReferenceEquals(draped, baseMesh))
                    Debug.Log($"ffx model-detail: draped horizontal cloth strip(s) on {_name} [{baseMesh.name}]");

                if (clothRetarget != null && clothRetarget.DisplacementTargets.Count > 0
                    && meshIndex >= 0 && primitiveIndices != null)
                {
                    bool needsDisp = false;
                    int subCount = Math.Min(draped.subMeshCount, primitiveIndices.Length);
                    for (int s = 0; s < subCount; s++)
                    {
                        if (clothRetarget.TryGetDisplacementTarget(meshIndex, primitiveIndices[s], out _))
                        {
                            needsDisp = true;
                            break;
                        }
                    }
                    if (needsDisp)
                    {
                        long clone = HairPrepCost.Mark();
                        if (ReferenceEquals(draped, baseMesh))
                        {
                            draped = UnityEngine.Object.Instantiate(baseMesh);
                            draped.name = baseMesh.name + " (SwappedCloth)";
                            HairPrepCost.Add(HairPrepCost.DrapeClone, clone);
                        }
                        if (HighDetailClothRetarget.ApplyDisplacementUvs(draped, meshIndex, primitiveIndices, clothRetarget))
                            Debug.Log($"ffx model-detail: bound hair cloth displacement UVs on {_name} [{baseMesh.name}]");
                        HairPrepCost.Add(HairPrepCost.DispUvs, clone);
                    }
                }
                _drapedMeshes[baseMesh] = draped;
                return draped;
            }

            /// <summary>Lane B247 / B258: per mesh, the copy whose cloth hangs from its pins (the mesh itself when nothing changed).</summary>
            private readonly Dictionary<Mesh, Mesh> _garmentMeshes = new();
            private readonly Dictionary<Mesh, Task<Mesh?>> _garmentTasks = new();
            /// <summary>
            /// Lane B258: (mesh, draped, swapped UV2) proven to have no garment vertices to rebind. Review B258: the drape
            /// is in the key because it turns the strips the hang reads.
            /// </summary>
            private readonly HashSet<(Mesh Mesh, bool Draped, bool Swapped)> _garmentNoChange = new();
            private readonly List<Effects.ClothView.Binding> _garmentBindings = new();

            private bool _thighsChecked;
            private int _thighLeft = -1, _thighRight = -1;

            /// <summary>Tests: how many source meshes are cached in the garment table (including no-change hits).</summary>
            internal int GarmentCachedCount => _garmentMeshes.Count;
            /// <summary>Tests: how many (mesh, draped, swapped) keys are cached as nothing-to-change.</summary>
            internal int GarmentNoChangeCount => _garmentNoChange.Count;

            /// <summary>Main thread: caches the model's thigh bone elements from its rig map once per asset.</summary>
            private bool TryGetThighs(out int left, out int right)
            {
                if (!_thighsChecked)
                {
                    _thighsChecked = true;
                    if (GlbPath != null && System.IO.File.Exists(Animation.RigMaps.PathBeside(GlbPath)))
                    {
                        var map = Animation.RigMaps.For(_name, GlbPath);
                        if (map != null && Effects.GarmentSkin.Thighs(map, out int l, out int r))
                        {
                            _thighLeft = l;
                            _thighRight = r;
                        }
                    }
                }
                left = _thighLeft;
                right = _thighRight;
                return left >= 0 && right >= 0;
            }

            /// <summary>
            /// Lane B258: prepares the garment-rebinding mesh for <paramref name="source"/> on a worker thread, reading
            /// only the required Unity mesh arrays on the main thread and caching both changed clones and no-change
            /// meshes per source mesh.
            /// </summary>
            private Task<Mesh?> EnsureGarmentAsync(Mesh source, SkinnedMeshRenderer skin, Instance instance, CancellationToken cancel)
            {
                if (_disposed || cancel.IsCancellationRequested)
                    return Task.FromResult<Mesh?>(null);
                if (_garmentMeshes.TryGetValue(source, out var cached))
                    return Task.FromResult<Mesh?>(cached);
                if (!_garmentTasks.TryGetValue(source, out var inflight))
                {
                    if (!TryGetThighs(out int left, out int right))
                    {
                        _garmentMeshes[source] = source;
                        _garmentNoChange.Add((source, false, false));
                        return Task.FromResult<Mesh?>(source);
                    }
                    var bindings = Effects.GarmentSkin.SurfaceBindingsOf(instance.Cloth, skin);
                    if (bindings.Length == 0)
                    {
                        _garmentMeshes[source] = source;
                        _garmentNoChange.Add((source, false, false));
                        return Task.FromResult<Mesh?>(source);
                    }
                    long capAt = HairPrepCost.Mark();
                    var depth = Effects.GarmentSkin.LegDepth(skin.bones, left, right);
                    var arrays = Effects.GarmentSkin.MeshArrays.Capture(source, bindings);
                    HairPrepCost.Add(HairPrepCost.Capture, capAt);
                    if (arrays == null)
                    {
                        _garmentMeshes[source] = source;
                        _garmentNoChange.Add((source, false, false));
                        return Task.FromResult<Mesh?>(source);
                    }
                    inflight = RunGarmentWorkerAsync(source, arrays, bindings, depth, _assetCancel.Token);
                    if (!inflight.IsCompleted) _garmentTasks[source] = inflight;
                }
                return cancel.CanBeCanceled ? AwaitWithCancellation(inflight, cancel) : inflight;
            }

            private async Task<Mesh?> RunGarmentWorkerAsync(
                Mesh source,
                Effects.GarmentSkin.MeshArrays arrays,
                Effects.GarmentSkin.SurfaceBinding[] bindings,
                byte[] depth,
                CancellationToken cancel)
            {
                try
                {
                    var result = await FrameWorkers.Run(() =>
                    {
                        long at = HairPrepCost.Mark();
                        var weights = Effects.GarmentSkin.Hang(arrays, bindings, depth);
                        HairPrepCost.Add(HairPrepCost.Garment, at);
                        return (Weights: weights, Steps: HairPrepCost.TakeWorker());
                    }, cancel);
                    if (_disposed || cancel.IsCancellationRequested)
                    {
                        _garmentTasks.Remove(source);
                        return null;
                    }
                    HairPrepCost.AddWorker(result.Steps);
                    Mesh hung = source;
                    if (result.Weights != null)
                    {
                        long upAt = HairPrepCost.Mark();
                        hung = UnityEngine.Object.Instantiate(source);
                        hung.name = source.name + " (Garment)";
                        hung.boneWeights = result.Weights;
                        HairPrepCost.Add(HairPrepCost.Upload, upAt);
                    }
                    else
                    {
                        _garmentNoChange.Add((source, false, false));
                    }
                    _garmentMeshes[source] = hung;
                    _garmentTasks.Remove(source);
                    return hung;
                }
                catch (OperationCanceledException)
                {
                    _garmentTasks.Remove(source);
                    return null;
                }
                catch (Exception e)
                {
                    _garmentTasks.Remove(source);
                    Debug.LogWarning($"ffx garment-hang: {_name} failed ({e.Message}); keeping original mesh");
                    _garmentMeshes[source] = source;
                    return source;
                }
            }

            /// <summary>
            /// Lane B247: synchronous garment rebinding, kept only for the <c>--hair-sync</c> reference path
            /// (<see cref="ApplyInstanceMeshesSync"/>). Normal loads use <see cref="EnsureGarmentAsync"/> or the hair worker.
            /// </summary>
            private Mesh GetOrCreateGarment(Mesh source, SkinnedMeshRenderer skin, Instance instance)
            {
                if (_garmentMeshes.TryGetValue(source, out var cached)) return cached;
                Mesh hung = source;
                if (TryGetThighs(out int left, out int right))
                {
                    _garmentBindings.Clear();
                    foreach (var binding in instance.Cloth) if (binding.Renderer == skin) _garmentBindings.Add(binding);
                    long at = HairPrepCost.Mark();
                    var weights = Effects.GarmentSkin.Hang(source, _garmentBindings, Effects.GarmentSkin.LegDepth(skin.bones, left, right));
                    HairPrepCost.Add(HairPrepCost.Garment, at);
                    if (weights != null)
                    {
                        hung = UnityEngine.Object.Instantiate(source);
                        hung.name = source.name + " (Garment)";
                        hung.boneWeights = weights;
                    }
                }
                _garmentMeshes[source] = hung;
                return hung;
            }

            private Mesh GetOrCreateHairWeighted(
                Mesh source,
                Material[]? materials,
                bool[]? clothMask,
                Looks.Hair.PartyHairProfile profile,
                out Looks.Hair.PartyHairMeshInfo? info)
            {
                if (_hairMeshes.TryGetValue(source, out var cached))
                {
                    info = cached.Info;
                    return cached.Mesh;
                }
                var before = HairPrepCost.Snapshot();
                var weighted = Looks.Hair.PartyHairMeshPrep.Prepare(source, materials, clothMask, profile, mutateInPlace: false, out info);
                if (info != null)
                {
                    Debug.Log($"ffx party-hair: prepared {_name} [{source.name}] ({profile.Key}): " +
                        $"submeshes [{string.Join(",", info.HairSubmeshes)}], verts={info.WeightedVertices}" +
                        (Looks.ShadowSettings.CastsCard(true, true) ? ", hair casts" : ", hair does not cast")
                        + $" ({HairPrepCost.Since(before)})");
                }
                _hairMeshes[source] = (weighted, info);
                return weighted;
            }

            private static int[] CombineHairSubmeshes(int[]? a, int[]? b)
            {
                if (a == null || a.Length == 0) return b ?? Array.Empty<int>();
                if (b == null || b.Length == 0) return a;
                var set = new List<int>(a.Length + b.Length);
                for (int i = 0; i < a.Length; i++) if (!set.Contains(a[i])) set.Add(a[i]);
                for (int i = 0; i < b.Length; i++) if (!set.Contains(b[i])) set.Add(b[i]);
                set.Sort();
                return set.ToArray();
            }

            /// <summary>
            /// Lane B227 / B230: stops hair submeshes from casting across all renderers of the model. Hair-only
            /// materials are determined across every part of the model (per asset, not per renderer), so a hair
            /// material also drawn by a non-hair submesh on another renderer stays casting for that renderer and
            /// hair slots take <see cref="HairCopy"/> instead.
            /// </summary>
            internal void ApplyHairCasting(List<Part> parts, int[]?[] partHairSubmeshes)
            {
                int count = parts.Count;
                var indexSpecs = new (int[] Submeshes, int[] MaterialIndices)[count];
                var matSpecs = new (UnityEngine.Material[] Materials, int[] Submeshes, int[] MaterialIndices)[count];
                for (int i = 0; i < count; i++)
                {
                    var p = parts[i];
                    var subs = partHairSubmeshes[i] ?? Array.Empty<int>();
                    indexSpecs[i] = (subs, p.MaterialIndices);
                    var mats = p.Renderer != null ? p.Renderer.sharedMaterials : Array.Empty<UnityEngine.Material>();
                    matSpecs[i] = (mats, subs, p.MaterialIndices);
                }
                MarkHairMaterials(indexSpecs);
                var replaced = new bool[count];
                bool any = StopHairCasting(matSpecs, HairCopy, replaced, out _);
                if (any)
                {
                    for (int i = 0; i < count; i++)
                        if (replaced[i] && parts[i].Renderer != null)
                            parts[i].Renderer.sharedMaterials = matSpecs[i].Materials;
                }
            }

            /// <summary>
            /// Lane B227 / B230: the materials that only hair submeshes draw with across all renderers of the model
            /// stop casting (<see cref="Looks.ShadowSettings.CastsCard"/>): their cards are 96-100 % hair (the rest
            /// eyelashes and shards), and a hair card's shadow fell on the hair under it. Hair is known per submesh,
            /// materials are cached per glTF material index and shared by every instance of the model, field and battle,
            /// so the ones built before the hair was analysed are changed here. A material that any non-hair submesh of
            /// any renderer of the model draws with too is left alone (see
            /// <see cref="StopHairCasting(IReadOnlyList{ValueTuple{UnityEngine.Material[], int[], int[]}}, Func{int, UnityEngine.Material?}, bool[], out int)"/>).
            /// Returns whether a material is new.
            /// </summary>
            private bool MarkHairMaterials(IReadOnlyList<(int[] Submeshes, int[] MaterialIndices)> parts)
            {
                bool added = false;
                foreach (int material in HairOnlyMaterialsOf(parts)) added |= _hairMaterials.Add(material);
                if (!added || Looks.ShadowSettings.CastsCard(true, true)) return added;
                foreach (var kv in _materials)
                {
                    if (_hairMaterials.Contains(kv.Key.Item1)) kv.Value.SetShaderPassEnabled("ShadowCaster", false);
                }
                return added;
            }

            /// <summary>
            /// Lane B227: single-renderer slot rule convenience overload delegating to the model-wide
            /// <see cref="StopHairCasting(IReadOnlyList{ValueTuple{UnityEngine.Material[], int[], int[]}}, Func{int, UnityEngine.Material?}, bool[], out int)"/>.
            /// </summary>
            internal static bool StopHairCasting(
                UnityEngine.Material[] materials, int[] submeshes, int[] materialIndices,
                Func<int, UnityEngine.Material?> hairCopy, out int casting) =>
                StopHairCasting(new[] { (materials, submeshes, materialIndices) }, hairCopy, null, out casting);

            /// <summary>
            /// Lane B227 / B230: the slot rule across all renderers of one model. In each part's <c>Materials</c>
            /// (changed in place) every hair submesh's material loses its shadow caster, unless any non-hair submesh on
            /// any renderer of the model draws with that same material or glTF material index: then
            /// <paramref name="hairCopy"/> is asked for the hair submeshes' own copy of that material (by glTF material
            /// index; null leaves the slot casting and counts it in <paramref name="casting"/>). Returns whether any
            /// slot on any renderer was replaced, and sets <paramref name="replacedParts"/>[p] for each changed part.
            /// </summary>
            internal static bool StopHairCasting(
                IReadOnlyList<(UnityEngine.Material[] Materials, int[] Submeshes, int[] MaterialIndices)> parts,
                Func<int, UnityEngine.Material?> hairCopy,
                bool[]? replacedParts,
                out int casting)
            {
                casting = 0;
                if (Looks.ShadowSettings.CastsCard(true, true)) return false;

                var nonHairMats = new HashSet<UnityEngine.Material>();
                var nonHairIndices = new HashSet<int>();
                var partHairFlags = new bool[parts.Count][];
                for (int p = 0; p < parts.Count; p++)
                {
                    var (materials, submeshes, materialIndices) = parts[p];
                    int slots = materials.Length;
                    var hair = new bool[slots];
                    foreach (int submesh in submeshes) if ((uint)submesh < (uint)slots) hair[submesh] = true;
                    partHairFlags[p] = hair;
                    for (int j = 0; j < slots; j++)
                    {
                        if (hair[j]) continue;
                        if (materials[j] != null) nonHairMats.Add(materials[j]);
                        if ((uint)j < (uint)materialIndices.Length && materialIndices[j] >= 0)
                            nonHairIndices.Add(materialIndices[j]);
                    }
                    // Also guard non-hair submeshes whose materialIndices extend beyond materials.Length.
                    for (int j = slots; j < materialIndices.Length; j++)
                    {
                        if (materialIndices[j] >= 0 && Array.IndexOf(submeshes, j) < 0)
                            nonHairIndices.Add(materialIndices[j]);
                    }
                }

                bool anyReplaced = false;
                for (int p = 0; p < parts.Count; p++)
                {
                    var (materials, submeshes, materialIndices) = parts[p];
                    if (submeshes.Length == 0) continue;
                    var hair = partHairFlags[p];
                    bool partReplaced = false;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        var m = materials[i];
                        if (!hair[i] || m == null) continue;
                        int index = (uint)i < (uint)materialIndices.Length ? materialIndices[i] : -1;
                        // Review B230: a displaced hair submesh carries its own per-instance ClassicCloth clone
                        // (ClothView.BindDisplacement). When it is not directly shared with a non-hair slot, turning
                        // off its caster in place keeps ClassicCloth and _ClothUV instead of replacing it with a
                        // ClassicCharacter HairCopy.
                        bool isClothClone = m.shader != null
                            && string.Equals(m.shader.name, "FFXU/Classic/Cloth", StringComparison.Ordinal);
                        bool shared = nonHairMats.Contains(m)
                            || (!isClothClone && index >= 0 && nonHairIndices.Contains(index));
                        if (shared)
                        {
                            var copy = index >= 0 ? hairCopy(index) : null;
                            if (copy == null) { casting++; continue; }
                            if (!ReferenceEquals(m, copy))
                            {
                                materials[i] = copy;
                                partReplaced = true;
                            }
                        }
                        materials[i].SetShaderPassEnabled("ShadowCaster", false);
                    }
                    if (partReplaced)
                    {
                        anyReplaced = true;
                        if (replacedParts != null && p < replacedParts.Length) replacedParts[p] = true;
                    }
                }
                return anyReplaced;
            }

            /// <summary>
            /// Lane B227: the asset's copy of glTF material <paramref name="index"/> for hair submeshes that share it with
            /// non-hair submeshes, with its shadow caster off. Hair is prepared for characters only, whose materials are
            /// cached with render order 0 (<see cref="MaterialFor"/>).
            /// </summary>
            internal UnityEngine.Material HairCopy(int index)
            {
                if (_hairCopies.TryGetValue(index, out var copy)) return copy;
                copy = new UnityEngine.Material(MaterialFor(index, 0));
                copy.SetShaderPassEnabled("ShadowCaster", false);
                return _hairCopies[index] = copy;
            }

            /// <summary>
            /// Lane B227 / B230: the glTF materials that hair submeshes draw with and no non-hair submesh on any
            /// renderer of the model does (standard Tidus's submesh 4 draws with the material of his hair submeshes, so
            /// switching that material would have stopped its shadow with the hair's; checking all renderers of the
            /// model guards a hair material shared with another renderer too).
            /// </summary>
            internal static int[] HairOnlyMaterialsOf(IReadOnlyList<(int[] Submeshes, int[] MaterialIndices)> parts)
            {
                var nonHair = new HashSet<int>();
                for (int p = 0; p < parts.Count; p++)
                {
                    var (submeshes, materialIndices) = parts[p];
                    for (int i = 0; i < materialIndices.Length; i++)
                    {
                        int mat = materialIndices[i];
                        if (mat >= 0 && Array.IndexOf(submeshes, i) < 0) nonHair.Add(mat);
                    }
                }
                var result = new List<int>();
                for (int p = 0; p < parts.Count; p++)
                {
                    var (submeshes, materialIndices) = parts[p];
                    foreach (int submesh in submeshes)
                    {
                        if ((uint)submesh >= (uint)materialIndices.Length) continue;
                        int material = materialIndices[submesh];
                        if (material < 0 || nonHair.Contains(material) || result.Contains(material)) continue;
                        result.Add(material);
                    }
                }
                return result.ToArray();
            }

            /// <summary>Single-renderer convenience overload of <see cref="HairOnlyMaterialsOf(IReadOnlyList{ValueTuple{int[], int[]}})"/>.</summary>
            internal static int[] HairOnlyMaterialsOf(int[] submeshes, int[] materialIndices) =>
                HairOnlyMaterialsOf(new[] { (submeshes, materialIndices) });

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _assetCancel.Cancel();
                _assetCancel.Dispose();
                DisposeHair();
                _smoothingTasks.Clear();
                _garmentTasks.Clear();
                _garmentNoChange.Clear();
                foreach (var surfaces in _hairSurfaces.Values)
                    foreach (var surface in surfaces) CoreUtils.Destroy(surface.Mesh);
                _hairSurfaces.Clear();
                foreach (var pair in _hairMeshes)
                    if (pair.Value.Mesh != null && !ReferenceEquals(pair.Value.Mesh, pair.Key))
                        CoreUtils.Destroy(pair.Value.Mesh);
                _hairMeshes.Clear();
                foreach (var pair in _drapedMeshes)
                    if (pair.Value != null && !ReferenceEquals(pair.Value, pair.Key))
                        CoreUtils.Destroy(pair.Value);
                _drapedMeshes.Clear();
                foreach (var pair in _garmentMeshes)
                    if (pair.Value != null && !ReferenceEquals(pair.Value, pair.Key))
                        CoreUtils.Destroy(pair.Value);
                _garmentMeshes.Clear();
                foreach (var pair in _smoothedMeshes)
                    if (pair.Value != null && !ReferenceEquals(pair.Value, pair.Key))
                        CoreUtils.Destroy(pair.Value);
                _smoothedMeshes.Clear();
                foreach (var m in _materials.Values) CoreUtils.Destroy(m);
                foreach (var m in _hairCopies.Values) CoreUtils.Destroy(m);
                _import?.Dispose();
            }
        }
        internal sealed class Instance
        {
            public readonly GameObject Root;
            public readonly List<Part> Parts = new();
            internal readonly List<Effects.ClothView.Binding> Cloth = new();
            internal readonly Asset? OwnerAsset;
            internal readonly bool DrapeCloth;
            internal readonly ClothRetargetMap? ClothRetarget;
            internal bool AppliedSmooth, AppliedHairSurfaceSetting;
            // lane B258: tracks async smooth/garment work on non-hair-profile models and the look/settings state last applied
            internal bool BaseDetailPending;
            internal int DetailLookRev = int.MinValue, DetailSettingsRev = int.MinValue;
            internal bool DetailHairEnabled, DetailClassic;
            // lane B246: the hair variant the instance draws and the one it waits for (null: none); a prewarm's hidden instance
            internal Looks.Hair.HairVariant? HairApplied, HairPending;
            /// <summary>Lane B258: true while any async hair, smooth-hand or garment preparation for this instance is still pending.</summary>
            internal bool DetailPending => HairPending != null || BaseDetailPending;
            internal void StampDetailState()
            {
                DetailLookRev = Looks.LiveLook.Revision;
                DetailSettingsRev = Looks.ModelDetail.ModelDetailSettings.Revision;
                DetailHairEnabled = Looks.Hair.PartyHairSettings.Enabled;
                DetailClassic = Looks.LiveLook.Classic;
            }
            /// <summary>Lane B246: draws its plain meshes (no variant) while the one it asked for is prepared.</summary>
            internal bool HairPlain;
            internal bool BackgroundHair;
            // lane B185 (hair): prepared party hair metadata and target renderer (null on non-party / ClassicOnly).
            internal Looks.Hair.PartyHairMeshInfo? HairInfo;
            internal SkinnedMeshRenderer? HairRenderer;
            internal HairSurface.Draw[]? HairDraws;
            // lane B230: all non-casting hair card submeshes per renderer (including cloth-displaced HD hair cards).
            internal Dictionary<Renderer, int[]>? HairSubmeshesByRenderer;
            // lane B231: bind-pose local bounds in actor-root space (after FlipXY Euler(0,0,180), unit scale), kept once per asset
            internal bool HasLocalBounds;
            internal Bounds LocalBounds;
            // lane B120 (clear-gaps): far-scenery bottom-rim skirt renderers and owned meshes
            internal readonly List<Renderer> Skirts = new();
            internal readonly List<Mesh> SkirtMeshes = new();
            internal bool SkirtsBuilt;
            internal Color HorizonFallback = FarScenerySkirt.DefaultFallbackColour;
            internal FarScenerySkirt.OpaqueSeal HorizonSeal;
            public Instance(GameObject root, Asset? ownerAsset = null, bool drapeCloth = false, ClothRetargetMap? clothRetarget = null)
            { Root = root; OwnerAsset = ownerAsset; DrapeCloth = drapeCloth; ClothRetarget = clothRetarget; }
            internal void DisposeCloth()
            {
                OwnerAsset?.ForgetHair(this);
                Effects.ClothView.Unbind(Cloth);
            }
            /// <summary>Lane B116: live-switches this instance between smooth and original hand meshes.</summary>
            internal bool SyncDetailMeshes(bool wantSmooth) =>
                OwnerAsset == null || OwnerAsset.ApplyInstanceMeshes(this, wantSmooth, DrapeCloth);
            internal void DisposeSkirts()
            {
                for (int i = 0; i < SkirtMeshes.Count; i++)
                    if (SkirtMeshes[i] != null) CoreUtils.Destroy(SkirtMeshes[i]);
                SkirtMeshes.Clear();
                Skirts.Clear();
                SkirtsBuilt = false;
                HorizonSeal = default;
            }
        }
        /// <summary>
        /// Lane B231: computes a character instance's bind-pose bounding box in actor-root space (applying
        /// <c>StateView3D</c>'s <c>Euler(0, 0, 180)</c> FlipXY, at unit root scale) across all drawable parts.
        /// Computed once per loaded model asset and kept so frustum culling never recomputes renderer bounds per frame.
        /// </summary>
        internal static bool TryComputeActorLocalBounds(Instance instance, out Bounds actorBounds)
        {
            actorBounds = default;
            if (instance == null || instance.Root == null) return false;
            bool any = false;
            Bounds combined = default;
            Transform root = instance.Root.transform;
            var parts = instance.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var mesh = part.Mesh;
                if (mesh == null || mesh.vertexCount == 0) continue;
                Bounds mb = mesh.bounds;
                if (mb.size.sqrMagnitude <= 0f) continue;
                Bounds inInstance;
                if (part.Renderer == null || part.Renderer is SkinnedMeshRenderer)
                {
                    // glTF 2.0 §3.7.3.1: skinned meshes live in bind-pose space (mesh node transform ignored).
                    inInstance = mb;
                }
                else
                {
                    Matrix4x4 m = LocalMatrixTo(part.Renderer.transform, root);
                    inInstance = TransformBounds(in m, in mb);
                }
                if (!any) { combined = inInstance; any = true; }
                else combined.Encapsulate(inInstance);
            }
            if (!any) return false;
            // StateView3D sets Instance.Root.localRotation = Quaternion.Euler(0, 0, 180) (FlipXY: x -> -x, y -> -y, z -> z).
            actorBounds = new Bounds(new Vector3(-combined.center.x, -combined.center.y, combined.center.z), combined.size);
            return true;
        }

        private static Matrix4x4 LocalMatrixTo(Transform child, Transform ancestor)
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (var t = child; t != null && t != ancestor; t = t.parent)
                m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
            return m;
        }

        private static Bounds TransformBounds(in Matrix4x4 m, in Bounds b)
        {
            Vector3 c = m.MultiplyPoint3x4(b.center);
            Vector3 e = b.extents;
            Vector3 ex = new Vector3(
                Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
                Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
                Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
            return new Bounds(c, ex * 2f);
        }

        private static float[] _blendWeightScratch = Array.Empty<float>();
        private static readonly HashSet<Mesh> _refusedSwaps = new();
        /// <summary>
        /// Review B246: bumped by every skinned mesh swap that changes what a renderer draws. The cloth list keys on it
        /// (<see cref="StateView3D.ActorClothRevision"/>): a hair variant swapped in frames after the sync that asked for it
        /// brings meshes with other UVs (the draped copy's displacement UV 2) that the list must see.
        /// </summary>
        internal static int MeshSwaps { get; private set; }

        /// <summary>
        /// Lane B188: safely swaps <paramref name="smr"/>'s <c>sharedMesh</c> to <paramref name="target"/>, rejecting
        /// null or bindpose-mismatched meshes and preserving active blend-shape weights across the swap. A refused swap
        /// keeps the old mesh drawing and logs once per target mesh.
        /// </summary>
        internal static bool SwapSkinnedMesh(SkinnedMeshRenderer smr, Mesh? target)
        {
            if (smr == null || target == null) return false;
            var oldMesh = smr.sharedMesh;
            if (ReferenceEquals(oldMesh, target)) return true;
            int targetBinds = target.bindposeCount;
            if (targetBinds > 0)
            {
                // The renderer's bones were set up for the mesh it draws; compare against that mesh's bindposes so
                // the check does not copy smr.bones (a new array per read). Fall back to the bones when it has none.
                int bones = oldMesh != null && oldMesh.bindposeCount > 0 ? oldMesh.bindposeCount : smr.bones.Length;
                if (bones != targetBinds)
                {
                    if (_refusedSwaps.Add(target))
                        Debug.LogWarning($"ffx mesh swap: refused {target.name} on {smr.name} " +
                            $"({targetBinds} bindposes vs {bones} bones); keeping {(oldMesh != null ? oldMesh.name : "no mesh")}");
                    return false;
                }
            }
            int saved = 0;
            if (oldMesh != null && oldMesh.blendShapeCount > 0)
            {
                saved = Math.Min(oldMesh.blendShapeCount, target.blendShapeCount);
                if (saved > _blendWeightScratch.Length) _blendWeightScratch = new float[saved];
                for (int i = 0; i < saved; i++) _blendWeightScratch[i] = smr.GetBlendShapeWeight(i);
            }
            smr.sharedMesh = target;
            for (int i = 0; i < saved; i++) smr.SetBlendShapeWeight(i, _blendWeightScratch[i]);
            MeshSwaps++;
            return true;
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
            /// <summary>Lane B116: per-submesh cloth lock mask (null for non-cloth / non-chr parts).</summary>
            public readonly bool[]? ClothSubmeshes;
            /// <summary>Lane B158: glTF mesh index and primitive indices per submesh for swapped cloth transfer.</summary>
            public readonly int MeshIndex;
            public readonly int[]? PrimitiveIndices;
            /// <summary>Lane B227: the glTF material index of each submesh (submesh i draws <c>MaterialIndices[i]</c>;
            /// they differ on most party models: hair is known per submesh, materials are cached per index).</summary>
            public readonly int[] MaterialIndices;
            public Part(
                Renderer renderer,
                Mesh mesh,
                MeshExtras meta,
                uint node,
                int number,
                int[]? submeshModels = null,
                bool[]? clothSubmeshes = null,
                int meshIndex = -1,
                int[]? primitiveIndices = null,
                int[]? materialIndices = null)
            {
                Renderer = renderer;
                Mesh = mesh;
                Meta = meta;
                Node = node;
                Number = number;
                SubmeshModels = submeshModels ?? Array.Empty<int>();
                ClothSubmeshes = clothSubmeshes;
                MeshIndex = meshIndex;
                PrimitiveIndices = primitiveIndices;
                MaterialIndices = materialIndices ?? Array.Empty<int>();
            }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _cancel.Cancel();
            // Drop the dictionary before disposing so a late Unload cannot dispose the same import again.
            var held = new List<Task<Asset?>>(_assets.Values);
            _assets.Clear();
            foreach (var task in held)
                if (task.IsCompletedSuccessfully) task.Result?.Dispose();
            GameStateView.ClearModelBounds();
            _textures.Dispose();
            _cancel.Dispose();
        }
    }
}
