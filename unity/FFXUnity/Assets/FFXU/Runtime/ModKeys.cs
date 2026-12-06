// FFXU (lane B91, lua-api-2): the keys Lua mods bind (ffxu.keys.bind), shown on Settings › Controls under each mod.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// The keys mods have bound: a mod may take a key nobody else uses (not one of FFXU's own, fixed or rebindable, not
    /// one the game reads, not a modifier, not another mod's). The mod loader (<c>FFXU.Modding</c>) fills it and polls
    /// it; the Controls page lists it under each mod's name. The player picks another key in the mod's
    /// <c>settings.toml</c> (<c>[keys]</c>), so a mod's key never moves under FFXU's or the game's. Main thread only.
    /// </summary>
    public static class ModKeys
    {
        public sealed class Entry
        {
            public string ModId = "", ModName = "", Name = "", Label = "";
            public Key Key;
        }

        private static readonly List<Entry> List = new List<Entry>();
        public static IReadOnlyList<Entry> Entries => List;
        /// <summary>Goes up when a key is bound or released (the Controls page re-lists them).</summary>
        public static int Version { get; private set; }

        /// <summary>The Input System key named <paramref name="name"/> ("H", "F5", "Numpad7"), or Key.None.</summary>
        public static Key Parse(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return Key.None;
            string s = name!.Trim();
            if (s.Length == 1 && char.IsDigit(s[0])) s = "Digit" + s;
            return char.IsLetterOrDigit(s[0]) && Enum.TryParse(s, true, out Key key) && key != Key.None && Enum.IsDefined(typeof(Key), key)
                ? key : Key.None;
        }

        /// <summary>Binds <paramref name="keyName"/> for mod <paramref name="modId"/>'s action <paramref name="name"/>
        /// (again: its key changes). Null when bound, else who holds the key.</summary>
        public static string? Bind(UserSettings prefs, string modId, string modName, string name, string keyName, string label)
        {
            var key = Parse(keyName);
            if (key == Key.None) return $"'{keyName}' is not a key name (H, F5, Numpad7, ...)";
            foreach (var e in List)
                if (e.Key == key && !(e.ModId == modId && e.Name == name))
                    return $"{FfxuKeys.KeyName(key)} is held by mod {e.ModName}: {e.Label}";
            string? held = FfxuKeys.ModConflict(prefs, key);
            if (held != null) return $"{FfxuKeys.KeyName(key)} is held by {held}";
            foreach (var e in List)
                if (e.ModId == modId && e.Name == name) { e.Key = key; e.Label = label; e.ModName = modName; Version++; return null; }
            List.Add(new Entry { ModId = modId, ModName = modName, Name = name, Label = label, Key = key });
            List.Sort((a, b) => string.CompareOrdinal(a.ModId, b.ModId) is int c && c != 0 ? c : string.CompareOrdinal(a.Name, b.Name));
            Version++;
            return null;
        }

        /// <summary>Every key of <paramref name="modId"/> goes (it stopped or reloads).</summary>
        public static void Release(string modId)
        {
            if (List.RemoveAll(e => e.ModId == modId) > 0) Version++;
        }

        /// <summary>The mod holding <paramref name="key"/> ("mod Name: Label"), or null: FFXU's and the game's rebinds
        /// refuse a mod's key.</summary>
        public static string? Holder(Key key)
        {
            foreach (var e in List) if (e.Key == key) return $"mod {e.ModName}: {e.Label}";
            return null;
        }

        /// <summary>For the tests: no keys.</summary>
        internal static void ClearForTest() { List.Clear(); Version++; }
    }
}
