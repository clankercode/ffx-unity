// FFXU (lane B137, room-graph-3d): exit story-progress conditions, visited-room evidence, airship unlocks, and warp refusals.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>Evaluated state of an exit against the live save's story progress.</summary>
    public enum ExitLockState : byte
    {
        Open = 0,
        Locked = 1,
        Unknown = 2,
    }

    /// <summary>Classification of an exit's Atel script story-progress condition.</summary>
    public enum ExitConditionKind : byte
    {
        Always = 0,
        Story = 1,
        StoryPartial = 2,
        Unknown = 3,
    }

    /// <summary>Inclusive interval [<see cref="Min"/>, <see cref="Max"/>] over <c>story_progress</c> (0..65535).</summary>
    public readonly struct StoryRange : IEquatable<StoryRange>
    {
        public readonly ushort Min;
        public readonly ushort Max;

        public StoryRange(ushort min, ushort max)
        {
            Min = min;
            Max = max;
        }

        public bool Contains(int story) => story >= Min && story <= Max;

        public string Format()
        {
            if (Min == 0 && Max == ushort.MaxValue) return "any";
            if (Min == Max) return $"= {Min}";
            if (Min == 0) return $"≤ {Max}";
            if (Max == ushort.MaxValue) return $"≥ {Min}";
            return $"{Min}..{Max}";
        }

        public bool Equals(StoryRange other) => Min == other.Min && Max == other.Max;
        public override bool Equals(object? obj) => obj is StoryRange other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Min, Max);
        public override string ToString() => Format();
    }

    /// <summary>
    /// Sound story-progress condition read from a room's Atel event script:
    /// <list type="bullet">
    /// <item><c>story ∈ OpenRanges</c> → provably <see cref="ExitLockState.Open"/>;</item>
    /// <item><c>story ∉ PossibleRanges</c> → provably <see cref="ExitLockState.Locked"/>;</item>
    /// <item>otherwise → <see cref="ExitLockState.Unknown"/> (gated by non-story script flags or unanalyzed).</item>
    /// </list>
    /// </summary>
    public sealed class ExitCondition
    {
        public static readonly ExitCondition Always = new ExitCondition(
            ExitConditionKind.Always,
            new[] { new StoryRange(0, ushort.MaxValue) },
            new[] { new StoryRange(0, ushort.MaxValue) });

        public static readonly ExitCondition Unknown = new ExitCondition(
            ExitConditionKind.Unknown,
            Array.Empty<StoryRange>(),
            new[] { new StoryRange(0, ushort.MaxValue) });

        public ExitConditionKind Kind { get; }
        public StoryRange[] OpenRanges { get; }
        public StoryRange[] PossibleRanges { get; }

        public ExitCondition(ExitConditionKind kind, StoryRange[] openRanges, StoryRange[] possibleRanges)
        {
            Kind = kind;
            OpenRanges = openRanges ?? Array.Empty<StoryRange>();
            PossibleRanges = possibleRanges ?? Array.Empty<StoryRange>();
        }

        public static ExitCondition ForStory(params StoryRange[] ranges)
        {
            var arr = ranges ?? Array.Empty<StoryRange>();
            if (arr.Length == 1 && arr[0].Min == 0 && arr[0].Max == ushort.MaxValue) return Always;
            return new ExitCondition(ExitConditionKind.Story, arr, arr);
        }

        public static ExitCondition ForStoryPartial(StoryRange[] openRanges, StoryRange[] possibleRanges)
        {
            var open = openRanges ?? Array.Empty<StoryRange>();
            var poss = possibleRanges ?? Array.Empty<StoryRange>();
            if (open.Length == 1 && open[0].Min == 0 && open[0].Max == ushort.MaxValue) return Always;
            if (open.Length == 0 && poss.Length == 1 && poss[0].Min == 0 && poss[0].Max == ushort.MaxValue) return Unknown;
            return new ExitCondition(ExitConditionKind.StoryPartial, open, poss);
        }

        /// <summary>Evaluates this condition against the live <paramref name="storyProgress"/> (negative when unavailable).</summary>
        public ExitLockState Evaluate(int storyProgress)
        {
            if (Kind == ExitConditionKind.Always) return ExitLockState.Open;
            if (Kind == ExitConditionKind.Unknown) return ExitLockState.Unknown;
            if (storyProgress < 0) return ExitLockState.Unknown;

            if (ContainsAny(OpenRanges, storyProgress)) return ExitLockState.Open;
            if (!ContainsAny(PossibleRanges, storyProgress)) return ExitLockState.Locked;
            return ExitLockState.Unknown;
        }

        /// <summary>Human-readable summary for the details card and hover tooltip.</summary>
        public string Describe(int storyProgress)
        {
            var state = Evaluate(storyProgress);
            switch (state)
            {
                case ExitLockState.Open:
                    return Kind == ExitConditionKind.Always
                        ? "Open"
                        : $"Open (story {FormatRanges(OpenRanges)})";
                case ExitLockState.Locked:
                    return PossibleRanges.Length == 0
                        ? $"Locked (unreachable; live story {storyProgress})"
                        : $"Locked (needs story {FormatRanges(PossibleRanges)}; live {storyProgress})";
                default:
                    if (Kind == ExitConditionKind.StoryPartial && PossibleRanges.Length > 0 && storyProgress >= 0)
                        return $"Unknown (script flag; story {FormatRanges(PossibleRanges)} OK)";
                    return "Unknown (script condition)";
            }
        }

        public static string FormatRanges(StoryRange[] ranges)
        {
            if (ranges == null || ranges.Length == 0) return "none";
            if (ranges.Length == 1) return ranges[0].Format();
            var sb = new StringBuilder();
            int count = Math.Min(ranges.Length, 3);
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(" or ");
                sb.Append(ranges[i].Format());
            }
            if (ranges.Length > count) sb.Append(" …");
            return sb.ToString();
        }

        private static bool ContainsAny(StoryRange[] ranges, int story)
        {
            for (int i = 0; i < ranges.Length; i++)
                if (ranges[i].Contains(story)) return true;
            return false;
        }

        public JObject ToJson()
        {
            switch (Kind)
            {
                case ExitConditionKind.Always:
                    return new JObject { ["kind"] = "always" };
                case ExitConditionKind.Story:
                    return new JObject { ["kind"] = "story", ["open"] = RangesToJson(OpenRanges) };
                case ExitConditionKind.StoryPartial:
                    return new JObject
                    {
                        ["kind"] = "story_partial",
                        ["open"] = RangesToJson(OpenRanges),
                        ["possible"] = RangesToJson(PossibleRanges),
                    };
                default:
                    return new JObject { ["kind"] = "unknown" };
            }
        }

        public static ExitCondition FromJson(JObject? obj)
        {
            if (obj == null) return Unknown;
            string kind = (string?)obj["kind"] ?? "";
            switch (kind)
            {
                case "always":
                    return Always;
                case "story":
                    return ForStory(ParseRanges(obj["open"] as JArray));
                case "story_partial":
                    return ForStoryPartial(ParseRanges(obj["open"] as JArray), ParseRanges(obj["possible"] as JArray));
                default:
                    return Unknown;
            }
        }

        private static JArray RangesToJson(StoryRange[] ranges)
        {
            var arr = new JArray();
            for (int i = 0; i < ranges.Length; i++)
                arr.Add(new JArray(ranges[i].Min, ranges[i].Max));
            return arr;
        }

        private static StoryRange[] ParseRanges(JArray? arr)
        {
            if (arr == null || arr.Count == 0) return Array.Empty<StoryRange>();
            var list = new List<StoryRange>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is JArray pair && pair.Count >= 2
                    && pair[0].Type == JTokenType.Integer && pair[1].Type == JTokenType.Integer)
                {
                    int lo = Math.Clamp((int)pair[0], 0, ushort.MaxValue);
                    int hi = Math.Clamp((int)pair[1], 0, ushort.MaxValue);
                    if (lo <= hi) list.Add(new StoryRange((ushort)lo, (ushort)hi));
                }
            }
            return list.ToArray();
        }
    }

    /// <summary>Whether the live save confirms the party has been in a room.</summary>
    public enum RoomVisitState : byte
    {
        Unrecorded = 0,
        Visited = 1,
        Current = 2,
    }

    /// <summary>
    /// Decodes the 12 optional airship destination unlock bits stored at <c>g_SaveData + 0x0c81</c>
    /// (<c>unlocked_airship_destinations</c>, <c>u16</c>).
    /// </summary>
    public static class AirshipDestinationTable
    {
        public readonly struct Entry
        {
            public readonly int Bit;
            public readonly string Name;
            public readonly string RegionId;

            public Entry(int bit, string name, string regionId)
            {
                Bit = bit;
                Name = name;
                RegionId = regionId;
            }
        }

        public static readonly Entry[] All =
        {
            new Entry(0,  "Baaj Temple",    "baaj"),
            new Entry(1,  "Sin",            "sin"),
            new Entry(2,  "Omega Ruins",    "omega"),
            new Entry(3,  "Highbridge",     "bevelle"),
            new Entry(4,  "Besaid Ruins 1", "besaid"),
            new Entry(5,  "Mushroom Rock",  "mushroom-rock"),
            new Entry(6,  "Besaid Ruins 2", "besaid"),
            new Entry(7,  "Besaid Falls",   "besaid"),
            new Entry(8,  "Mi'ihen Ruins",  "miihen"),
            new Entry(9,  "Battle Site",    "mushroom-rock"),
            new Entry(10, "Sanubia Sands",  "bikanel"),
            new Entry(11, "Penance",        "airship"),
        };

        public static bool HasRegionUnlock(string regionId, ushort mask)
        {
            if (mask == 0 || string.IsNullOrEmpty(regionId)) return false;
            for (int i = 0; i < All.Length; i++)
            {
                if (((mask >> All[i].Bit) & 1) != 0
                    && string.Equals(All[i].RegionId, regionId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static string FormatForRegion(string regionId, ushort mask)
        {
            if (mask == 0 || string.IsNullOrEmpty(regionId)) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < All.Length; i++)
            {
                if (((mask >> All[i].Bit) & 1) != 0
                    && string.Equals(All[i].RegionId, regionId, StringComparison.Ordinal))
                {
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(All[i].Name);
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>Snapshot of the live save's room-graph fields read from <c>ffxu_room_graph_save_state</c>.</summary>
    public sealed class RoomGraphSaveSnapshot
    {
        public int CurrentMap { get; }
        public int LastMap { get; }
        public int SavedMap { get; }
        public int SavedLastMap { get; }
        public int LastSaveSphereMap { get; }
        public int StoryProgress { get; }
        public uint PlayTime { get; }
        public ushort AirshipDestinations { get; }
        public int[] AffectionRooms { get; }

        public RoomGraphSaveSnapshot(
            int currentMap,
            int lastMap,
            int savedMap,
            int savedLastMap,
            int lastSaveSphereMap,
            int storyProgress,
            uint playTime,
            ushort airshipDestinations,
            int[] affectionRooms)
        {
            CurrentMap = currentMap;
            LastMap = lastMap;
            SavedMap = savedMap;
            SavedLastMap = savedLastMap;
            LastSaveSphereMap = lastSaveSphereMap;
            StoryProgress = storyProgress;
            PlayTime = playTime;
            AirshipDestinations = airshipDestinations;
            AffectionRooms = affectionRooms ?? Array.Empty<int>();
        }

        public static RoomGraphSaveSnapshot? ParseJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            JObject root;
            try { root = JObject.Parse(json!); }
            catch (Exception) { return null; }

            var aff = new List<int>();
            if (root["affectionRooms"] is JArray arr)
            {
                for (int i = 0; i < arr.Count; i++)
                    if (arr[i].Type == JTokenType.Integer) aff.Add((int)arr[i]);
            }

            return new RoomGraphSaveSnapshot(
                currentMap: (int?)root["currentMap"] ?? -1,
                lastMap: (int?)root["lastMap"] ?? 0,
                savedMap: (int?)root["savedMap"] ?? 0,
                savedLastMap: (int?)root["savedLastMap"] ?? 0,
                lastSaveSphereMap: (int?)root["lastSaveSphereMap"] ?? 0,
                storyProgress: (int?)root["storyProgress"] ?? -1,
                playTime: (uint)((long?)root["playTime"] ?? 0L),
                airshipDestinations: (ushort)Math.Clamp((int?)root["airshipDestinations"] ?? 0, 0, ushort.MaxValue),
                affectionRooms: aff.ToArray());
        }
    }

    /// <summary>
    /// Live lock, visit, airship-unlock, and native-refusal state evaluated for the room graph.
    /// Shared by both the 3D and 2D views.
    /// </summary>
    public sealed class RoomGraphLiveState
    {
        public int CurrentMap { get; private set; } = -1;
        public int StoryProgress { get; private set; } = -1;
        public ushort AirshipDestinations { get; private set; }
        public uint LastPlayTime { get; private set; }

        private readonly HashSet<int> _saveVisited = new HashSet<int>();
        private readonly HashSet<int> _sessionVisited = new HashSet<int>();
        private readonly Dictionary<int, string> _refusedRooms = new Dictionary<int, string>();

        public IReadOnlyCollection<int> SaveVisited => _saveVisited;
        public IReadOnlyCollection<int> SessionVisited => _sessionVisited;
        public IReadOnlyDictionary<int, string> RefusedRooms => _refusedRooms;

        /// <summary>Parses JSON from <c>ffxu_map_jump_refused_rooms</c> into a refusal map.</summary>
        public static Dictionary<int, string> ParseRefusedRoomsJson(string? json)
        {
            var dict = new Dictionary<int, string>();
            if (string.IsNullOrWhiteSpace(json)) return dict;
            JObject root;
            try { root = JObject.Parse(json!); }
            catch (Exception) { return dict; }

            foreach (var prop in root.Properties())
            {
                if (int.TryParse(prop.Name, out int map) && prop.Value.Type == JTokenType.String)
                {
                    string reason = (string?)prop.Value ?? "";
                    if (reason.Length > 0) dict[map] = reason;
                }
            }
            return dict;
        }

        public void SetRefusedRooms(IReadOnlyDictionary<int, string>? refused)
        {
            _refusedRooms.Clear();
            if (refused == null) return;
            foreach (var kv in refused)
                if (!string.IsNullOrEmpty(kv.Value)) _refusedRooms[kv.Key] = kv.Value;
        }

        /// <summary>Applies a fresh snapshot read from <c>g_SaveData</c>.</summary>
        public void ApplySaveSnapshot(RoomGraphSaveSnapshot? snap)
        {
            if (snap == null) return;

            // Detect a save reload (play time went backward or story regressed) and reset session history.
            if (LastPlayTime > 0 && (snap.PlayTime < LastPlayTime || (StoryProgress >= 0 && snap.StoryProgress < StoryProgress)))
                _sessionVisited.Clear();

            LastPlayTime = snap.PlayTime;
            CurrentMap = snap.CurrentMap;
            StoryProgress = snap.StoryProgress;
            AirshipDestinations = snap.AirshipDestinations;

            _saveVisited.Clear();
            AddValidMap(_saveVisited, snap.CurrentMap);
            AddValidMap(_saveVisited, snap.LastMap);
            AddValidMap(_saveVisited, snap.SavedMap);
            AddValidMap(_saveVisited, snap.SavedLastMap);
            AddValidMap(_saveVisited, snap.LastSaveSphereMap);
            for (int i = 0; i < snap.AffectionRooms.Length; i++)
                AddValidMap(_saveVisited, snap.AffectionRooms[i]);
            AddValidMap(_sessionVisited, snap.CurrentMap);
        }

        /// <summary>Updates current map and story progress from the per-frame snapshot (no native save read).</summary>
        public void NoteLiveWorld(int currentMap, int storyProgress)
        {
            if (StoryProgress >= 0 && storyProgress >= 0 && storyProgress < StoryProgress)
                _sessionVisited.Clear();
            CurrentMap = currentMap;
            if (storyProgress >= 0) StoryProgress = storyProgress;
            AddValidMap(_sessionVisited, currentMap);
        }

        public void ClearSessionHistory()
        {
            _sessionVisited.Clear();
            _saveVisited.Clear();
            LastPlayTime = 0;
        }

        private static void AddValidMap(HashSet<int> set, int map)
        {
            if (map > 0) set.Add(map);
        }

        public RoomVisitState VisitStateOf(int map)
        {
            if (map >= 0 && map == CurrentMap) return RoomVisitState.Current;
            if (_saveVisited.Contains(map) || _sessionVisited.Contains(map)) return RoomVisitState.Visited;
            return RoomVisitState.Unrecorded;
        }

        public string VisitSummaryOf(int map)
        {
            if (map >= 0 && map == CurrentMap) return "Current room";
            bool inSave = _saveVisited.Contains(map);
            bool inSession = _sessionVisited.Contains(map);
            if (inSave) return "Visited (recorded in save)";
            if (inSession) return "Visited (this session)";
            return "Not recorded in save";
        }

        public string? RefusalOf(int map) => _refusedRooms.TryGetValue(map, out string? reason) ? reason : null;
        public bool IsRefused(int map) => _refusedRooms.ContainsKey(map);

        /// <summary>Evaluates a directed exit <paramref name="fromMap"/> → <paramref name="toMap"/>.</summary>
        public ExitLockState EvaluateExit(RoomGraphModel? model, int fromMap, int toMap)
        {
            if (model == null) return ExitLockState.Unknown;
            var cond = model.GetExitCondition(fromMap, toMap);
            return cond.Evaluate(StoryProgress);
        }

        /// <summary>
        /// Evaluates a merged graph edge: one-way uses <c>From→To</c>; two-way is <see cref="ExitLockState.Open"/>
        /// when either direction is open, <see cref="ExitLockState.Locked"/> when both directions are locked, and
        /// <see cref="ExitLockState.Unknown"/> otherwise.
        /// </summary>
        public ExitLockState EvaluateEdge(RoomGraphModel? model, RoomEdge edge)
        {
            var fwd = EvaluateExit(model, edge.From, edge.To);
            if (!edge.TwoWay) return fwd;
            var rev = EvaluateExit(model, edge.To, edge.From);
            if (fwd == ExitLockState.Open || rev == ExitLockState.Open) return ExitLockState.Open;
            if (fwd == ExitLockState.Locked && rev == ExitLockState.Locked) return ExitLockState.Locked;
            return ExitLockState.Unknown;
        }
    }
}
