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
    /// Unity applies <c>AudioListener.volume</c> to a source before its filters run, so the mix this filter writes
    /// is never scaled by it (measured on test-box, lane B34: the same output RMS at listener volume 0.406 and 0.055).
    /// Master and Background are applied here instead, as <see cref="Gain"/>, eased over <see cref="GainRamp.Seconds"/>.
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
        private static float _gain = 1;
        /// <summary>The level the game's mix leaves Unity at (Master × Background when unfocused; OptionsPanel sets it,
        /// read lock-free on the audio thread). Clip sources (movies, replacements) follow the listener volume instead.</summary>
        internal static float Gain
        {
            get => Volatile.Read(ref _gain);
            set => Volatile.Write(ref _gain, float.IsNaN(value) ? 1 : Math.Max(0, Math.Min(1, value)));
        }
        private GainRamp _ramp = new(1);
        /// <summary>Lane B148: a load that leaves a battle or a scene fades the game's mix out under its cover (the
        /// mixer runs on, so no voice or event waits on a held sound); <see cref="Setup.LoadingScreen"/> sets it.</summary>
        internal static volatile bool LoadDucked;
        /// <summary>Diagnostics (<c>--selftest-focus-audio</c>): when on, the audio thread sums the squares of the mix's
        /// first channel before the gain (<see cref="MeterRms"/>).</summary>
        internal static volatile bool Meter;
        /// <summary>Lane B588: while set, Unity's audio thread takes nothing from the game's mix (it plays silence), because
        /// a lockstep showcase clip pulls it on the main thread in step with the frames it records.</summary>
        internal static volatile bool PulledByClip;
        private static double _meterSum;
        private static long _meterFrames;
        private static readonly object MeterLock = new();
        internal static void MeterReset() { lock (MeterLock) { _meterSum = 0; _meterFrames = 0; } }
        internal static float MeterRms { get { lock (MeterLock) return _meterFrames == 0 ? 0 : (float)Math.Sqrt(_meterSum / _meterFrames); } }
        private int _rate = SampleRate;
        // Lane B582: a self-test's recording of the mix as pulled (before a muted run clears it), so a muted run can be
        // listened to and transcribed. The buffer is made on the main thread; the audio thread only copies into it.
        private static float[]? _capture;
        private static int _captureLen, _captureChannels, _captureRate;
        private static readonly object CaptureLock = new();

        /// <summary>Starts recording up to <paramref name="seconds"/> (1..120) of stereo mix at the output rate (a device
        /// with more channels fills the buffer sooner).</summary>
        internal static void BeginCapture(int seconds)
        {
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : SampleRate;
            var buf = new float[rate * 2 * Math.Max(1, Math.Min(120, seconds))];
            lock (CaptureLock) { _capture = buf; _captureLen = 0; _captureChannels = 2; _captureRate = rate; }
        }

        /// <summary>Stops recording and gives what was recorded (interleaved, <paramref name="channels"/> per frame).</summary>
        internal static float[] EndCapture(out int channels, out int rate)
        {
            lock (CaptureLock)
            {
                channels = _captureChannels;
                rate = _captureRate;
                if (_capture == null) return Array.Empty<float>();
                var got = new float[_captureLen];
                Array.Copy(_capture, got, _captureLen);
                _capture = null;
                _captureLen = 0;
                return got;
            }
        }

        private static void CaptureBlock(float[] data, int channels)
        {
            lock (CaptureLock)
            {
                if (_capture == null) return;
                _captureChannels = channels;
                int n = Math.Min(data.Length, _capture.Length - _captureLen);
                if (n <= 0) return;
                Array.Copy(data, 0, _capture, _captureLen, n);
                _captureLen += n;
            }
        }

        internal void Attach(Interop.FfxGame game)
        {
            _source = GetComponent<AudioSource>();
            _muted = AudioPolicy.Muted;
            _ramp = new GainRamp(Gain); // starts at the level, no fade-in
            Configure();
            // A looping silent stereo clip schedules the filter even when the game mix is empty.
            _clock = AudioClip.Create("FFXU mix clock", 1024, 2, SampleRate, false);
            _source.clip = _clock;
            _source.loop = true;
            _source.spatialBlend = 0;
            _source.priority = 0;
            // Gain is the only volume on the game's mix: the listener volume (Master × Background for the clip sources)
            // must never reach it as well, whatever order a platform's Unity applies it in.
            _source.ignoreListenerVolume = true;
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
            _rate = rate;
            // A new resampler per configuration: the audio thread may still finish a block with the old one.
            Volatile.Write(ref _resampler, new AudioResampler(SampleRate, rate));
            if (rate != SampleRate)
                Debug.Log($"ffx: audio output is {rate} Hz; the game's {SampleRate} Hz mix is resampled");
        }

        private static void MeterBlock(float[] data, int channels)
        {
            double sum = 0; long n = 0;
            for (int i = 0; i < data.Length; i += channels) { sum += data[i] * data[i]; n++; }
            lock (MeterLock) { _meterSum += sum; _meterFrames += n; }
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var pull = Volatile.Read(ref _pull);
            var resampler = Volatile.Read(ref _resampler);
            // Lane B588: a lockstep showcase clip pulls the mix itself, one video frame's worth per captured frame
            // (ShowcaseClip), so the mixer advances with the game; the device hears silence meanwhile
            if (PulledByClip || pull == null || resampler == null || channels <= 0)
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
                // Lane B510: a muted run that pulls the mix (--mute-pull) is metered too, so --voice-log can say whether
                // a cue reached the mix.
                if (Meter) MeterBlock(data, channels);
                if (Volatile.Read(ref _capture) != null) CaptureBlock(data, channels);
                if (_muted) Array.Clear(data, 0, data.Length);
                else _ramp.Apply(data, channels, LoadDucked ? 0 : Gain, _rate);
            }
            catch (Exception)
            {
                Array.Clear(data, 0, data.Length); // nothing may leave the audio thread
            }
        }
    }

    /// <summary>
    /// A gain that moves to its target in a straight line, at most the whole 0-1 range in <see cref="Seconds"/>, so a
    /// focus switch or a volume step doesn't click. One thread uses an instance at a time; allocates nothing.
    /// </summary>
    public sealed class GainRamp
    {
        public const double Seconds = 0.1;
        public float Current { get; private set; }
        public GainRamp(float start) => Current = start;

        /// <summary>Scales <paramref name="data"/> (interleaved, <paramref name="channels"/> wide) by the gain, which moves
        /// toward <paramref name="target"/> by 1 / (<see cref="Seconds"/> × <paramref name="rate"/>) per frame.</summary>
        public void Apply(float[] data, int channels, float target, int rate)
        {
            if (channels <= 0) return;
            float g = Current;
            int frames = data.Length / channels;
            if (g == target)
            {
                if (g != 1) for (int i = 0; i < data.Length; i++) data[i] *= g;
                return;
            }
            float step = (float)(1.0 / (Seconds * Math.Max(1, rate)));
            for (int f = 0, o = 0; f < frames; f++, o += channels)
            {
                g = g < target ? Math.Min(target, g + step) : Math.Max(target, g - step);
                for (int c = 0; c < channels; c++) data[o + c] *= g;
            }
            for (int i = frames * channels; i < data.Length; i++) data[i] *= g;
            Current = g;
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
