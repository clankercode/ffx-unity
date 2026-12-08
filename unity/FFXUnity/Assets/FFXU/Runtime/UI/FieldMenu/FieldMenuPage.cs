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
        private readonly VisualElement _panel;
        private readonly Label _title, _text;
        private readonly MenuList _rows;
        private readonly FieldMenuRows _built = new();
        private readonly FieldMenuText _adapter = new();
        private bool _open;

        public abstract int Bit { get; }
        public abstract string Title { get; }
        public bool Open => _open;
        public MenuList? Rows => _rows;
        /// <summary>For the checks: the rows last built.</summary>
        internal FieldMenuRows Built => _built;
        internal VisualElement Panel => _panel;
        /// <summary>No member strip by default; a member page that wants one returns its panel (see <see cref="StatusPage"/>).</summary>
        public virtual VisualElement? StripHost => null;

        /// <param name="ui">The UI that pumps the rows' walks; null in the EditMode checks (rows drawn, never pumped).</param>
        protected FieldMenuPage(VisualElement safe, Ui? ui)
        {
            _panel = Ui.Panel(safe, "field-detail", 720);
            Ui.Center(_panel); _title = Ui.Label(_panel, "ui-title");
            _text = Ui.Label(_panel);
            _rows = ui != null ? ui.Menu(_panel, "field-detail-rows") : new MenuList(_panel, "field-detail-rows", false);
            Ui.Show(_panel, false);
            // lane B29: a row drives the game only while the game's own section is up, not whenever drawn
            _rows.GameMenuOpen = () => _open;
        }

        public void Show(bool show)
        {
            _open = show;
            Ui.Show(_panel, show);
        }

        public void Render(Snapshot s, FfxGame? game, UiText text) => Render(s, text);
        public virtual void SyncLook() { }
        public virtual void Pump(GameHost host, Snapshot s, bool blocked, double now) { }

        public void Render(Snapshot s, UiText text)
        {
            _adapter.Text = text;
            _built.Clear(Title);
            Build(s, _adapter, _built);
            Ui.Text(_title, _built.Title); Ui.Text(_text, _built.Text);
            var v = _built.Values;
            _rows.Present(v, _built.Active, Bit * 512 + _built.First, _built.Enabled.Count == v.Count ? _built.Enabled : null,
                null, null, null, _built.Icons.Count == v.Count ? _built.Icons : null);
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
