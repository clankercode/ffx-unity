// FFXU (lane B197 field-pyreflies): which of a field program's draws are the game's pyrefly cards. A draw is one
// when its texture is a pyrefly wisp sheet (or the glow core drawn with it) by full path: the map's own folder and
// the sheet's name, or the shared battle-effect folder's wisp sheet. A bare file name is never enough: the same
// names repeat on unrelated fire, smoke, glints and spell art (14592_19_0_0_512_256 is in 13 files, 3 of them
// pyreflies; 14336_19_0_0_512_256 is a pyrefly in genk01 and a white glint in kino07 and mihn00).
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.Looks.Fire
{
    internal static class FieldPyreflyArt
    {
        internal enum Kind : byte
        {
            /// <summary>Not a pyrefly card (or not a field program's draw).</summary>
            Other = 0,
            /// <summary>The glow core drawn at the pyrefly's head.</summary>
            Core = 1,
            /// <summary>The wisp sheet: the trail of puffs behind the head (pppKeShpTail*) or a wisp billboard.</summary>
            Wisp = 2,
        }

        /// <summary>One map's own pyrefly sheets (lane B79's survey, checked live by B197's census).</summary>
        internal readonly struct MapSheets
        {
            public readonly string Map, Wisp, Core;
            public MapSheets(string map, string wisp, string core) { Map = map; Wisp = wisp; Core = core; }
        }

        /// <summary>The maps that ship their own 8×4 wisp sheet with a glow core beside it.</summary>
        internal static readonly MapSheets[] MapLocal =
        {
            new("znkd06", "14592_19_0_0_512_256", "14496_19_0_0_128_64"),
            new("zkrn00", "14592_19_0_0_512_256", "14496_19_0_0_128_64"),
            new("zkrn01", "14592_19_0_0_512_256", "14496_19_0_0_128_64"),
            new("bvyt00", "14340_19_0_0_512_256", "14272_19_0_0_128_64"),
            new("genk01", "14336_19_0_0_512_256", "14944_19_0_0_128_64"),
        };

        /// <summary>The shared 8×2 wisp sheet the other field maps draw (and the battle's deaths, which are not field programs).</summary>
        internal const string SharedFolder = "/dat_et/bat_eff/et_tex/";
        internal const string SharedWisp = "16032_19_0_0_256_64";
        /// <summary>The shared glow-core/trail atlas drawn beside the shared wisp.</summary>
        internal const string SharedCore = "15456_19_0_0_256_1024";

        // texture path -> kind, per map (the game's names are interned by the capture's decoder: a lookup, no scan)
        private static readonly Dictionary<string, Kind> Cache = new(StringComparer.Ordinal);
        private static string? _cacheMap;

        /// <summary>
        /// The kind of a field-program draw's texture in map <paramref name="mapCode"/> (<c>genk01</c>): the map's own
        /// sheets by their folder, or the shared sheets by theirs.
        /// </summary>
        internal static Kind Classify(string? mapCode, string? texture)
        {
            if (string.IsNullOrEmpty(texture) || string.IsNullOrEmpty(mapCode)) return Kind.Other;
            if (!string.Equals(_cacheMap, mapCode, StringComparison.Ordinal)) { Cache.Clear(); _cacheMap = mapCode; }
            if (Cache.TryGetValue(texture!, out var kind)) return kind;
            kind = ClassifyUncached(mapCode!, texture!);
            Cache[texture!] = kind;
            return kind;
        }

        internal static Kind ClassifyUncached(string mapCode, string texture)
        {
            string path = texture.Replace('\\', '/');
            string file = FileStem(path);
            if (file.Length == 0) return Kind.Other;
            if (path.IndexOf(SharedFolder, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (string.Equals(file, SharedWisp, StringComparison.OrdinalIgnoreCase)) return Kind.Wisp;
                if (string.Equals(file, SharedCore, StringComparison.OrdinalIgnoreCase)) return Kind.Core;
                return Kind.Other;
            }
            foreach (var m in MapLocal)
            {
                if (!string.Equals(m.Map, mapCode, StringComparison.Ordinal)) continue;
                // the map's own folder: map/<area>/<map>/fp/tex/
                if (path.IndexOf("/" + m.Map + "/fp/tex/", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (string.Equals(file, m.Wisp, StringComparison.OrdinalIgnoreCase)) return Kind.Wisp;
                if (string.Equals(file, m.Core, StringComparison.OrdinalIgnoreCase)) return Kind.Core;
            }
            return Kind.Other;
        }

        /// <summary>The file's name without folder or extensions (<c>14592_19_0_0_512_256</c>).</summary>
        internal static string FileStem(string path)
        {
            int slash = path.LastIndexOf('/');
            string name = slash >= 0 ? path.Substring(slash + 1) : path;
            int dot = name.IndexOf('.');
            return dot >= 0 ? name.Substring(0, dot) : name;
        }

        /// <summary>The map code of a level (<c>/map/genk/genk01/</c> → <c>genk01</c>), or null outside the field.</summary>
        internal static string? MapCodeOf(string? level)
        {
            if (string.IsNullOrEmpty(level) || !level!.StartsWith("/map/", StringComparison.Ordinal)) return null;
            int end = level.Length;
            while (end > 0 && level[end - 1] == '/') end--;
            int start = end;
            while (start > 0 && level[start - 1] != '/') start--;
            return end > start ? level.Substring(start, end - start) : null;
        }

        /// <summary>Whether an effect id is a field program's (<c>genk01-fp7</c>), not a spell's (<c>magic-01e1</c>).</summary>
        internal static bool IsFieldProgram(string? id) =>
            id != null && id.IndexOf("-fp", StringComparison.Ordinal) > 0 && !id.StartsWith("magic-", StringComparison.Ordinal);
    }
}
