// FFXU (lane B463b round 2, airship-map-design): what the airship screen lists and marks. The list follows the game's
// own destination order (its script's ids); each row's point on the board is the game's list-route arrow for that id
// (NavMapDestinations.ArrowAnchor). The four places every take shows hang their labels off the place into open sea, on
// leaders measured on the bare map. Names: a discoverable place's comes from the game's text (AirshipMapData.NameForBit);
// the game draws its story rows as pictures, so those rows stand in with their English names until the build reads
// them from the game's place dictionary.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal sealed class AirshipUiRow
    {
        public int DestId;
        public string Name = "";
        public string Region = "";
        /// <summary>The name in Al Bhed letters (the Fahrenheit's crew).</summary>
        public string AlBhed = "";
        public Vector2 Uv;
        public bool HasUv;
        /// <summary>The map mark of this row's place (index into the screen's places), -1 for none.</summary>
        public int Mark = -1;
    }

    internal sealed class AirshipUiPlace
    {
        public int Bit;
        /// <summary>Its row in the list, -1 when the list has none.</summary>
        public int Row = -1;
        public string Name = "";
        public Vector2 Uv;
        /// <summary>The leader's angle (degrees, counter-clockwise from east with the screen's up as north) and length
        /// (1080-line panel units) from the place to where its name hangs.</summary>
        public float LeaderAngle, LeaderLength;
        /// <summary>The side of the leader's end the name sits on: +1 right, -1 left.</summary>
        public int Side = 1;
    }

    /// <summary>How a place's name hangs off it: the leader's angle (degrees, counter-clockwise from east, the screen's up
    /// as north) and length (1080-line panel units), and the side of the leader's end the name sits on (+1 right).</summary>
    internal readonly struct LabelPose
    {
        public readonly float Angle, Length;
        public readonly int Side;

        public LabelPose(float angle, float length, int side)
        {
            Angle = angle;
            Length = length;
            Side = side < 0 ? -1 : 1;
        }

        public Vector2 Dir => new Vector2(Mathf.Cos(Angle * Mathf.Deg2Rad), -Mathf.Sin(Angle * Mathf.Deg2Rad));
        /// <summary>The leader's end, from the place.</summary>
        public Vector2 End => Dir * Length;
        /// <summary>Where the plate hangs: the leader's end and a short run towards the name's side.</summary>
        public Vector2 Elbow => End + new Vector2(10f * Side, 0f);

        /// <summary>The plate of <paramref name="size"/> for a place at <paramref name="at"/> (panel units).</summary>
        public Rect Plate(Vector2 at, Vector2 size)
        {
            Vector2 e = at + Elbow;
            return new Rect(Side > 0 ? e.x : e.x - size.x, e.y - size.y * 0.5f, size.x, size.y);
        }
    }

    /// <summary>
    /// Where each place's name hangs on the live map. The game's camera follows its cursor and eases after a question,
    /// so a pose measured on one view runs off the screen or under a panel on another (Besaid Falls off the top, Omega
    /// Ruins out from under the list). A label keeps the pose it has while that stays clear; else it goes home to its
    /// designed pose, then to the first clear pose round the place, else the least covered one.
    /// </summary>
    internal static class AirshipUiLabels
    {
        /// <summary>The poses tried round a place after its designed one, in order: diagonals first (they leave the
        /// place itself in view), then level, then straight up and down, then compact diagonals and alternate-side
        /// verticals so dense clusters can still fit clear labels.</summary>
        internal static readonly LabelPose[] Around =
        {
            new LabelPose(45f, 64f, 1), new LabelPose(135f, 64f, -1), new LabelPose(315f, 60f, 1), new LabelPose(225f, 60f, -1),
            new LabelPose(10f, 44f, 1), new LabelPose(170f, 44f, -1), new LabelPose(90f, 76f, 1), new LabelPose(270f, 64f, 1),
            new LabelPose(35f, 38f, 1), new LabelPose(145f, 38f, -1), new LabelPose(325f, 38f, 1), new LabelPose(215f, 38f, -1),
            new LabelPose(90f, 48f, -1), new LabelPose(270f, 48f, -1),
        };

        /// <summary>The designed pose's index (the place's own leader).</summary>
        internal const int Designed = -1;
        /// <summary>No pose yet.</summary>
        internal const int None = int.MinValue;
        /// <summary>The room a plate keeps from panels, edges and other labels (it also covers a lit plate's lift).</summary>
        internal const float Margin = 6f;

        internal static LabelPose PoseOf(int index, LabelPose designed) =>
            index >= 0 && index < Around.Length ? Around[index] : designed;

        /// <summary>The part of <paramref name="plate"/>, grown by <paramref name="margin"/>, that is off
        /// <paramref name="screen"/> or over the first <paramref name="count"/> of <paramref name="avoid"/> (area).</summary>
        internal static float Cost(Rect plate, float margin, Rect screen, IReadOnlyList<Rect> avoid, int count)
        {
            var r = new Rect(plate.x - margin, plate.y - margin, plate.width + 2f * margin, plate.height + 2f * margin);
            float cost = r.width * r.height - Overlap(r, screen);
            for (int i = 0; i < count; i++) cost += Overlap(r, avoid[i]);
            return cost;
        }

        /// <summary>
        /// The pose for a place at <paramref name="at"/> with a plate of <paramref name="size"/>: <see cref="Designed"/>
        /// or an index into <see cref="Around"/>. <paramref name="current"/> (the pose it has, or <see cref="None"/>)
        /// is kept while clear, and a label away from home goes back only when home is clear by twice the margin, so a
        /// label never flickers between two poses on a slowly moving view.
        /// </summary>
        internal static int Choose(Vector2 at, Vector2 size, LabelPose designed, int current, Rect screen,
            IReadOnlyList<Rect> avoid, int count)
        {
            // a half-pixel tolerance: the off-screen part is the plate's area less its overlap with the screen, and
            // float rounding leaves a sliver on a plate fully inside
            bool Clear(int i, float margin) => Cost(PoseOf(i, designed).Plate(at, size), margin, screen, avoid, count) < 0.5f;
            if (current == Designed && Clear(Designed, Margin)) return Designed;
            if (current != Designed && Clear(Designed, 2f * Margin)) return Designed;
            if (current != None && current != Designed && Clear(current, Margin)) return current;
            if (Clear(Designed, Margin)) return Designed;
            for (int i = 0; i < Around.Length; i++) if (Clear(i, Margin)) return i;
            int best = Designed;
            float bestCost = Cost(designed.Plate(at, size), Margin, screen, avoid, count);
            for (int i = 0; i < Around.Length; i++)
            {
                float c = Cost(Around[i].Plate(at, size), Margin, screen, avoid, count);
                if (c < bestCost - 0.5f) { bestCost = c; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Like <see cref="Choose"/>, but succeeds only when a completely clear pose exists (zero overlap with
        /// <paramref name="screen"/> edges or the first <paramref name="count"/> entries of <paramref name="avoid"/>,
        /// including <see cref="Margin"/>). Returns false (with <paramref name="pose"/> = <see cref="None"/>) when
        /// every pose would overlap something.
        /// </summary>
        internal static bool TryChooseClear(Vector2 at, Vector2 size, LabelPose designed, int current, Rect screen,
            IReadOnlyList<Rect> avoid, int count, out int pose)
        {
            bool Clear(int i, float margin) => Cost(PoseOf(i, designed).Plate(at, size), margin, screen, avoid, count) < 0.5f;
            if (current == Designed && Clear(Designed, Margin)) { pose = Designed; return true; }
            if (current != Designed && Clear(Designed, 2f * Margin)) { pose = Designed; return true; }
            if (current != None && current != Designed && Clear(current, Margin)) { pose = current; return true; }
            if (Clear(Designed, Margin)) { pose = Designed; return true; }
            for (int i = 0; i < Around.Length; i++)
            {
                if (Clear(i, Margin)) { pose = i; return true; }
            }
            pose = None;
            return false;
        }

        private static float Overlap(Rect a, Rect b)
        {
            float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            float h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return w > 0f && h > 0f ? w * h : 0f;
        }
    }

    internal static class AirshipUiModel
    {
        /// <summary>The game's list order (destination ids, as its script fills the list on a late save).</summary>
        internal static readonly int[] ListOrder = { 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18, 13, 17, 14, 15 };

        /// <summary>The places every take marks: Besaid Falls, Sanubia Sands, Mi'ihen Ruins, Omega Ruins (bits).</summary>
        internal static readonly int[] PlaceBits = { 7, 10, 8, 2 };

        // Each label's leader into open sea, from a land/cloud mask of the bare map at 1080 lines, kept clear of the
        // takes' panels: Besaid Falls up and right, Sanubia Sands and Mi'ihen Ruins up and left, Omega Ruins down right.
        private static readonly float[] LeaderAngles = { 105f, 105f, 105f, 330f };
        private static readonly float[] LeaderLengths = { 96f, 80f, 96f, 48f };
        private static readonly int[] LeaderSides = { 1, -1, -1, 1 };

        internal static string StandInName(int id)
        {
            switch (id)
            {
                case 1: return "Baaj Temple";
                case 2: return "Besaid Island";
                case 3: return "Kilika Port";
                case 4: return "Luca";
                case 5: return "Mi’ihen Highroad";
                case 6: return "Djose Highroad";
                case 7: return "Moonflow";
                case 8: return "Guadosalam";
                case 9: return "Thunder Plains";
                case 10: return "Lake Macalania";
                case 11: return "Bikanel Island";
                case 13: return "Calm Lands";
                case 14: return "Mt. Gagazet";
                case 15: return "Zanarkand Ruins";
                case 16: return "Sin";
                case 17: return "Omega Ruins";
                case 18: return "Highbridge";
                case 19: return "Besaid Ruins 1";
                case 20: return "Besaid Ruins 2";
                case 21: return "Mushroom Rock";
                case 22: return "Besaid Falls";
                case 23: return "Mi’ihen Ruins";
                case 24: return "Battle Site";
                case 25: return "Sanubia Sands";
                case 26: return "Penance";
                default: return "";
            }
        }

        internal static string RegionName(NavMapRegion region)
        {
            switch (region)
            {
                case NavMapRegion.Baaj: return "Baaj";
                case NavMapRegion.Besaid: return "Besaid";
                case NavMapRegion.Kilika: return "Kilika";
                case NavMapRegion.Luca: return "Luca";
                case NavMapRegion.Miihen: return "Mi’ihen";
                case NavMapRegion.Mushroom: return "Mushroom Rock";
                case NavMapRegion.Moonflow: return "Moonflow";
                case NavMapRegion.Guadosalam: return "Guadosalam";
                case NavMapRegion.Thunder: return "Thunder Plains";
                case NavMapRegion.Macalania: return "Macalania";
                case NavMapRegion.Bikanel: return "Bikanel";
                case NavMapRegion.Calm: return "Calm Lands";
                case NavMapRegion.Gagazet: return "Mt. Gagazet";
                case NavMapRegion.Zanarkand: return "Zanarkand";
                case NavMapRegion.Bevelle: return "Bevelle";
                case NavMapRegion.Omega: return "Omega";
                default: return "";
            }
        }

        /// <summary>The rows in list order and the four marked places, each place linked to its row.</summary>
        internal static void Build(Func<int, string>? nameForBit, out AirshipUiRow[] rows, out AirshipUiPlace[] places) =>
            Build(ListOrder, ListOrder.Length, nameForBit, out rows, out places);

        /// <summary>
        /// The rows of the game's own list (<paramref name="ids"/>, <paramref name="count"/> destination ids in the list's
        /// order, as the board reads it: <c>ffxu_completion_navmap_list</c>) and the marked places this list holds, each
        /// linked to its row. A marked place the list lacks (not found yet on this save) gets no mark. Ids out of 1..26
        /// are skipped, so a row never stands for nothing.
        /// </summary>
        internal static void Build(IReadOnlyList<int> ids, int count, Func<int, string>? nameForBit,
            out AirshipUiRow[] rows, out AirshipUiPlace[] places)
        {
            count = Math.Max(0, Math.Min(count, ids.Count));
            var list = new List<AirshipUiRow>(count);
            for (int i = 0; i < count; i++)
            {
                int id = ids[i];
                if (id < 1 || id > NavMapDestinations.Count) continue;
                list.Add(Row(id, nameForBit));
            }
            rows = list.ToArray();

            var marked = new List<AirshipUiPlace>(PlaceBits.Length);
            for (int k = 0; k < PlaceBits.Length; k++)
            {
                int bit = PlaceBits[k];
                int dest = NavMapDestinations.IdOfBit(bit), row = -1;
                for (int r = 0; r < rows.Length; r++) if (rows[r].DestId == dest) { row = r; break; }
                if (row < 0) continue; // not in this save's list yet: nothing to fly to, so no mark
                var p = new AirshipUiPlace
                {
                    Bit = bit,
                    Row = row,
                    Name = rows[row].Name,
                    LeaderAngle = LeaderAngles[k],
                    LeaderLength = LeaderLengths[k],
                    Side = LeaderSides[k],
                };
                AirshipMapData.PlaceAnchor(bit, out p.Uv);
                rows[row].Mark = marked.Count;
                marked.Add(p);
            }
            places = marked.ToArray();
        }

        private static AirshipUiRow Row(int id, Func<int, string>? nameForBit)
        {
            int bit = NavMapDestinations.BitOf(id);
            string? live = bit >= 0 && nameForBit != null ? nameForBit(bit) : null;
            var r = new AirshipUiRow
            {
                DestId = id,
                Name = string.IsNullOrEmpty(live) ? StandInName(id) : live!,
                Region = RegionName(NavMapDestinations.RegionOf(id)),
            };
            r.AlBhed = UiArt.AlBhed(r.Name);
            if (NavMapDestinations.ArrowAnchor(id, out Vector2 xz))
            {
                r.Uv = AirshipMapMath.FieldToUv(xz.x, xz.y);
                r.HasUv = true;
            }
            return r;
        }

        /// <summary>The board's centre under the game's NavMap camera (field x 31, z -42) in uv: where the compass and
        /// the radar take their bearings from.</summary>
        internal static readonly Vector2 ViewCentre = new Vector2(31f / AirshipMapMath.BoardSize, (AirshipMapMath.BoardSize - 42f) / AirshipMapMath.BoardSize);

        /// <summary>Default outward-pointing leader pose for a story destination at <paramref name="uv"/>: points
        /// away from <see cref="ViewCentre"/> so adjacent continents' labels fan outward.</summary>
        internal static LabelPose DefaultPoseFor(Vector2 uv)
        {
            Vector2 d = uv - ViewCentre;
            if (d.sqrMagnitude < 1e-6f) return new LabelPose(45f, 52f, 1);
            float deg = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            if (deg < 0f) deg += 360f;
            int side = d.x >= 0f ? 1 : -1;
            return new LabelPose(deg, 52f, side);
        }

        /// <summary>Bearing (degrees clockwise from north, 0..360) from the view's centre to <paramref name="uv"/>.</summary>
        internal static float Bearing(Vector2 uv)
        {
            Vector2 d = uv - ViewCentre;
            if (d.sqrMagnitude < 1e-8f) return 0f;
            float deg = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
            return deg < 0f ? deg + 360f : deg;
        }
    }
}
