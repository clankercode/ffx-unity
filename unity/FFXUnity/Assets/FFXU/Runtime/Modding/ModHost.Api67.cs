// FFXU (lane menu-instant-select): mod API 67: the game's own menu that is up (ffxu.game_menu). A mod reads it, puts its
// cursor on an entry in one step, or triggers the entry. Not ffxu.menu, which is the Esc › Mods page (API 2).
// Lane menu-instant-select-lists: the Triangle menu, its lists, the shops and a dialog's choice besides the airship's.
// The rules are the native side's (menu_select.rs) and the airship board's: a mod names an entry, never an address, and
// a question the game asks the player is only read.
#nullable enable
using System;
using FFXU.Interop;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>API 67: the game's own menu that is up.</summary>
    public interface IModGameMenu
    {
        /// <summary>The supported menu that is up; false without one. No allocation.</summary>
        bool ReadGameMenu(out GameMenuState menu);

        /// <summary>
        /// Puts the cursor of <paramref name="kind"/>, the menu that is up, on <paramref name="row"/> (0-based), and with
        /// <paramref name="trigger"/> confirms it. Null when the game was asked, else why not.
        /// </summary>
        string? SelectGameMenu(GameMenuKind kind, int row, bool trigger);
    }

    public sealed partial class ModHost
    {
        private const string GameMenuFn = "ffxu.game_menu";
        private const string NoGameMenu = "no game menu FFXU knows is open";
        private const string PlayersAnswer = "the game's question is the player's to answer";

        public sealed partial class Mod
        {
            /// <summary>What <see cref="GameMenuValue"/> was built from.</summary>
            internal GameMenuState GameMenuSeen;
            /// <summary><c>ffxu.game_menu.state()</c>'s last answer, kept until the menu changes.</summary>
            internal DynValue? GameMenuValue;
        }

        private void Api67(Mod m, Table ffxu)
        {
            var menu = new Table(m.Script);
            menu.Set("state", DynValue.NewCallback((c, a) => GameMenuStateCall(m), "state"));
            menu.Set("select", DynValue.NewCallback((c, a) => GameMenuSelectCall(m, a, false), "select"));
            menu.Set("trigger", DynValue.NewCallback((c, a) => GameMenuSelectCall(m, a, true), "trigger"));
            ffxu.Set("game_menu", ReadOnly(m, menu, GameMenuFn));
        }

        /// <summary>A stopped mod's cache goes with it.</summary>
        private static void StopApi67(Mod m)
        {
            m.GameMenuSeen = default;
            m.GameMenuValue = null;
        }

        /// <summary>The menus' names in Lua; "" for one this side does not know (a newer native library).</summary>
        internal static string GameMenuName(GameMenuKind kind) => kind switch
        {
            GameMenuKind.AirshipList => "airship_list",
            GameMenuKind.AirshipMenu => "airship_menu",
            GameMenuKind.AirshipConfirm => "airship_confirm",
            GameMenuKind.MainMenu => "main_menu",
            GameMenuKind.MenuTabs => "menu_tabs",
            GameMenuKind.Items => "items",
            GameMenuKind.ItemSort => "item_sort",
            GameMenuKind.GearSort => "gear_sort",
            GameMenuKind.KeyItems => "key_items",
            GameMenuKind.Abilities => "abilities",
            GameMenuKind.Equipment => "equipment",
            GameMenuKind.Overdrives => "overdrives",
            GameMenuKind.OverdriveModes => "overdrive_modes",
            GameMenuKind.AeonGrowth => "aeon_growth",
            GameMenuKind.AeonStats => "aeon_stats",
            GameMenuKind.CustomizeGear => "customize_gear",
            GameMenuKind.CustomizeAbilities => "customize_abilities",
            GameMenuKind.GearShopBuy => "gear_shop_buy",
            GameMenuKind.GearShopSell => "gear_shop_sell",
            GameMenuKind.ItemShopBuy => "item_shop_buy",
            GameMenuKind.ItemShopSell => "item_shop_sell",
            GameMenuKind.DialogChoice => "dialog_choice",
            _ => "",
        };

        private bool TryGameMenu(out IModGameMenu? service, out GameMenuState menu)
        {
            menu = default;
            service = _services as IModGameMenu;
            return service != null && service.ReadGameMenu(out menu) && GameMenuName(menu.Kind).Length > 0;
        }

        private static bool Same(in GameMenuState a, in GameMenuState b) =>
            a.Kind == b.Kind && a.Row == b.Row && a.Count == b.Count && a.Top == b.Top && a.Visible == b.Visible
            && a.Picked == b.Picked && a.Selectable == b.Selectable && a.Triggerable == b.Triggerable;

        /// <summary><c>ffxu.game_menu.state()</c>. An unchanged menu makes nothing here; the interpreter's own call does.</summary>
        internal DynValue GameMenuStateCall(Mod m)
        {
            m.Budget.Charge(2);
            if (!TryGameMenu(out _, out var menu)) menu = default;
            if (m.GameMenuValue != null && Same(menu, m.GameMenuSeen)) return m.GameMenuValue;
            m.GameMenuSeen = menu;
            if (menu.Kind == GameMenuKind.None) return m.GameMenuValue = NilWhy(GameMenuFn + ".state", NoGameMenu);
            var t = new Table(m.Script);
            t.Set("open", DynValue.True);
            t.Set("kind", DynValue.NewString(GameMenuName(menu.Kind)));
            t.Set("index", DynValue.NewNumber(menu.Row + 1));
            t.Set("count", DynValue.NewNumber(menu.Count));
            t.Set("first", DynValue.NewNumber(menu.Top + 1));
            t.Set("visible", DynValue.NewNumber(menu.Visible));
            t.Set("selectable", DynValue.NewBoolean(menu.Selectable));
            t.Set("triggerable", DynValue.NewBoolean(menu.Triggerable));
            if (menu.Picked >= 0) t.Set("picked", DynValue.NewNumber(menu.Picked + 1));
            return m.GameMenuValue = ReadOnly(m, t, GameMenuFn + ".state");
        }

        private DynValue GameMenuSelectCall(Mod m, CallbackArguments a, bool trigger)
        {
            string name = trigger ? "trigger" : "select", fn = GameMenuFn + "." + name;
            m.Budget.Charge(16);
            double index = a.AsType(0, name, DataType.Number).Number;
            if (double.IsNaN(index) || double.IsInfinity(index) || index != Math.Floor(index))
                throw new ScriptRuntimeException(fn + ": the index must be a whole number, 1 for the first entry");
            string? want = GameMenuWanted(a, name, fn);
            if (!TryGameMenu(out var service, out var menu)) return Answer(NoGameMenu);
            if (want != null && want != GameMenuName(menu.Kind)) return Answer("the menu that is open is " + GameMenuName(menu.Kind));
            if (menu.Kind == GameMenuKind.AirshipConfirm) return Answer(PlayersAnswer);
            if (!menu.Selectable) return Answer("the menu is busy");
            if (index < 1 || index > menu.Count) return Answer($"the menu has {menu.Count} entries");
            if (trigger && !menu.Triggerable)
                return Answer(menu.Kind == GameMenuKind.DialogChoice ? PlayersAnswer : "a Confirm does nothing in this menu");
            return Answer(service!.SelectGameMenu(menu.Kind, (int)index - 1, trigger));
        }

        /// <summary><c>opts.kind</c>: the menu the index is for; null when not given.</summary>
        private static string? GameMenuWanted(CallbackArguments a, string name, string fn)
        {
            if (a.Count < 2 || a[1].IsNil()) return null;
            var kind = a.AsType(1, name, DataType.Table).Table.Get("kind");
            if (kind.IsNil()) return null;
            if (kind.Type != DataType.String) throw new ScriptRuntimeException(fn + ": 'kind' must be a text, as state().kind gives it");
            return kind.String;
        }
    }
}
