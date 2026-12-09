#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>A walk-mesh page as the game's map file has it (field space, y down).</summary>
    public sealed class WalkMesh
    {
        /// <summary>Flat x, y, z in field units.</summary>
        public float[] Vertices = Array.Empty<float>();
        /// <summary>Seven words a triangle: three vertices, three neighbours (-1 none), the kind word.</summary>
        public int[] Triangles = Array.Empty<int>();
        public int TriangleCount => Triangles.Length / 7;
        /// <summary>The kind (bits 0-6 of the word): 0 open, 1 closed to everyone, 14 closed to the player.</summary>
        public int Kind(int triangle) => Triangles[triangle * 7 + 6] & 0x7f;
        /// <summary>Whether the player can never stand on it (kinds 1 and 14, ffx-rust's Sg_IdMatchChr).</summary>
        public bool Blocked(int triangle) { int k = Kind(triangle); return k == 1 || k == 14; }

        /// <summary>The first walk-mesh switch kind: kinds 0x30..0x3f stand for what the game's kind map holds.</summary>
        public const int FirstSwitchKind = 0x30;
        /// <summary>How many switch kinds there are (0x30..0x3f).</summary>
        public const int SwitchKinds = 16;

        /// <summary>Whether <paramref name="kind"/> is a switch kind (0x30..0x3f).</summary>
        public static bool IsSwitchKind(int kind) => kind >= FirstSwitchKind && kind < FirstSwitchKind + SwitchKinds;

        /// <summary>
        /// Lane B167: whether a triangle of <paramref name="kind"/> keeps the player out, as <c>Sg_IdMatchChr</c>
        /// (<c>0x0083e4e0</c>) decides: 1 and 14 do; 2 (everyone but the player), 13 (chocobos) and the rest do not;
        /// a switch kind (0x30..0x3f) stands for its entry in <paramref name="kindMap"/> (the game's
        /// <c>g_ChrIdMapTable</c> for 0x30..0x3f, a whole word, followed again). Scripts set those entries to open and
        /// close parts of a room. Without a map a switch kind is open (the map change clears every entry to 0).
        /// </summary>
        public static bool KindBlocksPlayer(uint kind, uint[]? kindMap)
        {
            // The game follows a chain without a limit; a chain longer than the 16 switch kinds is a loop.
            for (int step = 0; step <= SwitchKinds; step++)
            {
                if (kind == 1 || kind == 14) return true;
                if (kind < FirstSwitchKind || kind >= FirstSwitchKind + SwitchKinds) return false;
                if (kindMap == null || kindMap.Length < SwitchKinds) return false;
                kind = kindMap[kind - FirstSwitchKind];
            }
            return false;
        }

        /// <summary>Lane B167: <see cref="Blocked(int)"/> with switch kinds resolved through <paramref name="kindMap"/>.</summary>
        public bool Blocked(int triangle, uint[]? kindMap) => KindBlocksPlayer((uint)Kind(triangle), kindMap);
    }

    /// <summary>Where the party arrives in the room (Unity space).</summary>
    public readonly struct MapEntrance
    {
        public readonly int Index;
        public readonly Vector3 Position;
        public readonly float Yaw;
        public MapEntrance(int index, Vector3 position, float yaw) { Index = index; Position = position; Yaw = yaw; }
    }

    /// <summary>A trigger that changes the map: its line (or point, A == B) in Unity space and the maps it leads to.</summary>
    public readonly struct MapExit
    {
        public readonly Vector3 A, B;
        public readonly int[] Maps;
        public MapExit(Vector3 a, Vector3 b, int[] maps) { A = a; B = b; Maps = maps; }
        public Vector3 Middle => (A + B) * .5f;
        public bool IsLine => (A - B).sqrMagnitude > 1e-4f;
    }

    /// <summary>
    /// What the room map needs of a level's game data (<c>ffxu_classic_map_game_data</c>): the walk mesh, the
    /// entrances and the exits of the event that runs on the current map number. Everything here is read from
    /// the player's own game files at run time.
    /// </summary>
    public sealed class MapData
    {
        public string Level = "";
        public int Map;
        public WalkMesh? Walk;
        public MapEntrance[] Entrances = Array.Empty<MapEntrance>();
        public MapExit[] Exits = Array.Empty<MapExit>();

        /// <summary>A field-space point in Unity space (the same mapping the actors use).</summary>
        public static Vector3 World(float x, float y, float z) => GameStateView.FieldPoint(new Vector3(x, y, z));

        private static readonly char[] PathSeparators = { '/', '\\' };

        /// <summary>
        /// Short room key from a full level path (e.g. <c>"/map/ptkl/ptkl10/"</c> -&gt; <c>"ptkl10"</c>).
        /// </summary>
        public static string ShortLevel(string? level)
        {
            if (string.IsNullOrWhiteSpace(level)) return "";
            string trimmed = level!.Trim().TrimEnd(PathSeparators);
            int slash = trimmed.LastIndexOfAny(PathSeparators);
            return slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
        }

        /// <summary>
        /// Parses the level's game data for the event of <paramref name="map"/> (the first event with a script
        /// when no event has that number). Returns null for an empty or unusable answer.
        /// </summary>
        public static MapData? Parse(string json, int map)
        {
            if (string.IsNullOrEmpty(json)) return null;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }
            var data = new MapData { Level = (string?)root["level"] ?? "", Map = map };
            JObject? chosen = null;
            if (root["events"] is JArray events)
            {
                foreach (var e in events)
                    if (e is JObject o && (int?)o["map"] == map) { chosen = o; break; }
                if (chosen == null)
                    foreach (var e in events)
                        if (e is JObject o && o["script"] is JObject) { chosen = o; break; }
            }
            var files = root["mapFiles"] as JObject;
            data.Walk = ReadWalk(files, (string?)chosen?["mapFile"]);
            if (chosen?["script"] is JObject script)
            {
                var entrances = new List<MapEntrance>();
                if (script["entrances"] is JArray list)
                    foreach (var e in list)
                        if (Point(e["position"]) is { } p)
                            entrances.Add(new MapEntrance((int?)e["index"] ?? entrances.Count, p, (float?)e["yaw"] ?? 0));
                data.Entrances = entrances.ToArray();
                var exits = new List<MapExit>();
                if (script["workers"] is JArray workers)
                    foreach (var w in workers)
                    {
                        if (w["exits"] is not JArray targets || targets.Count == 0) continue;
                        Vector3 a, b;
                        if (w["line"] is JArray line && line.Count == 2 && Point(line[0]) is { } p0 && Point(line[1]) is { } p1) { a = p0; b = p1; }
                        else if (w["box"] != null && Point(w["point"]) is { } q) a = b = q;
                        else continue; // no place in the script's constants: not shown rather than guessed
                        var maps = new List<int>();
                        foreach (var t in targets)
                            if ((int?)t["map"] is int m && !maps.Contains(m)) maps.Add(m);
                        if (maps.Count == 0) continue;
                        // triggers that share a line (a story's variants of one doorway) are one exit
                        int same = exits.FindIndex(e => (e.A - a).sqrMagnitude < 1 && (e.B - b).sqrMagnitude < 1);
                        if (same < 0) { exits.Add(new MapExit(a, b, maps.ToArray())); continue; }
                        foreach (int m in exits[same].Maps)
                            if (!maps.Contains(m)) maps.Add(m);
                        maps.Sort();
                        exits[same] = new MapExit(a, b, maps.ToArray());
                    }
                data.Exits = exits.ToArray();
            }
            return data;
        }

        private static Vector3? Point(JToken? t)
        {
            if (t is not JArray a || a.Count < 3) return null;
            float x = (float)a[0], y = (float)a[1], z = (float)a[2];
            if (float.IsNaN(x + y + z) || float.IsInfinity(x + y + z)) return null;
            return World(x, y, z);
        }

        /// <summary>
        /// The event's map file's lowest walk-mesh page (page 0 on all but one map; page 7 is the 1000-unit
        /// quad of section 9, never the room's floor).
        /// </summary>
        private static WalkMesh? ReadWalk(JObject? files, string? wanted)
        {
            if (files == null) return null;
            JToken? file = wanted != null ? files[wanted] : null;
            if (file == null)
                foreach (var p in files.Properties())
                    if (p.Value["walkMeshes"] is JArray any && any.Count > 0) { file = p.Value; break; }
            if (file?["walkMeshes"] is not JArray pages) return null;
            JToken? best = null;
            int bestPage = 7;
            foreach (var page in pages)
            {
                int n = (int?)page["page"] ?? 7;
                if (n < bestPage) { best = page; bestPage = n; }
            }
            if (best?["vertices"] is not JArray v || best["triangles"] is not JArray t || v.Count < 9 || t.Count < 7) return null;
            var mesh = new WalkMesh { Vertices = new float[v.Count - v.Count % 3], Triangles = new int[t.Count - t.Count % 7] };
            for (int i = 0; i < mesh.Vertices.Length; i++) mesh.Vertices[i] = (float)v[i];
            for (int i = 0; i < mesh.Triangles.Length; i++) mesh.Triangles[i] = (int)(long)t[i];
            int count = mesh.Vertices.Length / 3;
            for (int i = 0; i < mesh.TriangleCount; i++)
                for (int k = 0; k < 3; k++)
                    if ((uint)mesh.Triangles[i * 7 + k] >= (uint)count) return null;
            return mesh;
        }

        /// <summary>
        /// The places' names by map number from the map catalogue (<c>ffxu_classic_map_catalogue</c> asked for
        /// one language): the game's own text, decoded from the player's files.
        /// </summary>
        public static Dictionary<int, string> ParsePlaces(string json, string? language = null)
        {
            var places = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(json)) return places;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return places; }
            if (root["levels"] is not JArray levels) return places;
            // the catalogue names its languages by the game's own codes ("us" for English)
            language ??= (string?)(root["languages"] as JArray)?[0] ?? "us";
            foreach (var level in levels)
            {
                if (level["events"] is not JArray events) continue;
                foreach (var e in events)
                {
                    if ((int?)e["map"] is not int map || places.ContainsKey(map)) continue;
                    string? name = (string?)e["place"]?[language] ?? (string?)level["place"]?[language];
                    if (!string.IsNullOrWhiteSpace(name)) places[map] = name!.Trim();
                }
            }
            return places;
        }
    }

    /// <summary>A way over the walk mesh's open triangles, for the check that walks the player to an exit.</summary>
    public static class MapRoute
    {
        /// <summary>
        /// Points to walk through from <paramref name="from"/> to <paramref name="to"/> (Unity space): the middle of
        /// each edge crossed, then <paramref name="to"/>. Empty when the two are not joined by open floor.
        /// </summary>
        public static List<Vector3> Find(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            // breadth first from the goal: each triangle's next step towards it
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        /// <summary>The middle of the edge two neighbours share (edge k joins corners k and k + 1).</summary>
        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        /// <summary>The open triangle under a point (the nearest in height), else the one whose middle is nearest.</summary>
        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);
    }
}
