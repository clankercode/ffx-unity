// FFXU (lane B211, aeon-pages): the styled Aeons and Customize pages' shared frame: its own layer in the equipment
// page's look (lane B153), the "FXXM" record read once per update, the game's own taps for clicks, and the game's
// yes/no window as a modal.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.EquipmentMarks;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// A styled page fed by the native extra menus record (<see cref="ExtraMenusState"/>, lane B196, version 2 by lane
    /// B211). It owns a layer with the equipment page's sheet and classes (header with the title and Back, a two-column
    /// body, a footer with the game's help line and FFXU's hint, a yes/no modal) and plays every click as the game's own
    /// taps through <see cref="ExtraMenusDriver"/> (B29: FFXU never writes an aeon, gear or the inventory). The record
    /// is read once per render; the page rebuilds its rows only when the record (less its update counter), the hover,
    /// the scroll, the look or the language change.
    /// </summary>
    internal abstract class ExtraStyledPage : IFieldMenuPage, IDisposable
    {
        private const byte MaskUp = 0x01, MaskDown = 0x02, MaskConfirm = 0x04, MaskCancel = 0x08, MaskShoulder = 0x10,
            MaskSide = 0x20;
        private const byte MaskNav = MaskUp | MaskDown | MaskConfirm | MaskShoulder | MaskSide;
        private const byte MaskAll = MaskNav | MaskCancel;

        public abstract int Bit { get; }
        public abstract string Title { get; }
        public bool Open => _open;
        public MenuList? Rows => null;
        public VisualElement? StripHost => null;
        public bool HasOwnBackButton => true;

        protected readonly VisualElement Layer, Panel, Body, LeftColumn, RightColumn;
        protected readonly Label TitleLabel, Badge;
        private readonly Label _help, _hint;
        private readonly Button _back;
        private readonly VisualElement _scrim;
        private readonly Label _dialogText;
        private readonly Button _dialogYes, _dialogNo;

        private readonly byte[] _buffer = new byte[ExtraMenusState.WireBytes];
        private readonly byte[] _helpBytes = new byte[ExtraMenusState.HelpBytes];
        private byte[] _helpExact = Array.Empty<byte>();
        private int _helpLength = -1;
        private string _helpText = "";
        private readonly TextAdapter _text = new();
        private bool _open, _hasKey, _wasLogged;
        private ulong _key;
        private byte _owned;
        private GameHost? _lastHost;
        protected int Hover = -1;

        /// <summary>The newest record (cleared when the game reports none). The checks fill it directly.</summary>
        internal readonly ExtraMenusState State = new();
        internal readonly ExtraMenusDriver Driver = new();
        /// <summary>For the self-test's log: the page as text (title | help | rows), set when the rows are rebuilt.</summary>
        internal string Summary { get; private set; } = "";
        internal Button BackButton => _back;
        internal Button DialogButton(bool yes) => yes ? _dialogYes : _dialogNo;
        internal bool DialogShown => _scrim.resolvedStyle.display != DisplayStyle.None && _scrim.style.display != DisplayStyle.None;
        internal bool ClassicClassActive => Layer.ClassListContains("equip-classic");
        internal Rect PanelBounds => Panel.worldBound;

        /// <summary>
        /// Main-thread cost hooks for the checks (stopwatch ticks per Render / Pump call). The render hook also
        /// gets the managed bytes its call allocated.
        /// </summary>
        internal static Action<long, long>? RenderCost;
        internal static Action<long>? PumpCost;

        protected ExtraStyledPage(VisualElement safe, string name)
        {
            Layer = new VisualElement { name = name + "-layer", pickingMode = PickingMode.Ignore };
            Layer.AddToClassList("equip-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-equipment");
            if (sheet != null) Layer.styleSheets.Add(sheet);
            var own = Resources.Load<StyleSheet>("ffxu-aeon-pages");
            if (own != null) Layer.styleSheets.Add(own);
            safe.Add(Layer);
            // the game takes the keys and the pad itself: UI Toolkit's own focus moves must not act on the page
            Layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            Layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            Layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            Panel = Ui.Panel(Layer, name + "-panel");
            Panel.pickingMode = PickingMode.Position;
            Panel.AddToClassList("equip-panel");
            Panel.AddToClassList("xm-panel");
            Panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());

            var header = Box(Panel, "equip-header");
            var titles = Box(header, "equip-title-group");
            TitleLabel = Ui.Label(titles, "equip-title", Title);
            Badge = Ui.Label(titles, "equip-inv-badge", "");
            Ui.Show(Badge, false);
            HeaderExtras(header);
            _back = new Button(OnBack) { name = name + "-back", text = "Back", focusable = false };
            _back.AddToClassList("equip-back-btn");
            header.Add(_back);

            Body = Box(Panel, "equip-body");
            LeftColumn = Box(Body, "equip-left-col");
            LeftColumn.AddToClassList("xm-left-col");
            RightColumn = Box(Body, "equip-right-col");

            var footer = Box(Panel, "equip-footer");
            _help = Ui.Label(footer, "equip-help", "");
            _hint = Ui.Label(footer, "equip-hint", "");

            _scrim = new VisualElement { name = name + "-scrim", pickingMode = PickingMode.Position };
            _scrim.AddToClassList("equip-modal-scrim");
            _scrim.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            Layer.Add(_scrim);
            var card = Ui.Panel(_scrim, name + "-dialog");
            card.pickingMode = PickingMode.Position;
            card.AddToClassList("equip-dialog-card");
            _dialogText = Ui.Label(card, "equip-dialog-prompt", "");
            var buttons = Box(card, "equip-dialog-buttons");
            // Yes over No, as the game's yes/no window draws them (B163, GameYesNo)
            _dialogYes = new Button(() => OnAnswer(true)) { name = name + "-yes", text = "Yes", focusable = false };
            _dialogYes.AddToClassList("equip-dialog-btn");
            _dialogNo = new Button(() => OnAnswer(false)) { name = name + "-no", text = "No", focusable = false };
            _dialogNo.AddToClassList("equip-dialog-btn");
            buttons.Add(_dialogYes);
            buttons.Add(_dialogNo);
            GameYesNo.Stack(buttons);
            Ui.Show(_scrim, false);
            Ui.Show(Layer, false);
        }

        /// <summary>The header's middle (Aeons: the view tabs). Called once, from the constructor.</summary>
        protected virtual void HeaderExtras(VisualElement header) { }

        protected static VisualElement Box(VisualElement parent, string cls, PickingMode picking = PickingMode.Ignore)
        {
            var e = new VisualElement { pickingMode = picking };
            e.AddToClassList(cls);
            parent.Add(e);
            return e;
        }

        public void Show(bool show)
        {
            if (show == _open) return;
            if (show)
            {
                _open = true;
                _hasKey = false;
                Ui.Show(Layer, true);
                return;
            }
            _open = false;
            _hasKey = false;
            _drawn = false;
            _holdSince = 0;
            Hover = -1;
            ClearOwned(_lastHost, MaskAll);
            Driver.Reset();
            State.Clear();
            OnHidden();
            Ui.Show(_scrim, false);
            Ui.Show(Layer, false);
            if (_wasLogged)
            {
                _wasLogged = false;
                Debug.Log($"ffx {Title.ToLowerInvariant()}: closed");
            }
        }

        /// <summary>
        /// Lane B373: true while the record is between two of the game's places (its control state opening or
        /// closing a window); the page then keeps the frame it drew last instead of a layout that lasts an update.
        /// </summary>
        protected virtual bool HoldFrame => false;

        // a frame of this open is on screen (cleared when the page hides)
        private bool _drawn;
        private long _holdSince;

        /// <summary>The longest a frame is held (a state the game stays in that the page doesn't know draws).</summary>
        public const double MaxHoldSeconds = 0.25;

        private bool Held(long now)
        {
            if (!_drawn || !HoldFrame) { _holdSince = 0; return false; }
            if (_holdSince == 0) _holdSince = now == 0 ? 1 : now;
            if (now - _holdSince <= (long)(MaxHoldSeconds * System.Diagnostics.Stopwatch.Frequency)) return true;
            _holdSince = 0;
            return false;
        }

        /// <summary>The page went away (release its 3D model and per-open state).</summary>
        protected virtual void OnHidden() { }

        public void SyncLook() => Layer.EnableInClassList("equip-classic", Looks.LiveLook.Classic);

        public void Render(Snapshot s, UiText text) => Render(s, null, text);

        public void Render(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_open) return;
            var hook = RenderCost;
            // the bytes are counted only while a check listens (lane B133's counter; -1 where a build can't count)
            long b0 = hook != null ? AllocCounter.TotalBytes() : 0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderCore(s, game, text);
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            // lane B196's tutorial check reads the extra pages' render cost from these
            ExtraMenuPage.RenderTicks += dt;
            ExtraMenuPage.Renders++;
            hook?.Invoke(dt, b0 < 0 ? AllocCounter.Unavailable : AllocCounter.Since(b0));
        }

        private void RenderCore(Snapshot s, FfxGame? game, UiText text)
        {
            if (game == null || s.World.MapLoading || s.World.MapChange || s.World.SceneLoading) return;
            int n = game.ExtraMenusState(_buffer);
            if (n <= 0 || !State.Parse(_buffer, n)) { State.Clear(); n = 0; }
            Driver.TabKindsFrom(State);
            bool classic = Looks.LiveLook.Classic;
            Layer.EnableInClassList("equip-classic", classic);
            ulong key = Key(_buffer, n, s, Hover, ScrollKey, classic, text.Language)
                ^ ((ulong)(uint)ExtraRebuildKey * 0x9e3779b97f4a7c15UL);
            if (_hasKey && key == _key) return;
            // lane B373: a record from between two of the game's places keeps the frame last drawn (its layout);
            // the key isn't stored, so every update asks again
            if (Held(System.Diagnostics.Stopwatch.GetTimestamp())) return;
            _hasKey = true;
            _key = key;
            _text.Bind(text, s);
            Rebuild(s, _text, HelpText(text), log: true);
        }

        /// <summary>EditMode and self-test staging: draws a record without a game.</summary>
        internal void RenderStaged(ExtraMenusState st, Snapshot s, IExtraMenusText text, bool classic, int hover = -1)
        {
            var b = new byte[ExtraMenusState.WireBytes];
            st.Encode(b);
            State.Parse(b, b.Length);
            Driver.TabKindsFrom(State);
            Hover = hover;
            _open = true;
            Ui.Show(Layer, true);
            Layer.EnableInClassList("equip-classic", classic);
            _hasKey = false;
            if (Held(0)) return;
            Rebuild(s, text, "", log: false);
        }

        private void Rebuild(Snapshot s, IExtraMenusText text, string help, bool log)
        {
            _drawn = true;
            Apply(s, text, help);
            DrawDialog(text);
            Summary = Describe();
            if (log && !_wasLogged && State.Open)
            {
                _wasLogged = true;
                Debug.Log($"ffx {Title.ToLowerInvariant()}: opened focus={State.Focus} rows={State.RowCount}");
            }
        }

        /// <summary>Builds the model and fills the page (the record is in <see cref="State"/>).</summary>
        protected abstract void Apply(Snapshot s, IExtraMenusText text, string help);

        /// <summary>The page as one line of text for the logs (title | help | rows).</summary>
        protected abstract string Describe();

        /// <summary>A number that changes when the page scrolls (part of the rebuild key).</summary>
        protected abstract int ScrollKey { get; }

        /// <summary>Optional extra page-local state folded into the rebuild key (e.g. Aeons' refused-abilities view).</summary>
        protected virtual int ExtraRebuildKey => 0;

        /// <summary>True on a frame where the page itself consumed keyboard/pad input to start a driver goal.</summary>
        protected virtual bool SuppressPlayerActed => false;

        protected void SetFooter(string help, string hint)
        {
            Ui.Text(_help, help);
            Ui.Show(_help, help.Length > 0);
            Ui.Text(_hint, hint);
        }

        /// <summary>The rebuild key: the record less its update counter, the members' numbers, hover, scroll, look.</summary>
        internal static ulong Key(byte[] b, int n, Snapshot? s, int hover, int scroll, bool classic, string? language)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < n; i++)
            {
                if (i >= 8 && i < 12) continue; // the update counter changes every update
                h = (h ^ b[i]) * 1099511628211UL;
            }
            void Mix(ulong v) { h = (h ^ v) * 1099511628211UL; }
            Mix((ulong)(uint)n); Mix((ulong)(uint)(hover + 1)); Mix((ulong)(uint)(scroll + 1)); Mix(classic ? 1UL : 0UL);
            Mix((ulong)(language?.GetHashCode() ?? 0));
            Mix((ulong)Text.ButtonGlyphs.Version);
            if (s != null)
            {
                foreach (var m in s.Save.Members)
                {
                    Mix(m.Hp); Mix(m.MaxHp); Mix(m.Mp); Mix(m.MaxMp); Mix(m.LimitCharge);
                }
            }
            return h;
        }

        private string HelpText(UiText text)
        {
            int len = State.HelpLength;
            bool same = len == _helpLength;
            for (int k = 0; same && k < len; k++) same = _helpBytes[k] == State.Help[k];
            if (same) return _helpText;
            _helpLength = len;
            Buffer.BlockCopy(State.Help, 0, _helpBytes, 0, len);
            if (len == 0) return _helpText = "";
            if (_helpExact.Length != len) _helpExact = new byte[len];
            Buffer.BlockCopy(State.Help, 0, _helpExact, 0, len);
            return _helpText = text.Raw(_helpExact);
        }

        private void DrawDialog(IExtraMenusText text)
        {
            var st = State;
            bool show = st.Open && st.DialogPresent;
            Ui.Show(_scrim, show);
            if (!show) return;
            Ui.Text(_dialogText, Decode(text, st.DialogTextBytes, st.DialogTextLength));
            string yes = Decode(text, st.DialogYes, st.DialogYesLength);
            string no = Decode(text, st.DialogNo, st.DialogNoLength);
            _dialogYes.text = st.DialogChoices ? (yes.Length > 0 ? yes : "Yes") : "OK";
            _dialogNo.text = no.Length > 0 ? no : "No";
            Ui.Show(_dialogNo, st.DialogChoices);
            _dialogYes.EnableInClassList("equip-dialog-btn-selected", !st.DialogChoices || GameYesNo.Selected(true, st.DialogCursor));
            _dialogNo.EnableInClassList("equip-dialog-btn-selected", st.DialogChoices && GameYesNo.Selected(false, st.DialogCursor));
        }

        protected static string Decode(IExtraMenusText text, byte[] bytes, int length)
        {
            if (length <= 0) return "";
            var b = new byte[Math.Min(length, bytes.Length)];
            Buffer.BlockCopy(bytes, 0, b, 0, b.Length);
            return text.Raw(b);
        }

        // ---- input ----

        internal ExtraSituation Situation => ExtraSituation.From(State);
        protected static double Now => Time.realtimeSinceStartupAsDouble;

        protected virtual void OnBack()
        {
            if (!_open || !State.Open) return;
            ClearPendingNavTaps();
            Driver.Back(Situation, Now);
        }

        private void OnAnswer(bool yes)
        {
            if (!_open || !State.Open || !State.DialogPresent) return;
            ClearPendingNavTaps();
            Driver.Answer(yes, Situation, Now);
        }

        /// <summary>For the self-test: Back and a yes/no answer as the buttons' clicks.</summary>
        internal void BackForTest() => OnBack();
        internal void AnswerForTest(bool yes) => OnAnswer(yes);

        /// <summary>For the self-test: the row the pointer is over (-1 none).</summary>
        internal int HoverForTest => Hover;

        /// <summary>Hover highlights only (and shows the hovered row's cost); never a tap.</summary>
        internal void SetHover(int gameIndex)
        {
            if (!_open || State.DialogPresent || gameIndex == Hover) return;
            Hover = gameIndex;
            _hasKey = false;
        }

        internal void ClearHover(int gameIndex)
        {
            if (Hover != gameIndex) return;
            Hover = -1;
            _hasKey = false;
        }

        /// <summary>A scroll or a resize: rebuild on the next render.</summary>
        protected void Invalidate() => _hasKey = false;

        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open && !Driver.Busy && _owned == 0) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost?.Invoke(System.Diagnostics.Stopwatch.GetTimestamp() - t0);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            bool menuOpen = _open && s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu
                && (s.Menus.MainMask & (1u << Bit)) != 0 && State.Open;
            bool effectiveBlocked = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            Tick(menuOpen && !effectiveBlocked);
            bool acted = !effectiveBlocked && !SuppressPlayerActed && !Driver.Leaving
                && (Driver.Busy || _owned != 0) && EquipmentPage.PlayerActedThisFrame();
            if (!menuOpen || effectiveBlocked) ClearOwned(host, MaskAll);
            else if (acted) ClearOwned(host, MaskNav);
            int scan = Driver.NextScan(Situation, menuOpen, effectiveBlocked, acted, now, out bool quiet);
            if (scan == 0) return;
            _lastHost = host;
            _owned |= MaskOf(scan);
            host.TapUpdates(scan, 2, quiet);
            ScanSentForTest?.Invoke(scan, State.Ctrl);
        }

        /// <summary>Self-tests (lane B373): each tap the driver sends, with the game's control state it read.</summary>
        internal Action<int, uint>? ScanSentForTest;
        internal Action<int>? ClearTapForTest;
        internal void RecordOwnedScanForTest(int scan) => _owned |= MaskOf(scan);
        protected void ClearPendingNavTaps() => ClearOwned(_lastHost, MaskNav);

        /// <summary>Per-frame work while the section is up and unblocked (Aeons: the model turns and loads).</summary>
        protected virtual void Tick(bool live) { }

        private static byte MaskOf(int scan) => scan switch
        {
            ExtraMenusDriver.ScanUp => MaskUp,
            ExtraMenusDriver.ScanDown => MaskDown,
            ExtraMenusDriver.ScanConfirm => MaskConfirm,
            ExtraMenusDriver.ScanCancel => MaskCancel,
            ExtraMenusDriver.ScanL1 or ExtraMenusDriver.ScanR1 => MaskShoulder,
            ExtraMenusDriver.ScanLeft or ExtraMenusDriver.ScanRight => MaskSide,
            _ => 0,
        };

        private void ClearOwned(GameHost? host, byte mask)
        {
            byte clear = (byte)(_owned & mask);
            if (clear == 0) return;
            _owned = (byte)(_owned & ~clear);
            void Drop(int scan) { host?.ClearTap(scan); ClearTapForTest?.Invoke(scan); }
            if (host == null && ClearTapForTest == null) return;
            if ((clear & MaskUp) != 0) Drop(ExtraMenusDriver.ScanUp);
            if ((clear & MaskDown) != 0) Drop(ExtraMenusDriver.ScanDown);
            if ((clear & MaskConfirm) != 0) Drop(ExtraMenusDriver.ScanConfirm);
            if ((clear & MaskCancel) != 0) Drop(ExtraMenusDriver.ScanCancel);
            if ((clear & MaskShoulder) != 0) { Drop(ExtraMenusDriver.ScanL1); Drop(ExtraMenusDriver.ScanR1); }
            if ((clear & MaskSide) != 0) { Drop(ExtraMenusDriver.ScanLeft); Drop(ExtraMenusDriver.ScanRight); }
        }

        public virtual void Dispose() => Show(false);

        /// <summary>The live text for the models: the game's names in its language.</summary>
        private sealed class TextAdapter : IExtraMenusText
        {
            private UiText? _text;
            private Snapshot? _snapshot;

            internal void Bind(UiText text, Snapshot s) { _text = text; _snapshot = s; }

            public string Kernel(int id) => _text != null ? _text.Kernel(id) : $"0x{id:x4}";
            public string GearName(long record) => _text != null && record >= 0 ? _text.GearName(record) : "";
            public string Member(int index) => _text != null && _snapshot != null ? _text.Member(_snapshot, index) : $"#{index}";
            public string Raw(byte[] bytes) => _text != null ? _text.Raw(bytes) : "";
        }
    }

    /// <summary>
    /// A card with a heading and a scrolling list of rows in the equipment page's look (mark, name, detail, badge): a
    /// click or tap acts through the page, hover only highlights, the wheel and the bar scroll the view (never the
    /// game's cursor), and the shown window follows the game's cursor until the player scrolls.
    /// </summary>
    internal sealed class ExtraRowList
    {
        internal const float LinePixels = 37f;
        internal const int MaxLines = 16;

        internal readonly VisualElement Root;
        private readonly Label _heading, _counter, _above, _below, _empty;
        private readonly VisualElement _content, _host;
        private readonly MenuScrollBar _bar;
        private readonly Slot[] _slots = new Slot[MaxLines];
        private readonly Action<int> _click;
        private readonly Action<int> _hover;
        private readonly Action<int> _leave;
        private readonly Action _scrolled;
        private ListWindow _window;
        private int _scroll = -1, _lastCursor = -2, _fit = 10;

        /// <summary>The view's own first line (-1 follows the game's cursor).</summary>
        internal int Scroll => _scroll;
        internal int VisibleCount { get; private set; }
        internal VisualElement RowElement(int i) => _slots[i].Root;
        internal int RowGameIndex(int i) => _slots[i].GameIndex;
        internal ListWindow Window => _window;

        internal ExtraRowList(VisualElement parent, string name, Action<int> click, Action<int> hover, Action<int> leave,
            Action scrolled)
        {
            _click = click; _hover = hover; _leave = leave; _scrolled = scrolled;
            Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Root.AddToClassList("equip-card");
            Root.AddToClassList("equip-list-card");
            parent.Add(Root);
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("equip-list-head");
            Root.Add(head);
            _heading = Ui.Label(head, "equip-list-title", "");
            _counter = Ui.Label(head, "equip-list-counter", "");
            _above = Ui.Label(Root, "equip-more", "");
            Ui.Show(_above, false);
            _content = new VisualElement { pickingMode = PickingMode.Ignore };
            _content.AddToClassList("equip-list-content");
            Root.Add(_content);
            _host = new VisualElement { pickingMode = PickingMode.Position };
            _host.AddToClassList("equip-list-host");
            _host.RegisterCallback<WheelEvent>(OnWheel);
            _content.Add(_host);
            for (int i = 0; i < MaxLines; i++) _slots[i] = new Slot(_host, name + "-row-" + i, this);
            _empty = Ui.Label(_host, "equip-empty", "");
            Ui.Show(_empty, false);
            _bar = new MenuScrollBar(_content, name + "-scroll", "equip-scroll-track", "equip-scroll-thumb", Seek);
            _content.RegisterCallback<GeometryChangedEvent>(_ => Fit());
            _below = Ui.Label(Root, "equip-more", "");
            Ui.Show(_below, false);
        }

        /// <summary>Back to following the game's cursor (a new list, the page shut).</summary>
        internal void Reset() { _scroll = -1; _lastCursor = -2; }

        /// <summary>Draws <paramref name="rows"/> (the game's order), the window around the game's cursor.</summary>
        internal void Apply(string heading, IReadOnlyList<ExtraRow> rows, string empty)
        {
            Ui.Text(_heading, heading);
            int cursor = -1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Cursor) { cursor = i; break; }
            if (cursor != _lastCursor) { _lastCursor = cursor; _scroll = -1; }
            int prefer = _scroll >= 0 ? _scroll : _window.FirstLine;
            _window = ListWindow.Compute(rows.Count, 1, _fit, prefer, cursor, pinCursor: _scroll < 0);
            Ui.Text(_counter, rows.Count > 0 ? _window.ItemRangeText() : "");
            Ui.Show(_above, _window.AboveLines > 0);
            if (_window.AboveLines > 0) Ui.Text(_above, $"▲  {_window.AboveLines} more above");
            Ui.Show(_below, _window.BelowLines > 0);
            if (_window.BelowLines > 0) Ui.Text(_below, $"▼  {_window.BelowLines} more below");
            Ui.Show(_empty, rows.Count == 0);
            if (rows.Count == 0) Ui.Text(_empty, empty);
            int shown = 0;
            for (int i = 0; i < MaxLines; i++)
            {
                int item = _window.FirstItem + i;
                if (i < _window.ItemCount && item < rows.Count) { _slots[i].Apply(rows[item]); shown++; }
                else _slots[i].Hide();
            }
            VisibleCount = shown;
            _bar.Apply(_window);
        }

        private void OnWheel(WheelEvent e)
        {
            e.StopPropagation();
            if (Math.Abs(e.delta.y) < 0.01f) return;
            Step(e.delta.y > 0f ? 1 : -1);
        }

        /// <summary>Scrolls the view by <paramref name="lines"/> (the checks call it as the wheel does).</summary>
        internal void Step(int lines)
        {
            if (!_window.CanScroll) return;
            int from = _scroll >= 0 ? _scroll : _window.FirstLine;
            Seek(ListWindow.Step(from, lines, _window.TotalLines, _window.VisibleLines));
        }

        private void Seek(int line)
        {
            if (!_window.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _window.TotalLines, _window.VisibleLines);
            if (clamped == _scroll) return;
            _scroll = clamped;
            _scrolled();
        }

        private void Fit()
        {
            float h = _content.contentRect.height;
            if (!(h > 1f)) return;
            int fit = ListWindow.FitLines(h, LinePixels, 3, MaxLines);
            if (fit == _fit) return;
            _fit = fit;
            _scrolled();
        }

        private sealed class Slot
        {
            internal readonly VisualElement Root;
            internal int GameIndex = -1;
            private int _touch = -1;
            private bool _enabled;
            private readonly Label _mark, _gearMark, _name, _detail, _price, _equipped, _badge;

            internal Slot(VisualElement parent, string name, ExtraRowList list)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Position };
                Root.AddToClassList("equip-row");
                parent.Add(Root);
                _mark = Ui.Label(Root, "equip-row-mark", "");
                _gearMark = Ui.Label(Root, "ui-gear-mark", "");
                Ui.Show(_gearMark, false);
                _name = Ui.Label(Root, "equip-row-name", "");
                _detail = Ui.Label(Root, "equip-row-dots", "");
                _detail.AddToClassList("xm-row-detail");
                _price = Ui.Label(Root, "xm-row-price", "");
                Ui.Show(_price, false);
                _equipped = Ui.Label(Root, "equip-row-badge", "Equipped");
                _equipped.AddToClassList("equip-badge-equipped");
                _equipped.AddToClassList("xm-row-equipped");
                Ui.Show(_equipped, false);
                _badge = Ui.Label(Root, "equip-row-badge", "");
                Ui.Show(Root, false);
                Root.RegisterCallback<PointerEnterEvent>(_ => { if (GameIndex >= 0) list._hover(GameIndex); });
                Root.RegisterCallback<PointerLeaveEvent>(e =>
                {
                    if (GameIndex >= 0) list._leave(GameIndex);
                    if (_touch == e.pointerId) _touch = -1;
                });
                Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.pointerType != UnityEngine.UIElements.PointerType.mouse || e.button != 0) return;
                    if (e.clickCount <= 1 && GameIndex >= 0 && _enabled) list._click(GameIndex);
                    e.StopPropagation();
                });
                Root.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.pointerType == UnityEngine.UIElements.PointerType.touch && _touch < 0) _touch = e.pointerId;
                });
                Root.RegisterCallback<PointerCancelEvent>(_ => _touch = -1);
                Root.RegisterCallback<PointerUpEvent>(e =>
                {
                    if (_touch < 0 || e.pointerId != _touch) return;
                    _touch = -1;
                    if (GameIndex >= 0 && _enabled) list._click(GameIndex);
                    e.StopPropagation();
                });
            }

            internal void Apply(in ExtraRow r)
            {
                GameIndex = r.GameIndex;
                _enabled = r.Enabled;
                Ui.Show(Root, true);
                Ui.Text(_mark, r.Cursor ? "▸" : "");
                bool hasGearMark = r.Mark != EquipmentMark.None;
                Ui.Show(_gearMark, hasGearMark);
                if (hasGearMark)
                {
                    Ui.Text(_gearMark, EquipmentMarkText.Glyph(r.Mark));
                    _gearMark.EnableInClassList("ui-gear-mark-sale", r.Mark == EquipmentMark.ForSale);
                    _gearMark.EnableInClassList("ui-gear-mark-fav", r.Mark == EquipmentMark.Favourite);
                }
                Ui.Text(_name, r.Name);
                string detail = r.Detail ?? "";
                Ui.Text(_detail, detail);
                Ui.Show(_detail, detail.Length > 0);
                string price = r.Price ?? "";
                Ui.Text(_price, price);
                Ui.Show(_price, price.Length > 0);
                Ui.Show(_equipped, r.Equipped);
                string badge = r.Badge ?? "";
                Ui.Text(_badge, badge);
                Ui.Show(_badge, badge.Length > 0);
                Root.EnableInClassList("equip-row-selected", r.Cursor);
                Root.EnableInClassList("equip-row-hovered", r.Hovered && !r.Cursor);
                Root.EnableInClassList("equip-row-worn", r.Equipped);
                Root.EnableInClassList("xm-row-disabled", r.Greyed);
                Root.EnableInClassList("xm-row-short", r.Short);
            }

            internal void Hide()
            {
                GameIndex = -1;
                _touch = -1;
                Ui.Show(Root, false);
            }
        }
    }
}
