#nullable enable
using System;
using System.Threading;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Plays the game's own mix (48 kHz stereo from <c>ffxu_audio_pull</c>) on Unity's audio
    /// thread. The project asks Unity for 48 kHz (ProjectSettings/AudioManager.asset), but on the
    /// desktop that is only a preference: the output device's rate and speaker layout win. The mix
    /// is then resampled (<see cref="AudioResampler"/>) and put on the first two channels, as the
    /// ABI header asks of the caller. The audio thread allocates nothing and never throws.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class GameAudio : MonoBehaviour
    {
        public const int SampleRate = 48000;
        private AudioResampler.Pull? _pull;
        private AudioResampler? _resampler;
        private AudioClip? _clock;
        private AudioSource? _source;
        private long _pulled;
        /// <summary>Set in <see cref="Attach"/> on the main thread (Unity's API may not be touched on the audio thread).</summary>
        private volatile bool _muted;
        public long PulledFrames => Interlocked.Read(ref _pulled);

        internal void Attach(Interop.FfxGame game)
        {
            _source = GetComponent<AudioSource>();
            _muted = AudioPolicy.Muted;
            Configure();
            // A looping silent stereo clip schedules the filter even when the game mix is empty.
            _clock = AudioClip.Create("FFXU mix clock", 1024, 2, SampleRate, false);
            _source.clip = _clock;
            _source.loop = true;
            _source.spatialBlend = 0;
            _source.priority = 0;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            Volatile.Write(ref _pull, game.AudioPull);
            _source.Play();
        }

        internal void Detach()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            Volatile.Write(ref _pull, null);
            if (_source != null)
            {
                _source.Stop();
                _source.clip = null;
            }
            if (_clock != null) Destroy(_clock);
            _clock = null;
        }

        private void OnDestroy() => AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;

        /// <summary>A device change resets Unity's output and stops its sources: take the new rate and play on.</summary>
        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            Configure();
            if (Volatile.Read(ref _pull) != null && _source != null && !_source.isPlaying) _source.Play();
        }

        private void Configure()
        {
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : SampleRate;
            // A new resampler per configuration: the audio thread may still finish a block with the old one.
            Volatile.Write(ref _resampler, new AudioResampler(SampleRate, rate));
            if (rate != SampleRate)
                Debug.Log($"ffx: audio output is {rate} Hz; the game's {SampleRate} Hz mix is resampled");
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var pull = Volatile.Read(ref _pull);
            var resampler = Volatile.Read(ref _resampler);
            if (pull == null || resampler == null || channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            try
            {
                long pulled = channels == 2 && resampler.OutputRate == SampleRate
                    ? pull(data, data.Length / 2)
                    : resampler.Fill(pull, data, channels);
                Interlocked.Add(ref _pulled, pulled);
                // A muted run (AudioPolicy) pulls as a normal run does and hands Unity silence.
                if (_muted) Array.Clear(data, 0, data.Length);
            }
            catch (Exception)
            {
                Array.Clear(data, 0, data.Length); // nothing may leave the audio thread
            }
        }
    }

    /// <summary>
    /// Linear resampling of an interleaved stereo stream to another rate and channel count, in
    /// chunks of at most <see cref="Chunk"/> output frames (its buffers do not depend on Unity's
    /// DSP block size and are allocated once). Pulls exactly the source frames the output covers,
    /// so the source queue does not drift. One thread uses an instance at a time.
    /// </summary>
    public sealed class AudioResampler
    {
        /// <summary>Writes up to <paramref name="frames"/> stereo frames into <paramref name="stereo"/> (zero-filling the rest); returns the frames that were real.</summary>
        public delegate int Pull(float[] stereo, int frames);

        public const int Chunk = 1024;
        public readonly int SourceRate, OutputRate;
        private readonly double _step;
        private readonly float[] _source, _scratch;
        private int _have;      // source frames held in _source
        private double _position; // where the next output frame samples _source, in [0, 1)

        public AudioResampler(int sourceRate, int outputRate)
        {
            if (sourceRate <= 0 || outputRate <= 0) throw new ArgumentOutOfRangeException(nameof(outputRate));
            SourceRate = sourceRate;
            OutputRate = outputRate;
            _step = (double)sourceRate / outputRate;
            // A chunk holds at most floor(position + Chunk * step) + 2 < Chunk * step + 3 frames.
            int capacity = (int)Math.Ceiling(Chunk * _step) + 3;
            _source = new float[2 * capacity];
            _scratch = new float[2 * capacity];
        }

        /// <summary>Fills <paramref name="data"/> (interleaved, <paramref name="channels"/> wide: left and right on the first two, a mono output their average); returns the source frames that were real.</summary>
        public long Fill(Pull pull, float[] data, int channels)
        {
            int frames = data.Length / channels;
            long real = 0;
            for (int start = 0; start < frames; start += Chunk)
            {
                int n = Math.Min(Chunk, frames - start);
                double end = _position + n * _step;
                // Output frame i interpolates source frames floor(x) and floor(x) + 1, x = position + i * step;
                // also hold the frame the next chunk starts from.
                int needed = Math.Max((int)(_position + (n - 1) * _step) + 2, (int)end + 1);
                if (needed > _have)
                {
                    int more = needed - _have;
                    real += pull(_scratch, more);
                    Array.Copy(_scratch, 0, _source, 2 * _have, 2 * more);
                    _have = needed;
                }
                for (int i = 0; i < n; i++)
                {
                    double x = _position + i * _step;
                    int a = (int)x;
                    float t = (float)(x - a);
                    float l = _source[2 * a] + (_source[2 * a + 2] - _source[2 * a]) * t;
                    float r = _source[2 * a + 1] + (_source[2 * a + 3] - _source[2 * a + 1]) * t;
                    int o = (start + i) * channels;
                    if (channels == 1)
                    {
                        data[o] = 0.5f * (l + r);
                        continue;
                    }
                    data[o] = l;
                    data[o + 1] = r;
                    for (int c = 2; c < channels; c++) data[o + c] = 0;
                }
                int drop = (int)end; // < needed <= _have
                Array.Copy(_source, 2 * drop, _source, 0, 2 * (_have - drop));
                _have -= drop;
                _position = end - drop;
            }
            for (int o = frames * channels; o < data.Length; o++) data[o] = 0;
            return real;
        }
    }
}
