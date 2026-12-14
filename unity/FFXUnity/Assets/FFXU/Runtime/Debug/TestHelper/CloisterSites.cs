// FFXU (lane B44, debug-launcher): the six Cloisters of Trials, as the test helper reaches and reads them.
#nullable enable
using System;
using System.IO;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// One Cloister of Trials for the test helper: its room, the story value that finishes it and its Destruction Sphere's
    /// Anima bit (the native skip's table, <c>native/ffx-unity-core/src/cloister.rs</c> TRIALS, and B38's research: Baaj
    /// counts bits 0-5 of <c>g_SaveData + 0xc5c</c>), and how a warp reaches it without a kept pack: a developer save and
    /// the walk from there (B38's routes, <c>--cloister-walk</c>). Besaid has no developer save on the way (saves 8 and 9
    /// are at story 134 and 200; the cloister needs 154-163), so it needs a kept pack.
    /// </summary>
    internal sealed class CloisterSite
    {
        internal readonly string Name;
        internal readonly ushort Room, DoneStory, SkipStory, ExitRoom;
        /// <summary>The lowest story value at which the trial is really unsolved (native TRIALS unsolved_from).</summary>
        internal readonly ushort UnsolvedFrom;
        internal readonly byte Bit;
        internal readonly int DevSave, DevSaveMap;
        internal readonly string Walk;

        private CloisterSite(string name, ushort room, ushort doneStory, ushort skipStory, ushort exitRoom, byte bit, int devSave, int devSaveMap, string walk, ushort unsolvedFrom = 0)
        {
            UnsolvedFrom = unsolvedFrom;
            Name = name; Room = room; DoneStory = doneStory; SkipStory = skipStory; ExitRoom = exitRoom; Bit = bit; DevSave = devSave; DevSaveMap = devSaveMap; Walk = walk;
        }

        // Macalania (lanes B268, B301): the way in (story 1530, before Seymour) passes the room already solved; after
        // Shiva (1545) and after mcyt0500 w35 e4 shatters the bridge (1550) the trial is unsolved until leaving forward
        // through w44 e4 into the Great Hall (106), where mcyt0200 w35 e11 writes 1557 -> road 153.
        // SkipStory matches native TRIALS[].steps[].done_story: Kilika (w37 e4 -> room 45), Macalania (w44 e4 -> room
        // 106) and Bevelle (w56 e4 -> room 226) jump straight to the next room (done_story: None) where the post-trial
        // scene advances the story past DoneStory.
        // Zanarkand (lane B321): solving the trial sets story = 2775 and dome0700 w42 e4 enters dome0200 (room 317)
        // for the Spectral Keeper boss fight; the skip stops at 317 (story 2775), not 318 (Chamber of the Fayth).
        internal static readonly CloisterSite[] All =
        {
            new CloisterSite("Besaid", 122, 164, 164, 103, 0x01, 0, 0, ""),
            new CloisterSite("Kilika", 108, 344, 0, 45, 0x02, 18, 96, "talk:5,pt:0;28;171,44,pt:-1;153;297,108"),
            new CloisterSite("Djose", 214, 998, 998, 90, 0x04, 46, 82, "81,214"),
            new CloisterSite("Macalania", 239, 1557, 0, 106, 0x08, 58, 80, "239", unsolvedFrom: 1542),
            new CloisterSite("Bevelle", 306, 2145, 0, 226, 0x10, 71, 182, "306"),
            new CloisterSite("Zanarkand", 320, 2775, 2775, 317, 0x20, 98, 316, "320"),
        };

        internal static CloisterSite? Find(string name)
        {
            foreach (var site in All)
                if (string.Equals(site.Name, name, StringComparison.OrdinalIgnoreCase)) return site;
            return null;
        }

        internal static CloisterSite? ForRoom(int room)
        {
            foreach (var site in All)
                if (site.Room == room) return site;
            return null;
        }

        /// <summary>The trial is done by the save's story value.</summary>
        internal bool Finished(int story) => story >= DoneStory;
        /// <summary>The trial is unsolved now (the native skip's one rule for "unfinished": UnsolvedFrom ≤ story &lt; DoneStory).</summary>
        internal bool Unsolved(int story) => story >= UnsolvedFrom && story < DoneStory;
        /// <summary>The Destruction Sphere's Anima bit is set in the save.</summary>
        internal bool SphereTaken(byte chestBits) => (chestBits & Bit) != 0;

        /// <summary>The state column: the save's trial and sphere.</summary>
        internal string State(int story, byte chestBits) =>
            (Finished(story) ? "done" : Unsolved(story) ? "not done" : "not yet open") + " · " + (SphereTaken(chestBits) ? "sphere taken" : "sphere left");

        /// <summary>Where a pack made in this cloister is kept (FFXU's data folder; made by the player's own game, never shipped).</summary>
        internal string KeptPack => Path.Combine(Paths.Data, "debug", "cloister-warps", Name.ToLowerInvariant() + ".pack");

        /// <summary>
        /// A pack this run was given for the cloister (<c>--cloister-warp-pack=name:PATH[,name:PATH]</c>), or null. The file is
        /// read, never written: the self-check's way to start from a copy of a save without keeping it.
        /// </summary>
        internal string? GivenPack()
        {
            if (GameSettings.Arg("cloister-warp-pack") is not { Length: > 0 } arg) return null;
            foreach (var part in arg.Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                if (string.Equals(part.Substring(0, colon).Trim(), Name, StringComparison.OrdinalIgnoreCase))
                {
                    string path = part.Substring(colon + 1).Trim();
                    return Path.IsPathRooted(path) ? path : Path.Combine(Paths.Data, path);
                }
            }
            return null;
        }

        /// <summary>How a warp would reach the cloister now, for the tab's rows.</summary>
        internal string Source()
        {
            if (GivenPack() is { } given && File.Exists(given)) return "given pack";
            if (File.Exists(KeptPack)) return "kept pack";
            if (DevSave > 0) return $"developer save {DevSave} + walk";
            return "no way yet";
        }
    }
}
