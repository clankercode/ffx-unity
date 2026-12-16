// FFXU (lane B163, small-fixes): game speed ×1 while one of the game's timed mini-games runs.
using System;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The owner, 2026-12-08: "game speed should be 1x when doing the jecht shot (and other minigames)". The native side
    /// says when a mini-game runs, from the game's own markers (<c>ffxu_minigame_state</c>: a raw-pad loop, an Overdrive
    /// window, the PC speed booster's own maps and magic). While one runs a speed above ×1 drops to ×1; when it has been
    /// over for <see cref="ReleaseSeconds"/> the player's speed comes back, unless they chose another speed meanwhile. Only
    /// the game's running speed changes: the saved setting (<see cref="UserSettings.Speed"/>) is never written.
    /// <para>Lane B248: the Thunder Plains' lightning dodge (reason 10) is a setting of its own, "Lightning dodge: Player's
    /// speed" by default (<see cref="UserSettings.LightningDodgeAtOne"/>, off): only with it on does the dodge hold the speed
    /// at ×1 like the other mini-games (<see cref="Effective"/>).</para>
    /// </summary>
    internal sealed class MinigameSpeed
    {
        /// <summary>How long a mini-game must be over before the speed comes back: the Jecht Shot's worker leaves its
        /// polling loop for a moment between attempts, and a speed that flickers back and forth would help no one.</summary>
        internal const double ReleaseSeconds = 2.0;

        /// <summary>
        /// Lane B418 (the owner, 2026-12-15: "when we open the triangle menu, we should run game speed at 1x (and restore
        /// it when the triangle menu closes)"): one of the game's menus where a speed above ×1 does nothing useful is open,
        /// as a reason of its own (<see cref="MenuReasonOf"/>). It shares this one hold, so a menu and a mini-game never
        /// fight over the speed; it gives the speed back <see cref="MenuReleaseSeconds"/> after the menu closes, with no
        /// notice.
        /// </summary>
        internal const int MenuReason = 11;
        /// <summary>A menu's short release: long enough for one menu handing over to the next, short enough that the
        /// field runs at the player's speed as it comes back.</summary>
        internal const double MenuReleaseSeconds = 0.3;

        /// <summary>
        /// The game's menus held at ×1 (bits of <c>Menus.MainMask</c>, <see cref="Battle.BattleCameraBar.GameMenus"/>):
        /// the field (Triangle) menu 0x2, the config menu 0x400, the weapon and item shops 0x1000 / 0x2000, name entry
        /// 0x4000, and the save and load menus 0x8000 / 0x10000. Not held: the battle results 0x20000 (their tally runs
        /// faster at speed), the sphere grid's board 0x80000 (Move &amp; Sweep runs its steps faster at speed) and slot
        /// 0x400000 (blitzball's).
        /// </summary>
        internal const uint MenuMask = 0x2 | 0x400 | 0x1000 | 0x2000 | 0x4000 | 0x8000 | 0x10000;

        /// <summary>The slots that keep the player's speed (results, the sphere grid's board, blitzball's): while one is
        /// open the menu is not held, even with the main menu's bit still set (the sphere grid's open and close hand
        /// off with 0x80002).</summary>
        internal const uint KeepSpeedMask = 0x20000 | 0x80000 | 0x400000;
        /// <summary><see cref="MenuReason"/> while one of <see cref="MenuMask"/>'s menus is open outside a battle and
        /// none of <see cref="KeepSpeedMask"/>'s is, else 0.</summary>
        internal static int MenuReasonOf(uint mainMask, bool battle) =>
            !battle && (mainMask & MenuMask) != 0 && (mainMask & KeepSpeedMask) == 0 ? MenuReason : 0;

        /// <summary>How long a reason must be gone before the speed comes back.</summary>
        internal static double ReleaseFor(int reason) => reason == MenuReason ? MenuReleaseSeconds : ReleaseSeconds;

        /// <summary>Whether the hold says so on screen (a mini-game does; a menu does not, it would be noise).</summary>
        internal static bool Announced(int reason) => reason != MenuReason;

        internal enum Action { None, Drop, Restore }

        private bool _held, _changed;
        private double _saved = 1, _quietSince = -1;

        /// <summary>A mini-game is being held at its speed.</summary>
        internal bool Held => _held;
        /// <summary>The speed to give back (the player's, when the hold began).</summary>
        internal double Saved => _saved;
        /// <summary>The reason the hold began (<c>ffxu_minigame_state</c>'s low byte, after <see cref="Effective"/>).</summary>
        internal int Reason { get; private set; }

        private static readonly string? LightningArgument = GameSettings.Arg("lightning-dodge-1x");

        /// <summary>For tests: forces the dodge's setting (null: the command line, or Settings › Game).</summary>
        internal static bool? LightningForced;

        /// <summary>Whether the lightning dodge runs at ×1: Settings › Game, "Lightning dodge" (<c>--lightning-dodge-1x=on|off</c>
        /// for a run). Read every frame, so the row takes effect at once.</summary>
        internal static bool LightningAtOne =>
            LightningForced ?? (LightningArgument != null ? UserSettings.Switch(LightningArgument, false) : UserSettings.Current.LightningDodgeAtOne);

        /// <summary>
        /// The reason the rule acts on: the lightning dodge's (10) is none while its setting is off, so the dodge keeps the
        /// player's speed; every other reason is the game's own marker.
        /// </summary>
        internal static int Effective(int reason, bool lightningAtOne) => reason == 10 && !lightningAtOne ? 0 : reason;

        /// <summary>
        /// One frame: <paramref name="reason"/> is the newest update's (0: none), <paramref name="speed"/> the game's speed
        /// now. Returns what to do and the speed to set in <paramref name="target"/>.
        /// </summary>
        internal Action Tick(int reason, double speed, double now, out double target)
        {
            target = speed;
            if (reason != 0)
            {
                _quietSince = -1;
                if (_held) { Reason = reason; return Action.None; } // the newest reason sets the release

                _held = true;
                Reason = reason;
                _saved = speed;
                _changed = speed > 1 + 1e-6;
                if (!_changed) return Action.None;
                target = 1;
                return Action.Drop;
            }
            if (!_held) return Action.None;
            if (_quietSince < 0) { _quietSince = now; return Action.None; }
            if (now - _quietSince < ReleaseFor(Reason)) return Action.None;
            bool restore = _changed && Math.Abs(speed - 1) <= 1e-6;
            Reset();
            if (!restore) return Action.None;
            target = _saved;
            return Action.Restore;
        }

        /// <summary>
        /// Lane B443 (the owner's bvyt11 report, 2026-12-16: "changing the game speed back made it like 0.25x"): the
        /// player's own speed. While this hold has the game at ×1 it is the speed it will give back, not the ×1 the
        /// game runs at: a speed key pressed during the hold steps from it, so ×4 one step down is ×3, never ×0.5.
        /// </summary>
        internal double PlayerSpeed(double running) =>
            _held && _changed && Math.Abs(running - 1) <= 1e-6 ? _saved : running;

        /// <summary>
        /// Lane B443: a speed chosen by hand while the hold runs (the speed keys, the Game page, the operations menu, a
        /// mod, the developer panel). It is the player's from now on: the hold gives nothing back when it ends, even
        /// when the choice is ×1 (before this a hand-picked ×1 was overwritten with the old speed), and it does not
        /// drop the speed again for the rest of this mini-game or menu.
        /// </summary>
        /// <returns>True when it took back a restore the hold would have made.</returns>
        internal bool NoteHandSpeed()
        {
            bool had = _held && _changed;
            _changed = false;
            return had;
        }

        /// <summary>Forgets the hold without giving anything back (the game stopped).</summary>
        internal void Reset()
        {
            _held = false;
            _changed = false;
            _quietSince = -1;
            Reason = 0;
        }

        internal static string ReasonName(int reason) => reason switch
        {
            1 => "a raw-pad loop",
            2 => "an Overdrive window",
            3 => "a booster map",
            4 => "booster magic",
            5 => "a game clock",
            6 => "a blitzball match", // off since lane B190: blitzball runs at the player's speed
            7 => "a challenge loop",
            8 => "a patrol",
            9 => "the conveyor",
            10 => "the lightning dodge",
            MenuReason => "a game menu",
            _ => "none",
        };
    }
}
