// FFXU (lane B452, capture-count): where each battler was last drawn, kept for a moment after it leaves the screen.
using System;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B452: each battler's last drawn place, kept for <see cref="GraceSeconds"/> after it leaves the screen. A
    /// fiend that dies while one long frame runs (the hit's sound banks load) is gone from the battler list by the next
    /// frame, and a float word asked over it then has nothing to float over: within the grace it starts where the fiend
    /// was last drawn. The runtime forgets every place when the battle or the room changes (battler numbers start
    /// over). Fixed storage: nothing is allocated after it is made. Public for the EditMode tests: the modding
    /// assembly shares no internals with them.
    /// </summary>
    public sealed class LastDrawnHeads
    {
        /// <summary>How long after a battler leaves the screen a word over it still starts where it was last drawn.</summary>
        public const double GraceSeconds = 1.0;

        private struct Entry
        {
            public bool Valid;
            /// <summary>When its battler was last drawn (real time since start-up).</summary>
            public double At;
            public ModRuntime.SmoothHeadCache Head;
        }

        private readonly Entry[] _entries = new Entry[OverheadAnchorSmoother.MaxBattlers];

        /// <summary>
        /// Battler <paramref name="battler"/> was drawn at <paramref name="now"/> at <paramref name="head"/>. A number
        /// with no slot is ignored.
        /// </summary>
        public void Remember(int battler, double now, in ModRuntime.SmoothHeadCache head)
        {
            if ((uint)battler >= (uint)_entries.Length) return;
            ref var e = ref _entries[battler];
            e.Valid = true;
            e.At = now;
            e.Head = head;
        }

        /// <summary>
        /// Where <paramref name="battler"/> was last drawn, when that was no more than <see cref="GraceSeconds"/>
        /// before <paramref name="now"/>. False when it was drawn longer ago, or never.
        /// </summary>
        public bool TryGet(int battler, double now, out ModRuntime.SmoothHeadCache head)
        {
            if ((uint)battler < (uint)_entries.Length)
            {
                ref var e = ref _entries[battler];
                if (e.Valid && now - e.At <= GraceSeconds)
                {
                    head = e.Head;
                    return true;
                }
            }
            head = default;
            return false;
        }

        /// <summary>How long ago <paramref name="battler"/> was last drawn (NaN: never), for the live check's log line.</summary>
        public double Age(int battler, double now) =>
            (uint)battler < (uint)_entries.Length && _entries[battler].Valid ? now - _entries[battler].At : double.NaN;

        /// <summary>Forgets every place (the battle or the room changed).</summary>
        public void Clear() => Array.Clear(_entries, 0, _entries.Length);
    }
}
