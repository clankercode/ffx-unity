#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B519 (ko-body-stays): the rules for a KO'd body that lies on the field while an aeon is out, as pure
    /// functions. The game hides the whole party for an aeon and fades it back in after (logged: hidden 0x12 and alpha
    /// 0 on Omega, the party's "shown on the field" flags off and the aeon's on; at the dismissal alpha 0.13 to 1 over
    /// 8 updates). A body lying on the field is an object on the field, not a member sent off: it stays in view and
    /// opaque through both. A member the game takes off the field with no aeon (Change, Escape) is the game's to hide.
    /// </summary>
    internal static class KoBodyDraw
    {
        /// <summary>
        /// Game updates after the last sign of an aeon that a body is still held: between the aeon's row going and the
        /// party's coming back (the game shows the party again with its fade-in).
        /// </summary>
        public const uint HandOffGrace = 15;
        /// <summary>The hardest kick a runner gives (game units a second; a fighter is about 18 tall).</summary>
        public const float MostKick = 22f;
        /// <summary>A runner kicks with this share of its own speed.</summary>
        public const float KickShare = .35f;
        /// <summary>The kick's lift against its push along the run: a little lift, not a launch.</summary>
        public const float KickLift = .35f;
        /// <summary>Game seconds before the same body can be kicked again (one kick a pass, not one a contact).</summary>
        public const float KickCooldown = .6f;

        /// <summary>
        /// Whether the director keeps a lying body in view this update, whatever the game does with the fighter's own
        /// drawing: while its member is on the field (<paramref name="onField"/>: the battler's own flag), while an aeon
        /// is out (<paramref name="aeonNow"/>), and for <see cref="HandOffGrace"/> updates after the aeon was last seen.
        /// </summary>
        internal static bool Held(bool onField, bool aeonNow, uint updatesSinceAeon) =>
            onField || aeonNow || updatesSinceAeon <= HandOffGrace;

        /// <summary>
        /// One update of one lying body's hold (stub: today's rule, <see cref="Held"/> with its own count of updates).
        /// </summary>
        internal static bool Hold(bool onField, bool aeonNow, ref KoBodyHold hold)
        {
            if (aeonNow) { hold.Seen = true; hold.Since = 0; }
            else if (hold.Seen && hold.Since < uint.MaxValue) hold.Since++;
            hold.Held = Held(onField, aeonNow, hold.Seen ? hold.Since : uint.MaxValue);
            return hold.Held;
        }

        /// <summary>
        /// How opaque a body is drawn: <paramref name="game"/> the game's actor alpha, <paramref name="vfx"/> the game's
        /// own dissolve of it (1 none), <paramref name="forced"/> a fallback death fade (-1 none). A held body ignores the
        /// game's alpha (the party's fade for an aeon) and keeps the other two; one not held takes the lowest of all.
        /// </summary>
        internal static float Opacity(bool held, float game, float vfx, float forced)
        {
            float o = held ? vfx : Mathf.Min(game, vfx);
            if (forced >= 0f) o = Mathf.Min(o, forced);
            return Mathf.Clamp01(o);
        }

        /// <summary>
        /// The velocity change a character running at <paramref name="runnerVelocity"/> (units a second) gives a lying
        /// body it runs into: along its run with a little lift, a share of its speed and at most <see cref="MostKick"/>.
        /// None from a walker (under <see cref="RagdollDirector.RunningSpeed"/>), within <see cref="KickCooldown"/> of
        /// the last kick (<paramref name="sinceLastKick"/>, game seconds) or from a speed that is not a number.
        /// </summary>
        internal static Vector3 Kick(Vector3 runnerVelocity, float sinceLastKick)
        {
            var flat = new Vector3(runnerVelocity.x, 0f, runnerVelocity.z);
            float speed = flat.magnitude;
            if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < RagdollDirector.RunningSpeed) return Vector3.zero;
            if (!(sinceLastKick >= KickCooldown)) return Vector3.zero;
            var way = flat / speed;
            return (way + Vector3.up * KickLift).normalized * Mathf.Min(speed * KickShare, MostKick);
        }

        /// <summary>
        /// Whether a character that moved from <paramref name="from"/> to <paramref name="to"/> this update passed within
        /// <paramref name="reach"/> of <paramref name="point"/>, on the ground (heights left out).
        /// </summary>
        internal static bool PassesNear(Vector3 from, Vector3 to, Vector3 point, float reach)
        {
            var a = new Vector2(from.x, from.z);
            var b = new Vector2(to.x, to.z);
            var p = new Vector2(point.x, point.z);
            var ab = b - a;
            float len = ab.sqrMagnitude;
            float t = len > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0f;
            float d = (a + ab * t - p).sqrMagnitude;
            return !float.IsNaN(d) && d <= reach * reach;
        }

        /// <summary>
        /// Whether a new damage number pushes the bodies near its target (a direct hit on a body aside): any of an
        /// aeon's, one of 1000 and more, or any hit on the aeon (<paramref name="onAeon"/>: it stands where the party
        /// stood, by the bodies).
        /// </summary>
        internal static bool Splashes(bool aeonActs, int value, bool onAeon) => aeonActs || onAeon || value >= 1000;
    }

    /// <summary>Lane B519: one lying body's hold from update to update (<see cref="KoBodyDraw.Hold"/>).</summary>
    internal struct KoBodyHold
    {
        /// <summary>Whether the body was held last update.</summary>
        public bool Held;
        public bool Seen;
        public uint Since;
    }
}
