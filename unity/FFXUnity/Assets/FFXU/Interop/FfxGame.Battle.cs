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
        private static extern int ffxu_battle_reserve_gear(IntPtr g, [Out] ushort[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_aeons(IntPtr g, out NativeMethods.Buffer view);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_end_gear(IntPtr g, [Out] byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_end_held_gear(IntPtr g, [Out] byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_battle_scene(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_gil_input(IntPtr g, [Out] int[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_stolen(IntPtr g, [Out] byte[] buffer, uint cap);

        private bool _noBattleView, _noSpoilModels, _noBattleAeons, _noEndGear, _noEndHeldGear, _noReserveGear, _noBattleScene, _noGilInput, _noStolen;

        /// <summary>Lane B430: the bytes of one steal record (<see cref="BattleStolen"/>): u8 thief, u8 count, u16 item, u32 gil.</summary>
        public const int StolenRecord = 8;

        /// <summary>Lane B430: the most steal records one battle keeps (the native side keeps the same number).</summary>
        public const int StolenMost = 32;

        /// <summary>Lane B374: the ints <see cref="BattleGilInput"/> fills.</summary>
        public const int GilInputLength = 8;

        /// <summary>Lane B284: the u16s <see cref="BattleReserveGear"/> fills (weapon, armour for characters 0..7).</summary>
        public const int ReserveGearLength = 16;

        /// <summary>One <see cref="BattleEndGear"/> record's bytes.</summary>
        public const int EndGearRecord = 24;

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
        /// Lane B284: the reserve members' equipped gear model ids (<c>0x4000 | n</c>, 0 none) into
        /// <paramref name="buffer"/> (at least <see cref="ReserveGearLength"/> long): <c>[2c]</c> the weapon and
        /// <c>[2c + 1]</c> the armour of character <c>c</c>, 0 for one not in reserve. Returns how many reserve members,
        /// -1 with a native library from before this call existed (the buffer is then left alone).
        /// </summary>
        public int BattleReserveGear(ushort[] buffer)
        {
            if (_game == IntPtr.Zero || buffer.Length < ReserveGearLength) return 0;
            if (_noReserveGear) return -1;
            try
            {
                return Math.Max(0, ffxu_battle_reserve_gear(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noReserveGear = true;
                return -1;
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
        /// u8 power, u8 crit, u8 slots, four u16 auto-abilities, u16 spare, u32 sell price (lane B360: the weapon
        /// shop's sell price from <c>arms_rate.bin</c> loaded read-only at boot, 0xffffffff only if unavailable);
        /// little-endian). Returns how many, 0 while the screen is closed or with a native library from before this call existed.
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

        /// <summary>
        /// Lane B386: the held equipment listed by the results screen's gear exchange, in the same
        /// <see cref="EndGearRecord"/>-byte record layout as <see cref="BattleEndGear"/> (up to 200 records).
        /// Returns how many records were written, 0 while closed or not full, or with an older native library.
        /// </summary>
        public int BattleEndHeldGear(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noEndHeldGear || buffer == null || buffer.Length < EndGearRecord) return 0;
            try
            {
                return Math.Max(0, ffxu_battle_end_held_gear(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noEndHeldGear = true;
                return 0;
            }
        }

        /// <summary>Lane B320: <c>MsGetBattleScene</c> (<c>field &lt;&lt; 16 | formation</c>), 0 outside battle or with an older library.</summary>
        public uint BattleScene()
        {
            if (_game == IntPtr.Zero || _noBattleScene) return 0;
            try
            {
                return ffxu_battle_scene(_game);
            }
            catch (EntryPointNotFoundException)
            {
                _noBattleScene = true;
                return 0;
            }
        }

        /// <summary>
        /// Lane B374: the open battle gil window (Bribe, Spare Change, Yojimbo's Pay) into <paramref name="buffer"/>
        /// (at least <see cref="GilInputLength"/> ints: window kind, command, places, cursor place, gil held, most,
        /// amount, gil left). False with no gil window open, without a game, or with an older library.
        /// </summary>
        public bool BattleGilInput(int[] buffer)
        {
            if (_game == IntPtr.Zero || _noGilInput || buffer == null || buffer.Length < GilInputLength) return false;
            try
            {
                return ffxu_battle_gil_input(_game, buffer, (uint)buffer.Length) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noGilInput = true;
                return false;
            }
        }

        /// <summary>
        /// Lane B430: the battle's steals so far (Steal's and Mug's items, Mug's gil; the game pays them into the bag
        /// at once, so they are read from the game's own hit records at each update boundary), as
        /// <see cref="StolenRecord"/>-byte records into <paramref name="buffer"/>: u8 thief (battler index), u8 count,
        /// u16 item id, u32 gil; little-endian. Returns how many (at most <see cref="StolenMost"/>; they stay until the
        /// battle ends), 0 with a native library from before this call existed.
        /// </summary>
        public int BattleStolen(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noStolen || buffer == null || buffer.Length < StolenRecord) return 0;
            try
            {
                return Math.Max(0, ffxu_battle_stolen(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noStolen = true;
                return 0;
            }
        }
    }
}
