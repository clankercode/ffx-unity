#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28: walks the game's target cursor to one battler with the game's own keys, reading the cursor back after
    /// each tap, then sends Confirm there when asked. A body under the mouse, a turn row and a target mark all aim
    /// through it.
    /// <para>Lane B49: which keys walk the side and which swap it is the battle's (<see cref="Keys"/>): the game's
    /// <c>TOBtlGetTargetPad</c> takes them from <c>g_BtlPadOrientation</c>, which the battle's script sets with its
    /// camera. A battler on the other side is reached by one tap of the swap key first (when the window lets the side
    /// swap), then the walk. A side change the walk didn't ask for stops it, and it plans again from where the cursor
    /// is; with the layout not known it takes the other layout from then on.</para>
    /// <para>One tap at a time: the next waits until the game has had <see cref="Settle"/> updates to take the last one,
    /// even when the battler asked for changes in between (a new aim planned from a cursor the tap in flight is still
    /// moving would overshoot). A tap that moved nothing is the side's end: the walk turns back once. It gives up after
    /// two passes along the side or <see cref="GiveUp"/> seconds, after two side swaps, when the pick closes or the
    /// battler can't be picked any more, and after a Confirm it takes no aim for <see cref="ConfirmGap"/> seconds (a
    /// double click confirms once).</para>
    /// </summary>
    internal sealed class AimWalk
    {
        internal const double GiveUp = 3, ConfirmGap = .5, ConfirmLockGiveUp = 1.5;
        internal const int Settle = 5, Swaps = 2;
        internal const uint ConfirmLockUpdates = 30;
        /// <summary>The battler being walked to, -1 none.</summary>
        internal int Want { get; private set; } = -1;
        /// <summary>
        /// Lane B85 (part 1): latched true from a confirming click until the target pick closes or the action starts
        /// (<see cref="PickClosed"/>) or the player overrides with keyboard/gamepad (<see cref="Cancel"/>). While true,
        /// no hover, click, target list or CTB aim is sent to the game so moving the mouse cannot redirect the action.
        /// </summary>
        internal bool ConfirmLocked { get; private set; }
        private bool _confirm, _waiting, _swapTap, _backward;
        private int _taps, _last = -1, _swaps, _sideAt = -1;
        /// <summary>The layout learnt from an unexpected swap while the game's was not known (-1 none).</summary>
        private int _learnt = -1;
        private uint _sentAt, _confirmedUpdate;
        private double _since, _confirmedAt = double.NegativeInfinity;

        /// <summary>
        /// The keys of a layout (<c>MsBattleCursorType</c>, the frame table of <c>TOBtlGetTargetPad</c>: back, forward,
        /// then the two that swap the side). 0: Up back, Down forward; 1: Down back, Up forward; 2: Right back, Left
        /// forward; 3: Left back, Right forward. Another value (not known) walks with Left/Right as B28 did.
        /// </summary>
        internal static (int Forward, int Back, int Swap) Keys(int cursorType) => cursorType switch
        {
            0 => (CommandList.Down, CommandList.Up, CommandList.Right),
            1 => (CommandList.Up, CommandList.Down, CommandList.Right),
            2 => (CommandList.Left, CommandList.Right, CommandList.Down),
            3 => (CommandList.Right, CommandList.Left, CommandList.Down),
            _ => (CommandList.Right, CommandList.Left, CommandList.Down),
        };

        /// <summary>Whether Up and Down walk the side in a layout (else Left and Right do).</summary>
        internal static bool WalksUpDown(int cursorType) => cursorType == 0 || cursorType == 1;

        /// <summary>
        /// The game's side of a battler while <paramref name="acting"/> picks its target: 1 the monsters' (0x14 on), 0 the
        /// party's. In a duel 1 is the other team of whoever picks, so the same battler is on side 1 for one team and on
        /// side 0 for the other (<see cref="BattleSides"/>).
        /// </summary>
        internal static int SideOf(int actor, int acting = -1) => BattleSides.IsFoeOfActor(actor, acting) ? 1 : 0;

        /// <summary>Aims at <paramref name="actor"/>; with <paramref name="confirm"/>, confirms on arrival and locks aiming until the pick closes.</summary>
        internal void Aim(int actor, bool confirm, double now)
        {
            _walk.Begin(); // lane B476: one move of the player's
            if (actor < 0 || ConfirmLocked || now - _confirmedAt < ConfirmGap) return;
            if (Want == actor && (_confirm || !confirm)) return;
            // a click commits: a pointer passing over another battler while the click's walk runs doesn't take it
            // over (it would confirm the one passed over)
            if (Want >= 0 && _confirm && !confirm) return;
            if (Want != actor) { Replan(); _swaps = 0; _confirm = false; _walk.Begin(); } // lane B476: a new walk
            Want = actor; _confirm |= confirm; _since = now;
            if (_confirm) ConfirmLocked = true;
        }

        /// <summary>Locks aiming after a whole-side Confirm sent outside <see cref="Tick"/> until <see cref="PickClosed"/>.</summary>
        internal void LockConfirm(double now, uint update = 0)
        {
            Want = -1;
            _confirm = false;
            ConfirmLocked = true;
            _confirmedAt = now;
            _confirmedUpdate = update;
        }

        /// <summary>Drops the walk (a key or pad press of the player's, the Esc menu). A tap already sent still settles.</summary>
        internal void Cancel() { Want = -1; _confirm = false; ConfirmLocked = false; }

        /// <summary>
        /// The game's pick is shut (call it every frame it is, walking or not): a tap in flight ends with it, so the
        /// next pick, which opens where the game says, isn't read as a side change that tap made, and the confirm lock
        /// clears for the next turn.
        /// </summary>
        internal void PickClosed() { _waiting = false; _swapTap = false; _sideAt = -1; Want = -1; _confirm = false; ConfirmLocked = false; }

        private void Replan() { _taps = 0; _last = -1; _backward = false; }

        private CursorWalk _walk; // lane B476: this aim's walk of the game's cursor

        /// <summary>
        /// One frame: the key to tap now (0 none). <paramref name="picking"/>: the game's target pick is open;
        /// <paramref name="character"/>, <paramref name="count"/> and <paramref name="side"/>: its cursor, its side's
        /// length and that side (1 the monsters'); <paramref name="mask"/>: the battlers aimed at (a whole side's command
        /// arrives once its mask holds the battler); <paramref name="switchable"/>: the side can be swapped;
        /// <paramref name="listed"/>: the battler asked for is still one the pick can take (on either side);
        /// <paramref name="cursorType"/>: the battle's layout (-1 not known); <paramref name="update"/>: the game's
        /// update the snapshot is from; <paramref name="acting"/>: the battler whose pick it is (-1 not known).
        /// </summary>
        internal int Tick(bool picking, int character, int count, int side, uint mask, bool switchable, bool listed,
            int cursorType, uint update, double now, int acting = -1) =>
            Tick(picking, character, count, side, mask, switchable, listed, cursorType, update, now, out _, acting);

        /// <summary>Lane B476: <paramref name="quiet"/> is true when the key is an extra tap of the walk (a cursor move
        /// the game's cursor sound is not started for: one walk, one move of the player's, one sound).</summary>
        internal int Tick(bool picking, int character, int count, int side, uint mask, bool switchable, bool listed,
            int cursorType, uint update, double now, out bool quiet, int acting = -1)
        {
            quiet = false;
            if (!picking) PickClosed();
            if (Want < 0)
            {
                if (ConfirmLocked && now - _confirmedAt > ConfirmLockGiveUp && unchecked(update - _confirmedUpdate) >= ConfirmLockUpdates)
                    ConfirmLocked = false;
                return 0;
            }
            if (!picking || !listed || now - _since > GiveUp) { Cancel(); return 0; }
            _walk.Observe(character, side); // lane B476
            if (_waiting && unchecked(update - _sentAt) < Settle) return 0;
            if (_waiting && _sideAt >= 0 && side != _sideAt)
            {
                // the last tap changed the side. Asked for (a swap tap): walk the new side from its start. Not asked
                // for: a walk key swaps here, so the layout is the other one; plan again from where the cursor is.
                if (!_swapTap && cursorType < 0) _learnt = WalksUpDown(Layout(cursorType)) ? 2 : 0;
                Replan();
                if (!_swapTap) _swaps++;
            }
            bool swapped = _waiting && _swapTap;
            _waiting = false; _swapTap = false;
            int layout = Layout(cursorType);
            var keys = Keys(layout);
            bool inMask = Want < 32 && (mask & 1u << Want) != 0;
            bool whole = inMask && ((mask & (mask - 1)) != 0 || character < 0 || character >= 28);
            if (character == Want || whole)
            {
                bool confirm = _confirm;
                Want = -1; _confirm = false;
                if (!confirm) return 0;
                ConfirmLocked = true;
                _confirmedAt = now;
                _confirmedUpdate = update;
                return CommandList.Confirm;
            }
            if (SideOf(Want, acting) != side)
            {
                // a swap that didn't take (the other side's list is empty), no swap allowed, or too many swaps: stop
                if (swapped || !switchable || _swaps >= Swaps) { Cancel(); return 0; }
                _swaps++;
                return Tap(keys.Swap, side, update, swap: true, out quiet);
            }
            if (_taps > 0 && character == _last && !_backward) _backward = true;
            if (_taps > 2 * Math.Max(1, count) + 1) { Cancel(); return 0; }
            _last = character; _taps++;
            return Tap(_backward ? keys.Back : keys.Forward, side, update, swap: false, out quiet);
        }

        private int Layout(int cursorType) => cursorType >= 0 ? cursorType : _learnt >= 0 ? _learnt : -1;

        private int Tap(int key, int side, uint update, bool swap, out bool quiet)
        {
            _sentAt = update; _waiting = true; _sideAt = side; _swapTap = swap;
            quiet = _walk.Quiet(!swap && CursorWalk.MovesCursor(key)); // a side swap is not a cursor move
            return key;
        }

    }
}
