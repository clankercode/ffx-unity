// FFXU (lane B463a, airship-world-map): the game's 26 airship destinations (METHOD.md step 3). Facts only, from the
// NavMap script (hiku2100): the destination id the script keeps per list row (v18[], 1..26), each id's landing map
// and region, for the 9 discoverable ids the save bit that unlocks them (B355), and (lane B463b) where the list-route
// arrow stands for each row. No game text: names are read at run time (the game's place dictionary, via AirshipMapData.NameForBit)
// and the list's own row art is never copied.
#nullable enable

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>One destination id of the game's list.</summary>
    internal readonly struct NavMapDestination
    {
        /// <summary>The script's destination id (1..26).</summary>
        public readonly int Id;
        /// <summary>The map the airship lands on, 0 when the id has none (Sin, the Highbridge).</summary>
        public readonly int Map;
        /// <summary>The region (a place-name group), for names and the uv when no Search point exists.</summary>
        public readonly NavMapRegion Region;
        /// <summary>The discoverable bit in <c>SaveData+0xc81</c>, -1 for story rows.</summary>
        public readonly int Bit;

        public NavMapDestination(int id, int map, NavMapRegion region, int bit)
        {
            Id = id; Map = map; Region = region; Bit = bit;
        }
    }

    internal enum NavMapRegion
    {
        None, Baaj, Besaid, Kilika, Luca, Miihen, Mushroom, Moonflow, Guadosalam, Thunder, Macalania, Bikanel,
        Calm, Gagazet, Zanarkand, Bevelle, Omega,
    }

    internal static class NavMapDestinations
    {
        public const int Count = 26;

        /// <summary>Destination id → landing map (B400's read of <c>hiku2100</c>; index 0 unused, 12 not in the list).</summary>
        private static readonly int[] MapOf =
            { 0, 49, 19, 98, 123, 171, 131, 235, 243, 263, 215, 129, 0, 223, 259, 313, 255, 258, 208, 21, 21, 92, 22, 58, 254, 137, 392 };

        public static int Map(int id) => (uint)id < (uint)MapOf.Length ? MapOf[id] : 0;

        /// <summary>
        /// Where the list-route arrow stands for each destination id on the game's world-map board: field x and z, two
        /// per id (index <c>id * 2</c>). From worker 9 of <c>hiku2100</c> (labels l131..l166): per id
        /// <c>MapPartSetFrame(9, n)</c>, then v43, v44, v45 = x, y, z. NaN: no point (0 unused, 12 not in the list).
        /// </summary>
        private static readonly float[] ArrowOf =
        {
            float.NaN, float.NaN,
            14.314746f, -59.8434f, // 1
            30.580002f, -74.61525f, // 2
            33.67453f, -71.94566f, // 3
            35.640106f, -65.451035f, // 4
            36.88851f, -58.531464f, // 5
            43.741558f, -58.10641f, // 6
            46.58395f, -47.68097f, // 7
            41.311264f, -43.869217f, // 8
            45.986237f, -37.480904f, // 9
            39.823647f, -33.655838f, // 10
            16.532734f, -41.302902f, // 11
            float.NaN, float.NaN, // 12: not in the list
            35.400864f, -24.717535f, // 13
            36.888336f, -15.858917f, // 14
            41.164856f, -9.802664f, // 15
            37.865562f, -23.142889f, // 16
            72.03627f, -36.379234f, // 17
            35.41427f, -32.7927f, // 18
            29.735146f, -75.44226f, // 19
            29.735146f, -75.44226f, // 20
            37.884193f, -56.351776f, // 21
            30.580002f, -74.61525f, // 22
            35.086815f, -57.518692f, // 23
            41.496635f, -58.68921f, // 24
            14.204242f, -42.899776f, // 25
            37.865562f, -23.142889f, // 26
        };

        /// <summary>The list-route arrow's world point (x, z on the board frame; y 0) for destination id 1..26, read from
        /// hiku2100's worker 9 (model f176: per id <c>MapPartSetFrame(9, n)</c>, then v43/v45; labels l131..l166). Ids
        /// with no point return false.</summary>
        public static bool ArrowAnchor(int id, out UnityEngine.Vector2 xz)
        {
            xz = default;
            if ((uint)id >= (uint)(ArrowOf.Length >> 1)) return false;
            float x = ArrowOf[id * 2], z = ArrowOf[id * 2 + 1];
            if (float.IsNaN(x) || float.IsNaN(z)) return false;
            xz = new UnityEngine.Vector2(x, z);
            return true;
        }

        public static NavMapRegion RegionOf(int id)
        {
            switch (id)
            {
                case 1: return NavMapRegion.Baaj;
                case 2: case 19: case 20: case 22: case 26: return NavMapRegion.Besaid;
                case 3: return NavMapRegion.Kilika;
                case 4: return NavMapRegion.Luca;
                case 5: case 23: return NavMapRegion.Miihen;
                case 6: case 21: case 24: return NavMapRegion.Mushroom;
                case 7: return NavMapRegion.Moonflow;
                case 8: return NavMapRegion.Guadosalam;
                case 9: return NavMapRegion.Thunder;
                case 10: return NavMapRegion.Macalania;
                case 11: case 25: return NavMapRegion.Bikanel;
                case 13: return NavMapRegion.Calm;
                case 14: return NavMapRegion.Gagazet;
                case 15: return NavMapRegion.Zanarkand;
                case 16: case 18: return NavMapRegion.Bevelle;
                case 17: return NavMapRegion.Omega;
                default: return NavMapRegion.None;
            }
        }

        /// <summary>
        /// The discoverable bit for an id, -1 for story rows: the ids whose landing map is a discoverable place's
        /// (B355's bit → map table). Two bits (4 and 6, password_2/3) both land on map 21 (ids 19 and 20): which id is
        /// which bit is measured live (the probe), so <see cref="BitOf"/> leaves them to <see cref="PasswordBitOf"/>.
        /// </summary>
        public static int BitOf(int id)
        {
            int map = Map(id);
            if (map <= 0) return -1;
            for (int i = 0; i < AirshipMapData.Destinations.Length; i++)
            {
                var d = AirshipMapData.Destinations[i];
                if (AirshipMapData.MapForBit(d.Bit) != map) continue;
                // map 21 is shared by two password bits; the row order is the script's, mapped by the live probe
                return map == 21 ? PasswordBitOf(id) : d.Bit;
            }
            return -1;
        }

        /// <summary>Ids 19/20 (map 21): the password places 2 and 3 in list order (bit 4 then bit 6), until a live
        /// probe says otherwise; logged by the live self-test so a wrong pairing shows.</summary>
        public static int PasswordBitOf(int id) => id == 19 ? 4 : id == 20 ? 6 : -1;

        /// <summary>The list id that carries discoverable <paramref name="bit"/>, 0 when none does.</summary>
        public static int IdOfBit(int bit)
        {
            if (bit < 0) return 0;
            for (int id = 1; id <= Count; id++)
                if (BitOf(id) == bit) return id;
            return 0;
        }

        public static NavMapDestination Get(int id) => new NavMapDestination(id, Map(id), RegionOf(id), BitOf(id));

        /// <summary>True for ids the game's list can hold (1..26 except 12).</summary>
        public static bool IsListId(int id) => id >= 1 && id <= Count && id != 12;
    }
}
