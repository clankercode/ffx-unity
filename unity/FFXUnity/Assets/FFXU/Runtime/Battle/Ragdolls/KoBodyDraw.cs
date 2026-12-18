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
        /// Game updates around a member leaving the field within which another coming on counts as its Change (the game
        /// may bring the incoming one on a little before; a summon or another Change takes a turn and its animation).
        /// </summary>
        public const uint ChangeSlack = 8;
        /// <summary>The hardest kick a runner gives (game units a second; a fighter is about 18 tall).</summary>
        public const float MostKick = 22f;
        /// <summary>A runner kicks with this share of its own speed.</summary>
        public const float KickShare = .35f;
        /// <summary>The kick's lift against its push along the run: a little lift, not a launch.</summary>
        public const float KickLift = .35f;
        /// <summary>Game seconds before the same body can be kicked again (one kick a pass, not one a contact).</summary>
        public const float KickCooldown = .6f;

        /// <summary>
        /// One update of one lying body's hold (each body its own <paramref name="hold"/>): whether the director keeps it
        /// in view and opaque, whatever the game does with the fighter's own drawing. Held while its member is on the field
        /// (<paramref name="onField"/>: the battler's own flag). An aeon showing (<paramref name="aeonNow"/>) keeps the
        /// body for that aeon unless someone came onto the field for its member while it was off with no aeon out
        /// (<paramref name="cameIn"/>: another party member came on within <see cref="ChangeSlack"/> updates; a Change). How long before the aeon the
        /// game took the party off does not matter. A kept body is held while the party is off the field, however long it
        /// takes to come back (an aeon KO'd, dismissed or leaving on its own), until the member is on the field again with
        /// no aeon out. A member changed out is the game's to hide, a later summon too.
        /// </summary>
        internal static bool Hold(bool onField, bool aeonNow, bool cameIn, ref KoBodyHold hold)
        {
            if (onField) { hold.Off = 0; hold.Replaced = false; }
            else
            {
                if (hold.Off < uint.MaxValue) hold.Off++;
                if (cameIn && !aeonNow && !hold.Kept) hold.Replaced = true;
            }
            if (aeonNow && !hold.Replaced) hold.Kept = true;
            else if (onField && !aeonNow) hold.Kept = false;
            hold.Held = onField || hold.Kept;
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
        /// <summary>Kept for an aeon: held while the party is off the field, until the member is on it again with no aeon out.</summary>
        public bool Kept;
        /// <summary>Updates its member has been off the field (0 while on it).</summary>
        public uint Off;
        /// <summary>Someone came onto the field for its member while it was off with no aeon out (a Change).</summary>
        public bool Replaced;
    }
}
