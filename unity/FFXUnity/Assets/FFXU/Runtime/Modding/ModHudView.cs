// FFXU (lane B320, boss-bars / API 14): retained UI Toolkit GPU-mesh + SDF label HUD renderer.
// Renders all API 14 ffxu.draw elements in one batched vector mesh + optional frosted-glass pass + pooled SDF labels,
// driven by real-time host animations with zero per-frame heap allocations once elements exist.
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    public sealed partial class ModHudView
    {
        public delegate bool SmoothedHeadProvider(int battler, float canvasW, float canvasH, out float x, out float y, out float depth);
        internal SmoothedHeadProvider SmoothedHead;
        private const int MaxVerts = 24000;
        private const int MaxIndices = 48000;
        private const int MaxBackVerts = 4096;
        private const int MaxBackIndices = 8192;
        private const int MaxGlassVerts = 256;
        private const int MaxGlassIndices = 512;
        private const int MaxFrontVerts = 6144;
        private const int MaxFrontIndices = 12288;
        private const int MaxFollowInputs = 16;
        private const int MaxChannelsPerGroup = 8;
        private const int MaxPooledLabels = 256;
        private static readonly string[] OverkillLetters = { "O", "V", "E", "R", "K", "I", "L", "L" };
        // Cinzel Bold glyph advances (in em) so per-letter OVERKILL spacing matches the font's Roman proportions.
        private static readonly float[] OverkillLetterEm = { 0.84f, 0.68f, 0.58f, 0.67f, 0.68f, 0.35f, 0.56f, 0.56f };

        // Herald palette constants
        private const uint ColGold = 0xF3B53A, ColCrimson = 0xE0304E, ColRim = 0x8E93B4, ColRimDead = 0x6E7186;
        private const uint ColTrack = 0x05070B, ColRimFill = 0x020309, ColFrost = 0xDDE6FF;
        private const uint ColChipTop = 0xFFE2A0, ColChipMid = 0xF08A30, ColChipBot = 0x9A3410;
        private const uint ColInk = 0xF4F5F9, ColDeadText = 0x9AA4B4, ColHeal = 0x7EF7D6;

        private sealed class GroupState
        {
            internal ModHudGroup Model;
            internal GroupState Parent;
            internal readonly HudFadeAnim Fade = new HudFadeAnim();
            internal Rect DrawnRect, EasedRect;
            internal bool HasEased, Shown, EverShown;
            internal float FollowOffset, FollowOffsetX, LastHeadX, LastHeadY, LastDepth;
            internal bool FollowPlaced, HasLastHead;
            internal float FollowAlpha = 1f;
            internal double ShakeStart = double.NegativeInfinity;
            internal int SeenShakeSeq;
            internal double SwapStart = double.NegativeInfinity;
            internal int SeenSwapSeq;
            internal float ShakeDx, ShakeDy;
            internal float Alpha;
            internal float Scale = 1f;
            internal readonly List<ModHudBar> Bars = new List<ModHudBar>();
            internal readonly List<ModHudPlate> Plates = new List<ModHudPlate>();
            internal readonly List<ModHudText> Texts = new List<ModHudText>();
            internal readonly Dictionary<string, HudFloatChannel> Channels = new Dictionary<string, HudFloatChannel>(StringComparer.Ordinal);
        }

        private sealed class BarState
        {
            internal ModHudBar Model;
            internal readonly HudBarAnim Anim = new HudBarAnim();
            internal readonly HudPhaseAnim Phase = new HudPhaseAnim();
            internal int SeenRefillSeq, SeenShatterSeq, SeenSnapSeq, SeenStage = -1;
            internal float LastFill = 1f;
            internal HudBarFrame Frame;
        }

        private sealed class PlateState
        {
            internal ModHudPlate Model;
            internal readonly HudBarAnim Anim = new HudBarAnim();
            internal readonly HudBarAnim OdAnim = new HudBarAnim();
            internal int SeenSnapSeq;
            internal float FullFactor = 1f;
            internal bool FullSeen;
            internal HudBarFrame Frame;
            internal HudBarFrame OdFrame;
            internal int CachedHpVal = int.MinValue, CachedMaxVal = int.MinValue;
            internal string CachedHpStr, CachedMaxStr;
            internal string CachedUpperSrc, CachedUpper;
            internal int CachedFitMaxVal = int.MinValue;
            internal string CachedFitMaxStr;
        }

        private const int MaxGradSlices = 14;

        private sealed class TextState
        {
            internal ModHudText Model;
            internal double PhaseStart = double.NegativeInfinity;
            internal int SeenPhaseSeq;
            internal int CachedCountVal = int.MinValue;
            internal string CachedCountStr;
            internal string CachedUpperSrc, CachedUpper;
            internal float MeasuredWidth;
            internal float SuffixMeasuredWidth;
            // Lane B494: the watermark warm-up's cached upper- and lower-case forms of the text
            internal string WarmUpperSrc, WarmUpper, WarmLowerSrc, WarmLower;
            // Lane B494: the watermark text and font its label was prepared for (or, under --no-watermark-prepare, whose
            // preparation was skipped), whether the probe of its first real draw ran, and the warm-up tick it was last
            // placed on
            internal string PreparedSrc, PreparedFont;
            internal bool PreparedUpper, PreparedDrawn;
            // Lane B521 (items 2, 6): the count a count-watermark was prepared for; the warm text's flag.
            internal int PreparedCount = int.MinValue;
            internal bool WarmDone;
            internal int WarmGen;
            internal string WarmDoneFont, WarmDoneText;
            internal bool WarmDoneCount;
            internal int WmPlacedTick = -1;
            // Lane B494 (its review): the pooled label made for this word by its preparation, which its draws take
            internal PooledLabel PreparedLabel;
        }

        private sealed class GradSlice
        {
            internal VisualElement Clip;
            internal Label Label;
            internal int Top = -1, Height = -1, Width = -1;
            internal uint Color = uint.MaxValue;
            internal bool MetricsReady;
        }

        private sealed class PooledLabel
        {
            internal VisualElement Container;
            internal Label Stroke;
            internal Label Fill;
            internal VisualElement GradWrap;
            internal readonly List<GradSlice> Slices = new List<GradSlice>();
            internal Label[] WatermarkCopies;
            // Lane B429: the blur filter's sigma on Container while this label is a watermark (-1 while none is set)
            internal float FilterSigma = -1f;
            // Lane B429: the container's own box while it carries the filter (UI Toolkit skips the filter on an element
            // with no size, and the container's children are all absolutely placed, so it is 0x0 unless sized; -1 = auto)
            internal float BoxW = -1f, BoxH = -1f;
            internal float BoxPad; // lane B491: a watermark's box inset (its ring and shadow); 0 for any other label
            internal string Text, Font;
            internal float Size = -1f, Ls = float.NaN, Opacity = -1f, ScaleX = 1f, ScaleY = 1f;
            internal float Tx = float.NaN, Ty = float.NaN, MaxW = -1f;
            internal float GradLineH = -1f, GradWidth = -1f;
            internal uint Color = uint.MaxValue, ColorMid = uint.MaxValue, ColorLow = uint.MaxValue, ColorBot = uint.MaxValue;
            internal bool HasGrad, Outline, Watermark, Used;
            internal int Align = -1;
            internal float OutlineWidth = -1f;
            internal float StrokeSize = -1f;
            internal float HaloRadius = -1f;
            internal uint HaloColor = uint.MaxValue;
            // Lane B494 (its review): the watermark word whose label this is (prepared for it, or being drawn on it);
            // null for any other label. Left to that word unless nothing else is free.
            internal TextState ReservedFor;
        }

        private sealed class HudOverlayCanvas : VisualElement
        {
            internal readonly Vertex[] Verts = new Vertex[MaxFrontVerts];
            internal readonly ushort[] Indices = new ushort[MaxFrontIndices];
            internal int VertCount, IndexCount;

            internal HudOverlayCanvas()
            {
                name = "mod-hud-front-canvas";
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
                generateVisualContent += OnGenerate;
            }

            internal new void Clear() { VertCount = 0; IndexCount = 0; }

            private void OnGenerate(MeshGenerationContext ctx)
            {
                if (VertCount > 0 && IndexCount > 0)
                {
                    var m = ctx.Allocate(VertCount, IndexCount);
                    for (int i = 0; i < VertCount; i++) m.SetNextVertex(Verts[i]);
                    for (int i = 0; i < IndexCount; i++) m.SetNextIndex(Indices[i]);
                }
            }
        }

        private sealed class HudMeshCanvas : VisualElement
        {
            internal readonly Vertex[] BackVerts = new Vertex[MaxBackVerts];
            internal readonly ushort[] BackIndices = new ushort[MaxBackIndices];
            internal int BackVertCount, BackIndexCount;

            internal readonly Vertex[] GlassVerts = new Vertex[MaxGlassVerts];
            internal readonly ushort[] GlassIndices = new ushort[MaxGlassIndices];
            internal int GlassVertCount, GlassIndexCount;
            internal Texture GlassTex;

            internal readonly Vertex[] Verts = new Vertex[MaxVerts];
            internal readonly ushort[] Indices = new ushort[MaxIndices];
            internal int VertCount, IndexCount;

            internal bool EmitBack;

            internal HudMeshCanvas()
            {
                name = "mod-hud-canvas";
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
                generateVisualContent += OnGenerate;
            }

            internal new void Clear()
            {
                BackVertCount = 0;
                BackIndexCount = 0;
                GlassVertCount = 0;
                GlassIndexCount = 0;
                GlassTex = null;
                VertCount = 0;
                IndexCount = 0;
                EmitBack = false;
            }

            private void OnGenerate(MeshGenerationContext ctx)
            {
                // Layer 1: backdrops behind frosted glass (feathered scrim, outer halos, black outer blade frames)
                if (BackVertCount > 0 && BackIndexCount > 0)
                {
                    var m = ctx.Allocate(BackVertCount, BackIndexCount);
                    for (int i = 0; i < BackVertCount; i++) m.SetNextVertex(BackVerts[i]);
                    for (int i = 0; i < BackIndexCount; i++) m.SetNextIndex(BackIndices[i]);
                }
                // Layer 2: live blurred scene clipped strictly to inner glass blade polygons
                if (GlassVertCount > 0 && GlassIndexCount > 0 && LivePicture.Live(GlassTex)) // lane B471: through the one door
                {
                    var m = ctx.Allocate(GlassVertCount, GlassIndexCount, GlassTex);
                    for (int i = 0; i < GlassVertCount; i++) m.SetNextVertex(GlassVerts[i]);
                    for (int i = 0; i < GlassIndexCount; i++) m.SetNextIndex(GlassIndices[i]);
                }
                // Layer 3: translucent frost wash, frost sheen, clipped chip/sparks/fills, ticks, rim strokes, gems, plates, flourishes
                if (VertCount > 0 && IndexCount > 0)
                {
                    var m = ctx.Allocate(VertCount, IndexCount);
                    for (int i = 0; i < VertCount; i++) m.SetNextVertex(Verts[i]);
                    for (int i = 0; i < IndexCount; i++) m.SetNextIndex(Indices[i]);
                }
            }
        }

        private readonly ModHost _host;
        private readonly Dictionary<ModHudGroup, GroupState> _groups = new Dictionary<ModHudGroup, GroupState>();
        private readonly Dictionary<ModHudBar, BarState> _bars = new Dictionary<ModHudBar, BarState>();
        private readonly Dictionary<ModHudPlate, PlateState> _plates = new Dictionary<ModHudPlate, PlateState>();
        private readonly Dictionary<ModHudText, TextState> _texts = new Dictionary<ModHudText, TextState>();
        private readonly Dictionary<string, GroupState> _groupsByKey = new Dictionary<string, GroupState>(StringComparer.Ordinal);
        private readonly List<ModHudGroup> _goneGroups = new List<ModHudGroup>();
        private readonly List<ModHudBar> _goneBars = new List<ModHudBar>();
        private readonly List<ModHudPlate> _gonePlates = new List<ModHudPlate>();
        private readonly List<ModHudText> _goneTexts = new List<ModHudText>();
        private readonly List<PooledLabel> _labels = new List<PooledLabel>(64);
        private readonly List<PooledLabel> _underLabels = new List<PooledLabel>(16);
        private readonly HudDetachedFloatPool _detached = new HudDetachedFloatPool();
        private readonly List<HudKeepOut> _hudKeepOuts = new List<HudKeepOut>(32);
        private readonly HudKeepOut[] _hudKeepOutArr = new HudKeepOut[32];
        private readonly HudFollowLayout.Input[] _followIn = new HudFollowLayout.Input[MaxFollowInputs];
        private readonly HudFollowLayout.Output[] _followOut = new HudFollowLayout.Output[MaxFollowInputs];
        private readonly GroupState[] _followGroups = new GroupState[MaxFollowInputs];
        private readonly int[] _floatCachedVals = new int[32];
        private readonly string[] _floatCachedStrs = new string[32];
        private readonly float[] _wordGx = new float[8];

        // Reusable polygon scratch buffers (zero per-frame alloc)
        private readonly Vector2[] _polyA = new Vector2[16];
        private readonly Vector2[] _polyB = new Vector2[16];
        private readonly Vector2[] _polyC = new Vector2[16];
        private readonly Vector2[] _polyD = new Vector2[16];
        private readonly Vector2[] _polyE = new Vector2[16];
        private readonly Vector2[] _curvePts = new Vector2[32];
        private readonly Vector2[] _ringPts = new Vector2[50];

        private VisualElement _rootLayer, _underLabelLayer, _labelLayer;
        private HudMeshCanvas _canvas;
        private HudOverlayCanvas _frontCanvas;
        private int _hudVersion = -1;
        private long _lastFloatSeq;
        private double _lastWallNow = double.NaN;
        private double _animNow;
        private bool _wasBattle;
        private bool _overResults; // lane B478: the layer sits over the battle results for a word still playing
        private int _lastMap = -1;
        private float _canvasW, _canvasH;
        private bool _canvasHadContent, _frontHadContent;

        public double AnimNow => _animNow;

        /// <summary>Lane B478, for the EditMode tests: the view's own layer on the game UI root.</summary>
        public VisualElement RootLayerForTest => _rootLayer;

        internal int ShownGroups { get; private set; }
        internal int ShownBars { get; private set; }
        internal int ShownPlates { get; private set; }

        public ModHudView(ModHost host) => _host = host;

        // Lane B521 (item 1): Attach split so a test can re-attach. FindHudRoot finds the live document's safe area;
        // BuildLayers builds the view's layers on a root.
        private bool FindHudRoot(out VisualElement root, out VisualElement safeArea)
        {
            root = null; safeArea = null;
            if (Ui.Instance is not { } ui || ui.GetComponent<UIDocument>() is not { } doc || doc.rootVisualElement is not { } r) return false;
            if (ui.SafeArea is not { } sa || r.IndexOf(sa) < 0) return false;
            root = r; safeArea = sa;
            return true;
        }

        private void BuildLayers(VisualElement parent)
        {
            _rootLayer?.RemoveFromHierarchy();
            _rootLayer = new VisualElement { name = "mod-hud-root", pickingMode = PickingMode.Ignore };
            _rootLayer.style.position = Position.Absolute;
            _rootLayer.style.left = 0; _rootLayer.style.top = 0; _rootLayer.style.right = 0; _rootLayer.style.bottom = 0;
            _canvas = new HudMeshCanvas();
            _rootLayer.Add(_canvas);
            _underLabelLayer = new VisualElement { name = "mod-hud-under-labels", pickingMode = PickingMode.Ignore };
            _underLabelLayer.style.position = Position.Absolute;
            _underLabelLayer.style.left = 0; _underLabelLayer.style.top = 0; _underLabelLayer.style.right = 0; _underLabelLayer.style.bottom = 0;
            _rootLayer.Add(_underLabelLayer);
            AttachBadgeLayer();
            _labelLayer = new VisualElement { name = "mod-hud-labels", pickingMode = PickingMode.Ignore };
            _labelLayer.style.position = Position.Absolute;
            _labelLayer.style.left = 0; _labelLayer.style.top = 0; _labelLayer.style.right = 0; _labelLayer.style.bottom = 0;
            _rootLayer.Add(_labelLayer);
            _frontCanvas = new HudOverlayCanvas();
            _rootLayer.Add(_frontCanvas);
            if (parent != null) parent.Add(_rootLayer);
            _labels.Clear();
            _underLabels.Clear();
            // Lane B494 (its review): the pools are new, so no word has a prepared label any more: each is prepared
            // again before it next shows
            foreach (var pair in _texts)
            {
                pair.Value.PreparedLabel = null;
                pair.Value.PreparedSrc = null;
            }
            _hudVersion = -1;
        }

        /// <summary>The view's layer is in a panel: the document it was built under is still alive.</summary>
        private bool Attached => _rootLayer != null && _rootLayer.panel != null;

        private bool Attach()
        {
            if (Attached) return true;
            return FindHudRoot(out var root, out _) && AttachTo(root);
        }

        // Lane B521 (item 1), its review: the player's attach once the root is known. The layers are built again and put
        // under the game's UI. Attach comes here with the live document's root and the test seam (ReattachForTest) with
        // one of its own: the two differ in that lookup only.
        private bool AttachTo(VisualElement root)
        {
            BuildLayers(null);
            UiOrder.AddUnderGameUi(root, _rootLayer);
            _overResults = false; // lane B478: a layer built here is under the game's UI; a word still playing asks for the results again
            return true;
        }

        /// <summary>
        /// Lane B521 (item 1): the player's attach (<see cref="Attach"/>) on a root the test gives. While the view's
        /// layer is still in a panel it builds nothing, as in the player; once its panel is gone (the document was
        /// rebuilt) the next call builds the layers again under this root.
        /// </summary>
        public bool ReattachForTest(VisualElement root)
        {
            if (Attached) return true;
            return AttachTo(root);
        }

        private double AdvanceClock(double wallNow, bool paused, out double dt)
        {
            if (double.IsNaN(_lastWallNow))
            {
                _lastWallNow = wallNow;
                _animNow = wallNow;
                dt = 0.0;
                return _animNow;
            }
            double rawDt = Math.Max(0.0, Math.Min(0.25, wallNow - _lastWallNow));
            _lastWallNow = wallNow;
            if (paused)
            {
                dt = 0.0;
                return _animNow;
            }
            dt = rawDt;
            _animNow += rawDt;
            return _animNow;
        }

        private static bool IsBattleOnly(ModShow show) =>
            (show & ModShow.Battle) != 0 && (show & (ModShow.Field | ModShow.Menus)) == 0;

        private void HandleTransitions(bool battle, int map, bool battleStarted = false)
        {
            bool leftBattle = _wasBattle && !battle;
            bool mapChanged = _lastMap >= 0 && map > 0 && map != _lastMap;
            // Lane B478: a word outlives its battle (the last capture is worded as the battle ends, and plays on over
            // the results); it goes when another battle begins or the room changes. Lane B472: a battle's start is
            // also one the view never saw begin (no frame out of battle reached it)
            bool battleBegan = (battle && !_wasBattle) || battleStarted;
            _wasBattle = battle;
            if (map > 0) _lastMap = map;
            if (battleBegan || mapChanged) ClearFloatWords();
            // lane B472: a battle's start clears the rest too (a pooled float of the last battle must not show in this
            // one, with or without a frame between the two)
            if (!leftBattle && !mapChanged && !battleStarted) return;
            ClearBattleFloats();
        }

        /// <summary>
        /// Lane B472: every pooled battle float goes: the detached ones and the channels of the battle-only groups
        /// (those kept for their floats too). The words are not here: a word outlives its battle (lane B478), until
        /// another begins or the room changes.
        /// </summary>
        private void ClearBattleFloats()
        {
            _detached.ClearBattleOnly();
            foreach (var gs in _groups.Values)
            {
                if (IsBattleOnly(gs.Model.Show))
                {
                    gs.Fade.Reset();
                    gs.EverShown = false;
                    gs.Alpha = 0f;
                    gs.Shown = false;
                    gs.FollowPlaced = false;
                    gs.FollowOffset = 0f;
                    gs.FollowOffsetX = 0f;
                    gs.HasLastHead = false;
                    gs.Channels.Clear();
                }
            }
        }

        /// <summary>
        /// Lane B478: while a word plays on after its battle, the view's layer sits just over the battle results'
        /// backdrop (the results' glass paints over everything under the game's UI tier), and goes back under the
        /// game's UI when none is left. The backdrop comes up a few frames after the battle's flag, so it is asked
        /// for until it is there; nothing moves on the other frames. While the layer is there only words are drawn (the
        /// lane's review): the rest of a mod's HUD would show over the results' glass for the word's last moments, and
        /// drop back under it when the word ended.
        /// </summary>
        private void PlaceWordsLayer(bool battle)
        {
            bool over = !battle && _liveWords > 0;
            if (over && !_overResults) _overResults = UiOrder.PlaceOverResults(_rootLayer);
            else if (!over && _overResults)
            {
                _overResults = false;
                UiOrder.PlaceUnderGameUi(_rootLayer);
            }
        }

        /// <summary>
        /// Lane B472: another monster took enemy slot <paramref name="battler"/> (or a fallen one stands again): the
        /// floats that followed it go: the live ones of its groups, the detached ones and its words.
        /// </summary>
        public void BattlerReplaced(int battler)
        {
            foreach (var gs in _groups.Values)
                if (gs.Model.Follow == battler) gs.Channels.Clear();
            _detached.ClearFollow(battler);
            ClearBattlerWords(battler);
        }

        internal void Tick(Snapshot s, bool hidden, bool battle, bool gameMenu, double now, bool paused = false, ModWindows windows = null,
            bool battleStarted = false)
        {
            if (!Attach()) return;
            HandleTransitions(battle, s.World.Map, battleStarted);
            PlaceWordsLayer(battle);
            double animNow = AdvanceClock(now, paused, out double dt);
            bool modelsDirty = _hudVersion != _host.HudVersion;
            if (modelsDirty) SyncAddModels();
            WarmWatermarkFonts(); // lane B494: before anything is placed, a few glyphs per frame

            _canvasW = _rootLayer.layout.width;
            _canvasH = _rootLayer.layout.height;
            if (!float.IsFinite(_canvasW) || !float.IsFinite(_canvasH) || _canvasW <= 1f || _canvasH <= 1f)
            {
                if (_rootLayer.parent != null)
                {
                    _canvasW = _rootLayer.parent.layout.width;
                    _canvasH = _rootLayer.parent.layout.height;
                }
            }
            if (!float.IsFinite(_canvasW) || !float.IsFinite(_canvasH) || _canvasW <= 1f || _canvasH <= 1f)
            {
                float ps = Ui.Instance != null ? Ui.Instance.CurrentPanelScale : 1f;
                if (!float.IsFinite(ps) || ps <= 0.01f) ps = 1f;
                _canvasW = Screen.width / ps;
                _canvasH = Screen.height / ps;
            }
            if (!float.IsFinite(_canvasW) || !float.IsFinite(_canvasH) || _canvasW <= 1f || _canvasH <= 1f) return;

            ConsumeFloats(animNow, battle);
            ConsumeFloatWords(animNow, battle); // lane B412 (API 32): words mods queued since the last frame
            if (modelsDirty) DetachAndRemoveGoneModels(animNow, battle);
            PruneDetached(animNow);

            _canvas.Clear();
            _frontCanvas.Clear();
            for (int i = 0; i < _labels.Count; i++) _labels[i].Used = false;
            for (int i = 0; i < _underLabels.Count; i++) _underLabels[i].Used = false;
            BeginBadgeFrame();

            if (paused && hidden)
            {
                for (int i = 0; i < _labels.Count; i++)
                    if (_labels[i].Container.style.display != DisplayStyle.None)
                        _labels[i].Container.style.display = DisplayStyle.None;
                for (int i = 0; i < _underLabels.Count; i++)
                    if (_underLabels[i].Container.style.display != DisplayStyle.None)
                        _underLabels[i].Container.style.display = DisplayStyle.None;
                HideUnusedBadgeIcons();
                HudGlassBackdrop.EndFrameCheck();
                ShownGroups = 0;
                ShownBars = 0;
                ShownPlates = 0;
                ShownBadges = 0;
                if (_canvasHadContent) { _canvas.MarkDirtyRepaint(); _canvasHadContent = false; }
                if (_frontHadContent) { _frontCanvas.MarkDirtyRepaint(); _frontHadContent = false; }
                return;
            }

            float scale = Mathf.Max(0.35f, _canvasH / 1080f);
            bool anyGlass = false;
            bool hasBossBand = false;
            Rect bossBand = default;

            // Collect live directional HUD keep-outs (battle HUD chrome + top-left FPS/boosters + anchored mod windows; zero alloc)
            _hudKeepOuts.Clear();
            HudAvoidance.CollectChromeKeepOuts(_rootLayer, battle, includeMinimap: false, _hudKeepOuts);
            windows?.CollectAnchoredKeepOuts(_rootLayer, _hudKeepOuts);
            int hudCount = Math.Min(_hudKeepOuts.Count, _hudKeepOutArr.Length);
            for (int i = 0; i < hudCount; i++) _hudKeepOutArr[i] = _hudKeepOuts[i];

            // Pass 1: evaluate fades, triggers, and screen-anchored groups (including boss band)
            int shownGroups = 0, shownBars = 0, shownPlates = 0;
            int followCount = 0;
            // Lane B478 (its review): while the layer sits over the results for a word still playing, only words are drawn
            bool wordsOnly = _overResults;
            var groups = _host.HudGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (!_groups.TryGetValue(g, out var gs)) continue;
                gs.Scale = scale;
                gs.Shown = false;
                if (wordsOnly) { gs.FollowPlaced = false; continue; }
                bool showPlace = !hidden && Wanted(g.Show, battle, gameMenu);
                double keep = g.KeepForFloats ? MaxChannelRemainingWithChildren(gs, animNow) : 0.0;
                bool wantShow = HudFadeAnim.ShouldHold(showPlace, g.Visible, hidden, g.KeepForFloats, keep, gs.EverShown);
                gs.Alpha = gs.Fade.Update(wantShow, g.Ending || !showPlace || !g.Visible, animNow, g.FadeDuration, g.HoldDuration, keep);
                if (gs.Alpha > 0.002f) gs.EverShown = true;
                if (g.ShakeSeq != gs.SeenShakeSeq) { gs.SeenShakeSeq = g.ShakeSeq; gs.ShakeStart = animNow; }
                if (g.SwapSeq != gs.SeenSwapSeq) { gs.SeenSwapSeq = g.SwapSeq; gs.SwapStart = animNow; }
                ComputeShake(gs, animNow);

                if (gs.Alpha <= 0.002f) { gs.FollowPlaced = false; gs.FollowOffset = 0f; gs.FollowOffsetX = 0f; continue; }

                if (g.Follow >= 0)
                {
                    bool projected = TryProjectBattler(g.Follow, out float hx, out float hy, out float depth);
                    if (projected)
                    {
                        gs.LastHeadX = hx;
                        gs.LastHeadY = hy;
                        gs.LastDepth = depth;
                        gs.HasLastHead = true;
                    }
                    else if (gs.HasLastHead && (g.Ending || keep > 0.0))
                    {
                        // Keep a dying/dead fiend pinned at its last head point so its kill/overkill float plays out cleanly.
                        hx = gs.LastHeadX;
                        hy = gs.LastHeadY;
                        depth = gs.LastDepth;
                        projected = true;
                    }
                    if (followCount < MaxFollowInputs && projected)
                    {
                        float w = g.Width * scale, h = g.Height * scale;
                        if (gs.Plates.Count > 0 && _plates.TryGetValue(gs.Plates[0], out var ps))
                        {
                            StepPlateExpansion(ps, dt);
                            float fullW = FollowFullWidth(ps, scale);
                            float compactW = ps.Model.CompactWidth > 0f ? ps.Model.CompactWidth : 112f;
                            w = (compactW + (fullW - compactW) * ps.FullFactor) * scale;
                            h = ps.Model.Height * scale;
                        }
                        MeasureBadgeRowReserve(g.Follow, ActiveShow(battle, gameMenu), scale, out float badgeReserve, out float badgeSpanW);
                        _followGroups[followCount] = gs;
                        _followIn[followCount] = new HudFollowLayout.Input
                        {
                            Slot = followCount,
                            HeadX = hx + g.X * scale,
                            HeadY = hy + g.Y * scale,
                            Width = w,
                            Height = h,
                            Depth = depth,
                            PrevOffset = gs.FollowOffset,
                            PrevOffsetX = gs.FollowOffsetX,
                            WasPlaced = gs.FollowPlaced,
                            AvoidHud = g.AvoidHud,
                            HasAvoidHud = true,
                            TopReserve = badgeReserve,
                            MinSpanWidth = badgeSpanW,
                        };
                        followCount++;
                    }
                    else
                    {
                        gs.FollowPlaced = false;
                    }
                    continue;
                }

                // Screen-anchored or child group
                Rect target = PlaceAnchoredGroup(gs, scale, dt);
                if (g.SlideDuration > 0.001f && gs.HasEased && Math.Abs(gs.EasedRect.y - target.y) < 1f && target.width >= gs.EasedRect.width - 0.5f)
                {
                    float k = 1f - Mathf.Exp(-(float)(dt * 4.60517 / g.SlideDuration));
                    gs.EasedRect = new Rect(
                        Mathf.Lerp(gs.EasedRect.x, target.x, k),
                        Mathf.Lerp(gs.EasedRect.y, target.y, k),
                        Mathf.Lerp(gs.EasedRect.width, target.width, k),
                        Mathf.Lerp(gs.EasedRect.height, target.height, k));
                }
                else
                {
                    gs.EasedRect = target;
                    gs.HasEased = true;
                }
                gs.DrawnRect = new Rect(gs.EasedRect.x + gs.ShakeDx, gs.EasedRect.y + gs.ShakeDy, gs.EasedRect.width, gs.EasedRect.height);
                gs.Shown = true;
                shownGroups++;
                if (g.IsBossBand)
                {
                    var b = new Rect(gs.DrawnRect.xMin, gs.DrawnRect.yMin - 4f * scale, gs.DrawnRect.width, gs.DrawnRect.height + 8f * scale);
                    bossBand = hasBossBand ? Union(bossBand, b) : b;
                    hasBossBand = true;
                }
            }

            // Pass 2: place battler-following groups (fiend plates) with depth sort, overlap stacking, HUD & boss-band avoidance
            if (followCount > 0)
            {
                var firstG = _followGroups[0].Model;
                float motion = HudFollowLayout.EaseAlpha(dt);
                int placed = HudFollowLayout.Place(_followIn, followCount,
                    new ReadOnlySpan<HudKeepOut>(_hudKeepOutArr, 0, hudCount), hasBossBand, bossBand,
                    _canvasW, _canvasH, firstG.Gap * scale, 8f * scale, firstG.Overlap, firstG.AvoidHud, firstG.HudFadeAlpha,
                    motion, _followOut);
                for (int i = 0; i < followCount; i++) _followGroups[i].FollowPlaced = false;
                for (int i = 0; i < placed; i++)
                {
                    var o = _followOut[i];
                    var gs = _followGroups[o.Slot];
                    gs.DrawnRect = o.Rect;
                    gs.FollowOffset = o.Offset;
                    gs.FollowOffsetX = o.OffsetX;
                    gs.FollowPlaced = true;
                    gs.FollowAlpha = o.Alpha;
                    gs.Shown = true;
                    shownGroups++;
                }
                // Draw back-to-front (furthest first)
                for (int i = placed - 1; i >= 0; i--)
                {
                    var gs = _followGroups[_followOut[i].Slot];
                    DrawGroup(gs, animNow, dt, gs.Alpha * gs.FollowAlpha, ref anyGlass, ref shownBars, ref shownPlates);
                    PrepareWatermarkLabel(gs);
                }
            }

            // Pass 3: draw screen-anchored groups in creation order
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (g.Follow >= 0 || !_groups.TryGetValue(g, out var gs) || !gs.Shown) continue;
                DrawGroup(gs, animNow, dt, gs.Alpha, ref anyGlass, ref shownBars, ref shownPlates);
                PrepareWatermarkLabel(gs);
            }

            // Pass 3b (lane B375): draw per-battler over-head badge rows above their bars (or smoothed heads)
            DrawBadgeRows(battle, gameMenu, hidden || wordsOnly, scale, animNow, dt, hasBossBand, bossBand, hudCount);

            // Pass 3c (lane B412): float words over their battlers (their ring is on the canvas, their net over the labels)
            DrawFloatWords(hidden, scale, animNow, dt);

            // Pass 4: draw detached floats that outlived removed bars/groups
            if (!hidden && !wordsOnly)
            {
                int detachedCacheIdx = 16;
                for (int i = 0; i < _detached.Capacity; i++)
                {
                    ref var e = ref _detached.At(i);
                    if (!e.Active || e.Channel == null) continue;
                    if (!Wanted(e.Show, battle, gameMenu)) continue;
                    DrawFloatChannel(e.Channel, e.DrawnRect, e.Scale, e.DefAx, e.DefAy, animNow, 1f, ref detachedCacheIdx);
                }
            }

            // Hide unused pooled labels
            for (int i = 0; i < _labels.Count; i++)
            {
                var pl = _labels[i];
                if (!pl.Used && pl.Container.style.display != DisplayStyle.None)
                    pl.Container.style.display = DisplayStyle.None;
            }
            for (int i = 0; i < _underLabels.Count; i++)
            {
                var pl = _underLabels[i];
                if (!pl.Used && pl.Container.style.display != DisplayStyle.None)
                    pl.Container.style.display = DisplayStyle.None;
            }
            HideUnusedBadgeIcons();

            if (anyGlass) HudGlassBackdrop.RequestFrame();
            HudGlassBackdrop.EndFrameCheck();

            ShownGroups = shownGroups;
            ShownBars = shownBars;
            ShownPlates = shownPlates;
            bool hasContent = _canvas.BackVertCount > 0 || _canvas.VertCount > 0 || _canvas.GlassVertCount > 0;
            if (hasContent || _canvasHadContent)
            {
                _canvas.MarkDirtyRepaint();
                _canvasHadContent = hasContent;
            }
            bool frontContent = _frontCanvas.VertCount > 0;
            if (frontContent || _frontHadContent)
            {
                _frontCanvas.MarkDirtyRepaint();
                _frontHadContent = frontContent;
            }
        }

        private void DrawGroup(GroupState gs, double now, double dt, float alpha, ref bool anyGlass, ref int shownBars, ref int shownPlates)
        {
            var g = gs.Model;
            float s = gs.Scale;
            Rect r = gs.DrawnRect;

            // 1. Optional feathered radial dark scrim behind boss bar (emitted behind frosted glass)
            if (g.Scrim && g.ScrimAlpha > 0.001f)
            {
                float cx = r.x + r.width * 0.5f;
                float cy = r.y + g.ScrimCenterY * s;
                float rx = r.width * 0.5f + g.ScrimPadX * s;
                float ry = g.ScrimRadiusY * s;
                _canvas.EmitBack = true;
                DrawScrim(cx, cy, rx, ry, g.ScrimColor, g.ScrimAlpha * alpha);
                _canvas.EmitBack = false;
            }

            // 2. Bars
            for (int i = 0; i < gs.Bars.Count; i++)
            {
                var b = gs.Bars[i];
                if (!b.Visible || !_bars.TryGetValue(b, out var bs)) continue;
                DrawBar(gs, bs, now, alpha, ref anyGlass);
                shownBars++;
            }

            // 3. Plates (helper / fiend / co-boss)
            for (int i = 0; i < gs.Plates.Count; i++)
            {
                var p = gs.Plates[i];
                if (!p.Visible || !_plates.TryGetValue(p, out var ps)) continue;
                if (g.Follow < 0) StepPlateExpansion(ps, dt);
                DrawPlate(gs, ps, now, alpha, ref anyGlass);
                shownPlates++;
            }

            // 4. Texts (watermarks, epithets, titles + flourishes, HP readouts)
            for (int i = 0; i < gs.Texts.Count; i++)
            {
                var t = gs.Texts[i];
                if (!t.Visible || !_texts.TryGetValue(t, out var ts)) continue;
                DrawText(gs, ts, now, alpha);
            }

            // 5. Floating damage / heal / kill / overkill numbers
            if (gs.Channels.Count > 0) DrawFloats(gs, now, alpha);
        }

        // ---- Bar drawing (Herald tapered blade, Overdrive blade, phase gems, chip, sparks, shatter, surge) -----------

        private void DrawBar(GroupState gs, BarState bs, double now, float alpha, ref bool anyGlass)
        {
            var b = bs.Model;
            float s = gs.Scale;
            Rect gr = gs.DrawnRect;

            // Sync triggered sequences
            if (b.SnapSeq != bs.SeenSnapSeq) { bs.SeenSnapSeq = b.SnapSeq; bs.Anim.Snap(b.Value); bs.Phase.Reset(); }
            if (b.ShatterSeq != bs.SeenShatterSeq) { bs.SeenShatterSeq = b.ShatterSeq; bs.Phase.TriggerShatter(bs.LastFill, now); }
            if (b.RefillSeq != bs.SeenRefillSeq)
            {
                bs.SeenRefillSeq = b.RefillSeq;
                int prev = bs.SeenStage > 0 ? bs.SeenStage : Math.Max(1, b.Stage - 1);
                bs.Phase.TriggerPhase(prev, b.Stage, b.RefillToFinal, bs.LastFill, now);
                bs.Anim.StartRefill(b.Value, now);
            }
            bs.SeenStage = b.Stage;

            if (!b.HideFill)
            {
                bs.Frame = bs.Anim.Update(b.Value, now, b.ChipEnabled, b.ChipHold, b.ChipDrain, b.HealDuration, b.SmoothRise, b.SmoothFall);
                if (bs.Frame.Fill > 0f) bs.LastFill = bs.Frame.Fill;
            }
            else
            {
                bs.Frame = new HudBarFrame(0f, 0f, 0f, 0f, false);
            }

            // Surge shake applied to bar geometry when active
            double pt = bs.Phase.Since(now);
            bool phaseActive = bs.Phase.Active(now);
            float shine = float.NaN, surgePulse = 0f, sdx = 0f, sdy = 0f;
            if (phaseActive && !bs.Anim.FormCut)
                HudPhaseAnim.Surge(pt, out shine, out surgePulse, out sdx, out sdy);

            float x0 = gr.x + b.X * s + sdx * s;
            float y0 = gr.y + b.Y * s + sdy * s;
            float w = b.Width > 0f ? b.Width * s : gr.width - b.X * 2f * s;
            float h = b.Height * s;
            float x1 = x0 + w;
            float y1 = y0 + h;
            float tip = b.Shape == ModHudBarShape.Tapered ? b.Tip * s : 0f;
            float rim = b.Rim * s;

            // Optional outer glow halo + outer rim polygon go behind frosted glass so the live blur stays unobstructed
            float fullMix = b.FullGlow ? bs.Anim.FullMix(b.IsFull, now) : 0f;
            float odGlow = fullMix > 0f ? HudBarAnim.FullGlowPulse(now) * fullMix : 0f;
            _canvas.EmitBack = true;
            if (odGlow > 0.004f)
            {
                float halo = b.HaloReach * s;
                float up = Mathf.Min(halo, 3.5f * s);
                float down = Mathf.Min(halo, 3.5f * s);
                for (int k = 3; k >= 1; k--)
                {
                    float frac = k / 3f;
                    HudGeom.HaloBlade(_polyA, x0, x1, y0, y1, tip, up * frac, down * frac, halo * frac);
                    AddConvexPoly(_polyA, 6, HudGeom.Rgb(b.FullColor, 0.11f * odGlow * alpha));
                }
            }
            if (b.RimGlowStrength > 0.004f && b.RimGlowColor != 0)
            {
                for (int k = 3; k >= 1; k--)
                {
                    HudGeom.Blade(_polyA, x0, x1, y0, y1, tip, rim + 2.4f * k * s);
                    AddConvexPoly(_polyA, 6, HudGeom.Rgb(b.RimGlowColor, 0.12f * b.RimGlowStrength * alpha));
                }
            }

            // Outer rim polygon (drawn behind glass layer)
            if (rim > 0.1f)
            {
                if (b.Shape == ModHudBarShape.Tapered)
                {
                    HudGeom.Blade(_polyA, x0, x1, y0, y1, tip, rim);
                    AddConvexPoly(_polyA, 6, HudGeom.Rgb(ColRimFill, 0.90f * alpha));
                }
                else
                {
                    AddRect(x0 - rim, y0 - rim, x1 + rim, y1 + rim, HudGeom.Rgb(ColRimFill, 0.90f * alpha));
                }
            }
            _canvas.EmitBack = false;

            // Inner blade polygon
            int polyN;
            if (b.Shape == ModHudBarShape.Tapered)
            {
                HudGeom.Blade(_polyA, x0, x1, y0, y1, tip, 0f);
                polyN = 6;
            }
            else
            {
                _polyA[0] = new Vector2(x0, y0); _polyA[1] = new Vector2(x1, y0);
                _polyA[2] = new Vector2(x1, y1); _polyA[3] = new Vector2(x0, y1);
                polyN = 4;
            }

            // Track: Frosted Glass (real blurred scene backdrop in both Remastered & Classic looks) or Polished Black
            if (b.Track == ModHudTrackStyle.Glass || b.Track == ModHudTrackStyle.TintedGlass)
            {
                anyGlass = true;
                var glassTex = HudGlassBackdrop.Texture;
                bool hasBlur = glassTex != null;
                if (hasBlur)
                {
                    AddGlassPoly(_polyA, polyN, glassTex, alpha);
                }
                bool tinted = b.Track == ModHudTrackStyle.TintedGlass;
                uint washRgb = tinted ? HudGeom.MixRgb(ColTrack, b.TintColor, HudHeraldStyle.GlassTintMix) : ColTrack;
                float washA = tinted ? HudHeraldStyle.GlassTintWashAlpha : HudHeraldStyle.GlassWashAlpha;
                if (!hasBlur) washA = Mathf.Max(washA, 0.64f);
                AddConvexPoly(_polyA, polyN, HudGeom.Rgb(washRgb, washA * alpha));
                // Top frost sheen + bottom shade (HpGlass.Pure.cs)
                float midY = (y0 + y1) * 0.5f;
                int topN = HudGeom.ClipBandY(_polyA, polyN, y0, midY, _polyB, _polyC);
                if (topN >= 3) AddVertGradientPoly(_polyC, topN, y0, midY, HudGeom.Rgb(ColFrost, HudHeraldStyle.GlassFrostTopAlpha * alpha), HudGeom.Rgb(ColFrost, 0f));
                int botN = HudGeom.ClipBandY(_polyA, polyN, midY, y1, _polyB, _polyC);
                if (botN >= 3) AddVertGradientPoly(_polyC, botN, midY, y1, HudGeom.Rgb(0x000000, 0f), HudGeom.Rgb(0x000000, HudHeraldStyle.GlassShadeBottomAlpha * alpha));
            }
            else
            {
                AddConvexPoly(_polyA, polyN, HudGeom.Rgb(b.TrackColor, (b.HorizontalFill ? 0.50f : 0.86f) * alpha));
            }

            // 0-HP Death flash on empty track
            if (bs.Phase.Shattering(now))
            {
                float df = HudPhaseAnim.DeathFlash(bs.Phase.SinceZero(now));
                if (df > 0.002f) AddConvexPoly(_polyA, polyN, HudGeom.Rgb(0xFFE2A0, df * alpha));
            }

            float fx = x0 + w * bs.Frame.Fill;
            float cx = x0 + w * bs.Frame.Chip;
            float lx = x0 + w * bs.Frame.Lead;

            if (!b.HideFill)
            {
                // Lagging ember chip + inner ember glow + clipped sparks (all strictly inside blade polygon, points included)
                if (b.ChipEnabled && bs.Frame.Chip > bs.Frame.Fill + 0.001f)
                {
                    if (b.ChipSparks)
                    {
                        for (int k = 3; k >= 1; k--)
                        {
                            float g = 2.2f * k * s;
                            int gn = HudGeom.ClipBandX(_polyA, polyN, Mathf.Max(x0, fx - g), Mathf.Min(x1, cx + g), _polyB, _polyC);
                            if (gn >= 3) AddConvexPoly(_polyC, gn, HudGeom.Rgb(0xFF8A2A, 0.10f * alpha));
                        }
                    }
                    int cn = HudGeom.ClipBandX(_polyA, polyN, fx, cx, _polyB, _polyC);
                    if (cn >= 3) AddEmberChipPoly(_polyC, cn, y0, y1, alpha);
                    if (b.ChipSparks && cx - fx > 2f * s)
                    {
                        for (int k = 0; k < HudSparks.ChipSparkCount; k++)
                        {
                            if (!HudGeom.TryClipChipSparkToBlade(k, now, fx, cx, x0, x1, y0, y1, tip, s,
                                out float spX, out float spY, out float spR, out float spHaloR, out float spA, out bool spHot))
                                continue;
                            AddCircle(spX, spY, spHaloR, HudGeom.Rgb(0xFF9A3A, 0.22f * spA * alpha), 10);
                            AddCircle(spX, spY, Mathf.Max(0.75f, spR), HudGeom.Rgb(spHot ? 0xFFE7A0u : 0xFFB25Au, spA * alpha), 8);
                        }
                    }
                }

                // Heal lead preview (clipped to blade)
                if (bs.Frame.Lead > bs.Frame.Fill + 0.001f)
                {
                    int ln = HudGeom.ClipBandX(_polyA, polyN, fx, lx, _polyB, _polyC);
                    if (ln >= 3) AddConvexPoly(_polyC, ln, HudGeom.Rgb(b.HealLeadColor, 0.75f * alpha));
                }

                // Main Fill (clipped to blade)
                if (bs.Frame.Fill > 0.0005f)
                {
                    int fn = HudGeom.ClipBandX(_polyA, polyN, x0 - 1f, Mathf.Max(fx, x0 + 1f), _polyB, _polyC);
                    if (fn >= 3)
                    {
                        if (b.HorizontalFill)
                        {
                            uint leftC = fullMix > 0f ? HudGeom.MixRgb(b.FillLeft, b.FullColor, fullMix) : b.FillLeft;
                            uint rightC = fullMix > 0f ? HudGeom.MixRgb(b.FillRight, b.FullColor, fullMix) : b.FillRight;
                            AddHorizGradientPoly(_polyC, fn, x0, Mathf.Max(fx, x0 + 1f), HudGeom.Rgb(leftC, alpha), HudGeom.Rgb(rightC, alpha));
                        }
                        else
                        {
                            uint top = b.Fill.Top, mid = b.Fill.Mid, bot = b.Fill.Bottom;
                            if (b.CriticalPulse)
                            {
                                float cp = HudBarAnim.CriticalPulse(now, b.PulseHz);
                                top = HudGeom.MixRgb(top, 0xFFFFFF, 0.25f * cp);
                                mid = HudGeom.MixRgb(mid, 0xFF7A66, 0.35f * cp);
                            }
                            AddThreeStopPoly(_polyC, fn, y0, y1, 0.45f, top, mid, bot, alpha);
                            if (b.LeftShade)
                                AddHorizGradientPoly(_polyC, fn, x0, x1, HudGeom.Rgb(0x000000, 0.28f * alpha), HudGeom.Rgb(0x000000, 0f));
                        }
                    }

                    // Crisp lead edge marker (strictly clipped to blade slopes, including tapered tips)
                    if (b.LeadEdge && bs.Frame.Fill > 0.005f && bs.Frame.Fill < 0.995f)
                    {
                        int lgN = HudGeom.ClipBandX(_polyA, polyN, fx - 2.5f * s, fx + 2.5f * s, _polyB, _polyC);
                        if (lgN >= 3) AddConvexPoly(_polyC, lgN, HudGeom.Rgb(b.Fill.Top, 0.35f * alpha));
                        float lw = Mathf.Max(1f, 1.6f * s);
                        int leN = HudGeom.ClipBandX(_polyA, polyN, fx - lw * 0.5f, fx + lw * 0.5f, _polyB, _polyC);
                        if (leN >= 3) AddConvexPoly(_polyC, leN, HudGeom.Rgb(0xFFFFFF, 0.92f * alpha));
                    }
                }

                // Refill sweep glow head (clipped to blade)
                if (phaseActive && !bs.Anim.FormCut)
                {
                    float sw = HudPhaseAnim.SweepGlow(pt);
                    if (sw > 0.01f)
                    {
                        int sn = HudGeom.ClipBandX(_polyA, polyN, Mathf.Max(x0, fx - 200f * s), fx, _polyB, _polyC);
                        if (sn >= 3)
                            AddHorizGradientPoly(_polyC, sn, fx - 200f * s, fx, HudGeom.Rgb(0xFFF6D8, 0f), HudGeom.Rgb(0xFFF6D8, 0.55f * sw * alpha));
                        uint bloomRgb = bs.Phase.ToFinal ? 0xFF9C86u : 0xFFF1C2u;
                        for (int k = 1; k <= 4; k++)
                        {
                            float r = (4f + 5f * k) * s;
                            int bn = HudGeom.ClipBandX(_polyA, polyN, fx - r, fx + r, _polyB, _polyC);
                            if (bn >= 3) AddConvexPoly(_polyC, bn, HudGeom.Rgb(bloomRgb, 0.10f * sw * alpha));
                        }
                        float lw = Mathf.Max(1f, 2f * s);
                        int slN = HudGeom.ClipBandX(_polyA, polyN, fx - lw * 0.5f, fx + lw * 0.5f, _polyB, _polyC);
                        if (slN >= 3) AddConvexPoly(_polyC, slN, HudGeom.Rgb(0xFFFFFF, 0.95f * sw * alpha));
                    }
                    if (!float.IsNaN(shine))
                    {
                        float sx = x0 + w * shine;
                        int shN = HudGeom.ClipBandX(_polyA, polyN, sx - 90f * s, sx + 24f * s, _polyB, _polyC);
                        if (shN >= 3)
                            AddHorizGradientPoly(_polyC, shN, sx - 90f * s, sx + 24f * s, HudGeom.Rgb(0xFFFFFF, 0f), HudGeom.Rgb(0xFFFFFF, 0.72f * alpha));
                    }
                }
            }

            // Top specular hairline
            if (b.TopSheen)
                AddLine(x0 + tip, y0 + 0.5f, x1 - tip, y0 + 0.5f, Mathf.Max(1f, s * 0.9f), HudGeom.Rgb(0xFFFFFF, 0.35f * alpha));

            // Quarter ticks & downward triangle notches (ticks clipped to blade)
            if (b.Ticks != null && b.Ticks.Length > 0)
            {
                float cutW = Mathf.Max(1f, 2f * s);
                for (int i = 0; i < b.Ticks.Length; i++)
                {
                    float q = b.Ticks[i];
                    if (q <= 0.02f || q >= 0.98f) continue;
                    float nx = Mathf.Round(x0 + w * q) + 0.5f;
                    int tn = HudGeom.ClipBandX(_polyA, polyN, nx - cutW * 0.5f, nx + cutW * 0.5f, _polyB, _polyC);
                    if (tn >= 3) AddConvexPoly(_polyC, tn, HudGeom.Rgb(b.TickColor, 0.85f * alpha));
                    if (b.Notches)
                    {
                        AddTri(new Vector2(nx, y1 + 3f * s), new Vector2(nx + 3f * s, y1 + 8f * s),
                            new Vector2(nx - 3f * s, y1 + 8f * s), HudGeom.Rgb(b.NotchColor, 0.80f * alpha));
                    }
                }
            }

            // Outer rim outline stroke
            if (rim > 0.1f && b.RimWidth > 0f)
            {
                float rw = Mathf.Max(1f, b.RimWidth * s);
                uint rimCol = b.RimColor;
                if (b.Shape == ModHudBarShape.Tapered)
                {
                    HudGeom.Blade(_polyB, x0, x1, y0, y1, tip, rim);
                    AddPolyOutline(_polyB, 6, rw, HudGeom.Rgb(rimCol, b.RimAlpha * alpha));
                }
                else
                {
                    _polyB[0] = new Vector2(x0 - rim, y0 - rim); _polyB[1] = new Vector2(x1 + rim, y0 - rim);
                    _polyB[2] = new Vector2(x1 + rim, y1 + rim); _polyB[3] = new Vector2(x0 - rim, y1 + rim);
                    AddPolyOutline(_polyB, 4, rw, HudGeom.Rgb(rimCol, b.RimAlpha * alpha));
                }

                // Surge rim pulse rings
                if (surgePulse > 0.01f && b.Shape == ModHudBarShape.Tapered)
                {
                    uint pCol = b.FinalForm ? 0xFF6A80u : 0xFFDF8Au;
                    for (int k = 1; k <= 3; k++)
                    {
                        HudGeom.Blade(_polyB, x0, x1, y0, y1, tip, rim + 5f * k * surgePulse * s);
                        AddPolyOutline(_polyB, 6, (1f + k) * s, HudGeom.Rgb(pCol, 0.22f * surgePulse * alpha));
                    }
                }
            }

            // Phase Gems seat on top edge (BarRenderer.HpBars.cs: by0 - 1*s)
            if (b.Stages > 1) DrawPhaseGems(b, bs, now, x0 + w * 0.5f, y0 - 1f * s, s, alpha);

            // 0-HP Shatter shards
            if (bs.Phase.Shattering(now))
            {
                double tz = bs.Phase.SinceZero(now);
                float spread = Mathf.Max(40f * s, w * bs.Phase.ZeroFrac * 1.2f);
                float ym = (y0 + y1) * 0.5f;
                for (int k = 0; k < HudSparks.ShardCount; k++)
                {
                    var sh = HudSparks.ShatterShard(k, tz, x0 + tip, spread, ym, s);
                    if (sh.A <= 0.01f) continue;
                    float ca = Mathf.Cos(sh.Rot), sa = Mathf.Sin(sh.Rot);
                    Vector2 p0 = new Vector2(sh.X + ca * sh.R, sh.Y + sa * sh.R);
                    Vector2 p1 = new Vector2(sh.X - sa * sh.R * 0.6f, sh.Y + ca * sh.R * 0.6f);
                    Vector2 p2 = new Vector2(sh.X - ca * sh.R * 0.8f, sh.Y - sa * sh.R * 0.8f);
                    AddTri(p0, p1, p2, HudGeom.Rgb(sh.Hot ? 0xFFD27Au : 0xF08A30u, sh.A * alpha));
                }
            }
        }

        private void DrawPhaseGems(ModHudBar b, BarState bs, double now, float cx, float cy, float s, float alpha)
        {
            float gap = 30f * s;
            float sw = (30f * (b.Stages - 1) * 0.5f + 20f) * s;
            // Lozenge seat
            _polyC[0] = new Vector2(cx - sw, cy);
            _polyC[1] = new Vector2(cx - sw + 10f * s, cy - 9f * s);
            _polyC[2] = new Vector2(cx + sw - 10f * s, cy - 9f * s);
            _polyC[3] = new Vector2(cx + sw, cy);
            _polyC[4] = new Vector2(cx + sw - 10f * s, cy + 9f * s);
            _polyC[5] = new Vector2(cx - sw + 10f * s, cy + 9f * s);
            AddAaConvexPoly(_polyC, 6, HudGeom.Rgb(ColTrack, 0.92f * alpha));
            AddAaPolyOutline(_polyC, 6, Mathf.Max(1f, s), HudGeom.Rgb(ColRim, 0.65f * alpha));

            double pt = bs.Phase.Since(now);
            bool active = bs.Phase.Active(now);
            for (int i = 1; i <= b.Stages; i++)
            {
                float gx = cx + (i - 1 - (b.Stages - 1) * 0.5f) * gap;
                HudGemColors gc = i - 1 < b.GemColors.Length
                    ? b.GemColors[i - 1]
                    : new HudGemColors(0xFFF0C0, 0xF3B53A, 0x905808, 0x9AA0C4);
                if (i < b.Stage)
                {
                    // Spent gem (ash with zigzag crack)
                    float r = 6.5f * s;
                    if (active && i == bs.Phase.FromStage && pt < HudPhaseAnim.AshDur)
                    {
                        float p = HudGeom.Clamp01(pt / HudPhaseAnim.AshDur);
                        if (p < 0.3f)
                        {
                            float fl = p / 0.3f;
                            DrawDiamond(gx, cy, (8f + 2f * fl) * s, HudGeom.Rgb(HudGeom.MixRgb(gc.Light, 0xFFFFFF, fl), alpha));
                            continue;
                        }
                    }
                    DrawDiamond(gx, cy, r, HudGeom.Rgb(0x3A3C48, alpha));
                    DrawDiamondOutline(gx, cy, r, Mathf.Max(1f, s), HudGeom.Rgb(ColRimDead, alpha));
                    float cw = Mathf.Max(1f, 1.2f * s);
                    AddLine(gx - 2f * s, cy - 4f * s, gx + 1f * s, cy - 1f * s, cw, HudGeom.Rgb(0x14151C, alpha));
                    AddLine(gx + 1f * s, cy - 1f * s, gx - 1f * s, cy + 1f * s, cw, HudGeom.Rgb(0x14151C, alpha));
                    AddLine(gx - 1f * s, cy + 1f * s, gx + 2f * s, cy + 4f * s, cw, HudGeom.Rgb(0x14151C, alpha));
                }
                else if (i == b.Stage)
                {
                    float r = 8f * s;
                    if (active && i == bs.Phase.ToStage)
                    {
                        HudPhaseAnim.Ignite(pt, out float prog, out float sc, out float ringR, out float ringA);
                        r *= sc;
                        if (ringA > 0.01f)
                        {
                            const int ringSegs = 20;
                            for (int ri = 0; ri < ringSegs; ri++)
                            {
                                float ang = ri * (Mathf.PI * 2f / ringSegs);
                                _ringPts[ri] = new Vector2(gx + Mathf.Cos(ang) * ringR * s, cy + Mathf.Sin(ang) * ringR * s);
                            }
                            AddAaPolyOutline(_ringPts, ringSegs, Mathf.Max(1f, 2f * ringA * s), HudGeom.Rgb(gc.Light, ringA * alpha));
                        }
                    }
                    AddAaGlowDiamond(gx, cy, r, r + 6.6f * s, gc.Mid, 0.40f * alpha);
                    DrawFacetedDiamond(gx, cy, r, gc.Light, gc.Mid, gc.Dark, alpha);
                    DrawDiamondOutline(gx, cy, r, Mathf.Max(1f, 1.1f * s), HudGeom.Rgb(HudGeom.MixRgb(gc.Light, 0xFFFFFF, 0.35f), 0.78f * alpha));
                }
                else
                {
                    float r = 6.5f * s;
                    DrawDiamond(gx, cy, r, HudGeom.Rgb(0x0B0E18, alpha));
                    DrawDiamondOutline(gx, cy, r, Mathf.Max(1.3f, 1.4f * s), HudGeom.Rgb(HudGeom.MixRgb(gc.Rim, 0xFFFFFF, 0.25f), 0.95f * alpha));
                }
            }
        }

        // ---- Plate drawing (Ink-blade helper/fiend, Tile, Numbers, Bare, Co-boss slanted parallelogram) --------------

        private void StepPlateExpansion(PlateState ps, double dt)
        {
            float target = ps.Model.Compact ? 0f : 1f;
            if (!ps.FullSeen) { ps.FullFactor = target; ps.FullSeen = true; return; }
            ps.FullFactor += (target - ps.FullFactor) * HudFollowLayout.EaseAlpha(dt);
            if (Mathf.Abs(ps.FullFactor - target) < 0.002f) ps.FullFactor = target;
        }

        // Lane B429: a following plate's full width (model units), widened for a long name. Measured against the HP
        // text at full HP, so the width holds still while the HP counts down.
        private static float FollowFullWidth(PlateState ps, float scale)
        {
            var p = ps.Model;
            if (!p.ShowName || string.IsNullOrEmpty(p.Name) || scale <= 0f) return p.Width;
            string upper = CachedUpper(p.Name, ref ps.CachedUpperSrc, ref ps.CachedUpper);
            string hp = !p.HideFill && p.ShowHp && p.MaxHp > 0
                ? HudTextFormat.CachedNumber(p.MaxHp, ref ps.CachedFitMaxVal, ref ps.CachedFitMaxStr) : null;
            return FollowPlateWidth(p, upper, hp, p.Width * scale, scale) / scale;
        }

        private void DrawPlate(GroupState gs, PlateState ps, double now, float alpha, ref bool anyGlass)
        {
            var p = ps.Model;
            float s = gs.Scale;
            Rect gr = gs.DrawnRect;
            float effAlpha = p.Absent ? alpha * 0.5f : alpha;

            if (p.SnapSeq != ps.SeenSnapSeq) { ps.SeenSnapSeq = p.SnapSeq; ps.Anim.Snap(p.Value); ps.OdAnim.Snap(p.OdValue); }
            if (!p.HideFill)
                ps.Frame = ps.Anim.Update(p.Value, now, p.ChipEnabled, HudBarAnim.DefaultChipHold, HudBarAnim.DefaultChipDrain, HudBarAnim.DefaultHealDur);
            else
                ps.Frame = new HudBarFrame(0f, 0f, 0f, 0f, false);

            if (p.HasOd)
                ps.OdFrame = ps.OdAnim.Update(p.OdValue, now, false, 0.0, 0.1, 0.1, 0.60, 0.70);

            float x0 = gs.Model.Follow >= 0 ? gr.x : gr.x + p.X * s;
            float y0 = gs.Model.Follow >= 0 ? gr.y : gr.y + p.Y * s;
            float w = gs.Model.Follow >= 0 ? gr.width : p.Width * s;
            float h = gs.Model.Follow >= 0 ? gr.height : p.Height * s;
            float x1 = x0 + w, y1 = y0 + h;

            if (p.Style == ModHudPlateStyle.CoBoss)
            {
                DrawCoBossPlate(p, ps, now, x0, y0, x1, y1, s, effAlpha, ref anyGlass);
                return;
            }
            if (p.Style == ModHudPlateStyle.Ink)
            {
                DrawInkPlate(p, ps, x0, y0, x1, y1, s, effAlpha);
                return;
            }
            DrawLightPlate(p, ps, x0, y0, x1, y1, s, effAlpha);
        }

        private void DrawInkPlate(ModHudPlate p, PlateState ps, float x0, float y0, float x1, float y1, float s, float alpha)
        {
            float inset = 2f * s;
            float ix0 = x0 + inset, ix1 = x1 - inset;
            float by0 = y0 + 2f * s, by1 = y1 - 2f * s;
            float iw = Mathf.Max(4f, ix1 - ix0);
            float tip = Mathf.Min(11f * s, iw * 0.25f);
            float rim = 2f * s;

            // Outer rim + dark fill
            HudGeom.Blade(_polyA, ix0, ix1, by0, by1, tip, rim);
            AddConvexPoly(_polyA, 6, HudGeom.Rgb(ColRimFill, 0.92f * alpha));
            AddPolyOutline(_polyA, 6, Mathf.Max(1f, s), HudGeom.Rgb(p.Dead ? ColRimDead : p.RimColor, 0.80f * alpha));

            // Inner ink body
            HudGeom.Blade(_polyA, ix0, ix1, by0, by1, tip, 0f);
            AddConvexPoly(_polyA, 6, HudGeom.Rgb(ColTrack, 0.94f * alpha));

            float fx = ix0 + iw * ps.Frame.Fill;
            float chx = ix0 + iw * ps.Frame.Chip;
            float lx = ix0 + iw * ps.Frame.Lead;
            float lipH = 5f * s;
            float ly = by1 - lipH;

            if (!p.HideFill)
            {
                // Subtle tier wash across filled body
                if (ps.Frame.Fill > 0.001f)
                {
                    int wn = HudGeom.ClipBandX(_polyA, 6, ix0, fx, _polyB, _polyC);
                    if (wn >= 3) AddConvexPoly(_polyC, wn, HudGeom.Rgb(p.Fill.Mid, 0.16f * alpha));
                }
            }

            // Bottom 5px lip track
            int lipTrackN = HudGeom.ClipBandY(_polyA, 6, ly, by1, _polyB, _polyC);
            if (lipTrackN >= 3) AddConvexPoly(_polyC, lipTrackN, HudGeom.Rgb(ColTrack, alpha));

            if (!p.HideFill && lipTrackN >= 3)
            {
                if (p.ChipEnabled && ps.Frame.Chip > ps.Frame.Fill + 0.001f)
                {
                    int cn = HudGeom.ClipBandX(_polyC, lipTrackN, fx, chx, _polyB, _polyD);
                    if (cn >= 3) AddConvexPoly(_polyD, cn, HudGeom.Rgb(ColChipMid, alpha));
                }
                if (ps.Frame.Lead > ps.Frame.Fill + 0.001f)
                {
                    int ln = HudGeom.ClipBandX(_polyC, lipTrackN, fx, lx, _polyB, _polyD);
                    if (ln >= 3) AddConvexPoly(_polyD, ln, HudGeom.Rgb(ColHeal, 0.80f * alpha));
                }
                if (ps.Frame.Fill > 0.001f)
                {
                    int fn = HudGeom.ClipBandX(_polyC, lipTrackN, ix0, fx, _polyB, _polyD);
                    if (fn >= 3)
                    {
                        AddThreeStopPoly(_polyD, fn, ly, by1, 0.5f, p.Fill.Top, p.Fill.Mid, p.Fill.Bottom, alpha);
                        // Top 1px specular sheen clipped to filled lip (BarRenderer.HpBars.cs line 1419)
                        int shN = HudGeom.ClipBandY(_polyD, fn, ly, ly + s, _polyB, _polyE);
                        if (shN >= 3) AddConvexPoly(_polyE, shN, HudGeom.Rgb(0xFFFFFF, 0.45f * alpha));
                    }
                }
                // 1.4px lead edge clipped to whole Ink blade & [ly - s, by1] (BarRenderer.HpBars.cs line 1424)
                if (ps.Frame.Fill > 0.005f && ps.Frame.Fill < 0.995f)
                {
                    int exN = HudGeom.ClipBandX(_polyA, 6, fx - 0.7f * s, fx + 0.7f * s, _polyB, _polyD);
                    if (exN >= 3)
                    {
                        int eyN = HudGeom.ClipBandY(_polyD, exN, ly - s, by1, _polyB, _polyE);
                        if (eyN >= 3) AddConvexPoly(_polyE, eyN, HudGeom.Rgb(0xFFFFFF, 0.95f * alpha));
                    }
                }
            }

            // Upper bevel polyline
            AddLine(_polyA[0].x, _polyA[0].y, _polyA[1].x, _polyA[1].y, Mathf.Max(1f, s * 0.8f), HudGeom.Rgb(0xFFFFFF, 0.25f * alpha));
            AddLine(_polyA[1].x, _polyA[1].y, _polyA[2].x, _polyA[2].y, Mathf.Max(1f, s * 0.8f), HudGeom.Rgb(0xFFFFFF, 0.25f * alpha));
            AddLine(_polyA[2].x, _polyA[2].y, _polyA[3].x, _polyA[3].y, Mathf.Max(1f, s * 0.8f), HudGeom.Rgb(0xFFFFFF, 0.25f * alpha));

            // Text inside plate: Name left (Cinzel Bold silver gradient), HP right (Barlow Bold)
            float padL = ix0 + tip + 2f * s;
            float padR = ix1 - tip - 2f * s;
            float fullA = ps.FullFactor;
            float compA = 1f - fullA;
            float baseline = by0 + (ly - by0) * 0.80f;
            float hpSize = Mathf.Max(10f, p.HpSize * s);
            float nameSize = Mathf.Max(10f, p.NameSize * s);
            uint hpColor = p.Dead ? ColDeadText : (p.Fill.Mid == 0x3CC489 ? 0xFFFFFFu : p.Fill.Top);

            string hpText = (!p.HideFill && p.ShowHp && p.MaxHp > 0)
                ? HudTextFormat.CachedNumber(p.Hp, ref ps.CachedHpVal, ref ps.CachedHpStr) : null;

            if (p.ShowName && !string.IsNullOrEmpty(p.Name) && fullA > 0.02f)
            {
                string upper = CachedUpper(p.Name, ref ps.CachedUpperSrc, ref ps.CachedUpper);
                float avail = PlateNameRoom(p, upper, hpText, x1 - x0, s, out float estNameW);
                if (avail > 14f * s)
                {
                    float ls = HudHeraldStyle.FiendNameLetterSpacing * s;
                    // Lane B429: measured in the name's own font and squeezed (then shrunk) to fit whole; never cut
                    HudNameFit.Fit(estNameW, avail, out float sx, out float sy);
                    uint nTop = p.Dead ? ColDeadText : 0xFFFFFFu;
                    uint nMid = p.Dead ? 0x848A9Du : 0xE6E9F6u;
                    uint nLow = p.Dead ? 0x777C8Fu : 0xC8CDE6u;
                    uint nBot = p.Dead ? ColRimDead : 0xAEB5D6u;
                    PlaceLabel(upper, p.FontName, nameSize, ls, nTop,
                        alpha * fullA, padL, baseline - nameSize * 0.94f * sy + (1f - fullA) * 3f * s, 0, true, false,
                        sx, sy, 0f, true, nMid, nLow, nBot);
                }
            }
            if (hpText != null)
            {
                if (fullA > 0.02f)
                    PlaceLabel(hpText, p.FontNum, hpSize, 0.3f * s, hpColor, alpha * fullA,
                        padR, baseline - hpSize * 0.90f + (1f - fullA) * 3f * s, 2, true, false, 1f, 1f, 0f);
                if (compA > 0.02f)
                    PlaceLabel(hpText, p.FontNum, hpSize, 0.3f * s, hpColor, alpha * compA,
                        (ix0 + ix1) * 0.5f, baseline - hpSize * 0.90f, 1, true, false, 1f, 1f, 0f);
            }
        }

        private void DrawLightPlate(ModHudPlate p, PlateState ps, float x0, float y0, float x1, float y1, float s, float alpha)
        {
            float bx0 = x0 + 2f * s, bx1 = x1 - 2f * s, by1 = y1 - 2f * s;
            bool hasText = (p.Style == ModHudPlateStyle.Tile && (p.ShowName || p.ShowHp)) || p.Style == ModHudPlateStyle.Numbers;
            float bandH = hasText ? 4f * s : 6f * s;
            float by0 = by1 - bandH;
            float bw = Mathf.Max(4f, bx1 - bx0);
            float tip = Mathf.Min(6f * s, bw * 0.25f);

            HudGeom.Blade(_polyA, bx0, bx1, by0, by1, tip, 0f);
            AddConvexPoly(_polyA, 6, HudGeom.Rgb(ColTrack, 0.90f * alpha));
            AddPolyOutline(_polyA, 6, Mathf.Max(1f, s), HudGeom.Rgb(ColRim, 0.60f * alpha));

            if (!p.HideFill)
            {
                float fx = bx0 + bw * ps.Frame.Fill;
                if (p.ChipEnabled && ps.Frame.Chip > ps.Frame.Fill + 0.001f)
                {
                    int cn = HudGeom.ClipBandX(_polyA, 6, fx, bx0 + bw * ps.Frame.Chip, _polyB, _polyC);
                    if (cn >= 3) AddConvexPoly(_polyC, cn, HudGeom.Rgb(ColChipMid, alpha));
                }
                if (ps.Frame.Lead > ps.Frame.Fill + 0.001f)
                {
                    int ln = HudGeom.ClipBandX(_polyA, 6, fx, bx0 + bw * ps.Frame.Lead, _polyB, _polyC);
                    if (ln >= 3) AddConvexPoly(_polyC, ln, HudGeom.Rgb(ColHeal, alpha));
                }
                if (ps.Frame.Fill > 0.001f)
                {
                    int fn = HudGeom.ClipBandX(_polyA, 6, bx0, fx, _polyB, _polyC);
                    if (fn >= 3) AddThreeStopPoly(_polyC, fn, by0, by1, 0.5f, p.Fill.Top, p.Fill.Mid, p.Fill.Bottom, alpha);
                }
            }

            if (!hasText) return;
            float hpSize = Mathf.Max(10f, p.HpSize * s);
            float nameSize = Mathf.Max(10f, p.NameSize * s);
            float textY = by0 - 2f * s - hpSize;
            float left = bx0 + 4f * s, right = bx1 - 4f * s;
            uint hpCol = p.Dead ? ColDeadText : (p.Fill.Mid == 0x3CC489 ? 0xFFFFFFu : p.Fill.Top);
            string hpText = (!p.HideFill && (p.ShowHp || p.Style == ModHudPlateStyle.Numbers) && p.MaxHp > 0)
                ? HudTextFormat.CachedNumber(p.Hp, ref ps.CachedHpVal, ref ps.CachedHpStr) : null;

            bool showName = p.Style == ModHudPlateStyle.Tile && p.ShowName && !string.IsNullOrEmpty(p.Name);
            float fullA = p.Style == ModHudPlateStyle.Tile ? ps.FullFactor : 1f;
            if (showName && fullA > 0.02f)
            {
                string upper = CachedUpper(p.Name, ref ps.CachedUpperSrc, ref ps.CachedUpper);
                float avail = PlateNameRoom(p, upper, hpText, x1 - x0, s, out float estNameW);
                if (avail > 10f * s)
                {
                    HudNameFit.Fit(estNameW, avail, out float sx, out float sy);
                    PlaceLabel(upper, p.FontName, nameSize, 0.5f * s, p.Dead ? ColDeadText : ColInk,
                        alpha * fullA, left, by0 - 2f * s - nameSize * sy, 0, true, false, sx, sy, 0f);
                }
            }
            if (hpText != null)
            {
                if (showName)
                {
                    if (fullA > 0.02f) PlaceLabel(hpText, p.FontNum, hpSize, 0.3f * s, hpCol, alpha * fullA, right, textY, 2, true, false, 1f, 1f, 0f);
                    if (1f - fullA > 0.02f) PlaceLabel(hpText, p.FontNum, hpSize, 0.3f * s, hpCol, alpha * (1f - fullA), (left + right) * 0.5f, textY, 1, true, false, 1f, 1f, 0f);
                }
                else
                {
                    PlaceLabel(hpText, p.FontNum, hpSize, 0.3f * s, hpCol, alpha, (left + right) * 0.5f, textY, 1, true, false, 1f, 1f, 0f);
                }
            }
        }

        private void DrawCoBossPlate(ModHudPlate p, PlateState ps, double now, float x0, float y0, float x1, float y1, float s, float alpha, ref bool anyGlass)
        {
            // Slanted parallelogram backdrop + inner blade outer rim go behind frosted glass
            float slant = 9f * s;
            _canvas.EmitBack = true;
            HudGeom.Slanted(_polyA, x0, x1, y0, y1, slant);
            AddHorizGradientPoly(_polyA, 4, x0, x1, HudGeom.Rgb(0x05060D, 0.76f * alpha), HudGeom.Rgb(0x05060D, 0.52f * alpha));
            // Top steel hairline & bottom gold hairline
            AddGradientLine(x0 + slant, y0 + 0.5f, x1, y0 + 0.5f, Mathf.Max(1f, s), HudGeom.Rgb(ColRim, 0.75f * alpha), HudGeom.Rgb(ColRim, 0.20f * alpha));
            AddGradientLine(x0, y1 - 0.5f, x1 - slant, y1 - 0.5f, Mathf.Max(1f, s), HudGeom.Rgb(ColGold, 0.85f * alpha), HudGeom.Rgb(ColGold, 0.05f * alpha));

            // Inner blade (y0+26..y0+36) outer dark frame behind glass
            float bx0 = x0 + 16f * s, bx1 = x1 - 16f * s, by0 = y0 + 26f * s, by1 = y0 + 36f * s;
            float bw = Mathf.Max(8f, bx1 - bx0), tip = 8f * s, rim = 2.2f * s;
            HudGeom.Blade(_polyA, bx0, bx1, by0, by1, tip, rim);
            AddConvexPoly(_polyA, 6, HudGeom.Rgb(ColRimFill, 0.90f * alpha));
            _canvas.EmitBack = false;

            // Theme gem
            if (p.HasGem)
            {
                float gx = x0 + 20f * s, gy = y0 + 13f * s, gr = 5f * s;
                if (p.Dead) { DrawDiamond(gx, gy, gr, HudGeom.Rgb(0x3A3C48, alpha)); DrawDiamondOutline(gx, gy, gr, s, HudGeom.Rgb(ColRimDead, alpha)); }
                else { DrawFacetedDiamond(gx, gy, gr, p.GemColor.Light, p.GemColor.Mid, p.GemColor.Dark, alpha); }
            }

            // Name & HP/Max above inner blade
            float nameSize = Mathf.Max(10f, p.NameSize * s);
            float hpSize = Mathf.Max(10f, p.HpSize * s);
            float maxSize = Mathf.Max(10f, p.MaxSize * s);
            float rightEdge = x1 - 16f * s;
            float maxW = 0f;
            if (!p.HideFill && p.ShowHp && p.MaxHp > 0)
            {
                if (p.ShowMaxHp)
                {
                    string maxStr = HudTextFormat.CachedSlashMax(p.MaxHp, ref ps.CachedMaxVal, ref ps.CachedMaxStr);
                    maxW = EstimateTextWidth(maxStr, maxSize, 0f);
                    PlaceLabel(maxStr, p.FontMax, maxSize, 0f, 0xBCC0D8, alpha, rightEdge, y0 + 20f * s - maxSize * 0.94f, 2, true, false, 1f, 1f, 0f);
                }
                string hpStr = HudTextFormat.CachedNumber(p.Hp, ref ps.CachedHpVal, ref ps.CachedHpStr);
                PlaceLabel(hpStr, p.FontNum, hpSize, 0.3f * s, p.Dead ? ColDeadText : ColInk, alpha,
                    rightEdge - maxW - (maxW > 0f ? 2f * s : 0f), y0 + 20f * s - hpSize * 0.94f, 2, true, false, 1f, 1f, 0f);
            }
            if (p.ShowName && !string.IsNullOrEmpty(p.Name))
            {
                string upper = CachedUpper(p.Name, ref ps.CachedUpperSrc, ref ps.CachedUpper);
                string coHp = (!p.HideFill && p.ShowHp && p.MaxHp > 0) ? ps.CachedHpStr : null;
                string coMax = coHp != null && p.ShowMaxHp ? ps.CachedMaxStr : null;
                float room = PlateNameRoom(p, upper, coHp, x1 - x0, s, out float estNameW, coMax);
                HudNameFit.Fit(estNameW, Mathf.Max(8f * s, room), out float sx, out float sy);
                PlaceLabel(upper, p.FontName, nameSize, 1.6f * s, p.Dead ? ColDeadText : 0xFFFFFF, alpha,
                    x0 + 31f * s, y0 + 20f * s - nameSize * 0.96f * sy, 0, true, false, sx, sy, 0f);
            }

            // Inner blade glass + fills + rim outline
            HudGeom.Blade(_polyA, bx0, bx1, by0, by1, tip, 0f);
            if (p.Track == ModHudTrackStyle.Glass || p.Track == ModHudTrackStyle.TintedGlass)
            {
                anyGlass = true;
                var gt = HudGlassBackdrop.Texture;
                bool hasBlur = gt != null;
                if (hasBlur) AddGlassPoly(_polyA, 6, gt, alpha);
                uint wash = p.Track == ModHudTrackStyle.TintedGlass ? HudGeom.MixRgb(ColTrack, p.TintColor, HudHeraldStyle.GlassTintMix) : ColTrack;
                float washA = p.Track == ModHudTrackStyle.TintedGlass ? HudHeraldStyle.GlassTintWashAlpha : HudHeraldStyle.GlassWashAlpha;
                AddConvexPoly(_polyA, 6, HudGeom.Rgb(wash, (hasBlur ? washA : Mathf.Max(washA, 0.64f)) * alpha));
            }
            else
            {
                AddConvexPoly(_polyA, 6, HudGeom.Rgb(ColTrack, 0.86f * alpha));
            }

            if (!p.HideFill)
            {
                float fx = bx0 + bw * ps.Frame.Fill;
                if (p.ChipEnabled && ps.Frame.Chip > ps.Frame.Fill + 0.001f)
                {
                    int cn = HudGeom.ClipBandX(_polyA, 6, fx, bx0 + bw * ps.Frame.Chip, _polyB, _polyC);
                    if (cn >= 3) AddEmberChipPoly(_polyC, cn, by0, by1, alpha);
                }
                if (ps.Frame.Fill > 0.001f)
                {
                    int fn = HudGeom.ClipBandX(_polyA, 6, bx0, fx, _polyB, _polyC);
                    if (fn >= 3) AddThreeStopPoly(_polyC, fn, by0, by1, 0.45f, p.Fill.Top, p.Fill.Mid, p.Fill.Bottom, alpha);
                }
            }
            // Quarter cuts & outer rim outline
            for (int q = 1; q <= 3; q++)
            {
                float nx = bx0 + bw * (q * 0.25f);
                int qn = HudGeom.ClipBandX(_polyA, 6, nx - 0.7f * s, nx + 0.7f * s, _polyB, _polyC);
                if (qn >= 3) AddConvexPoly(_polyC, qn, HudGeom.Rgb(ColTrack, 0.85f * alpha));
            }
            HudGeom.Blade(_polyB, bx0, bx1, by0, by1, tip, rim);
            AddPolyOutline(_polyB, 6, Mathf.Max(1f, s), HudGeom.Rgb(p.Dead ? ColRimDead : ColRim, 0.72f * alpha));

            // Mini OD sub-blade (y0+41..y0+45)
            if (p.HasOd && !p.Dead)
            {
                float ox0 = bx0 + tip, ox1 = bx1 - tip, oy0 = y0 + 41f * s, oy1 = y0 + 45f * s;
                float otip = 4f * s;
                HudGeom.Blade(_polyA, ox0, ox1, oy0, oy1, otip, 0.85f * s);
                AddConvexPoly(_polyA, 6, HudGeom.Rgb(0x000000, 0.90f * alpha));
                HudGeom.Blade(_polyA, ox0, ox1, oy0, oy1, otip, 0f);
                AddConvexPoly(_polyA, 6, HudGeom.Rgb(0x1A1A1A, 0.55f * alpha));
                float fm = ps.OdAnim.FullMix(p.OdFull, now);
                float ofx = ox0 + Mathf.Max(0f, ox1 - ox0) * ps.OdFrame.Fill;
                if (ps.OdFrame.Fill > 0.001f)
                {
                    int on = HudGeom.ClipBandX(_polyA, 6, ox0, ofx, _polyB, _polyC);
                    if (on >= 3)
                    {
                        uint lc = HudGeom.MixRgb(0xFFD200, 0xFF5300, fm);
                        uint rc = HudGeom.MixRgb(0xFF8A00, 0xFF5300, fm);
                        AddHorizGradientPoly(_polyC, on, ox0, Mathf.Max(ofx, ox0 + 1f), HudGeom.Rgb(lc, alpha), HudGeom.Rgb(rc, alpha));
                    }
                }
            }
        }

        // ---- Text, Flourishes, Watermark, Phase Burn/Strike ---------------------------------------------------------

        private void DrawText(GroupState gs, TextState ts, double now, float alpha)
        {
            var t = ts.Model;
            float s = gs.Scale;
            Rect gr = gs.DrawnRect;
            float effAlpha = alpha * t.Opacity;
            if (effAlpha <= 0.002f) return;

            if (t.PhaseSeq != ts.SeenPhaseSeq) { ts.SeenPhaseSeq = t.PhaseSeq; ts.PhaseStart = now; }

            string text;
            float countAlpha = 1f;
            if (t.UseCount)
            {
                int val = t.CountTarget;
                // Sync with linked bar form climb or float channel smooth count
                bool formClimbing = false;
                if (!string.IsNullOrEmpty(t.CountLinkBarId))
                {
                    for (int i = 0; i < gs.Bars.Count; i++)
                    {
                        var b = gs.Bars[i];
                        if (b.Id == t.CountLinkBarId && _bars.TryGetValue(b, out var bs) && bs.Frame.FormRising)
                        {
                            val = HudBarAnim.CountUpHp(b.Hp, bs.Frame.Fill, bs.Frame.Target);
                            formClimbing = true;
                            break;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(t.FloatChannel) && gs.Channels.TryGetValue(t.FloatChannel, out var ch))
                {
                    ch.SetCountTarget(val, now, formClimbing);
                    val = formClimbing ? val : ch.CountNow(now);
                    countAlpha = ch.CountAlpha(now);
                }
                text = HudTextFormat.CachedNumber(val, ref ts.CachedCountVal, ref ts.CachedCountStr);
            }
            else
            {
                text = t.Uppercase ? CachedUpper(t.Text, ref ts.CachedUpperSrc, ref ts.CachedUpper) : t.Text;
            }

            if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(t.Suffix)) return;

            TextMetrics(t, gs, out float fontSize, out float ls, out bool isCinzel, out float x, out float y);
            float baseRatio = isCinzel ? 0.97f : 0.94f;

            // Right-aligned suffix (e.g. " / 33,000")
            float suffixW = 0f;
            if (!string.IsNullOrEmpty(t.Suffix))
            {
                float sSize = Mathf.Max(10f, t.SuffixSize * s);
                float estSuf = EstimateTextWidth(t.Suffix, sSize, 0f);
                suffixW = ts.SuffixMeasuredWidth > 1f && Mathf.Abs(ts.SuffixMeasuredWidth - estSuf) < estSuf * 0.6f
                    ? ts.SuffixMeasuredWidth : estSuf;
                float measuredSuf = PlaceLabel(t.Suffix, t.SuffixFont, sSize, 0f, t.SuffixColor, effAlpha,
                    x, y - sSize * 0.94f, 2, t.Outline, false, 1f, 1f, 0f);
                if (measuredSuf > 1f) ts.SuffixMeasuredWidth = measuredSuf;
            }

            // Phase transition: watermark fades in smoothly from StrikeAt; epithets burn out OldText & strike in new text
            double pt = now - ts.PhaseStart;
            float textDy = 0f;
            uint drawColor = t.Color;
            bool inPhase = false;
            if (t.Watermark)
            {
                if (pt >= 0.0 && pt < HudPhaseAnim.StrikeAt + HudPhaseAnim.WatermarkFadeDur)
                {
                    if (pt < HudPhaseAnim.StrikeAt) return;
                    effAlpha *= HudPhaseAnim.WatermarkFade(pt);
                    if (effAlpha <= 0.002f) return;
                }
            }
            else
            {
                inPhase = pt >= 0.0 && pt < HudPhaseAnim.StrikeAt + HudPhaseAnim.StrikeTotal;
                if (inPhase)
                {
                    if (!string.IsNullOrEmpty(t.OldText) && pt < HudPhaseAnim.BurnTotal)
                    {
                        float bp = HudGeom.Clamp01(pt / HudPhaseAnim.BurnTotal);
                        uint oldBaseCol = t.PhaseToFinal ? HudHeraldStyle.EpithetGold : t.Color;
                        uint burnCol = HudPhaseAnim.BurnRgb(oldBaseCol, bp);
                        float oldScale = ComputeTextScale(t, gr, s, t.OldText, fontSize, ls, isCinzel, out _);
                        float oldSize = fontSize * oldScale;
                        PlaceLabel(t.OldText, t.Font, oldSize, ls * oldScale, burnCol, effAlpha * (1f - HudGeom.Smooth(bp)),
                            x, y - oldSize * baseRatio - 3f * bp * s, t.Align, t.Outline, false, 1f, 1f, 0f);
                    }
                    if (pt < HudPhaseAnim.StrikeAt) return;
                    float sp = HudGeom.Smooth((pt - HudPhaseAnim.StrikeAt) / HudPhaseAnim.StrikeTotal);
                    effAlpha *= sp;
                    textDy = 2f * (1f - sp) * s;
                    drawColor = HudGeom.MixRgb(0xFFF6D8, t.Color, sp);
                }
            }

            // Shrink to fit PlateMargin / MaxWidth if specified
            float textScale = ComputeTextScale(t, gr, s, text, fontSize, ls, isCinzel, out float estW);

            float drawSize = fontSize * textScale;
            float drawX = !string.IsNullOrEmpty(t.Suffix) ? x - suffixW - 2f * s : x;
            bool useGrad = !inPhase && !t.Watermark && t.ColorBottom != 0;
            uint gMid = t.ColorMid != 0 ? t.ColorMid : HudGeom.MixRgb(drawColor, t.ColorBottom, 0.55f);
            uint gLow = t.ColorLow != 0 ? t.ColorLow : HudGeom.MixRgb(drawColor, t.ColorBottom, 0.80f);
            if (countAlpha > 0.005f)
            {
                long firstDraw = t.Watermark ? BeginFirstDrawProbe(ts) : 0; // lane B494: once, after a preparation
                float mw = PlaceLabel(text, t.Font, drawSize, ls * textScale, drawColor, effAlpha * countAlpha,
                    drawX, y - drawSize * baseRatio + textDy, t.Align, t.Outline, t.Watermark, 1f, 1f, 0f,
                    useGrad, gMid, gLow, t.ColorBottom, underLayer: t.Watermark, word: t.Watermark ? ts : null);
                if (mw > 1f) ts.MeasuredWidth = mw;
                if (t.Watermark) ts.WmPlacedTick = _warmTick; // lane B494: a watermark drawn this frame is not prepared
                EndFirstDrawProbe(ts, text, firstDraw);
            }

            // Optional flanking tapered rules with diamonds and quadratic Bezier curls
            if (t.Flourish && t.Align == 1)
            {
                float estScaled = estW * textScale;
                float actualW = ts.MeasuredWidth > 1f && Mathf.Abs(ts.MeasuredWidth - estScaled) < estScaled * 0.6f
                    ? ts.MeasuredWidth : estScaled;
                float halfName = actualW * 0.5f;
                float cx = gr.x + gr.width * 0.5f;
                float ry = gr.y + t.FlourishRuleY * s;
                float halfW = gr.width * 0.5f;
                float innerOff = halfName + t.FlourishGap * s;
                float outerOff = halfW - t.FlourishInset * s;
                if (outerOff - innerOff >= 30f * s)
                {
                    DrawFlourishSide(cx, ry, innerOff, outerOff, -1, t.FlourishColor, t.FlourishCurls, s, effAlpha, pt);
                    DrawFlourishSide(cx, ry, innerOff, outerOff, +1, t.FlourishColor, t.FlourishCurls, s, effAlpha, pt);
                }
            }
        }

        private void DrawFlourishSide(float cx, float ry, float innerOff, float outerOff, int sg, uint rgb, bool curls, float s, float alpha, double phaseT)
        {
            float xa = cx + sg * innerOff;
            float xb = cx + sg * outerOff;
            // Tapered horizontal line (inner 0.95 -> outer 0)
            float hh = 0.80f * s;
            _polyA[0] = new Vector2(xa, ry - hh);
            _polyA[1] = new Vector2(xb, ry - hh * 0.35f);
            _polyA[2] = new Vector2(xb, ry + hh * 0.35f);
            _polyA[3] = new Vector2(xa, ry + hh);
            Color32 cIn = HudGeom.Rgb(rgb, 0.95f * alpha);
            Color32 cOut = HudGeom.Rgb(rgb, 0f);
            if (sg > 0) AddHorizGradientPoly(_polyA, 4, xa, xb, cIn, cOut);
            else AddHorizGradientPoly(_polyA, 4, xb, xa, cOut, cIn);

            // Inner diamond finial
            _polyA[0] = new Vector2(xa - sg * 1f * s, ry);
            _polyA[1] = new Vector2(xa + sg * 7f * s, ry - 4f * s);
            _polyA[2] = new Vector2(xa + sg * 15f * s, ry);
            _polyA[3] = new Vector2(xa + sg * 7f * s, ry + 4f * s);
            AddConvexPoly(_polyA, 4, HudGeom.Rgb(rgb, alpha));

            // Inner quadratic Bezier curl (BarRenderer.HpBars.cs: width 1.2*s, alpha 0.70*a)
            if (curls)
            {
                float cw = Mathf.Max(1f, 1.2f * s);
                Color32 cc = HudGeom.Rgb(rgb, 0.72f * alpha);
                Vector2 q0 = new Vector2(xa + sg * 22f * s, ry);
                Vector2 c0 = new Vector2(xa + sg * 32f * s, ry - 9f * s);
                Vector2 q1 = new Vector2(xa + sg * 42f * s, ry - 4f * s);
                Vector2 c1 = new Vector2(xa + sg * 48f * s, ry);
                Vector2 q2 = new Vector2(xa + sg * 42f * s, ry + 3f * s);
                AddQuadBezier(q0, c0, q1, 10, cw, cc);
                AddQuadBezier(q1, c1, q2, 8, cw, cc);
            }

            // Phase transition flare & sparks along rule
            if (phaseT >= HudPhaseAnim.FlareAt && phaseT < HudPhaseAnim.FlareAt + HudPhaseAnim.FlareDur + HudPhaseAnim.FlareFade)
            {
                HudPhaseAnim.Flare(phaseT, out float head, out float fa);
                if (fa > 0.01f)
                {
                    float hx = xa + (xb - xa) * head;
                    float tx = xa + (xb - xa) * Mathf.Max(0f, head - 0.55f);
                    AddGradientLine(tx, ry, hx, ry, Mathf.Max(1.5f, 2f * s), HudGeom.Rgb(0xFFDF8A, 0f), HudGeom.Rgb(0xFFF6D8, 0.95f * fa * alpha));
                    for (int k = 1; k <= 3; k++) AddCircle(hx, ry, (2f + 3f * k) * s, HudGeom.Rgb(0xFFDF8A, 0.12f * fa * alpha), 10);
                    AddCircle(hx, ry, 2.2f * s, HudGeom.Rgb(0xFFFDF2, fa * alpha), 8);
                    for (int k = 0; k < HudSparks.FlareSparkCount; k++)
                    {
                        var sp = HudSparks.FlareSpark(k, phaseT, xa, xb, ry, s);
                        if (sp.A > 0.01f) AddCircle(sp.X, sp.Y, sp.R, HudGeom.Rgb(0xFFE7A0, sp.A * alpha), 8);
                    }
                }
            }
        }

        // ---- Floating Damage / Heal / Kill / Overkill Numbers -------------------------------------------------------

        private void ResolveChannelAnchor(GroupState gs, string chName, HudFloatChannel ch, out float defAx, out float defAy)
        {
            float s = gs.Scale;
            Rect gr = gs.DrawnRect;
            defAx = gs.Model.Follow >= 0 ? gr.xMax - 6f * s : gr.xMax - 10f * s;
            defAy = gs.Model.Follow >= 0 ? gr.y + 14.5f * s : gr.y + 66f * s;

            for (int ti = 0; ti < gs.Texts.Count; ti++)
            {
                var tx = gs.Texts[ti];
                if (string.Equals(tx.FloatChannel, chName, StringComparison.Ordinal))
                {
                    defAx = HudGeom.FloatChannelAnchorX(gr, tx, s);
                    if (tx.Align == 2 && !string.IsNullOrEmpty(tx.Suffix)
                        && _texts.TryGetValue(tx, out var lts) && lts.SuffixMeasuredWidth > 1f)
                    {
                        defAx = gr.xMax + tx.X * s - lts.SuffixMeasuredWidth - 2f * s;
                    }
                    defAy = gr.y + tx.Y * s;
                    ch.LastAnchorX = defAx;
                    ch.LastAnchorY = defAy;
                    ch.HasLastAnchor = true;
                    return;
                }
            }

            // Match plate by id (co_1, helper_1, fiend_p_21) or sole plate in a fiend follow-group
            ModHudPlate matchedPlate = null;
            for (int pi = 0; pi < gs.Plates.Count; pi++)
            {
                var p = gs.Plates[pi];
                if (string.Equals(p.Id, chName, StringComparison.Ordinal)) { matchedPlate = p; break; }
            }
            if (matchedPlate == null && gs.Plates.Count == 1) matchedPlate = gs.Plates[0];
            if (matchedPlate != null && _plates.TryGetValue(matchedPlate, out var ps))
            {
                float x0 = gs.Model.Follow >= 0 ? gr.x : gr.x + matchedPlate.X * s;
                float y0 = gs.Model.Follow >= 0 ? gr.y : gr.y + matchedPlate.Y * s;
                float w = gs.Model.Follow >= 0 ? gr.width : matchedPlate.Width * s;
                float h = gs.Model.Follow >= 0 ? gr.height : matchedPlate.Height * s;
                float x1 = x0 + w, y1 = y0 + h;
                if (matchedPlate.Style == ModHudPlateStyle.CoBoss)
                {
                    float rightEdge = x1 - 16f * s;
                    float maxW = 0f;
                    if (matchedPlate.ShowMaxHp && matchedPlate.MaxHp > 0)
                    {
                        float maxSize = Mathf.Max(10f, matchedPlate.MaxSize * s);
                        string maxStr = HudTextFormat.CachedSlashMax(matchedPlate.MaxHp, ref ps.CachedMaxVal, ref ps.CachedMaxStr);
                        maxW = EstimateTextWidth(maxStr, maxSize, 0f);
                    }
                    defAx = rightEdge - maxW - (maxW > 0f ? 2f * s : 0f);
                    defAy = y0 + 20f * s;
                }
                else if (matchedPlate.Style == ModHudPlateStyle.Ink)
                {
                    float inset = 2f * s;
                    float ix0 = x0 + inset, ix1 = x1 - inset;
                    float by0 = y0 + 2f * s, by1 = y1 - 2f * s;
                    float iw = Mathf.Max(4f, ix1 - ix0);
                    float tip = Mathf.Min(11f * s, iw * 0.25f);
                    float padL = ix0 + tip + 2f * s, padR = ix1 - tip - 2f * s;
                    float hpSize = Mathf.Max(10f, matchedPlate.HpSize * s);
                    string hpStr = matchedPlate.MaxHp > 0 ? HudTextFormat.CachedNumber(matchedPlate.Hp, ref ps.CachedHpVal, ref ps.CachedHpStr) : "";
                    float hpW = EstimateTextWidth(hpStr, hpSize, 0.3f * s);
                    float compRight = (padL + padR + hpW) * 0.5f;
                    defAx = compRight + (padR - compRight) * ps.FullFactor;
                    float ly = by1 - 5f * s;
                    defAy = by0 + (ly - by0) * 0.80f;
                }
                else
                {
                    float bx0 = x0 + 2f * s, bx1 = x1 - 2f * s, by1 = y1 - 2f * s;
                    bool hasText = (matchedPlate.Style == ModHudPlateStyle.Tile && (matchedPlate.ShowName || matchedPlate.ShowHp))
                        || matchedPlate.Style == ModHudPlateStyle.Numbers;
                    float by0 = by1 - (hasText ? 4f : 6f) * s;
                    defAx = bx1 - 4f * s;
                    defAy = by0 - 2f * s;
                }
                ch.LastAnchorX = defAx;
                ch.LastAnchorY = defAy;
                ch.HasLastAnchor = true;
                return;
            }

            if (ch.HasLastAnchor)
            {
                defAx = ch.LastAnchorX;
                defAy = ch.LastAnchorY;
            }
            else
            {
                ch.LastAnchorX = defAx;
                ch.LastAnchorY = defAy;
                ch.HasLastAnchor = true;
            }
        }

        private void DrawFloats(GroupState gs, double now, float alpha)
        {
            int cacheIdx = 0;
            foreach (var kv in gs.Channels)
            {
                var ch = kv.Value;
                ResolveChannelAnchor(gs, kv.Key, ch, out float defAx, out float defAy);
                DrawFloatChannel(ch, gs.DrawnRect, gs.Scale, defAx, defAy, now, alpha, ref cacheIdx);
            }
        }

        private void DrawFloatChannel(HudFloatChannel ch, Rect gr, float s, float defAx, float defAy, double now, float alpha, ref int cacheIdx)
        {
            for (int i = 0; i < HudFloatChannel.Slots; i++)
            {
                if (!ch.Sample(i, now, out var l)) continue;
                float sc = l.BaseScale;
                float us = sc * s;
                float baseFont = Mathf.Max(10f, 21f * us);
                float baseAx = (l.AnchorX == 0f && l.AnchorY == 0f) ? defAx : (l.AnchorX < 0f ? gr.xMax + l.AnchorX * s : gr.x + l.AnchorX * s);
                float restAy = (l.AnchorX == 0f && l.AnchorY == 0f) ? defAy : gr.y + l.AnchorY * s;
                float ay = restAy + l.Dy * us;
                string txt = l.Text;
                if (txt == null)
                {
                    int ci = (cacheIdx++) % _floatCachedVals.Length;
                    int signedVal = l.Kind == ModHudFloatKind.Heal ? Math.Abs(l.Value) : -Math.Abs(l.Value);
                    txt = HudTextFormat.CachedSignedDelta(signedVal, ref _floatCachedVals[ci], ref _floatCachedStrs[ci]);
                }

                if (l.Kind == ModHudFloatKind.Overkill)
                {
                    var ov = HudOverkillStyle.Of(l.OverkillStyle);
                    float la = l.Alpha * alpha;
                    ov.Shake(l.Kt, out float sx, out float sy);
                    float ox = sx * us, oy = sy * us;
                    float nx = baseAx + ox, ny = ay + oy;
                    float h = baseFont * l.Scale;
                    float restNumW = EstimateTextWidth(txt, baseFont, 0.4f * us);
                    float scaledW = restNumW * l.Scale;
                    float cx = nx - scaledW * 0.5f;
                    float cy = ny - h * 0.42f;

                    // 1. Dual elliptical radial bloom behind overkill number (matching BarRenderer.HpBars.cs glow_fan)
                    ov.Bloom(l.Kt, out float ba, out float br);
                    if (ba > 0.004f && la > 0.002f)
                    {
                        float rxb = (scaledW * 0.5f + ov.BloomR * us) * br;
                        float ryb = (h * 0.6f + ov.BloomR * 0.45f * us) * br;
                        AddGlowFan(cx, cy, rxb, ryb, ov.Glow, 0.55f * ba * la);
                        AddGlowFan(cx, cy, rxb * 0.55f, ryb * 0.55f, ov.Hot, 0.35f * ba * la);
                    }

                    // 2. Expanding elliptical ring with tapering stroke (matching BarRenderer.HpBars.cs ellipse)
                    ov.RingAt(l.Kt, out float rr, out float ra);
                    if (ra > 0.004f && la > 0.002f)
                    {
                        float rxr = (scaledW * 0.5f + 10f * us) + ov.BloomR * 1.3f * us * rr;
                        float ryr = h * 0.55f + ov.BloomR * 0.5f * us * rr;
                        float rw = Mathf.Max(1f, 2.2f * (1f - rr) * us + 0.6f);
                        AddEllipseOutline(cx, cy, rxr, ryr, rw, HudGeom.Rgb(ov.BurstRgb, ra * la), 40);
                    }

                    // 3. Look D: OVERKILL word actor strictly BEHIND the number (_underLabelLayer)
                    if (ov.HasWordActor)
                    {
                        ov.WordAt(l.Kt, out float wa, out float travel, out float wpx, out float lsEm, out float wHalo, out uint wrgb);
                        if (wa > 0.004f)
                        {
                            float baseWSize = Mathf.Max(10f, ov.WordPxTo * us);
                            float curWSize = Mathf.Max(10f, wpx * us);
                            float wk = curWSize / baseWSize;
                            float tls = lsEm * wpx * us;
                            // Lane B412: the same letter layout and placement as the float words
                            float tw = HudWordLayout.Layout(OverkillLetterEm, OverkillLetters.Length, baseWSize, wk, tls, _wordGx);
                            float wcx = ov.WordCenterX(baseAx, restNumW);
                            float wcy = ov.WordCentreY(travel, restAy, baseFont, us);
                            float wx0 = wcx - tw * 0.5f;
                            float wbl = wcy + curWSize * HudOverkillStyle.WordCap * 0.5f;
                            float wty = wbl - curWSize * 0.92f;
                            // Step back while the crimson number is readable; come forward as the number fades
                            float waEff = wa * alpha * (1f - 0.5f * travel * l.Alpha);
                            float haloPx = wHalo * us;

                            // Each letter burns on its own (alpha, rise, heat); the shared placement lays them down
                            int gl = OverkillLetters.Length;
                            for (int gi = 0; gi < gl; gi++)
                            {
                                ov.WordGlyph(gi, gl, l.Kt, out _wordGlyphAlpha[gi], out _wordGlyphDy[gi], out float gheat);
                                _wordGlyphCol[gi] = HudPhaseAnim.BurnRgb(wrgb, gheat);
                            }
                            PlaceTrackedWord(new TrackedWord
                            {
                                Letters = OverkillLetters, Count = gl, Xs = _wordGx, Size = baseWSize, Scale = wk,
                                Left = wx0, Top = wty, Unit = us, Rgb = wrgb, Alpha = waEff,
                                GlyphAlpha = _wordGlyphAlpha, GlyphDy = _wordGlyphDy, GlyphCol = _wordGlyphCol,
                                UnderLayer = true, HaloPx = haloPx,
                            });

                            // Rising burn-away embers during the last 840 ms (drawn OVER text on _frontCanvas)
                            if (l.Kt >= ov.WordFadeFrom)
                            {
                                double bt = l.Kt - ov.WordFadeFrom;
                                for (int ei = 0; ei < HudSparks.BurnEmberCount; ei++)
                                {
                                    var em = HudSparks.BurnEmber(ei, bt, wx0, tw, wbl, us);
                                    if (em.A <= 0.01f) continue;
                                    AddFrontCircle(em.X, em.Y, em.R * 3.2f, HudGeom.Rgb(0xFF8A2A, em.A * 0.22f * alpha), 12);
                                    AddFrontCircle(em.X, em.Y, em.R * 1.8f, HudGeom.Rgb(0xFF8A2A, em.A * 0.30f * alpha), 10);
                                    AddFrontCircle(em.X, em.Y, Mathf.Max(0.8f, em.R), HudGeom.Rgb(em.Hot ? 0xFFE7A0u : 0xFFB25Au, em.A * alpha), 8);
                                }
                            }
                        }
                    }

                    // 4. Overkill number itself: white-hot easing to vertical gradient (ov.Top -> ov.Bottom), soft glow, sub-pixel scale
                    if (la > 0.002f)
                    {
                        float heat = ov.Heat(l.Kt);
                        uint nTop = HudGeom.MixRgb(ov.Top, ov.Hot, heat);
                        uint nBot = HudGeom.MixRgb(ov.Bottom, ov.Hot, heat * 0.85f);
                        uint nMid = HudGeom.MixRgb(nTop, nBot, 0.55f);
                        uint nLow = HudGeom.MixRgb(nTop, nBot, 0.80f);
                        // Soft coloured glow tight behind the digits
                        AddGlowFan(cx, cy, scaledW * 0.55f + 6f * us, h * 0.65f + 5f * us, ov.Glow, 0.34f * la);
                        // Render at fixed peak font size and apply smooth sub-pixel transform scale so the stamp punch never snaps
                        float peakFont = Mathf.Max(10f, baseFont * ov.ScalePeak);
                        float nk = (baseFont * l.Scale) / peakFont;
                        PlaceLabel(txt, "barlow", peakFont, 0.4f * us * ov.ScalePeak, nTop, la,
                            nx, ny - peakFont * 0.94f * nk, 2, true, false, nk, nk, 0f,
                            true, nMid, nLow, nBot);
                    }

                    // 5. Burst rays or embers drawn OVER the number (_frontCanvas, white-hot every 3rd particle)
                    if (la > 0.002f)
                    {
                        for (int k = 0; k < ov.BurstCount; k++)
                        {
                            ov.BurstParticle(k, l.Kt, out float px, out float py, out float pr, out float pa, out float ang, out float dist);
                            if (pa <= 0.004f) continue;
                            float bx = cx + px * us, by = cy + py * us;
                            uint pcol = (k % 3 == 0) ? ov.Hot : ov.BurstRgb;
                            float paEff = pa * la;
                            if (ov.Rays)
                            {
                                float dx = Mathf.Cos(ang) * 1.6f, dy = Mathf.Sin(ang) * 0.75f;
                                float dlen = Mathf.Sqrt(dx * dx + dy * dy);
                                if (dlen > 1e-4f) { dx /= dlen; dy /= dlen; }
                                float len = Mathf.Min(dist, 16f) * us;
                                AddFrontLine(bx - dx * len, by - dy * len, bx, by, Mathf.Max(1f, pr * us), HudGeom.Rgb(pcol, paEff));
                            }
                            else
                            {
                                AddFrontCircle(bx, by, pr * 2.6f * us, HudGeom.Rgb(ov.Glow, 0.25f * paEff), 10);
                                AddFrontCircle(bx, by, Mathf.Max(0.8f, pr * us), HudGeom.Rgb(pcol, paEff), 8);
                            }
                        }
                    }

                    // 6. Classic tag (looks A / B / C): strikes in from 1.6x spacing after 40 ms delay, damped shake
                    if (!ov.HasWordActor && la > 0.002f)
                    {
                        ov.TagAt(l.Kt, out float tga, out float spread);
                        if (tga > 0.004f)
                        {
                            float tSize = Mathf.Max(10f, ov.TagPx * us);
                            float tls = 3.2f * us * spread;
                            float tagBase = ny - h - 3f * us;
                            PlaceLabel("OVERKILL", "cinzel", tSize, tls, ov.TagRgb, tga * la,
                                cx + ox * 0.5f, tagBase - tSize * 0.94f, 1, true, false, 1f, 1f, 0f);
                        }
                    }
                }
                else if (l.Alpha > 0.005f)
                {
                    uint topCol = l.Kind == ModHudFloatKind.Heal ? 0xD8FFF0u : 0xFFE8BCu;
                    uint botCol = l.Kind == ModHudFloatKind.Heal ? 0x3CC489u : 0xFF8A3Cu;
                    float numSize = baseFont * l.Scale;
                    PlaceLabel(txt, "barlow", numSize, 0.4f * us, topCol, l.Alpha * alpha,
                        baseAx, ay - numSize * 0.94f, 2, true, false, 1f, 1f, 0f,
                        true, HudGeom.MixRgb(topCol, botCol, 0.55f), HudGeom.MixRgb(topCol, botCol, 0.80f), botCol);
                }
            }
        }

        // ---- Pooled SDF Label placement (fill-over-outline + smooth clipped vertical gradients, zero layout thrash) --

        private static Label MakeRawLabel()
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.position = Position.Absolute;
            l.style.left = 0; l.style.top = 0;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.overflow = Overflow.Visible;
            l.style.unityTextOutlineWidth = HudHeraldStyle.FillOutlineWidth;
            return l;
        }

        private static void ApplyLabelMetrics(Label l, string text, StyleFontDefinition fontDef, float size, float ls,
            TextAnchor align, float maxW, bool textChanged, bool fontChanged, bool sizeChanged, bool lsChanged, bool alignChanged, bool maxWChanged)
        {
            var st = l.style;
            if (textChanged) l.text = text;
            if (fontChanged) st.unityFontDefinition = fontDef;
            if (sizeChanged) st.fontSize = size;
            if (lsChanged || (sizeChanged && Mathf.Abs(ls) > 0.001f))
                st.letterSpacing = new Length(HudHeraldStyle.LetterSpacingToTextCoreUnits(ls, size), LengthUnit.Pixel);
            if (alignChanged) st.unityTextAlign = align;
            if (maxWChanged)
            {
                if (maxW > 0f) { st.maxWidth = maxW; st.overflow = Overflow.Hidden; st.textOverflow = TextOverflow.Ellipsis; }
                else { st.maxWidth = new StyleLength(StyleKeyword.None); st.overflow = Overflow.Visible; st.textOverflow = TextOverflow.Clip; }
            }
        }

        private float PlaceLabel(string text, string font, float size, float ls, uint rgb, float alpha,
            float x, float y, int align, bool outline, bool watermark, float sx, float sy, float maxW,
            bool gradient = false, uint colorMid = 0, uint colorLow = 0, uint colorBot = 0,
            bool underLayer = false, float haloRadius = 0f, uint haloColor = 0, TextState word = null)
        {
            if (string.IsNullOrEmpty(text) || alpha <= 0.002f) return 0f;
            var pool = underLayer ? _underLabels : _labels;
            var layer = underLayer ? _underLabelLayer : _labelLayer;
            PooledLabel pl = null;
            if (watermark && word != null)
            {
                // Lane B494: the label prepared for this word (PrepareWatermarkLabel) is the one its draws take, so its
                // first draw makes nothing
                var own = word.PreparedLabel;
                if (own != null && !own.Used && own.Watermark
                    && string.Equals(own.Text, text, StringComparison.Ordinal) && string.Equals(own.Font, font, StringComparison.Ordinal))
                    pl = own;
            }
            if (pl == null)
            {
                bool full = pool.Count >= MaxPooledLabels;
                for (int i = 0; i < pool.Count; i++)
                {
                    var candidate = pool[i];
                    if (candidate.Used) continue;
                    // Lane B494 (its review): a label kept for another watermark word is taken by one only when nothing
                    // else is free (a label of any other kind takes any free label, as before)
                    if (watermark && !full && candidate.ReservedFor != null && candidate.ReservedFor != word) continue;
                    pl = candidate;
                    break;
                }
            }
            if (pl == null)
            {
                if (pool.Count >= MaxPooledLabels) return 0f;
                if (watermark) WatermarkLabelsMade++;
                var c = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
                c.style.position = Position.Absolute;
                c.style.left = 0; c.style.top = 0;
                c.style.overflow = Overflow.Visible;
                var stroke = MakeRawLabel();
                var fill = MakeRawLabel();
                c.Add(stroke);
                c.Add(fill);
                layer.Add(c);
                pl = new PooledLabel { Container = c, Stroke = stroke, Fill = fill };
                pool.Add(pl);
            }
            // Lane B494 (its review): a watermark word keeps the label placed for it (its preparation's, then its draws'),
            // and lets its last one go; a label taken from another word is no longer that word's: it is prepared again
            // before it next shows
            var keeper = pl.ReservedFor;
            if (keeper != null && keeper != word) keeper.PreparedLabel = null;
            pl.ReservedFor = word;
            if (word != null)
            {
                var last = word.PreparedLabel;
                if (last != null && last != pl && last.ReservedFor == word) last.ReservedFor = null;
                word.PreparedLabel = pl;
            }
            pl.Used = true;

            var cst = pl.Container.style;
            if (cst.display != DisplayStyle.Flex) cst.display = DisplayStyle.Flex;

            bool textChanged = !ReferenceEquals(pl.Text, text) && !string.Equals(pl.Text, text, StringComparison.Ordinal);
            bool fontChanged = !string.Equals(pl.Font, font, StringComparison.Ordinal);
            bool watermarkChanged = pl.Watermark != watermark;
            bool needFont = fontChanged || watermarkChanged;
            bool sizeChanged = Mathf.Abs(pl.Size - size) > 0.05f;
            bool lsChanged = float.IsNaN(pl.Ls) || Mathf.Abs(pl.Ls - ls) > 0.05f;
            bool alignChanged = pl.Align != align;
            bool maxWChanged = Mathf.Abs(pl.MaxW - maxW) > 0.25f;

            StyleFontDefinition fontDef = default;
            if (needFont)
            {
                pl.Font = font;
                fontDef = watermark ? ModFontRegistry.ResolveWatermark(font) : ModFontRegistry.Resolve(font);
            }
            // Lane B494: a watermark new to this label draws with every glyph in place: the warm-up (WarmWatermarkFonts)
            // added them frames ago, and what it had not finished is added here, at once.
            if (watermark && (needFont || textChanged) && ModFontRegistry.WarmWatermark(font, text, 0, onDraw: true) > 0)
                NoteWarmFont(font);
            if (textChanged) pl.Text = text;
            if (sizeChanged) pl.Size = size;
            if (lsChanged) pl.Ls = ls;
            if (alignChanged) pl.Align = align;
            if (maxWChanged) pl.MaxW = maxW;

            var ta = align == 1 ? TextAnchor.UpperCenter : align == 2 ? TextAnchor.UpperRight : TextAnchor.UpperLeft;

            // Back stroke label (dark outline + soft outer drop shadow behind full-weight glyphs; never eats inward into fill!)
            float ow = HudHeraldStyle.BackingOutlineWidth(size, outline, watermark);
            bool wantStroke = outline || watermark;
            bool strokeReenabled = wantStroke && !(pl.Outline || pl.Watermark);
            bool strokeStyleDirty = pl.Outline != outline || watermarkChanged || Mathf.Abs(pl.OutlineWidth - ow) > 0.05f
                || Mathf.Abs(pl.StrokeSize - size) > 0.05f
                || Mathf.Abs(pl.HaloRadius - haloRadius) > 0.08f || ((watermark || haloRadius > 0.3f) && pl.HaloColor != (watermark ? rgb : haloColor));
            if (wantStroke)
            {
                if (pl.Stroke.style.display != DisplayStyle.Flex) pl.Stroke.style.display = DisplayStyle.Flex;
                if (strokeReenabled && !needFont)
                    fontDef = watermark ? ModFontRegistry.ResolveWatermark(font) : ModFontRegistry.Resolve(font);
                ApplyLabelMetrics(pl.Stroke, text, fontDef, size, ls, ta, maxW,
                    strokeReenabled || textChanged, strokeReenabled || needFont, strokeReenabled || sizeChanged,
                    strokeReenabled || lsChanged, strokeReenabled || alignChanged, strokeReenabled || maxWChanged);
                if (strokeStyleDirty)
                {
                    pl.Outline = outline;
                    pl.Watermark = watermark;
                    pl.OutlineWidth = ow;
                    pl.StrokeSize = size;
                    pl.HaloRadius = haloRadius;
                    pl.HaloColor = watermark ? rgb : haloColor;
                    var sst = pl.Stroke.style;
                    if (watermark)
                    {
                        // Center copy of staggered 9-copy soft-SDF watermark stack: faceAlpha = 0.50 * shadowAlpha makes
                        // UIElements' face-over-underlay SDF composite C0 continuous (no crisp edge, no hollow center).
                        float blur = HudHeraldStyle.WatermarkBlurRadius(size);
                        float cSh = HudHeraldStyle.WatermarkCenterShadowAlpha;
                        sst.color = (Color)HudGeom.Rgb(rgb, cSh * HudHeraldStyle.WatermarkFaceAlphaRatio);
                        sst.unityTextOutlineWidth = 0f;
                        sst.textShadow = new TextShadow
                        {
                            offset = Vector2.zero,
                            blurRadius = blur,
                            color = (Color)HudGeom.Rgb(rgb, cSh),
                        };
                    }
                    else if (haloRadius > 0.3f)
                    {
                        // Tight FINAL FORM-like coloured glow trace + crisp dark outline behind Look D OVERKILL letters
                        sst.color = new Color(0.015f, 0.015f, 0.045f, 0.85f);
                        sst.unityTextOutlineWidth = ow;
                        sst.unityTextOutlineColor = new Color(0.015f, 0.015f, 0.045f, 0.80f);
                        sst.textShadow = new TextShadow
                        {
                            offset = Vector2.zero,
                            blurRadius = Mathf.Clamp(haloRadius * 1.6f, 1.5f, 10f),
                            color = (Color)HudGeom.Rgb(haloColor, 0.62f),
                        };
                    }
                    else
                    {
                        sst.color = new Color(0.015f, 0.015f, 0.045f, 0.96f);
                        sst.unityTextOutlineWidth = ow;
                        sst.unityTextOutlineColor = new Color(0.015f, 0.015f, 0.045f, 0.94f);
                        sst.textShadow = new TextShadow
                        {
                            offset = new Vector2(0f, Mathf.Max(1f, size * 0.055f)),
                            blurRadius = Mathf.Max(2f, size * 0.13f),
                            color = new Color(0.015f, 0.015f, 0.045f, 0.85f),
                        };
                    }
                }
            }
            else
            {
                if (pl.Stroke.style.display != DisplayStyle.None) pl.Stroke.style.display = DisplayStyle.None;
                pl.Outline = false;
                pl.Watermark = false;
                pl.OutlineWidth = 0f;
                pl.StrokeSize = -1f;
                pl.HaloRadius = 0f;
            }

            // Front full-weight fill label (disabled completely on soft watermarks; unityTextOutlineWidth is ALWAYS 0)
            bool isCinzel = IsCinzelFont(font);
            bool padReset = false; // lane B491: the label stopped being a watermark on this call
            float measuredW;
            float estW;
            float lineH;
            if (watermark)
            {
                if (pl.Fill.style.display != DisplayStyle.None) pl.Fill.style.display = DisplayStyle.None;
                if (pl.GradWrap != null && pl.GradWrap.style.display != DisplayStyle.None)
                    pl.GradWrap.style.display = DisplayStyle.None;
                pl.HasGrad = false;

                // Staggered 8-copy inner/outer soft-SDF ring (total 9 copies with pl.Stroke center)
                bool wmCreated = false;
                if (pl.WatermarkCopies == null)
                {
                    pl.WatermarkCopies = new Label[HudHeraldStyle.WatermarkRingCopies];
                    for (int ri = 0; ri < pl.WatermarkCopies.Length; ri++)
                    {
                        var rl = MakeRawLabel();
                        pl.Container.Add(rl);
                        pl.WatermarkCopies[ri] = rl;
                    }
                    wmCreated = true;
                    WatermarkRingSetsMade++;
                }
                bool wmFull = wmCreated || watermarkChanged;
                // Lane B429: the text shader draws a glyph's face crisp, so the SDF shadows only soften its edges;
                // a real Gaussian filter on the container blurs the whole drawn word (a new list only when the size
                // changes, so steady frames allocate nothing)
                float sigma = HudHeraldStyle.WatermarkFilterSigma(size);
                if (Mathf.Abs(pl.FilterSigma - sigma) > 0.05f)
                {
                    pl.FilterSigma = sigma;
                    var blurFn = new FilterFunction(FilterFunctionType.Blur);
                    blurFn.AddParameter(new FilterParameter(sigma));
                    pl.Container.style.filter = new StyleList<FilterFunction>(new List<FilterFunction> { blurFn });
                }
                // Lane B491: the box is the word's grown by its outer ring and shadow (the filter draws only what lies
                // inside its element), and the word's own copies sit that same pad in from the box's edge
                float pad = HudHeraldStyle.WatermarkBoxPad(size);
                bool padChanged = Mathf.Abs(pl.BoxPad - pad) > 0.01f;
                if (padChanged)
                {
                    pl.BoxPad = pad;
                    pl.Stroke.style.left = pad;
                    pl.Stroke.style.top = pad;
                    pl.Tx = float.NaN; // the box's translate is the word's place minus the pad: place it again
                }
                bool wmMetrics = wmFull || textChanged || needFont || sizeChanged || lsChanged || alignChanged || maxWChanged;
                bool wmStyle = wmCreated || strokeStyleDirty || padChanged;
                if (wmMetrics || wmStyle)
                {
                    if (wmFull && !needFont) fontDef = ModFontRegistry.ResolveWatermark(font);
                    float blur = HudHeraldStyle.WatermarkBlurRadius(size);
                    for (int ri = 0; ri < pl.WatermarkCopies.Length; ri++)
                    {
                        var rl = pl.WatermarkCopies[ri];
                        var rst = rl.style;
                        if (rst.display != DisplayStyle.Flex) rst.display = DisplayStyle.Flex;
                        if (wmMetrics)
                        {
                            ApplyLabelMetrics(rl, text, fontDef, size, ls, ta, maxW,
                                wmFull || textChanged, wmFull || needFont, wmFull || sizeChanged,
                                wmFull || lsChanged, wmFull || alignChanged, wmFull || maxWChanged);
                        }
                        if (wmStyle)
                        {
                            HudHeraldStyle.WatermarkRingCopy(ri, size, out float ox, out float oy, out float rSh);
                            rst.left = pad + ox;
                            rst.top = pad + oy;
                            rst.color = (Color)HudGeom.Rgb(rgb, rSh * HudHeraldStyle.WatermarkFaceAlphaRatio);
                            rst.unityTextOutlineWidth = 0f;
                            rst.textShadow = new TextShadow
                            {
                                offset = Vector2.zero,
                                blurRadius = blur,
                                color = (Color)HudGeom.Rgb(rgb, rSh),
                            };
                        }
                    }
                }

                measuredW = (!textChanged && !sizeChanged && !lsChanged && !watermarkChanged && pl.Stroke.layout.width > 1f)
                    ? pl.Stroke.layout.width : 0f;
                estW = measuredW > 1f ? measuredW : HudGeom.EstimateTextWidth(text, size, ls, isCinzel);
                lineH = (!textChanged && !sizeChanged && !watermarkChanged && pl.Stroke.layout.height > 1f)
                    ? pl.Stroke.layout.height : size * 1.28f;
                // the filter draws only for an element with a size: the container takes the word's box
                // (HudHeraldStyle.WatermarkBox; lane B491: grown by the ring and the shadow, which the filter would trim)
                HudHeraldStyle.WatermarkBox(estW, lineH, maxW, size, out _, out _, out _, out float boxW, out float boxH);
                if (Mathf.Abs(pl.BoxW - boxW) > 0.5f || Mathf.Abs(pl.BoxH - boxH) > 0.5f)
                {
                    pl.BoxW = boxW; pl.BoxH = boxH;
                    cst.width = boxW;
                    cst.height = boxH;
                }
            }
            else
            {
                if (pl.FilterSigma >= 0f)
                {
                    pl.FilterSigma = -1f;
                    pl.Container.style.filter = StyleKeyword.Null;
                }
                if (pl.BoxW >= 0f)
                {
                    pl.BoxW = -1f; pl.BoxH = -1f;
                    cst.width = StyleKeyword.Null;
                    cst.height = StyleKeyword.Null;
                }
                if (pl.BoxPad > 0f)
                {
                    // reused as a plain label: its word's copies go back to the container's corner, the box to the word
                    pl.BoxPad = 0f;
                    pl.Stroke.style.left = StyleKeyword.Null;
                    pl.Stroke.style.top = StyleKeyword.Null;
                    pl.Tx = float.NaN;
                    padReset = true;
                }
                if (watermarkChanged && pl.WatermarkCopies != null)
                {
                    for (int ri = 0; ri < pl.WatermarkCopies.Length; ri++)
                        if (pl.WatermarkCopies[ri].style.display != DisplayStyle.None)
                            pl.WatermarkCopies[ri].style.display = DisplayStyle.None;
                }
                if (pl.Fill.style.display != DisplayStyle.Flex) pl.Fill.style.display = DisplayStyle.Flex;
                ApplyLabelMetrics(pl.Fill, text, fontDef, size, ls, ta, maxW,
                    watermarkChanged || textChanged, needFont, watermarkChanged || sizeChanged,
                    watermarkChanged || lsChanged, watermarkChanged || alignChanged, watermarkChanged || maxWChanged);

                bool wasGrad = pl.HasGrad;
                bool colChanged = pl.Color != rgb || pl.ColorMid != colorMid || pl.ColorLow != colorLow || pl.ColorBot != colorBot || pl.HasGrad != gradient;
                if (colChanged)
                {
                    pl.Color = rgb;
                    pl.ColorMid = colorMid;
                    pl.ColorLow = colorLow;
                    pl.ColorBot = colorBot;
                    pl.HasGrad = gradient;
                    pl.Fill.style.color = (Color)HudGeom.Rgb(rgb, 1f);
                }

                measuredW = (!textChanged && !sizeChanged && !lsChanged && !watermarkChanged && pl.Fill.layout.width > 1f)
                    ? pl.Fill.layout.width : 0f;
                estW = measuredW > 1f ? measuredW : HudGeom.EstimateTextWidth(text, size, ls, isCinzel);
                lineH = (!textChanged && !sizeChanged && !watermarkChanged && pl.Fill.layout.height > 1f)
                    ? pl.Fill.layout.height : size * 1.28f;

                if (gradient)
                {
                    // Keep Fill laid out (for exact width/height measurement) but hidden behind crisp clipped gradient slices
                    if (pl.Fill.style.visibility != Visibility.Hidden) pl.Fill.style.visibility = Visibility.Hidden;
                    if (pl.GradWrap == null)
                    {
                        pl.GradWrap = new VisualElement { pickingMode = PickingMode.Ignore };
                        pl.GradWrap.style.position = Position.Absolute;
                        pl.GradWrap.style.left = 0; pl.GradWrap.style.top = 0;
                        pl.GradWrap.style.overflow = Overflow.Visible;
                        pl.Container.Add(pl.GradWrap);
                    }
                    if (pl.GradWrap.style.display != DisplayStyle.Flex) pl.GradWrap.style.display = DisplayStyle.Flex;

                    bool sliceMetricsChanged = textChanged || needFont || sizeChanged || lsChanged || alignChanged || maxWChanged || !wasGrad;
                    bool needSlices = colChanged || sliceMetricsChanged
                        || Mathf.Abs(pl.GradLineH - lineH) > 0.75f || Mathf.Abs(pl.GradWidth - estW) > 1f;
                    if (needSlices)
                    {
                        pl.GradLineH = lineH;
                        pl.GradWidth = estW;
                        UpdateGradientSlices(pl, text, font, size, ls, ta, maxW,
                            rgb, colorMid, colorLow, colorBot, estW, lineH, sliceMetricsChanged);
                    }
                }
                else
                {
                    if (pl.Fill.style.visibility != Visibility.Visible) pl.Fill.style.visibility = Visibility.Visible;
                    if (pl.GradWrap != null && pl.GradWrap.style.display != DisplayStyle.None)
                        pl.GradWrap.style.display = DisplayStyle.None;
                }
            }

            if (Mathf.Abs(pl.Opacity - alpha) > 0.003f) { pl.Opacity = alpha; cst.opacity = alpha; }

            float tx = align == 1 ? x - estW * sx * 0.5f : align == 2 ? x - estW * sx : x;
            // a watermark's box starts a pad left of and above its word, so the word itself stays at (tx, y)
            float vx = tx - pl.BoxPad * sx, vy = y - pl.BoxPad * sy;
            if (float.IsNaN(pl.Tx) || padReset || Mathf.Abs(pl.Tx - tx) > 0.005f || Mathf.Abs(pl.Ty - y) > 0.005f)
            {
                pl.Tx = tx; pl.Ty = y;
                cst.translate = new Translate(vx, vy);
            }
            if (Mathf.Abs(pl.ScaleX - sx) > 0.0005f || Mathf.Abs(pl.ScaleY - sy) > 0.0005f)
            {
                pl.ScaleX = sx; pl.ScaleY = sy;
                cst.transformOrigin = new TransformOrigin(0f, 0f);
                cst.scale = new Scale(new Vector2(sx, sy));
            }
            return measuredW;
        }

        private static void UpdateGradientSlices(PooledLabel pl, string text, string font,
            float size, float ls, TextAnchor align, float maxW, uint c0, uint c1, uint c2, uint c3,
            float estW, float lineH, bool metricsChanged)
        {
            int topPx = Mathf.Max(1, Mathf.RoundToInt(lineH * 0.20f));
            int botPx = Mathf.Max(topPx + 4, Mathf.RoundToInt(lineH * 0.80f));
            int fullH = Mathf.CeilToInt(lineH) + 12;
            int inner = Mathf.Clamp((botPx - topPx) / 2, 2, MaxGradSlices - 2);
            int total = inner + 2;
            int clipW = Mathf.CeilToInt(maxW > 0f ? Mathf.Min(estW, maxW) : estW) + 32;

            while (pl.Slices.Count < total)
            {
                var clip = new VisualElement { pickingMode = PickingMode.Ignore };
                clip.style.position = Position.Absolute;
                clip.style.left = 0;
                clip.style.overflow = Overflow.Hidden;
                var lbl = MakeRawLabel();
                clip.Add(lbl);
                pl.GradWrap.Add(clip);
                pl.Slices.Add(new GradSlice { Clip = clip, Label = lbl });
            }

            StyleFontDefinition fontDef = default;
            bool fontResolved = false;

            for (int i = 0; i < pl.Slices.Count; i++)
            {
                var sl = pl.Slices[i];
                if (i >= total)
                {
                    if (sl.Clip.style.display != DisplayStyle.None) sl.Clip.style.display = DisplayStyle.None;
                    continue;
                }
                if (sl.Clip.style.display != DisplayStyle.Flex) sl.Clip.style.display = DisplayStyle.Flex;

                int y0, y1;
                float t;
                if (i == 0) { y0 = 0; y1 = topPx; t = 0f; }
                else if (i <= inner)
                {
                    int k = i - 1;
                    y0 = topPx + (botPx - topPx) * k / inner;
                    y1 = topPx + (botPx - topPx) * (k + 1) / inner;
                    t = (k + 0.5f) / inner;
                }
                else { y0 = botPx; y1 = fullH; t = 1f; }

                int h = Mathf.Max(1, y1 - y0);
                if (sl.Top != y0) { sl.Top = y0; sl.Clip.style.top = y0; sl.Label.style.top = -y0; }
                if (sl.Height != h) { sl.Height = h; sl.Clip.style.height = h; }
                if (sl.Width != clipW) { sl.Width = clipW; sl.Clip.style.width = clipW; }

                uint col = HudHeraldStyle.SampleFourStop(t, c0, c1, c2, c3);
                if (sl.Color != col) { sl.Color = col; sl.Label.style.color = (Color)HudGeom.Rgb(col, 1f); }

                if (metricsChanged || !sl.MetricsReady)
                {
                    if (!fontResolved) { fontDef = ModFontRegistry.Resolve(font); fontResolved = true; }
                    sl.MetricsReady = true;
                    ApplyLabelMetrics(sl.Label, text, fontDef, size, ls, align, maxW,
                        true, true, true, true, true, true);
                }
            }
        }

        /// <summary>
        /// Lane B429: the room a plate of <paramref name="width"/> pixels leaves its name, beside its HP (and max HP) text,
        /// as each plate kind lays them out, and the name's width in its own font (<paramref name="nameW"/>).
        /// </summary>
        public static float PlateNameRoom(ModHudPlate p, string upperName, string hpText, float width, float s,
            out float nameW, string maxText = null)
        {
            float nameSize = Mathf.Max(10f, p.NameSize * s);
            float hpSize = Mathf.Max(10f, p.HpSize * s);
            bool cinzel = IsCinzelFont(p.FontName);
            switch (p.Style)
            {
                case ModHudPlateStyle.CoBoss:
                {
                    nameW = HudGeom.EstimateTextWidth(upperName, nameSize, 1.6f * s, cinzel);
                    float right = width - 16f * s;
                    if (hpText != null)
                    {
                        float maxW = maxText != null ? EstimateTextWidth(maxText, Mathf.Max(10f, p.MaxSize * s), 0f) : 0f;
                        right -= maxW + (maxW > 0f ? 2f * s : 0f) + EstimateTextWidth(hpText, hpSize, 0.3f * s) + 6f * s;
                    }
                    return right - 31f * s;
                }
                case ModHudPlateStyle.Ink:
                {
                    nameW = HudGeom.EstimateTextWidth(upperName, nameSize, HudHeraldStyle.FiendNameLetterSpacing * s, cinzel);
                    float iw = Mathf.Max(4f, width - 4f * s);
                    float tip = Mathf.Min(11f * s, iw * 0.25f);
                    float padL = 2f * s + tip + 2f * s, padR = width - 2f * s - tip - 2f * s;
                    return (hpText != null ? padR - EstimateTextWidth(hpText, hpSize, 0.3f * s) - 6f * s : padR) - padL;
                }
                default:
                {
                    nameW = HudGeom.EstimateTextWidth(upperName, nameSize, 0.5f * s, cinzel);
                    float left = 6f * s, right = width - 6f * s;
                    return (hpText != null ? right - hpText.Length * hpSize * 0.56f - 5f * s : right) - left;
                }
            }
        }

        /// <summary>
        /// Lane B429: the width a plate that follows a fiend takes so its name fits: <paramref name="baseW"/> pixels, or
        /// wider (up to <see cref="HudNameFit.MaxGrow"/> times) when the name would squeeze past
        /// <see cref="HudNameFit.PreferredSqueeze"/>. Plates laid out by a mod (helpers, co-bosses) keep their width.
        /// </summary>
        public static float FollowPlateWidth(ModHudPlate p, string upperName, string hpText, float baseW, float s)
        {
            if (string.IsNullOrEmpty(upperName) || !p.ShowName) return baseW;
            if (p.Style != ModHudPlateStyle.Ink && p.Style != ModHudPlateStyle.Tile) return baseW;
            float room = PlateNameRoom(p, upperName, hpText, baseW, s, out float nameW);
            return HudNameFit.GrownWidth(baseW, nameW, room);
        }

        private static bool IsCinzelFont(string font) =>
            string.Equals(font, "cinzel", StringComparison.OrdinalIgnoreCase)
            || string.Equals(font, "cinzel-bold", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// How large a text draws at its full size and where: DrawText and (lane B494) the warm-up's preparation of a
        /// watermark both take it from here, so a prepared label has the place and size of its first real draw.
        /// </summary>
        private static void TextMetrics(ModHudText t, GroupState gs, out float fontSize, out float ls, out bool isCinzel,
            out float x, out float y)
        {
            float s = gs.Scale;
            Rect gr = gs.DrawnRect;
            fontSize = Mathf.Max(10f, t.Size * s);
            ls = t.LetterSpacing * s;
            isCinzel = IsCinzelFont(t.Font);
            x = t.Align == 1 ? gr.x + gr.width * 0.5f + t.X * s
                : t.Align == 2 ? gr.xMax + t.X * s
                : gr.x + t.X * s;
            y = gr.y + t.Y * s;
        }

        private static float ComputeTextScale(ModHudText t, Rect gr, float s, string str, float fontSize, float ls, bool isCinzel, out float estW)
        {
            estW = HudGeom.EstimateTextWidth(str, fontSize, ls, isCinzel);
            float scale = 1f;
            if (t.PlateMargin > 0f && gr.width > 1f)
                scale = Mathf.Min(scale, HudHeraldStyle.FitPlateScale(gr.width, estW, s, t.PlateMargin, t.MinScale));
            if (t.MaxWidth > 0f && estW > t.MaxWidth * s)
                scale = Mathf.Min(scale, Mathf.Clamp((t.MaxWidth * s) / estW, t.MinScale, 1f));
            return scale;
        }

        private static float EstimateTextWidth(string text, float size, float ls) =>
            HudGeom.EstimateTextWidth(text, size, ls);

        // ---- Group placement & helpers -------------------------------------------------------------------------------

        private Rect PlaceAnchoredGroup(GroupState gs, float s, double dt)
        {
            var g = gs.Model;
            if (gs.Parent is { Shown: true } parent)
            {
                float pw = g.Width > 0f ? g.Width * s : parent.DrawnRect.width;
                float ph = g.Height * s;
                float px = g.Anchor == ModHudAnchor.Top || g.Anchor == ModHudAnchor.Center || g.Anchor == ModHudAnchor.Bottom
                    ? parent.DrawnRect.x + (parent.DrawnRect.width - pw) * 0.5f + g.X * s
                    : parent.DrawnRect.x + g.X * s;
                float py = parent.DrawnRect.y + g.Y * s;
                return new Rect(px, py, pw, ph);
            }

            float w = g.Width * s;
            float h = g.Height * s;
            if (g.AutoWidth)
            {
                // Keep centered between left margin and CTB bar on the right (matching HpBarLayout)
                float leftBound = 24f * s;
                float rightBound = _canvasW * (1630f / 1920f) - 12f * s;
                if (g.AvoidHud != ModHudAvoidHud.None)
                {
                    for (int i = 0; i < _hudKeepOuts.Count; i++)
                    {
                        var k = _hudKeepOuts[i];
                        var r = k.Bounds;
                        if (k.Dir == HudAvoidDir.Left && r.xMin > _canvasW * 0.65f && r.yMin < _canvasH * 0.35f)
                            rightBound = Mathf.Min(rightBound, r.xMin - 12f * s);
                        else if (k.Dir == HudAvoidDir.Right && r.xMax < _canvasW * 0.35f && r.yMin < _canvasH * 0.35f && r.yMax > g.Y * s)
                            leftBound = Mathf.Max(leftBound, r.xMax + 12f * s);
                    }
                }
                float cx = _canvasW * 0.5f;
                float half = Mathf.Min(cx - leftBound, rightBound - cx);
                float minW = g.MinWidth * s, maxW = g.MaxWidth * s;
                w = half * 2f >= minW ? Mathf.Clamp(half * 2f, minW, maxW) : Mathf.Min(maxW, Mathf.Max(minW, rightBound - leftBound));
            }

            float x, y;
            switch (g.Anchor)
            {
                case ModHudAnchor.Top:
                    x = (_canvasW - w) * 0.5f + g.X * s;
                    // Stay below the battle camera bar if drawn at top-center (unless the mod opted out of HUD avoidance)
                    float topY = g.Y * s;
                    if (g.AvoidHud != ModHudAvoidHud.None)
                    {
                        var camBound = FFXU.Runtime.UI.Battle.BattleCameraBar.DrawnBound;
                        if (camBound.width > 1f && _rootLayer != null)
                        {
                            var localCam = _rootLayer.WorldToLocal(camBound);
                            if (localCam.yMax + 4f * s > topY) topY = localCam.yMax + 4f * s;
                        }
                    }
                    y = topY;
                    break;
                case ModHudAnchor.TopLeft: x = 16f * s + g.X * s; y = 16f * s + g.Y * s; break;
                case ModHudAnchor.TopRight: x = _canvasW - 16f * s - w + g.X * s; y = 16f * s + g.Y * s; break;
                case ModHudAnchor.Center: x = (_canvasW - w) * 0.5f + g.X * s; y = (_canvasH - h) * 0.5f + g.Y * s; break;
                case ModHudAnchor.Bottom: x = (_canvasW - w) * 0.5f + g.X * s; y = _canvasH - 16f * s - h + g.Y * s; break;
                case ModHudAnchor.BottomLeft: x = 16f * s + g.X * s; y = _canvasH - 16f * s - h + g.Y * s; break;
                case ModHudAnchor.BottomRight: x = _canvasW - 16f * s - w + g.X * s; y = _canvasH - 16f * s - h + g.Y * s; break;
                case ModHudAnchor.Left: x = 16f * s + g.X * s; y = (_canvasH - h) * 0.5f + g.Y * s; break;
                default: x = _canvasW - 16f * s - w + g.X * s; y = (_canvasH - h) * 0.5f + g.Y * s; break;
            }
            return new Rect(x, y, w, h);
        }

        private bool TryProjectBattler(int index, out float x, out float y, out float depth)
        {
            if (SmoothedHead != null)
                return SmoothedHead(index, _canvasW, _canvasH, out x, out y, out depth);
            x = y = depth = 0f;
            var list = _host.State.Battlers;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b.Index != index) continue;
                if (!b.OnScreen) return false;
                x = b.X * _canvasW;
                y = b.Y * _canvasH;
                depth = b.Depth > 0f ? b.Depth : 10f;
                return true;
            }
            return false;
        }

        private static void ComputeShake(GroupState gs, double now)
        {
            double u = now - gs.ShakeStart;
            if (u < 0.0 || u >= gs.Model.ShakeDuration) { gs.ShakeDx = gs.ShakeDy = 0f; return; }
            float k = 1f - (float)(u / gs.Model.ShakeDuration);
            float w = (float)(u * Math.PI * 2.0 * 22.0);
            gs.ShakeDx = gs.Model.ShakeAmp * gs.Scale * k * k * Mathf.Sin(w);
            gs.ShakeDy = gs.Model.ShakeAmp * gs.Scale * 0.5f * k * k * Mathf.Cos(w * 1.3f);
        }

        private double MaxChannelRemainingWithChildren(GroupState gs, double now)
        {
            double max = MaxChannelRemaining(gs, now);
            foreach (var other in _groups.Values)
            {
                if (!ReferenceEquals(other.Parent, gs)) continue;
                double cr = MaxChannelRemaining(other, now);
                if (cr > max) max = cr;
            }
            return max;
        }

        private static double MaxChannelRemaining(GroupState gs, double now)
        {
            double max = 0.0;
            foreach (var ch in gs.Channels.Values)
            {
                double r = ch.Remaining(now);
                if (r > max) max = r;
            }
            return max;
        }

        private static Rect Union(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        private static string CachedUpper(string src, ref string cachedSrc, ref string cachedUpper)
        {
            if (ReferenceEquals(src, cachedSrc) && cachedUpper != null) return cachedUpper;
            cachedSrc = src;
            cachedUpper = string.IsNullOrEmpty(src) ? "" : src.ToUpperInvariant();
            return cachedUpper;
        }

        private static bool Wanted(ModShow show, bool battle, bool gameMenu) =>
            gameMenu ? (show & ModShow.Menus) != 0 : battle ? (show & ModShow.Battle) != 0 : (show & ModShow.Field) != 0;

        // ---- Sync models & float triggers from ModHost --------------------------------------------------------------

        private void SyncAddModels()
        {
            _hudVersion = _host.HudVersion;
            // Rebuild active group bindings while keeping gone groups addressable until ConsumeFloats + DetachAndRemoveGoneModels run.
            for (int i = 0; i < _host.HudGroups.Count; i++)
            {
                var g = _host.HudGroups[i];
                if (!_groups.TryGetValue(g, out var gs)) _groups[g] = gs = new GroupState { Model = g };
                gs.Bars.Clear();
                gs.Plates.Clear();
                gs.Texts.Clear();
                gs.Parent = null;
                _groupsByKey[g.ModId + "\0" + g.Id] = gs;
            }
            for (int i = 0; i < _host.HudGroups.Count; i++)
            {
                var g = _host.HudGroups[i];
                if (!string.IsNullOrEmpty(g.ParentId)
                    && _groups.TryGetValue(g, out var gs)
                    && _groupsByKey.TryGetValue(g.ModId + "\0" + g.ParentId, out var parent)
                    && !ReferenceEquals(parent, gs))
                {
                    gs.Parent = parent;
                }
            }

            _goneBars.Clear();
            foreach (var b in _bars.Keys) if (!ContainsRef(_host.HudBars, b)) _goneBars.Add(b);
            for (int i = 0; i < _goneBars.Count; i++) _bars.Remove(_goneBars[i]);
            for (int i = 0; i < _host.HudBars.Count; i++)
            {
                var b = _host.HudBars[i];
                if (!_bars.ContainsKey(b)) _bars[b] = new BarState { Model = b };
                if (_groupsByKey.TryGetValue(b.ModId + "\0" + b.GroupId, out var gs)) gs.Bars.Add(b);
            }

            _gonePlates.Clear();
            foreach (var p in _plates.Keys) if (!ContainsRef(_host.HudPlates, p)) _gonePlates.Add(p);
            for (int i = 0; i < _gonePlates.Count; i++) _plates.Remove(_gonePlates[i]);
            for (int i = 0; i < _host.HudPlates.Count; i++)
            {
                var p = _host.HudPlates[i];
                if (!_plates.ContainsKey(p)) _plates[p] = new PlateState { Model = p };
                if (_groupsByKey.TryGetValue(p.ModId + "\0" + p.GroupId, out var gs)) gs.Plates.Add(p);
            }

            _goneTexts.Clear();
            foreach (var t in _texts.Keys) if (!ContainsRef(_host.HudTexts, t)) _goneTexts.Add(t);
            for (int i = 0; i < _goneTexts.Count; i++)
            {
                // Lane B494 (its review): the label kept for a word that is gone (a reload made a new model) is free
                // for the next one, so a reload does not leave a label behind each time
                if (_texts.TryGetValue(_goneTexts[i], out var gone) && gone.PreparedLabel != null
                    && gone.PreparedLabel.ReservedFor == gone)
                    gone.PreparedLabel.ReservedFor = null;
                _texts.Remove(_goneTexts[i]);
            }
            for (int i = 0; i < _host.HudTexts.Count; i++)
            {
                var t = _host.HudTexts[i];
                if (!_texts.ContainsKey(t)) _texts[t] = new TextState { Model = t };
                if (_groupsByKey.TryGetValue(t.ModId + "\0" + t.GroupId, out var gs)) gs.Texts.Add(t);
            }
        }

        private void DetachAndRemoveGoneModels(double now, bool battle)
        {
            _goneGroups.Clear();
            foreach (var g in _groups.Keys) if (!ContainsRef(_host.HudGroups, g)) _goneGroups.Add(g);
            for (int i = 0; i < _goneGroups.Count; i++)
            {
                var g = _goneGroups[i];
                if (_groups.TryGetValue(g, out var gs))
                {
                    var mod = _host.Find(g.ModId);
                    bool sameGen = mod is { Running: true } && mod.HudClearSeq == g.ClearSeq;
                    bool keepHere = battle || !IsBattleOnly(g.Show);
                    if (sameGen && keepHere && g.KeepForFloats && gs.Channels.Count > 0)
                    {
                        foreach (var kv in gs.Channels)
                        {
                            var ch = kv.Value;
                            if (ch.Remaining(now) <= 0.0) continue;
                            ResolveChannelAnchor(gs, kv.Key, ch, out float ax, out float ay);
                            _detached.Detach(g.ModId, ch, gs.DrawnRect, gs.Scale, ax, ay, now, g.Id, kv.Key, g.Show, g.ClearSeq, g.Follow);
                        }
                    }
                    string key = g.ModId + "\0" + g.Id;
                    if (_groupsByKey.TryGetValue(key, out var cur) && ReferenceEquals(cur, gs))
                        _groupsByKey.Remove(key);
                    _groups.Remove(g);
                }
            }
        }

        private void PruneDetached(double now)
        {
            _detached.Prune(now);
            for (int i = 0; i < _detached.Capacity; i++)
            {
                ref var e = ref _detached.At(i);
                if (!e.Active) continue;
                if (_host.Find(e.ModId) is not { Running: true } mod || mod.HudClearSeq != e.ClearSeq)
                    e = default;
            }
        }

        private void ConsumeFloats(double now, bool battle)
        {
            var list = _host.HudFloats;
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (f.Seq <= _lastFloatSeq) continue;
                _lastFloatSeq = f.Seq;
                string key = string.IsNullOrEmpty(f.Channel) ? "default" : f.Channel;
                if (!_groupsByKey.TryGetValue(f.ModId + "\0" + f.GroupId, out var gs))
                {
                    // Group already removed: refine an in-flight detached float on promote, else preserve a new orphan float in battle.
                    if (_host.Find(f.ModId) is { Running: true } mod)
                    {
                        if (f.Promote)
                        {
                            _detached.TryPromote(f.ModId, f.GroupId, key, f.Value, f.Kind, f.OverkillStyle, f.Scale, f.X, f.Y, now);
                            continue;
                        }
                        if (!battle) continue;
                        var orphan = new HudFloatChannel();
                        orphan.Spawn(f.Value, f.Kind, f.OverkillStyle, f.Scale, f.X, f.Y, now, false);
                        float sc = _canvasH > 1f ? Mathf.Max(0.35f, _canvasH / 1080f) : 1f;
                        float cx = _canvasW > 1f ? _canvasW * 0.5f : 640f;
                        float cy = _canvasH > 1f ? _canvasH * 0.25f : 220f;
                        _detached.Detach(f.ModId, orphan, new Rect(cx - 200f * sc, cy, 400f * sc, 60f * sc), sc, cx, cy, now, f.GroupId, key, ModShow.Battle, mod.HudClearSeq);
                    }
                    continue;
                }
                if (!gs.Channels.TryGetValue(key, out var ch))
                {
                    if (f.Promote)
                    {
                        _detached.TryPromote(f.ModId, f.GroupId, key, f.Value, f.Kind, f.OverkillStyle, f.Scale, f.X, f.Y, now);
                        continue;
                    }
                    if (gs.Channels.Count >= MaxChannelsPerGroup)
                    {
                        key = "default";
                        if (!gs.Channels.TryGetValue(key, out ch)) gs.Channels[key] = ch = new HudFloatChannel();
                    }
                    else
                    {
                        gs.Channels[key] = ch = new HudFloatChannel();
                    }
                }
                ch.Spawn(f.Value, f.Kind, f.OverkillStyle, f.Scale, f.X, f.Y, now, f.Promote);
            }
            _host.ClearConsumedFloats(_lastFloatSeq);
        }

        private static bool ContainsRef<T>(IReadOnlyList<T> list, T item) where T : class
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return true;
            return false;
        }

        // ---- Zero-GC Mesh Primitives ---------------------------------------------------------------------------------

        private void AddGlassPoly(Vector2[] pts, int n, Texture tex, float alpha)
        {
            if (n < 3 || _canvas.GlassVertCount + n > MaxGlassVerts || _canvas.GlassIndexCount + (n - 2) * 3 > MaxGlassIndices) return;
            _canvas.GlassTex = tex;
            int v0 = _canvas.GlassVertCount;
            bool flip = IsCcw(pts, n);
            var tint = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
            for (int i = 0; i < n; i++)
            {
                float u = Mathf.Clamp01(pts[i].x / _canvasW);
                // UI Toolkit Vertex.uv uses bottom-up (0,0)=bottom-left .. (1,1)=top-right on all backends (matches Background.FromRenderTexture).
                float v = 1f - Mathf.Clamp01(pts[i].y / _canvasH);
                _canvas.GlassVerts[_canvas.GlassVertCount++] = new Vertex
                {
                    position = new Vector3(pts[i].x, pts[i].y, Vertex.nearZ),
                    tint = tint,
                    uv = new Vector2(u, v),
                };
            }
            for (int i = 1; i < n - 1; i++)
            {
                _canvas.GlassIndices[_canvas.GlassIndexCount++] = (ushort)v0;
                _canvas.GlassIndices[_canvas.GlassIndexCount++] = (ushort)(v0 + (flip ? i + 1 : i));
                _canvas.GlassIndices[_canvas.GlassIndexCount++] = (ushort)(v0 + (flip ? i : i + 1));
            }
        }

        private static bool IsCcw(Vector2[] pts, int n) =>
            ((pts[1].x - pts[0].x) * (pts[2].y - pts[0].y) - (pts[1].y - pts[0].y) * (pts[2].x - pts[0].x)) < 0f;

        private void AddConvexPoly(Vector2[] pts, int n, Color32 col)
        {
            if (n < 3 || col.a == 0) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + n > verts.Length || ic + (n - 2) * 3 > indices.Length) return;
            int v0 = vc;
            bool flip = IsCcw(pts, n);
            for (int i = 0; i < n; i++)
                verts[vc++] = new Vertex { position = new Vector3(pts[i].x, pts[i].y, Vertex.nearZ), tint = col };
            for (int i = 1; i < n - 1; i++)
            {
                indices[ic++] = (ushort)v0;
                indices[ic++] = (ushort)(v0 + (flip ? i + 1 : i));
                indices[ic++] = (ushort)(v0 + (flip ? i : i + 1));
            }
        }

        private void AddVertGradientPoly(Vector2[] pts, int n, float y0, float y1, Color32 top, Color32 bot)
        {
            if (n < 3 || _canvas.VertCount + n > MaxVerts || _canvas.IndexCount + (n - 2) * 3 > MaxIndices) return;
            float inv = Math.Abs(y1 - y0) > 1e-4f ? 1f / (y1 - y0) : 0f;
            int v0 = _canvas.VertCount;
            bool flip = IsCcw(pts, n);
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.Clamp01((pts[i].y - y0) * inv);
                _canvas.Verts[_canvas.VertCount++] = new Vertex
                {
                    position = new Vector3(pts[i].x, pts[i].y, Vertex.nearZ),
                    tint = Color32.Lerp(top, bot, t),
                };
            }
            for (int i = 1; i < n - 1; i++)
            {
                _canvas.Indices[_canvas.IndexCount++] = (ushort)v0;
                _canvas.Indices[_canvas.IndexCount++] = (ushort)(v0 + (flip ? i + 1 : i));
                _canvas.Indices[_canvas.IndexCount++] = (ushort)(v0 + (flip ? i : i + 1));
            }
        }

        private void AddHorizGradientPoly(Vector2[] pts, int n, float x0, float x1, Color32 left, Color32 right)
        {
            if (n < 3) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + n > verts.Length || ic + (n - 2) * 3 > indices.Length) return;
            float inv = Math.Abs(x1 - x0) > 1e-4f ? 1f / (x1 - x0) : 0f;
            int v0 = vc;
            bool flip = IsCcw(pts, n);
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.Clamp01((pts[i].x - x0) * inv);
                verts[vc++] = new Vertex
                {
                    position = new Vector3(pts[i].x, pts[i].y, Vertex.nearZ),
                    tint = Color32.Lerp(left, right, t),
                };
            }
            for (int i = 1; i < n - 1; i++)
            {
                indices[ic++] = (ushort)v0;
                indices[ic++] = (ushort)(v0 + (flip ? i + 1 : i));
                indices[ic++] = (ushort)(v0 + (flip ? i : i + 1));
            }
        }

        private void AddThreeStopPoly(Vector2[] pts, int n, float y0, float y1, float midStop, uint topRgb, uint midRgb, uint botRgb, float alpha)
        {
            float ym = y0 + (y1 - y0) * midStop;
            int tn = HudGeom.ClipBandY(pts, n, y0, ym, _polyB, _polyE);
            if (tn >= 3) AddVertGradientPoly(_polyE, tn, y0, ym, HudGeom.Rgb(topRgb, alpha), HudGeom.Rgb(midRgb, alpha));
            int bn = HudGeom.ClipBandY(pts, n, ym, y1, _polyB, _polyE);
            if (bn >= 3) AddVertGradientPoly(_polyE, bn, ym, y1, HudGeom.Rgb(midRgb, alpha), HudGeom.Rgb(botRgb, alpha));
        }

        /// <summary>Exact 4-stop ember chip fill (BarRenderer.HpBars.cs line 802), strictly clipped to <paramref name="pts"/>.</summary>
        private void AddEmberChipPoly(Vector2[] pts, int n, float y0, float y1, float alpha)
        {
            float h = y1 - y0;
            float ya = y0 + h * 0.15f;
            float yb = y0 + h * 0.70f;
            int n0 = HudGeom.ClipBandY(pts, n, y0, ya, _polyB, _polyE);
            if (n0 >= 3) AddVertGradientPoly(_polyE, n0, y0, ya, HudGeom.Rgb(ColChipTop, alpha), HudGeom.Rgb(ColChipMid, alpha));
            int n1 = HudGeom.ClipBandY(pts, n, ya, yb, _polyB, _polyE);
            if (n1 >= 3) AddConvexPoly(_polyE, n1, HudGeom.Rgb(ColChipMid, alpha));
            int n2 = HudGeom.ClipBandY(pts, n, yb, y1, _polyB, _polyE);
            if (n2 >= 3) AddVertGradientPoly(_polyE, n2, yb, y1, HudGeom.Rgb(ColChipMid, alpha), HudGeom.Rgb(ColChipBot, alpha));
        }

        private void AddRect(float x0, float y0, float x1, float y1, Color32 col)
        {
            if (col.a == 0 || x1 <= x0 || y1 <= y0) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 4 > verts.Length || ic + 6 > indices.Length) return;
            int v0 = vc;
            verts[vc++] = new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = col };
            verts[vc++] = new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = col };
            verts[vc++] = new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = col };
            verts[vc++] = new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = col };
            indices[ic++] = (ushort)v0; indices[ic++] = (ushort)(v0 + 1); indices[ic++] = (ushort)(v0 + 2);
            indices[ic++] = (ushort)v0; indices[ic++] = (ushort)(v0 + 2); indices[ic++] = (ushort)(v0 + 3);
        }

        private void AddTri(Vector2 a, Vector2 b, Vector2 c, Color32 col)
        {
            if (col.a == 0 || _canvas.VertCount + 3 > MaxVerts || _canvas.IndexCount + 3 > MaxIndices) return;
            bool flip = ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)) < 0f;
            int v0 = _canvas.VertCount;
            _canvas.Verts[_canvas.VertCount++] = new Vertex { position = new Vector3(a.x, a.y, Vertex.nearZ), tint = col };
            _canvas.Verts[_canvas.VertCount++] = new Vertex { position = new Vector3(b.x, b.y, Vertex.nearZ), tint = col };
            _canvas.Verts[_canvas.VertCount++] = new Vertex { position = new Vector3(c.x, c.y, Vertex.nearZ), tint = col };
            _canvas.Indices[_canvas.IndexCount++] = (ushort)v0;
            _canvas.Indices[_canvas.IndexCount++] = (ushort)(v0 + (flip ? 2 : 1));
            _canvas.Indices[_canvas.IndexCount++] = (ushort)(v0 + (flip ? 1 : 2));
        }

        private void AddLine(float x0, float y0, float x1, float y1, float width, Color32 col) =>
            AddGradientLine(x0, y0, x1, y1, width, col, col);

        private void AddGradientLine(float x0, float y0, float x1, float y1, float width, Color32 c0, Color32 c1)
        {
            if ((c0.a == 0 && c1.a == 0) || width <= 0f) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 4 > verts.Length || ic + 6 > indices.Length) return;
            float dx = x1 - x0, dy = y1 - y0;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) return;
            float nx = -dy / len * width * 0.5f, ny = dx / len * width * 0.5f;
            int v0 = vc;
            // Clockwise in Y-down UI space: (p0 - n) -> (p1 - n) -> (p1 + n) -> (p0 + n)
            verts[vc++] = new Vertex { position = new Vector3(x0 - nx, y0 - ny, Vertex.nearZ), tint = c0 };
            verts[vc++] = new Vertex { position = new Vector3(x1 - nx, y1 - ny, Vertex.nearZ), tint = c1 };
            verts[vc++] = new Vertex { position = new Vector3(x1 + nx, y1 + ny, Vertex.nearZ), tint = c1 };
            verts[vc++] = new Vertex { position = new Vector3(x0 + nx, y0 + ny, Vertex.nearZ), tint = c0 };
            indices[ic++] = (ushort)v0; indices[ic++] = (ushort)(v0 + 1); indices[ic++] = (ushort)(v0 + 2);
            indices[ic++] = (ushort)v0; indices[ic++] = (ushort)(v0 + 2); indices[ic++] = (ushort)(v0 + 3);
        }

        private void AddPolyOutline(Vector2[] pts, int n, float width, Color32 col)
        {
            for (int i = 0; i < n; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % n];
                AddLine(a.x, a.y, b.x, b.y, width, col);
            }
        }

        private void AddQuadBezier(Vector2 p0, Vector2 p1, Vector2 p2, int segs, float width, Color32 col)
        {
            Vector2 prev = p0;
            for (int i = 1; i <= segs; i++)
            {
                float t = (float)i / segs, u = 1f - t;
                Vector2 cur = u * u * p0 + 2f * u * t * p1 + t * t * p2;
                AddLine(prev.x, prev.y, cur.x, cur.y, width, col);
                prev = cur;
            }
        }

        private void AddCircle(float cx, float cy, float r, Color32 col, int segs)
        {
            if (col.a == 0 || r <= 0.1f || segs < 3 || _canvas.VertCount + segs + 1 > MaxVerts || _canvas.IndexCount + segs * 3 > MaxIndices) return;
            int vc = _canvas.VertCount;
            _canvas.Verts[_canvas.VertCount++] = new Vertex { position = new Vector3(cx, cy, Vertex.nearZ), tint = col };
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                _canvas.Verts[_canvas.VertCount++] = new Vertex { position = new Vector3(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r, Vertex.nearZ), tint = col };
            }
            for (int i = 0; i < segs; i++)
            {
                _canvas.Indices[_canvas.IndexCount++] = (ushort)vc;
                _canvas.Indices[_canvas.IndexCount++] = (ushort)(vc + 1 + i);
                _canvas.Indices[_canvas.IndexCount++] = (ushort)(vc + 1 + ((i + 1) % segs));
            }
        }

        private void AddCircleOutline(float cx, float cy, float r, float width, Color32 col, int segs)
        {
            if (col.a == 0 || r <= 0.5f || segs < 3) return;
            AddEllipseOutline(cx, cy, r, r, width, col, segs);
        }

        private void AddEllipseOutline(float cx, float cy, float rx, float ry, float width, Color32 col, int segs)
        {
            if (col.a == 0 || rx <= 0.5f || ry <= 0.5f || segs < 3) return;
            float prevX = cx + rx, prevY = cy;
            for (int i = 1; i <= segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                float nx = cx + Mathf.Cos(a) * rx, ny = cy + Mathf.Sin(a) * ry;
                AddLine(prevX, prevY, nx, ny, width, col);
                prevX = nx; prevY = ny;
            }
        }

        /// <summary>Smooth elliptical radial gradient fan (opaque-ish center -> transparent rim, matching BarRenderer.HpBars.cs glow_fan).</summary>
        private void AddGlowFan(float cx, float cy, float rx, float ry, uint rgb, float centerAlpha)
        {
            const int segs = 32;
            if (centerAlpha <= 0.002f || rx <= 0.5f || ry <= 0.5f) return;
            if (_canvas.VertCount + segs + 1 > MaxVerts || _canvas.IndexCount + segs * 3 > MaxIndices) return;
            Color32 c0 = HudGeom.Rgb(rgb, centerAlpha);
            Color32 c1 = HudGeom.Rgb(rgb, 0f);
            int vc = _canvas.VertCount;
            _canvas.Verts[_canvas.VertCount++] = new Vertex { position = new Vector3(cx, cy, Vertex.nearZ), tint = c0 };
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                _canvas.Verts[_canvas.VertCount++] = new Vertex
                {
                    position = new Vector3(cx + Mathf.Cos(a) * rx, cy + Mathf.Sin(a) * ry, Vertex.nearZ),
                    tint = c1,
                };
            }
            for (int i = 0; i < segs; i++)
            {
                _canvas.Indices[_canvas.IndexCount++] = (ushort)vc;
                _canvas.Indices[_canvas.IndexCount++] = (ushort)(vc + 1 + i);
                _canvas.Indices[_canvas.IndexCount++] = (ushort)(vc + 1 + ((i + 1) % segs));
            }
        }

        private void AddFrontLine(float x0, float y0, float x1, float y1, float width, Color32 col)
        {
            if (_frontCanvas == null || col.a == 0 || width <= 0f) return;
            if (_frontCanvas.VertCount + 4 > MaxFrontVerts || _frontCanvas.IndexCount + 6 > MaxFrontIndices) return;
            float dx = x1 - x0, dy = y1 - y0;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) return;
            float nx = -dy / len * width * 0.5f, ny = dx / len * width * 0.5f;
            int v0 = _frontCanvas.VertCount;
            _frontCanvas.Verts[_frontCanvas.VertCount++] = new Vertex { position = new Vector3(x0 - nx, y0 - ny, Vertex.nearZ), tint = col };
            _frontCanvas.Verts[_frontCanvas.VertCount++] = new Vertex { position = new Vector3(x1 - nx, y1 - ny, Vertex.nearZ), tint = col };
            _frontCanvas.Verts[_frontCanvas.VertCount++] = new Vertex { position = new Vector3(x1 + nx, y1 + ny, Vertex.nearZ), tint = col };
            _frontCanvas.Verts[_frontCanvas.VertCount++] = new Vertex { position = new Vector3(x0 + nx, y0 + ny, Vertex.nearZ), tint = col };
            _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)v0;
            _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)(v0 + 1);
            _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)(v0 + 2);
            _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)v0;
            _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)(v0 + 2);
            _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)(v0 + 3);
        }

        private void AddFrontCircle(float cx, float cy, float r, Color32 col, int segs)
        {
            if (_frontCanvas == null || col.a == 0 || r <= 0.1f || segs < 3) return;
            if (_frontCanvas.VertCount + segs + 1 > MaxFrontVerts || _frontCanvas.IndexCount + segs * 3 > MaxFrontIndices) return;
            int vc = _frontCanvas.VertCount;
            _frontCanvas.Verts[_frontCanvas.VertCount++] = new Vertex { position = new Vector3(cx, cy, Vertex.nearZ), tint = col };
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                _frontCanvas.Verts[_frontCanvas.VertCount++] = new Vertex
                {
                    position = new Vector3(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r, Vertex.nearZ),
                    tint = col,
                };
            }
            for (int i = 0; i < segs; i++)
            {
                _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)vc;
                _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)(vc + 1 + i);
                _frontCanvas.Indices[_frontCanvas.IndexCount++] = (ushort)(vc + 1 + ((i + 1) % segs));
            }
        }

        // ---- Anti-aliased coverage shapes (lane B580 item 1) -----------------------------------------------------
        // The boss-bar diamonds are hard-edged mesh geometry: UI Toolkit draws them without the post AA (SMAA)
        // that covers the rest of the scene, so their diagonal edges stair-stepped at every resolution (owner
        // report 2026-12-20 16:48). These primitives instead build an analytic coverage ring into the same
        // retained mesh: the polygon offset half a device pixel inward at full alpha, joined by a triangle
        // strip to the polygon offset half a device pixel outward at alpha 0. One device pixel is
        // 1 / (device pixels per panel point) panel points, so the ring stays one pixel wide at every UI scale
        // and screen size: crisp at 1080p, and at 4K the same shape with a ring half as wide in points. Strokes
        // are rings with alphas 0 / a / a / 0, the peak scaled by min(1, stroke width in device px) so a
        // sub-pixel stroke keeps its coverage. An SDF quad would need per-shape shader work the retained
        // canvas does not have; the ring needs only vertices, adds a fixed small count per diamond, and keeps
        // colours, sizes and positions exactly as they were: only edge coverage changes.

        /// <summary>EditMode tests: pin the device-pixel density the AA rings are built for (null in the player:
        /// the HUD panel's own scaled pixels per point).</summary>
        internal static float? DevicePixelsPerPointOverride;

        private float DevicePixelsPerPoint
        {
            get
            {
                if (DevicePixelsPerPointOverride is { } pinned && pinned > 0f && float.IsFinite(pinned)) return pinned;
                float ppp = _rootLayer != null && _rootLayer.panel != null ? _rootLayer.panel.scaledPixelsPerPoint : 0f;
                if (!(ppp > 0f) || !float.IsFinite(ppp))
                    ppp = SubtitleScale.PixelsPerPoint(Ui.Instance != null ? Ui.Instance.CurrentPanelScale : 1f,
                        Screen.width, Screen.height);
                return ppp > 0f && float.IsFinite(ppp) ? Mathf.Clamp(ppp, 0.05f, 64f) : 1f;
            }
        }

        /// <summary>Half a device pixel, in panel points: the AA ring's half-width.</summary>
        private float AaHalfPoint => 0.5f / DevicePixelsPerPoint;

        // Offset scratch rings (convex polygons only; the miter offset is exact there). _aaIn/_aaOut hold the
        // rings for the fill and the facet edge; _aaA.._aaD hold the four stroke rings, A innermost and D
        // outermost. Fixed sizes: no growth.
        private readonly Vector2[] _aaIn = new Vector2[24];
        private readonly Vector2[] _aaOut = new Vector2[24];
        private readonly Vector2[] _aaA = new Vector2[24];
        private readonly Vector2[] _aaB = new Vector2[24];
        private readonly Vector2[] _aaC = new Vector2[24];
        private readonly Vector2[] _aaD = new Vector2[24];

        /// <summary>Double area by the shoelace sum x_i*y_{i+1} - x_{i+1}*y_i. In this Y-down UI space a polygon that
        /// winds clockwise on screen (top, right, bottom, left: every shape here) sums positive.</summary>
        private static float PolyArea2(Vector2[] pts, int n)
        {
            float a = 0f;
            for (int i = 0; i < n; i++)
            {
                var p = pts[i];
                var q = pts[(i + 1) % n];
                a += p.x * q.y - q.x * p.y;
            }
            return a;
        }

        /// <summary>Miter-offset a convex polygon by <paramref name="dist"/> panel points (positive: outward,
        /// away from the centroid), into <paramref name="dst"/>. The offset distance is clamped to a quarter of
        /// the shortest edge and the miter length to three times the distance, so a tiny or sharp-cornered shape
        /// clamps instead of inverting or spraying spikes. Returns false (dst untouched past the failure) when
        /// the polygon is degenerate or non-finite.</summary>
        private static bool OffsetConvexPoly(Vector2[] pts, int n, float dist, Vector2[] dst)
        {
            if (n < 3 || dst.Length < n || !float.IsFinite(dist)) return false;
            float cx = 0f, cy = 0f, minEdge2 = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                cx += pts[i].x; cy += pts[i].y;
                var e = pts[(i + 1) % n] - pts[i];
                minEdge2 = Mathf.Min(minEdge2, e.sqrMagnitude);
            }
            if (!(minEdge2 > 1e-8f)) return false;
            cx /= n; cy /= n;
            // Y-down screen space: the normal (ey, -ex) of an edge points outward exactly when the polygon
            // winds clockwise on screen, which PolyArea2 sums positive; counter-clockwise flips. (Review of
            // lane B580: the test was inverted, so "shrunk" came back grown: every fill was the grown polygon
            // drawn hard under an invisible inward ring, half a device pixel too big and not anti-aliased.)
            float sign = PolyArea2(pts, n) > 0f ? 1f : -1f;
            float d = Mathf.Clamp(dist, -0.25f * Mathf.Sqrt(minEdge2), 0.25f * Mathf.Sqrt(minEdge2));
            if (Mathf.Abs(d) < 1e-5f)
            {
                for (int i = 0; i < n; i++) dst[i] = pts[i];
                return true;
            }
            float maxMiter = 3f * Mathf.Abs(d);
            for (int i = 0; i < n; i++)
            {
                var prev = pts[(i + n - 1) % n];
                var cur = pts[i];
                var next = pts[(i + 1) % n];
                var e1 = cur - prev;
                var e2 = next - cur;
                float l1 = e1.magnitude, l2 = e2.magnitude;
                if (!(l1 > 1e-5f) || !(l2 > 1e-5f)) return false;
                // Outward edge normals for the winding, then the corner bisector.
                float n1x = sign * e1.y / l1, n1y = -sign * e1.x / l1;
                float n2x = sign * e2.y / l2, n2y = -sign * e2.x / l2;
                float bx = n1x + n2x, by = n1y + n2y;
                float bl = Mathf.Sqrt(bx * bx + by * by);
                if (!(bl > 1e-5f) || !float.IsFinite(bl)) return false;
                // (bx, by) is the un-normalised sum of the two unit normals, |b| = 2 cos(half-angle), so the
                // point where the shifted edges meet is d / cos(half-angle) out along the unit bisector: the
                // un-normalised sum times (2 d / bl) / bl. (Review of lane B580: it was times 2 d / bl, which
                // moves every corner exactly 2 d whatever its angle, so each edge sat 2 d sin(half its interior
                // angle) out: 1.41 d at a right angle, nearly 2 d at a flat corner, and no ring was half a
                // device pixel wide.)
                float miter = 2f * d / (bl * bl);
                float mx = bx * miter, my = by * miter;
                float ml = Mathf.Sqrt(mx * mx + my * my);
                if (ml > maxMiter)
                {
                    float k = maxMiter / ml;
                    mx *= k; my *= k;
                }
                dst[i] = new Vector2(cur.x + mx, cur.y + my);
                if (!float.IsFinite(dst[i].x) || !float.IsFinite(dst[i].y)) return false;
            }
            return true;
        }

        /// <summary>Emit one fan/strip quad between ring <paramref name="inner"/> (full colour) and ring
        /// <paramref name="outer"/> (transparent) as a triangle strip. Both rings have <paramref name="n"/>
        /// vertices in the same order. The canvas draws one winding only, the fill's: the strip is seen only
        /// while <paramref name="inner"/> lies inside <paramref name="outer"/>; the other way round every
        /// triangle faces away and nothing is drawn (EveryTriangleFacesTheWayTheFillDoes).</summary>
        private void AddAaRingStrip(Vector2[] inner, Vector2[] outer, int n, Color32 innerCol)
        {
            if (n < 3 || innerCol.a == 0) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 2 * n > verts.Length || ic + n * 6 > indices.Length) return;
            var outerCol = new Color32(innerCol.r, innerCol.g, innerCol.b, 0);
            bool flip = PolyArea2(inner, n) < 0f;
            int v0 = vc;
            for (int i = 0; i < n; i++)
                verts[vc++] = new Vertex { position = new Vector3(inner[i].x, inner[i].y, Vertex.nearZ), tint = innerCol };
            for (int i = 0; i < n; i++)
                verts[vc++] = new Vertex { position = new Vector3(outer[i].x, outer[i].y, Vertex.nearZ), tint = outerCol };
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int a = v0 + i, b = v0 + j, c = v0 + n + i, e = v0 + n + j;
                if (flip)
                {
                    indices[ic++] = (ushort)a; indices[ic++] = (ushort)b; indices[ic++] = (ushort)c;
                    indices[ic++] = (ushort)b; indices[ic++] = (ushort)e; indices[ic++] = (ushort)c;
                }
                else
                {
                    indices[ic++] = (ushort)a; indices[ic++] = (ushort)c; indices[ic++] = (ushort)b;
                    indices[ic++] = (ushort)b; indices[ic++] = (ushort)c; indices[ic++] = (ushort)e;
                }
            }
        }

        /// <summary>Anti-aliased convex fill: the polygon shrunk half a device pixel inward at the shape's
        /// colour, joined to the polygon grown half a device pixel outward at alpha 0. Falls back to the hard
        /// fill when the shape is too small for the offset.</summary>
        private void AddAaConvexPoly(Vector2[] pts, int n, Color32 col)
        {
            if (n < 3 || col.a == 0) return;
            if (n > _aaIn.Length || !OffsetConvexPoly(pts, n, -AaHalfPoint, _aaIn) || !OffsetConvexPoly(pts, n, AaHalfPoint, _aaOut))
            {
                AddConvexPoly(pts, n, col);
                return;
            }
            AddConvexPoly(_aaIn, n, col);
            AddAaRingStrip(_aaIn, _aaOut, n, col);
        }

        /// <summary>Anti-aliased closed stroke around a convex polygon: a ring from half a device pixel outside
        /// the stroke's outer edge (alpha 0) through both stroke edges at the peak alpha to half a device pixel
        /// inside the stroke's inner edge (alpha 0). The peak is the colour scaled by min(1, width in device
        /// px), so a sub-pixel stroke keeps the coverage its width asks for.</summary>
        private void AddAaPolyOutline(Vector2[] pts, int n, float width, Color32 col)
        {
            if (n < 3 || col.a == 0 || !(width > 0f) || n > _aaA.Length)
            {
                if (n >= 3 && col.a != 0 && width > 0f) AddPolyOutline(pts, n, width, col);
                return;
            }
            float half = AaHalfPoint;
            float halfW = 0.5f * width;
            // Half a device pixel inside the stroke, the stroke's inner edge, its outer edge, half a device
            // pixel outside it: innermost to outermost. A positive offset grows the polygon (OffsetConvexPoly),
            // and each strip shows only while its first ring lies inside its second.
            if (!OffsetConvexPoly(pts, n, -halfW - half, _aaA) || !OffsetConvexPoly(pts, n, -halfW, _aaB)
                || !OffsetConvexPoly(pts, n, halfW, _aaC) || !OffsetConvexPoly(pts, n, halfW + half, _aaD))
            {
                AddPolyOutline(pts, n, width, col);
                return;
            }
            float peakK = Mathf.Min(1f, width * DevicePixelsPerPoint);
            var peak = new Color32(col.r, col.g, col.b, (byte)(col.a * peakK));
            if (peak.a == 0) return;
            var fade = new Color32(col.r, col.g, col.b, 0);
            AddAaStrokeRing(_aaA, _aaB, n, fade, peak);
            AddAaStrokeRing(_aaB, _aaC, n, peak, peak);
            AddAaStrokeRing(_aaC, _aaD, n, peak, fade);
        }

        /// <summary>One quad strip between two same-order rings with per-ring tints (used by the AA stroke).</summary>
        private void AddAaStrokeRing(Vector2[] inner, Vector2[] outer, int n, Color32 innerCol, Color32 outerCol)
        {
            // Same strip as AddAaRingStrip but with an explicit outer tint: the middle stroke band is peak/peak.
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 2 * n > verts.Length || ic + n * 6 > indices.Length) return;
            if (innerCol.a == 0 && outerCol.a == 0) return;
            bool flip = PolyArea2(inner, n) < 0f;
            int v0 = vc;
            for (int i = 0; i < n; i++)
                verts[vc++] = new Vertex { position = new Vector3(inner[i].x, inner[i].y, Vertex.nearZ), tint = innerCol };
            for (int i = 0; i < n; i++)
                verts[vc++] = new Vertex { position = new Vector3(outer[i].x, outer[i].y, Vertex.nearZ), tint = outerCol };
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int a = v0 + i, b = v0 + j, c = v0 + n + i, e = v0 + n + j;
                if (flip)
                {
                    indices[ic++] = (ushort)a; indices[ic++] = (ushort)b; indices[ic++] = (ushort)c;
                    indices[ic++] = (ushort)b; indices[ic++] = (ushort)e; indices[ic++] = (ushort)c;
                }
                else
                {
                    indices[ic++] = (ushort)a; indices[ic++] = (ushort)c; indices[ic++] = (ushort)b;
                    indices[ic++] = (ushort)b; indices[ic++] = (ushort)c; indices[ic++] = (ushort)e;
                }
            }
        }

        /// <summary>The three-stop vertical gradient colour at height <paramref name="y"/> of a faceted fill
        /// (the same stops <see cref="AddThreeStopPoly"/> clips to).</summary>
        private static Color32 FacetColourAt(float y, float y0, float y1, float midStop, uint topRgb, uint midRgb, uint botRgb, float alpha)
        {
            float ym = y0 + (y1 - y0) * midStop;
            if (y <= ym)
            {
                float t = ym > y0 ? Mathf.Clamp01((y - y0) / (ym - y0)) : 0f;
                return Color32.Lerp(HudGeom.Rgb(topRgb, alpha), HudGeom.Rgb(midRgb, alpha), t);
            }
            float u = y1 > ym ? Mathf.Clamp01((y - ym) / (y1 - ym)) : 1f;
            return Color32.Lerp(HudGeom.Rgb(midRgb, alpha), HudGeom.Rgb(botRgb, alpha), u);
        }

        private static void DiamondPoints(float cx, float cy, float r, Vector2[] dst)
        {
            dst[0] = new Vector2(cx, cy - r);
            dst[1] = new Vector2(cx + r * 0.8f, cy);
            dst[2] = new Vector2(cx, cy + r);
            dst[3] = new Vector2(cx - r * 0.8f, cy);
        }

        private void DrawDiamond(float cx, float cy, float r, Color32 col)
        {
            DiamondPoints(cx, cy, r, _polyD);
            AddAaConvexPoly(_polyD, 4, col);
        }

        private void DrawFacetedDiamond(float cx, float cy, float r, uint light, uint mid, uint dark, float alpha)
        {
            DiamondPoints(cx, cy, r, _polyD);
            uint topMix = HudGeom.MixRgb(light, 0xFFFFFF, 0.45f);
            float half = AaHalfPoint;
            if (!OffsetConvexPoly(_polyD, 4, -half, _aaIn) || !OffsetConvexPoly(_polyD, 4, half, _aaOut))
            {
                AddThreeStopPoly(_polyD, 4, cy - r, cy + r, 0.5f, topMix, mid, dark, alpha);
                return;
            }
            // The faceted gradient fills the polygon shrunk half a device pixel; the coverage ring from
            // there to the grown polygon carries the gradient colour at each boundary vertex (fading to
            // alpha 0), so the facet's outer edge is anti-aliased without changing any interior colour.
            AddThreeStopPoly(_aaIn, 4, cy - r, cy + r, 0.5f, topMix, mid, dark, alpha);
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 8 <= verts.Length && ic + 24 <= indices.Length)
            {
                bool flip = PolyArea2(_aaIn, 4) < 0f;
                int v0 = vc;
                for (int i = 0; i < 4; i++)
                {
                    var c = FacetColourAt(_aaIn[i].y, cy - r, cy + r, 0.5f, topMix, mid, dark, alpha);
                    verts[vc++] = new Vertex { position = new Vector3(_aaIn[i].x, _aaIn[i].y, Vertex.nearZ), tint = c };
                }
                for (int i = 0; i < 4; i++)
                {
                    var c = FacetColourAt(_aaOut[i].y, cy - r, cy + r, 0.5f, topMix, mid, dark, alpha);
                    verts[vc++] = new Vertex { position = new Vector3(_aaOut[i].x, _aaOut[i].y, Vertex.nearZ), tint = new Color32(c.r, c.g, c.b, 0) };
                }
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) % 4;
                    int a = v0 + i, b = v0 + j, cc = v0 + 4 + i, e = v0 + 4 + j;
                    if (flip)
                    {
                        indices[ic++] = (ushort)a; indices[ic++] = (ushort)b; indices[ic++] = (ushort)cc;
                        indices[ic++] = (ushort)b; indices[ic++] = (ushort)e; indices[ic++] = (ushort)cc;
                    }
                    else
                    {
                        indices[ic++] = (ushort)a; indices[ic++] = (ushort)cc; indices[ic++] = (ushort)b;
                        indices[ic++] = (ushort)b; indices[ic++] = (ushort)cc; indices[ic++] = (ushort)e;
                    }
                }
            }
        }

        private void DrawDiamondOutline(float cx, float cy, float r, float w, Color32 col)
        {
            DiamondPoints(cx, cy, r, _polyD);
            AddAaPolyOutline(_polyD, 4, w, col);
        }

        /// <summary>The current gem's glow as one centre-to-edge gradient fan (lane B580 item 1: it was three
        /// stacked hard diamonds, whose stepped radii read as bands). Alpha falls from the centre's
        /// <paramref name="centerAlpha"/> through the gem's own edge to zero half a device pixel past
        /// <paramref name="rOut"/>.</summary>
        private void AddAaGlowDiamond(float cx, float cy, float rMid, float rOut, uint rgb, float centerAlpha)
        {
            const int segs = 4;
            if (centerAlpha <= 0.002f || rMid <= 0.5f || rOut <= rMid) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 1 + 2 * segs > verts.Length || ic + segs * 6 > indices.Length) return;
            float aOut = centerAlpha * 0.45f;
            var cC = HudGeom.Rgb(rgb, centerAlpha);
            var cM = HudGeom.Rgb(rgb, aOut);
            var cO = HudGeom.Rgb(rgb, 0f);
            int centre = vc;
            verts[vc++] = new Vertex { position = new Vector3(cx, cy, Vertex.nearZ), tint = cC };
            int mid0 = vc;
            DiamondPoints(cx, cy, rMid, _aaIn);
            for (int i = 0; i < segs; i++)
                verts[vc++] = new Vertex { position = new Vector3(_aaIn[i].x, _aaIn[i].y, Vertex.nearZ), tint = cM };
            int out0 = vc;
            DiamondPoints(cx, cy, rOut + AaHalfPoint, _aaOut);
            for (int i = 0; i < segs; i++)
                verts[vc++] = new Vertex { position = new Vector3(_aaOut[i].x, _aaOut[i].y, Vertex.nearZ), tint = cO };
            for (int i = 0; i < segs; i++)
            {
                int j = (i + 1) % segs;
                indices[ic++] = (ushort)centre; indices[ic++] = (ushort)(mid0 + i); indices[ic++] = (ushort)(mid0 + j);
                indices[ic++] = (ushort)(mid0 + i); indices[ic++] = (ushort)(out0 + i); indices[ic++] = (ushort)(mid0 + j);
                indices[ic++] = (ushort)(mid0 + j); indices[ic++] = (ushort)(out0 + i); indices[ic++] = (ushort)(out0 + j);
            }
        }

        private void DrawScrim(float cx, float cy, float rx, float ry, uint rgb, float centerAlpha)
        {
            const int segs = 36;
            if (centerAlpha <= 0.002f) return;
            Vertex[] verts = _canvas.EmitBack ? _canvas.BackVerts : _canvas.Verts;
            ushort[] indices = _canvas.EmitBack ? _canvas.BackIndices : _canvas.Indices;
            ref int vc = ref (_canvas.EmitBack ? ref _canvas.BackVertCount : ref _canvas.VertCount);
            ref int ic = ref (_canvas.EmitBack ? ref _canvas.BackIndexCount : ref _canvas.IndexCount);
            if (vc + 1 + segs * 2 > verts.Length || ic + segs * 9 > indices.Length) return;
            Color32 c0 = HudGeom.Rgb(rgb, centerAlpha);
            Color32 c1 = HudGeom.Rgb(rgb, centerAlpha * 0.65f);
            Color32 c2 = HudGeom.Rgb(rgb, 0f);
            int cIdx = vc;
            verts[vc++] = new Vertex { position = new Vector3(cx, cy, Vertex.nearZ), tint = c0 };
            int r1 = vc;
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                verts[vc++] = new Vertex { position = new Vector3(cx + Mathf.Cos(a) * rx * 0.62f, cy + Mathf.Sin(a) * ry * 0.62f, Vertex.nearZ), tint = c1 };
            }
            int r2 = vc;
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                verts[vc++] = new Vertex { position = new Vector3(cx + Mathf.Cos(a) * rx, cy + Mathf.Sin(a) * ry, Vertex.nearZ), tint = c2 };
            }
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                indices[ic++] = (ushort)cIdx; indices[ic++] = (ushort)(r1 + i); indices[ic++] = (ushort)(r1 + n);
                indices[ic++] = (ushort)(r1 + i); indices[ic++] = (ushort)(r2 + i); indices[ic++] = (ushort)(r2 + n);
                indices[ic++] = (ushort)(r1 + i); indices[ic++] = (ushort)(r2 + n); indices[ic++] = (ushort)(r1 + n);
            }
        }

        // ---- Self-test inspection & teardown ------------------------------------------------------------------------

        internal bool TryGetBarState(string modId, string barId, out float fill, out float chip, out bool hideFill) =>
            TryGetBarState(modId, barId, out fill, out chip, out _, out _, out hideFill);

        internal bool TryGetBarState(string modId, string barId, out float fill, out float chip, out int hp, out int maxHp, out bool hideFill)
        {
            fill = chip = 0f;
            hp = maxHp = 0;
            hideFill = false;
            foreach (var kv in _bars)
            {
                if (kv.Key.ModId == modId && kv.Key.Id == barId)
                {
                    fill = kv.Value.Frame.Fill;
                    chip = kv.Value.Frame.Chip;
                    hp = kv.Key.Hp;
                    maxHp = kv.Key.MaxHp;
                    hideFill = kv.Key.HideFill;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Lane B349: appends live keep-out rectangles of all currently shown API 14 HUD groups (boss bar, fiend
        /// plates, helper plates) in <paramref name="dstLayer"/>'s local coordinates so battler-following mod windows
        /// smoothly avoid them. Zero heap allocations.
        /// </summary>
        internal void CollectDrawnKeepOuts(VisualElement dstLayer, List<HudKeepOut> into)
        {
            if (_rootLayer == null || dstLayer == null || into == null) return;
            var groups = _host.HudGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                if (!_groups.TryGetValue(groups[i], out var gs) || !gs.Shown || gs.Alpha <= 0.01f) continue;
                Rect r = gs.DrawnRect;
                if (r.width <= 1f || r.height <= 1f) continue;
                if (!ReferenceEquals(_rootLayer, dstLayer))
                {
                    var wb = _rootLayer.LocalToWorld(r);
                    r = dstLayer.WorldToLocal(wb);
                }
                if (r.width > 1f && r.height > 1f)
                    into.Add(new HudKeepOut(r, HudAvoidDir.Vertical, screenEdge: false));
            }
            CollectBadgeRowKeepOuts(dstLayer, into);
        }

        public struct DrawnGroupInfo
        {
            public string ModId;
            public string GroupId;
            public int Battler;
            public Rect Rect;
            public float Alpha;
        }

        internal void CopyDrawnGroups(List<DrawnGroupInfo> into)
        {
            if (into == null) return;
            into.Clear();
            var groups = _host.HudGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (!_groups.TryGetValue(g, out var gs) || !gs.Shown || gs.Alpha <= 0.01f) continue;
                if (gs.DrawnRect.width <= 1f || gs.DrawnRect.height <= 1f) continue;
                into.Add(new DrawnGroupInfo
                {
                    ModId = g.ModId,
                    GroupId = g.Id,
                    Battler = g.Follow,
                    Rect = gs.DrawnRect,
                    Alpha = gs.Alpha,
                });
            }
        }

        public bool TryGetGroupShown(string modId, string groupId, out Rect drawn, out float alpha)
        {
            drawn = default;
            alpha = 0f;
            if (_groupsByKey.TryGetValue(modId + "\0" + groupId, out var gs) && gs.Shown)
            {
                drawn = gs.DrawnRect;
                alpha = gs.Alpha;
                return true;
            }
            return false;
        }

        /// <summary>EditMode-safe attachment to a synthetic root VisualElement without needing a UIDocument.</summary>
        public void AttachForTest(VisualElement root, float canvasW, float canvasH)
        {
            BuildLayers(root);
            _overResults = false;
            _canvasW = canvasW;
            _canvasH = canvasH;
            _hudVersion = -1;
        }

        /// <summary>Lane B580 item 1: trimmed copies of the main canvas mesh (positions/tints in index order are
        /// read through <see cref="CanvasVertsForTest"/>/<see cref="CanvasIndicesForTest"/>), for the AA tests.</summary>
        internal Vertex[] CanvasVertsForTest
        {
            get
            {
                if (_canvas == null || _canvas.VertCount <= 0) return Array.Empty<Vertex>();
                var copy = new Vertex[_canvas.VertCount];
                Array.Copy(_canvas.Verts, copy, copy.Length);
                return copy;
            }
        }

        internal ushort[] CanvasIndicesForTest
        {
            get
            {
                if (_canvas == null || _canvas.IndexCount <= 0) return Array.Empty<ushort>();
                var copy = new ushort[_canvas.IndexCount];
                Array.Copy(_canvas.Indices, copy, copy.Length);
                return copy;
            }
        }

        /// <summary>EditMode-safe draw pass over attached synthetic root (exercises DrawText and PlaceLabel directly).</summary>
        public void TickDrawForTest(double now, float canvasW, float canvasH, bool battle = true, int map = -1)
        {
            if (_rootLayer == null) AttachForTest(null, canvasW, canvasH);
            _canvasW = canvasW;
            _canvasH = canvasH;
            HandleTransitions(battle, map);
            PlaceWordsLayer(battle);
            double animNow = AdvanceClock(now, false, out double dt);
            bool modelsDirty = _hudVersion != _host.HudVersion;
            if (modelsDirty) SyncAddModels();
            WarmWatermarkFonts();
            ConsumeFloats(animNow, battle);
            ConsumeFloatWords(animNow, battle);
            if (modelsDirty) DetachAndRemoveGoneModels(animNow, battle);
            PruneDetached(animNow);

            _canvas.Clear();
            _frontCanvas.Clear();
            for (int i = 0; i < _labels.Count; i++) _labels[i].Used = false;
            for (int i = 0; i < _underLabels.Count; i++) _underLabels[i].Used = false;

            float scale = Mathf.Max(0.35f, _canvasH / 1080f);
            bool anyGlass = false;
            int shownBars = 0, shownPlates = 0;
            bool wordsOnly = _overResults; // as Tick: over the results only the words are drawn
            var groups = _host.HudGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (!_groups.TryGetValue(g, out var gs)) continue;
                gs.Scale = scale;
                gs.Shown = false;
                if (wordsOnly) continue;
                bool showPlace = Wanted(g.Show, battle, false);
                double keep = g.KeepForFloats ? MaxChannelRemainingWithChildren(gs, animNow) : 0.0;
                bool wantShow = HudFadeAnim.ShouldHold(showPlace, g.Visible, false, g.KeepForFloats, keep, gs.EverShown);
                gs.Alpha = gs.Fade.Update(wantShow, g.Ending || !showPlace || !g.Visible, animNow, g.FadeDuration, g.HoldDuration, keep);
                if (gs.Alpha > 0.002f) gs.EverShown = true;
                if (gs.Alpha <= 0.002f || g.Follow >= 0) { gs.Shown = false; continue; }
                Rect target = PlaceAnchoredGroup(gs, scale, dt);
                gs.EasedRect = target;
                gs.HasEased = true;
                gs.DrawnRect = target;
                gs.Shown = true;
                DrawGroup(gs, animNow, dt, gs.Alpha, ref anyGlass, ref shownBars, ref shownPlates);
                PrepareWatermarkLabel(gs);
            }
            DrawFloatWords(false, scale, animNow, dt);
            for (int i = 0; i < _labels.Count; i++)
                if (!_labels[i].Used && _labels[i].Container.style.display != DisplayStyle.None)
                    _labels[i].Container.style.display = DisplayStyle.None;
            for (int i = 0; i < _underLabels.Count; i++)
                if (!_underLabels[i].Used && _underLabels[i].Container.style.display != DisplayStyle.None)
                    _underLabels[i].Container.style.display = DisplayStyle.None;
        }

        /// <summary>EditMode inspection of a pooled label placed on the normal or under layer.</summary>
        public bool TryGetActiveLabelForTest(string text, bool underLayer, out Label stroke, out Label fill, out VisualElement container)
        {
            stroke = null; fill = null; container = null;
            var pool = underLayer ? _underLabels : _labels;
            for (int i = 0; i < pool.Count; i++)
            {
                var pl = pool[i];
                if (pl.Used && string.Equals(pl.Text, text, StringComparison.Ordinal))
                {
                    stroke = pl.Stroke;
                    fill = pl.Fill;
                    container = pl.Container;
                    return true;
                }
            }
            return false;
        }

        /// <summary>EditMode inspection of the staggered soft-SDF ring copies on an active watermark label.</summary>
        public bool TryGetActiveWatermarkCopiesForTest(string text, out Label[] ringCopies)
        {
            ringCopies = null;
            for (int i = 0; i < _underLabels.Count; i++)
            {
                var pl = _underLabels[i];
                if (pl.Used && pl.Watermark && string.Equals(pl.Text, text, StringComparison.Ordinal))
                {
                    ringCopies = pl.WatermarkCopies;
                    return ringCopies != null;
                }
            }
            return false;
        }

        /// <summary>Lane B494 (its review): EditMode count of the under layer's labels placed this frame for a word.</summary>
        public int ActiveWatermarkLabelCountForTest(string text)
        {
            int n = 0;
            for (int i = 0; i < _underLabels.Count; i++)
            {
                var pl = _underLabels[i];
                if (pl.Used && string.Equals(pl.Text, text, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        /// <summary>EditMode-safe model/float sync &amp; detachment step without needing a UIDocument.</summary>
        public void SyncAndConsumeForTest(double now, bool battle = true, int map = -1, bool battleStarted = false)
        {
            HandleTransitions(battle, map, battleStarted);
            bool modelsDirty = _hudVersion != _host.HudVersion;
            if (modelsDirty) SyncAddModels();
            ConsumeFloats(now, battle);
            ConsumeFloatWords(now, battle);
            if (modelsDirty) DetachAndRemoveGoneModels(now, battle);
            PruneDetached(now);
        }

        /// <summary>EditMode-safe pausable real-time clock step.</summary>
        public double StepClockForTest(double wallNow, bool paused) => AdvanceClock(wallNow, paused, out _);

        public int DetachedFloatCount(double now) => _detached.ActiveCount(now);

        public int LiveFloatCount(double now)
        {
            int n = 0;
            foreach (var gs in _groups.Values)
                foreach (var ch in gs.Channels.Values)
                    for (int i = 0; i < HudFloatChannel.Slots; i++)
                        if (ch.Sample(i, now, out _)) n++;
            for (int i = 0; i < _detached.Capacity; i++)
            {
                ref var e = ref _detached.At(i);
                if (!e.Active || e.Channel == null) continue;
                for (int k = 0; k < HudFloatChannel.Slots; k++)
                    if (e.Channel.Sample(k, now, out _)) n++;
            }
            return n;
        }

        public bool TryFindLiveFloat(string modId, double now, out HudFloatSample found, ModHudFloatKind? filterKind = null)
        {
            found = default;
            foreach (var gs in _groups.Values)
            {
                if (!string.Equals(gs.Model.ModId, modId, StringComparison.Ordinal)) continue;
                foreach (var ch in gs.Channels.Values)
                {
                    for (int i = 0; i < HudFloatChannel.Slots; i++)
                    {
                        if (!ch.Sample(i, now, out var sample)) continue;
                        if (filterKind.HasValue && sample.Kind != filterKind.Value) continue;
                        found = sample;
                        return true;
                    }
                }
            }
            for (int i = 0; i < _detached.Capacity; i++)
            {
                ref var e = ref _detached.At(i);
                if (!e.Active || e.Channel == null || !string.Equals(e.ModId, modId, StringComparison.Ordinal)) continue;
                for (int k = 0; k < HudFloatChannel.Slots; k++)
                {
                    if (!e.Channel.Sample(k, now, out var sample)) continue;
                    if (filterKind.HasValue && sample.Kind != filterKind.Value) continue;
                    found = sample;
                    return true;
                }
            }
            return false;
        }

        public void Dispose()
        {
            _groups.Clear(); _bars.Clear(); _plates.Clear(); _texts.Clear(); _groupsByKey.Clear();
            _detached.Clear();
            ClearFloatWords();
            _labels.Clear();
            _underLabels.Clear();
            DisposeBadges();
            _rootLayer?.RemoveFromHierarchy();
            _rootLayer = _underLabelLayer = _labelLayer = null;
            _overResults = false;
            // Lane B521 (its review): the warm-up's bookkeeping goes with the view: no font name is kept, and a
            // re-attached view starts no report of an earlier warm-up
            _warmFonts.Clear();
            _warmBusy = _warmQuiet = false;
            _canvas = null;
            _frontCanvas = null;
            HudGlassBackdrop.Dispose();
            // Lane B494 (its review): the probes' recorders go with the view, and a probe still counting stops here
            for (int i = 0; i < _probes.Length; i++)
            {
                if (_probes[i].Work.Valid) _probes[i].Work.Dispose();
                if (_probes[i].Wait.Valid) _probes[i].Wait.Dispose();
                _probes[i] = default;
            }
            ModFontRegistry.ClearCache();
        }
    }
}
