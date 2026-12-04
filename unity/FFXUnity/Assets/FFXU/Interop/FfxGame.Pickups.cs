#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>One field pickup the game gave (native/include/ffx_unity_pickups.h).</summary>
    public struct PickupClaim
    {
        public uint Update;
        /// <summary>0 gil, 2 item, 5 equipment, 10 key item.</summary>
        public byte Kind;
        public byte Window;
        /// <summary>The toasts replace the game's window (it is closed and not drawn).</summary>
        public bool Toast;
        /// <summary>Equipment that didn't fit: the game's discard menu follows.</summary>
        public bool Full;
        public uint Id, Count;
        public ushort Treasure;
        /// <summary>The name in the game's encoding (decode with <see cref="FfxGame.DecodeText"/>).</summary>
        public byte[] Name;
    }

    // Lane B16 (pickup-toasts): chests' "Obtained X!" windows (native/include/ffx_unity_pickups.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_pickup_toasts(IntPtr g, int on);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_pickups(IntPtr g, out NativeMethods.Buffer result);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_pickup_hidden(IntPtr g, uint update);
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_pickup_test_talk(IntPtr g, int worker);

        /// <summary>Toasts on: the game's pickup windows are closed at once and not drawn. Off: the game's own.</summary>
        public void SetPickupToasts(bool on) => ffxu_set_pickup_toasts(_game, on ? 1 : 0);
        /// <summary>The message windows the toasts replace in the snapshot of <paramref name="update"/>, as bits.</summary>
        public uint PickupHidden(uint update) => ffxu_pickup_hidden(_game, update);
        /// <summary>Self-checks: a talk request to worker <paramref name="worker"/> (a confirm press next to it).</summary>
        public bool PickupTestTalk(int worker) => ffxu_pickup_test_talk(_game, worker) == 1;

        /// <summary>
        /// Adds the claims since the last call to <paramref name="into"/> and, with toasts on, has the pending window
        /// closed at the next frame boundary. False when the close could not be queued.
        /// </summary>
        public bool Pickups(List<PickupClaim> into)
        {
            int r = ffxu_pickups(_game, out var buffer);
            if (buffer.Ptr == IntPtr.Zero || buffer.Length == 0) return r >= 0;
            var bytes = new byte[buffer.Length];
            Marshal.Copy(buffer.Ptr, bytes, 0, bytes.Length);
            ParsePickups(bytes, into);
            return r >= 0;
        }

        /// <summary>The claims in <paramref name="bytes"/> (the header's layout); a cut-off one is dropped.</summary>
        public static void ParsePickups(byte[] bytes, List<PickupClaim> into)
        {
            int at = 0;
            while (at + 20 <= bytes.Length)
            {
                int n = bytes[at + 7];
                if (at + 20 + n > bytes.Length) break;
                var name = new byte[n];
                Array.Copy(bytes, at + 20, name, 0, n);
                into.Add(new PickupClaim
                {
                    Update = BitConverter.ToUInt32(bytes, at),
                    Kind = bytes[at + 4],
                    Window = bytes[at + 5],
                    Toast = (bytes[at + 6] & 1) != 0,
                    Full = (bytes[at + 6] & 2) != 0,
                    Id = BitConverter.ToUInt32(bytes, at + 8),
                    Count = BitConverter.ToUInt32(bytes, at + 12),
                    Treasure = BitConverter.ToUInt16(bytes, at + 16),
                    Name = name,
                });
                at += (20 + n + 3) & ~3;
            }
        }
    }
}
