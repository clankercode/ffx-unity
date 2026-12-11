// FFXU (lane B34, focus-audio): the level that leaves Unity while the window has and hasn't the focus.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.Threading;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-focus-audio --audio --devsave=7 --language=en</c> (a windowed run: <c>--audio</c> so GameAudio is
    /// attached and heard; no <c>--assume-focus</c>, which would hide the focus events). It sets Master 0.406 (the
    /// owner's) and Background 0.135, then 1, in this run's settings only, and sends GameHost the real focus events
    /// (<c>OnApplicationFocus</c>). For each focus state it plays three sources one at a time: <c>filter</c>, a bare
    /// 440 Hz tone written in <c>OnAudioFilterRead</c> on a silent looping clip (GameAudio's shape, with no gain of its
    /// own: it shows what the listener volume does to such a source); <c>clip</c>, a 1 kHz stereo tone in an AudioClip (as the
    /// movies and replacement tracks play); <c>game</c>, the game's own mix through GameAudio. Per window it logs the
    /// source's raw level, the level after the source and at the listener, and <c>AudioListener.GetOutputData</c>
    /// (<c>out</c>), as <c>ffx focus-audio:</c> lines. It passes when the clip and the game leave Unity at
    /// Master × (focused ? 1 : Background) of their raw level, within 15%.
    /// </summary>
    internal sealed class FocusAudioTest : MonoBehaviour
    {
        private const float Master = 0.406f, Window = 1.5f, Settle = 0.4f, Tolerance = 0.15f;
        private static readonly float[] Backgrounds = { 0.135f, 1f };
        private readonly float[] _out = new float[1024];
        private Tap? _sourceTap, _clipTap, _listenerTap, _gameTap;
        private Gate? _filterGate, _clipGate, _gameGate;
        private AudioSource? _gameSource;
        private int _focusEvents;
        private AudioClip? _silent, _tone;
        private string _failures = "";
        private readonly SelfTestProgress _stall = new("FocusAudio");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-focus-audio")) new GameObject("Focus audio check").AddComponent<FocusAudioTest>();
        }

        private IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 120);
            if (AudioPolicy.Muted) { Finish(false, $"the run is muted ({AudioPolicy.Reason}): add --audio"); yield break; }
            // the game's mix: GameAudio attached and pulling, in a field
            while (GameHost.Instance is not { Started: true } host || !host.TryGetComponent<GameAudio>(out _) || host.AudioFrames == 0
                   || host.View.Current is not { } s || !s.World.PlayerControl)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "no field with GameAudio pulling (use --devsave=7, --audio, no --mute)"); yield break; }
                if (_stall.Check(now, "focus-audio field", 0, SelfTestProgress.BootStallSeconds, "the field with GameAudio pulling"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var gameHost = GameHost.Instance!;
            _gameSource = gameHost.GetComponent<AudioSource>();
            // after GameAudio, in this order: what it hands Unity, then the solo gate (AudioSource.mute does not silence
            // what a filter writes, so each source is gated by a filter after it)
            _gameTap = gameHost.gameObject.AddComponent<Tap>();
            GameAudio.Meter = true;
            _gameGate = gameHost.gameObject.AddComponent<Gate>();
            GameHost.FocusChanged += _ => _focusEvents++;
            var listener = FindAnyObjectByType<AudioListener>();
            if (listener == null) { Finish(false, "no AudioListener"); yield break; }
            _listenerTap = listener.gameObject.AddComponent<Tap>();

            var filterObject = new GameObject("Focus audio filter tone");
            DontDestroyOnLoad(filterObject);
            _silent = AudioClip.Create("focus-audio silent", 1024, 2, AudioSettings.outputSampleRate, false);
            var filterSource = filterObject.AddComponent<AudioSource>();
            filterSource.clip = _silent; filterSource.loop = true; filterSource.spatialBlend = 0;
            filterObject.AddComponent<Tone>();
            _sourceTap = filterObject.AddComponent<Tap>();
            _filterGate = filterObject.AddComponent<Gate>();
            filterSource.Play();

            int rate = AudioSettings.outputSampleRate;
            // stereo: a mono clip is panned into stereo output at -3 dB a channel, which isn't a volume setting
            _tone = AudioClip.Create("focus-audio 1 kHz", rate, 2, rate, false);
            var samples = new float[2 * rate];
            for (int i = 0; i < rate; i++) samples[2 * i] = samples[2 * i + 1] = 0.1f * Mathf.Sin(2 * Mathf.PI * 1000 * i / rate);
            _tone.SetData(samples, 0);
            var clipObject = new GameObject("Focus audio clip tone");
            DontDestroyOnLoad(clipObject);
            var clipSource = clipObject.AddComponent<AudioSource>();
            clipSource.clip = _tone; clipSource.loop = true; clipSource.spatialBlend = 0;
            _clipTap = clipObject.AddComponent<Tap>(); // a clip source's filters see the clip after its volume
            _clipGate = clipObject.AddComponent<Gate>();
            clipSource.Play();

            Debug.Log($"ffx focus-audio: output {rate} Hz {AudioSettings.speakerMode}, dsp {AudioSettings.GetConfiguration().dspBufferSize}, "
                + $"listener on '{listener.name}', game source ignoreListenerVolume={_gameSource.ignoreListenerVolume}");

            foreach (float background in Backgrounds)
            {
                var settings = UserSettings.Current; // this run's only: a fresh data folder, never saved here
                settings.Master = Master; settings.MuteMaster = false;
                settings.Background = background; settings.MuteBackground = false;
                var levels = new float[2, 3];
                for (int f = 0; f < 2; f++)
                {
                    bool focused = f == 0;
                    for (int k = 0; k < 3; k++)
                    {
                        Solo(k);
                        // the real path (GameHost.SetFocused, FocusChanged), sent again for every window: the box's
                        // desktop may move its own focus during the run (a window is retried when it does)
                        retry:
                        gameHost.SendMessage("OnApplicationFocus", focused);
                        int events = _focusEvents;
                        yield return new WaitForSecondsRealtime(Settle);
                        var tap = k == 0 ? _sourceTap : k == 1 ? _clipTap : _gameTap;
                        tap!.Reset(); _listenerTap.Reset(); GameAudio.MeterReset();
                        double outSum = 0; int outN = 0;
                        double end = Time.realtimeSinceStartupAsDouble + Window;
                        while (Time.realtimeSinceStartupAsDouble < end)
                        {
                            if (_stall.Check(Time.realtimeSinceStartupAsDouble, $"focus-audio {background:0.###} {(focused ? "focused" : "unfocused")} source {k}", outN, "the audio sample window"))
                            { Finish(false, _stall.Message); yield break; }
                            AudioListener.GetOutputData(_out, 0);
                            double sum = 0;
                            for (int i = 0; i < _out.Length; i++) sum += _out[i] * _out[i];
                            outSum += sum / _out.Length; outN++;
                            yield return null;
                        }
                        if (_focusEvents != events || gameHost.Focused != focused)
                        {
                            Debug.Log("ffx focus-audio: the desktop moved the focus during the window; again");
                            if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "timed out"); yield break; }
                            goto retry;
                        }
                        // raw: the source's level before any volume (the tone's known level for the clip, whose filters
                        // see it after the listener volume; GameAudio's meter for the game's mix, before its gain)
                        float raw = k == 0 ? tap.Rms : k == 1 ? ClipRms : GameAudio.MeterRms;
                        float outRms = (float)Math.Sqrt(outSum / Math.Max(1, outN));
                        float level = outRms / Math.Max(raw, 1e-9f), want = Master * (focused ? 1 : background);
                        levels[f, k] = level;
                        // the bare filter tone has no gain of its own: it shows what the listener volume does to such a source
                        bool ok = k == 0 || Math.Abs(level - want) <= Tolerance * want;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx focus-audio: background={0:F3} focused={1} source={2} listener.volume={3:F4} game.gain={4:F4} raw={5:F5} "
                            + "after-source={6:F5} at-listener={7:F5} out={8:F5} out/raw={9:F4} want={10}",
                            background, focused, Names[k], AudioListener.volume, GameAudio.Gain, raw, tap.Rms, _listenerTap.Rms, outRms, level,
                            k == 0 ? "(no gain of its own)" : want.ToString("F4", CultureInfo.InvariantCulture) + (ok ? " ok" : " WRONG")));
                        if (!ok) _failures += string.Format(CultureInfo.InvariantCulture, " {0}@{1:F3}/{2}={3:F4}", Names[k], background, focused ? "focused" : "unfocused", level);
                    }
                }
                for (int k = 0; k < 3; k++)
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx focus-audio: background={0:F3} source={1} unfocused/focused={2:F4}",
                        background, Names[k], levels[1, k] / Math.Max(levels[0, k], 1e-9f)));
            }
            gameHost.SendMessage("OnApplicationFocus", true);
            Solo(-1);
            Finish(_failures.Length == 0, _failures.Length == 0 ? "the clip and the game follow Master and Background" : "wrong level:" + _failures);
        }

        private static readonly string[] Names = { "filter", "clip", "game" };
        private static readonly float ClipRms = 0.1f / Mathf.Sqrt(2);

        private void Solo(int k)
        {
            _filterGate!.Open = k == 0;
            _clipGate!.Open = k == 1;
            _gameGate!.Open = k == 2 || k == -1;
        }

        private void Finish(bool ok, string why)
        {
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-focus-audio: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }

        /// <summary>A 440 Hz tone written in OnAudioFilterRead (amplitude 0.1), as GameAudio writes the game's mix.</summary>
        private sealed class Tone : MonoBehaviour
        {
            private double _phase, _step;
            private void Awake() => _step = 2 * Math.PI * 440 / AudioSettings.outputSampleRate;
            private void OnAudioFilterRead(float[] data, int channels)
            {
                for (int i = 0; i < data.Length; i += channels)
                {
                    float v = 0.1f * (float)Math.Sin(_phase);
                    _phase += _step;
                    for (int c = 0; c < channels; c++) data[i + c] = c < 2 ? v : 0;
                }
                if (_phase > 2 * Math.PI * 1000) _phase -= 2 * Math.PI * 1000;
            }
        }

        /// <summary>Passes its input when open, else silence (a solo switch that works on filter-written sound).</summary>
        internal sealed class Gate : MonoBehaviour
        {
            internal volatile bool Open = true;
            private void OnAudioFilterRead(float[] data, int channels)
            {
                if (!Open) Array.Clear(data, 0, data.Length);
            }
        }

        /// <summary>The RMS of the first channel passing through this point of the filter chain (unchanged).</summary>
        internal sealed class Tap : MonoBehaviour
        {
            private double _sum;
            private long _n;
            private readonly object _lock = new();
            internal void Reset() { lock (_lock) { _sum = 0; _n = 0; } }
            internal float Rms { get { lock (_lock) return _n == 0 ? 0 : (float)Math.Sqrt(_sum / _n); } }
            private void OnAudioFilterRead(float[] data, int channels)
            {
                double sum = 0; int n = 0;
                for (int i = 0; i < data.Length; i += channels) { sum += data[i] * data[i]; n++; }
                lock (_lock) { _sum += sum; _n += n; }
            }
        }
    }
}
