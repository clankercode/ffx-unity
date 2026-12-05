#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime;
using GLTFast;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane R6: imports one room of the game into a new, untitled scene in the editor, with the classic materials, to
    /// find its meshes, materials and textures (the foliage). Editor only: the room is converted by <c>ffx-import</c>
    /// into the ignored <c>.scratch/level-import/</c>, loaded with glTFast, and nothing of it is saved (the scene stays
    /// untitled, and every imported object is <c>DontSave</c>). <see cref="LevelImportGuard"/> fails any build that
    /// would carry it.
    /// </summary>
    public static class LevelImport
    {
        internal const string RoomPref = "FFXU.LevelImport.Room";
        private const string Tag = "FFXU level import: ";
        private const int ImporterTimeoutMs = 10 * 60 * 1000;
        private const int LoadTimeoutMs = 10 * 60 * 1000;

        [MenuItem("FFXU/Level import/Import room...", priority = 200)]
        public static void ImportRoomMenu() => LevelImportPrompt.Open();

        [MenuItem("FFXU/Level import/Browser", priority = 201)]
        public static void BrowserMenu() => LevelImportBrowser.Open();

        /// <summary>
        /// <c>-executeMethod FFXU.Editor.LevelImport.ImportBatch -ffxuRoom &lt;level or name&gt; [-ffxuOut &lt;dir&gt;]</c>:
        /// imports the room, logs one line per material and the counts, and exits (0 on success).
        /// </summary>
        public static void ImportBatch()
        {
            int code = 1;
            try
            {
                string? room = Argument("-ffxuRoom");
                if (string.IsNullOrWhiteSpace(room)) throw new ArgumentException("Level import: -ffxuRoom <level path or name> is required");
                var index = Import(room!, Argument("-ffxuOut"), interactive: false);
                LogSummary(index);
                code = 0;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "failed: " + e.Message);
                Debug.LogException(e);
            }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        private static string? Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        /// <summary>Imports <paramref name="level"/> (<c>/map/bsil/bsil03/</c>, <c>bsil03</c>) into a new untitled scene; the index becomes <see cref="LevelImportIndex.Current"/>.</summary>
        internal static LevelImportIndex Import(string level, string? outDir, bool interactive)
        {
            level = level.Trim();
            string root = LevelImportPaths.RepoRoot();
            string output = Path.GetFullPath(string.IsNullOrWhiteSpace(outDir) ? LevelImportPaths.DefaultOut(root) : outDir!);
            if (LevelImportPaths.InsideAssets(output))
                throw new InvalidOperationException("Level import: the output folder may not be under Assets/ (use .scratch/level-import)");
            Directory.CreateDirectory(output);
            try
            {
                if (interactive) EditorUtility.DisplayProgressBar("Level import", "Converting " + level + " with ffx-import", .1f);
                string glb = RunImporter(root, level, output);
                if (interactive) EditorUtility.DisplayProgressBar("Level import", "Loading " + Path.GetFileName(glb), .5f);
                if (interactive && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    throw new OperationCanceledException("Level import: cancelled (the open scene was not saved)");
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                var index = Load(root, level, glb);
                LevelImportIndex.SetCurrent(index);
                return index;
            }
            finally
            {
                if (interactive) EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>Runs <c>ffx-import --out OUT map LEVEL</c> with the game from <c>FFX_GAME_DIR</c> or <c>tools/find-game.sh</c>; returns the room's <c>.glb</c>.</summary>
        private static string RunImporter(string root, string level, string output)
        {
            string bin = LevelImportPaths.ImporterBinary(root);
            string game = LevelImportPaths.GameDir(root)
                ?? throw new InvalidOperationException("Level import: no game folder (set FFX_GAME_DIR or check tools/find-game.sh)");
            var env = new Dictionary<string, string> { ["FFX_GAME_DIR"] = game };
            var watch = Stopwatch.StartNew();
            var r = LevelImportPaths.Run(bin, new[] { "--out", output, "map", level }, env, ImporterTimeoutMs);
            // never log the game folder
            string Clean(string s) => s.Replace(game, "$FFX_GAME_DIR").Trim();
            if (r.Code != 0)
                throw new InvalidOperationException($"Level import: ffx-import failed ({r.Code}): {Clean(r.Error)} {Clean(r.Output)}");
            string? glb = null;
            foreach (var line in r.Output.Split('\n'))
            {
                int colon = line.IndexOf(": ", StringComparison.Ordinal);
                if (colon > 0 && line.Trim().EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) glb = line.Substring(colon + 2).Trim();
            }
            if (glb == null || !File.Exists(glb))
                throw new InvalidOperationException("Level import: ffx-import wrote no .glb: " + Clean(r.Output));
            Debug.Log($"{Tag}ffx-import {level}: {Path.GetFileName(glb)} ({new FileInfo(glb).Length / 1024} KiB, {watch.Elapsed.TotalSeconds:F1} s)");
            return glb;
        }

        /// <summary>Loads <paramref name="glb"/> with glTFast into the active scene, with the classic materials.</summary>
        private static LevelImportIndex Load(string root, string level, string glb)
        {
            var watch = Stopwatch.StartNew();
            string room = Path.GetFileNameWithoutExtension(glb);
            var extras = GltfExtras.Read(glb);
            var census = LevelImportCensus.Load(LevelImportPaths.CensusPath(root, room));
            if (census == null)
            {
                string shared = LevelImportPaths.SharedRoot(root);
                if (shared != root) census = LevelImportCensus.Load(LevelImportPaths.CensusPath(shared, room));
            }
            var index = new LevelImportIndex { Room = room, Level = level, GlbPath = glb, HasCensus = census != null };
            try
            {
                var import = new GltfImport(null, new UninterruptedDeferAgent());
                index.Import = import;
                // from bytes: a download (UnityWebRequest) would not progress while this call holds the main thread
                byte[] bytes = File.ReadAllBytes(glb);
                bool loaded = RunSync(() => import.Load(bytes, new Uri(glb), new ImportSettings { NodeNameMethod = NameImportMethod.Original }), LoadTimeoutMs);
                if (!loaded) throw new InvalidDataException("glTFast could not load " + Path.GetFileName(glb));

                var textures = ReadTextures(glb, extras, import, index);
                ClassicMaterials.EnsureGlobals();
                var rows = new LevelImportIndex.MaterialRow[extras.Materials.Length];
                for (int i = 0; i < rows.Length; i++)
                {
                    var x = extras.Materials[i];
                    var state = ClassicMaterials.StateOf(x, false);
                    string path = x.Textures.Values.FirstOrDefault() ?? "";
                    int t = i < extras.BaseTextures.Length ? extras.BaseTextures[i] : -1;
                    textures.TryGetValue(t, out var tex);
                    rows[i] = new LevelImportIndex.MaterialRow {
                        Index = i, TexturePath = path, Texture = path.Length > 0 ? Path.GetFileName(path) : "(none)",
                        Effect = x.Effect ?? "", AlphaMode = x.AlphaMode ?? "OPAQUE", Blend = state.Blend,
                        TwoSided = state.Cull == CullMode.Off, Water = IsWater(x), Thumbnail = tex,
                        CensusClass = census != null && census.TryGetValue(i, out var c) ? c : null,
                    };
                    index.Materials.Add(rows[i]);
                }

                var materials = new Dictionary<(int, long), Material>();
                Material MaterialFor(int m, long order)
                {
                    if (materials.TryGetValue((m, order), out var made)) return made;
                    bool valid = m >= 0 && m < extras.Materials.Length;
                    var x = valid ? extras.Materials[m] : new MaterialExtras();
                    Texture2D? tex = null;
                    if (valid && m < extras.BaseTextures.Length) textures.TryGetValue(extras.BaseTextures[m], out tex);
                    made = ClassicMaterials.Apply(x, tex, order, false, false);
                    made.hideFlags = HideFlags.DontSave;
                    index.Owned.Add(made);
                    if (valid && rows[m].Material == null) rows[m].Material = made;
                    return materials[(m, order)] = made;
                }

                var rootObject = new GameObject("level import " + room);
                rootObject.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
                index.Root = rootObject;
                var inst = new GameObjectInstantiator(import, rootObject.transform, settings: new InstantiationSettings {
                    Mask = GLTFast.ComponentType.Mesh, SceneObjectCreation = SceneObjectCreation.Never,
                });
                inst.MeshAdded += (go, node, meshName, mesh, joints, rootJoint, weights, number) => {
                    var r = go.GetComponent<Renderer>();
                    if (r == null) return;
                    var meta = mesh.meshIndex >= 0 && mesh.meshIndex < extras.Meshes.Length ? extras.Meshes[mesh.meshIndex] : default;
                    long order = RenderOrder(meta.RenderOrder ?? 0, meta.DobjKind ?? 0);
                    var mats = new Material[mesh.materialIndices.Length];
                    var labels = new List<string>();
                    for (int s = 0; s < mats.Length; s++)
                    {
                        int m = mesh.materialIndices[s];
                        mats[s] = MaterialFor(m, order);
                        if (m < 0 || m >= rows.Length) continue;
                        var row = rows[m];
                        if (!row.Renderers.Contains(r)) row.Renderers.Add(r);
                        if (mesh.mesh != null && s < mesh.mesh.subMeshCount && mesh.mesh.GetTopology(s) == MeshTopology.Triangles)
                            row.Triangles += (int)(mesh.mesh.GetIndexCount(s) / 3);
                        string label = $"mat {m}: {row.Texture}";
                        if (!labels.Contains(label)) labels.Add(label);
                    }
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    if (mesh.mesh != null) mesh.mesh.hideFlags = HideFlags.DontSave;
                    string baseName = string.IsNullOrEmpty(meshName) ? go.name : meshName;
                    go.name = baseName + " [" + string.Join("; ", labels) + "]";
                    index.RendererCount++;
                };
                bool placed = RunSync(() => import.InstantiateMainSceneAsync(inst), LoadTimeoutMs);
                if (!placed) throw new InvalidDataException("glTFast could not instantiate " + Path.GetFileName(glb));
                rootObject.transform.localScale = Vector3.one * ClassicLibrary.MapScale;
                foreach (var t in rootObject.GetComponentsInChildren<Transform>(true))
                    t.gameObject.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
                Debug.Log($"{Tag}{room} loaded in {watch.Elapsed.TotalSeconds:F1} s");
                return index;
            }
            catch
            {
                index.Dispose();
                throw;
            }
        }

        /// <summary>Each glTF texture the materials use as a base texture, read from the GLB's binary chunk (as ClassicLibrary).</summary>
        private static Dictionary<int, Texture2D> ReadTextures(string glb, GltfExtras extras, GltfImport import, LevelImportIndex index)
        {
            var textures = new Dictionary<int, Texture2D>();
            using var file = new BinaryReader(File.OpenRead(glb));
            long binary = BinaryChunkStart(file);
            foreach (int t in extras.BaseTextures.Distinct())
            {
                if (t < 0 || t >= extras.TextureImages.Length) continue;
                int image = extras.TextureImages[t];
                if (image < 0 || image >= extras.Images.Length) continue;
                var png = ImageBytes(file, binary, extras, image);
                if (png == null) continue;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, true) { hideFlags = HideFlags.DontSave };
                if (!ImageConversion.LoadImage(tex, png, false)) { UnityEngine.Object.DestroyImmediate(tex); continue; }
                var source = import.GetTexture(t);
                if (source != null) { tex.wrapModeU = source.wrapModeU; tex.wrapModeV = source.wrapModeV; tex.filterMode = source.filterMode; }
                tex.anisoLevel = 4;
                tex.name = extras.Materials.Select((m, i) => (m, i)).Where(p => p.i < extras.BaseTextures.Length && extras.BaseTextures[p.i] == t)
                    .Select(p => p.m.Textures.Values.FirstOrDefault()).FirstOrDefault(n => n != null) is { } path ? Path.GetFileName(path) : "texture " + t;
                textures[t] = tex;
                index.Owned.Add(tex);
            }
            return textures;
        }

        private static long BinaryChunkStart(BinaryReader r)
        {
            r.BaseStream.Position = 0;
            if (r.BaseStream.Length < 20 || r.ReadUInt32() != 0x46546C67) return 0;
            r.ReadUInt32();
            long total = r.ReadUInt32();
            long json = r.ReadUInt32();
            r.ReadUInt32();
            long at = 20 + json;
            if (at + 8 > total) return 0;
            r.BaseStream.Position = at;
            r.ReadUInt32();
            return r.ReadUInt32() == 0x004E4942 ? at + 8 : 0;
        }

        private static byte[]? ImageBytes(BinaryReader r, long binary, GltfExtras extras, int image)
        {
            var (view, uri) = extras.Images[image];
            if (view >= 0 && view < extras.Views.Length && binary != 0)
            {
                var (offset, length) = extras.Views[view];
                long start = binary + offset;
                if (offset >= 0 && length > 0 && start + length <= r.BaseStream.Length)
                {
                    r.BaseStream.Position = start;
                    return r.ReadBytes(length);
                }
            }
            const string prefix = "data:image/png;base64,";
            return uri != null && uri.StartsWith(prefix, StringComparison.Ordinal) ? Convert.FromBase64String(uri.Substring(prefix.Length)) : null;
        }

        /// <summary>The game's render-order class, as <c>ClassicMaterials.EffectiveRenderOrder</c> (internal there).</summary>
        private static long RenderOrder(long renderOrder, long dobjKind) =>
            dobjKind == 1 && renderOrder < 100_000_000L ? renderOrder + 100_000_000L : renderOrder;

        private static bool IsWater(MaterialExtras x) =>
            x.Effect != null && (x.Effect.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0 || x.Effect.IndexOf("wave", StringComparison.OrdinalIgnoreCase) >= 0);

        private static void LogSummary(LevelImportIndex index)
        {
            foreach (var m in index.Materials)
                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", $"{Tag}{index.Room} mat {m.Index}: texture {m.Texture}; " +
                    $"class {m.CensusClass ?? (index.HasCensus ? "(not in census)" : "(no census)")}; alpha {m.AlphaMode}" +
                    $"{(m.Blend ? " blend" : "")}{(m.TwoSided ? " two-sided" : "")}; {m.Triangles} tris; {m.Renderers.Count} renderers");
            int foliage = index.Materials.Count(m => m.Foliage);
            Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", $"{Tag}{index.Room} ({index.Level}): {index.Materials.Count} materials, " +
                $"{index.RendererCount} renderers, {index.Materials.Sum(m => m.Triangles)} triangles, {foliage} foliage materials " +
                $"({index.Materials.Where(m => m.Foliage).Sum(m => m.Triangles)} tris); census {(index.HasCensus ? "found" : "none")}");
        }

        /// <summary>Runs an async glTFast call to completion on the main thread, pumping its continuations (the editor importer's approach).</summary>
        private static T RunSync<T>(Func<Task<T>> start, int timeoutMs)
        {
            var previous = SynchronizationContext.Current;
            var pump = new Pump();
            SynchronizationContext.SetSynchronizationContext(pump);
            try
            {
                var task = start();
                var watch = Stopwatch.StartNew();
                while (!task.IsCompleted)
                {
                    if (!pump.RunOne()) pump.Wait(5);
                    if (watch.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"Level import: glTFast did not finish in {timeoutMs / 1000} s");
                }
                return task.GetAwaiter().GetResult();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        private sealed class Pump : SynchronizationContext
        {
            private readonly Queue<(SendOrPostCallback, object?)> _queue = new();
            private readonly AutoResetEvent _posted = new(false);

            public override void Post(SendOrPostCallback d, object? state)
            {
                lock (_queue) _queue.Enqueue((d, state));
                _posted.Set();
            }

            public override void Send(SendOrPostCallback d, object? state) => d(state);

            public override SynchronizationContext CreateCopy() => this;

            public bool RunOne()
            {
                (SendOrPostCallback, object?) item;
                lock (_queue)
                {
                    if (_queue.Count == 0) return false;
                    item = _queue.Dequeue();
                }
                item.Item1(item.Item2);
                return true;
            }

            public void Wait(int ms) => _posted.WaitOne(ms);
        }
    }
}
