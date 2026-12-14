#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// One page of the Triangle (field) menu (lane B150): the section the game's <c>Menus.MainMask</c> bit opens.
    /// <see cref="FieldMenuView"/> owns the main menu, Formation and the Sphere Grid, and shows the page whose bit is
    /// set. A page lane replaces a page's class without touching the others.
    /// </summary>
    internal interface IFieldMenuPage
    {
        /// <summary>The <c>Menus.MainMask</c> bit that opens it (3 Items, 2 Abilities, 4 Equipment, ...).</summary>
        int Bit { get; }
        /// <summary>Its title, as the main menu names it.</summary>
        string Title { get; }
        /// <summary>Whether it is drawn now.</summary>
        bool Open { get; }
        /// <summary>Shows or hides it (the game's section is open or not).</summary>
        void Show(bool show);
        /// <summary>Draws it from the snapshot (called once per game update while open).</summary>
        void Render(Snapshot s, UiText text);
        /// <summary>Draws it from the snapshot and native game handle (called once per game update while open).</summary>
        void Render(Snapshot s, FfxGame? game, UiText text);
        /// <summary>Updates look classes on live F7 toggle.</summary>
        void SyncLook();
        /// <summary>Pumps planned mouse/touch inputs while open (lane B29).</summary>
        void Pump(GameHost host, Snapshot s, bool blocked, double now);
        /// <summary>
        /// The rows' input: the list that walks the game's cursor (lane B29: it drives only while this page's section is
        /// the one open), null for a page without rows.
        /// </summary>
        MenuList? Rows { get; }
        /// <summary>
        /// Where the page embeds lane B150's member strip (<c>PartyPicker.MemberStrip</c>: the shown member large, the
        /// others small, a click switches member through the game's L1/R1), or null for none. Read while the page is
        /// open; the strip is put first in it.
        /// </summary>
        VisualElement? StripHost { get; }
        /// <summary>
        /// Lane B350: true when this page draws its own Back button inside its panel; false to show
        /// <see cref="FieldMenuView"/>'s lower-right Back button while this page is open.
        /// </summary>
        bool HasOwnBackButton { get; }
    }

    /// <summary>The text a page needs, so a page's rows can be built in a test without the game (lane B150).</summary>
    internal interface IFieldMenuText
    {
        string Kernel(int id);
        string Raw(byte[] bytes);
        string TkLoc(int id, string fallback);
        string Member(Snapshot s, int index);
        string Gear(GearSpoil gear);
    }

    /// <summary>A page's rows as built from one snapshot: what the page's list shows.</summary>
    internal sealed class FieldMenuRows
    {
        internal string Title = "", Text = "";
        internal readonly List<string> Values = new();
        internal readonly List<bool> Enabled = new();
        internal readonly List<int> Icons = new();
        /// <summary>The row the game's cursor is on (-1 none) and the game's index of the first row shown.</summary>
        internal int Active = -1, First;

        internal void Clear(string title)
        {
            Title = title; Text = "";
            Values.Clear(); Enabled.Clear(); Icons.Clear();
            Active = -1; First = 0;
        }
    }

    /// <summary>
    /// The plain page every section had before lane B150: a centred panel with a title, a line of text and a list of
    /// rows. A page builds its rows in <see cref="Build"/> (pure: the snapshot and the text in, rows out).
    /// </summary>
    internal abstract class FieldMenuPage : IFieldMenuPage
    {
        private const float RowLinePixels = 48f;
        private readonly VisualElement _safe, _panel, _rowsRow;
        private readonly Label _title, _scrollLabel, _text;
        private readonly MenuList _rows;
        private readonly MenuScrollBar _scrollBar;
        private readonly FieldMenuRows _built = new();
        private readonly FieldMenuText _adapter = new();
        private readonly List<string> _sliceValues = new();
        private readonly List<bool> _sliceEnabled = new();
        private readonly List<int> _sliceIcons = new();
        private bool _open;
        private bool _fitPinned;
        private int _fitLines = int.MaxValue;
        private int _lastCopyLines = -1;
        private int _scrollOverride = -1;
        private int _lastActive = -1;
        private ListWindow _window;

        public abstract int Bit { get; }
        public abstract string Title { get; }
        public bool Open => _open;
        public MenuList? Rows => _rows;
        /// <summary>For the checks: the rows last built.</summary>
        internal FieldMenuRows Built => _built;
        internal VisualElement Panel => _panel;
        internal ListWindow WindowForTest => _window;
        internal void SetFitLinesForTest(int lines) { _fitPinned = true; _fitLines = System.Math.Max(1, lines); }
        internal void ScrollForTest(int deltaLines) => StepScroll(deltaLines);
        internal void SeekForTest(int line) => SeekLine(line);
        /// <summary>No member strip by default; a member page that wants one returns its panel (see <see cref="StatusPage"/>).</summary>
        public virtual VisualElement? StripHost => null;
        /// <summary>Plain FieldMenuPage screens rely on <see cref="FieldMenuView"/>'s lower-right Back button.</summary>
        public virtual bool HasOwnBackButton => false;

        /// <param name="ui">The UI that pumps the rows' walks; null in the EditMode checks (rows drawn, never pumped).</param>
        protected FieldMenuPage(VisualElement safe, Ui? ui)
        {
            _safe = safe;
            _panel = Ui.Panel(safe, "field-detail", 720);
            Ui.Center(_panel);
            _panel.style.maxHeight = Length.Percent(84);
            var head = new VisualElement { name = "field-detail-head" };
            head.AddToClassList("ui-page-head");
            _panel.Add(head);
            _title = Ui.Label(head, "ui-title");
            _scrollLabel = Ui.Label(head, "ui-scroll-label");
            _text = Ui.Label(_panel);
            _rowsRow = new VisualElement { name = "field-detail-body" };
            _rowsRow.AddToClassList("ui-list-row");
            _panel.Add(_rowsRow);
            _rows = ui != null ? ui.Menu(_rowsRow, "field-detail-rows") : new MenuList(_rowsRow, "field-detail-rows", false);
            _rows.Root.style.flexGrow = 1;
            _rows.Root.style.minWidth = 0;
            _scrollBar = new MenuScrollBar(_rowsRow, "field-detail-scroll", "ui-scroll-track", "ui-scroll-thumb", SeekLine);
            _panel.RegisterCallback<WheelEvent>(OnWheel);
            safe.RegisterCallback<GeometryChangedEvent>(_ => FitList());
            Ui.Show(_panel, false);
            // lane B29: a row drives the game only while the game's own section is up, not whenever drawn
            _rows.GameMenuOpen = () => _open;
        }

        public void Show(bool show)
        {
            _open = show;
            if (!show) { _scrollOverride = -1; _lastActive = -1; _window = default; }
            Ui.Show(_panel, show);
        }

        /// <summary>Lane B196: virtual so a page that reads its own native record (<see cref="ExtraMenuPage"/>) fetches it first.</summary>
        public virtual void Render(Snapshot s, FfxGame? game, UiText text) => Render(s, text);
        public virtual void SyncLook() { }
        public virtual void Pump(GameHost host, Snapshot s, bool blocked, double now) { }

        public void Render(Snapshot s, UiText text)
        {
            _adapter.Text = text;
            _built.Clear(Title);
            Build(s, _adapter, _built);
            PresentBuilt();
        }

        internal void PresentBuilt()
        {
            Ui.Text(_title, _built.Title); Ui.Text(_text, _built.Text);
            int copyLines = CopyLines(_built.Text);
            if (!_fitPinned && copyLines != _lastCopyLines)
            {
                _lastCopyLines = copyLines;
                FitList();
            }
            var v = _built.Values;
            if (_built.Active != _lastActive)
            {
                _lastActive = _built.Active;
                _scrollOverride = -1;
            }
            int visLines = _fitLines == int.MaxValue ? System.Math.Max(1, v.Count) : _fitLines;
            int prefFirst = _scrollOverride >= 0 ? _scrollOverride : _window.FirstLine;
            _window = ListWindow.Compute(v.Count, 1, visLines, prefFirst, _built.Active, pinCursor: _scrollOverride < 0);
            Ui.Text(_scrollLabel, _window.ItemRangeText());
            _scrollBar.Apply(_window);

            if (!_window.CanScroll)
            {
                _rows.Base = _built.First;
                _rows.AbsoluteCursor = -1;
                _rows.Present(v, _built.Active, Bit * 512 + _built.First, _built.Enabled.Count == v.Count ? _built.Enabled : null,
                    null, null, null, _built.Icons.Count == v.Count ? _built.Icons : null);
                return;
            }

            _sliceValues.Clear(); _sliceEnabled.Clear(); _sliceIcons.Clear();
            bool hasEnabled = _built.Enabled.Count == v.Count;
            bool hasIcons = _built.Icons.Count == v.Count;
            int start = _window.FirstItem;
            int end = System.Math.Min(v.Count, start + _window.ItemCount);
            for (int i = start; i < end; i++)
            {
                _sliceValues.Add(v[i]);
                if (hasEnabled) _sliceEnabled.Add(_built.Enabled[i]);
                if (hasIcons) _sliceIcons.Add(_built.Icons[i]);
            }
            _rows.Base = _built.First + start;
            _rows.AbsoluteCursor = _built.Active >= 0 ? _built.First + _built.Active : -1;
            int localCursor = (_built.Active >= start && _built.Active < end) ? (_built.Active - start) : -1;
            _rows.Present(_sliceValues, localCursor, Bit * 512 + _built.First,
                hasEnabled ? _sliceEnabled : null, null, null, null, hasIcons ? _sliceIcons : null);
        }

        internal static int CopyLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            // Multi-line copy (e.g. help line + tutorial hint) can wrap the help line on narrow viewports: reserve 3 lines.
            return text.IndexOf('\n') >= 0 ? 3 : 1;
        }

        internal static int ComputeFitLines(float safeHeight, int copyLines)
        {
            // Panel starts at top: 12% and is capped at max-height: 84%; reserve chrome, title and copy lines.
            float avail = safeHeight * 0.84f - 70f - copyLines * 32f;
            return ListWindow.FitLines(avail, RowLinePixels, 3, 64);
        }

        private void FitList()
        {
            if (_fitPinned) return;
            float safeH = _safe.contentRect.height;
            if (!(safeH > 1f)) return;
            int fit = ComputeFitLines(safeH, _lastCopyLines >= 0 ? _lastCopyLines : CopyLines(_built.Text));
            if (fit == _fitLines) return;
            _fitLines = fit;
            if (_open && _built.Values.Count > 0) PresentBuilt();
        }

        private void StepScroll(int deltaLines)
        {
            if (!_open || !_window.CanScroll) return;
            int cur = _scrollOverride >= 0 ? _scrollOverride : _window.FirstLine;
            SeekLine(ListWindow.Step(cur, deltaLines, _window.TotalLines, _window.VisibleLines));
        }

        private void SeekLine(int line)
        {
            if (!_open || !_window.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _window.TotalLines, _window.VisibleLines);
            if (clamped == _scrollOverride) return;
            _scrollOverride = clamped;
            if (_built.Values.Count > 0) PresentBuilt();
        }

        private void OnWheel(WheelEvent e)
        {
            if (!_open || !_window.CanScroll) return;
            e.StopPropagation();
            if (System.Math.Abs(e.delta.y) < 0.01f) return;
            StepScroll(e.delta.y > 0f ? 1 : -1);
        }

        /// <summary>Fills <paramref name="rows"/> (cleared, titled <see cref="Title"/>) from the snapshot.</summary>
        internal abstract void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows);

        private sealed class FieldMenuText : IFieldMenuText
        {
            internal UiText Text = null!;
            public string Kernel(int id) => Text.Kernel(id);
            public string Raw(byte[] bytes) => Text.Raw(bytes);
            public string TkLoc(int id, string fallback) => Text.TkLoc(id, fallback);
            public string Member(Snapshot s, int index) => Text.Member(s, index);
            public string Gear(GearSpoil gear) => Text.Gear(gear);
        }
    }

    /// <summary>
    /// A page about one party member, the one the game shows (<c>Menus.CurrentPlayer</c>): titled
    /// "Section / Name"; no rows while the game names no member.
    /// </summary>
    internal abstract class MemberPage : FieldMenuPage
    {
        protected MemberPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal sealed override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            byte id = s.Menus.CurrentPlayer;
            if (id >= s.Save.Members.Count) return;
            rows.Title = $"{Title} / {text.Member(s, id)}";
            BuildMember(s, s.Save.Members[id], text, rows);
        }

        internal abstract void BuildMember(Snapshot s, PartyMember m, IFieldMenuText text, FieldMenuRows rows);
    }
}
