using FFXU.Api;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The game's own field (Triangle) menu: the Esc menu's backdrop behind it (lane B30). While the menu is up in the
    /// Remastered look, the same <see cref="PcMenuBackdrop"> captures the world once and shows it as the still, the
    /// caustic glass or the plain dim, by the same "Menu background" setting, on a layer under the field menu's
    /// windows. The game's windows and text stay sharp on top. The Classic look keeps the game's plain menu.
    /// <para>
    /// The Esc menu opened over the field menu takes the backdrop over: this one stops and hides, so there is one
    /// backdrop, not two stacked. Shops (slots 0xc and 0xd, lane B102) share this backdrop in the Remastered look.
    /// The sphere grid's board (slot 0x13) also shares this backdrop continuously when "Vanilla sphere grid bg" is off
    /// (the default), avoiding recapture and flicker across Triangle Menu → PartyPicker → Sphere Grid → Triangle Menu;
    /// when "Vanilla sphere grid bg" is on, this backdrop turns off on the sphere grid so the vanilla deep-space cosmos
    /// background takes over. Name entry is not the field menu and keeps its own look; the battle results screen
    /// (<see cref="BattleEndView"/>, lane B50) owns its own <see cref="PcMenuBackdrop"/> over its captured frame and
    /// stays excluded here.
    /// </para>
    /// </summary>
    internal sealed class FieldMenuBackdrop : System.IDisposable
    {
        /// <summary>The sphere grid board's menu slot bit in <c>MainMask</c> (slot 0x13, bit 0x80000).</summary>
        internal const uint SphereGridSlot = 1u << 0x13;

        /// <summary>
        /// The menu slots (bits of <c>MainMask</c>, the game's active menu mask) that never use the field menu
        /// backdrop: name entry (0xe, 0x4000), the game's save and load menus (0xf and 0x10, bits 0x8000 and 0x10000:
        /// menu modes 0x200000 and 0x100000), the battle results (0x11, 0x20000) and menu mode 0x800000's own slot
        /// (0x16, bit 0x400000). Slots from ffx-rust's <c>tk_menu_main_open_mode</c>. Weapon and item shops (0xc and
        /// 0xd, bits 0x1000 and 0x2000, lane B102) use this backdrop in Remastered look, and the sphere grid's slot
        /// (<see cref="SphereGridSlot"/>, 0x13) shares it unless "Vanilla sphere grid bg" is enabled. Any excluded
        /// slot keeps the backdrop off, even with a field menu bit beside it (menu mode 0x80000 registers the main
        /// window's slot 0 beside name entry's).
        /// </summary>
        internal const uint OtherSlots = (1u << 0xe) | (1u << 0xf) | (1u << 0x10) | (1u << 0x11) | (1u << 0x16);
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private readonly VisualElement _layer;
        private readonly PcMenuBackdrop _backdrop;
        private bool _open;

        internal FieldMenuBackdrop(VisualElement root)
        {
            // Added before FieldMenuView's panels: later siblings paint on top, so the backdrop sits between the
            // world and the field menu's windows. Full-screen like the Esc menu's layer, and parked off screen
            // rather than display:none so its render data is built once.
            _layer = new VisualElement
            {
                name = "field-menu-backdrop",
                pickingMode = PickingMode.Ignore,
                usageHints = UsageHints.DynamicTransform,
            };
            _layer.AddToClassList("ui-dimmer");
            root.Add(_layer);
            _backdrop = new PcMenuBackdrop(_layer);
            Show(false);
        }

        internal bool Open => _open;
        internal PcMenuBackdrop Backdrop => _backdrop;
        /// <summary>The checks' switch: draw no field backdrop (a cost baseline, or the before picture).</summary>
        internal static bool Suppressed;

        /// <summary>The game's field menu (its main window or one of its own screens) is up.</summary>
        internal static bool MenuOpen(Snapshot s, bool vanillaSphereGridBg)
        {
            if (s == null || !s.Save.Valid || s.World.Battle || s.Menus.EscMenu) return false;
            // the save machine's states with a screen (1..6, 0xb..0x11, 0x15..0x1b); idle and 0x14 are play
            if (SaveLoadView.MachineShowsScreen(s.Menus.SaveState)) return false;
            uint mask = s.Menus.MainMask;
            if ((mask & OtherSlots) != 0) return false;
            // Under "Vanilla sphere grid bg", turn this backdrop off only once SphereGrid.Open is true so the
            // open/close handoff frames (MainMask has SphereGridSlot while SphereGrid.Open is false) stay covered
            // and never flash the unblurred 3D overworld.
            if (s.SphereGrid != null && s.SphereGrid.Open) return !vanillaSphereGridBg;
            return mask != 0;
        }

        /// <summary>The game's field menu (its main window or one of its own screens) is up.</summary>
        internal static bool MenuOpen(Snapshot s) => MenuOpen(s, SphereGridBackgroundRules.Active());

        /// <summary>
        /// The field menu's backdrop shows in the Remastered look, and not while the Esc menu is over it (one
        /// backdrop, not two).
        /// </summary>
        internal static bool Shows(Snapshot s, bool classic, bool escOpen, bool vanillaSphereGridBg) =>
            !Suppressed && !classic && !escOpen && MenuOpen(s, vanillaSphereGridBg);

        /// <summary>
        /// The field menu's backdrop shows in the Remastered look, and not while the Esc menu is over it (one
        /// backdrop, not two).
        /// </summary>
        internal static bool Shows(Snapshot s, bool classic, bool escOpen) =>
            Shows(s, classic, escOpen, SphereGridBackgroundRules.Active());

        private void Show(bool show)
        {
            var at = show ? OnScreen : OffScreen;
            if (_layer.style.translate.value.x.value != at.x.value) _layer.style.translate = at;
        }

        private static readonly int TickSlot = Looks.LiveLookProfile.Register("FFXU.LiveLook.FieldBackdrop");

        /// <summary>Opens or closes the backdrop; <paramref name="show"/> is <see cref="Shows"/> for this frame.
        /// <paramref name="instant"/> hands over to another menu's backdrop (the Esc menu): no glass of its own
        /// eases out over it.</summary>
        internal void Tick(bool show, bool instant = false)
        {
            using (Looks.LiveLookProfile.Enter(TickSlot))
            {
                if (show == _open) { if (show) _backdrop.Tick(true, false); return; }
                _open = show;
                if (!show) { if (instant) _backdrop.StopImmediate(); else _backdrop.Stop(); Show(false); return; }
                Show(true);
                _backdrop.Start();
                _backdrop.Tick(true, false);
            }
        }

        public void Dispose()
        {
            _backdrop.Dispose();
            _backdrop.Still?.RemoveFromHierarchy();
            _layer.RemoveFromHierarchy();
        }
    }
}