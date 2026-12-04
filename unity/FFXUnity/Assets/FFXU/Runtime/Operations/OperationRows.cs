// FFXU (lane B26, ops-cameras): the operations menu's rows, added the way the Developer page's are.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime.Operations
{
    /// <summary>
    /// The rows of the operations menu (a double tap of <c>\</c>, every build). A feature adds a row with one call, from
    /// anywhere, before or after the menu is built, as it adds a row to the Developer page:
    /// <code>OperationRows.Toggle("Camera", "Show the boom", () => show, v => show = v);</code>
    /// A row is a name, a value to show and a step back or forward (<see cref="DeveloperPage.Row"/>); the menu draws
    /// them and knows nothing else about them. A row's step may say what happened with <see cref="Say"/>.
    /// </summary>
    public static class OperationRows
    {
        private static readonly List<DeveloperPage.Row> List = new List<DeveloperPage.Row>();
        public static IReadOnlyList<DeveloperPage.Row> Rows => List;
        /// <summary>Goes up when rows are added or removed (an open menu rebuilds).</summary>
        public static int Version { get; private set; }
        /// <summary>The last thing a row said, shown under the rows; <see cref="SaidSeq"/> goes up with each.</summary>
        public static string Said { get; private set; } = "";
        public static int SaidSeq { get; private set; }

        public static void Say(string message) { Said = message ?? ""; SaidSeq++; }

        /// <summary>Adds a row: a value to show and a step back (-1) or forward (+1).</summary>
        public static DeveloperPage.Row Add(string section, string name, Func<string> read, Action<int> change)
        {
            var row = new DeveloperPage.Row { Section = section ?? "", Name = name ?? "", Read = read ?? (() => ""), Change = change ?? (_ => { }) };
            // after the last row of its section, so sections stay together whatever the order of the calls
            int at = List.Count;
            for (int i = List.Count - 1; i >= 0; i--)
                if (List[i].Section == row.Section) { at = i + 1; break; }
            List.Insert(at, row);
            Version++;
            return row;
        }

        /// <summary>An on/off row.</summary>
        public static DeveloperPage.Row Toggle(string section, string name, Func<bool> get, Action<bool> set) =>
            Add(section, name, () => get() ? "On" : "Off", _ => set(!get()));

        /// <summary>A number stepped between two limits (it stops at either end).</summary>
        public static DeveloperPage.Row Number(string section, string name, Func<float> get, Action<float> set, float min, float max, float step,
            string format = "0.##", string unit = "") =>
            Add(section, name, () => get().ToString(format, CultureInfo.InvariantCulture) + unit,
                direction => set(DeveloperPage.Stepped(get(), direction, min, max, step)));

        /// <summary>One of a list of names; stepping past either end comes round to the other.</summary>
        public static DeveloperPage.Row Choice(string section, string name, string[] names, Func<int> get, Action<int> set) =>
            Add(section, name, () => names[Mathf.Clamp(get(), 0, names.Length - 1)],
                direction => set(((Mathf.Clamp(get(), 0, names.Length - 1) + Math.Sign(direction)) % names.Length + names.Length) % names.Length));

        /// <summary>A row that does something when chosen (a button); <paramref name="label"/> says what.</summary>
        public static DeveloperPage.Row Button(string section, string name, string label, Action run) =>
            Add(section, name, () => label, _ => run());

        /// <summary>Removes a section's rows (a feature that goes away, and tests).</summary>
        public static void Remove(string section)
        {
            if (List.RemoveAll(row => row.Section == section) > 0) Version++;
        }
    }

    /// <summary>
    /// Two presses of one key within <see cref="Window"/> seconds make a double tap; the press that completes one starts
    /// nothing (a third press is a new first). Pure, for the tests.
    /// </summary>
    public sealed class DoubleTap
    {
        /// <summary>The owner's "double tap": about 350 ms between the two presses.</summary>
        public const double DefaultWindow = 0.35;
        public double Window = DefaultWindow;
        private double _first = double.NegativeInfinity;

        /// <summary>A press at <paramref name="now"/> (seconds); true when it completes a double tap.</summary>
        public bool Press(double now)
        {
            // a microsecond of slack: 1.35 - 1.0 is a hair over 0.35 in binary
            if (now - _first <= Window + 1e-6 && now >= _first) { _first = double.NegativeInfinity; return true; }
            _first = now;
            return false;
        }

        /// <summary>Forgets a first press (focus lost, the key went to someone else).</summary>
        public void Reset() => _first = double.NegativeInfinity;
    }
}
