// FFXU (lane B95, load-hold): trace room load order, measure load times, and capture 60 fps reveal clips.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Api;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-load-hold</c>: traces room transitions with wall time, game update, game time, event frame,
    /// camera, messages, classic import/read/instantiate stages, loading screen / curtain / fade state, and audio
    /// progress. Optional flags:
    /// <list type="bullet">
    /// <item><c>--load-hold-target=/map/ptkl/ptkl01/</c>: target level to observe through reveal (default <c>/map/ptkl/ptkl01/</c>).</item>
    /// <item><c>--load-hold-target-map=43</c>: map number whose entry begins clip capture (default 43 for Kilika dock).</item>
    /// <item><c>--load-hold-after-s=4</c>: seconds to keep running/capturing after the target room is shown and screen lifted.</item>
    /// <item><c>--load-hold-clip=DIR</c>: captures every rendered frame at 60 fps into DIR (relative to <c>Paths.Data</c>).</item>
    /// <item><c>--load-hold-devsaves=7,33</c>: sequentially requests developer saves and logs cold/warm time to first frame.</item>
    /// <item><c>--load-hold-max-event-frame=N</c>: if &gt;= 0, fails when the target room's first shown frame has EventFrame &gt; N.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(250)]
    internal sealed class LoadHoldTest : MonoBehaviour
    {
        private string _targetLevel = "/map/ptkl/ptkl01/";
        private int _targetMap = 43;
        private double _afterSeconds = 4.0;
        private string? _clipDir;
        private int[] _devsaves = Array.Empty<int>();
        private int _maxEventFrame = -1;
        private double _deadline;
        private bool _done;
        private bool _started;
        private int _devsaveActive;
        private readonly SelfTestProgress _stall = new("LoadHold");

        // Edge-detection state for tracing
        private int _lastMap = -1;
        private string _lastLevel = "", _lastEvent = "", _lastMapLevel = "";
        private bool _lastMapChange, _lastSceneLoading, _lastMapLoading, _lastAssetsLoading, _lastPlayerControl, _lastFading;
        private uint _lastCharsLoading;
        private bool _lastLoadingShown, _lastLoadingFull, _lastOpeningCurtain, _lastGamePaused, _lastAudioPaused;
        private int _lastMessages = -1;
        private float _lastFadeAlpha = -1f;
        private bool _sawEventFrameInLevel;
        private bool _sawCamInLevel;
        private Vector3 _lastCamOrigin;
        private float _lastCamFov;
        private string _lastInstantiateReady = "";
        private double _targetEnterAt = -1;
        private double _targetShownAt = -1;
        private double _targetLiftedAt = -1;
        private uint _targetRevealEventFrame;
        private long _targetEnterAudioPulled = -1;
        private long _targetShownAudioPulled = -1;

        // 60 fps clip capture
        private bool _capturing;
        private int _clipFrames;
        private const int MaxClipFrames = 900; // 15s @ 60 fps cap
        private RenderTexture? _rt;
        private readonly ConcurrentQueue<(string Path, byte[] Pixels, int Width, int Height)> _queue = new();
        private readonly AutoResetEvent _wake = new(false);
        private Thread? _encoder;
        private volatile bool _stopEncoder;
        private int _pendingEncodes;
        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
        private readonly StringBuilder _clipCsv = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-load-hold") || GameHost.Instance == null) return;
            new GameObject("Load hold check").AddComponent<LoadHoldTest>();
        }

        private void Awake()
        {
            _targetLevel = GameSettings.Arg("load-hold-target") ?? "/map/ptkl/ptkl01/";
            _targetMap = GameSettings.Int("load-hold-target-map", _targetLevel == "/map/ptkl/ptkl01/" ? 43 : -1);
            if (double.TryParse(GameSettings.Arg("load-hold-after-s"), NumberStyles.Float, CultureInfo.InvariantCulture, out double after) && after >= 0)
                _afterSeconds = after;
            if (GameSettings.Arg("load-hold-clip") is { Length: > 0 } clip)
                _clipDir = Path.GetFullPath(Path.Combine(Paths.Data, clip));
            _maxEventFrame = GameSettings.Int("load-hold-max-event-frame", -1);
            if (GameSettings.Arg("load-hold-devsaves") is { Length: > 0 } list)
            {
                var parsed = new List<int>();
                foreach (var part in list.Split(','))
                    if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0)
                        parsed.Add(n);
                _devsaves = parsed.ToArray();
            }
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            ClassicLibrary.MapTrace = OnMapTrace;
            if (_clipDir != null)
            {
                Directory.CreateDirectory(_clipDir);
                _clipCsv.AppendLine("clip_frame,t_s,unity_frame,update,game_time,map,level,event_frame,map_shown,loading_shown,loading_full,opening_curtain,fade_alpha,paused,audio_paused,audio_pulled");
                _encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "ffxu-loadhold-encode" };
                _encoder.Start();
            }
        }

        private void OnMapTrace(string stage, string level, string detail)
        {
            if (stage == "instantiate-ready")
            {
                if (_lastInstantiateReady == level) return;
                _lastInstantiateReady = level;
            }
            else if (stage == "instantiate-start")
            {
                _lastInstantiateReady = "";
            }
            var host = GameHost.Instance;
            var s = host?.View.Current;
            double now = Time.realtimeSinceStartupAsDouble;
            long u = s != null ? s.Update : -1;
            double gt = s != null ? s.GameTime : 0;
            uint ef = s != null ? s.World.EventFrame : 0;
            Debug.Log(FormattableString.Invariant(
                $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={u} gt={gt:F3}s ef={ef} stage={stage} level={level}{(detail.Length > 0 ? " " + detail : "")}"));
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= _deadline)
            {
                Finish(false, $"timed out (level={_lastLevel}, shown={_lastMapLevel}, target={_targetLevel})");
                return;
            }
            var host = GameHost.Instance;
            if (host == null || !host.Started) return;
            if (!_started && _devsaves.Length > 0)
            {
                _started = true;
                StartCoroutine(RunDevSaves(host));
            }
            var s = host.View.Current;
            var world = StateView3D.Instance;
            if (s == null || world == null) return;

            string step;
            long motion = 0;
            double limit = 0;
            string waiting;
            if (_devsaves.Length > 0)
            {
                step = $"load-hold devsave {_devsaveActive}";
                waiting = "the requested developer save to show its room";
                limit = SelfTestProgress.BootStallSeconds;
            }
            else if (_targetShownAt < 0)
            {
                step = "load-hold target load";
                waiting = $"the target room {_targetLevel} to load and show";
                limit = 60;
            }
            else
            {
                step = "load-hold target reveal";
                motion = s.Update;
                waiting = "the loading screen to lift and the target to settle";
            }
            bool stalled = limit > 0
                ? _stall.Check(now, step, motion, limit, waiting)
                : _stall.Check(now, step, motion, waiting);
            if (stalled) { Finish(false, _stall.Message); return; }

            var w = s.World;
            string mapLevel = world.MapLevel;
            bool loadingShown = LoadingScreen.Instance is { Shown: true };
            bool loadingFull = LoadingScreen.Instance is { FullyShown: true };
            bool openingCurtain = IsOpeningCurtainShown();
            bool gamePaused = host.Game?.IsPaused ?? false;
            bool audioPaused = AudioPause.Held;
            float fadeAlpha = 0f;
            if (EffectsRuntime.Instance is { } fx)
                fadeAlpha = Mathf.Max(fx.Fade.OverlayBlackAlpha, fx.Fade.Visible ? fx.Fade.Colour.a : 0f);

            bool levelChanged = w.Level != _lastLevel;
            if (levelChanged)
            {
                _sawEventFrameInLevel = false;
                _sawCamInLevel = false;
            }

            if (w.Map != _lastMap || levelChanged || w.Event != _lastEvent
                || w.MapChange != _lastMapChange || w.SceneLoading != _lastSceneLoading
                || w.MapLoading != _lastMapLoading || w.CharactersLoading != _lastCharsLoading
                || w.AssetsLoading != _lastAssetsLoading || w.PlayerControl != _lastPlayerControl
                || w.Fading != _lastFading)
            {
                Debug.Log(FormattableString.Invariant(
                    $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} world map={w.Map} prev={w.PreviousMap} level={w.Level} ev={w.Event} chg={(w.MapChange ? 1 : 0)} scn={(w.SceneLoading ? 1 : 0)} ml={(w.MapLoading ? 1 : 0)} chr={w.CharactersLoading} ast={(w.AssetsLoading ? 1 : 0)} ctrl={(w.PlayerControl ? 1 : 0)} fade={(w.Fading ? 1 : 0)} shown={mapLevel} audioPulled={host.AudioFrames}"));
                _lastMap = w.Map; _lastLevel = w.Level; _lastEvent = w.Event;
                _lastMapChange = w.MapChange; _lastSceneLoading = w.SceneLoading;
                _lastMapLoading = w.MapLoading; _lastCharsLoading = w.CharactersLoading;
                _lastAssetsLoading = w.AssetsLoading; _lastPlayerControl = w.PlayerControl;
                _lastFading = w.Fading;

                if (_devsaves.Length == 0 && _targetEnterAt < 0
                    && (w.Level == _targetLevel || (_targetMap >= 0 && w.Map == _targetMap)))
                {
                    _targetEnterAt = now;
                    _targetEnterAudioPulled = host.AudioFrames;
                    LogAudioState(host, "target-enter", now, s);
                    if (_clipDir != null && !_capturing) StartClip();
                }
            }

            if (!_sawEventFrameInLevel && w.EventFrame > 0 && MapPrefetch.IsMapLevel(w.Level))
            {
                _sawEventFrameInLevel = true;
                Debug.Log(FormattableString.Invariant(
                    $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} cutscene-start level={w.Level} shown={mapLevel} loadingShown={(loadingShown ? 1 : 0)} opening={(openingCurtain ? 1 : 0)} audioPulled={host.AudioFrames}"));
            }

            if (MapPrefetch.IsMapLevel(w.Level) && host.View.Camera() is { } cam)
            {
                if (!_sawCamInLevel)
                {
                    _sawCamInLevel = true;
                    _lastCamOrigin = cam.Transform.Origin;
                    _lastCamFov = cam.FovY;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} camera-first level={w.Level} eye=({cam.Transform.Origin.x:F1},{cam.Transform.Origin.y:F1},{cam.Transform.Origin.z:F1}) fov={cam.FovY * Mathf.Rad2Deg:F1} shown={mapLevel}"));
                }
                else if (Vector3.Distance(cam.Transform.Origin, _lastCamOrigin) > 5f || Mathf.Abs(cam.FovY - _lastCamFov) > 0.05f)
                {
                    _lastCamOrigin = cam.Transform.Origin;
                    _lastCamFov = cam.FovY;
                    if (w.Level == _targetLevel && mapLevel != _targetLevel)
                    {
                        Debug.Log(FormattableString.Invariant(
                            $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} camera-moved-under-cover level={w.Level} eye=({cam.Transform.Origin.x:F1},{cam.Transform.Origin.y:F1},{cam.Transform.Origin.z:F1}) fov={cam.FovY * Mathf.Rad2Deg:F1}"));
                    }
                }
            }

            if (s.Messages.Count != _lastMessages)
            {
                _lastMessages = s.Messages.Count;
                Debug.Log(FormattableString.Invariant(
                    $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} messages={s.Messages.Count} level={w.Level} shown={mapLevel}"));
            }

            if (loadingShown != _lastLoadingShown || loadingFull != _lastLoadingFull
                || openingCurtain != _lastOpeningCurtain || gamePaused != _lastGamePaused
                || audioPaused != _lastAudioPaused
                || Math.Abs(fadeAlpha - _lastFadeAlpha) > 0.25f)
            {
                Debug.Log(FormattableString.Invariant(
                    $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} screen loading={(loadingShown ? 1 : 0)} full={(loadingFull ? 1 : 0)} opening={(openingCurtain ? 1 : 0)} fadeA={fadeAlpha:F2} paused={(gamePaused ? 1 : 0)} audioPaused={(audioPaused ? 1 : 0)} level={w.Level} shown={mapLevel}"));
                bool liftedNow = _lastLoadingShown && !loadingShown;
                _lastLoadingShown = loadingShown; _lastLoadingFull = loadingFull;
                _lastOpeningCurtain = openingCurtain; _lastGamePaused = gamePaused;
                _lastAudioPaused = audioPaused; _lastFadeAlpha = fadeAlpha;
                if (liftedNow && mapLevel == _targetLevel && _targetLiftedAt < 0)
                {
                    _targetLiftedAt = now;
                    LogAudioState(host, "screen-lifted", now, s);
                }
            }

            if (mapLevel != _lastMapLevel)
            {
                _lastMapLevel = mapLevel;
                Debug.Log(FormattableString.Invariant(
                    $"ffx load-hold: t={now:F3}s f={Time.frameCount} u={s.Update} gt={s.GameTime:F3}s ef={w.EventFrame} map-shown level={mapLevel} target={w.Level} revealHoldMs={world.RevealHoldMs:F1} loading={(loadingShown ? 1 : 0)} opening={(openingCurtain ? 1 : 0)} audioPulled={host.AudioFrames}"));

                if (_devsaves.Length == 0 && mapLevel == _targetLevel && _targetShownAt < 0)
                {
                    _targetShownAt = now;
                    _targetRevealEventFrame = w.EventFrame;
                    _targetShownAudioPulled = host.AudioFrames;
                    if (!loadingShown) _targetLiftedAt = now;
                    LogAudioState(host, "target-shown", now, s);
                }
            }

            if (_capturing && _clipFrames < MaxClipFrames)
            {
                _clipCsv.AppendLine(FormattableString.Invariant(
                    $"{_clipFrames},{now:F4},{Time.frameCount},{s.Update},{s.GameTime:F4},{w.Map},{w.Level},{w.EventFrame},{(mapLevel == w.Level ? 1 : 0)},{(loadingShown ? 1 : 0)},{(loadingFull ? 1 : 0)},{(openingCurtain ? 1 : 0)},{fadeAlpha:F3},{(gamePaused ? 1 : 0)},{(audioPaused ? 1 : 0)},{host.AudioFrames}"));
                StartCoroutine(CaptureEndOfFrame(_clipFrames));
                _clipFrames++;
            }

            if (_devsaves.Length == 0 && _targetShownAt >= 0 && !loadingShown && !openingCurtain)
            {
                if (_targetLiftedAt < 0) _targetLiftedAt = now;
                if (now >= _targetLiftedAt + _afterSeconds)
                {
                    double loadSec = _targetEnterAt >= 0 ? _targetShownAt - _targetEnterAt : 0;
                    long audioDelta = _targetEnterAudioPulled >= 0 ? _targetShownAudioPulled - _targetEnterAudioPulled : 0;
                    bool ok = _maxEventFrame < 0 || _targetRevealEventFrame <= (uint)_maxEventFrame;
                    string summary = FormattableString.Invariant(
                        $"target={_targetLevel} load={loadSec:F3}s revealEf={_targetRevealEventFrame} audioDelta={audioDelta} clipFrames={_clipFrames}");
                    Finish(ok, summary);
                }
            }
        }

        private VisualElement? _openingCurtain;

        private bool IsOpeningCurtainShown()
        {
            if (_openingCurtain == null && Ui.Instance != null && Ui.Instance.TryGetComponent<UIDocument>(out var doc))
                _openingCurtain = doc.rootVisualElement?.Q<VisualElement>("opening");
            return _openingCurtain != null && _openingCurtain.style.display.value != DisplayStyle.None;
        }

        private void LogAudioState(GameHost host, string tag, double now, Snapshot s)
        {
            if (host.Game == null) return;
            try
            {
                var st = host.Game.State;
                long voiceMixed = st.AudioBusMixed.Length > 2 ? st.AudioBusMixed[2] : -1;
                Debug.Log(FormattableString.Invariant(
                    $"ffx load-hold: t={now:F3}s u={s.Update} ef={s.World.EventFrame} audio-{tag}: running={(st.AudioRunning ? 1 : 0)} pulled={st.AudioPulled} hostPulled={host.AudioFrames} mixedIn={st.AudioStretchIn} heard={st.AudioHeardFrames:F0} voiceMixed={voiceMixed} underruns={st.AudioUnderruns}"));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ffx load-hold: audio state read failed: {e.Message}");
            }
        }

        private IEnumerator RunDevSaves(GameHost host)
        {
            var world = StateView3D.Instance;
            while (world == null || host.View.Current == null || host.View.Current.Update <= 30)
            {
                world = StateView3D.Instance;
                yield return null;
            }
            var summary = new StringBuilder();
            for (int i = 0; i < _devsaves.Length && !_done; i++)
            {
                int save = _devsaves[i];
                _devsaveActive = save;
                string prevLevel = host.View.Current?.World.Level ?? "";
                int prevMap = host.View.Current?.World.Map ?? -1;
                double asked = Time.realtimeSinceStartupAsDouble;
                if (!host.Game!.RequestDevSave(save))
                {
                    Finish(false, $"devsave {save} refused: {host.Game.LastError}");
                    yield break;
                }
                Debug.Log(FormattableString.Invariant($"ffx load-hold: t={asked:F3}s devsave-request save={save} from={prevLevel}"));
                // Wait for map or level to change (or eventFrame to reset if same room)
                while (!_done && host.View.Current is { } cur && cur.World.Level == prevLevel && cur.World.Map == prevMap && !cur.World.MapChange)
                    yield return null;
                double changed = Time.realtimeSinceStartupAsDouble;
                while (!_done)
                {
                    var cur = host.View.Current;
                    if (cur != null && MapPrefetch.IsMapLevel(cur.World.Level) && cur.World.Level != prevLevel && world!.MapLevel == cur.World.Level)
                        break;
                    yield return null;
                }
                if (_done) yield break;
                double shown = Time.realtimeSinceStartupAsDouble;
                var arrived = host.View.Current!;
                string line = FormattableString.Invariant(
                    $"save={save} level={arrived.World.Level} map={arrived.World.Map} reqToShown={shown - asked:F3}s chgToShown={shown - changed:F3}s ef={arrived.World.EventFrame}");
                Debug.Log("ffx load-hold: devsave-result " + line);
                if (summary.Length > 0) summary.Append("; ");
                summary.Append(line);
                for (double until = Time.realtimeSinceStartupAsDouble + 1.5; Time.realtimeSinceStartupAsDouble < until && !_done;)
                    yield return null;
            }
            if (!_done) Finish(true, summary.ToString());
        }

        private void StartClip()
        {
            _capturing = true;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Debug.Log(FormattableString.Invariant($"ffx load-hold: t={Time.realtimeSinceStartupAsDouble:F3}s clip-start dir={_clipDir}"));
        }

        private IEnumerator CaptureEndOfFrame(int index)
        {
            yield return new WaitForEndOfFrame();
            if (_clipDir == null) yield break;
            int w = Screen.width, h = Screen.height;
            if (w <= 0 || h <= 0) yield break;
            if (_rt == null || _rt.width != w || _rt.height != h)
            {
                if (_rt != null) { _rt.Release(); Destroy(_rt); }
                _rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_rt);
            string path = Path.Combine(_clipDir, $"{index:0000}.jpg");
            Interlocked.Increment(ref _pendingEncodes);
            AsyncGPUReadback.Request(_rt, 0, TextureFormat.RGBA32, r =>
            {
                if (r.hasError) { Interlocked.Decrement(ref _pendingEncodes); return; }
                _queue.Enqueue((path, r.GetData<byte>().ToArray(), w, h));
                _wake.Set();
            });
        }

        private void EncodeLoop()
        {
            while (!_stopEncoder || !_queue.IsEmpty)
            {
                if (!_queue.TryDequeue(out var p))
                {
                    _wake.WaitOne(100);
                    continue;
                }
                try
                {
                    if (_flip) FlipRows(p.Pixels, p.Width * 4, p.Height);
                    var jpg = ImageConversion.EncodeArrayToJPG(p.Pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)p.Width, (uint)p.Height, 0, 90);
                    File.WriteAllBytes(p.Path, jpg);
                }
                catch (Exception e) { Debug.LogWarning($"ffx load-hold: encode {p.Path}: {e.Message}"); }
                Interlocked.Decrement(ref _pendingEncodes);
            }
        }

        private static void FlipRows(byte[] pixels, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(pixels, top * stride, row, 0, stride);
                Buffer.BlockCopy(pixels, bottom * stride, pixels, top * stride, stride);
                Buffer.BlockCopy(row, 0, pixels, bottom * stride, stride);
            }
        }

        private void Finish(bool pass, string why)
        {
            _done = true;
            _capturing = false;
            StartCoroutine(FlushAndQuit(pass, why));
        }

        private IEnumerator FlushAndQuit(bool pass, string why)
        {
            if (_clipDir != null)
            {
                double waitUntil = Time.realtimeSinceStartupAsDouble + 30;
                while (Volatile.Read(ref _pendingEncodes) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil)
                    yield return null;
                _stopEncoder = true;
                _wake.Set();
                _encoder?.Join(5000);
                try { File.WriteAllText(Path.Combine(_clipDir, "clip-frames.csv"), _clipCsv.ToString()); }
                catch (Exception e) { Debug.LogWarning($"ffx load-hold: csv write failed: {e.Message}"); }
            }
            if (_rt != null) { _rt.Release(); Destroy(_rt); _rt = null; }
            Debug.Log($"ffx load-hold: {(pass ? "PASS" : "FAIL")} ({why})");
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            if (ClassicLibrary.MapTrace != null && ClassicLibrary.MapTrace.Target == this)
                ClassicLibrary.MapTrace = null;
            _stopEncoder = true;
            _wake.Set();
            _encoder?.Join(1000);
            _wake.Dispose();
            if (_rt != null) { _rt.Release(); Destroy(_rt); _rt = null; }
        }
    }
}
