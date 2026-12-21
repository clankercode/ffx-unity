// FFXU (lane B586, airship-glass-mouse): the game's menu cursor sound (SE 1, SndSepPlaySimple(0x80000001) /
// SndPlayClick(1)) for our airship destination screen. Decoded once from the game's own sound archive on a background
// worker via FfxGame.ClassicSounds / FfxGame.ClassicSound so navigating our screen sounds identical to navigating
// FFX's own destination list, without stalling the main thread. AirshipUiCursorSoundGate keeps it to at most one sound
// per row change, at most one per frame, with no burst on a fast wheel spin or rapid hover sweep.
#nullable enable
using System;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>
    /// Pure gate for the airship screen's cursor sound: at most one sound per distinct row change, at most one per
    /// frame, and never faster than <see cref="MinInterval"/> seconds (suppresses bursts on fast wheel spins or rapid
    /// mouse sweeps while allowing every key press and 85 ms held-key repeat).
    /// </summary>
    internal struct AirshipUiCursorSoundGate
    {
        /// <summary>Minimum gap between cursor sounds (seconds): under the 85 ms held-key repeat interval, above a
        /// multi-row rapid mouse sweep burst.</summary>
        internal const float MinInterval = 0.045f;

        private int _lastRow;
        private int _lastFrame;
        private float _lastPlayedAt;
        private bool _seeded;

        /// <summary>Records the current row without sounding (screen open, reset or look switch).</summary>
        public void Snap(int row)
        {
            _lastRow = row;
            _seeded = true;
        }

        /// <summary>True when moving to <paramref name="row"/> on <paramref name="frame"/> at <paramref name="now"/>
        /// should play the cursor sound.</summary>
        public bool ShouldPlay(int row, int frame, float now)
        {
            if (row < 0 || !float.IsFinite(now)) return false;
            if (!_seeded)
            {
                _lastRow = row;
                _seeded = true;
                return false;
            }
            if (row == _lastRow) return false;
            _lastRow = row;
            if (_lastFrame == frame && _lastFrame > 0) return false;
            if (_lastPlayedAt > 0f && now - _lastPlayedAt < MinInterval) return false;
            _lastFrame = frame;
            _lastPlayedAt = now > 0f ? now : 1e-4f;
            return true;
        }
    }

    /// <summary>
    /// Loads and plays the game's own menu cursor sound effect (SFX id <see cref="CursorSeId"/> = 1) once per session.
    /// </summary>
    internal static class AirshipUiCursorSound
    {
        /// <summary>The game's menu cursor sound effect id (<c>SndPlayClick(1)</c>, <c>CURSOR_SE</c> in B476).</summary>
        internal const int CursorSeId = 1;

        private static readonly object Sync = new object();
        private static AudioClip? _clip;
        private static float[]? _pendingSamples;
        private static int _pendingChannels;
        private static int _pendingRate;
        private static bool _loadStarted;

        /// <summary>EditMode / self-test hook invoked instead of AudioSource playback when set.</summary>
        internal static Action? PlayOverrideForTest;

        /// <summary>How many cursor sounds were triggered through <see cref="Play"/> (counted even when muted).</summary>
        internal static int PlayedCount { get; private set; }

        /// <summary>True once the game's cursor SFX clip has been decoded and is ready to play.</summary>
        internal static bool ClipReady
        {
            get
            {
                EnsureClipReady();
                return _clip != null;
            }
        }

        internal static void ResetForTest()
        {
            PlayOverrideForTest = null;
            PlayedCount = 0;
        }

        /// <summary>
        /// Decodes SFX id 1 from the game's archive on a background worker (once per session). Safe to call repeatedly
        /// or with a null/stopped game.
        /// </summary>
        internal static void Warm(FfxGame? game)
        {
            if (game == null || !game.IsRunning) return;
            lock (Sync)
            {
                if (_clip != null || _loadStarted) return;
                _loadStarted = true;
            }
            Task.Run(() => LoadWorker(game));
        }

        private static void LoadWorker(FfxGame game)
        {
            try
            {
                string? bank = null;
                int sample = -1;
                string[] langs = { "us", "jp" };
                for (int li = 0; li < langs.Length && bank == null; li++)
                {
                    var list = game.ClassicSounds("sfx", langs[li]);
                    if (list == null) continue;
                    for (int i = 0; i < list.Length; i++)
                    {
                        if (list[i].id == CursorSeId && !string.IsNullOrEmpty(list[i].bank))
                        {
                            bank = list[i].bank;
                            sample = list[i].sample;
                            break;
                        }
                    }
                }
                if (bank == null || sample < 0)
                {
                    Debug.LogWarning("ffx airship ui: cursor sound SE 1 not found in classic sfx banks");
                    return;
                }
                var (info, pcm) = game.ClassicSound(bank, sample);
                if (!info.found || info.rate <= 0 || info.channels <= 0 || pcm == null || pcm.Length < 2)
                {
                    Debug.LogWarning("ffx airship ui: cursor sound SE 1 PCM decode failed (" + bank + " sample " + sample + ")");
                    return;
                }
                int sampleCount = pcm.Length / 2;
                var floats = new float[sampleCount];
                for (int i = 0; i < sampleCount; i++)
                {
                    short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
                    floats[i] = s / 32768f;
                }
                int frames = sampleCount / Math.Max(1, info.channels);
                Debug.Log("ffx airship ui: loaded cursor sound SE 1 (" + info.rate + " Hz, " + info.channels + " ch, "
                    + (frames * 1000 / Math.Max(1, info.rate)) + " ms)");
                lock (Sync)
                {
                    _pendingSamples = floats;
                    _pendingChannels = info.channels;
                    _pendingRate = info.rate;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("ffx airship ui: could not load cursor sound: " + ex.Message);
            }
        }

        /// <summary>Creates the Unity <see cref="AudioClip"/> on the main thread once the background decode lands.</summary>
        internal static void EnsureClipReady()
        {
            if (_clip != null) return;
            float[]? samples;
            int channels, rate;
            lock (Sync)
            {
                if (_pendingSamples == null) return;
                samples = _pendingSamples;
                channels = _pendingChannels;
                rate = _pendingRate;
                _pendingSamples = null;
            }
            int frames = samples.Length / Math.Max(1, channels);
            if (frames <= 0) return;
            var clip = AudioClip.Create("FFXU airship cursor SE1", frames, channels, rate, false);
            clip.hideFlags = HideFlags.DontSave;
            clip.SetData(samples, 0);
            _clip = clip;
        }

        /// <summary>Plays the cursor sound once on <paramref name="source"/> at the player's SFX volume.</summary>
        internal static void Play(AudioSource? source)
        {
            PlayedCount++;
            if (PlayOverrideForTest is { } hook) { hook(); return; }
            EnsureClipReady();
            if (AudioPolicy.Muted || source == null || _clip == null) return;
            var settings = UserSettings.Current;
            float vol = settings.MuteEffects ? 0f : Mathf.Clamp01(settings.Effects);
            if (vol <= 0.001f) return;
            source.PlayOneShot(_clip, vol);
        }
    }
}
