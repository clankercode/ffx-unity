#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>
    /// One playable character's S.Lv AP progress (<c>ply_save</c> <c>+0x18</c>, <c>+0x3b</c>, <c>+0x3c</c>, and
    /// <c>MsGetNextAP</c>, lane B277). Matches <c>ffxu_party_ap_entry</c> in
    /// <c>native/include/ffx_unity_status_overdrive.h</c>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Size = FfxGame.PartyApEntrySize)]
    public struct PartyApEntry
    {
        public uint ApTowardNext;
        public uint NextSlvTotalAp;
        public byte SlvAvailable;
        public byte SlvSpent;
        private byte _pad0;
        private byte _pad1;
    }

    // Lane B162 (status-page): Triangle › Status & Overdrive page states
    // (native/include/ffx_unity_status_overdrive.h, ffxu_status_state, ffxu_overdrive_menu_state).
    // Lane B277 (party-bars): party S.Lv AP progress (ffxu_party_ap_progress).
    public sealed partial class FfxGame
    {
        public const int PartyApCount = 8;
        public const int PartyApEntrySize = 12;
        private static readonly bool _partyApSizeOk = Marshal.SizeOf<PartyApEntry>() == PartyApEntrySize;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_status_state(IntPtr g, out NativeMethods.Buffer state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_menu_state(IntPtr g, out NativeMethods.Buffer state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_party_ap_progress(IntPtr g, [Out] PartyApEntry[] entries, uint cap);

        private bool _noStatusState;
        private bool _noOverdriveMenuState;
        private bool _noPartyApProgress;

        /// <summary>
        /// Copies the newest update's Status page state record ("FXST", version 1) into <paramref name="buffer"/>,
        /// grown when needed. Returns its length, or 0 without a game, while Status is closed, or on an older native library.
        /// </summary>
        public int StatusState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noStatusState) return 0;
            try
            {
                return ffxu_status_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noStatusState = true;
                return 0;
            }
        }

        /// <summary>
        /// Copies the newest update's Overdrive page state record ("FXOL", version 1) into <paramref name="buffer"/>,
        /// grown when needed. Returns its length, or 0 without a game, while Overdrive is closed, or on an older native library.
        /// </summary>
        public int OverdriveMenuState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noOverdriveMenuState) return 0;
            try
            {
                return ffxu_overdrive_menu_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noOverdriveMenuState = true;
                return 0;
            }
        }

        /// <summary>
        /// Reads AP toward the next Sphere Level and required AP (<c>MsGetNextAP</c>) for all 8 playable characters
        /// into caller-provided <paramref name="entries"/> (length at least <see cref="PartyApCount"/>). Returns 8
        /// when the game is running and <c>PLY_ROM</c> is mapped, or 0 otherwise. Allocation-free.
        /// </summary>
        public int PartyApProgress(PartyApEntry[] entries)
        {
            if (!_partyApSizeOk || _game == IntPtr.Zero || _noPartyApProgress || entries == null || entries.Length < PartyApCount)
                return 0;
            try
            {
                return (int)ffxu_party_ap_progress(_game, entries, (uint)entries.Length);
            }
            catch (EntryPointNotFoundException)
            {
                _noPartyApProgress = true;
                return 0;
            }
        }
    }
}
