#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>
    /// Lane B150 + E33 visual polish &amp; equipped gear: the party picker's 3D ensemble stage. Each member's own model
    /// (<c>PLAYER_MODELS</c>) stands in its battle idle (<see cref="ReserveIdle"/>) wearing its currently equipped
    /// weapon (attachment point <c>0x0e</c>) and armour (attachment point <c>0x0f</c>), posed smoothly on every
    /// displayed frame the game clock moves.
    /// <para>
    /// Renders into a 4x MSAA transparent linear HDR canvas (cleared to RGBA 0) via one <see cref="CommandBuffer"/> on
    /// <c>beginContextRendering</c> (gated by <see cref="OffscreenStage.Allow"/> with a synchronous fallback when the
    /// world camera rests under Blur/Dim), and resolves dirty cells through <c>PartyPickerComposite.shader</c> into a
    /// straight-alpha RGBA atlas with soft ground contact shadows, painterly backlit hero aura, refined silhouette rim,
    /// chiaroscuro 3-point studio lighting, and smooth focus dolly/turn-in. Nothing is posed, drawn or held while shut.
    /// </para>
    /// </summary>
    internal sealed class PartyPickerStage : IDisposable
    {
        internal const int MaxCells = PartyPickerState.MaxRows;
        internal const int Columns = 4;
        internal const int RowsOfCells = (MaxCells + Columns - 1) / Columns;
        internal const int Gutter = 2;
        private const int ShowcaseLayer = 31;
        private const float Fov = 18f;
        /// <summary>A cell's width over its height: wide enough for standing poses plus equipped swords, staves and lances.</summary>
        internal const float CellAspect = 0.78f;
        /// <summary>Lane B260: offscreen atlas cell width over height, wide enough to capture held gear without shrinking bodies.</summary>
        internal const float StageAspect = 1.24f;
        private const float CellEdgeMargin = 0.03f;
        private const float BodySideMargin = 0.02f;
        private const float GearSideMargin = 0.015f;
        private const int IdleEnvelopeSamples = 4;
        /// <summary>The most character models kept (the party, a guest and room to spare); unused ones past it are destroyed.</summary>
        internal const int MaxKept = 12;
        /// <summary>The most equipped weapon/armour instances kept across party members.</summary>
        internal const int MaxKeptGear = 20;
        internal const string StageName = "FFXU party picker stage";
        internal const string CanvasName = "FFXU party picker canvas";
        internal const string AtlasName = "FFXU party picker atlas";
        private const int PointWeapon = 0x0e;
        private const int PointArmour = 0x0f;
        private const float PointOffsetScale = 100f;
        private const float FocusSpeed = 7.5f;

        /// <summary>The mark each cell gets: none, the game's cursor, or the pointer's hover.</summary>
        internal enum Mark : byte { None, Cursor, Hover }

        internal struct DrawCall
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh, Pass, Queue;
        }

        internal readonly struct AttachSpec
        {
            public readonly int Element;
            public readonly Vector3 LocalOffset;
            public AttachSpec(int element, Vector3 localOffset) { Element = element; LocalOffset = localOffset; }
        }

        internal readonly struct MemberPoints
        {
            public readonly AttachSpec Weapon;
            public readonly AttachSpec Armour;
            public MemberPoints(AttachSpec weapon, AttachSpec armour) { Weapon = weapon; Armour = armour; }
        }

        private sealed class GearPiece
        {
            public string Key = "";
            public string Model = "";
            public Task<ClassicLibrary.Asset?>? Load;
            public Task<ushort[]>? BasesLoad;
            public ushort[]? Bases;
            public Task<ClassicLibrary.Instance?>? Make;
            public ClassicLibrary.Instance? Instance;
            public bool Failed, SkinRecalcActive;
            public readonly List<DrawCall> Draws = new();
            public readonly List<SkinnedMeshRenderer> Skins = new();
            public readonly SkinMirrorCull MirrorCull = new();
            public int MirrorRevision = -1;
            /// <summary>Lane B252: the model's <c>SkeletonNode_N</c> transforms by element (a skinned weapon's joints).</summary>
            public readonly Dictionary<int, Transform> Nodes = new();
            /// <summary>Lane B260: extreme vertices (26-DOP) of all gear parts in root-local space, computed once at stage time.</summary>
            public Vector3[] Hull = Array.Empty<Vector3>();
            public int LastUsed;
        }

        private sealed class Member
        {
            public string Key = "";
            public string GameModel = "";
            public string Model = "";
            public Task<ClassicLibrary.Asset?>? Load;
            public Task<ClassicLibrary.Asset?>? GameLoad;
            public Task<ClassicLibrary.Instance?>? Make;
            public ClassicLibrary.Instance? Instance;
            public StateView3D.BoneDriver? Bones;
            public Animation.RetargetClipPose? Retarget;
            /// <summary>Lane B511: the figure's shared staging (bones, retarget, chains) and rules.</summary>
            public MenuFigure? Figure;
            public Animation.RigMap? ShownMap;
            public Animation.ClothChainDriver? Chains;
            /// <summary>Lane B511: the hidden models last applied to <see cref="Instance"/>: the cut state belongs to the instance.</summary>
            public ulong HiddenApplied;
            /// <summary>Review B511 (the census): the last parts rule ran with Rikku's claw on this figure (her forearm hidden).</summary>
            public bool ClawOn;
            public ReserveIdle.Clip? Clip;
            public bool ClipKnown, RetargetTried, Failed, Framed, Warm, WarmDrawn, SkinRecalcActive;
            /// <summary>Lane B511: the instance's parts may not be as <see cref="HiddenApplied"/> says (staged, re-staged, new detail meshes).</summary>
            public bool PartsDirty;
            public bool IsSwapped => !string.Equals(GameModel, Model, StringComparison.OrdinalIgnoreCase);
            public readonly List<DrawCall> Draws = new();
            public readonly List<SkinnedMeshRenderer> Skins = new();
            public readonly SkinMirrorCull MirrorCull = new();
            public int MirrorRevision = -1;
            /// <summary>Every <c>SkeletonNode_N</c> transform (skinned and unskinned leaf attach bones) by element id.</summary>
            public readonly Dictionary<int, Transform> AllBones = new();
            /// <summary>Unskinned <c>SkeletonNode_N</c> transforms (parent-before-child) not driven by <see cref="Bones"/>.</summary>
            public readonly List<(Transform Target, int Element)> ExtraBones = new();
            public GearPiece? Weapon;
            public GearPiece? Armour;
            /// <summary>Lane B252: the weapon whose joints <see cref="Follow"/> was matched for, and the pairs (gear joint, own element).</summary>
            public GearPiece? FollowOf;
            public readonly List<(Transform Gear, Transform Holder)> Follow = new();
            /// <summary>Lane B382: skinned weapon joints paired with game elements for retargeted FFX-2 holders (Rikku's claws).</summary>
            public readonly List<(Transform Gear, int GameElement)> RetargetFollow = new();
            /// <summary>Lane B252: bone chains only cloth is skinned to (ribbons, braids), root first; hung under gravity after each pose.</summary>
            public Transform[][] Hang = Array.Empty<Transform[]>();
            /// <summary>Lane B480: the bones the figure is sized by (<see cref="FitBonesOf"/>): feet to head, never dress
            /// trains, capes, hair or tail chains.</summary>
            public Transform[] FitBones = Array.Empty<Transform>();
            /// <summary>Review B252: the body's capsules (bind space, per bone) the hung chains drape around, and their posed copies.</summary>
            public BodyCapsule[] Body = Array.Empty<BodyCapsule>();
            public PosedCapsule[] BodyPosed = Array.Empty<PosedCapsule>();
            public string WantWeapon = "";
            public string WantArmour = "";
            public Vector3 Centre;
            public float HalfHeight;
            /// <summary>
            /// Review B511, for the frame census: the fit box the member was sized by (<see cref="Frame"/>): world y of its feet and of
            /// its head, and its least and greatest extent across the view. NaN when it fell back to the default frame.
            /// </summary>
            public float FitLo = float.NaN, FitHi = float.NaN, FitLeft = float.NaN, FitRight = float.NaN;
            /// <summary>
            /// Review B511: the half-height this member needs alone (<see cref="PickerFraming.Fit"/> of its fit box, the wider
            /// need of its height and its width). The party's frame is the most of these in the cells. NaN on the default frame.
            /// </summary>
            public float OwnHalf = float.NaN;
            public float FloorV = 0.08f;
            public int LastUsed;
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out");
        private static readonly int FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient");
        private static readonly int LightDirs = Shader.PropertyToID("_ffx_light_dirs");
        private static readonly int LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly int ColourScale = Shader.PropertyToID("_ffx_colour_scale");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow");
        private static readonly int ThresholdId = Shader.PropertyToID("_AlphaThreshold");
        private static readonly int PoSource = Shader.PropertyToID("_PoSource"), PoRect = Shader.PropertyToID("_PoRect"),
            PoTexel = Shader.PropertyToID("_PoTexel"), PoBack = Shader.PropertyToID("_PoBack"),
            PoColour = Shader.PropertyToID("_PoColour"), PoParams = Shader.PropertyToID("_PoParams"),
            PoState = Shader.PropertyToID("_PoState"), PoFloor = Shader.PropertyToID("_PoFloor"),
            PoBodyScale = Shader.PropertyToID("_PoBodyScale");

        private static readonly Vector4 NoFog = new(65536f, 65537f, 1f, 0f);
        // Chiaroscuro 3-point studio lighting: sculptural warm key, cool slate-indigo rim, subtle warm bounce fill.
        private static readonly Vector4 StudioAmbientBase = new(0.24f, 0.25f, 0.30f, 0f);
        private static readonly Vector4 StudioAmbientFocus = new(0.30f, 0.29f, 0.33f, 0f);
        private static readonly Vector4 KeyBase = new(0.94f, 0.89f, 0.82f, 0f);
        private static readonly Vector4 KeyFocus = new(1.16f, 1.07f, 0.94f, 0f);
        private static readonly Vector4 RimBase = new(0.46f, 0.58f, 0.78f, 0f);
        private static readonly Vector4 RimFocus = new(0.62f, 0.76f, 0.98f, 0f);
        private static readonly Vector4 FillBase = new(0.16f, 0.14f, 0.13f, 0f);
        private static readonly Vector4 FillFocus = new(0.24f, 0.19f, 0.14f, 0f);

        /// <summary>Warm champagne-gold cursor highlight (Remastered E33 palette).</summary>
        private static readonly Color CursorGold = new Color32(244, 206, 128, 215);
        /// <summary>Classic PS2 gold cursor highlight.</summary>
        private static readonly Color CursorClassic = new Color32(255, 224, 118, 225);
        /// <summary>Cool pearl-ivory hover highlight.</summary>
        private static readonly Color HoverPearl = new Color32(210, 232, 244, 165);

        /// <summary>Base front-three-quarter view direction used for consistent framing.</summary>
        private static readonly Vector3 FrameViewDir = (Quaternion.AngleAxis(14f, Vector3.up) * new Vector3(0f, 0.06f, -1f)).normalized;
        /// <summary>Where the stage stands: far from any room, on a layer the world camera never draws.</summary>
        private static readonly Vector3 StageAt = new(0f, -20000f, 0f);
        /// <summary>Refined silhouette rim width, in pixels of a cell 200 px wide.</summary>
        internal const float OutlineWidth = 1.75f;

        // Verified fallback attachment points (0x0e weapon, 0x0f armour) from FFX .chr tables for c001..c008.
        private static readonly Dictionary<string, MemberPoints> FallbackPoints = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c001"] = new MemberPoints(new AttachSpec(50, Vector3.zero), new AttachSpec(13, new Vector3(-1.6f, 0f, 0.8f))),
            ["c002"] = new MemberPoints(new AttachSpec(24, Vector3.zero), new AttachSpec(38, new Vector3(-2.5f, -0.1f, 0.4f))),
            ["c003"] = new MemberPoints(new AttachSpec(63, Vector3.zero), new AttachSpec(77, new Vector3(-1.5f, 0f, 0f))),
            ["c004"] = new MemberPoints(new AttachSpec(36, Vector3.zero), new AttachSpec(52, new Vector3(0.7f, 0f, 1.0f))),
            ["c005"] = new MemberPoints(new AttachSpec(57, Vector3.zero), new AttachSpec(73, new Vector3(-1.0f, 0f, 0f))),
            ["c006"] = new MemberPoints(new AttachSpec(121, Vector3.zero), new AttachSpec(96, new Vector3(0f, -0.3f, 0.9f))),
            ["c007"] = new MemberPoints(new AttachSpec(8, Vector3.zero), new AttachSpec(43, new Vector3(-1.6f, 0f, 0.4f))),
            ["c008"] = new MemberPoints(new AttachSpec(113, Vector3.zero), new AttachSpec(-1, Vector3.zero)),
            // Lane B302: in PartyPicker/Reserve menus x2_c001 plays its FFX-2 Gunner stance (hands empty, point 0x0e at
            // floor origin) and x2_c026 cannot hide its sleeved forearm for FFX's claw, so hide held weapons (-1) in
            // menu/reserve stages while keeping armlet/targe. (Active battle keeps Yuna's staff in her hands.)
            ["x2_c001"] = new MemberPoints(new AttachSpec(-1, Vector3.zero), new AttachSpec(40, Vector3.zero)),
            ["x2_c026"] = new MemberPoints(new AttachSpec(-1, Vector3.zero), new AttachSpec(128, Vector3.zero)),
        };

        private readonly Dictionary<string, Member> _kept = new(StringComparer.Ordinal);
        private readonly Dictionary<string, GearPiece> _keptGear = new(StringComparer.Ordinal);
        // lane B284: shared with the battle's reserve portraits (ReserveGearStage); main thread only
        private static readonly Dictionary<string, MemberPoints> PointsCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Member?[] _cells = new Member?[MaxCells];
        private readonly Mark[] _marks = new Mark[MaxCells];
        private readonly bool[] _greyed = new bool[MaxCells];
        private readonly float[] _focus = new float[MaxCells];
        private readonly float[] _phase = new float[MaxCells];
        private readonly bool[] _cellCanvasDirty = new bool[MaxCells];
        private readonly bool[] _cellAtlasDirty = new bool[MaxCells];
        private readonly bool[] _cellDrawn = new bool[MaxCells];
        private readonly long[] _cellPoseQuant = new long[MaxCells];
        private readonly Member?[] _atlasCellMember = new Member?[MaxCells];
        private readonly Mark[] _atlasCellMark = new Mark[MaxCells];
        private readonly bool[] _atlasCellGreyed = new bool[MaxCells];
        // Lane B260: per-cell cached horizontal body+gear extent and off-axis frustum shift (updated once per open/gear change).
        private readonly float[] _cellPMin = new float[MaxCells];
        private readonly float[] _cellPMax = new float[MaxCells];
        private readonly float[] _cellCamShift = new float[MaxCells];
        private readonly float[] _cellGearScale = new float[MaxCells];
        private readonly float[] _cellSafePMin = new float[MaxCells];
        private readonly float[] _cellSafePMax = new float[MaxCells];
        private readonly float[] _cellMaxShiftP = new float[MaxCells];
        private readonly int[] _cellFramingVersion = new int[MaxCells];
        private readonly Member?[] _cellFramedMember = new Member?[MaxCells];
        private readonly GearPiece?[] _cellFramedWeapon = new GearPiece?[MaxCells];
        private readonly GearPiece?[] _cellFramedArmour = new GearPiece?[MaxCells];
        private readonly bool[] _cellFramedWeaponReady = new bool[MaxCells];
        private readonly bool[] _cellFramedArmourReady = new bool[MaxCells];
        private readonly int[] _cellFramedCount = new int[MaxCells];
        private readonly bool[] _cellFramedStrip = new bool[MaxCells];
        private readonly float[] _cellFramedSafePMin = new float[MaxCells];
        private readonly float[] _cellFramedSafePMax = new float[MaxCells];
        private readonly float[] _cellFramedMaxShiftP = new float[MaxCells];
        private static readonly List<Vector3> ScratchHullVerts = new();
        private static readonly List<Vector3> ScratchBodyPts = new(256);
        private static readonly List<Vector3> ScratchGearPts = new(128);
        private static readonly Vector3[] Dop26Dirs = BuildDop26Dirs();
        private readonly string[] _prefetchModels = new string[MaxCells];
        private readonly string[] _prefetchWeapons = new string[MaxCells];
        private readonly string[] _prefetchArmours = new string[MaxCells];
        private int _prefetchCount;
        private readonly List<Material> _materials = new();
        private readonly List<DrawCall> _cellDraws = new();
        private readonly List<Vector4> _roomDirs = new(), _roomColours = new();
        private readonly Vector4[] _studioDirs = new Vector4[3];
        private readonly Vector4[] _studioColours = new Vector4[3];
        /// <summary>Lane B511: cuts and shows the figures' models (<see cref="HiddenParts.Apply"/>); the rules are <see cref="MenuFigure.PartsMask"/>.</summary>
        private readonly HiddenParts _hidden = new();

        private GameObject? _stage;
        private RenderTexture? _canvas, _atlas;
        private CommandBuffer? _commands;
        private Material? _composite;
        private bool _compositeIsTransparent;
        private MaterialPropertyBlock? _props;
        private CancellationTokenSource _cancel = new();
        private ReserveIdle.Clock _clock;
        private int _cellCount, _cellW, _cellH, _use;
        private float _desiredCellHeightPx;
        private bool _open, _renderRequested, _disposed, _compositeTried, _outlinePipelineWarmed;
        private bool _atlasNeedsClear = true, _animateOnlyMarked, _allLoaded, _classicLook;
        private int _drawnFrame = -1, _rpFrame = -1, _requestedFrame = -1;
        private Color _backdrop = new Color32(10, 30, 40, 255);
        private Color _atlasBackdrop;
        private Member? _lastWarmMember;

        internal bool Open => _open;
        internal RenderTexture? Atlas => _atlas;
        internal int CellCount => _cellCount;
        internal int CellWidth => _cellW;
        internal int CellHeight => _cellH;
        internal int KeptCount => _kept.Count;
        internal int KeptGearCount => _keptGear.Count;
        internal int LiveInstances
        {
            get { int n = 0; foreach (var m in _kept.Values) if (m.Instance != null) n++; return n; }
        }
        /// <summary>Number of currently displayed cells that have at least one equipped gear piece loaded and drawn.</summary>
        internal int ReadyGearCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _cellCount; i++)
                {
                    var m = _cells[i];
                    if (m == null) continue;
                    if ((m.Weapon != null && m.Weapon.Instance != null && m.Weapon.Draws.Count > 0)
                        || (m.Armour != null && m.Armour.Instance != null && m.Armour.Draws.Count > 0))
                        n++;
                }
                return n;
            }
        }
        /// <summary>For the checks: frames drawn, poses applied and draws made from <see cref="Tick"/> (no camera).</summary>
        internal long Draws { get; private set; }
        internal long Poses { get; private set; }
        internal long FallbackDraws { get; private set; }
        /// <summary>Bumped when a cell's picture changes from nothing to something (the cards repaint).</summary>
        internal int Version { get; private set; }
        /// <summary>For the cost check: no 3D members (the cards draw without them).</summary>
        internal static bool Suppress = GameSettings.Flag("no-picker-3d");

        internal PartyPickerStage()
        {
            for (int i = 0; i < MaxCells; i++)
            {
                _cellGearScale[i] = 1f;
                _cellSafePMin[i] = float.NegativeInfinity;
                _cellSafePMax[i] = float.PositiveInfinity;
            }
            RenderPipelineManager.beginContextRendering += BeforeRendering;
            Application.quitting += Dispose;
        }

        /// <summary>
        /// Lane B260: records cell <paramref name="cell"/>'s horizontal safe screen budget (in half-height units from
        /// card centre) and maximum clean plinth shift so <see cref="EnsureCellExtent"/> can foreshorten overflowing
        /// gear via 3/4 yaw before shifting or pulling back. Called once on layout/resize, never per frame.
        /// </summary>
        internal void SetCellScreenBudget(int cell, float safePMin, float safePMax, float maxShiftP)
        {
            if ((uint)cell >= MaxCells) return;
            _cellSafePMin[cell] = safePMin;
            _cellSafePMax[cell] = safePMax;
            _cellMaxShiftP[cell] = Mathf.Max(0f, maxShiftP);
        }

        /// <summary>Lane B260: cached horizontal body+gear extent (in half-height units) and off-axis frustum shift for <paramref name="cell"/>.</summary>
        internal void CellExtent(int cell, out float pMin, out float pMax, out float camShift, out int framingVersion)
        {
            if ((uint)cell >= MaxCells) { pMin = pMax = camShift = 0f; framingVersion = 0; return; }
            pMin = _cellPMin[cell];
            pMax = _cellPMax[cell];
            camShift = _cellCamShift[cell];
            framingVersion = _cellFramingVersion[cell];
        }

        /// <summary>
        /// Review B426: cell <paramref name="cell"/>'s measured body+gear span before any pull-back (half-height units
        /// of the member's own framing, so independent of the drawn size); false until the cell has been measured.
        /// </summary>
        internal bool RawExtent(int cell, out float pMin, out float pMax)
        {
            pMin = pMax = 0f;
            if ((uint)cell >= MaxCells || _cellFramedMember[cell] == null || _cellFramedStrip[cell]) return false;
            float s = _cellGearScale[cell] > 0f ? _cellGearScale[cell] : 1f;
            pMin = _cellPMin[cell] * s;
            pMax = _cellPMax[cell] * s;
            return pMax > pMin;
        }

        /// <summary>Review B426: bumped whenever any cell's measured span changes (the lineup height follows it).</summary>
        internal int ExtentRevision { get; private set; }

        /// <summary>Lane B260: framing version for <paramref name="cell"/> (bumped when gear extent or frustum shift changes).</summary>
        internal int CellFramingVersion(int cell) => (uint)cell < MaxCells ? _cellFramingVersion[cell] : 0;

        /// <summary>Lane B260: normalized U coordinate of the body's optical centre inside <paramref name="cell"/>.</summary>
        internal float CellBodyU(int cell) =>
            (uint)cell < MaxCells ? 0.5f - 0.5f * _cellCamShift[cell] / StageAspect : 0.5f;

        /// <summary>Whether cell <paramref name="cell"/> has a picture to show.</summary>
        internal bool Ready(int cell) =>
            (uint)cell < (uint)_cellCount && _cells[cell] is { Framed: true } m && m.Draws.Count > 0
            && _atlas != null && (_cellDrawn[cell] || _drawnFrame >= 0);

        /// <summary>
        /// Lane B426: records the largest drawn physical pixel height of a chooser cell (cursor-focused card) so
        /// <see cref="EnsureTargets"/> renders at screen pixel size instead of bilinearly upscaling.
        /// </summary>
        internal void SetDesiredCellHeight(float drawnHeightPx)
        {
            if (!(drawnHeightPx > 1f) || !float.IsFinite(drawnHeightPx)) return;
            _desiredCellHeightPx = drawnHeightPx;
            if (_canvas == null || _atlas == null) return;
            int want = PickerFraming.CellHeight(Screen.height, _desiredCellHeightPx, SystemInfo.maxTextureSize);
            if (want > _cellH || _cellH - want > 64)
            {
                _atlasNeedsClear = true;
                for (int i = 0; i < _cellCount; i++)
                {
                    if (_cells[i] != null)
                    {
                        _cellCanvasDirty[i] = true;
                        _cellAtlasDirty[i] = true;
                        _cellDrawn[i] = false;
                    }
                }
            }
        }

        /// <summary>The atlas rectangle of <paramref name="cell"/> (v up), exact cell edges for 1:1 texel-to-pixel alignment.</summary>
        internal Rect Uv(int cell)
        {
            if (_atlas == null || _cellW <= 0 || (uint)cell >= MaxCells) return new Rect(0, 0, 1, 1);
            float w = _atlas.width, h = _atlas.height;
            int x = cell % Columns * (_cellW + Gutter), y = cell / Columns * (_cellH + Gutter);
            return new Rect(x / w, y / h, _cellW / w, _cellH / h);
        }

        /// <summary>
        /// Early field warm-up (called once on a calm frame before Triangle opens): loads <c>PartyPickerComposite</c>
        /// and executes a single 4x4 temporary RT pass to compile its GPU PSO, then frees the temp RTs immediately so
        /// <see cref="Atlas"/> stays null while shut.
        /// </summary>
        internal void WarmOutlinePipeline()
        {
            if (_disposed || Suppress || _outlinePipelineWarmed) return;
            _outlinePipelineWarmed = true;
            EnsureOutline();
            if (_composite == null || _props == null) return;
            RenderTexture? tmpCanvas = null, tmpAtlas = null;
            CommandBuffer? cmd = null;
            try
            {
                var fmt = PortraitOutlineMask.ResolveCanvasFormat();
                var desc = new RenderTextureDescriptor(4, 4, fmt, PortraitOutlineMask.ResolveDepthFormat())
                {
                    msaaSamples = PortraitOutlineMask.TargetMsaa,
                    bindMS = false,
                    useMipMap = false,
                    autoGenerateMips = false,
                };
                desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc), PortraitOutlineMask.TargetMsaa);
                tmpCanvas = new RenderTexture(desc) { hideFlags = HideFlags.HideAndDontSave };
                tmpCanvas.Create();
                tmpAtlas = new RenderTexture(4, 4, 0, fmt) { antiAliasing = 1, hideFlags = HideFlags.HideAndDontSave };
                tmpAtlas.Create();
                cmd = new CommandBuffer { name = "FFXU picker composite warmup" };
                var store = tmpCanvas.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
                cmd.SetRenderTarget(tmpCanvas, RenderBufferLoadAction.DontCare, store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(true, true, Color.clear);
                cmd.SetRenderTarget(tmpAtlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(false, true, Color.clear);
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                _props.Clear();
                _props.SetTexture(PoSource, tmpCanvas);
                _props.SetVector(PoRect, new Vector4(0f, 0f, 1f, 1f));
                _props.SetVector(PoTexel, new Vector4(0.25f, 0.25f, 1.5f, 0.5f));
                _props.SetVector(PoBack, _backdrop.linear);
                _props.SetVector(PoColour, CursorGold.linear);
                _props.SetVector(PoParams, new Vector4(PortraitOutlineMask.CoverageBoost, PortraitOutlineMask.InsideDivisor, 0f, 0.5f));
                _props.SetVector(PoState, new Vector4(1f, 1f, 0f, 0.45f));
                _props.SetVector(PoFloor, new Vector4(0.08f, 0.30f * (CellAspect / StageAspect), 0.045f, 0.22f));
                _props.SetFloat(PoBodyScale, 1f);
                cmd.SetViewport(new Rect(0, 0, 4, 4));
                cmd.DrawProcedural(Matrix4x4.identity, _composite, 0, MeshTopology.Triangles, 3, 1, _props);
                var prev = RenderTexture.active;
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = prev;
            }
            finally
            {
                if (cmd != null) cmd.Release();
                if (tmpCanvas != null) { tmpCanvas.Release(); DestroyObject(tmpCanvas); }
                if (tmpAtlas != null) { tmpAtlas.Release(); DestroyObject(tmpAtlas); }
            }
        }

        /// <summary>
        /// Starts loading <paramref name="models"/> (and their equipped weapons/armours and idles) in the background,
        /// before the picker opens, spreading activation, framing, RT creation and 1-member-per-frame warm draws across
        /// frames so the member select's first open frame has no hitch.
        /// </summary>
        internal void Prefetch(ClassicLibrary? library, IReadOnlyList<string> models, Color backdrop,
            IReadOnlyList<string>? weapons = null, IReadOnlyList<string>? armours = null)
        {
            if (_disposed || Suppress || library == null || !library.Open) return;
            if (_backdrop != backdrop) { _backdrop = backdrop; _atlasNeedsClear = true; }
            int count = Math.Min(models.Count, MaxCells);
            _prefetchCount = count;
            for (int i = 0; i < count; i++)
            {
                string model = models[i];
                string wep = weapons != null && i < weapons.Count ? weapons[i] : "";
                string arm = armours != null && i < armours.Count ? armours[i] : "";
                _prefetchWeapons[i] = wep;
                _prefetchArmours[i] = arm;
                if (model.Length > 0)
                {
                    string visual = Looks.ModelDetail.ModelDetailSettings.ResolveMenuModel(model);
                    var m = Keep(model, visual);
                    _prefetchModels[i] = m.Key;
                    AssignGear(m, wep, arm);
                }
                else
                {
                    _prefetchModels[i] = "";
                }
            }
            for (int i = count; i < MaxCells; i++)
            {
                _prefetchModels[i] = "";
                _prefetchWeapons[i] = "";
                _prefetchArmours[i] = "";
            }
            if (!_allLoaded) Advance(library);
            if (!_open) WarmOneStep();
        }

        /// <summary>Continues the 1-step-per-frame Triangle-menu warm-up on render frames between game updates.</summary>
        internal void PrefetchTick(ClassicLibrary? library)
        {
            if (_disposed || Suppress || _open || _prefetchCount <= 0 || library == null || !library.Open) return;
            if (!_allLoaded) Advance(library);
            WarmOneStep();
        }

        private void WarmOneStep()
        {
            if (!_compositeTried)
            {
                EnsureOutline();
                return;
            }
            bool anyPendingWarm = false;
            for (int i = 0; i < _prefetchCount; i++)
            {
                string name = _prefetchModels[i];
                if (string.IsNullOrEmpty(name) || !_kept.TryGetValue(name, out var m)) continue;
                if (m.Failed) continue;
                if (m.Instance == null || m.Bones == null || !m.ClipKnown) { anyPendingWarm = true; continue; }
                if (m.Warm)
                {
                    if (!m.Instance.Root.activeSelf) m.Instance.Root.SetActive(true);
                    SetGearActive(m, true);
                    continue;
                }
                m.Warm = true;
                var root = m.Instance.Root;
                root.SetActive(true);
                PlayPose(m, 0f);
                if (!m.Framed) Frame(m);
                SetSkinRecalc(m, false);
                WarmPoses++;
                return;
            }
            if (anyPendingWarm || _prefetchCount <= 0) return;

            int wantH = PickerFraming.CellHeight(Screen.height, _desiredCellHeightPx, SystemInfo.maxTextureSize);
            if (_canvas == null || _atlas == null || wantH > _cellH || _cellH - wantH > 64)
            {
                EnsureTargets();
                return;
            }

            for (int i = 0; i < _prefetchCount; i++)
            {
                string name = _prefetchModels[i];
                if (string.IsNullOrEmpty(name) || !_kept.TryGetValue(name, out var m)) continue;
                if (!m.Framed || m.Draws.Count == 0 || m.Instance == null) continue;
                if (SyncMemberDetail(m))
                {
                    m.WarmDrawn = false;
                    if (ReferenceEquals(_atlasCellMember[i], m)) _atlasCellMember[i] = null;
                }
                Mark warmMark = i == 0 ? Mark.Cursor : Mark.None;
                if (!_atlasNeedsClear && _atlasBackdrop == _backdrop && ReferenceEquals(_atlasCellMember[i], m)
                    && _atlasCellMark[i] == warmMark && CellExtentCurrent(i, m, _prefetchCount, strip: false))
                    continue;
                if (!m.Instance.Root.activeSelf) m.Instance.Root.SetActive(true);
                SetGearActive(m, true);
                PoseGear(m);
                EnsureCellExtent(i, m, _prefetchCount, strip: false, poseSeconds: 0f);
                WarmDrawCell(i, m, warmMark);
                return;
            }
            if (_lastWarmMember != null) { SetSkinRecalc(_lastWarmMember, false); _lastWarmMember = null; }
        }

        private void WarmDrawCell(int cell, Member m, Mark mark)
        {
            if (_canvas == null || _atlas == null || _commands == null) return;
            if (_lastWarmMember != null && !ReferenceEquals(_lastWarmMember, m)) SetSkinRecalc(_lastWarmMember, false);
            _lastWarmMember = m;
            SetSkinRecalc(m, true);
            var cmd = _commands;
            cmd.Clear();
            HideFromWorld();
            var clearColor = _compositeIsTransparent ? Color.clear : PortraitOutlineMask.BackdropClearColor(_backdrop.linear);
            var atlasClear = _compositeIsTransparent ? Color.clear : _backdrop.linear;
            var store = _canvas.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
            cmd.SetRenderTarget(_canvas, RenderBufferLoadAction.DontCare, store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cmd.ClearRenderTarget(true, true, clearColor);

            BeginStudioGlobals(cmd, out var fog, out var ambient, out var scale, out var shadow, out var roomClip);
            float focus = mark == Mark.Cursor ? 1f : 0f;
            DrawMemberToCanvas(cmd, cell, m, focus, _prefetchCount);
            cmd.DisableScissorRect();

            if (_atlasNeedsClear || _atlasBackdrop != _backdrop)
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(false, true, atlasClear);
                Array.Clear(_atlasCellMember, 0, _atlasCellMember.Length);
                _atlasNeedsClear = false;
                _atlasBackdrop = _backdrop;
            }
            else
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            }
            ResolveCellToAtlas(cmd, cell, m, mark, false, focus, _backdrop.linear);
            EndStudioGlobals(cmd, fog, ambient, scale, shadow, in roomClip);

            var prev = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = prev;
            _atlasCellMember[cell] = m;
            _atlasCellMark[cell] = mark;
            _atlasCellGreyed[cell] = false;
            m.WarmDrawn = true;
            WarmDraws++;
        }

        internal void EnsureOutline()
        {
            if (_compositeTried) return;
            _compositeTried = true;
            var shader = Resources.Load<Shader>("PartyPickerComposite");
            if (shader != null && shader.isSupported)
            {
                _composite = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _compositeIsTransparent = true;
            }
            else
            {
                var fallback = Resources.Load<Shader>("PortraitOutline");
                if (fallback != null && fallback.isSupported)
                {
                    _composite = new Material(fallback) { hideFlags = HideFlags.HideAndDontSave };
                    _compositeIsTransparent = false;
                }
            }
            _props ??= new MaterialPropertyBlock();
        }

        internal void SetBackdrop(Color backdrop, bool classic = false)
        {
            if (_backdrop == backdrop && _classicLook == classic) return;
            _backdrop = backdrop;
            _classicLook = classic;
            _atlasNeedsClear = true;
            for (int i = 0; i < _cellCount; i++)
            {
                if (_cells[i] != null)
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    _cellDrawn[i] = false;
                }
            }
        }

        /// <summary>Members readied while shut by <see cref="WarmOneStep"/> (each once), for the checks.</summary>
        internal long WarmPoses;
        /// <summary>Single-member warm draws completed on the Triangle option list before first open, for the checks.</summary>
        internal long WarmDraws;

        /// <summary>Shows the members of <paramref name="rows"/> in the game's order (a cell each).</summary>
        internal void Show(IReadOnlyList<PickerRow> rows, ClassicLibrary? library, Color backdrop, bool animateOnlyMarked = false)
        {
            if (_disposed || Suppress) { Hide(); return; }
            if (_backdrop != backdrop) { _backdrop = backdrop; _atlasNeedsClear = true; }
            _animateOnlyMarked = animateOnlyMarked;
            int n = Math.Min(rows.Count, MaxCells);
            bool changed = !_open || n != _cellCount;
            _use++;
            bool allAlreadyInAtlas = _atlas != null && !_atlasNeedsClear && _atlasBackdrop == _backdrop && n > 0;
            for (int i = 0; i < MaxCells; i++)
            {
                string gameModel = i < n ? rows[i].Model : "";
                string resolved = gameModel.Length > 0
                    ? Looks.ModelDetail.ModelDetailSettings.ResolveMenuModel(gameModel)
                    : "";
                Member? want = resolved.Length > 0 ? Keep(gameModel, resolved) : null;
                bool gearChanged = false;
                if (want != null)
                {
                    want.LastUsed = _use;
                    string wep = rows[i].WeaponModel ?? "";
                    string arm = rows[i].ArmourModel ?? "";
                    gearChanged = AssignGear(want, wep, arm);
                }
                bool cellChanged = !ReferenceEquals(_cells[i], want) || gearChanged;
                if (cellChanged) { _cells[i] = want; changed = true; }
                if (i >= n)
                {
                    _marks[i] = Mark.None;
                    _greyed[i] = false;
                    _focus[i] = 0f;
                    _cellCanvasDirty[i] = false;
                    _cellAtlasDirty[i] = false;
                    _cellDrawn[i] = false;
                    _cellPoseQuant[i] = long.MinValue;
                    ResetCellExtent(i);
                    continue;
                }
                bool grey = rows[i].Greyed;
                bool greyChanged = _greyed[i] != grey;
                _greyed[i] = grey;
                if (!_open || cellChanged) _focus[i] = TargetFocus(_marks[i], grey);
                // members do not breathe in step
                _phase[i] = rows.Count > i ? rows[i].Character * 0.37f : 0f;
                bool matchesAtlas = !gearChanged && !greyChanged && _atlas != null && !_atlasNeedsClear && _atlasBackdrop == _backdrop
                    && want != null && want.Framed && ReferenceEquals(_atlasCellMember[i], want)
                    && _atlasCellMark[i] == _marks[i] && _atlasCellGreyed[i] == grey
                    && CellExtentCurrent(i, want, n, _animateOnlyMarked)
                    && !StageDetailSync.NeedsSync(want.Instance)
                    && !StageDetailSync.NeedsSync(want.Weapon?.Instance)
                    && !StageDetailSync.NeedsSync(want.Armour?.Instance);
                if (matchesAtlas)
                {
                    _cellDrawn[i] = true;
                    _cellCanvasDirty[i] = false;
                    _cellAtlasDirty[i] = false;
                }
                else
                {
                    allAlreadyInAtlas = false;
                    if (cellChanged || greyChanged || !_open || !_cellDrawn[i])
                    {
                        _cellDrawn[i] = false;
                        _cellCanvasDirty[i] = want != null;
                        _cellAtlasDirty[i] = want != null;
                        _cellPoseQuant[i] = long.MinValue;
                    }
                }
            }
            _cellCount = n;
            if (PlaceParty()) allAlreadyInAtlas = false; // review B511: the party's one frame over the cells just set
            if (!_open)
            {
                _open = true;
                _clock.Detach();
                _drawnFrame = allAlreadyInAtlas ? Time.frameCount : -1;
                if (allAlreadyInAtlas) Version++;
            }
            if (changed)
            {
                SyncActiveInstances();
                Trim();
            }
            if (library != null && !_allLoaded) Advance(library);
        }

        private static float TargetFocus(Mark mark, bool greyed)
        {
            if (mark == Mark.Cursor) return 1f;
            if (mark == Mark.Hover && !greyed) return 0.42f;
            return 0f;
        }

        internal void SetMark(int cell, Mark mark)
        {
            if ((uint)cell >= MaxCells || _marks[cell] == mark) return;
            _marks[cell] = mark;
            if (_animateOnlyMarked || !_cellDrawn[cell])
                _focus[cell] = TargetFocus(mark, _greyed[cell]);
            var m = _cells[cell];
            if (m == null) return;
            bool matchesAtlas = _atlas != null && !_atlasNeedsClear && _atlasBackdrop == _backdrop
                && ReferenceEquals(_atlasCellMember[cell], m) && _atlasCellMark[cell] == mark
                && _atlasCellGreyed[cell] == _greyed[cell]
                && Mathf.Abs(_focus[cell] - TargetFocus(mark, _greyed[cell])) < 0.002f;
            if (matchesAtlas)
            {
                _cellDrawn[cell] = true;
                _cellCanvasDirty[cell] = false;
                _cellAtlasDirty[cell] = false;
            }
            else
            {
                _cellCanvasDirty[cell] = true;
                _cellAtlasDirty[cell] = true;
            }
        }

        /// <summary>
        /// Lane B247, for the checks (<c>--picker-closeup=MODEL</c>): that member's cell is drawn close on the hips, where
        /// a garment and the legs it hangs over are seen, instead of the whole body. Null: as the player sees it.
        /// </summary>
        internal string? CloseUpForTest;

        /// <summary>
        /// Review B511, for the checks (<c>--picker-yaw=DEG</c>): every cell's camera turned this many degrees more about its
        /// figure (180: seen from behind, where a dress's train hangs). 0: as the player sees it.
        /// </summary>
        internal static float CellExtraYawForTest;

        /// <summary>Lane B247: for the checks, every staged member whose model is up (the model's name and its instance).</summary>
        internal void Staged(Action<string, ClassicLibrary.Instance> visit)
        {
            for (int i = 0; i < _cellCount; i++)
                if (_cells[i] is { Instance: { } instance }) visit(_cells[i]!.Model, instance);
        }

        internal Mark MarkOf(int cell) => (uint)cell < MaxCells ? _marks[cell] : Mark.None;

        /// <summary>
        /// Each frame while open: poses ONLY dirty members (each frame the clock moves, active-only on the strip, frozen
        /// while paused), smoothly interpolates E33 focus dolly/lighting, positions attached gear on posed bones, and
        /// skips rendering completely when no cell changed. Does nothing while shut.
        /// </summary>
        internal void Tick(GameStateView? view, ClassicLibrary? library, bool paused = false)
        {
            if (!_open || _disposed || Suppress) { _renderRequested = false; return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try { TickCore(view, library, paused); }
            finally { TickTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began; }
        }

        /// <summary>Main-thread time in Tick (posing, framing, fallback draws; Stopwatch ticks), for the checks.</summary>
        internal static long TickTicks;

        private void TickCore(GameStateView? view, ClassicLibrary? library, bool paused)
        {
            if (library != null && !_allLoaded) Advance(library);
            bool effectivePaused = paused;
            double t = _clock.Seconds;
            if (view?.Current is { } cur)
            {
                effectivePaused = cur.World.Paused || cur.Menus.EscMenu || paused;
                t = _clock.Advance(view.Previous?.GameTime ?? cur.GameTime, cur.GameTime, !view.Cut && view.Previous != null,
                    view.Cut ? 1f : view.Alpha, effectivePaused);
            }
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);
            bool anyReady = false;
            bool anyDirty = false;
            bool needFullAtlas = _atlas == null || _atlasNeedsClear || _atlasBackdrop != _backdrop || _composite == null;
            for (int i = 0; i < _cellCount; i++)
            {
                var m = _cells[i];
                if (m == null || m.Instance == null || m.Bones == null || !m.ClipKnown) continue;
                if (SyncMemberDetail(m))
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    _cellDrawn[i] = false;
                }
                if (!m.Framed)
                {
                    PlayPose(m, 0f);
                    Frame(m);
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    _cellDrawn[i] = false;
                }
                if (m.Draws.Count == 0) continue;
                anyReady = true;

                bool isMarked = _marks[i] != Mark.None;
                float wantFocus = TargetFocus(_marks[i], _greyed[i]);
                if (_animateOnlyMarked || effectivePaused || !_cellDrawn[i])
                {
                    if (Mathf.Abs(_focus[i] - wantFocus) > 1e-4f)
                    {
                        _focus[i] = wantFocus;
                        _cellCanvasDirty[i] = true;
                        _cellAtlasDirty[i] = true;
                    }
                }
                else if (Mathf.Abs(_focus[i] - wantFocus) > 0.002f)
                {
                    float next = Mathf.Lerp(_focus[i], wantFocus, 1f - Mathf.Exp(-FocusSpeed * dt));
                    if (Mathf.Abs(next - wantFocus) < 0.003f) next = wantFocus;
                    _focus[i] = next;
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                }

                double sampleT = t + _phase[i];
                long quant = PickerCadence.PoseKey(sampleT);
                bool poseNow = PickerCadence.ShouldPose(_cellDrawn[i], _animateOnlyMarked, isMarked, effectivePaused,
                    _cellPoseQuant[i], quant);
                float poseSeconds = m.Clip != null && m.Clip.Length > 1e-4f ? (float)(sampleT % m.Clip.Length) : 0f;
                if (poseNow)
                {
                    if (m.Clip != null)
                    {
                        PlayPose(m, poseSeconds, m.Clip.Length);
                        Poses++;
                    }
                    else
                    {
                        PoseGear(m);
                    }
                    _cellPoseQuant[i] = quant;
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                }
                else if (_cellCanvasDirty[i] || !CellExtentCurrent(i, m, _cellCount, _animateOnlyMarked))
                {
                    PoseGear(m);
                }
                if (EnsureCellExtent(i, m, _cellCount, _animateOnlyMarked, poseSeconds))
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                }

                bool cellDirty = needFullAtlas || _cellCanvasDirty[i] || _cellAtlasDirty[i] || !_cellDrawn[i];
                if (cellDirty)
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    SetSkinRecalc(m, true);
                    anyDirty = true;
                }
                else
                {
                    SetSkinRecalc(m, false);
                }
            }
            if (!anyReady || !anyDirty)
            {
                _renderRequested = false;
                return;
            }
            bool rpActive = _rpFrame >= Time.frameCount - 1;
            if (!rpActive && _requestedFrame > 0 && _requestedFrame < Time.frameCount && _drawnFrame < Time.frameCount)
            {
                EnsureTargets();
                if (BuildCommands())
                {
                    var prev = RenderTexture.active;
                    Graphics.ExecuteCommandBuffer(_commands!);
                    RenderTexture.active = prev;
                    MarkDrawn();
                    FallbackDraws++;
                }
                return;
            }
            _renderRequested = true;
            _requestedFrame = Time.frameCount;
        }

        /// <summary>
        /// Shut: stops posing and drawing. When <paramref name="releaseTargets"/> is true (Triangle menu closed, back in
        /// the field), also parks every model &amp; gear inactive and releases the render targets.
        /// </summary>
        internal void Hide(bool releaseTargets = true)
        {
            if (!_open && (!releaseTargets || (_canvas == null && _atlas == null))) return;
            _open = false;
            _renderRequested = false;
            _cellCount = 0;
            for (int i = 0; i < MaxCells; i++)
            {
                _cells[i] = null;
                _marks[i] = Mark.None;
                _greyed[i] = false;
                _focus[i] = 0f;
                _cellCanvasDirty[i] = false;
                _cellAtlasDirty[i] = false;
                _cellDrawn[i] = false;
                _cellPoseQuant[i] = long.MinValue;
                if (releaseTargets) ResetCellExtent(i);
            }
            foreach (var m in _kept.Values)
            {
                SetSkinRecalc(m, false);
                if (releaseTargets && m.Instance != null) m.Instance.Root.SetActive(false);
            }
            foreach (var g in _keptGear.Values)
            {
                SetGearSkinRecalc(g, false);
                if (releaseTargets && g.Instance != null) g.Instance.Root.SetActive(false);
            }
            if (releaseTargets)
            {
                _prefetchCount = 0;
                ReleaseTargets();
            }
        }

        private static void SetSkinRecalc(Member m, bool enable)
        {
            if (m.SkinRecalcActive != enable)
            {
                m.SkinRecalcActive = enable;
                for (int i = 0; i < m.Skins.Count; i++)
                {
                    var skin = m.Skins[i];
                    if (skin != null) skin.forceMatrixRecalculationPerRender = enable;
                }
            }
            if (m.Weapon != null) SetGearSkinRecalc(m.Weapon, enable);
            if (m.Armour != null) SetGearSkinRecalc(m.Armour, enable);
        }

        private static void SetGearSkinRecalc(GearPiece g, bool enable)
        {
            if (g.SkinRecalcActive == enable) return;
            g.SkinRecalcActive = enable;
            for (int i = 0; i < g.Skins.Count; i++)
            {
                var skin = g.Skins[i];
                if (skin != null) skin.forceMatrixRecalculationPerRender = enable;
            }
        }

        private bool InCells(Member m)
        {
            for (int i = 0; i < _cellCount; i++) if (ReferenceEquals(_cells[i], m)) return true;
            return false;
        }

        private bool GearInUse(GearPiece g)
        {
            for (int i = 0; i < _cellCount; i++)
            {
                var m = _cells[i];
                if (m != null && (ReferenceEquals(m.Weapon, g) || ReferenceEquals(m.Armour, g))) return true;
            }
            return false;
        }

        private void SyncActiveInstances()
        {
            foreach (var m in _kept.Values)
            {
                bool need = _open && InCells(m);
                if (m.Instance != null)
                {
                    if (m.Instance.Root.activeSelf != need) m.Instance.Root.SetActive(need);
                    if (!need) SetSkinRecalc(m, false);
                }
            }
            foreach (var g in _keptGear.Values)
            {
                bool need = _open && GearInUse(g);
                if (g.Instance != null)
                {
                    if (g.Instance.Root.activeSelf != need) g.Instance.Root.SetActive(need);
                    if (!need) SetGearSkinRecalc(g, false);
                }
            }
        }

        private static void SetGearActive(Member m, bool active)
        {
            if (m.Weapon?.Instance != null && m.Weapon.Instance.Root.activeSelf != active)
                m.Weapon.Instance.Root.SetActive(active);
            if (m.Armour?.Instance != null && m.Armour.Instance.Root.activeSelf != active)
                m.Armour.Instance.Root.SetActive(active);
        }

        private Member Keep(string gameModel, string visualModel)
        {
            string key = Looks.ModelDetail.ModelDetailSettings.PoolKey(gameModel, visualModel);
            if (!_kept.TryGetValue(key, out var m))
            {
                m = new Member { Key = key, GameModel = gameModel, Model = visualModel, LastUsed = _use };
                _kept.Add(key, m);
                _allLoaded = false;
            }
            return m;
        }

        private GearPiece? KeepGear(string holderKey, string gearModel)
        {
            if (string.IsNullOrEmpty(gearModel)) return null;
            string key = holderKey + ":" + gearModel;
            if (!_keptGear.TryGetValue(key, out var g))
            {
                g = new GearPiece { Key = key, Model = gearModel, LastUsed = _use };
                _keptGear.Add(key, g);
                _allLoaded = false;
            }
            g.LastUsed = _use;
            return g;
        }

        private bool AssignGear(Member m, string weaponModel, string armourModel)
        {
            bool allowRetargetWeapon = !m.RetargetTried || m.Retarget != null;
            weaponModel = ResolveWeaponModel(m.GameModel, m.Model, weaponModel, allowRetargetWeapon);
            bool changed = false;
            if (!string.Equals(m.WantWeapon, weaponModel, StringComparison.Ordinal))
            {
                m.WantWeapon = weaponModel;
                m.Weapon = KeepGear(m.Key, weaponModel);
                changed = true;
            }
            else if (m.Weapon != null)
            {
                m.Weapon.LastUsed = _use;
            }
            if (!string.Equals(m.WantArmour, armourModel, StringComparison.Ordinal))
            {
                m.WantArmour = armourModel;
                m.Armour = KeepGear(m.Key, armourModel);
                changed = true;
            }
            else if (m.Armour != null)
            {
                m.Armour.LastUsed = _use;
            }
            return changed;
        }

        /// <summary>Past <see cref="MaxKept"/> / <see cref="MaxKeptGear"/>, destroys the longest-unused models/gear.</summary>
        private void Trim()
        {
            while (_kept.Count > MaxKept)
            {
                Member? oldest = null;
                foreach (var m in _kept.Values)
                    if (!InCells(m) && (oldest == null || m.LastUsed < oldest.LastUsed)) oldest = m;
                if (oldest == null) break;
                Destroy(oldest);
                _kept.Remove(oldest.Key);
            }
            while (_keptGear.Count > MaxKeptGear)
            {
                GearPiece? oldest = null;
                foreach (var g in _keptGear.Values)
                    if (!GearInUse(g) && (oldest == null || g.LastUsed < oldest.LastUsed)) oldest = g;
                if (oldest == null) break;
                foreach (var m in _kept.Values)
                {
                    if (ReferenceEquals(m.Weapon, oldest)) { m.Weapon = null; m.WantWeapon = ""; }
                    if (ReferenceEquals(m.Armour, oldest)) { m.Armour = null; m.WantArmour = ""; }
                }
                DestroyGear(oldest);
                _keptGear.Remove(oldest.Key);
            }
        }

        private const int MaxCachedBases = 256;
        private static readonly object BasesSync = new();
        private static readonly Dictionary<string, ushort[]> ModelBasesCache = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, Task<ushort[]>> ModelBasesInFlight = new(StringComparer.Ordinal);
        private static int _basesGeneration;
        internal static Func<string, ushort[]>? ModelBasesReaderForTest;

        /// <summary>
        /// Lane B257: reads <see cref="FFXU.Interop.FfxGame.ClassicModelBases"/> off the main thread on
        /// <see cref="FrameWorkers"/> and caches the result per model name so staging gear never touches the archive
        /// or allocates on the main thread.
        /// </summary>
        internal static Task<ushort[]> LoadModelBasesAsync(string model)
        {
            if (string.IsNullOrEmpty(model)) return Task.FromResult(Array.Empty<ushort>());
            lock (BasesSync)
            {
                if (ModelBasesCache.TryGetValue(model, out var cached)) return Task.FromResult(cached);
                if (ModelBasesInFlight.TryGetValue(model, out var inflight)) return inflight;
                int gen = _basesGeneration;
                var reader = ModelBasesReaderForTest;
                var task = FrameWorkers.Run(() => ReadModelBases(model, reader, gen));
                ModelBasesInFlight[model] = task;
                return task;
            }
        }

        private static ushort[] ReadModelBases(string model, Func<string, ushort[]>? reader, int gen)
        {
            ushort[] bases;
            try { bases = (reader != null ? reader(model) : FFXU.Interop.FfxGame.ClassicModelBases(model)) ?? Array.Empty<ushort>(); }
            catch (Exception) { bases = Array.Empty<ushort>(); }
            lock (BasesSync)
            {
                // Review B257: only this generation's read is the in-flight one (a reset may have started a newer read of
                // the same model), and an empty result (archive closed, read failed, a model without the table) is not
                // cached: the next stage asks again rather than placing rigid parts without bases for the session.
                if (gen != _basesGeneration) return bases;
                ModelBasesInFlight.Remove(model);
                if (bases.Length > 0)
                {
                    if (ModelBasesCache.Count >= MaxCachedBases && !ModelBasesCache.ContainsKey(model))
                        ModelBasesCache.Clear();
                    ModelBasesCache[model] = bases;
                }
            }
            return bases;
        }

        internal static void ResetModelBasesCacheForTest()
        {
            lock (BasesSync)
            {
                _basesGeneration++;
                ModelBasesCache.Clear();
                ModelBasesInFlight.Clear();
            }
            ModelBasesReaderForTest = null;
        }

        private void Advance(ClassicLibrary library)
        {
            if (!library.Open) return;
            bool pending = false;
            foreach (var m in _kept.Values)
            {
                if (m.Failed) continue;
                if (m.Instance != null)
                {
                    if (!m.ClipKnown)
                    {
                        string idleModel = ResolveIdleModel(m.GameModel, m.Model, m.Retarget != null);
                        if (ReserveIdle.TryFor(idleModel, 0, out var clip)) { m.Clip = clip; m.ClipKnown = true; }
                        else pending = true;
                    }
                    continue;
                }
                pending = true;
                if (m.IsSwapped && m.GameLoad == null && library.Path("chr", m.GameModel, quiet: true) == null && !library.Failed("chr", m.GameModel))
                    m.GameLoad = library.Load("chr", m.GameModel, quiet: true);
                bool gameReady = !m.IsSwapped || library.Path("chr", m.GameModel, quiet: true) != null || library.Failed("chr", m.GameModel);
                if (m.Make != null)
                {
                    if (!m.Make.IsCompleted || !gameReady) continue;
                    var done = m.Make;
                    m.Make = null;
                    if (done.IsCompletedSuccessfully && done.Result is { } inst) Stage(m, inst, library);
                    else m.Failed = true;
                    continue;
                }
                if (library.Failed("chr", m.Model)) { m.Failed = true; continue; }
                m.Load ??= library.Load("chr", m.Model, quiet: true);
                if (m.Load == null || !m.Load.IsCompleted) continue;
                if (m.Load.IsCompletedSuccessfully && m.Load.Result is { } asset)
                {
                    EnsureStage();
                    bool drape = !Looks.ModelDetail.ModelDetailSettings.IsCanonicalSwapModel(m.Model);
                    m.Make = asset.Instantiate(_stage!.transform, _cancel.Token, drapeCloth: drape);
                }
                else m.Failed = true;
                if (!m.IsSwapped && !m.ClipKnown && ReserveIdle.TryFor(m.GameModel, 0, out var early)) { m.Clip = early; m.ClipKnown = true; }
            }
            foreach (var g in _keptGear.Values)
            {
                if (g.Failed || g.Instance != null) continue;
                pending = true;
                g.BasesLoad ??= LoadModelBasesAsync(g.Model);
                if (g.Make != null)
                {
                    if (!g.Make.IsCompleted || !g.BasesLoad.IsCompleted) continue;
                    var done = g.Make;
                    g.Make = null;
                    if (done.IsCompletedSuccessfully && done.Result is { } inst)
                    {
                        g.Bases = g.BasesLoad.IsCompletedSuccessfully ? g.BasesLoad.Result : Array.Empty<ushort>();
                        StageGear(g, inst);
                        MarkGearDirty(g);
                    }
                    else g.Failed = true;
                    continue;
                }
                if (library.Failed("chr", g.Model)) { g.Failed = true; continue; }
                g.Load ??= library.Load("chr", g.Model, quiet: true);
                if (g.Load == null || !g.Load.IsCompleted) continue;
                if (g.Load.IsCompletedSuccessfully && g.Load.Result is { } asset)
                {
                    EnsureStage();
                    g.Make = asset.Instantiate(_stage!.transform, _cancel.Token);
                }
                else g.Failed = true;
            }
            _allLoaded = !pending;
        }

        private void MarkGearDirty(GearPiece g)
        {
            for (int i = 0; i < _cellCount; i++)
            {
                var m = _cells[i];
                if (m == null) continue;
                if (ReferenceEquals(m.Weapon, g) || ReferenceEquals(m.Armour, g))
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                }
            }
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject(StageName) { layer = ShowcaseLayer, hideFlags = HideFlags.HideAndDontSave };
            _stage.transform.position = StageAt;
            HideFromWorld();
        }

        private void Stage(Member m, ClassicLibrary.Instance model, ClassicLibrary? library = null)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try { StageCore(m, model, library); }
            finally { StageTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began; }
        }

        private void StageCore(Member m, ClassicLibrary.Instance model, ClassicLibrary? library = null)
        {
            EnsureStage();
            m.Instance = model;
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ShowcaseLayer;
            root.SetParent(_stage!.transform, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.Euler(0f, 0f, 180f); // the exporter's FlipXY, as StateView3D
            root.localScale = Vector3.one;
            m.Bones = new StateView3D.BoneDriver(model);
            IndexAllBones(m, root);
            // lane B511: bones, retarget and chains by the one rule every menu shares (MenuFigure); review B511: on the
            // driver made above (the all-bones index was taken with it), not a second one
            var figure = MenuFigure.Build(m.GameModel, m.Model, model, library, m.AllBones, m.IsSwapped, m.Bones);
            m.Figure = figure;
            m.Bones = figure.Bones;
            m.Retarget = figure.Retarget;
            m.ShownMap = figure.ShownMap;
            m.Hang = figure.Hang;
            m.Chains = figure.Chains;
            m.Body = figure.Body;
            m.BodyPosed = figure.BodyPosed;
            if (m.IsSwapped && library != null)
            {
                m.RetargetTried = true;
                if (m.Retarget == null && Looks.ModelDetail.ModelDetailSettings.IsCanonicalSwapModel(m.Model))
                    AssignGear(m, "", m.WantArmour);
            }
            m.FitBones = FitBonesOf(m.Bones, m.AllBones, m.Hang, figure.ShownMap ?? ShownRigMap(m.Model, library));
            m.FollowOf = null;
            m.Follow.Clear();
            m.RetargetFollow.Clear();
            m.PartsDirty = true;
            m.MirrorCull.Sync(model, maybeBoneMirrored: m.Bones == null || m.Bones.HasMirroredBone);
            m.MirrorRevision = m.MirrorCull.LocalRevision;
            CollectDraws(model, m.Draws, m.Skins);
            m.SkinRecalcActive = false;
            ApplyParts(m, false);
            if (m.Draws.Count == 0) m.Failed = true;
            model.Root.SetActive(_open && InCells(m));
            HideFromWorld();
        }

        /// <summary>
        /// Lane B511: the figure's chains as one list without a chain twice (the cloth-only ones first). Menus merge through
        /// <see cref="MenuFigure"/>.
        /// </summary>
        internal static Transform[][] MergeChains(Transform[][] a, Transform[][] b)
        {
            if (a.Length == 0) return b;
            if (b.Length == 0) return a;
            var seen = new HashSet<Transform>();
            var list = new List<Transform[]>(a.Length + b.Length);
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].Length > 0 && seen.Add(a[i][0])) list.Add(a[i]);
            }
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i].Length > 0 && seen.Add(b[i][0])) list.Add(b[i]);
            }
            return list.ToArray();
        }

        private void StageGear(GearPiece g, ClassicLibrary.Instance model)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                EnsureStage();
                g.Instance = model;
                var root = model.Root.transform;
                foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ShowcaseLayer;
                root.SetParent(_stage!.transform, false);
                root.localPosition = Vector3.zero;
                root.localRotation = Quaternion.identity;
                root.localScale = Vector3.one;
                IndexNodes(root, g.Nodes);
                PlaceRigidParts(root, model.Parts, g.Bases ?? Array.Empty<ushort>(), g.Nodes);
                g.Hull = BuildGearHull(root, model);
                g.MirrorCull.Sync(model, maybeBoneMirrored: false);
                g.MirrorRevision = g.MirrorCull.LocalRevision;
                CollectDraws(model, g.Draws, g.Skins);
                g.SkinRecalcActive = false;
                if (g.Draws.Count == 0) g.Failed = true;
                model.Root.SetActive(_open && GearInUse(g));
                HideFromWorld();
            }
            finally { StageTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began; }
        }

        /// <summary>Lane B258: swaps in detail meshes (hair, garments, smooth hands) that finished after staging.</summary>
        private bool SyncMemberDetail(Member m)
        {
            bool changed = false;
            if (m.Instance != null)
            {
                StageDetailSync.Sync(m.Instance, out bool swapped);
                if (swapped)
                {
                    m.MirrorCull.Sync(m.Instance, maybeBoneMirrored: m.Bones == null || m.Bones.HasMirroredBone);
                    m.MirrorRevision = m.MirrorCull.LocalRevision;
                    CollectDraws(m.Instance, m.Draws, m.Skins);
                    m.SkinRecalcActive = false;
                    m.PartsDirty = true;
                    changed = true;
                }
            }
            if (m.Weapon?.Instance != null)
            {
                StageDetailSync.Sync(m.Weapon.Instance, out bool swapped);
                if (swapped)
                {
                    m.Weapon.MirrorCull.Sync(m.Weapon.Instance, maybeBoneMirrored: false);
                    m.Weapon.MirrorRevision = m.Weapon.MirrorCull.LocalRevision;
                    CollectDraws(m.Weapon.Instance, m.Weapon.Draws, m.Weapon.Skins);
                    m.Weapon.SkinRecalcActive = false;
                    changed = true;
                }
            }
            if (m.Armour?.Instance != null)
            {
                StageDetailSync.Sync(m.Armour.Instance, out bool swapped);
                if (swapped)
                {
                    m.Armour.MirrorCull.Sync(m.Armour.Instance, maybeBoneMirrored: false);
                    m.Armour.MirrorRevision = m.Armour.MirrorCull.LocalRevision;
                    CollectDraws(m.Armour.Instance, m.Armour.Draws, m.Armour.Skins);
                    m.Armour.SkinRecalcActive = false;
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>Tests (lane B258): stages a pre-instantiated member into cell 0 so Tick exercises detail sync.</summary>
        internal void StageMemberForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip = null)
        {
            var m = Keep(modelName, modelName);
            m.Clip = clip;
            StageCore(m, instance);
            m.ClipKnown = true;
            m.Framed = true;
            _cells[0] = m;
            _cellCount = 1;
            _open = true;
            _cellCanvasDirty[0] = false;
            _cellAtlasDirty[0] = false;
            _cellDrawn[0] = true;
        }

        /// <summary>
        /// Lane B480, for the self-test census: each drawn cell's model, its fit height (feet to head, what it is sized
        /// by), the height every bone spans (what it was sized by before) and how far below the soles the lowest bone
        /// hangs, all in the current pose, as fractions of the fit height where relative.
        /// </summary>
        internal string FitReport()
        {
            var sb = new System.Text.StringBuilder();
            for (int c = 0; c < _cellCount; c++)
            {
                var m = _cells[c];
                if (m?.Bones == null) continue;
                float flo = float.MaxValue, fhi = float.MinValue, alo = float.MaxValue, ahi = float.MinValue;
                foreach (var t in m.FitBones) if (t != null) { flo = Mathf.Min(flo, t.position.y); fhi = Mathf.Max(fhi, t.position.y); }
                for (int i = 0; i < m.Bones.BoneCount; i++)
                {
                    var t = m.Bones.BoneTransform(i);
                    if (t != null) { alo = Mathf.Min(alo, t.position.y); ahi = Mathf.Max(ahi, t.position.y); }
                }
                if (!(fhi > flo)) continue;
                float fit = fhi - flo, all = ahi - alo;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(m.Model);
                if (m.IsSwapped) sb.Append('(').Append(m.GameModel).Append(')');
                sb.Append(System.FormattableString.Invariant(
                    $" fit {fit:F2} all {all:F2} scale x{all / fit:F2} below-soles {(flo - alo) / fit:F2}"));
                sb.Append(System.FormattableString.Invariant($" fitBones {m.FitBones.Length}/{m.Bones.BoneCount}"));
            }
            return sb.ToString();
        }

        /// <summary>Lane B511, for the checks: the hidden models applied to cell <paramref name="cell"/>'s figure.</summary>
        internal ulong HiddenAppliedOf(int cell) => (uint)cell < MaxCells && _cells[cell] != null ? _cells[cell]!.HiddenApplied : 0UL;

        private static readonly MaterialPropertyBlock _censusBlock = new();

        /// <summary>
        /// Review B511, for the census: the model ids <paramref name="instance"/> has (<paramref name="present"/>) and those
        /// with a submesh cut away now (<paramref name="cut"/>), whichever rule cut it. No allocation.
        /// </summary>
        internal static void CutModelsOf(ClassicLibrary.Instance instance, out ulong present, out ulong cut)
        {
            present = 0UL;
            cut = 0UL;
            for (int p = 0; p < instance.Parts.Count; p++)
            {
                var part = instance.Parts[p];
                var r = part.Renderer;
                if (r == null || part.Mesh == null) continue;
                int sub = Mathf.Min(part.SubmeshModels.Length, part.Mesh.subMeshCount);
                for (int i = 0; i < sub; i++)
                {
                    int id = part.SubmeshModels[i];
                    if (id < 0 || id >= 64) continue;
                    ulong bit = 1UL << id;
                    present |= bit;
                    _censusBlock.Clear();
                    r.GetPropertyBlock(_censusBlock, i);
                    if (_censusBlock.HasFloat(ThresholdId) && _censusBlock.GetFloat(ThresholdId) >= HiddenParts.CutAll) cut |= bit;
                }
            }
        }

        /// <summary>
        /// Review B511, the census behind <c>--picker-models</c>: every staged figure against the field's character of the
        /// same game model (<see cref="MenuFigure.PartsAgree"/>); a member whose character is not in the room (<paramref
        /// name="world"/> null, or none staged) is held to the game's rule for a menu character and counted in <paramref
        /// name="onMenuRule"/>. <paramref name="figures"/>: the figures checked; <paramref name="agree"/>: those that cut
        /// what they should. Returns what differs, or empty. Allocates.
        /// </summary>
        internal string PartsCensus(StateView3D? world, out int figures, out int agree, out int onMenuRule)
        {
            figures = agree = onMenuRule = 0;
            var sb = new System.Text.StringBuilder();
            for (int c = 0; c < _cellCount; c++)
            {
                var m = _cells[c];
                if (m?.Instance == null) continue;
                figures++;
                ulong? game = null;
                ulong fieldHidden = 0UL;
                string fieldModel = "";
                ClassicLibrary.Instance? field = null;
                if (world != null && world.TryHiddenParts(m.GameModel, out fieldHidden, out fieldModel, out field)) game = fieldHidden;
                else onMenuRule++;
                bool same = game.HasValue && field != null
                    && string.Equals(fieldModel, m.Model, StringComparison.OrdinalIgnoreCase);
                ulong fieldCut = 0UL, present = 0UL;
                if (same) CutModelsOf(field!, out present, out fieldCut);
                CutModelsOf(m.Instance, out _, out ulong figureCut);
                bool? pose = MenuFigure.PoseOf(m.Clip);
                if (MenuFigure.PartsAgree(game, m.GameModel, m.Model, m.ClawOn, m.HiddenApplied, figureCut, same, fieldCut, present, pose))
                {
                    agree++;
                    continue;
                }
                sb.Append(' ').Append(m.GameModel);
                if (!string.Equals(m.GameModel, m.Model, StringComparison.OrdinalIgnoreCase)) sb.Append('>').Append(m.Model);
                sb.Append(" figure ").Append(HiddenParts.Describe(m.HiddenApplied)).Append(" cut ").Append(HiddenParts.Describe(figureCut));
                if (game.HasValue) sb.Append(" field ").Append(HiddenParts.Describe(game.Value)).Append(" cut ").Append(HiddenParts.Describe(fieldCut));
                else sb.Append(" menu rule ").Append(HiddenParts.Describe(MenuFigure.PartsMask(null, m.GameModel, m.Model, m.ClawOn, pose)));
                sb.Append(pose == null ? " rest pose" : pose.Value ? " battle pose" : " field pose");
            }
            return sb.ToString();
        }

        /// <summary>Review B511: no staged figure's height (feet to head) may be more than this multiple of the median figure's.</summary>
        internal const float MaxFitOverMedian = 1.3f;

        /// <summary>
        /// Review B511: whether a figure <paramref name="fit"/> tall (feet to head) keeps to the stage's one sizing rule beside
        /// figures of a median height of <paramref name="median"/>.
        /// </summary>
        internal static bool FitWithin(float fit, float median) => fit <= MaxFitOverMedian * median;

        /// <summary>
        /// Review B511, for the checks: where a framed member's fit box lands in its cell under a cell camera. The box's four
        /// corners (feet and head, at the least and the greatest extent across the view) are projected, and the least and the
        /// greatest fraction of the cell's height (V, from its floor) and of its width (U, from its left) are returned. A corner
        /// behind the camera gives infinite extents. Allocates nothing.
        /// </summary>
        internal static void FitBoxExtent(in Matrix4x4 view, in Matrix4x4 projection, Vector3 centre, Vector3 across, float lo, float hi,
            float left, float right, out float v0, out float v1, out float u0, out float u1)
        {
            float c = Vector3.Dot(centre, across);
            v0 = u0 = float.MaxValue;
            v1 = u1 = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                var p = centre + across * ((i & 1) == 0 ? left - c : right - c);
                p.y = (i & 2) == 0 ? lo : hi;
                var clip = projection * view * new Vector4(p.x, p.y, p.z, 1f);
                if (clip.w <= 1e-6f)
                {
                    v0 = u0 = float.NegativeInfinity;
                    v1 = u1 = float.PositiveInfinity;
                    continue;
                }
                float v = (clip.y / clip.w + 1f) * 0.5f, u = (clip.x / clip.w + 1f) * 0.5f;
                v0 = Mathf.Min(v0, v); v1 = Mathf.Max(v1, v);
                u0 = Mathf.Min(u0, u); u1 = Mathf.Max(u1, u);
            }
        }

        /// <summary>Review B511: whether extents from <see cref="FitBoxExtent"/> lie whole inside their cell.</summary>
        internal static bool InsideCell(float v0, float v1, float u0, float u1) => v0 >= 0f && v1 <= 1f && u0 >= 0f && u1 <= 1f;

        private static string TwoDecimals(float v) => System.FormattableString.Invariant($"{v:F2}");

        private bool CloseUp(Member m) =>
            CloseUpForTest != null && string.Equals(CloseUpForTest, m.Model, StringComparison.OrdinalIgnoreCase);

        private static string NameOf(Member m) => m.IsSwapped ? $"{m.Model}({m.GameModel})" : m.Model;

        /// <summary>The camera a member's cell is drawn with.</summary>
        private struct CellCamera
        {
            public Matrix4x4 View;
            public Matrix4x4 Projection;
            public Vector3 Eye;
            public float Near;
            public float Far;
        }

        /// <summary>
        /// The stage's one framing rule (review B511): every member is sized by its own fit (<see cref="Frame"/>), feet to head,
        /// whatever model it shows. The camera stands <c>HalfHeight * dolly * gearScale</c> from the figure; <paramref name="focus"/>
        /// is 1 for the member under the cursor. A member named by <see cref="CloseUpForTest"/> is drawn close on the hips instead
        /// (a check's framing: 2.4x, its head out of the cell), which the frame census leaves out.
        /// </summary>
        private CellCamera CameraOf(int cell, Member m, float focus, int count, out Vector3 viewDir)
        {
            bool close = CloseUp(m);
            viewDir = CellViewDir(cell, count, focus, m.GameModel, m.Model);
            float dolly = _animateOnlyMarked ? 1f : Mathf.Lerp(1.04f, 0.92f, focus);
            // lane B247, for the checks: one member's cell drawn close on the hips (a garment and the legs it hangs over)
            if (close) dolly *= 0.42f;
            float gearScale = close ? 1f : (_cellGearScale[cell] > 0f ? _cellGearScale[cell] : 1f);
            float distance = m.HalfHeight * dolly * gearScale / Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad);
            // Slight upward focus shift on hero dolly so head room stays generous while stepping forward;
            // if a last-resort gearScale pull-back applies, keep the feet anchored on the cell floor.
            float floorAnchor = gearScale > 1f ? m.HalfHeight * dolly * (gearScale - 1f) : 0f;
            var centre = m.Centre + new Vector3(0f, m.HalfHeight * (close ? -0.5f : 0.02f * focus) + floorAnchor, 0f);
            var eye = centre + viewDir * distance;
            var view = Matrix4x4.TRS(eye, Quaternion.LookRotation(centre - eye, Vector3.up), Vector3.one).inverse;
            view.SetRow(2, -view.GetRow(2)); // camera looks along -z
            float near = distance * 0.25f;
            float far = distance * 3.0f;
            float camShift = close ? 0f : _cellCamShift[cell];
            return new CellCamera
            {
                View = view,
                Projection = PickerFraming.OffAxisPerspective(Fov, StageAspect, camShift, near, far),
                Eye = eye,
                Near = near,
                Far = far,
            };
        }

        /// <summary>
        /// Review B511, for the checks (<c>--picker-models</c>): the stage's one sizing rule over every staged figure. A figure's
        /// height is its fit (feet to head, <see cref="Frame"/>), whatever it wears. <paramref name="figures"/> figures are framed;
        /// <paramref name="sized"/> of them are at most <see cref="MaxFitOverMedian"/> times the median height; <paramref name="whole"/>
        /// of them have their feet and head inside their cell, drawn as the player sees a member under the cursor and not (a member
        /// drawn by <see cref="CloseUpForTest"/> is left out: a check's framing, not the rule); <paramref name="shared"/> of them
        /// are on the party's one camera distance (<see cref="PlaceParty"/>). Returns each figure's numbers;
        /// <paramref name="differ"/> says what is wrong, or is empty. Allocates.
        /// </summary>
        internal void FitBoxOf(int cell, float focus, out float v0, out float v1, out float u0, out float u1)
        {
            var m = _cells[cell]!;
            var camera = CameraOf(cell, m, focus, _cellCount, out _);
            FitBoxExtent(camera.View, camera.Projection, m.Centre, FrameAcross(m.GameModel), m.FitLo, m.FitHi, m.FitLeft, m.FitRight,
                out v0, out v1, out u0, out u1);
        }

        internal string FrameCensus(out int figures, out int sized, out int whole, out int shared, out string differ)
        {
            figures = sized = whole = shared = 0;
            differ = "";
            var heights = new List<float>();
            var cells = new List<int>();
            var members = new List<Member>();
            for (int c = 0; c < _cellCount; c++)
            {
                var m = _cells[c];
                if (m == null || !m.Framed || float.IsNaN(m.FitHi) || CloseUp(m)) continue;
                heights.Add(m.FitHi - m.FitLo);
                cells.Add(c);
                members.Add(m);
            }
            figures = members.Count;
            if (figures == 0) return "";
            FFXU.Runtime.Effects.FloatSort.Sort(heights); // lane B315's rule: no Mono sort of floats in the runtime
            float median = (figures & 1) == 1 ? heights[figures / 2] : 0.5f * (heights[figures / 2 - 1] + heights[figures / 2]);
            float frame = 0f;
            foreach (var m in members) frame = Mathf.Max(frame, m.HalfHeight);
            var report = new System.Text.StringBuilder();
            var wrong = new System.Text.StringBuilder();
            for (int k = 0; k < members.Count; k++)
            {
                var m = members[k];
                float fit = m.FitHi - m.FitLo;
                bool sizedOk = FitWithin(fit, median);
                if (sizedOk) sized++;
                bool wholeOk = true;
                var place = new System.Text.StringBuilder();
                for (int f = 0; f <= 1; f++)
                {
                    FitBoxOf(cells[k], f, out float v0, out float v1, out float u0, out float u1);
                    wholeOk &= InsideCell(v0, v1, u0, u1);
                    place.Append(f == 0 ? " cell v" : " focused v").Append(TwoDecimals(v0)).Append('-').Append(TwoDecimals(v1))
                        .Append(" u").Append(TwoDecimals(u0)).Append('-').Append(TwoDecimals(u1));
                }
                if (wholeOk) whole++;
                bool sharedOk = Mathf.Abs(m.HalfHeight - frame) <= 1e-4f * Mathf.Max(1f, frame);
                if (sharedOk) shared++;
                if (report.Length > 0) report.Append("; ");
                report.Append(NameOf(m)).Append(" fit ").Append(TwoDecimals(fit)).Append(" x").Append(TwoDecimals(fit / median))
                    .Append(" of the median").Append(place);
                if (sizedOk && wholeOk && sharedOk) continue;
                if (wrong.Length > 0) wrong.Append("; ");
                var why = new System.Text.StringBuilder();
                if (!sharedOk) why.Append("is not on the party's one camera distance");
                if (!sizedOk) why.Append(why.Length > 0 ? ", is x" : "is x").Append(TwoDecimals(fit / median)).Append(" the median height ").Append(TwoDecimals(median));
                if (!wholeOk) why.Append(why.Length > 0 ? ", has" : "has").Append(" its feet or head outside its cell");
                wrong.Append(NameOf(m)).Append(' ').Append(why);
            }
            differ = wrong.ToString();
            return report.ToString();
        }

        /// <summary>
        /// Tests (review B511): stages pre-instantiated members into cells 0..N-1 as an open does (what
        /// <see cref="StageMemberForTest"/> does for cell 0), for the checks over a whole party. Frame them with <see cref="FrameForTest"/>.
        /// </summary>
        internal void StageMembersForTest((string Model, ClassicLibrary.Instance Instance)[] members)
        {
            for (int c = 0; c < members.Length; c++)
            {
                var m = Keep(members[c].Model, members[c].Model);
                StageCore(m, members[c].Instance);
                m.ClipKnown = true;
                m.Framed = true;
                _cells[c] = m;
                _cellCanvasDirty[c] = false;
                _cellAtlasDirty[c] = false;
                _cellDrawn[c] = true;
            }
            _cellCount = members.Length;
            _open = true;
        }

        private static readonly MaterialPropertyBlock _reportBlock = new();
        private static readonly List<int> _reportTris = new();
        private static readonly Dictionary<int, float> _reportWeights = new();

        /// <summary>
        /// Lane B511, for the checks: each staged figure's model (its game model in brackets when swapped), its submeshes
        /// by model id (<see cref="PartsOf"/>), and for a figure with a rig map each map chain's links: how far they point
        /// from hanging straight down as authored and as posed now; else how many chains are hung. Allocates.
        /// </summary>
        internal string ModelsReport()
        {
            var sb = new System.Text.StringBuilder();
            for (int c = 0; c < _cellCount; c++)
            {
                var m = _cells[c];
                if (m?.Instance == null || m.Bones == null) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(c).Append(' ').Append(m.Model);
                if (m.IsSwapped) sb.Append('(').Append(m.GameModel).Append(')');
                sb.Append(" parts [").Append(PartsOf(m.Instance)).Append("] chains");
                string angles = m.ShownMap != null ? ChainAngles(m.ShownMap, m.AllBones, m.Bones) : "";
                sb.Append(angles);
                if (angles.Length == 0) sb.Append(' ').Append(m.Hang.Length).Append(" hung");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Lane B511, for the census: <paramref name="shownMap"/>'s chains as posed on <paramref name="bones"/>: each
        /// chain's link count and its mean angle off straight down, as authored (the rest pose) and as posed now. Empty
        /// when no chain has two nodes among <paramref name="allBones"/>.
        /// </summary>
        internal static string ChainAngles(Animation.RigMap shownMap, IReadOnlyDictionary<int, Transform> allBones,
            StateView3D.BoneDriver bones)
        {
            var sb = new System.Text.StringBuilder();
            var list = new List<Transform>();
            var boneList = new List<int>();
            Dictionary<int, int>? elemToBone = null;
            foreach (var chain in shownMap.Chains)
            {
                list.Clear();
                foreach (int e in chain.Elements)
                    if (allBones.TryGetValue(e, out var t) && t != null) list.Add(t);
                if (list.Count < 2) continue;
                boneList.Clear();
                for (int i = 0; i < bones.BoneCount && boneList.Count < list.Count; i++)
                    if (ReferenceEquals(bones.BoneTransform(i), list[boneList.Count])) boneList.Add(i);
                float authored = -1f;
                if (boneList.Count == list.Count)
                {
                    if (elemToBone == null)
                    {
                        elemToBone = new Dictionary<int, int>(bones.BoneCount);
                        for (int i = 0; i < bones.BoneCount; i++)
                        {
                            int e = bones.Descs[i].Element;
                            if (e >= 0 && !elemToBone.ContainsKey(e)) elemToBone[e] = i;
                        }
                    }
                    authored = Animation.ClothChainDriver.MeanRestAngleFromDown(chain, elemToBone, boneList);
                }
                float sum = 0f;
                for (int k = 1; k < list.Count; k++) sum += Vector3.Angle(list[k].position - list[k - 1].position, Vector3.down);
                sb.Append(' ').Append(chain.Name).Append(' ').Append(list.Count).Append(" links authored ")
                    .Append(System.FormattableString.Invariant($"{authored:F0}°")).Append(" now ")
                    .Append(System.FormattableString.Invariant($"{sum / (list.Count - 1):F0}°"));
            }
            return sb.ToString();
        }

        /// <summary>An instance's <c>SkeletonNode_N</c> transforms by element (a primary node of an element wins).</summary>
        internal static void IndexBones(Dictionary<int, Transform> into, Transform root)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (!StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int elem, out bool isPrimary)) continue;
                if (!into.TryGetValue(elem, out var existing)) into.Add(elem, t);
                else if (isPrimary && (!StateView3D.BoneDriver.TryParseSkeletonElement(existing.name, out _, out bool existingPrimary) || !existingPrimary))
                    into[elem] = t;
            }
        }

        /// <summary>
        /// Lane B511, for the checks: a model's submeshes by model id (<c>id:triangles</c>, <c>/cut</c> while alpha-clipped
        /// away, whichever rule cut it) and, for skinned parts, the three bones (by element, heaviest first) each submesh's
        /// skin follows. Allocates.
        /// </summary>
        internal static string PartsOf(ClassicLibrary.Instance instance)
        {
            var sb = new System.Text.StringBuilder();
            for (int p = 0; p < instance.Parts.Count; p++)
            {
                var part = instance.Parts[p];
                var r = part.Renderer;
                if (r == null || part.Mesh == null) continue;
                int sub = Mathf.Min(part.SubmeshModels.Length, part.Mesh.subMeshCount);
                for (int i = 0; i < sub; i++)
                {
                    int id = part.SubmeshModels[i];
                    if (id < 0) continue;
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(id).Append(':').Append(part.Mesh.GetSubMesh(i).indexCount / 3);
                    _reportBlock.Clear();
                    r.GetPropertyBlock(_reportBlock, i);
                    if (_reportBlock.HasFloat(ThresholdId) && _reportBlock.GetFloat(ThresholdId) >= HiddenParts.CutAll) sb.Append("/cut");
                    sb.Append('@').Append(SkinBonesOf(part, i));
                }
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        private static string SkinBonesOf(ClassicLibrary.Part part, int submesh)
        {
            if (part.Renderer is not SkinnedMeshRenderer skin || !part.Mesh.isReadable || skin.bones == null) return "";
            var weights = part.Mesh.boneWeights;
            if (weights.Length == 0) return "";
            _reportTris.Clear();
            _reportWeights.Clear();
            part.Mesh.GetTriangles(_reportTris, submesh);
            foreach (int v in _reportTris)
            {
                if (v < 0 || v >= weights.Length) continue;
                var w = weights[v];
                Add(w.boneIndex0, w.weight0);
                Add(w.boneIndex1, w.weight1);
                Add(w.boneIndex2, w.weight2);
                Add(w.boneIndex3, w.weight3);
            }
            int[] top = { -1, -1, -1 };
            var best = new float[3];
            foreach (var kv in _reportWeights)
                for (int k = 0; k < 3; k++)
                    if (kv.Value > best[k])
                    {
                        for (int j = 2; j > k; j--) { best[j] = best[j - 1]; top[j] = top[j - 1]; }
                        best[k] = kv.Value;
                        top[k] = kv.Key;
                        break;
                    }
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < 3; k++)
            {
                if (best[k] <= 0f || top[k] < 0 || top[k] >= skin.bones.Length || skin.bones[top[k]] == null) break;
                if (k > 0) sb.Append('+');
                sb.Append(StateView3D.BoneDriver.TryParseSkeletonElement(skin.bones[top[k]].name, out int elem, out _) ? elem : -1);
            }
            return sb.ToString();

            void Add(int bi, float weight)
            {
                if (weight <= 0f || bi < 0 || bi >= skin.bones.Length || skin.bones[bi] == null) return;
                _reportWeights.TryGetValue(bi, out float sum);
                _reportWeights[bi] = sum + weight;
            }
        }

        /// <summary>Tests (lane B480): frames cell <paramref name="cell"/>'s member from its current pose, as a first open does.</summary>
        internal (Vector3 Centre, float HalfHeight, float FloorV) FrameForTest(int cell)
        {
            var m = _cells[cell]!;
            Frame(m);
            return (m.Centre, m.HalfHeight, m.FloorV);
        }

        private void CollectDraws(ClassicLibrary.Instance model, List<DrawCall> draws, List<SkinnedMeshRenderer> skins)
        {
            draws.Clear();
            skins.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                if (part.Renderer is SkinnedMeshRenderer skin)
                {
                    skin.forceMatrixRecalculationPerRender = false;
                    skins.Add(skin);
                }
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    if (ClassicMaterials.TryGetCardCorePass(material, out int corePass))
                        draws.Add(new DrawCall { Renderer = part.Renderer, Material = material, Submesh = i, Pass = corePass, Queue = ClassicMaterials.CardCoreQueue });
                    draws.Add(new DrawCall { Renderer = part.Renderer, Material = material, Submesh = i, Pass = pass < 0 ? 0 : pass, Queue = material.renderQueue });
                }
            }
            _materials.Clear();
            for (int i = 1; i < draws.Count; i++)
            {
                var key = draws[i];
                int j = i - 1;
                while (j >= 0 && draws[j].Queue > key.Queue) { draws[j + 1] = draws[j]; j--; }
                draws[j + 1] = key;
            }
        }

        /// <summary>
        /// The weapon (point 0x0e) and armour (point 0x0f) attach elements and offsets of character model
        /// <paramref name="model"/>, from its <c>.chr</c> points (falling back to the verified table), cached per model.
        /// Lane B284: shared with the battle's reserve portraits.
        /// </summary>
        internal static MemberPoints PointsOf(string model)
        {
            if (PointsCache.TryGetValue(model, out var cached)) return cached;
            AttachSpec wep = new AttachSpec(-1, Vector3.zero);
            AttachSpec arm = new AttachSpec(-1, Vector3.zero);
            bool foundAny = false;
            if (GameHost.Instance?.Game is { } game)
            {
                var pts = game.ClassicCharacterPoints(model);
                for (int i = 0; i < pts.Length; i++)
                {
                    var p = pts[i];
                    if (p.element < 0) continue;
                    // glTFast mirrors X; PS2 attachment point kind 1 offsets scale by data_scale (100) into bone units.
                    Vector3 off = p.kind == 1 && p.offset != null && p.offset.Length >= 3
                        ? new Vector3(-p.offset[0] * PointOffsetScale, p.offset[1] * PointOffsetScale, p.offset[2] * PointOffsetScale)
                        : Vector3.zero;
                    if (p.id == PointWeapon) { wep = new AttachSpec(p.element, off); foundAny = true; }
                    else if (p.id == PointArmour) { arm = new AttachSpec(p.element, off); foundAny = true; }
                }
            }
            if (!foundAny && FallbackPoints.TryGetValue(model, out var fb))
            {
                wep = fb.Weapon;
                arm = fb.Armour;
            }
            if (Looks.ModelDetail.ModelDetailSettings.IsCanonicalSwapModel(model))
                wep = new AttachSpec(-1, Vector3.zero);
            var spec = new MemberPoints(wep, arm);
            // an empty answer (no game yet) is not kept, so a later ask reads the real points
            if (foundAny || GameHost.Instance?.Game != null) PointsCache[model] = spec;
            return spec;
        }

        /// <summary>
        /// Indexes every <c>SkeletonNode_N</c> transform under <paramref name="root"/> (including unskinned leaf
        /// weapon/armour sockets skipped by <see cref="StateView3D.BoneDriver"/>) and synthesizes Wakka's pruned
        /// <c>56 -> 57</c> weapon chain under his right palm (<c>SkeletonNode_50</c>) when absent from the glTF.
        /// </summary>
        private static void IndexAllBones(Member m, Transform root)
        {
            m.AllBones.Clear();
            m.ExtraBones.Clear();
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (!StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int elem, out bool isPrimary)) continue;
                if (!m.AllBones.TryGetValue(elem, out var existing))
                    m.AllBones.Add(elem, t);
                else if (isPrimary && (!StateView3D.BoneDriver.TryParseSkeletonElement(existing.name, out _, out bool existingPrimary) || !existingPrimary))
                    m.AllBones[elem] = t;
                if (m.Bones != null && !m.Bones.TryMappedElement(t, out _))
                    m.ExtraBones.Add((t, elem));
            }
            // Wakka (c005): Phyre prunes unskinned leaf bones 56 and 57 under right palm SkeletonNode_50; recreate them
            // so ReserveIdle's clip samples place his blitzball accurately in his right hand.
            if (string.Equals(m.Model, "c005", StringComparison.OrdinalIgnoreCase)
                && !m.AllBones.ContainsKey(57) && m.AllBones.TryGetValue(50, out var palm))
            {
                if (!m.AllBones.TryGetValue(56, out var b56))
                {
                    var go56 = new GameObject("SkeletonNode_56") { layer = ShowcaseLayer, hideFlags = HideFlags.HideAndDontSave };
                    b56 = go56.transform;
                    b56.SetParent(palm, false);
                    m.AllBones[56] = b56;
                    m.ExtraBones.Add((b56, 56));
                }
                var go57 = new GameObject("SkeletonNode_57") { layer = ShowcaseLayer, hideFlags = HideFlags.HideAndDontSave };
                var b57 = go57.transform;
                b57.SetParent(b56, false);
                m.AllBones[57] = b57;
                m.ExtraBones.Add((b57, 57));
            }
        }

        /// <summary>
        /// Poses <paramref name="m"/> at <paramref name="seconds"/> of its idle and places its gear. <paramref name="loopSeconds"/>
        /// (review B511): the loop's length when <paramref name="seconds"/> is taken modulo it, so the chains step across
        /// the seam where the clock wraps; 0 for a pose that is not on that clock (framing, an extent's samples), which cuts.
        /// </summary>
        private void PlayPose(Member m, float seconds, float loopSeconds = 0f)
        {
            if (m.Bones != null && m.Clip != null)
            {
                if (m.Retarget != null)
                {
                    m.Retarget.Evaluate(m.Clip, seconds, m.Bones);
                }
                else
                {
                    m.Bones.Play(m.Clip, seconds);
                    for (int i = 0; i < m.ExtraBones.Count; i++)
                    {
                        var (target, elem) = m.ExtraBones[i];
                        if (target == null || elem < 0 || elem >= m.Clip.Bones) continue;
                        m.Clip.Sample(elem, seconds, out var p, out var r, out _);
                        target.SetLocalPositionAndRotation(p, r);
                        // Unskinned weapon sockets often store (0,0,0) rest scale; keep unit scale so children never collapse.
                        target.localScale = Vector3.one;
                    }
                }
            }
            if (m.Bones != null && m.Instance != null) m.Figure?.AfterPose(seconds, loopSeconds);
            PoseGear(m);
            if (m.Instance != null)
            {
                m.MirrorCull.Sync(m.Instance, maybeBoneMirrored: m.Bones == null || m.Bones.HasMirroredBone);
                if (m.MirrorRevision != m.MirrorCull.LocalRevision)
                {
                    m.MirrorRevision = m.MirrorCull.LocalRevision;
                    CollectDraws(m.Instance, m.Draws, m.Skins);
                }
            }
            if (m.Weapon?.Instance != null)
            {
                m.Weapon.MirrorCull.Sync(m.Weapon.Instance, maybeBoneMirrored: false);
                if (m.Weapon.MirrorRevision != m.Weapon.MirrorCull.LocalRevision)
                {
                    m.Weapon.MirrorRevision = m.Weapon.MirrorCull.LocalRevision;
                    CollectDraws(m.Weapon.Instance, m.Weapon.Draws, m.Weapon.Skins);
                }
            }
            if (m.Armour?.Instance != null)
            {
                m.Armour.MirrorCull.Sync(m.Armour.Instance, maybeBoneMirrored: false);
                if (m.Armour.MirrorRevision != m.Armour.MirrorCull.LocalRevision)
                {
                    m.Armour.MirrorRevision = m.Armour.MirrorCull.LocalRevision;
                    CollectDraws(m.Armour.Instance, m.Armour.Draws, m.Armour.Skins);
                }
            }
        }

        /// <summary>
        /// Places <paramref name="m"/>'s equipped weapon (point 0x0e) and armour (point 0x0f) onto its posed skeleton
        /// bones without inheriting bone scale (some weapon bones have 0 rest scale), and hides Rikku's (c007) part 1
        /// forearm while her claw is equipped (matching FFX's <c>MsHideArm(6, 1)</c>).
        /// </summary>
        private void PoseGear(Member m)
        {
            if (m.Bones == null || m.Instance == null) return;
            if (m.Retarget != null)
            {
                var pts = PointsOf(m.GameModel);
                bool hasWeapon = PositionRetargetedGearPiece(m, m.Weapon, pts.Weapon);
                PositionRetargetedGearPiece(m, m.Armour, pts.Armour);
                if (hasWeapon) FollowRetargetedHolder(m, m.Weapon!, pts.Weapon.Element);
                ApplyParts(m, false);
                return;
            }
            var nativePts = PointsOf(m.Model);
            bool hasNativeWeapon = PositionGearPiece(m, m.Weapon, nativePts.Weapon);
            PositionGearPiece(m, m.Armour, nativePts.Armour);
            if (hasNativeWeapon) FollowHolder(m, m.Weapon!, nativePts.Weapon.Element);
            ApplyParts(m, hasNativeWeapon && string.Equals(m.Model, "c007", StringComparison.OrdinalIgnoreCase));
        }

        private static bool PositionRetargetedGearPiece(Member m, GearPiece? g, AttachSpec spec)
        {
            if (g == null || g.Instance == null || g.Draws.Count == 0 || spec.Element < 0 || m.Bones == null || m.Retarget == null)
                return false;
            if (!m.Retarget.TryElementFrame(spec.Element, m.Bones, out var pos, out var rot))
                return false;
            GearRoot(pos, rot, spec.LocalOffset, out var at, out var turn);
            var t = g.Instance.Root.transform;
            t.SetPositionAndRotation(at, turn);
            t.localScale = Vector3.one;
            return true;
        }

        private static void FollowRetargetedHolder(Member m, GearPiece g, int element)
        {
            if (m.Retarget == null || m.Bones == null) return;
            if (!ReferenceEquals(m.FollowOf, g))
            {
                m.FollowOf = g;
                m.Follow.Clear();
                m.Retarget.MatchFollowElements(g.Nodes, element, m.RetargetFollow);
            }
            if (m.RetargetFollow.Count > 0)
                m.Retarget.PoseFollowJoints(m.RetargetFollow, m.Bones);
        }

        /// <summary>Lane B252: every <c>SkeletonNode_N</c> under <paramref name="root"/> by element.</summary>
        internal static void IndexNodes(Transform root, Dictionary<int, Transform> into)
        {
            into.Clear();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int e, out bool isPrimary)) continue;
                if (!into.TryGetValue(e, out var existing))
                    into.Add(e, t);
                else if (isPrimary && (!StateView3D.BoneDriver.TryParseSkeletonElement(existing.name, out _, out bool existingPrimary) || !existingPrimary))
                    into[e] = t;
            }
        }

        /// <summary>
        /// Lane B252: puts each rigid part of a bound model where the game draws it: at its model's base element
        /// (<c>.chr</c> model entry, <see cref="FFXU.Interop.FfxGame.ClassicModelBases"/>), as
        /// <see cref="StateView3D.BoneDriver"/>'s <c>TickRigid</c> does in the world. A bound weapon plays no motion, so
        /// its elements stay at the file's rest, which is the glTF <c>SkeletonNode_N</c> frame under the model's root
        /// (checked against the game's matrices with <c>--pose-gear</c>). Without it every part was drawn at the root
        /// (Tidus's Brotherhood hung down his leg instead of level from his hand). Extra primitives under a placed part
        /// follow it, as in <c>BuildRigid</c>. Returns how many parts were placed.
        /// </summary>
        internal static int PlaceRigidParts(Transform root, IReadOnlyList<ClassicLibrary.Part> parts, ushort[] bases,
            IReadOnlyDictionary<int, Transform> nodes)
        {
            if (bases.Length == 0) return 0;
            var placed = new HashSet<Transform>();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Number == 0 && p.Renderer != null && p.Renderer is not SkinnedMeshRenderer) placed.Add(p.Renderer.transform);
            }
            int count = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Renderer == null || p.Renderer is SkinnedMeshRenderer) continue;
                var t = p.Renderer.transform;
                if (p.Number > 0)
                {
                    bool under = false;
                    for (var a = t.parent; a != null && a != root; a = a.parent)
                        if (placed.Contains(a)) { under = true; break; }
                    if (under) continue;
                }
                if (p.Meta.ModelId is not long id || id < 0 || id >= bases.Length) continue;
                if (!nodes.TryGetValue(bases[id], out var node) || node == null) continue;
                var local = (t.parent != null ? t.parent.worldToLocalMatrix : Matrix4x4.identity) * node.localToWorldMatrix;
                var pose = StateView3D.Pose.FromBoneMatrix(local);
                if (pose.Solid) { t.SetLocalPositionAndRotation(pose.Position, pose.Rotation); t.localScale = pose.Scale; }
                else { t.localPosition = pose.Position; t.localScale = Vector3.one * 1e-4f; }
                count++;
            }
            return count;
        }

        /// <summary>
        /// Lane B252: a skinned weapon whose joints repeat the holder's chain below the element it is bound to (Rikku's
        /// claws <c>w062</c>: joints 1-4 over her forearm and hand, elements 9-12 below 8, the same bone lengths) is that
        /// limb in the game: its joints take the holder's posed elements, and the holder's own forearm is hidden
        /// (<c>MsHideArm</c>). The match is made once per weapon (<see cref="MatchFollow"/>); other weapons keep their rest.
        /// </summary>
        private static void FollowHolder(Member m, GearPiece g, int element)
        {
            if (!ReferenceEquals(m.FollowOf, g))
            {
                m.FollowOf = g;
                m.Follow.Clear();
                foreach (var (gear, holder) in MatchFollow(g.Nodes, m.AllBones, element)) m.Follow.Add((gear, holder));
            }
            for (int i = 0; i < m.Follow.Count; i++)
            {
                var (gear, holder) = m.Follow[i];
                if (gear != null && holder != null) gear.SetPositionAndRotation(holder.position, holder.rotation);
            }
        }

        /// <summary>Two bones are the same length when they differ by less than this (model units).</summary>
        private const float FollowLengthTolerance = 0.05f;

        /// <summary>
        /// Lane B252: pairs a bound model's joints with the holder's elements below <paramref name="element"/> when the
        /// model's chain from joint 1 (single children down to a leaf or a fork) repeats the holder's: joint <c>k</c>'s
        /// parent is <c>k - 1</c> (joint 1's is the root 0), element <c>element + k</c>'s parent is
        /// <c>element + k - 1</c>, every bone has the same length, and at least one is not zero long. Empty otherwise.
        /// </summary>
        internal static List<(Transform Gear, Transform Holder)> MatchFollow(IReadOnlyDictionary<int, Transform> gear,
            IReadOnlyDictionary<int, Transform> holder, int element)
        {
            var pairs = new List<(Transform, Transform)>();
            if (element < 0 || !gear.TryGetValue(0, out var gearRoot) || !holder.TryGetValue(element, out var hand)) return pairs;
            bool anyLength = false;
            Transform gearParent = gearRoot, holderParent = hand;
            for (int k = 1; ; k++)
            {
                if (!gear.TryGetValue(k, out var gj) || gj == null || gj.parent != gearParent) break;
                if (!holder.TryGetValue(element + k, out var hj) || hj == null || hj.parent != holderParent) { pairs.Clear(); return pairs; }
                float gl = gj.localPosition.magnitude, hl = hj.localPosition.magnitude;
                if (Mathf.Abs(gl - hl) > FollowLengthTolerance) { pairs.Clear(); return pairs; }
                if (gl > FollowLengthTolerance) anyLength = true;
                pairs.Add((gj, hj));
                int kids = 0;
                for (int c = 0; c < gj.childCount; c++)
                    if (StateView3D.BoneDriver.TryParseSkeletonElement(gj.GetChild(c).name, out _)) kids++;
                if (kids != 1) break;
                gearParent = gj;
                holderParent = hj;
            }
            if (!anyLength) pairs.Clear();
            return pairs;
        }

        /// <summary>Lane B480: the shown model's rig map when one is beside its model or already read (null: none).</summary>
        private static Animation.RigMap? ShownRigMap(string model, ClassicLibrary? library)
        {
            if (model.Length == 0) return null;
            string? path = library?.Path("chr", model, quiet: true);
            if (path != null && !System.IO.File.Exists(Animation.RigMaps.PathBeside(path))) return null;
            return Animation.RigMaps.For(model, path);
        }

        /// <summary>
        /// Lane B480 (owner report hiku08, build 214: Yuna's wedding dress shrank her card): the bones a menu figure is
        /// sized by, feet to head. With a person rig map for the shown model, its canonical body bones (feet, legs,
        /// spine, arms, head); without one, every driven bone except the cloth-only chains (<paramref name="hang"/>).
        /// A dress, train, cape, hair or tail chain never counts, so it can hang past the feet without shrinking anyone.
        /// </summary>
        internal static Transform[] FitBonesOf(StateView3D.BoneDriver? driver, IReadOnlyDictionary<int, Transform> allBones,
            Transform[][] hang, Animation.RigMap? shownMap)
        {
            var fit = new List<Transform>(32);
            if (shownMap != null && shownMap.Kind == Animation.RigKind.Person)
            {
                bool head = false, foot = false;
                foreach (var b in shownMap.Bones)
                {
                    if (!allBones.TryGetValue(b.Element, out var t) || t == null || fit.Contains(t)) continue;
                    fit.Add(t);
                    if (b.Name == Animation.CanonicalRig.Head) head = true;
                    if (b.Name == Animation.CanonicalRig.LeftFoot || b.Name == Animation.CanonicalRig.RightFoot) foot = true;
                }
                if (head && foot) return fit.ToArray();
                fit.Clear();
            }
            if (driver == null) return Array.Empty<Transform>();
            var chain = new HashSet<Transform>();
            foreach (var c in hang) foreach (var t in c) if (t != null) chain.Add(t);
            for (int i = 0; i < driver.BoneCount; i++)
            {
                var t = driver.BoneTransform(i);
                if (t != null && !chain.Contains(t)) fit.Add(t);
            }
            return fit.ToArray();
        }

        /// <summary>
        /// Lane B252: the bone chains of a character only its cloth is skinned to (Rikku's headband tails and braids,
        /// Lulu's braids, Kimahri's two tassels), root first. The world view moves them with the game's cloth; the
        /// picker has none, so their rest pose (straight out, the "sticks" over Rikku's head) is what showed.
        /// </summary>
        internal static Transform[][] ClothOnlyChains(ClassicLibrary.Instance model, IReadOnlyDictionary<int, Transform> nodes)
        {
            var cloth = new Dictionary<Transform, bool>();
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer smr || part.ClothSubmeshes == null) continue;
                var mesh = smr.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var bones = smr.bones;
                var weights = mesh.boneWeights;
                if (weights.Length != mesh.vertexCount) continue;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    bool isCloth = s < part.ClothSubmeshes.Length && part.ClothSubmeshes[s];
                    foreach (int v in mesh.GetTriangles(s))
                    {
                        var w = weights[v];
                        Note(cloth, bones, w.boneIndex0, w.weight0, isCloth);
                        Note(cloth, bones, w.boneIndex1, w.weight1, isCloth);
                        Note(cloth, bones, w.boneIndex2, w.weight2, isCloth);
                        Note(cloth, bones, w.boneIndex3, w.weight3, isCloth);
                    }
                }
            }
            return ChainsOf(cloth);
        }

        private static void Note(Dictionary<Transform, bool> cloth, Transform[] bones, int index, float weight, bool isCloth)
        {
            if (weight <= 0f || (uint)index >= (uint)bones.Length || bones[index] is not { } b) return;
            cloth[b] = cloth.TryGetValue(b, out bool was) ? was && isCloth : isCloth;
        }

        /// <summary>Lane B252: chains (root first, single cloth-only children) of the bones marked only-cloth.</summary>
        internal static Transform[][] ChainsOf(IReadOnlyDictionary<Transform, bool> clothOnly)
        {
            var chains = new List<Transform[]>();
            var chain = new List<Transform>();
            foreach (var kv in clothOnly)
            {
                var root = kv.Key;
                if (!kv.Value || (root.parent != null && clothOnly.TryGetValue(root.parent, out bool up) && up)) continue;
                chain.Clear();
                for (var t = root; t != null;)
                {
                    chain.Add(t);
                    Transform? next = null;
                    int n = 0;
                    for (int c = 0; c < t.childCount; c++)
                        if (clothOnly.TryGetValue(t.GetChild(c), out bool only) && only) { next = t.GetChild(c); n++; }
                    t = n == 1 ? next : null;
                }
                chains.Add(chain.ToArray());
            }
            return chains.ToArray();
        }

        /// <summary>
        /// Lane B252: hangs each cloth-only chain under gravity after the pose: every bone, root first, turns so its
        /// child lies straight below it (world down), keeping the bone's length. Stateless: the same pose always hangs
        /// the same way, so an idle loop or a paused picker never drifts. A one-bone chain has no child and keeps its pose.
        /// </summary>
        internal static void HangChains(Transform[][] chains) => HangChains(chains, Array.Empty<PosedCapsule>());

        /// <summary>
        /// Review B252: as <see cref="HangChains(Transform[][])"/>, but a bone that would hang into the body
        /// (<paramref name="body"/>, posed this frame) turns only as far as the body's surface: the chain drapes over a
        /// leaning back or hip instead of passing through the chest. No allocation.
        /// </summary>
        internal static void HangChains(Transform[][] chains, PosedCapsule[] body)
        {
            for (int c = 0; c < chains.Length; c++)
            {
                var chain = chains[c];
                for (int i = 0; i + 1 < chain.Length; i++)
                {
                    var joint = chain[i];
                    var child = chain[i + 1];
                    if (joint == null || child == null) break;
                    var from = joint.position;
                    var along = child.position - from;
                    float length = along.magnitude;
                    if (length < 1e-4f) continue;
                    var dir = KeepOut(from, Vector3.down, length, body);
                    joint.rotation = Quaternion.FromToRotation(along, dir) * joint.rotation;
                }
            }
        }

        /// <summary>
        /// Review B252: the direction nearest <paramref name="want"/> in which a bone of <paramref name="length"/> from
        /// <paramref name="from"/> stays out of every capsule: each one it enters pushes its nearest point out along the
        /// capsule's normal there, and the bone turns to follow (a few rounds, for the joint between chest and hip).
        /// </summary>
        internal static Vector3 KeepOut(Vector3 from, Vector3 want, float length, PosedCapsule[] body)
        {
            var end = from + want * length;
            for (int round = 0; round < 4; round++)
            {
                bool moved = false;
                for (int k = 0; k < body.Length; k++)
                {
                    var cap = body[k];
                    if (!(cap.Radius > 0f)) continue;
                    float near = length + cap.Reach;
                    if ((cap.Centre - from).sqrMagnitude > near * near) continue;   // the bone can't reach it
                    ClosestOnSegments(from, end, cap.A, cap.B, out float t, out var onBone, out var onAxis);
                    var off = onBone - onAxis;
                    float d = off.magnitude;
                    if (d >= cap.Radius) continue;
                    Vector3 n;
                    if (d > 1e-5f) n = off / d;
                    else
                    {
                        // on the axis: out the side the bone starts from
                        var side = from - onAxis;
                        var axis = cap.B - cap.A;
                        if (axis.sqrMagnitude > 1e-10f) side -= axis * (Vector3.Dot(side, axis) / axis.sqrMagnitude);
                        n = side.sqrMagnitude > 1e-10f ? side.normalized : Vector3.forward;
                    }
                    // move the end so the bone's nearest point reaches the surface, then keep the bone's length
                    end += n * ((cap.Radius - d) / Mathf.Max(t, 0.25f));
                    var dir = end - from;
                    if (dir.sqrMagnitude < 1e-10f) return want;
                    end = from + dir.normalized * length;
                    moved = true;
                }
                if (!moved) break;
            }
            return (end - from) / length;
        }

        private static void ClosestOnSegments(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1, out float s, out Vector3 onP, out Vector3 onQ)
        {
            var d1 = p1 - p0;
            var d2 = q1 - q0;
            var r = p0 - q0;
            float a = d1.sqrMagnitude, e = d2.sqrMagnitude, f = Vector3.Dot(d2, r);
            float t;
            if (a <= 1e-10f && e <= 1e-10f) { s = 0f; t = 0f; }
            else if (a <= 1e-10f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-10f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                    s = denom > 1e-10f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            onP = p0 + d1 * s;
            onQ = q0 + d2 * t;
        }

        /// <summary>Review B252: a body capsule in its mesh's bind space and the bone that carries it.</summary>
        internal readonly struct BodyCapsule
        {
            public readonly Transform Bone;
            public readonly Matrix4x4 Bind;
            public readonly Vector3 A, B;
            public readonly float Radius;
            public BodyCapsule(Transform bone, Matrix4x4 bind, Vector3 a, Vector3 b, float radius)
            { Bone = bone; Bind = bind; A = a; B = b; Radius = radius; }
        }

        /// <summary>Review B252: a body capsule in world space for this frame's pose.</summary>
        internal struct PosedCapsule
        {
            public Vector3 A, B;
            public float Radius;
            /// <summary>The centre and the radius of a sphere holding the whole capsule, for a cheap first test.</summary>
            public Vector3 Centre;
            public float Reach;
            public PosedCapsule(Vector3 a, Vector3 b, float radius)
            {
                A = a; B = b; Radius = radius;
                Centre = 0.5f * (a + b);
                Reach = 0.5f * Vector3.Distance(a, b) + radius;
            }
        }

        /// <summary>
        /// Review B252: capsules fitted to every skinned part's body (its non-cloth submeshes; the cloth world view's
        /// <see cref="Effects.ClothFallback.FitBody"/>), each on the bone that carries it. Stage time only.
        /// </summary>
        internal static BodyCapsule[] BodyCapsules(ClassicLibrary.Instance model)
        {
            var result = new List<BodyCapsule>();
            var verts = new List<Vector3>();
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer smr) continue;
                var mesh = smr.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var bones = smr.bones;
                var binds = mesh.bindposes;
                var weights = mesh.boneWeights;
                if (weights.Length != mesh.vertexCount || binds.Length == 0) continue;
                verts.Clear();
                mesh.GetVertices(verts);
                var body = new bool[verts.Count];
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (part.ClothSubmeshes != null && s < part.ClothSubmeshes.Length && part.ClothSubmeshes[s]) continue;
                    foreach (int v in mesh.GetTriangles(s)) if (v < body.Length) body[v] = true;
                }
                // lane B551: FitBody also fits boxes to the bones that are no tube; the stage's chains keep out of capsules only
                foreach (var cap in Effects.ClothFallback.FitBody(verts, weights, body, binds.Length).Capsules)
                    if (cap.Bone < bones.Length && bones[cap.Bone] != null)
                        result.Add(new BodyCapsule(bones[cap.Bone], binds[cap.Bone], cap.A, cap.B, cap.Radius));
            }
            return result.ToArray();
        }

        /// <summary>Review B252: <paramref name="body"/> posed by its bones now (radius by the bone's scale). No allocation.</summary>
        internal static void PoseBody(BodyCapsule[] body, PosedCapsule[] posed)
        {
            for (int k = 0; k < body.Length && k < posed.Length; k++)
            {
                var cap = body[k];
                if (cap.Bone == null) { posed[k] = default; continue; }
                var m = cap.Bone.localToWorldMatrix * cap.Bind;
                float scale = m.MultiplyVector(Vector3.right).magnitude;
                posed[k] = new PosedCapsule(m.MultiplyPoint3x4(cap.A), m.MultiplyPoint3x4(cap.B), cap.Radius * scale);
            }
        }

        /// <summary>
        /// Review B252: a capsule that holds a chain's own root (the head a ribbon is tied to) would push the whole chain
        /// out of it; such a capsule shrinks to just short of the chain's rest joints, or drops out when that is below a
        /// fifth of it (the cloth world view's rule). A capsule no chain can reach (farther from every root than twice
        /// the chain's length) drops out too, so each frame tests only the few that matter. Stage time, rest pose.
        /// </summary>
        internal static BodyCapsule[] ClearOfChains(BodyCapsule[] body, Transform[][] chains)
        {
            var posed = new PosedCapsule[body.Length];
            PoseBody(body, posed);
            var kept = new List<BodyCapsule>(body.Length);
            for (int k = 0; k < body.Length; k++)
            {
                float worldR = posed[k].Radius;
                if (!(worldR > 0f)) continue;
                float r = worldR;
                bool reached = false;
                foreach (var chain in chains)
                {
                    float length = 0f;
                    for (int i = 0; i + 1 < chain.Length; i++)
                        if (chain[i] != null && chain[i + 1] != null)
                            length += Vector3.Distance(chain[i].position, chain[i + 1].position);
                    if (chain.Length > 0 && chain[0] != null && length > 0f
                        && Effects.ClothFallback.DistanceToSegment(chain[0].position, posed[k].A, posed[k].B) - worldR < 2f * length)
                        reached = true;
                    foreach (var joint in chain)
                    {
                        if (joint == null) continue;
                        float d = Effects.ClothFallback.DistanceToSegment(joint.position, posed[k].A, posed[k].B);
                        if (d < r / 0.95f) r = Mathf.Min(r, 0.95f * d);
                    }
                }
                if (!reached || r < 0.2f * worldR) continue;
                var cap = body[k];
                kept.Add(new BodyCapsule(cap.Bone, cap.Bind, cap.A, cap.B, cap.Radius * (r / worldR)));
            }
            return kept.ToArray();
        }

        private static bool PositionGearPiece(Member m, GearPiece? g, AttachSpec spec)
        {
            if (g == null || g.Instance == null || g.Draws.Count == 0 || spec.Element < 0 || m.Bones == null)
                return false;
            Transform? bone = m.Bones.ElementTransform(spec.Element);
            if (bone == null) m.AllBones.TryGetValue(spec.Element, out bone);
            if (bone == null) return false;
            var pos = bone.position;
            if (!float.IsFinite(pos.x + pos.y + pos.z)) return false;
            GearRoot(pos, bone.rotation, spec.LocalOffset, out var at, out var turn);
            var t = g.Instance.Root.transform;
            t.SetPositionAndRotation(at, turn);
            t.localScale = Vector3.one;
            return true;
        }

        /// <summary>
        /// Lane B252: where a bound weapon or armour model's root goes, given the holder's posed element
        /// (<paramref name="bonePos"/>/<paramref name="boneRot"/>). The game binds the model to the element's matrix
        /// moved by the point's offset in that element's frame (<c>Ch_CalcElement</c>). In the world view the model's
        /// root is its node turned by the exporter's FlipXY, and the node is where the game has the model, so the root is
        /// the holder's element frame itself: <c>GameRoot(w) * Rz(180) == GameBone(holder, e)</c> with no turn, as
        /// <c>--pose-gear</c> logs for every party weapon (root <c>r 0,0,0</c>). The parts then sit at their base
        /// elements (<see cref="PlaceRigidParts"/>).
        /// </summary>
        internal static void GearRoot(Vector3 bonePos, Quaternion boneRot, Vector3 localOffset, out Vector3 at, out Quaternion turn)
        {
            at = localOffset.sqrMagnitude > 0f ? bonePos + boneRot * localOffset : bonePos;
            turn = boneRot;
        }

        /// <summary>
        /// Lane B511: cuts away or shows <paramref name="m"/>'s models by the menus' one rule (<see cref="MenuFigure.PartsMask"/>):
        /// the game's hidden models of its character (as the field shows it while its actor is in the room, else as the game's
        /// menus show it), its pose-set parts as the game has them on the idle the figure plays (lane B542: Auron's free arm
        /// on his battle idle) and, while <paramref name="clawOn"/>, Rikku's (c007) part 1 forearm (FFX's <c>MsHideArm(6, 1)</c>).
        /// The cut is the instance's state, so it is written again for a re-staged instance or new detail meshes.
        /// </summary>
        private void ApplyParts(Member m, bool clawOn)
        {
            if (m.Instance == null) return;
            m.ClawOn = clawOn;
            // lane B542: on the pose set the figure plays (its idle: Auron's free arm on a battle idle)
            ulong mask = MenuFigure.PartsMask(m.GameModel, m.Model, clawOn, MenuFigure.PoseOf(m.Clip));
            m.HiddenApplied = _hidden.Apply(m.Instance, mask, m.PartsDirty ? ~mask : m.HiddenApplied);
            m.PartsDirty = false;
        }

        /// <summary>
        /// Frames a member once, from its own body bones' extent (long weapons must not shrink the character).
        /// </summary>

        /// <summary>
        /// Measures a member once (lane B480: feet to head by its fit bones) and gives it its own frame, which the party's
        /// frame replaces in the cells (<see cref="PlaceParty"/>, review B511): every member is drawn from one distance, so
        /// the figures keep their heights relative to each other.
        /// </summary>
        private void Frame(Member m)
        {
            if (m.Bones == null || m.Bones.BoneCount == 0)
            {
                m.Framed = true; m.HalfHeight = 1f; m.Centre = StageAt; m.FloorV = 0.08f;
                m.FitLo = m.FitHi = m.FitLeft = m.FitRight = m.OwnHalf = float.NaN;
                return;
            }
            var across = FrameAcross(m.GameModel);
            float lo = float.MaxValue, hi = float.MinValue, left = float.MaxValue, right = float.MinValue;
            Vector3 sum = Vector3.zero;
            int n = 0;
            // Lane B480: sized feet to head by the fit bones; a dress or train hanging below the soles is cut at the
            // cell floor instead of shrinking the figure.
            var fit = m.FitBones;
            for (int i = 0; i < fit.Length; i++)
            {
                var t = fit[i];
                if (t == null) continue;
                var p = t.position;
                if (!float.IsFinite(p.x + p.y + p.z)) continue;
                lo = Mathf.Min(lo, p.y); hi = Mathf.Max(hi, p.y);
                float x = Vector3.Dot(p, across);
                left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                sum += p; n++;
            }
            if (n == 0 || !(hi - lo > 1e-3f))
            {
                m.Framed = true; m.HalfHeight = 1f; m.Centre = StageAt; m.FloorV = 0.08f;
                m.FitLo = m.FitHi = m.FitLeft = m.FitRight = m.OwnHalf = float.NaN;
                return;
            }
            var (centreY, centreX, half) = PickerFraming.Fit(lo, hi, left, right, CellAspect);
            m.FitLo = lo; m.FitHi = hi; m.FitLeft = left; m.FitRight = right; m.OwnHalf = half;
            var mid = sum / n;
            mid += across * (centreX - Vector3.Dot(mid, across));
            m.Centre = new Vector3(mid.x, centreY, mid.z);
            m.HalfHeight = half;
            // Normalized V height of the feet inside the cell, used to anchor the soft ground contact shadow.
            float bottom = centreY - half;
            m.FloorV = Mathf.Clamp((lo - bottom) / Mathf.Max(1e-3f, 2f * half), 0.04f, 0.16f);
            m.Framed = true;
            PlaceParty(); // in the cells: the party's one frame
            Version++;
        }

        /// <summary>
        /// Review B511 (the owner's report of 12-18 02:35: "show all the party on the same scale ... the characters are all
        /// the same distance from the camera"): every member in the cells is drawn by one frame. The party's half-height is the
        /// most any of them needs alone (<see cref="Member.OwnHalf"/>), so nobody is cut and nobody is drawn larger than the
        /// cell allows; each member keeps that half and stands with its feet on the floor of its cell, so the figures keep their
        /// heights relative to each other (a figure drawn by <see cref="CloseUpForTest"/> is a check's and keeps its own). A
        /// member is never scaled: an outfit, HD or X-2 model is drawn at its character's scale as the field draws it. Returns
        /// whether any cell's frame changed (those cells are drawn again).
        /// </summary>
        private bool PlaceParty()
        {
            float half = float.NegativeInfinity; // a member on the default frame (NaN) never raises it
            for (int c = 0; c < _cellCount; c++)
            {
                var m = _cells[c];
                if (m != null && m.Framed && m.OwnHalf > half) half = m.OwnHalf;
            }
            if (float.IsInfinity(half)) return false; // nothing measured yet
            bool changed = false;
            for (int c = 0; c < _cellCount; c++)
            {
                var m = _cells[c];
                if (m == null || !m.Framed || float.IsNaN(m.FitHi) || CloseUp(m)) continue;
                float y = m.FitLo + half * (1f - 2f * PickerFraming.Feet);
                if (Mathf.Abs(m.HalfHeight - half) < 1e-5f && Mathf.Abs(m.Centre.y - y) < 1e-5f) continue;
                m.HalfHeight = half;
                m.Centre = new Vector3(m.Centre.x, y, m.Centre.z);
                m.FloorV = PickerFraming.Feet;
                _cellCanvasDirty[c] = true;
                _cellAtlasDirty[c] = true;
                _cellDrawn[c] = false;
                _cellPoseQuant[c] = long.MinValue;
                ResetCellExtent(c);
                changed = true;
            }
            return changed;
        }

        /// <summary>The side axis of the frame of a game model: across the view <see cref="Frame"/> measures a member's fit.</summary>
        private static Vector3 FrameAcross(string? gameModel)
        {
            float yawOffset = PickerFraming.CharacterYawOffset(gameModel);
            var viewDir = Mathf.Abs(yawOffset) > 1e-3f
                ? (Quaternion.AngleAxis(14f + yawOffset, Vector3.up) * new Vector3(0f, 0.06f, -1f)).normalized
                : FrameViewDir;
            return Vector3.Cross(Vector3.up, viewDir).normalized;
        }

        private void ResetCellExtent(int cell)
        {
            _cellPMin[cell] = 0f;
            _cellPMax[cell] = 0f;
            _cellCamShift[cell] = 0f;
            _cellGearScale[cell] = 1f;
            _cellFramedMember[cell] = null;
            _cellFramedWeapon[cell] = null;
            _cellFramedArmour[cell] = null;
            _cellFramedWeaponReady[cell] = false;
            _cellFramedArmourReady[cell] = false;
            _cellFramedCount[cell] = 0;
            _cellFramedStrip[cell] = false;
            _cellFramedSafePMin[cell] = float.NegativeInfinity;
            _cellFramedSafePMax[cell] = float.PositiveInfinity;
            _cellFramedMaxShiftP[cell] = 0f;
        }

        private static bool GearReady(GearPiece? g) => g != null && g.Instance != null && g.Draws.Count > 0;

        private static bool SameBudget(float a, float b) =>
            (float.IsInfinity(a) && float.IsInfinity(b) && Math.Sign(a) == Math.Sign(b))
            || Mathf.Abs(a - b) < 1e-3f;

        private bool CellExtentCurrent(int cell, Member m, int count, bool strip)
        {
            float safeMin = strip ? float.NegativeInfinity : _cellSafePMin[cell];
            float safeMax = strip ? float.PositiveInfinity : _cellSafePMax[cell];
            float maxShift = strip ? 0f : _cellMaxShiftP[cell];
            return ReferenceEquals(_cellFramedMember[cell], m)
                && ReferenceEquals(_cellFramedWeapon[cell], m.Weapon)
                && ReferenceEquals(_cellFramedArmour[cell], m.Armour)
                && _cellFramedWeaponReady[cell] == GearReady(m.Weapon)
                && _cellFramedArmourReady[cell] == GearReady(m.Armour)
                && _cellFramedCount[cell] == count
                && _cellFramedStrip[cell] == strip
                && SameBudget(_cellFramedSafePMin[cell], safeMin)
                && SameBudget(_cellFramedSafePMax[cell], safeMax)
                && Mathf.Abs(_cellFramedMaxShiftP[cell] - maxShift) < 1e-3f;
        }

        /// <summary>
        /// Lane B260 / B426: projects <paramref name="m"/>'s body bones and equipped gear hull points once per
        /// open/gear/layout change across unfocused and focused cell views (and across the idle cycle whenever near a
        /// screen edge). Every member keeps its camera-facing yaw; long weapons that would cross a safe screen edge
        /// beyond the card's clean plinth shift fit by camera pull-back (<see cref="PickerFraming.FitScreenScale"/>)
        /// and off-axis frustum shift rather than turning the character sideways.
        /// </summary>
        private bool EnsureCellExtent(int cell, Member m, int count, bool strip, float poseSeconds)
        {
            if (CellExtentCurrent(cell, m, count, strip)) return false;
            bool weaponReady = GearReady(m.Weapon);
            bool armourReady = GearReady(m.Armour);
            float safeMin = strip ? float.NegativeInfinity : _cellSafePMin[cell];
            float safeMax = strip ? float.PositiveInfinity : _cellSafePMax[cell];
            float maxShift = strip ? 0f : _cellMaxShiftP[cell];
            _cellFramedMember[cell] = m;
            _cellFramedWeapon[cell] = m.Weapon;
            _cellFramedArmour[cell] = m.Armour;
            _cellFramedWeaponReady[cell] = weaponReady;
            _cellFramedArmourReady[cell] = armourReady;
            _cellFramedCount[cell] = count;
            _cellFramedStrip[cell] = strip;
            _cellFramedSafePMin[cell] = safeMin;
            _cellFramedSafePMax[cell] = safeMax;
            _cellFramedMaxShiftP[cell] = maxShift;

            ScratchBodyPts.Clear();
            ScratchGearPts.Clear();
            CollectCurrentPoints(m, ScratchBodyPts, ScratchGearPts);
            MeasureCachedExtent(cell, m, count, strip, out float bestMin, out float bestMax);

            // If body+gear approaches a screen edge (or cell edge), sample evenly across the idle clip once so
            // animation sway never pushes a weapon tip past the screen edge mid-idle.
            const float swayProbePad = 0.25f;
            bool nearEdge = !strip && (PickerFraming.ScreenOverflow(bestMin - swayProbePad, bestMax + swayProbePad, safeMin, safeMax, 0f) > 0f
                || bestMin < -(StageAspect - CellEdgeMargin) || bestMax > (StageAspect - CellEdgeMargin));
            if (nearEdge && m.Clip != null && m.Clip.Length > 1e-3f)
            {
                ScratchBodyPts.Clear();
                ScratchGearPts.Clear();
                for (int s = 0; s < IdleEnvelopeSamples; s++)
                {
                    PlayPose(m, m.Clip.Length * (s / (float)IdleEnvelopeSamples));
                    CollectCurrentPoints(m, ScratchBodyPts, ScratchGearPts);
                }
                PlayPose(m, poseSeconds);
                MeasureCachedExtent(cell, m, count, strip, out bestMin, out bestMax);
            }

            ScratchBodyPts.Clear();
            ScratchGearPts.Clear();

            float screenScale = strip ? 1f : PickerFraming.FitScreenScale(bestMin, bestMax, safeMin, safeMax, maxShift);
            var (camShift, cellScale) = PickerFraming.FitCellHorizontal(
                bestMin / screenScale, bestMax / screenScale, StageAspect, CellEdgeMargin);
            float totalScale = screenScale * cellScale;
            float scaledMin = bestMin / totalScale;
            float scaledMax = bestMax / totalScale;
            bool cameraChanged = Mathf.Abs(camShift - _cellCamShift[cell]) > 1e-4f
                || Mathf.Abs(totalScale - _cellGearScale[cell]) > 1e-4f;
            bool extentChanged = cameraChanged
                || Mathf.Abs(scaledMin - _cellPMin[cell]) > 1e-4f
                || Mathf.Abs(scaledMax - _cellPMax[cell]) > 1e-4f;
            _cellPMin[cell] = scaledMin;
            _cellPMax[cell] = scaledMax;
            _cellCamShift[cell] = camShift;
            _cellGearScale[cell] = totalScale;
            if (extentChanged)
            {
                _cellFramingVersion[cell]++;
                Version++;
                ExtentRevision++;
            }
            return cameraChanged;
        }

        private static void CollectCurrentPoints(Member m, List<Vector3> bodyPts, List<Vector3> gearPts)
        {
            // Lane B480: the body's horizontal extent comes from the same fit bones as its height (no dress chains).
            var fit = m.FitBones;
            for (int i = 0; i < fit.Length; i++)
            {
                var t = fit[i];
                if (t != null) bodyPts.Add(t.position);
            }
            CollectGearPoints(m, m.Weapon, isWeapon: true, gearPts);
            CollectGearPoints(m, m.Armour, isWeapon: false, gearPts);
        }

        private static void CollectGearPoints(Member m, GearPiece? g, bool isWeapon, List<Vector3> into)
        {
            if (g == null || g.Instance == null || g.Draws.Count == 0) return;
            if (isWeapon && ReferenceEquals(m.FollowOf, g))
            {
                if (m.Follow.Count > 0)
                {
                    for (int i = 0; i < m.Follow.Count; i++)
                    {
                        var joint = m.Follow[i].Gear;
                        if (joint != null) into.Add(joint.position);
                    }
                    return;
                }
                if (m.RetargetFollow.Count > 0)
                {
                    for (int i = 0; i < m.RetargetFollow.Count; i++)
                    {
                        var joint = m.RetargetFollow[i].Gear;
                        if (joint != null) into.Add(joint.position);
                    }
                    return;
                }
            }
            var hull = g.Hull;
            if (hull.Length == 0) return;
            var xform = g.Instance.Root.transform.localToWorldMatrix;
            for (int i = 0; i < hull.Length; i++)
                into.Add(xform.MultiplyPoint3x4(hull[i]));
        }

        private void MeasureCachedExtent(int cell, Member m, int count, bool strip, out float pMin, out float pMax)
        {
            pMin = float.MaxValue;
            pMax = float.MinValue;
            if (strip)
            {
                AccumulateCachedExtent(cell, m, count, focus: 0f, strip: true, ref pMin, ref pMax);
            }
            else
            {
                AccumulateCachedExtent(cell, m, count, focus: 0f, strip: false, ref pMin, ref pMax);
                AccumulateCachedExtent(cell, m, count, focus: 1f, strip: false, ref pMin, ref pMax);
            }
            if (!(pMax >= pMin))
            {
                pMin = -CellAspect;
                pMax = CellAspect;
            }
        }

        private void AccumulateCachedExtent(int cell, Member m, int count, float focus, bool strip, ref float pMin, ref float pMax)
        {
            var viewDir = CellViewDir(cell, count, focus, strip, m.GameModel, m.Model);
            float dolly = strip ? 1f : Mathf.Lerp(1.04f, 0.92f, focus);
            float tanHalf = Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad);
            float distance = m.HalfHeight * dolly / tanHalf;
            var centre = m.Centre + new Vector3(0f, m.HalfHeight * (strip ? 0f : 0.02f * focus), 0f);
            var eye = centre + viewDir * distance;
            var forward = (centre - eye).normalized;
            var camRight = Vector3.Cross(Vector3.up, forward).normalized;

            float bodyMin = float.MaxValue, bodyMax = float.MinValue;
            for (int i = 0; i < ScratchBodyPts.Count; i++)
                ProjectHorizontal(ScratchBodyPts[i], eye, forward, camRight, tanHalf, ref bodyMin, ref bodyMax);
            if (bodyMax >= bodyMin)
            {
                pMin = Mathf.Min(pMin, bodyMin - BodySideMargin);
                pMax = Mathf.Max(pMax, bodyMax + BodySideMargin);
            }

            float gearMin = float.MaxValue, gearMax = float.MinValue;
            for (int i = 0; i < ScratchGearPts.Count; i++)
                ProjectHorizontal(ScratchGearPts[i], eye, forward, camRight, tanHalf, ref gearMin, ref gearMax);
            if (gearMax >= gearMin)
            {
                pMin = Mathf.Min(pMin, gearMin - GearSideMargin);
                pMax = Mathf.Max(pMax, gearMax + GearSideMargin);
            }
        }

        private static void ProjectHorizontal(Vector3 world, Vector3 eye, Vector3 forward, Vector3 camRight,
            float tanHalf, ref float pMin, ref float pMax)
        {
            if (!float.IsFinite(world.x + world.y + world.z)) return;
            var rel = world - eye;
            float depth = Vector3.Dot(rel, forward);
            if (depth <= 1e-3f) return;
            float p = Vector3.Dot(rel, camRight) / (depth * tanHalf);
            if (p < pMin) pMin = p;
            if (p > pMax) pMax = p;
        }

        private static Vector3[] BuildDop26Dirs()
        {
            var dirs = new Vector3[26];
            int k = 0;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (x != 0 || y != 0 || z != 0)
                            dirs[k++] = new Vector3(x, y, z).normalized;
            return dirs;
        }

        private static Vector3[] BuildGearHull(Transform root, ClassicLibrary.Instance model)
        {
            var bestDot = new float[26];
            var bestPt = new Vector3[26];
            for (int d = 0; d < 26; d++) bestDot[d] = float.MinValue;
            bool any = false;
            var worldToRoot = root.worldToLocalMatrix;
            var parts = model.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var mesh = part.Mesh;
                if (part.Renderer == null || mesh == null || mesh.vertexCount == 0) continue;
                var toRoot = part.Renderer is SkinnedMeshRenderer
                    ? Matrix4x4.identity
                    : worldToRoot * part.Renderer.transform.localToWorldMatrix;
                if (mesh.isReadable)
                {
                    ScratchHullVerts.Clear();
                    mesh.GetVertices(ScratchHullVerts);
                    for (int v = 0; v < ScratchHullVerts.Count; v++)
                        AccumulateDop26(toRoot.MultiplyPoint3x4(ScratchHullVerts[v]), bestDot, bestPt, ref any);
                }
                else
                {
                    var b = mesh.bounds;
                    var min = b.min;
                    var max = b.max;
                    for (int c = 0; c < 8; c++)
                    {
                        var corner = new Vector3(
                            (c & 1) != 0 ? max.x : min.x,
                            (c & 2) != 0 ? max.y : min.y,
                            (c & 4) != 0 ? max.z : min.z);
                        AccumulateDop26(toRoot.MultiplyPoint3x4(corner), bestDot, bestPt, ref any);
                    }
                }
            }
            ScratchHullVerts.Clear();
            // A big weapon mesh would keep its vertex buffer alive in the static scratch list: let it go.
            if (ScratchHullVerts.Capacity > 4096) ScratchHullVerts.Capacity = 0;
            if (!any) return Array.Empty<Vector3>();
            int unique = 0;
            for (int d = 0; d < 26; d++)
            {
                var pt = bestPt[d];
                bool dup = false;
                for (int u = 0; u < unique; u++)
                    if ((bestPt[u] - pt).sqrMagnitude < 1e-6f) { dup = true; break; }
                if (!dup) bestPt[unique++] = pt;
            }
            var result = new Vector3[unique];
            Array.Copy(bestPt, result, unique);
            return result;
        }

        private static void AccumulateDop26(Vector3 pt, float[] bestDot, Vector3[] bestPt, ref bool any)
        {
            if (!float.IsFinite(pt.x + pt.y + pt.z)) return;
            any = true;
            for (int d = 0; d < 26; d++)
            {
                float dot = Vector3.Dot(pt, Dop26Dirs[d]);
                if (dot > bestDot[d]) { bestDot[d] = dot; bestPt[d] = pt; }
            }
        }

        private static GraphicsFormat ResolveTransparentAtlasFormat()
        {
            if (SystemInfo.IsFormatSupported(GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormatUsage.Render)
                && SystemInfo.IsFormatSupported(GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormatUsage.Sample))
                return GraphicsFormat.R8G8B8A8_SRGB;
            return PortraitOutlineMask.ResolveCanvasFormat();
        }

        private void EnsureTargets()
        {
            int h = PickerFraming.CellHeight(Screen.height, _desiredCellHeightPx, SystemInfo.maxTextureSize);
            if (_canvas != null && _atlas != null && _cellH >= h && _cellH - h <= 64) return;
            int w = Mathf.RoundToInt(h * StageAspect);
            int aw = Columns * (w + Gutter), ah = RowsOfCells * (h + Gutter);
            if (_canvas != null && _atlas != null && _canvas.width == w && _canvas.height == h
                && _atlas.width == aw && _atlas.height == ah) return;
            ReleaseTargets();
            _cellW = w; _cellH = h;
            EnsureOutline();
            var canvasFmt = PortraitOutlineMask.ResolveCanvasFormat();
            var atlasFmt = _compositeIsTransparent ? ResolveTransparentAtlasFormat() : PortraitOutlineMask.ResolveAtlasFormat();
            // Lane B426: single-cell 4x MSAA canvas (8x less MSAA VRAM than an 8-cell canvas) resolved cell-by-cell
            // into the single-sampled atlas at native screen pixel size.
            var desc = new RenderTextureDescriptor(w, h, canvasFmt, PortraitOutlineMask.ResolveDepthFormat())
            {
                msaaSamples = PortraitOutlineMask.TargetMsaa,
                bindMS = false,
                useMipMap = false,
                autoGenerateMips = false,
            };
            desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc), PortraitOutlineMask.TargetMsaa);
            _canvas = new RenderTexture(desc) { name = CanvasName, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _canvas.Create();
            _atlas = new RenderTexture(aw, ah, 0, atlasFmt)
            { name = AtlasName, antiAliasing = 1, useMipMap = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _atlas.Create();
            _commands ??= new CommandBuffer { name = "FFXU party picker" };
            Version++;
        }

        private void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (_disposed || cameras.Count == 0) return;
            if (!OffscreenStage.Allow(cameras)) return;
            _rpFrame = Time.frameCount;
            if (!_renderRequested || _drawnFrame == Time.frameCount) return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            EnsureTargets();
            if (BuildCommands())
            {
                context.ExecuteCommandBuffer(_commands!);
                MarkDrawn();
            }
            DrawTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
        }

        /// <summary>Main-thread time spent recording the stage's draws (Stopwatch ticks), for the checks.</summary>
        internal static long DrawTicks;
        /// <summary>Main-thread time spent staging loaded models (Stopwatch ticks), for the checks.</summary>
        internal static long StageTicks;

        private bool BuildCommands()
        {
            if (_canvas == null || _atlas == null || _commands == null || _cellCount == 0) return false;
            bool clearAtlas = _atlasNeedsClear || _atlasBackdrop != _backdrop || _composite == null;
            int dirtyCount = 0;
            for (int i = 0; i < _cellCount; i++)
            {
                var m = _cells[i];
                if (m == null || !m.Framed || m.Draws.Count == 0) continue;
                if (clearAtlas || _cellCanvasDirty[i] || _cellAtlasDirty[i] || !_cellDrawn[i])
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    dirtyCount++;
                }
            }
            if (dirtyCount == 0) return false;

            var cmd = _commands;
            cmd.Clear();
            HideFromWorld();
            var back = _backdrop.linear;
            var clearColor = _compositeIsTransparent ? Color.clear : PortraitOutlineMask.BackdropClearColor(back);
            var atlasClear = _compositeIsTransparent ? Color.clear : back;
            var store = _canvas.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;

            if (clearAtlas)
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(false, true, atlasClear);
                Array.Clear(_atlasCellMember, 0, _atlasCellMember.Length);
                _atlasNeedsClear = false;
                _atlasBackdrop = _backdrop;
            }

            BeginStudioGlobals(cmd, out var fog, out var ambient, out var scale, out var shadow, out var roomClip);

            int drawn = 0;
            for (int i = 0; i < _cellCount; i++)
            {
                if (!_cellCanvasDirty[i] && !_cellAtlasDirty[i]) continue;
                var m = _cells[i];
                if (m == null || !m.Framed || m.Draws.Count == 0) continue;

                cmd.SetRenderTarget(_canvas, RenderBufferLoadAction.DontCare, store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(true, true, clearColor);
                DrawMemberToCanvas(cmd, i, m, _focus[i], _cellCount);
                cmd.DisableScissorRect();

                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                if (_composite != null && _props != null)
                {
                    cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                    ResolveCellToAtlas(cmd, i, m, _marks[i], _greyed[i], _focus[i], back);
                }
                _cellCanvasDirty[i] = false;
                _cellAtlasDirty[i] = false;
                _cellDrawn[i] = true;
                _atlasCellMember[i] = m;
                _atlasCellMark[i] = _marks[i];
                _atlasCellGreyed[i] = _greyed[i];
                drawn++;
            }

            EndStudioGlobals(cmd, fog, ambient, scale, shadow, in roomClip);
            return drawn > 0;
        }

        private void BeginStudioGlobals(CommandBuffer cmd, out Vector4 fog, out Vector4 ambient, out Vector4 scale,
            out Vector4 shadow, out OffscreenRoomClip.Saved roomClip)
        {
            fog = Shader.GetGlobalVector(FogId);
            ambient = Shader.GetGlobalVector(AmbientId);
            scale = Shader.GetGlobalVector(ColourScale);
            shadow = Shader.GetGlobalVector(ShadowId);
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);
            cmd.SetGlobalFloat(LinearOut, 1f);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(ColourScale, Vector4.one);
            cmd.SetGlobalVector(ShadowId, Vector4.zero);
            // lane B207: the room's see-through circle and 2D scenery clip are not this stage's
            roomClip = OffscreenRoomClip.Begin(cmd);
        }

        private void EndStudioGlobals(CommandBuffer cmd, Vector4 fog, Vector4 ambient, Vector4 scale,
            Vector4 shadow, in OffscreenRoomClip.Saved roomClip)
        {
            cmd.SetGlobalFloat(LinearOut, 0f);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            cmd.SetGlobalVector(ColourScale, scale);
            cmd.SetGlobalVector(ShadowId, shadow);
            OffscreenRoomClip.End(cmd, in roomClip);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
        }

        /// <summary>
        /// Lane B382: idle clip model chosen for a staged member. When a replacement model (e.g. FFX-2 Yuna/Rikku) has
        /// canonical retargeting ready, it plays the FFX <paramref name="gameModel"/> battle idle retargeted onto its
        /// skeleton; otherwise it falls back to its own clip.
        /// </summary>
        internal static string ResolveIdleModel(string gameModel, string visualModel, bool hasRetarget)
        {
            if (hasRetarget && !string.IsNullOrEmpty(gameModel)) return gameModel;
            return Looks.ModelDetail.ModelDetailSettings.IsCanonicalSwapModel(visualModel) ? visualModel : gameModel;
        }

        /// <summary>
        /// Lane B382: weapon model chosen for a staged member. Replacement FFX-2 models keep their FFX weapon when
        /// retargeted onto the FFX battle idle, and only suppress unmapped weapons when falling back without retargeting.
        /// </summary>
        internal static string ResolveWeaponModel(string gameModel, string visualModel, string weaponModel, bool hasRetarget)
        {
            if (!Looks.ModelDetail.ModelDetailSettings.IsCanonicalSwapModel(visualModel)) return weaponModel;
            return hasRetarget && !string.IsNullOrEmpty(gameModel) ? weaponModel : "";
        }

        /// <summary>Lane B382 / B426: test seam exposing <see cref="CellViewDir"/> with per-character yaw/pitch.</summary>
        internal static Vector3 CellViewDirForTest(int cell, int count, float focus, bool strip, string? gameModel = null, string? visualModel = null) =>
            CellViewDir(cell, count, focus, strip, gameModel, visualModel);

        /// <summary>Ensemble arc yaw &amp; heroic pitch for cell <paramref name="cell"/> of <paramref name="count"/>.</summary>
        private Vector3 CellViewDir(int cell, int count, float focus, string? gameModel = null, string? visualModel = null) =>
            CellViewDir(cell, count, focus, _animateOnlyMarked, gameModel, visualModel);

        private static Vector3 CellViewDir(int cell, int count, float focus, bool strip, string? gameModel = null, string? visualModel = null)
        {
            float yaw;
            if (strip || count <= 1)
            {
                yaw = Mathf.Lerp(14f, 6f, focus) + PickerFraming.CharacterYawOffset(gameModel);
            }
            else
            {
                // Left-of-center companions angle slightly right; right-of-center angle slightly left (E33 semicircle).
                float u = 2f * cell / (count - 1) - 1f;
                float baseYaw = 12f - u * 13f;
                yaw = Mathf.Lerp(baseYaw, 6f, focus * 0.45f) + PickerFraming.CharacterYawOffset(gameModel);
            }
            yaw += CellExtraYawForTest; // review B511: a check's camera (--picker-yaw)
            float pitch = (strip ? 0.06f : Mathf.Lerp(0.08f, 0.025f, focus)) + PickerFraming.CharacterPitchOffset(gameModel, visualModel);
            return (Quaternion.AngleAxis(yaw, Vector3.up) * new Vector3(0f, pitch, -1f)).normalized;
        }

        private void ApplyCellLighting(CommandBuffer cmd, Vector3 viewDir, float focus)
        {
            var right = Vector3.Cross(Vector3.up, viewDir).normalized;
            // Key light: sculptural warm spotlight from upper front-right.
            _studioDirs[0] = (viewDir + 0.55f * Vector3.up + 0.45f * right).normalized;
            // Rim light: crisp cool back-left separation light.
            _studioDirs[1] = (-viewDir + 0.35f * Vector3.up - 0.65f * right).normalized;
            // Subtle warm floor bounce from lower-left.
            _studioDirs[2] = (viewDir * 0.4f - 0.50f * Vector3.up - 0.55f * right).normalized;

            _studioColours[0] = Vector4.Lerp(KeyBase, KeyFocus, focus);
            _studioColours[1] = Vector4.Lerp(RimBase, RimFocus, focus);
            _studioColours[2] = Vector4.Lerp(FillBase, FillFocus, focus);

            cmd.SetGlobalVector(AmbientId, Vector4.Lerp(StudioAmbientBase, StudioAmbientFocus, focus));
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            cmd.SetGlobalVectorArray(LightColours, _studioColours);
        }

        private void DrawMemberToCanvas(CommandBuffer cmd, int cell, Member m, float focus, int count)
        {
            var rect = new Rect(0f, 0f, _cellW, _cellH);
            cmd.SetViewport(rect);
            cmd.EnableScissorRect(rect);

            var camera = CameraOf(cell, m, focus, count, out var viewDir);
            ApplyCellLighting(cmd, viewDir, focus);
            var view = camera.View;
            var projection = camera.Projection;
            var globals = OffscreenCameraGlobals.Perspective(view, projection, camera.Eye, camera.Near, camera.Far,
                _canvas!.width, _canvas.height, _canvas.antiAliasing);
            OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);

            var weaponDraws = m.Weapon != null && m.Weapon.Instance != null && m.Weapon.Draws.Count > 0 ? m.Weapon.Draws : null;
            var armourDraws = m.Armour != null && m.Armour.Instance != null && m.Armour.Draws.Count > 0 ? m.Armour.Draws : null;
            DrawList(cmd, CellDrawsOf(m.Draws, weaponDraws, armourDraws, _cellDraws));
        }

        internal static List<DrawCall> CellDrawsOf(List<DrawCall> body, List<DrawCall>? weapon, List<DrawCall>? armour, List<DrawCall> scratch)
        {
            bool hasWeapon = weapon != null && weapon.Count > 0;
            bool hasArmour = armour != null && armour.Count > 0;
            if (!hasWeapon && !hasArmour) return body;
            scratch.Clear();
            for (int i = 0; i < body.Count; i++) scratch.Add(body[i]);
            if (hasWeapon) for (int i = 0; i < weapon!.Count; i++) scratch.Add(weapon[i]);
            if (hasArmour) for (int i = 0; i < armour!.Count; i++) scratch.Add(armour[i]);
            // Review (B336): sort merged body + gear draws by renderQueue (stable insertion sort, zero allocation) so
            // held weapon/armour opaque and card-core draws run before any non-depth-writing character card fringes.
            for (int i = 1; i < scratch.Count; i++)
            {
                var key = scratch[i];
                int j = i - 1;
                while (j >= 0 && scratch[j].Queue > key.Queue) { scratch[j + 1] = scratch[j]; j--; }
                scratch[j + 1] = key;
            }
            return scratch;
        }

        private static void DrawList(CommandBuffer cmd, List<DrawCall> draws)
        {
            for (int d = 0; d < draws.Count; d++)
            {
                var draw = draws[d];
                if (CachedDraws.Gone(draw.Renderer, draw.Material) || !draw.Renderer.enabled || !draw.Renderer.gameObject.activeInHierarchy) continue;
                cmd.DrawRenderer(draw.Renderer, draw.Material, draw.Submesh, draw.Pass);
            }
        }

        private void ResolveCellToAtlas(CommandBuffer cmd, int cell, Member m, Mark mark, bool greyed, float focus, Color back)
        {
            if (_canvas == null || _composite == null || _props == null) return;
            float width = Mathf.Max(1.1f, OutlineWidth * (_cellH * CellAspect) / 200f);
            float x = cell % Columns * (_cellW + Gutter), y = cell / Columns * (_cellH + Gutter);
            Color rimColor = mark switch
            {
                Mark.Cursor => _classicLook ? CursorClassic : CursorGold,
                Mark.Hover => HoverPearl,
                _ => Color.clear,
            };
            var linear = rimColor.linear;
            linear.a = rimColor.a;

            float dim, desat, shadowStr, auraStr;
            if (greyed)
            {
                dim = mark == Mark.Cursor ? 0.52f : 0.40f;
                desat = 0.72f;
                shadowStr = 0.24f;
                auraStr = mark == Mark.Cursor ? 0.12f : 0f;
            }
            else if (mark == Mark.Cursor)
            {
                dim = Mathf.Lerp(0.84f, 1.07f, focus);
                desat = Mathf.Lerp(0.10f, 0f, focus);
                shadowStr = _animateOnlyMarked ? 0.34f : 0.56f;
                auraStr = _animateOnlyMarked ? 0.12f : 0.26f * focus;
            }
            else if (mark == Mark.Hover)
            {
                dim = 0.96f;
                desat = 0.04f;
                shadowStr = _animateOnlyMarked ? 0.28f : 0.44f;
                auraStr = _animateOnlyMarked ? 0.06f : 0.11f;
            }
            else
            {
                dim = _animateOnlyMarked ? 0.80f : 0.78f;
                desat = _animateOnlyMarked ? 0.12f : 0.14f;
                shadowStr = _animateOnlyMarked ? 0.22f : 0.36f;
                auraStr = 0f;
            }

            float aspectScale = CellAspect / StageAspect;
            float bodyU = CellBodyU(cell);
            float gearScale = _cellGearScale[cell] > 1f ? _cellGearScale[cell] : 1f;
            _props.Clear();
            _props.SetTexture(PoSource, _canvas);
            _props.SetVector(PoRect, new Vector4(0f, 0f, 1f, 1f));
            _props.SetVector(PoTexel, new Vector4(1f / _cellW, 1f / _cellH, width, 0.5f / Mathf.Max(1, _cellW)));
            _props.SetVector(PoBack, back);
            _props.SetVector(PoColour, linear);
            _props.SetVector(PoParams, new Vector4(PortraitOutlineMask.CoverageBoost, PortraitOutlineMask.InsideDivisor, 0f, bodyU));
            _props.SetVector(PoState, new Vector4(focus, dim, desat, shadowStr));
            _props.SetVector(PoFloor, new Vector4(m.FloorV / gearScale, 0.30f * aspectScale / gearScale, 0.045f / gearScale, auraStr));
            _props.SetFloat(PoBodyScale, 1f / gearScale);
            var rect = new Rect(x, y, _cellW, _cellH);
            cmd.SetViewport(rect);
            cmd.EnableScissorRect(rect);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 0, MeshTopology.Triangles, 3, 1, _props);
            cmd.DisableScissorRect();
        }

        private void MarkDrawn()
        {
            if (_drawnFrame < 0) Version++;
            _drawnFrame = Time.frameCount;
            _renderRequested = false;
            Draws++;
        }

        private void ReleaseTargets()
        {
            if (_canvas != null) { _canvas.Release(); DestroyObject(_canvas); _canvas = null; }
            if (_atlas != null) { _atlas.Release(); DestroyObject(_atlas); _atlas = null; }
            _cellW = _cellH = 0;
            _drawnFrame = _rpFrame = _requestedFrame = -1;
            _atlasNeedsClear = true;
            Array.Clear(_atlasCellMember, 0, _atlasCellMember.Length);
            Array.Clear(_cellDrawn, 0, _cellDrawn.Length);
            for (int i = 0; i < MaxCells; i++) ResetCellExtent(i);
            Version++;
        }

        private void Destroy(Member m)
        {
            if (m.Make != null && SynchronizationContext.Current != null)
            {
                m.Make.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } made) { made.DisposeCloth(); DestroyObject(made.Root); }
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            m.Make = null;
            m.GameLoad = null;
            m.Retarget = null;
            m.RetargetTried = false;
            m.MirrorCull.Dispose();
            m.MirrorRevision = -1;
            if (m.Instance != null) { m.Instance.DisposeCloth(); DestroyObject(m.Instance.Root); m.Instance = null; }
            m.Bones = null;
            m.Weapon = null;
            m.Armour = null;
            m.Draws.Clear();
            m.Skins.Clear();
            m.AllBones.Clear();
            m.ExtraBones.Clear();
            m.Follow.Clear();
            m.RetargetFollow.Clear();
            m.Hang = Array.Empty<Transform[]>();
            m.Figure = null;
            m.FitBones = Array.Empty<Transform>();
            m.Body = Array.Empty<BodyCapsule>();
            m.BodyPosed = Array.Empty<PosedCapsule>();
        }

        private void DestroyGear(GearPiece g)
        {
            if (g.Make != null && SynchronizationContext.Current != null)
            {
                g.Make.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } made) { made.DisposeCloth(); DestroyObject(made.Root); }
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            g.Make = null;
            g.BasesLoad = null;
            g.Bases = null;
            g.MirrorCull.Dispose();
            g.MirrorRevision = -1;
            if (g.Instance != null) { g.Instance.DisposeCloth(); DestroyObject(g.Instance.Root); g.Instance = null; }
            g.Draws.Clear();
            g.Skins.Clear();
        }

        /// <summary>Destroys every model, gear instance, render target and the stage (play stopping, the UI going away).</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginContextRendering -= BeforeRendering;
            Application.quitting -= Dispose;
            Hide();
            _cancel.Cancel();
            _cancel.Dispose();
            foreach (var m in _kept.Values) Destroy(m);
            _kept.Clear();
            foreach (var g in _keptGear.Values) DestroyGear(g);
            _keptGear.Clear();
            if (_commands != null) { _commands.Release(); _commands = null; }
            if (_composite != null) { DestroyObject(_composite); _composite = null; }
            if (_stage != null) { DestroyObject(_stage); _stage = null; }
        }

        private static void HideFromWorld()
        {
            if (StateView3D.ClassicCamera is { } world) world.cullingMask &= ~(1 << ShowcaseLayer);
        }

        private static void DestroyObject(Object? obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }

    /// <summary>
    /// Lane B171: pose/render cadence and dirty-cell decision for <see cref="PartyPickerStage"/> (pure, for the tests).
    /// An animated member re-poses whenever its blended clock time moves (every displayed frame at 60-144 fps, never
    /// stepping at the game's 30 Hz: every 3D animation is drawn smooth); it rests while paused or while the clock
    /// holds, and on the compact member strip only the active member animates (the others pose once and stay clean).
    /// </summary>
    public static class PickerCadence
    {
        public static long PoseKey(double seconds) => BitConverter.DoubleToInt64Bits(seconds);

        public static bool ShouldPose(
            bool hasDrawn,
            bool animateOnlyMarked,
            bool isMarked,
            bool paused,
            long lastQuant,
            long curQuant)
        {
            if (!hasDrawn) return true;
            if (paused) return false;
            if (animateOnlyMarked && !isMarked) return false;
            return curQuant != lastQuant;
        }
    }

    /// <summary>Lane B150: frames a posed member from its bones' extent (pure, for the tests).</summary>
    public static class PickerFraming
    {
        /// <summary>Head room above the top bone (hair, raised hands, tall weapons like Brotherhood), as a share of the bones' height.</summary>
        public const float Top = 0.34f;
        /// <summary>Minimum offscreen cell height (pixels) for tiny windows and strip thumbnails.</summary>
        public const int MinCellHeight = 220;
        /// <summary>Upper cell height bound (pixels) covering 4K+ screens without runaway allocations.</summary>
        public const int MaxCellHeight = 1600;
        /// <summary>Fallback share of screen height before layout measures the exact drawn quad height.</summary>
        public const float DefaultCellHeightShare = 0.60f;

        /// <summary>
        /// Lane B426: atlas cell height in physical pixels for the party picker. Meets or exceeds the largest drawn
        /// physical height (<paramref name="drawnHeightPx"/>, cursor-focused card) so chooser models render at native
        /// screen resolution instead of bilinearly upscaling, bounded by <paramref name="maxTextureSize"/> across the
        /// 4×2 atlas grid.
        /// </summary>
        public static int CellHeight(int screenHeight, float drawnHeightPx, int maxTextureSize = 8192)
        {
            int want = drawnHeightPx > 1f
                ? Mathf.CeilToInt(drawnHeightPx)
                : Mathf.CeilToInt(Mathf.Max(0, screenHeight) * DefaultCellHeightShare);
            int maxByWidth = maxTextureSize > 0
                ? Mathf.FloorToInt((maxTextureSize / (float)PartyPickerStage.Columns - PartyPickerStage.Gutter) / PartyPickerStage.StageAspect)
                : MaxCellHeight;
            int maxByHeight = maxTextureSize > 0
                ? maxTextureSize / PartyPickerStage.RowsOfCells - PartyPickerStage.Gutter
                : MaxCellHeight;
            int hi = Mathf.Max(MinCellHeight, Mathf.Min(MaxCellHeight, Mathf.Min(maxByWidth, maxByHeight)));
            return Mathf.Clamp(want, MinCellHeight, hi);
        }
        /// <summary>Room below the lowest bone (the soles &amp; ground contact shadow).</summary>
        public const float Bottom = 0.08f;
        /// <summary>
        /// Review B511: the share of a cell's height where a figure's feet stand when the cell is as tall as a figure needs
        /// (<see cref="Bottom"/>'s room under it): the one floor line of a party's frame, whatever a figure's height.
        /// </summary>
        public const float Feet = Bottom / (1f + Top + Bottom);
        /// <summary>Room each side of the widest bones (hands, equipped gear), as a share of the bones' height.</summary>
        public const float Side = 0.20f;

        /// <summary>
        /// The view's centre (height, across) and half-height for bones spanning <paramref name="lo"/>..<paramref name="hi"/>
        /// up and <paramref name="left"/>..<paramref name="right"/> across, in a cell <paramref name="aspect"/> wide to tall:
        /// tall enough for the figure with head room, and wide enough that an outstretched pose is not cut at the sides.
        /// </summary>
        public static (float CentreY, float CentreX, float HalfHeight) Fit(float lo, float hi, float left, float right, float aspect)
        {
            float h = Math.Max(1e-3f, hi - lo);
            float top = hi + Top * h, bottom = lo - Bottom * h;
            float half = 0.5f * (top - bottom);
            float halfWidth = 0.5f * (right - left) + Side * h;
            if (aspect > 0 && halfWidth / aspect > half) half = halfWidth / aspect;
            // a taller view than the figure keeps the feet on the floor of the cell
            float centreY = bottom + half;
            return (centreY, 0.5f * (left + right), half);
        }

        /// <summary>
        /// Lane B260: how far a member's span [<paramref name="pMin"/>, <paramref name="pMax"/>] overflows its safe
        /// screen edges [<paramref name="safePMin"/>, <paramref name="safePMax"/>] beyond a clean plinth shift of
        /// <paramref name="maxShiftP"/> (0 when the member fits without leaving its plinth).
        /// </summary>
        public static float ScreenOverflow(float pMin, float pMax, float safePMin, float safePMax, float maxShiftP)
        {
            if (!(pMax > pMin) || !(safePMax > safePMin)) return 0f;
            float shift = Math.Max(0f, maxShiftP);
            float overLeft = float.IsFinite(safePMin) ? Math.Max(0f, (safePMin - shift) - pMin) : 0f;
            float overRight = float.IsFinite(safePMax) ? Math.Max(0f, pMax - (safePMax + shift)) : 0f;
            float overSpan = float.IsFinite(safePMin) && float.IsFinite(safePMax)
                ? Math.Max(0f, (pMax - pMin) - (safePMax - safePMin)) : 0f;
            return Math.Max(overSpan, Math.Max(overLeft, overRight));
        }

        /// <summary>
        /// Lane B260: off-axis frustum shift (and scale fallback only if wider than the entire stage cell) so a
        /// member's body+gear horizontal span [<paramref name="pMin"/>, <paramref name="pMax"/>] (in half-height units
        /// from body centre) stays inside [-<paramref name="stageAspect"/>, +<paramref name="stageAspect"/>] with
        /// <paramref name="margin"/> headroom. Keeps shift = 0 and scale = 1 whenever the span already fits.
        /// </summary>
        public static (float CamShift, float Scale) FitCellHorizontal(float pMin, float pMax, float stageAspect,
            float margin = 0.04f)
        {
            if (!(stageAspect > 0f) || !(pMax >= pMin)) return (0f, 1f);
            float limit = Math.Max(0.1f, stageAspect - Math.Max(0f, margin));
            if (pMin >= -limit && pMax <= limit) return (0f, 1f);
            float span = pMax - pMin;
            if (span <= 2f * limit)
            {
                float shift = pMin < -limit ? pMin + limit : pMax - limit;
                return (shift, 1f);
            }
            float scale = span / (2f * limit);
            float centre = 0.5f * (pMin + pMax) / scale;
            return (centre, scale);
        }

        /// <summary>
        /// Lane B260: builds a perspective projection with horizontal off-axis shift <paramref name="camShift"/> (in
        /// half-height units). Reduces identically to <see cref="Matrix4x4.Perspective"/> when <c>camShift == 0</c>.
        /// </summary>
        public static Matrix4x4 OffAxisPerspective(float fovDeg, float aspect, float camShift, float near, float far)
        {
            if (Mathf.Abs(camShift) < 1e-6f) return Matrix4x4.Perspective(fovDeg, aspect, near, far);
            float top = near * Mathf.Tan(fovDeg * 0.5f * Mathf.Deg2Rad);
            return Matrix4x4.Frustum(top * (camShift - aspect), top * (camShift + aspect), -top, top, near, far);
        }

        /// <summary>
        /// Lane B426: minimum camera pull-back scale (&gt;= 1) so a member's horizontal body+gear span
        /// [<paramref name="pMin"/>, <paramref name="pMax"/>] fits inside the safe screen edges
        /// [<paramref name="safePMin"/>, <paramref name="safePMax"/>] within a clean plinth shift of
        /// <paramref name="maxShiftP"/>, without turning the member away from the camera.
        /// </summary>
        public static float FitScreenScale(float pMin, float pMax, float safePMin, float safePMax, float maxShiftP)
        {
            if (!(pMax > pMin) || !(safePMax > safePMin)) return 1f;
            float shift = Math.Max(0f, maxShiftP);
            float scale = 1f;
            if (float.IsFinite(safePMin) && pMin < safePMin - shift)
            {
                float allow = shift - safePMin;
                if (allow > 1e-3f) scale = Math.Max(scale, -pMin / allow);
            }
            if (float.IsFinite(safePMax) && pMax > safePMax + shift)
            {
                float allow = safePMax + shift;
                if (allow > 1e-3f) scale = Math.Max(scale, pMax / allow);
            }
            if (float.IsFinite(safePMin) && float.IsFinite(safePMax))
            {
                float safeSpan = safePMax - safePMin;
                if (safeSpan > 1e-3f) scale = Math.Max(scale, (pMax - pMin) / safeSpan);
            }
            return scale;
        }

        /// <summary>
        /// Lane B426: per-character camera yaw offset (degrees around +Y) in the party picker stage. Every party
        /// member uses the same camera-facing semicircle arc with no character-specific turn away from the lens.
        /// </summary>
        public static float CharacterYawOffset(string? gameModel) => 0f;

        /// <summary>
        /// Lane B382: per-character camera pitch offset in the party picker stage. Elevates the camera slightly (+0.10,
        /// gentle downward angle) for FFX-2 Rikku (x2_c026 / x2_c202) so her Thief outfit reads modest with no low angle.
        /// </summary>
        public static float CharacterPitchOffset(string? gameModel, string? visualModel) =>
            (string.Equals(visualModel, "x2_c026", StringComparison.OrdinalIgnoreCase)
                || string.Equals(visualModel, "x2_c202", StringComparison.OrdinalIgnoreCase))
                ? 0.10f : 0f;

        /// <summary>
        /// Lane B260: places an overflow model quad so the member's body stays centred on its card whenever its
        /// body+gear span [<paramref name="pMin"/>, <paramref name="pMax"/>] fits inside
        /// [<paramref name="safeLeft"/>, <paramref name="safeRight"/>], and shifts only cards whose gear would cross a
        /// safe screen edge by the exact distance needed to bring them inside. Compensates for off-axis
        /// <paramref name="camShift"/> so unclamped bodies keep their exact pixel position.
        /// </summary>
        public static Rect PlaceOverflowQuad(Rect elemRect, float stageAspect, float pMin, float pMax, float camShift,
            float safeLeft, float safeRight)
        {
            float h = elemRect.height;
            float halfH = 0.5f * h;
            float cardCenterX = elemRect.x + 0.5f * elemRect.width;
            float shiftX = 0f;
            if (pMax > pMin && safeRight > safeLeft)
            {
                float contentLeft = cardCenterX + pMin * halfH;
                float contentRight = cardCenterX + pMax * halfH;
                float contentSpan = contentRight - contentLeft;
                float safeSpan = safeRight - safeLeft;
                if (contentLeft < safeLeft || contentRight > safeRight)
                {
                    if (contentSpan <= safeSpan)
                    {
                        if (contentLeft < safeLeft) shiftX = safeLeft - contentLeft;
                        else if (contentRight > safeRight) shiftX = safeRight - contentRight;
                    }
                    else
                    {
                        shiftX = 0.5f * (safeLeft + safeRight) - 0.5f * (contentLeft + contentRight);
                    }
                }
            }
            float quadW = h * stageAspect;
            float quadCenterX = cardCenterX + shiftX + camShift * halfH;
            return new Rect(quadCenterX - 0.5f * quadW, elemRect.yMax - h, quadW, h);
        }
    }
}
