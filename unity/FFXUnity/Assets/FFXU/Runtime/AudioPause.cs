// FFXU (lanes B81, B279, B356): shared per-bus sound hold between the Esc menu and "Pause while minimized".
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Shares the process-wide sound pause between every holder (the Esc menu and "Pause while minimized"), tracking
    /// which buses (<see cref="AudioBusMask"/>) each holder pauses: Unity's <see cref="AudioListener.pause"/> (clip
    /// sources, with per-channel <c>ignoreListenerPause</c> for unpaused replacement music/ambience) and the native
    /// core's <see cref="FfxGame.SetAudioPaused"/> (per-bus hold in the native mix). The effective pause mask is the
    /// union of all active holders' masks, so one view never releases another's buses and releasing a wider hold
    /// (such as "Pause while minimized") while the Esc menu stays open restores music only. Pure when given callbacks,
    /// for the EditMode tests.
    /// </summary>
    internal sealed class AudioPauseHolds
    {
        private readonly Dictionary<object, AudioBusMask> _holds = new();
        private readonly Action<bool> _setListener;
        private readonly Func<AudioBusMask, bool> _setNative;
        private readonly Action<AudioBusMask>? _onMaskChanged;
        private readonly Action<string>? _log;
        private readonly Func<double>? _clock;
        private readonly Dictionary<object, double> _since = new();
        private bool _listenerHeld;
        private AudioBusMask _mask;
        private AudioBusMask _nativeMask;

        internal AudioPauseHolds(
            Action<bool> setListener,
            Func<AudioBusMask, bool> setNative,
            Action<AudioBusMask>? onMaskChanged = null,
            Action<string>? log = null,
            Func<double>? clock = null)
        {
            _setListener = setListener;
            _setNative = setNative;
            _onMaskChanged = onMaskChanged;
            _log = log;
            _clock = clock;
        }

        internal AudioPauseHolds(
            Action<bool> setListener,
            Func<bool, bool> setNative,
            Action<string>? log = null,
            Func<double>? clock = null)
            : this(setListener, mask => setNative(mask != AudioBusMask.None), null, log, clock)
        {
        }

        internal bool Held => _holds.Count > 0;
        internal int Count => _holds.Count;
        internal bool HeldBy(object owner) => owner != null && _holds.ContainsKey(owner);
        internal AudioBusMask Mask => _mask;
        internal AudioBusMask NativeMask => _nativeMask;
        internal bool NativeHeld => _nativeMask != AudioBusMask.None;
        /// <summary>Lane B190: how many times the game's mix was paused (each a fade out): the battle-start check counts them.</summary>
        internal int NativePauses { get; private set; }

        private AudioBusMask ComputeMask()
        {
            AudioBusMask combined = AudioBusMask.None;
            foreach (var entry in _holds.Values) combined |= entry;
            return combined & AudioBusMask.All;
        }

        private void ApplyNativeMask(AudioBusMask next, bool fromSync)
        {
            if (next == AudioBusMask.None)
            {
                _setNative(AudioBusMask.None);
                _nativeMask = AudioBusMask.None;
                return;
            }
            if (!_setNative(next)) return;
            bool wasNone = _nativeMask == AudioBusMask.None;
            _nativeMask = next;
            if (wasNone) NativePauses++;
            if (fromSync)
                _log?.Invoke(string.Format(CultureInfo.InvariantCulture,
                    "ffx: audio-pause: native-sync active={0} mask=0x{1:x2} nativePauses={2}",
                    _holds.Count, (uint)_nativeMask, NativePauses));
        }

        /// <summary>
        /// Sets <paramref name="owner"/>'s held buses to <paramref name="mask"/> (<see cref="AudioBusMask.None"/>
        /// removes the holder). Updates Unity's listener pause, notifies clip listeners, and sends one per-bus native
        /// call whenever the combined mask changes. Returns whether the holder set or its mask changed.
        /// </summary>
        internal bool Hold(object owner, AudioBusMask mask)
        {
            if (owner == null) return false;
            mask &= AudioBusMask.All;
            bool had = _holds.TryGetValue(owner, out AudioBusMask prevOwnerMask);
            bool added = false, removed = false, changed = false;
            if (mask == AudioBusMask.None)
            {
                if (had)
                {
                    _holds.Remove(owner);
                    removed = true;
                    changed = true;
                }
            }
            else if (!had)
            {
                _holds[owner] = mask;
                added = true;
                changed = true;
            }
            else if (prevOwnerMask != mask)
            {
                _holds[owner] = mask;
                changed = true;
            }

            AudioBusMask prevMask = _mask;
            AudioBusMask nextMask = ComputeMask();
            _mask = nextMask;

            bool wantListener = nextMask != AudioBusMask.None;
            if (wantListener != _listenerHeld)
            {
                _listenerHeld = wantListener;
                if (wantListener)
                {
                    // Set ignoreListenerPause on replacement music/ambience BEFORE pausing the listener so Unity's
                    // audio thread never sees AudioListener.pause == true with ignoreListenerPause == false.
                    if (nextMask != prevMask) _onMaskChanged?.Invoke(nextMask);
                    _setListener(true);
                }
                else
                {
                    // Unpause the listener BEFORE clearing ignoreListenerPause so music/ambience stay continuous.
                    _setListener(false);
                    if (nextMask != prevMask) _onMaskChanged?.Invoke(nextMask);
                }
            }
            else if (nextMask != prevMask)
            {
                _onMaskChanged?.Invoke(nextMask);
            }

            if (nextMask == AudioBusMask.None)
            {
                if (prevMask != AudioBusMask.None || _nativeMask != AudioBusMask.None)
                    ApplyNativeMask(AudioBusMask.None, false);
            }
            else if (nextMask != _nativeMask)
            {
                // Applies both mask changes and pending holds that began before the native audio bridge existed.
                ApplyNativeMask(nextMask, false);
            }

            if (changed && _log != null)
            {
                double now = _clock?.Invoke() ?? 0.0;
                if (added)
                {
                    _since[owner] = now;
                    _log(string.Format(CultureInfo.InvariantCulture,
                        "ffx: audio-pause: +holder=\"{0}\" mask=0x{1:x2} active={2} native={3} nativeMask=0x{4:x2} nativePauses={5}",
                        owner, (uint)nextMask, _holds.Count, NativeHeld ? 1 : 0, (uint)_nativeMask, NativePauses));
                }
                else if (removed)
                {
                    double heldMs = _since.TryGetValue(owner, out double start) ? Math.Max(0.0, (now - start) * 1000.0) : 0.0;
                    _since.Remove(owner);
                    _log(string.Format(CultureInfo.InvariantCulture,
                        "ffx: audio-pause: -holder=\"{0}\" held={1:F0}ms mask=0x{2:x2} active={3} native={4} nativeMask=0x{5:x2} nativePauses={6}",
                        owner, heldMs, (uint)nextMask, _holds.Count, NativeHeld ? 1 : 0, (uint)_nativeMask, NativePauses));
                }
                else
                {
                    _log(string.Format(CultureInfo.InvariantCulture,
                        "ffx: audio-pause: ~holder=\"{0}\" mask=0x{1:x2} active={2} native={3} nativeMask=0x{4:x2} nativePauses={5}",
                        owner, (uint)nextMask, _holds.Count, NativeHeld ? 1 : 0, (uint)_nativeMask, NativePauses));
                }
            }
            return changed;
        }

        /// <summary>Holds all buses (<paramref name="on"/> = true) or releases <paramref name="owner"/> (false).</summary>
        internal bool Hold(object owner, bool on) => Hold(owner, on ? AudioBusMask.All : AudioBusMask.None);

        /// <summary>
        /// Applies a pending native sound hold once the game boots and creates its audio bridge.
        /// </summary>
        internal void SyncNative()
        {
            if (_mask != AudioBusMask.None && _nativeMask != _mask) ApplyNativeMask(_mask, true);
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
        /// <summary>Raised whenever the combined paused-bus mask changes, so Unity clip views (replacement music)
        /// update <see cref="AudioSource.ignoreListenerPause"/> immediately.</summary>
        internal static event Action<AudioBusMask>? MaskChanged;

        private static AudioPauseHolds Create() => new(
            on => AudioListener.pause = on,
            FfxGame.SetAudioPaused,
            mask => MaskChanged?.Invoke(mask),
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
        private static void ResetOnReload()
        {
            MaskChanged = null;
            _shared = Create();
        }

        internal static bool Held => _shared.Held;
        internal static int Count => _shared.Count;
        internal static bool HeldBy(object owner) => _shared.HeldBy(owner);
        internal static AudioBusMask Mask => _shared.Mask;
        internal static bool Hold(object owner, bool on) => _shared.Hold(owner, on);
        internal static bool Hold(object owner, AudioBusMask mask) => _shared.Hold(owner, mask);
        internal static void SyncNative() => _shared.SyncNative();
        internal static int NativePauses => _shared.NativePauses;
    }
}
