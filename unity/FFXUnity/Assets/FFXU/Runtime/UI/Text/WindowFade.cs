// FFXU (lane B29, message-text): a message window's opacity while the game opens and closes it.
using System;

namespace FFXU.Runtime.UI.Text
{
    /// <summary>
    /// The opacity a message window is drawn at, the same for every window. The game opens a window over a few of its
    /// updates (its TO window's drawn rectangle grows: kind 0 by 0x2aa/4096 a frame, six frames; ffx-rust's
    /// <c>yiWindowGrowOpen</c>), but its updates come 30 a second and FFXU draws more often, so each frame moves the
    /// opacity toward the game's openness at a rate that covers one update's step in one update's time: the fade
    /// follows the game's progress without stepping at the update rate. Without the game's figure (a window the
    /// TO record doesn't describe, or a plug-in without the read) it fades in <see cref="FallbackSeconds"/> by the
    /// window's state. The result is eased, so the start and the end are soft.
    /// </summary>
    public sealed class WindowFade
    {
        /// <summary>How long an open or a close takes without the game's progress.</summary>
        public const float FallbackSeconds = 0.18f;
        /// <summary>
        /// The opacity's speed, in its range a second, is the game's own (one update's change in one update's time),
        /// kept between these: never quicker than a whole fade in 0.15 s, so a window the game pops (kinds 1 and 2
        /// draw their whole frame at once) still fades in, and never slower than one in 0.2 s, so a window the game
        /// opens slowly is caught up with.
        /// </summary>
        private const float MaxRate = 1f / 0.15f, MinRate = 1f / 0.2f;
        private float _shown = -1, _target, _rate = 1f / FallbackSeconds;
        private bool _closing;

        /// <summary>The linear progress drawn (0..1), before easing.</summary>
        public float Progress => Math.Max(0, _shown);

        /// <summary>The opacity to draw: <see cref="Progress"/> eased (smoothstep).</summary>
        public float Opacity => Ease(Progress);

        /// <summary>Whether the window is still on screen: open, or fading out.</summary>
        public bool Visible => _shown > 0 || !_closing;

        public static float Ease(float t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>A new game update: the window's state and, when known, the game's openness (0..1).</summary>
        /// <param name="state">1 opening, 2 open, 3 closing, 4 or 0 closed.</param>
        /// <param name="openness">The game's own share of the window drawn, or a negative value when unknown.</param>
        /// <param name="updateSeconds">The time between the game's updates (about 1/30 s at 1×).</param>
        public void Update(int state, float openness, double updateSeconds)
        {
            bool known = openness >= 0 && !float.IsNaN(openness);
            float target = state switch
            {
                2 => 1,
                1 => known ? Math.Clamp(openness, 0, 1) : 1,
                3 => known ? Math.Clamp(openness, 0, 1) : 0,
                _ => 0,
            };
            _closing = state != 1 && state != 2;
            if (_shown < 0)
            {
                // the first sight of a window: one the game already shows at its full size appears at once (the
                // view built while it stood open: a load, a return from a menu)
                _shown = state == 2 ? 1 : 0;
            }
            float step = Math.Abs(target - _shown);
            float dt = (float)Math.Clamp(updateSeconds, 1.0 / 240, 0.25);
            _rate = known && state != 2 && step > 0 ? Math.Clamp(step / dt, MinRate, MaxRate) : 1f / FallbackSeconds;
            _target = target;
        }

        /// <summary>One drawn frame, <paramref name="seconds"/> after the last: the opacity moves toward the target.</summary>
        public void Advance(float seconds)
        {
            if (_shown < 0) return;
            float d = Math.Max(0, seconds) * _rate;
            _shown = _shown < _target ? Math.Min(_target, _shown + d) : Math.Max(_target, _shown - d);
        }

        /// <summary>Forgets the window: the next sight starts again.</summary>
        public void Reset()
        {
            _shown = -1; _target = 0; _closing = false;
        }
    }
}
