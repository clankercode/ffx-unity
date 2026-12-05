#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>
    /// One active talkable Atel worker read from the running script context
    /// (<c>native/include/ffx_unity_talk.h</c>, lane B70).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TalkTargetInfo
    {
        public ushort WorkerId;
        /// <summary>1 = Actor, 2 = LineTrigger, 3 = BoxTrigger.</summary>
        public byte WorkerType;
        private byte _pad;
        /// <summary>Matching <c>Actor.Slot</c> in <c>g_ChrArray</c>, or -1.</summary>
        public int ActorSlot;
        public float PosX, PosY, PosZ;
        public float AuxX, AuxY, AuxZ;
        /// <summary>Combined talk reach (<c>ctrl+0x1f0 + move+0x40</c>).</summary>
        public float Reach;
        /// <summary>Height band (<c>move+0x2c</c> for Actor; <c>move+0x1c</c> for Line/Box).</summary>
        public float HeightBand;
        /// <summary>Facing tolerance in radians (<c>move+0x3c</c>, <c>Math_FacingWithin</c>).</summary>
        public float AngleTol;
    }

    // Lane B70 (click-to-move): read-only Atel talk target query.
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_talk_targets(IntPtr g, [Out] TalkTargetInfo[] output, uint cap);

        private bool _noTalkTargets;

        /// <summary>The plug-in exposes <c>ffxu_talk_targets</c>.</summary>
        public bool HasTalkTargets => _game != IntPtr.Zero && !_noTalkTargets;

        /// <summary>
        /// Copies active talkable Atel workers into <paramref name="buffer"/> (no allocation).
        /// Returns the number written (clamped to <paramref name="buffer"/>.Length), or 0 when
        /// unavailable or when the player lacks field control.
        /// </summary>
        public int ReadTalkTargets(TalkTargetInfo[] buffer)
        {
            if (_game == IntPtr.Zero || _noTalkTargets || buffer == null || buffer.Length == 0) return 0;
            try
            {
                int found = ffxu_talk_targets(_game, buffer, (uint)buffer.Length);
                if (found <= 0) return 0;
                return found < buffer.Length ? found : buffer.Length;
            }
            catch (EntryPointNotFoundException)
            {
                _noTalkTargets = true;
                return 0;
            }
        }
    }
}
