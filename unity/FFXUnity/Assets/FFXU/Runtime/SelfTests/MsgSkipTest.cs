// FFXU (lane B98, msg-skip): live probe and verification for unvoiced message dismiss timing,
// 60 fps clip capture, and 50 ms double-press safety across two consecutive lines.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.UI;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-msg-skip --language=en --assume-focus [--msg-skip-warp=MAP,ENT] --msg-skip-worker=W
    /// [--msg-skip-talks=N] [--msg-skip-first-ms=MS] [--msg-skip-press-ms=MS] [--msg-skip-hold-ms=MS]
    /// [--msg-skip-double-ms=MS] [--msg-skip-double-talk=K] [--msg-skip-clip=DIR]</c>:
    /// boots a save, optionally warps to <c>MAP,ENT</c>, triggers talk on worker <c>W</c>, taps Confirm at the
    /// configured cadence, and logs exact open-to-close wall time and game updates for each line. When
    /// <c>--msg-skip-double-ms=50</c> is set for talk <c>K</c> (a talk opening two consecutive lines, e.g.
    /// <c>--devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50</c>, Luca <c>lchb18</c>
    /// worker 12), sends two Confirm presses once Line 1 is dismissable and asserts
    /// that Line 1 closes while Line 2 stays open for at least 0.6 s before a third press closes it cleanly.
    /// Since lane B311 each press is held for <see cref="DoublePressHoldUpdates"/> game updates and released for
    /// two, so <c>--msg-skip-double-ms</c> is only the least wait before Press 2 is queued: the two rising edges
    /// reach the game at least four updates apart (~133 ms at ×1), never merged.
    /// </summary>
    internal sealed class MsgSkipTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;
        internal const int DoublePressHoldUpdates = 2;
        private const double StallSeconds = 12.0;
        private const double DialogueMaxSeconds = 25.0;
        private const double DoubleHoldCheckSeconds = 0.60;
        private const int ClipFps = 60, MaxClipFrames = 900;

        /// <summary>
        /// Lane B311: update-paced double-press driver for <c>--msg-skip-double-ms</c>. Each press is held for
        /// <see cref="DoublePressHoldUpdates"/> game updates via <see cref="GameInput.TapUpdates"/> (with its
        /// 2-update release gap), and Press 2 waits until Press 1's rising edge has reached the game before queuing,
        /// so a slow frame can never drop a press or merge both into one rising edge.
        /// </summary>
        internal struct DoublePressState
        {
            public int Step;
            public int PressesSentBefore;
            public double NextPressAt;
            public double SecondEdgeAt;

            public void Reset(double firstPressAt)
            {
                Step = 0;
                PressesSentBefore = 0;
                NextPressAt = firstPressAt;
                SecondEdgeAt = -1.0;
            }

            public int SentDelta(int pressesSent) => pressesSent - PressesSentBefore;

            /// <summary>
            /// Advances the double-press state machine. Returns <c>1</c> to queue Press 1, <c>2</c> to queue Press 2,
            /// or <c>0</c> otherwise. Sets <see cref="SecondEdgeAt"/> and <paramref name="secondEdgeJustSent"/> once
            /// two distinct Confirm rising edges have reached the game.
            /// </summary>
            public int StepFrame(double now, double gapSeconds, int pressesSent, out bool secondEdgeJustSent)
            {
                secondEdgeJustSent = false;
                if (Step == 0 && now >= NextPressAt)
                {
                    Step = 1;
                    PressesSentBefore = pressesSent;
                    NextPressAt = now + gapSeconds;
                    return 1;
                }
                if (Step == 1 && now >= NextPressAt && SentDelta(pressesSent) >= 1)
                {
                    Step = 2;
                    return 2;
                }
                if (Step == 2 && SentDelta(pressesSent) >= 2)
                {
                    Step = 3;
                    SecondEdgeAt = now;
                    secondEdgeJustSent = true;
                }
                return 0;
            }
        }

        private enum Phase { WaitReady, WaitWarp, TriggerTalk, WaitOpen, InDialogue, DoubleVerify, PostClose, Done }
        private Phase _phase = Phase.WaitReady;
        private readonly SelfTestProgress _stall = new("MsgSkip");

        private int _warpMap = -1, _warpEntrance;
        private int _worker = -1, _talks = 1, _talkIndex;
        private double _firstPressMs = 50.0, _pressIntervalMs = 50.0;
        private double _doubleGapMs = -1.0;
        private int _doubleTalk = 1;
        private double _holdSeconds = 0.025;
        private double _phaseAt, _openAt, _nextPressAt, _closeAt, _bootDeadline, _secondPressAt;
        private uint _openUpdate, _closeUpdate, _lastUpdate;
        private int _presses, _closedWindows;
        private DoublePressState _doublePress;
        private bool _loggedPreview, _sawLine2Open, _sentLine2Close;
        private byte[] _line1Raw = Array.Empty<byte>();
        private string? _clipDir;
        private int _clipFrame, _clipPending;
        private bool _clipActive;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-msg-skip"))
                new GameObject("MsgSkip self-test").AddComponent<MsgSkipTest>();
        }

        private void Start()
        {
            if (GameSettings.Arg("msg-skip-warp") is { Length: > 0 } warp)
            {
                var parts = warp.Split(',');
                if (parts.Length >= 1 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
                    _warpMap = m;
                if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int e))
                    _warpEntrance = e;
            }
            _worker = GameSettings.Int("msg-skip-worker", -1);
            _talks = Math.Max(1, GameSettings.Int("msg-skip-talks", 1));
            _firstPressMs = ParseDouble("msg-skip-first-ms", 50.0);
            _pressIntervalMs = ParseDouble("msg-skip-press-ms", 50.0);
            _doubleGapMs = ParseDouble("msg-skip-double-ms", -1.0);
            _doubleTalk = Math.Max(1, GameSettings.Int("msg-skip-double-talk", 1));
            _holdSeconds = Math.Clamp(ParseDouble("msg-skip-hold-ms", 25.0) / 1000.0, 0.010, 0.100);
            if (GameSettings.Arg("msg-skip-clip") is { Length: > 0 } dir)
            {
                _clipDir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
                Directory.CreateDirectory(_clipDir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = ClipFps;
                StartCoroutine(CaptureClip());
            }
            double now = Time.realtimeSinceStartupAsDouble;
            _bootDeadline = now + 150.0;
            _phaseAt = now;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx msg-skip-test: start warp={0},{1} worker={2} talks={3} firstMs={4:F0} pressMs={5:F0} holdMs={6:F0} doubleMs={7:F0} doubleTalk={8} mode={9} clip={10}",
                _warpMap, _warpEntrance, _worker, _talks, _firstPressMs, _pressIntervalMs, _holdSeconds * 1000.0,
                _doubleGapMs, _doubleTalk, MessageSkip.Label(MessageSkip.Active), _clipDir ?? "none"));
        }

        private static double ParseDouble(string name, double fallback) =>
            GameSettings.Arg(name) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                ? v : fallback;

        private static bool HasOpenMessage(Snapshot s, out Message? found)
        {
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State is 1 or 2 && m.Text.Length > 0)
                {
                    found = m;
                    return true;
                }
            }
            found = null;
            return false;
        }

        private static bool SameText(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b.AsSpan());

        private static string CleanPreview(string raw)
        {
            string s = raw.Replace('\n', ' ').Replace('\r', ' ');
            return s.Length > 90 ? s.Substring(0, 90) : s;
        }

        private bool IsDoubleTalkActive => _doubleGapMs >= 0.0 && (_talkIndex + 1) == _doubleTalk;

        private void LateUpdate()
        {
            if (_phase == Phase.Done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s)
            {
                if (now > _bootDeadline) Finish(false, "boot/load timed out");
                return;
            }
            if (s.Update != _lastUpdate) _lastUpdate = s.Update;

            double stallLimit = _phase switch
            {
                Phase.WaitReady => 150,
                Phase.WaitWarp => 60,
                Phase.TriggerTalk => 10,
                Phase.WaitOpen => 10,
                Phase.InDialogue => 120,
                Phase.DoubleVerify => 30,
                Phase.PostClose => 30,
                _ => 0,
            };
            if (stallLimit > 0 && _stall.Check(now, (int)_phase, 0, stallLimit, $"the msg-skip {_phase} step to finish"))
            { Finish(false, _stall.Message); return; }

            switch (_phase)
            {
                case Phase.WaitReady:
                    if (now > _bootDeadline) { Finish(false, $"never reached player control (map={s.World.Map} level={s.World.Level} pc={s.World.PlayerControl})"); return; }
                    if (!s.World.PlayerControl || s.World.Fading || s.World.Battle || s.World.Map == 0x17) return;
                    if (_warpMap >= 0 && s.World.Map != _warpMap)
                    {
                        if (game.MapJumpRefusal(_warpMap, _warpEntrance) != null) return;
                        Debug.Log($"ffx msg-skip-test: loaded map={s.World.Map} ({s.World.Level}) story={s.World.Story}; warping to map={_warpMap} ent={_warpEntrance}");
                        if (!game.RequestMapJump(_warpMap, _warpEntrance))
                        {
                            Finish(false, $"RequestMapJump({_warpMap},{_warpEntrance}) refused: {game.LastError}");
                            return;
                        }
                        _phase = Phase.WaitWarp;
                        _phaseAt = now;
                        return;
                    }
                    Debug.Log($"ffx msg-skip-test: ready map={s.World.Map} ({s.World.Level}) story={s.World.Story} upd={s.Update} speed={game.Speed:F2} mode={MessageSkip.Label(MessageSkip.Active)}");
                    _phase = Phase.TriggerTalk;
                    _phaseAt = now;
                    return;

                case Phase.WaitWarp:
                    if (now - _phaseAt > 30.0) { Finish(false, $"warp to {_warpMap} timed out (at map={s.World.Map})"); return; }
                    if (!WarpWait.IsReady(host, _warpMap, requireControl: true) || s.World.Fading) return;
                    Debug.Log($"ffx msg-skip-test: arrived map={s.World.Map} ({s.World.Level}) story={s.World.Story} upd={s.Update} speed={game.Speed:F2} mode={MessageSkip.Label(MessageSkip.Active)}");
                    _phase = Phase.TriggerTalk;
                    _phaseAt = now;
                    return;

                case Phase.TriggerTalk:
                    if (now - _phaseAt > StallSeconds) { Finish(false, $"stalled waiting to trigger talk {_talkIndex + 1}"); return; }
                    if (!s.World.PlayerControl || s.World.Fading || HasOpenMessage(s, out _)) return;
                    if (_clipDir != null && now - _phaseAt >= 0.15) _clipActive = true;
                    if (now - _phaseAt < 0.35) return; // settle briefly on the map / between talks
                    if (_worker < 0) { Finish(false, "missing --msg-skip-worker=W"); return; }
                    if (!game.PickupTestTalk(_worker))
                    {
                        Finish(false, $"PickupTestTalk({_worker}) failed");
                        return;
                    }
                    Debug.Log($"ffx msg-skip-test: talk {_talkIndex + 1}/{_talks} requested worker={_worker} upd={s.Update} t={now:F3}");
                    _phase = Phase.WaitOpen;
                    _phaseAt = now;
                    return;

                case Phase.WaitOpen:
                    if (now - _phaseAt > StallSeconds) { Finish(false, $"message did not open after talk {_talkIndex + 1} (worker={_worker})"); return; }
                    if (!HasOpenMessage(s, out var opened) || opened == null) return;
                    _openAt = now;
                    _openUpdate = s.Update;
                    _presses = 0;
                    _loggedPreview = false;
                    _sawLine2Open = false;
                    _sentLine2Close = false;
                    _line1Raw = (byte[])opened.Text.Clone();
                    _nextPressAt = now + _firstPressMs / 1000.0;
                    _doublePress.Reset(_nextPressAt);
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx msg-skip-test: OPEN talk={0} w={1} st={2} mode=0x{3:x} flags=0x{4:x} upd={5} t={6:F4}",
                        _talkIndex + 1, opened.Window, opened.State, opened.Mode, opened.Flags, s.Update, now));
                    _phase = Phase.InDialogue;
                    _phaseAt = now;
                    return;

                case Phase.InDialogue:
                    if (now - _openAt > DialogueMaxSeconds) { Finish(false, $"dialogue talk={_talkIndex + 1} never closed after {DialogueMaxSeconds:F0}s"); return; }
                    if (!_loggedPreview && Ui.Instance?.Messages.Body is { Length: > 0 } body)
                    {
                        _loggedPreview = true;
                        Debug.Log($"ffx msg-skip-test: PREVIEW talk={_talkIndex + 1} text=\"{CleanPreview(body)}\"");
                    }
                    if (IsDoubleTalkActive)
                    {
                        int sent = GameInput.PressesSent[ConfirmScan];
                        int queued = _doublePress.StepFrame(now, _doubleGapMs / 1000.0, sent, out _);
                        if (queued == 1)
                        {
                            _presses = 1;
                            // deliberate-retap: the first press of the double press this test is about
                            host.TapUpdates(ConfirmScan, DoublePressHoldUpdates);
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "ffx msg-skip-test: DOUBLE_PRESS 1 at +{0:F1}ms holdUpd={1} upd={2} sent={3}",
                                (now - _openAt) * 1000.0, DoublePressHoldUpdates, s.Update, _doublePress.PressesSentBefore));
                        }
                        else if (queued == 2)
                        {
                            _presses = 2;
                            _secondPressAt = now;
                            // deliberate-retap: the second press of that double press, timed by the game's read of the first
                            host.TapUpdates(ConfirmScan, DoublePressHoldUpdates);
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "ffx msg-skip-test: DOUBLE_PRESS 2 at +{0:F1}ms (gap={1:F1}ms holdUpd={2}) upd={3} sent={4}",
                                (now - _openAt) * 1000.0, _doubleGapMs, DoublePressHoldUpdates, s.Update, sent));
                            _phase = Phase.DoubleVerify;
                            _phaseAt = now;
                        }
                        return;
                    }
                    if (!HasOpenMessage(s, out var cur) || cur == null)
                    {
                        _closeAt = now;
                        _closeUpdate = s.Update;
                        _closedWindows++;
                        double elapsedMs = (_closeAt - _openAt) * 1000.0;
                        uint elapsedUpd = unchecked(_closeUpdate - _openUpdate);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx msg-skip-test: CLOSED talk={0} openUpd={1} closeUpd={2} deltaUpd={3} elapsedMs={4:F1} presses={5} speed={6:F2} mode={7}",
                            _talkIndex + 1, _openUpdate, _closeUpdate, elapsedUpd, elapsedMs, _presses, game.Speed, MessageSkip.Label(MessageSkip.Active)));
                        _phase = Phase.PostClose;
                        _phaseAt = now;
                        return;
                    }
                    if (now >= _nextPressAt)
                    {
                        _presses++;
                        host.Tap(ConfirmScan, _holdSeconds);
                        _nextPressAt = now + _pressIntervalMs / 1000.0;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx msg-skip-test: PRESS #{0} at +{1:F1}ms upd={2} w={3} st={4} mode=0x{5:x}",
                            _presses, (now - _openAt) * 1000.0, s.Update, cur.Window, cur.State, cur.Mode));
                    }
                    return;

                case Phase.DoubleVerify:
                    if (now - _phaseAt > DialogueMaxSeconds) { Finish(false, "double-press verification timed out"); return; }
                    int sentNow = GameInput.PressesSent[ConfirmScan];
                    _doublePress.StepFrame(now, _doubleGapMs / 1000.0, sentNow, out bool edge2JustSent);
                    if (edge2JustSent)
                    {
                        _secondPressAt = _doublePress.SecondEdgeAt;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx msg-skip-test: DOUBLE_PRESS 2 sent at +{0:F1}ms upd={1} delta={2}",
                            (now - _openAt) * 1000.0, s.Update, _doublePress.SentDelta(sentNow)));
                    }
                    bool hasMsg = HasOpenMessage(s, out var curMsg) && curMsg != null;
                    if (!_sawLine2Open)
                    {
                        // Wait for Line 1 to close and Line 2 (different text) to appear.
                        if (hasMsg && !SameText(curMsg!.Text, _line1Raw))
                        {
                            _sawLine2Open = true;
                            string p2 = Ui.Instance?.Messages.Body is { Length: > 0 } b2 ? CleanPreview(b2) : "";
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "ffx msg-skip-test: DOUBLE_LINE2_OPEN at +{0:F1}ms after press 2 upd={1} text=\"{2}\"",
                                (now - _secondPressAt) * 1000.0, s.Update, p2));
                        }
                        else if (now - _phaseAt > 4.0)
                        {
                            Finish(false, $"double-press failed: Line 2 never appeared (hasMsg={hasMsg}, sameAsLine1={(hasMsg && SameText(curMsg!.Text, _line1Raw))})");
                            return;
                        }
                        return;
                    }
                    if (!_sentLine2Close)
                    {
                        if (!hasMsg)
                        {
                            Finish(false, $"double-press failed: Line 2 closed prematurely at +{(now - _secondPressAt) * 1000.0:F1}ms after the second press");
                            return;
                        }
                        if (_doublePress.Step < 3)
                        {
                            if (now - _phaseAt > 2.0)
                            {
                                int sentDelta = _doublePress.SentDelta(sentNow);
                                Finish(false, $"double-press failed: only {sentDelta} distinct Confirm rising edge(s) reached the game (expected >= 2)");
                                return;
                            }
                            return;
                        }
                        if (now - _secondPressAt >= DoubleHoldCheckSeconds)
                        {
                            int sentDelta = _doublePress.SentDelta(sentNow);
                            if (sentDelta < 2)
                            {
                                Finish(false, $"double-press failed: only {sentDelta} distinct Confirm rising edge(s) reached the game (expected >= 2)");
                                return;
                            }
                            _sentLine2Close = true;
                            _nextPressAt = now;
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "ffx msg-skip-test: DOUBLE_PRESS_HELD Line 2 stayed open for {0:F0}ms after press 2 ({1} distinct Confirm edges sent); dismissing Line 2",
                                (now - _secondPressAt) * 1000.0, sentDelta));
                        }
                        return;
                    }
                    if (!hasMsg)
                    {
                        _closedWindows++;
                        Debug.Log($"ffx msg-skip-test: DOUBLE_LINE2_CLOSED cleanly at upd={s.Update}");
                        _phase = Phase.PostClose;
                        _phaseAt = now;
                        return;
                    }
                    if (now >= _nextPressAt && SelfTestInput.TapIfIdle(host, ConfirmScan, DoublePressHoldUpdates))
                    {
                        _presses++;
                        _nextPressAt = now + 0.25;
                    }
                    return;

                case Phase.PostClose:
                    if (now - _phaseAt < 0.55) return;
                    _talkIndex++;
                    if (_talkIndex < _talks)
                    {
                        _phase = Phase.TriggerTalk;
                        _phaseAt = now;
                        return;
                    }
                    _clipActive = false;
                    Finish(true, $"completed {_closedWindows}/{_talks} talk(s) on map={s.World.Map} worker={_worker}");
                    return;
            }
        }

        private IEnumerator CaptureClip()
        {
            var end = new WaitForEndOfFrame();
            while (_phase != Phase.Done)
            {
                yield return end;
                if (!_clipActive || _clipFrame >= MaxClipFrames || System.Threading.Volatile.Read(ref _clipPending) > 24) continue;
                int frame = _clipFrame++;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_clipDir!, $"{frame:0000}.jpg");
                int w = rt.width, h = rt.height;
                System.Threading.Interlocked.Increment(ref _clipPending);
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _clipPending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        NativeArray<byte> jpg = default;
                        try
                        {
                            jpg = ImageConversion.EncodeNativeArrayToJPG(
                                data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                        }
                        finally
                        {
                            if (jpg.IsCreated) jpg.Dispose();
                            data.Dispose();
                            System.Threading.Interlocked.Decrement(ref _clipPending);
                        }
                    });
                });
            }
        }

        private void Finish(bool ok, string detail)
        {
            if (_phase == Phase.Done) return;
            _phase = Phase.Done;
            _clipActive = false;
            string line = $"ffx selftest: msg-skip {(ok ? "PASS" : "FAIL")}: {detail} (clipFrames={_clipFrame})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(QuitSoon(ok));
        }

        private IEnumerator QuitSoon(bool ok)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 5.0;
            while (System.Threading.Volatile.Read(ref _clipPending) > 0 && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            yield return new WaitForSecondsRealtime(0.5f);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
