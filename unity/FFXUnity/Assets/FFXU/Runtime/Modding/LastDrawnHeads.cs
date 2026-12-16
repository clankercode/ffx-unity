// FFXU (lane B452, capture-count): where each battler was last drawn, kept for a moment after it leaves the screen.
using System;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B452: each battler's last drawn place, kept for <see cref="GraceSeconds"/> after it leaves the screen. A
    /// fiend that dies while one long frame runs (the hit's sound banks load) is gone from the battler list by the next
    /// frame, and a float word asked over it then has nothing to float over: within the grace it starts where the fiend
    /// was last drawn. The runtime forgets every place when a battle begins or the room changes (battler numbers start
    /// over; a battle that ends keeps them, lane B478). A place belongs to the battler drawn there: it is not given
    /// to a fiend of another kind listed under the same number since (the review of lane B452 found a word for such
    /// a fiend starting where the last one stood).
    /// Fixed storage: nothing is allocated after it is made. Public for the EditMode tests: the modding assembly
    /// shares no internals with them.
    /// </summary>
    public sealed class LastDrawnHeads
    {
        /// <summary>How long after a battler leaves the screen a word over it still starts where it was last drawn.</summary>
        public const double GraceSeconds = 1.0;

        private struct Entry
        {
            public bool Valid;
            /// <summary>When its battler was last drawn (real time since start-up, with hitches taken out: <c>HitchFreeClock</c>).</summary>
            public double At;
            /// <summary>The kind of fiend drawn there (<see cref="ModBattler.MonsterId"/>): 0 for a party member or an aeon, or when no kind was read.</summary>
            public int MonsterId;
            public ModRuntime.SmoothHeadCache Head;
        }

        private readonly Entry[] _entries = new Entry[OverheadAnchorSmoother.MaxBattlers];

        /// <summary>
        /// Battler <paramref name="battler"/>, a fiend of kind <paramref name="monsterId"/> (0: none read, a party
        /// member or an aeon), was drawn at <paramref name="now"/> at <paramref name="head"/>. A number with no slot
        /// is ignored.
        /// </summary>
        public void Remember(int battler, double now, in ModRuntime.SmoothHeadCache head, int monsterId)
        {
            if ((uint)battler >= (uint)_entries.Length) return;
            ref var e = ref _entries[battler];
            e.Valid = true;
            e.At = now;
            e.MonsterId = monsterId;
            e.Head = head;
        }

        /// <summary>
        /// Where <paramref name="battler"/> was last drawn, when that was no more than <see cref="GraceSeconds"/>
        /// before <paramref name="now"/> and the battler there is still the one that was drawn: false when it was
        /// drawn longer ago, never, or when a fiend of another kind is listed under the number since. Both kinds are
        /// compared only when both were read (<see cref="ModBattler.MonsterId"/>; 0: none listed there, a party member
        /// or an aeon, or none read), so the place still answers when nothing is listed, as it does for a dying fiend.
        /// </summary>
        public bool TryGet(int battler, double now, int listedMonsterId, out ModRuntime.SmoothHeadCache head)
        {
            if ((uint)battler < (uint)_entries.Length)
            {
                ref var e = ref _entries[battler];
                if (e.Valid && now - e.At <= GraceSeconds && !AnotherKind(e.MonsterId, listedMonsterId))
                {
                    head = e.Head;
                    return true;
                }
            }
            head = default;
            return false;
        }

        /// <summary>
        /// The two kinds say the fiend listed now is not the one that was drawn: both were read, and they differ. Two
        /// fiends of one kind cannot be told apart by it (lane B452 review: a known limit).
        /// </summary>
        private static bool AnotherKind(int drawn, int listed) => drawn != 0 && listed != 0 && drawn != listed;

        /// <summary>How long ago <paramref name="battler"/> was last drawn (NaN: never), for the live check's log line.</summary>
        public double Age(int battler, double now) =>
            (uint)battler < (uint)_entries.Length && _entries[battler].Valid ? now - _entries[battler].At : double.NaN;

        /// <summary>Forgets every place (a battle began, or the room changed).</summary>
        public void Clear() => Array.Clear(_entries, 0, _entries.Length);
    }
}
