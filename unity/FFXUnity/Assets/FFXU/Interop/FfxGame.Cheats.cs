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

        /// <summary>The most one grant may give a member.</summary>
        public const uint GrantApMax = 99_999_999;

        /// <summary>The answer to a <see cref="GrantAp"/> ticket.</summary>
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
        public GrantState GrantApResult(long ticket, out string json)
        {
            json = "";
            if (_game == IntPtr.Zero) return GrantState.Unknown;
            byte[] buffer = new byte[1024];
            try
            {
                int n = ffxu_grant_ap_result(_game, ticket, buffer, (uint)buffer.Length);
                if (n == -2) return GrantState.Pending;
                if (n < 0) return GrantState.Unknown;
                if (n >= buffer.Length)
                {
                    buffer = new byte[n + 1];
                    n = ffxu_grant_ap_result(_game, ticket, buffer, (uint)buffer.Length);
                    if (n < 0 || n >= buffer.Length) return GrantState.Unknown;
                }
                json = Encoding.UTF8.GetString(buffer, 0, n);
                return GrantState.Done;
            }
            catch (EntryPointNotFoundException) { return GrantState.Unknown; }
        }
    }
}
