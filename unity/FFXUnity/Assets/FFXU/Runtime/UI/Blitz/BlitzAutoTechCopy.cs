// FFXU (lane B283, blitz-techcopy): setting, command-line override, label and result line for auto Tech Copy.
#nullable enable
using System;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// Settings › Game › Blitzball › "Auto Tech Copy: Off / On" (<see cref="UserSettings.BlitzAutoTechCopy"/>, default
    /// Off). On, the native core presses the game's Confirm for the player in the second half of a blitzball Tech Copy
    /// window (the only half a press can work in), the way a player's press arrives; the game's script still picks the
    /// learner and rolls the copy. Command line: <c>--blitz-auto-techcopy=on|off</c> (or <c>--blitz-auto-techcopy</c>).
    /// </summary>
    public static class BlitzAutoTechCopy
    {
        public const string ArgName = "blitz-auto-techcopy";
        public const string OnLabel = "On";
        public const string OffLabel = "Off";
        public const string RowName = "Auto Tech Copy";
        public const string Note = "Presses Tech Copy for you when the chance comes; the copy can still fail.";
        /// <summary>The match record's flag for "FFXU holds Confirm" (<see cref="BlitzState.TechCopyFlags"/>).</summary>
        internal const byte HoldingConfirm = 0x02;
        /// <summary>
        /// Lane B332: whether auto Tech Copy is sending input now (the native core holds the game's Confirm in a Tech Copy
        /// window). While it is, <c>Ui</c> holds the host's auto-input, so the key is read in an unfocused window too.
        /// </summary>
        internal static bool SendsInput(BlitzState s) => s.Active && (s.TechCopyFlags & HoldingConfirm) != 0;

        /// <summary>Command-line override, read once per run, or null.</summary>
        internal static readonly bool? Forced = ResolveOverride(GameSettings.Arg(ArgName), GameSettings.Flag(ArgName));

        /// <summary>Parses <c>on|off</c> (<c>true</c>/<c>false</c>/<c>1</c>/<c>0</c>), null if unset or unknown.</summary>
        public static bool? Parse(string? arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null,
        };

        /// <summary>The override from <c>--blitz-auto-techcopy=...</c> or the bare flag (On); null when unset.</summary>
        public static bool? ResolveOverride(string? arg, bool flag = false) => Parse(arg) ?? (flag ? true : (bool?)null);

        /// <summary>The effective state for a saved value and an optional override.</summary>
        public static bool IsEnabled(bool saved, string? arg, bool flag = false) => ResolveOverride(arg, flag) ?? saved;

        /// <summary>Whether auto Tech Copy is on right now (pushed to the native core by <see cref="Ui"/>).</summary>
        internal static bool Active => Forced ?? UserSettings.Current.BlitzAutoTechCopy;

        public static string Label(bool enabled) => enabled ? OnLabel : OffLabel;

        /// <summary>
        /// The line shown after a press FFXU made, or null when nothing new: a copy names the technique, a miss says
        /// so. <paramref name="tech"/> is the technique's name (null or empty when it isn't read yet).
        /// </summary>
        public static string? ResultLine(int copiedBefore, int missedBefore, int copied, int missed, string? tech)
        {
            if (copied > copiedBefore) return string.IsNullOrEmpty(tech) ? "Tech Copy: copied" : "Tech Copy: " + tech;
            if (missed > missedBefore) return "Tech Copy missed";
            return null;
        }

        /// <summary>
        /// Follows the match record's counts and gives one line per new result while auto Tech Copy is on (the
        /// record's state bit 0x04): nothing with it off, so Off shows what the game always showed. The first record
        /// of a run only primes the counts. Allocates only the line it returns.
        /// </summary>
        internal sealed class Results
        {
            private int _copied = -1, _missed = -1;

            internal string? Step(BlitzState s, Func<int, string?> techName)
            {
                if (!s.Active) return null;
                int copied = s.TechCopyCopied, missed = s.TechCopyMissed;
                bool fresh = _copied < 0 || copied < _copied || missed < _missed;
                int copiedBefore = _copied, missedBefore = _missed;
                _copied = copied; _missed = missed;
                if (fresh || (s.TechCopyFlags & 0x04) == 0) return null;
                if (copied == copiedBefore && missed == missedBefore) return null;
                string? tech = copied > copiedBefore && s.TechCopyLastTech != 0 ? techName(s.TechCopyLastTech) : null;
                return ResultLine(copiedBefore, missedBefore, copied, missed, tech);
            }

            internal void Reset() { _copied = -1; _missed = -1; }
        }
    }
}
