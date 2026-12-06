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
                    _nativeHeld = _setNative(true);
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
                _nativeHeld = _setNative(true);
            }
            return changed;
        }

        /// <summary>
        /// Applies a pending native sound hold once the game boots and creates its audio bridge.
        /// </summary>
        internal void SyncNative()
        {
            if (_holds.Held && !_nativeHeld) _nativeHeld = _setNative(true);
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
    }
}
