// FFXU (lane B246, hair-cold-prep): a model's hair prepared a step at a time, its work on a worker.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using Debug = UnityEngine.Debug;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.Looks.Hair;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    public sealed partial class ClassicLibrary
    {
        /// <summary>
        /// Lane B246: hair prepared off the main thread. A model keeps one result per <see cref="HairVariant"/> (draped,
        /// smoothed, transferred, sheets). A job reads each mesh's arrays in small steps, a worker does the drape, the
        /// displacement UVs, the weight solve, the sheet rebuild and the pin analysis on them, and the main thread writes
        /// the finished meshes back in small steps. Until a variant is ready an instance draws what it drew before (the
        /// plain meshes, or another variant), and swaps when it is. <see cref="ApplyInstanceMeshesSync"/> is the
        /// synchronous path its result is checked against.
        /// </summary>
        internal sealed partial class Asset
        {
            private const int HairMaxVariants = 8;
            /// <summary>Lane B257: allow one retry after a worker exception before caching the variant plain for the session.</summary>
            private const int HairMaxFailures = 2;
            /// <summary>How long an instance being made waits for its hair before it is shown without it.</summary>
            private const double HairWaitSeconds = 10;

            /// <summary>Tests, and a dev player's <c>hair-sync</c> flag: the synchronous path of lane B245, the reference the worker path is checked against.</summary>
            internal static bool ForceSyncHairForTest;
            /// <summary>Tests: invoked on the hair worker before each solve/build pass so retry/fallback paths can inject failures.</summary>
            internal static Action<HairVariant, bool>? HairWorkerHookForTest;
            private static bool SyncHairPath => ForceSyncHairForTest || (BuildFlavor.IsDev && GameSettings.Flag("hair-sync"));

            private readonly Dictionary<HairVariant, HairPrepared> _hairPrepared = new();
            private readonly Dictionary<HairVariant, int> _hairFailures = new();
            /// <summary>Jobs waiting for the one running: at most two, the newest asked last.</summary>
            private readonly List<HairJob> _hairQueue = new();
            private HairJob? _hairJob;
            private int _hairFrame = int.MinValue, _hairSerial;
            private bool _prewarming;

            /// <summary>Tests: how many hair jobs this model started.</summary>
            internal int HairJobsStarted { get; private set; }
            /// <summary>Tests: how many jobs were asked for (two requests for one variant ask once).</summary>
            internal int HairJobsAsked { get; private set; }
            /// <summary>Tests: the variants prepared and kept.</summary>
            internal int HairPreparedCount => _hairPrepared.Count;
            /// <summary>Tests: whether a job is running or waiting.</summary>
            internal bool HairBusy => _hairJob != null || _hairQueue.Count > 0;
            /// <summary>Tests: the variant prepared last, with what its job took.</summary>
            internal HairPrepared? LastHairPrepared { get; private set; }
            /// <summary>Tests: the meshes the running job has made so far (its writer's and its finished parts').</summary>
            internal List<Mesh> HairJobMeshesForTest()
            {
                var meshes = new List<Mesh>();
                if (_hairJob == null) return meshes;
                if (_hairJob.Writer?.Mesh != null) meshes.Add(_hairJob.Writer.Mesh);
                foreach (var mesh in _hairJob.Meshes) if (mesh != null) meshes.Add(mesh);
                return meshes;
            }

            private bool HasHairProfile => _kind == "chr" && Looks.Hair.PartyHairProfile.ForModel(_name) != null;

            /// <summary>Lane B258: what a prepared variant keeps of a rebuilt hair surface after upload (no mesh arrays or blend shapes).</summary>
            internal readonly struct PreparedSurface
            {
                internal readonly int Part;
                internal readonly int[] Slots;
                internal readonly HashSet<int> Acquired;
                /// <summary>Lane B305: the part's hanging strands (null: none).</summary>
                internal readonly HairStrandSet? Strands;

                internal PreparedSurface(int part, int[] slots, HashSet<int> acquired, HairStrandSet? strands = null)
                {
                    Part = part;
                    Slots = slots;
                    Acquired = acquired;
                    Strands = strands;
                }
            }

            /// <summary>
            /// Lane B246 / B258: one variant prepared: only what every instance of the model draws for it after upload
            /// (the meshes, the hair submesh lists, the primary's hair metadata and the rebuilt sheets' slot sets).
            /// Drops <see cref="HairSource"/>, <see cref="HairSource.PartPlan"/> (UV2/4/5),
            /// <see cref="LoopSubdivider.SubdividedMeshData"/> (vertices, normals, expanded blend shapes) and any
            /// instance <see cref="Effects.ClothView.Binding"/> references once uploaded.
            /// </summary>
            internal sealed class HairPrepared
            {
                internal readonly HairVariant Variant;
                /// <summary>The mesh each part starts from (the smoothed one for a variant that smooths).</summary>
                internal readonly Mesh?[] Base;
                /// <summary>A mesh of the variant's own where a part needs one; null where the part draws its base.</summary>
                internal readonly Mesh?[] Meshes;
                /// <summary>Per part: the submeshes that stop casting (weighted hair and displaced hair cards); null when none.</summary>
                internal readonly int[]?[] HairSubmeshes;
                /// <summary>The primary hair renderer's metadata (null when the model has no weighted hair in this variant).</summary>
                internal readonly PartyHairMeshInfo? PrimaryInfo;
                /// <summary>The rebuilt sheets' parts, slots and acquired cloth submeshes (no mesh data or blend shapes).</summary>
                internal readonly PreparedSurface[] Surfaces;
                /// <summary>Meshes made for the variant, destroyed with it.</summary>
                internal readonly List<Mesh> Owned = new();
                /// <summary>The hair renderer's part (-1: the model has no weighted hair in this variant).</summary>
                internal readonly int Primary;
                internal readonly int Serial;
                /// <summary>Instances drawing it now.</summary>
                internal int Uses;
                /// <summary>What its job took: the main thread's steps and the worker's passes (read by HairColdPrepTests).</summary>
                internal double CaptureMs, UploadMs, SolveMs, BuildMs;

                internal HairPrepared(HairVariant variant, Mesh?[] baseMeshes, Mesh?[] meshes,
                    int[]?[] hairSubmeshes, PartyHairMeshInfo? primaryInfo, PreparedSurface[] surfaces, int primary, int serial)
                {
                    Variant = variant;
                    Base = baseMeshes;
                    Meshes = meshes;
                    HairSubmeshes = hairSubmeshes;
                    PrimaryInfo = primaryInfo;
                    Surfaces = surfaces;
                    Primary = primary;
                    Serial = serial;
                }
            }

            /// <summary>One variant being prepared. The stages run in order; each step is one Unity call, within the frame's share.</summary>
            private sealed class HairJob
            {
                internal const int Capture = 0, Solving = 1, Shapes = 2, Building = 3, Upload = 4, Materials = 5;
                internal readonly HairVariant Variant;
                internal readonly HairSource Source;
                /// <summary>Instances that asked and still draw something else.</summary>
                internal readonly List<Instance> Waiting = new();
                /// <summary>Nobody is waiting (a prewarm): a smaller share of each frame, and it gives way.</summary>
                internal bool Background;
                /// <summary>Dropped: a worker still running stops at its next part, and its result is not kept.</summary>
                internal volatile bool Cancelled;

                internal HairPartData[] Data = Array.Empty<HairPartData>();
                internal HairSource.PartPlan[] Plan = Array.Empty<HairSource.PartPlan>();
                internal HairSource.Surface[] Surfaces = Array.Empty<HairSource.Surface>();
                internal int Primary = -1;
                internal int Stage, Part, Index;
                internal HairMeshWriter? Writer;
                internal Mesh?[] Meshes = Array.Empty<Mesh?>();
                internal int[] MaterialMarks = Array.Empty<int>(), MaterialCopies = Array.Empty<int>();
                internal double CaptureMs, ShapesMs, UploadMs, MaterialsMs, SolveMs, BuildMs;
                /// <summary>The job's slowest read and write, and whether a collection began inside either (the done line names them).</summary>
                                internal double SlowReadMs, SlowWriteMs;
                internal string SlowRead = "", SlowWrite = "";

                /// <summary>Review B246: bytes the process allocated during the main thread's read and write steps (every thread's, Boehm's count; -1: no counter).</summary>
                internal long ReadBytes, WriteBytes;

                internal void Read(StepMark mark, string what)
                {
                    long bytes = Bytes(mark);
                    ReadBytes += bytes;
                    double ms = HairPrepCost.MsSince(mark.At);
                    if (ms > SlowReadMs) { SlowReadMs = ms; SlowRead = Describe(mark, what, bytes); }
                }

                internal void Write(StepMark mark, string what)
                {
                    long bytes = Bytes(mark);
                    WriteBytes += bytes;
                    double ms = HairPrepCost.MsSince(mark.At);
                    if (ms > SlowWriteMs) { SlowWriteMs = ms; SlowWrite = Describe(mark, what, bytes); }
                }

                // Review B246: what a slow step was doing: whether a collection began inside it, the main thread's own CPU
                // time in it (wall time far above it = blocked or not scheduled), every thread's allocations, and how many
                // hair workers were running.
                private static string Describe(StepMark mark, string what, long bytes)
                {
                    if (Collected(mark)) what += " (gc)";
                    if (!HairPrepCost.Logging) return what;
                    var now = BoxHold.Take();
                    long queued = HairPrepCost.RunQueueNs();
                    return string.Format(CultureInfo.InvariantCulture, "{0} [cpu {1}, run queue {5}, box hold {2}, {3:F0} KB, workers {4}]",
                        what, now.ThreadNs > 0 && mark.Box.ThreadNs > 0 ? ((now.ThreadNs - mark.Box.ThreadNs) / 1e6).ToString("F2", CultureInfo.InvariantCulture) + " ms" : "?",
                        now.Known && mark.Box.Known ? ((now.StallUs - mark.Box.StallUs) / 1000.0).ToString("F2", CultureInfo.InvariantCulture) + " ms" : "?",
                        bytes / 1024.0, Math.Max(mark.Workers, HairWorkersBusy),
                        queued >= 0 && mark.QueuedNs >= 0 ? ((queued - mark.QueuedNs) / 1e6).ToString("F2", CultureInfo.InvariantCulture) + " ms" : "?");
                }

                internal HairJob(HairVariant variant, HairSource source, bool background)
                {
                    Variant = variant;
                    Source = source;
                    Background = background;
                }
            }

            // ------------------------------------------------------------------ applying

            /// <summary>
            /// Lane B246: gives <paramref name="instance"/> the meshes it should draw. A model without rebuilt hair takes
            /// them at once (<see cref="ApplyBaseMeshes"/>). One with rebuilt hair takes its variant's result when that is
            /// prepared, and otherwise asks for it (<see cref="AskHair"/>), keeps what it draws, and returns false until it
            /// is ready: the next call swaps it in.
            /// </summary>
            internal bool ApplyInstanceMeshes(Instance instance, bool wantSmooth, bool drapeCloth)
            {
                if (_disposed || instance.Root == null) return true;
                if (SyncHairPath) return ApplyInstanceMeshesSync(instance, wantSmooth, drapeCloth);
                bool eligible = ModelDetailSettings.ShouldSmoothModel(_kind, _name);
                if (!HasHairProfile || LiveLook.ClassicOnly)
                    return ApplyBaseMeshes(instance, wantSmooth, drapeCloth, eligible, garments: true);
                var variant = new HairVariant(drapeCloth, wantSmooth, instance.ClothRetarget, WantsHairSurface, GarmentsWanted());
                        if (_hairPrepared.TryGetValue(variant, out var prepared))
                        {
                            // Review B246: it draws this variant already. Applying it again would make new sheet draws
                            // (PartyHairRuntime snaps the hair back to rest) and spend the frame's share, every frame
                            // another actor's job keeps the detail sync pending.
                            // Review B258: still stamp it, or a look or settings revision leaves StageDetailSync.NeedsSync
                            // true for good and every stage calls this again each frame.
                            if (instance.HairApplied == variant && instance.HairPending == null)
                            {
                                instance.StampDetailState();
                                return true;
                            }
                            // One actor a frame, as many as stay under the share: a look switch moves the whole party at once.
                            if (!HairPrepBudget.ApplyStep())
                            {
                                instance.HairPending = variant;
                                return false;
                            }
                            long at = HairPrepCost.Mark();
                            ApplyPrepared(instance, prepared);
                            HairPrepBudget.SpendApply(at);
                            return true;
                        }
                // Not ready: an instance without a variant draws the plain meshes (no drape, no hair) until it is; one that
                // draws another variant keeps it. The plain meshes go on once, not at every ask.
                if (instance.HairApplied == null && !instance.HairPlain)
                {
                    ApplyBaseMeshes(instance, wantSmooth, drapeCloth: false, eligible);
                    instance.HairPlain = true;
                }
                AskHair(instance, variant);
                instance.HairPending = variant;
                return false;
            }

            /// <summary>
            /// The meshes without rebuilt hair: each part's own, or its smoothed copy, and the draped copy a swapped
            /// high-detail model's cloth takes (made on the main thread, once per mesh: for a model whose hair is not
            /// rebuilt the drape and the displacement UVs are all it gets). False while a smoothed copy is still being made.
            /// </summary>
            private bool ApplyBaseMeshes(Instance instance, bool wantSmooth, bool drapeCloth, bool eligible, bool garments = false)
            {
                bool allReady = true, hair = HasHairProfile;
                ForgetHair(instance);
                ClearHair(instance);
                for (int i = 0; i < instance.Parts.Count; i++)
                {
                    var part = instance.Parts[i];
                    if (part.Renderer == null || part.Mesh == null) continue;
                    Mesh baseMesh = part.Mesh;
                    if (wantSmooth && eligible && part.Renderer is SkinnedMeshRenderer skin)
                    {
                        if (_smoothedMeshes.TryGetValue(part.Mesh, out var sm)) baseMesh = sm;
                        else
                        {
                            allReady = false;
                            // Start the worker once; a later sync finds it.
                            _ = EnsureSmoothedAsync(part.Mesh, skin, part.ClothSubmeshes, CancellationToken.None);
                        }
                    }
                    bool wantSwappedMesh = drapeCloth && (part.ClothSubmeshes != null
                        || (instance.ClothRetarget != null && instance.ClothRetarget.DisplacementTargets.Count > 0));
                    long draped = HairPrepCost.Mark();
                    Mesh target = wantSwappedMesh
                        ? GetOrCreateDraped(baseMesh, part.ClothSubmeshes, part.MeshIndex, part.PrimitiveIndices, instance.ClothRetarget)
                        : baseMesh;
                    if (wantSwappedMesh && hair) HairPrepCost.Add(HairPrepCost.Draped, draped);
                    // Lane B247 / B258: a model whose hair is not rebuilt takes this path for good. Never run
                    // GarmentSkin.Hang synchronously on the main thread: use the cached garment mesh or kick off
                    // EnsureGarmentAsync on a worker (next sync picks it up automatically, as EnsureSmoothedAsync does).
                    if (garments && !LiveLook.Classic && !Effects.GarmentSkin.Old && part.ClothSubmeshes != null
                        && part.Renderer is SkinnedMeshRenderer garmentSkin)
                    {
                        if (_garmentMeshes.TryGetValue(target, out var gm)) target = gm;
                        else
                        {
                            allReady = false;
                            _ = EnsureGarmentAsync(target, garmentSkin, instance, CancellationToken.None);
                        }
                    }
                    if (part.Renderer is SkinnedMeshRenderer smr) SwapSkinnedMesh(smr, target);
                    else if (part.Renderer.TryGetComponent<MeshFilter>(out var mf))
                    {
                        if (target != null && !ReferenceEquals(mf.sharedMesh, target)) mf.sharedMesh = target;
                    }
                }
                instance.AppliedSmooth = wantSmooth && allReady;
                instance.AppliedHairSurfaceSetting = false;
                instance.BaseDetailPending = !allReady;
                instance.StampDetailState();
                Effects.ClothView.DropBasesWithoutUvs(instance);
                return allReady;
            }

            private static void ClearHair(Instance instance)
            {
                instance.HairDraws = null;
                foreach (var item in instance.Cloth) item.HairSurface = false;
                instance.HairInfo = null;
                instance.HairRenderer = null;
                instance.HairSubmeshesByRenderer?.Clear();
            }

            /// <summary>Main thread: a prepared variant's meshes, hair and sheets on <paramref name="instance"/>, as the synchronous path leaves them.</summary>
            private void ApplyPrepared(Instance instance, HairPrepared prepared)
            {
                long apply = HairPrepCost.Mark();
                ForgetHair(instance);
                ClearHair(instance);
                int count = instance.Parts.Count;
                var partHairSubs = new int[]?[count];
                bool anyHair = false;
                var mark = StepAt();
                double meshMs, castMs, sheetMs, slowMs = 0;
                string slowPart = "";
                for (int i = 0; i < count; i++)
                {
                    var part = instance.Parts[i];
                    if (part.Renderer == null) continue;
                    var mesh = (i < prepared.Meshes.Length ? prepared.Meshes[i] : null)
                        ?? (i < prepared.Base.Length ? prepared.Base[i] : null) ?? part.Mesh;
                    if (part.Renderer is SkinnedMeshRenderer smr)
                    {
                        long at = HairPrepCost.Mark();
                        SwapSkinnedMesh(smr, mesh);
                        double took = HairPrepCost.MsSince(at);
                        if (took > slowMs) { slowMs = took; slowPart = mesh != null ? mesh.name : "?"; }
                        var subs = i < prepared.HairSubmeshes.Length ? prepared.HairSubmeshes[i] : null;
                        if (subs != null && subs.Length > 0)
                        {
                            partHairSubs[i] = subs;
                            (instance.HairSubmeshesByRenderer ??= new Dictionary<Renderer, int[]>())[smr] = subs;
                            anyHair = true;
                        }
                        if (i == prepared.Primary)
                        {
                            instance.HairInfo = prepared.PrimaryInfo;
                            instance.HairRenderer = smr;
                        }
                    }
                    else if (part.Renderer.TryGetComponent<MeshFilter>(out var mf))
                    {
                        if (mesh != null && !ReferenceEquals(mf.sharedMesh, mesh)) mf.sharedMesh = mesh;
                    }
                }
                meshMs = HairPrepCost.MsSince(mark.At);
                long casting = HairPrepCost.Mark();
                if (anyHair) ApplyHairCasting(instance.Parts, partHairSubs);
                castMs = HairPrepCost.MsSince(casting);
                if (prepared.Surfaces.Length > 0) AttachHairSurfaces(instance, prepared);
                sheetMs = HairPrepCost.MsSince(casting) - castMs;
                prepared.Uses++;
                instance.HairApplied = prepared.Variant;
                instance.AppliedSmooth = prepared.Variant.Smooth;
                instance.AppliedHairSurfaceSetting = prepared.Variant.Sheets;
                instance.BaseDetailPending = false;
                instance.StampDetailState();
                Effects.ClothView.DropBasesWithoutUvs(instance);
                HairPrepCost.Add(HairPrepCost.Apply, apply);
                if (HairPrepCost.Logging)
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx hair prep: applied {0} {1}: {2:F2} ms{3}: meshes {4:F2} ms (slowest {5} {6:F2} ms), casting {7:F2} ms, sheets {8:F2} ms",
                        _name, prepared.Variant, HairPrepCost.MsSince(apply), Collected(mark) ? " (a collection began inside)" : "",
                        meshMs, slowPart, slowMs, castMs, sheetMs));
            }

            /// <summary>Main thread: the rebuilt sheets on their renderers; their cloth bindings stop simulating.</summary>
            private static void AttachHairSurfaces(Instance instance, HairPrepared prepared)
            {
                var draws = new List<HairSurface.Draw>();
                foreach (var surface in prepared.Surfaces)
                {
                    var mesh = surface.Part < prepared.Meshes.Length ? prepared.Meshes[surface.Part] : null;
                    if (mesh == null || surface.Part >= instance.Parts.Count
                        || instance.Parts[surface.Part].Renderer is not SkinnedMeshRenderer skin || !SwapSkinnedMesh(skin, mesh)) continue;
                    foreach (var item in instance.Cloth)
                        if (item.Renderer == skin && surface.Acquired.Contains(item.Submesh)) item.HairSurface = true;
                    draws.Add(new HairSurface.Draw(skin, surface.Slots, surface.Strands));
                }
                if (draws.Count != 0) instance.HairDraws = draws.ToArray();
                if (HairPrepCost.Logging)
                    foreach (var d in draws)
                        if (d.Strands != null)
                            Debug.Log($"ffx hair strands: {d.Skin.name} {d.Strands.Describe()}"
                                + (prepared.PrimaryInfo is { } hi ? d.Strands.Geometry(hi.HeadCenterBind, hi.Profile.HeadColliderRadius) : ""));
            }

            /// <summary>The instance no longer draws a variant nor waits for one: its entry in the waiting lists goes, and its use of what it drew.</summary>
            internal void ForgetHair(Instance instance)
            {
                _hairJob?.Waiting.Remove(instance);
                foreach (var job in _hairQueue) job.Waiting.Remove(instance);
                if (instance.HairApplied is { } applied && _hairPrepared.TryGetValue(applied, out var prepared))
                    prepared.Uses = Math.Max(0, prepared.Uses - 1);
                instance.HairApplied = null;
                instance.HairPending = null;
                instance.HairPlain = false;
            }

            // ------------------------------------------------------------------ asking

            /// <summary>
            /// Asks for <paramref name="variant"/> for <paramref name="instance"/>. Two requests for one variant share the
            /// job; one job runs at a time and at most two more wait, the newest asked last.
            /// </summary>
            private void AskHair(Instance instance, HairVariant variant)
            {
                PollHair();
                if (_disposed || _hairPrepared.ContainsKey(variant)) return;
                if (HairJobFor(variant) == null)
                {
                    // It waits its turn (<see cref="PollHair"/> begins it: the smoothed meshes it starts from are found there).
                    var job = new HairJob(variant, CaptureHairSource(instance, variant), instance.BackgroundHair);
                    HairJobsAsked++;
                    while (_hairQueue.Count >= 2)
                    {
                        // At most two wait: a prewarm nobody asks for gives way first, else the oldest (its waiters ask again).
                        int victim = 0;
                        for (int i = 0; i < _hairQueue.Count; i++)
                            if (_hairQueue[i].Background) { victim = i; break; }
                        DropHairJob(_hairQueue[victim]);
                    }
                    _hairQueue.Add(job);
                }
                var waiting = HairJobFor(variant)!;
                // Review B246: it no longer waits for what it asked before (a look or setting switch mid-job): a job
                // nobody else waits for is dropped at the next poll instead of running to the end.
                if (_hairJob != null && _hairJob != waiting) _hairJob.Waiting.Remove(instance);
                foreach (var queued in _hairQueue) if (queued != waiting) queued.Waiting.Remove(instance);
                if (!instance.BackgroundHair) waiting.Background = false;
                if (!waiting.Waiting.Contains(instance)) waiting.Waiting.Add(instance);
            }

            /// <summary>The job running or waiting for <paramref name="variant"/>, if any.</summary>
            private HairJob? HairJobFor(HairVariant variant)
            {
                if (_hairJob is { } active && active.Variant == variant) return active;
                foreach (var queued in _hairQueue)
                    if (queued.Variant == variant) return queued;
                return null;
            }

            /// <summary>
            /// Lane B246: an instance being made waits for its hair, a frame at a time (<see cref="PollHair"/>), until the
            /// variant is prepared, the wait is cancelled, or <see cref="HairWaitSeconds"/> pass (then it is shown without
            /// it and swaps when it is).
            /// </summary>
            private async Task WaitHairAsync(Instance instance, bool wantSmooth, bool drapeCloth, bool waitHair, CancellationToken cancel)
            {
                if (!waitHair || instance.HairPending is not { } variant) return;
                double deadline = Time.realtimeSinceStartupAsDouble + HairWaitSeconds;
                bool timedOut = false;
                while (!_disposed && !cancel.IsCancellationRequested && instance.Root != null)
                {
                    PollHair();
                    // Ready: on it goes, unless the frame has already swapped its share of actors (then the next frame).
                    if (_hairPrepared.ContainsKey(variant) && ApplyInstanceMeshes(instance, wantSmooth, drapeCloth)) break;
                    // Forgotten on the way (another variant asked for, the instance reset): what it draws is no longer this wait's.
                    if (instance.HairPending != variant) return;
                    // Dropped from the queue while it waited, or its job came to nothing: ask again.
                    if (HairJobFor(variant) == null) AskHair(instance, variant);
                    if (Time.realtimeSinceStartupAsDouble > deadline) { timedOut = true; break; }
                    await Task.Yield();
                }
                if (timedOut) Debug.LogWarning($"ffx hair prep: {_name} {variant} not ready after {HairWaitSeconds:0} s; shown with plain meshes");
                if (_disposed || cancel.IsCancellationRequested || instance.Root == null) return;
                ApplyInstanceMeshes(instance, wantSmooth, drapeCloth);
            }

            /// <summary>
            /// Lane B246: prepares how a battle draws this model (its own cloth, no transfer) before a battle needs it,
            /// through a hidden instance that is never shown. One at a time. Nothing to do when it is prepared, or the
            /// model's hair is not rebuilt.
            /// </summary>
            internal void PrewarmHair()
            {
                if (_disposed || _prewarming || !HasHairProfile || LiveLook.ClassicOnly) return;
                var variant = new HairVariant(false, ModelDetailSettings.SmoothHandsEnabled, null, WantsHairSurface, GarmentsWanted());
                if (_hairPrepared.ContainsKey(variant)) return;
                _prewarming = true;
                _ = PrewarmHairAsync();
            }

            private async Task PrewarmHairAsync()
            {
                var holder = new GameObject("HairPrewarm " + _name);
                try
                {
                    var instance = await Instantiate(holder.transform, CancellationToken.None, drapeCloth: false, clothRetarget: null, waitHair: true, prewarm: true);
                    if (instance != null)
                    {
                        instance.DisposeCloth();
                        CoreUtils.Destroy(instance.Root);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"ffx hair prep: prewarming {_name} failed ({e.Message})");
                }
                finally
                {
                    if (holder) CoreUtils.Destroy(holder);
                    _prewarming = false;
                }
            }

            /// <summary>Main thread: what the job reads of the model, from the instance that asked (materials and bounds; no mesh arrays).</summary>
            private HairSource CaptureHairSource(Instance instance, HairVariant variant)
            {
                var parts = instance.Parts;
                float? modelMinY = null;
                // Review B230: the model-wide crown height (-Y is up) across all renderers, so a lower-body split renderer
                // without head vertices cannot mistake a non-head displaced part for head hair.
                if (variant.Retarget != null && variant.Retarget.DisplacementTargets.Count > 0)
                {
                    float minY = float.MaxValue;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        var m = parts[i].Mesh;
                        if (m != null && m.vertexCount > 0 && m.bounds.size.sqrMagnitude > 0f && m.bounds.min.y < minY) minY = m.bounds.min.y;
                    }
                    if (minY < float.MaxValue) modelMinY = minY;
                }
                var source = new HairSource.Part[parts.Count];
                for (int i = 0; i < parts.Count; i++) source[i] = CaptureHairPart(parts[i]);
                var cloth = new List<(int, int, bool)>();
                foreach (var item in instance.Cloth)
                {
                    if (item.Renderer == null) continue;
                    for (int i = 0; i < parts.Count; i++)
                        if (parts[i].Renderer == item.Renderer)
                        {
                            cloth.Add((i, item.Submesh, item.DisplacementGroup != null));
                            break;
                        }
                }
                var hair = new HairSource(variant, Looks.Hair.PartyHairProfile.ForModel(_name)!, ModelDetailSettings.ShouldSmoothModel(_kind, _name),
                    modelMinY, source, cloth.ToArray());
                // Lane B247: in the Remastered look a garment drawn by its skin hangs from its pins, not from the legs. The
                // hang is the worker's; what it needs of the scene is read here, as GetOrCreateGarment reads it.
                hair.Garments = CaptureGarments(variant, instance, parts);
                return hair;
            }

            /// <summary>
            /// Lane B247: whether a variant asked now hangs its garments from their pins (the Remastered look, not the
            /// old binding), for a model that can: one with a rig map naming its thighs. Main thread; read once an asset.
            /// </summary>
            private bool GarmentsWanted() =>
                !LiveLook.Classic && !Effects.GarmentSkin.Old && TryGetThighs(out _, out _);

            /// <summary>Main thread: per part, what the garment hang (lane B247 / B258) needs of the instance that asked:
            /// its cloth surface descriptors (no renderer reference) and how deep the model's leg bones are. Null where
            /// the part hangs as it came.</summary>
            private Looks.Hair.HairSource.Garment?[] CaptureGarments(HairVariant variant, Instance instance, List<Part> parts)
            {
                var garments = new Looks.Hair.HairSource.Garment?[parts.Count];
                if (!variant.Garments || !TryGetThighs(out int left, out int right)) return garments;
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i].ClothSubmeshes == null || parts[i].Renderer is not SkinnedMeshRenderer skin) continue;
                    var bindings = Effects.GarmentSkin.SurfaceBindingsOf(instance.Cloth, skin);
                    if (bindings.Length == 0) continue;
                    garments[i] = new Looks.Hair.HairSource.Garment(bindings,
                        Effects.GarmentSkin.LegDepth(skin.bones, left, right));
                }
                return garments;
            }

            private static HairSource.Part CaptureHairPart(Part part)
            {
                var source = part.Mesh;
                var renderer = part.Renderer;
                bool skinned = renderer is SkinnedMeshRenderer;
                byte[] kinds = Array.Empty<byte>(), sheetKinds = Array.Empty<byte>();
                bool[]? alphaCut = null;
                if (skinned && renderer != null)
                {
                    // What the renderer draws with now: cloth clones included, as the synchronous path reads them.
                    var shared = renderer.sharedMaterials;
                    int subCount = source != null ? source.subMeshCount : 0;
                    kinds = new byte[subCount];
                    sheetKinds = new byte[shared.Length];
                    alphaCut = new bool[subCount];
                    for (int s = 0; s < subCount && s < shared.Length; s++)
                    {
                        kinds[s] = HairSource.Kind(shared[s]);
                        alphaCut[s] = shared[s] != null && shared[s].HasProperty("_AlphaThreshold") && shared[s].GetFloat("_AlphaThreshold") > 0.05f;
                    }
                    for (int s = 0; s < shared.Length; s++) sheetKinds[s] = HairSource.Kind(shared[s]);
                }
                return new HairSource.Part(source!, skinned, source != null && source.isReadable, part.ClothSubmeshes, part.MeshIndex,
                    part.PrimitiveIndices, part.MaterialIndices, kinds, sheetKinds, alphaCut);
            }

            // ------------------------------------------------------------------ stepping

            /// <summary>
            /// One step of the running job. <paramref name="backgroundPass"/>: the pass for jobs nobody waits for. True
            /// when the model has no job (running or waiting).
            /// </summary>
            internal bool PollHair(bool backgroundPass = false)
            {
                if (_hairJob == null && _hairQueue.Count == 0) return _disposed;
                if (_disposed)
                {
                    DropHairJobs();
                    return true;
                }
                PruneHairWaiters();
                if (_hairJob == null && _hairQueue.Count == 0) return true;
                if (_hairJob is { Background: true } && !backgroundPass && !QueuedHairJob(background: false)) return false;
                if (Application.isPlaying && _hairFrame == Time.frameCount) return false;
                _hairFrame = Time.frameCount;

                // A job somebody waits for goes before one nobody does, even when that one has begun. Review B246: the
                // begun one is dropped, not put back half done (its part, writer, plan and meshes were its last
                // stage's, and a worker still running would land in the restart); the prewarm asks again.
                if (_hairJob != null && _hairJob.Background && QueuedHairJob(background: false))
                {
                    DropHairJob(_hairJob);
                    _hairJob = null;
                }
                if (_hairJob == null) StartHairJob();
                if (_hairJob != null) StepHairJob(_hairJob);
                if (_hairJob == null) StartHairJob();
                return _hairJob == null && _hairQueue.Count == 0;
            }

            private bool QueuedHairJob(bool background)
            {
                foreach (var job in _hairQueue) if (job.Background == background) return true;
                return false;
            }

            /// <summary>A waiting instance that is gone, or a job nobody waits for any more, is dropped.</summary>
            private void PruneHairWaiters()
            {
                // Review B246: dropped, not just forgotten: a begun job's meshes are destroyed and its worker stops.
                if (_hairJob != null && PruneHairJob(_hairJob))
                {
                    DropHairJob(_hairJob);
                    _hairJob = null;
                }
                for (int i = _hairQueue.Count - 1; i >= 0; i--)
                    if (PruneHairJob(_hairQueue[i])) DropHairJob(_hairQueue[i]);
            }

            private static bool PruneHairJob(HairJob? job)
            {
                if (job == null) return true;
                for (int i = job.Waiting.Count - 1; i >= 0; i--)
                    if (job.Waiting[i].Root == null) job.Waiting.RemoveAt(i);
                return !job.Background && job.Waiting.Count == 0;
            }

            /// <summary>Drops a job: its meshes go and a worker still running is told to stop.</summary>
            private void DropHairJob(HairJob job)
            {
                job.Cancelled = true;
                if (job.Writer != null && job.Writer.Mesh != null) CoreUtils.Destroy(job.Writer.Mesh);
                job.Writer = null;
                foreach (var mesh in job.Meshes) if (mesh != null) CoreUtils.Destroy(mesh);
                job.Meshes = Array.Empty<Mesh?>();
                _hairQueue.Remove(job);
            }

            private void DropHairJobs()
            {
                if (_hairJob != null) DropHairJob(_hairJob);
                foreach (var job in _hairQueue.ToArray()) DropHairJob(job);
                _hairJob = null;
                _hairQueue.Clear();
            }

            /// <summary>Takes the waiting job somebody waits for, if any, and begins it when its smoothed meshes are there.</summary>
            private void StartHairJob()
            {
                while (_hairQueue.Count > 0)
                {
                    int pick = 0;
                    while (pick < _hairQueue.Count && _hairQueue[pick].Background) pick++;
                    if (pick >= _hairQueue.Count) pick = 0;
                    var job = _hairQueue[pick];
                    var parts = job.Source.Parts;
                    bool ready = true;
                    for (int i = 0; i < parts.Length; i++)
                    {
                        var p = parts[i];
                        p.Base = p.Source;
                        if (job.Variant.Smooth && job.Source.Eligible && p.Skinned)
                        {
                            if (_smoothedMeshes.TryGetValue(p.Source, out var sm)) p.Base = sm;
                            else
                            {
                                ready = false;
                                // As the first apply would have: start the smoothing, so that a later poll finds it.
                                if (job.Waiting.Count > 0 && job.Waiting[0].Parts.Count == parts.Length
                                    && job.Waiting[0].Parts[i].Renderer is SkinnedMeshRenderer skin)
                                    _ = EnsureSmoothedAsync(p.Source, skin, p.ClothSubmeshes, CancellationToken.None);
                            }
                        }
                    }
                    if (!ready) return;
                    _hairQueue.RemoveAt(pick);
                    _hairJob = job;
                    HairJobsStarted++;
                    job.Stage = HairJob.Capture;
                    var variant = job.Variant;
                    bool displaced = variant.Drape && variant.Retarget != null && variant.Retarget.DisplacementTargets.Count > 0;
                    job.Data = new HairPartData[parts.Length];
                    job.Meshes = new Mesh?[parts.Length];
                    for (int i = 0; i < parts.Length; i++)
                    {
                        var p = parts[i];
                        // Lane B258: skip garment capture and solve for meshes already proven to have nothing to change.
                        // Review B258: the drape turns strips before the hang reads them, so it is part of the key.
                        bool draped = variant.Drape && p.ClothSubmeshes != null;
                        if (i < job.Source.Garments.Length && job.Source.Garments[i] != null
                            && _garmentNoChange.Contains((p.Base, draped, displaced)))
                            job.Source.Garments[i] = null;
                        job.Data[i] = new HairPartData(p.Base, wantGuides: p.Skinned,
                            wantUv2: displaced && p.MeshIndex >= 0 && p.PrimitiveIndices != null,
                            wantDrape: variant.Drape && p.ClothSubmeshes != null);
                    }
                    job.Source.Dress(job.Data);
                    return;
                }
            }

            private void StepHairJob(HairJob job)
            {
                bool background = job.Background;
                switch (job.Stage)
                {
                    case HairJob.Capture:
                        // What the drape, the displacement UVs and the weight solve read, one Unity call a step.
                        while (job.Part < job.Data.Length)
                        {
                            if (!HairPrepBudget.Step(background)) return;
                    var mark = StepAt();
                    var data = job.Data[job.Part];
                    bool more = data.ReadStep();
                    job.CaptureMs += HairPrepBudget.Spend(mark.At, background);
                    HairPrepCost.Add(HairPrepCost.Capture, mark.At);
                    job.Read(mark, data.StepName);
                            if (!more) job.Part++;
                        }
                        job.Part = 0;
                        StartHairWorker(job, solve: true);
                        break;

                    case HairJob.Shapes:
                        // What the sheet rebuild reads of the parts whose sheets may be rebuilt.
                        while (job.Part < job.Data.Length)
                        {
                            var data = job.Data[job.Part];
                            if (data.Shapes || !job.Source.MayRebuild(job.Part, job.Primary)) { job.Part++; continue; }
                            if (!HairPrepBudget.Step(background)) return;
                    var mark = StepAt();
                    data.ReadShapeStep();
                    job.ShapesMs += HairPrepBudget.Spend(mark.At, background);
                    HairPrepCost.Add(HairPrepCost.Capture, mark.At);
                    job.Read(mark, data.StepName);
                            if (data.Shapes) job.Part++;
                        }
                        job.Part = 0;
                        StartHairWorker(job, solve: false);
                        break;

                    case HairJob.Upload:
                        while (job.Part < job.Data.Length)
                        {
                            int i = job.Part;
                            if (job.Writer == null)
                            {
                                HairSource.Surface? surface = null;
                                foreach (var candidate in job.Surfaces) if (candidate.Part == i) { surface = candidate; break; }
                                if (surface != null) job.Writer = new HairMeshWriter(surface.Data);
                                else if (job.Plan[i].Changed)
                                    job.Writer = new HairMeshWriter(job.Source.Parts[i].Base, job.Plan[i].Name, job.Data[i], job.Plan[i]);
                                else { job.Part++; continue; }
                            }
                            if (!HairPrepBudget.Step(background)) return;
                    var mark = StepAt();
                    var writer = job.Writer;
                    bool more = writer.Step();
                    job.UploadMs += HairPrepBudget.Spend(mark.At, background);
                    HairPrepCost.Add(HairPrepCost.Upload, mark.At);
                    job.Write(mark, writer.StepName);
                            if (more) continue;
                            var mesh = job.Writer.Mesh;
                            job.Writer = null;
                            if (mesh != null) job.Meshes[i] = mesh;
                            job.Part++;
                        }
                        // Lane B258: release the staging arrays right after upload; Materials only needs MaterialMarks/Copies.
                        job.Data = Array.Empty<HairPartData>();
                        BeginHairMaterials(job);
                        break;

                    case HairJob.Materials:
                        // The materials the first apply would have made, one a step: hair-only ones stop casting as a
                        // whole, and a hair submesh's material that a non-hair submesh draws with too gets its copy.
                        while (job.Index < job.MaterialMarks.Length + job.MaterialCopies.Length)
                        {
                            if (!HairPrepBudget.Step(background)) return;
                    var mark = StepAt();
                    int index = job.Index++;
                    bool marking = index < job.MaterialMarks.Length;
                    if (marking) MarkHairMaterial(job.MaterialMarks[index]);
                    else HairCopy(job.MaterialCopies[index - job.MaterialMarks.Length]);
                    job.MaterialsMs += HairPrepBudget.Spend(mark.At, background);
                    HairPrepCost.Add(HairPrepCost.Materials, mark.At);
                    job.Write(mark, marking ? "material mark" : "material copy");
                        }
                        FinishHairJob(job);
                        break;

                    default:
                        return;   // a worker is running
                }
            }

            private void StartHairWorker(HairJob job, bool solve)
            {
                job.Stage = solve ? HairJob.Solving : HairJob.Building;
                _ = RunHairWorkerAsync(job, solve);
            }

            /// <summary>The worker's pass, then back on the main thread with its result (not kept when the job was dropped).</summary>
            private async Task RunHairWorkerAsync(HairJob job, bool solve)
            {
                var source = job.Source;
                var data = job.Data;
                var plan = job.Plan;
                int primary = job.Primary;
                try
                {
                    var result = await FrameWorkers.Run(() =>
                    {
                        Interlocked.Increment(ref HairWorkersBusy);
                        try
                        {
                        var clock = Stopwatch.StartNew();
                        HairWorkerHookForTest?.Invoke(job.Variant, solve);
                        if (solve)
                            return (Solved: source.Solve(data, () => job.Cancelled), Built: Array.Empty<HairSource.Surface>(), Ms: clock.Elapsed.TotalMilliseconds, Steps: HairPrepCost.TakeWorker());
                        var built = source.Build(data, plan, primary, () => { if (job.Cancelled) throw new OperationCanceledException(); });
                        return (Solved: plan, Built: built, Ms: clock.Elapsed.TotalMilliseconds, Steps: HairPrepCost.TakeWorker());
                        }
                        finally { Interlocked.Decrement(ref HairWorkersBusy); }
                    }, _assetCancel.Token);
                    if (_disposed || job.Cancelled || (_hairJob != job && !_hairQueue.Contains(job))) return;
                    HairPrepCost.AddWorker(result.Steps);
                    job.Plan = result.Solved;
                    job.Part = 0;
                    if (solve)
                    {
                        job.SolveMs = result.Ms;
                        job.Primary = job.Source.Primary(job.Plan);
                        job.Stage = job.Variant.Sheets && job.Primary >= 0 ? HairJob.Shapes : HairJob.Upload;
                    }
                    else
                    {
                        job.BuildMs = result.Ms;
                        job.Surfaces = result.Built;
                        job.Stage = HairJob.Upload;
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!job.Cancelled) DropHairJob(job);
                    if (_hairJob == job) _hairJob = null;
                }
                catch (Exception e)
                {
                    // Review B246: a dropped job's worker failing is not the variant failing (that would cache it plain).
                    if (!job.Cancelled) FailHairJob(job, e);
                }
            }

            /// <summary>Lane B227's rule, one material: one only hair draws with stops casting, on every material made from it.</summary>
            private void MarkHairMaterial(int material)
            {
                if (!_hairMaterials.Add(material) || Looks.ShadowSettings.CastsCard(true, true)) return;
                foreach (var kv in _materials)
                    if (kv.Key.Item1 == material) kv.Value.SetShaderPassEnabled("ShadowCaster", false);
            }

            /// <summary>
            /// The materials the first apply would have made (<see cref="ApplyHairCasting"/>): the hair-only ones to mark,
            /// and the ones a hair submesh shares with a non-hair submesh to copy.
            /// </summary>
            private void BeginHairMaterials(HairJob job)
            {
                int count = job.Source.Parts.Length;
                var specs = new (int[] Submeshes, int[] MaterialIndices)[count];
                var nonHair = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    var indices = job.Source.Parts[i].MaterialIndices;
                    var hair = job.Plan[i].HairSubmeshes;
                    specs[i] = (hair ?? Array.Empty<int>(), indices);
                    for (int j = 0; j < indices.Length; j++)
                        if (indices[j] >= 0 && (hair == null || Array.IndexOf(hair, j) < 0)) nonHair.Add(indices[j]);
                }
                var copies = new List<int>();
                for (int i = 0; i < count; i++)
                {
                    var p = job.Source.Parts[i];
                    var hair = job.Plan[i].HairSubmeshes;
                    if (hair == null) continue;
                    foreach (int slot in hair)
                    {
                        // A cloth clone (a displaced hair card's own material) keeps its shader and loses its caster in place.
                        if (slot < p.Kinds.Length && p.Kinds[slot] == Looks.Hair.PartyHairMeshPrep.MaterialCloth) continue;
                        int index = (uint)slot < (uint)p.MaterialIndices.Length ? p.MaterialIndices[slot] : -1;
                        if (index >= 0 && nonHair.Contains(index) && !copies.Contains(index)) copies.Add(index);
                    }
                }
                job.MaterialMarks = HairOnlyMaterialsOf(specs);
                job.MaterialCopies = copies.ToArray();
                job.Index = 0;
                job.Stage = HairJob.Materials;
            }

            private void FinishHairJob(HairJob job)
            {
                int count = job.Source.Parts.Length;
                bool displaced = job.Variant.Drape && job.Variant.Retarget != null && job.Variant.Retarget.DisplacementTargets.Count > 0;
                var bases = new Mesh?[count];
                var hairSubmeshes = new int[]?[count];
                for (int i = 0; i < count; i++)
                {
                    var baseMesh = job.Source.Parts[i].Base;
                    bases[i] = baseMesh;
                    hairSubmeshes[i] = i < job.Plan.Length ? job.Plan[i].HairSubmeshes : null;
                    // Lane B258: cache "nothing to change" per source mesh so later variants skip garment capture & pass.
                    // Review B258: keyed by what the hang read (drape and swapped UV2). Only when it read the base mesh
                    // itself (no strip turned, no UV2 swapped) does the base mesh stand for its own garment.
                    if (i < job.Source.Garments.Length && job.Source.Garments[i] != null
                        && i < job.Plan.Length && !job.Plan[i].Garment && baseMesh != null)
                    {
                        bool draped = job.Variant.Drape && job.Source.Parts[i].ClothSubmeshes != null;
                        _garmentNoChange.Add((baseMesh, draped, displaced));
                        if (job.Plan[i].Strips == 0 && job.Plan[i].Uv2 == null)
                        {
                            _garmentNoChange.Add((baseMesh, false, false));
                            _garmentMeshes[baseMesh] = baseMesh;
                        }
                    }
                }
                var primaryInfo = job.Primary >= 0 && job.Primary < job.Plan.Length ? job.Plan[job.Primary].Weights?.Info : null;
                var surfaces = job.Surfaces.Length == 0
                    ? Array.Empty<PreparedSurface>()
                    : new PreparedSurface[job.Surfaces.Length];
                for (int i = 0; i < job.Surfaces.Length; i++)
                    surfaces[i] = new PreparedSurface(job.Surfaces[i].Part, job.Surfaces[i].Slots, job.Surfaces[i].Acquired, job.Surfaces[i].Strands);
                var prepared = new HairPrepared(job.Variant, bases, job.Meshes, hairSubmeshes, primaryInfo, surfaces, job.Primary, ++_hairSerial);
                foreach (var mesh in job.Meshes) if (mesh != null) prepared.Owned.Add(mesh);
                prepared.CaptureMs = job.CaptureMs;
                prepared.UploadMs = job.UploadMs;
                prepared.SolveMs = job.SolveMs;
                prepared.BuildMs = job.BuildMs;
                _hairFailures.Remove(job.Variant);
                CacheHairPrepared(prepared);
                LastHairPrepared = prepared;
                if (_hairJob == job) _hairJob = null;
                if (BuildFlavor.IsDev)
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx hair prep: done {0} {1}: capture={2:F3} ms, shapes={3:F3} ms, upload={4:F3} ms, materials={5:F3} ms; worker solve={6:F1} ms, build={7:F1} ms; slowest read {8} {9:F2} ms, write {10} {11:F2} ms; allocated during reads {12:F2} MB, writes {13:F2} MB",
                _name, job.Variant, job.CaptureMs, job.ShapesMs, job.UploadMs, job.MaterialsMs, job.SolveMs, job.BuildMs,
                job.SlowRead, job.SlowReadMs, job.SlowWrite, job.SlowWriteMs, job.ReadBytes / 1048576.0, job.WriteBytes / 1048576.0));
            }

                /// <summary>The main thread's mark before a step: the time and the collections so far.</summary>
                private readonly struct StepMark
                {
                    internal readonly long At;
                    internal readonly int Gc;
                    internal readonly long Allocated;
                    internal readonly BoxHold.Reading Box;
                    internal readonly long QueuedNs;
                    internal readonly int Workers;

                    internal StepMark(long none)
                    {
                                        Gc = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
                        Allocated = HairPrepCost.Logging ? Allocation.AllocCounter.TotalBytes() : -1;
                        Box = HairPrepCost.Logging ? BoxHold.Take() : default;
                        QueuedNs = HairPrepCost.Logging ? HairPrepCost.RunQueueNs() : -1;
                        Workers = HairWorkersBusy;
                        At = HairPrepCost.Mark();
                    }
                }

                private static StepMark StepAt() => new StepMark(0);

                /// <summary>Review B246: hair workers running now, every model's (the slow-step lines name it).</summary>
                private static int HairWorkersBusy;

                private static long Bytes(StepMark mark) =>
                    mark.Allocated < 0 ? 0 : Math.Max(0, Allocation.AllocCounter.Since(mark.Allocated));

                private static bool Collected(StepMark mark) =>
                    GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2) != mark.Gc;


            /// <summary>
            /// Lane B257: a failed job logs the exception once and retries once on the next request; only after
            /// <see cref="HairMaxFailures"/> failures does it cache the variant plain for the session so nobody waits forever.
            /// </summary>
            private void FailHairJob(HairJob job, Exception e)
            {
                if (_disposed) return;
                int failures = _hairFailures.TryGetValue(job.Variant, out int n) ? n + 1 : 1;
                _hairFailures[job.Variant] = failures;
                if (failures == 1)
                    Debug.LogWarning($"ffx hair prep: {_name} {job.Variant} failed ({e.Message}); will retry once before keeping plain meshes");
                DropHairJob(job);
                if (_hairJob == job) _hairJob = null;
                if (failures < HairMaxFailures) return;
                int count = job.Source.Parts.Length;
                var bases = new Mesh?[count];
                for (int i = 0; i < count; i++) bases[i] = job.Source.Parts[i].Base;
                var plain = new HairPrepared(job.Variant, bases, new Mesh?[count], new int[]?[count], null, Array.Empty<PreparedSurface>(), -1, ++_hairSerial);
                CacheHairPrepared(plain);
                LastHairPrepared = plain;
            }

            private void CacheHairPrepared(HairPrepared prepared)
            {
                _hairPrepared[prepared.Variant] = prepared;
                while (_hairPrepared.Count > HairMaxVariants)
                {
                    // The oldest nobody draws goes; a variant every one of them is drawn stays until one is not.
                    HairPrepared? oldest = null;
                    foreach (var kept in _hairPrepared.Values)
                        if (kept.Uses == 0 && kept != prepared && (oldest == null || kept.Serial < oldest.Serial)) oldest = kept;
                    if (oldest == null) break;
                    _hairPrepared.Remove(oldest.Variant);
                    foreach (var mesh in oldest.Owned) CoreUtils.Destroy(mesh);
                }
            }

            private void DisposeHair()
            {
                DropHairJobs();
                _hairFailures.Clear();
                foreach (var prepared in _hairPrepared.Values)
                    foreach (var mesh in prepared.Owned) CoreUtils.Destroy(mesh);
                _hairPrepared.Clear();
            }
        }
    }
}
