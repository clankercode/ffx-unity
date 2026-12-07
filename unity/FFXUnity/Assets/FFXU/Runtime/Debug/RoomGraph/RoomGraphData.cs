// FFXU (lane B64, room-graph): room catalogue, script exits, edge merging, and disk cache.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Interop;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>One field room in the room graph.</summary>
    public sealed class RoomNode
    {
        public int Map { get; }
        public string EventName { get; }
        public string Level { get; }
        public string Code { get; }
        public string Place { get; }
        public string RegionId { get; }
        /// <summary>Unique destination map numbers that are also rooms in the graph (sorted, no self-loop).</summary>
        public int[] Exits { get; internal set; } = Array.Empty<int>();
        /// <summary>Unique destination map numbers not present as field rooms in the catalogue (sorted).</summary>
        public int[] ExternalExits { get; internal set; } = Array.Empty<int>();
        /// <summary>Unique source map numbers in the graph that exit into this room (sorted).</summary>
        public int[] Incoming { get; internal set; } = Array.Empty<int>();
        /// <summary>Unique entrance ids (0..255, sorted) targeted by script exits into this room (lane B66).</summary>
        public int[] Entrances { get; internal set; } = Array.Empty<int>();

        public RoomNode(int map, string eventName, string level, string code, string place, string regionId)
        {
            Map = map;
            EventName = eventName;
            Level = level;
            Code = code;
            Place = place;
            RegionId = regionId;
        }

        /// <summary>Display label: place name when available, else the level leaf or event name.</summary>
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Place)) return Place;
                if (!string.IsNullOrWhiteSpace(EventName)) return EventName;
                return "Map " + Map;
            }
        }

        private static readonly string[] PlaceSeparators = { " - ", " – ", "・", ": ", "：" };

        /// <summary>Compact label for zoomed-in nodes (strips leading region prefix like "Besaid - " or "ビサイド島・").</summary>
        public string ShortName
        {
            get
            {
                string name = DisplayName;
                for (int i = 0; i < PlaceSeparators.Length; i++)
                {
                    string sep = PlaceSeparators[i];
                    int at = name.IndexOf(sep, StringComparison.Ordinal);
                    if (at > 0 && at + sep.Length < name.Length)
                        return name.Substring(at + sep.Length).Trim();
                }
                return name;
            }
        }
    }

    /// <summary>A merged edge between two rooms in the graph.</summary>
    public readonly struct RoomEdge : IEquatable<RoomEdge>
    {
        public readonly int From;
        public readonly int To;
        public readonly bool TwoWay;
        public readonly bool CrossRegion;

        public RoomEdge(int from, int to, bool twoWay, bool crossRegion)
        {
            From = from;
            To = to;
            TwoWay = twoWay;
            CrossRegion = crossRegion;
        }

        public bool Equals(RoomEdge other) =>
            From == other.From && To == other.To && TwoWay == other.TwoWay && CrossRegion == other.CrossRegion;
        public override bool Equals(object? obj) => obj is RoomEdge other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(From, To, TwoWay, CrossRegion);
    }

    /// <summary>The complete room graph dataset (rooms, merged edges, exit conditions, and cache identity).</summary>
    public sealed class RoomGraphModel
    {
        public string CacheKey { get; }
        public string Language { get; }
        public IReadOnlyList<RoomNode> Rooms { get; }
        public IReadOnlyList<RoomEdge> Edges { get; }
        public IReadOnlyDictionary<int, RoomNode> RoomsByMap { get; }
        public IReadOnlyDictionary<(int From, int To), ExitCondition> ExitConditions { get; }

        public RoomGraphModel(
            string cacheKey,
            string language,
            IReadOnlyList<RoomNode> rooms,
            IReadOnlyList<RoomEdge> edges,
            IReadOnlyDictionary<int, RoomNode> roomsByMap,
            IReadOnlyDictionary<(int From, int To), ExitCondition>? exitConditions = null)
        {
            CacheKey = cacheKey;
            Language = language;
            Rooms = rooms;
            Edges = edges;
            RoomsByMap = roomsByMap;
            ExitConditions = exitConditions ?? new Dictionary<(int From, int To), ExitCondition>();
        }

        /// <summary>Returns the analyzed Atel script condition for exit <paramref name="fromMap"/> → <paramref name="toMap"/>, or <see cref="ExitCondition.Unknown"/>.</summary>
        public ExitCondition GetExitCondition(int fromMap, int toMap) =>
            ExitConditions.TryGetValue((fromMap, toMap), out var cond) ? cond : ExitCondition.Unknown;
    }

    /// <summary>Result of loading the room graph (from disk cache or live game archive).</summary>
    public readonly struct RoomGraphLoadResult
    {
        public readonly RoomGraphModel Model;
        public readonly bool FromCache;
        public readonly double ElapsedMs;

        public RoomGraphLoadResult(RoomGraphModel model, bool fromCache, double elapsedMs)
        {
            Model = model;
            FromCache = fromCache;
            ElapsedMs = elapsedMs;
        }
    }

    /// <summary>
    /// Reads all field rooms and script exits from the game archive off the main thread, merges two-way edges,
    /// and caches the result as JSON under <c>&lt;Paths.Data&gt;/debug/room-graph.json</c>.
    /// </summary>
    public static class RoomGraphData
    {
        public const int SchemaVersion = 4; // v4: B137 review: stricter exit conditions (exits.rs)
        private const int FallbackMaxInFlight = 4;

        /// <summary>Location of the JSON cache under the data folder.</summary>
        public static string CachePath(string dataDir) => Path.Combine(dataDir, "debug", "room-graph.json");

        /// <summary>
        /// Builds a cache identity key from the game files' sizes and UTC timestamps plus language and schema version.
        /// Contains no absolute paths or machine-specific names.
        /// </summary>
        public static string ComputeCacheKey(string? gameDir, string language)
        {
            string lang = string.IsNullOrWhiteSpace(language) ? "us" : language.Trim().ToLowerInvariant();
            string vbfSig = FileSignature(gameDir != null ? Path.Combine(gameDir, "data", "FFX_Data.vbf") : null);
            string exeSig = FileSignature(gameDir != null ? Path.Combine(gameDir, "FFX.exe") : null);
            return $"v{SchemaVersion}|lang:{lang}|vbf:{vbfSig}|exe:{exeSig}";
        }

        private static string FileSignature(string? path)
        {
            if (string.IsNullOrEmpty(path)) return "none";
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return "missing";
                return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
            }
            catch (Exception)
            {
                return "err";
            }
        }

        /// <summary>
        /// Builds a <see cref="RoomGraphModel"/> from raw <see cref="RoomNode"/>s and raw exit map lists.
        /// Merges reciprocal <c>(A-&gt;B, B-&gt;A)</c> pairs into one two-way edge, drops self-loops,
        /// and separates exits to maps not in the graph into <see cref="RoomNode.ExternalExits"/>.
        /// </summary>
        public static RoomGraphModel BuildModel(
            string cacheKey,
            string language,
            IEnumerable<RoomNode> rawRooms,
            IReadOnlyDictionary<int, IReadOnlyList<int>> rawExits) =>
            BuildModel(cacheKey, language, rawRooms, rawExits, null);

        /// <summary>
        /// Builds a <see cref="RoomGraphModel"/> from raw <see cref="RoomNode"/>s, raw exit map lists,
        /// optional known destination entrances per room, and optional per-exit story conditions.
        /// </summary>
        public static RoomGraphModel BuildModel(
            string cacheKey,
            string language,
            IEnumerable<RoomNode> rawRooms,
            IReadOnlyDictionary<int, IReadOnlyList<int>> rawExits,
            IReadOnlyDictionary<int, IReadOnlyList<int>>? rawEntrances,
            IReadOnlyDictionary<(int From, int To), ExitCondition>? rawConditions = null)
        {
            var rooms = new List<RoomNode>();
            var byMap = new Dictionary<int, RoomNode>();
            foreach (var r in rawRooms)
            {
                if (byMap.ContainsKey(r.Map)) continue;
                byMap[r.Map] = r;
                rooms.Add(r);
            }
            rooms.Sort((a, b) => a.Map.CompareTo(b.Map));

            var directed = new HashSet<(int From, int To)>();
            var incomingByMap = new Dictionary<int, List<int>>(rooms.Count);
            foreach (var r in rooms) incomingByMap[r.Map] = new List<int>();

            foreach (var r in rooms)
            {
                var inGraph = new List<int>();
                var external = new List<int>();
                if (rawExits.TryGetValue(r.Map, out var targets) && targets != null)
                {
                    foreach (int target in targets)
                    {
                        if (target == r.Map || target < 0) continue;
                        if (byMap.ContainsKey(target))
                        {
                            if (!inGraph.Contains(target))
                            {
                                inGraph.Add(target);
                                directed.Add((r.Map, target));
                                incomingByMap[target].Add(r.Map);
                            }
                        }
                        else if (!external.Contains(target))
                        {
                            external.Add(target);
                        }
                    }
                }
                inGraph.Sort();
                external.Sort();
                r.Exits = inGraph.ToArray();
                r.ExternalExits = external.ToArray();

                if (rawEntrances != null && rawEntrances.TryGetValue(r.Map, out var ents) && ents != null && ents.Count > 0)
                {
                    var unique = new List<int>(ents.Count);
                    foreach (int e in ents)
                        if (e >= 0 && e <= 255 && !unique.Contains(e)) unique.Add(e);
                    unique.Sort();
                    r.Entrances = unique.ToArray();
                }
                else
                {
                    r.Entrances = Array.Empty<int>();
                }
            }

            foreach (var r in rooms)
            {
                var inc = incomingByMap[r.Map];
                inc.Sort();
                r.Incoming = inc.ToArray();
            }

            var edges = new List<RoomEdge>();
            var seenPair = new HashSet<(int A, int B)>();
            foreach (var r in rooms)
            {
                int a = r.Map;
                foreach (int b in r.Exits)
                {
                    bool reciprocal = directed.Contains((b, a));
                    if (reciprocal)
                    {
                        int lo = a < b ? a : b;
                        int hi = a < b ? b : a;
                        if (!seenPair.Add((lo, hi))) continue;
                        bool cross = !string.Equals(byMap[lo].RegionId, byMap[hi].RegionId, StringComparison.Ordinal);
                        edges.Add(new RoomEdge(lo, hi, twoWay: true, crossRegion: cross));
                    }
                    else
                    {
                        bool cross = !string.Equals(byMap[a].RegionId, byMap[b].RegionId, StringComparison.Ordinal);
                        edges.Add(new RoomEdge(a, b, twoWay: false, crossRegion: cross));
                    }
                }
            }
            edges.Sort((x, y) =>
            {
                int c = x.CrossRegion.CompareTo(y.CrossRegion);
                if (c != 0) return c;
                c = x.From.CompareTo(y.From);
                return c != 0 ? c : x.To.CompareTo(y.To);
            });

            var conditions = new Dictionary<(int From, int To), ExitCondition>();
            if (rawConditions != null)
            {
                foreach (var kv in rawConditions)
                    if (byMap.ContainsKey(kv.Key.From)) conditions[kv.Key] = kv.Value;
            }

            return new RoomGraphModel(cacheKey, language, rooms, edges, byMap, conditions);
        }

        /// <summary>Parses <c>ClassicMapCatalogue</c> JSON and <c>ClassicAllMapExits</c> JSON into a graph model.</summary>
        public static RoomGraphModel ParseCatalogueAndExits(
            string catalogueJson,
            string? exitsJson,
            string language,
            string cacheKey)
        {
            var rawRooms = ParseCatalogueRooms(catalogueJson, language);
            var rawExits = ParseExitsJson(exitsJson);
            var rawEntrances = ParseEntrancesJson(exitsJson);
            var rawConditions = ParseConditionsJson(exitsJson);
            return BuildModel(cacheKey, language, rawRooms, rawExits, rawEntrances, rawConditions);
        }

        /// <summary>Parses every field room from <c>ClassicMapCatalogue</c> JSON.</summary>
        public static List<RoomNode> ParseCatalogueRooms(string catalogueJson, string? language = null)
        {
            var rooms = new List<RoomNode>();
            if (string.IsNullOrWhiteSpace(catalogueJson)) return rooms;
            JObject root;
            try { root = JObject.Parse(catalogueJson); }
            catch (JsonException) { return rooms; }
            if (root["levels"] is not JArray levels) return rooms;
            string lang = !string.IsNullOrWhiteSpace(language)
                ? language!
                : (string?)(root["languages"] as JArray)?[0] ?? "us";

            var seen = new HashSet<int>();
            foreach (var levelToken in levels)
            {
                if (levelToken is not JObject levelObj) continue;
                string kind = (string?)levelObj["kind"] ?? "";
                if (!string.Equals(kind, "field", StringComparison.OrdinalIgnoreCase)) continue;
                string levelPath = (string?)levelObj["level"] ?? "";
                string code = (string?)levelObj["code"] ?? RoomGraphRegions.ExtractCode(levelPath);
                string regionId = RoomGraphRegions.ForLevelOrCode(code.Length > 0 ? code : levelPath).Id;
                string? levelPlace = (string?)levelObj["place"]?[lang];

                if (levelObj["events"] is not JArray events) continue;
                foreach (var evToken in events)
                {
                    if (evToken is not JObject evObj) continue;
                    if ((int?)evObj["map"] is not int map || !seen.Add(map)) continue;
                    string eventName = (string?)evObj["name"] ?? "";
                    string place = ((string?)evObj["place"]?[lang] ?? levelPlace ?? "").Trim();
                    rooms.Add(new RoomNode(map, eventName, levelPath, code, place, regionId));
                }
            }
            rooms.Sort((a, b) => a.Map.CompareTo(b.Map));
            return rooms;
        }

        /// <summary>Parses <c>{"maps":{"70":[69,71],...}}</c> from <c>ClassicAllMapExits</c>.</summary>
        public static Dictionary<int, IReadOnlyList<int>> ParseExitsJson(string? exitsJson) =>
            ParseIntMapJson(exitsJson, "maps");

        /// <summary>Parses <c>{"entrances":{"70":[0,1,2],...}}</c> from <c>ClassicAllMapExits</c> (lane B66).</summary>
        public static Dictionary<int, IReadOnlyList<int>> ParseEntrancesJson(string? exitsJson) =>
            ParseIntMapJson(exitsJson, "entrances");

        /// <summary>Parses <c>{"conditions":{"70":{"17":{"kind":"always"},...}}}</c> from <c>ClassicAllMapExits</c> (lane B137).</summary>
        public static Dictionary<(int From, int To), ExitCondition> ParseConditionsJson(string? exitsJson)
        {
            var result = new Dictionary<(int From, int To), ExitCondition>();
            if (string.IsNullOrWhiteSpace(exitsJson)) return result;
            JObject root;
            try { root = JObject.Parse(exitsJson!); }
            catch (JsonException) { return result; }
            if (root["conditions"] is not JObject condsObj) return result;
            foreach (var fromProp in condsObj.Properties())
            {
                if (!int.TryParse(fromProp.Name, out int fromMap)) continue;
                if (fromProp.Value is not JObject targetsObj) continue;
                foreach (var toProp in targetsObj.Properties())
                {
                    if (!int.TryParse(toProp.Name, out int toMap)) continue;
                    result[(fromMap, toMap)] = ExitCondition.FromJson(toProp.Value as JObject);
                }
            }
            return result;
        }

        private static Dictionary<int, IReadOnlyList<int>> ParseIntMapJson(string? json, string key)
        {
            var result = new Dictionary<int, IReadOnlyList<int>>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            JObject root;
            try { root = JObject.Parse(json!); }
            catch (JsonException) { return result; }
            if (root[key] is not JObject mapsObj) return result;
            foreach (var prop in mapsObj.Properties())
            {
                if (!int.TryParse(prop.Name, out int map)) continue;
                if (prop.Value is not JArray arr) continue;
                var list = new List<int>(arr.Count);
                foreach (var item in arr)
                    if (item.Type == JTokenType.Integer) list.Add((int)item);
                result[map] = list;
            }
            return result;
        }

        /// <summary>Serializes a <see cref="RoomGraphModel"/> to JSON for disk caching.</summary>
        public static string SerializeCache(RoomGraphModel model)
        {
            var roomsArr = new JArray();
            foreach (var r in model.Rooms)
            {
                var exitsArr = new JArray();
                foreach (int e in r.Exits) exitsArr.Add(e);
                foreach (int e in r.ExternalExits) exitsArr.Add(e);
                var entArr = new JArray();
                foreach (int e in r.Entrances) entArr.Add(e);
                JObject? condObj = null;
                foreach (int target in r.Exits)
                {
                    if (model.ExitConditions.TryGetValue((r.Map, target), out var cond))
                    {
                        condObj ??= new JObject();
                        condObj[target.ToString()] = cond.ToJson();
                    }
                }
                foreach (int target in r.ExternalExits)
                {
                    if (model.ExitConditions.TryGetValue((r.Map, target), out var cond))
                    {
                        condObj ??= new JObject();
                        condObj[target.ToString()] = cond.ToJson();
                    }
                }
                var roomObj = new JObject
                {
                    ["map"] = r.Map,
                    ["event"] = r.EventName,
                    ["level"] = r.Level,
                    ["code"] = r.Code,
                    ["place"] = r.Place,
                    ["region"] = r.RegionId,
                    ["exits"] = exitsArr,
                    ["entrances"] = entArr,
                };
                if (condObj != null) roomObj["conditions"] = condObj;
                roomsArr.Add(roomObj);
            }
            var root = new JObject
            {
                ["schema"] = SchemaVersion,
                ["key"] = model.CacheKey,
                ["language"] = model.Language,
                ["rooms"] = roomsArr,
            };
            return root.ToString(Formatting.None);
        }

        /// <summary>Deserializes a cached JSON string; returns null if invalid, outdated, or key mismatches.</summary>
        public static RoomGraphModel? DeserializeCache(string json, string expectedKey)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (JsonException) { return null; }
            if ((int?)root["schema"] != SchemaVersion) return null;
            string key = (string?)root["key"] ?? "";
            if (!string.Equals(key, expectedKey, StringComparison.Ordinal)) return null;
            string lang = (string?)root["language"] ?? "us";
            if (root["rooms"] is not JArray roomsArr || roomsArr.Count == 0) return null;

            var rooms = new List<RoomNode>(roomsArr.Count);
            var rawExits = new Dictionary<int, IReadOnlyList<int>>(roomsArr.Count);
            var rawEntrances = new Dictionary<int, IReadOnlyList<int>>(roomsArr.Count);
            var rawConditions = new Dictionary<(int From, int To), ExitCondition>();
            foreach (var token in roomsArr)
            {
                if (token is not JObject o) continue;
                if ((int?)o["map"] is not int map) continue;
                string ev = (string?)o["event"] ?? "";
                string level = (string?)o["level"] ?? "";
                string code = (string?)o["code"] ?? RoomGraphRegions.ExtractCode(level);
                string place = (string?)o["place"] ?? "";
                // Re-resolve region through the current table so region-table updates take effect cleanly
                string regionId = RoomGraphRegions.ForLevelOrCode(code.Length > 0 ? code : level).Id;
                rooms.Add(new RoomNode(map, ev, level, code, place, regionId));
                var exits = new List<int>();
                if (o["exits"] is JArray arr)
                    foreach (var item in arr)
                        if (item.Type == JTokenType.Integer) exits.Add((int)item);
                rawExits[map] = exits;
                if (o["entrances"] is JArray entArr)
                {
                    var ents = new List<int>(entArr.Count);
                    foreach (var item in entArr)
                        if (item.Type == JTokenType.Integer) ents.Add((int)item);
                    rawEntrances[map] = ents;
                }
                if (o["conditions"] is JObject condObj)
                {
                    foreach (var prop in condObj.Properties())
                    {
                        if (int.TryParse(prop.Name, out int toMap))
                            rawConditions[(map, toMap)] = ExitCondition.FromJson(prop.Value as JObject);
                    }
                }
            }
            if (rooms.Count == 0) return null;
            return BuildModel(key, lang, rooms, rawExits, rawEntrances, rawConditions);
        }

        /// <summary>Tries to read and validate the on-disk cache.</summary>
        public static RoomGraphModel? TryLoadCache(string path, string expectedKey)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string json = File.ReadAllText(path, Encoding.UTF8);
                return DeserializeCache(json, expectedKey);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Atomically writes the cache JSON to <paramref name="path"/>.</summary>
        public static void SaveCache(string path, RoomGraphModel model)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = SerializeCache(model);
            string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                throw;
            }
        }

        /// <summary>
        /// Loads the room graph off the main thread: uses the disk cache when its identity key matches,
        /// otherwise reads the catalogue and script exits from the archive and writes the cache.
        /// </summary>
        public static Task<RoomGraphLoadResult> LoadAsync(
            FfxGame game,
            string? gameDir,
            string dataDir,
            string language,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                string key = ComputeCacheKey(gameDir, language);
                string cachePath = CachePath(dataDir);
                var cached = TryLoadCache(cachePath, key);
                if (cached != null)
                {
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    return new RoomGraphLoadResult(cached, fromCache: true, ms);
                }

                cancellationToken.ThrowIfCancellationRequested();
                string catalogueJson = game.ClassicMapCatalogue(language);
                cancellationToken.ThrowIfCancellationRequested();
                var rooms = ParseCatalogueRooms(catalogueJson, language);

                IReadOnlyDictionary<int, IReadOnlyList<int>> rawExits;
                IReadOnlyDictionary<int, IReadOnlyList<int>>? rawEntrances = null;
                IReadOnlyDictionary<(int From, int To), ExitCondition>? rawConditions = null;
                string? batchExitsJson = game.ClassicAllMapExits();
                if (!string.IsNullOrWhiteSpace(batchExitsJson))
                {
                    rawExits = ParseExitsJson(batchExitsJson);
                    rawEntrances = ParseEntrancesJson(batchExitsJson);
                    rawConditions = ParseConditionsJson(batchExitsJson);
                }
                else
                {
                    // Fallback when running against an older native library without ffxu_classic_all_map_exits:
                    // query per-map exits with at most FallbackMaxInFlight requests active at once.
                    rawExits = ReadExitsQueued(game, rooms, cancellationToken);
                }

                var model = BuildModel(key, language, rooms, rawExits, rawEntrances, rawConditions);
                try { SaveCache(cachePath, model); }
                catch (Exception e) { Debug.LogWarning($"ffx room-graph: could not write cache ({e.Message})"); }

                double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                return new RoomGraphLoadResult(model, fromCache: false, elapsedMs);
            }, cancellationToken);
        }

        private static Dictionary<int, IReadOnlyList<int>> ReadExitsQueued(
            FfxGame game,
            IReadOnlyList<RoomNode> rooms,
            CancellationToken cancellationToken)
        {
            var result = new Dictionary<int, IReadOnlyList<int>>(rooms.Count);
            var inFlight = new List<(int Map, long StartedAt)>(FallbackMaxInFlight);
            int nextIndex = 0;
            long timeoutTicks = System.Diagnostics.Stopwatch.Frequency * 5;

            while (nextIndex < rooms.Count || inFlight.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                while (inFlight.Count < FallbackMaxInFlight && nextIndex < rooms.Count)
                {
                    int map = rooms[nextIndex++].Map;
                    var ready = game.MapExits(map);
                    if (ready.HasValue) result[map] = ready.Value.Maps;
                    else inFlight.Add((map, now));
                }
                if (inFlight.Count == 0) break;
                Thread.Sleep(10);
                now = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = inFlight.Count - 1; i >= 0; i--)
                {
                    var item = inFlight[i];
                    var ready = game.MapExits(item.Map);
                    if (ready.HasValue)
                    {
                        result[item.Map] = ready.Value.Maps;
                        inFlight.RemoveAt(i);
                    }
                    else if (now - item.StartedAt > timeoutTicks)
                    {
                        result[item.Map] = Array.Empty<int>();
                        inFlight.RemoveAt(i);
                    }
                }
            }
            return result;
        }
    }
}
