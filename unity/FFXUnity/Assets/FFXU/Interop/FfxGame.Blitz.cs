#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B154 (blitz-ui): a blitzball match's state (native/include/ffx_unity_blitz.h, ffxu_blitz_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_blitz_state(IntPtr g, byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_blitz_scorers(IntPtr g, byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_blitz_competition_scorers(IntPtr g, uint comp, byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_blitz_tech_menu(IntPtr g, byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_blitz_name(IntPtr g, uint dict, uint entry, byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_blitz_auto_techcopy(IntPtr g, int enabled);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_blitz_techcopy_watch(IntPtr g, int watch);

        private bool _noBlitzState, _noBlitzScorers, _noBlitzCompScorers, _noBlitzTechMenu, _noBlitzName, _noBlitzAutoTechCopy;

        /// <summary>
        /// Lane B283: turns auto Tech Copy on or off in the native core (it presses the game's Confirm in a Tech Copy
        /// window's second half; it writes no game memory). Safe before <see cref="Start"/> and at any time.
        /// </summary>
        public void SetBlitzAutoTechCopy(bool enabled)
        {
            if (_noBlitzAutoTechCopy) return;
            try { ffxu_set_blitz_auto_techcopy(_game, enabled ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noBlitzAutoTechCopy = true; }
        }

        /// <summary>Lane B283, developer runs: count Tech Copy windows and results with auto Tech Copy off too.</summary>
        public void SetBlitzTechCopyWatch(bool watch)
        {
            if (_noBlitzAutoTechCopy) return;
            try { ffxu_set_blitz_techcopy_watch(_game, watch ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noBlitzAutoTechCopy = true; }
        }

        /// <summary>The macro dictionaries <see cref="BlitzName"/> reads: the blitzball players (26) and techniques/teams (27).</summary>
        public const int BlitzPlayers = 26, BlitzTechs = 27;
        /// <summary>Lane B384: team names in dictionary 27 start at entry 70 (0..5: Goers, Beasts, Psyches, Fangs, Glories, Aurochs) and "Free" is 76.</summary>
        public const int BlitzTeamBase = 70, BlitzTeamFree = 76;

        /// <summary>
        /// Lane B180: entry <paramref name="entry"/> of the game's macro dictionary <paramref name="dict"/>
        /// (<see cref="BlitzPlayers"/>, <see cref="BlitzTechs"/>) as the game's encoded bytes, read at an update boundary
        /// of a match or the team menus; null when not read, out of range or with an older native library.
        /// </summary>
        public byte[]? BlitzName(int dict, int entry)
        {
            if (_game == IntPtr.Zero || _noBlitzName || dict < 0 || entry < 0) return null;
            try
            {
                var buffer = new byte[80];
                int n = ffxu_blitz_name(_game, (uint)dict, (uint)entry, buffer, (uint)buffer.Length);
                if (n <= 0 || n >= buffer.Length) return null;
                var bytes = new byte[n];
                Array.Copy(buffer, bytes, n);
                return bytes;
            }
            catch (EntryPointNotFoundException)
            {
                _noBlitzName = true;
                return null;
            }
        }

        /// <summary>
        /// The match record's size as this side takes it ("FXBZ" v3: v2's 800 bytes and lane B362's 48-byte status and
        /// sleep block; <c>BlitzState.WireBytes</c> in FFXU.Runtime says the same).
        /// </summary>
        public const int BlitzRecordBytes = 848;

        /// <summary>
        /// Copies the newest update's record ("FXBZ" v3) into <paramref name="buffer"/> (at least
        /// <see cref="BlitzRecordBytes"/> bytes). Returns that size while a match or the team menus run; 0 otherwise,
        /// without a game, or with an older native library.
        /// </summary>
        public int BlitzState(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBlitzState || buffer == null || buffer.Length < BlitzRecordBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_blitz_state(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noBlitzState = true;
                return 0;
            }
        }
        /// <summary>
        /// Lane B384: the blitzball top-scorers record's size ("FXBS" v1, 96 bytes).
        /// </summary>
        public const int BlitzScorersRecordBytes = 96;
        /// <summary>Competition selectors for <see cref="BlitzCompetitionScorers"/> and <see cref="SetBlitzGoals"/>.</summary>
        public const byte BlitzCompAuto = 0, BlitzCompLeague = 1, BlitzCompTournament = 2;

        /// <summary>
        /// Lane B384: copies the newest update's competition top-scorers record ("FXBS" v1) into
        /// <paramref name="buffer"/> (at least <see cref="BlitzScorersRecordBytes"/> bytes). Returns 96 while a
        /// Spira League or Yevon Cup tournament match or team setup runs; 0 otherwise, without a game, or with an
        /// older native library.
        /// </summary>
        public int BlitzScorers(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBlitzScorers || buffer == null || buffer.Length < BlitzScorersRecordBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_blitz_scorers(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noBlitzScorers = true;
                return 0;
            }
        }

        /// <summary>
        /// API 25: reads the save's Spira League or Yevon Cup top scorers on demand ("FXBS" v1, 96 bytes),
        /// including on the stadium menu and on the field whenever a post-Luca save is loaded.
        /// <paramref name="competition"/> is <see cref="BlitzCompAuto"/> (0), <see cref="BlitzCompLeague"/> (1), or
        /// <see cref="BlitzCompTournament"/> (2). Returns 96 on success, or 0 otherwise.
        /// </summary>
        public int BlitzCompetitionScorers(byte competition, byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBlitzCompScorers || competition > BlitzCompTournament
                || buffer == null || buffer.Length < BlitzScorersRecordBytes)
                return 0;
            try
            {
                return Math.Max(0, ffxu_blitz_competition_scorers(_game, competition, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noBlitzCompScorers = true;
                return 0;
            }
        }

        /// <summary>Lane B389: the Set Techs menu record's size ("FXBT" v1, 172 bytes).</summary>
        public const int BlitzTechMenuRecordBytes = 172;

        /// <summary>
        /// Lane B389: copies the newest update's Set Techs menu record ("FXBT" v1) into <paramref name="buffer"/>
        /// (at least <see cref="BlitzTechMenuRecordBytes"/> bytes). Returns 172 while <c>bltz0200</c>'s Set Techs
        /// screens run; 0 otherwise, without a game, or with an older native library.
        /// </summary>
        public int BlitzTechMenu(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBlitzTechMenu || buffer == null || buffer.Length < BlitzTechMenuRecordBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_blitz_tech_menu(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noBlitzTechMenu = true;
                return 0;
            }
        }
    }
}
