#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Saves;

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
    /// What a bug report knows (<see cref="PauseInfo"/>): plain values, gathered on the main thread in the frame of its key
    /// (the text and the saves later), and written on a worker by <see cref="BugReportFiles"/>.
    /// </summary>
    internal sealed class BugReportData
    {
        public DateTime Time;
        public string Text = "";
        public string Build = "", Look = "", Mode = "";
        /// <summary>"Kilika · Pilgrimage Road · map 65 `klyt01`".</summary>
        public string PlaceName = "";
        /// <summary>Where that comes from: the game's own place name and the level path.</summary>
        public string PlaceDetail = "";
        /// <summary>The level path ("/map/klyt/klyt01/"), for the folder's name.</summary>
        public string Level = "";
        /// <summary>The room of the key's frame: its map number, and the game's save-place number. A name that was still
        /// being read in that frame is read for that place, with that room: the game can leave a room while the box is up
        /// (an event's jump that was in flight).</summary>
        public int Map = -1, PlaceIndex;
        public string Leader = "", Camera = "", Battle = "", Speed = "";
        public readonly List<string> Settings = new();
        /// <summary>The game-state snapshot: every section, as the F12 Snapshot page dumps it.</summary>
        public string Snapshot = "";
        /// <summary>The game named the place. The name is read on a worker and can come after the key's frame: the report
        /// takes it then.</summary>
        public bool Named;
        /// <summary>One line each: made (with its name), or why not.</summary>
        public string QuickSave = "", LastSave = "";
        public bool HasScreenshot, HasMap;
        /// <summary>Why the folder has no map picture, when it has none.</summary>
        public string MapMissing = "the room has no map, or its map was not in yet";
        /// <summary>The screenshot came back all dark (three read-backs of it did): the screen was dark, or its read-backs are.</summary>
        public bool ScreenshotBlank;
        /// <summary>The files that were written (the report's "Files" part), filled while writing.</summary>
        public readonly List<string> Files = new();
    }

    /// <summary>
    /// Lane B111 (pause-info): what the Esc menu's left rail says about where the player is, and the names and the text of
    /// an in-game bug report's files. Pure: the views hand it what the game says and it only formats.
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
            return seconds >= 3600
                ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
                : $"{t.Minutes:00}:{t.Seconds:00}";
        }

        private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + Dot + b;

        /// <summary>"Kilika · Pilgrimage Road · map 65 `klyt01`": a report's one line for where the player is.</summary>
        internal static string Where(string? place, int map, string? level) => Join(PlaceName(place), RoomCode(map, level));

        /// <summary>A report's "Where" line for where its place line comes from: the game's own place name and the level
        /// path.</summary>
        internal static string Detail(string? place, string? level) =>
            (string.IsNullOrEmpty(place) ? "the game gives this spot no name" : $"the game's place name: \"{place}\"") +
            (string.IsNullOrEmpty(level) ? "" : $", level `{level}`");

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

    /// <summary>A bug report's folder and files (lane B111): under the data folder, one folder per report.</summary>
    internal static class BugReportFiles
    {
        public const string Root = "reports";
        public const string MarkdownFile = "report.md", SnapshotFile = "snapshot.txt", LogTailFile = "player-log-tail.txt",
            ScreenshotFile = "screenshot.png", MapFile = "map.png", QuickSaveFolder = "quick-save", LastSaveFolder = "last-save";
        // the tail's window is wide because one line can be most of it (the shadows log theirs about 65 times a second: of 400
        // lines, 395 were theirs, and 5 lines of log were left once it was said once)
        private const int TailLines = 1500, TailBytes = 1024 * 1024, TailRepeat = 6;
        public const string QuickSaveFolderLabel = "quick-save/", LastSaveFolderLabel = "last-save/";
        private const string ScreenshotLine = "`screenshot.png`: the game as it was in the frame the box opened (the box is not in it)";
        private const string DarkScreenshotLine = "`screenshot.png`: all dark: the screen was dark in the frame the box opened, or its read-back came back so three times (the box is not in it)";
        private const string MapLine = "`map.png`: the room map as the Esc menu shows it (the leader, the exits)";
        private const string SnapshotLine = "`snapshot.txt`: the game-state snapshot, every section as the F12 Snapshot page dumps it";
        private const string LogLine = "`player-log-tail.txt`: the end of the player log (a line the game logged over and over is said once, with how many times)";

        /// <summary>The room's code for a folder's name: small letters, digits, <c>_</c> and <c>-</c> of the level's last part;
        /// "room" without a usable one.</summary>
        internal static string RoomKey(string? level)
        {
            var key = new StringBuilder(24);
            foreach (char c in PauseInfo.RoomKey(level).ToLowerInvariant())
            {
                if (key.Length == 24) break;
                if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-') key.Append(c);
            }
            return key.Length == 0 ? "room" : key.ToString();
        }

        /// <summary>"2026-12-06_1912_klyt01".</summary>
        internal static string FolderName(DateTime time, string room) =>
            time.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture) + "_" + RoomKey(room);

        /// <summary>
        /// The folder of a new report under <paramref name="data"/>: <c>reports/2026-12-06_1912_klyt01</c>, and "_2", "_3"…
        /// when this minute already has one. Only the name is chosen here; nothing is made.
        /// </summary>
        internal static string NewFolder(string data, DateTime time, string room)
        {
            string name = FolderName(time, room);
            for (int n = 1; ; n++)
            {
                string folder = Path.Combine(data, Root, n == 1 ? name : name + "_" + n);
                if (!Directory.Exists(folder) && !File.Exists(folder)) return folder;
            }
        }

        /// <summary>The folder as the player sees it in the toast: "reports/2026-12-06_1912_klyt01".</summary>
        internal static string Shown(string data, string folder)
        {
            string root = Path.GetFullPath(data).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(folder);
            return full.StartsWith(root, StringComparison.Ordinal) ? full.Substring(root.Length).Replace('\\', '/') : full;
        }

        private static void Bullet(StringBuilder b, string name, string value)
        {
            if (value.Length == 0) return;
            b.Append("- ").Append(name).Append(": ").Append(value.Replace("\n", "\n  ")).Append('\n');
        }

        /// <summary>The report's text, as <c>report.md</c>.</summary>
        internal static string Markdown(BugReportData d)
        {
            var b = new StringBuilder(4096);
            b.Append("# FFXU bug report ").Append(d.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append("\n\n");
            Bullet(b, "Place", d.PlaceName);
            Bullet(b, "Mode", d.Mode);
            Bullet(b, "Build", d.Build);
            Bullet(b, "Look", d.Look);
            b.Append("\n## What is wrong\n\n").Append(d.Text.Trim().Length == 0 ? "(nothing was typed)" : d.Text.Trim()).Append('\n');
            b.Append("\n## Where\n\n");
            Bullet(b, "Place", d.PlaceDetail);
            Bullet(b, "Mode", d.Mode);
            Bullet(b, "Leader", d.Leader);
            Bullet(b, "Camera", d.Camera);
            Bullet(b, "Battle", d.Battle);
            Bullet(b, "Game speed", d.Speed);
            b.Append("\n## Settings that matter\n\n");
            foreach (string setting in d.Settings) b.Append("- ").Append(setting).Append('\n');
            b.Append("\n## Saves\n\n");
            Bullet(b, "Quick save", d.QuickSave);
            Bullet(b, "Last save", d.LastSave);
            b.Append("\n## Files\n\n");
            foreach (string file in d.Files) b.Append("- ").Append(file).Append('\n');
            return b.ToString();
        }

        /// <summary>The lines of a <c>report.md</c> before its "Where" details: the title, the place, the mode, the build, the
        /// look, and the report's own text. What a listing shows.</summary>
        internal static string Header(string markdown)
        {
            int text = markdown.IndexOf("## What is wrong", StringComparison.Ordinal);
            int cut = markdown.IndexOf("\n## ", text < 0 ? 0 : text + 1, StringComparison.Ordinal);
            string head = (cut < 0 ? markdown : markdown.Substring(0, cut)).TrimEnd();
            return head + "\n\n(… the report continues with Where, Settings, Saves, Files)";
        }

        /// <summary>
        /// The last <paramref name="lines"/> lines of a text file, read from its last <paramref name="bytes"/> only (however
        /// long it has grown; its first, cut line is dropped), or null without the file.
        /// </summary>
        internal static string? Tail(string? path, int lines, int bytes)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            using var stream = new FileStream(path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long length = stream.Length;
            if (length == 0) return "";
            var buffer = new byte[Math.Min(length, bytes)];
            stream.Seek(-buffer.Length, SeekOrigin.End);
            int read = 0;
            while (read < buffer.Length)
            {
                int n = stream.Read(buffer, read, buffer.Length - read);
                if (n <= 0) break;
                read += n;
            }
            string text = Encoding.UTF8.GetString(buffer, 0, read);
            if (read < length)
            {
                int first = text.IndexOf('\n');
                text = first < 0 ? "" : text.Substring(first + 1);
            }
            string[] all = text.Replace("\r\n", "\n").Split('\n');
            int count = all.Length; // the last line ends with a newline: its empty successor is not a line
            if (count > 0 && all[count - 1].Length == 0) count--;
            var kept = new List<string>(Math.Min(lines, count));
            for (int i = Math.Max(0, count - lines); i < count; i++) kept.Add(all[i]);
            return kept.Count == 0 ? "" : string.Join("\n", kept) + "\n";
        }

        /// <summary>
        /// The tail with every line that comes <paramref name="repeat"/> times or more in it said once, where it first comes, with
        /// how many more times it came (" ... 379 more times"): one warning the engine logs each frame would otherwise be the whole
        /// tail (the shadows log one 1,300 times in a run's first seconds). The other lines keep their order.
        /// </summary>
        internal static string Once(string tail, int repeat)
        {
            string[] lines = tail.Split('\n');
            var counts = new Dictionary<string, int>();
            foreach (string line in lines)
            {
                if (line.Length == 0) continue;
                counts.TryGetValue(line, out int n);
                counts[line] = n + 1;
            }
            var said = new Dictionary<string, int>();
            var b = new StringBuilder(tail.Length + 128);
            foreach (string line in lines)
            {
                if (line.Length == 0) continue;
                if (counts[line] < repeat) { b.Append(line).Append('\n'); continue; }
                said.TryGetValue(line, out int before);
                said[line] = before + 1;
                if (before == 0)
                    b.Append(line).Append(" ... ").Append((counts[line] - 1).ToString("N0", CultureInfo.InvariantCulture)).Append(" more times\n");
            }
            return b.ToString();
        }

        /// <summary>
        /// Writes the report into <paramref name="folder"/>: the copies first (<see cref="SaveEntry"/> files, each under its
        /// subfolder), the picture, the map picture, the snapshot and the log tail, and <c>report.md</c> last. Null when every
        /// file was written, else why one of the report's own files could not be (a copy that vanished is only left out).
        /// </summary>
        internal static string? Write(string folder, BugReportData d, IReadOnlyList<(string Subfolder, string Path)> copies,
            byte[]? screenshot, string? logPath, byte[]? map)
        {
            var files = d.Files;
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var (subfolder, path) in copies)
                {
                    if (!File.Exists(path)) continue;
                    string to = Path.Combine(folder, subfolder);
                    Directory.CreateDirectory(to);
                    string name = Path.GetFileName(path);
                    File.Copy(path, Path.Combine(to, name), true);
                    files.Add($"`{subfolder}/{name}`");
                }
                if (map != null) { File.WriteAllBytes(Path.Combine(folder, MapFile), map); files.Add(MapLine); }
                else files.Add("no map picture: " + d.MapMissing);
                if (d.Snapshot.Length != 0) { File.WriteAllText(Path.Combine(folder, SnapshotFile), d.Snapshot); files.Add(SnapshotLine); }
                string? tail = Tail(logPath, TailLines, TailBytes) is { } text ? Once(text, TailRepeat) : null;
                if (tail != null) { File.WriteAllText(Path.Combine(folder, LogTailFile), tail); files.Add(LogLine); }
                if (screenshot != null)
                {
                    File.WriteAllBytes(Path.Combine(folder, ScreenshotFile), screenshot);
                    files.Add(d.ScreenshotBlank ? DarkScreenshotLine : ScreenshotLine);
                }
                else files.Add("no screenshot: the player's capture of the frame did not arrive");
                File.WriteAllText(Path.Combine(folder, MarkdownFile), Markdown(d), new UTF8Encoding(false));
            }
            catch (IOException error) { return error.Message; }
            catch (UnauthorizedAccessException error) { return error.Message; }
            return null;
        }
    }
}
