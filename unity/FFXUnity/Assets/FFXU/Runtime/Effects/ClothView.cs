// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClothView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: GLTFast primitive mapping and URP world-space skin override.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Interop;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static FFXU.Runtime.Effects.EffectDrawView;

namespace FFXU.Runtime.Effects
{
    public sealed class ClothView : IDisposable
    {
        public static readonly bool Enabled = Environment.GetEnvironmentVariable("FFX_NO_CLOTH") == null;
        private static readonly bool DebugCloth = Environment.GetEnvironmentVariable("FFX_CLOTH_DEBUG") == "1";
        private const int Width = 512;
        private static readonly int AtlasId = Shader.PropertyToID("_ffx_cloth"), AlphaId = Shader.PropertyToID("_ffx_cloth_alpha"),
            DebugId = Shader.PropertyToID("_ffx_cloth_debug"), BaseId = Shader.PropertyToID("_ClothBase");
        private static Shader _shader;

        public readonly struct Segment
        {
            public readonly int Actor, Instance, Model, Piece, Count, PosAt, WeightAt;
            /// <summary>The mesh segment's own vertex count (the cloth object's is <see cref="Count"/>).</summary>
            public readonly int MeshVertices;
            internal Segment(int actor, int instance, int model, int piece, int count, int at, int meshVertices = 0)
            { Actor = actor; Instance = instance; Model = model; Piece = piece; Count = count; PosAt = at + 16 * count; WeightAt = at + 28 * count; MeshVertices = meshVertices; }
        }

        public sealed class Frame
        {
            public byte[] Bytes = new byte[65536];
            public uint Update;
            public bool Valid;
            public readonly List<Segment> Segments = new List<Segment>(64);
            public bool Index(int length)
            {
                Segments.Clear();
                Valid = length >= 16 && length <= Bytes.Length && Read(Bytes.AsSpan(0, length));
                if (!Valid) Segments.Clear();
                return Valid;
            }
            private bool Read(ReadOnlySpan<byte> b)
            {
                if (U32(b, 0) != 0x48544c43 || U16(b, 4) != 1) return false;
                Update = U32(b, 8);
                int at = 16;
                for (uint c = U32(b, 12); c > 0; --c)
                {
                    if (b.Length - at < 8) return false;
                    int actor = (short)U16(b, at), count = U16(b, at + 6);
                    at += 8;
                    for (int i = 0; i < count; i++)
                    {
                        if (b.Length - at < 80) return false;
                        uint n = U32(b, at + 12);
                        if (n * 32L > b.Length - at - 80) return false;
                        Segments.Add(new Segment(actor, U16(b, at), U16(b, at + 4), U16(b, at + 6), (int)n, at + 80, (int)U32(b, at + 8)));
                        at += 80 + 32 * (int)n;
                    }
                }
                return at == b.Length;
            }
            public Vector3 Position(Segment seg, int index) => Gd.Space.Point(MemoryMarshal.Read<Vector3>(Bytes.AsSpan(seg.PosAt + 12 * index, 12)));
            public float Weight(Segment seg, int index) => BitConverter.ToSingle(Bytes, seg.WeightAt + 4 * index);
            /// <summary>Lane B201: bulk-decodes a segment's Unity-space positions and weights once into scratch buffers.</summary>
            internal void DecodeSegment(Segment seg, ref Vector3[] positions, ref float[] weights)
            {
                int n = seg.Count;
                if (positions.Length < n) positions = new Vector3[Math.Max(n, positions.Length * 2)];
                if (weights.Length < n) weights = new float[Math.Max(n, weights.Length * 2)];
                if (n <= 0) return;
                if (BitConverter.IsLittleEndian)
                {
                    var rawPos = MemoryMarshal.Cast<byte, Vector3>(Bytes.AsSpan(seg.PosAt, 12 * n));
                    for (int i = 0; i < n; i++)
                    {
                        var g = rawPos[i];
                        positions[i] = new Vector3(-g.x, g.y, g.z);
                    }
                    MemoryMarshal.Cast<byte, float>(Bytes.AsSpan(seg.WeightAt, 4 * n)).CopyTo(weights);
                }
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        positions[i] = Position(seg, i);
                        weights[i] = Weight(seg, i);
                    }
                }
            }
            internal int Find(int slot, int instance, Surface s)
            {
                for (int i = 0; i < Segments.Count; i++)
                {
                    var x = Segments[i];
                    if (x.Actor == slot && (instance < 0 || x.Instance == instance) && x.Model == s.Model && x.Piece == s.Piece && x.Count == s.Count)
                        return i;
                }
                return -1;
            }
        }

        internal readonly struct Surface
        {
            public readonly int Model, Piece, First, Count, UV;
            public Surface(int model, int piece, int first, int count, int uv)
            { Model = model; Piece = piece; First = first; Count = count; UV = uv; }
        }

        internal static Surface[] ReadSurfaces(JToken mesh)
        {
            if (mesh?["primitives"] is not JArray primitives) return Array.Empty<Surface>();
            Surface[] surfaces = null;
            for (int i = 0; i < primitives.Count; i++)
                if (primitives[i]?["extras"]?["ffx_cloth"] is JArray c && c.Count >= 5 &&
                    (int)c[4] >= 2 && (int)c[4] < 8)
                {
                    surfaces ??= new Surface[primitives.Count];
                    surfaces[i] = new Surface((int)c[0], (int)c[1], (int)c[2], (int)c[3], (int)c[4]);
                }
            return surfaces ?? Array.Empty<Surface>();
        }

        internal sealed class Binding
        {
            public Renderer Renderer;
            public int Submesh, Instance, Base = int.MinValue, Mode;
            public Surface Surface;
            internal bool HairSurface; // Rebuilt card: individual new corners do not index the simulation atlas.
            public Material Material;
            /// <summary>Lane B158: non-null for swapped high-detail non-cloth hair driven by c00x cloth displacement.</summary>
            public Looks.ModelDetail.ClothRetargetMap.DisplacementGroup DisplacementGroup;
            /// <summary>Lane B194: the C# cloth that drives this surface while the game's cloth frame has none for it.</summary>
            internal ClothFallback.State Fallback;
            /// <summary>Lane B194: game updates left in the blend from the C# cloth back to the game's.</summary>
            internal int Handoff;
            /// <summary>
            /// Lane B242: the last game texels written for the surface: where in the atlas, of which game update, and whether
            /// they were blended from the C# cloth (then the next update reads the one before itself).
            /// </summary>
            internal int GameAt = int.MinValue;
            internal uint GameUpdate;
            internal bool Blended;
            // Lane B201: double-buffered evaluated high-detail texels for previous-update reuse (avoids re-evaluating
            // prev triangles on every update frame under Mono).
            internal bool CacheValid0, CacheValid1;
            internal uint CacheUpdate0, CacheUpdate1;
            internal int CacheActor0 = -1, CacheActor1 = -1;
            internal int CacheRoom0 = -1, CacheRoom1 = -1;
            internal int CacheWeighted0, CacheWeighted1;
            internal Vector4[] CacheTexels0, CacheTexels1;
            internal void InvalidateCache() { CacheValid0 = false; CacheValid1 = false; CacheWeighted0 = 0; CacheWeighted1 = 0; }
        }

        internal static void Bind(ClassicLibrary.Instance model, Renderer renderer, MeshExtras meta, Material[] materials, Surface[] surfaces, int[] primitives)
        {
            if (!Enabled || surfaces.Length == 0) return;
            if (!_shader) _shader = Resources.Load<Shader>("ClassicCloth");
            if (!_shader) return;
            for (int i = 0; i < primitives.Length; i++)
            {
                var s = surfaces[primitives[i]];
                if (s.Count <= 0) continue;
                var m = new Material(materials[i]);
                int queue = m.renderQueue;
                bool corePass = materials[i].GetShaderPassEnabled(ClassicMaterials.CardCorePassName);
                m.shader = _shader;
                m.renderQueue = queue;
                // lane B438: the core pass and its SSAO prepass pass together (the cut is copied with the material)
                m.SetShaderPassEnabled(ClassicMaterials.CardCorePassName, corePass);
                m.SetShaderPassEnabled(ClassicMaterials.CardCoreDepthNormalsPassName, corePass);
                m.SetFloat("_ClothUV", s.UV);
                materials[i] = m;
                model.Cloth.Add(new Binding { Renderer = renderer, Submesh = i, Instance = (int)(meta.Instance ?? -1), Surface = s, Material = m });
            }
            if (model.Cloth.Count != 0) renderer.sharedMaterials = materials;
        }

        /// <summary>
        /// Lane B158: binds <c>ClassicCloth</c> in displacement mode onto non-cloth submeshes of swapped high-detail
        /// models whose <c>c00x</c> counterpart simulates them as cloth (e.g. Wakka <c>c005 -> c105</c> hair).
        /// </summary>
        internal static void BindDisplacement(
            ClassicLibrary.Instance model,
            Renderer renderer,
            MeshExtras meta,
            Material[] materials,
            int meshIndex,
            int[] primitives,
            Looks.ModelDetail.ClothRetargetMap retarget)
        {
            if (!Enabled || retarget == null || retarget.DisplacementTargets.Count == 0) return;
            if (!_shader) _shader = Resources.Load<Shader>("ClassicCloth");
            if (!_shader) return;
            bool changed = false;
            for (int i = 0; i < primitives.Length; i++)
            {
                if (!retarget.TryGetDisplacementTarget(meshIndex, primitives[i], out var group))
                    continue;
                var m = new Material(materials[i]);
                int queue = m.renderQueue;
                bool corePass = materials[i].GetShaderPassEnabled(ClassicMaterials.CardCorePassName);
                m.shader = _shader;
                m.renderQueue = queue;
                // lane B438: the core pass and its SSAO prepass pass together (the cut is copied with the material)
                m.SetShaderPassEnabled(ClassicMaterials.CardCorePassName, corePass);
                m.SetShaderPassEnabled(ClassicMaterials.CardCoreDepthNormalsPassName, corePass);
                m.SetFloat("_ClothUV", 2f);
                materials[i] = m;
                model.Cloth.Add(new Binding
                {
                    Renderer = renderer,
                    Submesh = i,
                    Instance = (int)(meta.Instance ?? -1),
                    Surface = new Surface(0, 0, 0, group.TotalSlots, 2),
                    Material = m,
                    DisplacementGroup = group,
                });
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }

        private static MaterialPropertyBlock _resetBlock;

        internal static void Unbind(List<Binding> bindings)
        {
            foreach (var item in bindings) UnityEngine.Rendering.CoreUtils.Destroy(item.Material);
            bindings.Clear();
        }

        private struct ClusterFilterState
        {
            public Vector3 FilteredLocal;
            public Vector3 CurWorld;
            public Vector3 PrevWorld;
            public Vector3 LastBonePos;
            public uint LastUpdate;
            public bool Initialized;
            /// <summary>Review B185: the model instance the state was filtered for (a re-rented slot snaps).</summary>
            public object Owner;
        }

        /// <summary>
        /// Lane B188: clears active cloth atlas offsets on <paramref name="model"/> when an instance is pooled or
        /// parked, preserving other per-submesh MaterialPropertyBlock overrides (such as <see cref="HiddenParts"/>'s
        /// <c>_AlphaThreshold</c>). Prevents a re-rented model from reading stale or another actor's <c>_ffx_cloth</c>
        /// texels before the next <see cref="Tick"/>.
        /// </summary>
        internal static void ResetBindings(ClassicLibrary.Instance model)
        {
            if (model == null || model.Cloth.Count == 0) return;
            var block = _resetBlock ??= new MaterialPropertyBlock();
            foreach (var item in model.Cloth)
            {
                item.Base = int.MinValue;
                item.Mode = 0;
                item.Handoff = 0;
                ClothFallbackJob.Release(item.Fallback); // lane B243: its state in the job's memory goes with it
                item.Fallback = null; // lane B194: a re-rented instance starts its C# cloth afresh
                item.GameAt = int.MinValue; item.GameUpdate = 0; item.Blended = false; // lane B242: not the game's texels of any update
                item.InvalidateCache();
                if (item.Renderer == null) continue;
                item.Renderer.GetPropertyBlock(block, item.Submesh);
                block.SetVector(BaseId, Vector4.zero);
                item.Renderer.SetPropertyBlock(block, item.Submesh);
            }
        }

        /// <summary>
        /// Lane B188: true when <see cref="Tick"/> must rebuild the cloth atlas even on a between-update or paused
        /// frame (any change in pending/posed counts, live actor attachments/pool swaps, look revision, or model detail).
        /// </summary>
        internal static bool NeedsRebuild(
            int prevPending, int curPending,
            int prevModels, int curModels,
            int prevActorRev, int curActorRev,
            int prevLookRev, int curLookRev,
            int prevDetailRev, int curDetailRev,
            bool prevOwnCamera = false, bool curOwnCamera = false) =>
            prevPending != curPending
            || prevModels != curModels
            || prevActorRev != curActorRev
            || prevLookRev != curLookRev
            || prevDetailRev != curDetailRev
            || prevOwnCamera != curOwnCamera;

        private readonly Frame[] _frames = { new Frame(), new Frame() };
        private readonly MaterialPropertyBlock _block = new();
        private readonly HashSet<(string model, int instance, int piece, int ps2, int count)> _unmatched = new();
        private readonly Dictionary<Looks.ModelDetail.ClothRetargetMap.DisplacementGroup, int> _dispOffsets = new();
        private readonly Dictionary<(int Slot, int Bone, int Cluster), ClusterFilterState> _clusterFilters = new();
        private Texture2D _texture;
        private Vector4[] _texels = new Vector4[Width * 8];
        private Vector3[] _segPosCur = new Vector3[256], _segPosPrev = new Vector3[256];
        private float[] _segWtCur = new float[256], _segWtPrev = new float[256];
        private int _roomGeneration;
        private int _lastNext;
        private bool[] _matched = new bool[64];
        private long _decoded = -1;
        private string _level;
        private bool _retry;
        // lane B242: the built list (its places in the atlas, and of each actor what the list took), kept over plain updates
        private readonly List<Entry> _entries = new();
        private readonly List<ActorKey> _keys = new();
        private int[] _indices = new int[64];
        private readonly Dictionary<int, string> _scanned = new();
        private bool _builtOwnCamera;
        private int _shownCharacters, _shownUnmatched;
        private uint _lastTidus = uint.MaxValue;
        // lane B194: the surfaces the C# cloth drives this update, and where their slots are in the atlas
        private readonly List<FallbackSlot> _fallback = new();
        private readonly List<int> _batchAt = new();
        private readonly List<ClothFallbackJob.Result> _batchResults = new();
        /// <summary>A surface the C# cloth drives this update: where its slots are, and (for the checks) the game's own.</summary>
        private struct FallbackSlot
        {
            public Binding Item;
            public int At;
            // the game's cloth for the same surface while a check forces the C# cloth (-1: none)
            public Frame Cur, Prev;
            public int Ci, Pi;
            public Looks.ModelDetail.ClothRetargetMap.SurfaceTransfer Xfer;
            public string Model;
            // lane B218: the actor's slot; the off-screen test reads its root as drawn in the frame it steps
            // (OffScreenNow), never a root saved at the update that built this list
            public ushort Slot;
            // came back on screen this update (restarts from this frame's skin, gated by the self-test)
            public bool Reentry;
        }
        /// <summary>
        /// Lane B194, for the checks (<c>--selftest-hd-sleeves</c>): while the C# cloth is forced onto a surface the game
        /// also simulates, how far each free slot is from the game's cloth (<see cref="DeviationAfter"/>) and how far its
        /// skinned bind pose is (<see cref="DeviationBefore"/>, what a camera-culled surface drew), in bind units.
        /// </summary>
        internal static bool MeasureFallback = GameSettings.Flag("selftest-hd-sleeves");
        internal readonly List<float> DeviationAfter = new(), DeviationBefore = new();
        /// <summary>Per character model, the sums behind <see cref="DeviationAfter"/>/<see cref="DeviationBefore"/> (checks only).</summary>
        internal readonly Dictionary<string, (double After, double Before, int Count)> DeviationByModel = new();
        /// <summary>Per surface (model, ps2 model, ps2 piece, slot count), accuracy sums (checks only).</summary>
        internal readonly Dictionary<(string Model, int Ps2Model, int Ps2Piece, int Count), (double After, double Before, float MaxAfter, float MaxBefore, int Count)> DeviationBySurface = new();
        /// <summary>Lane B208: main-thread StepFallbacks ms on cut/start frames and re-entry frames (checks only).</summary>
        internal readonly List<double> FallbackCutMs = new(), FallbackReentryMs = new();
        /// <summary>Lane B208: when set by a self-test, the next StepFallbacks forces a cut frame on all active surfaces.</summary>
        internal bool ForceFallbackCutOnce;
        private uint _update;
        private int _handoffs;
        private double _clockLast;
        private bool _clockSet;
        private long _clockDecoded = -1;
        private string _clockLevel;
        /// <summary>Lane B194: the C# cloth (<see cref="ClothFallback"/>) this frame, for the self-tests.</summary>
        public (int Surfaces, int Slots, float MaxStretch, float MaxSpeed, int Snaps, int Handoffs) FallbackShown { get; private set; }
        /// <summary>Lane B240: the C# cloth's own parts of the frame it last stepped in, in ms, for the camera self-test's
        /// window line: the surfaces posed on the main thread, the job, the texels written. <see cref="FallbackFrame"/> is
        /// the frame <see cref="StepFallbacks"/> last ran in.</summary>
        internal static double FallbackPoseMs, FallbackJobMs, FallbackWriteMs;
        /// <summary>Lane B241: the job's own parts in the frame of <see cref="FallbackFrame"/> (ClothFallbackJob.PackMs, StepMs,
        /// BackMs): the surfaces packed in, the Burst step, the state copied back.</summary>
        internal static double FallbackPackMs, FallbackStepMs, FallbackBackMs;
        /// <summary>Lane B241: of the step's time in flight (<see cref="FallbackStepMs"/>), what the main thread stood still for (ClothFallbackJob.WaitMs).</summary>
        internal static double FallbackWaitMs;
        /// <summary>
        /// Lane B241: in the frame of <see cref="FallbackFrame"/>: the surfaces far from the drawing camera, small on its
        /// screen (off screen), that step at half rate or were held between two such steps (<see cref="FallbackFarHeld"/>).
        /// </summary>
        internal static int FallbackFar, FallbackFarHeld;
        /// <summary>Lane B241: true once <see cref="StepFallbacks"/> scheduled this frame's step, until <see cref="CompleteStep"/> completed it.</summary>
        internal bool StepPending { get; private set; }
        private float _stepDt;
        private bool _stepCut;
        private float _stepAlpha;
        private int _stepFrame, _stepSkipped, _stepReentries, _stepFar;
        private double _stepBeginMs, _scheduleMs;
        private int _uploadNext, _uploadPrev;
        /// <summary>Lane B241 (checks): the job was scheduled over the workers in the frame of <see cref="FallbackFrame"/>
        /// (false: the step ran on the main thread, <c>--cloth-job=run</c>).</summary>
        internal static bool FallbackStepScheduled;
        /// <summary>Lane B241: surfaces in the frame of <see cref="FallbackFrame"/> whose step began again (a cut, a first frame, a warp, a snap), for the checks.</summary>
        internal static int FallbackStarts;
        internal static int FallbackFrame;
        /// <summary>Lane B240: the last tick's atlas upload, in ms (0 when the tick uploaded nothing).</summary>
        internal static double UploadMs;
        /// <summary>Lane B194: fallback surfaces skipped last update because they were off screen.</summary>
        public int FallbackOffScreen { get; private set; }
        /// <summary>Lane B194: highest edge stretch and slot speed (bind units/s) the C# cloth reached since the last reset.</summary>
        public float FallbackPeakStretch, FallbackPeakSpeed;
        /// <summary>
        /// Lane B194: fastest slot against its anchor pin's skin (bind units/s) since the last reset: a wild slot. Unlike
        /// <see cref="FallbackPeakSpeed"/> it leaves out the body's own motion (a run in a scene event reads ~550 units/s).
        /// </summary>
        public float FallbackPeakSlip;
        /// <summary>Edge-steps measured and how many were stretched (self-test diagnostics, reset by the test).</summary>
        public long FallbackEdges, FallbackStretched;
        public int Updates { get; private set; }
        public int Late { get; private set; }
        public int MovingUpdates { get; private set; }
        public int TidusMovingUpdates { get; private set; }
        /// <summary>
        /// Lane B71: whether a fresh update measures how far each cloth point moved in its character's space (two
        /// inverse matrices a character and two transforms a point; about 1.4 ms an update at kami01 under Mono). Only
        /// the effects self-test reads it (<see cref="MovingUpdates"/>, <see cref="TidusMovingUpdates"/>, Shown's
        /// Moving and MostMoved); without it those stay 0.
        /// </summary>
        internal static bool MeasureMotion { get; set; } =
            GameSettings.Flag("selftest-effects") || GameSettings.Flag("selftest-effects-battle");
        public (int Characters, int Segments, int Vertices, int Weighted, int Moving, float MostMoved, int Unmatched) Shown { get; private set; }

        private Frame Ensure(FfxGame game, uint update, uint keep)
        {
            foreach (var f in _frames) if (f.Valid && f.Update == update) return f;
            var dst = _frames[0].Valid && _frames[0].Update == keep ? _frames[1] : _frames[0];
            return dst.Index(game.ClothInto(update, ref dst.Bytes)) && dst.Update == update ? dst : null;
        }

        /// <summary>
        /// Lane B242: the cloth list's own parts of the frame it last worked in (<see cref="ListFrame"/>), in ms, whether it was
        /// built again or a plain update refilled it: the native read (<see cref="ListReadMs"/>: <c>ClothInto</c> and the frame's
        /// index), the swapped high-detail actors (<see cref="ListSwapMs"/>), the matching (<see cref="ListMatchMs"/>: a segment
        /// found for each surface and its fallback decision; on a plain update the check that the game's frame still fits the
        /// list), the game's segments decoded into the atlas texels (<see cref="ListDecodeMs"/>), the game's texels kept for a
        /// later cull and the hand-off into them (<see cref="ListGameMs"/>), the property-block writes (<see cref="ListBlockMs"/>)
        /// and the scan for unmatched segments (<see cref="ListUnmatchedMs"/>). <see cref="ListMs"/> is the whole pass. Stamped
        /// only while <see cref="MeasureList"/> is set (the self-tests); off, a mark is one branch.
        /// </summary>
        internal static bool MeasureList;
        /// <summary>Lane B242: the frame the cloth list last worked in (-1: none).</summary>
        internal static int ListFrame = -1;
        internal static double ListMs, ListReadMs, ListSwapMs, ListMatchMs, ListDecodeMs, ListGameMs, ListBlockMs, ListUnmatchedMs;
        private static long Mark() => MeasureList ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        private static void Mark(ref double total, long from)
        {
            if (MeasureList) total += MsSince(from);
        }
        /// <summary>
        /// Lane B242 (the checks): the frames so far in which the list was built again (<see cref="ListRebuilds"/>: the first
        /// update and every change) and in which a plain update kept it (<see cref="ListRefreshes"/>), and the property blocks
        /// the list wrote (<see cref="BlockWrites"/>): a plain update writes none.
        /// </summary>
        internal static int ListRebuilds, ListRefreshes, BlockWrites;
        /// <summary>
        /// Lane B242 (review, the checks): the lists built again on new game updates, by what asked for it (<see cref="ListRebuildWhy"/>:
        /// one count for each <see cref="RebuildReason"/>). A build on a frame without an update (the effects runtime's rebuild, the
        /// first frames of a room) is not counted. <see cref="RebuildsSince"/> prints them.
        /// </summary>
        internal enum RebuildReason : byte
        {
            /// <summary>The effects runtime asked (a model came, a pool swap, the look, the C# cloth switched, the camera), or <see cref="GameStateView.OwnCamera"/> changed.</summary>
            Asked,
            /// <summary>The update before's game frame was late (<see cref="_retry"/>).</summary>
            Retry,
            /// <summary>The view cut.</summary>
            Cut,
            /// <summary>Another room.</summary>
            Room,
            /// <summary><c>--cloth-list=rebuild</c>.</summary>
            Rule,
            /// <summary>A character came or went.</summary>
            Actors,
            /// <summary>A character is not as when the list was built (<see cref="ActorKey"/>).</summary>
            Keys,
            /// <summary>The game's cloth frame is late.</summary>
            Late,
            /// <summary>A surface the game's cloth drives lost its segment, or it came in another size.</summary>
            Game,
            /// <summary>A swapped surface's low-poly segment went, or came in another size.</summary>
            Transfer,
            /// <summary>A displacement group lost the game's segments, or the actor its bone.</summary>
            Group,
            /// <summary>The C# cloth surfaces are not in the list's order.</summary>
            Order,
            /// <summary>The game draws a character again: a surface the list draws from the C# cloth has a segment.</summary>
            Taken,
            /// <summary>A C# cloth surface's renderer went.</summary>
            Renderer,
            /// <summary>A C# cloth surface's state went, broke, or its mesh changed.</summary>
            State,
            /// <summary>The game has a segment for a surface the list draws skinned.</summary>
            Skinned,
            Count,
        }
        internal static readonly int[] ListRebuildWhy = new int[(int)RebuildReason.Count];
        private static void CountRebuild(RebuildReason why) => ListRebuildWhy[(int)why]++;
        /// <summary>
        /// Lane B242 (review, the checks): the lists built again on new updates since <paramref name="since"/>, a copy of
        /// <see cref="ListRebuildWhy"/> taken then, by reason; only those that did (allocates).
        /// </summary>
        internal static string RebuildsSince(int[] since)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < (int)RebuildReason.Count; i++)
            {
                int n = ListRebuildWhy[i] - (i < since.Length ? since[i] : 0);
                if (n <= 0) continue;
                if (sb.Length != 0) sb.Append(", ");
                sb.Append(((RebuildReason)i).ToString().ToLowerInvariant()).Append(' ').Append(n);
            }
            return sb.Length != 0 ? sb.ToString() : "none";
        }
        // lane B242 (review): a plain update's attempt to keep the list that was refused: its time is the frame's (the build's stamps)
        private long _attempt;
        private double _attemptMs, _attemptReadMs;
        private bool Refused(RebuildReason why)
        {
            CountRebuild(why);
            if (MeasureList) { _attemptMs = MsSince(_attempt); _attemptReadMs = ListReadMs; }
            return false;
        }
        /// <summary>Lane B242: <c>--cloth-list=rebuild</c> builds the list again on every game update, as before the lane (the tests set it).</summary>
        internal static bool RebuildEveryUpdate = GameSettings.Arg("cloth-list") == "rebuild";
        /// <summary>Lane B242 (tests): the game's cloth frame of an update, in place of <see cref="Ensure"/>'s read (null: late).</summary>
        internal static Func<uint, uint, Frame> FetchForTest;
        /// <summary>Lane B242 (tests): an atlas texel of the last tick (<paramref name="cur"/> 0: the update before's, 1: this update's).</summary>
        internal Vector4 TexelForTest(int slot, int cur) => _texels[2 * slot + cur];
        /// <summary>Lane B242 (tests): the game's cloth a C# cloth surface is measured against (<see cref="Measure"/>; Cur null: none is).</summary>
        internal (Frame Cur, int Ci, Frame Prev, int Pi) ReferenceForTest(int slot)
        {
            var e = _fallback[slot];
            return (e.Cur, e.Ci, e.Prev, e.Pi);
        }

        private Frame Fetch(FfxGame game, uint update, uint keep)
        {
            var fetch = FetchForTest;
            return fetch != null ? fetch(update, keep) : Ensure(game, update, keep);
        }

        /// <summary>
        /// Lane B242: what the cloth list asks the world about the actors. StateView3D in play (<see cref="WorldLens"/>); the
        /// tests give a stand-in.
        /// </summary>
        internal interface IActorWorld
        {
            string MapLevel { get; }
            ClassicLibrary.Instance ActorModel(ushort slot);
            /// <summary>A replacement model (StandInHumanoid, a content pack): it drives its own cloth chains.</summary>
            bool IsReplaced(ushort slot);
            /// <summary>A body posed away from the game's place (a ragdoll, a reserve member staged for its portrait).</summary>
            bool OwnsRoot(ushort slot);
            bool IsModelSwapped(ushort slot);
            string VisualModelName(ushort slot);
        }

        private sealed class WorldLens : IActorWorld
        {
            private StateView3D _world;
            private static readonly WorldLens Instance = new();
            internal static WorldLens Of(StateView3D world) { Instance._world = world; return Instance; }
            public string MapLevel => _world.MapLevel;
            public ClassicLibrary.Instance ActorModel(ushort slot) => _world.ActorModel(slot);
            public bool IsReplaced(ushort slot) => _world.RigView(slot) is { IsReplacement: true };
            public bool OwnsRoot(ushort slot) => _world.OverrideOf(slot) is { OwnsRoot: true };
            public bool IsModelSwapped(ushort slot) => _world.IsModelSwapped(slot);
            public string VisualModelName(ushort slot) => _world.VisualModelName(slot);
        }

        /// <summary>
        /// Lane B242: what the list takes from the world and the game about one actor (<see cref="Read"/>). A new game update
        /// keeps the list only while every actor has the key it had when the list was built.
        /// </summary>
        internal readonly struct ActorKey : IEquatable<ActorKey>
        {
            private readonly ushort _slot;
            private readonly string _model, _visual;
            private readonly ClassicLibrary.Instance _instance;
            private readonly bool _shown, _drawn, _replaced, _away, _swapped, _forced;

            private ActorKey(ushort slot, string model, string visual, ClassicLibrary.Instance instance, bool shown, bool drawn, bool replaced, bool away, bool swapped, bool forced)
            {
                _slot = slot; _model = model; _visual = visual; _instance = instance;
                _shown = shown; _drawn = drawn; _replaced = replaced; _away = away; _swapped = swapped; _forced = forced;
            }

            /// <summary>
            /// The key of one actor of the view: the three places the list can put it (disabled, not matched, swapped), taken
            /// in the order <see cref="BuildList"/> takes them, and what only a matched actor's decisions read (drawn by the
            /// game's camera, forced onto the C# cloth, and for a swapped model the name of the model it shows).
            /// </summary>
            internal static ActorKey Read(in GameStateView.ActorFrame f, ClassicLibrary.Instance model, IActorWorld world)
            {
                var a = f.Actor;
                bool replaced = model != null && world.IsReplaced(a.Slot);
                bool away = !replaced && model != null && model.Cloth.Count != 0 && (world.OwnsRoot(a.Slot) || !f.Shown);
                bool matched = !replaced && !away && model != null && f.Shown;
                bool swapped = matched && world.IsModelSwapped(a.Slot);
                bool drawn = matched && a.Drawn;
                bool forced = matched && ClothFallback.Forced.Count != 0 && ClothFallback.Forced.Contains(a.Model);
                return new ActorKey(a.Slot, a.Model, swapped ? world.VisualModelName(a.Slot) : null, model, f.Shown, drawn, replaced, away, swapped, forced);
            }

            /// <summary>Lane B242 (tests): the key of an actor the list matches (its cloth surfaces are bound).</summary>
            internal static ActorKey ForTest(ushort slot, string model, ClassicLibrary.Instance instance, bool shown, bool drawn, bool swapped = false, bool forced = false) =>
                new ActorKey(slot, model, null, instance, shown, drawn, false, false, swapped, forced);

            internal bool Replaced => _replaced;
            internal bool Away => _away;
            internal bool Swapped => _swapped;
            internal bool Forced => _forced;
            internal string Visual => _visual ?? string.Empty;

            public bool Equals(ActorKey o) =>
                _slot == o._slot && _shown == o._shown && _drawn == o._drawn && _replaced == o._replaced && _away == o._away
                && _swapped == o._swapped && _forced == o._forced && _model == o._model && _visual == o._visual
                && ReferenceEquals(_instance, o._instance);
            public override bool Equals(object o) => o is ActorKey k && Equals(k);
            public override int GetHashCode() => _slot;
        }

        /// <summary>Lane B242: where the texels of one place in a built cloth list (<see cref="Entry"/>) come from.</summary>
        private enum Source : byte
        {
            /// <summary>The game's cloth of a classic surface: its segment in the game's frame.</summary>
            Game,
            /// <summary>Known game segment whose renderer now follows the shared hair guides, not the atlas.</summary>
            Hair,
            /// <summary>A swapped high-detail surface through its transfer from the low-poly actor's cloth (lane B158).</summary>
            Transfer,
            /// <summary>A swapped model's hair clusters from the low-poly cloth around one bone (lane B158).</summary>
            Group,
            /// <summary>The C# cloth drives the surface (lane B194).</summary>
            Fallback,
            /// <summary>The surface draws skinned: no segment in the game's frame, and the C# cloth does not drive it.</summary>
            Off,
        }

        /// <summary>
        /// Lane B242: one place of a built cloth list: <see cref="At"/>..<see cref="At"/> + <see cref="Count"/> slots of the atlas
        /// and what fills them (<see cref="Source"/>). A plain update walks the entries in order and refills them.
        /// </summary>
        private struct Entry
        {
            public Binding Item;
            public Source Source;
            /// <summary>The actor's place in the view's actor list when the list was built.</summary>
            public int Actor;
            public int At, Count;
            public ClassicLibrary.Instance Model;
            /// <summary>What <see cref="SetBase"/> gave the surface: set again only when something reset it.</summary>
            public int Base, Mode;
            public Looks.ModelDetail.ClothRetargetMap.SurfaceTransfer Xfer;
            public Looks.ModelDetail.ClothRetargetMap.DisplacementGroup Group;
            /// <summary>Transfer: the segment's vertex count when the list was built.</summary>
            public int Vertices;
            /// <summary>Fallback or Off: the game's frame must still have no segment for the surface, else the list is built again.</summary>
            public bool Check;
            /// <summary>Fallback: the surface is forced onto the C# cloth while the game simulates it too (the checks).</summary>
            public bool Forced;
        }

        internal bool Tick(FfxGame game, GameStateView view, StateView3D world, bool rebuild)
        {
            UploadMs = 0;
            // lane B241: a step left in flight (the frame that scheduled it ended before its completion) is completed first
            if (StepPending) CompleteStep();
            if (!Enabled) return false;
            var now = view.Current;
            if (now == null || world.MapLevel != now.World.Level) return false;
            Shader.SetGlobalFloat(AlphaId, view.Cut ? 1 : view.Alpha);
            float clothDt = FallbackClock(view, now, world.MapLevel, out bool clothCut);
            return TickList(game, view, WorldLens.Of(world), rebuild, clothDt, clothCut);
        }

        /// <summary>
        /// Lane B242 (tests): the list's frame with the world and the cloth clock's step given directly; the game's frames
        /// come from <see cref="FetchForTest"/>.
        /// </summary>
        internal bool TickListForTest(GameStateView view, IActorWorld world, bool rebuild, float clothDt = 1f / 60f)
        {
            UploadMs = 0;
            return TickList(null, view, world, rebuild, clothDt, false);
        }

        private bool TickList(FfxGame game, GameStateView view, IActorWorld world, bool rebuild, float clothDt, bool clothCut)
        {
            var now = view.Current;
            if (now == null) return false;
            bool fresh = view.Decoded != _decoded;
            // lane B218: the C# cloth switched on or off since the list was built (the cost passes) rebuilds it too; a held
            // game (Free) brings no new update, and the list built while it was off would stay empty
            // lane B242: so does FFXU's own camera switching: it decides which undrawn characters run the C# cloth
            if (ClothFallback.Enabled != _builtWithFallback || GameStateView.OwnCamera != _builtOwnCamera) rebuild = true;
            if (!fresh && !rebuild && !_retry)
            {
                // lane B194: the C# cloth steps every drawn frame (the game's cloth only on updates, interpolated)
                if (_fallback.Count != 0)
                {
                    StepFallbacks(view, clothDt, clothCut, view.Cut ? 1f : view.Alpha);
                    UploadAfterStep(_lastNext, _lastNext);
                }
                return true;
            }
            // lane B242: a plain new update keeps the list (same room, no cut, the actors as they were, the game's new frame
            // fitting the list) and only refills the game's texels; anything else builds the list again
            if (fresh && !rebuild)
            {
                if (_retry) CountRebuild(RebuildReason.Retry);
                else if (RebuildEveryUpdate) CountRebuild(RebuildReason.Rule);
                else if (view.Cut) CountRebuild(RebuildReason.Cut);
                else if (_level != world.MapLevel) CountRebuild(RebuildReason.Room);
                else if (RefreshList(game, view, world, clothDt, clothCut)) return true;
            }
            else if (fresh) CountRebuild(RebuildReason.Asked);
            BuildList(game, view, world, fresh, clothDt, clothCut);
            return true;
        }

        /// <summary>
        /// Lane B242: a plain new update on the list built before it. The list is kept (every surface's place in the atlas, its
        /// base and the C# cloth driving it) while the actors are the ones it was built for (<see cref="ActorKey"/>) and the
        /// game's new frame still fits it: each surface the game's cloth drives finds its segment, of the same size, and none
        /// the list draws skinned or from the C# cloth finds one (the game draws the character again: building again hands the
        /// surface over). Then only the game's texels are read again, and the game's unmatched segments are counted again. False:
        /// only frames were read (the list is built again; <see cref="Refused"/> counts why).
        /// </summary>
        private bool RefreshList(FfxGame game, GameStateView view, IActorWorld world, float clothDt, bool clothCut)
        {
            var now = view.Current;
            var actors = view.Actors();
            ListReadMs = ListSwapMs = ListMatchMs = ListDecodeMs = ListGameMs = ListBlockMs = ListUnmatchedMs = 0;
            long list = _attempt = Mark();
            if (actors.Count != _keys.Count) return Refused(RebuildReason.Actors);
            for (int i = 0; i < actors.Count; i++)
                if (!_keys[i].Equals(ActorKey.Read(actors[i], world.ActorModel(actors[i].Actor.Slot), world))) return Refused(RebuildReason.Keys);
            uint priorUpdate = view.Previous?.Update ?? now.Update;
            long read = Mark();
            var cur = Fetch(game, now.Update, priorUpdate);
            var prev = priorUpdate != now.Update ? Fetch(game, priorUpdate, now.Update) : null;
            Mark(ref ListReadMs, read);
            // the game's cloth frame is late: the list is built again, and tried again next frame
            if (cur == null) return Refused(RebuildReason.Late);
            long match = Mark();
            Grow(ref _indices, _entries.Count);
            var indices = _indices;
            int n = _entries.Count, fallback = 0;
            Renderer renderer = null;
            Mesh mesh = null;
            for (int i = 0; i < n; i++)
            {
                var e = _entries[i];
                var actor = actors[e.Actor].Actor;
                int ci = SegmentOf(cur, e, actor);
                indices[i] = ci;
                switch (e.Source)
                {
                    case Source.Game:
                        if (ci < 0 || cur.Segments[ci].Count != e.Count) return Refused(RebuildReason.Game);
                        break;
                    case Source.Transfer:
                        if (ci < 0 || cur.Segments[ci].Count != e.Vertices) return Refused(RebuildReason.Transfer);
                        break;
                    case Source.Group:
                        // the game's frame lost the group's segments, or the actor the bone they hang from
                        if (ci < 0 || !GroupHasBone(e.Group, actor)) return Refused(RebuildReason.Group);
                        break;
                    case Source.Fallback:
                        if (fallback >= _fallback.Count || !ReferenceEquals(_fallback[fallback].Item, e.Item)) return Refused(RebuildReason.Order);
                        fallback++;
                        // the game draws the character again, or the renderer or its mesh went
                        if (e.Check && ci >= 0) return Refused(RebuildReason.Taken);
                        if (e.Item.Renderer == null) return Refused(RebuildReason.Renderer);
                        if (!ReferenceEquals(renderer, e.Item.Renderer)) { renderer = e.Item.Renderer; mesh = ClothFallback.MeshOf(renderer); }
                        var st = e.Item.Fallback;
                        if (st == null || st.Broken || !ReferenceEquals(st.Source, mesh)) return Refused(RebuildReason.State);
                        break;
                    default:
                        // the game has a segment for a surface the list draws skinned (for a hair group that stayed off: and the actor has its bone)
                        if (e.Check && ci >= 0 && (e.Group == null || GroupHasBone(e.Group, actor))) return Refused(RebuildReason.Skinned);
                        break;
                }
            }
            Mark(ref ListMatchMs, match);
            // kept
            _decoded = view.Decoded;
            _update = now.Update;
            _handoffs = 0;
            Updates++;
            _last = cur; _lastPrev = prev; _lastLate = false;
            Grow(ref _matched, cur.Segments.Count);
            Array.Clear(_matched, 0, cur.Segments.Count);
            bool measure = MeasureMotion;
            int next = 0, segments = 0, vertices = 0, weighted = 0, moving = 0;
            float most = 0;
            bool tidus = false, interp = false;
            int k = -1;
            Api.Actor a = null, before = null;
            Matrix4x4 inverse = Matrix4x4.identity, beforeInverse = Matrix4x4.identity;
            fallback = 0;
            for (int i = 0; i < n; i++)
            {
                var e = _entries[i];
                if (e.Actor != k)
                {
                    k = e.Actor;
                    var f = actors[k];
                    a = f.Actor; before = f.Previous;
                    interp = before != null && prev != null && view.Interpolates(before, a);
                    if (measure)
                    {
                        inverse = GameStateView.FieldTransform(a.World).Matrix.inverse;
                        beforeInverse = before != null && interp ? GameStateView.FieldTransform(before.World).Matrix.inverse : inverse;
                    }
                }
                switch (e.Source)
                {
                    case Source.Hair:
                        if (indices[i] >= 0) _matched[indices[i]] = true;
                        break;
                    case Source.Game:
                    {
                        int pi = interp ? prev.Find(a.Slot, e.Item.Instance, e.Item.Surface) : -1;
                        long decode = Mark();
                        weighted += WriteGame(e.Item, cur, prev, indices[i], pi, e.At, measure, a.Model, inverse, beforeInverse, ref moving, ref most, ref tidus);
                        Mark(ref ListDecodeMs, decode);
                        long drew = Mark();
                        AfterGame(e.Item, e.At, e.Count);
                        Mark(ref ListGameMs, drew);
                        segments++; vertices += e.Count;
                        break;
                    }
                    // a swapped actor's surfaces (as a build stamps the whole actor): their texels are written again too
                    case Source.Transfer:
                    {
                        long swap = Mark();
                        weighted += WriteTransfer(e.Item, a.Slot, cur, prev, indices[i], interp, e.Xfer, e.At);
                        AfterGame(e.Item, e.At, e.Count);
                        Mark(ref ListSwapMs, swap);
                        segments++; vertices += e.Count;
                        break;
                    }
                    case Source.Group:
                    {
                        long swap = Mark();
                        int at = e.At;
                        UploadDisplacementGroup(a, e.Model, interp, cur, prev, e.Group, ref at, ref segments, ref vertices, ref weighted);
                        Mark(ref ListSwapMs, swap);
                        break;
                    }
                    case Source.Fallback:
                    {
                        // a kept C# cloth surface starts the update as a new one would
                        var kept = _fallback[fallback];
                        kept.Reentry = false;
                        _fallback[fallback] = kept;
                        fallback++;
                        // a forced surface the game still simulates (the checks): its segment is taken, as the build takes it, and it is
                        // the surface's own reference for this update
                        int gi = indices[i];
                        if (e.Forced && gi >= 0)
                        {
                            _matched[gi] = true;
                            if (MeasureFallback)
                            {
                                int gp = interp ? SegmentOf(prev, e, a) : -1;
                                Measure(fallback - 1, cur, gi, gp >= 0 ? prev : null, gp, e.Xfer);
                            }
                        }
                        break;
                    }
                }
                if (e.Count != 0) next = Math.Max(next, e.At + e.Count);
                SetBase(e.Item, e.Base, e.Mode);
            }
            long scan = Mark();
            int unmatched = ScanUnmatched(cur);
            Mark(ref ListUnmatchedMs, scan);
            ListMs = 0;
            Mark(ref ListMs, list);
            ListFrame = MeasureList ? Time.frameCount : -1;
            StepFallbacks(view, clothDt, clothCut, view.Cut ? 1f : view.Alpha);
            int prevNext = _lastNext;
            _lastNext = next;
            UploadAfterStep(next, prevNext);
            if (moving > 0) MovingUpdates++;
            if (tidus && _lastTidus != now.Update) { TidusMovingUpdates++; _lastTidus = now.Update; }
            Shown = (_shownCharacters, segments, vertices, weighted, moving, most, unmatched);
            ListRefreshes++;
            return true;
        }

        /// <summary>Lane B242: the segment of <paramref name="frame"/> an entry reads (-1: none): a classic surface's own, a swapped surface's low-poly counterpart, a hair group's first.</summary>
        private static int SegmentOf(Frame frame, in Entry e, Api.Actor a)
        {
            var group = e.Group;
            if (group != null)
            {
                var segments = group.Segments;
                for (int si = 0; si < segments.Length; si++)
                {
                    int ci = frame.Find(a.Slot, -1, segments[si].LowSurface);
                    if (ci >= 0) return ci;
                }
                return -1;
            }
            return frame.Find(a.Slot, e.Source is Source.Game or Source.Hair ? e.Item.Instance : -1, e.Xfer != null ? e.Xfer.LowSurface : e.Item.Surface);
        }

        /// <summary>
        /// Builds the cloth list: every surface's place in the atlas, what drives it and its property block, from the world's
        /// actors and the game's frame of this update (the first update, and every change: <see cref="RefreshList"/> kept none).
        /// Records what it took of each actor (<see cref="ActorKey"/>) and of the atlas (<see cref="Entry"/>).
        /// </summary>
        private void BuildList(FfxGame game, GameStateView view, IActorWorld world, bool fresh, float clothDt, bool clothCut)
        {
            var now = view.Current;
            long list = Mark();
            // a plain update's refused attempt to keep the list (RefreshList) is this frame's time too: its read is the native read's
            ListReadMs = _attemptReadMs; _attemptReadMs = 0;
            ListSwapMs = ListMatchMs = ListDecodeMs = ListGameMs = ListBlockMs = ListUnmatchedMs = 0;
            _decoded = view.Decoded;
            _update = now.Update;
            _builtWithFallback = ClothFallback.Enabled;
            _builtOwnCamera = GameStateView.OwnCamera;
            _fallback.Clear();
            _entries.Clear();
            _keys.Clear();
            _far.Clear();
            _handoffs = 0;
            if (_level != world.MapLevel)
            {
                foreach (var f in _frames) f.Valid = false;
                _clusterFilters.Clear();
                ClothFallback.Prune();
                ClothFallbackJob.ReleaseAll();   // lane B243: every surface begins again in the room: none keeps its memory
                _roomGeneration++;
                _level = world.MapLevel;
            }
            uint priorUpdate = !view.Cut ? view.Previous?.Update ?? now.Update : now.Update;
            long read = Mark();
            var cur = Fetch(game, now.Update, priorUpdate);
            var prev = priorUpdate != now.Update ? Fetch(game, priorUpdate, now.Update) : null;
            Mark(ref ListReadMs, read);
            _retry = cur == null;
            if (fresh) { Updates++; if (cur == null) Late++; }
            if (cur == null) { cur = prev; prev = null; }
            _last = cur; _lastPrev = prev; _lastLate = _retry;
            int next = 0, characters = 0, segments = 0, vertices = 0, weighted = 0, moving = 0;
            float most = 0;
            bool tidus = false, measure = MeasureMotion;
            if (cur != null)
            {
                Grow(ref _matched, cur.Segments.Count);
                Array.Clear(_matched, 0, cur.Segments.Count);
            }
            // lane B242: the actors the unmatched scan covers (those whose surfaces were matched), once for the whole scan
            _scanned.Clear();
            var actors = view.Actors();
            for (int k = 0; k < actors.Count; k++)
            {
                var f = actors[k];
                var a = f.Actor;
                long part = Mark();
                var model = world.ActorModel(a.Slot);
                var key = ActorKey.Read(f, model, world);
                _keys.Add(key);
                // lane R5 / B85: a body posed away from the game's place (a ragdoll, or a reserve party member staged for
                // its 0xa portrait) is drawn by its skin, not at the game's cloth points (which are in battle world space).
                // lane B173: replacement models (StandInHumanoid / content packs) drive their own cloth chains through
                // ClothChainDriver and never bind classic PS2 cloth vertex surfaces or pollute _unmatched.
                if (key.Replaced || key.Away)
                {
                    DisableActorCloth(model);
                    Mark(ref ListBlockMs, part);
                    continue;
                }
                if (model == null || !f.Shown) continue;
                if (key.Swapped)
                {
                    if (TickSwappedActor(game, a, f.Previous, view, model, cur, prev, k, key, ref next, ref segments, ref vertices, ref weighted))
                        characters++;
                    Mark(ref ListSwapMs, part);
                    continue;
                }
                bool any = false;
                if (model.Cloth.Count == 0 && cur == null) continue;
                Matrix4x4 inverse = measure ? GameStateView.FieldTransform(a.World).Matrix.inverse : Matrix4x4.identity;
                Matrix4x4 beforeInverse = measure && f.Previous != null ? GameStateView.FieldTransform(f.Previous.World).Matrix.inverse : inverse;
                bool interp = f.Previous != null && view.Interpolates(f.Previous, a);
                if (!interp) beforeInverse = inverse;
                bool forced = key.Forced;
                _scanned[a.Slot] = a.Model;
                foreach (var item in model.Cloth)
                {
                    if (item.HairSurface)
                    {
                        int hair = cur?.Find(a.Slot, item.Instance, item.Surface) ?? -1;
                        if (hair >= 0) _matched[hair] = true;
                        _entries.Add(new Entry { Item = item, Actor = k, Model = model, Source = Source.Hair, Base = int.MinValue });
                        SetBase(item, int.MinValue, 0);
                        continue;
                    }
                    // Review B246: the same on the classic path. A low-poly actor waiting for its Remastered variant after F7
                    // still draws its Classic mesh, without the UV channel the surface reads: it stays skinned, its game
                    // segment taken (not unmatched), until the swap builds the list again (ClassicLibrary.MeshSwaps).
                    if (!HasClothUvs(item))
                    {
                        int held = cur?.Find(a.Slot, item.Instance, item.Surface) ?? -1;
                        if (held >= 0) _matched[held] = true;
                        ClothFallback.Stop(item);
                        _entries.Add(new Entry { Item = item, Actor = k, Model = model, Source = Source.Hair, Base = int.MinValue });
                        SetBase(item, int.MinValue, 0);
                        continue;
                    }
                    var s = item.Surface;
                    long bind = Mark();
                    int ci = forced ? -1 : cur?.Find(a.Slot, item.Instance, s) ?? -1;
                    // Capture and exporter use the same model and piece. When an instance was not
                    // preserved by the export, match those keys and the vertex count alone.
                    int offset = int.MinValue;
                    Entry e = default;
                    e.Item = item; e.Actor = k; e.Model = model; e.Base = int.MinValue;
                    if (ci >= 0)
                    {
                        var c = cur.Segments[ci];
                        int pi = interp ? prev?.Find(a.Slot, item.Instance, s) ?? -1 : -1;
                        offset = next - s.First;
                        Mark(ref ListMatchMs, bind);
                        long decode = Mark();
                        weighted += WriteGame(item, cur, prev, ci, pi, next, measure, a.Model, inverse, beforeInverse, ref moving, ref most, ref tidus);
                        Mark(ref ListDecodeMs, decode);
                        long drew = Mark();
                        AfterGame(item, next, c.Count);
                        Mark(ref ListGameMs, drew);
                        e.Source = Source.Game; e.At = next; e.Count = c.Count; e.Base = offset;
                        _entries.Add(e);
                        any = true; segments++; vertices += c.Count;
                        next += c.Count;
                    }
                    // lane B194: a character the game did not draw (hidden only for its camera) runs none of its cloth
                    // review B194 (2): only in FFXU's own cameras; in the game's camera an actor it does not draw (B159's
                    // wide view) keeps the game's behaviour
                    else if ((forced || !a.Drawn && GameStateView.OwnCamera) && TryFallback(item, model, a.Model, a.Slot, ref next, out offset, game, a.Model, s.Model, s.Piece))
                    {
                        any = true;
                        // a forced surface the game still simulates is not an unmatched segment
                        if (forced && cur != null && cur.Find(a.Slot, item.Instance, s) is var gi && gi >= 0 && (_matched[gi] = true) && MeasureFallback)
                        {
                            int gp = interp ? prev?.Find(a.Slot, item.Instance, s) ?? -1 : -1;
                            Measure(_fallback.Count - 1, cur, gi, gp >= 0 ? prev : null, gp, null);
                        }
                        Mark(ref ListMatchMs, bind);
                        e.Source = Source.Fallback; e.At = offset + s.First; e.Count = item.Fallback.Topo.Count; e.Base = offset; e.Check = !forced; e.Forced = forced;
                        _entries.Add(e);
                    }
                    else
                    {
                        ClothFallback.Stop(item);
                        Mark(ref ListMatchMs, bind);
                        e.Source = Source.Off; e.Check = true;
                        _entries.Add(e);
                    }
                    SetBase(item, offset, 0);
                }
                if (any) characters++;
            }
            // lane B242: the scan for the game's segments no surface took, once over the frame (it was an actor's scan over
            // every segment, for every actor)
            long scan = Mark();
            int unmatched = ScanUnmatched(cur);
            Mark(ref ListUnmatchedMs, scan);
            _shownCharacters = characters;
            _shownUnmatched = unmatched;
            ListRebuilds++;
            ListMs = _attemptMs; _attemptMs = 0;
            Mark(ref ListMs, list);
            ListFrame = MeasureList ? Time.frameCount : -1;
            StepFallbacks(view, clothDt, clothCut, view.Cut ? 1f : view.Alpha);
            int prevNext = _lastNext;
            _lastNext = next;
            UploadAfterStep(next, prevNext);
            if (fresh && moving > 0) MovingUpdates++;
            if (tidus && _lastTidus != now.Update) { TidusMovingUpdates++; _lastTidus = now.Update; }
            Shown = (characters, segments, vertices, weighted, moving, most, unmatched);
        }

        /// <summary>
        /// Lane B242: the game's segments of the actors whose surfaces were matched (<see cref="_scanned"/>) that none took
        /// (<see cref="_matched"/>): <see cref="Shown"/>'s Unmatched, and a warning once for each. The build and a kept update
        /// both scan, so a segment that comes in the middle of a scene is counted the update it comes.
        /// </summary>
        private int ScanUnmatched(Frame cur)
        {
            if (cur == null) return 0;
            int unmatched = 0;
            for (int i = 0; i < cur.Segments.Count; i++)
            {
                if (_matched[i]) continue;
                var s = cur.Segments[i];
                if (!_scanned.TryGetValue(s.Actor, out string model)) continue;
                unmatched++;
                if (_unmatched.Add((model, s.Instance, s.Piece, s.Model, s.Count)))
                    UnityEngine.Debug.LogWarning($"ffx cloth: {model}#{s.Actor}: segment of PS2 model {s.Model} piece {s.Piece} ({s.Count} vertices, instance {s.Instance}) matches no surface");
            }
            return unmatched;
        }

        /// <summary>
        /// The game's cloth of a classic surface (<paramref name="item"/>) into the atlas at <paramref name="at"/>: segment
        /// <paramref name="ci"/> of <paramref name="cur"/> and, when the character is interpolated, <paramref name="pi"/> of
        /// <paramref name="prev"/> (else the surface holds: both texels are this update's), in one pass over the game's bytes.
        /// Lane B242: when the update before is the one whose points were written at this place last (not blended from the C#
        /// cloth), its texel already is that update's own, and only this update's points are read. Lane B71: with
        /// <paramref name="measure"/>, how far each point moved in its character's space. Returns the weighted points.
        /// </summary>
        private int WriteGame(
            Binding item, Frame cur, Frame prev, int ci, int pi, int at, bool measure, string model,
            Matrix4x4 inverse, Matrix4x4 beforeInverse, ref int moving, ref float most, ref bool tidus)
        {
            var c = cur.Segments[ci];
            int n = c.Count;
            bool kept = pi >= 0 && !measure && item.GameAt == at && item.GameUpdate == prev.Update && !item.Blended;
            Grow(ref _texels, 2 * (at + n));
            var texels = _texels;
            bool flip = BitConverter.IsLittleEndian; // the game's space mirrors x
            ReadOnlySpan<Vector3> q, oldq = default;
            ReadOnlySpan<float> w, oldw = default;
            if (flip)
            {
                q = MemoryMarshal.Cast<byte, Vector3>(cur.Bytes.AsSpan(c.PosAt, 12 * n));
                w = MemoryMarshal.Cast<byte, float>(cur.Bytes.AsSpan(c.WeightAt, 4 * n));
                if (pi >= 0 && !kept)
                {
                    var b = prev.Segments[pi];
                    oldq = MemoryMarshal.Cast<byte, Vector3>(prev.Bytes.AsSpan(b.PosAt, 12 * n));
                    oldw = MemoryMarshal.Cast<byte, float>(prev.Bytes.AsSpan(b.WeightAt, 4 * n));
                }
            }
            else
            {
                cur.DecodeSegment(c, ref _segPosCur, ref _segWtCur);
                q = _segPosCur.AsSpan(0, n);
                w = _segWtCur.AsSpan(0, n);
                if (pi >= 0 && !kept)
                {
                    prev.DecodeSegment(prev.Segments[pi], ref _segPosPrev, ref _segWtPrev);
                    oldq = _segPosPrev.AsSpan(0, n);
                    oldw = _segWtPrev.AsSpan(0, n);
                }
            }
            int weighted = 0;
            for (int i = 0; i < n; i++, at++)
            {
                var g = q[i];
                var point = flip ? new Vector3(-g.x, g.y, g.z) : g;
                float weight = w[i];
                bool finite = Finite(point);
                var texel = finite && Good(weight) ? new Vector4(point.x, point.y, point.z, weight) : Vector4.zero;
                Vector4 before;
                if (kept) before = texels[2 * at + 1];
                else if (pi < 0) before = texel;
                else
                {
                    var o = oldq[i];
                    before = Texel(flip ? new Vector3(-o.x, o.y, o.z) : o, oldw[i]);
                }
                texels[2 * at] = before;
                texels[2 * at + 1] = texel;
                if (!finite || weight <= 0) continue;
                weighted++;
                if (!measure || pi < 0) continue;
                var old = oldq[i];
                old = flip ? new Vector3(-old.x, old.y, old.z) : old;
                float wb = oldw[i];
                if (wb <= 0 || !Finite(old)) continue;
                float distance = Vector3.Distance(inverse.MultiplyPoint3x4(point), beforeInverse.MultiplyPoint3x4(old));
                most = Mathf.Max(most, distance);
                if (distance > .0001f) { moving++; tidus |= model == "c001"; }
            }
            _matched[ci] = true;
            return weighted;
        }

        private static bool Good(float w) => !float.IsNaN(w) && !float.IsInfinity(w);

        /// <summary>
        /// A swapped high-detail surface's (<paramref name="item"/>) texels at <paramref name="at"/>: the low-poly segment
        /// <paramref name="ci"/> of <paramref name="cur"/> through its transfer <paramref name="xfer"/> and, when the
        /// character is interpolated (<paramref name="interp"/>), of <paramref name="prev"/>. Returns the weighted slots of the
        /// current one. Lane B242: the rebuild and a plain update's refresh write the same texels through it.
        /// </summary>
        private int WriteTransfer(Binding item, int actorSlot, Frame cur, Frame prev, int ci, bool interp, Looks.ModelDetail.ClothRetargetMap.SurfaceTransfer xfer, int at)
        {
            int pi = interp ? prev.Find(actorSlot, -1, xfer.LowSurface) : -1;
            var c = cur.Segments[ci];
            var p = pi >= 0 ? prev.Segments[pi] : c;
            var binds = xfer.Binds;
            int bindCount = binds.Length;
            Grow(ref _texels, 2 * (at + bindCount));
            uint keepForCur = pi >= 0 ? prev.Update : cur.Update;
            // lane B247: the surface's own pins hold it (GarmentSkin.PinHold)
            float[]? hold = GarmentSkin.Old ? null : xfer.Hold;
            Vector4[] curOut = EnsureSwappedTexels(item, actorSlot, cur.Update, keepForCur, cur, c, binds, hold, out int curWeighted);
            Vector4[] prevOut = pi >= 0 ? EnsureSwappedTexels(item, actorSlot, prev.Update, cur.Update, prev, p, binds, hold, out _) : curOut;
            var texels = _texels;
            int dst = 2 * at;
            for (int k = 0; k < bindCount; k++, dst += 2)
            {
                var ct = curOut[k];
                if (ct.w < 0f)
                {
                    texels[dst] = Vector4.zero;
                    texels[dst + 1] = Vector4.zero;
                }
                else
                {
                    var pt = prevOut[k];
                    // Match legacy behavior: if prev evaluated non-finite (w == -1 sentinel), fall back to cur.
                    texels[dst] = pt.w < 0f ? ct : pt;
                    texels[dst + 1] = ct;
                }
            }
            _matched[ci] = true;
            return curWeighted;
        }

        private void Upload(int next, int prevNext)
        {
            long upload = System.Diagnostics.Stopwatch.GetTimestamp();
            if (next < prevNext)
            {
                int clearFrom = 2 * next;
                int clearCount = Math.Min(2 * prevNext, _texels.Length) - clearFrom;
                if (clearCount > 0) Array.Clear(_texels, clearFrom, clearCount);
            }
            if (next != 0)
            {
                int rows = (2 * next + Width - 1) / Width;
                if (!_texture || _texture.height < rows)
                {
                    int height = Mathf.NextPowerOfTwo(Mathf.Max(8, rows));
                    Grow(ref _texels, Width * height);
                    if (_texture) Free(_texture);
                    _texture = new Texture2D(Width, height, TextureFormat.RGBAFloat, false, true);
                }
                CopyToTexture();
                _texture.Apply(false, false);
                Shader.SetGlobalTexture(AtlasId, _texture);
                Shader.SetGlobalFloat(DebugId, DebugCloth ? 1 : 0);
            }
            else if (prevNext > 0 && _texture != null)
            {
                CopyToTexture();
                _texture.Apply(false, false);
            }
            UploadMs = MsSince(upload);
        }

        /// <summary>Lane B240: milliseconds since <paramref name="from"/> (the C# cloth's own frame marks).</summary>
        private static double MsSince(long from) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - from) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>
        /// Lane B194: the atlas texels into the texture without garbage. <c>SetPixelData(T[])</c> boxes an element
        /// to size it (48 B a call), and the C# cloth uploads every drawn frame.
        /// </summary>
        private void CopyToTexture()
        {
            var dst = _texture.GetPixelData<Vector4>(0);
            int n = Math.Min(dst.Length, _texels.Length);
            Unity.Collections.NativeArray<Vector4>.Copy(_texels, 0, dst, 0, n);
        }

        /// <summary>Frees an atlas texture: in play <c>Destroy</c>; in the editor outside play (EditMode tests) only <c>DestroyImmediate</c> may.</summary>
        private static void Free(Texture2D texture)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
            else UnityEngine.Object.DestroyImmediate(texture);
        }

        /// <summary>
        /// Lane B194: seconds of drawn game time since the last frame (PartyHairRuntime's clock: the snapshot's game time
        /// blended by the view's alpha, so ×1/×2/×4 and any frame rate alike; 0 while paused). A cut, a room change or a
        /// step beyond <see cref="ClothFallback.CutSeconds"/> sets <paramref name="cut"/>.
        /// </summary>
        private float FallbackClock(GameStateView view, Api.Snapshot now, string level, out bool cut)
        {
            bool paused = now.World.Paused || now.Menus.EscMenu || GameStateView.Frozen;
            bool roomChanged = _clockLevel != level;
            _clockLevel = level;
            bool hasPrevSameLevel = view.Previous is { } p && p.World.Level == now.World.Level;
            return ClothFallback.StepClock(
                view.Cut, view.Decoded, paused, roomChanged,
                hasPrevSameLevel, hasPrevSameLevel ? view.Previous.GameTime : now.GameTime, now.GameTime, view.Alpha,
                ref _clockSet, ref _clockLast, ref _clockDecoded,
                out cut);
        }

        /// <summary>
        /// Lane B194: gives <paramref name="item"/> atlas slots driven by <see cref="ClothFallback"/> this update.
        /// False (and <paramref name="offset"/> unset) when the fallback is off or cannot drive the surface.
        /// </summary>
        private bool TryFallback(
            Binding item,
            ClassicLibrary.Instance model,
            string actorModel,
            ushort slot,
            ref int next,
            out int offset,
            FfxGame game = null,
            string paramModel = null,
            int paramPs2Model = -1,
            int paramPs2Piece = -1,
            bool foreign = false)
        {
            offset = int.MinValue;
            if (!ClothFallback.Enabled || item.Renderer == null) return false;
            var st = ClothFallback.Prepare(item, model.Cloth, game, paramModel, paramPs2Model, paramPs2Piece, model.Parts);
            if (st?.Topo == null || st.Topo.Count != item.Surface.Count) return false;
            // lane B534: another character's model hangs from its pins, not held to its bind pose by that character's strands
            if (foreign) st.Params = ClothFallback.Foreign(st.Params);
            item.Handoff = 0;
            Grow(ref _texels, 2 * (next + st.Topo.Count));
            _fallback.Add(new FallbackSlot { Item = item, At = next, Ci = -1, Pi = -1, Model = actorModel, Slot = slot });
            offset = next - item.Surface.First;
            next += st.Topo.Count;
            return true;
        }

        /// <summary>
        /// Lane B194: after the game's texels of a surface were written at <paramref name="at"/>: keeps them (a later
        /// cull starts the C# cloth from them) and, when the C# cloth drove the surface until now, blends from its
        /// place into the game's over <see cref="ClothFallback.HandoffUpdates"/> updates (the game restarts its cloth
        /// from the bind pose when it draws a character again).
        /// </summary>
        private void AfterGame(Binding item, int at, int count)
        {
            item.GameAt = at;
            item.GameUpdate = _update;
            item.Blended = ClothFallback.GameDrew(item, _update, _texels, at, count, Time.frameCount, _roomGeneration);
            if (item.Blended) _handoffs++;
        }

        /// <summary>
        /// For the checks (<see cref="MeasureFallback"/>): the game's cloth of the forced C# cloth surface at <paramref name="slot"/> in
        /// <see cref="_fallback"/> (the build: the surface it just added; a kept update: its own entry), to measure the C# cloth
        /// against this update.
        /// </summary>
        private void Measure(int slot, Frame cur, int ci, Frame prev, int pi, Looks.ModelDetail.ClothRetargetMap.SurfaceTransfer xfer)
        {
            var e = _fallback[slot];
            e.Cur = cur; e.Ci = ci; e.Prev = prev; e.Pi = pi; e.Xfer = xfer;
            _fallback[slot] = e;
        }

        /// <summary>The game's cloth position (and weight) of slot <paramref name="k"/> of a measured surface, drawn at <paramref name="alpha"/>.</summary>
        private static Vector3 GameSlot(FallbackSlot e, int k, float alpha, out float w)
        {
            Vector3 At(Frame f, int index, out float wt)
            {
                var seg = f.Segments[index];
                if (e.Xfer == null)
                {
                    int i = Math.Min(k, seg.Count - 1);
                    wt = f.Weight(seg, i);
                    return f.Position(seg, i);
                }
                var b = e.Xfer.Binds[Math.Min(k, e.Xfer.Binds.Length - 1)];
                int ca = Math.Min(b.A, seg.Count - 1), cb = Math.Min(b.B, seg.Count - 1), cc = Math.Min(b.C, seg.Count - 1);
                Looks.ModelDetail.HighDetailClothRetarget.EvalTriangle(f.Position(seg, ca), f.Position(seg, cb), f.Position(seg, cc),
                    f.Weight(seg, ca), f.Weight(seg, cb), f.Weight(seg, cc), b, out var q, out wt);
                return q;
            }
            Vector3 now = At(e.Cur, e.Ci, out w);
            if (e.Prev == null || e.Pi < 0) return now;
            Vector3 before = At(e.Prev, e.Pi, out _);
            return Vector3.LerpUnclamped(before, now, alpha);
        }

        /// <summary>
        /// Lane B194: steps every surface the C# cloth drives and writes its slots into the atlas. Lane B241: a renderer's
        /// bones are read once for all its surfaces (<see cref="ClothFallback.PoseShared"/>), the Burst job writes the
        /// texels, a character far from the drawing camera (small on its screen) steps at half rate
        /// (<see cref="ClothFallback.StepKindOf"/>), and the step is only scheduled here: the effects runtime does its
        /// own work, then <see cref="CompleteStep"/> waits for it and finishes the frame. <paramref name="decide"/> false
        /// (<see cref="StepForTest"/>): who is off screen or far stays as it was set.
        /// </summary>
        private void StepFallbacks(GameStateView view, float dt, bool cut, float alpha, bool decide = true)
        {
            if (ForceFallbackCutOnce) { ForceFallbackCutOnce = false; cut = true; }
            long t0 = MeasureFallback ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int frame = Time.frameCount;
            FallbackFrame = frame;
            long posed = System.Diagnostics.Stopwatch.GetTimestamp();
            int skipped = 0, frameReentries = 0, far = 0;
            // pose every surface on the main thread (transforms), then skin + step them all in one Burst job
            var cam = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera : Camera.main;
            bool live = cam != null && cam.isActiveAndEnabled;
            bool cull = decide && live && CullOffScreen && !cut;
            if (cull) GeometryUtility.CalculateFrustumPlanes(cam, _frustum);
            // lane B241: who is far is judged from the drawing camera's eye, its angle and its height in pixels
            Vector3? eye = null; float tanHalfFov = 0f, height = 0f;
            if (decide && live && !ClothFallback.FarOff)
            {
                eye = cam!.transform.position;
                tanHalfFov = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                height = cam.pixelHeight;
            }
            if (decide) DecideOffScreen(view, cull, eye, tanHalfFov, height, frame);
            var batch = ClothFallbackJob.Batch;
            batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear(); _batchAt.Clear();
            for (int k = 0; k < _fallback.Count; k++)
            {
                var entry = _fallback[k];
                var item = entry.Item;
                var st = item.Fallback;
                if (st?.Topo == null) continue;
                // lane B194: a character outside the drawing camera's view (B35's padded box round its root) is neither
                // posed nor stepped. It draws skinned meanwhile (unseen) and stops running, so the frame it comes back
                // into the box starts again like a cut (ClothFallback.Start: from the game's last cloth, else settled).
                if (OffScreenNow(entry.Slot))
                {
                    Array.Clear(_texels, 2 * entry.At, 2 * st.Topo.Count);
                    st.Running = false;
                    st.OffScreen = true;
                    ClothFallbackJob.Release(st);   // lane B243: off screen, its memory is given back; in view again, it starts
                    skipped++;
                    continue;
                }
                if (st.OffScreen)
                {
                    st.OffScreen = false;
                    FallbackReentries++;
                    entry.Reentry = true;
                    _fallback[k] = entry;
                }
                if (item.Renderer == null)
                {
                    // the skin is unusable this frame: the surface draws skinned (weight 0)
                    Array.Clear(_texels, 2 * entry.At, 2 * st.Topo.Count);
                    st.Running = false;
                    ClothFallbackJob.Release(st);   // lane B243: with no skin to draw from, its memory is given back
                    continue;
                }
                // lane B243: a surface without memory (its first step, one since it stopped) starts
                bool start = cut || st.LastFrame < frame - 1 || !st.Running || !st.HasSkinPrev || st.Mem == null;
                var kind = ClothFallback.StepKindOf(st, start, FarNow(entry.Slot), dt);
                batch.Add(st);
                // a half-rate step covers the time since the last one (ClothFallback.StepTime)
                ClothFallbackJob.BatchDt.Add(ClothFallback.StepTime(st, kind, dt));
                ClothFallbackJob.BatchStart.Add(start);
                ClothFallbackJob.BatchFresh.Add(entry.Reentry);
                ClothFallbackJob.BatchFar.Add((int)kind);
                ClothFallbackJob.BatchLag.Add(ClothFallback.LagAt(st, kind, dt));
                _batchAt.Add(k);
                if (kind != ClothFallback.StepKind.Full && kind != ClothFallback.StepKind.EnterFar) far++;
            }
            // lane B243: no pose on the main thread. The job's pack reads each renderer's bones once for all of its
            // surfaces and copies its skin matrices into the job's memory once (ClothFallbackJob.Pack); the job skins
            // every slot, takes the scale and places the body's capsules. A surface with no usable skin is reported
            // (SkinBad) and draws skinned (CompleteStep)
            FallbackPoseMs = MsSince(posed);
            long job = System.Diagnostics.Stopwatch.GetTimestamp();
            // lane B241: pack the surfaces and start the job; its results are collected by CompleteStep
            ClothFallbackJob.HalfRate = true;
            int count = ClothFallbackJob.Pack(_update, _roomGeneration);
            FallbackPoseMs += ClothFallbackJob.PoseMs;
            FallbackOffScreen = skipped;
            if (count == 0)
            {
                // nothing was packed: the far lists are not left for a step that knows nothing of them
                ClothFallbackJob.HalfRate = false;
                FallbackJobMs = FallbackWriteMs = 0;
                FallbackShown = (0, 0, 0f, 0f, 0, _handoffs);
                FallbackStarts = 0; FallbackFar = 0; FallbackFarHeld = 0;
                return;
            }
            ClothFallbackJob.Schedule();
            _scheduleMs = MsSince(job);
            FallbackPackMs = ClothFallbackJob.PackMs;
            FallbackStepScheduled = ClothFallbackJob.LastScheduled;
            _stepDt = dt; _stepCut = cut; _stepAlpha = alpha; _stepFrame = frame;
            _stepSkipped = skipped; _stepReentries = frameReentries; _stepFar = far;
            _stepBeginMs = MeasureFallback ? MsSince(t0) : 0;
            StepPending = true;
        }

        /// <summary>Lane B241: the upload that follows the step: now, or in <see cref="CompleteStep"/> while the step is in flight.</summary>
        private void UploadAfterStep(int next, int prevNext)
        {
            if (StepPending) { _uploadNext = next; _uploadPrev = prevNext; }
            else Upload(next, prevNext);
        }

        /// <summary>
        /// Lane B241: completes the step <see cref="Tick"/> scheduled this frame, once the caller has done its other work
        /// of the frame (the Burst step ran on the job system's workers meanwhile): waits for the job, keeps each surface's
        /// bookkeeping, copies the texels the job wrote into the atlas and uploads it. Nothing else may read a surface's
        /// step, or schedule another, before: the effects runtime is the one caller, before its self-tests.
        /// </summary>
        internal void CompleteStep()
        {
            if (!StepPending) return;
            StepPending = false;
            long wait = System.Diagnostics.Stopwatch.GetTimestamp();
            var batch = ClothFallbackJob.Batch;
            int frame = _stepFrame, held = 0, surfaces = 0, slots = 0, snaps = 0, starts = 0;
            float dt = _stepDt, stretch = 0f, speed = 0f, slip = 0f;
            ClothFallbackJob.Complete(_batchResults);
            if (_batchResults.Count != batch.Count)
            {
                // review B241: the job's buffers were freed while this step was in flight (ClothFallbackJob.Dispose, after a
                // frame that ended between the schedule and this call), so nothing came back. The surfaces keep their last
                // state and begin again in the frame one of them steps; the atlas goes up as it is
                FallbackJobMs = FallbackWriteMs = FallbackWaitMs = FallbackBackMs = 0;
                Upload(_uploadNext, _uploadPrev);
                return;
            }
            // the main thread's part of the job: starting it, waiting for what is left of it, keeping the results (lane
            // B243: no state is copied back; each surface's stays in the job's memory)
            FallbackJobMs = _scheduleMs + ClothFallbackJob.WaitMs + ClothFallbackJob.BackMs;
            FallbackPackMs = ClothFallbackJob.PackMs; FallbackStepMs = ClothFallbackJob.StepMs;
            FallbackWaitMs = ClothFallbackJob.WaitMs; FallbackBackMs = ClothFallbackJob.BackMs;
            long wrote = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int b = 0; b < batch.Count; b++)
            {
                var entry = _fallback[_batchAt[b]];
                var item = entry.Item;
                int at = entry.At;
                var st = batch[b];
                int n = st.Topo!.Count;
                var r = _batchResults[b];
                var kind = (ClothFallback.StepKind)ClothFallbackJob.BatchFar[b];
                if ((r.Status & ClothFallbackJob.SkinBad) != 0)
                {
                    Array.Clear(_texels, 2 * at, 2 * n);
                    st.Running = false;
                    st.Far = false;
                    ClothFallbackJob.Release(st);   // lane B243: it starts again with a usable skin; its memory is given back
                    continue;
                }
                // the game time this frame's pins moved in: this frame's, or for a far step since the last one ended (for a
                // held frame, since then too). Read before the bookkeeping moves the surface's clock on
                float pinTime = kind == ClothFallback.StepKind.FarHold ? ClothFallback.LagAt(st, kind, dt) : ClothFallback.StepTime(st, kind, dt);
                if (kind == ClothFallback.StepKind.FarHold && (r.Status & ClothFallbackJob.Started) == 0)
                {
                    // lane B241: between two half-rate steps the job writes the texels the frame draws. Review B241: the
                    // frame is measured as drawn (the step's constraints over its places), its pins' speed counts like a
                    // step's, and its places count in the accuracy like a step's: half the frames of a far character
                    ClothFallback.StepRan(st, kind, dt, false);
                    st.LastFrame = frame;
                    st.Scale = r.Scale;   // lane B243: the job took it (the off-screen rule's scale of the surface)
                    ClothFallbackJob.CopyTexels(b, _texels, at);
                    Deviate(entry, item, at, st, true);
                    held++;
                    surfaces++;
                    slots += st.Topo.Free;
                    stretch = Mathf.Max(stretch, r.MaxStretch);
                    FallbackEdges += r.Edges; FallbackStretched += r.Stretched;
                    if (pinTime > 0f) FallbackPeakPinSpeed = Mathf.Max(FallbackPeakPinSpeed, r.PinMove / pinTime);
                    continue;
                }
                // a surface began again when the frame asked for it (a cut, a first frame, a missed frame) or the job did
                // (a warp, a non-finite result; on a held frame too): from the step's own report, never from its kind
                // (review B241: a full-rate step that ran on was taken for one, so every surface near the camera was
                // counted as started each frame, and its slip and its pins' speed were never recorded)
                int lastFrame = st.LastFrame;
                bool reentry = entry.Reentry;
                if (reentry)
                {
                    _stepReentries++;
                    entry.Reentry = false;
                    _fallback[_batchAt[b]] = entry;
                }
                ClothFallback.AfterJob(st, r, ClothFallbackJob.BatchStart[b], _update, reentry, _roomGeneration);
                st.LastFrame = frame;
                // lane B241: a surface that began again is at full rate from here; else the half rate's clock moves on
                if (st.Snapped) { st.Far = false; st.FarClock = 0f; }
                else ClothFallback.StepRan(st, kind, dt, false);
                if (reentry) FallbackReentryPeakStretch = Mathf.Max(FallbackReentryPeakStretch, st.MaxStretch);
                if (st.Snapped) starts++;
                if (!st.Snapped && pinTime > 0f) FallbackPeakPinSpeed = Mathf.Max(FallbackPeakPinSpeed, st.PinMove / pinTime);
                if (TraceStretch > 0 && (st.MaxStretch > 1.5f && reentry || st.MaxStretch > 3f || st.MaxSlip > 300f))
                {
                    TraceStretch--;
                    Debug.Log($"ffx cloth trace: {entry.Model} reentry {reentry} stretch {st.MaxStretch:F1} speed {st.MaxSpeed:F0} slip {st.MaxSlip:F0} start {st.Snapped} " +
                        $"snapped {st.Snapped} status {r.Status} frame {frame} last {lastFrame} cut {_stepCut} dt {dt:F3} " +
                        $"hasGame {st.HasGame} gameAge {_update - st.GameUpdate} pinMove {st.PinMove:F2} limit " +
                        $"{ClothFallback.PinJumpBind(pinTime):F1}; {ClothFallback.WorstEdge(st)}");
                }
                // lane B241: the job wrote the texels; one copy into the atlas (no per-slot work on the main thread)
                ClothFallbackJob.CopyTexels(b, _texels, at);
                Deviate(entry, item, at, st, false);
                surfaces++;
                slots += st.Topo.Free;
                if (st.Snapped) snaps++;
                stretch = Mathf.Max(stretch, st.MaxStretch);
                FallbackEdges += st.Edges; FallbackStretched += st.Stretched;
                speed = Mathf.Max(speed, st.MaxSpeed);
                slip = Mathf.Max(slip, st.MaxSlip);
            }
            FallbackWriteMs = MsSince(wrote);
            FallbackPeakStretch = Mathf.Max(FallbackPeakStretch, stretch);
            FallbackPeakSpeed = Mathf.Max(FallbackPeakSpeed, speed);
            FallbackPeakSlip = Mathf.Max(FallbackPeakSlip, slip);
            FallbackShown = (surfaces, slots, stretch, speed, snaps, _handoffs);
            FallbackOffScreen = _stepSkipped;
            FallbackStarts = starts;
            FallbackFar = _stepFar; FallbackFarHeld = held;
            if (MeasureFallback && snaps > 0)
            {
                // the cloth's own main-thread time: this frame's two parts, without the effects' work in between
                double ms = _stepBeginMs + MsSince(wait);
                if (_stepCut) FallbackCutMs.Add(ms);
                else if (_stepReentries > 0) FallbackReentryMs.Add(ms);
            }
            Upload(_uploadNext, _uploadPrev);

            // the accuracy's sample (self-tests): how far the free slots are drawn from the game's cloth (after) and how
            // far their skinned bind pose is from it (before), in bind units. A step's state, or (<paramref name="held"/>)
            // a held frame's places as the job wrote them to the atlas
            void Deviate(FallbackSlot entry, Binding item, int at, ClothFallback.State st, bool held)
            {
                if (entry.Ci < 0 || entry.Cur == null || DeviationAfter.Count >= 400000) return;
                ClothFallbackJob.ReadState(st);   // lane B243: the places and the skin are the job's; here is a copy
                var t = st.Topo!;
                float inv = 1f / Mathf.Max(st.Scale, 1e-6f);
                double sa = 0, sb = 0; int sn = 0;
                float ma = 0f, mb = 0f;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    Vector3 g = GameSlot(entry, i, _stepAlpha, out float w);
                    if (w < 0.5f || !Finite(g)) continue;
                    Vector4 drawn = held ? _texels[2 * (at + i)] : new Vector4(st.X[i].x, st.X[i].y, st.X[i].z, 1f);
                    if (drawn.w < 0.5f) continue;
                    float da = Vector3.Distance(new Vector3(drawn.x, drawn.y, drawn.z), g) * inv, db = Vector3.Distance(st.Skin[i], g) * inv;
                    DeviationAfter.Add(da);
                    DeviationBefore.Add(db);
                    sa += da; sb += db; sn++;
                    if (da > ma) ma = da;
                    if (db > mb) mb = db;
                }
                if (sn > 0 && entry.Model != null)
                {
                    DeviationByModel.TryGetValue(entry.Model, out var acc);
                    DeviationByModel[entry.Model] = (acc.After + sa, acc.Before + sb, acc.Count + sn);
                    var skey = (entry.Model, item.Surface.Model, item.Surface.Piece, item.Surface.Count);
                    DeviationBySurface.TryGetValue(skey, out var sacc);
                    DeviationBySurface[skey] = (sacc.After + sa, sacc.Before + sb, Mathf.Max(sacc.MaxAfter, ma), Mathf.Max(sacc.MaxBefore, mb), sacc.Count + sn);
                }
            }
        }

        /// <summary>
        /// Test seam (review B241): one frame's step over <paramref name="items"/>, as <see cref="Tick"/> schedules it,
        /// without a camera or a view: nobody is off screen, and the surface of each binding in <paramref name="far"/> steps
        /// at half rate. Each binding's <see cref="Binding.Fallback"/> is stepped (its atlas slots from 0 on). True when a
        /// step is in flight: the caller completes it (<see cref="CompleteStep"/>), whose bookkeeping is the product's
        /// (<see cref="FallbackStarts"/>, <see cref="FallbackFar"/>, <see cref="FallbackPeakSlip"/>...).
        /// </summary>
        internal bool StepForTest(IReadOnlyList<ClothView.Binding> items, float dt, bool cut, params int[] far)
        {
            _fallback.Clear();
            int next = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var st = items[i].Fallback!;
                Grow(ref _texels, 2 * (next + st.Topo!.Count));
                _fallback.Add(new FallbackSlot { Item = items[i], At = next, Ci = -1, Pi = -1, Model = "test", Slot = (ushort)i });
                next += st.Topo.Count;
            }
            _far.Clear();
            foreach (int i in far) _far[(ushort)i] = true;
            StepFallbacks(null!, dt, cut, 1f, decide: false);
            _uploadNext = next; _uploadPrev = 0;
            return StepPending;
        }

        /// <summary>Self-test diagnostics: log this many C# cloth steps that end stretched or fast (see StepFallbacks).</summary>
        internal static int TraceStretch;
        /// <summary>Lane B194: off-screen fallback surfaces are skipped (false only for A/B runs: --no-cloth-cull).</summary>
        internal static bool CullOffScreen = !GameSettings.Flag("no-cloth-cull");
        private readonly Plane[] _frustum = new Plane[6];
        /// <summary>Lane B218: whether the C# cloth was on when the list was last built; a switch rebuilds it.</summary>
        private bool _builtWithFallback = ClothFallback.Enabled;
        /// <summary>
        /// Lane B218: this frame's one off-screen decision per character slot (true: culled), and the frame it was made in.
        /// The cull, its counters and every check read it, so they cannot disagree.
        /// </summary>
        private readonly Dictionary<ushort, bool> _offScreen = new();
        private int _offScreenFrame = int.MinValue;
        /// <summary>
        /// Lane B241: per character slot, whether its cloth is far: stepped at half rate while it is (<see cref="ClothFallback.FarNow"/>
        /// has the two sizes, so a character does not change rate at one line). Kept from frame to frame for that; false for
        /// a character off screen, forced, or when nothing says who is far (no camera, <c>--no-cloth-far</c>).
        /// </summary>
        private readonly Dictionary<ushort, bool> _far = new();
        private readonly Dictionary<ushort, float> _scaleOf = new();
        private bool FarNow(ushort slot) => _far.TryGetValue(slot, out bool far) && far;
        /// <summary>Lane B194: surfaces that came back on screen and started again (a self-test counts camera turns).</summary>
        public int FallbackReentries { get; set; }
        /// <summary>Lane B194: highest edge stretch in the frame a surface came back on screen (reset by the self-test).</summary>
        public float FallbackReentryPeakStretch { get; set; }
        /// <summary>Lane B194: fastest pin (bind units/s of game time) in a simulated step, against the warp rule's 600.</summary>
        public float FallbackPeakPinSpeed { get; set; }

        /// <summary>
        /// Lane B218: decides, once a frame, which characters with a C# cloth surface are off screen: outside the drawing
        /// camera's view (B35's padded box) round the root drawn this frame (<see cref="GameStateView.Actors"/>, interpolated
        /// between updates and settled while a camera holds the game). A forced character is never culled; with no cull
        /// (a cut, no camera, <c>--no-cloth-cull</c>) every character is on screen. B194 tested a root saved when the
        /// list was built at the update, so while the Free camera held the game the cull kept a root from the update's
        /// first frame (alpha 0.09) and a check reading the drawn root (alpha 1) disagreed near the box's edge.
        /// Lane B241: the same pass says who is far (<see cref="_far"/>): seen from the drawing camera's <paramref name="eye"/>,
        /// half-angle <paramref name="tanHalfFov"/> and <paramref name="height"/> pixels, a character whose body would be
        /// under <see cref="ClothFallback.FarPixels"/> high. Without an eye nobody is far.
        /// </summary>
        private void DecideOffScreen(GameStateView view, bool cull, Vector3? eye, float tanHalfFov, float height, int frame)
        {
            _offScreen.Clear();
            _offScreenFrame = frame;
            if (cull && _fallback.Count != 0)
                for (int k = 0; k < _fallback.Count; k++) _offScreen[_fallback[k].Slot] = false;
            if (!eye.HasValue) { _far.Clear(); if (!cull || _fallback.Count == 0) return; }
            else
            {
                // the body's size on screen follows its surfaces' largest scale (world units a bind unit)
                _scaleOf.Clear();
                for (int k = 0; k < _fallback.Count; k++)
                {
                    var entry = _fallback[k];
                    var st = entry.Item.Fallback;
                    if (st == null) continue;
                    if (!_scaleOf.TryGetValue(entry.Slot, out float scale) || st.Scale > scale) _scaleOf[entry.Slot] = st.Scale;
                }
            }
            DecideSlots(view, cull, eye, tanHalfFov, height);
        }

        /// <summary>
        /// For each character with a C# cloth surface that is culled this frame (<paramref name="cull"/>): off screen round
        /// the root it is drawn at now. And, with an <paramref name="eye"/> (lane B241), far or not.
        /// </summary>
        private void DecideSlots(GameStateView view, bool cull, Vector3? eye, float tanHalfFov, float height)
        {
            var forced = ClothFallback.Forced;
            bool sized = eye.HasValue;
            foreach (var f in view.Actors())
            {
                ushort slot = f.Actor.Slot;
                bool culled = cull && _offScreen.ContainsKey(slot);
                if (!culled && !(sized && _scaleOf.ContainsKey(slot))) continue;
                bool isForced = forced.Count != 0 && forced.Contains(f.Actor.Model);
                if (culled) _offScreen[slot] = !isForced && !GameStateView.InPaddedFrustum(_frustum, f.Actor, in f.Root);
                if (!sized || !_scaleOf.ContainsKey(slot)) continue;
                // a forced character, and one off screen (it draws skinned, unseen), steps at full rate
                bool off = OffScreenNow(slot);
                float pixels = isForced || off ? float.PositiveInfinity
                    : ClothFallback.BodyPixels(_scaleOf[slot] * ClothFallback.BodyBind, Vector3.Distance(eye!.Value, f.Root.Origin), tanHalfFov, height);
                _far[slot] = ClothFallback.FarNow(FarNow(slot), pixels);
            }
        }

        /// <summary>
        /// Test seam (lane B218): the decision <see cref="StepFallbacks"/> makes for <paramref name="slots"/> in
        /// <paramref name="frame"/> against <paramref name="planes"/>, without a camera, renderers or the Burst step.
        /// </summary>
        internal void DecideOffScreenForTest(GameStateView view, Plane[] planes, int frame, params ushort[] slots)
        {
            Array.Copy(planes, _frustum, 6);
            _offScreen.Clear();
            _offScreenFrame = frame;
            foreach (var slot in slots) _offScreen[slot] = false;
            DecideSlots(view, true, null, 0f, 0f);
        }

        /// <summary>
        /// Test seam (lane B241): the far decision of a frame for <paramref name="slots"/> seen from <paramref name="eye"/>
        /// (a camera of half-angle <paramref name="tanHalfFov"/>, <paramref name="height"/> pixels high), each a character
        /// one world unit tall at its drawn root, without renderers or the step. Calling it again is the next frame: each
        /// slot keeps its last answer (<see cref="IsFar"/>).
        /// </summary>
        internal void DecideFarForTest(GameStateView view, Vector3 eye, float tanHalfFov, float height, int frame, params ushort[] slots)
        {
            _offScreen.Clear();
            _offScreenFrame = frame;
            _scaleOf.Clear();
            foreach (var slot in slots)
            {
                _far.TryAdd(slot, false);
                _scaleOf[slot] = 1f / ClothFallback.BodyBind;
            }
            DecideSlots(view, false, eye, tanHalfFov, height);
        }

        /// <summary>Lane B241: the cloth of the character in <paramref name="slot"/> is far this frame (half rate, or held).</summary>
        internal bool IsFar(ushort slot) => FarNow(slot);

        private bool OffScreenNow(ushort slot) => _offScreen.TryGetValue(slot, out bool off) && off;

        internal bool SkipsOffScreen(ushort slot, int frame) => frame == _offScreenFrame && OffScreenNow(slot);


        /// <summary>
        /// Lane B242: a surface's place in the atlas as its renderer draws it (<c>_ClothBase</c>: the base, on, and for a
        /// displacement group its mode), written only when one of them changed. One extra flag distinguishes a disabled
        /// surface from a negative base (First > next).
        /// </summary>
        private void SetBase(Binding item, int offset, int mode)
        {
            if (item.Base == offset && item.Mode == mode) return;
            item.Base = offset;
            item.Mode = mode;
            long block = Mark();
            item.Renderer.GetPropertyBlock(_block, item.Submesh);
            _block.SetVector(BaseId, offset != int.MinValue ? new Vector4(offset, 1, mode, 0) : Vector4.zero);
            item.Renderer.SetPropertyBlock(_block, item.Submesh);
            BlockWrites++;
            Mark(ref ListBlockMs, block);
        }

        private void DisableActorCloth(ClassicLibrary.Instance model)
        {
            foreach (var item in model.Cloth)
            {
                ClothFallback.Stop(item);
                if (item.Base == int.MinValue && item.Mode == 0) continue;
                item.Base = int.MinValue;
                item.Mode = 0;
                item.InvalidateCache();
                if (item.Renderer == null) continue;
                long block = Mark();
                item.Renderer.GetPropertyBlock(_block, item.Submesh);
                _block.SetVector(BaseId, Vector4.zero);
                item.Renderer.SetPropertyBlock(_block, item.Submesh);
                BlockWrites++;
                Mark(ref ListBlockMs, block);
            }
        }

        /// <summary>
        /// Lane B158: drives swapped high-detail <c>c10x</c> cloth and hair submeshes from the low-poly <c>c00x</c> actor's
        /// live PS2 cloth simulation (barycentric surface transfer + bone-local displacement transfer). Lane B242: records
        /// each place it gives the atlas as an <see cref="Entry"/>; a plain update refills them (<see cref="RefreshList"/>).
        /// </summary>
        private bool TickSwappedActor(
            FfxGame game,
            Api.Actor a,
            Api.Actor prevActor,
            GameStateView view,
            ClassicLibrary.Instance model,
            Frame cur,
            Frame prev,
            int actor,
            in ActorKey key,
            ref int next,
            ref int segments,
            ref int vertices,
            ref int weighted)
        {
            var cr = model.ClothRetarget;
            if (model.Cloth.Count == 0) return false;
            // lane B194: the game's cloth drives a high-detail surface through its c00x counterpart; a part with none
            // (cr has no transfer for it), and every part of a character the game did not draw, is driven by the C# cloth
            bool forced = key.Forced;
            // lane B534: another character's model on this actor (the walking model: Yuna's c102 on Tidus's c001). Its transfers
            // come from that character's low-poly cloth, which the game never simulates for this actor: the C# cloth drives every
            // part, with the other character's own cloth parameters
            bool foreign = cr != null && WalkModel.IsCrossCharacter(a.Model, cr.LowModel);
            bool gameRuns = !forced && !foreign && cur != null && cr != null;
            string visual = key.Visual;
            // lane B534: the shown model is another character's (with or without a cloth retarget map): its surfaces hang
            // from their pins rather than keep to that model's bind pose (ClothFallback.Foreign)
            bool cross = foreign || WalkModel.IsCrossCharacter(a.Model, visual);

            bool interp = prevActor != null && prev != null && view.Interpolates(prevActor, a);
            bool any = false;
            _dispOffsets.Clear();

            foreach (var item in model.Cloth)
            {
                if (item.HairSurface) { SetBase(item, int.MinValue, 0); continue; }
                Entry e = default;
                e.Item = item; e.Actor = actor; e.Model = model; e.Base = int.MinValue;
                // Review B246: a swapped surface reads its atlas slot (or a hair group its cluster) from a UV channel only
                // the draped copy of the mesh has. A model drawing its plain meshes (a hair variant still being prepared,
                // a refused swap) keeps the surface skinned; the swap that brings the draped mesh builds the list again
                // (ClassicLibrary.MeshSwaps).
                if (!HasClothUvs(item))
                {
                    ClothFallback.Stop(item);
                    e.Source = Source.Off; e.Group = item.DisplacementGroup;
                    _entries.Add(e);
                    SetBase(item, int.MinValue, 0);
                    continue;
                }
                if (item.DisplacementGroup != null)
                {
                    var group = item.DisplacementGroup;
                    if (!gameRuns)
                    {
                        e.Source = Source.Off; e.Group = group;
                        _entries.Add(e);
                        SetBase(item, int.MinValue, 0);
                        continue;
                    }
                    if (!_dispOffsets.TryGetValue(group, out int dispOffset))
                    {
                        int first = next;
                        dispOffset = UploadDisplacementGroup(a, model, interp, cur, prev, group, ref next, ref segments, ref vertices, ref weighted);
                        _dispOffsets[group] = dispOffset;
                        // the first surface of the group holds the group's place; the others share its base. The group stays on the
                        // entry (review B242): a plain update asks the game's frame for the group's segments, as this did
                        if (dispOffset >= 0) { e.Source = Source.Group; e.Group = group; e.At = dispOffset; e.Count = next - first; e.Base = dispOffset; e.Mode = 1; }
                        else { e.Source = Source.Off; e.Group = group; e.Check = true; }
                        _entries.Add(e);
                    }
                    int offset = dispOffset >= 0 ? dispOffset : int.MinValue;
                    int mode = dispOffset >= 0 ? 1 : 0;
                    SetBase(item, offset, mode);
                    if (dispOffset >= 0) any = true;
                    continue;
                }

                int ci = -1;
                Looks.ModelDetail.ClothRetargetMap.SurfaceTransfer xfer = null;
                bool transfers = cr != null && cr.TryGetSurface(item.Surface, out xfer);
                if (gameRuns && transfers)
                    ci = cur.Find(a.Slot, -1, xfer.LowSurface);

                int dirOffset = int.MinValue;
                if (ci >= 0 && xfer != null)
                {
                    int binds = xfer.Binds.Length;
                    dirOffset = next - item.Surface.First;
                    weighted += WriteTransfer(item, a.Slot, cur, prev, ci, interp, xfer, next);
                    AfterGame(item, next, binds);
                    e.Source = Source.Transfer; e.At = next; e.Count = binds; e.Base = dirOffset; e.Xfer = xfer; e.Vertices = cur.Segments[ci].Count;
                    _entries.Add(e);
                    next += binds;
                    any = true;
                    segments++;
                    vertices += binds;
                }
                else if ((forced || foreign || !a.Drawn && GameStateView.OwnCamera || !transfers) && TryFallback(
                    item, model, a.Model, a.Slot, ref next, out dirOffset, game,
                    transfers ? (foreign ? cr.LowModel : a.Model) : (visual != "" ? visual : a.Model),
                    transfers ? xfer.LowSurface.Model : item.Surface.Model,
                    transfers ? xfer.LowSurface.Piece : item.Surface.Piece, cross))
                {
                    any = true;
                    // the segment of a forced surface is taken, as a classic one's is (not unmatched)
                    if (forced && transfers && cur != null && cur.Find(a.Slot, -1, xfer.LowSurface) is var gi && gi >= 0 && (_matched[gi] = true)
                        && MeasureFallback)
                    {
                        int gp = interp ? prev.Find(a.Slot, -1, xfer.LowSurface) : -1;
                        Measure(_fallback.Count - 1, cur, gi, gp >= 0 ? prev : null, gp, xfer);
                    }
                    e.Source = Source.Fallback; e.At = dirOffset + item.Surface.First; e.Count = item.Fallback.Topo.Count; e.Base = dirOffset;
                    e.Xfer = transfers ? xfer : null; e.Check = !forced && !foreign && transfers; e.Forced = forced;
                    _entries.Add(e);
                }
                else
                {
                    ClothFallback.Stop(item);
                    e.Source = Source.Off; e.Xfer = transfers ? xfer : null; e.Check = transfers;
                    _entries.Add(e);
                }

                SetBase(item, dirOffset, 0);
            }

            return any;
        }

        /// <summary>
        /// Lane B201: chooses which cache slot (0 or 1) to write the new update into, never evicting a valid
        /// slot matching <paramref name="keepUpdate"/> (so fetching <c>prev</c> can never overwrite <c>cur</c> in place
        /// even when update numbers reset or wrap).
        /// </summary>
        internal static bool PickSwappedCacheSlot0(Binding item, int actorSlot, int room, uint keepUpdate)
        {
            bool keep0 = item.CacheValid0 && item.CacheUpdate0 == keepUpdate && item.CacheActor0 == actorSlot && item.CacheRoom0 == room;
            bool keep1 = item.CacheValid1 && item.CacheUpdate1 == keepUpdate && item.CacheActor1 == actorSlot && item.CacheRoom1 == room;
            if (keep0 && !keep1) return false;
            if (keep1 && !keep0) return true;
            bool slot0Stale = !item.CacheValid0 || item.CacheActor0 != actorSlot || item.CacheRoom0 != room;
            bool slot1Stale = !item.CacheValid1 || item.CacheActor1 != actorSlot || item.CacheRoom1 != room;
            return slot0Stale || (!slot1Stale && item.CacheUpdate0 < item.CacheUpdate1);
        }

        /// <summary>
        /// Lane B201: evaluates (or reuses cached) high-detail cloth texels for one update and one swapped surface.
        /// Pre-decodes the low-poly segment once and inlines barycentric evaluation, matching
        /// <see cref="Looks.ModelDetail.HighDetailClothRetarget.EvalTriangle"/>.
        /// </summary>
        private Vector4[] EnsureSwappedTexels(
            Binding item,
            int actorSlot,
            uint update,
            uint keepUpdate,
            Frame frame,
            Segment seg,
            Looks.ModelDetail.ClothRetargetMap.TriBind[] binds,
            float[]? hold,
            out int weightedCount)
        {
            int bindCount = binds.Length;
            int room = _roomGeneration;
            if (item.CacheValid0 && item.CacheUpdate0 == update && item.CacheActor0 == actorSlot && item.CacheRoom0 == room && item.CacheTexels0 != null && item.CacheTexels0.Length >= bindCount)
            {
                weightedCount = item.CacheWeighted0;
                return item.CacheTexels0;
            }
            if (item.CacheValid1 && item.CacheUpdate1 == update && item.CacheActor1 == actorSlot && item.CacheRoom1 == room && item.CacheTexels1 != null && item.CacheTexels1.Length >= bindCount)
            {
                weightedCount = item.CacheWeighted1;
                return item.CacheTexels1;
            }
            bool use0 = PickSwappedCacheSlot0(item, actorSlot, room, keepUpdate);
            frame.DecodeSegment(seg, ref _segPosCur, ref _segWtCur);
            Vector4[] dst;
            if (use0)
            {
                if (item.CacheTexels0 == null || item.CacheTexels0.Length < bindCount)
                    item.CacheTexels0 = new Vector4[bindCount];
                dst = item.CacheTexels0;
                weightedCount = EvalSwappedSurface(_segPosCur, _segWtCur, seg.Count, binds, dst, hold);
                item.CacheValid0 = true;
                item.CacheUpdate0 = update;
                item.CacheActor0 = actorSlot;
                item.CacheRoom0 = room;
                item.CacheWeighted0 = weightedCount;
            }
            else
            {
                if (item.CacheTexels1 == null || item.CacheTexels1.Length < bindCount)
                    item.CacheTexels1 = new Vector4[bindCount];
                dst = item.CacheTexels1;
                weightedCount = EvalSwappedSurface(_segPosCur, _segWtCur, seg.Count, binds, dst, hold);
                item.CacheValid1 = true;
                item.CacheUpdate1 = update;
                item.CacheActor1 = actorSlot;
                item.CacheRoom1 = room;
                item.CacheWeighted1 = weightedCount;
            }
            return dst;
        }

        /// <summary>
        /// Pure barycentric transfer for a swapped high-detail cloth surface (testable in EditMode against
        /// <see cref="Looks.ModelDetail.HighDetailClothRetarget.EvalTriangle"/>). Stores <c>w = -1</c> sentinel when
        /// the evaluated point is non-finite so callers can distinguish prev fallback from genuine zero weight.
        /// </summary>
        internal static int EvalSwappedSurface(
            Vector3[] positions,
            float[] weights,
            int segCount,
            Looks.ModelDetail.ClothRetargetMap.TriBind[] binds,
            Vector4[] dst,
            float[]? hold = null)
        {
            int bindCount = binds.Length;
            if (segCount <= 0)
            {
                for (int k = 0; k < bindCount; k++) dst[k] = new Vector4(0f, 0f, 0f, -1f);
                return 0;
            }
            int last = segCount - 1;
            int weighted = 0;
            for (int k = 0; k < bindCount; k++)
            {
                var b = binds[k];
                int ia = b.A < last ? b.A : last;
                int ib = b.B < last ? b.B : last;
                int ic = b.C < last ? b.C : last;
                var qa = positions[ia];
                var qb = positions[ib];
                var qc = positions[ic];
                float w = b.U * weights[ia] + b.V * weights[ib] + b.W * weights[ic];
                // lane B247: a pin of the surface itself (and, half, its neighbours) stays on its own skin
                if (hold != null && k < hold.Length) w *= 1f - hold[k];
                if (w < 0f) w = 0f;
                else if (w > 1f) w = 1f;
                float qx = b.U * qa.x + b.V * qb.x + b.W * qc.x;
                float qy = b.U * qa.y + b.V * qb.y + b.W * qc.y;
                float qz = b.U * qa.z + b.V * qb.z + b.W * qc.z;
                float h = b.H;
                if (h > 1e-5f || h < -1e-5f)
                {
                    float e1x = qb.x - qa.x, e1y = qb.y - qa.y, e1z = qb.z - qa.z;
                    float e2x = qc.x - qa.x, e2y = qc.y - qa.y, e2z = qc.z - qa.z;
                    float cx = e1y * e2z - e1z * e2y;
                    float cy = e1z * e2x - e1x * e2z;
                    float cz = e1x * e2y - e1y * e2x;
                    float lenSq = cx * cx + cy * cy + cz * cz;
                    if (lenSq > 1e-6f)
                    {
                        float s = h / Mathf.Sqrt(lenSq);
                        qx += cx * s;
                        qy += cy * s;
                        qz += cz * s;
                    }
                }
                if (float.IsFinite(qx) && float.IsFinite(qy) && float.IsFinite(qz))
                {
                    if (!float.IsFinite(w))
                    {
                        dst[k] = Vector4.zero;
                    }
                    else
                    {
                        if (w > 0f) weighted++;
                        dst[k] = new Vector4(qx, qy, qz, w);
                    }
                }
                else
                {
                    dst[k] = new Vector4(0f, 0f, 0f, -1f);
                }
            }
            return weighted;
        }

        /// <summary>
        /// Lane B242 (review): whether <see cref="UploadDisplacementGroup"/> can write for <paramref name="group"/> on the character
        /// <paramref name="a"/>: the actor has the bone the group hangs from, and the group has clusters.
        /// </summary>
        private static bool GroupHasBone(Looks.ModelDetail.ClothRetargetMap.DisplacementGroup group, Api.Actor a) =>
            group.LowBoneElement >= 0 && group.LowBoneElement < a.Bones.Count && group.Clusters.Length != 0;

        /// <summary>
        /// Review B246: a mesh swap (a hair variant's plain meshes while its job runs, its draped ones when ready) can hand a
        /// renderer a mesh without the UV channel its cloth surface reads, while the surface still holds the atlas base the
        /// list gave it for the mesh before. The list is built again on the swap's revision, but not on every frame (a paused
        /// game: the base stayed on for frames). The base goes off at the swap, so no frame draws a mesh against an atlas
        /// slot it cannot read; the next list sets it again from the mesh drawn then.
        /// </summary>
        internal static void DropBasesWithoutUvs(ClassicLibrary.Instance model)
        {
            if (model == null || model.Cloth.Count == 0) return;
            var block = _resetBlock ??= new MaterialPropertyBlock();
            foreach (var item in model.Cloth)
            {
                if (item.Base == int.MinValue || item.Renderer == null || HasClothUvs(item)) continue;
                item.Base = int.MinValue;
                item.Mode = 0;
                item.Renderer.GetPropertyBlock(block, item.Submesh);
                block.SetVector(BaseId, Vector4.zero);
                item.Renderer.SetPropertyBlock(block, item.Submesh);
            }
        }

        /// <summary>
        /// Review B246: whether the mesh <paramref name="item"/>'s renderer draws has the UV channel the surface reads
        /// (channel 2 for a hair group, the surface's own otherwise), as <see cref="AuditBinding"/> asks. A renderer
        /// without a mesh is left to the audit (it is not a mesh this decides about).
        /// </summary>
        internal static bool HasClothUvs(Binding item)
        {
            if (item.Renderer == null) return false;
            var mesh = ClothFallback.MeshOf(item.Renderer);
            if (mesh == null) return true;
            int channel = item.DisplacementGroup != null ? 2 : item.Surface.UV;
            return channel < 0 || channel > 7
                || mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0 + channel);
        }

        private int UploadDisplacementGroup(
            Api.Actor a,
            ClassicLibrary.Instance owner,
            bool interp,
            Frame cur,
            Frame prev,
            Looks.ModelDetail.ClothRetargetMap.DisplacementGroup group,
            ref int next,
            ref int segments,
            ref int vertices,
            ref int weighted)
        {
            if (!GroupHasBone(group, a)) return -1;

            bool anySeg = false;
            for (int si = 0; si < group.Segments.Length; si++)
            {
                if (cur.Find(a.Slot, -1, group.Segments[si].LowSurface) >= 0) { anySeg = true; break; }
            }
            if (!anySeg) return -1;

            int baseOffset = next;
            int slotCount = group.Clusters.Length;
            Grow(ref _texels, 2 * (next + slotCount));
            Array.Clear(_texels, 2 * baseOffset, 2 * slotCount);

            Matrix4x4 mCur = StateView3D.GameBone(a, group.LowBoneElement);
            Vector3 bonePosCur = new Vector3(mCur.m03, mCur.m13, mCur.m23);
            if (!Finite(bonePosCur)) bonePosCur = Vector3.zero;
            Quaternion boneRotCur = ExtractRotation(mCur);
            Quaternion invBoneRotCur = Quaternion.Inverse(boneRotCur);

            for (int ciIdx = 0; ciIdx < slotCount; ciIdx++)
            {
                var cluster = group.Clusters[ciIdx];
                Vector3 sumDisp = Vector3.zero;
                float sumWeight = 0f;
                float sumClothW = 0f;
                int activeCount = 0;

                for (int k = 0; k < cluster.SegmentIndices.Length; k++)
                {
                    var seg = group.Segments[cluster.SegmentIndices[k]];
                    int ci = cur.Find(a.Slot, -1, seg.LowSurface);
                    if (ci < 0) continue;
                    _matched[ci] = true;
                    var c = cur.Segments[ci];
                    int count = Math.Min(c.Count, seg.RestInBoneUnity.Length);
                    for (int j = 0; j < count; j++)
                    {
                        float wCur = cur.Weight(c, j);
                        if (wCur <= 0f) continue;
                        Vector3 qCur = cur.Position(c, j);
                        if (!Finite(qCur)) continue;
                        Vector3 refCur = mCur.MultiplyPoint3x4(seg.RestInBoneUnity[j]);
                        Vector3 d = qCur - refCur;
                        // Reject wild outlier vertices (> 6 units) so a transient PS2 spike never jerks the cluster.
                        if (d.sqrMagnitude > 36f) continue;
                        float tipW = j < seg.SlotWeights.Length ? seg.SlotWeights[j] : 1f;
                        float weight = wCur * tipW;
                        sumDisp += d * weight;
                        sumWeight += weight;
                        sumClothW += wCur;
                        activeCount++;
                        weighted++;
                    }
                    segments++;
                    vertices += count;
                }

                Vector3 rawWorld = sumWeight > 1e-5f ? sumDisp / sumWeight : Vector3.zero;
                float avgW = activeCount > 0 ? Mathf.Clamp01(sumClothW / activeCount) : 0f;

                Vector3 growthWorld = mCur.MultiplyVector(cluster.GrowthDirInBoneUnity);
                growthWorld = Finite(growthWorld) && growthWorld.sqrMagnitude > 1e-6f ? growthWorld.normalized : Vector3.up;
                Vector3 shapedWorld = ShapeClusterDisplacement(rawWorld, growthWorld, cluster.MaxDisplacement, cluster.MaxCompression);
                Vector3 targetLocal = invBoneRotCur * shapedWorld;

                var key = ((int)a.Slot, group.LowBoneElement, ciIdx);
                _clusterFilters.TryGetValue(key, out var st);
                // review B185: a slot re-rented to another model instance (pool swap, look or detail switch) starts fresh.
                if (!ClusterFilterKeepsState(st.Initialized, st.Owner, owner)) st = default;
                Vector3 curWorld, prevWorld;
                if (st.Initialized && st.LastUpdate == cur.Update)
                {
                    // Same game update re-uploaded on rebuild/retry: reuse existing filtered pair without double-stepping.
                    curWorld = st.CurWorld;
                    prevWorld = st.PrevWorld;
                }
                else
                {
                    // review B185: several game updates can land between two drawn frames (x2/x4, low fps, hitches);
                    // the filter stays continuous across that gap and steps once per elapsed update.
                    int steps = interp && prev != null && (bonePosCur - st.LastBonePos).sqrMagnitude <= 100f
                        ? ClusterFilterSteps(st.Initialized, st.LastUpdate, cur.Update)
                        : 0;
                    bool snap = steps <= 0;
                    float response = ClusterFilterResponse(cluster.IsUpright ? 0.30f : 0.40f, steps);
                    Vector3 filteredLocal = FilterClusterDisplacement(st.FilteredLocal, targetLocal, snap, response);
                    curWorld = boneRotCur * filteredLocal;
                    prevWorld = snap ? curWorld : st.CurWorld;

                    st.FilteredLocal = filteredLocal;
                    st.CurWorld = curWorld;
                    st.PrevWorld = prevWorld;
                    st.LastBonePos = bonePosCur;
                    st.LastUpdate = cur.Update;
                    st.Initialized = true;
                    st.Owner = owner;
                    _clusterFilters[key] = st;
                }

                int slot = baseOffset + cluster.SlotIndex;
                _texels[2 * slot] = Texel(prevWorld, avgW);
                _texels[2 * slot + 1] = Texel(curWorld, avgW);
            }

            next += slotCount;
            return baseOffset;
        }

        /// <summary>
        /// Lane B185: shapes a cluster's coherent world displacement by guarding against inward collapse toward
        /// the head/bandana along <paramref name="growthWorld"/> and applying C-infinity soft amplitude saturation.
        /// </summary>
        internal static Vector3 ShapeClusterDisplacement(Vector3 rawWorld, Vector3 growthWorld, float maxDisp, float maxCompression)
        {
            if (!Finite(rawWorld) || maxDisp <= 0f) return Vector3.zero;
            float along = Vector3.Dot(rawWorld, growthWorld);
            if (along < -maxCompression)
                rawWorld += growthWorld * (-maxCompression - along);
            float len = rawWorld.magnitude;
            if (len <= 1e-6f) return Vector3.zero;
            float soft = maxDisp * len / (maxDisp + len);
            return rawWorld * (soft / len);
        }

        /// <summary>Review B185: filter state carries over only for the model instance it was filtered for.</summary>
        internal static bool ClusterFilterKeepsState(bool initialized, object stateOwner, object owner) =>
            initialized && ReferenceEquals(stateOwner, owner);

        /// <summary>Largest game-update gap the cluster filter bridges without snapping (x4 at 30 fps and hitches).</summary>
        internal const int MaxClusterFilterGap = 8;

        /// <summary>
        /// Review B185: game updates elapsed since the filter last stepped, or 0 to snap (never stepped, clock went
        /// back, or a gap longer than <see cref="MaxClusterFilterGap"/>).
        /// </summary>
        internal static int ClusterFilterSteps(bool initialized, uint lastUpdate, uint currentUpdate)
        {
            if (!initialized || currentUpdate <= lastUpdate) return 0;
            uint gap = currentUpdate - lastUpdate;
            return gap <= MaxClusterFilterGap ? (int)gap : 0;
        }

        /// <summary>Review B185: a per-update smoothing response compounded over <paramref name="steps"/> updates.</summary>
        internal static float ClusterFilterResponse(float perUpdate, int steps)
        {
            float r = Mathf.Clamp01(perUpdate);
            return steps <= 1 ? r : 1f - Mathf.Pow(1f - r, steps);
        }

        /// <summary>
        /// Lane B185: game-update-stepped exponential smoothing in head-local space, snapping cleanly on cuts/teleports.
        /// </summary>
        internal static Vector3 FilterClusterDisplacement(Vector3 previousLocal, Vector3 targetLocal, bool snap, float response)
        {
            if (snap) return targetLocal;
            return Vector3.Lerp(previousLocal, targetLocal, Mathf.Clamp01(response));
        }

        private static Quaternion ExtractRotation(in Matrix4x4 m)
        {
            Vector3 fwd = new Vector3(m.m02, m.m12, m.m22);
            Vector3 up = new Vector3(m.m01, m.m11, m.m21);
            if (!Finite(fwd) || !Finite(up) || fwd.sqrMagnitude < 1e-8f || up.sqrMagnitude < 1e-8f)
                return Quaternion.identity;
            fwd.Normalize();
            up.Normalize();
            if (Vector3.Cross(fwd, up).sqrMagnitude < 1e-6f)
                return Quaternion.identity;
            return Quaternion.LookRotation(fwd, up);
        }

        /// <summary>
        /// For the checks (<c>--selftest-pose</c>): character <paramref name="slot"/>'s cloth surfaces against the
        /// last frame shown, and the frame's segments for it (allocates).
        /// </summary>
        internal void Describe(int slot, ClassicLibrary.Instance model, System.Text.StringBuilder sb, bool list = true)
        {
            bool full = list;
            var frame = _last;
            int matched = 0;
            var missing = new System.Text.StringBuilder();
            foreach (var item in model.Cloth)
            {
                if (frame != null && frame.Find(slot, item.Instance, item.Surface) >= 0) { matched++; continue; }
                missing.Append($" {item.Surface.Model}/{item.Surface.Piece}x{item.Surface.Count}");
            }
            sb.Append($"{matched} of {model.Cloth.Count} surface(s) matched");
            if (full && missing.Length != 0) sb.Append(" (unmatched model/piece x vertices:").Append(missing).Append(')');
            if (frame == null) { sb.Append("; no cloth frame"); return; }
            int segments = 0, empty = 0, weighted = 0;
            var seen = new System.Text.StringBuilder();
            foreach (var x in frame.Segments)
            {
                if (x.Actor != slot) continue;
                segments++;
                if (x.Count == 0) empty++;
                for (int i = 0; i < x.Count; i++) if (frame.Weight(x, i) > 0) weighted++;
                if (segments <= 24) seen.Append($" {x.Instance}:{x.Model}/{x.Piece}x{x.Count}of{x.MeshVertices}");
            }
            sb.Append($"; frame {frame.Update}: {segments} segment(s), {empty} with no vertices, {weighted} simulated vertices");
            if (full && segments != 0) sb.Append(" (instance:model/piece x cloth vertices of mesh vertices:").Append(seen).Append(')');
        }
        private Frame _last, _lastPrev;
        private bool _lastLate;

        /// <summary>
        /// Lane B173: reads one simulated PS2 cloth vertex of actor <paramref name="slot"/> in world space, blended
        /// between the last two cloth frames at <paramref name="alpha"/>, for <c>ClothMode.Game</c> chains on a
        /// replacement model. Zero allocations.
        /// </summary>
        internal bool TrySamplePoint(int slot, int ps2Model, int ps2Piece, int vertexIndex, float alpha,
            out Vector3 worldPos, out float weight)
        {
            worldPos = default;
            weight = 0f;
            var cur = _last;
            if (cur == null || !cur.Valid || vertexIndex < 0) return false;
            int ci = -1;
            for (int i = 0; i < cur.Segments.Count; i++)
            {
                var s = cur.Segments[i];
                if (s.Actor == slot && s.Model == ps2Model && s.Piece == ps2Piece && vertexIndex < s.Count)
                { ci = i; break; }
            }
            if (ci < 0) return false;
            var c = cur.Segments[ci];
            Vector3 q = cur.Position(c, vertexIndex);
            float w = cur.Weight(c, vertexIndex);
            if (!Finite(q) || float.IsNaN(w) || float.IsInfinity(w)) return false;
            var prev = _lastPrev;
            if (prev != null && prev.Valid && alpha < 1f)
            {
                for (int i = 0; i < prev.Segments.Count; i++)
                {
                    var ps = prev.Segments[i];
                    if (ps.Actor == slot && ps.Model == ps2Model && ps.Piece == ps2Piece && ps.Count == c.Count)
                    {
                        Vector3 pq = prev.Position(ps, vertexIndex);
                        float pw = prev.Weight(ps, vertexIndex);
                        if (Finite(pq) && !float.IsNaN(pw) && !float.IsInfinity(pw))
                        {
                            float t = Mathf.Clamp01(alpha);
                            q = Vector3.Lerp(pq, q, t);
                            w = Mathf.Lerp(pw, w, t);
                        }
                        break;
                    }
                }
            }
            worldPos = q;
            weight = w;
            return true;
        }

        /// <summary>
        /// Lane B173: samples the weighted average world-space motion of actor <paramref name="slot"/>'s simulated PS2
        /// cloth vertices between the last two frames (for auto-bound <c>ClothMode.Game</c> chains without explicit
        /// vertex tables). False when the actor has no simulated cloth segments in the current frame. Zero allocations.
        /// </summary>
        internal bool TrySampleActorClothMotion(int slot, float alpha, out Vector3 deltaWorld, out float maxMove)
        {
            deltaWorld = Vector3.zero;
            maxMove = 0f;
            var cur = _last;
            var prev = _lastPrev;
            if (cur == null || !cur.Valid || prev == null || !prev.Valid) return false;
            Vector3 sum = Vector3.zero;
            float totalW = 0f;
            bool anySeg = false;
            for (int i = 0; i < cur.Segments.Count; i++)
            {
                var c = cur.Segments[i];
                if (c.Actor != slot || c.Count == 0) continue;
                anySeg = true;
                int pi = -1;
                for (int j = 0; j < prev.Segments.Count; j++)
                {
                    var p = prev.Segments[j];
                    if (p.Actor == slot && p.Instance == c.Instance && p.Model == c.Model && p.Piece == c.Piece && p.Count == c.Count)
                    { pi = j; break; }
                }
                if (pi < 0) continue;
                var ps = prev.Segments[pi];
                int step = Math.Max(1, c.Count / 16);
                for (int k = 0; k < c.Count; k += step)
                {
                    float w = cur.Weight(c, k);
                    if (w <= 0f || float.IsNaN(w) || float.IsInfinity(w)) continue;
                    Vector3 q = cur.Position(c, k);
                    Vector3 pq = prev.Position(ps, k);
                    if (!Finite(q) || !Finite(pq)) continue;
                    Vector3 d = q - pq;
                    float m = d.magnitude;
                    if (m > 20f) continue; // ignore warp/cut jumps
                    sum += d * w;
                    totalW += w;
                    if (m > maxMove) maxMove = m;
                }
            }
            if (!anySeg) return false;
            if (totalW > 1e-5f) deltaWorld = sum / totalW;
            return true;
        }

        /// <summary>Per-update cloth summary for one actor (diagnostic trace).</summary>
        internal void TraceActor(int slot, ClassicLibrary.Instance model, Vector3 actorPos, System.Text.StringBuilder sb)
        {
            var cur = _last;
            var prev = _lastPrev;
            sb.Append($"late={(_lastLate ? 1 : 0)} cur={(cur != null ? cur.Update.ToString() : "none")} prev={(prev != null ? prev.Update.ToString() : "none")}");
            if (cur == null) return;
            foreach (var item in model.Cloth)
            {
                var s = item.Surface;
                int ci = cur.Find(slot, item.Instance, s);
                int pi = prev?.Find(slot, item.Instance, s) ?? -1;
                sb.Append($" | surf({item.Instance}:{s.Model}/{s.Piece}x{s.Count} base={item.Base})=");
                if (ci < 0) { sb.Append("UNMATCHED"); continue; }
                var c = cur.Segments[ci];
                int wPos = 0, wZero = 0, nonFin = 0;
                float maxDist = 0, maxJump = 0;
                Vector3 cmin = new(float.MaxValue, float.MaxValue, float.MaxValue), cmax = new(float.MinValue, float.MinValue, float.MinValue);
                var p = pi >= 0 ? prev.Segments[pi] : default;
                for (int i = 0; i < c.Count; i++)
                {
                    var q = cur.Position(c, i);
                    float w = cur.Weight(c, i);
                    if (!Finite(q) || float.IsNaN(w) || float.IsInfinity(w)) { nonFin++; continue; }
                    if (w > 0)
                    {
                        wPos++;
                        cmin = Vector3.Min(cmin, q);
                        cmax = Vector3.Max(cmax, q);
                        float d = Vector3.Distance(q, actorPos);
                        if (d > maxDist) maxDist = d;
                        if (pi >= 0)
                        {
                            var o = prev.Position(p, i);
                            float ow = prev.Weight(p, i);
                            if (Finite(o) && ow > 0) maxJump = Mathf.Max(maxJump, Vector3.Distance(q, o));
                        }
                    }
                    else wZero++;
                }
                var tPos = item.Renderer.transform.position;
                var b = item.Renderer.bounds;
                if (wPos == 0) { cmin = Vector3.zero; cmax = Vector3.zero; }
                sb.Append($"ok(w>0:{wPos},w0:{wZero},nan:{nonFin},prev:{(pi >= 0 ? 1 : 0)},dRoot:{maxDist:F2},jump:{maxJump:F2},t:{tPos:F2},bSize:{b.size.magnitude:F2},cMin:{cmin:F2},cMax:{cmax:F2})");
            }
        }

        /// <summary>
        /// Lane B188 diagnostic audit: simulates <c>ClassicSurface.hlsl</c>'s cloth lookup for every active actor's
        /// live mesh, live <c>MaterialPropertyBlock</c> (<c>_ClothBase</c>), and current <c>_texels</c> atlas.
        /// Returns null when all active cloth bindings are in-bounds and near their actor; otherwise describes the first mismatch.
        /// </summary>
        internal string AuditBindings(StateView3D world, GameStateView view)
        {
            if (!Enabled || view.Current == null) return null;
            float alpha = view.Cut ? 1f : view.Alpha;
            var uvs = new List<Vector4>(512);
            var tris = new List<int>(1024);
            var seen = new HashSet<int>();
            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                var model = world.ActorModel(a.Slot);
                var root = world.ActorRoot(a.Slot);
                if (model == null || root == null || !root.gameObject.activeInHierarchy || root.gameObject.layer != 0) continue;
                Vector3 rootPos = root.position;
                bool swapped = world.IsModelSwapped(a.Slot);
                string label = $"{a.Model}#{a.Slot}";
                foreach (var item in model.Cloth)
                {
                    string issue = AuditBinding(item, label, rootPos, _texture != null ? _texels : null, _lastNext, alpha, swapped, _block, uvs, tris, seen);
                    if (issue != null) return issue;
                }
            }
            return null;
        }

        internal static string AuditBinding(
            Binding item,
            string actorLabel,
            Vector3 rootPos,
            Vector4[] texels,
            int liveCount,
            float alpha,
            bool swapped,
            MaterialPropertyBlock block,
            List<Vector4> uvs,
            List<int> tris,
            HashSet<int> seen)
        {
            if (item.Renderer == null || !item.Renderer.enabled || !item.Renderer.gameObject.activeInHierarchy) return null;
            item.Renderer.GetPropertyBlock(block, item.Submesh);
            Vector4 cb = block.GetVector(BaseId);
            if (cb.y <= 0.5f) return null;
            if (texels == null || liveCount <= 0)
                return $"{actorLabel} sub {item.Submesh}: _ClothBase active ({cb}) but atlas empty (liveCount={liveCount})";
            Mesh mesh = item.Renderer is SkinnedMeshRenderer smr
                ? smr.sharedMesh
                : (item.Renderer.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null);
            if (mesh == null) return $"{actorLabel} sub {item.Submesh}: null mesh on cloth binding";
            if (item.Submesh < 0 || item.Submesh >= mesh.subMeshCount)
                return $"{actorLabel} sub {item.Submesh}: submesh out of range ({mesh.subMeshCount})";
            int uvCh = item.DisplacementGroup != null ? 2 : item.Surface.UV;
            uvs.Clear();
            mesh.GetUVs(uvCh, uvs);
            if (uvs.Count != mesh.vertexCount)
                return $"{actorLabel} {mesh.name} sub {item.Submesh}: missing cloth UV channel {uvCh} (count={uvs.Count}, verts={mesh.vertexCount})";
            tris.Clear();
            mesh.GetTriangles(tris, item.Submesh);
            seen.Clear();
            bool disp = cb.z > 0.5f;
            for (int t = 0; t < tris.Count; t++)
            {
                int vi = tris[t];
                if (!seen.Add(vi)) continue;
                int idx = (int)(cb.x + Mathf.Round(uvs[vi].x));
                int n = 2 * idx;
                if (n < 0 || n + 1 >= texels.Length || idx >= liveCount)
                    return $"{actorLabel} {mesh.name} sub {item.Submesh} v{vi}: cloth texel idx={idx} out of live range [0,{liveCount}) (cb={cb}, uv.x={uvs[vi].x:F2}, itemBase={item.Base})";
                Vector4 ta = texels[n];
                Vector4 tb = texels[n + 1];
                Vector4 c = Vector4.Lerp(ta, tb, alpha);
                float w = Mathf.Clamp01(c.w);
                if (disp) w *= Mathf.Clamp01(uvs[vi].y);
                if (w <= 0.01f) continue;
                Vector3 p = new Vector3(c.x, c.y, c.z);
                if (!Finite(p))
                    return $"{actorLabel} {mesh.name} sub {item.Submesh} v{vi}: non-finite cloth texel {c}";
                if (!disp)
                {
                    float dist = Vector3.Distance(p, rootPos);
                    if (dist > 80f)
                        return $"{actorLabel} {mesh.name} sub {item.Submesh} v{vi}: cloth world pos {p} is {dist:F1}u from actor root {rootPos} (w={w:F2}, cb={cb}, uv.x={uvs[vi].x:F2}, itemBase={item.Base}, swapped={swapped})";
                }
                else if (p.magnitude > 15f)
                {
                    return $"{actorLabel} {mesh.name} sub {item.Submesh} v{vi}: cloth disp {p} len={p.magnitude:F1}u (w={w:F2}, cb={cb})";
                }
            }
            return null;
        }

        private static Vector4 Texel(Vector3 p, float w) => Finite(p) && !float.IsNaN(w) && !float.IsInfinity(w) ? new Vector4(p.x, p.y, p.z, w) : Vector4.zero;
        private static bool Finite(Vector3 p) => !float.IsNaN(p.x + p.y + p.z) && !float.IsInfinity(p.x + p.y + p.z);

        /// <summary>Lane B247: for the checks (<c>--pose-garments</c>), the atlas as it stands.</summary>
        internal Vector4[] TexelsForCheck => _texels;
        /// <summary>Lane B247: the renderer property that says how a surface is drawn (<see cref="SetBase"/>).</summary>
        internal static int BaseProperty => BaseId;

        /// <summary>
        /// Lane B247: for the checks, what the built list has driving each of <paramref name="model"/>'s surfaces (the
        /// driver and the base the renderer was given), as <c>[sub S piece x count Source base B]</c>.
        /// </summary>
        internal void DescribeSources(ClassicLibrary.Instance model, System.Text.StringBuilder sb)
        {
            foreach (var e in _entries)
            {
                if (e.Model != model) continue;
                sb.Append(" [sub ").Append(e.Item.Submesh).Append(' ').Append(e.Item.Surface.Piece).Append("x").Append(e.Item.Surface.Count)
                  .Append(' ').Append(e.Source).Append(" base ").Append(e.Base);
                // lane B534: for a C# cloth surface, the body it collides with and how deep its free slots are in it now
                if (e.Source == Source.Fallback && e.Item.Fallback is { } st)
                {
                    CompleteStep();
                    ClothFallbackJob.ReadState(st, skin: true);
                    var caps = ClothFallbackJob.CapsulesOf(st);
                    sb.Append(" caps ").Append(ClothFallback.ActiveCapsules(st)).Append('/').Append(st.Capsules.Length)
                      .Append(" live ").Append(caps.Length)
                      .Append(st.Running ? " run" : " stop")
                      .Append(" deep ").Append(ClothFallback.Deepest(st, caps).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
                      .Append(ClothFallback.Describe(st));
                }
                sb.Append(']');
            }
        }
        /// <summary>
        /// Lane B534 (self-test): adds each C# cloth surface's hang angle now (<see cref="ClothFallback.Hang"/>) to
        /// <paramref name="into"/>, keyed by submesh, and (review B534, with <paramref name="depth"/>) how deep its
        /// deepest free slot is in its body (<see cref="ClothFallbackJob.Deepest"/>). Waits for the step in flight, so
        /// only self-tests call it.
        /// </summary>
        internal void SampleHangs(ClassicLibrary.Instance model, IDictionary<int, List<float>> into,
            IDictionary<int, List<float>>? depth = null)
        {
            foreach (var e in _entries)
            {
                // only a surface stepping now: a stopped one (culled, or not started) keeps stale positions
                if (e.Model != model || e.Source != Source.Fallback || e.Item.Fallback is not { Running: true } st) continue;
                CompleteStep();
                ClothFallbackJob.ReadState(st, skin: false);
                float hang = ClothFallback.Hang(st);
                if (hang < 0f) continue;
                if (!into.TryGetValue(e.Item.Submesh, out var list)) into[e.Item.Submesh] = list = new List<float>(256);
                list.Add(hang);
                // review B534: the deepest free slot's share of its body's radius, as posed for this step
                if (depth != null)
                {
                    if (!depth.TryGetValue(e.Item.Submesh, out var deep)) depth[e.Item.Submesh] = deep = new List<float>(256);
                    deep.Add(ClothFallbackJob.Deepest(st));
                }
            }
        }
        public void Dispose() { CompleteStep(); _clusterFilters.Clear(); _fallback.Clear(); _entries.Clear(); _keys.Clear(); ClothFallbackJob.Dispose(); if (_texture) Free(_texture); }
    }
}
