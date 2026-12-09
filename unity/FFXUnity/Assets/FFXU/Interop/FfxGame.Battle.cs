#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // The battle UI's ABI: native/include/ffx_unity_battle.h.
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_view(IntPtr g, out NativeMethods.Buffer view);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_spoil_models(IntPtr g, [Out] ushort[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_aeons(IntPtr g, out NativeMethods.Buffer view);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_end_gear(IntPtr g, [Out] byte[] buffer, uint cap);

        private bool _noBattleView, _noSpoilModels, _noBattleAeons, _noEndGear;

        /// <summary>One <see cref="BattleEndGear"/> record's bytes.</summary>
        public const int EndGearRecord = 20;

        /// <summary>
        /// Copies the battle view of the newest update ("FXBV": the turn order, the battlers' names, who acts) into
        /// <paramref name="buffer"/>, grown when needed. Returns its length, 0 without one (also with a native
        /// library from before this call existed).
        /// </summary>
        public int BattleView(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBattleView) return 0;
            try
            {
                return ffxu_battle_view(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noBattleView = true;
                return 0;
            }
        }

        /// <summary>
        /// Lane B107: the newest update's pending gear spoil model ids (<c>0x4000 | n</c>) into
        /// <paramref name="buffer"/> (at least 8 long). Returns how many, 0 outside a battle or with a native library
        /// from before this call existed.
        /// </summary>
        public int BattleSpoilModels(ushort[] buffer)
        {
            if (_game == IntPtr.Zero || _noSpoilModels || buffer.Length < 8) return 0;
            try
            {
                return Math.Max(0, ffxu_battle_spoil_models(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noSpoilModels = true;
                return 0;
            }
        }

        /// <summary>
        /// Lane B189: the aeons of the open Summon list with what the preview card shows ("FXAE",
        /// native/include/ffx_unity_battle.h) into <paramref name="buffer"/>, grown when needed. Returns its length,
        /// 0 without one (also with a native library from before this call existed).
        /// </summary>
        public int BattleAeons(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBattleAeons) return 0;
            try
            {
                return ffxu_battle_aeons(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noBattleAeons = true;
                return 0;
            }
        }

        /// <summary>
        /// Lane B182: the gear the results screen lists as won, with what each piece is, as
        /// <see cref="EndGearRecord"/>-byte records (u16 id, u16 name, u8 character, u8 kind (1 armour), u8 formula,
        /// u8 power, u8 crit, u8 slots, four u16 auto-abilities, u16 spare; little-endian). Returns how many, 0 while
        /// the screen is closed or with a native library from before this call existed.
        /// </summary>
        public int BattleEndGear(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noEndGear || buffer == null || buffer.Length < EndGearRecord) return 0;
            try
            {
                return Math.Max(0, ffxu_battle_end_gear(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noEndGear = true;
                return 0;
            }
        }
    }
}
