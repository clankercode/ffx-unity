// FFXU (lane B414, part 1): the resident staged-model cache machinery AeonModelCache had, shared by the
// aeons and the party so both preload in the background after start-up and stage framed instances.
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
    /// One resident model set's background startup preload and staged cache: imports + battle idle clip
    /// (<see cref="ReserveIdle.TryFor"/>) + rigid-part base tables + a framed offscreen instance per model,
    /// built once in the background after startup and kept for the session, with borrow/return and
    /// incremental 1-sample-per-frame idle framing so boot never stalls a frame.
    /// <para>
    /// <see cref="AeonModelCache"/> (the ten aeons) and <see cref="PartyModelCache"/> (the seven party members)
    /// each hold one of these and expose their own static API; the machinery is shared, not copied. Inactive
    /// entries sit disabled on <see cref="EnemyModelPreview.ShowcaseLayer"/> with zero per-frame work.
    /// </para>
    /// </summary>
    internal sealed class ResidentModelCache
    {
        private readonly string[] _models;
        private readonly string _tag;   // the preload log's tag: "aeon-preload" / "party-preload"
        private readonly string _flag;  // the --no-<flag> switch that turns the preload off
        private readonly string _stageName;
        private readonly int _minSystemMemoryMb;
        private readonly bool _disabled;
        private int _lowMemory = -1; // -1 not asked yet, 0 no, 1 yes (asked once: TickPreload runs every frame)

        private readonly Dictionary<string, AeonModelCache.StagedEntry> Entries = new(StringComparer.Ordinal);
        private readonly HashSet<string> FailedModels = new(StringComparer.Ordinal);
        private readonly List<string> Queue;

        private GameObject? _stage;
        private CancellationTokenSource? _cancel;
        private bool _initialized;
        private bool _preloadDone;
        private string _activeModel = "";
        private Task<ClassicLibrary.Asset?>? _loadTask;
        private Task<ClassicLibrary.Instance?>? _instantiateTask;
        private Task<ushort[]>? _basesLoad;
        private bool _clipKnown;
        private ReserveIdle.Clip? _clip;

        // Incremental per-frame framing state (1 BakeMesh sample per frame so boot never stalls a frame).
        private AeonModelCache.StagedEntry? _framingEntry;
        private EnemyModelPreview.CameraFrame _framingFallback;
        private int _framingSample, _framingTotal;
        private readonly List<Vector3> FramingPoints = new(1024);
        private readonly List<Vector3> FramingVerts = new(512);
        private Mesh? _framingBakeMesh;

        // Boot & memory cost metrics (measured once across the startup preload pass)
        private double _startTime;
        private long _startAllocatedBytes, _startGfxBytes, _startManagedBytes;
        private double _maxInstMs, _maxSetupMs, _maxSampleMs, _maxFinishMs;

        /// <param name="minSystemMemoryMb">Below this much system memory the preload stays off (0: always on).
        /// Review of lane B414: the party's 7 staged models are a nicety; a small machine keeps its memory.</param>
        internal ResidentModelCache(string[] models, string tag, string flag, string stageName, int minSystemMemoryMb = 0)
        {
            _models = models;
            _tag = tag;
            _flag = flag;
            _stageName = stageName;
            _minSystemMemoryMb = minSystemMemoryMb;
            Queue = new List<string>(models.Length);
            // read once: TickPreload asks every frame of the session (review of lane B414: a per-frame
            // "no-" + flag string and argument scan before)
            _disabled = GameSettings.Flag("no-" + flag);
        }

        /// <summary><c>--no-&lt;flag&gt;</c> was given, or the machine has less memory than the cache asks for.</summary>
        internal bool Disabled => _disabled || LowMemory;

        /// <summary>True when the machine has less system memory than this cache's minimum (asked and logged once).</summary>
        internal bool LowMemory
        {
            get
            {
                if (_lowMemory >= 0) return _lowMemory == 1;
                int have = _minSystemMemoryMb > 0 ? SystemInfo.systemMemorySize : 0;
                bool low = _minSystemMemoryMb > 0 && have > 0 && have < _minSystemMemoryMb;
                _lowMemory = low ? 1 : 0;
                if (low) Debug.Log($"ffx {_tag}: off: {have} MB of system memory, below {_minSystemMemoryMb} MB");
                return low;
            }
        }

        internal bool PreloadStarted => _initialized;
        internal bool PreloadDone => _preloadDone;
        internal int ReadyCount => Entries.Count;
        internal int FailedCount => FailedModels.Count;
        internal double PreloadSeconds { get; private set; }
        internal double MaxTickMs { get; private set; }
        internal double TotalMainMs { get; private set; }
        internal int YieldedTicks { get; private set; }
        internal long PreloadAllocatedBytes { get; private set; }
        internal long PreloadGfxBytes { get; private set; }
        internal long PreloadManagedBytes { get; private set; }

        internal bool HasReady(string modelName) =>
            !string.IsNullOrEmpty(modelName) && Entries.ContainsKey(modelName);

        internal bool HasFailed(string modelName) =>
            !string.IsNullOrEmpty(modelName) && FailedModels.Contains(modelName);

        /// <summary>Moves <paramref name="modelName"/> to the front of the preload queue if it has not finished yet.</summary>
        internal void Prioritize(string modelName)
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

        /// <summary>Whether <paramref name="modelName"/> is staged, alive and not borrowed: pools skip busy entries.</summary>
        internal bool IsFree(string modelName) =>
            !string.IsNullOrEmpty(modelName) && Entries.TryGetValue(modelName, out var e)
            && e.Borrower == null && e.Pivot != null && e.Instance.Root != null;

        /// <summary>
        /// The staged, unborrowed models (never <paramref name="except"/>), into <paramref name="into"/>
        /// (cleared first). Zero allocation: the loading showcase's picker asks on every frame of play.
        /// </summary>
        internal void CollectFree(List<string> into, string? except = null)
        {
            into.Clear();
            foreach (var kv in Entries)
                if (kv.Key != except && kv.Value.Borrower == null && kv.Value.Pivot != null && kv.Value.Instance.Root != null)
                    into.Add(kv.Key);
        }

        /// <summary>
        /// Borrows a resident staged entry for <paramref name="borrower"/>. Returns false if the model is not
        /// staged yet or is currently borrowed by another preview.
        /// </summary>
        internal bool TryBorrow(string modelName, IAeonBorrower borrower, out AeonModelCache.StagedEntry? entry)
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
        internal void Return(AeonModelCache.StagedEntry? entry, IAeonBorrower borrower)
        {
            if (entry == null || !ReferenceEquals(entry.Borrower, borrower)) return;
            entry.Borrower = null;
            if (entry.Pivot != null) entry.Pivot.SetActive(false);
        }

        /// <summary>
        /// Advances background startup preloading by one non-blocking step (called from <see cref="StateView3D"/>).
        /// Yields whenever a map load, character load, or room load hold is active so startup preload never delays
        /// room reveal.
        /// </summary>
        internal void TickPreload(ClassicLibrary? library, Snapshot? s, string shownMapLevel, bool loadHoldActive = false)
        {
            if (Disabled || _preloadDone || library == null || !library.Open) return;
            if (AeonModelCache.ShouldYield(s, shownMapLevel, loadHoldActive)) { YieldedTicks++; return; }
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

        private void TickPreloadCore(ClassicLibrary library)
        {
            if (!_initialized)
            {
                _initialized = true;
                _cancel ??= new CancellationTokenSource();
                Queue.Clear();
                for (int i = 0; i < _models.Length; i++)
                    if (!Entries.ContainsKey(_models[i]) && !FailedModels.Contains(_models[i]))
                        Queue.Add(_models[i]);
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

        private void AdvanceActive(ClassicLibrary library)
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

        private bool BeginFraming(string modelName, ClassicLibrary.Instance inst, ReserveIdle.Clip? clip, ushort[]? bases)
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

        private bool AdvanceFraming()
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

        private AeonModelCache.StagedEntry? CreateEntryBase(
            string modelName,
            ClassicLibrary.Instance inst,
            ReserveIdle.Clip? clip,
            ushort[]? bases,
            out EnemyModelPreview.CameraFrame defaultFrame)
        {
            var pivot = EnemyModelPreview.StagePivot(_stage!, inst, modelName, out defaultFrame);
            var entry = new AeonModelCache.StagedEntry(modelName, pivot, inst, new StateView3D.BoneDriver(inst), clip);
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

        private AeonModelCache.StagedEntry? BuildEntry(string modelName, ClassicLibrary.Instance inst, ReserveIdle.Clip? clip, ushort[]? bases)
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

        private void DiscardFraming()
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

        private void FailActive()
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

        private void FinishPreload()
        {
            DiscardFraming();
            _preloadDone = true;
            PreloadSeconds = Math.Max(0.0, Time.realtimeSinceStartupAsDouble - _startTime);
            PreloadAllocatedBytes = Math.Max(0L, Profiler.GetTotalAllocatedMemoryLong() - _startAllocatedBytes);
            PreloadGfxBytes = Math.Max(0L, Profiler.GetAllocatedMemoryForGraphicsDriver() - _startGfxBytes);
            PreloadManagedBytes = Math.Max(0L, GC.GetTotalMemory(false) - _startManagedBytes);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx {0}: ready {1}/{2} failed={3} in {4:F2}s (alloc +{5:F1} MB, gfx +{6:F1} MB, managed +{7:F1} MB, max-tick {8:F2}ms [inst {9:F2} setup {10:F2} sample {11:F2} finish {12:F2}], total-main {13:F1}ms, yielded {14})",
                _tag, Entries.Count, _models.Length, FailedModels.Count, PreloadSeconds,
                PreloadAllocatedBytes / (1024.0 * 1024.0),
                PreloadGfxBytes / (1024.0 * 1024.0),
                PreloadManagedBytes / (1024.0 * 1024.0),
                MaxTickMs, _maxInstMs, _maxSetupMs, _maxSampleMs, _maxFinishMs, TotalMainMs, YieldedTicks));
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject(_stageName) { layer = EnemyModelPreview.ShowcaseLayer };
            _stage.hideFlags = HideFlags.HideAndDontSave;
            EnemyModelPreview.HideFromWorld();
        }

        /// <summary>EditMode test seam: registers a pre-instantiated synthetic model directly in the resident cache.</summary>
        internal bool RegisterForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip = null)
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
        internal void BeginBuildForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip)
        {
            _activeModel = modelName.Trim().ToLowerInvariant();
            _clip = clip;
            _clipKnown = true;
            _instantiateTask = Task.FromResult<ClassicLibrary.Instance?>(instance);
            _basesLoad = null;
        }

        internal bool StepBuildForTest()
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
        internal void Dispose()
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

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }
}
