// FFXU (lane B81, min-pause): shared sound hold between the Esc menu and "Pause while minimized".
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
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
        private readonly Action<string>? _log;
        private readonly Func<double>? _clock;
        private readonly Dictionary<object, double> _since = new();
        private bool _nativeHeld;

        internal AudioPauseHolds(
            Action<bool> setListener,
            Func<bool, bool> setNative,
            Action<string>? log = null,
            Func<double>? clock = null)
        {
            _setListener = setListener;
            _setNative = setNative;
            _log = log;
            _clock = clock;
        }

        internal bool Held => _holds.Held;
        internal int Count => _holds.Count;
        internal bool HeldBy(object owner) => _holds.HeldBy(owner);
        internal bool NativeHeld => _nativeHeld;
        /// <summary>Lane B190: how many times the game's mix was paused (each a fade out, a gap in the music): the
        /// battle-start check counts them.</summary>
        internal int NativePauses { get; private set; }

        private void ApplyNativePause(bool fromSync)
        {
            if (!_setNative(true)) return;
            _nativeHeld = true;
            NativePauses++;
            if (fromSync)
                _log?.Invoke(string.Format(CultureInfo.InvariantCulture,
                    "ffx: audio-pause: native-sync active={0} nativePauses={1}", _holds.Count, NativePauses));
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
                    ApplyNativePause(false);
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
                ApplyNativePause(false);
            }
            if (changed && _log != null)
            {
                double now = _clock?.Invoke() ?? 0.0;
                if (on)
                {
                    _since[owner] = now;
                    _log(string.Format(CultureInfo.InvariantCulture,
                        "ffx: audio-pause: +holder=\"{0}\" active={1} native={2} nativePauses={3}",
                        owner, _holds.Count, _nativeHeld ? 1 : 0, NativePauses));
                }
                else
                {
                    double heldMs = _since.TryGetValue(owner, out double start) ? Math.Max(0.0, (now - start) * 1000.0) : 0.0;
                    _since.Remove(owner);
                    _log(string.Format(CultureInfo.InvariantCulture,
                        "ffx: audio-pause: -holder=\"{0}\" held={1:F0}ms active={2} native={3} nativePauses={4}",
                        owner, heldMs, _holds.Count, _nativeHeld ? 1 : 0, NativePauses));
                }
            }
            return changed;
        }

        /// <summary>
        /// Applies a pending native sound hold once the game boots and creates its audio bridge.
        /// </summary>
        internal void SyncNative()
        {
            if (_holds.Held && !_nativeHeld) ApplyNativePause(true);
        }
    }

    /// <summary>
    /// The process-wide <see cref="AudioPauseHolds"/> instance wired to Unity and <see cref="FfxGame"/>.
    /// Reserved for owner-initiated pauses (the Esc menu and "Pause while minimized"); loading screens and room or
    /// foliage transitions must never pause sound (lane B279).
    /// </summary>
    internal static class AudioPause
    {
        private static AudioPauseHolds _shared = Create();

        private static AudioPauseHolds Create() => new(
            on => AudioListener.pause = on,
            FfxGame.SetAudioPaused,
            LogPause,
            () => Time.realtimeSinceStartupAsDouble);

        private static void LogPause(string message)
        {
            var s = GameHost.Instance?.View.Current;
            string ctx = s != null
                ? string.Format(CultureInfo.InvariantCulture, " level={0} shown={1} battle={2} map={3}",
                    s.World.Level, StateView3D.Instance?.MapLevel ?? "", s.World.Battle ? 1 : 0, s.World.Map)
                : "";
            Debug.Log(message + ctx);
        }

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
