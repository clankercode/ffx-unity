// FFXU (lane B290, mod-actions): vetted game-changing actions (native/include/ffx_unity_cheats.h).
#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_grant_ap(IntPtr g, uint mask, uint amount);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_grant_ap_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_grant_items(IntPtr g, [In] uint[] itemIds, [In] uint[] amounts, uint count);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_grant_items_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_airship_destinations(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_unlock_airship_destinations(IntPtr g, uint mask);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_unlock_airship_destinations_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_primers_known(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_learn_primers(IntPtr g, uint mask);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_learn_primers_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_set_blitz_goals(IntPtr g, uint comp, uint player, uint goals);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_set_blitz_goals_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_dev_clear_airship_destinations(IntPtr g);

        /// <summary>The most one grant may give a member.</summary>
        public const uint GrantApMax = 99_999_999;
        /// <summary>Valid standard inventory item IDs and per-slot cap.</summary>
        public const uint GrantItemMin = 0x2000, GrantItemMax = 0x206f, GrantItemMaxAmount = 99;
        public const int GrantItemsMaxCount = 16;
        /// <summary>The 9 discoverable airship destination bits in SaveData + 0xc81 (Search + Password).</summary>
        public const uint AirshipDiscoverableMask = 0x07f5;
        /// <summary>The 26 known Al Bhed letter bits (g_SaveData + 0x3d10, save file +0x3d50; lane B365).</summary>
        public const uint PrimerAllMask = 0x03ff_ffff;
        /// <summary>Blitzball player count (0..59) and maximum editable saved goals per player (API 25).</summary>
        public const uint BlitzPlayerCount = 60, BlitzGoalMax = 9999;

        /// <summary>The answer to a <see cref="GrantAp"/> or <see cref="GrantItems"/> ticket.</summary>
        public enum GrantState { Pending, Done, Unknown }

        /// <summary>
        /// Queues <paramref name="amount"/> AP for each party member in <paramref name="mask"/> (bit 0 Tidus .. bit 6
        /// Rikku), paid on the game thread at the next frame boundary as the battle results pay AP. Returns a ticket,
        /// or 0 with <see cref="LastError"/> set when refused at once. The caller decides who may ask
        /// (<c>ModCheats</c>).
        /// </summary>
        public long GrantAp(uint mask, uint amount)
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_grant_ap(_game, mask, amount); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it (see the header for its fields).</summary>
        public GrantState GrantApResult(long ticket, out string json) => ReadCheatResult(ticket, ffxu_grant_ap_result, out json);

        /// <summary>
        /// Queues one or more inventory item grants (<paramref name="itemIds"/> in <c>0x2000..0x206f</c>,
        /// <paramref name="amounts"/> in <c>1..99</c>), applied on the game thread at the next frame boundary through
        /// <c>MsSaveItemUse</c>. Returns a ticket, or 0 with <see cref="LastError"/> set when refused at once.
        /// </summary>
        public long GrantItems(uint[] itemIds, uint[] amounts)
        {
            if (_game == IntPtr.Zero || itemIds == null || amounts == null || itemIds.Length == 0 || itemIds.Length != amounts.Length) return 0;
            try { return ffxu_grant_items(_game, itemIds, amounts, (uint)itemIds.Length); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it (see the header for its fields).</summary>
        public GrantState GrantItemsResult(long ticket, out string json) => ReadCheatResult(ticket, ffxu_grant_items_result, out json);

        /// <summary>
        /// Read-only query of the save's discoverable airship destination bits (<c>SaveData + 0xc81 &amp; 0x07f5</c>).
        /// Returns <c>0..0x07f5</c>, or <c>-1</c> when no game is loaded.
        /// </summary>
        public int AirshipDestinations()
        {
            if (_game == IntPtr.Zero) return -1;
            try { return ffxu_airship_destinations(_game); }
            catch (EntryPointNotFoundException) { return -1; }
        }

        /// <summary>
        /// Queues unlocking the discoverable airship destinations in <paramref name="mask"/> (subset of
        /// <see cref="AirshipDiscoverableMask"/>) on the game thread at the next frame boundary.
        /// Returns a ticket, or 0 with <see cref="LastError"/> set when refused at once.
        /// </summary>
        public long UnlockAirshipDestinations(uint mask)
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_unlock_airship_destinations(_game, mask); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it (see the header for its fields).</summary>
        public GrantState UnlockAirshipDestinationsResult(long ticket, out string json) =>
            ReadCheatResult(ticket, ffxu_unlock_airship_destinations_result, out json);

        /// <summary>
        /// Read-only query of the 26 known Al Bhed letter bits. Returns <c>0..0x03ffffff</c>, or <c>-1</c> when no game
        /// is loaded.
        /// </summary>
        public int PrimersKnown()
        {
            if (_game == IntPtr.Zero) return -1;
            try { return ffxu_primers_known(_game); }
            catch (EntryPointNotFoundException) { return -1; }
        }

        /// <summary>
        /// Queues learning the Al Bhed primers in <paramref name="mask"/> (subset of <see cref="PrimerAllMask"/>) on the
        /// game thread at the next frame boundary, each letter not known yet picked up as its primer is picked up
        /// (<c>TkMsImportantSet(0xa004 + bit)</c>). Refused at once with <see cref="LastError"/> set for a mask outside
        /// the 26 letters or with no game loaded; on the game thread in battle, in the sphere grid, during a room change,
        /// or while a save is written or loaded. Game menus and the compilation sphere's own screen are allowed.
        /// </summary>
        public long LearnPrimers(uint mask)
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_learn_primers(_game, mask); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it (see the header for its fields).</summary>
        public GrantState LearnPrimersResult(long ticket, out string json) =>
            ReadCheatResult(ticket, ffxu_learn_primers_result, out json);

        /// <summary>
        /// API 25: queues setting blitzball player <paramref name="player"/> (0..59)'s saved goals in
        /// <paramref name="comp"/> (<see cref="BlitzCompLeague"/> or <see cref="BlitzCompTournament"/>) to
        /// <paramref name="goals"/> (0..<see cref="BlitzGoalMax"/>) on the game thread at the next frame boundary.
        /// Returns a ticket (&gt; 0), or 0 with <see cref="LastError"/> set when refused at once.
        /// </summary>
        public long SetBlitzGoals(uint comp, uint player, uint goals)
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_set_blitz_goals(_game, comp, player, goals); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it (see the header for its fields).</summary>
        public GrantState SetBlitzGoalsResult(long ticket, out string json) =>
            ReadCheatResult(ticket, ffxu_set_blitz_goals_result, out json);

        /// <summary>Dev-only self-test seam (not exposed to Lua mods): clears only the 9 discoverable airship bits.</summary>
        public long DevClearAirshipDestinations()
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_dev_clear_airship_destinations(_game); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        private delegate int CheatResultFn(IntPtr g, long ticket, byte[] buf, uint cap);

        private GrantState ReadCheatResult(long ticket, CheatResultFn fn, out string json)
        {
            json = "";
            if (_game == IntPtr.Zero) return GrantState.Unknown;
            byte[] buffer = new byte[1024];
            try
            {
                int n = fn(_game, ticket, buffer, (uint)buffer.Length);
                if (n == -2) return GrantState.Pending;
                if (n < 0) return GrantState.Unknown;
                if (n >= buffer.Length)
                {
                    buffer = new byte[n + 1];
                    n = fn(_game, ticket, buffer, (uint)buffer.Length);
                    if (n < 0 || n >= buffer.Length) return GrantState.Unknown;
                }
                json = Encoding.UTF8.GetString(buffer, 0, n);
                return GrantState.Done;
            }
            catch (EntryPointNotFoundException) { return GrantState.Unknown; }
        }
    }
}
