#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Cameras;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The battlers' avatars: each is the battler's own model, drawn at run time into its slot of one render
    /// texture (nothing of the game is stored). Every battler in the bar has one slot, however many rows it has,
    /// and every slot in use is drawn again every frame: all avatars move at the frame rate, and a battler is
    /// drawn once a frame. A picture is drawn at the size it has on screen (large for who acts and who is aimed
    /// at, small for the rest), so its pixels map one to one.
    ///
    /// A slot is drawn with a command buffer: the battler's renderers with their own materials, under a portrait
    /// camera's matrices (no camera object, no culling pass, no layer, nothing else of the scene). All slots go
    /// into one buffer and one render target, handed to the frame's render context just before its cameras render:
    /// the models are posed and skinned for this frame by then, the framing is read off the same posed bones (a
    /// fast move cannot leave the picture), and the draws run with the frame's own on the render thread. Running
    /// the buffer at once instead cost the main thread three times as much (measured: README, "Avatars").
    /// </summary>
    internal sealed class BattlePortraits
    {
        /// <summary>Slots (the bar has at most 12 rows, so at most 12 battlers), in a square of <see cref="Columns"/>.</summary>
        internal const int Cells = 16, Columns = 4;
        /// <summary>Pixels kept free between two slots, so that a picture's rim never samples its neighbour.</summary>
        private const int Gutter = 2;
        private const float Fov = 22f;

        private struct Cell
        {
            /// <summary>The slot's corner in the texture. The picture fills <see cref="Size"/> pixels from it.</summary>
            public Vector2Int At;
            /// <summary>The battler shown (-1: free), the size asked for, the size last drawn at, and its canvas render size.</summary>
            public int Battler, Size, Shown, CanvasSize, HeldDraws;
            public bool Ready, Framed;
            /// <summary>Review B272, for the checks: the last draw was a reserve member (the party-switch list).</summary>
            public bool Reserve;
            public string Why;
            /// <summary>For the checks: how the picture was framed last (<see cref="Aim"/>'s path).</summary>
            public string? Path;
            public Vector3 Box, HeadIn;
            public double Drawn;
            /// <summary>The bar's pass that last asked for this slot.</summary>
            public int Used;
            // where the portrait camera looks (its turns and zooms are eased)
            public Vector3 Centre, Direction;
            public float Radius;
            /// <summary>Framed on a face part, how far it reaches from the centre (0: not): what stands between it and the camera (a raised arm) is not drawn.</summary>
            public float Close;
            /// <summary>
            /// A fiend's backdrop (linear): <see cref="Back"/> eases to <see cref="BackTo"/>, the fiend's own colour turned
            /// round and darkened once its picture has been read (<see cref="Tone"/>: 0 not yet, 1 being read, 2 read).
            /// </summary>
            public Color Back, BackTo;
            public int Tone;
            public double ToneAt;
            /// <summary>
            /// Lane B402: the crop to the drawn pixels (<see cref="PortraitCrop"/>) read with the colours, eased in from
            /// none as the backdrop is; and the studio light's lift for a dark fiend.
            /// </summary>
            public PortraitCrop.Crop Crop, CropTo;
            public float Lift, LiftTo;
        }
        internal struct Draw
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh, Pass, Queue;
        }
        private sealed class DrawList
        {
            public ClassicLibrary.Instance? Model;
            public double Built, First;
            public int MirrorRevision = -1;
            // a person's head, from the skeleton as it was bound: the lowest and the highest bone of its top
            // (-2: not looked for yet, -1: not found), and the body's size when it was first framed
            public int Head = -2, Crown = -1;
            public Transform? HeadBone, CrownBone;
            public Vector3 CrownLocal;
            public bool HasCrownLocal;
            public float Height;
            /// <summary>Lane B173: whether this DrawList was built against a mapped IRigView (reset if toggled).</summary>
            public bool Mapped;

            // lane B28: a fiend's or an aeon's face, the part of its skin its head point's bone moves (-2: not looked
            // for yet, -1: none), as a box in that bone's space
            public int Face = -2;
            public Transform? FaceBone;
            public Vector3 FaceMin, FaceMax;
            public bool FaceLogged;
            // lane B37: the body's points, sampled once and posed every frame (PortraitBody); the framing mode,
            // decided once (Auto: not yet)
            public PortraitBody? Body;
            public bool Sampled;
            /// <summary>A rigid body's shapes over its first frames, until its mode is decided.</summary>
            public readonly List<PortraitShape> Shapes = new();
            public PortraitMode Mode;
            public string? ModeWhy;
            public readonly List<Draw> Draws = new();
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out"), FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient"), LightDirs = Shader.PropertyToID("_ffx_light_dirs"),
            LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly Vector4 NoFog = new(65536, 65537, 1, 0);
        // An avatar is lit the same in every room (a dark cave would leave it unreadable): one soft key light
        // from over the camera's shoulder, a dim one from behind for the outline, and an even ambient.
        private static readonly Vector4 StudioAmbient = new(.50f, .50f, .52f, 0);
        private static readonly Vector4[] StudioColours = { new(.72f, .70f, .64f, 0), new(.22f, .26f, .32f, 0), Vector4.zero };
        private readonly Vector4[] _studioDirs = new Vector4[3];
        private readonly List<Vector4> _roomDirs = new(), _roomColours = new();
        /// <summary>
        /// What stands behind a party member, and behind a fiend until its own colours are known (linear values). A
        /// fiend's backdrop then turns away from its colours (<see cref="Contrast"/>): a purple one on purple is lost.
        /// </summary>
        private static readonly Color PartyBack = new(.016f, .060f, .078f, 1), FoeBack = new(.012f, .011f, .014f, 1),
            // behind a duel's opponents: the turn row's own foe colour (.ctb-foe .ctb-disc, #2b1128), linear
            RivalBack = new(.024f, .0056f, .021f, 1);
        private readonly Cell[] _cells = new Cell[Cells];
        private readonly List<DrawList> _lists = new();
        private readonly List<Material> _materials = new();
        private readonly List<ushort> _heldSlots = new(8);
        // lane B284: the held models drawn in a cell (a reserve member's from ReserveGearStage, others' from the game's actors)
        private readonly List<ClassicLibrary.Instance> _heldModels = new(8);
        private readonly List<ushort> _portraitSlots = new(24);
        private readonly List<Draw> _cellDraws = new(32);
        // skinned battlers the main camera does not see are still posed, so that their avatars are not stale
        private readonly List<SkinnedMeshRenderer> _offscreen = new();
        // skins whose forceMatrixRecalculationPerRender was set to true in the current / previous render pass
        private readonly List<SkinnedMeshRenderer> _forcedSkins = new(16);
        private readonly List<SkinnedMeshRenderer> _forcedSkinsPrev = new(16);
        private CommandBuffer? _commands;
        private int _big, _small, _focus = -1, _target = -1;
        private double _now;
        // where each side stands this frame (an avatar is seen from its opponents' side)
        private Vector3 _partyAt, _foesAt;
        private int _partyCount, _foeCount;
        /// <summary>
        /// A slot is in use while a row asked for it in the bar's newest pass or the one before (<see cref="Pass"/>).
        /// Passes are counted, not timed: however long a frame takes, a slot that every pass asks for never lapses.
        /// </summary>
        private const int InUsePasses = 2;
        private int _pass;

        /// <summary>
        /// The bar starts laying out its rows: the slots it asks for until the next pass are the ones in use.
        /// <paramref name="focus"/> and <paramref name="target"/> (-1: nobody) are shown large, at
        /// <paramref name="big"/> screen pixels, the others at <paramref name="small"/>.
        /// </summary>
        internal void Pass(int focus, int target, int big, int small)
        {
            _pass++; _focus = focus; _target = target;
            big = Mathf.Clamp(big, 16, 512); small = Mathf.Clamp(small, 8, big);
            if (big == _big && small == _small) return;
            // the window changed size: new slots, every picture drawn again
            Release();
            Layout(big, small);
            for (int i = 0; i < Cells; i++) _cells[i].Ready = false;
            Version++;
        }
        private bool InUse(in Cell c) => c.Battler >= 0 && _pass - c.Used < InUsePasses;

        internal RenderTexture? Texture { get; private set; }
        /// <summary>For the checks: resolved 1x pre-outline colour and coverage alpha copy when <see cref="KeepDiagnostics"/> is set.</summary>
        internal RenderTexture? PreOutlineTexture => _preCopy;
        /// <summary>For the checks: keeps a 1x pre-outline copy of the resolved canvas each frame.</summary>
        internal static bool KeepDiagnostics;
        /// <summary>For the cost check: skips the avatars' render while keeping their texture displayed in the bar.</summary>
        internal static bool SkipRender;
        /// <summary>
        /// Lane B108, for before/after checks (<c>--no-offscreen-portraits</c>): disables posing/drawing CTB battlers
        /// that are culled by the game's camera (restoring the old off-camera freeze).
        /// </summary>
        internal static bool OffscreenFreeze = GameSettings.Flag("no-offscreen-portraits");
        internal int CulledDrawnLast { get; private set; }
        internal int ActiveMsaa => _canvasMsaa;
        internal GraphicsFormat ActiveCanvasFormat => _canvasFormat;
        internal int CanvasWidth => _canvas != null ? _canvas.width : 0;
        internal int CanvasHeight => _canvas != null ? _canvas.height : 0;
        /// <summary>For the checks: whether any portrait render target is currently allocated.</summary>
        internal bool HasRenderTargets => Texture != null || _canvas != null || _probe != null || _preCopy != null;
        /// <summary>For the checks: the offscreen supersampled canvas render target.</summary>
        internal RenderTexture? CanvasForTest => _canvas;

        private int CanvasSlot => PortraitOutlineMask.CanvasSlotSize(_big);
        private Vector2Int CanvasAt(int cell)
        {
            int stride = CanvasSlot + Gutter;
            return new Vector2Int(cell % Columns * stride, cell / Columns * stride);
        }
        internal int Width => Columns * (_big + Gutter);
        internal int Height => (Cells + Columns - 1) / Columns * (_big + Gutter);
        /// <summary>Counts up when a cell's picture becomes available or is dropped.</summary>
        internal int Version { get; private set; }
        /// <summary>For the checks: slots drawn since the start, and in the newest frame the slots in use and those drawn.</summary>
        internal long Drawn { get; private set; }
        internal int InUseCount { get; private set; }
        internal int DrawnLast { get; private set; }
        /// <summary>
        /// For the cost check: the time and the allocations of drawing the avatars, and of that the time spent
        /// handing the draws to the render context.
        /// </summary>
        internal static bool Measure;
        internal static long Ticks, Bytes, ExecuteTicks;

        private Snapshot? _request;
        private BattleView? _requestView;
        private double _requestAt;

        internal BattlePortraits()
        {
            for (int i = 0; i < Cells; i++) _cells[i].Battler = -1;
            RenderPipelineManager.beginContextRendering += BeforeRendering;
            Application.quitting += Quit;
        }

        private void Quit() => Dispose();

        /// <summary>Releases all GPU resources and unsubscribes from render callbacks.</summary>
        internal void Dispose()
        {
            RenderPipelineManager.beginContextRendering -= BeforeRendering;
            Application.quitting -= Quit;
            _request = null; _requestView = null;
            StateView3D.Instance?.ClearPortraitSlots();
            Release();
            _lists.Clear();
            _airshipMap = null;
            _airshipDraws.Clear();
            ResetOffscreenSkins();
        }

        private void ClearForcedSkins()
        {
            if (_forcedSkins.Count == 0 && _forcedSkinsPrev.Count == 0) return;
            for (int i = 0; i < _forcedSkins.Count; i++)
                if (_forcedSkins[i] != null) _forcedSkins[i].forceMatrixRecalculationPerRender = false;
            _forcedSkins.Clear();
            for (int i = 0; i < _forcedSkinsPrev.Count; i++)
                if (_forcedSkinsPrev[i] != null) _forcedSkinsPrev[i].forceMatrixRecalculationPerRender = false;
            _forcedSkinsPrev.Clear();
        }

        private void ResetOffscreenSkins()
        {
            ClearForcedSkins();
            for (int i = 0; i < _offscreen.Count; i++)
                if (_offscreen[i] != null)
                {
                    _offscreen[i].updateWhenOffscreen = false;
                    _offscreen[i].forceMatrixRecalculationPerRender = false;
                }
            _offscreen.Clear();
        }

        /// <summary>
        /// Lane B108: stops off-camera portrait posing and clears any forced skinning flags when the CTB bar is hidden
        /// (e.g. during Overdrives, Summons, battle cutscenes, or the victory/results screen).
        /// </summary>
        internal void StopOffscreen()
        {
            StateView3D.Instance?.ClearPortraitSlots();
            ClearForcedSkins();
        }

        /// <summary>
        /// Lane B108: collects the actor slots whose CTB avatars should stay posed on <see cref="StateView3D.HiddenLayer"/>
        /// when hidden by the game's camera. Held weapons are added only when their holder is not drawn normally, so an
        /// intentionally hidden weapon (e.g. Wakka's thrown Blitzball, <c>+0x1d == 0</c>) on a visible holder is never
        /// unhidden.
        /// </summary>
        internal static void CollectPortraitSlots(Snapshot s, BattleView v, IReadOnlyList<int> activeBattlers, List<ushort> into)
        {
            into.Clear();
            for (int i = 0; i < activeBattlers.Count; i++)
            {
                // Never gate on b.Shown (+0xdd2): lane B92 minions (e.g. Echuilles's Sinscales) clear +0xdd2 while
                // still active in the CTB bar. Gate on InOrder (+0xdd7 && !dead && !stone) so fled, ejected, benched,
                // dead, or unspawned battlers hidden with msSetChrVisibleReq (0x12) are never posed on HiddenLayer.
                if (v.Find(activeBattlers[i]) is not { Slot: >= 0, InOrder: true, Dead: false } b) continue;
                ushort slot = (ushort)b.Slot;
                into.Add(slot);
                if (ActorGroup.Disabled) continue;
                Actor? holder = null;
                for (int a = 0; a < s.Actors.Count; a++)
                    if (s.Actors[a].Slot == slot) { holder = s.Actors[a]; break; }
                // Only unhide held weapons onto HiddenLayer when the holder itself is camera-hidden/culled.
                if (holder != null && !GameStateView.Drawn(holder))
                    ActorGroup.CollectHeldSlots(s.Actors, b.Slot, into, v);
            }
        }

        private readonly List<int> _activeBattlers = new(Cells);

        /// <summary>Asks for this frame's avatars: they are drawn once the frame's models are posed and skinned.</summary>
        internal void Request(Snapshot s, BattleView v, double now)
        {
            _request = s; _requestView = v; _requestAt = now;
            if (StateView3D.Instance is { } world)
            {
                if (OffscreenFreeze || SkipRender || !v.InBattle)
                {
                    world.ClearPortraitSlots();
                    ClearForcedSkins();
                }
                else
                {
                    _activeBattlers.Clear();
                    for (int i = 0; i < Cells; i++)
                        if (InUse(_cells[i])) _activeBattlers.Add(_cells[i].Battler);
                    CollectPortraitSlots(s, v, _activeBattlers, _portraitSlots);
                    world.SetPortraitSlots(_portraitSlots);
                }
            }
        }

        /// <summary>
        /// Lane B108: whether an actor is visible for CTB avatar rendering — either drawn normally by the game,
        /// culled only by <c>Ch_CullByDistance</c>, or hidden only by the battle camera (<c>MsSetChrVisibleCamera</c>,
        /// <c>HIDE_BATTLE | HIDE_EFFECT</c>) while its bones stay live in the snapshot.
        /// </summary>
        internal static bool PortraitVisible(Actor actor, int magic) =>
            GameStateView.Drawn(actor)
            || (!OffscreenFreeze && (GameStateView.CulledByGameCamera(actor, magic) || GameStateView.HiddenByBattleCamera(actor, magic)));

        /// <summary>
        /// Lane B108: battler-aware portrait visibility. A normally drawn battler is always visible; a camera-hidden
        /// (<c>0x12</c>/<c>0x28</c>) battler is visible only while active in the CTB turn order (<c>InOrder &amp;&amp; !Dead</c>),
        /// so bench party members, fled/ejected battlers, and unspawned bosses are never posed or counted in <see cref="Sides"/>.
        /// </summary>
        internal static bool PortraitVisible(BattlerInfo b, Actor actor, int magic) =>
            GameStateView.Drawn(actor) || (b.InOrder && !b.Dead && PortraitVisible(actor, magic));

        private void BeforeRendering(ScriptableRenderContext context, List<UnityEngine.Camera> cameras)
        {
            if (_request is not { } s || _requestView is not { } v) return;
            // another view's own render (a map, a preview, the water mirror) may come first: wait for the frame's
            // (lane B160: and never inside an inverted one, where the avatars would be drawn inside out)
            if (!OffscreenStage.Allow(cameras) || StateView3D.ClassicCamera is { } main && !cameras.Contains(main)) return;
            _request = null;
            if (SkipRender) { ClearForcedSkins(); return; }
            long ticks = 0, bytes = 0;
            if (Measure) { ticks = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = AllocCounter.TotalBytes(); }
            Render(context, s, v, _requestAt);
            if (Measure)
            {
                Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
                long allocated = AllocCounter.Since(bytes);
                if (allocated >= 0) { if (Bytes >= 0) Bytes += allocated; }
                else Bytes = -1;
            }
        }

        private void Layout(int big, int small)
        {
            _big = big; _small = small;
            for (int i = 0; i < Cells; i++)
                _cells[i].At = new Vector2Int(i % Columns * (big + Gutter), i / Columns * (big + Gutter));
        }

        private static void DestroyObject(Object? obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private void ReleaseCanvas()
        {
            if (_canvas != null) { _canvas.Release(); DestroyObject(_canvas); _canvas = null; }
            if (_preCopy != null) { _preCopy.Release(); DestroyObject(_preCopy); _preCopy = null; }
            _canvasMsaa = 0;
            _canvasFormat = GraphicsFormat.None;
        }

        private void Release()
        {
            if (Texture != null) { Texture.Release(); DestroyObject(Texture); Texture = null; }
            ReleaseCanvas();
            if (_probe != null) { _probe.Release(); DestroyObject(_probe); _probe = null; }
            if (_outline != null) { DestroyObject(_outline); _outline = null; _outlineProps = null; }
            _probeCell = -1;
            for (int i = 0; i < Cells; i++) if (_cells[i].Tone == 1) _cells[i].Tone = 0;
            _commands?.Release(); _commands = null;
        }

        internal bool Ready(int cell) => (uint)cell < Cells && _cells[cell].Ready;
        /// <summary>The size, in pixels, of a slot's picture (it changes when its battler becomes large or small).</summary>
        internal int Size(int cell) => (uint)cell < Cells ? _cells[cell].Size : 0;
        /// <summary>For the checks: a battler's slot (-1: none), when a slot was last drawn, and all of a slot's pixels.</summary>
        internal int CellOf(int battler)
        {
            for (int i = 0; i < Cells; i++) if (_cells[i].Battler == battler && battler >= 0) return i;
            return -1;
        }
        internal double DrawnAt(int cell) => _cells[cell].Drawn;
        internal int HeldDrawCount(int cell) => (uint)cell < Cells ? _cells[cell].HeldDraws : 0;
        /// <summary>Review B272, for the checks: the slot holds a ready picture of a reserve member.</summary>
        internal bool IsReadyReserve(int cell) => (uint)cell < Cells && InUse(_cells[cell]) && _cells[cell].Ready && _cells[cell].Reserve;
        /// <summary>Lane B272: held weapons on <see cref="StateView3D.HiddenLayer"/> draw for culled CTB and reserve portraits.</summary>
        internal static bool AllowHeldLayer(int layer, bool culled, bool isReserve) =>
            layer != StateView3D.HiddenLayer || culled || isReserve;
        internal bool FramingOf(int cell, out Vector3 centre, out float radius)
        {
            if ((uint)cell < Cells && _cells[cell].Framed)
            {
                centre = _cells[cell].Centre;
                radius = _cells[cell].Radius;
                return true;
            }
            centre = default;
            radius = 0;
            return false;
        }
        internal RectInt Slot(int cell) => new RectInt(_cells[cell].At.x, _cells[cell].At.y, _big, _big);
        /// <summary>For the checks: what stands behind a slot's battler (linear).</summary>
        internal Color Backdrop(int cell) => BackOf(_cells[cell].Battler, _cells[cell].Back);

        /// <summary>
        /// What stands behind <paramref name="battler"/> (linear): a fiend's own colour, <paramref name="toned"/> for its
        /// contrast; one colour for the player's side, and one for the opponents in a duel. Those are people, framed and lit
        /// as the party is.
        /// </summary>
        internal static Color BackOf(int battler, Color toned) =>
            battler >= BattleHudView.FirstMonster ? toned : BattleSides.IsFoeOfViewer(battler) ? RivalBack : PartyBack;
        /// <summary>For the checks: fiends' slots in use whose backdrop has not yet settled on its contrast.</summary>
        internal int Toning
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Cells; i++)
                    if (InUse(_cells[i]) && _cells[i].Ready && _cells[i].Battler >= BattleHudView.FirstMonster && (_cells[i].Tone != 2 || _cells[i].Back != _cells[i].BackTo)) n++;
                return n;
            }
        }
        /// <summary>Slots in use that have no picture yet.</summary>
        internal int Pending
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Cells; i++) if (!_cells[i].Ready && InUse(_cells[i])) n++;
                return n;
            }
        }
        internal int ReadyCount { get { int n = 0; for (int i = 0; i < Cells; i++) if (_cells[i].Ready) n++; return n; } }

        /// <summary>The picture's rectangle in the texture, v up.</summary>
        internal Rect Uv(int cell)
        {
            var c = _cells[cell];
            return new Rect(c.At.x / (float)Width, c.At.y / (float)Height, c.Size / (float)Width, c.Size / (float)Height);
        }

        /// <summary>Forgets every picture and releases GPU render targets (battle end or title return).</summary>
        internal void Clear()
        {
            bool any = HasRenderTargets;
            for (int i = 0; i < Cells; i++)
            {
                any |= _cells[i].Battler >= 0;
                _cells[i].Battler = -1; _cells[i].Ready = _cells[i].Framed = false;
            }
            _request = null; _requestView = null;
            StateView3D.Instance?.ClearPortraitSlots();
            Release();
            _lists.Clear();
            _airshipMap = null;
            _airshipDraws.Clear();
            ResetOffscreenSkins();
            if (any) Version++;
        }

        /// <summary>For the checks: every cell in use and, without a picture, why.</summary>
        internal string Describe()
        {
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < Cells; i++)
            {
                var c = _cells[i];
                if (!InUse(c)) continue;
                line.Append(line.Length > 0 ? "; " : "").Append("slot ").Append(i).Append(" battler ").Append(c.Battler).Append(' ').Append(c.Size).Append(" px")
                    .Append(c.Ready ? " ready" : " no picture").Append(c.Ready || c.Why == null ? "" : " (" + c.Why + ")");
                if (c.Path != null)
                    line.Append(" framed ").Append(c.Path).Append(" (box ").Append(c.Box.ToString("F1"))
                        .Append(float.IsNaN(c.HeadIn.x) ? ", no head point)" : ", head point at " + c.HeadIn.ToString("F2") + " of it)");
                if (c.Framed) line.Append(" at ").Append(c.Centre.ToString("F1")).Append(" radius ").Append(c.Radius.ToString("F1"))
                    .Append(" from ").Append(c.Direction.ToString("F2"));
            }
            return line.ToString();
        }

        private static readonly List<Matrix4x4> Binds = new();
        private static readonly List<(int Element, float Y, Transform Bone)> Bound = new();
        private static readonly List<SkinnedMeshRenderer> RigSkins = new();

        /// <summary>
        /// Lane B173: resolves a person's head and crown bones through <see cref="Animation.IRigView"/> (canonical
        /// <c>Head</c>/<c>Neck</c> bones and head subtree / skinned top, never <c>"SkeletonNode_"</c> strings).
        /// </summary>
        internal static bool FindHeadFromRig(Animation.IRigView rig, out Transform? headBone, out Transform? crownBone,
            out Vector3 crownLocal, out bool hasCrownLocal, out float rigHeight)
        {
            headBone = null; crownBone = null; crownLocal = Vector3.zero; hasCrownLocal = false; rigHeight = 0f;
            var head = rig.Bone(Animation.CanonicalRig.Head) ?? rig.PosedSocketNode(Animation.CanonicalRig.SocketHead, Animation.CanonicalRig.Head);
            var neck = rig.Bone(Animation.CanonicalRig.Neck) ?? rig.PosedSocketNode(Animation.CanonicalRig.SocketNeck, Animation.CanonicalRig.Neck);
            if (head == null) head = neck;
            if (head == null) return false;

            headBone = head;
            // Pick the highest descendant of Head that sits above Head (e.g. HeadTop on StandInHumanoid; excludes
            // hanging hair/ponytail chains below Head).
            float headY = head.position.y;
            Transform? bestCrown = null;
            float bestY = headY + 1e-3f;
            FindHighestDescendant(head, ref bestCrown, ref bestY);
            if (bestCrown != null)
            {
                crownBone = bestCrown;
                hasCrownLocal = false;
            }
            else
            {
                // Model has no bone above Head: estimate crown from vertices weighted to Head, else Neck->Head span.
                crownBone = head;
                hasCrownLocal = true;
                float topUp = 0f;
                Vector3 upInHead = head.InverseTransformDirection(Vector3.up);
                if (upInHead.sqrMagnitude < 1e-6f) upInHead = Vector3.up;
                else upInHead.Normalize();
                RigSkins.Clear();
                rig.SkinnedRenderers(RigSkins);
                for (int s = 0; s < RigSkins.Count; s++)
                {
                    var skin = RigSkins[s];
                    if (skin == null || !skin.enabled || skin.sharedMesh is not { isReadable: true } mesh) continue;
                    var bones = skin.bones;
                    int j = -1;
                    for (int k = 0; k < bones.Length; k++) if (ReferenceEquals(bones[k], head)) { j = k; break; }
                    if (j < 0) continue;
                    mesh.GetVertices(FaceVertices); mesh.GetBoneWeights(FaceWeights); mesh.GetBindposes(Binds);
                    if (FaceWeights.Count == FaceVertices.Count && j < Binds.Count)
                    {
                        var into = Binds[j];
                        for (int v = 0; v < FaceVertices.Count; v++)
                        {
                            var w = FaceWeights[v];
                            int most = w.boneIndex0; float wt = w.weight0;
                            if (w.weight1 > wt) { most = w.boneIndex1; wt = w.weight1; }
                            if (w.weight2 > wt) { most = w.boneIndex2; wt = w.weight2; }
                            if (w.weight3 > wt) { most = w.boneIndex3; wt = w.weight3; }
                            if (most != j) continue;
                            Vector3 lp = into.MultiplyPoint3x4(FaceVertices[v]);
                            float proj = Vector3.Dot(lp, upInHead);
                            if (proj > topUp) topUp = proj;
                        }
                    }
                    FaceVertices.Clear(); FaceWeights.Clear(); Binds.Clear();
                }
                RigSkins.Clear();
                if (topUp > 1e-4f)
                    crownLocal = upInHead * topUp;
                else if (neck != null)
                {
                    float span = Vector3.Distance(head.position, neck.position);
                    crownLocal = head.InverseTransformPoint(head.position + Vector3.up * Mathf.Max(span * 2f, 0.2f));
                }
                else
                {
                    crownLocal = Vector3.zero;
                    hasCrownLocal = false;
                }
            }

            float crownWorldY = hasCrownLocal ? head.TransformPoint(crownLocal).y : crownBone.position.y;
            float baseY = float.PositiveInfinity;
            if (rig.RootTransform != null) baseY = rig.RootTransform.position.y;
            if (rig.Bone(Animation.CanonicalRig.LeftFoot) is { } fl) baseY = Mathf.Min(baseY, fl.position.y);
            if (rig.Bone(Animation.CanonicalRig.RightFoot) is { } fr) baseY = Mathf.Min(baseY, fr.position.y);
            if (float.IsFinite(baseY) && crownWorldY > baseY + 1e-3f) rigHeight = crownWorldY - baseY;
            return true;
        }

        private static void FindHighestDescendant(Transform parent, ref Transform? best, ref float bestY)
        {
            int count = parent.childCount;
            for (int i = 0; i < count; i++)
            {
                var child = parent.GetChild(i);
                if (Animation.ClothChainDriver.IsAutoClothBone(child.name)) continue;
                float y = child.position.y;
                if (y > bestY) { bestY = y; best = child; }
                FindHighestDescendant(child, ref best, ref bestY);
            }
        }

        /// <summary>
        /// The head of a model that stands upright as bound: of the bones in the top sixth of its height, the lowest
        /// (the head's own) and the highest (the crown). A bone's snapshot element is in its name. Which way is up
        /// in the bound pose is read off the posed bones (most keep their order from feet to head).
        /// </summary>
        private static void FindHead(ClassicLibrary.Instance model, DrawList list, Actor a, Animation.IRigView? rig)
        {
            list.Head = list.Crown = -1;
            list.HeadBone = list.CrownBone = null;
            list.HasCrownLocal = false;
            if (rig is { Mapped: true } && FindHeadFromRig(rig, out var hb, out var cb, out var cl, out bool hasCl, out float rigHeight))
            {
                list.Head = list.Crown = 0;
                list.HeadBone = hb;
                list.CrownBone = cb;
                list.CrownLocal = cl;
                list.HasCrownLocal = hasCl;
                if (rig.IsReplacement && rigHeight > 1e-2f) list.Height = rigHeight;
                Animation.RigReadAudit.NotePortraitHead(mapped: true);
                return;
            }
            Animation.RigReadAudit.NotePortraitHead(mapped: false);
            Bound.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer skin || part.Mesh == null) continue;
                var bones = skin.bones;
                part.Mesh.GetBindposes(Binds);
                for (int k = 0; k < bones.Length && k < Binds.Count; k++)
                    if (bones[k] != null && StateView3D.BoneDriver.TryParseSkeletonElement(bones[k].name, out int element) && element < a.Bones.Count)
                        Bound.Add((element, Binds[k].inverse.m13, bones[k]));
            }
            Binds.Clear();
            if (Bound.Count < 8) { Bound.Clear(); return; }
            float meanBound = 0, meanPosed = 0;
            foreach (var b in Bound) { meanBound += b.Y; meanPosed += GameStateView.BonePoint(a.World, a.Bones[b.Element].Matrix).y; }
            meanBound /= Bound.Count; meanPosed /= Bound.Count;
            float along = 0;
            foreach (var b in Bound) along += (b.Y - meanBound) * (GameStateView.BonePoint(a.World, a.Bones[b.Element].Matrix).y - meanPosed);
            PickHead(list, along < 0 ? -1 : 1);
        }

        /// <summary>For the checks: where a battler's root, bones and drawn meshes are.</summary>
        internal static string Where(Snapshot s, BattlerInfo b)
        {
            Actor? actor = null;
            foreach (var a in s.Actors) if (a.Slot == b.Slot) { actor = a; break; }
            if (actor == null) return "no actor";
            var root = GameStateView.FieldPoint(actor.Position);
            Vector3 min = root, max = root;
            for (int i = 0; i < actor.Bones.Count; i++)
            {
                var p = GameStateView.BonePoint(actor.World, actor.Bones[i].Matrix);
                if (i == 0) { min = max = p; continue; }
                min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            }
            string drawn = "no model";
            if (StateView3D.Instance?.ActorModel((ushort)b.Slot) is { } model && model.Parts.Count > 0)
            {
                drawn = "";
                foreach (var part in model.Parts)
                    if (part.Renderer != null)
                        drawn += $" [{part.Renderer.GetType().Name} {part.Renderer.name} {(part.Renderer.enabled ? "on" : "off")} at {part.Renderer.bounds.center:F1} size {part.Renderer.bounds.size:F1}]";
            }
            string head = b.HasHead ? $", head point {GameStateView.FieldPoint(new Vector3(b.HeadX, b.HeadY, b.HeadZ)):F1}" : "";
            return $"root {root:F1}{head}, {actor.Bones.Count} bones {min:F1}..{max:F1}, meshes {drawn}";
        }

        /// <summary>For the checks: the texture as a PNG.</summary>
        internal void Save(string path)
        {
            if (Texture == null) return;
            var active = RenderTexture.active;
            RenderTexture.active = Texture;
            var copy = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);
            copy.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            RenderTexture.active = active;
            var pixels = copy.GetPixels();
            for (int i = 0; i < pixels.Length; i++) { pixels[i] = pixels[i].gamma; pixels[i].a = 1; }
            copy.SetPixels(pixels);
            System.IO.File.WriteAllBytes(path, copy.EncodeToPNG());
            Object.Destroy(copy);
        }

        /// <summary>
        /// The slot of battler <paramref name="battler"/>, assigned when new. Every row of one battler has the same
        /// slot: it is drawn once a frame, however often it is shown.
        /// </summary>
        internal int Assign(int battler, bool forceBig = false)
        {
            int size = AllLarge || forceBig || battler == _focus || battler == _target ? _big : _small, free = -1, oldest = -1;
            for (int i = 0; i < Cells; i++)
            {
                ref var c = ref _cells[i];
                if (c.Battler == battler)
                {
                    c.Used = _pass;
                    if (c.Size != size) { c.Size = size; Version++; }
                    return i;
                }
                if (c.Battler < 0) { if (free < 0) free = i; }
                else if (oldest < 0 || c.Used < _cells[oldest].Used) oldest = i;
            }
            int cell = free >= 0 ? free : oldest;
            ref var taken = ref _cells[cell];
            if (taken.Ready) Version++;
            taken.Battler = battler; taken.Size = size; taken.Ready = taken.Framed = false; taken.Used = _pass;
            taken.Back = taken.BackTo = FoeBack; taken.Tone = 0;
            taken.Crop = taken.CropTo = PortraitCrop.Crop.None; taken.Lift = taken.LiftTo = 1;
            return cell;
        }

        /// <summary>Draws every slot in use.</summary>
        private void Render(ScriptableRenderContext context, Snapshot s, BattleView v, double now)
        {
            _now = now;
            InUseCount = DrawnLast = CulledDrawnLast = 0;
            // the world shows the battle once its map is up: until then the models stand where they last were
            if (_big == 0 || !v.InBattle || StateView3D.Instance is not { } world || world.MapLevel != s.World.Level) { ClearForcedSkins(); return; }
            for (int i = 0; i < Cells; i++) if (InUse(_cells[i])) InUseCount++;
            if (InUseCount == 0) { ClearForcedSkins(); return; }
            EnsureTargets();
            Sides(s, v);
            var cmd = _commands!;
            cmd.Clear();
            // Pass 1: draw every active slot into the supersampled MSAA offscreen canvas (alpha cleared to 0 = uncovered)
            var colorStore = _canvasMsaa > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
            cmd.SetRenderTarget(_canvas!, RenderBufferLoadAction.DontCare, colorStore,
                RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            // the classic shaders write display values for the game's gamma target; here they write linear ones,
            // which the UI reads back as any picture. The room's fog is for the room's camera, not this one.
            var fog = Shader.GetGlobalVector(FogId);
            var ambient = Shader.GetGlobalVector(AmbientId);
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);
            cmd.SetGlobalFloat(LinearOut, 1);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(AmbientId, StudioAmbient);
            cmd.SetGlobalVectorArray(LightColours, StudioColours);
            // lane B207: the room's see-through circle and 2D scenery clip are not this stage's
            var roomClip = OffscreenRoomClip.Begin(cmd);
            _drawnMask = _outlined = _shrunkMask = 0;
            _forcedSkinsPrev.Clear();
            for (int i = 0; i < _forcedSkins.Count; i++) _forcedSkinsPrev.Add(_forcedSkins[i]);
            _forcedSkins.Clear();
            for (int i = 0; i < Cells; i++)
                if (InUse(_cells[i]) && DrawCell(cmd, world, i, s, v, now)) DrawnLast++;
            // Clear forceMatrixRecalculationPerRender on any skin that was forced last frame but not this frame
            // (e.g. a battler that died, swapped out, returned on-camera, or stopped drawing under OffscreenFreeze).
            for (int i = 0; i < _forcedSkinsPrev.Count; i++)
            {
                var prev = _forcedSkinsPrev[i];
                if (prev != null && !_forcedSkins.Contains(prev))
                    prev.forceMatrixRecalculationPerRender = false;
            }
            _forcedSkinsPrev.Clear();
            cmd.DisableScissorRect();
            Probe(cmd);
            Outline(cmd);
            cmd.SetGlobalFloat(LinearOut, 0);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            OffscreenRoomClip.End(cmd, in roomClip);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
            if (DrawnLast == 0) return;
            long at = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            // the context copies the buffer and runs it ahead of the cameras' own commands
            context.ExecuteCommandBuffer(cmd);
            if (Measure) ExecuteTicks += System.Diagnostics.Stopwatch.GetTimestamp() - at;
        }

        internal void EnsureTargets()
        {
            if (_big <= 0) return;
            if (Texture == null)
            {
                // single-sampled opaque atlas for UI Toolkit; models draw into the supersampled MSAA _canvas and resolve here
                Texture = new RenderTexture(Width, Height, 0, PortraitOutlineMask.ResolveAtlasFormat())
                { name = "FFXU battle portraits", antiAliasing = 1, useMipMap = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                if (Texture.Create())
                {
                    var all = RenderTexture.active;
                    RenderTexture.active = Texture;
                    GL.Clear(false, true, Color.black);
                    RenderTexture.active = all;
                }
                _commands ??= new CommandBuffer { name = "FFXU battle portraits" };
            }
            EnsureCanvas();
        }

        private void EnsureCanvas()
        {
            int stride = CanvasSlot + Gutter;
            int cw = Columns * stride;
            int ch = (Cells + Columns - 1) / Columns * stride;
            if (_canvas != null && _canvas.width == cw && _canvas.height == ch) return;
            ReleaseCanvas();
            _canvasFormat = PortraitOutlineMask.ResolveCanvasFormat();
            var depthFormat = PortraitOutlineMask.ResolveDepthFormat();
            var desc = new RenderTextureDescriptor(cw, ch, _canvasFormat, depthFormat)
            {
                msaaSamples = PortraitOutlineMask.TargetMsaa,
                bindMS = false,
                useMipMap = false,
                autoGenerateMips = false,
            };
            int supportedMsaa = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(supportedMsaa, PortraitOutlineMask.TargetMsaa);
            _canvas = new RenderTexture(desc)
            { name = "FFXU battle portraits (canvas)", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _canvas.Create();
            _canvasMsaa = Mathf.Max(1, _canvas.antiAliasing);
        }

        /// <summary>Where the player's side and its foes stand (the middle of each side's standing battlers).</summary>
        internal void Sides(Snapshot s, BattleView v)
        {
            _partyAt = _foesAt = Vector3.zero; _partyCount = _foeCount = 0;
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var o = v.Battlers[i];
                if (o.Slot < 0 || o.Dead) continue;
                foreach (var other in s.Actors)
                {
                    if (other.Slot != o.Slot || !PortraitVisible(o, other, s.Effects.Magic)) continue;
                    if (o.IsFoe) { _foesAt += GameStateView.FieldPoint(other.Position); _foeCount++; }
                    else { _partyAt += GameStateView.FieldPoint(other.Position); _partyCount++; }
                    break;
                }
            }
        }

        /// <summary>A slot that could not be drawn keeps its picture, unless that was taken at another size.</summary>
        private bool Skip(ref Cell c, string why)
        {
            c.Why = why;
            if (c.Ready && c.Shown != c.Size) { c.Ready = false; Version++; }
            return false;
        }

        /// <summary>Lane B85: assigns a portrait cell at large resolution for a reserve party member in Change (0xa).</summary>
        internal int AssignReserve(int battler) => Assign(battler, forceBig: true);

        private static readonly Vector3 ReserveDirection = (Quaternion.AngleAxis(22f, Vector3.up) * new Vector3(0f, 0.14f, -1f)).normalized;

        /// <summary>
        /// Lane B85, refit by B145: frames a reserve party member staged on <c>HiddenLayer</c> (facing -Z, matching
        /// <c>LoadingView</c>) as an active member's portrait is framed (<see cref="PersonFrame"/>): its head and crown
        /// bones, found once from the pose it was bound in and followed as its idle moves them, and its body's
        /// height when first framed, so reserve and active pictures are the same scale. Upper bounds when the
        /// skeleton has no head to find.
        /// </summary>
        private static bool AimReserve(ClassicLibrary.Instance model, DrawList list, Animation.IRigView? rig,
            out Vector3 centre, out Vector3 direction, out float radius)
        {
            centre = Vector3.zero; direction = ReserveDirection; radius = 0;
            if (!BodyBounds(model.Parts, out var box)) return false;
            if (list.Head == -2)
            {
                list.Height = 0f;
                FindHeadStaged(model, list, rig);
                // the idle stands upright with its arms down, as an active member does when first framed; a member
                // in its rest pose holds its arms out, so its height is the box's, never its arm span
                if (list.Height <= 1e-3f)
                    list.Height = box.size.y > 1e-3f ? box.size.y : Mathf.Max(box.size.x, box.size.z);
            }
            if (!(list.Height > 1e-3f)) return false;
            if (list.HeadBone != null && list.CrownBone != null)
            {
                Vector3 crownPos = list.HasCrownLocal ? list.HeadBone.TransformPoint(list.CrownLocal) : list.CrownBone.position;
                PersonFrame(list.HeadBone.position, crownPos, list.Height, out centre, out radius);
            }
            else
            {
                radius = .19f * list.Height;
                centre = new Vector3(box.center.x, box.max.y - .13f * box.size.y, box.center.z);
            }
            return radius > 1e-3f && !float.IsNaN(centre.x + centre.y + centre.z);
        }

        /// <summary>
        /// Lane B145: <see cref="FindHead"/> for a model the game does not pose (a reserve member): which way is up in
        /// the bound pose is read off the bones as FFXU stages them (upright, on <c>HiddenLayer</c>).
        /// </summary>
        private static void FindHeadStaged(ClassicLibrary.Instance model, DrawList list, Animation.IRigView? rig)
        {
            list.Head = list.Crown = -1;
            list.HeadBone = list.CrownBone = null;
            list.HasCrownLocal = false;
            if (rig is { Mapped: true } && FindHeadFromRig(rig, out var hb, out var cb, out var cl, out bool hasCl, out float rigHeight))
            {
                list.Head = list.Crown = 0;
                list.HeadBone = hb;
                list.CrownBone = cb;
                list.CrownLocal = cl;
                list.HasCrownLocal = hasCl;
                if (rig.IsReplacement && rigHeight > 1e-2f) list.Height = rigHeight;
                Animation.RigReadAudit.NotePortraitHead(mapped: true);
                return;
            }
            Animation.RigReadAudit.NotePortraitHead(mapped: false);
            Bound.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer skin || part.Mesh == null) continue;
                var bones = skin.bones;
                part.Mesh.GetBindposes(Binds);
                for (int k = 0; k < bones.Length && k < Binds.Count; k++)
                    if (bones[k] != null && StateView3D.BoneDriver.TryParseSkeletonElement(bones[k].name, out int element))
                        Bound.Add((element, Binds[k].inverse.m13, bones[k]));
            }
            Binds.Clear();
            if (Bound.Count < 8) { Bound.Clear(); return; }
            float meanBound = 0, meanPosed = 0;
            foreach (var b in Bound) { meanBound += b.Y; meanPosed += b.Bone.position.y; }
            meanBound /= Bound.Count; meanPosed /= Bound.Count;
            float along = 0;
            foreach (var b in Bound) along += (b.Y - meanBound) * (b.Bone.position.y - meanPosed);
            PickHead(list, along < 0 ? -1 : 1);
        }

        /// <summary>Of the bound bones in the top sixth (up being <paramref name="up"/>), the lowest and the highest.</summary>
        private static void PickHead(DrawList list, float up)
        {
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            foreach (var b in Bound) { lo = Mathf.Min(lo, up * b.Y); hi = Mathf.Max(hi, up * b.Y); }
            float band = hi - (hi - lo) / 6, head = float.PositiveInfinity, crown = float.NegativeInfinity;
            foreach (var b in Bound)
            {
                float y = up * b.Y;
                if (y < band) continue;
                if (y < head) { head = y; list.Head = b.Element; list.HeadBone = b.Bone; }
                if (y > crown) { crown = y; list.Crown = b.Element; list.CrownBone = b.Bone; }
            }
            Bound.Clear();
            if (list.Crown < 0) { list.Head = -1; list.HeadBone = list.CrownBone = null; }
        }

        /// <summary>
        /// Lane B339: the game's CTB icon type (<c>MsGetRamChrIconType</c>, actor <c>+0x5c2</c>) that draws the airship
        /// icon (<c>0x1d3</c>) in <c>TODrawBtlCtbParts</c> (Cid in every airship battle: Evrae, Sin Left/Right Fin).
        /// </summary>
        internal const int AirshipIconType = 0x17;
        private const float AirshipMaxPartExtent = 3000f;
        private ClassicLibrary.Instance? _airshipMap;
        private double _airshipBuilt = -100;
        private int _airshipMirrorRevision = -1;
        private readonly List<Draw> _airshipDraws = new(64);
        internal bool HasAirshipCache => _airshipMap != null || _airshipDraws.Count > 0;

        /// <summary>True iff <paramref name="b"/> is an enemy-side battler whose game CTB icon type is the airship (<see cref="AirshipIconType"/>).</summary>
        internal static bool IsAirshipBattler(BattlerInfo? b) =>
            b != null && b.Monster && b.IconType == AirshipIconType;

        /// <summary>Why an airship battler (<c>IconType == 0x17</c>) cannot be drawn yet, or null when ready.</summary>
        internal static string? AirshipBlockReason(bool hasActor, bool actorVisible, bool hasMap)
        {
            if (!hasActor) return "no actor";
            if (!actorVisible) return "hidden";
            if (!hasMap) return "no airship";
            return null;
        }

        internal IReadOnlyList<Draw> AirshipDrawsFor(ClassicLibrary.Instance map, double now) => AirshipDrawsOf(map, now);

        /// <summary>True iff a map part's world bounds belong to the airship itself rather than a sky dome or horizon skirt.</summary>
        internal static bool IsAirshipMapPart(Bounds bounds, bool isSkirt)
        {
            if (isSkirt) return false;
            Vector3 sz = bounds.size;
            if (!float.IsFinite(sz.x) || !float.IsFinite(sz.y) || !float.IsFinite(sz.z)) return false;
            float max = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
            return max > 1e-3f && max <= AirshipMaxPartExtent;
        }

        /// <summary>Frames the whole airship side-on to its longest horizontal axis with a subtle 3/4 bow angle and gentle elevation.</summary>
        internal static bool AimAirship(Bounds box, Vector3 cameraPos, out Vector3 centre, out Vector3 direction, out float radius)
        {
            centre = box.center;
            direction = Vector3.right;
            radius = 0f;
            Vector3 sz = box.size;
            if (!float.IsFinite(sz.x + sz.y + sz.z) || Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)) <= 1e-3f)
                return false;

            bool longZ = sz.z >= sz.x;
            Vector3 raw;
            if (longZ)
            {
                float side = cameraPos.x < centre.x ? -1f : 1f;
                raw = new Vector3(side, 0.24f, -0.28f);
            }
            else
            {
                float side = cameraPos.z < centre.z ? -1f : 1f;
                raw = new Vector3(-0.28f, 0.24f, side);
            }
            direction = raw.normalized;

            Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
            Vector3 camUp = Vector3.Cross(direction, right).normalized;
            Vector3 e = box.extents;
            float projRight = e.x * Mathf.Abs(right.x) + e.y * Mathf.Abs(right.y) + e.z * Mathf.Abs(right.z);
            float projUp = e.x * Mathf.Abs(camUp.x) + e.y * Mathf.Abs(camUp.y) + e.z * Mathf.Abs(camUp.z);
            radius = Mathf.Max(projRight, projUp) * 0.92f;
            return radius > 1e-3f && float.IsFinite(radius);
        }

        private List<Draw> AirshipDrawsOf(ClassicLibrary.Instance map, double now)
        {
            if (ReferenceEquals(_airshipMap, map) && now - _airshipBuilt < 2
                && _airshipMirrorRevision == SkinMirrorCull.MaterialRevision
                && !CachedDraws.Stale(_airshipDraws, DrawRendererOf, DrawMaterialOf))
                return _airshipDraws;

            _airshipMap = map;
            _airshipBuilt = now;
            _airshipMirrorRevision = SkinMirrorCull.MaterialRevision;
            _airshipDraws.Clear();
            var parts = map.Parts;
            for (int p = 0; p < parts.Count; p++)
            {
                var part = parts[p];
                if (part.Renderer == null || part.Mesh == null) continue;
                if (part.Meta.DobjKind == 1) continue; // sky dome shell
                if (!IsAirshipMapPart(part.Renderer.bounds, isSkirt: false)) continue;
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    _airshipDraws.Add(new Draw
                    {
                        Renderer = part.Renderer,
                        Material = material,
                        Submesh = i,
                        Pass = pass < 0 ? 0 : pass,
                        Queue = material.renderQueue,
                    });
                }
            }
            SortDrawsByQueue(_airshipDraws);
            _materials.Clear();
            return _airshipDraws;
        }

        private readonly List<(Renderer Renderer, Mesh Mesh)> _offWorldPieces = new(128);
        private readonly List<Draw> _offWorldDraws = new(128);

        /// <summary>
        /// Review (B419): the draws of the <c>graphicAddMeshMatrix</c> pieces of an off-world fiend (an Omega Ruins Mimic,
        /// whose base parts are hidden as the game keeps them off-world) and their combined world bounds; false for any
        /// other battler, which keeps its own parts' picture.
        /// </summary>
        private bool OffWorldPieceDraws(StateView3D world, ushort slot, out Bounds box)
        {
            box = default;
            _offWorldPieces.Clear();
            _offWorldDraws.Clear();
            if (!world.OffWorldMeshMatrixDraws(slot, _offWorldPieces)) return false;
            bool any = false;
            for (int p = 0; p < _offWorldPieces.Count; p++)
            {
                var (renderer, mesh) = _offWorldPieces[p];
                var b = renderer.bounds;
                if (!float.IsFinite(b.size.x + b.size.y + b.size.z)) continue;
                if (any) box.Encapsulate(b); else { box = b; any = true; }
                renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    if (ClassicMaterials.TryGetCardCorePass(material, out int corePass))
                        _offWorldDraws.Add(new Draw { Renderer = renderer, Material = material, Submesh = i, Pass = corePass, Queue = ClassicMaterials.CardCoreQueue });
                    _offWorldDraws.Add(new Draw { Renderer = renderer, Material = material, Submesh = i, Pass = pass < 0 ? 0 : pass, Queue = material.renderQueue });
                }
            }
            _materials.Clear();
            _offWorldPieces.Clear();
            SortDrawsByQueue(_offWorldDraws);
            return any && _offWorldDraws.Count > 0;
        }

        /// <summary>
        /// Review (B419): frames all of an off-world fiend's pieces (their combined box) from <paramref name="facing"/>, as
        /// <see cref="Aim"/> frames all of a fiend with no head to frame on.
        /// </summary>
        internal static bool AimPieces(Bounds box, Vector3 facing, out Vector3 centre, out Vector3 direction, out float radius)
        {
            centre = box.center;
            direction = facing;
            radius = .30f * box.size.magnitude;
            return radius > 1e-3f && float.IsFinite(radius) && !float.IsNaN(centre.x + centre.y + centre.z);
        }

        private static bool AirshipBounds(List<Draw> draws, out Bounds combined)
        {
            combined = default;
            bool any = false;
            Renderer? last = null;
            for (int i = 0; i < draws.Count; i++)
            {
                var r = draws[i].Renderer;
                if (r == null || ReferenceEquals(r, last) || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                last = r;
                var b = r.bounds;
                if (!IsAirshipMapPart(b, isSkirt: false)) continue;
                if (!any) { combined = b; any = true; }
                else combined.Encapsulate(b);
            }
            return any;
        }

        /// <summary>
        /// Lane B92: why a battler cannot be drawn into its CTB avatar cell yet, or null when ready to frame and draw.
        /// Never checks <see cref="BattlerInfo.Shown"/> (<c>+0xdd2</c>, <c>STAT_EXIST_FLAG</c>), which minion scripts
        /// such as Sinspawn Echuilles's Sinscales clear so defeating the boss ends the battle; visibility comes from
        /// the field actor (<see cref="GameStateView.Drawn"/>) and its posed Unity model, leaving the initial only as a
        /// brief fallback while the model loads and skins.
        /// </summary>
        internal static string? BlockReason(BattlerInfo? b, bool hasModel, bool modelActive, bool hasActor, bool actorDrawn, bool hasDraws, double modelAge)
        {
            if (b == null || b.Slot < 0) return "no battler";
            if (!hasModel) return "no model";
            if (!modelActive) return "model not drawn";
            if (!hasActor) return "no actor";
            if (!actorDrawn) return "hidden";
            if (!hasDraws) return "nothing to draw";
            if (modelAge < 0.25) return "new";
            return null;
        }

        private bool DrawCell(CommandBuffer cmd, StateView3D world, int cell, Snapshot s, BattleView v, double now)
        {
            ref var c = ref _cells[cell];
            bool isMonster, culled = false, isReserve = false;
            int holderSlot = -1;
            ClassicLibrary.Instance? model;
            DrawList? list = null;
            List<Draw>? overrideDraws = null;
            Vector3 centre, direction;
            float radius, close;
            if (c.Battler >= 0 && c.Battler < 8 && v.FindReserve(c.Battler) is { } reserve)
            {
                isMonster = false;
                isReserve = true;
                int slot = reserve.Slot >= 0 ? reserve.Slot : BattleHudView.ActorOf(s, reserve.Index)?.Slot ?? -1;
                if (slot < 0) return Skip(ref c, "no reserve slot");
                holderSlot = slot;
                model = world.ActorModel((ushort)slot);
                if (model == null || model.Parts.Count == 0) return Skip(ref c, "no reserve model");
                if (!model.Root.activeInHierarchy) return Skip(ref c, "reserve model inactive");
                if (world.IsReserveIdlePending((ushort)slot)) return Skip(ref c, "reserve idle loading");
                list = ListOf(model, now);
                var reserveRig = world.RigView((ushort)slot);
                SyncListMapped(list, reserveRig);
                if (list.Draws.Count == 0) return Skip(ref c, "nothing to draw");
                if (now - list.First < 0.08) return Skip(ref c, "new");
                if (!AimReserve(model, list, reserveRig, out centre, out direction, out radius)) return Skip(ref c, "no reserve framing");
                close = 0; _path = list.HeadBone != null ? (reserveRig is { Mapped: true } ? "reserve person (rig)" : "reserve person") : "reserve (no head)"; _box = Vector3.zero; _headIn = new Vector3(float.NaN, 0, 0);
            }
            else
            {
                var b = v.Find(c.Battler);
                if (b == null || b.Slot < 0) return Skip(ref c, "no battler");
                isMonster = b.Monster;
                holderSlot = b.Slot;
                Actor? actor = null;
                foreach (var a in s.Actors) if (a.Slot == b.Slot) { actor = a; break; }
                bool actorVisible = actor != null && PortraitVisible(b, actor, s.Effects.Magic);
                // lane B339: Cid's airship battler (IconType 0x17) uses a 1-triangle dummy actor (m149) while the live
                // Fahrenheit airship is already in the battle map; draw the map's airship parts side-on instead, and
                // never fall back to the dummy actor while the map is absent or still loading.
                if (IsAirshipBattler(b))
                {
                    if (AirshipBlockReason(actor != null, actorVisible, world.MapInstance is { Parts: { Count: > 0 } }) is { } shipWhy)
                        return Skip(ref c, shipWhy);
                    var shipDraws = AirshipDrawsOf(world.MapInstance!, now);
                    var camPos = UnityEngine.Camera.main != null ? UnityEngine.Camera.main.transform.position : Vector3.right;
                    if (shipDraws.Count > 0 && AirshipBounds(shipDraws, out var shipBox)
                        && AimAirship(shipBox, camPos, out centre, out direction, out radius))
                    {
                        overrideDraws = shipDraws;
                        close = 0;
                        holderSlot = -1;
                        _path = "airship";
                        _box = shipBox.size;
                        _headIn = new Vector3(float.NaN, 0, 0);
                    }
                    else return Skip(ref c, "no airship");
                }
                else
                {
                    model = world.ActorModel((ushort)b.Slot);
                    bool hasModel = model != null && model.Parts.Count > 0;
                    bool modelActive = hasModel && model!.Root.activeInHierarchy;
                    if (BlockReason(b, hasModel, modelActive, actor != null, actorVisible, true, 1.0) is { } preWhy)
                        return Skip(ref c, preWhy);
                    culled = !GameStateView.Drawn(actor!);
                    // review (B419): a fiend the game keeps off-world (Omega Ruins Mimics) shows only the pieces it submits
                    // through graphicAddMeshMatrix; its base parts are hidden, so its picture is those pieces, all of them
                    if (isMonster && OffWorldPieceDraws(world, (ushort)b.Slot, out var piecesBox))
                    {
                        list = ListOf(model!, now);
                        if (BlockReason(b, true, true, true, true, true, now - list.First) is { } piecesWhy)
                            return Skip(ref c, piecesWhy);
                        overrideDraws = _offWorldDraws;
                        if (!AimPieces(piecesBox, Facing(b, GameStateView.FieldPoint(actor!.Position)), out centre, out direction, out radius))
                            return Skip(ref c, "no framing");
                        close = 0;
                        holderSlot = -1;
                        _path = "mesh-matrix pieces";
                        _box = piecesBox.size;
                        _headIn = new Vector3(float.NaN, 0, 0);
                    }
                    // lane B191: a part of a bigger monster (Sinspawn Gui's head) whose own model is only an anchor on the
                    // body it is bound to: its picture is that body, framed on the part's place
                    else if (isMonster && BoundBody(world, s, v, actor!, model!) is { } body)
                    {
                        list = ListOf(body.Model, now);
                        SyncListMapped(list, world.RigView((ushort)body.Slot));
                        if (BlockReason(b, true, true, true, true, list.Draws.Count > 0, now - list.First) is { } bodyWhy)
                            return Skip(ref c, bodyWhy);
                        if (!AimPart(actor!, b, model!, body.Model, out centre, out direction, out radius)) return Skip(ref c, "no framing");
                        close = 0;
                        holderSlot = -1;
                    }
                    else
                    {
                        list = ListOf(model!, now);
                        var rig = world.RigView((ushort)b.Slot);
                        SyncListMapped(list, rig);
                        // a model is skinned when a camera first draws it: its first frames have nothing to show
                        if (BlockReason(b, true, true, true, true, list.Draws.Count > 0, now - list.First) is { } postWhy)
                            return Skip(ref c, postWhy);
                        if (!Aim(actor!, b, model!, list, rig, out centre, out direction, out radius, out close)) return Skip(ref c, "no framing");
                    }
                }
            }
            c.Close = close; c.Path = _path; c.Box = _box; c.HeadIn = _headIn;
            if (c.Framed && (centre - c.Centre).sqrMagnitude < 2.25f * c.Radius * c.Radius)
            {
                // The camera turns and zooms gently, but stays on its subject. A leap crosses the field in a few
                // frames, and a camera that trails it shows the legs or nothing at all.
                float dt = (float)(now - c.Drawn), k = 1 - Mathf.Exp(-dt / .30f);
                c.Centre = Vector3.Lerp(c.Centre, centre, 1 - Mathf.Exp(-dt / .05f));
                var behind = c.Centre - centre;
                float most = .25f * radius;
                if (behind.sqrMagnitude > most * most) c.Centre = centre + behind.normalized * most;
                c.Direction = Vector3.Slerp(c.Direction, direction, k);
                c.Radius = Mathf.Lerp(c.Radius, radius, k);
            }
            else { c.Centre = centre; c.Direction = direction; c.Radius = radius; c.Framed = true; }

            float tanHalf = Mathf.Tan(Fov * .5f * Mathf.Deg2Rad);
            float framedDistance = c.Radius / tanHalf;
            // lane B402: the crop to the drawn pixels (a fiend's, once read): the centre moved across the picture and
            // the radius scaled, relative to the framing, so it follows the body as the framing does
            var look = Quaternion.LookRotation(-c.Direction, Vector3.up);
            Vector3 shown = c.Centre + (look * Vector3.right) * (c.Crop.X * c.Radius) + (look * Vector3.up) * (c.Crop.Y * c.Radius);
            float shownRadius = c.Radius * c.Crop.Scale;
            float distance = shownRadius / tanHalf;
            Vector3 eye = shown + c.Direction * distance;
            var view = Matrix4x4.TRS(eye, Quaternion.LookRotation(shown - eye, Vector3.up), Vector3.one).inverse;
            // a camera looks along -z
            view.SetRow(2, -view.GetRow(2));
            // a face is clipped at the front of its picture's sphere: an arm, a talon or a wing held before it is not
            // drawn (closer, at the part's own reach, cuts into the head: a part's box is wider than the face)
            float near = c.Close > 0 ? Mathf.Max(distance * .2f, distance - c.Radius) : distance * .2f;
            float far = distance + 1.5f * framedDistance;
            var projection = Matrix4x4.Perspective(Fov, 1, near, far);
            int csize = PortraitOutlineMask.RenderSize(c.Size, CanvasSlot, isMonster);
            c.CanvasSize = csize;
            var at = CanvasAt(cell);
            var slotRect = new Rect(at.x, at.y, csize, csize);
            cmd.SetViewport(slotRect);
            cmd.EnableScissorRect(slotRect);
            if (isMonster) Tone(cmd, ref c, cell, now);
            SetStudioLight(cmd, isMonster ? c.Lift : 1f);
            cmd.ClearRenderTarget(true, true, PortraitOutlineMask.BackdropClearColor(Backdrop(cell)));
            var globals = OffscreenCameraGlobals.Perspective(view, projection, eye, near, far,
                _canvas!.width, _canvas.height, _canvasMsaa);
            OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
            // the lights go with the camera (a direction points from the surface to its light)
            Vector3 right = Vector3.Cross(Vector3.up, c.Direction).normalized;
            _studioDirs[0] = (c.Direction + .45f * Vector3.up + .40f * right).normalized;
            _studioDirs[1] = (-c.Direction + .30f * Vector3.up - .60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            var draws = overrideDraws ?? list!.Draws;
            int heldDrawCount = 0;
            // lane B108: draw any active held weapons/props with their holder in the same canvas slot (framing stays
            // strictly on the holder's own model so long weapons never shrink or shift the face)
            // lane B284: a reserve member's are the gear FFXU loads for it (ReserveGearStage), never the game's actors
            if (!ActorGroup.Disabled && holderSlot >= 0)
            {
                _heldModels.Clear();
                if (isReserve) world.ReserveGear.PiecesOf((ushort)holderSlot, _heldModels);
                else
                {
                    _heldSlots.Clear();
                    ActorGroup.CollectHeldSlots(s.Actors, holderSlot, _heldSlots, v);
                    for (int h = 0; h < _heldSlots.Count; h++)
                        if (world.ActorModel(_heldSlots[h]) is { } actorModel && AllowHeldLayer(actorModel.Root.layer, culled, false))
                            _heldModels.Add(actorModel);
                }
                if (_heldModels.Count > 0)
                {
                    _cellDraws.Clear();
                    for (int h = 0; h < _heldModels.Count; h++)
                    {
                        var heldModel = _heldModels[h];
                        if (heldModel.Root == null || heldModel.Parts.Count == 0) continue;
                        if (!heldModel.Root.activeInHierarchy) continue;
                        var heldDraws = ListOf(heldModel, now).Draws;
                        if (heldDraws.Count == 0) continue;
                        if (heldDrawCount == 0)
                        {
                            for (int i = 0; i < draws.Count; i++) _cellDraws.Add(draws[i]);
                        }
                        for (int i = 0; i < heldDraws.Count; i++)
                        {
                            var hd = heldDraws[i];
                            if (CachedDraws.Gone(hd.Renderer, hd.Material) || !hd.Renderer.enabled || !hd.Renderer.gameObject.activeInHierarchy) continue;
                            _cellDraws.Add(hd);
                            heldDrawCount++;
                        }
                    }
                    if (heldDrawCount > 0)
                    {
                        SortDrawsByQueue(_cellDraws);
                        draws = _cellDraws;
                    }
                }
            }
            c.HeldDraws = heldDrawCount;
            c.Reserve = isReserve;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                if (CachedDraws.Gone(d.Renderer, d.Material) || !d.Renderer.enabled || !d.Renderer.gameObject.activeInHierarchy) continue;
                // lane B108: actors posed on HiddenLayer (culled/hidden by the game camera) are excluded from every
                // Unity Camera's cullingMask, so force skinning matrix recalculation for them here; normally-drawn
                // off-frustum skins already update via updateWhenOffscreen = true without per-draw recalculation.
                if (d.Renderer is SkinnedMeshRenderer skin)
                {
                    bool force = (isReserve || !OffscreenFreeze) && d.Renderer.gameObject.layer == StateView3D.HiddenLayer;
                    skin.forceMatrixRecalculationPerRender = force;
                    if (force && !_forcedSkins.Contains(skin)) _forcedSkins.Add(skin);
                }
                cmd.DrawRenderer(d.Renderer, d.Material, d.Submesh, d.Pass);
            }
            if (c.Shown > c.Size) _shrunkMask |= 1 << cell;
            c.Drawn = now; c.Shown = c.Size;
            Drawn++;
            if (culled) CulledDrawnLast++;
            _drawnMask |= 1 << cell;
            // lane B37: the party and the aeons too (the owner: "add outlines for the characters in CTB too")
            if (isMonster || !NoPartyOutline) _outlined |= 1 << cell;
            if (!c.Ready) { c.Ready = true; Version++; c.ToneAt = now; }
            // once its picture has settled, a fiend's slot is read back once for its colours (after the frame's draws)
            else if (isMonster && c.Tone == 0 && now - c.ToneAt > ToneDelay && _probeCell < 0) _probeCell = cell;
            return true;
        }

        /// <summary>
        /// The slot <see cref="_probeCell"/> copied (resolved, scaled) into a small texture after the frame's draws, and that
        /// read back without waiting: the portraits' texture is multisampled, which a read-back does not take.
        /// </summary>
        private void Probe(CommandBuffer cmd)
        {
            int cell = _probeCell;
            _probeCell = -1;
            if (cell < 0 || _canvas == null) return;
            ref var c = ref _cells[cell];
            if (_probe == null)
            {
                var fmt = _canvasFormat != GraphicsFormat.None ? _canvasFormat : PortraitOutlineMask.ResolveCanvasFormat();
                _probe = new RenderTexture(ProbeSize, ProbeSize, 0, fmt)
                { name = "FFXU portrait colours", filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                _probe.Create();
            }
            c.Tone = 1;
            int battler = c.Battler;
            var at = CanvasAt(cell);
            int csize = c.CanvasSize > 0 ? c.CanvasSize : Mathf.Min(c.Size, CanvasSlot);
            float cw = _canvas.width, ch = _canvas.height;
            cmd.Blit(_canvas, _probe, new Vector2(csize / cw, csize / ch), new Vector2(at.x / cw, at.y / ch));
            bool byteReadback = _probe.graphicsFormat == GraphicsFormat.R8G8B8A8_UNorm;
            var readFormat = byteReadback ? GraphicsFormat.R8G8B8A8_UNorm : GraphicsFormat.R32G32B32A32_SFloat;
            cmd.RequestAsyncReadback(_probe, 0, readFormat, ReadBack(cell, battler, byteReadback));
        }

        /// <summary>
        /// The read-back's answer for one slot: a callback that knows the slot. A method of its own, called only when a
        /// slot is read back. The lambda used to sit in <see cref="Probe"/> and take the slot with it, and C# makes a
        /// method's closure on entering the method that holds the lambda: on every frame after the portrait draws, slot
        /// or no slot (48 B a frame; lane B378).
        /// </summary>
        private System.Action<AsyncGPUReadbackRequest> ReadBack(int cell, int battler, bool byteReadback) =>
            r => Read(r, cell, battler, byteReadback);
        private const int ProbeSize = 32;

        /// <summary>The slots drawn this frame, the subset to outline, and any that shrank from large to small (a bit each).</summary>
        private int _drawnMask, _outlined, _shrunkMask;
        private RenderTexture? _canvas, _preCopy;
        private int _canvasMsaa;
        private GraphicsFormat _canvasFormat;
        private Material? _outline;
        private MaterialPropertyBlock? _outlineProps;
        private static readonly int PoSource = Shader.PropertyToID("_PoSource"), PoRect = Shader.PropertyToID("_PoRect"),
            PoTexel = Shader.PropertyToID("_PoTexel"), PoBack = Shader.PropertyToID("_PoBack"),
            PoColour = Shader.PropertyToID("_PoColour"), PoParams = Shader.PropertyToID("_PoParams");
        /// <summary>The avatars' outline (display values) and its width, in pixels of a slot 52 px across.</summary>
        internal static readonly Color OutlineColour = new(.96f, .90f, .78f, .9f);
        internal const float OutlineWidth = 1.6f;
        /// <summary>For the checks: no outline (<c>--no-portrait-outline</c>).</summary>
        internal static bool NoOutline = GameSettings.Flag("no-portrait-outline");
        /// <summary>For the checks: the fiends' outline only, as before lane B37 (<c>--no-party-outline</c>).</summary>
        internal static bool NoPartyOutline = GameSettings.Flag("no-party-outline");

        /// <summary>
        /// Lanes B28, B37, B87: resolves every slot drawn this frame from the supersampled 4x MSAA offscreen canvas
        /// into the single-sampled portrait atlas and composites the outline from real draw-coverage alpha (no colour
        /// key). Slots not drawn this frame keep their existing pixels in <see cref="Texture"/>.
        /// </summary>
        private void Outline(CommandBuffer cmd)
        {
            if (_drawnMask == 0 || Texture == null || _canvas == null) return;
            if (_outline == null)
            {
                var shader = Resources.Load<Shader>("PortraitOutline");
                if (shader == null || !shader.isSupported) { NoOutline = true; return; }
                _outline = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _outlineProps = new MaterialPropertyBlock();
            }
            float cw = _canvas.width, ch = _canvas.height;

            if (KeepDiagnostics)
            {
                if (_preCopy == null || _preCopy.width != Width || _preCopy.height != Height)
                {
                    if (_preCopy != null) { _preCopy.Release(); DestroyObject(_preCopy); }
                    var diagFormat = _canvasFormat != GraphicsFormat.None ? _canvasFormat : PortraitOutlineMask.ResolveCanvasFormat();
                    _preCopy = new RenderTexture(Width, Height, 0, diagFormat)
                    { name = "FFXU portraits (pre-outline diag)", antiAliasing = 1, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                    _preCopy.Create();
                }
                cmd.SetRenderTarget(_preCopy, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                for (int i = 0; i < Cells; i++)
                {
                    if ((_drawnMask & (1 << i)) == 0) continue;
                    ref var c = ref _cells[i];
                    var at = CanvasAt(i);
                    int csize = c.CanvasSize > 0 ? c.CanvasSize : Mathf.Min(c.Size, CanvasSlot);
                    float boxOffset = PortraitOutlineMask.BoxTapOffset(csize, c.Size);
                    var props = _outlineProps!;
                    props.Clear();
                    props.SetTexture(PoSource, _canvas);
                    props.SetVector(PoRect, new Vector4(at.x / cw, at.y / ch, csize / cw, csize / ch));
                    props.SetVector(PoTexel, new Vector4(1f / c.Size, 1f / c.Size, 0, PortraitOutlineMask.ClampPad(csize)));
                    props.SetVector(PoColour, new Vector4(0, 0, 0, -1));
                    props.SetVector(PoParams, new Vector4(PortraitOutlineMask.CoverageBoost, PortraitOutlineMask.InsideDivisor, boxOffset, 0));
                    cmd.SetViewport(new Rect(c.At.x, c.At.y, c.Size, c.Size));
                    cmd.DrawProcedural(Matrix4x4.identity, _outline, 0, MeshTopology.Triangles, 3, 1, props);
                }
            }
            else if (_preCopy != null)
            {
                _preCopy.Release(); DestroyObject(_preCopy); _preCopy = null;
            }

            // Pass 2: resolve + outline into the single-sampled portrait atlas (keeping undrawn slots intact)
            cmd.SetRenderTarget(Texture, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store,
                RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            if (_shrunkMask != 0)
            {
                // Clear stale large-slot pixels when a cell shrinks so bilinear sampling at the small disc rim never bleeds them in.
                for (int i = 0; i < Cells; i++)
                {
                    if ((_shrunkMask & (1 << i)) == 0) continue;
                    var rect = new Rect(_cells[i].At.x, _cells[i].At.y, _big, _big);
                    cmd.SetViewport(rect);
                    cmd.EnableScissorRect(rect);
                    cmd.ClearRenderTarget(false, true, Backdrop(i));
                }
                cmd.DisableScissorRect();
            }
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            var colour = OutlineColour.linear;
            colour.a = OutlineColour.a;
            for (int i = 0; i < Cells; i++)
            {
                if ((_drawnMask & (1 << i)) == 0) continue;
                ref var c = ref _cells[i];
                var at = CanvasAt(i);
                int csize = c.CanvasSize > 0 ? c.CanvasSize : Mathf.Min(c.Size, CanvasSlot);
                bool wantOutline = !NoOutline && (_outlined & (1 << i)) != 0;
                float boxOffset = PortraitOutlineMask.BoxTapOffset(csize, c.Size);
                var props = _outlineProps!;
                props.Clear();
                props.SetTexture(PoSource, _canvas);
                props.SetVector(PoRect, new Vector4(at.x / cw, at.y / ch, csize / cw, csize / ch));
                props.SetVector(PoTexel, new Vector4(1f / c.Size, 1f / c.Size, Mathf.Max(1, OutlineWidth * c.Size / 52f), PortraitOutlineMask.ClampPad(csize)));
                props.SetVector(PoBack, Backdrop(i));
                props.SetVector(PoColour, wantOutline ? (Vector4)colour : Vector4.zero);
                props.SetVector(PoParams, new Vector4(PortraitOutlineMask.CoverageBoost, PortraitOutlineMask.InsideDivisor, boxOffset, 0));
                cmd.SetViewport(new Rect(c.At.x, c.At.y, c.Size, c.Size));
                cmd.DrawProcedural(Matrix4x4.identity, _outline, 0, MeshTopology.Triangles, 3, 1, props);
            }
        }
        private RenderTexture? _probe;
        private int _probeCell = -1;

        /// <summary>How long a fiend's picture is drawn before its colours are read (its first frames may still be settling).</summary>
        private const float ToneDelay = .5f;
        /// <summary>How fast a fiend's backdrop turns to its contrast (seconds, to about two thirds).</summary>
        private const float ToneEase = .25f;

        /// <summary>Eases a fiend's backdrop towards its contrast.</summary>
        private static void Tone(CommandBuffer cmd, ref Cell c, int cell, double now)
        {
            if (c.Tone != 2) return;
            float k = Mathf.Clamp01(1 - Mathf.Exp(-(float)(now - c.Drawn) / ToneEase));
            if (c.Back != c.BackTo)
            {
                c.Back = Color.Lerp(c.Back, c.BackTo, k);
                if (Mathf.Abs(c.Back.r - c.BackTo.r) + Mathf.Abs(c.Back.g - c.BackTo.g) + Mathf.Abs(c.Back.b - c.BackTo.b) < 1e-3f) c.Back = c.BackTo;
            }
            if (!SameCrop(c.Crop, c.CropTo))
            {
                c.Crop = PortraitCrop.Lerp(c.Crop, c.CropTo, k);
                if (Mathf.Abs(c.Crop.X - c.CropTo.X) + Mathf.Abs(c.Crop.Y - c.CropTo.Y) + Mathf.Abs(c.Crop.Scale - c.CropTo.Scale) < 1e-3f) c.Crop = c.CropTo;
            }
            if (c.Lift != c.LiftTo)
            {
                c.Lift = Mathf.Lerp(c.Lift, c.LiftTo, k);
                if (Mathf.Abs(c.Lift - c.LiftTo) < 1e-3f) c.Lift = c.LiftTo;
            }
        }

        private static bool SameCrop(in PortraitCrop.Crop a, in PortraitCrop.Crop b) => a.X == b.X && a.Y == b.Y && a.Scale == b.Scale;

        private readonly Vector4[] _litColours = new Vector4[3];
        /// <summary>Lane B402: the studio's ambient and lights for one slot, raised by <paramref name="lift"/> (a dark fiend's).</summary>
        private void SetStudioLight(CommandBuffer cmd, float lift)
        {
            cmd.SetGlobalVector(AmbientId, StudioAmbient * lift);
            for (int i = 0; i < _litColours.Length; i++) _litColours[i] = StudioColours[i] * lift;
            cmd.SetGlobalVectorArray(LightColours, _litColours);
        }

        /// <summary>The read-back's pixels and drawn-pixel coverage (lane B402), kept for the next read.</summary>
        private readonly float[] _coverage = new float[ProbeSize * ProbeSize];
        private readonly Color[] _probePixels = new Color[ProbeSize * ProbeSize];
        /// <summary>For the checks: a line when a fiend's picture is cropped or lit up.</summary>
        internal static System.Action<string>? CropLog;

        /// <summary>
        /// A fiend's slot read back: the mean of its disc's drawn pixels gives its contrast; their bounds its crop
        /// (<see cref="PortraitCrop"/>), and their brightness its light. A pixel is drawn where its coverage alpha is,
        /// or where it differs from the backdrop it was cleared to (a material that writes little alpha).
        /// </summary>
        private void Read(AsyncGPUReadbackRequest r, int cell, int battler, bool byteReadback)
        {
            ref var c = ref _cells[cell];
            if (c.Battler != battler || c.Tone != 1) return;
            const int size = ProbeSize;
            if (r.hasError || r.width != size) { c.Tone = 0; c.ToneAt = _now; return; }
            float half = size * .5f;
            if (byteReadback)
            {
                var bytes = r.GetData<Color32>();
                for (int k = 0; k < size * size; k++) _probePixels[k] = bytes[k];
            }
            else r.GetData<Color>().CopyTo(_probePixels);
            // the backdrop as read back (the same texture, so the same colour space): a corner nothing drew to
            bool keyed = Cleared(_probePixels, size, out var cleared);
            Color sum = default;
            int n = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int k = y * size + x;
                    var p = _probePixels[k];
                    _coverage[k] = keyed ? DrawnCoverage(p, cleared) : p.a;
                    float dx = x + .5f - half, dy = y + .5f - half;
                    if (dx * dx + dy * dy > half * half || _coverage[k] < PortraitCrop.Drawn) continue;
                    sum += p; n++;
                }
            c.Tone = 2;
            var mean = n == 0 ? Color.black : sum / n;
            c.BackTo = n == 0 ? FoeBack : Contrast(mean);
            var drawn = PortraitCrop.Measure(_coverage, size);
            c.CropTo = NoCrop ? PortraitCrop.Crop.None : PortraitCrop.For(drawn);
            c.LiftTo = n == 0 || NoCrop ? 1f : PortraitCrop.Lift(mean.gamma);
            ToneLog?.Invoke($"ffx portraits: battler {battler}'s colours {(n == 0 ? "none" : mean.gamma.ToString("F2"))} over {n} px, backdrop {c.BackTo.gamma:F2}");
            CropLog?.Invoke(System.FormattableString.Invariant(
                $"ffx portraits: battler {battler}'s drawn pixels {drawn.Count} ({drawn.Share:P0} of the disc), box x {drawn.X0:+0.00;-0.00}..{drawn.X1:+0.00;-0.00} y {drawn.Y0:+0.00;-0.00}..{drawn.Y1:+0.00;-0.00}{(drawn.AtEdge ? " at the edge" : "")}; crop {(c.CropTo.IsNone ? "none" : System.FormattableString.Invariant($"centre {c.CropTo.X:+0.00;-0.00} {c.CropTo.Y:+0.00;-0.00} scale {c.CropTo.Scale:F2}"))}, light x{c.LiftTo:F2}"));
        }

        /// <summary>
        /// The backdrop a slot was cleared to, as read back: a corner pixel nothing drew to (alpha 0). False when every
        /// corner is drawn on (the picture's coverage is then its alpha alone).
        /// </summary>
        internal static bool Cleared(Color[] pixels, int size, out Color cleared)
        {
            int last = size - 1;
            for (int i = 0; i < 4; i++)
            {
                int k = (i & 1) * last + (i >> 1) * last * size;
                if (pixels[k].a <= 1 / 255f) { cleared = pixels[k]; return true; }
            }
            cleared = default;
            return false;
        }

        /// <summary>
        /// A read-back pixel's coverage: its alpha, or (a material that writes little alpha) full where its colour is
        /// clearly not the backdrop it was cleared to.
        /// </summary>
        internal static float DrawnCoverage(Color pixel, Color cleared) =>
            Mathf.Abs(pixel.r - cleared.r) + Mathf.Abs(pixel.g - cleared.g) + Mathf.Abs(pixel.b - cleared.b) > .06f ? 1f : pixel.a;

        /// <summary>For the checks (<c>--no-portrait-crop</c>): pictures as framed, no crop or light (the "before").</summary>
        internal static bool NoCrop = GameSettings.Flag("no-portrait-crop");

        /// <summary>For the checks: every slot drawn at the large size (<c>--portrait-large</c>), to judge a small one's framing.</summary>
        internal static bool AllLarge;
        /// <summary>For the checks: a line when a fiend's backdrop is chosen.</summary>
        internal static System.Action<string>? ToneLog;

        /// <summary>
        /// A dark backdrop that stands apart from a fiend whose mean colour is <paramref name="fiend"/> (linear): its hue
        /// turned half round, a little saturated, and darker the darker the fiend is not (a pale fiend on near black, a
        /// dark one on a dim but lighter ground). A grey fiend keeps a dim blue-grey.
        /// </summary>
        internal static Color Contrast(Color fiend)
        {
            Color.RGBToHSV(fiend.gamma, out float h, out float s, out float v);
            float value = Mathf.Lerp(.30f, .12f, Mathf.InverseLerp(.20f, .55f, v));
            var shown = s < .12f ? Color.HSVToRGB(.60f, .18f, value) : Color.HSVToRGB(Mathf.Repeat(h + .5f, 1), Mathf.Clamp(s, .30f, .55f), value);
            var linear = shown.linear;
            linear.a = 1;
            return linear;
        }

        private DrawList ListOf(ClassicLibrary.Instance model, double now)
        {
            DrawList? list = null;
            for (int i = 0; i < _lists.Count; i++) if (ReferenceEquals(_lists[i].Model, model)) { list = _lists[i]; break; }
            if (list == null)
            {
                if (_lists.Count >= 80)
                {
                    // Prune destroyed models first so live battlers do not lose their framing/First timestamps.
                    for (int i = _lists.Count - 1; i >= 0; i--)
                        if (_lists[i].Model == null || _lists[i].Model!.Root == null) _lists.RemoveAt(i);
                    if (_lists.Count >= 80) _lists.Clear();
                }
                _lists.Add(list = new DrawList { Model = model, Built = -100, First = now });
            }
            // materials may be replaced under us (other looks, SkinMirrorCull): look again now and then, and at once
            // when a material was swapped by SkinMirrorCull or destroyed meanwhile (lane B130, CachedDraws)
            if (now - list.Built < 2 && list.MirrorRevision == SkinMirrorCull.MaterialRevision)
            {
                if (!CachedDraws.Stale(list.Draws, DrawRendererOf, DrawMaterialOf)) return list;
                CachedDraws.CountRebuild("battle portraits");
            }
            list.Built = now;
            list.MirrorRevision = SkinMirrorCull.MaterialRevision;
            list.Draws.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                if (part.Renderer is SkinnedMeshRenderer skin && !skin.updateWhenOffscreen)
                {
                    skin.updateWhenOffscreen = true;
                    _offscreen.Add(skin);
                }
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    if (ClassicMaterials.TryGetCardCorePass(material, out int corePass))
                        list.Draws.Add(new Draw { Renderer = part.Renderer, Material = material, Submesh = i, Pass = corePass, Queue = ClassicMaterials.CardCoreQueue });
                    list.Draws.Add(new Draw { Renderer = part.Renderer, Material = material, Submesh = i, Pass = pass < 0 ? 0 : pass, Queue = material.renderQueue });
                }
            }
            SortDrawsByQueue(list.Draws);
            _materials.Clear();
            return list;
        }
        private static readonly System.Func<Draw, Renderer?> DrawRendererOf = d => d.Renderer;
        private static readonly System.Func<Draw, Material?> DrawMaterialOf = d => d.Material;
        /// <summary>For the checks: the kept draw list of <paramref name="model"/> as <see cref="DrawCell"/> would use it.</summary>
        internal IReadOnlyList<Draw> DrawsFor(ClassicLibrary.Instance model, double now) => ListOf(model, now).Draws;

        /// <summary>
        /// Stable insertion sort by <see cref="Draw.Queue"/> so opaque submeshes (2000) always draw into the canvas
        /// before blended glass submeshes (3100+, e.g. Rikku's goggles c041[1] and fiends m069/m070/m073), keeping
        /// depth testing and coverage-alpha blending consistent with the main camera.
        /// </summary>
        internal static void SortDrawsByQueue(List<Draw> draws)
        {
            for (int i = 1; i < draws.Count; i++)
            {
                var cur = draws[i];
                int j = i - 1;
                while (j >= 0 && draws[j].Queue > cur.Queue)
                {
                    draws[j + 1] = draws[j];
                    j--;
                }
                draws[j + 1] = cur;
            }
        }

        /// <summary>Of a fiend's or an aeon's height from its feet to its head, how much the picture's radius takes.</summary>
        internal const float HeadRadius = .42f;
        /// <summary>How far below its head point a fiend's picture is centred, in radii (the face a little above the middle).</summary>
        internal const float HeadDrop = .22f;
        /// <summary>
        /// The tightest a fiend is framed, as a share of all of its picture: a wide, flat body whose head is low (a
        /// shell like Sinspawn Geneaux's) would otherwise fill the circle with its skin.
        /// </summary>
        internal const float HeadMinShare = .40f;

        /// <summary>
        /// Lane B28: a fiend's or an aeon's framing on its head. <paramref name="head"/> is the game's head point
        /// (the model's point 1, in Unity space), <paramref name="feet"/> the same point at the feet's height, and
        /// <paramref name="box"/> the drawn meshes' bounds. The picture shows the head and the upper body: a radius of
        /// <see cref="HeadRadius"/> of the height from the feet to the head, centred <see cref="HeadDrop"/> radii below
        /// the head. Never wider than the picture it had before (all of the body, or a tall one's head and shoulders:
        /// none is zoomed out), never tighter than <see cref="HeadMinShare"/> of all of it. False (frame it as before)
        /// when the point is far from the body or the height is nothing.
        /// </summary>
        internal static bool HeadFrame(Vector3 head, Vector3 feet, Bounds box, out Vector3 centre, out float radius)
        {
            centre = head; radius = 0;
            float whole = .30f * box.size.magnitude, height = Vector3.Distance(head, feet);
            if (!(whole > 1e-3f) || !(height > 1e-3f) || float.IsNaN(head.x + head.y + head.z)) return false;
            // a point the meshes do not reach (a model the game posed elsewhere, a bad read): not to be trusted
            if (box.SqrDistance(head) > .04f * box.size.sqrMagnitude) return false;
            // the widest it was framed before (Aim's head-and-shoulders radius for a tall one, else all of it)
            float h = box.size.y, w = Mathf.Max(box.size.x, box.size.z);
            float before = h > 1.35f * w ? Mathf.Min(whole, Mathf.Max(.30f * h, .50f * w)) : whole;
            radius = Mathf.Clamp(HeadRadius * height, HeadMinShare * whole, before);
            centre = head - HeadDrop * radius * Vector3.up;
            return true;
        }

        /// <summary>
        /// The tightest a face part is framed, as a share of all of the body: a small head on a big body (a bird's,
        /// an aeon's) is seen with its neck, not as a smudge.
        /// </summary>
        internal const float FaceMinShare = .30f;
        /// <summary>The fewest of a skin's vertices a bone must move to be taken for the face.</summary>
        private const int FaceLeast = 16;
        private static readonly List<Vector3> FaceVertices = new();
        private static readonly List<BoneWeight> FaceWeights = new();
        /// <summary>Each model's point 1 bone (its <c>.chr</c> table; -1: none), read once per model.</summary>
        private static readonly Dictionary<string, int> HeadElements = new();

        /// <summary>
        /// Lane B28: a fiend's or an aeon's face. The game's head point (its point 1, what <c>MsGetChrHeadPos</c>
        /// reads) is a bone's position plus a small offset: on a wolf the back of its skull, on an Ochu the bulb's
        /// root pushed up by the model's scale, on an aeon the top of its neck. So the point alone does not say where
        /// the face is, but its bone does: the part of the skin that bone moves is the head (the bulb, the beak). The
        /// bone is the one the model's own point table names (<c>.chr</c>, read by the native library); its part is
        /// found once, in the pose the skin was bound in (each vertex goes with the bone that weighs most on it), and
        /// followed as the bone moves. The picture holds it (<see cref="FaceFrame"/>). False when the table, the bone
        /// or a readable skin is missing (framed on the point instead).
        /// </summary>
        private static void SyncListMapped(DrawList list, Animation.IRigView? rig)
        {
            bool mapped = rig is { Mapped: true };
            if (list.Mapped == mapped) return;
            list.Mapped = mapped;
            list.Head = -2;
            list.Crown = -1;
            list.HeadBone = list.CrownBone = null;
            list.HasCrownLocal = false;
            list.Face = -2;
            list.FaceBone = null;
            list.FaceLogged = false;
            list.Sampled = false;
            list.Body = null;
            list.Mode = PortraitMode.Auto;
            list.Shapes.Clear();
        }

        private static bool Face(ClassicLibrary.Instance model, DrawList list, Animation.IRigView? rig, Vector3 head, Bounds box, out Vector3 centre, out float radius, out float reach)
        {
            centre = head; radius = 0; reach = 0;
            if (list.Face == -2) FindFace(model, list, rig);
            if (list.Face < 0 || list.FaceBone == null) return false;
            var m = list.FaceBone.localToWorldMatrix;
            Vector3 lo = list.FaceMin, hi = list.FaceMax;
            for (int k = 0; k < 8; k++)
                Corners[k] = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? lo.x : hi.x, (k & 2) == 0 ? lo.y : hi.y, (k & 4) == 0 ? lo.z : hi.z));
            bool ok = FaceFrame(Corners, head, box, out centre, out radius, out reach);
            if (ok && !list.FaceLogged)
            {
                list.FaceLogged = true;
                Debug.Log($"ffx portraits: {model.Root.name}'s face part posed at {centre:F1} (head point {head:F1}, body {box.center:F1} size {box.size:F1}), radius {radius:F1}");
            }
            return ok;
        }
        private static readonly Vector3[] Corners = new Vector3[8];

        /// <summary>The model's point 1 bone element from its own point table (-1: none, or no library).</summary>
        private static int HeadElement(ClassicLibrary.Instance model)
        {
            // a model's root is named "<kind> <name>" (ClassicLibrary): "chr m009"
            string name = model.Root.name, chr = name.Substring(name.LastIndexOf(' ') + 1);
            if (HeadElements.TryGetValue(chr, out int element)) return element;
            element = -1;
            if (GameHost.Instance?.Game is { } game)
                foreach (var p in game.ClassicCharacterPoints(chr))
                    if (p.id == 1) { element = p.element; break; }
            HeadElements[chr] = element;
            return element;
        }

        private static void FindFace(ClassicLibrary.Instance model, DrawList list, Animation.IRigView? rig)
        {
            list.Face = -1;
            if (rig is { Mapped: true })
            {
                Animation.RigReadAudit.NotePortraitBody(mapped: true);
                var headTransform = rig.PosedSocketNode(Animation.CanonicalRig.SocketHead, Animation.CanonicalRig.Head)
                    ?? rig.Bone(Animation.CanonicalRig.Head)
                    ?? rig.Bone(Animation.CanonicalRig.Neck);
                if (headTransform == null) return;
                int mappedCount = 0, mappedTotal = 0;
                Vector3 mappedMin = Vector3.positiveInfinity, mappedMax = Vector3.negativeInfinity;
                Transform? mappedFound = null;
                RigSkins.Clear();
                rig.SkinnedRenderers(RigSkins);
                for (int si = 0; si < RigSkins.Count; si++)
                {
                    var skin = RigSkins[si];
                    if (skin == null || !skin.enabled || skin.sharedMesh is not { isReadable: true } mesh) continue;
                    var bones = skin.bones;
                    int j = -1;
                    for (int k = 0; k < bones.Length; k++) if (ReferenceEquals(bones[k], headTransform)) { j = k; break; }
                    mappedTotal += mesh.vertexCount;
                    if (j < 0) continue;
                    mesh.GetVertices(FaceVertices); mesh.GetBoneWeights(FaceWeights); mesh.GetBindposes(Binds);
                    if (FaceWeights.Count != FaceVertices.Count || j >= Binds.Count) continue;
                    var into = Binds[j];
                    mappedFound = bones[j];
                    for (int v = 0; v < FaceVertices.Count; v++)
                    {
                        var w = FaceWeights[v];
                        int most = w.boneIndex0; float weight = w.weight0;
                        if (w.weight1 > weight) { most = w.boneIndex1; weight = w.weight1; }
                        if (w.weight2 > weight) { most = w.boneIndex2; weight = w.weight2; }
                        if (w.weight3 > weight) { most = w.boneIndex3; weight = w.weight3; }
                        if (most != j) continue;
                        var p = into.MultiplyPoint3x4(FaceVertices[v]);
                        if (float.IsNaN(p.x + p.y + p.z) || float.IsInfinity(p.x + p.y + p.z)) continue;
                        mappedMin = Vector3.Min(mappedMin, p); mappedMax = Vector3.Max(mappedMax, p); mappedCount++;
                    }
                }
                RigSkins.Clear();
                FaceVertices.Clear(); FaceWeights.Clear(); Binds.Clear();
                if (mappedFound == null || mappedCount < FaceLeast) return;
                list.Face = mappedCount; list.FaceBone = mappedFound; list.FaceMin = mappedMin; list.FaceMax = mappedMax;
                Debug.Log($"ffx portraits: {model.Root.name}'s face (rig {headTransform.name}) ({mappedCount} of {mappedTotal} vertices, {Vector3.Distance(mappedMin, mappedMax):F2} across)");
                return;
            }
            Animation.RigReadAudit.NotePortraitBody(mapped: false);
            int element = HeadElement(model);
            if (element < 0) { Debug.Log($"ffx portraits: {model.Root.name} has no head point in its table"); return; }
            int count = 0, total = 0;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            Transform? found = null;
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer skin || !skin.enabled || part.Mesh == null || !part.Mesh.isReadable) continue;
                var bones = skin.bones;
                int j = -1;
                for (int k = 0; k < bones.Length; k++)
                    if (bones[k] != null && StateView3D.BoneDriver.TryParseSkeletonElement(bones[k].name, out int e) && e == element) { j = k; break; }
                var mesh = part.Mesh;
                total += mesh.vertexCount;
                if (j < 0) continue;
                mesh.GetVertices(FaceVertices); mesh.GetBoneWeights(FaceWeights); mesh.GetBindposes(Binds);
                if (FaceWeights.Count != FaceVertices.Count || j >= Binds.Count) continue;
                // the bone's own space, the same in every part that names it (its bind pose)
                var into = Binds[j];
                found = bones[j];
                for (int v = 0; v < FaceVertices.Count; v++)
                {
                    var w = FaceWeights[v];
                    int most = w.boneIndex0; float weight = w.weight0;
                    if (w.weight1 > weight) { most = w.boneIndex1; weight = w.weight1; }
                    if (w.weight2 > weight) { most = w.boneIndex2; weight = w.weight2; }
                    if (w.weight3 > weight) most = w.boneIndex3;
                    if (most != j) continue;
                    var p = into.MultiplyPoint3x4(FaceVertices[v]);
                    if (float.IsNaN(p.x + p.y + p.z) || float.IsInfinity(p.x + p.y + p.z)) continue;
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p); count++;
                }
            }
            FaceVertices.Clear(); FaceWeights.Clear(); Binds.Clear();
            if (found == null || count < FaceLeast)
            {
                Debug.Log($"ffx portraits: {model.Root.name}'s head bone {element} moves {count} of {total} vertices: framed on its point");
                return;
            }
            list.Face = count; list.FaceBone = found; list.FaceMin = min; list.FaceMax = max;
            Debug.Log($"ffx portraits: {model.Root.name}'s face is bone {element}'s part ({count} of {total} vertices, {Vector3.Distance(min, max):F2} across)");
        }

        /// <summary>
        /// The picture of a face part: centred on it and just holding it (<paramref name="corners"/>, its box's eight
        /// corners as posed) and the game's head point (<paramref name="head"/>), never tighter than <see cref="FaceMinShare"/> of all of the body (<paramref name="box"/>)
        /// and never wider than the picture it had before (<see cref="HeadFrame"/>'s limit). False when the part is outside the body or has no size.
        /// </summary>
        internal static bool FaceFrame(Vector3[] corners, Vector3 head, Bounds box, out Vector3 centre, out float radius) =>
            FaceFrame(corners, head, box, out centre, out radius, out _);

        /// <param name="reach">How far the part and the head point reach from <paramref name="centre"/> (what must stay drawn).</param>
        internal static bool FaceFrame(Vector3[] corners, Vector3 head, Bounds box, out Vector3 centre, out float radius, out float reach)
        {
            centre = Vector3.zero; radius = 0;
            for (int k = 0; k < 8; k++) centre += corners[k];
            centre /= 8;
            reach = 0;
            for (int k = 0; k < 8; k++) reach = Mathf.Max(reach, (corners[k] - centre).sqrMagnitude);
            reach = Mathf.Sqrt(reach);
            // the game's head point too, when its offset takes it off the part (Ixion's is the mane's tip, the face
            // ahead of it): the smallest sphere holding the part's sphere and the point
            float off = Vector3.Distance(head, centre);
            if (off > reach && !float.IsNaN(off))
            {
                float grown = .5f * (off + reach);
                centre += (grown - reach) * (head - centre) / off;
                reach = grown;
            }
            float whole = .30f * box.size.magnitude;
            if (!(whole > 1e-3f) || !(reach > 1e-4f) || float.IsNaN(centre.x + centre.y + centre.z)) return false;
            if (box.SqrDistance(centre) > .04f * box.size.sqrMagnitude) return false;
            float h = box.size.y, w = Mathf.Max(box.size.x, box.size.z);
            float before = h > 1.35f * w ? Mathf.Min(whole, Mathf.Max(.30f * h, .50f * w)) : whole;
            radius = Mathf.Clamp(reach, FaceMinShare * whole, before);
            return true;
        }

        private string? _path;
        private Vector3 _box, _headIn;

        /// <summary>
        /// Bounds of a single model's enabled parts (excluding any held weapons/props so framing never shrinks or
        /// shifts around long weapons).
        /// </summary>
        internal static bool BodyBounds(IReadOnlyList<ClassicLibrary.Part> parts, out Bounds box)
        {
            bool any = false;
            box = default;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null || !r.enabled) continue;
                if (any) box.Encapsulate(r.bounds); else { box = r.bounds; any = true; }
            }
            return any;
        }

        /// <summary>
        /// Party member framing from the posed head and crown bones and the body's own height (weapons excluded).
        /// </summary>
        internal static void PersonFrame(Vector3 headBone, Vector3 crownBone, float bodyHeight, out Vector3 centre, out float radius)
        {
            radius = .19f * bodyHeight;
            centre = .5f * (headBone + crownBone) - .22f * radius * Vector3.up;
        }

        /// <summary>
        /// Where a battler's portrait camera looks: at a party member's head and shoulders, at a fiend's or an aeon's
        /// head and upper body when the game gives its head point (<see cref="HeadFrame"/>), else at all of a fiend
        /// (its head and shoulders too when it stands tall), from the side its opponents are on (so it is seen
        /// from the front), a little to one side and above.
        /// </summary>
        private bool Aim(Actor a, BattlerInfo b, ClassicLibrary.Instance model, DrawList list, Animation.IRigView? rig,
            out Vector3 centre, out Vector3 direction, out float radius, out float close)
        {
            close = 0; _path = null;
            var root = GameStateView.FieldPoint(a.Position);
            direction = Vector3.forward; centre = root; radius = 0;
            // the meshes say where the body is (a skeleton may hold bones far from it); held weapons are intentionally
            // excluded here so a long sword or lance never shrinks or shifts the face (lane B108)
            if (!BodyBounds(model.Parts, out var box)) return false;
            Vector3 min = box.min, max = box.max, size = box.size;
            float h = size.y, w = Mathf.Max(size.x, size.z);
            centre = box.center;
            // the party's own are people whatever their pose; anything else is framed by its shape
            bool person = b.Index < 8;
            // lane B37: everyone else in a mode read off its shape (PortraitFraming)
            if (!person && ForcedMode != PortraitMode.Legacy)
                return Modes(b, model, list, rig, root, box, out centre, out direction, out radius, out close);
            int bones = a.Bones.Count;
            if (person)
            {
                // The head's bones are found once, in the pose the model was bound in, and followed from then on:
                // a leap, a raised arm or a fall keeps the face in the picture.
                if (list.Head == -2)
                {
                    list.Height = 0f;
                    FindHead(model, list, a, rig);
                    if (list.Height <= 1e-3f) list.Height = Mathf.Max(h, w);
                }
                if (list.HeadBone != null && list.CrownBone != null)
                {
                    // the bones as the model is posed this frame (between two of the game's poses), not the
                    // newest snapshot's: in a fast move those are further apart than the picture is wide
                    Vector3 crownPos = list.HasCrownLocal ? list.HeadBone.TransformPoint(list.CrownLocal) : list.CrownBone.position;
                    PersonFrame(list.HeadBone.position, crownPos, list.Height, out centre, out radius);
                    _path = rig is { Mapped: true } ? "person (rig)" : "person";
                }
                else { radius = .36f * size.magnitude; _path = "person (no head)"; }
            }
            else if (TryMappedHeadPoint(rig, out var mappedFaceHead) && Face(model, list, rig, mappedFaceHead, box, out var faceCentre, out float faceRadius, out float faceReach))
            {
                centre = faceCentre; radius = faceRadius; close = faceReach;
                _path = "face (rig)";
            }
            else if (b.HasHead && Face(model, list, rig, GameStateView.FieldPoint(new Vector3(b.HeadX, b.HeadY, b.HeadZ)), box, out faceCentre, out faceRadius, out faceReach))
            {
                // lane B28: on the part of the body the game's head point hangs on (its point 1's bone), not on all of it
                centre = faceCentre; radius = faceRadius; close = faceReach;
                _path = "face";
            }
            else if (b.HasHead && HeadFrame(GameStateView.FieldPoint(new Vector3(b.HeadX, b.HeadY, b.HeadZ)),
                         GameStateView.FieldPoint(new Vector3(b.HeadX, b.Feet, b.HeadZ)), box, out var headCentre, out float headRadius))
            {
                // a skin that cannot be read: on the head point itself
                centre = headCentre; radius = headRadius;
                _path = "head point";
            }
            else if (h > 1.35f * w)
            {
                // head and shoulders: the bones near the top say where the head is
                radius = Mathf.Max(.30f * h, .50f * w);
                if (TryMappedHeadPoint(rig, out var mappedTopHead))
                {
                    centre = mappedTopHead;
                    centre.y = mappedTopHead.y - .15f * radius;
                    _path = "tall (rig)";
                }
                else
                {
                    float top = min.y, band;
                    for (int i = 0; i < bones; i++)
                    {
                        var p = GameStateView.BonePoint(a.World, a.Bones[i].Matrix);
                        if (box.Contains(p) && p.y > top) top = p.y;
                    }
                    if (top <= min.y) top = max.y;
                    band = top - .12f * h;
                    Vector3 sum = Vector3.zero; int n = 0;
                    for (int i = 0; i < bones; i++)
                    {
                        var p = GameStateView.BonePoint(a.World, a.Bones[i].Matrix);
                        if (box.Contains(p) && p.y >= band) { sum += p; n++; }
                    }
                    if (n > 0) centre = sum / n;
                    centre.y = top - .50f * radius;
                    _path = "tall";
                }
            }
            // all of it: a little inside its box, whose corners a body does not reach
            else { radius = .30f * size.magnitude; _path = "all"; }
            if (!(radius > 1e-3f) || float.IsNaN(centre.x + centre.y + centre.z)) return false;
            // for the checks: the body's box and where the head point is in it (0..1 each way; NaN: none)
            _box = size;
            _headIn = new Vector3(float.NaN, 0, 0);
            if (b.HasHead)
            {
                var hp = GameStateView.FieldPoint(new Vector3(b.HeadX, b.HeadY, b.HeadZ));
                _headIn = new Vector3((hp.x - min.x) / Mathf.Max(size.x, 1e-3f), (hp.y - min.y) / Mathf.Max(size.y, 1e-3f), (hp.z - min.z) / Mathf.Max(size.z, 1e-3f));
            }

            direction = person ? PersonFacing(a.Yaw, Facing(b, root)) : Facing(b, root);
            return true;
        }

        /// <summary>
        /// Lane B191: a part's own drawn body is "only an anchor" when its box is under this share of the body it is
        /// bound to (Sinspawn Gui's head, m160: a 0.5-unit box on a 186-unit body; a real separate part, as its arms,
        /// m161, is half the body's size).
        /// </summary>
        internal const float AnchorShare = 0.05f;

        /// <summary>
        /// Lane B191: whether a part (<paramref name="partSize"/>, its drawn box's diagonal; 0 or less: nothing drawn)
        /// stands for a piece of the body it is bound to (<paramref name="bodySize"/>) and so is pictured by that body.
        /// </summary>
        internal static bool PicturedByBody(float partSize, float bodySize) =>
            bodySize > 1e-3f && float.IsFinite(bodySize) && !(partSize >= AnchorShare * bodySize);

        /// <summary>Lane B191: a part's picture on the body it stands for: centred on its anchor, a fifth of the body wide.</summary>
        internal const float PartShare = 0.22f;

        /// <summary>
        /// Lane B191: the frame of a part pictured by its body (<see cref="PicturedByBody"/>): on the part's anchor (the
        /// game's head point when it gives one, else where the part is), its radius a share of the body's, never less
        /// than the part itself. False when nothing in it can be trusted.
        /// </summary>
        internal static bool PartFrame(Vector3 anchor, Bounds body, out Vector3 centre, out float radius)
        {
            centre = anchor;
            radius = PartShare * .5f * body.size.magnitude;
            if (!(radius > 1e-3f) || !float.IsFinite(anchor.x + anchor.y + anchor.z)) return false;
            // an anchor far outside the body (a stale point, a part the game moved off): the body's middle instead
            if (body.SqrDistance(anchor) > radius * radius) centre = body.ClosestPoint(anchor);
            return true;
        }

        /// <summary>
        /// Lane B191: the battler bound to <paramref name="a"/> through <see cref="Actor.Parent"/> whose model pictures
        /// it (<see cref="PicturedByBody"/>), or null: <paramref name="a"/> is pictured by its own model.
        /// </summary>
        private (ushort Slot, ClassicLibrary.Instance Model)? BoundBody(StateView3D world, Snapshot s, BattleView v, Actor a, ClassicLibrary.Instance own)
        {
            if (a.Parent < 0 || a.Parent == a.Slot) return null;
            int at = a.Parent;
            for (int step = 0; step < 4 && at >= 0; step++)
            {
                if (world.ActorModel((ushort)at) is { } m && m.Parts.Count > 0 && m.Root.activeInHierarchy && BodyBounds(m.Parts, out var bodyBox))
                {
                    float partSize = BodyBounds(own.Parts, out var partBox) ? partBox.size.magnitude : 0f;
                    return PicturedByBody(partSize, bodyBox.size.magnitude) ? ((ushort)at, m) : null;
                }
                Actor? next = null;
                foreach (var x in s.Actors) if (x.Slot == at) { next = x; break; }
                if (next == null || next.Parent == at) return null;
                at = next.Parent;
            }
            return null;
        }

        /// <summary>Lane B191: the frame of a part pictured by its body: <see cref="PartFrame"/>, seen from its foes' side.</summary>
        private bool AimPart(Actor a, BattlerInfo b, ClassicLibrary.Instance own, ClassicLibrary.Instance body,
            out Vector3 centre, out Vector3 direction, out float radius)
        {
            var root = GameStateView.FieldPoint(a.Position);
            direction = Facing(b, root); centre = root; radius = 0;
            if (!BodyBounds(body.Parts, out var box)) return false;
            Vector3 anchor = b.HasHead ? GameStateView.FieldPoint(new Vector3(b.HeadX, b.HeadY, b.HeadZ))
                : BodyBounds(own.Parts, out var partBox) ? partBox.center : root;
            if (!PartFrame(anchor, box, out centre, out radius)) return false;
            _path = b.HasHead ? "part of its body (head point)" : "part of its body";
            _box = box.size;
            _headIn = new Vector3(float.NaN, 0, 0);
            return true;
        }

        /// <summary>Its opponents' side (so it is seen from the front), turned a little to one side, from a little above.</summary>
        internal Vector3 Facing(BattlerInfo b, Vector3 root)
        {
            bool foe = b.IsFoe;
            int others = foe ? _partyCount : _foeCount;
            Vector3 flat = others > 0 ? (foe ? _partyAt : _foesAt) / others - root : Ui.Camera != null ? Ui.Camera.transform.position - root : Vector3.forward;
            return FromSide(flat);
        }

        /// <summary>A flat direction turned a little to one side and raised a little (the portrait camera's offset).</summary>
        internal static Vector3 FromSide(Vector3 flat)
        {
            flat.y = 0;
            flat = flat.sqrMagnitude < 1e-6f || float.IsNaN(flat.x + flat.z) ? Vector3.forward : flat.normalized;
            flat = Quaternion.AngleAxis(24, Vector3.up) * flat;
            return flat * Mathf.Cos(8 * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(8 * Mathf.Deg2Rad);
        }

        /// <summary>
        /// Lane B160: a party member is seen from the way it faces (the game's heading, as <c>Ch_SetDir</c> keeps it), not
        /// from the foes' side: a member turned away from the middle of the foes (a cast, a run back to its place, a
        /// fiend at its back, a back attack) showed the back of its head (the owner's Lulu at Luca). Without a heading
        /// (not finite) the foes' side, <paramref name="fallback"/>.
        /// </summary>
        internal static Vector3 PersonFacing(float heading, Vector3 fallback)
        {
            if (!float.IsFinite(heading)) return fallback;
            var h = CameraMath.HeadingDirection(heading);
            return FromSide(new Vector3(h.x, 0, h.y));
        }

        /// <summary>For the checks: every fiend and aeon framed in one mode (<c>--portrait-mode=humanoid|quadruped|midpoint|frame-all|legacy</c>).</summary>
        internal static PortraitMode ForcedMode = PortraitFraming.Forced(GameSettings.Arg("portrait-mode"));
        /// <summary>The posed points (a body without readable meshes gives its parts' box corners: room for 40 parts).</summary>
        private static readonly Vector3[] Posed = new Vector3[Mathf.Max(PortraitBody.Most, 320)];
        /// <summary>A body's points at rest, for its mode (once per model).</summary>
        private static readonly Vector3[] AtRest = new Vector3[PortraitBody.Most];
        /// <summary>How far a quadruped's picture turns from its head-on view towards its side (degrees).</summary>
        internal const float QuarterTurn = 55f;
        /// <summary>Each model's mode once decided (by its file, <c>m209</c>): every instance and every battle gets the same.</summary>
        private static readonly Dictionary<string, (PortraitMode Mode, string Why)> ModeOf = new();
        /// <summary>A body with no skin (rigid parts only) has no bind pose: its shape is read over this many frames.</summary>
        internal const int RigidFrames = 12;

        /// <summary>
        /// Lane B37: a fiend's or an aeon's picture in its mode. The mode is decided once per model
        /// (<c>--portrait-mode</c>, else <see cref="PortraitFraming.ByModel"/>, else its shape at rest: a skin's bind
        /// pose, whatever pose the body is first seen in; a rigid body's over its first <see cref="RigidFrames"/> frames);
        /// the picture is then fit, each frame, to the part of the posed body the mode frames, as the camera sees it.
        /// </summary>
        private static bool TryMappedHeadPoint(Animation.IRigView? rig, out Vector3 head)
        {
            head = default;
            if (rig is not { Mapped: true }) return false;
            if (rig.SocketFrame(Animation.CanonicalRig.SocketHead, out head, out _)) return true;
            if (rig.SocketFrame(Animation.CanonicalRig.SocketNeck, out head, out _)) return true;
            if (rig.Bone(Animation.CanonicalRig.Head) is { } hb) { head = hb.position; return true; }
            if (rig.Bone(Animation.CanonicalRig.Neck) is { } nb) { head = nb.position; return true; }
            return false;
        }

        private bool Modes(BattlerInfo b, ClassicLibrary.Instance model, DrawList list, Animation.IRigView? rig, Vector3 root, Bounds box,
            out Vector3 centre, out Vector3 direction, out float radius, out float close)
        {
            close = 0; centre = box.center; direction = Vector3.forward; radius = 0;
            if (!list.Sampled)
            {
                list.Sampled = true;
                if (rig is { Mapped: true })
                {
                    list.Body = PortraitBody.Sample(model, rig);
                }
                else
                {
                    Animation.RigReadAudit.NotePortraitBody(mapped: false);
                    int element = b.HasHead ? HeadElement(model) : -1;
                    list.Body = PortraitBody.Sample(model, element);
                }
            }
            int count = list.Body != null ? list.Body.Pose(Posed) : 0;
            if (count < 8) count = BoxCorners(model);
            var head = TryMappedHeadPoint(rig, out var mappedHead) ? mappedHead
                : b.HasHead ? GameStateView.FieldPoint(new Vector3(b.HeadX, b.HeadY, b.HeadZ))
                : new Vector3(box.center.x, box.max.y, box.center.z);
            if (list.Mode == PortraitMode.Auto && !Decide(b, model, list, box, head, count)) return false;
            var mode = list.Mode;
            direction = Facing(b, root);
            // Lane B353: filter thin far-reaching outliers once per portrait update so quadruped yaw and Fit share the core.
            int coreCount = PortraitFraming.Core(Posed, count, Posed, out _);
            if (coreCount == 0) return false;
            if (mode == PortraitMode.Quadruped)
            {
                // from the side and a little in front: the way its head points along the body, turned to the camera's side
                Vector3 mid = PortraitFraming.MeanPoint(Posed, coreCount);
                var forward = head - mid;
                forward.y = 0;
                if (forward.sqrMagnitude > 1e-6f)
                {
                    forward.Normalize();
                    var side = Vector3.Cross(Vector3.up, forward);
                    if (Vector3.Dot(side, direction) < 0) side = -side;
                    var flat = forward * Mathf.Cos(QuarterTurn * Mathf.Deg2Rad) + side * Mathf.Sin(QuarterTurn * Mathf.Deg2Rad);
                    direction = flat * Mathf.Cos(8 * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(8 * Mathf.Deg2Rad);
                }
            }
            if (!PortraitFraming.FitCore(mode, Posed, coreCount, head, direction, out centre, out radius)) return false;
            // a head and shoulders keep the cut-off in front of the face (a raised arm is not drawn)
            if (mode == PortraitMode.Humanoid) close = radius;
            _path = list.ModeWhy == "forced" ? ForcedPaths[(int)mode] : list.ModeWhy == "by model" ? ModelPaths[(int)mode] : ShapePaths[(int)mode];
            _box = box.size;
            _headIn = new Vector3(float.NaN, 0, 0);
            if (b.HasHead)
            {
                Vector3 min = box.min, size = box.size;
                _headIn = new Vector3((head.x - min.x) / Mathf.Max(size.x, 1e-3f), (head.y - min.y) / Mathf.Max(size.y, 1e-3f), (head.z - min.z) / Mathf.Max(size.z, 1e-3f));
            }
            return true;
        }
        private static readonly string[] ForcedPaths = Paths("forced"), ModelPaths = Paths("by model"), ShapePaths = Paths("by shape");
        private static string[] Paths(string why)
        {
            var all = new string[(int)PortraitMode.Legacy + 1];
            for (int i = 0; i < all.Length; i++) all[i] = PortraitFraming.Name((PortraitMode)i) + " (" + why + ")";
            return all;
        }

        private static string ModelName(ClassicLibrary.Instance model)
        {
            string name = model.Root.name;
            return name.Substring(name.LastIndexOf(' ') + 1);
        }

        /// <summary>
        /// Decides <paramref name="list"/>'s mode (false while a rigid body's shape is still being read: no picture yet).
        /// <paramref name="count"/> of <see cref="Posed"/> hold the body as it stands now.
        /// </summary>
        private static bool Decide(BattlerInfo b, ClassicLibrary.Instance model, DrawList list, Bounds box, Vector3 head, int count)
        {
            string name = ModelName(model);
            if (ForcedMode != PortraitMode.Auto) { list.Mode = ForcedMode; list.ModeWhy = "forced"; return true; }
            if (ModeOf.TryGetValue(name, out var known)) { list.Mode = known.Mode; list.ModeWhy = known.Why; return true; }
            PortraitShape shape;
            var body = list.Body;
            if (body != null && body.RestIsBound)
            {
                // the skin as bound: the same shape whatever pose the body is in now
                shape = body.RestShape(head, AtRest);
            }
            else
            {
                // rigid parts only: the shape read over its first frames (a bob or a swing averages out)
                float parts = 0, whole = Mathf.Max(box.size.x * box.size.y * box.size.z, 1e-6f);
                foreach (var part in model.Parts)
                    if (part.Renderer != null && part.Renderer.enabled)
                    {
                        var size = part.Renderer.bounds.size;
                        parts += size.x * size.y * size.z;
                    }
                list.Shapes.Add(PortraitFraming.Measure(Posed, count, head, parts / whole));
                if (list.Shapes.Count < RigidFrames && !PortraitFraming.ByModel.ContainsKey(name)) return false;
                shape = PortraitFraming.Mean(list.Shapes);
            }
            if (PortraitFraming.ByModel.TryGetValue(name, out var listed)) { list.Mode = listed; list.ModeWhy = "by model"; }
            else { list.Mode = PortraitFraming.Classify(shape); list.ModeWhy = "by shape"; }
            ModeOf[name] = (list.Mode, list.ModeWhy);
            list.Shapes.Clear();
            // for the checks: the shape as first seen too (what decided the mode before the rest pose did)
            var seen = PortraitFraming.Measure(Posed, count, head, body != null ? body.RestSolid : shape.Solid);
            Debug.Log($"ffx portraits: {model.Root.name} framed {PortraitFraming.Name(list.Mode)} ({list.ModeWhy}; "
                + $"{(body != null && body.RestIsBound ? "at rest" : "over its first frames")}, {shape}{(b.HasHead ? "" : ", no head point")}; "
                + $"as first seen {PortraitFraming.Name(PortraitFraming.Classify(seen))}, {seen})");
            return true;
        }

        /// <summary>A body with no readable mesh: its drawn parts' box corners, into <see cref="Posed"/>.</summary>
        private static int BoxCorners(ClassicLibrary.Instance model)
        {
            int n = 0;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || !part.Renderer.enabled) continue;
                var b = part.Renderer.bounds;
                for (int k = 0; k < 8 && n < Posed.Length; k++)
                    Posed[n++] = new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z);
            }
            return n;
        }
    }
}
