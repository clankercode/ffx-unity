#nullable enable
// FFXU (lane R12, kilika-woods): per-area wind table by map family (and specific room overrides).
// Besaid's coast keeps its full R6/R9 breeze; sheltered dense forests (Kilika woods, Macalania woods,
// Calm Lands gorge edge) get a near-still canopy (a slow, small drift with no flutter).
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// Area wind parameters for a room or map family.
    /// <list type="bullet">
    /// <item><see cref="Strength"/>: wind push (0 calm .. 1 stiff breeze; Besaid baseline 0.55).</item>
    /// <item><see cref="Flutter"/>: fast leaf/grass flutter and travelling gust amplitude (0 pure slow drift .. 1 full flutter).</item>
    /// <item><see cref="Speed"/>: drift clock rate multiplier (1.0 normal breeze; ~0.4 slow sheltered canopy breath).</item>
    /// <item><see cref="Angle"/>: prevailing wind heading in degrees from +X toward +Z.</item>
    /// </list>
    /// </summary>
    public readonly struct FoliageWindProfile
    {
        public readonly float Strength;
        public readonly float Flutter;
        public readonly float Speed;
        public readonly float Angle;
        public readonly string Preset;

        public FoliageWindProfile(float strength, float flutter, float speed, float angle, string preset)
        {
            Strength = strength;
            Flutter = flutter;
            Speed = speed;
            Angle = angle;
            Preset = preset;
        }
    }

    /// <summary>
    /// Per-area wind table keyed by 4-letter FFX map family (e.g. <c>klyt</c>, <c>mcfr</c>, <c>bsil</c>), with
    /// room-level overrides where one family spans open steppe and a sheltered canyon edge (<c>nagi00</c> vs
    /// <c>nagi01</c>/<c>nagi04</c>/<c>nagi05</c>).
    /// </summary>
    public static class FoliageWindTable
    {
        public static readonly FoliageWindProfile StillCanopy     = new FoliageWindProfile(.10f, .00f, .40f, 35f, "Still canopy");
        public static readonly FoliageWindProfile ShelteredEdge   = new FoliageWindProfile(.14f, .08f, .48f, 35f, "Sheltered edge");
        public static readonly FoliageWindProfile ShelteredValley = new FoliageWindProfile(.26f, .30f, .68f, 35f, "Sheltered valley");
        public static readonly FoliageWindProfile CoastalBreeze   = new FoliageWindProfile(.55f, 1.00f, 1.00f, 35f, "Coastal breeze");
        public static readonly FoliageWindProfile HarbourBreeze   = new FoliageWindProfile(.48f, .85f, .95f, 35f, "Harbour breeze");
        public static readonly FoliageWindProfile OpenPlain       = new FoliageWindProfile(.46f, .80f, .92f, 35f, "Open plain");
        public static readonly FoliageWindProfile ExposedWind     = new FoliageWindProfile(.66f, 1.00f, 1.08f, 35f, "Exposed wind");
        public static readonly FoliageWindProfile Indoors         = new FoliageWindProfile(.04f, .00f, .35f, 35f, "Indoors");

        /// <summary>Default profile for unknown rooms (matches R6/R9 Besaid coastal breeze).</summary>
        public static FoliageWindProfile Default => CoastalBreeze;

        // Room-level overrides checked before the 4-letter map family table.
        private static readonly Dictionary<string, FoliageWindProfile> RoomTable = new Dictionary<string, FoliageWindProfile>(StringComparer.OrdinalIgnoreCase)
        {
            // Calm Lands: open steppe (nagi00) keeps a steady breeze; gorge rim, valley floor and cavern are sheltered/still
            { "nagi01", ShelteredEdge },    // Calm Lands bridge & gorge edge
            { "nagi04", ShelteredEdge },    // Calm Lands gorge bottom
            { "nagi05", Indoors },          // Cavern of the Stolen Fayth
            { "nagi06", Indoors },          // Chamber of the Stolen Fayth
            // Ferry open decks have sea breeze even though ship interiors (slik/swin) are indoors
            { "slik02", CoastalBreeze },
            { "swin00", CoastalBreeze },
            { "swin02", CoastalBreeze },
            // Kilika Temple interior rooms are indoors (woods/approach klyt00, klyt01, klyt03 stay StillCanopy)
            { "klyt05", Indoors },
            { "klyt06", Indoors },
            { "klyt07", Indoors },
            { "klyt09", Indoors },
            { "klyt10", Indoors },
            { "klyt11", Indoors },
            { "klyt12", Indoors },
            // Mt. Gagazet underground caves (Mountain Cave & Submerged Passage) are enclosed indoors, not ExposedWind
            { "mtgz06", Indoors },
            { "mtgz07", Indoors },
        };

        // Map family (4-letter folder prefix under /map/<family>/ or /btlmap/<family>/) -> wind profile.
        private static readonly Dictionary<string, FoliageWindProfile> FamilyTable = new Dictionary<string, FoliageWindProfile>(StringComparer.OrdinalIgnoreCase)
        {
            // Dense forests: near-still canopy (slow, tiny drift, no flutter)
            { "klyt", StillCanopy },        // Kilika Woods & Temple approach
            { "mcfr", StillCanopy },        // Macalania Woods
            // Sheltered hollows & canyon rims
            { "guad", ShelteredEdge },      // Guadosalam
            { "ikai", ShelteredEdge },      // Farplane
            { "lmyt", ShelteredEdge },      // Remiem Temple (Calm Lands canyon edge)
            // Wooded riverbanks, sheltered highroads & quiet ruins
            { "genk", ShelteredValley },    // Moonflow
            { "djyt", ShelteredValley },    // Djose Highroad & Temple grounds
            { "zkrn", ShelteredValley },    // Zanarkand Ruins
            // Coastal islands & sea breezes (Besaid unchanged from R6/R9)
            { "bsil", CoastalBreeze },      // Besaid Island
            { "bsvr", CoastalBreeze },      // Besaid Village
            { "bsyt", CoastalBreeze },      // Besaid Temple
            { "mihn", new FoliageWindProfile(.58f, 1.00f, 1.00f, 35f, "Highroad breeze") }, // Mi'ihen Highroad
            { "ptkl", HarbourBreeze },      // Kilika Port (open ocean harbour)
            { "kino", HarbourBreeze },      // Mushroom Rock Road
            { "luca", new FoliageWindProfile(.42f, .75f, .90f, 35f, "City harbour") },      // Luca
            { "lchb", new FoliageWindProfile(.42f, .75f, .90f, 35f, "City harbour") },      // Luca Stadium / Harbour
            { "bltz", HarbourBreeze },      // Blitzball arena
            { "maca", new FoliageWindProfile(.52f, .80f, .95f, 35f, "Lake breeze") },       // Lake Macalania
            { "nagi", OpenPlain },          // Calm Lands (open plain; edge/gorge rooms overridden above)
            // Exposed storm plains, deserts & mountain passes
            { "kami", new FoliageWindProfile(.72f, 1.00f, 1.15f, 35f, "Storm wind") },      // Thunder Plains
            { "bika", new FoliageWindProfile(.62f, .95f, 1.05f, 35f, "Desert wind") },      // Bikanel / Sanubia Desert
            { "mtgz", ExposedWind },        // Mt. Gagazet
            // Indoors, underground ruins, ships & interiors
            { "bjyt", Indoors },
            { "bvyt", Indoors },
            { "stbv", HarbourBreeze },      // Bevelle Highbridge (open-air bridge)
            { "mcyt", Indoors },
            { "azit", Indoors },
            { "dome", Indoors },
            { "omeg", Indoors },
            { "sins", Indoors },
            { "hiku", Indoors },
            { "slik", Indoors },
            { "swin", Indoors },
            { "cdsp", HarbourBreeze },      // Salvage Ship open deck
        };

        public static IReadOnlyDictionary<string, FoliageWindProfile> Families => FamilyTable;
        public static IReadOnlyDictionary<string, FoliageWindProfile> RoomOverrides => RoomTable;

        /// <summary>Extracts the 4-letter map family code (e.g. <c>klyt</c> from <c>/map/klyt/klyt00/</c>).</summary>
        public static string ExtractFamily(string? level)
        {
            if (string.IsNullOrWhiteSpace(level)) return "";
            string s = level!.Trim();
            if (s.IndexOf('/') >= 0)
            {
                string[] parts = s.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && (parts[0].Equals("map", StringComparison.OrdinalIgnoreCase)
                    || parts[0].Equals("btlmap", StringComparison.OrdinalIgnoreCase)))
                    return parts[1].ToLowerInvariant();
                if (parts.Length > 0) s = parts[parts.Length - 1];
            }
            s = s.ToLowerInvariant();
            return s.Length > 4 ? s.Substring(0, 4) : s;
        }

        /// <summary>Extracts the room name (e.g. <c>klyt00</c> from <c>/map/klyt/klyt00/</c>, stripping battle suffixes).</summary>
        public static string ExtractRoom(string? level)
        {
            if (string.IsNullOrWhiteSpace(level)) return "";
            string s = level!.Trim();
            if (s.IndexOf('/') >= 0)
            {
                string[] parts = s.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0) s = parts[parts.Length - 1];
            }
            s = s.ToLowerInvariant();
            int under = s.IndexOf('_');
            if (under > 0) s = s.Substring(0, under);
            return s;
        }

        /// <summary>Returns the wind profile for a room path, room id, or 4-letter family code.</summary>
        public static FoliageWindProfile ForRoom(string? level)
        {
            string room = ExtractRoom(level);
            if (room.Length > 0 && RoomTable.TryGetValue(room, out var byRoom))
                return byRoom;
            string family = ExtractFamily(level);
            if (family.Length > 0 && FamilyTable.TryGetValue(family, out var byFamily))
                return byFamily;
            return Default;
        }
    }
}
