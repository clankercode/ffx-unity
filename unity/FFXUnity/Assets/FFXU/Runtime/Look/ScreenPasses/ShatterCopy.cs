#nullable enable

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// When the transition pass copies FFXU's picture for its glass. The game grabs its frame on the update it first
    /// draws the pieces, when FFXU already draws the battle, so FFXU copies the field earlier:
    /// <list type="bullet">
    /// <item><see cref="Mode.Gated"/> (the default): on the update the game sets the glass up
    /// (<see cref="BattleShatter.Setups"/>, one update before the first piece, the field still shown), and on every
    /// field frame while FFXU skips game updates (the set-up update may never be drawn then: a hitch, or a game speed
    /// above the frame rate). On a plain field at full speed it copies nothing.</item>
    /// <item><see cref="Mode.Always"/>: every field frame (the first fix; kept for the cost run).</item>
    /// <item><see cref="Mode.Off"/>: never (the cost run's baseline; the glass is then black).</item>
    /// </list>
    /// <c>--shatter-copy=gated|always|off</c>.
    /// </summary>
    public sealed class ShatterCopy
    {
        public enum Mode { Gated, Always, Off }

        /// <summary>Frames the every-frame fallback lasts after FFXU skipped a game update.</summary>
        public const int SkipHold = 30;

        public Mode Current = Mode.Gated;
        private uint _lastUpdate;
        private int _skipFrames;

        public static Mode Parse(string? arg) => arg switch
        {
            "always" => Mode.Always,
            "off" => Mode.Off,
            _ => Mode.Gated,
        };

        /// <summary>FFXU skipped game updates lately (the every-frame fallback is on).</summary>
        public bool Skipping => _skipFrames > 0;

        /// <summary>
        /// Called once a frame with the update FFXU draws, whether the field is shown, and whether the game set the glass
        /// up in that update: true when this frame's picture is to be copied.
        /// </summary>
        public bool Frame(uint update, bool fieldShown, bool setUp)
        {
            if (_skipFrames > 0) _skipFrames--;
            if (_lastUpdate != 0 && update != _lastUpdate && unchecked(update - _lastUpdate) is > 1 and < 1u << 31) _skipFrames = SkipHold;
            _lastUpdate = update;
            if (!fieldShown) return false;
            return Current switch
            {
                Mode.Always => true,
                Mode.Off => false,
                _ => setUp || _skipFrames > 0,
            };
        }
    }
}
