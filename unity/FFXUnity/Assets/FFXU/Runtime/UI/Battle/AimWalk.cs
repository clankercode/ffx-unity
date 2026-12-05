#nullable enable
using System;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28: walks the game's target cursor to one battler with the game's own Left/Right (Up and Down swap the
    /// side in its target window), reading the cursor back after each tap, then sends Confirm there when asked. A body
    /// under the mouse, a turn row and a target mark all aim through it.
    /// <para>One tap at a time: the next waits until the game has had <see cref="Settle"/> updates to take the last one,
    /// even when the battler asked for changes in between (a new aim planned from a cursor the tap in flight is still
    /// moving would overshoot). A tap that moved nothing is the side's end: the walk turns back once. It gives up after
    /// two passes along the side or <see cref="GiveUp"/> seconds, when the pick closes or the battler leaves its list, and
    /// after a Confirm it takes no aim for <see cref="ConfirmGap"/> seconds (a double click confirms once).</para>
    /// </summary>
    internal sealed class AimWalk
    {
        internal const double GiveUp = 3, ConfirmGap = .5;
        internal const int Settle = 5;
        /// <summary>The battler being walked to, -1 none.</summary>
        internal int Want { get; private set; } = -1;
        private bool _confirm, _waiting;
        private int _taps, _last = -1, _key = CommandList.Right;
        private uint _sentAt;
        private double _since, _confirmedAt = double.NegativeInfinity;

        /// <summary>Aims at <paramref name="actor"/>; with <paramref name="confirm"/>, confirms on arrival.</summary>
        internal void Aim(int actor, bool confirm, double now)
        {
            if (actor < 0 || now - _confirmedAt < ConfirmGap) return;
            if (Want == actor && (_confirm || !confirm)) return;
            if (Want != actor) { _taps = 0; _last = -1; _key = CommandList.Right; }
            Want = actor; _confirm |= confirm; _since = now;
        }

        /// <summary>Drops the walk (a key or pad press of the player's, the Esc menu). A tap already sent still settles.</summary>
        internal void Cancel() { Want = -1; _confirm = false; }

        /// <summary>
        /// One frame: the key to tap now (0 none). <paramref name="picking"/>: the game's target pick is open;
        /// <paramref name="character"/> and <paramref name="count"/>: its cursor and its side's length;
        /// <paramref name="listed"/>: the battler asked for is still one the pick can take; <paramref name="update"/>: the
        /// game's update the snapshot is from.
        /// </summary>
        internal int Tick(bool picking, int character, int count, bool listed, uint update, double now)
        {
            if (Want < 0) return 0;
            if (!picking || !listed || now - _since > GiveUp) { Cancel(); return 0; }
            if (_waiting && unchecked(update - _sentAt) < Settle) return 0;
            _waiting = false;
            if (character == Want)
            {
                bool confirm = _confirm;
                Cancel();
                if (!confirm) return 0;
                _confirmedAt = now;
                return CommandList.Confirm;
            }
            if (_taps > 0 && character == _last && _key == CommandList.Right) _key = CommandList.Left;
            if (_taps > 2 * Math.Max(1, count) + 1) { Cancel(); return 0; }
            _last = character; _taps++; _sentAt = update; _waiting = true;
            return _key;
        }
    }
}
