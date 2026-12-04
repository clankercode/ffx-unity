#nullable enable

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// When the transition pass copies FFXU's picture for its glass. The game grabs its frame on the update it first
    /// draws the pieces, when FFXU already draws the battle, so FFXU copies the field earlier:
    /// <list type="bullet">
    /// <item><see cref="Mode.Gated"/> (the default): on every field frame while a battle is asked
    /// (<see cref="BattleShatter.BattleAsked"/>: the request byte stands at an update boundary before the battle loads,
    /// with the field still drawn; measured on test-box: asked at update 59, first piece at 63), and on every field frame
    /// for a while after FFXU skips game updates (a hitch, or a game speed above the frame rate, can skip the asked
    /// updates; a script's request can also come and go inside one update). On a plain field at full speed it copies
    /// nothing. The game sets its glass up in the update it first draws the pieces, when FFXU already draws the battle,
    /// so that is too late.</item>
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
        /// Called once a frame with the update FFXU draws, whether the field is shown, and whether a battle was asked at
        /// that update's boundary: true when this frame's picture is to be copied.
        /// </summary>
        public bool Frame(uint update, bool fieldShown, bool asked)
        {
            if (_skipFrames > 0) _skipFrames--;
            if (_lastUpdate != 0 && update != _lastUpdate && unchecked(update - _lastUpdate) is > 1 and < 1u << 31) _skipFrames = SkipHold;
            _lastUpdate = update;
            if (!fieldShown) return false;
            return Current switch
            {
                Mode.Always => true,
                Mode.Off => false,
                _ => asked || _skipFrames > 0,
            };
        }
    }
}
