// FFXU (lane B98, msg-skip): setting, command-line override, and lock rule for unvoiced dialogue dismiss.
using System;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B98 (msg-skip): Settings › Game "Message skip: Fast (1/10) / Classic" (<see cref="UserSettings.ClassicMessageSkip"/>,
    /// default Fast). In Fast mode, unvoiced field dialogue lines can be dismissed after 1/10 of the game's own lock
    /// (in game ticks, scaling with game speed), with a <see cref="FloorSeconds"/> (0.15 s) real-time floor so an
    /// instant double press cannot skip two consecutive lines. A confirm press inside the lock finishes the text crawl
    /// first without closing the window. Voiced lines, timed auto-close captions, choice windows, number entry,
    /// tutorials, battle messages, and Classic mode keep the game's own lock.
    /// </summary>
    public static class MessageSkip
    {
        public const int LockDivisor = 10;
        public const double FloorSeconds = 0.15;
        public const string FastLabel = "Fast (1/10)";
        public const string ClassicLabel = "Classic";

        /// <summary>Kind of message window evaluated by the message-skip rule.</summary>
        public enum WindowKind
        {
            UnvoicedDialogue,
            VoicedDialogue,
            TimedCaption,
            Choice,
            NumberEntry,
            Tutorial,
            Battle,
        }

        /// <summary>Outcome of a confirm press on an open message window.</summary>
        public enum PressOutcome
        {
            /// <summary>Leave untouched (Classic, voiced, timed caption, choice, number entry, tutorial, or battle).</summary>
            Untouched,
            /// <summary>Press arrived inside the lock: finish the text crawl without closing the window.</summary>
            FinishCrawlAndHold,
            /// <summary>Lock expired (both tick lock and real-time floor): dismiss the window.</summary>
            Dismiss,
        }

        /// <summary>Command-line override (<c>--message-skip=fast|classic</c>), read once per run, or null.</summary>
        internal static readonly bool? ForcedClassic = ParseClassic(GameSettings.Arg("message-skip"));

        /// <summary>Parses <c>--message-skip=fast|classic</c> (<c>true</c> for Classic, <c>false</c> for Fast, null if unset/unknown).</summary>
        public static bool? ParseClassic(string arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "classic" or "off" or "false" or "0" => true,
            "fast" or "on" or "true" or "1" => false,
            _ => null,
        };

        /// <summary>Effective Fast mode given a saved <see cref="UserSettings.ClassicMessageSkip"/> value and optional CLI arg.</summary>
        public static bool IsFast(bool savedClassic, string arg) => !(ParseClassic(arg) ?? savedClassic);

        /// <summary>Whether Fast (1/10) message skip is active right now (read live by <see cref="Ui"/>).</summary>
        internal static bool Active => !(ForcedClassic ?? UserSettings.Current.ClassicMessageSkip);

        /// <summary>Display label for Settings › Game › Message skip.</summary>
        public static string Label(bool fast) => fast ? FastLabel : ClassicLabel;

        /// <summary>Whether <paramref name="kind"/> is eligible for Fast (1/10) message skip.</summary>
        public static bool IsEligible(WindowKind kind, bool fastMode, bool voicePlaying = false) =>
            fastMode && !voicePlaying && kind == WindowKind.UnvoicedDialogue;

        /// <summary>
        /// Effective lock in game ticks for a window whose classic game lock is <paramref name="classicTicks"/>:
        /// <c>ceil(N / 10)</c> for eligible unvoiced lines in Fast mode, or <paramref name="classicTicks"/> untouched otherwise.
        /// </summary>
        public static int EffectiveLockTicks(int classicTicks, WindowKind kind, bool fastMode, bool voicePlaying = false)
        {
            if (classicTicks <= 0) return 0;
            if (!IsEligible(kind, fastMode, voicePlaying)) return classicTicks;
            return (classicTicks + LockDivisor - 1) / LockDivisor;
        }

        /// <summary>
        /// Real-time lock duration in seconds at <paramref name="gameSpeed"/> (assuming 30 Hz NTSC game ticks by default):
        /// for eligible unvoiced lines in Fast mode, <c>max(fastTicks / (tickRateHz * gameSpeed), FloorSeconds)</c>;
        /// otherwise the game's own <c>classicTicks / (tickRateHz * gameSpeed)</c>.
        /// </summary>
        public static double EffectiveLockSeconds(
            int classicTicks,
            WindowKind kind,
            bool fastMode,
            double gameSpeed = 1.0,
            bool voicePlaying = false,
            double tickRateHz = 30.0)
        {
            double speed = Math.Max(0.25, gameSpeed);
            double rate = Math.Max(1.0, tickRateHz) * speed;
            int ticks = EffectiveLockTicks(classicTicks, kind, fastMode, voicePlaying);
            double seconds = ticks / rate;
            if (classicTicks > 0 && IsEligible(kind, fastMode, voicePlaying))
                return Math.Max(seconds, FloorSeconds);
            return seconds;
        }

        /// <summary>
        /// Evaluates a confirm press arriving <paramref name="elapsedTicks"/> game ticks and
        /// <paramref name="elapsedSeconds"/> real seconds after the window opened.
        /// </summary>
        public static PressOutcome DecidePress(
            int classicTicks,
            int elapsedTicks,
            double elapsedSeconds,
            WindowKind kind,
            bool fastMode,
            bool voicePlaying = false)
        {
            if (classicTicks <= 0 || !IsEligible(kind, fastMode, voicePlaying))
                return PressOutcome.Untouched;
            int fastTicks = EffectiveLockTicks(classicTicks, kind, fastMode, voicePlaying);
            return elapsedTicks >= fastTicks && elapsedSeconds >= FloorSeconds
                ? PressOutcome.Dismiss
                : PressOutcome.FinishCrawlAndHold;
        }
    }
}
