// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/EffectDrawView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: upload one kept mesh; submit ordered RenderGraph draws.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    public sealed partial class EffectDrawView : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Vertex
        {
            public Vector3 Position;
            public Color Colour;
            public Vector2 Uv;
            public Vertex(Vector3 position, Color colour, Vector2 uv) { Position = position; Colour = colour; Uv = uv; }
            internal static readonly VertexAttributeDescriptor[] Layout = {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2)
            };
        }

        internal readonly Frame Capture = new();
        private byte[] _bytes = new byte[512 * 1024];
        private readonly EffectOwners _owners = new();
        // Lane R1: the recreated effects' owner word of each draw (ffxu_fx_draw_owners).
        private byte[] _fxOwners = new byte[1024];
        private int _fxOwnersLength;
        private bool FxOwned => _fxOwnersLength >= 4 && U32(_fxOwners, 0) == Capture.Draws.Count;
        /// <summary>Lane R1, for the checks: the stable effect id of a draw of the capture, or null.</summary>
        internal string IdOf(int draw) => _owners.IdAt(draw, _level);
        // lane B197: IdOf as one delegate for the per-draw replacements (made once, not a frame)
        private Func<int, string> _idOfFn;
        // lane B248 review / B261: the vertices a draw gained since the update before, held back one update
        private readonly GrowthHold _growth = new();
        private int _growthAppliedRevision = -1;
        private uint _growthAppliedUpdate;
        // lane B331: track the (Revision, lookRevision) for which EffectReplacements.CaptureDraws ran so AtOneTake and
        // Build share one per-capture filter pass without running it twice
        private int _drawFilterRevision = -1;
        private int _drawFilterLookRevision = -1;
        private void EnsureDrawFiltersCaptured()
        {
            if (_drawFilterRevision == Revision && _drawFilterLookRevision == _lookRevision) return;
            _drawFilterRevision = Revision;
            _drawFilterLookRevision = _lookRevision;
            Remaster.EffectReplacements.CaptureDraws(Capture, _idOfFn ??= IdOf, _level);
        }
        /// <summary>Lane B248 review: draws of the shown capture drawn without the vertices they gained this update.</summary>
        internal int GrowthHeld => _growth.Held;
        /// <summary>Lane B296: draws of the shown capture the quad-by-quad exception drew whole (indices into its draws).</summary>
        internal IReadOnlyList<int> GrowthPaired => _growth.PairedDraws;
        /// <summary>Lane B393: draws of the shown capture the carried-quad exception drew whole (indices into its draws).</summary>
        internal IReadOnlyList<int> GrowthCarried => _growth.CarriedDraws;

        private void ApplyGrowthHold()
        {
            _growth.Apply(Capture);
            _growthAppliedRevision = Revision;
            _growthAppliedUpdate = Capture.Update;
        }

        private void ResetGrowthHold()
        {
            _growth.Reset();
            _growthAppliedRevision = -1;
            _growthAppliedUpdate = 0;
            _drawFilterRevision = -1;
            _drawFilterLookRevision = -1;
        }
        /// <summary>Lane R8/B93: the shown capture's draws of the game's underwater overlay (listed + found by kind).</summary>
        internal int UnderwaterDraws { get; private set; }
        /// <summary>Lane B93: the shown capture's draws matched by the static list (<see cref="Looks.Underwater.UnderwaterSense.Overlays"/>) only.</summary>
        internal int ListedUnderwaterDraws { get; private set; }
        private bool _underwaterReplaces, _underwaterWet;
        internal uint FxOwner(int draw) => _fxOwnersLength >= 8 + 4 * draw && U32(_fxOwners, 0) == Capture.Draws.Count ? U32(_fxOwners, 4 + 4 * draw) : 0;
        private static int _frameBufferLogged;
        // One line per run: the UVs a FrameBuffer draw actually carries, so a shifted sample can be told from a flip.
        private static void NoteFrameBuffer(Frame frame, Draw d)
        {
            int visible = d.VisibleVertices;
            if (_frameBufferLogged >= 3 || visible <= 0) return;
            float minU = float.MaxValue, minV = float.MaxValue, maxU = float.MinValue, maxV = float.MinValue;
            int n = Math.Min(d.First + visible, frame.Uvs.Length);
            for (int i = d.First; i < n; i++)
            {
                var uv = frame.Uvs[i];
                if (uv.x < minU) minU = uv.x;
                if (uv.y < minV) minV = uv.y;
                if (uv.x > maxU) maxU = uv.x;
                if (uv.y > maxV) maxV = uv.y;
            }
            _frameBufferLogged++;
            Debug.Log($"ffx framebuffer uv: pass {d.Pass} verts {visible} u {minU:F3}..{maxU:F3} v {minV:F3}..{maxV:F3}");
        }
        /// <summary>
        /// Lane R1: called once the capture to show is chosen, before its draws are gone through. The game's events
        /// are taken again here: every event whose effect is in this capture has fired by now, while the poll at the
        /// frame's start may have come before it (the game runs on beside the frame).
        /// </summary>
        internal Action<FfxGame, Snapshot> CaptureChosen;
        /// <summary>Lane R1, for the checks: draws shown of a footstep or death the replacements had not been offered yet (always 0: the events are polled when the capture is chosen).</summary>
        internal long FxEarlyDraws { get; private set; }
        /// <summary>Lane R1, for the checks: captures exchanged for the newest one with owners, and captures shown without owners.</summary>
        internal int FxOwnerRetakes { get; private set; }
        internal int FxOwnerMisses { get; private set; }
        private readonly Dictionary<string, Texture2D> _textures = new(64);
        private readonly Dictionary<string, (Task<TextureResult> Work, int Attempts, uint Retry)> _loads = new(32);
        private readonly Dictionary<(string Texture, Look State, bool Linear), Material> _materials = new(128);
        private readonly List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> _parts = new(256);
        private readonly HashSet<string> _shownIds = new(128), _shownTextures = new(64);
        // Lane B527: effect textures of the capture being shown (or incoming) that have not landed yet, so a room's
        // first frames are not drawn without them (the water flash). Populated by Build for every textured draw whose
        // material could not be made, and by PrefetchIncoming for the incoming room before it is revealed.
        private readonly HashSet<string> _missingTextures = new(32);
        private readonly List<string> _landedScratch = new(32);
        private string _prefetchLevel = "";
        private uint _prefetchUpdate = uint.MaxValue;
        private bool _prefetchSaw;
        // an animated effect texture and its requested sibling frames, so the first frames can decode them all
        private readonly Dictionary<string, List<string>> _textureFamilies = new(8);
        private readonly Dictionary<string, HashSet<string>> _textureFamilyMembers = new(8);
        private readonly HashSet<string> _syncDecodeFailed = new(32);
        private readonly Dictionary<string, int> _immediateAttempts = new(32);
        // the game handed to Build (Ticks set it, test builds leave it null): a missing effect texture may be
        // decoded on this thread while a capture is built, instead of popping in one update later
        private FfxGame _buildGame;
        // Lane B527 review: the synchronous decode budget is per drawn frame, not per call site, so warming the
        // sequence families and building the capture in one frame share one deadline (12 ms, not 24 ms).
        internal const double SyncDecodeBudgetSeconds = 0.012;
        private const double SynchronousTextureDecodeBudgetSeconds = SyncDecodeBudgetSeconds;
        private bool _frameDecodeActive;
        private double _frameDecodeDeadline;
        internal double FrameDecodeDeadline(double now)
        {
            if (!_frameDecodeActive) { _frameDecodeActive = true; _frameDecodeDeadline = now + SyncDecodeBudgetSeconds; }
            return _frameDecodeDeadline;
        }
        // bounds on the remembered sequence families and sync-decode failures, so a long session cannot grow them without limit
        internal const int MaxFamilyFrames = 64;
        private const int MaxFamilies = 32;
        private const int MaxSyncDecodeFailures = 256;
        private readonly Shader _shader = Resources.Load<Shader>("ClassicEffect");
        private readonly Mesh _mesh = new Mesh { name = "FFX FXDR" };
        private int[] _indices = new int[InitialIndices];
        private long _seen = -1;
        private string _level;
        private bool _pending, _waitingRestore;
        private int _lookRevision = Looks.LiveLook.Revision;

        /// <summary>Lane B129: how <see cref="EffectDrawView"/> handles frames right after window restore while waiting for the first fresh shown VFX capture.</summary>
        internal enum RestoreAction { Normal, Hold, ClearForNewRoom, RefreshNow }
        internal static RestoreAction PlanRestore(bool restorePending, bool wasWaiting, bool levelChanged)
        {
            if (restorePending) return levelChanged ? RestoreAction.ClearForNewRoom : RestoreAction.Hold;
            return wasWaiting ? RestoreAction.RefreshNow : RestoreAction.Normal;
        }
        internal int Revision { get; private set; }
        internal (int Draws, int Textured, uint Update) Shown { get; private set; }
        internal HashSet<string> Ids => _shownIds;
        internal int TextureCount => _shownTextures.Count;
        // Per pass: whether a draw of it samples the frame copy (FrameBuffer; the DTT pass),
        // or clears depth (PersZClear / ZClear, isolated on a scratch depth copy in EffectRenderPasses).
        internal readonly bool[] NeedsCopy = new bool[PassAfterPost + 1];
        internal readonly bool[] HasDepthClear = new bool[PassAfterPost + 1];
        // Lane B354: lazy 512x512 Render World To Texture ("RWTT") target for ground-shatter battle moves.
        internal readonly RwttTarget Rwtt = new();
        internal bool NeedsRwttRender => Rwtt.NeedsRender;
        private bool _rwttInBattle;
        private int _rwttScreenW, _rwttScreenH;
        private float _rwttRenderScale;
        private readonly List<(string Texture, Look State, bool Linear)> _rwttMatKeys = new(4);

        /// <summary>
        /// Drops cached effect materials after a look toggle. The frame's build runs next and creates the ones the
        /// current look draws, so a material still in use this frame is the new one, not a destroyed one.
        /// </summary>
        private void ReleaseOffLookMaterials()
        {
            if (_materials.Count == 0) return;
            _rwttMatKeys.Clear();
            foreach (var kv in _materials) _rwttMatKeys.Add(kv.Key);
            for (int i = 0; i < _rwttMatKeys.Count; i++)
            {
                var key = _rwttMatKeys[i];
                if (_materials.TryGetValue(key, out var m) && m != null) CoreUtils.Destroy(m);
                _materials.Remove(key);
            }
            _rwttMatKeys.Clear();
        }

        internal void ReleaseRwtt(bool clearState)
        {
            if (_materials.Count > 0)
            {
                _rwttMatKeys.Clear();
                foreach (var kv in _materials)
                    if (kv.Key.Texture == RwttTextureName) _rwttMatKeys.Add(kv.Key);
                for (int i = 0; i < _rwttMatKeys.Count; i++)
                {
                    var key = _rwttMatKeys[i];
                    CoreUtils.Destroy(_materials[key]);
                    _materials.Remove(key);
                }
                _rwttMatKeys.Clear();
            }
            Rwtt.Release(clearState);
        }
        internal static readonly bool KeepUnset = GameSettings.Flag("keep-unset-colours");
        // lane B271 (developer flag): --fx-skip=TEXT leaves out every draw whose texture name contains TEXT
        private static readonly string? FxSkip = GameSettings.Arg("fx-skip") is { Length: > 0 } s ? s : null;
        /// <summary>Lane B503 (DecalFlickerSelfTest): the contrast probe holds every effect draw back for one
        /// frame to get a wall-alone picture at the same pose — <c>fx-skip</c>'s all-draws form, set per frame
        /// by the selftest around a grab.</summary>
        internal static bool TestHide;
        /// <summary>Lane B588 follow-up (e): a showcase clip under <c>--showcase-clean</c> leaves out the battle's
        /// turn ring (<see cref="ShowcaseMath.IsTurnRing"/>); set and cleared by <c>ShowcaseClip</c> only.</summary>
        internal static bool HideTurnRing;
        private static readonly bool Disabled = Environment.GetEnvironmentVariable("FFX_NO_VFX") != null;
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        private byte[] _topologies = new byte[256];
        private static readonly int TexPropId = Shader.PropertyToID("_Tex");

        internal EffectDrawView() { _mesh.MarkDynamic(); _atMesh.MarkDynamic(); }

        /// <summary>
        /// Lane B27: the update whose capture is drawn. Updates come in bursts above 1× (two between drawn frames, then
        /// none), so the capture steps one update a drawn frame, at most one behind the newest, instead of jumping to
        /// the newest: every effect texture frame is shown where the display keeps up with the game. At 1× it is the
        /// newest, as before.
        /// </summary>
        private UpdateCursor _cursor = UpdateCursor.Start;
        private long _wanted = -1;
        /// <summary>Lane B27, for the checks: the update drawn and the newest when it was chosen.</summary>
        internal (long Drawn, long Newest) Cursor => (_cursor.Shown, _newest);
        private long _newest = -1;
        /// <summary>Lane B27: <c>--no-frame-cursor</c> draws the newest capture each frame (the old way, for the before clip).</summary>
        internal static bool NoCursor = GameSettings.Flag("no-frame-cursor");

        /// <summary>Lane B27: the effects' geometry moved between captures (positions and colours, not UVs); at every speed
        /// since lane B36.</summary>
        private readonly EffectBlend _blend = new();
        private int _usedIndices;
        // the blend last uploaded: a frame at the same moment (alpha held at 1 until the next update) uploads nothing
        private float _uploadedAlpha = -1;
        /// <summary>Lane B27: <c>--no-fx-blend</c> draws each capture's geometry as it is (the old way).</summary>
        internal static bool NoBlend = GameSettings.Flag("no-fx-blend");
        /// <summary>
        /// Lane B36: <c>--no-smooth-3d</c> blends the effects above 1× only, as lane B27 did (the before clip): at 1× each
        /// capture is drawn as it is, so every effect steps at the game's update rate.
        /// </summary>
        internal static bool NoSmooth = GameSettings.Flag("no-smooth-3d");
        /// <summary>Lane B36: whether the effects' geometry is blended at <paramref name="speed"/>: at every speed, unless
        /// switched off (<see cref="NoBlend"/>), or 1× and below with <see cref="NoSmooth"/>.</summary>
        internal static bool Blends(double speed) => !NoBlend && (!NoSmooth || UpdateCursor.Steps(speed));
        /// <summary>
        /// Lane B36: a particle of a matched draw any of whose vertices moves further than this in one update (times the
        /// ticks it folds, <see cref="GameStateView.Span"/>: 1 at 1×) is a jump, not motion: the characters' warp limit. Baaj's underwater motes move 3-6 units an update and jump about 170 when
        /// the game respawns one into the same draw; the map objects' looser 200 drew those jumps as a slide over 4 frames.
        /// </summary>
        internal const float WarpDistance = GameStateView.WarpDistance;
        /// <summary>Lane B27, for the checks: draws of the shown capture blended from the one before.</summary>
        internal int Blended => _blend.Blending ? _blend.Matched : 0;
        /// <summary>Lane B479: vertices of the last kept capture not blended from because no drawn primitive uses them.</summary>
        internal int UnwrittenWithheld => _blend.UnwrittenWithheld;
        /// <summary>Lane B27, for the checks: the positions drawn this frame (the blend's while blending, else the capture's).</summary>
        internal Vector3[] DrawnPositions
        {
            get
            {
                // as ClassicEffect draws them: lerp(start, capture, weight) while blending (a check's copy; not drawn)
                if (!_blend.Blending || !_startsUploaded) return Capture.Positions;
                float t = BlendWeight;
                Grow(ref _drawnForChecks, Capture.VertexCount);
                for (int i = 0; i < Capture.VertexCount; i++)
                    _drawnForChecks[i] = t >= 1 ? Capture.Positions[i] : Vector3.LerpUnclamped(_blend.StartPositions[i], Capture.Positions[i], t);
                return _drawnForChecks;
            }
        }
        private Vector3[] _drawnForChecks = new Vector3[1024];
        /// <summary>Lane B27, for the checks: what the last Tick did (0 nothing, 1 the blend moved, 2 a capture read and built,
        /// 3 the same capture read again), and how many times it read a capture that was already shown.</summary>
        internal int LastPath { get; private set; }
        internal int Rereads { get; private set; }

        /// <summary>
        /// One drawn frame. <paramref name="alpha"/> is where between the last two game updates this frame is (the
        /// characters' blend) and <paramref name="speed"/> the speed the game runs at: the capture's geometry is blended
        /// from the capture shown before it by <paramref name="alpha"/> (<see cref="Blends"/>), a particle that moved more
        /// than <see cref="WarpDistance"/> times <paramref name="span"/> excepted.
        /// </summary>
        internal void Tick(FfxGame game, Snapshot state, long decoded, TextureFetcher fetch, float alpha = 1, double speed = 1, float span = 1)
        {
            if (Disabled || !_shader) return;
            long probe = BenchProbe.Begin();
            try { TickCapture(game, state, decoded, fetch, alpha, speed, span); }
            finally { BenchProbe.End("fx.tick", probe); }
        }

        private void TickCapture(FfxGame game, Snapshot state, long decoded, TextureFetcher fetch, float alpha, double speed, float span)
        {
            _frameDecodeActive = false;
            bool levelChanged = _level != state.World.Level;
            var restore = PlanRestore(!game.HiddenRestoreReady, _waitingRestore, levelChanged);
            if (restore == RestoreAction.ClearForNewRoom)
            {
                // nothing of the room before is drawn while the new room's first capture is awaited; _level is left as
                // it was, so the frame that resumes still sees the room change (cursor, blend, always-1x and wet state)
                _waitingRestore = true;
                _seen = -1;
                _parts.Clear(); _shownIds.Clear(); _shownTextures.Clear(); _missingTextures.Clear();
                Array.Clear(NeedsCopy, 0, NeedsCopy.Length); Array.Clear(HasDepthClear, 0, HasDepthClear.Length);
                _cursor.Reset(); _blend.Reset(); ResetGrowthHold();
                ReleaseRwtt(clearState: true);
                _rwttInBattle = false;
                FlickerReset();
                AtOneReset();
                Shown = (0, 0, 0);
                return;
            }
            if (restore == RestoreAction.Hold)
            {
                _waitingRestore = true;
                return;
            }
            if (restore == RestoreAction.RefreshNow)
            {
                _waitingRestore = false;
                _seen = -1;
            }
            bool battleEnded = _rwttInBattle && !state.World.Battle;
            _rwttInBattle = state.World.Battle;
            if (levelChanged) { _cursor.Reset(); _blend.Reset(); ResetGrowthHold(); ReleaseRwtt(clearState: true); FlickerReset(); }
            else if (battleEnded && (Rwtt.IsAllocated || Rwtt.State.Enabled)) ReleaseRwtt(clearState: true);
            // lane R10: refresh whether the falling-water look hides the game's falls before AtOne runs, so
            // switching at >1x (Settings or F7) updates AtOne on this frame too (no double-draw or vanish)
            bool hidesFalls = Looks.FallingWater.FallingWaterRuntime.Hides;
            bool fallsChanged = _fallsHidden != hidesFalls;
            _fallsHidden = hidesFalls;
            if (fallsChanged) _pending = true;
            // lane B67 / B331: a look switch decides again which draws a recreated effect stands in for (a paused game too),
            // so AtOne resets/retakes on the same frame when F7 toggles Classic <-> Remastered
            bool lookChanged = _lookRevision != Looks.LiveLook.Revision;
            if (lookChanged)
            {
                _lookRevision = Looks.LiveLook.Revision;
                _pending = true;
                if (Rwtt.IsAllocated || Rwtt.State.Enabled) ReleaseRwtt(clearState: false);
                // F7: materials are keyed per (texture, look, linear) and the other look's are not drawn again
                // until the next toggle. Drop them before this frame's build, which recreates the current look's.
                ReleaseOffLookMaterials();
                if (!levelChanged && Capture.Draws.Count > 0) EnsureDrawFiltersCaptured();
            }
            int sw = Screen.width, sh = Screen.height;
            float rScale = QualitySettings.renderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp ? urp.renderScale : 1f;
            bool resChanged = (_rwttScreenW != 0 && (_rwttScreenW != sw || _rwttScreenH != sh))
                || (_rwttRenderScale > 0f && Mathf.Abs(_rwttRenderScale - rScale) > 1e-4f);
            _rwttScreenW = sw; _rwttScreenH = sh; _rwttRenderScale = rScale;
            if (resChanged && (Rwtt.IsAllocated || Rwtt.State.Enabled))
            {
                ReleaseRwtt(clearState: false);
                _pending = true;
            }
            // lane B43: the always-1x list's effects on their own clock above 1x (held under the Esc menu, as the
            // texture animations are; a paused game hands over no newer state, so they stop at the one shown)
            _atFetch = fetch;
            long atOne = BenchProbe.Begin();
            AtOneFrame(state, speed, levelChanged, state.Menus.EscMenu, fallsChanged || lookChanged);
            BenchProbe.End("fx.atone-frame", atOne);
            bool blend = Blends(speed);
            // back at 1× with --no-smooth-3d (or the blend switched off): the mesh may hold a blended moment of the shown capture, so it
            // is drawn again as the game has it, whether or not a new capture comes this frame
            if (!blend && _blend.Stop()) _pending = true;
            // lane R8: rebuild the shown capture when Underwater flips (Settings live preview while paused, or frame 0)
            if (UnderwaterDraws > 0 && _underwaterReplaces != Looks.Underwater.UnderwaterRuntime.Replaces) _pending = true;
            // lane B93: refresh wet flags for the current room/capture before checking whether wet state flipped
            var uw = Looks.Underwater.UnderwaterRuntime.Instance;
            if (uw != null && !levelChanged) uw.PrepareWet(GameHost.Instance, state, StateView3D.Instance, DistortionView.HasGrid(Capture));
            bool wet = uw?.Sense.WetByFlags ?? false;
            if (wet != _underwaterWet) { _underwaterWet = wet; _pending = true; }
            _newest = state.Update;
            long wanted = NoCursor ? state.Update : _cursor.Next(state.Update, speed);
            bool fresh = decoded != _seen || _level != state.World.Level || wanted != _wanted;
            LastPath = 0;
            if (fresh)
            {
                LastPath = wanted == Capture.Update && _level == state.World.Level ? 3 : 2;
                if (LastPath == 3) Rereads++;
                _seen = decoded; _level = state.World.Level; _wanted = wanted;
                bool valid = ReadCapture(game, (uint)wanted);
                long probe = BenchProbe.Begin();
                // The ABI can fall back to the latest capture if this update is not ready.
                // Owners must always be fetched for the update actually decoded.
                if (!valid || Capture.Update < wanted) _seen = -1;
                // the update asked for was no longer kept: the cursor goes on from what was drawn
                if (valid && Capture.Update != wanted && !NoCursor) _cursor.Showed(Capture.Update);
                _owners.Index(valid ? game.EffectDrawOwnersInto(Capture.Update, ref _owners.Bytes) : 0, Capture.Draws.Count);
                _fxOwnersLength = valid && Remaster.EffectReplacements.AnyOn ? game.FxDrawOwnersInto(Capture.Update, ref _fxOwners) : 0;
                // Lane R1: when the update asked for is no longer kept, the game hands out its newest capture,
                // which is drawn after the last boundary and has no owners yet. While a replacement needs them, take
                // the newest capture that has (one update older at most) instead. Never under the Classic look.
                if (valid && Capture.Draws.Count != 0 && Remaster.EffectReplacements.NeedsOwners(Capture.Update) && !FxOwned)
                {
                    long owned = game.FxOwnedUpdate;
                    if (owned >= 0 && owned != Capture.Update)
                    {
                        valid = ReadCapture(game, (uint)owned);
                        if (!valid || Capture.Update < wanted) _seen = -1;
                        _owners.Index(valid ? game.EffectDrawOwnersInto(Capture.Update, ref _owners.Bytes) : 0, Capture.Draws.Count);
                        _fxOwnersLength = valid ? game.FxDrawOwnersInto(Capture.Update, ref _fxOwners) : 0;
                        FxOwnerRetakes++;
                    }
                    if (valid && Capture.Draws.Count != 0 && !FxOwned) FxOwnerMisses++;
                }
                BenchProbe.End("fx.owners", probe);
                CaptureChosen?.Invoke(game, state);
                Revision++;
                // lane B261: stamp GrowthHold once on the capture before AtOneTake, EffectBlend.Begin and Build so
                // every consumer sees the exact same held vertex counts and withholds held slots
                if (valid)
                {
                    ApplyGrowthHold();
                    // lane B331: capture per-draw replacement filters (e.g. FieldPyreflies) before AtOneTake so
                    // AtOneReplaced skips replaced pyrefly cards and never double-draws them at >1x
                    EnsureDrawFiltersCaptured();
                }
                // lane B93: refresh wet flags against the newly decoded capture (and new room) before AtOneTake and Build run
                if (uw != null)
                {
                    uw.PrepareWet(GameHost.Instance, state, StateView3D.Instance, valid && DistortionView.HasGrid(Capture));
                    _underwaterWet = uw.Sense.WetByFlags;
                }
                // lane B331: classify flickering-light field programs (zero allocations) before AtOneTake
                probe = BenchProbe.Begin();
                if (valid) FlickerObserve();
                BenchProbe.End("fx.flicker", probe);
                probe = BenchProbe.Begin();
                if (valid) AtOneTake(state, _flicker.Changed);
                BenchProbe.End("fx.atone-take", probe);
                Remaster.EffectReplacements.BeginCapture();
                probe = BenchProbe.Begin();
                if (valid) _blend.Begin(Capture, blend, WarpDistance * Mathf.Max(span, 1)); else _blend.Reset();
                BenchProbe.End("fx.blend-begin", probe);
            }
            else if (!_pending)
            {
                // the same capture, a frame later: only its blended geometry moves
                if (_blend.Blending && _usedIndices > 0 && Mathf.Clamp01(alpha) != _uploadedAlpha) { _uploadedAlpha = Mathf.Clamp01(alpha); LastPath = 1; }
                return;
            }
            else if (lookChanged)
            {
                Remaster.EffectReplacements.BeginCapture();
            }
            // A capture that was already decoded can still be missing a texture. Ask synchronously for a small
            // bounded batch before building so animated water frames do not pop in one update later; the game is
            // held/frozen through this path by StateView3D's effect-texture gate while the room is incoming.
            WarmMissingTextureSequences(game, fetch, Time.realtimeSinceStartupAsDouble, SynchronousTextureDecodeBudgetSeconds);
            long built = BenchProbe.Begin();
            _buildGame = game;
            Build((uint)wanted, fetch, alpha);
            BenchProbe.End("fx.build-all", built);
        }

        /// <summary>
        /// A new capture, blended above 1×: uploaded whole with each vertex's blend start (the capture before's place
        /// for a matched draw, its own otherwise), so the shader moves it between the two updates. The frames after,
        /// until the next capture, upload nothing: only <see cref="BlendWeight"/> moves.
        /// </summary>
        private void UploadBlended(float alpha)
        {
            _uploadedAlpha = Mathf.Clamp01(alpha);
            _startsUploaded = true;
            // the capture was sanitised by Build and a blended start is a valid point (Blendable): no second pass
            long probe = BenchProbe.Begin();
            _blend.Starts(Capture);
            BenchProbe.End("fx.starts", probe);
            if (Verify) VerifyStarts();
            probe = BenchProbe.Begin();
            Upload(_mesh, Capture.Positions, Capture.Colours, Capture.Uvs, Capture.VertexCount, _indices, _parts,
                _blend.StartPositions, _blend.StartColours);
            BenchProbe.End("fx.upload", probe);
        }

        /// <summary>
        /// Lane B27: how far this drawn frame is between the capture before and the one shown (ClassicEffect's
        /// <c>_ffx_fx_t</c>, set before the effects are drawn): 1, the capture as it is, unless a capture is blended.
        /// </summary>
        internal float BlendWeight => _blend.Blending && _startsUploaded ? _uploadedAlpha : 1f;
        // whether the mesh holds the shown capture's blend starts: a blended capture that draws nothing (every draw
        // waiting on its texture, say) returns from Build before UploadBlended, and its weight is not the last one's
        private bool _startsUploaded;
        private static readonly int FxWeightId = Shader.PropertyToID("_ffx_fx_t");
        /// <summary>Sets <c>_ffx_fx_t</c> for this frame's draws (the main thread, once a drawn frame, whatever Tick did).</summary>
        internal void SetBlendWeight() => Shader.SetGlobalFloat(FxWeightId, BlendWeight);
        internal static void SetBlendWeight(float weight) => Shader.SetGlobalFloat(FxWeightId, weight);

        private static void Sanitise(Vector3[] positions, int count)
        {
            for (int i = 0; i < count; i++)
                if (!ValidPoint(positions[i])) positions[i] = Vector3.zero;
        }

        private bool ReadCapture(FfxGame game, uint update)
        {
            long probe = BenchProbe.Begin();
            int bytes = game.EffectDrawsInto(update, ref _bytes, ref _topologies, out int topologyLength);
            BenchProbe.End("fx.read-native", probe);
            probe = BenchProbe.Begin();
            bool decoded = Capture.Decode(_bytes, bytes);
            BenchProbe.End("fx.read-decode", probe);
            if (Verify) VerifyDecode(_bytes, bytes, decoded);
            if (!decoded) return false;
            if (topologyLength < 0 || Capture.ApplyTopologies(_topologies, topologyLength)) return true;
            Capture.Clear();
            return false;
        }

        private void Build(uint update, TextureFetcher fetch, float alpha = 1)
        {
            // Lane B527: while building a capture for presentation, a missing effect texture may be decoded on
            // this thread within the frame's shared budget instead of popping in one update later (the animated water).
            _syncDecodeDeadline = _frameDecodeActive ? _frameDecodeDeadline : FrameDecodeDeadline(Time.realtimeSinceStartupAsDouble);
            _parts.Clear(); _shownIds.Clear(); _shownTextures.Clear(); _missingTextures.Clear();
            Array.Clear(NeedsCopy, 0, NeedsCopy.Length); Array.Clear(HasDepthClear, 0, HasDepthClear.Length); _pending = false;
            UnderwaterDraws = 0; ListedUnderwaterDraws = 0; // lane R8/B93
            _underwaterReplaces = Looks.Underwater.UnderwaterRuntime.Replaces;
            // lane R10: the game's falls go to FFXU's look (their shapes), not drawn here
            _fallsHidden = Looks.FallingWater.FallingWaterRuntime.Hides;
            var falls = _fallsHidden ? Looks.FallingWater.FallingWaterRuntime.Instance!.Shapes : null;
            falls?.Begin(_level, Capture.Update);
            _startsUploaded = false;
            int used = 0, drawn = 0, textured = 0;
            bool polledRwtt = false, hasRwttDraw = false;
            Grow(ref _indices, Capture.IndexCount);
            // lane B76: what each vertex is, from the decode (one pass, not a check per primitive corner)
            byte[] flags = Capture.VertexFlags();
            // lane B261: ensure GrowthHold has been applied to Capture (already done in TickCapture; covers direct
            // Build/BuildForTest calls in EditMode tests too)
            if (_growthAppliedRevision != Revision || _growthAppliedUpdate != Capture.Update)
            {
                ApplyGrowthHold();
                if (_growth.Held > 0) _blend.WithholdHeld(Capture.Draws);
            }
            // lane B197 / B331: the per-draw replacements see the capture after GrowthHold, before its draws are gone through
            EnsureDrawFiltersCaptured();
            for (int i = 0; i < Capture.Draws.Count; i++)
            {
                var d = Capture.Draws[i];
                int visible = d.VisibleVertices;
                int stride = d.LineList ? 2 : 3;
                var topology = d.LineList ? MeshTopology.Lines : MeshTopology.Triangles;
                if (d.Pass > PassAfterPost || visible == 0 || d.IndexCount < stride) continue;
                // Lane R1: a recreated effect stands in for this draw's effect (its id, or its game event).
                string id = _owners.IdAt(i, _level);
                uint fxOwner = FxOwner(i);
                if (falls != null && Looks.FallingWater.FallingWaterRules.Effect(id, out var fallPart)
                    && NoteFall(falls, id, fallPart, d, update, fetch))
                    continue;
                // lanes R8 and B93: the game's underwater overlay, listed or found by kind; FFXU's underwater look stands
                // in for it (Remastered, setting On)
                if (IsUnderwaterOverlay(id, d, out bool listedOverlay))
                {
                    UnderwaterDraws++;
                    if (listedOverlay) ListedUnderwaterDraws++;
                    if (Looks.Underwater.UnderwaterRuntime.Replaces) continue;
                }
                if (Remaster.EffectReplacements.Skips(id, fxOwner))
                {
                    Remaster.EffectReplacements.NoteSkipped(id, Capture.Positions, d.First, visible);
                    continue;
                }
                // lane B197: a per-draw replacement stands in for this one draw (a field pyrefly's card), not its effect
                if (Remaster.EffectReplacements.SkipsDraw(i)) continue;
                // lane B43 / B331: drawn on its own 1x clock (EffectDrawView.AtOne), after Remastered replacements so
                // replaced fires/water keep priority and never double-draw
                if (AtOneSkips(id, d)) continue;
                if (fxOwner != 0 && !Remaster.EffectReplacements.Offered(fxOwner)) FxEarlyDraws++;
                var state = LookOf(d, Capture.Blends);
                if (state.Mask == 0 && !state.Write) continue;
                // lane B271 (developer flag): --fx-skip=TEXT leaves out every draw whose texture name contains TEXT
                if (TestHide || (FxSkip != null && d.Texture != null && d.Texture.Contains(FxSkip))) continue;
                // lane B588 (showcase clean frames): no battle turn ring
                if (HideTurnRing && ShowcaseMath.IsTurnRing(d.Texture, d.Technique, Capture.Uvs, d.First, visible)) continue;
                bool rwttDraw = d.Texture == RwttTextureName && state.Textured;
                if (rwttDraw && !polledRwtt) { polledRwtt = true; Rwtt.Poll(); }
                int first = used;
                long probe = BenchProbe.Begin();
                used = AppendPrimitives(Capture, d, _indices, used, flags, state.Textured, !state.IgnoresVertexColour, state.IsGroundSpecial);
                BenchProbe.End("fx.build-primitives", probe);
                if (Verify) VerifyPrimitives(d, first, used, state.Textured, !state.IgnoresVertexColour, state.IsGroundSpecial);
                if (used == first) continue;
                bool fb = IsFrameBuffer(d.Texture);
                string textureKey = state.Textured ? d.Texture : "";
                // A textured shader with no texture name is not drawn (gd-ffx: a flat quad of the
                // vertex colour, the white boxes of the sun's glare, is never right).
                if (state.Textured && (textureKey.Length == 0 || textureKey == "NoTexture")) { used = first; continue; }
                probe = BenchProbe.Begin();
                var material = MaterialFor(textureKey, state, d.Pass == PassAfterPost, update, fetch, _buildGame != null, _buildGame);
                BenchProbe.End("fx.build-material", probe);
                if (!material)
                {
                    // Lane B527: name the texture this draw is waiting on, so the first-frames check (and the reveal
                    // gate before it) can see the draw is missing rather than the capture simply having no water.
                    if (textureKey.Length != 0 && textureKey != "NoTexture" && textureKey != VideoTextureName
                        && textureKey != RwttTextureName && !fb)
                    {
                        _missingTextures.Add(textureKey);
                        // Lane B527: remember animated sequence frames (trxtex_0..31) so later captures can
                        // warm the family instead of missing one new frame per update for about a second.
                        NoteTextureFrame(textureKey);
                    }
                    used = first; continue;
                }
                if (rwttDraw) hasRwttDraw = true;
                if (state.IsDepthClear) HasDepthClear[d.Pass] = true;
                if (fb || state.NeedsScreenCopy) { NeedsCopy[d.Pass] = true; if (fb) NoteFrameBuffer(Capture, d); }
                if (state.Textured && textureKey.Length != 0) { textured++; _shownTextures.Add(textureKey); }
                if (id != null) _shownIds.Add(id);
                drawn++;
                int last = _parts.Count - 1;
                if (last >= 0 && _parts[last] is var p && p.Material == material && p.Pass == d.Pass && p.Topology == topology)
                    _parts[last] = (material, d.Pass, p.First, used - p.First, topology);
                else _parts.Add((material, d.Pass, first, used - first, topology));
            }
            if (!hasRwttDraw)
            {
                if (!polledRwtt && Rwtt.State.Enabled) Rwtt.Poll();
                if (!Rwtt.State.Enabled && Rwtt.IsAllocated) ReleaseRwtt(clearState: true);
            }
            Rwtt.SetActiveInCapture(hasRwttDraw);
            falls?.End();
            Shown = (drawn, textured, update);
            _usedIndices = used;
            if (used == 0) return;
            if (Verify) VerifySanitiseBefore();
            long sanitise = BenchProbe.Begin();
            Capture.SanitisePositions();
            BenchProbe.End("fx.sanitise", sanitise);
            if (Verify) VerifySanitiseAfter();
            if (_blend.Blending) { UploadBlended(alpha); return; }
            long upload = BenchProbe.Begin();
            Upload(_mesh, Capture.Positions, Capture.Colours, Capture.Uvs, Capture.VertexCount, _indices, _parts);
            BenchProbe.End("fx.upload", upload);
        }

        /// <summary>
        /// Lane B93: whether a draw is the game's underwater overlay: a listed id (<see cref="Looks.Underwater.UnderwaterSense.Overlays"/>),
        /// or, under water by the game's flags, a map effect over a large share of the view (found once a room, then
        /// kept for the room; <see cref="Looks.Underwater.UnderwaterSense.ByKind"/>). Without the runtime (Classic) only
        /// the list counts, for <see cref="UnderwaterDraws"/>; nothing is hidden then.
        /// </summary>
        private bool IsUnderwaterOverlay(string id, Draw d, out bool listed)
        {
            if (Looks.Underwater.UnderwaterSense.IsOverlay(id)) { listed = true; return true; }
            listed = false;
            var sense = Looks.Underwater.UnderwaterRuntime.Instance?.Sense;
            // only while the game's flags say under water for this exact room: a room whose flags go dry gives
            // its overlay back, and a found overlay never keeps the look on by itself
            if (sense == null || id == null || _level == null || !sense.WetByFlags || sense.WetLevel != _level) return false;
            if (sense.Found(_level, id)) return true;
            int visible = d.VisibleVertices;
            if (d.Pass != PassMain || visible == 0 || visible > 4096 || !Looks.Underwater.UnderwaterSense.IsMapEffect(id)) return false;
            float area = ViewShare(Capture, d);
            if (!Looks.Underwater.UnderwaterSense.ByKind(id, d.Pass, area, true)) return false;
            sense.Note(_level, id, area, visible, d.Texture);
            return true;
        }

        /// <summary>
        /// Lane B93: the share of the view (0..1, capped at 1) a draw's triangles actually cover on screen: summed
        /// triangle area clipped to the viewport <c>[0, 1] x [0, 1]</c>. A screen-covering sheet sums to ~1; scattered
        /// small bubbles or motes span a wide box but sum far below <see cref="Looks.Underwater.UnderwaterSense.KindArea"/>.
        /// </summary>
        internal static float ViewShare(Frame capture, Draw d)
        {
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return 0;
            return ViewShare(capture, d, camera.projectionMatrix * camera.worldToCameraMatrix);
        }

        internal static float ViewShare(Frame capture, Draw d, in Matrix4x4 worldToClip)
        {
            int visible = d.VisibleVertices;
            if (d.LineList || visible < 3 || d.IndexCount < 3 || capture.VertexCount <= 0) return 0;
            var look = LookOf(d, capture.Blends);
            bool checkUv = look.Textured, checkColour = !look.IgnoresVertexColour, groundUv = look.IsGroundSpecial;
            int indexEnd = Math.Min(d.IndexFirst + d.IndexCount, capture.Indices.Length) - 3;
            int vertLimit = Math.Min(d.First + visible, capture.VertexCount);
            float total = 0;
            Span<Vector4> nearClip = stackalloc Vector4[6];
            Span<Vector4> nearTmp = stackalloc Vector4[6];
            Span<Vector2> polyA = stackalloc Vector2[12]; // a triangle cut by 2 planes (5) then the 4 viewport edges
            Span<Vector2> polyB = stackalloc Vector2[12];
            for (int k = d.IndexFirst; k <= indexEnd; k += 3)
            {
                int a = capture.Indices[k], b = capture.Indices[k + 1], c = capture.Indices[k + 2];
                if ((uint)a >= (uint)visible || (uint)b >= (uint)visible || (uint)c >= (uint)visible) continue;
                if (a == b || a == c || b == c) continue;
                a += d.First; b += d.First; c += d.First;
                if (a >= vertLimit || b >= vertLimit || c >= vertLimit) continue;
                if (!ValidVertex(capture, a, checkUv, checkColour, groundUv) || !ValidVertex(capture, b, checkUv, checkColour, groundUv) || !ValidVertex(capture, c, checkUv, checkColour, groundUv)) continue;
                Vector4 ca = ToClip(worldToClip, capture.Positions[a]);
                Vector4 cb = ToClip(worldToClip, capture.Positions[b]);
                Vector4 cc = ToClip(worldToClip, capture.Positions[c]);
                // lane B163: clip at the projection's near plane (z >= -w, Unity's GL-style clip space), not just in
                // front of the eye, so the share is what the camera draws: lchb13's light shafts pass between 0.5 and 1
                const float minW = 1e-4f;
                if ((ca.w <= minW && cb.w <= minW && cc.w <= minW) || (ca.z + ca.w < 0 && cb.z + cb.w < 0 && cc.z + cc.w < 0))
                    continue;
                if (InFront(ca, minW) && InFront(cb, minW) && InFront(cc, minW))
                {
                    Vector2 p0 = ToViewport(ca), p1 = ToViewport(cb), p2 = ToViewport(cc);
                    if ((p0.x <= 0 && p1.x <= 0 && p2.x <= 0) || (p0.x >= 1 && p1.x >= 1 && p2.x >= 1)
                        || (p0.y <= 0 && p1.y <= 0 && p2.y <= 0) || (p0.y >= 1 && p1.y >= 1 && p2.y >= 1))
                        continue;
                    if (p0.x >= 0 && p0.x <= 1 && p0.y >= 0 && p0.y <= 1
                        && p1.x >= 0 && p1.x <= 1 && p1.y >= 0 && p1.y <= 1
                        && p2.x >= 0 && p2.x <= 1 && p2.y >= 0 && p2.y <= 1)
                    {
                        total += 0.5f * Math.Abs((p1.x - p0.x) * (p2.y - p0.y) - (p2.x - p0.x) * (p1.y - p0.y));
                        if (total >= 1f) return 1f;
                        continue;
                    }
                    polyA[0] = p0; polyA[1] = p1; polyA[2] = p2;
                    total += ClippedViewportArea(polyA, 3, polyB);
                    if (total >= 1f) return 1f;
                    continue;
                }
                nearTmp[0] = ca; nearTmp[1] = cb; nearTmp[2] = cc;
                int n = ClipPlane(nearTmp, 3, nearClip, new Vector4(0, 0, 0, 1), -minW);
                if (n < 3) continue;
                for (int i = 0; i < n; i++) nearTmp[i] = nearClip[i];
                n = ClipPlane(nearTmp, n, nearClip, new Vector4(0, 0, 1, 1), 0);
                if (n < 3) continue;
                for (int i = 0; i < n; i++) polyA[i] = ToViewport(nearClip[i]);
                total += ClippedViewportArea(polyA, n, polyB);
                if (total >= 1f) return 1f;
            }
            return total;
        }

        private static Vector4 ToClip(in Matrix4x4 vp, Vector3 p) => new Vector4(
            vp.m00 * p.x + vp.m01 * p.y + vp.m02 * p.z + vp.m03,
            vp.m10 * p.x + vp.m11 * p.y + vp.m12 * p.z + vp.m13,
            vp.m20 * p.x + vp.m21 * p.y + vp.m22 * p.z + vp.m23,
            vp.m30 * p.x + vp.m31 * p.y + vp.m32 * p.z + vp.m33);

        private static Vector2 ToViewport(Vector4 c)
        {
            float inv = 0.5f / c.w;
            return new Vector2(c.x * inv + 0.5f, c.y * inv + 0.5f);
        }

        private static bool InFront(Vector4 v, float minW) => v.w > minW && v.z + v.w >= 0;

        /// <summary>Clips a convex polygon to <c>dot(plane, v) + offset >= 0</c> (Sutherland-Hodgman, one plane).</summary>
        private static int ClipPlane(ReadOnlySpan<Vector4> src, int count, Span<Vector4> dst, Vector4 plane, float offset)
        {
            int n = 0;
            Vector4 prev = src[count - 1];
            float prevD = Vector4.Dot(plane, prev) + offset;
            for (int i = 0; i < count; i++)
            {
                Vector4 cur = src[i];
                float curD = Vector4.Dot(plane, cur) + offset;
                if ((curD >= 0) != (prevD >= 0)) dst[n++] = Vector4.LerpUnclamped(prev, cur, prevD / (prevD - curD));
                if (curD >= 0) dst[n++] = cur;
                prev = cur; prevD = curD;
            }
            return n;
        }

        private static float ClippedViewportArea(Span<Vector2> a, int n, Span<Vector2> b)
        {
            n = ClipEdge(a, n, b, axis: 0, keepGreater: true, bound: 0f);
            if (n < 3) return 0;
            n = ClipEdge(b, n, a, axis: 0, keepGreater: false, bound: 1f);
            if (n < 3) return 0;
            n = ClipEdge(a, n, b, axis: 1, keepGreater: true, bound: 0f);
            if (n < 3) return 0;
            n = ClipEdge(b, n, a, axis: 1, keepGreater: false, bound: 1f);
            if (n < 3) return 0;
            float sum = 0;
            Vector2 prev = a[n - 1];
            for (int i = 0; i < n; i++)
            {
                Vector2 cur = a[i];
                sum += prev.x * cur.y - cur.x * prev.y;
                prev = cur;
            }
            return 0.5f * Math.Abs(sum);
        }

        private static int ClipEdge(Span<Vector2> src, int count, Span<Vector2> dst, int axis, bool keepGreater, float bound)
        {
            int n = 0;
            Vector2 prev = src[count - 1];
            float prevD = (axis == 0 ? prev.x : prev.y) - bound;
            bool prevIn = keepGreater ? prevD >= 0 : prevD <= 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 cur = src[i];
                float curD = (axis == 0 ? cur.x : cur.y) - bound;
                bool curIn = keepGreater ? curD >= 0 : curD <= 0;
                if (curIn != prevIn)
                {
                    float t = prevD / (prevD - curD);
                    dst[n++] = new Vector2(prev.x + (cur.x - prev.x) * t, prev.y + (cur.y - prev.y) * t);
                }
                if (curIn) dst[n++] = cur;
                prev = cur; prevD = curD; prevIn = curIn;
            }
            return n;
        }

        // the colours as the starts' channel takes them (Vector4), for an upload without starts (main thread only)
        private static Vector4[] _colourStarts = new Vector4[InitialVertices];

        /// <summary>
        /// Puts one capture's vertices and its parts' primitives in <paramref name="mesh"/>, replacing the last
        /// capture's whole. The arrays may be longer than what is used.
        /// </summary>
        public static void Upload(Mesh mesh, Vector3[] positions, Color[] colours, Vector2[] uvs, int vertices, int[] indices,
            List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> parts)
            => Upload(mesh, positions, colours, uvs, vertices, indices, parts, null, null);

        /// <summary>
        /// As above, with each vertex's blend start (lane B27, ClassicEffect's TEXCOORD1 and TEXCOORD2): the shader
        /// draws lerp(start, vertex, <c>_ffx_fx_t</c>). Without starts, each vertex starts where it is, so it does not
        /// move whatever the weight.
        /// </summary>
        public static void Upload(Mesh mesh, Vector3[] positions, Color[] colours, Vector2[] uvs, int vertices, int[] indices,
            List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> parts,
            Vector3[] startPositions, Vector4[] startColours)
        {
            // The last capture goes first, triangles and all: Unity refuses a vertex upload that is smaller than
            // what the mesh's triangles still name, and the mesh then keeps the old vertices under the new parts
            // (flat squares where an effect's quads were some updates ago).
            mesh.Clear(true);
            // Use Unity's sized channel uploads so there are no uninitialized tail vertices.
            mesh.SetVertices(positions, 0, vertices, UploadFlags);
            mesh.SetColors(colours, 0, vertices, UploadFlags);
            mesh.SetUVs(0, uvs, 0, vertices, UploadFlags);
            mesh.SetUVs(1, startPositions ?? positions, 0, vertices, UploadFlags);
            if (startColours != null) mesh.SetUVs(2, startColours, 0, vertices, UploadFlags);
            else
            {
                Grow(ref _colourStarts, vertices);
                // Color and Vector4 are the same four floats: one block copy (lane B76), not a conversion per vertex
                MemoryMarshal.Cast<Color, Vector4>(colours.AsSpan(0, vertices)).CopyTo(_colourStarts);
                mesh.SetUVs(2, _colourStarts, 0, vertices, UploadFlags);
            }
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.subMeshCount = parts.Count;
            for (int i = 0; i < parts.Count; i++)
                mesh.SetIndices(indices, parts[i].First, parts[i].Count, parts[i].Topology, i, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 40000f);
        }

        /// <summary>
        /// Appends draw <paramref name="d"/>'s primitives to <paramref name="indices"/> from <paramref name="used"/> on,
        /// as capture-wide vertex indices, and returns the new count. A line-list draw (render data kind 1) gives two
        /// indices per line, any other draw three per triangle with the winding reversed for the X mirror. Primitives
        /// out of range, degenerate or with an invalid vertex are dropped; a trailing partial primitive is ignored.
        /// </summary>
        internal static int AppendPrimitives(Frame capture, Draw d, int[] indices, int used)
        {
            var look = LookOf(d, capture.Blends);
            return AppendPrimitives(capture, d, indices, used, look.Textured, !look.IgnoresVertexColour, look.IsGroundSpecial);
        }

        internal static int AppendPrimitives(Frame capture, Draw d, int[] indices, int used, bool checkUv, bool checkColour = true, bool groundSpecialUv = false)
        {
            int stride = d.LineList ? 2 : 3;
            int vertices = d.VisibleVertices;
            for (int k = 0; k <= d.IndexCount - stride; k += stride)
            {
                int a = capture.Indices[d.IndexFirst + k], b = capture.Indices[d.IndexFirst + k + 1];
                if (a >= vertices || b >= vertices || a == b) continue;
                a += d.First; b += d.First;
                if (!ValidVertex(capture, a, checkUv, checkColour, groundSpecialUv) || !ValidVertex(capture, b, checkUv, checkColour, groundSpecialUv)) continue;
                if (d.LineList)
                {
                    indices[used++] = a; indices[used++] = b;
                }
                else
                {
                    int c = capture.Indices[d.IndexFirst + k + 2];
                    if (c >= vertices) continue;
                    c += d.First;
                    if (a == c || b == c || !ValidVertex(capture, c, checkUv, checkColour, groundSpecialUv)) continue;
                    indices[used++] = a; indices[used++] = c; indices[used++] = b; // X mirror reverses winding.
                }
            }
            return used;
        }

        /// <summary>
        /// Lane B76: <see cref="AppendPrimitives(Frame, Draw, int[], int)"/> with each vertex's flags worked out before
        /// (<see cref="Frame.VertexFlags"/>): the same primitives, in the same order.
        /// </summary>
        internal static int AppendPrimitives(Frame capture, Draw d, int[] indices, int used, byte[] flags)
        {
            var look = LookOf(d, capture.Blends);
            return AppendPrimitives(capture, d, indices, used, flags, look.Textured, !look.IgnoresVertexColour, look.IsGroundSpecial);
        }

        internal static int AppendPrimitives(Frame capture, Draw d, int[] indices, int used, byte[] flags, bool checkUv, bool checkColour = true, bool groundSpecialUv = false)
        {
            int stride = d.LineList ? 2 : 3;
            int need = KeepUnset || !checkColour ? Frame.PointValid : Frame.PointValid | Frame.ColourSet;
            bool testUv = checkUv && !KeepUnset;
            int[] wire = capture.Indices;
            Vector3[] positions = capture.Positions;
            Vector2[] uvs = capture.Uvs;
            int vertices = d.VisibleVertices, first = d.First, end = d.IndexFirst + d.IndexCount - stride;
            for (int k = d.IndexFirst; k <= end; k += stride)
            {
                int a = wire[k], b = wire[k + 1];
                if (a >= vertices || b >= vertices || a == b) continue;
                a += first; b += first;
                if ((flags[a] & need) != need || (flags[b] & need) != need) continue;
                if (testUv && ((!groundSpecialUv || Mathf.Abs(positions[a].y) > 0.1f) && !UvSet(uvs[a])
                    || (!groundSpecialUv || Mathf.Abs(positions[b].y) > 0.1f) && !UvSet(uvs[b]))) continue;
                if (d.LineList)
                {
                    indices[used++] = a; indices[used++] = b;
                }
                else
                {
                    int c = wire[k + 2];
                    if (c >= vertices) continue;
                    c += first;
                    if (a == c || b == c || (flags[c] & need) != need
                        || (testUv && (!groundSpecialUv || Mathf.Abs(positions[c].y) > 0.1f) && !UvSet(uvs[c]))) continue;
                    indices[used++] = a; indices[used++] = c; indices[used++] = b; // X mirror reverses winding.
                }
            }
            return used;
        }

        internal static bool ValidVertex(Frame capture, int i, bool checkUv = true, bool checkColour = true, bool groundSpecialUv = false) =>
            ValidPoint(capture.Positions[i]) && (KeepUnset || ((!checkColour || !Unset(capture.Colours[i]))
                && (!checkUv || (groundSpecialUv && Mathf.Abs(capture.Positions[i].y) <= 0.1f) || UvSet(capture.Uvs[i]))));

        /// <summary>Lane B27: a kept vertex the effects' blend may start from (what <see cref="ValidVertex"/> draws).</summary>
        internal static bool Blendable(Vector3 p, Color c) => ValidPoint(p) && (KeepUnset || !Unset(c));
        /// <summary>Lane B76: the <see cref="Frame.VertexFlags"/> a vertex needs to be <see cref="Blendable"/> (and drawn).</summary>
        internal static int BlendableFlags => KeepUnset ? Frame.PointValid : Frame.PointValid | Frame.ColourSet;

        internal static bool ValidPoint(Vector3 p) => Mathf.Abs(p.x) < 1e7f && Mathf.Abs(p.y) < 1e7f && Mathf.Abs(p.z) < 1e7f;

        /// <summary>
        /// Lane B248 review / B261: UVs beyond this on textured draws are memory the game never wrote, not a place on the
        /// texture (lane R10's falling water uses the same limit). B261 census across 21 scenes (6,200 captures, 20.17M
        /// textured vertices): 100% of textured vertices stay under 4 (max 2.991), while untextured draws (save sphere
        /// halos, Thunder Plains rain streaks and lightning bolts like D0FD58) never write UVs and carry leftover buffer
        /// floats or 0xCDCDCDCD, so <see cref="UvSet"/> is checked only when <see cref="Look.Textured"/> is true.
        /// </summary>
        internal const float UvLimit = 64;

        /// <summary>Lane B248 review: a vertex's UV is a place on the texture (inside ±<see cref="UvLimit"/>, not NaN).</summary>
        internal static bool UvSet(Vector2 uv) => uv.x > -UvLimit && uv.x < UvLimit && uv.y > -UvLimit && uv.y < UvLimit;

        internal static bool Unset(Color c) => !(c.r >= -.001f && c.r <= 8 && c.g >= -.001f && c.g <= 8 && c.b >= -.001f && c.b <= 8 && c.a >= -.001f && c.a <= 8);

        private double _syncDecodeDeadline;
        internal bool TryImmediateTextureForTest(string name) => TryImmediateTexture(null, name, true, double.MaxValue, out _);
        internal int ImmediateAttemptsForTest(string name) => _immediateAttempts.TryGetValue(name, out var n) ? n : 0;
        private bool TryImmediateTexture(FfxGame game, string name, bool allowSynchronous, double deadline, out Texture2D texture)
        {
            texture = null;
            if (string.IsNullOrEmpty(name) || IsFrameBuffer(name)) return false;
            if (_textures.TryGetValue(name, out texture)) return true;
            if (!allowSynchronous || _syncDecodeFailed.Contains(name)
                || Time.realtimeSinceStartupAsDouble >= deadline) return false;
            // Lane B527 review: count the attempt and remember a failure even when it is only "no game here" or a
            // malformed result, so a texture that can never decode is not re-asked every capture. The async pool
            // path in MaterialFor stays available to it (attempts < 3 there), so a transient failure still lands.
            _immediateAttempts[name] = ImmediateAttemptsForTest(name) + 1;
            if (game == null) { RememberSyncDecodeFailure(name); return false; }
            var r = game.TextureNow("runtime", name, 0);
            if (!ValidTexture(r)) { RememberSyncDecodeFailure(name); return false; }
            // The import gives upright rows (top first); the game samples its stored rows
            // (bottom first) at v, so ClassicEffect samples these at (u, 1 - v).
            texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
            texture.SetPixelData(r.Pixels, 0);
            texture.Apply(true, true);
            _textures.Add(name, texture);
            _loads.Remove(name);
            return true;
        }

        private void RememberSyncDecodeFailure(string name)
        {
            if (_syncDecodeFailed.Contains(name) || _syncDecodeFailed.Count >= MaxSyncDecodeFailures) return;
            _syncDecodeFailed.Add(name);
        }

        private static bool ValidTexture(TextureResult r) => r != null && r.found && r.width > 0 && r.height > 0
            && r.Pixels != null && r.Pixels.LongLength == 4L * r.width * r.height;

        private bool TryUseCompletedTexture(string name, out Texture2D texture)
        {
            texture = null;
            if (!_loads.TryGetValue(name, out var load) || load.Work == null || !load.Work.IsCompleted) return _textures.TryGetValue(name, out texture);
            if (_textures.TryGetValue(name, out texture)) return true;
            var r = load.Work.IsCompletedSuccessfully ? load.Work.Result : null;
            if (!ValidTexture(r)) return false;
            texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
            texture.SetPixelData(r.Pixels, 0);
            texture.Apply(true, true);
            _textures.Add(name, texture);
            _loads.Remove(name);
            return true;
        }

        private Material MaterialFor(string name, Look l, bool linear, uint update, TextureFetcher fetch, bool allowSynchronous = false, FfxGame game = null)
        {
            var key = (name, l, linear);
            if (name == VideoTextureName) return VideoMaterial(key, l, linear);
            if (name == RwttTextureName) return RwttMaterial(key, l, linear);
            if (_materials.TryGetValue(key, out var m)) return m;
            Texture2D texture = null;
            bool fb = IsFrameBuffer(name);
            if (name.Length != 0 && !fb && !_textures.TryGetValue(name, out texture))
            {
                if (TryImmediateTexture(game, name, allowSynchronous, _syncDecodeDeadline, out texture)) { }
                else if (TryUseCompletedTexture(name, out texture)) { }
                else
                {
                    _loads.TryGetValue(name, out var load);
                    if (load.Work != null && load.Work.IsCompleted)
                        _loads[name] = load = (null, load.Attempts, update + 15);
                    if (load.Work == null && load.Attempts < 3 && update >= load.Retry && fetch != null)
                    {
                        _loads[name] = (fetch.Request("runtime", name, 0), load.Attempts + 1, 0);
                        _pending = true;
                    }
                    else if (load.Work != null) _pending = true;
                    return null;
                }
            }
            m = new Material(_shader);
            if (texture) m.SetTexture("_Tex", texture);
            if (fb) m.EnableKeyword("FFX_FRAME_BUFFER");
            if (l.Textured && name.Length != 0) m.EnableKeyword("FFX_TEXTURE");
            if (linear) m.EnableKeyword("FFX_AFTER_POST");
            ApplyMaterialState(m, l, renderTarget: false);
            return _materials[key] = m;
        }

        internal static void ApplyMaterialState(Material m, Look l, bool renderTarget)
        {
            m.SetInt("_Form", l.Form); m.SetInt("_AddressU", l.U); m.SetInt("_AddressV", l.V);
            m.SetInt("_Cull", (int)l.Cull);
            m.SetFloat("_AlphaClip", l.AlphaClip);
            m.SetFloat(TexRenderTargetId, renderTarget ? 1f : 0f);
            // Lane B552: a depth-tested overlay that writes no depth (a lit card laid on a wall or door) is drawn
            // nearer the camera, so that it wins the depth tie with the surface it lies on: sixteen depth-buffer
            // steps or a twentieth of a unit when the camera is close, the steps share capped at a tenth of a
            // percent of the distance so the pull stops growing with the distance squared far away (see EffectOverlay).
            m.SetInt("_ZTest", (int)EffectOverlay.TestFor(l)); m.SetInt("_ZWrite", EffectOverlay.WriteFor(l) ? 1 : 0); m.SetInt("_ColorMask", l.Mask);
            m.SetFloat("_OverlayPull", EffectOverlay.PullFor(l));
            m.SetFloat("_OverlayPullScale", EffectOverlay.ScaleFor(l));
            m.SetFloat("_OverlayPullFloor", EffectOverlay.FloorFor(l));
            m.SetFloat("_OverlayPullCap", EffectOverlay.MaxShareFor(l));
            m.SetInt("_SrcBlend", (int)l.Src); m.SetInt("_DstBlend", (int)l.Dst); m.SetInt("_BlendOp", (int)l.Op);
            m.SetInt("_SrcAlpha", (int)l.SrcAlpha); m.SetInt("_DstAlpha", (int)l.DstAlpha); m.SetInt("_AlphaOp", (int)l.AlphaOp);
        }

        /// <summary>
        /// Lane B354: material sampling the live 512x512 Render World To Texture (<c>"RWTT"</c>) snapshot rendered
        /// by <see cref="EffectRenderPasses"/> from the game's top-down orthographic camera.
        /// </summary>
        private Material RwttMaterial((string, Look, bool) key, Look l, bool linear)
        {
            var rt = Rwtt.EnsureColorHandle().rt;
            if (rt == null) return null;
            if (!_materials.TryGetValue(key, out var m))
            {
                m = new Material(_shader);
                m.EnableKeyword("FFX_TEXTURE");
                if (linear) m.EnableKeyword("FFX_AFTER_POST");
                ApplyMaterialState(m, l, renderTarget: true);
                _materials[key] = m;
            }
            if (m.GetTexture(TexId) != rt) m.SetTexture(TexId, rt);
            return m;
        }

        /// <summary>
        /// Lane B163: the material of a texture-video draw, sampling the open movie's live picture
        /// (<see cref="Media.TextureVideo.Picture"/>; a new movie gets its own texture, so it is set on every call). Null
        /// while the picture is still coming (the draw waits, and the capture is drawn again); with no movie at all, or
        /// one that cannot be decoded, the draw is left out rather than drawn as a white quad.
        /// </summary>
        private Material VideoMaterial((string, Look, bool) key, Look l, bool linear)
        {
            var picture = Media.TextureVideo.Picture;
            if (picture == null)
            {
                if (Media.TextureVideo.Waiting) { _pending = true; _atRetry = true; }
                return null;
            }
            if (!_materials.TryGetValue(key, out var m))
            {
                m = new Material(_shader);
                m.EnableKeyword("FFX_TEXTURE");
                if (linear) m.EnableKeyword("FFX_AFTER_POST");
                ApplyMaterialState(m, l, renderTarget: false);
                _materials[key] = m;
            }
            if (m.GetTexture(TexId) != picture)
            {
                m.SetTexture(TexId, picture);
                m.SetFloat(TexSrgbId, Media.TextureVideo.PictureIsSrgb(picture) ? 1 : 0);
            }
            return m;
        }

        private static readonly int TexId = Shader.PropertyToID("_Tex"),
            TexSrgbId = Shader.PropertyToID("_TexSrgb"),
            TexRenderTargetId = Shader.PropertyToID("_TexRenderTarget");

        private bool _fallsHidden;

        /// <summary>
        /// Lane R10: encodes a draw's blend for <c>FfxuFallingWater.shader</c> (0 SrcAlpha/OneMinusSrcAlpha,
        /// 1 SrcAlpha/One, 2 One/One, 3 One/OneMinusSrcAlpha, 4 One/Zero), or -1 when the look's single
        /// premultiplied pass cannot reproduce it (e.g. ReverseSubtract, Mask == 0, untextured).
        /// </summary>
        internal static int FallingWaterBlend(Look look)
        {
            if (look.Mask == 0 || !look.Textured || look.Op != BlendOp.Add) return -1;
            if (look.Dst == BlendMode.One)
                return look.Src == BlendMode.SrcAlpha ? 1 : look.Src == BlendMode.One ? 2 : -1;
            if (look.Dst == BlendMode.OneMinusSrcAlpha)
                return look.Src == BlendMode.SrcAlpha ? 0 : look.Src == BlendMode.One ? 3 : -1;
            if (look.Dst == BlendMode.Zero && look.Src == BlendMode.One) return 4;
            return -1;
        }

        /// <summary>Lane R10: whether a listed fall's draw is one the falling-water look can redraw (otherwise Classic keeps it).</summary>
        internal static bool CanTakeFall(Draw d, byte[] blends) =>
            d.Pass == PassMain && !d.LineList
            && !string.IsNullOrEmpty(d.Texture) && !IsFrameBuffer(d.Texture) && d.Texture != RwttTextureName && d.Texture != "NoTexture"
            && FallingWaterBlend(LookOf(d, blends)) >= 0;

        /// <summary>Lane R10: a listed fall's draw, handed to the falling-water look with its texture (loaded as for drawing).</summary>
        private bool NoteFall(Looks.FallingWater.FallingWaterShapes falls, string id, Looks.FallingWater.FallingWaterRules.Part part,
            Draw d, uint update, TextureFetcher fetch)
        {
            if (d.Pass != PassMain || d.LineList || string.IsNullOrEmpty(d.Texture) || IsFrameBuffer(d.Texture) || d.Texture == RwttTextureName || d.Texture == "NoTexture")
                return false;
            var look = LookOf(d, Capture.Blends);
            int blend = FallingWaterBlend(look);
            if (blend < 0) return false;
            Texture texture = null;
            var material = MaterialFor(d.Texture, look, false, update, fetch);
            if (material) texture = material.GetTexture(TexPropId);
            falls.Note(id, part, Capture, d, texture, blend, look.Form);
            return true;
        }

        /// <summary>
        /// Lane B136: the material the Classic look draws capture draw <paramref name="draw"/> with (its texture, blend and
        /// colour form), for drawing one fire's own draws alone (<see cref="Looks.Fire.FireScreenProbe"/>). Null while its
        /// texture is still loading (the load is started or kept going here), and for draws the Classic look never draws
        /// (no write mask, the frame copy, a textured draw without a texture).
        /// </summary>
        internal Material ProbeMaterial(int draw)
        {
            if ((uint)draw >= (uint)Capture.Draws.Count) return null;
            var d = Capture.Draws[draw];
            if (d.Pass > PassDtt || IsFrameBuffer(d.Texture) || d.Texture == RwttTextureName) return null;
            var state = LookOf(d, Capture.Blends);
            if (state.Mask == 0) return null;
            string textureKey = state.Textured ? d.Texture : "";
            if (state.Textured && (textureKey.Length == 0 || textureKey == "NoTexture")) return null;
            return MaterialFor(textureKey, state, false, Capture.Update, _atFetch);
        }

        /// <summary>
        /// Lane B136, for the checks: draw the shown capture again on the next tick (a paused game too), so a
        /// replacement switched on or off is seen without waiting for a new capture.
        /// </summary>
        internal void RequestRebuild() => _pending = true;
        internal bool PendingRebuildForTest => _pending;

        /// <summary>
        /// Lane B527, for the checks and the reveal gate: the effect textures the shown (or incoming) capture still
        /// needs. That is every texture a textured draw of this capture was left out for — asked for but not landed,
        /// still in its retry gap, or never asked for at all because the ticks that would ask run only once the room
        /// is shown (the first-frames flash: the water draws pop in about a second after the room appears). A capture
        /// drawn while any of its textures is listed here shows those draws late.
        /// </summary>
        internal System.Collections.Generic.List<string> PendingTextureLoads()
        {
            var names = new System.Collections.Generic.List<string>(_missingTextures.Count + _loads.Count);
            foreach (var t in _missingTextures) names.Add(t);
            foreach (var kv in _loads)
            {
                if (kv.Value.Work != null && !kv.Value.Work.IsCompleted && !names.Contains(kv.Key)) names.Add(kv.Key);
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>Lane B527: whether this effect texture has landed (built and drawn with already counts).</summary>
        internal bool HasTexture(string name) => _textures.ContainsKey(name);

        /// <summary>Lane B527: an unresolved texture of the shown capture, for prefetch/retry (null when none).</summary>
        internal string NextMissingTexture()
        {
            foreach (var t in _missingTextures) return t;
            return null;
        }

        /// <summary>
        /// Lane B527: start (or keep probing) the load of one effect texture through <see cref="MaterialFor"/>, so a
        /// load is in flight even when no capture of the room is being built yet. Returns true once it has landed.
        /// </summary>
        internal bool EnsureTexture(string name, uint update, TextureFetcher fetch, FfxGame game = null, double synchronousBudgetSeconds = 0)
        {
            if (string.IsNullOrEmpty(name) || _textures.ContainsKey(name)) return true;
            // A bare lookup with the default look: MaterialFor builds the fetched pixels into _textures, so asking
            // here lands the texture itself rather than only once the capture is built after the reveal.
            _syncDecodeDeadline = synchronousBudgetSeconds > 0 && _frameDecodeActive ? _frameDecodeDeadline
                : Time.realtimeSinceStartupAsDouble + Math.Max(0, synchronousBudgetSeconds);
            MaterialFor(name, default(Look), false, update, fetch, game != null, game);
            return _textures.ContainsKey(name);
        }

        internal static string TextureSequenceKey(string texture)
        {
            if (string.IsNullOrEmpty(texture)) return "";
            int start = texture.LastIndexOf('/') + 1;
            int digitStart = -1, digitEnd = -1;
            for (int i = start; i < texture.Length; i++)
            {
                if (texture[i] < '0' || texture[i] > '9') continue;
                digitStart = i;
                digitEnd = i;
                while (digitEnd + 1 < texture.Length && texture[digitEnd + 1] >= '0' && texture[digitEnd + 1] <= '9') digitEnd++;
                break;
            }
            if (digitStart < 0) return "";
            // A sequence frame is the first decimal run in the filename, with the same tail in every frame:
            // trxtex_3_128_128 -> trxtex_#_128_128. Later numbers (dimensions) stay in the family key.
            return texture.Substring(0, digitStart) + "#" + texture.Substring(digitEnd + 1);
        }

        internal bool NoteTextureFrameForTest(string texture)
        {
            if (string.IsNullOrEmpty(texture)) return false;
            string key = TextureSequenceKey(texture);
            if (key.Length == 0) return false;
            if (!_textureFamilies.TryGetValue(key, out var frames))
            {
                if (_textureFamilies.Count >= MaxFamilies) return false;
                frames = new List<string>(8);
                _textureFamilies[key] = frames;
                _textureFamilyMembers[key] = new HashSet<string>();
            }
            if (_textureFamilyMembers[key].Contains(texture)) return true;
            // Lane B527 review: cap each family so warming cannot grow without bound over a long session; a
            // texture past the cap is still asked for by its own capture's build, just not warmed ahead.
            if (frames.Count >= MaxFamilyFrames) return false;
            _textureFamilyMembers[key].Add(texture);
            frames.Add(texture);
            return true;
        }

        private bool NoteTextureFrame(string texture) => NoteTextureFrameForTest(texture);
        internal int FamilyMemberCountForTest(string key) =>
            _textureFamilies.TryGetValue(key, out var frames) ? frames.Count : 0;

        internal int WarmMissingTextureSequencesForTest(double budgetSeconds) =>
            WarmMissingTextureSequences(null, null, Time.realtimeSinceStartupAsDouble, budgetSeconds, useFrameDeadline: false);

        internal int WarmMissingTextureSequences(FfxGame game, TextureFetcher fetch, double now, double budgetSeconds, bool useFrameDeadline = true)
        {
            double deadline = useFrameDeadline ? FrameDecodeDeadline(now) : now + Math.Max(0, budgetSeconds);
            int warmed = 0;
            foreach (var family in _textureFamilies)
            {
                foreach (var texture in family.Value)
                {
                    if (_textures.ContainsKey(texture)) continue;
                    if (Time.realtimeSinceStartupAsDouble >= deadline) return warmed;
                    _syncDecodeDeadline = deadline;
                    MaterialFor(texture, default(Look), false, 0, fetch, game != null, game);
                    warmed++;
                    if (Time.realtimeSinceStartupAsDouble >= deadline) return warmed;
                }
            }
            return warmed;
        }

        /// <summary>
        /// Lane B527: while a new room is being held before its reveal, read its first effect capture once and ask
        /// for its textures, so they load behind the hold instead of after it (the water flash a second after the
        /// room appears). Only the texture names of that first capture are taken; nothing is drawn or built from it,
        /// and once the room is shown the normal tick takes over (its first build then finds the textures landed, or
        /// names whatever is still missing). Repeated calls for the same capture only probe the missing ones.
        /// </summary>
        internal void PrefetchIncoming(FfxGame game, Snapshot state, TextureFetcher fetch)
        {
            if (game == null || state == null) return;
            var level = state.World.Level;
            uint update = (uint)state.Update;
            if (_prefetchLevel == level && _prefetchUpdate == update && _prefetchSaw)
            {
                // keep the loads of this capture going without re-reading it
                _landedScratch.Clear();
                foreach (var t in _missingTextures)
                    if (EnsureTexture(t, update, fetch)) _landedScratch.Add(t);
                foreach (var t in _landedScratch) _missingTextures.Remove(t);
                return;
            }
            if (!ReadCapture(game, update) || Capture.Update != update && Capture.Draws.Count == 0)
            {
                // nothing decoded yet for this room: try again next frame
                _prefetchLevel = level; _prefetchUpdate = update; _prefetchSaw = false;
                return;
            }
            _prefetchLevel = level; _prefetchUpdate = update; _prefetchSaw = true;
            foreach (var d in Capture.Draws)
            {
                if (d.Pass > PassAfterPost || d.Texture == null) continue;
                var st = LookOf(d, Capture.Blends);
                if (!st.Textured || st.Mask == 0 && !st.Write) continue;
                string t = d.Texture;
                if (t.Length == 0 || t == "NoTexture" || t == VideoTextureName || t == RwttTextureName || IsFrameBuffer(t)) continue;
                if (_textures.ContainsKey(t)) continue;
                NoteTextureFrame(t);
                EnsureTexture(t, update, fetch);
                if (!_textures.ContainsKey(t)) _missingTextures.Add(t);
            }
        }

        /// <summary>
        /// Lane B527: the incoming room's first capture has been read and its textures asked for (see
        /// <see cref="PrefetchIncoming"/>); the reveal still waits while any of them is missing.
        /// </summary>
        internal bool IncomingNeedsTextures(string level)
        {
            if (_prefetchLevel != level) return false;
            // landed since: consume completed loads into _textures so the gate opens on the same frame they land
            _landedScratch.Clear();
            foreach (var t in _missingTextures)
                if (_loads.TryGetValue(t, out var load) && load.Work != null && load.Work.IsCompleted)
                {
                    // MaterialFor builds the texture (and drops the missing name on the next Build); probing the
                    // completed load here keeps this count honest without building a whole capture.
                    var r = load.Work.IsCompletedSuccessfully ? load.Work.Result : null;
                    if (r != null && r.width > 0 && r.height > 0 && r.Pixels.LongLength == 4L * r.width * r.height)
                        _landedScratch.Add(t);
                }
            foreach (var t in _landedScratch) _missingTextures.Remove(t);
            return _missingTextures.Count > 0;
        }
        internal int BuiltIndicesForTest => _usedIndices;

        /// <summary>Review (B197), for EditMode tests: runs Build on Capture with synthetic owners and a dummy texture.</summary>
        internal void BuildForTest(string level, uint[] ownerWords, Texture2D texture, bool bumpRevision = true)
        {
            _level = level;
            int need = 4 + 4 * ownerWords.Length;
            if (_owners.Bytes.Length < need) _owners.Bytes = new byte[need];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(_owners.Bytes.AsSpan(0, 4), (uint)ownerWords.Length);
            for (int i = 0; i < ownerWords.Length; i++)
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(_owners.Bytes.AsSpan(4 + 4 * i, 4), ownerWords[i]);
            _owners.Index(need, Capture.Draws.Count);
            if (texture != null)
            {
                for (int i = 0; i < Capture.Draws.Count; i++)
                {
                    string t = Capture.Draws[i].Texture;
                    if (!string.IsNullOrEmpty(t) && !IsFrameBuffer(t) && t != RwttTextureName && !_textures.ContainsKey(t))
                        _textures[t] = texture;
                }
            }
            if (bumpRevision) Revision++;
            Build(Capture.Update, null);
        }

        internal void DisposeForTest()
        {
            foreach (var m in _materials.Values) CoreUtils.Destroy(m);
            _materials.Clear();
            _textures.Clear();
            CoreUtils.Destroy(_mesh);
            CoreUtils.Destroy(_atMesh);
            Rwtt.Dispose();
        }

        /// <summary>
        /// Lane B248 review (diagnostic for <c>--rlf-census</c>): one line per draw of the shown capture: its key, share
        /// of the view, texture, pass, vertex count, flags, look (form, blend) and its vertices' colour range (and the
        /// blend start's while blending); every vertex (point, colour, UV, drawn or not) of a draw covering over 3% of the
        /// view or with colours out of range. A frame with stray colours can be tied to the draw that made it.
        /// </summary>
        internal void CensusDraws(Action<string> line, bool everyVertex = false)
        {
            var c = Capture;
            line($"capture update={c.Update} draws={c.Draws.Count} verts={c.VertexCount} parts={_parts.Count} "
                + $"atParts={_atParts.Count} blending={_blend.Blending} matched={_blend.Matched} weight={BlendWeight:F3} level={_level} growthHeld={_growth.Held}");
            // lane B271: the screen distortion grid (its cells, where they sample, their tint)
            line($"distortion flags={c.DistortionFlags:X} verts={c.DistortionVertices} indices={c.DistortionIndices}");
            line($"clips scenery={Shader.GetGlobalVector("_FfxuSceneryBounds")} see={Shader.GetGlobalVector("_ffxu_see_from")} mirror={Shader.GetGlobalFloat("_FfxuWaterMirror")}");
            if (StateView3D.ClassicCamera is { } cam)
                line($"camera pos={cam.transform.position} fwd={cam.transform.forward} near={cam.nearClipPlane} far={cam.farClipPlane} fov={cam.fieldOfView}");
            if (everyVertex && (c.DistortionFlags & 1) != 0)
            {
                for (int k = 0; k < c.DistortionVertices; k++)
                {
                    var p = c.DistortionPositions[k]; var uv = c.DistortionUvs[k]; var col = c.DistortionColours[k];
                    line($"  d{k} p=({p.x:F3},{p.y:F3}) uv=({uv.x:F3},{uv.y:F3}) c=({col.r:F3},{col.g:F3},{col.b:F3},{col.a:F3})");
                }
                var tri = new System.Text.StringBuilder("  tris");
                for (int k = 0; k < c.DistortionIndices; k++) tri.Append(' ').Append(c.DistortionTriangles[k]);
                line(tri.ToString());
            }
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var d = c.Draws[i];
                var l = LookOf(d, c.Blends);
                Vector4 lo = new(9, 9, 9, 9), hi = new(-9, -9, -9, -9), slo = lo, shi = hi;
                bool starts = _blend.Blending;
                int end = Math.Min(d.First + d.Vertices, c.VertexCount);
                for (int k = d.First; k < end; k++)
                {
                    Vector4 v = c.Colours[k]; lo = Vector4.Min(lo, v); hi = Vector4.Max(hi, v);
                    if (starts && _blend.StartColours.Length > k)
                    {
                        Vector4 s = _blend.StartColours[k]; slo = Vector4.Min(slo, s); shi = Vector4.Max(shi, s);
                    }
                }
                float share = ViewShare(c, d);
                line($"draw {i} key={d.Key:X} share={share:F3} tex={d.Texture} pass={d.Pass} verts={d.Vertices} held={d.HeldVertices} "
                    + $"flags={d.Flags:X} tech={d.Technique} form={l.Form} tx={l.Textured} src={l.Src} dst={l.Dst} op={l.Op} "
                    + $"mask={l.Mask} col={Range(lo, hi)}" + (starts ? $" start={Range(slo, shi)}" : ""));
                if (!everyVertex && share <= 0.03f && hi.x <= 1.5f && hi.y <= 1.5f && hi.z <= 1.5f && lo.x >= -0.001f && lo.y >= -0.001f)
                    continue;
                for (int k = d.First; k < end; k++)
                {
                    var p = c.Positions[k]; var col = c.Colours[k]; var uv = c.Uvs[k];
                    string from = "";
                    if (starts && _blend.StartColours.Length > k && _blend.StartPositions.Length > k)
                    {
                        // lane B479: where this vertex's blend starts (its own place and colour when not blended)
                        Vector4 s = _blend.StartColours[k]; var sp = _blend.StartPositions[k];
                        from = $" sp=({sp.x:F1},{sp.y:F1},{sp.z:F1}) s=({s.x:F3},{s.y:F3},{s.z:F3},{s.w:F3})";
                    }
                    line($"  v{k - d.First} ok={ValidVertex(c, k, l.Textured)} p=({p.x:F1},{p.y:F1},{p.z:F1}) "
                        + $"c=({col.r:F3},{col.g:F3},{col.b:F3},{col.a:F3}) uv=({uv.x:F3},{uv.y:F3})" + from);
                }
                if (everyVertex)
                {
                    // lane B271: the draw's own index list (relative to its first vertex)
                    var ix = new System.Text.StringBuilder($"  idx n={d.IndexCount}");
                    for (int k = 0; k < d.IndexCount && d.IndexFirst + k < c.Indices.Length; k++)
                        ix.Append(' ').Append(c.Indices[d.IndexFirst + k]);
                    line(ix.ToString());
                }
            }
        }

        private static string Range(Vector4 lo, Vector4 hi) =>
            $"{lo.x:F2}..{hi.x:F2}/{lo.y:F2}..{hi.y:F2}/{lo.z:F2}..{hi.z:F2}/{lo.w:F2}..{hi.w:F2}";

        internal bool HasPass(int pass)
        {
            foreach (var p in _parts) if (p.Pass == pass) return true;
            return AtOneHasPass(pass);
        }
        internal void DrawPass(RasterCommandBuffer cmd, int pass)
        {
            for (int i = 0; i < _parts.Count; i++)
                if (_parts[i].Pass == pass) cmd.DrawMesh(_mesh, Matrix4x4.identity, _parts[i].Material, i);
            // lane B43: the always-1x list's effects, drawn after the capture's (blended on the CPU: weight 1 is theirs)
            AtOneDrawPass(cmd, pass);
        }

        public void Dispose()
        {
            foreach (var m in _materials.Values) UnityEngine.Object.Destroy(m);
            foreach (var t in _textures.Values) UnityEngine.Object.Destroy(t);
            UnityEngine.Object.Destroy(_mesh);
            UnityEngine.Object.Destroy(_atMesh);
            Rwtt.Dispose();
        }
    }
}
