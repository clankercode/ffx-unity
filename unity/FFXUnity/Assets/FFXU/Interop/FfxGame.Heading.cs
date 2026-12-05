#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B39 (first-person-turn): the player turned, standing, to a heading FFXU asks for
    // (native/include/ffx_unity_heading.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_set_player_heading(IntPtr g, int on, float radians);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_player_heading_state(IntPtr g, uint[] output, uint cap);

        private bool _noHeading;
        private readonly uint[] _headingState = new uint[4];

        /// <summary>The plug-in has the heading calls (an older one has not).</summary>
        public bool HasPlayerHeading => _game != IntPtr.Zero && !_noHeading;

        /// <summary>
        /// Asks for the player's direction <paramref name="radians"/> (the game's own angle, as <c>Ch_SetDir</c> takes
        /// it), or for none when <paramref name="on"/> is false. The game thread writes it at its frame boundaries
        /// while the player stands with the control; the game then turns the player's facing to it at its own rate.
        /// An ask holds 0.5 s unless made again.
        /// </summary>
        public bool SetPlayerHeading(bool on, float radians)
        {
            if (_game == IntPtr.Zero || _noHeading) return false;
            try
            {
                return ffxu_set_player_heading(_game, on ? 1 : 0, radians) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noHeading = true;
                return false;
            }
        }

        /// <summary>The heading seam's state: the writes so far, the last boundary's reason for none (0 wrote,
        /// 1 not asked, 2 no player, 3 no control, 4 moving, 5 steering, 6 fixed direction, 7 already there), and the
        /// player's facing and direction then (radians). False with a plug-in that has no such call.</summary>
        public bool PlayerHeadingState(out uint writes, out uint skip, out float facing, out float direction)
        {
            writes = skip = 0; facing = direction = 0;
            if (_game == IntPtr.Zero || _noHeading) return false;
            try
            {
                if (ffxu_player_heading_state(_game, _headingState, (uint)_headingState.Length) < 4) return false;
            }
            catch (EntryPointNotFoundException)
            {
                _noHeading = true;
                return false;
            }
            writes = _headingState[0]; skip = _headingState[1];
            facing = BitConverter.Int32BitsToSingle((int)_headingState[2]);
            direction = BitConverter.Int32BitsToSingle((int)_headingState[3]);
            return true;
        }
    }
}
