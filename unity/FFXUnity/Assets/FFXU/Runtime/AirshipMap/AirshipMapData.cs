// FFXU (lane B463a, airship-world-map): the game seam — reads the places, names and Spira's shape
// from the running game at open time. Terrain is sampled from the world-map meshes the game itself
// draws under map 382 (StateView3D.MapParts), never written to disk or git; when that read yields
// no land the procedural fallback is used and logged (see METHOD.md).
// The 9 discoverable places live here once (Destinations): the API-17 catalog
// (FFXU.Modding.ModAirshipDestinations.All) is built from this table, so the Lua API and the 3D map
// can never disagree (lead note: one place table, nothing duplicated).
// Names come from game text through NameForBit, which the Modding assembly fills in at load.
#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>One discoverable destination: the facts of <c>hiku2100.ebp</c> (no game text, only where to find it).</summary>
    internal readonly struct AirshipDestinationFact
    {
        public readonly string Id;
        public readonly int Bit;
        public readonly bool IsPassword;
        public readonly int SearchX, SearchY, PasswordNum;
        /// <summary>Search: message index in <c>scene:hiku2100</c> (14..19). Password: the password text's index (8..10).</summary>
        public readonly int HikuMessageIndex;
        /// <summary>Password: place-name key in <c>macro:macrodic</c>; null for Search.</summary>
        public readonly string? MacroPlaceKey;
        /// <summary>Disambiguator when two password places share a room (<c>" #1"</c>, <c>" #2"</c>); empty otherwise.</summary>
        public readonly string Suffix;

        private AirshipDestinationFact(string id, int bit, bool isPassword, int searchX, int searchY, int passwordNum,
            int hikuMessageIndex, string? macroPlaceKey, string suffix)
        {
            Id = id; Bit = bit; IsPassword = isPassword; SearchX = searchX; SearchY = searchY; PasswordNum = passwordNum;
            HikuMessageIndex = hikuMessageIndex; MacroPlaceKey = macroPlaceKey; Suffix = suffix;
        }

        /// <summary>A Search place: its display X/Y and the discovery line's message index.</summary>
        public static AirshipDestinationFact Search(string id, int bit, int searchX, int searchY, int hikuMessageIndex)
            => new AirshipDestinationFact(id, bit, false, searchX, searchY, 0, hikuMessageIndex, null, "");

        /// <summary>A password place: its number, the password text's index, its place-name key and suffix.</summary>
        public static AirshipDestinationFact Password(string id, int bit, int passwordNum, int passwordMsgIndex,
            string macroPlaceKey, string suffix)
            => new AirshipDestinationFact(id, bit, true, 0, 0, passwordNum, passwordMsgIndex, macroPlaceKey, suffix ?? "");
    }

    /// <summary>Builds an <see cref="AirshipMapWorld"/> from the live game (or a synthetic test world).</summary>
    internal static class AirshipMapData
    {
        public const int GridN = 64;
        /// <summary>The airship's NavMap room (<c>hiku21</c>): the only map whose stage holds Spira's world-map mesh.</summary>
        public const int NavMapRoom = 382;
        private const float SeaFrac = 0.12f;
        private const float MinPartExtent = 20f;
        private const float MaxPartExtent = 4000f;

        /// <summary>
        /// The 9 discoverable places of <c>hiku2100.ebp</c>, the one table: the API-17 catalog
        /// (<c>ModAirshipDestinations.All</c>) is built from it in this order.
        /// </summary>
        internal static readonly AirshipDestinationFact[] Destinations =
        {
            // 6 Search box triggers in hiku2100 (workers 34..39, display X = abs(x), Y = abs(z))
            AirshipDestinationFact.Search("search_1", 0, 14, 60, 14),
            AirshipDestinationFact.Search("search_2", 2, 72, 36, 15),
            AirshipDestinationFact.Search("search_3", 7, 31, 75, 16),
            AirshipDestinationFact.Search("search_4", 8, 35, 58, 17),
            AirshipDestinationFact.Search("search_5", 9, 41, 59, 18),
            AirshipDestinationFact.Search("search_6", 10, 14, 43, 19),
            // 3 Password branches in hiku2100 (l347, l350, l353 -> msgs 8, 9, 10; v3 bits 5, 4, 6 + v5 bits)
            AirshipDestinationFact.Password("password_1", 5, 1, 8, "11.128", ""),
            AirshipDestinationFact.Password("password_2", 4, 2, 9, "11.31", " #1"),
            AirshipDestinationFact.Password("password_3", 6, 3, 10, "11.31", " #2"),
        };

        /// <summary>Localized place name for a discoverable bit, read from game text at run time. Set by the
        /// Modding assembly (which owns the text cache); null leaves the ids standing in for names.</summary>
        internal static System.Func<int, string>? NameForBit;

        /// <summary>The save's discoverable mask (<c>SaveData+0xc81 &amp; 0x07f5</c>), or -1 with no game.</summary>
        public static int LiveMask()
            => GameHost.Instance is { Started: true, Game: { } game } ? game.AirshipDestinations() : -1;

        /// <summary>Places from the catalog with the save's discoverable mask and live game-text names.</summary>
        public static AirshipMapPlace[] BuildPlaces(int discoverableMask, System.Func<int, string>? nameForBit)
        {
            var all = Destinations;
            var places = new AirshipMapPlace[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                AirshipDestinationFact d = all[i];
                string name = nameForBit != null ? nameForBit(d.Bit) ?? "" : "";
                places[i] = new AirshipMapPlace
                {
                    Id = d.Id,
                    Name = string.IsNullOrEmpty(name) ? d.Id : name,
                    Uv = PlaceUv(d),
                    Found = discoverableMask >= 0 && (discoverableMask & (1 << d.Bit)) != 0,
                    Bit = d.Bit,
                    Map = MapForBit(d.Bit),
                    DestId = NavMapDestinations.IdOfBit(d.Bit),
                };
            }
            return places;
        }

        /// <summary>
        /// The list-route arrow's point for discoverable <paramref name="bit"/>, in board uv
        /// (<see cref="NavMapDestinations.ArrowAnchor"/> of the bit's list id, through <see cref="AirshipMapMath.FieldToUv"/>):
        /// all 9 places have one, the password rows too. False when the bit has no list id or that id no point.
        /// </summary>
        public static bool PlaceAnchor(int bit, out Vector2 uv)
        {
            uv = default;
            if (!NavMapDestinations.ArrowAnchor(NavMapDestinations.IdOfBit(bit), out Vector2 xz)) return false;
            uv = AirshipMapMath.FieldToUv(xz.x, xz.y);
            return true;
        }

        /// <summary>
        /// Where a place stands on the board (lane B463b): the game's list-route arrow for its row (<see cref="PlaceAnchor"/>).
        /// Only a bit without such a point falls back: a Search place to its Search trigger's centre, a password place to a
        /// greybox stand-in spread over the map.
        /// </summary>
        internal static Vector2 PlaceUv(in AirshipDestinationFact d)
        {
            if (PlaceAnchor(d.Bit, out Vector2 uv)) return uv;
            return d.IsPassword
                ? new Vector2(0.55f + 0.12f * d.PasswordNum, 0.45f + 0.13f * d.PasswordNum)
                : AirshipMapMath.SearchToUv(d.SearchX, d.SearchY);
        }

        /// <summary>Landing map ids for the discoverable bits (B355's disassembly table).</summary>
        public static int MapForBit(int bit)
        {
            switch (bit)
            {
                case 0: return 49;
                case 2: return 258;
                case 7: return 22;
                case 8: return 58;
                case 9: return 254;
                case 10: return 137;
                case 5: return 92;
                case 4: return 21;
                case 6: return 21;
                default: return -1;
            }
        }

        /// <summary>The full world for the running game: game-sampled Spira heights when readable.</summary>
        public static AirshipMapWorld BuildWorldLive()
        {
            int mask = LiveMask();
            var places = BuildPlaces(mask, NameForBit);
            var world = new AirshipMapWorld { GridN = GridN, Places = places };
            float[]? heights = null;
            float sea = SeaFrac;
            // Only the NavMap room draws Spira; any other room's meshes would make a "map" of that room.
            int room = GameHost.Instance is { Started: true } h && h.View.Current is { } s ? s.World.Map : -1;
            var parts = room == NavMapRoom ? StateView3D.Instance?.MapParts : null;
            int used = 0, points = 0, triangles = 0;
            float boardY = float.NaN;
            if (parts != null && parts.Count > 0)
            {
                var list = new List<Vector3>(16384);
                var tris = new List<int>(65536);
                used = CollectPartMesh(parts, list, tris, out boardY);
                points = list.Count;
                triangles = tris.Count / 3;
                // The board square, not the points' own range: the places are laid out on it (FieldToUv). Triangles fill
                // the cells between the vertices; the sea sits at the game's own board plane (step H).
                if (AirshipMapWorld.SampleBoardMesh(list, tris, GridN, boardY, SeaFrac, out float[] sampled, out float sampledSea))
                {
                    heights = sampled;
                    sea = sampledSea;
                }
            }
            if (heights != null)
            {
                world.Heights = heights;
                world.SeaLevel = sea;
                world.FromGame = true;
            }
            else
            {
                world.Heights = AirshipMapWorld.ProceduralHeights(GridN);
                world.SeaLevel = SeaFrac;
                world.FromGame = false;
            }
            int onLand = SearchPlacesOnLand(world, out int searched);
            var wet = WetSearchPlaces(world);
            Debug.Log("ffx airship-map: terrain source=" + (world.FromGame ? "game" : "procedural-fallback")
                + " room=" + room + " parts=" + (parts?.Count ?? 0) + " terrain-parts=" + used + " points=" + points
                + " triangles=" + triangles
                + " board-y=" + (float.IsNaN(boardY) ? "none" : boardY.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                + " sea=" + world.SeaLevel.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + " land-cells=" + LandShare(world).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + " frame=board x 0..80 z -80..0 search-places-on-land=" + onLand + "/" + searched
                + " wet=" + (wet.Length == 0 ? "none" : string.Join(",", wet))
                + " places=" + places.Length + " mask=0x" + mask.ToString("x3"));
            return world;
        }

        /// <summary>The share of the grid above the sea (for the log: fragmented land reads low).</summary>
        internal static float LandShare(AirshipMapWorld world)
        {
            if (world.Heights == null || world.Heights.Length == 0) return 0f;
            int land = 0;
            for (int i = 0; i < world.Heights.Length; i++) if (world.Heights[i] > world.SeaLevel) land++;
            return land / (float)world.Heights.Length;
        }

        /// <summary>
        /// True when land lies at <paramref name="uv"/> or within one heightfield cell of it. The exact point's
        /// bilinear height blends its four surrounding cells, so a place on a coast diagonal reads sea though its
        /// own cell is shore (live: search_2, X 72 Y 36, the only Search place off land, 5/6 in every live run;
        /// its trigger box is the game's own, and the other five places share the same mapping). One cell of
        /// slack is the class rule for every place, checked by name in <see cref="WetSearchPlaces"/>.
        /// </summary>
        internal static bool OnLand(AirshipMapWorld world, Vector2 uv)
        {
            if (world.HeightAt(uv.x, uv.y) > world.SeaLevel) return true;
            int n = world.GridN;
            if (n < 2 || world.Heights.Length < n * n) return false;
            int cx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(uv.x) * (n - 1)), 0, n - 1);
            int cy = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(uv.y) * (n - 1)), 0, n - 1);
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if ((uint)x < (uint)n && (uint)y < (uint)n && world.Heights[y * n + x] > world.SeaLevel) return true;
            }
            return false;
        }

        /// <summary>Every Search place (the ones with a Search trigger) that is not on land, by id; empty when all
        /// six sit on land. The live census names them instead of passing a 5/6 count.</summary>
        internal static string[] WetSearchPlaces(AirshipMapWorld world)
        {
            var wet = new List<string>();
            var places = world.Places;
            for (int i = 0; i < Destinations.Length && places != null && i < places.Length; i++)
            {
                if (Destinations[i].IsPassword) continue;
                if (!OnLand(world, places[i].Uv)) wet.Add(Destinations[i].Id);
            }
            return wet.ToArray();
        }

        /// <summary>
        /// How many of the Search places (the ones with a Search trigger; the password rows have none) sit on land on
        /// this world's heights (<see cref="OnLand"/>: at the point or within one cell). On the game's terrain it shows
        /// that places and land share a frame: a mirrored or shifted frame drops them into the sea.
        /// </summary>
        internal static int SearchPlacesOnLand(AirshipMapWorld world, out int searched)
        {
            searched = 0;
            int onLand = 0;
            var places = world.Places;
            for (int i = 0; i < Destinations.Length && places != null && i < places.Length; i++)
            {
                if (Destinations[i].IsPassword) continue;
                searched++;
                if (OnLand(world, places[i].Uv)) onLand++;
            }
            return onLand;
        }

        /// <summary>Gathers world-space vertices from plausible world-map parts: rendered, on stage, with relief
        /// (<see cref="AirshipMapWorld.IsTerrainPart"/>: not the flat board or sea planes), neither the sky dome/skirts
        /// nor the small ship/arrow pieces. Returns how many parts gave points.</summary>
        internal static int CollectPartMesh(IReadOnlyList<ClassicLibrary.Part> parts, List<Vector3> into, List<int> trisInto,
            out float boardY)
        {
            var verts = new List<Vector3>(1024);
            var tris = new List<int>(4096);
            var bounds = new List<Bounds>(parts.Count);
            int used = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                ClassicLibrary.Part part = parts[i];
                Renderer r = part.Renderer;
                if (r == null || part.Mesh == null || !part.Mesh.isReadable || !r.enabled || !r.gameObject.activeInHierarchy)
                    continue;
                Bounds b = r.bounds;
                bounds.Add(b);
                float extent = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (!float.IsFinite(extent) || extent < MinPartExtent || extent > MaxPartExtent) continue;
                if (!AirshipMapWorld.IsTerrainPart(b)) continue;
                verts.Clear();
                part.Mesh.GetVertices(verts);
                if (verts.Count == 0 || verts.Count > 262144) continue;
                int first = into.Count;
                var m = r.transform.localToWorldMatrix;
                for (int v = 0; v < verts.Count; v++) into.Add(m.MultiplyPoint3x4(verts[v]));
                for (int s = 0; s < part.Mesh.subMeshCount; s++)
                {
                    if (part.Mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    tris.Clear();
                    part.Mesh.GetTriangles(tris, s);
                    for (int t = 0; t < tris.Count; t++) trisInto.Add(first + tris[t]);
                }
                used++;
            }
            boardY = AirshipMapWorld.BoardPlaneY(bounds);
            return used;
        }

        /// <summary>Step-2 probe: one log line per stage part (number, readable, enabled, vertex count, world bounds),
        /// the measured ground the terrain filter above rests on. Logs only; nothing is kept or saved.</summary>
        internal static void LogParts(IReadOnlyList<ClassicLibrary.Part> parts)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                ClassicLibrary.Part p = parts[i];
                Renderer r = p.Renderer;
                if (r == null) { Debug.Log($"ffx airship-map probe: part {i} #{p.Number} no renderer"); continue; }
                Bounds b = r.bounds;
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ffx airship-map probe: part {0} #{1} node={2} readable={3} enabled={4} active={5} verts={6} "
                    + "center=({7:F0},{8:F0},{9:F0}) size=({10:F0},{11:F0},{12:F0})",
                    i, p.Number, p.Node, p.Mesh != null && p.Mesh.isReadable, r.enabled, r.gameObject.activeInHierarchy,
                    p.Mesh != null ? p.Mesh.vertexCount : -1,
                    b.center.x, b.center.y, b.center.z, b.size.x, b.size.y, b.size.z));
            }
        }

        /// <summary>A synthetic world for EditMode tests and off-game previews (procedural heights, mixed found state).</summary>
        public static AirshipMapWorld TestWorld()
        {
            var places = BuildPlaces(0x07f5 & ~((1 << 2) | (1 << 5)), null);
            return new AirshipMapWorld
            {
                GridN = GridN,
                Heights = AirshipMapWorld.ProceduralHeights(GridN),
                SeaLevel = SeaFrac,
                FromGame = false,
                Places = places,
            };
        }
    }
}
