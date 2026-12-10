using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Formation;
using FFXU.Runtime.UI.PartyPicker;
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
        private readonly VisualElement _party, _menu;
        private readonly Label _partyText, _footer;
        private readonly MenuList _choices;
        private readonly List<string> _names = new(), _members = new();
        private readonly List<bool> _enabled = new();
        private readonly SphereGridView _grid;
        private readonly FormationView _formation;
        private readonly EquipmentPage _equipment;
        private readonly AeonsPage _aeons;
        private readonly CustomizePage _customize;
        private readonly PartyPickerView _picker;
        /// <summary>The pages, in the order their bits are tested (the first open one wins).</summary>
        private readonly IFieldMenuPage[] _pages;
        private bool _main;
        internal MenuList Choices => _choices;
        internal FormationView Formation => _formation;
        internal bool FormationOpen => _formation.Open;
        internal EquipmentPage Equipment => _equipment;
        /// <summary>Lane B211: the styled Aeons and Customize pages.</summary>
        internal AeonsPage Aeons => _aeons;
        internal CustomizePage Customize => _customize;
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
                GameInput.HorizontalListNav = false;
                GameInput.SuppressGameMouse = false;
                return;
            }
            GameInput.HorizontalListNav = _picker.IsHorizontalNavActive(s, game);
            GameInput.SuppressGameMouse = s.SphereGrid.Open && (s.Menus.MainMask & (1u << SphereGridBit)) != 0;
            _grid.ReadPrePollShortcuts(s, blocked);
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
            _partyText = Ui.Label(_party); _footer = Ui.Label(_party);
            _menu = Ui.Panel(safe, "field-menu", 280);
            _menu.style.left = Length.Percent(6); _menu.style.bottom = Length.Percent(6);
            Ui.Label(_menu, "ui-title", "Menu"); _choices = ui.Menu(_menu, "field-choices");
            _equipment = new EquipmentPage(safe, ui);
            _aeons = new AeonsPage(safe, ui);
            _customize = new CustomizePage(safe, ui);
            _pages = new IFieldMenuPage[]
            {
                new ItemsPage(safe, ui), new AbilitiesPage(safe, ui), _equipment, new StatusPage(safe, ui),
                new ConfigPage(safe, ui), new HelpPage(safe, ui), new OverdrivePage(safe, ui),
                // lane B196: the Aeons and Customize sections (styled by lane B211) and the story tutorial's own frame
                // (slot 0x16, under them)
                _aeons, _customize, new TutorialPage(safe, ui),
            };
            _grid = new SphereGridView(root);
            _formation = new FormationView(root);
            _picker = new PartyPickerView(root);
            Ui.Show(_menu, false); Ui.Show(_party, false);
            // lane B29: a row drives the game only while the game's own menu is up (its mask), not whenever drawn
            _choices.GameMenuOpen = () => _main;
        }

        internal void SyncLook()
        {
            _grid.SyncLook();
            _formation.SyncLook();
            _picker.SyncLook();
            foreach (var p in _pages) p.SyncLook();
        }

        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            _grid.Pump(host, s, blocked, now);
            _formation.Pump(host, s, blocked, now);
            _picker.Pump(host, s, blocked, now);
            // lane B29: a page never drives the game while the picker's cards own the input (B150 merge note)
            bool cards = blocked || _picker.CardsOpen;
            foreach (var p in _pages) p.Pump(host, s, cards, now);
        }

        /// <summary>Destroys the picker's and sphere grid's native/GPU resources (the UI going away).</summary>
        internal void Dispose()
        {
            _grid.Dispose();
            _picker.Dispose();
            _equipment.Dispose();
            _aeons.Dispose();
            _customize.Dispose();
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
                && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu;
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
            if (formationOpen) return;
            if (open != null) { if (!cards) open.Render(s, game, text); return; }
            if (!_main) return;
            _members.Clear();
            Span<bool> seen = stackalloc bool[256]; seen.Clear();
            foreach (byte id in s.Save.Frontline) AddMember(s, text, seen, id);
            foreach (byte id in s.Save.Backline) AddMember(s, text, seen, id);
            _names.Clear(); _enabled.Clear();
            foreach (var o in s.Menus.MainOptionList)
            { _names.Add(o.Name.Length > 0 ? text.Raw(o.Name) : text.Kernel(o.Id)); _enabled.Add(o.Enabled); }
            _choices.Present(_names, s.Menus.MainCursor, 2, _enabled);
            Ui.Text(_partyText, string.Join("\n", _members));
            Ui.Text(_footer, $"Gil {s.Save.Gil:N0}    Time {s.Save.PlayTime / 3600}:{s.Save.PlayTime / 60 % 60:00}");
        }

        private void AddMember(Snapshot s, UiText t, Span<bool> seen, byte id)
        {
            if (id == 255 || id >= s.Save.Members.Count || seen[id]) return;
            seen[id] = true;
            var m = s.Save.Members[id];
            _members.Add($"{t.Member(s, id)}    HP {m.Hp}/{m.MaxHp}    MP {m.Mp}/{m.MaxMp}    S.Lv {m.SphereLevels}");
        }
    }
}
