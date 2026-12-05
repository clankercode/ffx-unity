#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;

namespace FFXU.Runtime.UI.Cloister
{
    /// <summary>
    /// Lane B33 live self-check on test-box:
    /// <c>--selftest-cloister=prize|skip|manual|none|probe</c>, optional
    /// <c>--cloister-shots=DIR</c> (panel.png, end.png) and <c>--cloister-clip=DIR</c> (60 fps frames).
    /// Fails promptly if progress stalls (no game updates for 5 s).
    /// </summary>
    internal sealed class CloisterSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5.0;
        private enum Phase { WaitOffer, CapturePanel, WaitSkip, WaitManual, SettleEnd, Done }

        private string _mode = "";
        private string? _shotsDir;
        private FrameClip? _clip;
        private int _clipTail = -1;
        private Phase _phase;
        private double _started, _phaseAt, _lastUpdateAt;
        private uint _lastUpdate;
        private ushort _startRoom, _startStory;
        private byte _startChestBits;
        private int _startItems;
        private bool _sawOffer, _sawChestOpenInTrial, _shotPending;
        private int _settleFrames;
        private bool _finished;
        private CutsceneSkip.PlainMessageConfirmer _introConfirmer;
        private Action<int, int>? _tapConfirm;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-cloister") == null) return;
            new GameObject("Cloister self-check").AddComponent<CloisterSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-cloister") ?? "probe").ToLowerInvariant();
            _tapConfirm = (scan, updates) => GameHost.Instance?.TapUpdates(scan, updates);
            _started = _phaseAt = _lastUpdateAt = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Arg("cloister-shots") is { Length: > 0 } sdir)
            {
                _shotsDir = Path.IsPathRooted(sdir) ? sdir : Path.Combine(Paths.Data, sdir);
                Directory.CreateDirectory(_shotsDir);
            }
            if (GameSettings.Arg("cloister-clip") is { Length: > 0 } cdir)
            {
                string full = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);
                _clip = new FrameClip(full, 1800);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                StartCoroutine(RecordClip());
            }
            Debug.Log($"ffx selftest-cloister: mode={_mode}");
        }

        private IEnumerator RecordClip()
        {
            var end = new WaitForEndOfFrame();
            while (_clipTail != 0)
            {
                yield return end;
                if (_clip == null) break;
                if (Application.targetFrameRate != 60) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
                if (GameHost.Instance?.View.Current is not { } s) continue;
                if (_phase == Phase.WaitOffer && !_sawOffer) continue;
                if (_clipTail > 0) _clipTail--;
                _clip.Frame(s.Update);
            }
        }

        private void LateUpdate()
        {
            if (_finished || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 90))
            {
                Finish(false, $"timed out in phase {_phase}");
                return;
            }
            if (host.StartupPackPending || host.Game is not { } game || host.View.Current is not { } s || s.World.Map == PcMenuRouting.TitleMap || s.World.Map == OpeningView.ProjectLogoMap)
            {
                _phaseAt = _lastUpdateAt = now;
                return;
            }
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _lastUpdateAt = now; }
            else if (now - _lastUpdateAt > StallSeconds)
            {
                Finish(false, $"game stalled at update {s.Update} in phase {_phase}");
                return;
            }

            var cl = ui.Cloister;
            var st = cl.State;

            if (_mode == "probe")
            {
                if (_phase == Phase.SettleEnd)
                {
                    if (--_settleFrames <= 0) Finish(true, "probe ok");
                    return;
                }
                if (now - _phaseAt >= 3.0)
                {
                    var pos = s.Actors.Count > 0 ? s.Actors[0].Position : Vector3.zero;
                    Debug.Log($"ffx selftest-cloister probe: room={st.Room} map={st.Map} story={st.Story} "
                        + $"event={s.World.Event} pos=({pos.x:F1},{pos.y:F1},{pos.z:F1}) trial={st.TrialId}({st.TrialName}) "
                        + $"unfinished={st.Unfinished} hasChest={st.HasChest} chestOpen={st.ChestOpen} chestBits=0x{st.ChestBits:x2} "
                        + $"safe={st.SafeNow} ctrl={st.PlayerControl} offer={cl.OfferVisible} grey1={cl.Choice1Greyed} "
                        + $"items={s.Save.Items.Count}");
                    if (_shotsDir != null)
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "probe.png"));
                    _phase = Phase.SettleEnd;
                    _settleFrames = 4;
                }
                return;
            }

            if (_mode == "none")
            {
                if (cl.OfferVisible) { Finish(false, $"offer unexpectedly shown (room={st.Room}, story={st.Story})"); return; }
                if (now - _phaseAt >= 3.0)
                {
                    Finish(true, $"no offer shown in room {st.Room} (story {st.Story}, unfinished={st.Unfinished})");
                }
                return;
            }

            switch (_phase)
            {
                case Phase.WaitOffer:
                    if (!cl.OfferVisible)
                    {
                        // Confirm entry-cutscene dialogue boxes (e.g. Besaid Cloister's opening line) so control arrives.
                        if (!st.PlayerControl && !CutsceneSkip.HasChoice(s))
                        {
                            uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                            _introConfirmer.Tick(s, hidden, _tapConfirm);
                        }
                        if (now - _phaseAt > 30.0)
                            Finish(false, $"offer did not appear (room={st.Room} map={st.Map} story={st.Story} unfinished={st.Unfinished} ctrl={st.PlayerControl} safe={st.SafeNow})");
                        return;
                    }
                    _sawOffer = true;
                    _startRoom = st.Room;
                    _startStory = st.Story;
                    _startChestBits = st.ChestBits;
                    _startItems = s.Save.Items.Count;
                    Debug.Log($"ffx selftest-cloister: offer visible in {st.TrialName} room={st.Room} story={st.Story} chestBits=0x{st.ChestBits:x2} grey1={cl.Choice1Greyed}");
                    if (_shotsDir != null)
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "panel.png"));
                    _phase = Phase.CapturePanel;
                    _settleFrames = 4;
                    _phaseAt = now;
                    break;

                case Phase.CapturePanel:
                    if (--_settleFrames > 0) return;
                    int choice = _mode switch { "prize" => 0, "skip" => 1, "manual" => 2, _ => -1 };
                    if (choice < 0) { Finish(false, $"unknown mode {_mode}"); return; }
                    if (!cl.PickChoice(choice))
                    {
                        Finish(false, $"PickChoice({choice}) refused (grey1={cl.Choice1Greyed})");
                        return;
                    }
                    _phase = choice == 2 ? Phase.WaitManual : Phase.WaitSkip;
                    _phaseAt = now;
                    break;

                case Phase.WaitManual:
                    if (cl.OfferVisible) { Finish(false, "panel reappeared after manual choice"); return; }
                    if (now - _phaseAt >= 1.5)
                    {
                        if (st.Room != _startRoom || st.Story != _startStory || st.ChestBits != _startChestBits)
                        {
                            Finish(false, $"manual choice changed state: room {_startRoom}->{st.Room} story {_startStory}->{st.Story} bits 0x{_startChestBits:x2}->0x{st.ChestBits:x2}");
                            return;
                        }
                        if (_shotsDir != null && !_shotPending)
                        {
                            ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "end.png"));
                            _shotPending = true;
                        }
                        _phase = Phase.SettleEnd;
                        _settleFrames = 4;
                    }
                    break;

                case Phase.WaitSkip:
                    if (st.Room == _startRoom && st.ChestOpen) _sawChestOpenInTrial = true;
                    if (st.Room != _startRoom && !cl.SkipActive)
                    {
                        Debug.Log($"ffx selftest-cloister: skip ended room {_startRoom}->{st.Room} story {_startStory}->{st.Story} "
                            + $"chestBits 0x{_startChestBits:x2}->0x{st.ChestBits:x2} sawChestOpen={_sawChestOpenInTrial} "
                            + $"result='{cl.LastResult}' speed={game.Speed:F2} items {_startItems}->{s.Save.Items.Count}");
                        if (_shotsDir != null && !_shotPending)
                        {
                            ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "end.png"));
                            _shotPending = true;
                        }
                        if (_clip != null && _clipTail < 0) _clipTail = 60;
                        _phase = Phase.SettleEnd;
                        _settleFrames = 6;
                        _phaseAt = now;
                        return;
                    }
                    if (!cl.SkipActive && now - _phaseAt > 1.5 && st.Room == _startRoom)
                    {
                        Finish(false, $"skip stopped in room {st.Room}: result='{cl.LastResult}' stop={st.StopReason}");
                        return;
                    }
                    if (now - _phaseAt > 45.0)
                    {
                        Finish(false, $"skip timed out in room {st.Room} step={st.StepIndex}/{st.StepCount} state={st.SkipState} story={st.Story} chestOpen={st.ChestOpen}");
                    }
                    break;

                case Phase.SettleEnd:
                    if (_clip != null && (_clipTail > 0 || _clip.Pending > 0)) return;
                    if (--_settleFrames > 0) return;
                    VerifyAndFinish(game, cl, st, s);
                    break;
            }
        }

        private void VerifyAndFinish(FfxGame game, CloisterView cl, CloisterState st, Snapshot s)
        {
            if (_mode == "manual")
            {
                Finish(true, $"manual ok: stayed in room {st.Room} story {st.Story} bits 0x{st.ChestBits:x2} speed {game.Speed:F2}");
                return;
            }
            if (Math.Abs(game.Speed - 1.0) > 1e-4)
            {
                Finish(false, $"speed not restored: {game.Speed:F2}");
                return;
            }
            if (_mode == "prize")
            {
                bool bitChanged = st.ChestBits != _startChestBits && (st.ChestBits & ~_startChestBits) != 0;
                if (!bitChanged && !_sawChestOpenInTrial)
                {
                    Finish(false, $"choice 1 did not set chest bit (bits 0x{_startChestBits:x2}->0x{st.ChestBits:x2})");
                    return;
                }
                if (string.IsNullOrEmpty(cl.LastResult) || !cl.LastResult.Contains("Prize taken", StringComparison.Ordinal))
                {
                    Finish(false, $"choice 1 result missing prize text: '{cl.LastResult}'");
                    return;
                }
                Finish(true, $"prize ok: room {_startRoom}->{st.Room} story {_startStory}->{st.Story} bits 0x{_startChestBits:x2}->0x{st.ChestBits:x2} result='{cl.LastResult}' speed={game.Speed:F2}");
            }
            else if (_mode == "skip")
            {
                if (st.ChestBits != _startChestBits)
                {
                    Finish(false, $"choice 2 unexpectedly changed chest bits 0x{_startChestBits:x2}->0x{st.ChestBits:x2}");
                    return;
                }
                if (cl.LastResult != "Trial skipped")
                {
                    Finish(false, $"choice 2 unexpected result: '{cl.LastResult}'");
                    return;
                }
                Finish(true, $"skip ok: room {_startRoom}->{st.Room} story {_startStory}->{st.Story} bits 0x{st.ChestBits:x2} result='{cl.LastResult}' speed={game.Speed:F2}");
            }
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            _clip?.Close();
            if (_clip != null)
                Debug.Log($"ffx selftest-cloister clip: frames={_clip.Frames} skipped={_clip.Skipped}");
            if (pass) Debug.Log($"ffx selftest-cloister PASS: {detail}");
            else Debug.LogError($"ffx selftest-cloister FAIL: {detail}");
#if !UNITY_EDITOR
            Application.Quit(pass ? 0 : 1);
#endif
        }
    }
}
