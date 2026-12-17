// FFXU (lane B517, soundtrack-toggle): the save's Arranged/Original soundtrack value and its frame-boundary switch
// (native/include/ffx_unity_soundtrack.h).
#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_soundtrack_state(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_soundtrack_apply(IntPtr g, int original);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_soundtrack_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_soundtrack_bank(IntPtr g);

        [Serializable]
        private sealed class SoundtrackStateJson
        {
            public int value;
            public bool available;
            public string reason = "";
        }

        [Serializable]
        private sealed class SoundtrackApplyJson
        {
            public bool ok;
            public int save_byte = -1;
            public string error = "";
        }

        /// <summary>
        /// Reads the running game's soundtrack state: the save byte at <c>g_SaveData + 0x5ec</c> (<paramref name="value"/>
        /// 0 Arranged, 1 Original), whether the switch can run now, and why not when refused. False when no game is loaded.
        /// </summary>
        public bool SoundtrackState(out int value, out bool available, out string reason)
        {
            value = 0; available = false; reason = "the game is not running";
            if (_game == IntPtr.Zero) return false;
            byte[] buffer = new byte[512];
            try
            {
                int n = ffxu_soundtrack_state(_game, buffer, (uint)buffer.Length);
                if (n < 0) return false;
                if (n >= buffer.Length)
                {
                    buffer = new byte[n + 1];
                    n = ffxu_soundtrack_state(_game, buffer, (uint)buffer.Length);
                    if (n < 0 || n >= buffer.Length) return false;
                }
                var st = JsonUtility.FromJson<SoundtrackStateJson>(Encoding.UTF8.GetString(buffer, 0, n));
                if (st == null) return false;
                value = st.value == 1 ? 1 : 0;
                available = st.available;
                reason = st.reason ?? "";
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>
        /// Queues the switch on the game thread at the next frame boundary: writes the exact save byte and calls the game's
        /// own soundtrack refresh once. Returns a ticket (&gt; 0), or 0 with <see cref="LastError"/> set when refused at once.
        /// </summary>
        public long SoundtrackApply(bool original)
        {
            if (_game == IntPtr.Zero) return 0;
            try { return ffxu_soundtrack_apply(_game, original ? 1 : 0); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's answer once the game thread ran it.</summary>
        public GrantState SoundtrackResult(long ticket, out bool ok, out int saveByte, out string error)
        {
            ok = false; saveByte = -1; error = "";
            GrantState state = ReadCheatResult(ticket, ffxu_soundtrack_result, out string json);
            if (state != GrantState.Done) return state;
            var r = JsonUtility.FromJson<SoundtrackApplyJson>(json);
            if (r == null) { error = "invalid soundtrack answer"; return GrantState.Unknown; }
            ok = r.ok; saveByte = r.save_byte; error = r.error ?? "";
            return state;
        }

        /// <summary>The music bank the game's last FMOD soundtrack switch asked for (0 arranged, 1 original, -1 none yet).</summary>
        public int SoundtrackBank()
        {
            if (_game == IntPtr.Zero) return -1;
            try { return ffxu_soundtrack_bank(_game); }
            catch (EntryPointNotFoundException) { return -1; }
        }
    }
}
