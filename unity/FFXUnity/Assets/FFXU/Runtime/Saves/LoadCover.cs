#nullable enable

namespace FFXU.Runtime.Saves
{
    /// <summary>
    /// The loading cover for a load (lane B148; the B95 rule "from the press to the loaded room's first picture"): up
    /// from the press, through a battle being left or a map change waited out, until the loaded room is shown. Pure
    /// (the caller passes the clock and what the game and the world show): testable.
    /// </summary>
    internal sealed class LoadCoverRule
    {
        /// <summary>The most a load may hold the cover before it is let go (the press to the load being queued, then
        /// the queue to the room shown; B95's own room hold is 15 s).</summary>
        internal const double AskLimit = 35, RoomLimit = 20;
        private enum State { Idle, Asked, Queued }
        private State _state;
        private double _since;
        private string? _levelAtQueue;
        private long _lastEventFrame = -1;
        private bool _sawChange;
        private bool _leaving;

        /// <summary>A load was pressed (its file is read, a battle may be left first).</summary>
        internal bool Asked => _state == State.Asked;
        internal bool Active => _state != State.Idle;
        /// <summary>The load leaves a battle or a scene: the cover shows at once (no quick room-change grace).</summary>
        internal bool Immediate { get; private set; }
        /// <summary>Lane B148/B279: fade the old battle or scene's mix only while abandoning it, never on a normal
        /// Title/field load and never once the loaded room's map change has begun.</summary>
        internal bool DuckAudio => _state != State.Idle && _leaving && !_sawChange;

        internal void Begin(double now, bool immediate = false) { _state = State.Asked; _since = now; _sawChange = false; Immediate = immediate; _leaving = immediate; }
        /// <summary>The load turned out to leave a battle or a scene (its route is known once its file is read).</summary>
        internal void Leaving() { if (_state != State.Idle) { Immediate = true; _leaving = true; } }
        /// <summary>The load was refused or failed: nothing changes on screen, the cover goes.</summary>
        internal void Fail() { _state = State.Idle; Immediate = false; _leaving = false; }
        /// <summary>The game took the load: the cover stays opaque until the room it jumps to is shown.</summary>
        internal void Queued(double now) { _state = State.Queued; _since = now; _levelAtQueue = null; _lastEventFrame = -1; _sawChange = false; Immediate = true; }

        /// <summary>
        /// Whether the cover holds on this frame. <paramref name="level"/>: the game's room; <paramref name="shown"/>:
        /// the room the world shows; <paramref name="mapChange"/>: a map jump is under way; <paramref name="roomHeld"/>:
        /// B95's room-load hold still holds the game; <paramref name="eventFrame"/>: the running event's frame count, which
        /// starts again when the loaded map's event starts (a load into the room it leaves changes no level).
        /// </summary>
        internal bool Holding(double now, string level, string shown, bool mapChange, bool roomHeld, long eventFrame)
        {
            switch (_state)
            {
                case State.Asked:
                    if (now - _since <= AskLimit) return true;
                    _state = State.Idle; Immediate = false; _leaving = false; return false;
                case State.Queued:
                    _levelAtQueue ??= level; // the room the load leaves (the first frame after the game took it)
                    if (mapChange || level != _levelAtQueue || _lastEventFrame >= 0 && eventFrame < _lastEventFrame) _sawChange = true;
                    _lastEventFrame = eventFrame;
                    bool done = _sawChange && !mapChange && level == shown && !roomHeld;
                    if (done || now - _since > RoomLimit) { _state = State.Idle; Immediate = false; _leaving = false; return false; }
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>The one cover every load shares (the Saves page, the title, the developer save).</summary>
    internal static class LoadCover
    {
        internal static readonly LoadCoverRule Rule = new();
        private static double Now => UnityEngine.Time.realtimeSinceStartupAsDouble;
        /// <summary>Lane B434: what the load waits on, for the loading screen's title ("" while nothing to say).</summary>
        internal static string Note { get; set; } = "";
        /// <summary>Lane B434 review: Cancel can still stay (the title says so only then).</summary>
        internal static bool CanCancel { get; set; } = true;
        internal static void Begin(bool immediate = false) { Note = ""; CanCancel = true; Rule.Begin(Now, immediate); }
        internal static void Leaving() => Rule.Leaving();
        internal static void Fail() { Note = ""; Rule.Fail(); }
        internal static void Queued() { Note = ""; Rule.Queued(Now); }
    }
}
