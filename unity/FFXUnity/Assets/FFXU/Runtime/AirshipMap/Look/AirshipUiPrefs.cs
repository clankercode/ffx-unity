// FFXU (lane B463b round 2, airship-map-design): what the airship screen keeps between runs, in FFXU's own data folder
// (airship-ui.json beside settings.json), never in the game's save: the look the player picked (glass, or the minimal
// take) and the destinations they last flew to, newest first, each once, at most RecentMax. A file that is missing,
// unreadable or names unknown things reads as nothing kept; nothing here throws into the screen.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal static class AirshipUiPrefs
    {
        internal const int RecentMax = 5;
        internal const string FileName = "airship-ui.json";
        private const int FileVersion = 1;

        [Serializable]
        private sealed class FileDto
        {
            public int version = FileVersion;
            public string take = "";
            public int[] recent = Array.Empty<int>();
        }

        private static bool _loaded;
        private static string _take = "";
        private static readonly List<int> RecentList = new List<int>(RecentMax + 1);

        /// <summary>Counts every change (a screen rebuilds its recent rows only when this moved on).</summary>
        internal static int Version { get; private set; }

        /// <summary>The destinations last flown to, newest first.</summary>
        internal static IReadOnlyList<int> Recent
        {
            get { Load(); return RecentList; }
        }

        internal static string FilePath => Path.Combine(Paths.Data, FileName);

        /// <summary>The take the player picked last, false when none is kept.</summary>
        internal static bool TryTake(out AirshipUiTake take)
        {
            Load();
            return AirshipUiBoardScreen.TryTake(_take, out take);
        }

        internal static void SetTake(AirshipUiTake take)
        {
            Load();
            string name = AirshipUiSelfTest.Name(take);
            if (name == _take) return;
            _take = name;
            Version++;
            Save();
        }

        /// <summary>The player flew to <paramref name="dest"/>: it goes to the front of the recent list.</summary>
        internal static void Record(int dest)
        {
            if (!ValidDest(dest)) return;
            Load();
            if (!Push(RecentList, dest, RecentMax)) return;
            Version++;
            Save();
        }

        /// <summary><paramref name="dest"/> to the front of <paramref name="list"/>, once, keeping at most
        /// <paramref name="cap"/>. False when nothing changed (it was already the newest).</summary>
        internal static bool Push(List<int> list, int dest, int cap)
        {
            if (list.Count > 0 && list[0] == dest) return false;
            list.Remove(dest);
            list.Insert(0, dest);
            if (list.Count > cap) list.RemoveRange(cap, list.Count - cap);
            return true;
        }

        /// <summary>The kept list cleaned: destinations the game has, each once, at most <paramref name="cap"/>, in the
        /// order kept.</summary>
        internal static void Clean(int[]? kept, List<int> into, int cap)
        {
            into.Clear();
            if (kept == null) return;
            foreach (int d in kept)
            {
                if (into.Count >= cap) break;
                if (ValidDest(d) && !into.Contains(d)) into.Add(d);
            }
        }

        private static bool ValidDest(int dest) => dest >= 1 && dest <= NavMapDestinations.Count;

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            _take = "";
            RecentList.Clear();
            string path = FilePath;
            try
            {
                if (!File.Exists(path)) return;
                var dto = JsonUtility.FromJson<FileDto>(File.ReadAllText(path, Encoding.UTF8));
                if (dto == null) return;
                _take = AirshipUiBoardScreen.TryTake(dto.take, out var t) ? AirshipUiSelfTest.Name(t) : "";
                Clean(dto.recent, RecentList, RecentMax);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Debug.LogWarning($"ffx airship ui: could not read '{FileName}' ({ex.GetType().Name})");
            }
        }

        private static void Save()
        {
            string dir = Paths.Data;
#if UNITY_EDITOR
            GuardTestWrite(dir);
#endif
            string path = Path.Combine(dir, FileName);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(dir);
                var dto = new FileDto { take = _take, recent = RecentList.ToArray() };
                byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(dto, true));
                try
                {
                    using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"ffx airship ui: could not write '{FileName}' ({ex.GetType().Name})");
            }
        }

#if UNITY_EDITOR
        private static void GuardTestWrite(string directory)
        {
            if (!UserSettings.RealDataGuard) return;
            if (!Paths.IsTemporary(Paths.Data))
                throw new InvalidOperationException(
                    "ffx: a test tried to save the airship screen's prefs while Paths.Data is not a temp folder (" + Paths.Data + ")");
            if (!string.IsNullOrWhiteSpace(directory) && Paths.IsInside(directory, Paths.RealData))
                throw new InvalidOperationException(
                    "ffx: a test tried to write the airship screen's prefs inside the machine's real data folder (" + Paths.RealData + ")");
            if (!Paths.IsTemporary(directory))
                throw new InvalidOperationException(
                    "ffx: a test tried to write the airship screen's prefs outside a temp folder (" + directory + ")");
        }
#endif

        /// <summary>Self-tests: the recent list as given, in memory only (nothing is written).</summary>
        internal static void SeedForSelfTest(IReadOnlyList<int> dests)
        {
            Load();
            RecentList.Clear();
            foreach (int d in dests) if (ValidDest(d) && !RecentList.Contains(d) && RecentList.Count < RecentMax) RecentList.Add(d);
            Version++;
        }

#if UNITY_EDITOR
        /// <summary>Tests: forget what was read (the next use reads the file again).</summary>
        internal static void ResetForTest()
        {
            _loaded = false;
            _take = "";
            RecentList.Clear();
        }
#endif
    }

    /// <summary>
    /// Tells a flight from a refused pick, from the board's phases and the room: the game asked about the pick
    /// (GameAsks), the board let go of the list without it coming back (Off), and the game then leaves the NavMap room:
    /// the airship flew there (the game's question is modal, so its Yes is the only way off the map from it). "No"
    /// brings the list back (Board) and drops the pick, as do <see cref="Patience"/> seconds without leaving. Pure:
    /// the tests feed it frames.
    /// </summary>
    internal struct AirshipUiFlightWatch
    {
        internal const double Patience = 90.0;
        private BoardPhase _last;
        private int _asked, _pending;
        private double _since;

        /// <summary>The destination waiting to land (0: none).</summary>
        internal int Pending => _pending;

        /// <summary>One frame: the board's <paramref name="phase"/> and <paramref name="target"/>, the room the game
        /// stands in (<paramref name="map"/>, 0 while unknown or loading). Returns the destination flown to on the frame
        /// it lands, else 0.</summary>
        internal int Step(BoardPhase phase, int target, int map, double now)
        {
            if (phase == BoardPhase.GameAsks && target > 0) _asked = target;
            if (_last == BoardPhase.GameAsks && phase == BoardPhase.Off && _asked > 0)
            {
                _pending = _asked;
                _since = now;
            }
            if (phase != BoardPhase.GameAsks && phase != BoardPhase.Off) _asked = 0;
            _last = phase;
            if (_pending == 0) return 0;
            if (phase == BoardPhase.Board || now - _since > Patience) { _pending = 0; return 0; }
            if (map <= 0 || map == AirshipMapData.NavMapRoom) return 0;
            int flown = _pending;
            _pending = 0;
            _asked = 0;
            return flown;
        }
    }
}
