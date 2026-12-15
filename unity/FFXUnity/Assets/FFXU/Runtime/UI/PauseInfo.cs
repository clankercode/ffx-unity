#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Saves;
using Unity.Collections;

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
        /// <summary>Lane B231: the last ~10 s of display-frame timings captured in the key's frame (null when not collected).</summary>
        public FrameTimeSnapshot? FrameTimes;
        /// <summary>Lane B433: game-thread pace and per-update timing breakdown captured beside <see cref="FrameTimes"/>.</summary>
        internal GameThreadSnapshot? GameThread;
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
            if (d.FrameTimes != null)
            {
                b.Append("\n## Frame times\n\n");
                d.FrameTimes.AppendMarkdown(b);
            }
            if (d.GameThread != null)
            {
                b.Append("\n## Game thread\n\n");
                d.GameThread.AppendMarkdown(b);
            }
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
        /// Lane B140: the log's last lines, read once into memory that is not the managed heap's and written from there
        /// (<see cref="WriteOnce"/>). Before, the tail was made as strings three times over (the text, its lines, the text
        /// again): a 1 MB tail put about 10 MB on the managed heap while a report was written, more than all the rest of the
        /// report together, and so a collection fell into the report's frames on the windowed test box in every run: frames
        /// of 14-25 ms with the main thread stopped. It is about 130 KB of scratch now. The bytes go as the file has them.
        /// </summary>
        internal sealed class LogTail : IDisposable
        {
            private const int Window = 64 * 1024;
            private const ulong Basis = 14695981039346656037UL, Prime = 1099511628211UL; // FNV-1a's
            private readonly NativeArray<byte> _bytes; // the file's last bytes, read once
            private readonly byte[] _from = new byte[Window], _other = new byte[Window]; // what goes through them, a window at a time
            private int _size; // how many of the file's bytes were read, and whether the file has more before them
            private bool _cut;
            private Line[] _lines = Array.Empty<Line>();
            private int _count;
            // per line: the first line that says the same (−1: none before it), and at such a first line: how many lines say it
            private int[] _firstOf = Array.Empty<int>(), _times = Array.Empty<int>();

            /// <summary>A line of the tail: where it is among the bytes, how long, and a hash of its bytes.</summary>
            private struct Line { internal int Start, Length; internal ulong Hash; }

            private LogTail(int size) =>
                _bytes = size == 0 ? default : new NativeArray<byte>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);

            /// <summary>
            /// Reads the last <paramref name="bytes"/> of the file and finds its last <paramref name="lines"/> lines, each as
            /// the file has it (a line feed ends a line and is not part of it, nor is a carriage return just before one).
            /// Null without the file; an empty file is a tail with nothing in it.
            /// </summary>
            internal static LogTail? Read(string? path, int lines, int bytes)
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                using var stream = new FileStream(path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long length = stream.Length;
                int size = (int)Math.Min(length, bytes);
                var tail = new LogTail(size);
                try
                {
                    tail.Read(stream, length, size);
                    tail.Find(lines);
                    return tail;
                }
                catch { tail.Dispose(); throw; }
            }

            // The file's last bytes, from where they start. The log is being written while it is read: fewer bytes may come.
            private void Read(FileStream stream, long length, int size)
            {
                if (size == 0) return;
                stream.Seek(length - size, SeekOrigin.Begin);
                int read = 0;
                while (read < size)
                {
                    int n = stream.Read(_from, 0, Math.Min(Window, size - read));
                    if (n <= 0) break;
                    NativeArray<byte>.Copy(_from, 0, _bytes, read, n);
                    read += n;
                }
                _size = read;
                _cut = read < length;
            }

            /// <summary>Where the tail's lines are: after its first, cut, line, the last <paramref name="lines"/> of the file's.</summary>
            private void Find(int lines)
            {
                int start = 0, size = _size;
                if (_cut)
                {
                    // the window cut the first line: it is dropped, to the line feed after it (there is none: nothing is kept)
                    start = size;
                    for (int at = 0; at < size && start == size; at += Window)
                    {
                        Bring(at, out int n);
                        for (int i = 0; i < n; i++) if (_from[i] == (byte)'\n') { start = at + i + 1; break; }
                    }
                }
                // how many lines are left, and so how many of their first ones are not kept
                int feeds = 0;
                for (int at = start; at < size; at += Window)
                {
                    Bring(at, out int n);
                    for (int i = 0; i < n; i++) if (_from[i] == (byte)'\n') feeds++;
                }
                int all = feeds + (size > start && _bytes[size - 1] != (byte)'\n' ? 1 : 0); // a last line without its line feed
                int skip = Math.Max(0, all - lines);
                _lines = new Line[Math.Min(all, lines)];
                int count = 0, lineStart = start;
                ulong hash = Basis, beforeLast = Basis;
                bool carriage = false;
                for (int at = start; at < size; at += Window)
                {
                    Bring(at, out int n);
                    for (int i = 0; i < n; i++)
                    {
                        byte b = _from[i];
                        if (b == (byte)'\n')
                        {
                            if (skip > 0) skip--;
                            else if (count < _lines.Length)
                                _lines[count++] = new Line { Start = lineStart, Length = at + i - lineStart - (carriage ? 1 : 0), Hash = carriage ? beforeLast : hash };
                            lineStart = at + i + 1;
                            hash = Basis;
                            carriage = false;
                        }
                        else
                        {
                            beforeLast = hash; // the line's hash without its last byte, for a carriage return that ends it
                            hash = (hash ^ b) * Prime;
                            carriage = b == (byte)'\r';
                        }
                    }
                }
                if (size > lineStart && skip == 0 && count < _lines.Length)
                    _lines[count++] = new Line { Start = lineStart, Length = size - lineStart, Hash = hash };
                _count = count;
                // which lines say the same thing: by their hash, and when those are equal, by their bytes
                _firstOf = new int[count];
                _times = new int[count];
                int width = 16; // the table's: a power of two, with room for twice the lines
                while (width < count * 2) width *= 2;
                var table = new int[width];
                int mask = width - 1;
                for (int i = 0; i < table.Length; i++) table[i] = -1;
                for (int i = 0; i < count; i++)
                {
                    _firstOf[i] = -1;
                    _times[i] = 1;
                    if (_lines[i].Length == 0) continue;
                    int slot = (int)(_lines[i].Hash & (ulong)mask);
                    while (table[slot] >= 0)
                    {
                        if (Same(_lines[table[slot]], _lines[i])) { _firstOf[i] = table[slot]; _times[table[slot]]++; break; }
                        slot = (slot + 1) & mask;
                    }
                    if (table[slot] < 0) table[slot] = i;
                }
            }

            /// <summary>A window of the bytes from <paramref name="at"/>: to the window's end or to the last byte.</summary>
            private void Bring(int at, out int n)
            {
                n = Math.Min(Window, _size - at);
                NativeArray<byte>.Copy(_bytes, at, _from, 0, n);
            }

            /// <summary>Whether two lines have the same bytes: two windows at a time, so that a long line needs no buffer of its own.</summary>
            private bool Same(Line a, Line b)
            {
                if (a.Length != b.Length) return false;
                for (int at = 0; at < a.Length; at += Window)
                {
                    int n = Math.Min(Window, a.Length - at);
                    NativeArray<byte>.Copy(_bytes, a.Start + at, _from, 0, n);
                    NativeArray<byte>.Copy(_bytes, b.Start + at, _other, 0, n);
                    for (int i = 0; i < n; i++) if (_from[i] != _other[i]) return false;
                }
                return true;
            }

            /// <summary>
            /// The tail with every line that comes <paramref name="repeat"/> times or more said once, where it first comes, with
            /// how many more times it came (" ... 379 more times"): one warning the engine logs each frame would otherwise be
            /// the whole tail (the shadows log one 1,300 times in a run's first seconds). The other lines keep their order,
            /// and an empty line is left out. Each is followed by a line feed, as it was written before.
            /// </summary>
            internal void WriteOnce(Stream into, int repeat)
            {
                for (int i = 0; i < _count; i++)
                {
                    var line = _lines[i];
                    if (line.Length == 0) continue;
                    int first = _firstOf[i] < 0 ? i : _firstOf[i];
                    if (_times[first] >= repeat && first != i) continue; // it was said at its first
                    Write(into, line.Start, line.Length);
                    if (_times[first] >= repeat)
                    {
                        byte[] more = Encoding.ASCII.GetBytes(" ... " + (_times[first] - 1).ToString("N0", CultureInfo.InvariantCulture) + " more times");
                        into.Write(more, 0, more.Length);
                    }
                    into.WriteByte((byte)'\n');
                }
            }

            private void Write(Stream into, int start, int length)
            {
                for (int at = 0; at < length; at += Window)
                {
                    int n = Math.Min(Window, length - at);
                    NativeArray<byte>.Copy(_bytes, start + at, _from, 0, n);
                    into.Write(_from, 0, n);
                }
            }

            public void Dispose()
            {
                if (_bytes.IsCreated) _bytes.Dispose();
            }
        }

        /// <summary>
        /// Lane B140: a report's picture between its encoding and its writing, in memory that is not the managed heap's.
        /// A 1920×1080 picture's PNG is 3.8 MB: as a managed array it was the larger half of what a report put on the heap
        /// inside its own frames, and with the log's tail (<see cref="LogTail"/>) it brought the collector into them. The one
        /// who holds it disposes it: <c>BugReports</c> does when the report is written or cancelled, or when a picture comes
        /// too late to be written.
        /// </summary>
        internal sealed class KeptPng : IDisposable
        {
            private NativeArray<byte> _bytes;
            private int _disposed;

            /// <summary>Takes the array over: it is this picture's now, and is disposed with it.</summary>
            internal KeptPng(NativeArray<byte> bytes) => _bytes = bytes;

            /// <summary>A picture given as bytes (the checks'): the same picture in the same memory.</summary>
            internal static KeptPng Of(byte[] bytes)
            {
                var copy = new NativeArray<byte>(bytes.Length, Allocator.Persistent);
                copy.CopyFrom(bytes);
                return new KeptPng(copy);
            }

            internal int Length => _bytes.Length;
            internal NativeArray<byte> Bytes => _bytes;

            /// <summary>Writes the picture to a new file, 64 KB at a time: nothing as large as it is on the managed heap.</summary>
            internal void WriteTo(string path)
            {
                using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
                var window = new byte[64 * 1024];
                for (int at = 0; at < _bytes.Length; at += window.Length)
                {
                    int n = Math.Min(window.Length, _bytes.Length - at);
                    NativeArray<byte>.Copy(_bytes, at, window, 0, n);
                    file.Write(window, 0, n);
                }
            }

            /// <summary>Once, whoever calls it: a picture is dropped on more than one road (written, cancelled, too late).</summary>
            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0 && _bytes.IsCreated) _bytes.Dispose();
            }
        }

        /// <summary>
        /// Writes the report into <paramref name="folder"/>: the copies first (<see cref="SaveEntry"/> files, each under its
        /// subfolder), the picture, the map picture, the snapshot and the log tail, and <c>report.md</c> last. Null when every
        /// file was written, else why one of the report's own files could not be (a copy that vanished is only left out).
        /// </summary>
        internal static string? Write(string folder, BugReportData d, IReadOnlyList<(string Subfolder, string Path)> copies,
            KeptPng? screenshot, string? logPath, KeptPng? map)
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
                if (map != null) { map.WriteTo(Path.Combine(folder, MapFile)); files.Add(MapLine); }
                else files.Add("no map picture: " + d.MapMissing);
                if (d.Snapshot.Length != 0 || d.FrameTimes != null || d.GameThread != null)
                {
                    using (var writer = new StreamWriter(Path.Combine(folder, SnapshotFile), false, new UTF8Encoding(false)))
                    {
                        if (d.Snapshot.Length != 0)
                        {
                            writer.Write(d.Snapshot);
                            if ((d.FrameTimes != null || d.GameThread != null) && !d.Snapshot.EndsWith("\n", StringComparison.Ordinal))
                                writer.WriteLine();
                        }
                        d.FrameTimes?.WriteSnapshotSection(writer);
                        d.GameThread?.WriteSnapshotSection(writer);
                    }
                    files.Add(SnapshotLine);
                }
                // the tail is read where it is kept and written from there: it is never a string
                using (var tail = LogTail.Read(logPath, TailLines, TailBytes))
                {
                    if (tail != null)
                    {
                        using var file = new FileStream(Path.Combine(folder, LogTailFile), FileMode.Create, FileAccess.Write);
                        tail.WriteOnce(file, TailRepeat);
                        files.Add(LogLine);
                    }
                }
                if (screenshot != null)
                {
                    screenshot.WriteTo(Path.Combine(folder, ScreenshotFile));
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
