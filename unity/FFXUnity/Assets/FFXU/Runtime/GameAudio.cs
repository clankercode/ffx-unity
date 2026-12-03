#nullable enable
using System;
using System.Threading;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class GameAudio : MonoBehaviour
    {
        public const int SampleRate = 48000;
        private FfxGame? _game;
        private AudioClip? _clock;
        private AudioSource? _source;
        private long _pulled;
        public long PulledFrames => Interlocked.Read(ref _pulled);

        internal void Attach(FfxGame game)
        {
            if (AudioSettings.outputSampleRate != SampleRate)
                throw new InvalidOperationException($"Unity DSP rate is {AudioSettings.outputSampleRate}, expected {SampleRate} Hz.");
            _source = GetComponent<AudioSource>();
            // A looping silent stereo clip schedules the filter even when the game mix is empty.
            _clock = AudioClip.Create("FFXU mix clock", 1024, 2, SampleRate, false);
            _source.clip = _clock;
            _source.loop = true;
            _source.spatialBlend = 0;
            _source.priority = 0;
            Volatile.Write(ref _game, game);
            _source.Play();
        }

        internal void Detach()
        {
            Volatile.Write(ref _game, null);
            if (_source != null)
            {
                _source.Stop();
                _source.clip = null;
            }
            if (_clock != null) Destroy(_clock);
            _clock = null;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var game = Volatile.Read(ref _game);
            if (game == null || channels != 2)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            Interlocked.Add(ref _pulled, game.AudioPull(data, data.Length / 2));
        }
    }
}
