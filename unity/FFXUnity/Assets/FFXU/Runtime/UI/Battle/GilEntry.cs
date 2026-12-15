#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B374: the game's battle gil entry (windows 0x15 Spare Change/Bribe and 0x16 Pay), as the native view
    /// reads it (<c>ffxu_battle_gil_input</c>), and the taps that walk it to an amount. The game's own rules
    /// (<c>TOWaitBtlWinInputGil</c>): Left moves the cursor a place up (to the higher digit), Right a place down, both
    /// wrap; Up adds 10^digit and Down takes it away, the result held to 0..<see cref="Most"/>; Circle takes the
    /// amount, even 0, and an amount of 0 is a dismissal (Yojimbo leaves, a Bribe or Spare Change is wasted).
    /// So FFXU never confirms 0: <see cref="Confirmable"/> is false there, and the confirm the player presses is
    /// held back (<see cref="WithholdConfirm"/>).
    /// </summary>
    internal struct GilEntry
    {
        /// <summary>The words of <c>ffxu_battle_gil_input</c>, in order.</summary>
        public const int Words = 8;
        public const int WindowBribe = 0x15, WindowPay = 0x16;
        /// <summary>Keys the planner taps: the game's arrows and Confirm (DIK scan codes, as the menus tap them).</summary>
        public const int Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, Confirm = 0x1c;
        /// <summary>Most digits the game's window draws (its top digit is 0..8).</summary>
        public const int MaxPlaces = 9;

        /// <summary>The words as the export writes them; <see cref="Remaining"/> is the gil left after the amount.</summary>
        public int Window, Command, Places, Digit, Owned, Most, Amount, Remaining;

        /// <summary>Whether <paramref name="window"/> is one of the game's battle gil entries.</summary>
        public static bool IsGilWindow(int window) => window == WindowBribe || window == WindowPay;

        /// <summary>Reads the export's words (false: too short or out of the game's bounds).</summary>
        public static bool TryRead(int[]? words, out GilEntry e)
        {
            e = default;
            if (words == null || words.Length < Words) return false;
            e = new GilEntry
            {
                Window = words[0], Command = words[1], Places = words[2], Digit = words[3],
                Owned = words[4], Most = words[5], Amount = words[6], Remaining = words[7],
            };
            return e.Valid;
        }

        /// <summary>The state is one the game can show: a gil window, 1..9 places, the cursor on one, 0 ≤ amount ≤ most.</summary>
        public bool Valid => IsGilWindow(Window) && Places >= 1 && Places <= MaxPlaces && Digit >= 0 && Digit < Places
            && Most >= 0 && Amount >= 0 && Amount <= Most;

        /// <summary>Whether the amount the game holds may be confirmed: above 0 (0 dismisses).</summary>
        public bool Confirmable => Valid && Amount > 0;

        /// <summary>
        /// Whether a Confirm the player pressed must be kept from the game: a gil entry is open and holds 0 (the
        /// game would take 0, which dismisses Yojimbo or wastes the Bribe). An unreadable state is held back too.
        /// </summary>
        public static bool WithholdConfirm(bool open, in GilEntry e) => open && !e.Confirmable;

        /// <summary>The largest amount the window can hold: <see cref="Most"/>, and no more than its places draw.</summary>
        public int Cap => Math.Min(Most, Pow10(Math.Min(Places, MaxPlaces)) - 1);

        /// <summary><paramref name="target"/> held to what the window can take (0..<see cref="Cap"/>).</summary>
        public int Clamp(long target) => (int)Math.Max(0, Math.Min(target, Cap));

        /// <summary>The digit at <paramref name="place"/> (0 = ones) of <paramref name="value"/>.</summary>
        public static int DigitOf(int value, int place) => place < 0 || place >= MaxPlaces ? 0 : value / Pow10(place) % 10;

        public static int Pow10(int n)
        {
            int p = 1;
            for (int i = 0; i < n && i < 9; i++) p *= 10;
            return p;
        }

        /// <summary>
        /// The next tap that walks the game's entry to <paramref name="target"/>: the highest place that differs is
        /// fixed first (so Up and Down never carry or borrow into a place already set), the cursor taking the shorter
        /// way round; Confirm once the amount is the target and the target is above 0; 0 when nothing should be
        /// sent (the entry holds a target of 0, or an unreadable state). A walk down to 0 is allowed, never its Confirm.
        /// </summary>
        public int Next(int target)
        {
            if (!Valid) return 0;
            target = Clamp(target);
            if (Amount == target) return target > 0 ? Confirm : 0;
            // the most (or 0): Up (Down) on the top place is held there by the game, so a few taps reach it
            if (target == Cap && Cap == Most || target == 0)
            {
                int top = Places - 1;
                if (Digit != top) return CursorStep(Digit, top, Places);
                return target == 0 ? Down : Up;
            }
            int place = HighestDiff(Amount, target, Places);
            if (place < 0) return 0;
            if (place != Digit) return CursorStep(Digit, place, Places);
            return DigitOf(Amount, place) < DigitOf(target, place) ? Up : Down;
        }

        /// <summary>
        /// The amount one ▲ (<paramref name="dir"/> &gt; 0) or ▼ on the digit at <paramref name="place"/> asks for, from
        /// <paramref name="from"/> (the amount shown or a walk's target): ± 10^place, held to 0..<see cref="Cap"/>.
        /// </summary>
        public int StepTarget(int from, int place, int dir)
        {
            if (!Valid || place < 0 || place >= Places || dir == 0) return Clamp(from);
            return Clamp((long)Clamp(from) + (long)Math.Sign(dir) * Pow10(place));
        }

        /// <summary>The highest place (below <paramref name="places"/>) where the two amounts differ, or −1.</summary>
        public static int HighestDiff(int a, int b, int places)
        {
            for (int p = Math.Min(places, MaxPlaces) - 1; p >= 0; p--)
                if (DigitOf(a, p) != DigitOf(b, p)) return p;
            return -1;
        }

        /// <summary>Left (a place up) or Right (a place down), whichever reaches <paramref name="to"/> in fewer taps (the cursor wraps).</summary>
        public static int CursorStep(int from, int to, int places)
        {
            if (places < 1 || from == to) return 0;
            int up = ((to - from) % places + places) % places;
            int down = ((from - to) % places + places) % places;
            return up <= down ? Left : Right;
        }

        /// <summary>
        /// The game's own answer to one tap, for the checks (<c>TOWaitBtlWinInputGil</c>): the cursor wraps,
        /// Up/Down change 10^digit held to 0..most. Confirm and anything else leave the state as it is.
        /// </summary>
        public GilEntry Apply(int scan)
        {
            var e = this;
            switch (scan)
            {
                case Left: e.Digit = Digit + 1 >= Places ? 0 : Digit + 1; break;
                case Right: e.Digit = Digit == 0 ? Places - 1 : Digit - 1; break;
                case Up: e.Amount = (int)Math.Min((long)Amount + Pow10(Digit), Most); break;
                case Down: e.Amount = Math.Max(Amount - Pow10(Digit), 0); break;
            }
            return e;
        }

        /// <summary>The amount's digits, highest first, <see cref="Places"/> of them, zero-padded (for the panel).</summary>
        public void Digits(Span<int> into)
        {
            for (int i = 0; i < into.Length; i++) into[i] = DigitOf(Amount, Places - 1 - i);
        }
    }
}
