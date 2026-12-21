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

        /// <summary>
        /// Lane B579: whether <paramref name="point"/> (Unity space) lies over the triangle of the corners <paramref name="a"/>,
        /// <paramref name="b"/> and <paramref name="c"/> (Unity space), and how high the floor is there. False for a triangle
        /// seen edge-on from above.
        /// </summary>
        internal static bool HeightOver(in Vector3 a, in Vector3 b, in Vector3 c, Vector3 point, out float height)
        {
            float area = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
            if (Mathf.Abs(area) < 1e-6f) { height = 0; return false; }
            // where the point is in the triangle (the same weights the floor field is baked with)
            float u = ((b.x - point.x) * (c.z - point.z) - (b.z - point.z) * (c.x - point.x)) / area;
            float v = ((c.x - point.x) * (a.z - point.z) - (c.z - point.z) * (a.x - point.x)) / area;
            float w = 1 - u - v;
            if (u < -1e-5f || v < -1e-5f || w < -1e-5f) { height = 0; return false; }
            height = a.y * u + b.y * v + c.y * w;
            return true;
        }
    }

    /// <summary>
    /// Lane B579: the floor under one patch of ground, read from a walk mesh once so that many points of the patch are
    /// answered cheaply: the triangles the player can stand on whose ground box meets the patch, by their corners in Unity
    /// space. The mesh is passed over once here, where asking the whole mesh for every point would pass over it once a
    /// point (a room of many triangles asked at over a hundred points: a stalled frame). Made between rooms by
    /// <see cref="MapForcedLines"/>; a frame only reads the arrows made from it.
    /// </summary>
    internal sealed class MapFloorNear
    {
        /// <summary>The triangles kept, three corners each.</summary>
        private readonly Vector3[] _corners;

        /// <summary>
        /// The floor of <paramref name="walk"/> under the box on the ground from (<paramref name="minX"/>,
        /// <paramref name="minZ"/>) to (<paramref name="maxX"/>, <paramref name="maxZ"/>), Unity space. Every point asked of
        /// it has to lie in that box: a triangle under such a point meets the box, so none that could answer is left out.
        /// </summary>
        public MapFloorNear(WalkMesh walk, float minX, float minZ, float maxX, float maxZ)
        {
            var near = new List<Vector3>(64);
            for (int t = 0; t < walk.TriangleCount; t++)
            {
                if (walk.Blocked(t)) continue;
                int a = walk.Triangles[t * 7], b = walk.Triangles[t * 7 + 1], c = walk.Triangles[t * 7 + 2];
                var pa = MapData.World(walk.Vertices[a * 3], walk.Vertices[a * 3 + 1], walk.Vertices[a * 3 + 2]);
                var pb = MapData.World(walk.Vertices[b * 3], walk.Vertices[b * 3 + 1], walk.Vertices[b * 3 + 2]);
                var pc = MapData.World(walk.Vertices[c * 3], walk.Vertices[c * 3 + 1], walk.Vertices[c * 3 + 2]);
                if (Mathf.Min(pa.x, pb.x, pc.x) > maxX || Mathf.Max(pa.x, pb.x, pc.x) < minX
                    || Mathf.Min(pa.z, pb.z, pc.z) > maxZ || Mathf.Max(pa.z, pb.z, pc.z) < minZ) continue;
                near.Add(pa); near.Add(pb); near.Add(pc);
            }
            _corners = near.ToArray();
        }

        /// <summary>
        /// Whether the player's floor lies straight under <paramref name="point"/> (Unity space) among these triangles, and
        /// how high it is there. Of the triangles whose ground footprint holds the point, the one whose height there lies
        /// nearest the point's own is taken (a room of two floors can have both under one spot). False where none is: off
        /// the mesh, over a triangle the player cannot enter, or over one seen edge-on from above. Allocates nothing.
        /// </summary>
        public bool TryHeight(Vector3 point, out float height)
        {
            height = 0;
            bool found = false;
            float least = float.MaxValue;
            var corners = _corners;
            for (int i = 0; i < corners.Length; i += 3)
            {
                var a = corners[i]; var b = corners[i + 1]; var c = corners[i + 2];
                if (point.x < Mathf.Min(a.x, b.x, c.x) - 1e-3f || point.x > Mathf.Max(a.x, b.x, c.x) + 1e-3f
                    || point.z < Mathf.Min(a.z, b.z, c.z) - 1e-3f || point.z > Mathf.Max(a.z, b.z, c.z) + 1e-3f) continue;
                if (!WalkMesh.HeightOver(a, b, c, point, out float y)) continue;
                float away = Mathf.Abs(y - point.y);
                if (away < least) { least = away; height = y; found = true; }
            }
            return found;
        }
    }

    /// <summary>
    /// An event line trigger of the room's script (lane B579): a worker of type 2 with a line, that is no exit. Whether
    /// the script lets the player cross it both ways is not in this data: <see cref="MapForcedLines"/> takes that from the
    /// native reader of the script.
    /// </summary>
    public readonly struct MapEventLine
    {
        /// <summary>The worker's index in the event's script: what the native reader's rows name.</summary>
        public readonly int Worker;
        /// <summary>The line's ends (Unity space).</summary>
        public readonly Vector3 A, B;
        public MapEventLine(int worker, Vector3 a, Vector3 b) { Worker = worker; A = a; B = b; }
        public Vector3 Middle => (A + B) * .5f;
        /// <summary>Whether it has length on the ground: a trigger given one point twice is a point, and says no way.</summary>
        public bool IsLine => (A.x - B.x) * (A.x - B.x) + (A.z - B.z) * (A.z - B.z) > 1e-4f;
        /// <summary>Unit vector across the line on the ground; zero when <see cref="IsLine"/> is false. Either side is as good: the floor says which lies higher.</summary>
        public Vector3 Normal
        {
            get
            {
                var n = new Vector3(A.z - B.z, 0, B.x - A.x);
                return n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.zero;
            }
        }
    }

    /// <summary>
    /// One passage a room's script forces one way (lane B579), as the map draws it: an event line trigger the native
    /// reader gave a verdict, with the arrow's place and the way it points.
    /// </summary>
    public readonly struct MapForcedLine
    {
        /// <summary>The event line trigger's worker in the room's script.</summary>
        public readonly int Worker;
        /// <summary><see cref="MapForcedLines.Up"/> or <see cref="MapForcedLines.Down"/>: the floor the player is carried to.</summary>
        public readonly int Direction;
        /// <summary>Where the arrow stands: the line's middle (Unity space).</summary>
        public readonly Vector3 Position;
        /// <summary>Unit vector on the ground (Unity space), towards the side the player may go.</summary>
        public readonly Vector3 Allowed;
        public MapForcedLine(int worker, int direction, Vector3 position, Vector3 allowed) { Worker = worker; Direction = direction; Position = position; Allowed = allowed; }

        /// <summary>The way the arrow faces (the game's yaw in radians, as <see cref="MapMarker.Facing"/> takes it).</summary>
        public float Facing => Mathf.Atan2(Allowed.z, Allowed.x);
        /// <summary>Its marker: a small <see cref="MarkerKind.OneWay"/> arrow. Makes nothing on the heap.</summary>
        public MapMarker Marker
        {
            get
            {
                var marker = MapMarker.Of(MarkerKind.OneWay, Position);
                marker.Facing = Facing;
                return marker;
            }
        }
    }

    /// <summary>
    /// Lane B579 (sin-forced-paths): which of a room's event line triggers the map draws a one-way arrow for, where, and
    /// which way it points. Two sources, both the game's own: the lines are in the room's game data
    /// (<see cref="MapData.EventLines"/>), and whether a line forces the player's way, and towards which floor, comes from
    /// the native reader of the room's script (<c>ffxu_forced_lines</c>, <see cref="FFXU.Interop.FfxGame.ReadForcedLines"/>).
    /// Nothing is guessed: a line without a verdict draws nothing, and so does one whose floor does not say which side lies
    /// higher.
    /// </summary>
    public static class MapForcedLines
    {
        /// <summary>
        /// Ints in one of the reader's rows: the worker, the direction, and the x and z of the place the script's first
        /// carry takes the player to, from the line's middle (in thousandths of a field unit; 0, 0 when the script computes
        /// them).
        /// </summary>
        public const int RowInts = FFXU.Interop.FfxGame.ForcedRowInts;
        /// <summary>The reader's verdict for a line the player is carried over to the higher floor only (a climb).</summary>
        public const int Up = 1;
        /// <summary>The reader's verdict for a line the player is carried over to the lower floor only (a drop).</summary>
        public const int Down = 2;
        /// <summary>The reader's count while the room's script is still being read: ask it again later.</summary>
        public const int Reading = -2;
        /// <summary>The reader's count with no game running, no archive open, or no such export in the loaded plug-in.</summary>
        public const int None = -1;
        /// <summary>How far on each side of a line the floor's height is read, in field units.</summary>
        public const float Probe = 12f;
        /// <summary>
        /// The least rise over <see cref="Probe"/> that makes one side the higher one (a fifth of the way): the lane's census
        /// of steep ground. A floor that lies nearly level across the line says nothing.
        /// </summary>
        public const float MinSlope = .2f;
        /// <summary>How many points along a line the floor is read at, evenly spread with the middle one of them.</summary>
        public const int Samples = 9;
        /// <summary>The least way (field units) from a line's middle to its first carry's place that points an arrow.</summary>
        public const float MinCarryWay = 8f;

        /// <summary>
        /// The arrows for the reader's <paramref name="rows"/> (<see cref="RowInts"/> ints each: worker, direction, the place its first carry
        /// lands), the
        /// first <paramref name="count"/> of them, among the room's <paramref name="lines"/> with <paramref name="walk"/> to say
        /// which side of each line lies higher. An arrow stands at its line's middle and points towards the higher floor
        /// (<see cref="Up"/>) or the lower one (<see cref="Down"/>) along the line's normal. When the floor lies level across the line, it points towards the place the script's first carry takes the player to,
        /// which the row names when the script fixes it (at least <see cref="MinCarryWay"/> away). A row gives no arrow when its
        /// direction is neither, when its worker is no event line trigger of the room, when an earlier row named that line
        /// already, or when the floor within <see cref="Probe"/> of the line does not say which side lies higher: those last
        /// workers go into <paramref name="noClearSide"/> when it is given. With no lines, no walk mesh or no rows there are
        /// none, and the walk mesh is not read at all. The floor is read from the mesh's own triangles, taken as they are
        /// where the baked floor field (<see cref="WalkGeometry.SampleField"/>) is coarser than a step: the mesh is passed
        /// over once (<see cref="MapFloorNear"/>), for the ground the lines lie on. Called once per room, not per frame.
        /// </summary>
        public static MapForcedLine[] Resolve(MapEventLine[]? lines, WalkMesh? walk, int[]? rows, int count, List<int>? noClearSide = null)
        {
            int n = Math.Min(count, rows != null ? rows.Length / RowInts : 0);
            if (lines == null || lines.Length == 0 || walk == null || n <= 0) return Array.Empty<MapForcedLine>();
            // the rows that name one of the room's lines, each line once, in the rows' order
            var asked = new List<Asked>(n);
            for (int r = 0; r < n; r++)
            {
                int worker = rows![r * RowInts], direction = rows[r * RowInts + 1];
                if (worker < 0 || direction != Up && direction != Down) continue;
                int line = -1;
                for (int i = 0; i < lines.Length && line < 0; i++) if (lines[i].Worker == worker) line = i;
                if (line >= 0 && !AskedYet(asked, line))
                    asked.Add(new Asked(line, direction, rows[r * RowInts + 2], rows[r * RowInts + 3]));
            }
            if (asked.Count == 0) return Array.Empty<MapForcedLine>();
            // the ground the floor is read on: the lines' box, a probe's reach out on every side
            float probe = Probe * GameStateView.Scale;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < asked.Count; i++)
            {
                var line = lines[asked[i].Line];
                minX = Mathf.Min(minX, line.A.x, line.B.x); maxX = Mathf.Max(maxX, line.A.x, line.B.x);
                minZ = Mathf.Min(minZ, line.A.z, line.B.z); maxZ = Mathf.Max(maxZ, line.A.z, line.B.z);
            }
            var floor = new MapFloorNear(walk, minX - probe - 1e-3f, minZ - probe - 1e-3f, maxX + probe + 1e-3f, maxZ + probe + 1e-3f);
            var arrows = new List<MapForcedLine>(asked.Count);
            for (int i = 0; i < asked.Count; i++)
            {
                var line = lines[asked[i].Line];
                if (HigherSide(floor, line, out var higher))
                    arrows.Add(new MapForcedLine(line.Worker, asked[i].Direction, line.Middle, asked[i].Direction == Up ? higher : -higher));
                else if (TowardsTheCarry(asked[i], out var way))
                    arrows.Add(new MapForcedLine(line.Worker, asked[i].Direction, line.Middle, way));
                else noClearSide?.Add(line.Worker);
            }
            return arrows.ToArray();
        }

        /// <summary>A row that names one of the room's lines: which, the way it forces, and where its first carry lands.</summary>
        private readonly struct Asked
        {
            public readonly int Line, Direction, ToX, ToZ;
            public Asked(int line, int direction, int toX, int toZ) { Line = line; Direction = direction; ToX = toX; ToZ = toZ; }
        }

        /// <summary>
        /// The way for a line whose floor lies level across it: towards the place the script's first carry takes the player
        /// to (<see cref="Asked.ToX"/>, <see cref="Asked.ToZ"/>: thousandths of a field unit from the line's middle), when the
        /// script fixes that place at least <see cref="MinCarryWay"/> away. <paramref name="way"/> is a unit vector on the
        /// ground (Unity space). Allocates nothing.
        /// </summary>
        private static bool TowardsTheCarry(in Asked asked, out Vector3 way)
        {
            var field = new Vector3(asked.ToX, 0, asked.ToZ) * .001f;
            way = GameStateView.FieldPoint(field) - GameStateView.FieldPoint(Vector3.zero);
            way.y = 0;
            float least = MinCarryWay * GameStateView.Scale;
            if (way.sqrMagnitude >= least * least) { way.Normalize(); return true; }
            way = Vector3.zero;
            return false;
        }

        private static bool AskedYet(List<Asked> asked, int line)
        {
            for (int i = 0; i < asked.Count; i++) if (asked[i].Line == line) return true;
            return false;
        }

        /// <summary>
        /// Which side of <paramref name="line"/> lies higher: the floor's height is read <see cref="Probe"/> out on both sides
        /// of the line along its normal, at <see cref="Samples"/> points along it, and a point votes where both sides have
        /// floor and one lies at least <see cref="MinSlope"/> of the way higher. The middle's own answer is taken when it has
        /// one; else the side more points agree on; where they do not agree (a tie, or no floor on both sides anywhere) there
        /// is none. <paramref name="higher"/> is a unit vector on the ground, or zero.
        /// </summary>
        private static bool HigherSide(MapFloorNear floor, in MapEventLine line, out Vector3 higher)
        {
            higher = Vector3.zero;
            var normal = line.Normal;
            if (normal.sqrMagnitude < .5f) return false;
            float probe = Probe * GameStateView.Scale, least = MinSlope * probe;
            int plus = 0, minus = 0, middle = 0;
            for (int k = 0; k < Samples; k++)
            {
                var at = Vector3.LerpUnclamped(line.A, line.B, (k + .5f) / Samples);
                if (!floor.TryHeight(at + normal * probe, out float a) || !floor.TryHeight(at - normal * probe, out float b)) continue;
                float rise = a - b;
                if (Mathf.Abs(rise) < least) continue;
                int side = rise > 0 ? 1 : -1;
                if (side > 0) plus++; else minus++;
                if (k == Samples / 2) middle = side;
            }
            int agreed = middle != 0 ? middle : plus > minus ? 1 : minus > plus ? -1 : 0;
            if (agreed == 0) return false;
            higher = agreed > 0 ? normal : -normal;
            return true;
        }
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
        /// <summary>How far clear of an exit line scripted movement keeps (game units, along the floor): the field
        /// loop's planned rings and the showcase clip's held stick both stop this short of one.</summary>
        public const float KeepClear = 25f;
        public readonly Vector3 A, B;
        public readonly int[] Maps;
        public MapExit(Vector3 a, Vector3 b, int[] maps) { A = a; B = b; Maps = maps; }
        public Vector3 Middle => (A + B) * .5f;
        public bool IsLine => (A - B).sqrMagnitude > 1e-4f;
    }

    /// <summary>
    /// What the room map needs of a level's game data (<c>ffxu_classic_map_game_data</c>): the walk mesh, the
    /// entrances and the exits of the event that runs on the current map number, and its event line triggers (lane
    /// B579). Everything here is read from the player's own game files at run time.
    /// </summary>
    public sealed class MapData
    {
        public string Level = "";
        public int Map;
        public WalkMesh? Walk;
        public MapEntrance[] Entrances = Array.Empty<MapEntrance>();
        public MapExit[] Exits = Array.Empty<MapExit>();
        /// <summary>
        /// Lane B579: the event's event line triggers (workers of type 2 with a line and no exits), in the script's order.
        /// The exits' lines are in <see cref="Exits"/> instead, and are not repeated here.
        /// </summary>
        public MapEventLine[] EventLines = Array.Empty<MapEventLine>();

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
                // lane B579: the event line triggers, for the passages the script forces one way. Which of them it forces,
                // and towards which floor, only the room's script says (the native reader: MapForcedLines); the line is here
                if (script["workers"] is JArray triggers)
                {
                    var lines = new List<MapEventLine>();
                    int worker = 0;
                    foreach (var w in triggers)
                    {
                        int index = (int?)w["index"] ?? worker;
                        worker++;
                        if ((int?)w["type"] != 2) continue;
                        if (w["exits"] is JArray leads && leads.Count > 0) continue; // a trigger that changes the map is an exit
                        if (w["line"] is JArray segment && segment.Count == 2 && Point(segment[0]) is { } p0 && Point(segment[1]) is { } p1)
                            lines.Add(new MapEventLine(index, p0, p1));
                    }
                    data.EventLines = lines.ToArray();
                }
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
