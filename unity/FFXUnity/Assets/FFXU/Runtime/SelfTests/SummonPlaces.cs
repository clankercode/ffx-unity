#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B576 (battle-leftovers): the pose check's summon places. An aeon whose battle place the stage's table
    /// lacks stood at the stage's origin (Sanctuary Keeper: the Magus Sisters about 1600 units from the party), and
    /// the summoner's exit walk headed there ("Yuna runs away forever", report mtgz08). Positions are the snapshot's
    /// field-space ones (game units); distances are flat (x, z).
    /// </summary>
    internal static class SummonPlaces
    {
        /// <summary>Yuna's party battler index.</summary>
        public const int Yuna = 1;

        /// <summary>
        /// How far from the party's centre an aeon may stand, and how far Yuna may walk from her spot: a stage's aeon
        /// spots are tens of units from the party's (Keeper: about 30), the origin there about 1600.
        /// </summary>
        public const float Reach = 400f;

        /// <summary>How near her own spot Yuna must be once the party's window is back.</summary>
        public const float Home = 40f;

        /// <summary>
        /// The aeons' own bodies: the ten models the game keeps under <c>chr/sum</c> for them, s001-s004 and s006-s011
        /// (Ifrit is s002, the Sisters s009-s011). s005 and s012 are not there, and s013-s031 are the other summon
        /// models (the Sisters' entrance pieces s026-s028 among them): kind-3 actors too, standing where the summon
        /// puts them (often the origin), not on an aeon's place.
        /// </summary>
        public static bool IsAeonId(int id) => id is >= 0x3001 and <= 0x3004 or >= 0x3006 and <= 0x300b;

        /// <summary>True for an aeon's own body actor, drawn or not.</summary>
        public static bool IsAeon(Actor a) => a.Kind == 3 && IsAeonId(a.Id);

        public static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        /// <summary>The centre of the drawn party members, or null when none is drawn.</summary>
        public static Vector3? PartyCentre(Snapshot s)
        {
            var sum = Vector3.zero;
            int n = 0;
            foreach (var a in s.Actors)
                if (a.Kind == 0 && GameStateView.Drawn(a)) { sum += a.Position; n++; }
            return n == 0 ? null : sum / n;
        }

        /// <summary>True when every place is within <see cref="Reach"/> of <paramref name="centre"/> (and there is one).</summary>
        public static bool AllNear(IReadOnlyList<Vector3> places, Vector3 centre)
        {
            if (places.Count == 0) return false;
            foreach (var p in places) if (Flat(p, centre) > Reach) return false;
            return true;
        }

        /// <summary>True when some place is more than <see cref="Reach"/> from <paramref name="centre"/>.</summary>
        public static bool AnyAway(IReadOnlyList<Vector3> places, Vector3 centre)
        {
            foreach (var p in places) if (Flat(p, centre) > Reach) return true;
            return false;
        }

        /// <summary>Every drawn aeon's place and its distance from the party's centre before the summon, for the log.</summary>
        public static string AeonPlaces(Snapshot s, Vector3? centre, out bool near) => AeonPlaces(s, centre, out near, out _);

        /// <summary>As above; <paramref name="away"/> is true as soon as one drawn aeon stands off the stage.</summary>
        public static string AeonPlaces(Snapshot s, Vector3? centre, out bool near, out bool away)
        {
            var places = new List<Vector3>();
            var sb = new StringBuilder();
            foreach (var a in s.Actors)
            {
                if (!IsAeon(a) || !GameStateView.Drawn(a)) continue;
                places.Add(a.Position);
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(a.Model).Append('#').Append(a.Slot).Append(" at (")
                  .Append(a.Position.x.ToString("F0", CultureInfo.InvariantCulture)).Append(", ")
                  .Append(a.Position.z.ToString("F0", CultureInfo.InvariantCulture)).Append(')');
                if (centre is { } c) sb.Append(' ').Append(Flat(a.Position, c).ToString("F0", CultureInfo.InvariantCulture)).Append(" from the party");
            }
            near = centre is { } at && AllNear(places, at);
            away = centre is { } c2 && AnyAway(places, c2);
            if (centre == null) sb.Append(" (no party centre was seen before the summon)");
            return sb.Length == 0 ? "no aeon drawn" : sb.ToString();
        }
    }
}
