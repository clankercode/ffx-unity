// FFXU (lane B356, esc-music): live verification of per-bus audio levels under the Esc menu and Pause while minimized.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-esc-music --audio --devsave=7 --language=en [--esc-music=play|pause] [--esc-music-seconds=5]
    /// [--esc-music-wait-bus=voice|effects] [--esc-music-shot=FILE] [--esc-music-wav=FILE] [--esc-music-minimize]</c>.
    /// Measures per-bus native output RMS (<c>AudioBusLevelOut</c>), native <c>output_level</c>, and Unity's
    /// <c>AudioListener</c> output RMS before, during (5 s), and after opening the Esc menu; optionally saves a Settings ›
    /// Audio screenshot, records the live listener output to WAV for transcription/inspection, and verifies "Pause while
    /// minimized" goes silent.
    /// </summary>
    internal sealed class EscMusicTest : MonoBehaviour
    {
        private static readonly string[] BusNames = { "music", "ambience", "voice", "effects", "movie" };
        private readonly SelfTestProgress _stall = new("EscMusic");
        private readonly List<string> _failures = new();
        private CaptureTap? _tap;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-esc-music"))
                new GameObject("Esc music check").AddComponent<EscMusicTest>();
        }

        private IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 120);
            if (AudioPolicy.Muted)
            {
                Finish(false, $"the run is muted ({AudioPolicy.Reason}): add --audio");
                yield break;
            }
            float holdSeconds = GameSettings.Float("esc-music-seconds", 5f);
            string? waitBusName = GameSettings.Arg("esc-music-wait-bus");
            int waitBus = BusIndex(waitBusName);
            string? shotPath = GameSettings.Arg("esc-music-shot");
            string? wavPath = GameSettings.Arg("esc-music-wav");
            bool checkMinimize = GameSettings.Flag("esc-music-minimize");
            bool expectPause = OptionsPanel.EscMusicPausedForRun();

            // Wait for GameHost, Ui.Pause warm, GameAudio pulling, and target sound audible.
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, $"timed out waiting for audible {(waitBus >= 0 ? BusNames[waitBus] : "music")}");
                    yield break;
                }
                if (_stall.Check(now, "esc-music wait", 0, SelfTestProgress.BootStallSeconds, "GameAudio and audible bus"))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                var host = GameHost.Instance;
                var ui = Ui.Instance;
                if (host != null && host.Started && host.Game is { IsRunning: true } g && host.AudioFrames > 0
                    && ui?.Pause is { Warm: true })
                {
                    var st = g.State;
                    var buses = st.AudioBusLevelOut;
                    if (waitBus >= 0)
                    {
                        if (buses != null && buses.Length > waitBus && buses[waitBus] > 0.004)
                            break;
                    }
                    else if (host.View.Current is { World: { PlayerControl: true } }
                             && buses != null && buses.Length > 0 && buses[0] > 0.002)
                    {
                        break;
                    }
                }
                yield return null;
            }

            var gameHost = GameHost.Instance!;
            var game = gameHost.Game!;
            var pause = Ui.Instance!.Pause!;
            var listener = FindAnyObjectByType<AudioListener>();
            if (listener == null)
            {
                Finish(false, "no AudioListener");
                yield break;
            }
            _tap = listener.gameObject.AddComponent<CaptureTap>();
            _tap.BeginCapture(!string.IsNullOrEmpty(wavPath), AudioSettings.outputSampleRate);

            // For a voice/effect line, keep "before" brief (0.8 s) so the line is still speaking when Esc opens.
            float beforeSeconds = waitBus >= 0 ? 0.8f : 2.0f;
            float afterSeconds = waitBus >= 0 ? 1.5f : 2.0f;

            var before = new WindowStats();
            yield return Measure("before", beforeSeconds, game, before);

            // Open the Esc menu (directly on Settings › Audio when taking a screenshot).
            bool openSettings = !string.IsNullOrEmpty(shotPath);
            pause.Open(gameHost, game, settings: openSettings);
            if (openSettings)
                pause.Options.SetCategory(OptionsPanel.AudioPage);

            // Let the 5 ms pause fade finish before sampling the "during" window.
            yield return WaitRealtime(0.25);

            if (!string.IsNullOrEmpty(shotPath))
            {
                yield return new WaitForEndOfFrame();
                SaveScreenshot(shotPath!);
            }

            AudioBusMask openMask = AudioPause.Mask;
            bool openListenerPaused = AudioListener.pause;
            var during = new WindowStats();
            yield return Measure("during", holdSeconds, game, during);

            AudioBusMask wantMask = expectPause ? AudioBusMask.All : AudioBusMask.NonMusic;

            // Optional: verify minimizing WHILE Esc is open escalates to All (silent) and restoring while Esc stays
            // open drops back to NonMusic (music/ambience return while voice/effects/movie stay silent).
            if (checkMinimize)
            {
                BackgroundPower.TestCommandLinePauseMinimized = true;
                BackgroundPower.TestProbe = WindowProbe.Hidden;
                BackgroundPower.TestUnityFocus = false;
                double waitEnd = Time.realtimeSinceStartupAsDouble + 3.0;
                while (Time.realtimeSinceStartupAsDouble < waitEnd && AudioPause.Mask != AudioBusMask.All)
                    yield return null;
                yield return WaitRealtime(0.25);
                AudioBusMask minMask = AudioPause.Mask;
                var minimized = new WindowStats();
                yield return Measure("minimized-in-esc", 1.5f, game, minimized);
                if (minMask != AudioBusMask.All)
                    _failures.Add($"minimized-in-esc: AudioPause.Mask was {minMask}, expected All");
                if (minimized.MaxNativeOut > 0.0005 || minimized.ListenerRms > 0.0005)
                    _failures.Add(F("minimized-in-esc: not silent (nativeMax={0:F5}, listener={1:F5})", minimized.MaxNativeOut, minimized.ListenerRms));
                for (int b = 0; b < 5; b++)
                    if (minimized.MaxBus[b] > 0.0005)
                        _failures.Add(F("minimized-in-esc: bus {0} max {1:F5} > 0.0005", BusNames[b], minimized.MaxBus[b]));

                BackgroundPower.TestProbe = null;
                BackgroundPower.TestUnityFocus = null;
                BackgroundPower.TestCommandLinePauseMinimized = null;
                waitEnd = Time.realtimeSinceStartupAsDouble + 3.0;
                while (Time.realtimeSinceStartupAsDouble < waitEnd && AudioPause.Mask != wantMask)
                    yield return null;
                yield return WaitRealtime(0.25);
                AudioBusMask restoredMask = AudioPause.Mask;
                var restored = new WindowStats();
                yield return Measure("restored-in-esc", 1.5f, game, restored);
                if (restoredMask != wantMask)
                    _failures.Add($"restored-in-esc: AudioPause.Mask was {restoredMask}, expected {wantMask}");
                if (!expectPause)
                {
                    if (before.MeanBus[0] > 0.001 && restored.MeanBus[0] < 0.001)
                        _failures.Add(F("restored-in-esc: music did not return ({0:F5})", restored.MeanBus[0]));
                    if (before.MeanBus[0] > 0.001 && restored.ListenerRms < 0.001)
                        _failures.Add(F("restored-in-esc: listener did not return ({0:F5})", restored.ListenerRms));
                    for (int b = 2; b < 5; b++)
                        if (restored.MaxBus[b] > 0.0005)
                            _failures.Add(F("restored-in-esc: held bus {0} leaked ({1:F5})", BusNames[b], restored.MaxBus[b]));
                }
            }

            // Close the Esc menu and let the 5 ms fade-in settle.
            pause.Resume();
            yield return WaitRealtime(0.25);

            var after = new WindowStats();
            yield return Measure("after", afterSeconds, game, after);

            // Check expectations for Esc hold.
            if (openMask != wantMask)
                _failures.Add($"Esc mask was {openMask}, expected {wantMask}");
            if (!openListenerPaused)
                _failures.Add("AudioListener.pause was false while Esc menu was open");
            if (AudioPause.Held || AudioListener.pause)
                _failures.Add($"AudioPause still held after close (held={AudioPause.Held}, listener={AudioListener.pause})");

            if (expectPause)
            {
                if (during.MaxNativeOut > 0.0005)
                    _failures.Add(F("during (pause): native output_level max {0:F5} > 0.0005", during.MaxNativeOut));
                if (during.ListenerRms > 0.0005)
                    _failures.Add(F("during (pause): listener RMS {0:F5} > 0.0005", during.ListenerRms));
                for (int b = 0; b < 5; b++)
                    if (during.MaxBus[b] > 0.0005)
                        _failures.Add(F("during (pause): bus {0} max {1:F5} > 0.0005", BusNames[b], during.MaxBus[b]));
            }
            else
            {
                if (before.MeanBus[0] > 0.001 && during.MeanBus[0] < 0.001)
                    _failures.Add(F("during (play): music dropped to {0:F5} (before {1:F5})", during.MeanBus[0], before.MeanBus[0]));
                if (before.MeanBus[0] > 0.001 && during.ListenerRms < 0.001)
                    _failures.Add(F("during (play): listener RMS dropped to {0:F5} (before {1:F5})", during.ListenerRms, before.ListenerRms));
                for (int b = 2; b < 5; b++)
                    if (during.MaxBus[b] > 0.0005)
                        _failures.Add(F("during (play): held bus {0} max {1:F5} > 0.0005", BusNames[b], during.MaxBus[b]));
                if (waitBus >= 2 && before.MaxBus[waitBus] <= 0.001)
                    _failures.Add(F("before: expected bus {0} audible, got max {1:F5}", BusNames[waitBus], before.MaxBus[waitBus]));
            }

            if (before.MeanBus[0] > 0.001 && after.MeanBus[0] < 0.001)
                _failures.Add(F("after: music did not resume ({0:F5})", after.MeanBus[0]));

            if (!string.IsNullOrEmpty(wavPath))
            {
                string fullWav = Path.IsPathRooted(wavPath!) ? wavPath! : Path.Combine(Paths.Data, wavPath!);
                _tap.WriteWav(fullWav);
                Debug.Log($"ffx esc-music: wrote audio capture to {fullWav} ({_tap.CapturedSeconds:F2}s @ {_tap.SampleRate}Hz)");
            }

            Finish(_failures.Count == 0, _failures.Count == 0
                ? F("mode={0} mask={1} beforeMusic={2:F5} duringMusic={3:F5} afterMusic={4:F5} duringOut={5:F5} duringListener={6:F5}",
                    expectPause ? "pause" : "play", openMask, before.MeanBus[0], during.MeanBus[0], after.MeanBus[0],
                    during.MeanNativeOut, during.ListenerRms)
                : string.Join("; ", _failures));
        }

        private IEnumerator WaitRealtime(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end)
                yield return null;
        }

        private IEnumerator Measure(string phase, float seconds, FfxGame game, WindowStats stats)
        {
            double t0 = _tap != null ? _tap.CapturedSeconds : 0.0;
            _tap?.ResetWindow();
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            int samples = 0;
            double nativeSum = 0.0, nativeMax = 0.0;
            double[] busSum = new double[5];
            double[] busMax = new double[5];
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                float nativeOut = game.MovieState().output_level;
                nativeSum += nativeOut;
                if (nativeOut > nativeMax) nativeMax = nativeOut;
                var buses = game.State.AudioBusLevelOut;
                if (buses != null)
                {
                    int n = Math.Min(5, buses.Length);
                    for (int b = 0; b < n; b++)
                    {
                        double v = buses[b];
                        busSum[b] += v;
                        if (v > busMax[b]) busMax[b] = v;
                    }
                }
                samples++;
                yield return null;
            }
            double t1 = _tap != null ? _tap.CapturedSeconds : 0.0;
            int denom = Math.Max(1, samples);
            stats.MeanNativeOut = nativeSum / denom;
            stats.MaxNativeOut = nativeMax;
            stats.ListenerRms = _tap?.WindowRms ?? 0.0;
            for (int b = 0; b < 5; b++)
            {
                stats.MeanBus[b] = busSum[b] / denom;
                stats.MaxBus[b] = busMax[b];
            }
            Debug.Log(F(
                "ffx esc-music: phase={0} wav={1:F2}..{2:F2}s n={3} nativeOut={4:F5}(max {5:F5}) listener={6:F5} "
                + "music={7:F5}(max {8:F5}) ambience={9:F5}(max {10:F5}) voice={11:F5}(max {12:F5}) effects={13:F5}(max {14:F5}) movie={15:F5}(max {16:F5})",
                phase, t0, t1, samples, stats.MeanNativeOut, stats.MaxNativeOut, stats.ListenerRms,
                stats.MeanBus[0], stats.MaxBus[0], stats.MeanBus[1], stats.MaxBus[1],
                stats.MeanBus[2], stats.MaxBus[2], stats.MeanBus[3], stats.MaxBus[3],
                stats.MeanBus[4], stats.MaxBus[4]));
        }

        private static void SaveScreenshot(string rawPath)
        {
            string path = Path.IsPathRooted(rawPath) ? rawPath : Path.Combine(Paths.Data, rawPath);
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Debug.Log($"ffx esc-music: saved screenshot {path} ({tex.width}x{tex.height})");
            }
            finally
            {
                Destroy(tex);
            }
        }

        private static int BusIndex(string? name) => name?.Trim().ToLowerInvariant() switch
        {
            "music" => 0,
            "ambience" => 1,
            "voice" => 2,
            "effects" or "sfx" => 3,
            "movie" => 4,
            _ => -1,
        };

        private static string F(string fmt, params object[] args) =>
            string.Format(CultureInfo.InvariantCulture, fmt, args);

        private void Finish(bool pass, string detail)
        {
            Debug.Log($"ffx esc-music: {(pass ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private sealed class WindowStats
        {
            public double MeanNativeOut, MaxNativeOut, ListenerRms;
            public readonly double[] MeanBus = new double[5];
            public readonly double[] MaxBus = new double[5];
        }

        private sealed class CaptureTap : MonoBehaviour
        {
            private readonly object _lock = new();
            private double _winSum;
            private long _winSamples;
            private bool _record;
            private int _sampleRate = 48000;
            private int _channels = 2;
            private readonly List<float> _pcm = new();
            private const int MaxRecordSamples = 48000 * 2 * 60; // cap at 60 s stereo

            public int SampleRate => _sampleRate;
            public double CapturedSeconds
            {
                get { lock (_lock) return _sampleRate > 0 && _channels > 0 ? (double)_pcm.Count / (_sampleRate * _channels) : 0.0; }
            }

            public void BeginCapture(bool record, int sampleRate)
            {
                lock (_lock)
                {
                    _record = record;
                    _sampleRate = sampleRate > 0 ? sampleRate : 48000;
                    _pcm.Clear();
                }
            }

            public void ResetWindow() { lock (_lock) { _winSum = 0; _winSamples = 0; } }

            public double WindowRms
            {
                get { lock (_lock) return _winSamples == 0 ? 0.0 : Math.Sqrt(_winSum / _winSamples); }
            }

            private void OnAudioFilterRead(float[] data, int channels)
            {
                double sum = 0;
                for (int i = 0; i < data.Length; i++) sum += data[i] * data[i];
                lock (_lock)
                {
                    _winSum += sum;
                    _winSamples += data.Length;
                    if (_record && _pcm.Count + data.Length <= MaxRecordSamples)
                    {
                        _channels = Math.Max(1, channels);
                        for (int i = 0; i < data.Length; i++) _pcm.Add(data[i]);
                    }
                }
            }

            public void WriteWav(string path)
            {
                float[] copy;
                int rate, ch;
                lock (_lock)
                {
                    _record = false;
                    copy = _pcm.ToArray();
                    rate = _sampleRate;
                    ch = _channels;
                }
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                int dataBytes = copy.Length * 2;
                using var fs = File.Create(path);
                using var bw = new BinaryWriter(fs);
                bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                bw.Write(36 + dataBytes);
                bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)ch);
                bw.Write(rate);
                bw.Write(rate * ch * 2);
                bw.Write((short)(ch * 2));
                bw.Write((short)16);
                bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                bw.Write(dataBytes);
                for (int i = 0; i < copy.Length; i++)
                {
                    float s = Mathf.Clamp(copy[i], -1f, 1f);
                    bw.Write((short)Mathf.RoundToInt(s * 32767f));
                }
            }
        }
    }
}
