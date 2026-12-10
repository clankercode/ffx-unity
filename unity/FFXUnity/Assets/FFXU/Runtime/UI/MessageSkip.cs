// FFXU (lane B98, msg-skip): setting, command-line override, and labels for the unvoiced message lock.
using System;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B98 (msg-skip): Settings › Game "Message skip: Fast (1/10) / Classic" (<see cref="UserSettings.ClassicMessageSkip"/>,
    /// default Fast). The rule itself lives once, in the native library (<c>native/ffx-unity-core/src/msg_skip.rs</c>:
    /// <c>compute_fast_lock_ticks</c>, <c>is_eligible</c>, <c>Slot::decide_press</c>, with its unit tests there and the
    /// live check <c>--selftest-msg-skip</c>): an unvoiced field line's lock becomes ceil(N / 10) game ticks with a
    /// 150 ms real-time floor, voiced lines, captions, choices, number entry, tutorials, battle messages and Classic
    /// keep the game's own lock. This class only carries the setting to it (<see cref="Active"/>); lane B213 removed
    /// the C# copy of the rule, which nothing live used and whose tests therefore checked a copy.
    /// </summary>
    public static class MessageSkip
    {
        public const string FastLabel = "Fast (1/10)";
        public const string ClassicLabel = "Classic";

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
    }
}
