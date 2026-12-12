// FFXU (lane B185, hair): Remastered party hair secondary-motion toggle (Off in Classic).
#nullable enable
using System;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Controls Remastered party hair secondary motion (<c>--remastered-hair=on|off</c>).
    /// Always Off in Classic look so Classic stays faithful to the original game.
    /// </summary>
    public static class PartyHairSettings
    {
        private static bool _parsedCli;
        private static bool? _cliOverride;
        private static bool? _testOverride;

        /// <summary>True when Remastered party hair secondary motion should run this frame.</summary>
        public static bool Enabled
        {
            get
            {
                if (LiveLook.Classic) return false;
                if (_testOverride.HasValue) return _testOverride.Value;
                EnsureCli();
                return _cliOverride ?? true;
            }
        }

        /// <summary>Whether <c>--remastered-hair=</c> pins the setting on the command line.</summary>
        public static bool CommandLinePinned
        {
            get
            {
                EnsureCli();
                return _cliOverride.HasValue;
            }
        }

        internal static bool? ParseArg(string? value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            if (string.Equals(value, "on", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                return false;
            return null;
        }

        private static void EnsureCli()
        {
            if (_parsedCli) return;
            _parsedCli = true;
            _cliOverride = ParseArg(GameSettings.Arg("remastered-hair"));
        }

        // A single-profile cost run must switch both the draw driver and mesh/atlas ownership.
        private static PartyHairProfile? _costProfile;
        internal static bool Includes(PartyHairProfile profile) => _costProfile == null || profile == _costProfile;

        internal static void SetTestOverride(bool? value, PartyHairProfile? costProfile = null)
        {
            _testOverride = value;
            _costProfile = value == true ? costProfile : null;
        }

        public static void ResetForTest()
        {
            _parsedCli = false;
            _cliOverride = null;
            SetTestOverride(null);
        }
    }
}
