#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B614 (mp-encounters): random battles as a mod may steer them (native/include/ffx_unity_core.h,
    // ffxu_encounters_*). The game's own switch is never written.
    public sealed partial class FfxGame
    {
        /// <summary>Whether a step can lead to a random battle: <c>ffxu_encounters_state</c> (32 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct EncountersState
        {
            /// <summary>The game's own switches: <c>g_BattleEnable</c>, and those of the field's scripts.</summary>
            public uint GameOn;
            /// <summary>The player's booster: 0 none, 1 normal, 2 frequent.</summary>
            public uint Mode;
            /// <summary>0 while somebody wears No Encounters (it counts in mode 1 only).</summary>
            public uint GearOn;
            /// <summary>1 while the wish for none holds.</summary>
            public uint Off;
            /// <summary>1 while the wish to hold those that come does.</summary>
            public uint Hold;
            /// <summary>Battles held so far in this process: another number, another battle.</summary>
            public uint Held;
            /// <summary>The held battle: map &lt;&lt; 16 | formation; 0 when it cannot be read.</summary>
            public uint Label;
            /// <summary>How long it is still held at most, in milliseconds; 0 when none is.</summary>
            public uint LeftMs;
        }

        /// <summary><see cref="WantEncounters"/>'s flags: no random battles; hold those that come (a call without it lets
        /// the one held now start).</summary>
        public const uint EncountersOff = 1, EncountersHold = 2;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_encounters_want(IntPtr g, uint flags);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_encounters_status(IntPtr g, out EncountersState state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_encounter_zone(IntPtr g, int room, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_field_warp(IntPtr g, int room, int entrance, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_label_exists(IntPtr g, uint label);

        /// <summary>A room's random battles (<c>ffxu_encounter_zone</c>).</summary>
        [Serializable]
        public sealed class EncounterZone
        {
            /// <summary>False before the game has read its tables, or without the archive.</summary>
            public bool ready;
            /// <summary>The map number the room's encounters roll by (not the room's own); 0: the room has none.</summary>
            public int map;
            public EncounterZoneGroup[] groups = Array.Empty<EncounterZoneGroup>();
        }

        [Serializable]
        public sealed class EncounterZoneGroup
        {
            /// <summary>The battle map word, its level, and the rate (0: only scripts start these).</summary>
            public int map, rate;
            public string level = "";
            public EncounterZoneFormation[] formations = Array.Empty<EncounterZoneFormation>();
        }

        [Serializable]
        public sealed class EncounterZoneFormation
        {
            /// <summary>The weight is the one in use on the map the game rolls by now, else the shipped default.</summary>
            public int id, weight;
        }

        private bool _noEncounters;

        /// <summary>
        /// What is wanted of the random battles (<see cref="EncountersOff"/>, <see cref="EncountersHold"/>, 0 the game's own way). It holds for 10 s after
        /// it was last said: say it every frame while it is wanted. False without a game or with an older native library.
        /// </summary>
        public bool WantEncounters(uint flags)
        {
            if (_game == IntPtr.Zero || _noEncounters) return false;
            try { return ffxu_encounters_want(_game, flags) == 1; }
            catch (EntryPointNotFoundException) { _noEncounters = true; return false; }
        }

        /// <summary>The random battles of room <paramref name="room"/> (an event map number), from the game's own tables;
        /// null while they cannot be read. <paramref name="why"/>: the fault when the native side had one, else null.</summary>
        public EncounterZone? EncounterZoneOf(int room, out string? why)
        {
            why = null;
            if (_game == IntPtr.Zero || _noEncounters) return null;
            try { return ReadZone((b, n) => ffxu_encounter_zone(_game, room, b, n), out why); }
            catch (EntryPointNotFoundException) { _noEncounters = true; return null; }
        }

        /// <summary><see cref="EncounterZoneOf"/>'s reading of what the native side answers: -1, its own fault (a panic),
        /// is a reason too and never an exception, which would stop the mod that asked.</summary>
        internal static EncounterZone? ReadZone(TextResult ask, out string? why)
        {
            why = null;
            try { return Parse<EncounterZone>(ReadText(ask)) is { ready: true } z ? z : null; }
            catch (InvalidOperationException e) { why = e.Message; return null; }
        }

        /// <summary>
        /// Takes the player to entrance <paramref name="entrance"/> of room <paramref name="room"/> for a mod. Null when asked
        /// for, else why not: <see cref="MapJumpRefusal"/>'s reasons, a room that is a title, opening or game over screen, no
        /// room of the game, a leftover or a dead end, or an entrance the room's own event script does not have.
        /// </summary>
        public string? FieldWarp(int room, int entrance)
        {
            if (_game == IntPtr.Zero) return "game is not running";
            try { return ReadWarp((b, n) => ffxu_field_warp(_game, room, entrance, b, n)); }
            catch (EntryPointNotFoundException) { return "this FFXU's native library is older"; }
        }

        /// <summary><see cref="FieldWarp"/>'s reading of what the native side answers; -1 as in <see cref="ReadZone"/>.</summary>
        internal static string? ReadWarp(TextResult ask)
        {
            try { return ReadText(ask) is { Length: > 0 } why ? why : null; }
            catch (InvalidOperationException e) { return e.Message; }
        }

        /// <summary>
        /// Whether the game's own tables have the battle <paramref name="label"/> (map &lt;&lt; 16 | formation); null while
        /// nobody can tell. For every label another player sent, before a battle is started by it: the game takes an
        /// unknown one without a word. (No caller yet: it is for lane B611's API 61.)
        /// </summary>
        public bool? BattleLabelExists(uint label)
        {
            if (_game == IntPtr.Zero || _noEncounters) return null;
            try { return ffxu_battle_label_exists(_game, label) switch { 1 => true, 0 => false, _ => (bool?)null }; }
            catch (EntryPointNotFoundException) { _noEncounters = true; return null; }
        }

        /// <summary>The game's switches as they stand, and the wish. False without a running game or with an older native
        /// library.</summary>
        public bool TryEncounters(out EncountersState state)
        {
            state = default;
            if (_game == IntPtr.Zero || _noEncounters) return false;
            try { return ffxu_encounters_status(_game, out state) == 1; }
            catch (EntryPointNotFoundException) { _noEncounters = true; return false; }
        }
    }
}
