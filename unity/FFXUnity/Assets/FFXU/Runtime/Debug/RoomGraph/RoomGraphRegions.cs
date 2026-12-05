// FFXU (lane B64, room-graph): level-prefix to Spira region table and world-map anchors.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// One region on the room graph's Spira world map: its id, display title, accent colour,
    /// and target centre in world-map coordinates (Y down, North at top, East at right).
    /// </summary>
    public sealed class RoomRegionInfo
    {
        public string Id { get; }
        public string Name { get; }
        public Color32 Color { get; }
        public Vector2 Anchor { get; }
        public int Order { get; }

        public RoomRegionInfo(string id, string name, Color32 color, Vector2 anchor, int order)
        {
            Id = id;
            Name = name;
            Color = color;
            Anchor = anchor;
            Order = order;
        }
    }

    /// <summary>
    /// Hand-written table mapping FFX level/area 4-letter prefixes (<c>bsil</c>, <c>ptkl</c>, <c>luca</c>, ...)
    /// to Spira regions and their rough world-map positions. Unknown prefixes map to <see cref="OtherId"/>.
    /// </summary>
    public static class RoomGraphRegions
    {
        public const string OtherId = "other";

        private static readonly RoomRegionInfo[] AllList =
        {
            new RoomRegionInfo("besaid",          "Besaid",            new Color32(0x4d, 0xc9, 0x9b, 255), new Vector2(1020f, 1940f),  0),
            new RoomRegionInfo("ss-liki",         "S.S. Liki",         new Color32(0x55, 0xb8, 0xd8, 255), new Vector2(1480f, 1960f),  1),
            new RoomRegionInfo("kilika",          "Kilika",            new Color32(0x6e, 0xd4, 0x7b, 255), new Vector2(1920f, 1880f),  2),
            new RoomRegionInfo("ss-winno",        "S.S. Winno",        new Color32(0x5c, 0xa8, 0xe0, 255), new Vector2(1620f, 1660f),  3),
            new RoomRegionInfo("luca",            "Luca",              new Color32(0x5e, 0x9e, 0xe8, 255), new Vector2(1240f, 1340f),  4),
            new RoomRegionInfo("miihen",          "Mi'ihen",           new Color32(0xe2, 0xb2, 0x5c, 255), new Vector2(1840f, 1380f),  5),
            new RoomRegionInfo("mushroom-rock",   "Mushroom Rock",     new Color32(0xd9, 0x8e, 0x58, 255), new Vector2(2320f, 1420f),  6),
            new RoomRegionInfo("djose",           "Djose",             new Color32(0xb8, 0x9c, 0xd9, 255), new Vector2(2800f, 1360f),  7),
            new RoomRegionInfo("moonflow",        "Moonflow",          new Color32(0x56, 0xc7, 0xd1, 255), new Vector2(2800f, 1020f),  8),
            new RoomRegionInfo("guadosalam",      "Guadosalam",        new Color32(0x9a, 0x86, 0xde, 255), new Vector2(2340f,  960f),  9),
            new RoomRegionInfo("thunder-plains",  "Thunder Plains",    new Color32(0x88, 0x98, 0xe6, 255), new Vector2(2340f,  660f), 10),
            new RoomRegionInfo("macalania",       "Macalania",         new Color32(0x6e, 0xd9, 0xe8, 255), new Vector2(1820f,  660f), 11),
            new RoomRegionInfo("bikanel",         "Bikanel",           new Color32(0xe6, 0xba, 0x67, 255), new Vector2( 580f, 1200f), 12),
            new RoomRegionInfo("bevelle",         "Bevelle",           new Color32(0xe8, 0xd4, 0x7c, 255), new Vector2(1260f,  820f), 13),
            new RoomRegionInfo("calm-lands",      "Calm Lands",        new Color32(0x8a, 0xcf, 0x6d, 255), new Vector2(1700f,  340f), 14),
            new RoomRegionInfo("gagazet",         "Gagazet",           new Color32(0x8e, 0xb8, 0xd8, 255), new Vector2(1240f,  260f), 15),
            new RoomRegionInfo("zanarkand",       "Zanarkand",         new Color32(0xd6, 0x8c, 0x72, 255), new Vector2( 740f,  220f), 16),
            new RoomRegionInfo("airship",         "Airship",           new Color32(0xc4, 0xcf, 0xd9, 255), new Vector2( 600f,  740f), 17),
            new RoomRegionInfo("sin",             "Sin",               new Color32(0xe0, 0x6c, 0x75, 255), new Vector2( 220f,  720f), 18),
            new RoomRegionInfo("baaj",            "Baaj",              new Color32(0x4b, 0x99, 0xa8, 255), new Vector2( 560f, 1860f), 19),
            new RoomRegionInfo("zanarkand-dream", "Zanarkand (dream)", new Color32(0xf0, 0xa8, 0x60, 255), new Vector2( 180f, 1860f), 20),
            new RoomRegionInfo("omega",           "Omega",             new Color32(0xc9, 0x75, 0xc7, 255), new Vector2(3140f, 1140f), 21),
            new RoomRegionInfo(OtherId,           "Other",             new Color32(0x8f, 0xa4, 0xa8, 255), new Vector2(3040f, 1940f), 22),
        };

        private static readonly Dictionary<string, RoomRegionInfo> ById = BuildById();

        // Area prefix (level folder code, e.g. "bsil" from "/map/bsil/bsil00/") -> region id.
        private static readonly Dictionary<string, string> PrefixToRegion = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Besaid (island, village, temple)
            { "bsil", "besaid" },
            { "bsvr", "besaid" },
            { "bsyt", "besaid" },
            // S.S. Liki & S.S. Winno
            { "slik", "ss-liki" },
            { "swin", "ss-winno" },
            // Kilika (port, woods/temple, plus legacy alias)
            { "ptkl", "kilika" },
            { "klyt", "kilika" },
            { "kilk", "kilika" },
            // Luca (harbor/stadium, city, blitzball)
            { "lchb", "luca" },
            { "luca", "luca" },
            { "bltz", "luca" },
            // Mi'ihen Highroad
            { "mihn", "miihen" },
            // Mushroom Rock Road
            { "kino", "mushroom-rock" },
            // Djose Highroad & Temple
            { "djyt", "djose" },
            // Moonflow
            { "genk", "moonflow" },
            // Guadosalam & Farplane
            { "guad", "guadosalam" },
            { "ikai", "guadosalam" },
            // Thunder Plains
            { "kami", "thunder-plains" },
            // Macalania (woods, lake, temple)
            { "mcfr", "macalania" },
            { "maca", "macalania" },
            { "mcyt", "macalania" },
            // Bikanel (Sanubia Desert, Al Bhed Home)
            { "bika", "bikanel" },
            { "azit", "bikanel" },
            // Bevelle (temple/Via Purifico, gate/Highbridge)
            { "bvyt", "bevelle" },
            { "stbv", "bevelle" },
            // Calm Lands & Remiem Temple
            { "nagi", "calm-lands" },
            { "lmyt", "calm-lands" },
            // Mt. Gagazet
            { "mtgz", "gagazet" },
            // Zanarkand Ruins & Dome
            { "zkrn", "zanarkand" },
            { "dome", "zanarkand" },
            // Airship (interior & deck battles)
            { "hiku", "airship" },
            { "ssbt", "airship" },
            // Inside Sin
            { "sins", "sin" },
            // Baaj Temple & Salvage Ship
            { "bjyt", "baaj" },
            { "cdsp", "baaj" },
            // Dream Zanarkand
            { "znkd", "zanarkand-dream" },
            // Omega Ruins
            { "omeg", "omega" },
            // Explicit system / miscellaneous prefixes -> other
            { "grid", OtherId },
            { "mmmc", OtherId },
            { "titl", OtherId },
            { "test", OtherId },
        };

        private static Dictionary<string, RoomRegionInfo> BuildById()
        {
            var dict = new Dictionary<string, RoomRegionInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in AllList) dict[r.Id] = r;
            return dict;
        }

        public static IReadOnlyList<RoomRegionInfo> All => AllList;
        public static IReadOnlyDictionary<string, string> KnownPrefixes => PrefixToRegion;

        /// <summary>Extracts the 4-letter area code from either a code (<c>bsil</c>) or a level path (<c>/map/bsil/bsil00/</c>).</summary>
        public static string ExtractCode(string? levelOrCode)
        {
            if (string.IsNullOrWhiteSpace(levelOrCode)) return "";
            string s = levelOrCode!.Trim();
            if (s.IndexOf('/') >= 0)
            {
                string[] parts = s.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && (parts[0].Equals("map", StringComparison.OrdinalIgnoreCase)
                    || parts[0].Equals("btlmap", StringComparison.OrdinalIgnoreCase)))
                {
                    return parts[1].ToLowerInvariant();
                }
                if (parts.Length > 0) s = parts[0];
            }
            s = s.ToLowerInvariant();
            return s.Length > 4 ? s.Substring(0, 4) : s;
        }

        /// <summary>Maps an area prefix or level path to its <see cref="RoomRegionInfo"/> (falls back to Other).</summary>
        public static RoomRegionInfo ForLevelOrCode(string? levelOrCode)
        {
            string code = ExtractCode(levelOrCode);
            if (code.Length > 0 && PrefixToRegion.TryGetValue(code, out string? regionId) && ById.TryGetValue(regionId, out var info))
                return info;
            return ById[OtherId];
        }

        /// <summary>Looks up a region by its id (falls back to Other).</summary>
        public static RoomRegionInfo ByRegionId(string? id)
        {
            if (!string.IsNullOrEmpty(id) && ById.TryGetValue(id!, out var info)) return info;
            return ById[OtherId];
        }
    }
}
