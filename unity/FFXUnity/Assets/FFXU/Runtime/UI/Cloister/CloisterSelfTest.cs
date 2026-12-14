#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;

namespace FFXU.Runtime.UI.Cloister
{
    /// <summary>
    /// Lane B33/B38 live self-check on test-box:
    /// <c>--selftest-cloister=prize|skip|manual|none|probe|reach</c>, optional
    /// <c>--cloister-walk=MAP[,MAP...]</c> (walk through exits before running),
    /// <c>--cloister-savepack=PATH</c> (save a 0x6900-byte pack once in the room),
    /// <c>--cloister-shots=DIR</c> (panel.png, end.png), <c>--cloister-clip=DIR</c> (60 fps frames) and
    /// <c>--cloister-linger=S</c> (after a passing skip, play on S seconds and log room/story changes).
    /// Installs in dev builds only (<see cref="BuildFlavor.IsDev"/>): the walk can win battles for the player.
    /// Fails promptly if progress stalls (no game updates for 5 s).
    /// </summary>
    internal sealed class CloisterSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5.0;
        /// <summary>
        /// Settling after a walk step (the walk waits for control in the room it entered): the room's scene (dialogue, a
        /// choice) may take <see cref="SettleSceneSeconds"/> since the last name entry, battle or results, and those three
        /// may last <see cref="SettleActedSeconds"/> without a break. They end only if the walk acts
        /// (<c>--cloister-pick-choice</c>, <c>--cloister-win-battle</c>), so a battle it cannot win fails there and says so.
        /// </summary>
        private const double SettleSceneSeconds = 60.0, SettleActedSeconds = 90.0;
        /// <summary>While name entry is open it is submitted at most this often (review of B301): a submit the window
        /// refuses runs the name rules and re-sets its error line, which need not happen every frame.</summary>
        private const double NameEntrySubmitSeconds = 0.5;
        private static readonly int[] ArrowScans = { 0xc8, 0xd0, 0xcb, 0xcd }; // Up, Down, Left, Right
        private enum Phase { WaitOffer, CapturePanel, WaitSkip, WaitManual, SettleEnd, WaitBattle, Done }

        private readonly struct WalkStep
        {
            public readonly int TargetMap;
            public readonly int TalkActorId;
            public readonly bool HasPoint;
            public readonly bool IsTalk;
            public readonly bool StopOnStoryChange;
            public readonly Vector3 Point;
            public WalkStep(int map) { TargetMap = map; TalkActorId = -1; HasPoint = false; IsTalk = false; StopOnStoryChange = false; Point = Vector3.zero; }
            public WalkStep(Vector3 pt, bool stopOnStoryChange = false) { TargetMap = -1; TalkActorId = -1; HasPoint = true; IsTalk = false; StopOnStoryChange = stopOnStoryChange; Point = pt; }
            public static WalkStep Talk(int actorId) => new WalkStep(actorId, true);
            private WalkStep(int actorId, bool talk) { TargetMap = -1; TalkActorId = actorId; HasPoint = false; IsTalk = talk; StopOnStoryChange = false; Point = Vector3.zero; }
            public override string ToString() => IsTalk ? $"talk:{TalkActorId}" : HasPoint ? $"{(StopOnStoryChange ? "storypt" : "pt")}:{Point.x:F0};{Point.y:F0};{Point.z:F0}" : TargetMap.ToString(CultureInfo.InvariantCulture);
        }

        private string _mode = "";
        private string? _shotsDir;
        private string? _savePackPath;
        private readonly List<WalkStep> _walkTargets = new();
        private bool _walkStarted, _walkDone;
        private readonly bool[] _arrows = new bool[4];
        private FrameClip? _clip;
        private int _clipTail = -1;
        private Phase _phase;
        private double _started, _phaseAt, _lastUpdateAt;
        private uint _lastUpdate;
        private ushort _startRoom, _startStory;
        private byte _startChestBits;
        private int _startItems;
        private bool _sawOffer, _sawChestOpenInTrial, _sawRoomFlagOpenInTrial, _sawFallback, _shotPending, _endPackRequested, _endPackDone;
        private bool _battleSeen, _battleShotPending;
        private double _battleSeenAt;
        private string _pendingPass = "";
        private byte[]? _endPackBuf, _endPackText;
        private int _settleFrames;
        private bool _finished;
        private CutsceneSkip.PlainMessageConfirmer _introConfirmer;
        private Action<int, int>? _tapConfirm;
        private double _nameEntrySubmittedAt = double.NegativeInfinity;
        private int _wantRoom, _wantStory, _maxStory, _battleWait;
        private string? _flagError;
        /// <summary>
        /// Lane B321 review: <c>--cloister-menu-confirm</c> with <c>--cloister-linger</c>. After a boss the game shows its battle results (menu slot
        /// <c>0x11</c>) and waits for Confirm. The scene after Spectral Keeper opens them from its script (menu
        /// <c>0x40010100</c>) after a fade to black, so a run that presses nothing sits at story 2780. With the flag the
        /// linger logs the open menu slots and the grid, and presses Confirm once a second while either is open, as a
        /// player does at the battle results.
        /// </summary>
        private bool _menuConfirm;
        private uint _menuMaskSeen;
        private bool _gridSeen;
        private int _menuTaps;
        private double _nextMenuTap;
        private const int ConfirmScan = CutsceneSkip.ConfirmScan;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Dev builds only, as the other self-tests are: the walk can ask the game to win a battle (--cloister-win-battle).
            if (!BuildFlavor.IsDev || GameSettings.Arg("selftest-cloister") == null) return;
            new GameObject("Cloister self-check").AddComponent<CloisterSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-cloister") ?? "probe").ToLowerInvariant();
            _tapConfirm = (scan, updates) => GameHost.Instance?.TapUpdates(scan, updates);
            _started = _phaseAt = _lastUpdateAt = Time.realtimeSinceStartupAsDouble;
            // Read once; a refused flag fails the run from its first update, before any walk.
            _wantStory = GameSettings.Int("cloister-expect-story", 0);
            _flagError = ReadFlag("cloister-expect-room", 1, out _wantRoom) ?? ReadFlag("cloister-max-story", 1, out _maxStory)
                ?? ReadFlag("cloister-expect-battle", 1, out _battleWait);
            _menuConfirm = GameSettings.Flag("cloister-menu-confirm");
            // Lane B332: --cloister-unfocused drops the window's focus when the skip starts and keeps it unfocused until the
            // skip ends; --cloister-plant-hold refuses the host's auto-input hold, as before the lane, so the check must fail
            _unfocused = GameSettings.Flag("cloister-unfocused");
            GameHost.PlantNoAutoInput = GameSettings.Flag("cloister-plant-hold");
            if (GameHost.PlantNoAutoInput) Debug.Log("ffx selftest-cloister: --cloister-plant-hold: the host's auto-input hold is refused (the fault this check must find)");
            if (_menuConfirm) Debug.Log("ffx selftest-cloister: --cloister-menu-confirm on");
            if (GameSettings.Arg("cloister-walk") is { Length: > 0 } walkArg)
            {
                foreach (var raw in walkArg.Split(','))
                {
                    var part = raw.Trim();
                    if (part.Length == 0) continue;
                    if (part.StartsWith("talk:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (int.TryParse(part.Substring(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tid))
                            _walkTargets.Add(WalkStep.Talk(tid));
                        continue;
                    }
                    if (part.StartsWith("pt:", StringComparison.OrdinalIgnoreCase)
                        || part.StartsWith("storypt:", StringComparison.OrdinalIgnoreCase))
                    {
                        bool stopOnStory = part.StartsWith("storypt:", StringComparison.OrdinalIgnoreCase);
                        var coords = part.Substring(stopOnStory ? 8 : 3).Split(';');
                        if (coords.Length == 3
                            && float.TryParse(coords[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float px)
                            && float.TryParse(coords[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float py)
                            && float.TryParse(coords[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float pz))
                        {
                            _walkTargets.Add(new WalkStep(new Vector3(px, py, pz), stopOnStory));
                        }
                        continue;
                    }
                    bool ok = part.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? int.TryParse(part.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int m)
                        : int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out m);
                    if (ok) _walkTargets.Add(new WalkStep(m));
                }
            }
            if (GameSettings.Arg("cloister-savepack") is { Length: > 0 } packArg)
            {
                _savePackPath = Path.IsPathRooted(packArg) ? packArg : Path.Combine(Paths.Data, packArg);
                string? dir = Path.GetDirectoryName(_savePackPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            }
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
            Debug.Log($"ffx selftest-cloister: mode={_mode} walk=[{string.Join(",", _walkTargets)}] savepack={_savePackPath ?? "-"}");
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

        private int TimeoutSeconds() =>
            GameSettings.Int("selftest-timeout", _mode == "reach" || _walkTargets.Count > 0 ? 150 : 90)
            + Math.Max(0, GameSettings.Int("cloister-linger", 0))
            + _battleWait;

        private void LateUpdate()
        {
            if (_finished || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (_flagError != null) { Finish(false, _flagError); return; }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > TimeoutSeconds())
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
            else if (now - _lastUpdateAt > StallSeconds && _lingerUntil < 0)
            {
                Finish(false, $"game stalled at update {s.Update} in phase {_phase}");
                return;
            }

            var cl = ui.Cloister;
            var st = cl.State;
            if (_lingerUntil >= 0)
            {
                if (_lingerUntil < double.MaxValue) TickLinger(game, s, st, now);
                return;
            }

            if (_mode == "reach" || (_walkTargets.Count > 0 && !_walkDone))
            {
                if (!_walkStarted)
                {
                    _walkStarted = true;
                    StartCoroutine(ReachAndSave(host, ui));
                }
                return;
            }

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
                    string exits = DescribeExits(game, s);
                    Debug.Log($"ffx selftest-cloister probe: room={st.Room} map={st.Map} story={st.Story} "
                        + $"event={s.World.Event} level={s.World.Level} pos=({pos.x:F1},{pos.y:F1},{pos.z:F1}) trial={st.TrialId}({st.TrialName}) "
                        + $"unfinished={st.Unfinished} hasChest={st.HasChest} chestOpen={st.ChestOpen} chestBits=0x{st.ChestBits:x2} "
                        + $"safe={st.SafeNow} ctrl={st.PlayerControl} btlWin={s.Menus.BattleWindow} offer={cl.OfferVisible} grey1={cl.Choice1Greyed} "
                        + $"items={s.Save.Items.Count} exits=[{exits}]");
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
                            Finish(false, $"offer did not appear (room={st.Room} map={st.Map} story={st.Story} unfinished={st.Unfinished} ctrl={st.PlayerControl} safe={st.SafeNow} btlWin={s.Menus.BattleWindow})");
                        return;
                    }
                    _sawOffer = true;
                    _startRoom = st.Room;
                    _startStory = st.Story;
                    _startChestBits = st.ChestBits;
                    _startItems = s.Save.Items.Count;
                    Debug.Log($"ffx selftest-cloister: offer visible in {st.TrialName} room={st.Room} story={st.Story} chestBits=0x{st.ChestBits:x2} btlWin={s.Menus.BattleWindow} grey1={cl.Choice1Greyed}");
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
                    if (_unfocused && choice != 2 && GameHost.Instance is { } skipHost)
                    {
                        _unfocusedSkip = true; _unfocusedAt = now; _tapsAt = cl.Taps;
                        skipHost.ForceFocusForTest(false);
                        Debug.Log($"ffx selftest-cloister: --cloister-unfocused: the window lost the focus when the skip started (focused={skipHost.Focused}, auto input {skipHost.AutoInputHeld})");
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
                    if (_unfocusedSkip && GameHost.Instance is { } uh)
                    {
                        _sawHold |= uh.AutoInputHeld;
                        if (!uh.Focused) _tapsUnfocused = cl.Taps - _tapsAt;
                    }
                    if (st.Room == _startRoom && st.ChestOpen) _sawChestOpenInTrial = true;
                    if (st.Room == _startRoom && st.RoomFlagOpen) _sawRoomFlagOpenInTrial = true;
                    if (st.UsedFallback) _sawFallback = true;
                    if (st.Room != _startRoom && !cl.SkipActive)
                    {
                        Debug.Log($"ffx selftest-cloister: skip ended room {_startRoom}->{st.Room} story {_startStory}->{st.Story} "
                            + $"chestBits 0x{_startChestBits:x2}->0x{st.ChestBits:x2} sawChestOpen={_sawChestOpenInTrial} "
                            + $"sawRoomFlag={_sawRoomFlagOpenInTrial} result='{cl.LastResult}' speed={game.Speed:F2} items {_startItems}->{s.Save.Items.Count}");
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
                    if (_mode != "manual" && _mode != "probe")
                    {
                        if (!st.PlayerControl && !CutsceneSkip.HasChoice(s))
                        {
                            uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                            _introConfirmer.Tick(s, hidden, _tapConfirm);
                        }
                        int wantStory = GameSettings.Int("cloister-expect-story", 0);
                        if (wantStory > 0 && st.Story < wantStory && now - _phaseAt < 15.0)
                            return;
                        if (wantStory == 0 && now - _phaseAt < 1.5)
                            return;
                        if (_shotsDir != null && !_shotPending)
                        {
                            ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "end.png"));
                            _shotPending = true;
                            _settleFrames = 6;
                            return;
                        }
                        if (_savePackPath != null && !_endPackDone)
                        {
                            if (!_endPackRequested)
                            {
                                _endPackRequested = true;
                                if (game.RequestSavePack())
                                {
                                    _endPackBuf = new byte[SaveLibrary.SaveSize];
                                    _endPackText = new byte[512];
                                }
                                else
                                {
                                    Debug.LogWarning($"ffx selftest-cloister: end RequestSavePack failed: {game.LastError}");
                                    _endPackDone = true;
                                }
                                return;
                            }
                            if (_endPackBuf != null && _endPackText != null)
                            {
                                int code = game.TakeSavePack(_endPackBuf, _endPackText);
                                if (code == 0 && now - _phaseAt < 20.0) return;
                                if (code == 1)
                                {
                                    File.WriteAllBytes(_savePackPath, _endPackBuf);
                                    Debug.Log($"ffx selftest-cloister: saved end pack ({_endPackBuf.Length} bytes) to {_savePackPath}");
                                }
                                else
                                {
                                    Debug.LogWarning($"ffx selftest-cloister: end TakeSavePack code={code}");
                                }
                                _endPackDone = true;
                            }
                        }
                    }
                    if (_clip != null && (_clipTail > 0 || _clip.Pending > 0)) return;
                    if (--_settleFrames > 0) return;
                    VerifyAndFinish(game, cl, st, s);
                    break;

                case Phase.WaitBattle:
                    TickWaitBattle(game, st, s, now);
                    break;
            }
        }

        /// <summary>
        /// Reads one of this self-test's check flags (<c>--name=N</c>). Absent is 0, which turns the check off. A value
        /// that is not a whole number of at least <paramref name="min"/> is refused and <paramref name="error"/> names
        /// the flag: reading a mistyped flag as "no check" would pass the run without checking anything.
        /// </summary>
        internal static bool TryReadCheck(string name, string? raw, int min, out int value, out string error)
        {
            if (raw == null)
            {
                value = 0;
                error = "";
                return true;
            }
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= min)
            {
                value = parsed;
                error = "";
                return true;
            }
            value = 0;
            error = $"--{name}={raw}: expected a whole number of at least {min}";
            return false;
        }

        private string? ReadFlag(string name, int min, out int value) =>
            TryReadCheck(name, GameSettings.Arg(name), min, out value, out string error) ? null : error;

        internal static bool ValidatePostSkipTarget(
            ushort room,
            ushort story,
            int expectRoom,
            int expectStory,
            int maxStory,
            out string error)
        {
            if (expectRoom > 0 && room != expectRoom)
            {
                error = $"expected room {expectRoom}, got {room} (story {story})";
                return false;
            }
            if (expectStory > 0 && story < expectStory)
            {
                error = $"expected story >= {expectStory}, got {story} (room {room})";
                return false;
            }
            if (maxStory > 0 && story > maxStory)
            {
                error = $"expected story <= {maxStory}, got {story} (room {room})";
                return false;
            }
            error = "";
            return true;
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
            int wantRoom = _wantRoom, wantStory = _wantStory, maxStory = _maxStory;
            if (!ValidatePostSkipTarget(st.Room, st.Story, wantRoom, wantStory, maxStory, out string targetErr))
            {
                Finish(false, targetErr);
                return;
            }
            string passDetail;
            if (_mode == "prize")
            {
                bool bitChanged = st.ChestBits != _startChestBits && (st.ChestBits & ~_startChestBits) != 0;
                if (!bitChanged || !_sawChestOpenInTrial || !_sawRoomFlagOpenInTrial)
                {
                    Finish(false, $"choice 1 did not set both Anima bit and room flag (bits 0x{_startChestBits:x2}->0x{st.ChestBits:x2}, chestOpen={_sawChestOpenInTrial}, roomFlag={_sawRoomFlagOpenInTrial})");
                    return;
                }
                if (string.IsNullOrEmpty(cl.LastResult) || !cl.LastResult.Contains("Prize taken", StringComparison.Ordinal))
                {
                    Finish(false, $"choice 1 result missing prize text: '{cl.LastResult}'");
                    return;
                }
                passDetail = $"prize ok: room {_startRoom}->{st.Room} story {_startStory}->{st.Story} bits 0x{_startChestBits:x2}->0x{st.ChestBits:x2} roomFlag={_sawRoomFlagOpenInTrial} fallback={_sawFallback} result='{cl.LastResult}' speed={game.Speed:F2}";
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
                passDetail = $"skip ok: room {_startRoom}->{st.Room} story {_startStory}->{st.Story} bits 0x{st.ChestBits:x2} fallback={_sawFallback} result='{cl.LastResult}' speed={game.Speed:F2}";
            }
            else
            {
                return;
            }

            if (_battleWait > 0)
            {
                _pendingPass = passDetail;
                _battleSeen = false;
                _battleShotPending = false;
                _phase = Phase.WaitBattle;
                _phaseAt = Time.realtimeSinceStartupAsDouble;
                Debug.Log($"ffx selftest-cloister: waiting for battle in room {st.Room} story {st.Story}");
                return;
            }
            if (!StartLinger(passDetail, Time.realtimeSinceStartupAsDouble, st.Room, st.Story)) Finish(true, passDetail);
        }

        private void TickWaitBattle(FfxGame game, CloisterState st, Snapshot s, double now)
        {
            int waitSecs = _battleWait, wantRoom = _wantRoom, maxStory = _maxStory;
            if (!_battleSeen)
            {
                if (!ValidatePostSkipTarget(st.Room, st.Story, wantRoom, 0, maxStory, out string targetErr))
                {
                    Finish(false, $"left expected target before battle started: {targetErr}");
                    return;
                }
                if (!s.World.Battle && !st.PlayerControl && !CutsceneSkip.HasChoice(s))
                {
                    uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                    _introConfirmer.Tick(s, hidden, _tapConfirm);
                }
                if (s.World.Battle)
                {
                    _battleSeen = true;
                    _battleSeenAt = now;
                    Debug.Log($"ffx selftest-cloister: battle started room={st.Room} story={st.Story} level={s.World.Level} btlWin={s.Menus.BattleWindow}");
                    return;
                }
                if (now - _phaseAt > waitSecs)
                {
                    Finish(false, $"expected battle did not start within {waitSecs} s (room={st.Room} story={st.Story} level={s.World.Level} ctrl={st.PlayerControl})");
                }
                return;
            }

            bool readyToShot = s.Battlers.Count > 0
                && !s.World.SceneLoading
                && !s.World.MapChange
                && !s.World.Fading
                && now - _battleSeenAt >= 2.5;
            if (!readyToShot && now - _battleSeenAt < 15.0)
                return;
            if (_shotsDir != null && !_battleShotPending)
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "battle.png"));
                _battleShotPending = true;
                _settleFrames = 6;
                return;
            }
            if (_battleShotPending && --_settleFrames > 0) return;
            var monsters = new List<string>();
            for (int i = 0; i < s.Battlers.Count; i++)
            {
                var b = s.Battlers[i];
                if (b.Index >= 0x14 && b.Exists)
                    monsters.Add($"b{b.Index}:{b.Hp}/{b.MaxHp}");
            }
            string detail = $"{_pendingPass}; battle started room={st.Room} story={st.Story} level={s.World.Level} monsters=[{string.Join(",", monsters)}]";
            if (!StartLinger(detail, now, st.Room, st.Story)) Finish(true, detail);
        }

        private static string DescribeExits(FfxGame game, Snapshot s)
        {
            var data = MapData.Parse(game.ClassicMapGameData(s.World.Level), s.World.Map);
            if (data == null || data.Exits.Length == 0) return "";
            var parts = new List<string>(data.Exits.Length);
            foreach (var e in data.Exits)
                parts.Add($"{string.Join("/", e.Maps)}@{e.Middle:F0}");
            return string.Join(", ", parts);
        }

        private static bool PlayerFieldPoint(Snapshot s, out Vector3 at)
        {
            foreach (var a in s.Actors)
                if (a.Player) { at = GameStateView.FieldPoint(a.Position); return true; }
            if (s.Actors.Count > 0) { at = GameStateView.FieldPoint(s.Actors[0].Position); return true; }
            at = default;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0f, across = 0f;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                var fwd = Flat(camera.transform.forward);
                var right = Flat(camera.transform.right);
                if (fwd.sqrMagnitude > 1e-6f && right.sqrMagnitude > 1e-6f)
                {
                    ahead = Vector3.Dot(direction, fwd.normalized);
                    across = Vector3.Dot(direction, right.normalized) * side;
                }
            }
            Hold(host, 0, ahead > .38f);
            Hold(host, 1, ahead < -.38f);
            Hold(host, 2, across < -.38f);
            Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ArrowScans[arrow], down);
        }

        /// <summary>
        /// Accepts the name the game's name entry offers (an aeon's default name), at most every
        /// <see cref="NameEntrySubmitSeconds"/> while the window is open. A submit the window refuses (its text not ready
        /// yet) is tried again after the cooldown; one it takes closes the window. Used wherever the walk waits for control.
        /// </summary>
        private void SubmitNameEntry(Ui ui, double now)
        {
            if (now - _nameEntrySubmittedAt < NameEntrySubmitSeconds) return;
            _nameEntrySubmittedAt = now;
            ui.NameEntry.SubmitForTest();
        }

        private IEnumerator ReachAndSave(GameHost host, Ui ui)
        {
            double deadline = _started + TimeoutSeconds();
            bool Late() => _finished || Time.realtimeSinceStartupAsDouble > deadline;

            // Wait for initial field room and player control (confirming opening dialogue lines if any).
            while (!Late())
            {
                if (host.View.Current is { } s && host.Game is { } g && !s.World.MapChange && s.World.Level.StartsWith("/map/", StringComparison.Ordinal))
                {
                    if (s.World.PlayerControl)
                    {
                        if (Math.Abs(g.Speed - 1.0) > 1e-4) g.SetSpeed(1.0);
                        break;
                    }
                    if (!s.World.Battle && Math.Abs(g.Speed - CutsceneSkip.CloisterSkipSpeed) > 1e-4) g.SetSpeed(CutsceneSkip.CloisterSkipSpeed);
                    if (!CutsceneSkip.HasChoice(s))
                    {
                        uint hidden = PickupToasts.Active ? g.PickupHidden(s.Update) : 0u;
                        _introConfirmer.Tick(s, hidden, _tapConfirm);
                    }
                }
                yield return null;
            }
            if (Late()) yield break;

            bool pickChoice = GameSettings.Flag("cloister-pick-choice");
            bool winBattleOnMenu = GameSettings.Flag("cloister-win-battle");
            double lastWinReq = 0;
            int finalTarget = _walkTargets.Count > 0
                && !_walkTargets[_walkTargets.Count - 1].HasPoint
                && !_walkTargets[_walkTargets.Count - 1].IsTalk
                ? _walkTargets[_walkTargets.Count - 1].TargetMap : -1;
            // Only shortcut to finalTarget when it does not also appear as an earlier waypoint (e.g. 239,80,239).
            if (finalTarget > 0)
            {
                for (int i = 0; i < _walkTargets.Count - 1; i++)
                    if (!_walkTargets[i].HasPoint && !_walkTargets[i].IsTalk && _walkTargets[i].TargetMap == finalTarget)
                    { finalTarget = -1; break; }
            }
            for (int step = 0; step < _walkTargets.Count && !Late(); step++)
            {
                var wstep = _walkTargets[step];
                int target = wstep.TargetMap;
                bool isMapTarget = !wstep.HasPoint && !wstep.IsTalk;
                if (isMapTarget && host.View.Current is { } cur && cur.World.Map == target) continue;
                if (host.View.Current is { } curFinal && finalTarget > 0 && curFinal.World.Map == finalTarget) break;

                // Wait until PlayerControl in the current room (clearing any scene dialogue, battle or name entry first).
                double ctrlWait0 = Time.realtimeSinceStartupAsDouble;
                double lastCtrlTap = 0, lastCtrlLog = ctrlWait0;
                while (!Late())
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (host.View.Current is { } s && host.Game is { } g && !s.World.MapChange)
                    {
                        if ((isMapTarget && s.World.Map == target) || (finalTarget > 0 && s.World.Map == finalTarget))
                        {
                            if (Math.Abs(g.Speed - 1.0) > 1e-4) g.SetSpeed(1.0);
                            break;
                        }
                        if (s.World.PlayerControl)
                        {
                            if (Math.Abs(g.Speed - 1.0) > 1e-4) g.SetSpeed(1.0);
                            break;
                        }
                        if (pickChoice && ui.NameEntry.Open)
                        {
                            if (Math.Abs(g.Speed - 1.0) > 1e-4) g.SetSpeed(1.0);
                            SubmitNameEntry(ui, now);
                            ctrlWait0 = now;
                            yield return null;
                            continue;
                        }
                        if (s.World.Battle || s.Menus.BattleEnd.Open)
                        {
                            if (Math.Abs(g.Speed - 1.0) > 1e-4) g.SetSpeed(1.0);
                            if (winBattleOnMenu && s.World.Battle && s.Menus.BattleWindow != 0 && !s.Menus.BattleEnd.Open && now - lastWinReq > 3.0)
                            {
                                lastWinReq = now;
                                if (g.RequestBattleWin())
                                    Debug.Log($"ffx selftest-cloister reach: requested battle win with btlWin={s.Menus.BattleWindow} in map {s.World.Map} story={s.World.Story}");
                            }
                            if (s.Menus.BattleEnd.Open && now - lastCtrlTap > 0.35)
                            {
                                _tapConfirm?.Invoke(0x1c, 2);
                                lastCtrlTap = now;
                            }
                            else if (s.World.Battle && !CutsceneSkip.HasChoice(s))
                            {
                                uint hidden = PickupToasts.Active ? g.PickupHidden(s.Update) : 0u;
                                _introConfirmer.Tick(s, hidden, _tapConfirm);
                            }
                            ctrlWait0 = now;
                            yield return null;
                            continue;
                        }
                        if (Math.Abs(g.Speed - CutsceneSkip.CloisterSkipSpeed) > 1e-4) g.SetSpeed(CutsceneSkip.CloisterSkipSpeed);
                        if (CutsceneSkip.HasChoice(s))
                        {
                            if (pickChoice)
                            {
                                if (now - lastCtrlTap > 0.5)
                                {
                                    _tapConfirm?.Invoke(0x1c, 2);
                                    lastCtrlTap = now;
                                }
                                ctrlWait0 = now;
                            }
                            else
                            {
                                if (Math.Abs(g.Speed - 1.0) > 1e-4) g.SetSpeed(1.0);
                                Finish(false, $"unexpected choice while waiting for control in map {s.World.Map} (story {s.World.Story})");
                                yield break;
                            }
                        }
                        else
                        {
                            uint hidden = PickupToasts.Active ? g.PickupHidden(s.Update) : 0u;
                            _introConfirmer.Tick(s, hidden, _tapConfirm);
                        }
                        if (now - lastCtrlLog > 4.0)
                        {
                            lastCtrlLog = now;
                            Debug.Log($"ffx selftest-cloister reach: waiting control before {wstep} map={s.World.Map} story={s.World.Story} battle={s.World.Battle} btlWin={s.Menus.BattleWindow} btlEnd={s.Menus.BattleEnd.Open} nameEntry={ui.NameEntry.Open}");
                        }
                    }
                    if (now - ctrlWait0 > 90.0)
                    {
                        if (host.Game is { } g2 && Math.Abs(g2.Speed - 1.0) > 1e-4) g2.SetSpeed(1.0);
                        var w = host.View.Current?.World;
                        Finish(false, $"no control before walk to {wstep} (map={w?.Map} level={w?.Level})");
                        yield break;
                    }
                    yield return null;
                }
                if (Late()) yield break;
                if (host.View.Current is { } afterWait && ((isMapTarget && afterWait.World.Map == target) || (finalTarget > 0 && afterWait.World.Map == finalTarget))) continue;

                var s0 = host.View.Current!;
                var game = host.Game!;
                string fromLevel = s0.World.Level;
                int fromMap = s0.World.Map;
                int startStepStory = s0.World.Story;
                var data = MapData.Parse(game.ClassicMapGameData(fromLevel), fromMap);
                Vector3 goal;
                if (wstep.IsTalk)
                {
                    Vector3? foundNpc = null;
                    foreach (var a in s0.Actors)
                    {
                        if (a.Id == wstep.TalkActorId) { foundNpc = GameStateView.FieldPoint(a.Position); break; }
                    }
                    if (data?.Walk == null || foundNpc is not { } npcPos)
                    {
                        var ids = new List<string>();
                        foreach (var a in s0.Actors) ids.Add($"{a.Id}@{GameStateView.FieldPoint(a.Position):F0}");
                        Finish(false, $"map {fromMap} has no actor id {wstep.TalkActorId} (actors: [{string.Join(", ", ids)}])");
                        yield break;
                    }
                    goal = npcPos;
                }
                else if (wstep.HasPoint)
                {
                    if (data?.Walk == null || !PlayerFieldPoint(s0, out _))
                    {
                        Finish(false, $"map {fromMap} ({fromLevel}) has no walk mesh for point {wstep}");
                        yield break;
                    }
                    goal = wstep.Point;
                }
                else
                {
                    MapExit? found = null;
                    if (data != null)
                    {
                        foreach (var e in data.Exits)
                            if (Array.IndexOf(e.Maps, target) >= 0) { found = e; break; }
                    }
                    if (data?.Walk == null || found is not { } door)
                    {
                        Finish(false, $"map {fromMap} ({fromLevel}) has no walk exit to {target} (exits: [{DescribeExits(game, s0)}])");
                        yield break;
                    }
                    goal = door.Middle;
                }
                if (!PlayerFieldPoint(s0, out var startPos))
                {
                    Finish(false, $"no player actor in map {fromMap} ({fromLevel})");
                    yield break;
                }
                var way = MapRoute.Find(data.Walk, startPos, goal);
                if (way.Count == 0)
                {
                    Finish(false, $"no walk route in map {fromMap} ({fromLevel}) from {startPos:F0} to {wstep} at {goal:F0}");
                    yield break;
                }
                var before = way.Count > 1 ? way[way.Count - 2] : startPos;
                var through = Flat(goal - before);
                if (!wstep.HasPoint && !wstep.IsTalk)
                    way.Add(goal + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40f);
                Debug.Log($"ffx selftest-cloister reach: walking {way.Count} step(s) map {fromMap} ({fromLevel}) {startPos:F0} -> {wstep} at {goal:F0}");

                host.Capture(this, true);
                float side = 1f, best = float.MaxValue, dodge = 0f;
                double now0 = Time.realtimeSinceStartupAsDouble;
                double progressed = now0, moved = now0, dodgeUntil = 0, lastTap = 0;
                Vector3 lastPos = startPos;
                int flips = 0, dodges = 0;
                string? walkErr = null;

                double lastSceneLog = now0, lastChoiceTap = 0;
                bool talkTriggered = false;

                while (!Late() && host.View.Current is { } s && s.World.Map == fromMap && !s.World.MapChange)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if ((wstep.IsTalk || wstep.StopOnStoryChange) && talkTriggered && s.World.PlayerControl && s.World.Story != startStepStory)
                    {
                        game.SetSpeed(1.0);
                        Debug.Log($"ffx selftest-cloister reach: {wstep} advanced story {startStepStory}->{s.World.Story}");
                        break;
                    }
                    if (!s.World.PlayerControl || !PlayerFieldPoint(s, out var p))
                    {
                        if (wstep.IsTalk || wstep.StopOnStoryChange) talkTriggered = true;
                        Steer(host, Vector3.zero, side);
                        if (pickChoice && ui.NameEntry.Open)
                        {
                            SubmitNameEntry(ui, now);
                            progressed = moved = now;
                            yield return null;
                            continue;
                        }
                        if (s.World.Battle || s.Menus.BattleEnd.Open)
                        {
                            if (Math.Abs(game.Speed - 1.0) > 1e-4) game.SetSpeed(1.0);
                            if (winBattleOnMenu && s.World.Battle && s.Menus.BattleWindow != 0 && !s.Menus.BattleEnd.Open && now - lastWinReq > 3.0)
                            {
                                lastWinReq = now;
                                if (game.RequestBattleWin())
                                    Debug.Log($"ffx selftest-cloister reach: requested battle win with btlWin={s.Menus.BattleWindow} in map {s.World.Map} story={s.World.Story}");
                            }
                            if (s.Menus.BattleEnd.Open && now - lastChoiceTap > 0.35)
                            {
                                _tapConfirm?.Invoke(0x1c, 2);
                                lastChoiceTap = now;
                            }
                            progressed = moved = now;
                            yield return null;
                            continue;
                        }
                        if (Math.Abs(game.Speed - CutsceneSkip.CloisterSkipSpeed) > 1e-4) game.SetSpeed(CutsceneSkip.CloisterSkipSpeed);
                        bool hasChoice = CutsceneSkip.HasChoice(s);
                        if (!hasChoice)
                        {
                            uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                            _introConfirmer.Tick(s, hidden, _tapConfirm);
                        }
                        else if (pickChoice && now - lastChoiceTap > 0.5)
                        {
                            _tapConfirm?.Invoke(0x1c, 2);
                            lastChoiceTap = now;
                        }
                        if (now - lastSceneLog > 4.0)
                        {
                            lastSceneLog = now;
                            Debug.Log($"ffx selftest-cloister reach: scene in map {s.World.Map} story={s.World.Story} hasChoice={hasChoice} msgs={s.Messages.Count}");
                        }
                        progressed = moved = now;
                        yield return null;
                        continue;
                    }
                    if (Math.Abs(game.Speed - 1.0) > 1e-4) game.SetSpeed(1.0);
                    int near = 0;
                    float nearest = float.MaxValue;
                    for (int i = 0; i < way.Count; i++)
                    {
                        float d = Flat(way[i] - p).sqrMagnitude;
                        if (d < nearest) { nearest = d; near = i; }
                    }
                    int aim = Mathf.Min(near + 1, way.Count - 1);
                    while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 36f) aim++;
                    var towards = Flat(way[aim] - p);
                    float left = towards.magnitude + (way.Count - 1 - aim) * 1000f;
                    if ((wstep.HasPoint || wstep.IsTalk) && Flat(goal - p).magnitude < 28f && now - lastTap > 0.35)
                    {
                        _tapConfirm?.Invoke(0x1c, 2);
                        lastTap = now;
                    }
                    if (left < best - 1f) { best = left; progressed = now; flips = 0; }
                    if (Flat(p - lastPos).sqrMagnitude > 1f) { lastPos = p; moved = now; }
                    if (now >= dodgeUntil && now - moved > 0.7)
                    {
                        dodges++;
                        dodge = (dodges % 2 == 1 ? 1f : -1f) * Mathf.Min(55f + 10f * (dodges / 2), 110f);
                        dodgeUntil = now + 0.5 + 0.15 * (dodges / 2);
                        moved = now;
                    }
                    if (now - progressed > 5.0)
                    {
                        if (++flips > 2) { walkErr = $"stuck walking map {fromMap} -> {wstep} at {p:F0} (step {aim}/{way.Count})"; break; }
                        side = -side; best = float.MaxValue; progressed = now;
                        Debug.Log($"ffx selftest-cloister reach: mirroring steering ({side}) at {p:F0}");
                    }
                    Steer(host, now < dodgeUntil ? Quaternion.Euler(0f, dodge, 0f) * towards : towards, side);
                    yield return null;
                }
                Steer(host, Vector3.zero, side);
                host.Capture(this, false);
                if (walkErr != null) { game.SetSpeed(1.0); Finish(false, walkErr); yield break; }

                if ((wstep.IsTalk || wstep.StopOnStoryChange) && host.View.Current is { } afterTalk && afterTalk.World.Map == fromMap)
                {
                    game.SetSpeed(1.0);
                    continue;
                }

                // Wait for the transition to settle into the new room: control, past whatever the room opens with. Its scene
                // (dialogue, a choice) gets SettleSceneSeconds since the last name entry, battle or results. Name entry, a
                // battle and its results get SettleActedSeconds without a break. As in the control wait above, a win is then
                // requested on --cloister-win-battle, results and plain in-battle dialogue are confirmed and name entry is
                // submitted on --cloister-pick-choice; past a deadline the run fails here and says what it was behind.
                double settle0 = Time.realtimeSinceStartupAsDouble;
                double actedSince = -1;
                double settleLog = settle0;
                double settleChoiceTap = 0;
                while (!Late())
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (host.View.Current is { } s && s.World.Map != fromMap && !s.World.MapChange)
                    {
                        if (s.World.PlayerControl) { game.SetSpeed(1.0); break; }
                        bool nameEntry = pickChoice && ui.NameEntry.Open;
                        if (nameEntry || s.World.Battle || s.Menus.BattleEnd.Open)
                        {
                            if (Math.Abs(game.Speed - 1.0) > 1e-4) game.SetSpeed(1.0);
                            if (actedSince < 0) actedSince = now;
                            settle0 = now;
                            if (nameEntry)
                            {
                                SubmitNameEntry(ui, now);
                            }
                            else
                            {
                                if (winBattleOnMenu && s.World.Battle && s.Menus.BattleWindow != 0 && !s.Menus.BattleEnd.Open && now - lastWinReq > 3.0)
                                {
                                    lastWinReq = now;
                                    if (game.RequestBattleWin())
                                        Debug.Log($"ffx selftest-cloister reach: requested battle win with btlWin={s.Menus.BattleWindow} in map {s.World.Map} story={s.World.Story}");
                                }
                                if (s.Menus.BattleEnd.Open && now - settleChoiceTap > 0.35)
                                {
                                    _tapConfirm?.Invoke(0x1c, 2);
                                    settleChoiceTap = now;
                                }
                                else if (s.World.Battle && !CutsceneSkip.HasChoice(s))
                                {
                                    uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                                    _introConfirmer.Tick(s, hidden, _tapConfirm);
                                }
                            }
                            if (now - actedSince > SettleActedSeconds)
                            {
                                game.SetSpeed(1.0);
                                string behind = nameEntry ? "name entry" : s.Menus.BattleEnd.Open ? "the battle results" : "a battle";
                                Finish(false, $"transition from map {fromMap} to {target} is stuck {now - actedSince:F0} s behind {behind} "
                                    + $"(map={s.World.Map} story={s.World.Story} btlWin={s.Menus.BattleWindow} btlEnd={s.Menus.BattleEnd.Open} ctrl={s.World.PlayerControl}); "
                                    + $"the walk gets past it only with --cloister-pick-choice ({pickChoice}) or --cloister-win-battle ({winBattleOnMenu})");
                                yield break;
                            }
                            yield return null;
                            continue;
                        }
                        actedSince = -1;
                        if (Math.Abs(game.Speed - CutsceneSkip.CloisterSkipSpeed) > 1e-4) game.SetSpeed(CutsceneSkip.CloisterSkipSpeed);
                        bool hasChoice = CutsceneSkip.HasChoice(s);
                        if (!hasChoice)
                        {
                            uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                            _introConfirmer.Tick(s, hidden, _tapConfirm);
                        }
                        else if (pickChoice && now - settleChoiceTap > 0.5)
                        {
                            _tapConfirm?.Invoke(0x1c, 2);
                            settleChoiceTap = now;
                        }
                        if (now - settleLog > 4.0)
                        {
                            settleLog = now;
                            Debug.Log($"ffx selftest-cloister reach: settling map {s.World.Map} story={s.World.Story} hasChoice={hasChoice} msgs={s.Messages.Count}");
                        }
                    }
                    else
                    {
                        actedSince = -1;
                    }
                    if (now - settle0 > SettleSceneSeconds)
                    {
                        game.SetSpeed(1.0);
                        var w = host.View.Current?.World;
                        Finish(false, $"transition from map {fromMap} to {target} did not settle within {SettleSceneSeconds:F0} s (now map={w?.Map} level={w?.Level} ctrl={w?.PlayerControl})");
                        yield break;
                    }
                    yield return null;
                }
                game.SetSpeed(1.0);
                if (Late()) yield break;
                var arrived = host.View.Current!;
                Debug.Log($"ffx selftest-cloister reach: arrived map={arrived.World.Map} ({arrived.World.Level}) story={arrived.World.Story} ctrl={arrived.World.PlayerControl}");
            }

            if (Late()) yield break;

            // Wait for CloisterState to reflect the arrived room with safe control.
            double ready0 = Time.realtimeSinceStartupAsDouble;
            while (!Late())
            {
                var st = ui.Cloister.State;
                if (host.View.Current is { } s && st.Room == s.World.Map && st.PlayerControl && st.SafeNow && !s.World.MapChange)
                    break;
                if (Time.realtimeSinceStartupAsDouble - ready0 > 10.0)
                {
                    var st2 = ui.Cloister.State;
                    Finish(false, $"arrived room did not become safe (room={st2.Room} map={st2.Map} ctrl={st2.PlayerControl} safe={st2.SafeNow})");
                    yield break;
                }
                yield return null;
            }
            if (Late()) yield break;

            var snap = host.View.Current!;
            var cl = ui.Cloister;
            var cst = cl.State;
            var rawPos = snap.Actors.Count > 0 ? snap.Actors[0].Position : Vector3.zero;
            Debug.Log($"ffx selftest-cloister reach: ready in room={cst.Room} map={cst.Map} story={cst.Story} "
                + $"trial={cst.TrialId}({cst.TrialName}) unfinished={cst.Unfinished} chestBits=0x{cst.ChestBits:x2} btlWin={snap.Menus.BattleWindow} "
                + $"rawPos=({rawPos.x:F1},{rawPos.y:F1},{rawPos.z:F1}) hasChest={cst.HasChest} chestOpen={cst.ChestOpen}");

            if (_savePackPath != null && host.Game is { } saveGame)
            {
                if (!saveGame.RequestSavePack())
                {
                    Finish(false, $"RequestSavePack failed: {saveGame.LastError}");
                    yield break;
                }
                var packed = new byte[SaveLibrary.SaveSize];
                var text = new byte[512];
                int code = 0;
                double save0 = Time.realtimeSinceStartupAsDouble;
                while (!Late())
                {
                    code = saveGame.TakeSavePack(packed, text);
                    if (code != 0) break;
                    if (Time.realtimeSinceStartupAsDouble - save0 > 10.0)
                    {
                        Finish(false, "TakeSavePack timed out");
                        yield break;
                    }
                    yield return null;
                }
                if (Late()) yield break;
                if (code != 1)
                {
                    Finish(false, $"TakeSavePack failed (code={code}): {FfxGame.SaveResponseText(text)}");
                    yield break;
                }
                File.WriteAllBytes(_savePackPath, packed);
                Debug.Log($"ffx selftest-cloister reach: saved pack ({packed.Length} bytes) to {_savePackPath}");
            }

            if (_shotsDir != null)
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "reach.png"));
                for (int i = 0; i < 4; i++) yield return null;
            }

            _walkDone = true;
            _phaseAt = Time.realtimeSinceStartupAsDouble;
            if (_mode == "reach")
            {
                if (!cst.Unfinished)
                {
                    Finish(false, $"reached room {cst.Room} ({cst.TrialName}) story={cst.Story} but unfinished=false");
                    yield break;
                }
                Finish(true, $"reached unfinished {cst.TrialName} room={cst.Room} story={cst.Story} rawPos=({rawPos.x:F1},{rawPos.y:F1},{rawPos.z:F1}) chestBits=0x{cst.ChestBits:x2}");
            }
        }

        // --cloister-linger=S (lane B268 review): after a passing skip, keep playing for S seconds, confirming plain
        // messages, and log every room or story change, so a run shows what the game does after the trial's exit
        // (Macalania: the Great Hall and the escape). Pictures linger-<room>.png on each room change and linger-end.png.
        private double _lingerUntil = -1;
        private string _lingerPass = "";
        private ushort _lingerRoom, _lingerStory;

        private bool StartLinger(string passDetail, double now, ushort room, ushort story)
        {
            int secs = GameSettings.Int("cloister-linger", 0);
            if (secs <= 0 || _lingerUntil >= 0) return false;
            _lingerPass = passDetail;
            _lingerUntil = now + secs;
            _lingerRoom = room;
            _lingerStory = story;
            Debug.Log($"ffx selftest-cloister linger: {secs}s from room {room} story {story}");
            return true;
        }

        private void TickLinger(FfxGame game, Snapshot s, CloisterState st, double now)
        {
            if (!st.PlayerControl && !CutsceneSkip.HasChoice(s))
            {
                uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                _introConfirmer.Tick(s, hidden, _tapConfirm);
            }
            if (st.Room != _lingerRoom || st.Story != _lingerStory)
            {
                Debug.Log($"ffx selftest-cloister linger: room {_lingerRoom}->{st.Room} story {_lingerStory}->{st.Story} ctrl={st.PlayerControl}");
                if (_shotsDir != null && st.Room != _lingerRoom)
                    ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, $"linger-{st.Room}.png"));
                _lingerRoom = st.Room;
                _lingerStory = st.Story;
            }
            if (_menuConfirm) TickGameMenu(s, now);
            if (now < _lingerUntil) return;
            if (_shotsDir != null) ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir, "linger-end.png"));
            _lingerUntil = double.MaxValue;
            StartCoroutine(FinishNextFrame($"{_lingerPass}; after linger: room {st.Room} story {st.Story}"));
        }

        /// <summary>
        /// Logs the game's open menu slots and whether the Sphere Grid is open each time either changes, and presses
        /// Confirm about once a second while one of them is open (<see cref="MenuTapDue"/>), until both are gone.
        /// </summary>
        private void TickGameMenu(Snapshot s, double now)
        {
            uint mask = s.Menus.MainMask;
            bool grid = s.SphereGrid.Open;
            if (mask != _menuMaskSeen || grid != _gridSeen)
            {
                Debug.Log($"ffx selftest-cloister linger: game menu slots 0x{_menuMaskSeen:x}->0x{mask:x} grid {_gridSeen}->{grid} after {_menuTaps} confirm tap(s)");
                _menuMaskSeen = mask;
                _gridSeen = grid;
            }
            if (!MenuTapDue(mask, grid, now, _nextMenuTap)) return;
            if (GameHost.Instance is { } host && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
            {
                _menuTaps++;
                _nextMenuTap = now + 1.0;
            }
        }

        /// <summary>
        /// A Confirm tap is due while at least one game menu slot is open (<paramref name="mask"/>:
        /// <c>Menus.MainMask</c>) or the Sphere Grid is (<paramref name="gridOpen"/>), and the last tap was sent
        /// before <paramref name="nextTap"/>.
        /// </summary>
        internal static bool MenuTapDue(uint mask, bool gridOpen, double now, double nextTap) =>
            (mask != 0 || gridOpen) && now >= nextTap;

        private IEnumerator FinishNextFrame(string detail)
        {
            yield return null;
            yield return null;
            Finish(true, detail);
        }

        private bool _unfocused, _unfocusedSkip, _sawHold;
        private double _unfocusedAt;
        private int _tapsAt, _tapsUnfocused;

        private void Finish(bool pass, string detail)
        {
            // Lane B332: --cloister-unfocused settles its verdict before the result is logged
            if (_unfocused)
            {
                _unfocused = false;
                GameHost.PlantNoAutoInput = false;
                GameHost.Instance?.ForceFocusForTest(true); // the window's focus back for the exit
                if (_unfocusedSkip)
                {
                    if (GameHost.Instance is { AutoInputHeld: true }) { pass = false; detail = "the skip's input hold outlived it; " + detail; }
                    else if (pass && !_sawHold) { pass = false; detail = "--cloister-unfocused: the skip held no auto input while the window was unfocused; " + detail; }
                    else if (pass) detail = $"--cloister-unfocused: the skip ran {Time.realtimeSinceStartupAsDouble - _unfocusedAt:F2} s with the window unfocused, {_tapsUnfocused} Confirm tap(s), auto input held; " + detail;
                }
            }
            if (_finished) return;
            _finished = true;
            if ((_mode == "reach" || _walkTargets.Count > 0) && GameHost.Instance?.Game is { } game)
                game.SetSpeed(1.0);
            _clip?.Close();
            if (_clip != null)
                Debug.Log($"ffx selftest-cloister clip: frames={_clip.Frames} skipped={_clip.Skipped}");
            if (pass) Debug.Log($"ffx selftest-cloister PASS: {detail}");
            else Debug.LogError($"ffx selftest-cloister FAIL: {detail}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
