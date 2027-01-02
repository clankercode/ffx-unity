using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Arena;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Formation;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The Triangle (field) menu: the main menu (options, party, gil and time), Formation (lane B117), the Sphere Grid
    /// and one <see cref="IFieldMenuPage"/> per section under <c>UI/FieldMenu/</c> (lane B150), shown by the game's
    /// <c>Menus.MainMask</c> bit.
    /// </summary>
    internal sealed class FieldMenuView
    {
        /// <summary>The sphere grid's <c>MainMask</c> bit (drawn by <see cref="SphereGridView"/>).</summary>
        internal const int SphereGridBit = 19;
        /// <summary>Lane B196: the story tutorial controller's bit (slot 0x16, <c>TkMenuCtrlTuto</c>).</summary>
        internal const int TutorialBit = 0x16;
        /// <summary>Shop (0x1000/0x2000) and Name Entry (0x4000) mask bits where the Triangle Back button must stay hidden/inactive.</summary>
        private const uint NonFieldMenuMask = 0x3000u | CutsceneSkip.NameEntryMask;
        private const double BackHoldSeconds = 0.35;
        private readonly VisualElement _party, _menu;
        private readonly Button _backBtn;
        private readonly PartyTable _partyTable;
        private readonly List<CachedName> _optionNames = new();
        private readonly MenuList _choices;
        private readonly List<string> _names = new();
        private readonly List<bool> _enabled = new();
        private readonly SphereGridView _grid;
        private readonly FormationView _formation;
        private readonly EquipmentPage _equipment;
        private readonly AbilitiesPage _abilities;
        private readonly AeonsPage _aeons;
        private readonly CustomizePage _customize;
        private readonly ArenaPage _arena;
        private readonly PartyPickerView _picker;
        /// <summary>The pages, in the order their bits are tested (the first open one wins).</summary>
        private readonly IFieldMenuPage[] _pages;
        private bool _main;
        private bool _backShown;
        private bool _backRequested;
        private double _backHoldUntil;
        private bool _classic;
        /// <summary>Lane B277: optional main-thread cost hook (stopwatch ticks and managed bytes per party-table Render).</summary>
        internal static Action<long, long> PartyTableRenderCost;
        internal VisualElement PartyPanel => _party;
        internal Button BackButton => _backBtn;
        internal bool BackShown => _backShown;
        /// <summary>EditMode test seam: intercepts Back button Cancel taps (scan, updates) when no GameHost is running.</summary>
        internal Action<int, int> BackTapForTest;
        internal bool ClickBackForTest(double now = -1.0) =>
            RequestBack(now < 0.0 ? UnityEngine.Time.realtimeSinceStartupAsDouble : now);
        internal bool MainOpen => _main;
        internal MenuList Choices => _choices;
        internal FormationView Formation => _formation;
        internal bool FormationOpen => _formation.Open;
        internal EquipmentPage Equipment => _equipment;
        /// <summary>Lane B211: the styled Aeons and Customize pages.</summary>
        internal AeonsPage Aeons => _aeons;
        internal CustomizePage Customize => _customize;
        /// <summary>Lane B289: the Monster Arena &amp; sa_menu page (MainMask bit 11, slot 0xb).</summary>
        internal ArenaPage Arena => _arena;
        /// <summary>Lane B150: the party picker (member select and "use on whom" cards, and the pages' member strip).</summary>
        internal PartyPickerView Picker => _picker;
        internal bool PickerOpen => _picker.CardsOpen;
        internal SphereGridView Grid => _grid;
        internal bool SphereGridOpen => _grid.Open;

        /// <summary>
        /// Keeps <see cref="GameInput.HorizontalListNav"/> and <see cref="GameInput.SuppressGameMouse"/> synchronized
        /// with the game's latest update right before <see cref="GameInput.Poll"/> runs (zero 1-frame lag on open/close).
        /// </summary>
        internal void SyncHorizontalNav(Snapshot s, FfxGame game, bool blocked)
        {
            if (blocked || s == null || game == null || !s.Save.Valid || s.World.Battle || s.World.MapLoading
                || s.World.MapChange || s.World.SceneLoading || SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                || s.Menus.EscMenu || _formation.Open)
            {
                _picker.ResetGridNav();
                OverdrivePage.ResetLayoutNav();
                _aeons.ResetNav();
                GameInput.HorizontalListNav = false;
                GameInput.SuppressDirectionalInput = false;
                GameInput.SuppressGameMouse = false;
                return;
            }
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            _picker.SyncNav(s, game, blocked, now, out bool pickerHorizontal, out bool pickerSuppress);
            bool overdriveSuppress = false;
            if (!pickerSuppress && !pickerHorizontal)
                overdriveSuppress = OverdrivePage.SyncLayoutNav(s, game, blocked, now);
            else
                OverdrivePage.ResetLayoutNav();
            bool aeonsSuppress = false;
            if (!pickerSuppress && !pickerHorizontal && !overdriveSuppress)
                _aeons.SyncNav(s, game, blocked, now, out aeonsSuppress);
            else
                _aeons.ResetNav();
            GameInput.HorizontalListNav = pickerHorizontal;
            GameInput.SuppressDirectionalInput = pickerSuppress || overdriveSuppress || aeonsSuppress;
            GameInput.SuppressGameMouse = s.SphereGrid.Open && (s.Menus.MainMask & (1u << SphereGridBit)) != 0;
            _grid.ReadPrePollShortcuts(s, blocked);
            _equipment.ReadMarkInput(s, blocked);
            _abilities.ReadActionInput(s, blocked); // lane B431
        }
        internal bool AnyPageOpen
        {
            get
            {
                for (int i = 0; i < _pages.Length; i++) if (_pages[i].Open) return true;
                return false;
            }
        }
        internal ItemsPage ItemsPage => (ItemsPage)_pages[0];
        internal StatusPage StatusPage => (StatusPage)_pages[3];
        internal OverdrivePage OverdrivePage => (OverdrivePage)_pages[6];
        internal IReadOnlyList<IFieldMenuPage> Pages => _pages;

        /// <summary>Lane B211: the native extra-menus record (Aeons, Customize, the story tutorial) as the open page read
        /// it last, or null when none of those pages is open. Read-only to callers (the self-tests, Lua API 8).</summary>
        internal ExtraMenusState OpenExtraMenus
        {
            get
            {
                for (int i = 0; i < _pages.Length; i++)
                {
                    var p = _pages[i];
                    if (!p.Open) continue;
                    if (p is ExtraStyledPage x) return x.State;
                    if (p is ExtraMenuPage e) return e.State;
                }
                return null;
            }
        }

        internal FieldMenuView(VisualElement root, Ui ui)
        {
            var safe = Ui.Safe(root); // lane B11
            _party = Ui.Panel(safe, "field-party", 545);
            _party.style.right = Length.Percent(5); _party.style.top = Length.Percent(8);
            Ui.Label(_party, "ui-title", "Party");
            _partyTable = new PartyTable(_party);
            _menu = Ui.Panel(safe, "field-menu", 280);
            _menu.style.left = Length.Percent(6); _menu.style.bottom = Length.Percent(6);
            Ui.Label(_menu, "ui-title", "Menu");
            _choices = ui != null ? ui.Menu(_menu, "field-choices") : new MenuList(_menu, "field-choices", false);
            _equipment = new EquipmentPage(safe, ui);
            _aeons = new AeonsPage(safe, ui);
            _customize = new CustomizePage(safe, ui);
            _arena = new ArenaPage(safe, ui);
            _pages = new IFieldMenuPage[]
            {
                new ItemsPage(safe, ui), _abilities = new AbilitiesPage(safe, ui), _equipment, new StatusPage(safe, ui),
                new ConfigPage(safe, ui), _arena, new OverdrivePage(safe, ui),
                // lane B196: the Aeons and Customize sections (styled by lane B211) and the story tutorial's own frame
                // (slot 0x16, under them)
                _aeons, _customize, new TutorialPage(safe, ui),
            };
            // Lane B350: small noninvasive lower-right Back button on the Triangle main menu and plain FieldMenuPage
            // screens (placed after _pages so it stays clickable above centered plain panels on narrow viewports).
            _backBtn = new Button(OnBackClick) { name = "field-back-btn", text = "‹ Back", focusable = false };
            _backBtn.AddToClassList("field-back-btn");
            _backBtn.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            safe.Add(_backBtn);
            _grid = new SphereGridView(root);
            _formation = new FormationView(root);
            _picker = new PartyPickerView(root);
            Ui.Show(_menu, false); Ui.Show(_party, false); Ui.Show(_backBtn, false);
            _classic = Looks.LiveLook.Classic;
            _party.EnableInClassList("field-party-classic", _classic);
            _backBtn.EnableInClassList("field-back-classic", _classic);
            // lane B29: a row drives the game only while the game's own menu is up (its mask), not whenever drawn
            _choices.GameMenuOpen = () => _main;
            _choices.GameMenu = FFXU.Interop.GameMenuKind.MainMenu;
            _claimOwner = this;
        }

        private static FieldMenuView _claimOwner;

        /// <summary>
        /// A left press inside any open field-menu overlay that replaces a game menu (items, gear, abilities, arena,
        /// formation, party picker), including the full-screen layer around the panel.
        /// </summary>
        internal static bool ClaimsMenuPress(Vector2 screenPos)
        {
            var me = _claimOwner;
            if (me == null) return false;
            return me.ItemsPage.ClaimsPress(screenPos)
                || me._equipment.ClaimsPress(screenPos)
                || me._abilities.ClaimsPress(screenPos)
                || me._arena.ClaimsPress(screenPos)
                || me._formation.ClaimsPress(screenPos)
                || me._picker.ClaimsPress(screenPos);
        }

        internal void SyncLook()
        {
            _classic = Looks.LiveLook.Classic;
            _party.EnableInClassList("field-party-classic", _classic);
            _backBtn.EnableInClassList("field-back-classic", _classic);
            _grid.SyncLook();
            _formation.SyncLook();
            _picker.SyncLook();
            foreach (var p in _pages) p.SyncLook();
        }

        private void OnBackClick() => RequestBack(UnityEngine.Time.realtimeSinceStartupAsDouble);

        private bool RequestBack(double now)
        {
            if (!_backShown || now < _backHoldUntil) return false;
            if (BackTapForTest != null)
            {
                _backHoldUntil = now + BackHoldSeconds;
                BackTapForTest(PcMenuRouting.CancelScan, 2);
                return true;
            }
            _backRequested = true;
            return true;
        }

        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            _grid.Pump(host, s, blocked, now);
            _formation.Pump(host, s, blocked, now);
            _picker.Pump(host, s, blocked, now);
            // lane B29: a page never drives the game while the picker's cards own the input (B150 merge note)
            bool cards = blocked || _picker.CardsOpen;
            foreach (var p in _pages) p.Pump(host, s, cards, now);
            if (_backRequested)
            {
                _backRequested = false;
                if (_backShown && !blocked && !cards && host != null && !host.Captured && !RoomMap.MapView.Active
                    && !StateOverlay.FullOpen && s != null && s.Save.Valid && !s.World.Battle && !s.World.MapLoading
                    && !s.World.MapChange && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                    && !s.Menus.EscMenu && s.Menus.MainMask != 0 && (s.Menus.MainMask & NonFieldMenuMask) == 0
                    && now >= _backHoldUntil && host.TapUpdatesIfIdle(PcMenuRouting.CancelScan, 2))
                {
                    _backHoldUntil = now + BackHoldSeconds;
                }
            }
        }

        /// <summary>Destroys the picker's and sphere grid's native/GPU resources (the UI going away).</summary>
        internal void Dispose()
        {
            _grid.Dispose();
            _picker.Dispose();
            _equipment.Dispose();
            _aeons.Dispose();
            _customize.Dispose();
            _arena.Dispose();
        }

        /// <summary>
        /// The open section's bit (0: the main menu or none): the first of the pages' bits and the sphere grid's
        /// that the mask holds.
        /// </summary>
        internal static int Section(uint mask, IReadOnlyList<IFieldMenuPage> pages, out IFieldMenuPage page)
        {
            page = null;
            int bit = 0;
            foreach (var p in pages)
                if ((mask & (1u << p.Bit)) != 0 && (bit == 0 || Order(p.Bit) < Order(bit))) { bit = p.Bit; page = p; }
            if ((mask & (1u << SphereGridBit)) != 0 && (bit == 0 || Order(SphereGridBit) < Order(bit)))
            { bit = SphereGridBit; page = null; }
            return bit;
        }

        /// <summary>The order sections were always tested in, before lane B150 split the pages.</summary>
        private static int Order(int bit) => bit switch
        {
            3 => 0, 2 => 1, 4 => 2, 6 => 3, 10 => 4, 11 => 5, SphereGridBit => 6, 21 => 7,
            // lane B196: Aeons and Customize, then the tutorial's frame, which only draws a step no other page shows
            7 => 8, 9 => 9, TutorialBit => 11, _ => 10,
        };

        internal void Render(Snapshot s, FfxGame game, UiText text)
        {
            uint mask = s.Menus.MainMask;
            bool field = s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange && !s.World.SceneLoading
                && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu
                && (mask & NonFieldMenuMask) == 0;
            bool main = field && (mask & 2) != 0;
            IFieldMenuPage open = null;
            int bit = field ? Section(mask, _pages, out open) : 0;
            _grid.Render(s, text, bit == SphereGridBit);
            bool formationOpen = _formation.Render(s, game, text, main && bit == 0);
            // lane B150: the member select and the "use on whom" window draw as the party picker's cards, over the
            // main menu or the page; a member page that embeds the strip gets it
            var picked = _picker.Render(s, game, text, field && !formationOpen, open?.StripHost);
            bool cards = picked is PickerMode.Select or PickerMode.Target;
            Ui.Show(_party, main && bit == 0 && !formationOpen && !cards);
            Ui.Show(_menu, main && bit == 0 && !formationOpen && !cards);
            foreach (var p in _pages) p.Show(p == open && !cards);
            // the option list drives the game only while the game takes its input (not while it asks for a member)
            _main = main && bit == 0 && !formationOpen && !cards;
            bool showBack = (_main || (open != null && !cards && !open.HasOwnBackButton)) && !formationOpen;
            Ui.Show(_backBtn, showBack);
            _backShown = showBack;
            if (!showBack) _backRequested = false;
            bool classic = Looks.LiveLook.Classic;
            if (classic != _classic)
            {
                _classic = classic;
                _party.EnableInClassList("field-party-classic", classic);
                _backBtn.EnableInClassList("field-back-classic", classic);
            }
            if (formationOpen) return;
            if (open != null) { if (!cards) open.Render(s, game, text); return; }
            if (!_main) return;
            if (PartyTableRenderCost == null)
            {
                _partyTable.Render(s, game, text);
            }
            else
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                long mem0 = AllocCounter.TotalBytes();
                _partyTable.Render(s, game, text);
                long alloc = AllocCounter.Since(mem0);
                PartyTableRenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began, alloc);
            }
            _names.Clear(); _enabled.Clear();
            foreach (var o in s.Menus.MainOptionList)
            {
                int slot = _names.Count;
                if (slot == _optionNames.Count) _optionNames.Add(new CachedName());
                _names.Add(_optionNames[slot].Read(text, o.Id, o.Name, member: false));
                _enabled.Add(o.Enabled);
            }
            _choices.Present(_names, s.Menus.MainCursor, 2, _enabled);
        }

        // Snapshot byte arrays are reused in place. Keep an independent copy and only decode on change.
        private sealed class CachedName
        {
            private byte[] _bytes = Array.Empty<byte>();
            private int _id = -1, _version;
            private UiText _source;
            private string _value;

            internal string Read(UiText text, int id, byte[] bytes, bool member)
            {
                if (_source == text && _version == text.CacheVersion && _id == id && bytes.AsSpan().SequenceEqual(_bytes))
                    return _value;
                _source = text;
                _version = text.CacheVersion;
                _id = id;
                if (_bytes.Length != bytes.Length) _bytes = new byte[bytes.Length];
                bytes.CopyTo(_bytes, 0);
                _value = bytes.Length == 0 && !member ? text.Kernel(id) : text.Raw(bytes);
                if (member && _value.Length == 0) _value = $"#{id}";
                return _value;
            }
        }

        private sealed class PartyTable
        {
            private readonly Row[] _rows = new Row[18]; // Save.Members has one slot per character index.
            private readonly PartyApEntry[] _apEntries = new PartyApEntry[FfxGame.PartyApCount];
            private readonly Label _gil, _time;
            private uint? _shownGil, _shownMinutes;

            public PartyTable(VisualElement root)
            {
                var header = new Row(root, "field-party-head", metered: false);
                header.Element.AddToClassList("field-party-head");
                string[] columns = { "Name", "S.Lv", "HP", "MP", "Status" };
                for (int i = 0; i < columns.Length; i++) Ui.Text(header.Cells[i], columns[i]);
                for (int i = 0; i < _rows.Length; i++) _rows[i] = new Row(root, $"field-party-row-{i}", metered: true);
                var footer = new VisualElement { name = "field-party-footer" };
                footer.AddToClassList("field-party-footer");
                root.Add(footer);
                _gil = Ui.Label(footer, "field-party-total");
                _time = Ui.Label(footer, "field-party-total");
            }

            internal void Render(Snapshot s, UiText text) => Render(s, null, text, null);

            internal void Render(Snapshot s, FfxGame game, UiText text)
            {
                PartyApEntry[] ap = game != null && game.PartyApProgress(_apEntries) >= FfxGame.PartyApCount
                    ? _apEntries : null;
                Render(s, game, text, ap);
            }

            internal void Render(Snapshot s, UiText text, PartyApEntry[] apEntries) => Render(s, null, text, apEntries);

            private void Render(Snapshot s, FfxGame game, UiText text, PartyApEntry[] apEntries)
            {
                _ = game;
                Span<bool> seen = stackalloc bool[256];
                seen.Clear();
                int count = 0;
                AddMembers(s, text, s.Save.Frontline, apEntries, seen, ref count);
                AddMembers(s, text, s.Save.Backline, apEntries, seen, ref count);
                for (int i = count; i < _rows.Length; i++) Ui.Show(_rows[i].Element, false);
                if (_shownGil != s.Save.Gil)
                {
                    _shownGil = s.Save.Gil;
                    Ui.Text(_gil, $"Gil  {s.Save.Gil:N0}");
                }
                uint minutes = s.Save.PlayTime / 60;
                if (_shownMinutes != minutes)
                {
                    _shownMinutes = minutes;
                    Ui.Text(_time, $"Time  {minutes / 60}:{minutes % 60:00}");
                }
            }

            private void AddMembers(Snapshot s, UiText text, byte[] ids, PartyApEntry[] apEntries, Span<bool> seen, ref int count)
            {
                foreach (byte id in ids)
                {
                    if (count == _rows.Length) return;
                    if (id == 255 || id >= s.Save.Members.Count || seen[id]) continue;
                    seen[id] = true;
                    bool hasAp = apEntries != null && id < apEntries.Length;
                    _rows[count++].Render(s.Save.Members[id], id, text, hasAp, hasAp ? apEntries[id] : default);
                }
            }

            private sealed class Row
            {
                internal readonly VisualElement Element;
                internal readonly Label[] Cells = new Label[5];
                private readonly VisualElement _slvCell, _slvFill, _hpCell, _hpFill, _mpFill;
                private readonly CachedName _name = new();
                private byte? _level;
                private (byte Slv, uint Ap, uint NextAp, bool IsAeon)? _slvProgress;
                private (uint Current, uint Max)? _hp, _mp;

                internal Row(VisualElement parent, string name, bool metered)
                {
                    Element = new VisualElement { name = name };
                    Element.AddToClassList("field-party-row");
                    parent.Add(Element);
                    if (!metered)
                    {
                        for (int i = 0; i < Cells.Length; i++)
                        {
                            var cell = Cells[i] = Ui.Label(Element, "field-party-cell");
                            cell.enableRichText = false;
                            cell.AddToClassList(i switch
                            {
                                0 => "field-party-name", 1 => "field-party-level",
                                4 => "field-party-status", _ => "field-party-vitals",
                            });
                        }
                        return;
                    }

                    var nameCell = Cells[0] = Ui.Label(Element, "field-party-cell");
                    nameCell.enableRichText = false;
                    nameCell.AddToClassList("field-party-name");

                    (_slvCell, Cells[1], _slvFill) = PartyBars.MeteredCell(
                        Element, "field-party-cell", "field-party-val",
                        "field-party-bar", "field-party-bar-fill", "field-party-bar-slv");
                    _slvCell.AddToClassList("field-party-level");
                    _slvCell.AddToClassList("field-party-metered");
                    _slvFill.name = name + "-slv-fill";

                    (_hpCell, Cells[2], _hpFill) = PartyBars.MeteredCell(
                        Element, "field-party-cell", "field-party-val",
                        "field-party-bar", "field-party-bar-fill", "field-party-bar-hp");
                    _hpCell.AddToClassList("field-party-vitals");
                    _hpCell.AddToClassList("field-party-metered");
                    _hpCell.AddToClassList("field-party-hp");
                    Cells[2].AddToClassList("field-party-val-hp");
                    _hpFill.name = name + "-hp-fill";

                    VisualElement mpCell;
                    (mpCell, Cells[3], _mpFill) = PartyBars.MeteredCell(
                        Element, "field-party-cell", "field-party-val",
                        "field-party-bar", "field-party-bar-fill", "field-party-bar-mp");
                    mpCell.AddToClassList("field-party-vitals");
                    mpCell.AddToClassList("field-party-metered");
                    mpCell.AddToClassList("field-party-mp");
                    _mpFill.name = name + "-mp-fill";

                    var statusCell = Cells[4] = Ui.Label(Element, "field-party-cell");
                    statusCell.enableRichText = false;
                    statusCell.AddToClassList("field-party-status");
                }

                internal void Render(PartyMember m, int id, UiText text, bool hasAp, PartyApEntry apEntry)
                {
                    Ui.Show(Element, true);
                    Ui.Text(Cells[0], _name.Read(text, id, m.Name, member: true));
                    byte slv = m.SphereLevels;
                    if (_level != slv)
                    {
                        _level = slv;
                        Ui.Text(Cells[1], slv.ToString());
                    }
                    uint apToward = hasAp ? apEntry.ApTowardNext : m.Ap;
                    uint nextAp = hasAp ? apEntry.NextSlvTotalAp : 0u;
                    bool isAeon = id >= FfxGame.PartyApCount;
                    var slvKey = (slv, apToward, nextAp, isAeon);
                    if (_slvProgress != slvKey)
                    {
                        _slvProgress = slvKey;
                        if (_slvFill.parent != null) Ui.Show(_slvFill.parent, !isAeon);
                        PartyBars.ApplyFill(_slvFill, PartyBars.SlvProgress(slv, apToward, nextAp, isAeon));
                        _slvCell.EnableInClassList(PartyBars.SlvMaxClass, !isAeon && slv >= PartyBars.MaxSphereLevels);
                    }
                    if (_hp != (m.Hp, m.MaxHp))
                    {
                        _hp = (m.Hp, m.MaxHp);
                        Ui.Text(Cells[2], $"{m.Hp} / {m.MaxHp}");
                        bool ko = m.Hp == 0 && m.MaxHp != 0; // No other field ailment is in the save snapshot.
                        Ui.Text(Cells[4], ko ? "KO" : "—");
                        Cells[4].EnableInClassList("field-party-ko", ko);
                        PartyBars.ApplyFill(_hpFill, PartyBars.VitalFill(m.Hp, m.MaxHp));
                        PartyBars.ApplyHpClasses(_hpCell, PartyBars.ClassifyHp(m.Hp, m.MaxHp, ko));
                    }
                    if (_mp != (m.Mp, m.MaxMp))
                    {
                        _mp = (m.Mp, m.MaxMp);
                        Ui.Text(Cells[3], $"{m.Mp} / {m.MaxMp}");
                        PartyBars.ApplyFill(_mpFill, PartyBars.VitalFill(m.Mp, m.MaxMp));
                    }
                }
            }
        }
    }
}
