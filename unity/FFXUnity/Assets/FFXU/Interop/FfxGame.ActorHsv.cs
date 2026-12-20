#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B193 (petrify-look) + lane B326 (zombie-pulse): per-character HSV pass state
    // (graphicEnableHSV / graphicSetHSVParam), dynamic shade colour tint (Ch +0x330/+0x33c/+0x348),
    // and Petrify (stone) status (BtlChr +0xdce / +0x606 bit 2 and g_EtChr +0x17 bit 0)
    // (native/include/ffx_unity_actor_hsv.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_actor_hsv(IntPtr g, long update, out NativeMethods.Buffer result);

        private bool _noActorHsv;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_clear_party_eternal_autolife(IntPtr g);

        private bool _noClearEternalAutolife;
#if !FFXU_RELEASE || UNITY_EDITOR
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_dev_set_battle_status(IntPtr g, uint actor, uint status1, uint stone, uint status2);

        private bool _noDevSetBattleStatus;
#endif

        /// <summary>
        /// The active characters' HSV pass state, shade colour tint, and Petrify (stone)
        /// status for <paramref name="update"/> (negative: the newest), copied into
        /// <paramref name="buffer"/> (grown when too small): "AHS2" (32 B/entry) or legacy
        /// "AHSV" (20 B/entry). Returns the byte length; 0 when none is recorded or with an
        /// older native library that lacks this entry point.
        /// </summary>
        public int ActorHsvInto(long update, ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noActorHsv) return 0;
            try
            {
                return CopyInto(ffxu_actor_hsv(_game, update, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noActorHsv = true;
                return 0;
            }
        }

        /// <summary>
        /// Lane B580 (endgame-battle-ui): queues clearing the party's eternal Auto-Life (actor byte
        /// <c>+0x3b</c> and statuses-2 bit <c>0x200</c> on allies <c>0x00..0x13</c> only) on the game
        /// thread at the next frame boundary; refused outside a battle. Returns whether the clear was
        /// queued; <see cref="LastError"/> says why not. The caller decides who may ask (<c>ModCheats</c>).
        /// </summary>
        public bool ClearPartyEternalAutolife()
        {
            if (_game == IntPtr.Zero || _noClearEternalAutolife) return false;
            try { return ffxu_clear_party_eternal_autolife(_game) == 1; }
            catch (EntryPointNotFoundException)
            {
                _noClearEternalAutolife = true;
                return false;
            }
        }

        /// <summary>
        /// Development self-test only (lane B326): queues setting battle actor <paramref name="actor"/>'s
        /// status flags via <c>op_et_astatus_effect_off</c> and <c>MsStatusEffectCheck</c>. Compiled out
        /// of release builds and refused by native outside <c>--selftest-status-tint</c>.
        /// </summary>
        public bool DevSetBattleStatus(uint actor, ushort status1, byte stone, ushort status2)
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            return false;
#else
            if (!_allowDevBattleWin || _game == IntPtr.Zero || _noDevSetBattleStatus) return false;
            try
            {
                return ffxu_dev_set_battle_status(_game, actor, status1, stone, status2) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noDevSetBattleStatus = true;
                return false;
            }
#endif
        }
    }
}
