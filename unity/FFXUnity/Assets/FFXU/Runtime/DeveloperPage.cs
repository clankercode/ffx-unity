using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The rows of the options' "Developer" page: the one place for developer switches and live tuning. The page is
    /// shown only in dev builds (<see cref="Available"/>). A feature adds a row with one call, from anywhere, before
    /// or after the menu is built:
    /// <code>DeveloperPage.Toggle("Physics", "Show colliders", () => show, v => show = v);</code>
    /// A row is a name, a value to show and a step back or forward, which is what the options' rows are; the menu
    /// draws them and knows nothing else about them.
    /// </summary>
    public static class DeveloperPage
    {
        public const string Title = "Developer";

        /// <summary>Whether this build shows the page.</summary>
        public static bool Available => BuildFlavor.IsDev;

        /// <summary>The options' pages for a build: <paramref name="pages"/>, and the Developer page last in a dev build.</summary>
        public static string[] Pages(string[] pages, bool dev)
        {
            if (!dev) return pages;
            var all = new string[pages.Length + 1];
            Array.Copy(pages, all, pages.Length);
            all[pages.Length] = Title;
            return all;
        }

        public sealed class Row
        {
            /// <summary>The feature the row belongs to; rows of one section stay together, in the order added.</summary>
            public string Section = "";
            public string Name = "";
            /// <summary>The value as shown.</summary>
            public Func<string> Read = () => "";
            /// <summary>One step back (-1) or forward (+1); a row that only does something takes either.</summary>
            public Action<int> Change = _ => { };
        }

        private static readonly List<Row> List = new List<Row>();
        public static IReadOnlyList<Row> Rows => List;
        /// <summary>Goes up when rows are added or removed (a menu already built rebuilds its page).</summary>
        public static int Version { get; private set; }

        /// <summary>Adds a row: a value to show and a step back or forward.</summary>
        public static Row Add(string section, string name, Func<string> read, Action<int> change)
        {
            var row = new Row { Section = section ?? "", Name = name ?? "", Read = read ?? (() => ""), Change = change ?? (_ => { }) };
            // after the last row of its section, so sections stay together whatever the order of the calls
            int at = List.Count;
            for (int i = List.Count - 1; i >= 0; i--)
                if (List[i].Section == row.Section) { at = i + 1; break; }
            List.Insert(at, row);
            Version++;
            return row;
        }

        /// <summary>An on/off row.</summary>
        public static Row Toggle(string section, string name, Func<bool> get, Action<bool> set) =>
            Add(section, name, () => get() ? "On" : "Off", _ => set(!get()));

        /// <summary>A number stepped between two limits (it stops at either end).</summary>
        public static Row Number(string section, string name, Func<float> get, Action<float> set, float min, float max, float step,
            string format = "0.##", string unit = "") =>
            Add(section, name, () => get().ToString(format, CultureInfo.InvariantCulture) + unit,
                direction => set(Stepped(get(), direction, min, max, step)));

        /// <summary>One of a list of names; stepping past either end comes round to the other.</summary>
        public static Row Choice(string section, string name, string[] names, Func<int> get, Action<int> set) =>
            Add(section, name, () => names[Mathf.Clamp(get(), 0, names.Length - 1)],
                direction => set(((Mathf.Clamp(get(), 0, names.Length - 1) + Math.Sign(direction)) % names.Length + names.Length) % names.Length));

        /// <summary>A row that does something when chosen (a button); <paramref name="label"/> says what.</summary>
        public static Row Button(string section, string name, string label, Action run) =>
            Add(section, name, () => label, _ => run());

        /// <summary>Removes a section's rows (a feature that goes away, and tests).</summary>
        public static void Remove(string section)
        {
            if (List.RemoveAll(row => row.Section == section) > 0) Version++;
        }

        /// <summary>
        /// The value one step on from <paramref name="value"/>, on the grid of whole steps from
        /// <paramref name="min"/> (so stepping up and back returns exactly), kept within the limits.
        /// </summary>
        public static float Stepped(float value, int direction, float min, float max, float step)
        {
            if (step <= 0 || float.IsNaN(value)) return Mathf.Clamp(value, min, max);
            float steps = Mathf.Round((value - min) / step) + Math.Sign(direction);
            return Mathf.Clamp(min + steps * step, min, max);
        }
    }
}
