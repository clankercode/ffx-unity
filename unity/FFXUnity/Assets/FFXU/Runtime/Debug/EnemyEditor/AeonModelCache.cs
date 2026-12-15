// FFXU (lane B392, aeons-page-ux): background startup preload and resident staged cache of all ten aeon menu models.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Preloads all ten playable aeons' menu models (meshes, textures, battle idle clips, rigid-part base tables, and
    /// framed offscreen instances) once in the background after startup and keeps them resident for the session.
    /// <para>
    /// Both <see cref="UI.FieldMenu.AeonsPage"/> and <see cref="UI.Battle.AeonPreviewPane"/> borrow directly from this
    /// cache through <see cref="EnemyModelPreview"/>, so switching aeons shows the posed 3D model on the very first
    /// frame (zero placeholder-letter frames, zero re-instantiation, zero re-framing). Inactive entries sit disabled
    /// on <see cref="EnemyModelPreview.ShowcaseLayer"/> with zero per-frame work while menus are closed.
    /// </para>
    /// </summary>
    internal static class AeonModelCache
    {
        /// <summary>
        /// All ten playable aeons' chr models (<c>g_PlayerModels[8..17]</c>): Valefor (s001), Ifrit (s002),
        /// Ixion (s003), Shiva (s004), Bahamut (s006), Anima (s007), Yojimbo (s008), Cindy (s009), Sandy (s010),
        /// Mindy (s011).
        /// </summary>
        internal static readonly string[] AllModels =
        {
            "s001", "s002", "s003", "s004", "s006", "s007", "s008", "s009", "s010", "s011",
        };

        internal sealed class StagedEntry
        {
            public readonly string ModelName;
            public readonly GameObject Pivot;
            public readonly ClassicLibrary.Instance Instance;
            public readonly StateView3D.BoneDriver Bones;
            public readonly ReserveIdle.Clip? Clip;
            public readonly List<EnemyModelPreview.DrawCall> Draws = new();
            public readonly SkinMirrorCull MirrorCull = new();
            public int MirrorRevision = -1;
            public EnemyModelPreview.CameraFrame SquareFrame;
            public EnemyModelPreview.CameraFrame RoundFrame;
            public EnemyModelPreview? Borrower;

            public StagedEntry(
                string modelName,
                GameObject pivot,
                ClassicLibrary.Instance instance,
                StateView3D.BoneDriver bones,
                ReserveIdle.Clip? clip)
            {
                ModelName = modelName;
                Pivot = pivot;
                Instance = instance;
                Bones = bones;
                Clip = clip;
            }
        }

        private static readonly bool Disabled = GameSettings.Flag("no-aeon-preload");
        private static readonly Dictionary<string, StagedEntry> Entries = new(StringComparer.Ordinal);
        private static readonly HashSet<string> FailedModels = new(StringComparer.Ordinal);
        private static readonly List<string> Queue = new(AllModels.Length);

        private static GameObject? _stage;
        private static CancellationTokenSource? _cancel;
        private static bool _initialized;
        private static bool _preloadDone;
        private static string _activeModel = "";
        private static Task<ClassicLibrary.Asset?>? _loadTask;
        private static Task<ClassicLibrary.Instance?>? _instantiateTask;
        private static Task<ushort[]>? _basesLoad;
        private static bool _clipKnown;
        private static ReserveIdle.Clip? _clip;

        // Incremental per-frame framing state (1 BakeMesh sample per frame so boot never stalls a frame).
        private static StagedEntry? _framingEntry;
        private static EnemyModelPreview.CameraFrame _framingFallback;
        private static int _framingSample, _framingTotal;
        private static readonly List<Vector3> FramingPoints = new(1024);
        private static readonly List<Vector3> FramingVerts = new(512);
        private static Mesh? _framingBakeMesh;

        // Boot & memory cost metrics (measured once across the startup preload pass)
        private static double _startTime;
        private static long _startAllocatedBytes, _startGfxBytes, _startManagedBytes;
        private static double _maxInstMs, _maxSetupMs, _maxSampleMs, _maxFinishMs;

        internal static bool PreloadStarted => _initialized;
        internal static bool PreloadDone => _preloadDone;
        internal static int ReadyCount => Entries.Count;
        internal static int FailedCount => FailedModels.Count;
        internal static double PreloadSeconds { get; private set; }
        internal static double MaxTickMs { get; private set; }
        internal static double TotalMainMs { get; private set; }
        internal static int YieldedTicks { get; private set; }
        internal static long PreloadAllocatedBytes { get; private set; }
        internal static long PreloadGfxBytes { get; private set; }
        internal static long PreloadManagedBytes { get; private set; }

        internal static bool IsAeonModel(string modelName)
        {
            for (int i = 0; i < AllModels.Length; i++)
                if (string.Equals(AllModels[i], modelName, StringComparison.Ordinal)) return true;
            return false;
        }

        internal static bool HasReady(string modelName) =>
            !string.IsNullOrEmpty(modelName) && Entries.ContainsKey(modelName);

        internal static bool HasFailed(string modelName) =>
            !string.IsNullOrEmpty(modelName) && FailedModels.Contains(modelName);

        /// <summary>Moves <paramref name="modelName"/> to the front of the preload queue if it has not finished yet.</summary>
        internal static void Prioritize(string modelName)
        {
            if (Disabled || _preloadDone || string.IsNullOrEmpty(modelName)) return;
            if (Entries.ContainsKey(modelName) || FailedModels.Contains(modelName) || _activeModel == modelName) return;
            int idx = Queue.IndexOf(modelName);
            if (idx > 0)
            {
                Queue.RemoveAt(idx);
                Queue.Insert(0, modelName);
            }
        }

        /// <summary>
        /// Borrows a resident staged aeon entry for <paramref name="borrower"/>. Returns false if the model is not
        /// staged yet or is currently borrowed by another preview.
        /// </summary>
        internal static bool TryBorrow(string modelName, EnemyModelPreview borrower, out StagedEntry? entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(modelName) || !Entries.TryGetValue(modelName, out var found)) return false;
            if (found.Pivot == null || found.Instance.Root == null)
            {
                Entries.Remove(modelName);
                return false;
            }
            if (found.Borrower != null && !ReferenceEquals(found.Borrower, borrower)) return false;
            found.Borrower = borrower;
            found.Pivot.SetActive(true);
            entry = found;
            return true;
        }

        /// <summary>Returns a borrowed entry and deactivates its GameObject so it costs zero work while unused.</summary>
        internal static void Return(StagedEntry? entry, EnemyModelPreview borrower)
        {
            if (entry == null || !ReferenceEquals(entry.Borrower, borrower)) return;
            entry.Borrower = null;
            if (entry.Pivot != null) entry.Pivot.SetActive(false);
        }

        /// <summary>True while a map transition, room character load, or load hold is active so preload yields.</summary>
        internal static bool ShouldYield(Snapshot? s, string shownMapLevel, bool loadHoldActive = false)
        {
            if (loadHoldActive) return true;
            if (s != null)
            {
                var w = s.World;
                if (w.MapLoading || w.MapChange || w.SceneLoading || w.CharactersLoading != 0) return true;
                if (MapPrefetch.IsMapLevel(w.Level) && shownMapLevel != w.Level) return true;
            }
            return false;
        }

        /// <summary>
        /// Advances background startup preloading by one non-blocking step (called from <see cref="StateView3D"/>).
        /// Yields whenever a map load, character load, or room load hold is active so startup preload never delays room reveal.
        /// </summary>
        internal static void TickPreload(ClassicLibrary? library, Snapshot? s, string shownMapLevel, bool loadHoldActive = false)
        {
            if (Disabled || _preloadDone || library == null || !library.Open) return;
            if (ShouldYield(s, shownMapLevel, loadHoldActive)) { YieldedTicks++; return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                TickPreloadCore(library);
            }
            finally
            {
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                TotalMainMs += ms;
                if (ms > MaxTickMs) MaxTickMs = ms;
            }
        }

        private static void TickPreloadCore(ClassicLibrary library)
        {

            if (!_initialized)
            {
                _initialized = true;
                _cancel ??= new CancellationTokenSource();
                Queue.Clear();
                for (int i = 0; i < AllModels.Length; i++)
                    if (!Entries.ContainsKey(AllModels[i]) && !FailedModels.Contains(AllModels[i]))
                        Queue.Add(AllModels[i]);
                _startTime = Time.realtimeSinceStartupAsDouble;
                _startAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
                _startGfxBytes = Profiler.GetAllocatedMemoryForGraphicsDriver();
                _startManagedBytes = GC.GetTotalMemory(false);
            }

            if (_activeModel.Length == 0)
            {
                while (Queue.Count > 0)
                {
                    string next = Queue[0];
                    Queue.RemoveAt(0);
                    if (Entries.ContainsKey(next) || FailedModels.Contains(next)) continue;
                    _activeModel = next;
                    _loadTask = null;
                    _instantiateTask = null;
                    _basesLoad = null;
                    _clipKnown = false;
                    _clip = null;
                    break;
                }
                if (_activeModel.Length == 0)
                {
                    FinishPreload();
                    return;
                }
            }

            AdvanceActive(library);
        }

        private static void AdvanceActive(ClassicLibrary library)
        {
            if (_framingEntry != null)
            {
                AdvanceFraming();
                return;
            }
            string model = _activeModel;
            if (library.Failed("chr", model))
            {
                FailActive();
                return;
            }

            // Kick off archive reads in parallel (glTF import + idle clip + rigid-part base elements).
            if (!_clipKnown && ReserveIdle.TryFor(model, 0, out var clip))
            {
                _clip = clip;
                _clipKnown = true;
            }
            _basesLoad ??= PartyPickerStage.LoadModelBasesAsync(model);

            if (_instantiateTask == null)
            {
                _loadTask ??= library.Load("chr", model, quiet: true);
                if (_loadTask == null || !_loadTask.IsCompleted) return;
                if (!_loadTask.IsCompletedSuccessfully || _loadTask.Result is not { } asset)
                {
                    FailActive();
                    return;
                }
                EnsureStage();
                _cancel ??= new CancellationTokenSource();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                _instantiateTask = asset.Instantiate(_stage!.transform, _cancel.Token, waitHair: false, prewarm: true);
                double ms = ElapsedMs(t0);
                if (ms > _maxInstMs) _maxInstMs = ms;
                return;
            }

            if (!_instantiateTask.IsCompleted || !_clipKnown || (_basesLoad != null && !_basesLoad.IsCompleted))
                return;

            var done = _instantiateTask;
            var bases = _basesLoad != null && _basesLoad.IsCompletedSuccessfully ? _basesLoad.Result : null;
            _instantiateTask = null;
            _loadTask = null;
            _basesLoad = null;

            if (!done.IsCompletedSuccessfully || done.Result is not { } inst)
            {
                FailActive();
                return;
            }

            BeginFraming(model, inst, _clip, bases);
        }

        private static bool BeginFraming(string modelName, ClassicLibrary.Instance inst, ReserveIdle.Clip? clip, ushort[]? bases)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            EnsureStage();
            var entry = CreateEntryBase(modelName, inst, clip, bases, out var defaultFrame);
            double ms = ElapsedMs(t0);
            if (ms > _maxSetupMs) _maxSetupMs = ms;
            if (entry == null)
            {
                inst.DisposeCloth();
                DestroyObject(inst.Root);
                FailActive();
                return false;
            }
            _framingEntry = entry;
            _framingFallback = defaultFrame;
            _framingSample = 0;
            _framingTotal = clip != null ? EnemyModelPreview.IdleSamples : 1;
            FramingPoints.Clear();
            FramingVerts.Clear();
            return true;
        }

        private static bool AdvanceFraming()
        {
            var entry = _framingEntry;
            if (entry == null) return true;
            if (_framingSample < _framingTotal)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                EnemyModelPreview.SampleIdleFrame(
                    entry.Instance, entry.Bones, entry.Clip, _framingSample, _framingTotal,
                    FramingPoints, FramingVerts, ref _framingBakeMesh);
                double ms = ElapsedMs(t0);
                if (ms > _maxSampleMs) _maxSampleMs = ms;
                _framingSample++;
                return false;
            }
            long tf = System.Diagnostics.Stopwatch.GetTimestamp();
            EnemyModelPreview.FinishIdleFrames(FramingPoints, _framingFallback, out entry.SquareFrame, out entry.RoundFrame);
            if (entry.Clip != null) entry.Bones.Play(entry.Clip, 0f);
            entry.MirrorCull.Sync(entry.Instance, maybeBoneMirrored: entry.Bones.HasMirroredBone);
            if (entry.MirrorRevision != entry.MirrorCull.LocalRevision)
            {
                entry.MirrorRevision = entry.MirrorCull.LocalRevision;
                EnemyModelPreview.CollectDrawsInto(entry.Instance, entry.Draws);
            }
            entry.Pivot.SetActive(false);
            Entries[entry.ModelName] = entry;
            _framingEntry = null;
            FramingPoints.Clear();
            FramingVerts.Clear();
            _activeModel = "";
            _clipKnown = false;
            _clip = null;
            double fms = ElapsedMs(tf);
            if (fms > _maxFinishMs) _maxFinishMs = fms;
            return true;
        }

        private static double ElapsedMs(long t0) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        private static StagedEntry? CreateEntryBase(
            string modelName,
            ClassicLibrary.Instance inst,
            ReserveIdle.Clip? clip,
            ushort[]? bases,
            out EnemyModelPreview.CameraFrame defaultFrame)
        {
            var pivot = EnemyModelPreview.StagePivot(_stage!, inst, modelName, out defaultFrame);
            var entry = new StagedEntry(modelName, pivot, inst, new StateView3D.BoneDriver(inst), clip);
            if (entry.Bones.RigidCount > 0 && bases != null && bases.Length > 0)
                entry.Bones.AttachClipBases(bases);
            foreach (var part in inst.Parts)
                if (part.Renderer is SkinnedMeshRenderer skin)
                    skin.forceMatrixRecalculationPerRender = true;
            pivot.transform.localRotation = Quaternion.Euler(0f, EnemyModelPreview.IdleYaw, 0f);
            inst.Root.SetActive(true);
            pivot.SetActive(true);

            entry.MirrorCull.Sync(inst, maybeBoneMirrored: entry.Bones.HasMirroredBone);
            entry.MirrorRevision = entry.MirrorCull.LocalRevision;
            EnemyModelPreview.CollectDrawsInto(inst, entry.Draws);
            if (entry.Draws.Count == 0)
            {
                entry.MirrorCull.Dispose();
                DestroyObject(pivot);
                return null;
            }
            return entry;
        }

        private static StagedEntry? BuildEntry(string modelName, ClassicLibrary.Instance inst, ReserveIdle.Clip? clip, ushort[]? bases)
        {
            var entry = CreateEntryBase(modelName, inst, clip, bases, out var defaultFrame);
            if (entry == null) return null;

            EnemyModelPreview.ComputeIdleFrames(inst, entry.Bones, clip, defaultFrame, out entry.SquareFrame, out entry.RoundFrame);
            if (clip != null) entry.Bones.Play(clip, 0f);
            entry.MirrorCull.Sync(inst, maybeBoneMirrored: entry.Bones.HasMirroredBone);
            if (entry.MirrorRevision != entry.MirrorCull.LocalRevision)
            {
                entry.MirrorRevision = entry.MirrorCull.LocalRevision;
                EnemyModelPreview.CollectDrawsInto(inst, entry.Draws);
            }
            return entry;
        }

        private static void DiscardFraming()
        {
            if (_framingEntry != null)
            {
                _framingEntry.MirrorCull.Dispose();
                _framingEntry.Instance.DisposeCloth();
                if (_framingEntry.Pivot != null) DestroyObject(_framingEntry.Pivot);
                else if (_framingEntry.Instance.Root != null) DestroyObject(_framingEntry.Instance.Root);
                _framingEntry = null;
            }
            FramingPoints.Clear();
            FramingVerts.Clear();
            _framingSample = 0;
            _framingTotal = 0;
            if (_framingBakeMesh != null)
            {
                DestroyObject(_framingBakeMesh);
                _framingBakeMesh = null;
            }
        }

        private static void FailActive()
        {
            DiscardFraming();
            if (_activeModel.Length > 0) FailedModels.Add(_activeModel);
            _activeModel = "";
            _loadTask = null;
            _instantiateTask = null;
            _basesLoad = null;
            _clipKnown = false;
            _clip = null;
        }

        private static void FinishPreload()
        {
            DiscardFraming();
            _preloadDone = true;
            PreloadSeconds = Math.Max(0.0, Time.realtimeSinceStartupAsDouble - _startTime);
            PreloadAllocatedBytes = Math.Max(0L, Profiler.GetTotalAllocatedMemoryLong() - _startAllocatedBytes);
            PreloadGfxBytes = Math.Max(0L, Profiler.GetAllocatedMemoryForGraphicsDriver() - _startGfxBytes);
            PreloadManagedBytes = Math.Max(0L, GC.GetTotalMemory(false) - _startManagedBytes);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx aeon-preload: ready {0}/{1} failed={2} in {3:F2}s (alloc +{4:F1} MB, gfx +{5:F1} MB, managed +{6:F1} MB, max-tick {7:F2}ms [inst {8:F2} setup {9:F2} sample {10:F2} finish {11:F2}], total-main {12:F1}ms, yielded {13})",
                Entries.Count, AllModels.Length, FailedModels.Count, PreloadSeconds,
                PreloadAllocatedBytes / (1024.0 * 1024.0),
                PreloadGfxBytes / (1024.0 * 1024.0),
                PreloadManagedBytes / (1024.0 * 1024.0),
                MaxTickMs, _maxInstMs, _maxSetupMs, _maxSampleMs, _maxFinishMs, TotalMainMs, YieldedTicks));
        }

        private static void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject("FFXU aeon model cache stage") { layer = EnemyModelPreview.ShowcaseLayer };
            _stage.hideFlags = HideFlags.HideAndDontSave;
            EnemyModelPreview.HideFromWorld();
        }

        /// <summary>EditMode test seam: registers a pre-instantiated synthetic model directly in the resident cache.</summary>
        internal static bool RegisterForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip = null)
        {
            string key = modelName.Trim().ToLowerInvariant();
            EnsureStage();
            var entry = BuildEntry(key, instance, clip, null);
            if (entry == null) return false;
            entry.Pivot.SetActive(false);
            Entries[key] = entry;
            FailedModels.Remove(key);
            return true;
        }

        /// <summary>EditMode test seam: runs the preload's post-instantiate build pipeline one tick at a time.</summary>
        internal static void BeginBuildForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip)
        {
            _activeModel = modelName.Trim().ToLowerInvariant();
            _clip = clip;
            _clipKnown = true;
            _instantiateTask = Task.FromResult<ClassicLibrary.Instance?>(instance);
            _basesLoad = null;
        }

        internal static bool StepBuildForTest()
        {
            if (_activeModel.Length == 0) return true;
            if (_framingEntry != null) return AdvanceFraming();
            if (_instantiateTask != null && _instantiateTask.IsCompleted)
            {
                var inst = _instantiateTask.Result;
                _instantiateTask = null;
                if (inst == null) { FailActive(); return true; }
                return !BeginFraming(_activeModel, inst, _clip, null);
            }
            return false;
        }

        /// <summary>Releases all cached instances and stage objects (called on world teardown and test reset).</summary>
        internal static void Dispose()
        {
            DiscardFraming();
            if (_cancel != null)
            {
                _cancel.Cancel();
                _cancel.Dispose();
                _cancel = null;
            }
            if (_instantiateTask != null)
            {
                var late = _instantiateTask;
                _instantiateTask = null;
                if (SynchronizationContext.Current != null)
                {
                    late.ContinueWith(t =>
                    {
                        if (t.IsCompletedSuccessfully && t.Result is { } made)
                        {
                            made.DisposeCloth();
                            DestroyObject(made.Root);
                        }
                    }, TaskScheduler.FromCurrentSynchronizationContext());
                }
            }
            foreach (var entry in Entries.Values)
            {
                entry.Borrower = null;
                entry.MirrorCull.Dispose();
                entry.Instance.DisposeCloth();
                if (entry.Pivot != null) DestroyObject(entry.Pivot);
                else if (entry.Instance.Root != null) DestroyObject(entry.Instance.Root);
            }
            Entries.Clear();
            FailedModels.Clear();
            Queue.Clear();
            _activeModel = "";
            _loadTask = null;
            _basesLoad = null;
            _clipKnown = false;
            _clip = null;
            _initialized = false;
            _preloadDone = false;
            PreloadSeconds = 0.0;
            MaxTickMs = 0.0;
            TotalMainMs = 0.0;
            YieldedTicks = 0;
            _maxInstMs = 0.0;
            _maxSetupMs = 0.0;
            _maxSampleMs = 0.0;
            _maxFinishMs = 0.0;
            PreloadAllocatedBytes = 0;
            PreloadGfxBytes = 0;
            PreloadManagedBytes = 0;
            if (_stage != null)
            {
                DestroyObject(_stage);
                _stage = null;
            }
        }

        internal static void ResetForTests() => Dispose();

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }
}
