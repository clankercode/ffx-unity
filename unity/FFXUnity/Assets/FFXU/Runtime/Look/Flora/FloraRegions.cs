#nullable enable
// FFXU (lane B404, macalania-flora): which flora set a room takes, chosen by the room's region (never a list of rooms).
using System;
using System.Collections.Generic;
using FFXU.Runtime.DebugTools;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>
    /// A region's flora set. <see cref="Default"/> is the general flora every room had before lane B404 (grass, ferns,
    /// bushes, moss, green vines; Kilika's woods); a region set adds its own pieces on top of the general scene classifier
    /// (<see cref="SceneClassifier"/>) and may restyle the general ones.
    /// </summary>
    public enum FloraSet
    {
        Default = 0,
        /// <summary>Macalania woods, lake and temple road: crystal undergrowth from the room's own cards, crystal strands, shards, motes.</summary>
        Macalania = 1,
        /// <summary>
        /// Lane B578: the Moonflow (<c>genk*</c>): no generic ferns (the bank takes grass clumps and tufts), and more of the
        /// room's own lilies, moonflow blossoms and reeds re-instanced on its still water and banks.
        /// </summary>
        Moonflow = 2,
    }

    public static class FloraRegions
    {
        /// <summary>
        /// The one explicit table: region id (<see cref="RoomGraphRegions"/>) to its flora set. A region not listed keeps
        /// <see cref="FloraSet.Default"/>. Baaj is the next region on the same classifier.
        /// </summary>
        private static readonly Dictionary<string, FloraSet> SetByRegion = new Dictionary<string, FloraSet>(StringComparer.OrdinalIgnoreCase)
        {
            { "macalania", FloraSet.Macalania },
            { "moonflow", FloraSet.Moonflow },
        };

        /// <summary>
        /// Lane B578: whether a set reads the room through the scene classifier (crystal pieces, the frozen lake, crystal
        /// vines). The Moonflow does not: its copies come from its own plants, so its rooms skip that worker step.
        /// </summary>
        public static bool ClassifiesScene(FloraSet set) => set == FloraSet.Macalania;

        /// <summary>The flora set of a room (a level path like <c>/map/mcfr/mcfr00/</c>, a map key or an area code).</summary>
        public static FloraSet SetFor(string? room) => SetFor(room, null);

        /// <summary>
        /// As <see cref="SetFor(string)"/>, with an override from the command line (<c>--flora-set=default</c> draws the
        /// general flora everywhere, for before pictures; <c>auto</c> or nothing follows the region).
        /// </summary>
        public static FloraSet SetFor(string? room, string? forced)
        {
            if (string.Equals(forced, "default", StringComparison.OrdinalIgnoreCase) || string.Equals(forced, "off", StringComparison.OrdinalIgnoreCase))
                return FloraSet.Default;
            if (string.IsNullOrWhiteSpace(room)) return FloraSet.Default;
            var region = RoomGraphRegions.ForLevelOrCode(room);
            return SetByRegion.TryGetValue(region.Id, out var set) ? set : FloraSet.Default;
        }
    }
}
