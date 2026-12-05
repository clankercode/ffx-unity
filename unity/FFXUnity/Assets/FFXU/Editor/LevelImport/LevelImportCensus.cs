#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane R6: reads a room's foliage census (<c>tools/foliage-census.py</c> writes
    /// <c>.scratch/foliage/census/&lt;room&gt;.json</c>: a list of rows, each with the glTF <c>material</c> index and
    /// its <c>class</c>).
    /// </summary>
    public static class LevelImportCensus
    {
        /// <summary>The census classes that are plants (the census's <c>FOLIAGE</c>).</summary>
        public static readonly string[] FoliageClasses = { "leaf-card", "frond", "grass-card", "ground-grass" };

        public static bool IsFoliage(string? censusClass) =>
            censusClass != null && Array.IndexOf(FoliageClasses, censusClass) >= 0;

        /// <summary>Each material index's class; rows without an integer <c>material</c> or a string <c>class</c> are skipped.</summary>
        public static Dictionary<int, string> Parse(string json)
        {
            var classes = new Dictionary<int, string>();
            if (JToken.Parse(json) is not JArray rows) return classes;
            foreach (var row in rows)
            {
                if (row is not JObject o) continue;
                var m = o["material"];
                var c = o["class"];
                if (m == null || m.Type != JTokenType.Integer || c == null || c.Type != JTokenType.String) continue;
                classes[(int)m] = (string)c!;
            }
            return classes;
        }

        /// <summary>The census at <paramref name="path"/>, or null when there is none.</summary>
        public static Dictionary<int, string>? Load(string path) => File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
    }
}
