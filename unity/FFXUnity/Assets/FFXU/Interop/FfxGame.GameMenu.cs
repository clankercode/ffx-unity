// FFXU (lane menu-instant-select): the game's own menu that is up, and putting its cursor on a row in one step
// (native/include/ffx_unity_game_menu.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>The game menus <see cref="FfxGame.ReadGameMenu"/> knows (<c>FFXU_GAME_MENU_*</c>).</summary>
    public enum GameMenuKind : uint
    {
        /// <summary>None is up; in a request, whichever is up.</summary>
        None = 0,
        /// <summary>The airship's list of destinations (map 382).</summary>
        AirshipList = 1,
        /// <summary>The airship's List / Input / Search.</summary>
        AirshipMenu = 2,
        /// <summary>The airship's "travel here?" question: read only, its answer is the player's.</summary>
        AirshipConfirm = 3,
        /// <summary>The Triangle menu itself.</summary>
        MainMenu = 4,
        /// <summary>The bar along the top of Items, Aeons, Overdrive and the shops.</summary>
        MenuTabs = 5,
        Items = 6,
        /// <summary>Items › Sort › Manual, and Sort Equipment: two entries are picked, and change places.</summary>
        ItemSort = 7,
        GearSort = 8,
        /// <summary>A Confirm does nothing there but leave.</summary>
        KeyItems = 9,
        Abilities = 10,
        /// <summary>A slot's list of weapons or armour.</summary>
        Equipment = 11,
        /// <summary>A Confirm does nothing there but leave.</summary>
        Overdrives = 12,
        OverdriveModes = 13,
        /// <summary>The abilities an aeon can be taught, and its attributes.</summary>
        AeonGrowth = 14,
        AeonStats = 15,
        CustomizeGear = 16,
        CustomizeAbilities = 17,
        GearShopBuy = 18,
        GearShopSell = 19,
        ItemShopBuy = 20,
        ItemShopSell = 21,
        /// <summary>A dialog's choice: the cursor can be put on an answer; answering is the player's.</summary>
        DialogChoice = 22,
    }

    /// <summary>The game menu that is up (<c>ffxu_game_menu</c>; rows are 0-based).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GameMenuState
    {
        public GameMenuKind Kind;
        /// <summary>The cursor's row, and how many rows there are.</summary>
        public int Row, Count;
        /// <summary>The first row shown, and how many are shown at once.</summary>
        public int Top, Visible;
        /// <summary>The airship's question: the list's row it asks about. A sort: the first of its two entries, once it is
        /// taken up. -1 otherwise.</summary>
        public int Picked;
        private uint _can;

        /// <summary>A row can be selected now (<see cref="FfxGame.SelectGameMenu"/>); false for a menu that is busy, or only
        /// read.</summary>
        public bool Selectable { readonly get => (_can & 1) != 0; set => _can = value ? _can | 1u : _can & ~1u; }
        /// <summary>And confirmed.</summary>
        public bool Triggerable { readonly get => (_can & 2) != 0; set => _can = value ? _can | 2u : _can & ~2u; }
    }

    /// <summary>How a selection went (<see cref="FfxGame.GameMenuSelection"/>).</summary>
    public enum GameMenuAnswer
    {
        /// <summary>Not the last request, or no native library with it.</summary>
        Unknown = -2,
        Refused = -1,
        /// <summary>On its way: the game answers in one of its next updates.</summary>
        Pending = 0,
        Done = 1,
    }

    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_game_menu_state(IntPtr g, out GameMenuState menu);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_game_menu_select(IntPtr g, uint kind, int row, int trigger);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_game_menu_select_result(IntPtr g, long ticket, [Out] byte[]? buf, uint cap);

        private bool _noGameMenu;

        /// <summary>The native library can select in game menus (asked once a session, by the first read).</summary>
        public bool SelectsGameMenus
        {
            get
            {
                if (!_gameMenuAsked) { _gameMenuAsked = true; ReadGameMenu(out _); }
                return _game != IntPtr.Zero && !_noGameMenu;
            }
        }
        private bool _gameMenuAsked;

        /// <summary>The supported game menu that is up. False without one, without a game, or on a native library without
        /// <c>ffxu_game_menu_state</c>. One native call, no allocation.</summary>
        public bool ReadGameMenu(out GameMenuState menu)
        {
            menu = default;
            if (_game == IntPtr.Zero || _noGameMenu) return false;
            try { return ffxu_game_menu_state(_game, out menu) != 0; }
            catch (EntryPointNotFoundException) { _noGameMenu = true; return false; }
        }

        /// <summary>
        /// Asks for the cursor of the menu that is up on <paramref name="row"/> (0-based), and with
        /// <paramref name="trigger"/> for a Confirm there, in the next of the game's updates: in one step, with no key and
        /// no cursor sound. <paramref name="kind"/>: the menu it is for (<see cref="GameMenuKind.None"/>: whichever is
        /// up). A ticket for <see cref="GameMenuSelection"/>, or 0 with the reason.
        /// </summary>
        public long SelectGameMenu(GameMenuKind kind, int row, bool trigger, out string why)
        {
            why = "this FFXU's native library cannot select in game menus";
            if (_game == IntPtr.Zero) { why = "the game is not running"; return 0; }
            if (_noGameMenu) return 0;
            try
            {
                long ticket = ffxu_game_menu_select(_game, (uint)kind, row, trigger ? 1 : 0);
                why = ticket > 0 ? "" : LastError;
                return ticket;
            }
            catch (EntryPointNotFoundException) { _noGameMenu = true; return 0; }
        }

        /// <summary>How the request <paramref name="ticket"/> went, with the reason of a refusal.</summary>
        public GameMenuAnswer GameMenuSelection(long ticket, out string why)
        {
            why = "";
            if (_game == IntPtr.Zero || _noGameMenu) return GameMenuAnswer.Unknown;
            try
            {
                var answer = (GameMenuAnswer)ffxu_game_menu_select_result(_game, ticket, null, 0);
                if (answer == GameMenuAnswer.Refused)
                {
                    var text = new byte[256];
                    ffxu_game_menu_select_result(_game, ticket, text, (uint)text.Length);
                    int end = Array.IndexOf(text, (byte)0);
                    why = System.Text.Encoding.UTF8.GetString(text, 0, end < 0 ? text.Length : end);
                }
                return answer;
            }
            catch (EntryPointNotFoundException) { _noGameMenu = true; return GameMenuAnswer.Unknown; }
        }
    }
}
