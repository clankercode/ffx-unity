// FFXU (lane B62, lua-mods): the rows of Settings › Mods, filled by the mod loader (FFXU.Modding).
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// What Settings › Mods lists below its own "Lua mods" switch: one row per mod and the loader's buttons. The loader
    /// (the <c>FFXU.Modding</c> assembly, docs/modding.md) sets them; the options page draws them as its other rows and
    /// knows nothing else about mods, so the core never depends on the loader. A row's <see cref="Note"/> (its last
    /// error) is a line under it. Read on the main thread only.
    /// </summary>
    public static class ModsPage
    {
        public sealed class Row
        {
            public string Name = "";
            /// <summary>The value as shown ("On", "Off", "Error").</summary>
            public Func<string> Read = () => "";
            /// <summary>One step back (-1) or forward (+1); a button takes either.</summary>
            public Action<int> Change = _ => { };
            /// <summary>A line under the row (a mod's last error), or null for none. Return a cached string: it is
            /// read every frame the page is open.</summary>
            public Func<string> Note;
        }

        private static readonly List<Row> List = new List<Row>();
        public static IReadOnlyList<Row> Rows => List;
        /// <summary>A line at the top of the page (how many mods, the folder), or "" for none. Cached by the loader.</summary>
        public static string Status { get; private set; } = "";
        /// <summary>Goes up when the rows change (an open page rebuilds).</summary>
        public static int Version { get; private set; }

        /// <summary>Replaces every row and the status line.</summary>
        public static void Set(IEnumerable<Row> rows, string status)
        {
            List.Clear();
            if (rows != null) List.AddRange(rows);
            Status = status ?? "";
            Version++;
        }

        /// <summary>Only the status line (the rows stay).</summary>
        public static void SetStatus(string status)
        {
            if (status == Status) return;
            Status = status ?? "";
            Version++;
        }
    }
}
