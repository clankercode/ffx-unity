// FFXU (lane mp-scene-actors): a leader who is not drawn only because a mod hides him (API 69) is still the leader.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime
{
    /// <summary>
    /// A mod that walks as somebody of the room hides the player's own character. He still walks: the game goes on with his
    /// steps and his pose, and only his picture is missing. What asks "is the leader drawn" to learn whether this is the
    /// player's field at all (the own cameras, <see cref="SceneHold"/>) takes him as if he were. The game's own hides
    /// count as ever: the native side says "by a mod" only for a leader the game itself would show.
    /// </summary>
    internal static class LeaderVeil
    {
        /// <summary>The hide byte's bit of the event scripts (<c>Ch_SetHideEvent</c>), which the native side sets for a mod.</summary>
        internal const byte EventHideBit = 0x01;
        /// <summary>Updates the answer outlasts the native side's: it says "shown" at once, the picture a moment later.</summary>
        internal const uint Tail = 3;
        /// <summary>How far from its place a character's body is when a script lifts it out of the picture
        /// (<c>ChrSetOffset</c>, 50 units for a recorded sphere's walker): half of that.</summary>
        private const float Lifted = 25;

        private static bool _on;
        private static uint _last;

        /// <summary>Whether a mod hides the leader of the picture <paramref name="s"/> (once a frame).</summary>
        internal static bool Tick(Snapshot? s, bool byMod)
        {
            if (s == null) { Clear(); return false; }
            if (byMod) { _on = true; _last = s.Update; }
            else if (_on && unchecked(s.Update - _last) > Tail) _on = false; // (another game's updates begin anew: far off)
            return _on;
        }

        internal static void Clear() => _on = false;

        /// <summary>Not drawn for the event bit alone (the game's camera may have culled him beside it), with a body that is
        /// there and moves.</summary>
        internal static bool Hides(Actor a) =>
            (a.Hidden & EventHideBit) != 0 && (a.Hidden & ~(EventHideBit | GameStateView.CameraHideBits)) == 0
            && (a.Flags2 & GameStateView.Purged) == 0 && a.Alpha > 0 && a.Bones.Count > 0 && !GameStateView.ZeroSize(a.World);

        /// <summary>Whether a leader hidden like that stands in the room, not lifted out of the picture by a script.</summary>
        internal static bool LeaderStands(List<Actor> actors)
        {
            for (int i = 0; i < actors.Count; i++)
                if (actors[i].Player && Hides(actors[i]) && Math.Abs(actors[i].World[13] - actors[i].Position.y) < Lifted) return true;
            return false;
        }
    }
}
