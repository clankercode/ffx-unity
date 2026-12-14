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

        /// <summary>The most one grant may give a member.</summary>
        public const uint GrantApMax = 99_999_999;
        /// <summary>Valid standard inventory item IDs and per-slot cap.</summary>
        public const uint GrantItemMin = 0x2000, GrantItemMax = 0x206f, GrantItemMaxAmount = 99;
        public const int GrantItemsMaxCount = 16;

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
