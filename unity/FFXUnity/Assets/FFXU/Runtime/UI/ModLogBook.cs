// FFXU (lane B396, primer-scan-budget): the mods' log as Esc › Mods › Logs shows it: the last lines every mod wrote
// (ffxu.log, print, its errors and the host's words about it), newest last, in a fixed ring.
using System;
using System.Collections.Generic;
using System.Text;

namespace FFXU.Runtime.UI
{
    /// <summary>One line of the mods' log.</summary>
    public struct ModLogLine
    {
        /// <summary>When it was written (local clock, <see cref="DateTime.Ticks"/>).</summary>
        public long Ticks;
        public string ModId, ModName, Text;
        public bool Error;
        /// <summary><see cref="Format"/>'s text, made once when the page first shows the line.</summary>
        internal string Shown;

        /// <summary>"12:04:31 · Primer Helper · text": what the page and Copy show.</summary>
        public string Format() => new DateTime(Ticks).ToString("HH:mm:ss") + " · " + ModName + " · " + Text;
    }

    /// <summary>
    /// The last <see cref="Capacity"/> lines of the mods' log in a ring (the oldest goes when a new one comes). The loader
    /// (the <c>FFXU.Modding</c> assembly) adds them; Esc › Mods › Logs reads them only while it is shown and only when
    /// <see cref="Version"/> moved. Adding a line allocates nothing beyond the strings it is given. Main thread only.
    /// </summary>
    public static class ModLogBook
    {
        public const int Capacity = 1000;
        private static readonly ModLogLine[] Ring = new ModLogLine[Capacity];
        private static int _first, _count;

        /// <summary>The lines held now (at most <see cref="Capacity"/>).</summary>
        public static int Count => _count;
        /// <summary>Goes up with every added line and every clear.</summary>
        public static int Version { get; private set; }

        public static void Add(string modId, string modName, string text, bool error, long ticks)
        {
            int at = (_first + _count) % Capacity;
            if (_count == Capacity) _first = (_first + 1) % Capacity;
            else _count++;
            Ring[at] = new ModLogLine
            {
                Ticks = ticks, ModId = modId ?? "", ModName = string.IsNullOrEmpty(modName) ? modId ?? "" : modName,
                Text = text ?? "", Error = error,
            };
            Version++;
        }

        /// <summary>Line <paramref name="i"/>, oldest first (0 .. <see cref="Count"/> - 1).</summary>
        public static ModLogLine Get(int i)
        {
            if ((uint)i >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(i));
            return Ring[(_first + i) % Capacity];
        }

        /// <summary>Line <paramref name="i"/> as the page shows it, made once a line (a rebuild after a new line makes
        /// only the new line's text).</summary>
        public static string Formatted(int i)
        {
            if ((uint)i >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(i));
            int at = (_first + i) % Capacity;
            return Ring[at].Shown ?? (Ring[at].Shown = Ring[at].Format());
        }

        public static void Clear()
        {
            Array.Clear(Ring, 0, Ring.Length);
            _first = _count = 0;
            Version++;
        }

        /// <summary>The lines of mod <paramref name="modId"/> (null or "": every mod), oldest first, as indices for
        /// <see cref="Get"/>, into <paramref name="into"/> (cleared first).</summary>
        public static void Filter(string modId, List<int> into)
        {
            into.Clear();
            bool all = string.IsNullOrEmpty(modId);
            for (int i = 0; i < _count; i++)
                if (all || string.Equals(Ring[(_first + i) % Capacity].ModId, modId, StringComparison.Ordinal)) into.Add(i);
        }

        /// <summary>The mods that have a line now, by id in the order they first appear, into <paramref name="ids"/> and
        /// their names into <paramref name="names"/> (both cleared first).</summary>
        public static void Mods(List<string> ids, List<string> names)
        {
            ids.Clear();
            names.Clear();
            for (int i = 0; i < _count; i++)
            {
                var line = Ring[(_first + i) % Capacity];
                if (ids.Contains(line.ModId)) continue;
                ids.Add(line.ModId);
                names.Add(line.ModName);
            }
        }

        /// <summary>Copy's text: the lines of <paramref name="modId"/> (null or "": all), one a line, oldest first.</summary>
        public static string Text(string modId)
        {
            var sb = new StringBuilder();
            bool all = string.IsNullOrEmpty(modId);
            for (int i = 0; i < _count; i++)
            {
                var line = Ring[(_first + i) % Capacity];
                if (!all && !string.Equals(line.ModId, modId, StringComparison.Ordinal)) continue;
                sb.Append(line.Error ? "[error] " : "").Append(line.Format()).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Tests: back to nothing.</summary>
        internal static void ResetForTest() => Clear();
    }
}
