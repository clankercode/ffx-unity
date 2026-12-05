#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>
    /// Lane B33 (cloister-skip): latest Cloister of Trials record decoded from
    /// <c>ffxu_cloister_state</c> ("FXCL", 64 bytes). Value type: zero allocation.
    /// </summary>
    public struct CloisterState
    {
        public const int WireBytes = 64;
        public const ushort WireVersion = 1;

        public const byte TrialNone = 0;
        public const byte TrialBesaid = 1;
        public const byte TrialKilika = 2;
        public const byte TrialDjose = 3;
        public const byte TrialMacalania = 4;
        public const byte TrialBevelle = 5;
        public const byte TrialZanarkand = 6;

        public const byte StateIdle = 0;
        public const byte StateOpeningChest = 1;
        public const byte StateStepping = 2;
        public const byte StateFallback = 3;
        public const byte StateDone = 4;
        public const byte StateStopped = 5;

        public const byte StopNone = 0;
        public const byte StopChoice = 1;
        public const byte StopBattle = 2;
        public const byte StopChestTimeout = 3;
        public const byte StopTimeout = 4;
        public const byte StopCancelled = 5;
        public const byte StopUnsafe = 6;
        public const byte StopLeft = 7;

        public const byte FlagPrizeTaken = 1 << 0;
        public const byte FlagUsedFallback = 1 << 1;
        public const byte FlagChestInFlight = 1 << 2;
        public const byte FlagChestTimedOut = 1 << 3;
        public const byte FlagPlayerControl = 1 << 4;
        public const byte FlagAnyMsgOpen = 1 << 5;
        public const byte FlagChoiceOpen = 1 << 6;
        public const byte FlagRoomFlagOpen = 1 << 7;

        public uint Update;
        public byte TrialId;
        public bool Unfinished;
        public bool HasChest;
        public bool ChestOpen;
        public bool SafeNow;
        public byte SkipState;
        public byte StopReason;
        public byte Flags;
        public ushort Room;
        public ushort Map;
        public ushort Story;
        public ushort StartedRoom;
        public byte StepIndex;
        public byte StepCount;
        public byte ChestBits;
        public uint Visit;
        public uint VCount;

        public bool PrizeTaken => (Flags & FlagPrizeTaken) != 0;
        public bool UsedFallback => (Flags & FlagUsedFallback) != 0;
        public bool ChestInFlight => (Flags & FlagChestInFlight) != 0;
        public bool ChestTimedOut => (Flags & FlagChestTimedOut) != 0;
        public bool PlayerControl => (Flags & FlagPlayerControl) != 0;
        public bool AnyMsgOpen => (Flags & FlagAnyMsgOpen) != 0;
        public bool ChoiceOpen => (Flags & FlagChoiceOpen) != 0;
        public bool RoomFlagOpen => (Flags & FlagRoomFlagOpen) != 0;
        public bool Active => SkipState is StateOpeningChest or StateStepping or StateFallback;

        public string TrialName => TrialId switch
        {
            TrialBesaid => "Besaid",
            TrialKilika => "Kilika",
            TrialDjose => "Djose",
            TrialMacalania => "Macalania",
            TrialBevelle => "Bevelle",
            TrialZanarkand => "Zanarkand",
            _ => "",
        };

        public static bool TryDecode(ReadOnlySpan<byte> bytes, out CloisterState state)
        {
            state = default;
            if (bytes.Length < WireBytes) return false;
            if (bytes[0] != (byte)'F' || bytes[1] != (byte)'X' || bytes[2] != (byte)'C' || bytes[3] != (byte)'L')
                return false;
            ushort version = U16(bytes, 4);
            ushort size = U16(bytes, 6);
            if (version != WireVersion || size < WireBytes) return false;
            state.Update = U32(bytes, 8);
            state.TrialId = bytes[12];
            state.Unfinished = bytes[13] != 0;
            state.HasChest = bytes[14] != 0;
            state.ChestOpen = bytes[15] != 0;
            state.SafeNow = bytes[16] != 0;
            state.SkipState = bytes[17];
            state.StopReason = bytes[18];
            state.Flags = bytes[19];
            state.Room = U16(bytes, 20);
            state.Map = U16(bytes, 22);
            state.Story = U16(bytes, 24);
            state.StartedRoom = U16(bytes, 26);
            state.StepIndex = bytes[28];
            state.StepCount = bytes[29];
            state.ChestBits = bytes[30];
            state.Visit = U32(bytes, 32);
            state.VCount = U32(bytes, 36);
            return true;
        }

        private static ushort U16(ReadOnlySpan<byte> b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        private static uint U32(ReadOnlySpan<byte> b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
    }

    // Lane B33: Cloister of Trials skip ABI (native/include/ffx_unity_cloister.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_cloister_state(IntPtr g, byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_cloister_start(IntPtr g, int takePrize);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_cloister_cancel(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_cloister_clear(IntPtr g);

        private bool _noCloister;

        /// <summary>Copies the latest cloister record ("FXCL", 64 bytes) into <paramref name="buffer"/>.</summary>
        public int CloisterStateBytes(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noCloister || buffer.Length < CloisterState.WireBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_cloister_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noCloister = true;
                return 0;
            }
        }

        /// <summary>Queues a Cloister of Trials skip on the game thread at the next update boundary.</summary>
        public bool CloisterStart(bool takePrize)
        {
            if (_game == IntPtr.Zero || _noCloister) return false;
            try
            {
                return ffxu_cloister_start(_game, takePrize ? 1 : 0) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noCloister = true;
                return false;
            }
        }

        /// <summary>Cancels an active Cloister of Trials skip.</summary>
        public bool CloisterCancel()
        {
            if (_game == IntPtr.Zero || _noCloister) return false;
            try
            {
                return ffxu_cloister_cancel(_game) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noCloister = true;
                return false;
            }
        }

        /// <summary>Clears a finished cloister skip outcome back to Idle.</summary>
        public void CloisterClear()
        {
            if (_game == IntPtr.Zero || _noCloister) return;
            try
            {
                ffxu_cloister_clear(_game);
            }
            catch (EntryPointNotFoundException)
            {
                _noCloister = true;
            }
        }
    }
}
