#nullable enable
using System;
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

        /// <summary>The aeon battlers (the same ten, as battle places 8-17) and the summon list's combined row for the Sisters.</summary>
        private const int FirstBattler = UI.Battle.AeonPreviewPane.FirstAeon, LastBattler = UI.Battle.AeonPreviewPane.LastAeon,
            SistersRow = UI.Battle.AeonPreviewPane.MagusSisters, FirstSister = UI.Battle.AeonPreviewPane.FirstSister,
            LastSister = UI.Battle.AeonPreviewPane.LastSister;

        /// <summary>True while any aeon body (not a summon's prop) is drawn.</summary>
        public static bool AnyAeonDrawn(Snapshot s)
        {
            foreach (var a in s.Actors) if (IsAeon(a) && GameStateView.Drawn(a)) return true;
            return false;
        }

        /// <summary>
        /// How long no aeon body may be drawn before the aeon counts as gone. The Sisters hide and show in turn mid-fight,
        /// so one undrawn actor, or a few undrawn updates, is not a departure.
        /// </summary>
        public const uint GoneUpdates = 60;

        /// <summary>
        /// Lane B576: "the aeon is gone" once no aeon body has been drawn for <see cref="GoneUpdates"/> updates in a row
        /// (feed it <see cref="AnyAeonDrawn"/>'s opposite every update). A drawn body restarts the count.
        /// </summary>
        public struct Gone
        {
            private uint _since;

            public bool Step(bool hidden, uint update)
            {
                if (!hidden) _since = 0;
                else if (_since == 0) _since = update;
                else return unchecked(update - _since) >= GoneUpdates;
                return false;
            }
        }

        /// <summary>
        /// The aeon battlers the summon list's row <paramref name="rowId"/> brings on the field: its own (8-14), the three
        /// Sisters for their combined row, none for a row that is not an aeon. The list shows only the aeons a save owns,
        /// so row N is battler 8+N only on a save with every aeon before it.
        /// </summary>
        public static IReadOnlyList<int> BattlersOf(int rowId) =>
            rowId == SistersRow ? new[] { FirstSister, FirstSister + 1, LastSister }
            : rowId >= FirstBattler && rowId <= LastBattler ? new[] { rowId }
            : Array.Empty<int>();

        /// <summary>
        /// The aeon battlers on the field (8-17), for the log; <paramref name="found"/> once one of
        /// <paramref name="wanted"/> is among them.
        /// </summary>
        public static string AeonBattlers(Snapshot s, IReadOnlyList<int> wanted, out bool found)
        {
            found = false;
            var sb = new StringBuilder();
            foreach (var b in s.Battlers)
            {
                if (b.Index < FirstBattler || b.Index > LastBattler || !b.Exists) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(b.Index);
                for (int i = 0; i < wanted.Count; i++) if (wanted[i] == b.Index) found = true;
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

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
