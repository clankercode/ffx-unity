#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>
    /// Lane B150 + E33 polish &amp; horizontal navigation: the Triangle menu's 3D party picker. While the game asks
    /// for a member (main menu member select, or Items/Abilities "use on whom") it stages every party member side by
    /// side as a full-height transparent 3D figure with equipped weapon and armour (<see cref="PartyPickerStage"/>)
    /// over the softly blurred world, with sleek stat plinths anchored under their feet.
    /// <para>
    /// Left/Right (arrows, D-pad, left stick) naturally navigate the horizontal lineup by projecting onto the game's
    /// Up/Down via <see cref="GameInput.HorizontalListNav"/> while keeping Up/Down working as well; mouse hover
    /// highlights and clicks walk the game's cursor via <see cref="PartyPickerDriver"/> (B29: never writes game state).
    /// Inside a member page it embeds <see cref="MemberStrip"/> instead (L1/R1 switching).
    /// </para>
    /// </summary>
    internal sealed class PartyPickerView : IDisposable
    {
        private const float StickDeadzone = 0.55f;
        /// <summary>The stage's max-height share of the layer (ffxu-party-picker.uss .picker-panel).</summary>
        private const float PanelMaxShare = 0.96f;
        private const byte TapUp = 0x01, TapDown = 0x02, TapConfirm = 0x04, TapCancel = 0x08, TapL1 = 0x10, TapR1 = 0x20;
        private const byte TapNav = TapUp | TapDown | TapConfirm | TapL1 | TapR1;
        private const byte TapAll = TapNav | TapCancel;
        internal const string HpLowClass = "picker-hp-low";
        internal const string HpCriticalClass = "picker-hp-critical";
        internal const string HpKoClass = "picker-hp-ko";
        // lane B509: a hint template (Ui.Hint names its keys for the player's device and draws each as a badge)
        private const string PickerHint = "[←] / [→]  Select   •   Confirm   •   Click to choose";
        private static readonly Color RemasteredBack = new Color32(10, 30, 40, 255);
        private static readonly Color ClassicBack = new Color32(10, 14, 42, 255);

        private readonly VisualElement _layer, _panel, _header, _cards, _footer;
        private readonly PickerEnsembleLayer _modelsLayer;
        private readonly Label _title, _prompt, _hint;
        private readonly Button _back;
        private readonly Card[] _slots = new Card[PartyPickerState.MaxRows];
        private readonly MemberStrip _strip;
        private readonly PartyPickerState _state = new();
        private readonly PartyPickerState _navState = new();
        private readonly PartyPickerModel _model = new();
        private readonly PartyPickerDriver _driver = new();
        private readonly PartyPickerStage _stage = new();
        private readonly TextAdapter _names = new();
        private readonly byte[] _buffer = new byte[PartyPickerState.WireBytes];
        private readonly byte[] _navBuffer = new byte[PartyPickerState.WireBytes];
        private readonly List<string> _prefetch = new(PartyPickerState.MaxRows);
        private readonly List<string> _prefetchWeapons = new(PartyPickerState.MaxRows);
        private readonly List<string> _prefetchArmours = new(PartyPickerState.MaxRows);

        private PickerMode _shown = PickerMode.None;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private VisualElement? _lastStripHost;
        private int _builtLook = -1, _hover = -1, _lastCursor = -1, _stageVersion = -1;
        private bool _layoutDirty = true, _logged, _layerShown, _triangleOpen, _hoverOverCursor;
        private int _warmStep;
        private bool _warmDone;
        private float _laidOutWidth = -1, _laidOutHeight = -1;
        /// <summary>A card's height beyond its 3D figure (stat plinth, margins), measured once laid out.</summary>
        private float _chrome = 92f;
        private byte _owned;
        private GameHost? _lastHost;

        private static readonly Type[] WarmJitTypes =
        {
            typeof(PartyPickerStage),
            typeof(PartyPickerView),
            typeof(PartyPickerModel),
            typeof(PartyPickerDriver),
            typeof(MemberStrip),
            typeof(PickerLayout),
            typeof(PickerFit),
        };

        /// <summary>Main-thread cost hooks for the self-check (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost, PumpCost;
        /// <summary>Review B382: bytes allocated inside Render/Pump while cost hooks are active, for the checks.</summary>
        internal static long OwnAllocBytes;
        /// <summary>Main-thread time in the stage's Show and the cards' Present (Stopwatch ticks), for the checks.</summary>
        internal static long ShowTicks, PresentTicks;

        internal PickerMode Mode => _shown;
        internal bool CardsOpen => _shown is PickerMode.Select or PickerMode.Target;
        /// <summary>A left press inside the open party-picker layer, including the margin, is the picker's.</summary>
        internal bool ClaimsPress(Vector2 screenPos) => GameInput.ClaimsOverlayPress(_layerShown, _layer, screenPos);
        internal bool StripOpen => _shown == PickerMode.Page && _strip.Attached;
        internal PartyPickerState State => _state;
        internal PartyPickerModel Model => _model;
        internal PartyPickerDriver Driver => _driver;
        internal PartyPickerStage Stage => _stage;
        internal MemberStrip Strip => _strip;
        internal Rect PanelBounds => _panel.worldBound;
        internal Button BackButton => _back;

        /// <summary>
        /// Pure rule: whether Left/Right inputs should navigate this picker horizontally (mapped to Up/Down).
        /// True ONLY on horizontal multi-member card selects (Select, and single-target non-Aeon Target);
        /// false on the option list, inside member pages (where Left/Right switch tabs/columns), Aeon lists,
        /// and all-target confirms (which have no cursor).
        /// </summary>
        public static bool ShouldRemapHorizontal(PartyPickerState? s) =>
            s != null && s.Open && !s.Aeons && s.Rows > 0
            && (s.Mode == PickerMode.Select || (s.Mode == PickerMode.Target && s.Single));

        /// <summary>
        /// Pure rule (lane B293): true when the party cards wrap onto 2+ rows, so Up/Down must move between rows and
        /// Left/Right along each row via <see cref="FieldMenu.MenuLayoutNav"/> instead of flat horizontal projection.
        /// </summary>
        public static bool ShouldUseGridNav(PartyPickerState? s, int perRow) =>
            ShouldRemapHorizontal(s) && perRow > 0 && perRow < s!.Rows;

        /// <summary>
        /// Resolves a directional press over a <paramref name="perRow"/>-column wrapped party picker to the target
        /// game row index, or <c>-1</c> if no selectable card lies in that direction.
        /// </summary>
        public static int ResolveGridMove(PartyPickerState? s, int perRow, int currentRow, FieldMenu.MenuNavDirection direction)
        {
            if (s == null || perRow <= 0 || direction == FieldMenu.MenuNavDirection.None) return -1;
            Span<FieldMenu.MenuNavSlot> slots = stackalloc FieldMenu.MenuNavSlot[PartyPickerState.MaxRows];
            int count = 0;
            int total = 0;
            for (int i = 0; i < s.Rows; i++)
                if (s.Players[i] != 0xff) total++;
            int drawn = 0;
            for (int i = 0; i < s.Rows; i++)
            {
                if (s.Players[i] == 0xff) continue;
                int visual = drawn++;
                if (!s.CanChoose(i)) continue;
                // Review fix (B293): rows are centred (.picker-cards justify-content: center, SyncScreenBudgets), so a
                // short last row sits half a card right per missing slot; navigate over the drawn positions.
                int row = visual / perRow;
                int rowItems = Math.Min(perRow, total - row * perRow);
                float x = visual % perRow + 0.5f * (perRow - rowItems);
                slots[count++] = new FieldMenu.MenuNavSlot(i, x, row);
            }
            return FieldMenu.MenuLayoutNav.FindTarget(slots.Slice(0, count), currentRow, direction);
        }

        /// <summary>
        /// Zero-allocation check called right before <see cref="GameInput.Poll"/> so single-row horizontal navigation
        /// and multi-row layout-driven navigation activate and deactivate on the exact frame the picker opens or closes.
        /// </summary>
        internal void SyncNav(Snapshot s, FfxGame game, bool blocked, double now, out bool horizontal, out bool suppressDir)
        {
            horizontal = false;
            suppressDir = false;
            if (blocked || (s.Menus.MainMask & 0x20_005eu) == 0)
            {
                ResetGridNav();
                return;
            }
            int n = game.PartyPickerState(_navBuffer);
            if (n <= 0 || !_navState.Decode(_navBuffer, n))
            {
                ResetGridNav();
                return;
            }
            if (ShouldUseGridNav(_navState, _laidOutPerRow))
            {
                suppressDir = true;
                // Review fix (B293): a grid move walks the game's cursor through the rows between, a few updates per
                // step; a raw Confirm in that window would pick a member the player never saw lit (or use an item on
                // them). While a walk is in flight, Confirm is FFXU's: walk on to the drawn card, then confirm there.
                if (_driver.FocusedTargetRow >= 0 && GameInput.ConfirmPressedThisFrame()
                    && _driver.Click(_driver.FocusedTargetRow, _navState, now))
                {
                    GameInput.WithholdConfirmPress();
                    _confirmTaken = true;
                }
                var held = GameInput.ReadHeldDirection();
                if (!_gridNavActive)
                {
                    _gridNavActive = true;
                    _gridNavRepeat.Reset();
                    _gridNavWaitRelease = held != FieldMenu.MenuNavDirection.None;
                }
                if (_gridNavWaitRelease)
                {
                    if (held == FieldMenu.MenuNavDirection.None) _gridNavWaitRelease = false;
                    return;
                }
                var step = FieldMenu.MenuLayoutNav.StepRepeat(ref _gridNavRepeat, held, now);
                if (step != FieldMenu.MenuNavDirection.None)
                {
                    int origin = _driver.FocusedTargetRow >= 0 ? _driver.FocusedTargetRow : _navState.Cursor;
                    int target = ResolveGridMove(_navState, _laidOutPerRow, origin, step);
                    if (target >= 0) _driver.Focus(target, _navState, now);
                    else if (_driver.Busy && _driver.FocusedTargetRow < 0) _driver.Clear();
                }
                return;
            }
            ResetGridNav();
            horizontal = ShouldRemapHorizontal(_navState);
        }

        internal void ResetGridNav()
        {
            _confirmTaken = false;
            _gridNavActive = false;
            _gridNavWaitRelease = false;
            _gridNavRepeat.Reset();
        }

        internal bool IsHorizontalNavActive(Snapshot s, FfxGame game)
        {
            if ((s.Menus.MainMask & 0x20_005eu) == 0) return false;
            int n = game.PartyPickerState(_navBuffer);
            if (n <= 0 || !_navState.Decode(_navBuffer, n)) return false;
            return ShouldRemapHorizontal(_navState) && !ShouldUseGridNav(_navState, _laidOutPerRow);
        }

        internal PartyPickerView(VisualElement root)
        {
            var safe = Ui.Safe(root);
            _layer = new VisualElement { name = "picker-layer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("picker-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-party-picker");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);
            // the game reads the keyboard and pad itself: UI Toolkit's own navigation must not move anything here
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = new VisualElement { name = "picker-panel", pickingMode = PickingMode.Position };
            _panel.AddToClassList("picker-panel");
            _layer.Add(_panel);
            _panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _panel.RegisterCallback<GeometryChangedEvent>(_ => _layoutDirty = true);

            _header = new VisualElement { name = "picker-header", pickingMode = PickingMode.Ignore };
            _header.AddToClassList("picker-header");
            _panel.Add(_header);

            var titleGroup = new VisualElement { name = "picker-title-group", pickingMode = PickingMode.Ignore };
            titleGroup.AddToClassList("picker-title-group");
            _header.Add(titleGroup);
            var accent = new VisualElement { name = "picker-title-accent", pickingMode = PickingMode.Ignore };
            accent.AddToClassList("picker-title-accent");
            titleGroup.Add(accent);
            _title = Ui.Label(titleGroup, "picker-title", "");
            _prompt = Ui.Label(titleGroup, "picker-prompt", "");

            var rule = new VisualElement { name = "picker-header-rule", pickingMode = PickingMode.Ignore };
            rule.AddToClassList("picker-header-rule");
            _header.Add(rule);

            _modelsLayer = new PickerEnsembleLayer(_stage, _slots);
            _panel.Add(_modelsLayer);

            _cards = new VisualElement { name = "picker-cards", pickingMode = PickingMode.Ignore };
            _cards.AddToClassList("picker-cards");
            _panel.Add(_cards);
            for (int i = 0; i < _slots.Length; i++)
            {
                var card = new Card(_cards, _panel, _stage, i, delegatedToLayer: true);
                int slot = i;
                card.Root.RegisterCallback<PointerEnterEvent>(_ => Hover(slot, true));
                card.Root.RegisterCallback<PointerLeaveEvent>(_ => Hover(slot, false));
                card.Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0) return;
                    if (e.clickCount <= 1) ClickCard(slot);
                    e.StopPropagation();
                });
                _slots[i] = card;
            }

            _footer = new VisualElement { name = "picker-footer", pickingMode = PickingMode.Ignore };
            _footer.AddToClassList("picker-footer");
            _panel.Add(_footer);
            _hint = Ui.Label(_footer, "picker-hint", "");
            _back = new Button(OnBack) { name = "picker-back", text = "Back", focusable = false };
            _back.AddToClassList("picker-back");
            _footer.Add(_back);

            _strip = new MemberStrip(_stage, OnStripClick);
            if (sheet != null) _strip.Root.styleSheets.Add(sheet);
            _layer.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor;
            SyncLook();
            SetLayerShown(false);
        }

        private void SetLayerShown(bool show)
        {
            _layerShown = show;
            _layer.pickingMode = show ? PickingMode.Position : PickingMode.Ignore;
            _layer.style.translate = show ? new Translate(0f, 0f) : new Translate(-100000f, 0f);
            _layer.style.opacity = 1f;
            _panel.pickingMode = show ? PickingMode.Position : PickingMode.Ignore;
        }

        /// <summary>
        /// Lane B171: spreads one tiny warm-up step per early field frame (after PauseView.Warm finishes) so the
        /// first open of the party picker does not pay Mono JIT, composite PSO compilation, or first-time UI Toolkit
        /// style/layout/mesh construction. Stage.Atlas remains null throughout.
        /// </summary>
        internal void WarmUpTick()
        {
            if (_warmDone || _shown != PickerMode.None || _layer.panel == null) return;
            int step = _warmStep++;
#if !ENABLE_IL2CPP
            if (step < WarmJitTypes.Length)
            {
                PcMenuJit.CompileType(WarmJitTypes[step], null);
                return;
            }
            step -= WarmJitTypes.Length;
#endif
            if (step == 0)
            {
                _stage.EnsureOutline();
                return;
            }
            if (step == 1)
            {
                _stage.WarmOutlinePipeline();
                return;
            }
            if (step == 2)
            {
                Ui.Text(_title, "Status");
                Ui.Text(_prompt, "Choose a member");
                Ui.Hint(_hint, PickerHint);
                for (int i = 0; i < 7 && i < _slots.Length; i++)
                    _slots[i].BindWarmSample();
                LayoutForCount(7);
                _layer.style.translate = new Translate(0f, 0f);
                _layer.style.opacity = 0.004f;
                _panel.pickingMode = PickingMode.Ignore;
                return;
            }
            if (step == 3)
            {
                LayoutForCount(7);
                SetLayerShown(false);
                _warmDone = true;
                return;
            }
            SetLayerShown(false);
            _warmDone = true;
        }

        internal void SyncLook()
        {
            bool classic = Looks.LiveLook.Classic;
            _layer.EnableInClassList("picker-classic", classic);
            _strip.Root.EnableInClassList("picker-classic", classic);
            _stage.SetBackdrop(classic ? ClassicBack : RemasteredBack, classic);
        }

        /// <summary>
        /// Reads the game's character-select state (one 96-byte copy per decoded update) and shows the ensemble stage,
        /// the compact member strip, or nothing.
        /// </summary>
        internal PickerMode Render(Snapshot s, FfxGame? game, UiText text, bool field, VisualElement? stripHost)
        {
            if (!field && _shown == PickerMode.None && _owned == 0 && !_triangleOpen) return PickerMode.None;
            if (RenderCost == null) return RenderCore(s, game, text, field, stripHost);
            long b0 = Allocation.AllocCounter.Available ? Allocation.AllocCounter.TotalBytes() : -1;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            var shown = RenderCore(s, game, text, field, stripHost);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
            if (b0 >= 0) { long d = Allocation.AllocCounter.Since(b0); if (d > 0) OwnAllocBytes += d; }
            return shown;
        }

        private PickerMode RenderCore(Snapshot s, FfxGame? game, UiText text, bool field, VisualElement? stripHost)
        {
            bool triangleOpen = field && game != null && (s.Menus.MainMask & 0x20_005eu) != 0;
            _triangleOpen = triangleOpen;
            int n = triangleOpen ? game!.PartyPickerState(_buffer) : 0;
            if (n <= 0 || !_state.Decode(_buffer, n))
            {
                _state.Clear();
                Close(releaseTargets: !triangleOpen);
                return PickerMode.None;
            }
            _driver.Observe(_state);
            var mode = _state.Mode;
            if (mode == PickerMode.Page && stripHost == null) mode = PickerMode.None;
            int look = Looks.LiveLook.Classic ? 1 : 0;
            if (look != _builtLook) { _builtLook = look; SyncLook(); }
            if (mode == PickerMode.None || _state.Aeons || _state.Rows == 0)
            {
                if (_state.Mode == PickerMode.None && _state.Rows > 0) Prefetch(look == 1 ? ClassicBack : RemasteredBack);
                Close(releaseTargets: false);
                return PickerMode.None;
            }
            if (!_warmDone) { _warmDone = true; _layer.style.opacity = 1f; }
            ulong key = PartyPickerModel.ChangeKey(_state, s, mode, look, text.Language)
                ^ ((ulong)Looks.ModelDetail.ModelDetailSettings.Revision * 0x9e3779b97f4a7c15ul);
            if (_hasChangeKey && key == _lastChangeKey && mode == _shown
                && (mode != PickerMode.Page || ReferenceEquals(_lastStripHost, stripHost)))
                return mode;
            _hasChangeKey = true;
            _lastChangeKey = key;
            _lastStripHost = mode == PickerMode.Page ? stripHost : null;
            _names.Bind(text);
            _model.Build(_state, s, _names);
            if (_model.Rows.Count == 0)
            {
                Close(releaseTargets: false);
                return PickerMode.None;
            }
            var library = StateView3D.Instance?.Library;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _stage.Show(_model.Rows, library, look == 1 ? ClassicBack : RemasteredBack, animateOnlyMarked: mode == PickerMode.Page);
            ShowTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            if (mode == PickerMode.Page)
            {
                if (_layerShown) SetLayerShown(false);
                _modelsLayer.Reset();
                _strip.Attach(stripHost!);
                _strip.Present(_model);
                SyncStripMarks();
            }
            else
            {
                _strip.Detach();
                SetLayerShown(true);
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                Present();
                PresentTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t1;
            }
            if (!_logged || mode != _shown)
            {
                _logged = true;
                Debug.Log($"ffx: party picker: {mode} rows={_state.Rows} selectable={_state.Selectable} cursor={_state.Cursor} "
                    + $"option={_state.Option} flags=0x{_state.Flags:x2} models=[{Models()}]");
            }
            _shown = mode;
            return mode;
        }

        private string Models()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var r in _model.Rows)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(r.Model.Length > 0 ? r.Model : "-");
                if (r.WeaponModel.Length > 0 || r.ArmourModel.Length > 0)
                {
                    sb.Append('(');
                    sb.Append(r.WeaponModel.Length > 0 ? r.WeaponModel : "-");
                    if (r.ArmourModel.Length > 0) { sb.Append('/'); sb.Append(r.ArmourModel); }
                    sb.Append(')');
                }
            }
            return sb.ToString();
        }

        private void Prefetch(Color backdrop)
        {
            _prefetch.Clear();
            _prefetchWeapons.Clear();
            _prefetchArmours.Clear();
            for (int i = 0; i < _state.Rows; i++)
            {
                var name = PartyPickerState.ModelName(_state.Models[i]);
                if (name.Length == 0) continue;
                _prefetch.Add(name);
                _prefetchWeapons.Add(PartyPickerState.ModelName(_state.WeaponModels[i]));
                _prefetchArmours.Add(PartyPickerState.ModelName(_state.ArmourModels[i]));
            }
            if (_prefetch.Count > 0)
            {
                float width = _cards.contentRect.width;
                if (width > 1f)
                {
                    var (perRow, cardWidth, modelHeight) = ComputeCardMetrics(_prefetch.Count, width, CardsHeight());
                    SyncScreenBudgets(_prefetch.Count, perRow, cardWidth, modelHeight);
                    _stage.SetDesiredCellHeight(modelHeight * PickerModelElement.CursorScale * CurrentPanelScale());
                }
            }
            _stage.Prefetch(StateView3D.Instance?.Library, _prefetch, backdrop, _prefetchWeapons, _prefetchArmours);
        }

        private void Close(bool releaseTargets = true)
        {
            bool stageHasTargets = releaseTargets && _stage.Atlas != null;
            if (_shown == PickerMode.None && !_strip.Attached && _owned == 0 && !_stage.Open && !_layerShown && !stageHasTargets) return;
            if (_shown != PickerMode.None) Debug.Log("ffx: party picker: closed");
            _shown = PickerMode.None;
            GameInput.HorizontalListNav = false;
            ResetGridNav();
            _laidOutPerRow = 0;
            _hover = -1;
            _lastCursor = -1;
            _hoverOverCursor = false;
            _modelsLayer.Reset();
            _hasChangeKey = false;
            _lastStripHost = null;
            _driver.Reset();
            ClearOwned(null, TapAll);
            _strip.Detach();
            _stage.Hide(releaseTargets);
            SetLayerShown(false);
            _layoutDirty = true;
            _gearFitHeld = float.PositiveInfinity;
        }

        private void Present()
        {
            Ui.Text(_title, _model.Title);
            bool all = _state.Mode == PickerMode.Target && !_state.Single;
            Ui.Text(_prompt, all ? "All members" : "Choose a member");
            Ui.Hint(_hint, all ? "Confirm or click to use on all" : PickerHint);
            if (_state.Cursor != _lastCursor)
            {
                _lastCursor = _state.Cursor;
                _hoverOverCursor = false;
            }
            int count = _model.Rows.Count;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (i >= count) { _slots[i].Hide(); continue; }
                var row = _model.Rows[i];
                bool marked = row.IsCursor || (all && !row.Greyed);
                _slots[i].Bind(row, marked);
                _stage.SetMark(i, marked ? PartyPickerStage.Mark.Cursor
                    : i == _hover && !row.Greyed ? PartyPickerStage.Mark.Hover : PartyPickerStage.Mark.None);
            }
            _modelsLayer.Sync(count, _hoverOverCursor);
            _layoutDirty |= _cards.childCount > 0 && count != _laidOutCount;
        }

        private void SyncStripMarks()
        {
            int count = _model.Rows.Count;
            for (int i = 0; i < PartyPickerStage.MaxCells; i++)
                _stage.SetMark(i, i < count && _model.Rows[i].IsCursor ? PartyPickerStage.Mark.Cursor : PartyPickerStage.Mark.None);
        }

        private int _laidOutCount = -1;
        private int _laidOutPerRow;
        private int _laidOutExtentRevision = -1;
        private float _gearFitHeld = float.PositiveInfinity;
        private FieldMenu.MenuNavRepeat _gridNavRepeat;
        private bool _gridNavActive;
        private bool _gridNavWaitRelease;
        // The Confirm a grid walk took (until it is let go): the driver's own pick goal, not a player override.
        private bool _confirmTaken;

        private void Layout() => LayoutForCount(_model.Rows.Count);

        private void LayoutForCount(int count)
        {
            float width = _cards.contentRect.width;
            if (!(width > 1f) || count <= 0) return;
            float height = CardsHeight();
            if (_slots[0].Measured(out float chrome) && Mathf.Abs(chrome - _chrome) > 1f)
            {
                _chrome = chrome;
                _layoutDirty = true;
            }
            bool sameGeometry = Mathf.Abs(width - _laidOutWidth) < .5f && Mathf.Abs(height - _laidOutHeight) < .5f
                && count == _laidOutCount;
            if (_stage.ExtentRevision != _laidOutExtentRevision)
            {
                _laidOutExtentRevision = _stage.ExtentRevision;
                _layoutDirty = true;
            }
            if (!_layoutDirty && sameGeometry) return;
            if (!sameGeometry) _gearFitHeld = float.PositiveInfinity;
            _layoutDirty = false;
            _laidOutWidth = width;
            _laidOutHeight = height;
            _laidOutCount = count;
            var (perRow, cardWidth, modelHeight) = ComputeCardMetrics(count, width, height);
            _laidOutPerRow = perRow;
            SyncScreenBudgets(count, perRow, cardWidth, modelHeight);
            _stage.SetDesiredCellHeight(modelHeight * PickerModelElement.CursorScale * CurrentPanelScale());
            for (int i = 0; i < _slots.Length; i++)
                if (i < count)
                {
                    _slots[i].Size(cardWidth, modelHeight, i % Math.Max(1, perRow) != 0);
                    _slots[i].Model.MarkDirtyRepaint();
                }
            _modelsLayer.MarkDirtyRepaint();
        }

        private (int PerRow, float CardWidth, float ModelHeight) ComputeCardMetrics(int count, float width, float height)
        {
            var (perRow, cardWidth, modelHeight) = PickerLayout.Fit(count, width, height, Card.Inset, _chrome,
                PartyPickerStage.CellAspect);
            // E33 ensemble presence: on a single-row lineup, let the transparent 3D figures stand tall across the
            // center of the screen (wide weapons extend freely into the open transparent air beside neighbors while
            // stat plinths stay cleanly aligned side by side at cardWidth).
            int rows = perRow > 0 ? (count + perRow - 1) / perRow : 1;
            if (rows == 1)
            {
                // Review B426: the lineup's height follows the members' measured body+gear spans (each member may be
                // pulled back up to MaxLineupPullBack on its own); held at its lowest while the layout is unchanged,
                // so a span that narrows as the lineup shrinks can never make it grow back and forth.
                float fit = GearFitHeight(count, cardWidth);
                if (fit < _gearFitHeld) _gearFitHeld = fit;
                modelHeight = PickerLayout.HeroicModelHeight(modelHeight, cardWidth, height, _chrome, _gearFitHeld);
            }
            return (perRow, cardWidth, modelHeight);
        }

        private float GearFitHeight(int count, float cardWidth)
        {
            float panelW = _panel.layout.width;
            if (!(panelW > 1f) || !float.IsFinite(panelW) || !(cardWidth > 1f)) return float.PositiveInfinity;
            float rowW = count * cardWidth + Math.Max(0, count - 1) * PickerLayout.Gap;
            float fit = float.PositiveInfinity;
            for (int i = 0; i < count && i < PartyPickerStage.MaxCells; i++)
            {
                if (!_stage.RawExtent(i, out float pMin, out float pMax)) continue;
                float cardCenterX = 0.5f * (panelW - rowW) + i * (cardWidth + PickerLayout.Gap) + 0.5f * cardWidth;
                fit = Mathf.Min(fit, PickerModelElement.MaxLineupPullBack
                    * PickerModelElement.GearFitModelHeight(pMin, pMax, cardCenterX, panelW, cardWidth));
            }
            return fit;
        }

        private void SyncScreenBudgets(int count, int perRow, float cardWidth, float modelHeight)
        {
            float panelW = _panel.layout.width;
            if (!(panelW > 1f) || !float.IsFinite(panelW) || !(modelHeight > 1f) || count <= 0 || perRow <= 0) return;
            float halfH = 0.5f * modelHeight;
            float maxShiftP = (PickerModelElement.MaxCleanShiftShare * cardWidth) / halfH;
            for (int i = 0; i < count && i < PartyPickerStage.MaxCells; i++)
            {
                int row = i / perRow;
                int col = i % perRow;
                int rowItems = Math.Min(perRow, count - row * perRow);
                float rowW = rowItems * cardWidth + Math.Max(0, rowItems - 1) * PickerLayout.Gap;
                float cardCenterX = 0.5f * (panelW - rowW) + col * (cardWidth + PickerLayout.Gap) + 0.5f * cardWidth;
                float safePMin = ((PickerModelElement.ScreenEdgePad - cardCenterX) / PickerModelElement.CursorScale) / halfH;
                float safePMax = ((panelW - PickerModelElement.ScreenEdgePad - cardCenterX) / PickerModelElement.CursorScale) / halfH;
                _stage.SetCellScreenBudget(i, safePMin, safePMax, maxShiftP);
            }
        }

        private float CurrentPanelScale()
        {
            float s = _panel.panel != null ? _panel.panel.scaledPixelsPerPoint : 0f;
            if (s > 0.01f && float.IsFinite(s)) return s;
            s = Ui.Instance?.PanelScale ?? 0f;
            if (s > 0.01f && float.IsFinite(s)) return s;
            return InterfaceScale.Panel(UserSettings.Current.UiScale) * InterfaceScale.PixelsPerUnit(Screen.width, Screen.height);
        }

        private float CardsHeight()
        {
            float layer = _layer.contentRect.height;
            if (!(layer > 1f)) return float.PositiveInfinity;
            var ps = _panel.resolvedStyle;
            float most = layer * PanelMaxShare;
            float header = _header.layout.height + _header.resolvedStyle.marginTop + _header.resolvedStyle.marginBottom;
            float footer = _footer.layout.height + _footer.resolvedStyle.marginTop + _footer.resolvedStyle.marginBottom;
            // Reserve 16 px headroom for the focused companion's gentle upward lift transition.
            float h = most - ps.paddingTop - ps.paddingBottom - ps.borderTopWidth - ps.borderBottomWidth - header - footer - 16f;
            return float.IsFinite(h) && h > 40f ? h : float.PositiveInfinity;
        }

        private void Hover(int slot, bool on)
        {
            int prevHover = _hover;
            if (on)
            {
                _hover = slot;
                _hoverOverCursor = true;
            }
            else if (_hover == slot)
            {
                _hover = -1;
                _hoverOverCursor = false;
            }
            if (CardsOpen && slot < _model.Rows.Count)
            {
                bool all = _state.Mode == PickerMode.Target && !_state.Single;
                if (on && prevHover >= 0 && prevHover != slot && prevHover < _model.Rows.Count)
                {
                    var prevRow = _model.Rows[prevHover];
                    bool prevMarked = prevRow.IsCursor || (all && !prevRow.Greyed);
                    if (!prevMarked) _stage.SetMark(prevHover, PartyPickerStage.Mark.None);
                }
                var row = _model.Rows[slot];
                bool marked = row.IsCursor || (all && !row.Greyed);
                if (!marked) _stage.SetMark(slot, on && !row.Greyed ? PartyPickerStage.Mark.Hover : PartyPickerStage.Mark.None);
                _modelsLayer.Sync(_model.Rows.Count, _hoverOverCursor);
            }
        }

        private void ClickCard(int slot)
        {
            if (!CardsOpen || slot >= _model.Rows.Count) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_state.Mode == PickerMode.Target && !_state.Single) { _driver.ConfirmAll(_state, now); return; }
            _driver.Click(_model.Rows[slot].Row, _state, now);
        }

        private void OnStripClick(int row)
        {
            if (_shown != PickerMode.Page) return;
            _driver.Click(row, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnBack()
        {
            if (!CardsOpen) return;
            _driver.Cancel(_state, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>
        /// Each frame: poses and draws the members while shown (nothing while shut), lays the ensemble out, and sends
        /// any click's next tap to the game.
        /// </summary>
        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (_shown == PickerMode.None && !_driver.Busy && _owned == 0)
            {
                if (_triangleOpen && !blocked) _stage.PrefetchTick(StateView3D.Instance?.Library);
                return;
            }
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long b0 = Allocation.AllocCounter.Available ? Allocation.AllocCounter.TotalBytes() : -1;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
            if (b0 >= 0) { long d = Allocation.AllocCounter.Since(b0); if (d > 0) OwnAllocBytes += d; }
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (_shown != PickerMode.None)
            {
                _stage.Tick(host.View, StateView3D.Instance?.Library, blocked);
                if (CardsOpen) Layout();
                if (_stage.Version != _stageVersion)
                {
                    _stageVersion = _stage.Version;
                    for (int i = 0; i < _slots.Length; i++) _slots[i].Model.Refresh();
                    _strip.Refresh();
                }
                if (CardsOpen) _modelsLayer.Sync(_model.Rows.Count, _hoverOverCursor);
            }
            bool menuOpen = _shown != PickerMode.None && _state.Open && s.Save.Valid && !s.World.Battle
                && !s.World.MapLoading && !s.World.MapChange && !s.World.SceneLoading
                && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu && s.Menus.MainMask != 0;
            bool held = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            if (_confirmTaken && !ConfirmHeld()) _confirmTaken = false;
            bool acted = !held && (_driver.Busy || _owned != 0)
                && (_gridNavActive ? PlayerActedNonDirectional(_confirmTaken) : PlayerActed());
            if (!menuOpen || held) ClearOwned(host, TapAll);
            else if (acted) ClearOwned(host, TapNav);
            int scan = _driver.NextScan(_state, menuOpen, held, acted, now, out bool quiet);
            if (scan == 0) return;
            _lastHost = host;
            _owned |= Bit(scan);
            host.TapUpdates(scan, 2, quiet);
        }

        private static byte Bit(int scan) => scan switch
        {
            PartyPickerDriver.ScanUp => TapUp,
            PartyPickerDriver.ScanDown => TapDown,
            PartyPickerDriver.ScanConfirm => TapConfirm,
            PartyPickerDriver.ScanCancel => TapCancel,
            PartyPickerDriver.ScanL1 => TapL1,
            PartyPickerDriver.ScanR1 => TapR1,
            _ => 0,
        };

        private void ClearOwned(GameHost? host, byte mask)
        {
            byte clear = (byte)(_owned & mask);
            if (clear == 0) return;
            _owned = (byte)(_owned & ~clear);
            var h = host ?? _lastHost;
            if (h == null) return;
            if ((clear & TapUp) != 0) h.ClearTap(PartyPickerDriver.ScanUp);
            if ((clear & TapDown) != 0) h.ClearTap(PartyPickerDriver.ScanDown);
            if ((clear & TapConfirm) != 0) h.ClearTap(PartyPickerDriver.ScanConfirm);
            if ((clear & TapCancel) != 0) h.ClearTap(PartyPickerDriver.ScanCancel);
            if ((clear & TapL1) != 0) h.ClearTap(PartyPickerDriver.ScanL1);
            if ((clear & TapR1) != 0) h.ClearTap(PartyPickerDriver.ScanR1);
        }

        private static bool ConfirmHeld()
        {
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.enterKey.isPressed || kb.numpadEnterKey.isPressed || kb.cKey.isPressed)) return true;
            var pad = FfxuKeys.ScreenPad();
            return pad != null && pad.buttonSouth.isPressed;
        }

        private static bool PlayerActedNonDirectional(bool confirmTaken)
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.xKey.isPressed || kb.escapeKey.isPressed)) return true;
            if (!confirmTaken && ConfirmHeld()) return true;
            var pad = FfxuKeys.ScreenPad();
            return pad != null && (pad.buttonEast.isPressed
                || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
                || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed);
        }

        private static bool PlayerActed()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed
                || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed
                || kb.wKey.isPressed || kb.aKey.isPressed
                || kb.sKey.isPressed || kb.dKey.isPressed
                || kb.enterKey.isPressed || kb.numpadEnterKey.isPressed
                || kb.cKey.isPressed || kb.xKey.isPressed || kb.escapeKey.isPressed))
                return true;
            var pad = FfxuKeys.ScreenPad();
            return pad != null && (pad.dpad.up.isPressed || pad.dpad.down.isPressed
                || pad.dpad.left.isPressed || pad.dpad.right.isPressed
                || pad.buttonSouth.isPressed || pad.buttonEast.isPressed
                || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
                || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone);
        }

        public void Dispose()
        {
            GameInput.HorizontalListNav = false;
            Close();
            _stage.Dispose();
        }

        // ---- self-check hooks ----
        internal VisualElement? CardElement(int slot) => (uint)slot < _slots.Length ? _slots[slot].Root : null;

        internal void BindCardForTest(int slot, PickerRow row, bool marked = false)
        {
            if ((uint)slot < _slots.Length) _slots[slot].Bind(row, marked);
        }

        internal bool ClickForTest(int slot)
        {
            if (!CardsOpen || slot >= _model.Rows.Count) return false;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_state.Mode == PickerMode.Target && !_state.Single) return _driver.ConfirmAll(_state, now);
            return _driver.Click(_model.Rows[slot].Row, _state, now);
        }

        internal bool BackForTest() => CardsOpen && _driver.Cancel(_state, Time.realtimeSinceStartupAsDouble);

        internal bool StripClickForTest(int row) => _shown == PickerMode.Page && _driver.Click(row, _state, Time.realtimeSinceStartupAsDouble);

        internal void HoverForTest(int slot, bool on) => Hover(slot, on);

        internal void OpenSelectForTest(IReadOnlyList<PickerRow> rows)
        {
            _shown = PickerMode.Select;
            _model.Rows.Clear();
            for (int i = 0; i < rows.Count; i++) _model.Rows.Add(rows[i]);
            Present();
        }

        /// <summary>One companion column: frameless transparent 3D figure standing above a sleek obsidian stat plinth.</summary>
        internal sealed class Card
        {
            internal readonly VisualElement Root;
            internal readonly PickerModelElement Model;
            private readonly VisualElement _plinth, _hpBar, _mpBar;
            private readonly Label _name, _level, _hp, _mp;
            private readonly int _slot;
            private int _shownLevel = -1;
            private uint _shownHp = uint.MaxValue, _shownMaxHp = uint.MaxValue, _shownMp = uint.MaxValue, _shownMaxMp = uint.MaxValue;
            private bool _shownKo;

            internal Card(VisualElement parent, VisualElement safePanel, PartyPickerStage stage, int slot, bool delegatedToLayer = false)
            {
                _slot = slot;
                Root = new VisualElement { name = "picker-card-" + slot, pickingMode = PickingMode.Position };
                Root.AddToClassList("picker-card");
                parent.Add(Root);

                Model = new PickerModelElement(stage, slot, allowHorizontalOverflow: true, safePanel: safePanel, cardsRow: parent, cardRoot: Root, delegatedToLayer: delegatedToLayer);
                Model.AddToClassList("picker-model");
                Root.Add(Model);

                _plinth = new VisualElement { name = "picker-plinth-" + slot, pickingMode = PickingMode.Ignore };
                _plinth.AddToClassList("picker-plinth");
                Root.Add(_plinth);

                var pip = new VisualElement { pickingMode = PickingMode.Ignore };
                pip.AddToClassList("picker-cursor-pip");
                _plinth.Add(pip);

                var topRow = new VisualElement { pickingMode = PickingMode.Ignore };
                topRow.AddToClassList("picker-plinth-top");
                _plinth.Add(topRow);

                var nameRow = new VisualElement { pickingMode = PickingMode.Ignore };
                nameRow.AddToClassList("picker-name-row");
                topRow.Add(nameRow);

                var partyDot = new VisualElement { pickingMode = PickingMode.Ignore };
                partyDot.AddToClassList("picker-party-dot");
                nameRow.Add(partyDot);

                _name = Ui.Label(nameRow, "picker-name", "");
                _level = Ui.Label(topRow, "picker-level", "");

                var hpRow = StatRow(_plinth, "HP", "picker-hp", out _hp);
                _hpBar = Bar(_plinth, "picker-hp-bar");
                var mpRow = StatRow(_plinth, "MP", "picker-mp", out _mp);
                _mpBar = Bar(_plinth, "picker-mp-bar");
                _ = hpRow; _ = mpRow;
                Ui.Show(Root, false);
            }

            private static VisualElement StatRow(VisualElement parent, string tag, string valueClass, out Label value)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("picker-stat-row");
                parent.Add(row);
                Ui.Label(row, "picker-stat-tag", tag);
                value = Ui.Label(row, valueClass, "");
                return row;
            }

            private static VisualElement Bar(VisualElement parent, string style)
            {
                var track = new VisualElement { pickingMode = PickingMode.Ignore };
                track.AddToClassList("picker-bar");
                parent.Add(track);
                var fill = new VisualElement { pickingMode = PickingMode.Ignore };
                fill.AddToClassList(style);
                track.Add(fill);
                return fill;
            }

            internal void Bind(PickerRow row, bool marked)
            {
                Ui.Show(Root, true);
                Root.EnableInClassList("picker-card-cursor", marked);
                Root.EnableInClassList("picker-card-greyed", row.Greyed);
                Root.EnableInClassList("picker-card-active", row.Active);
                Ui.Text(_name, row.Name);
                if (row.Level != _shownLevel) { _shownLevel = row.Level; Ui.Text(_level, $"SLv {row.Level}"); }
                bool ko = row.Ko || (row.MaxHp > 0u && row.Hp == 0u);
                if (row.Hp != _shownHp || row.MaxHp != _shownMaxHp || ko != _shownKo)
                {
                    _shownHp = row.Hp; _shownMaxHp = row.MaxHp; _shownKo = ko;
                    Ui.Text(_hp, $"{row.Hp}/{row.MaxHp}");
                    PartyBars.ApplyFill(_hpBar, PartyBars.VitalFill(row.Hp, row.MaxHp));
                    ApplyHpState(PartyBars.ClassifyHp(row.Hp, row.MaxHp, ko));
                }
                if (row.Mp != _shownMp || row.MaxMp != _shownMaxMp)
                {
                    _shownMp = row.Mp; _shownMaxMp = row.MaxMp;
                    Ui.Text(_mp, $"{row.Mp}/{row.MaxMp}");
                    PartyBars.ApplyFill(_mpBar, PartyBars.VitalFill(row.Mp, row.MaxMp));
                }
                Model.Sync(_slot);
            }

            private void ApplyHpState(BattleHudView.HpState state)
            {
                bool low = state == BattleHudView.HpState.Low;
                bool critical = state == BattleHudView.HpState.Critical;
                bool ko = state == BattleHudView.HpState.Ko;
                _hpBar.EnableInClassList(HpLowClass, low);
                _hpBar.EnableInClassList(HpCriticalClass, critical);
                _hpBar.EnableInClassList(HpKoClass, ko);
                _hp.EnableInClassList(HpLowClass, low);
                _hp.EnableInClassList(HpCriticalClass, critical);
                _hp.EnableInClassList(HpKoClass, ko);
            }

            /// <summary>A card's width beyond its frameless 3D model (0: the model spans the full column width).</summary>
            internal const float Inset = 0f;

            /// <summary>The card's height beyond its model, margin included, once laid out.</summary>
            internal bool Measured(out float chrome)
            {
                float card = Root.layout.height, model = Model.layout.height;
                chrome = card - model + Root.resolvedStyle.marginBottom + Root.resolvedStyle.marginTop;
                return Root.resolvedStyle.display != DisplayStyle.None && card > 1f && model > 1f && float.IsFinite(chrome);
            }

            internal void Size(float width, float modelHeight, bool gap)
            {
                var w = new StyleLength(width);
                if (Root.style.width != w) Root.style.width = w;
                var h = new StyleLength(modelHeight);
                if (Model.style.height != h) Model.style.height = h;
                var m = new StyleLength(gap ? PickerLayout.Gap : 0f);
                if (Root.style.marginLeft != m) Root.style.marginLeft = m;
            }

            internal void BindWarmSample()
            {
                Ui.Show(Root, true);
                Ui.Text(_name, "Tidus");
                Ui.Text(_level, "SLv 99");
                Ui.Text(_hp, "9999/9999");
                Ui.Text(_mp, "999/999");
                PartyBars.ApplyFill(_hpBar, 1f);
                PartyBars.ApplyFill(_mpBar, 1f);
                ApplyHpState(BattleHudView.HpState.Normal);
                _shownLevel = -1;
                _shownHp = _shownMaxHp = _shownMp = _shownMaxMp = uint.MaxValue;
                _shownKo = false;
            }

            internal void Hide() => Ui.Show(Root, false);
        }

        private sealed class TextAdapter : IPickerText
        {
            private UiText? _text;
            internal void Bind(UiText text) => _text = text;
            public string Member(Snapshot s, int character) => _text != null ? _text.Member(s, character) : $"#{character}";
        }
    }

    /// <summary>
    /// One member's picture: its cell of <see cref="PartyPickerStage.Atlas"/>, fitted inside the element (one
    /// textured quad, rebuilt only when the cell, the atlas or the element's size changes).
    /// </summary>
    internal sealed class PickerModelElement : VisualElement
    {
        /// <summary>Matches <c>.picker-card-cursor</c> CSS <c>scale: 1.035 1.035</c> so clamped gear stays inside both focused and unfocused.</summary>
        internal const float CursorScale = 1.035f;
        /// <summary>Panel-pixel inset from the safe screen edges so weapon tips and rim outlines stay cleanly on screen.</summary>
        internal const float ScreenEdgePad = 6f;
        /// <summary>Maximum horizontal shift (as a share of card width) keeping the body on its plinth before pull-back scale kicks in.</summary>
        internal const float MaxCleanShiftShare = 0.42f;

        /// <summary>
        /// Review B426: the most a single member is pulled back (drawn smaller than the lineup) before the whole
        /// single-row lineup is made shorter instead, so a pulled-back member is drawn at no less than 80% of the others' size.
        /// </summary>
        internal const float MaxLineupPullBack = 1.25f;

        /// <summary>
        /// Review B426: the tallest model height (panel px) at which a member whose measured body+gear span is
        /// [<paramref name="pMin"/>, <paramref name="pMax"/>] (half-height units) fits the safe screen edges and its
        /// clean plinth shift with no pull-back, for a card centred at <paramref name="cardCenterX"/> in a panel
        /// <paramref name="panelW"/> wide (the same budgets as <c>SyncScreenBudgets</c> and
        /// <see cref="PickerFraming.FitScreenScale"/>).
        /// </summary>
        internal static float GearFitModelHeight(float pMin, float pMax, float cardCenterX, float panelW, float cardW)
        {
            if (!(pMax > pMin)) return float.PositiveInfinity;
            float left = (cardCenterX - ScreenEdgePad) / CursorScale;
            float right = (panelW - ScreenEdgePad - cardCenterX) / CursorScale;
            float shift = Mathf.Max(0f, MaxCleanShiftShare * cardW);
            float halfH = float.PositiveInfinity;
            if (pMin < 0f) halfH = Mathf.Min(halfH, (left + shift) / -pMin);
            if (pMax > 0f) halfH = Mathf.Min(halfH, (right + shift) / pMax);
            if (left + right > 0f) halfH = Mathf.Min(halfH, (left + right) / (pMax - pMin));
            return halfH > 0f ? 2f * halfH : 1f;
        }

        private readonly PartyPickerStage _stage;
        private readonly bool _allowHorizontalOverflow;
        private readonly bool _delegatedToLayer;
        private readonly VisualElement? _safePanel, _cardsRow, _cardRoot;
        private int _cell;
        private int _framingVersion = -1;
        private bool _ready;
        private RenderTexture? _bound;

        internal int Cell => _cell;

        internal PickerModelElement(PartyPickerStage stage, int cell, bool allowHorizontalOverflow = false,
            VisualElement? safePanel = null, VisualElement? cardsRow = null, VisualElement? cardRoot = null,
            bool delegatedToLayer = false)
        {
            _stage = stage;
            _cell = cell;
            _allowHorizontalOverflow = allowHorizontalOverflow;
            _delegatedToLayer = delegatedToLayer;
            _safePanel = safePanel;
            _cardsRow = cardsRow;
            _cardRoot = cardRoot;
            pickingMode = PickingMode.Ignore;
            if (!delegatedToLayer)
            {
                generateVisualContent += Generate;
                RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
                if (_cardRoot != null) _cardRoot.RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
            }
        }

        internal void Sync(int cell)
        {
            if (cell != _cell)
            {
                _cell = cell;
                _framingVersion = -1;
                if (!_delegatedToLayer) MarkDirtyRepaint();
            }
            Refresh();
        }

        internal void Refresh()
        {
            bool ready = _stage.Ready(_cell);
            var tex = _stage.Atlas;
            int fv = _stage.CellFramingVersion(_cell);
            if (ready == _ready && ReferenceEquals(tex, _bound) && fv == _framingVersion) return;
            _ready = ready;
            _bound = tex;
            LivePicture.Watch(this, ready ? tex : null); // lane B471: through the one door
            _framingVersion = fv;
            if (!_delegatedToLayer) MarkDirtyRepaint();
        }

        internal bool TryComputeQuad(out Rect quad, out Rect uv)
        {
            quad = default;
            uv = default;
            if (!_stage.Ready(_cell) || _stage.Atlas == null) return false;
            var r = contentRect;
            if (r.width < 1f || r.height < 1f) return false;
            uv = _stage.Uv(_cell);
            if (_allowHorizontalOverflow)
            {
                _stage.CellExtent(_cell, out float pMin, out float pMax, out float camShift, out _);
                float safeLeft = float.NegativeInfinity, safeRight = float.PositiveInfinity;
                if (_safePanel != null && _cardsRow != null && _cardRoot != null)
                {
                    float panelW = _safePanel.layout.width;
                    float cardW = _cardRoot.layout.width;
                    if (panelW > 1f && cardW > 1f && float.IsFinite(panelW))
                    {
                        float cardCenterX = _cardsRow.layout.x + _cardRoot.layout.x + 0.5f * cardW;
                        float localCenterX = r.x + 0.5f * r.width;
                        safeLeft = localCenterX + (ScreenEdgePad - cardCenterX) / CursorScale;
                        safeRight = localCenterX + (panelW - ScreenEdgePad - cardCenterX) / CursorScale;
                    }
                }
                quad = PickerFraming.PlaceOverflowQuad(r, PartyPickerStage.StageAspect, pMin, pMax, camShift, safeLeft, safeRight);
            }
            else
            {
                quad = PickerFit.Inside(r, PartyPickerStage.CellAspect);
                float frac = PartyPickerStage.CellAspect / PartyPickerStage.StageAspect;
                float bodyU = Mathf.Clamp(_stage.CellBodyU(_cell), 0.5f * frac, 1f - 0.5f * frac);
                float uMin = uv.xMin + (bodyU - 0.5f * frac) * uv.width;
                uv = new Rect(uMin, uv.yMin, frac * uv.width, uv.height);
            }
            return true;
        }

        private void Generate(MeshGenerationContext context)
        {
            if (!_ready || !LivePicture.Live(_bound)) return; // lane B471: through the one door
            if (!TryComputeQuad(out var r, out var uv)) return;
            var mesh = context.Allocate(4, 6, _bound);
            var tint = new Color32(255, 255, 255, 255);
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMax) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMax) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMin) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMin) });
            mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
            mesh.SetNextIndex(0); mesh.SetNextIndex(2); mesh.SetNextIndex(3);
        }
    }

    /// <summary>
    /// Lane B382: single batched layer inside <c>picker-panel</c> (behind the stat plinths) that draws every visible
    /// party member's 3D quad in <see cref="PickerDrawOrder"/> order so the highlighted member (keys/pad cursor or
    /// mouse hover) always draws in front of its neighbours without changing flex layout or interrupting CSS transitions.
    /// </summary>
    internal sealed class PickerEnsembleLayer : VisualElement
    {
        private readonly PartyPickerStage _stage;
        private readonly PartyPickerView.Card[] _slots;
        private readonly PartyPickerStage.Mark[] _marks = new PartyPickerStage.Mark[PartyPickerState.MaxRows];
        private readonly int[] _order = new int[PartyPickerState.MaxRows];
        private readonly Rect[] _lastBounds = new Rect[PartyPickerState.MaxRows];
        private readonly float[] _lastOpacity = new float[PartyPickerState.MaxRows];
        private readonly bool[] _lastReady = new bool[PartyPickerState.MaxRows];
        private readonly int[] _lastFraming = new int[PartyPickerState.MaxRows];
        private RenderTexture? _lastAtlas;
        private int _count;
        private bool _hoverOverCursor;

        internal PickerEnsembleLayer(PartyPickerStage stage, PartyPickerView.Card[] slots)
        {
            _stage = stage;
            _slots = slots;
            name = "picker-models-layer";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 0f;
            style.top = 0f;
            style.right = 0f;
            style.bottom = 0f;
            style.overflow = Overflow.Visible;
            generateVisualContent += Generate;
        }

        internal void Reset()
        {
            if (_count == 0 && _lastAtlas == null) return;
            _count = 0;
            _lastAtlas = null;
            Array.Clear(_lastReady, 0, _lastReady.Length);
            MarkDirtyRepaint();
        }

        internal void Sync(int count, bool hoverOverCursor)
        {
            int n = Math.Min(count, _slots.Length);
            bool dirty = n != _count || hoverOverCursor != _hoverOverCursor;
            var atlas = _stage.Atlas;
            if (!ReferenceEquals(atlas, _lastAtlas)) { _lastAtlas = atlas; dirty = true; }
            _count = n;
            _hoverOverCursor = hoverOverCursor;
            for (int i = 0; i < n; i++)
            {
                var mark = _stage.MarkOf(i);
                if (mark != _marks[i]) { _marks[i] = mark; dirty = true; }
                bool ready = _stage.Ready(i);
                if (ready != _lastReady[i]) { _lastReady[i] = ready; dirty = true; }
                int fv = _stage.CellFramingVersion(i);
                if (fv != _lastFraming[i]) { _lastFraming[i] = fv; dirty = true; }
                var wb = _slots[i].Model.worldBound;
                var lb = _lastBounds[i];
                if (Mathf.Abs(wb.x - lb.x) > 0.05f || Mathf.Abs(wb.y - lb.y) > 0.05f
                    || Mathf.Abs(wb.width - lb.width) > 0.05f || Mathf.Abs(wb.height - lb.height) > 0.05f)
                {
                    _lastBounds[i] = wb;
                    dirty = true;
                }
                float op = _slots[i].Root.resolvedStyle.opacity;
                if (Mathf.Abs(op - _lastOpacity[i]) > 0.002f)
                {
                    _lastOpacity[i] = op;
                    dirty = true;
                }
            }
            if (dirty) MarkDirtyRepaint();
        }

        private void Generate(MeshGenerationContext context)
        {
            var tex = _stage.Atlas;
            if (!LivePicture.Live(tex) || _count <= 0) return; // lane B471: through the one door
            int n = PickerDrawOrder.Build(_marks, _count, _hoverOverCursor, _order);
            int drawable = 0;
            for (int k = 0; k < n; k++)
            {
                int slot = _order[k];
                if (_slots[slot].Model.TryComputeQuad(out _, out _)) drawable++;
            }
            if (drawable == 0) return;
            var mesh = context.Allocate(4 * drawable, 6 * drawable, tex);
            float ppp = panel != null ? panel.scaledPixelsPerPoint : 0f;
            bool snapPx = ppp > 0.01f && float.IsFinite(ppp);
            ushort vBase = 0;
            for (int k = 0; k < n; k++)
            {
                int slot = _order[k];
                var card = _slots[slot];
                if (!card.Model.TryComputeQuad(out var localQuad, out var uv)) continue;
                Vector2 tl = card.Model.ChangeCoordinatesTo(this, new Vector2(localQuad.xMin, localQuad.yMin));
                Vector2 br = card.Model.ChangeCoordinatesTo(this, new Vector2(localQuad.xMax, localQuad.yMax));
                if (snapPx)
                {
                    float x0 = Mathf.Round(tl.x * ppp);
                    float y0 = Mathf.Round(tl.y * ppp);
                    float wPx = Mathf.Round((br.x - tl.x) * ppp);
                    float hPx = Mathf.Round((br.y - tl.y) * ppp);
                    tl = new Vector2(x0 / ppp, y0 / ppp);
                    br = new Vector2((x0 + wPx) / ppp, (y0 + hPx) / ppp);
                }
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(card.Root.resolvedStyle.opacity) * 255f);
                var tint = new Color32(255, 255, 255, alpha);
                mesh.SetNextVertex(new Vertex { position = new Vector3(tl.x, tl.y, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMax) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(br.x, tl.y, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMax) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(br.x, br.y, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMin) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(tl.x, br.y, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMin) });
                mesh.SetNextIndex(vBase);
                mesh.SetNextIndex((ushort)(vBase + 1));
                mesh.SetNextIndex((ushort)(vBase + 2));
                mesh.SetNextIndex(vBase);
                mesh.SetNextIndex((ushort)(vBase + 2));
                mesh.SetNextIndex((ushort)(vBase + 3));
                vBase += 4;
            }
        }
    }

    /// <summary>
    /// Lane B382: pure draw-order rule for overlapping party picker figures. Unhighlighted members draw in lineup order
    /// (0..count-1); highlighted members draw last (in front of their neighbours). When both cursor and mouse hover are
    /// active on different slots, <paramref name="hoverOverCursor"/> puts the most recent highlight on top.
    /// </summary>
    internal static class PickerDrawOrder
    {
        public static int Build(ReadOnlySpan<PartyPickerStage.Mark> marks, int count, bool hoverOverCursor, Span<int> order)
        {
            int n = Math.Min(count, Math.Min(marks.Length, order.Length));
            int outCount = 0;
            for (int i = 0; i < n; i++)
                if (marks[i] == PartyPickerStage.Mark.None) order[outCount++] = i;
            var second = hoverOverCursor ? PartyPickerStage.Mark.Cursor : PartyPickerStage.Mark.Hover;
            var top = hoverOverCursor ? PartyPickerStage.Mark.Hover : PartyPickerStage.Mark.Cursor;
            for (int i = 0; i < n; i++)
                if (marks[i] == second) order[outCount++] = i;
            for (int i = 0; i < n; i++)
                if (marks[i] == top) order[outCount++] = i;
            return outCount;
        }
    }

    /// <summary>Fits a picture of one aspect (width / height) inside a rectangle without cropping (lane B150).</summary>
    public static class PickerFit
    {
        /// <summary>The largest <paramref name="aspect"/> rectangle inside <paramref name="r"/>, centred across and
        /// standing on its bottom edge.</summary>
        public static Rect Inside(Rect r, float aspect)
        {
            if (!(aspect > 0) || !(r.width > 0) || !(r.height > 0)) return r;
            float w = r.width, h = r.height;
            if (w / h > aspect) w = h * aspect; else h = w / aspect;
            return new Rect(r.x + (r.width - w) * .5f, r.yMax - h, w, h);
        }
    }
}
