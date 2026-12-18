// FFXU (lane B431, ability-unlearn): Ability Curator reader and typed edit queue
// (native/include/ffx_unity_ability_curator.h).
#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_ability_curator_state(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string section, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_ability_curator_apply(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_ability_curator_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_ability_curator_keep(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string keepJson);

        /// <summary>
        /// Read-only JSON query of an Ability Curator section: <c>"selection"</c> (Triangle › Abilities and the command
        /// under its cursor, with the rules' answer for that row), <c>"character:N"</c> (N in 0..6: that party member's
        /// four Abilities-page tabs and the unlearned list), <c>"keep"</c> (the kept-unlearned set) or
        /// <c>"command:CHR:CMD"</c> (decimal: the rules' answer for one ability of one party member). Returns false when
        /// no game is loaded or the section is unknown; <see cref="LastStateRead"/> then says which.
        /// </summary>
        public bool AbilityCuratorState(string section, out string json)
        {
            json = "";
            if (_game == IntPtr.Zero || string.IsNullOrEmpty(section))
            {
                LastStateRead = "ability curator '" + section + "': no game";
                return false;
            }
            try { return TryReadText("ability curator", section, (b, n) => ffxu_ability_curator_state(_game, section, b, n), 8192, out json); }
            catch (EntryPointNotFoundException)
            {
                LastStateRead = "ability curator '" + section + "': the native library has no such reader";
                return false;
            }
        }

        /// <summary>
        /// Queues a validated JSON ability edit (<c>{"op":"set_ability","chr":N,"cmd":ID,"learned":bool}</c>) on the
        /// game thread at the next frame boundary. Returns a ticket (&gt; 0), or 0 with <see cref="LastError"/> set
        /// when refused at once.
        /// </summary>
        public long AbilityCuratorApply(string requestJson)
        {
            if (_game == IntPtr.Zero || string.IsNullOrEmpty(requestJson)) return 0;
            try { return ffxu_ability_curator_apply(_game, requestJson); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it.</summary>
        public GrantState AbilityCuratorResult(long ticket, out string json) =>
            ReadCheatResult(ticket, ffxu_ability_curator_result, out json);

        /// <summary>
        /// Replaces the kept-unlearned set (<c>{"keep":[[cmd,...] per party member]}</c>): what the game thread clears
        /// again whenever the game gives a bit back (after a load, the sphere grid), never in battle. Works with no game
        /// loaded. Returns the number of commands kept, or -1 with <see cref="LastError"/> set.
        /// </summary>
        public int AbilityCuratorKeep(string keepJson)
        {
            if (_game == IntPtr.Zero || string.IsNullOrEmpty(keepJson)) return -1;
            try { return ffxu_ability_curator_keep(_game, keepJson); }
            catch (EntryPointNotFoundException) { return -1; }
        }
    }
}
