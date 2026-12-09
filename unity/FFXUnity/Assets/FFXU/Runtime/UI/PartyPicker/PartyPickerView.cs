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
    /// Lane B150: the party picker. While the game asks for a member (the main menu's member select, or an item's or
    /// ability's "use on whom" window) it shows every member side by side as a posed 3D model
    /// (<see cref="PartyPickerStage"/>) with name, S.Lv and HP/MP; the game's cursor is outlined the way battle marks
    /// its target, and members the game refuses are greyed as the game greys them. Keyboard and pad go to the game as
    /// always (the cursor drawn is the game's); the mouse highlights on hover and, on a click, walks the game's own
    /// cursor there with taps and confirms (<see cref="PartyPickerDriver"/>). Back is the game's cancel.
    /// <para>
    /// Inside a member page it shows <see cref="MemberStrip"/> instead (the current member large, the others small): a
    /// click switches member through the game's own L1/R1.
    /// </para>
    /// </summary>
    internal sealed class PartyPickerView : IDisposable
    {
        private const float StickDeadzone = 0.55f;
        /// <summary>The panel's max-height share of the layer (ffxu-party-picker.uss .picker-panel max-height 92%).</summary>
        private const float PanelMaxShare = 0.92f;
        private const byte TapUp = 0x01, TapDown = 0x02, TapConfirm = 0x04, TapCancel = 0x08, TapL1 = 0x10, TapR1 = 0x20;
        private const byte TapNav = TapUp | TapDown | TapConfirm | TapL1 | TapR1;
        private const byte TapAll = TapNav | TapCancel;
        private static readonly Color RemasteredBack = new Color32(10, 30, 40, 255);
        private static readonly Color ClassicBack = new Color32(10, 14, 42, 255);

        private readonly VisualElement _layer, _panel, _header, _cards, _footer;
        private readonly Label _title, _prompt, _hint;
        private readonly Button _back;
        private readonly Card[] _slots = new Card[PartyPickerState.MaxRows];
        private readonly MemberStrip _strip;
        private readonly PartyPickerState _state = new();
        private readonly PartyPickerModel _model = new();
        private readonly PartyPickerDriver _driver = new();
        private readonly PartyPickerStage _stage = new();
        private readonly TextAdapter _names = new();
        private readonly byte[] _buffer = new byte[PartyPickerState.WireBytes];
        private readonly List<string> _prefetch = new(PartyPickerState.MaxRows);

        private PickerMode _shown = PickerMode.None;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private VisualElement? _lastStripHost;
        private int _builtLook = -1, _hover = -1, _stageVersion = -1;
        private bool _layoutDirty = true, _logged, _layerShown, _triangleOpen;
        private int _warmStep;
        private bool _warmDone;
        private float _laidOutWidth = -1, _laidOutHeight = -1;
        /// <summary>A card's height beyond its model (text, bars, padding, margin), measured once laid out.</summary>
        private float _chrome = 118f;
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
        /// <summary>Main-thread time in the stage's Show and the cards' Present (Stopwatch ticks), for the checks.</summary>
        internal static long ShowTicks, PresentTicks;

        internal PickerMode Mode => _shown;
        internal bool CardsOpen => _shown is PickerMode.Select or PickerMode.Target;
        internal bool StripOpen => _shown == PickerMode.Page && _strip.Attached;
        internal PartyPickerState State => _state;
        internal PartyPickerModel Model => _model;
        internal PartyPickerDriver Driver => _driver;
        internal PartyPickerStage Stage => _stage;
        internal MemberStrip Strip => _strip;
        internal Rect PanelBounds => _panel.worldBound;
        internal Button BackButton => _back;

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

            _panel = Ui.Panel(_layer, "picker-panel");
            _panel.AddToClassList("picker-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _panel.RegisterCallback<GeometryChangedEvent>(_ => _layoutDirty = true);

            _header = new VisualElement { name = "picker-header" };
            _header.AddToClassList("picker-header");
            _panel.Add(_header);
            _title = Ui.Label(_header, "picker-title", "");
            _prompt = Ui.Label(_header, "picker-prompt", "");

            _cards = new VisualElement { name = "picker-cards" };
            _cards.AddToClassList("picker-cards");
            _panel.Add(_cards);
            for (int i = 0; i < _slots.Length; i++)
            {
                var card = new Card(_cards, _stage, i);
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

            _footer = new VisualElement { name = "picker-footer" };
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
            _layer.style.translate = show ? new Translate(0f, 0f) : new Translate(-100000f, 0f);
            _layer.style.opacity = 1f;
            _panel.pickingMode = show ? PickingMode.Position : PickingMode.Ignore;
        }

        /// <summary>
        /// Lane B171: spreads one tiny warm-up step per early field frame (after PauseView.Warm finishes) so the
        /// first open of the party picker does not pay Mono JIT, PortraitOutline PSO compilation, or first-time
        /// UI Toolkit style/layout/mesh construction. Stage.Atlas remains null throughout.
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
                // Build UI Toolkit style resolution, text meshes, Flexbox card sizes and RenderChain once while
                // effectively invisible (opacity > 0 so UI Toolkit does not cull it), then park off-screen on the next
                // frame while keeping the 7 cards DisplayStyle.Flex so the first open only translates _layer on-screen.
                Ui.Text(_title, "Status");
                Ui.Text(_prompt, "Choose a member");
                Ui.Text(_hint, "Click a member to choose");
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
                // Re-measure card chrome once laid out on frame 2, then park off-screen keeping DisplayStyle.Flex warm.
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
            _stage.SetBackdrop(classic ? ClassicBack : RemasteredBack);
        }

        /// <summary>
        /// Reads the game's character-select state (one 64-byte copy per decoded update) and shows the cards, the strip
        /// or nothing. <paramref name="field"/>: the field menu can show (no battle, load or Esc menu);
        /// <paramref name="stripHost"/>: the open page's panel when it embeds the strip, else null.
        /// Returns what it shows.
        /// </summary>
        internal PickerMode Render(Snapshot s, FfxGame? game, UiText text, bool field, VisualElement? stripHost)
        {
            if (!field && _shown == PickerMode.None && _owned == 0 && !_triangleOpen) return PickerMode.None;
            if (RenderCost == null) return RenderCore(s, game, text, field, stripHost);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            var shown = RenderCore(s, game, text, field, stripHost);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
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
            // the page's strip shows only where a page hosts it; the cards only for the select and the window
            if (mode == PickerMode.Page && stripHost == null) mode = PickerMode.None;
            int look = Looks.LiveLook.Classic ? 1 : 0;
            // a look switch (F7, Settings) restyles the panel, cards and strip on the frame it happens
            if (look != _builtLook) { _builtLook = look; SyncLook(); }
            if (mode == PickerMode.None || _state.Aeons || _state.Rows == 0)
            {
                // the main menu's option list: load, warm-pose and warm-draw 1 member/frame before a select opens
                if (_state.Mode == PickerMode.None && _state.Rows > 0) Prefetch(look == 1 ? ClassicBack : RemasteredBack);
                Close(releaseTargets: false);
                return PickerMode.None;
            }
            // Cancel any in-flight early opacity warm-up immediately if the player opened the picker first.
            if (!_warmDone) { _warmDone = true; _layer.style.opacity = 1f; }
            ulong key = PartyPickerModel.ChangeKey(_state, s, mode, look, text.Language);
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
            foreach (var r in _model.Rows) { if (sb.Length > 0) sb.Append(' '); sb.Append(r.Model.Length > 0 ? r.Model : "-"); }
            return sb.ToString();
        }

        private void Prefetch(Color backdrop)
        {
            _prefetch.Clear();
            for (int i = 0; i < _state.Rows; i++)
            {
                var name = PartyPickerState.ModelName(_state.Models[i]);
                if (name.Length > 0) _prefetch.Add(name);
            }
            _stage.Prefetch(StateView3D.Instance?.Library, _prefetch, backdrop);
        }

        private void Close(bool releaseTargets = true)
        {
            bool stageHasTargets = releaseTargets && _stage.Atlas != null;
            if (_shown == PickerMode.None && !_strip.Attached && _owned == 0 && !_stage.Open && !_layerShown && !stageHasTargets) return;
            if (_shown != PickerMode.None) Debug.Log("ffx: party picker: closed");
            _shown = PickerMode.None;
            _hover = -1;
            _hasChangeKey = false;
            _lastStripHost = null;
            _driver.Reset();
            ClearOwned(null, TapAll);
            _strip.Detach();
            _stage.Hide(releaseTargets);
            SetLayerShown(false);
            _layoutDirty = true;
        }

        private void Present()
        {
            Ui.Text(_title, _model.Title);
            bool all = _state.Mode == PickerMode.Target && !_state.Single;
            Ui.Text(_prompt, _state.Mode == PickerMode.Target ? (all ? "All members" : "Choose a member") : "Choose a member");
            Ui.Text(_hint, all ? "Click to use on all" : "Click a member to choose");
            int count = _model.Rows.Count;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (i >= count) { _slots[i].Hide(); continue; }
                var row = _model.Rows[i];
                // an all-target command colours every member it reaches
                bool marked = row.IsCursor || (all && !row.Greyed);
                _slots[i].Bind(row, marked);
                _stage.SetMark(i, marked ? PartyPickerStage.Mark.Cursor
                    : i == _hover && !row.Greyed ? PartyPickerStage.Mark.Hover : PartyPickerStage.Mark.None);
            }
            _layoutDirty |= _cards.childCount > 0 && count != _laidOutCount;
        }

        private void SyncStripMarks()
        {
            int count = _model.Rows.Count;
            for (int i = 0; i < PartyPickerStage.MaxCells; i++)
                _stage.SetMark(i, i < count && _model.Rows[i].IsCursor ? PartyPickerStage.Mark.Cursor : PartyPickerStage.Mark.None);
        }

        private int _laidOutCount = -1;

        private void Layout() => LayoutForCount(_model.Rows.Count);

        private void LayoutForCount(int count)
        {
            float width = _cards.contentRect.width;
            if (!(width > 1f) || count <= 0) return;
            float height = CardsHeight();
            // the card's height beyond its model, once a card has been laid out (fonts and scale vary)
            if (_slots[0].Measured(out float chrome) && Mathf.Abs(chrome - _chrome) > 1f)
            {
                _chrome = chrome;
                _layoutDirty = true;
            }
            if (!_layoutDirty && Mathf.Abs(width - _laidOutWidth) < .5f && Mathf.Abs(height - _laidOutHeight) < .5f
                && count == _laidOutCount) return;
            _layoutDirty = false;
            _laidOutWidth = width;
            _laidOutHeight = height;
            _laidOutCount = count;
            var (perRow, cardWidth, modelHeight) = PickerLayout.Fit(count, width, height, Card.Inset, _chrome,
                PartyPickerStage.CellAspect);
            for (int i = 0; i < _slots.Length; i++)
                if (i < count) _slots[i].Size(cardWidth, modelHeight, i % Math.Max(1, perRow) != 0);
        }

        /// <summary>The height the cards may take: the panel's largest height (<see cref="PanelMaxShare"/> of the layer)
        /// less its padding, border, header and footer.</summary>
        private float CardsHeight()
        {
            float layer = _layer.contentRect.height;
            if (!(layer > 1f)) return float.PositiveInfinity;
            var ps = _panel.resolvedStyle;
            float most = layer * PanelMaxShare;
            float header = _header.layout.height + _header.resolvedStyle.marginTop + _header.resolvedStyle.marginBottom;
            float footer = _footer.layout.height + _footer.resolvedStyle.marginTop + _footer.resolvedStyle.marginBottom;
            float h = most - ps.paddingTop - ps.paddingBottom - ps.borderTopWidth - ps.borderBottomWidth - header - footer;
            return float.IsFinite(h) && h > 40f ? h : float.PositiveInfinity;
        }

        private void Hover(int slot, bool on)
        {
            if (on) _hover = slot;
            else if (_hover == slot) _hover = -1;
            if (CardsOpen && slot < _model.Rows.Count)
            {
                var row = _model.Rows[slot];
                bool all = _state.Mode == PickerMode.Target && !_state.Single;
                bool marked = row.IsCursor || (all && !row.Greyed);
                if (!marked) _stage.SetMark(slot, on && !row.Greyed ? PartyPickerStage.Mark.Hover : PartyPickerStage.Mark.None);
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
        /// Each frame: poses and draws the members while shown (nothing while shut), lays the cards out, and sends the
        /// click's next tap to the game (B29: only while its select is up and nothing else holds the input).
        /// </summary>
        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (_shown == PickerMode.None && !_driver.Busy && _owned == 0)
            {
                if (_triangleOpen && !blocked) _stage.PrefetchTick(StateView3D.Instance?.Library);
                return;
            }
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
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
            }
            bool menuOpen = _shown != PickerMode.None && _state.Open && s.Save.Valid && !s.World.Battle
                && !s.World.MapLoading && !s.World.MapChange && !s.World.SceneLoading
                && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu && s.Menus.MainMask != 0;
            bool held = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            bool acted = !held && (_driver.Busy || _owned != 0) && PlayerActed();
            if (!menuOpen || held) ClearOwned(host, TapAll);
            else if (acted) ClearOwned(host, TapNav);
            int scan = _driver.NextScan(_state, menuOpen, held, acted, now);
            if (scan == 0) return;
            _lastHost = host;
            _owned |= Bit(scan);
            host.TapUpdates(scan);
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

        private static bool PlayerActed()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = Keyboard.current;
            if (kb != null && (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed
                || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed
                || kb.wKey.isPressed || kb.aKey.isPressed
                || kb.sKey.isPressed || kb.dKey.isPressed
                || kb.enterKey.isPressed || kb.numpadEnterKey.isPressed
                || kb.cKey.isPressed || kb.xKey.isPressed || kb.escapeKey.isPressed))
                return true;
            var pad = Gamepad.current;
            return pad != null && (pad.dpad.up.isPressed || pad.dpad.down.isPressed
                || pad.dpad.left.isPressed || pad.dpad.right.isPressed
                || pad.buttonSouth.isPressed || pad.buttonEast.isPressed
                || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
                || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone);
        }

        public void Dispose()
        {
            Close();
            _stage.Dispose();
        }

        // ---- self-check hooks ----
        internal VisualElement? CardElement(int slot) => (uint)slot < _slots.Length ? _slots[slot].Root : null;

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

        /// <summary>One member card: the posed model above, the name, S.Lv, HP and MP below.</summary>
        private sealed class Card
        {
            internal readonly VisualElement Root;
            internal readonly PickerModelElement Model;
            private readonly Label _name, _level, _hp, _mp;
            private readonly VisualElement _hpBar, _mpBar;
            private readonly int _slot;
            private int _shownLevel = -1;
            private uint _shownHp = uint.MaxValue, _shownMaxHp = uint.MaxValue, _shownMp = uint.MaxValue, _shownMaxMp = uint.MaxValue;

            internal Card(VisualElement parent, PartyPickerStage stage, int slot)
            {
                _slot = slot;
                Root = new VisualElement { name = "picker-card-" + slot, pickingMode = PickingMode.Position };
                Root.AddToClassList("picker-card");
                parent.Add(Root);
                Model = new PickerModelElement(stage, slot);
                Model.AddToClassList("picker-model");
                Root.Add(Model);
                _name = Ui.Label(Root, "picker-name", "");
                _level = Ui.Label(Root, "picker-level", "");
                _hp = Ui.Label(Root, "picker-hp", "");
                _hpBar = Bar(Root, "picker-hp-bar");
                _mp = Ui.Label(Root, "picker-mp", "");
                _mpBar = Bar(Root, "picker-mp-bar");
                Ui.Show(Root, false);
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
                // the numbers' strings are built only when they change (the card rebinds every game update)
                if (row.Level != _shownLevel) { _shownLevel = row.Level; Ui.Text(_level, $"S.Lv {row.Level}"); }
                if (row.Hp != _shownHp || row.MaxHp != _shownMaxHp)
                {
                    _shownHp = row.Hp; _shownMaxHp = row.MaxHp;
                    Ui.Text(_hp, $"HP {row.Hp}/{row.MaxHp}");
                    Fill(_hpBar, row.Hp, row.MaxHp);
                }
                if (row.Mp != _shownMp || row.MaxMp != _shownMaxMp)
                {
                    _shownMp = row.Mp; _shownMaxMp = row.MaxMp;
                    Ui.Text(_mp, $"MP {row.Mp}/{row.MaxMp}");
                    Fill(_mpBar, row.Mp, row.MaxMp);
                }
                Model.Sync(_slot);
            }

            private static void Fill(VisualElement bar, uint value, uint max)
            {
                float f = max > 0 ? Mathf.Clamp01(value / (float)max) : 0f;
                var want = Length.Percent(f * 100f);
                if (bar.style.width != want) bar.style.width = want;
            }

            /// <summary>A card's width beyond its model: padding 8 + 8 and border 1 + 1 (ffxu-party-picker.uss).</summary>
            internal const float Inset = 18f;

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
                Ui.Text(_level, "S.Lv 99");
                Ui.Text(_hp, "HP 9999/9999");
                Ui.Text(_mp, "MP 999/999");
                Fill(_hpBar, 1, 1);
                Fill(_mpBar, 1, 1);
                _shownLevel = -1;
                _shownHp = _shownMaxHp = _shownMp = _shownMaxMp = uint.MaxValue;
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
        private readonly PartyPickerStage _stage;
        private int _cell;
        private bool _ready;
        private RenderTexture? _bound;

        internal PickerModelElement(PartyPickerStage stage, int cell)
        {
            _stage = stage;
            _cell = cell;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Generate;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        internal void Sync(int cell)
        {
            if (cell != _cell) { _cell = cell; MarkDirtyRepaint(); }
            Refresh();
        }

        internal void Refresh()
        {
            bool ready = _stage.Ready(_cell);
            var tex = _stage.Atlas;
            if (ready == _ready && ReferenceEquals(tex, _bound)) return;
            _ready = ready;
            _bound = tex;
            MarkDirtyRepaint();
        }

        private void Generate(MeshGenerationContext context)
        {
            if (!_ready || _bound == null) return;
            var r = contentRect;
            if (r.width < 1f || r.height < 1f) return;
            var uv = _stage.Uv(_cell);
            // fit the whole cell inside the element (never crop the figure): a wider element centres the cell, a
            // taller one stands it on the element's floor
            r = PickerFit.Inside(r, PartyPickerStage.CellAspect);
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
