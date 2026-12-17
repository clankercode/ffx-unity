#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B519 (ko-body-stays): the rules for a KO'd body that lies on the field while an aeon is out, as pure
    /// functions. Whether the body is held in view, how opaque it is drawn, the kick a running character gives it, and
    /// which hits push it.
    /// </summary>
    internal static class KoBodyDraw
    {
        /// <summary>Game updates after the last sign of an aeon that the body is still held (the party coming back).</summary>
        public const uint HandOffGrace = 15;
        /// <summary>The hardest kick a runner gives (game units a second; a fighter is about 18 tall).</summary>
        public const float MostKick = 22f;

        /// <summary>
        /// Whether the director keeps a lying body in view this update, whatever the game does with the fighter's own
        /// drawing. Today: always.
        /// </summary>
        internal static bool Held(bool onField, bool aeonNow, uint updatesSinceAeon) => true;

        /// <summary>
        /// How opaque a body is drawn: <paramref name="game"/> the game's actor alpha, <paramref name="vfx"/> the game's
        /// own dissolve (1 none), <paramref name="forced"/> a fallback death fade (-1 none). Today: the lowest of them.
        /// </summary>
        internal static float Opacity(bool held, float game, float vfx, float forced)
        {
            float o = Mathf.Min(game, vfx);
            if (forced >= 0f) o = Mathf.Min(o, forced);
            return o;
        }

        /// <summary>The velocity change a running character gives a lying body it runs into. Today: none.</summary>
        internal static Vector3 Kick(Vector3 runnerVelocity, float sinceLastKick) => Vector3.zero;

        /// <summary>Whether a new damage number pushes the bodies near its target (not counting a direct hit on a body). Today: an aeon's hit, or 1000 and more.</summary>
        internal static bool Splashes(bool aeonActs, int value, bool onAeon) => aeonActs || value >= 1000;
    }
}
