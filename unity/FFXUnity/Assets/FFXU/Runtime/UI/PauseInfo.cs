#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI
{
    /// <summary>The Esc menu's left rail, under the wordmark (lane B111): the still of the room's map and two lines under it.</summary>
    internal readonly struct PlaceText
    {
        /// <summary>The first line: "Kilika · Pilgrimage Road · map 65 `klyt01`" (the area and the room as the game names them,
        /// the map number and the room's code); "Battle · …" in a battle; "" before the game names a place.</summary>
        internal readonly string Place;
        /// <summary>The second line: "Play time 1:02:03 · Last saved 3 min ago (quick save Q-12)"; "" with nothing to say.</summary>
        internal readonly string Info;
        /// <summary>The room has a map: the rail shows its still above the lines.</summary>
        internal readonly bool HasMap;
        /// <summary>The room's level path: another room's still is never shown for this one.</summary>
        internal readonly string Level;
        /// <summary>The place's name is still being read: the lines are read again until it has come.</summary>
        internal readonly bool Pending;
        internal PlaceText(string place, string info, bool hasMap, string level = "", bool pending = false)
        {
            Place = place; Info = info; HasMap = hasMap; Level = level ?? ""; Pending = pending;
        }
        /// <summary>What the warm-up lays the rail out with; the first real open replaces it.</summary>
        internal static readonly PlaceText Sample = new PlaceText("Besaid · Beach · map 1 `bsil01`",
            "Play time 0:12:34 · Last saved 2 min ago (quick save Q-3)", true);
    }

    /// <summary>
    /// Lane B111 (pause-info): what the Esc menu's left rail says about where the player is.
    /// Pure: the view hands it what the game says and it only formats.
    /// </summary>
    internal static class PauseInfo
    {
        public const string Dot = " · ";

        /// <summary>Where the import tool splits a place name into its area and its room (<c>native/ffx-import</c>'s
        /// <c>PLACE_SEPARATORS</c>: "Kilika - Pilgrimage Road"), so the area here is the map catalogue's.</summary>
        private static readonly string[] Separators = { " - ", "・", " – ", ": ", "：" };
        private static readonly char[] PathSeparators = { '/', '\\' };

        /// <summary>"Kilika - Pilgrimage Road" → ("Kilika", "Pilgrimage Road"); a name with no separator is all area.</summary>
        internal static (string Area, string Room) SplitPlace(string? place)
        {
            string name = (place ?? "").Trim();
            int cut = -1, length = 0;
            foreach (string separator in Separators)
            {
                int at = name.IndexOf(separator, StringComparison.Ordinal);
                if (at > 0 && (cut < 0 || at < cut)) { cut = at; length = separator.Length; }
            }
            return cut < 0 ? (name, "") : (name.Substring(0, cut).Trim(), name.Substring(cut + length).Trim());
        }

        /// <summary>The place as the game's save screen names it, with the area and the room apart: "Kilika · Pilgrimage Road";
        /// the name alone when the game gives one word.</summary>
        internal static string PlaceName(string? place)
        {
            var (area, room) = SplitPlace(place);
            if (room.Length == 0) return area;
            return area.Length == 0 ? room : area + Dot + room;
        }

        /// <summary>The room's code: the level path's last part ("/map/klyt/klyt01/" → "klyt01"), as the room map shows it.</summary>
        internal static string RoomKey(string? level)
        {
            if (string.IsNullOrWhiteSpace(level)) return "";
            string trimmed = level!.Trim().TrimEnd(PathSeparators);
            int slash = trimmed.LastIndexOfAny(PathSeparators);
            return slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
        }

        /// <summary>"map 65 `klyt01`": the map number and the room's code; "" without a map.</summary>
        internal static string RoomCode(int map, string? level)
        {
            if (map < 0) return "";
            string key = RoomKey(level);
            return key.Length == 0 ? $"map {map}" : $"map {map} `{key}`";
        }

        /// <summary>"1:02:03" (under an hour: "02:03"); "" when unknown (below 0).</summary>
        internal static string Clock(long seconds)
        {
            if (seconds < 0) return "";
            var t = TimeSpan.FromSeconds(seconds);
            return t.Hours > 0
                ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
                : $"{t.Minutes:00}:{t.Seconds:00}";
        }

        private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + Dot + b;

        /// <summary>"Kilika · Pilgrimage Road · map 65 `klyt01`": a report's one line for where the player is.</summary>
        internal static string Where(string? place, int map, string? level) => Join(PlaceName(place), RoomCode(map, level));

        /// <summary>
        /// The rail's lines. A 3D room: its name with the map number and code on the first line, the play time and the last
        /// save on the second, and its map. A 2D room: the same text, no map. A battle: "Battle" and the room it is in, no
        /// map. Nothing at all before the game names a place. (<see cref="Where"/> is the first line on its own.)
        /// </summary>
        internal static PlaceText Describe(string? place, int map, string? level, bool scene3d, bool battle, long playSeconds, string? lastSaved,
            bool pending = false)
        {
            string name = PlaceName(place), code = RoomCode(map, level);
            bool any = name.Length != 0 || code.Length != 0 || battle;
            string where = battle ? "Battle" + (name.Length == 0 ? "" : Dot + name) : name;
            return new PlaceText(
                !any ? "" : Join(where, code),
                Join(playSeconds < 0 ? "" : "Play time " + Clock(playSeconds), lastSaved ?? ""),
                scene3d && !battle && map >= 0,
                level ?? "", pending);
        }
    }
}
