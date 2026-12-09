// FFXU (lane B81, min-pause): shared sound hold between the Esc menu and "Pause while minimized".
#nullable enable
using System;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Shares the process-wide sound pause between every holder (the Esc menu and "Pause while minimized"):
    /// Unity's <see cref="AudioListener.pause"/> (clip sources: replacement tracks and a replacement movie's
    /// soundtrack) and the native core's <see cref="FfxGame.SetAudioPaused"/> (the game's own mix, which plays
    /// on under the listener pause). Sound pauses when the first owner holds and resumes only when the last lets
    /// go, so one view never unpauses another's hold. Pure when given callbacks, for the EditMode tests.
    /// </summary>
    internal sealed class AudioPauseHolds
    {
        private readonly PauseHolds _holds = new();
        private readonly Action<bool> _setListener;
        private readonly Func<bool, bool> _setNative;
        private bool _nativeHeld;

        internal AudioPauseHolds(Action<bool> setListener, Func<bool, bool> setNative)
        {
            _setListener = setListener;
            _setNative = setNative;
        }

        internal bool Held => _holds.Held;
        internal int Count => _holds.Count;
        internal bool HeldBy(object owner) => _holds.HeldBy(owner);
        internal bool NativeHeld => _nativeHeld;
        /// <summary>Lane B190: how many times the game's mix was paused (each a fade out, a gap in the music): the
        /// battle-start check counts them.</summary>
        internal int NativePauses { get; private set; }

        private void ApplyNativePause()
        {
            if (!_setNative(true)) return;
            _nativeHeld = true;
            NativePauses++;
        }

        /// <summary>
        /// Adds or removes <paramref name="owner"/>. Flips Unity's listener pause and the native mix pause only
        /// on the first hold (0 to 1) and the last release (1 to 0). Returns whether the holder set changed.
        /// </summary>
        internal bool Hold(object owner, bool on)
        {
            bool changed = _holds.Set(owner, on, out bool flip);
            if (flip)
            {
                _setListener(on);
                if (on)
                {
                    ApplyNativePause();
                }
                else
                {
                    _setNative(false);
                    _nativeHeld = false;
                }
            }
            else if (on && !_nativeHeld && _holds.Held)
            {
                // A hold began before the native audio bridge existed; apply it now if the bridge is ready.
                ApplyNativePause();
            }
            return changed;
        }

        /// <summary>
        /// Applies a pending native sound hold once the game boots and creates its audio bridge.
        /// </summary>
        internal void SyncNative()
        {
            if (_holds.Held && !_nativeHeld) ApplyNativePause();
        }
    }

    /// <summary>
    /// Lane B190 (speed-fixes): a short game hold that pauses the sound only once it has lasted
    /// <see cref="DelaySeconds"/>. The room-load hold (B95) and the foliage reveal hold hold the game's update boundary
    /// while FFXU finishes a room; each also paused the whole mix. A battle's load engages the room-load hold again and
    /// again for 10-30 ms each (the owner's build-104 log, ×2: six holds in a row while mihn00_b loaded), so the battle's
    /// intro music faded out and back in six times: the stutter. The update hold alone already keeps any new voice or
    /// cutscene from starting unseen; the sound is paused only when a hold runs long enough for what already plays to
    /// matter. Pure when given a callback, for the EditMode tests.
    /// </summary>
    internal sealed class DeferredAudioHold
    {
        /// <summary>How long a game hold runs before it pauses the sound too (a quarter of a second: longer than the
        /// 10-30 ms holds of a battle's load, shorter than anything a player follows).</summary>
        internal const double DelaySeconds = 0.25;

        private readonly Action<bool> _set;
        private readonly double _delay;
        private double _since = -1;

        /// <summary><paramref name="delay"/>: <see cref="DelaySeconds"/> unless a run asks for another
        /// (<c>--load-hold-audio-delay=S</c>; 0 is the old way, the "before" of the battle-start check).</summary>
        internal DeferredAudioHold(Action<bool> set, double delay = DelaySeconds)
        {
            _set = set;
            _delay = double.IsFinite(delay) && delay >= 0 ? delay : DelaySeconds;
        }

        /// <summary>The delay a run uses: <c>--load-hold-audio-delay=S</c> or <see cref="DelaySeconds"/>.</summary>
        internal static double RunDelay()
        {
            string? arg = GameSettings.Arg("load-hold-audio-delay");
            return arg != null && double.TryParse(arg, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) && d >= 0 ? d : DelaySeconds;
        }

        /// <summary>The sound is paused by this hold.</summary>
        internal bool Held { get; private set; }
        /// <summary>A game hold runs (with or without the sound).</summary>
        internal bool Active => _since >= 0;

        /// <summary>The game hold began at <paramref name="now"/>.</summary>
        internal void Begin(double now)
        {
            if (_since < 0) _since = now;
            Tick(now);
        }

        /// <summary>Each frame while the game hold runs: pauses the sound once it has run <see cref="DelaySeconds"/>.</summary>
        internal void Tick(double now)
        {
            if (_since < 0 || Held || now - _since < _delay) return;
            Held = true;
            _set(true);
        }

        /// <summary>The game hold ended: gives the sound back if this hold had paused it.</summary>
        internal void End()
        {
            _since = -1;
            if (!Held) return;
            Held = false;
            _set(false);
        }
    }

    /// <summary>The process-wide <see cref="AudioPauseHolds"/> instance wired to Unity and <see cref="FfxGame"/>.</summary>
    internal static class AudioPause
    {
        private static AudioPauseHolds _shared = Create();

        private static AudioPauseHolds Create() => new(on => AudioListener.pause = on, FfxGame.SetAudioPaused);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnReload() => _shared = Create();

        internal static bool Held => _shared.Held;
        internal static int Count => _shared.Count;
        internal static bool HeldBy(object owner) => _shared.HeldBy(owner);
        internal static bool Hold(object owner, bool on) => _shared.Hold(owner, on);
        internal static void SyncNative() => _shared.SyncNative();
        internal static int NativePauses => _shared.NativePauses;
    }
}
