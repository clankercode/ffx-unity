using System;
using FFXU.Api;

namespace FFXU.Runtime.UI
{
    /// <summary>What Escape (or pad View/Back) does on the current screen.</summary>
    internal enum EscapeRoute
    {
        /// <summary>Nothing (no game state yet).</summary>
        None,
        /// <summary>Open FFXU's PC menu on its home page: play, in the field (cutscenes too) or in battle.</summary>
        OpenMenu,
        /// <summary>Open the PC menu straight on Settings: the title, which has no back of its own.</summary>
        OpenSettings,
        /// <summary>The game's own screen goes back: send the game's cancel input (X / Cross).</summary>
        GameBack,
        /// <summary>An FFXU screen (setup, a dialog) has the input and handles its own back.</summary>
        Screen,
    }

    /// <summary>
    /// The one place that decides what Escape means (the owner, 2026-12-03: "Esc is back on menu screens").
    /// Escape opens the PC menu only during play; wherever a screen has a back action it means back. The game's
    /// own Esc menu was allowed in battle and in cutscenes (it watches the key from its constructor on), so ours is
    /// too. F10 (Settings) is not routed: it opens Settings everywhere except over a screen that claimed Escape.
    /// </summary>
    internal static class PcMenuRouting
    {
        /// <summary>The title map (test20): its New Game / Load choices.</summary>
        internal const ushort TitleMap = 0x17;
        /// <summary>The game's cancel key: X (DIK 0x2d), Cross on the pad word (0x40), the default binding.</summary>
        internal const int CancelScan = 0x2d;

        /// <summary>
        /// Set by an FFXU screen that closes on Escape itself while it shows (B12's room map, from MapView.Active).
        /// While it returns true, Escape, pad View and F10 belong to that screen and the PC menu stays shut.
        /// </summary>
        internal static Func<bool> EscapeClaimed;
        internal static bool Claimed => EscapeClaimed?.Invoke() == true;

        /// <param name="s">The newest snapshot; null before the first one.</param>
        /// <param name="screenCaptured">An FFXU view other than the PC menu holds the input (setup flow, a dialog).</param>
        internal static EscapeRoute Route(Snapshot s, bool screenCaptured)
        {
            if (screenCaptured || Claimed) return EscapeRoute.Screen;
            if (s == null) return EscapeRoute.None;
            var m = s.Menus;
            // The save and load screens (1..6 saving, 0xb..0x11 loading): the title's Load page is one of these.
            if (SaveLoadView.MachineShowsScreen(m.SaveState)) return EscapeRoute.GameBack;
            // The field menu and its sub-screens, the shops (0x1000, 0x2000), name entry, the battle results.
            if (m.MainMask != 0) return EscapeRoute.GameBack;
            if (s.SphereGrid.Open) return EscapeRoute.GameBack;
            if (s.World.Map == TitleMap) return EscapeRoute.OpenSettings;
            return EscapeRoute.OpenMenu;
        }

        /// <summary>Pad View/Back: the PC menu during play only; elsewhere it stays the game's Select button.</summary>
        internal static bool PadOpens(EscapeRoute route) => route is EscapeRoute.OpenMenu or EscapeRoute.OpenSettings;

        /// <summary>
        /// The mouse's back button (button 4) this frame: "back" in every menu (owner, 2026-12-05). FFXU's menus take
        /// it as their Back (Esc, X), and on the game's own menus it taps the game's cancel (<see cref="CancelScan"/>).
        /// It never opens the PC menu, and the game never sees it as a raw mouse button.
        /// </summary>
        internal static bool MouseBack
        {
            get
            {
                if (_mouseBackFrames > 0) { _mouseBackFrames--; return true; }
                return UnityEngine.InputSystem.Mouse.current?.backButton.wasPressedThisFrame == true;
            }
        }

        private static int _mouseBackFrames;

        /// <summary>Tests (lane B435): the mouse's back button is down for the next <paramref name="frames"/> reads.</summary>
        internal static void PressMouseBackForTest(int frames = 1) => _mouseBackFrames = frames;
    }
}
