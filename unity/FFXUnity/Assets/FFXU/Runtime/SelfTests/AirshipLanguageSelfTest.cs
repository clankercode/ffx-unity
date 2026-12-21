#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B329 live check for localized 2D room assets:
    /// <list type="bullet">
    /// <item><c>--selftest-airship-lang --devsave=108 [--airship-shots=DIR]</c>: uses the Save Sphere on
    /// <c>sins00</c> (map 322) to board the airship (<c>hiku08</c>, map 194), walks to Cid (<c>id=8449</c>) to open
    /// the NavMap (<c>hiku21</c>, map 382), verifies <see cref="StateView3D.MapAssetLevel"/> matches
    /// <see cref="LocalizedAssets.MapLevel"/>, captures the main NavMap buttons, opens the destination List
    /// (Confirm on the default List button), and captures the List screen.</item>
    /// <item><c>--selftest-airship-lang=title --skip-opening [--airship-shots=DIR]</c>: waits for <c>titl00</c>
    /// (map 23) to draw its language-selected 2D title layer and captures a still.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class AirshipLanguageSelfTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;
        private const int FieldTalkScan = 0x2e; // C
        private const double StallSeconds = 5.0;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };

        private bool _titleMode, _navProbe, _orbitDone, _travelDone;
        private double _travelSpeed = -1;
        private string? _shotsDir;
        private string _shotPrefix = "airship";
        private double _started, _nextTap, _readyAt = -1, _listOpenedAt = -1;
        private bool _done, _walking, _loggedActors, _capturing, _shotMainDone, _shotListDone, _listConfirmed;
        private int _lastLoggedMap = -1, _stopIndex, _navStep;
        private ulong _w1MainHash;
        // Lane B380: orbit rate & Cid-line-to-map-change probe state
        private int _orbitPhase; // 0: start x1, 1: sample x1, 2: settle x3, 3: sample x3, 4: done
        // Lane B451: --airship-clip records each radar window as a 60 fps clip next to the CSVs
        private bool _recordClip;
        private FrameClip? _radarClip;
        private double _orbitStartAt, _orbitLastAz, _orbitDegSum, _orbitRateX1, _orbitRateX3;
        private long _orbitStartUpd;
        private bool _orbitHasAz;
        private int _travelPhase; // 0: move down 1 row, 1: confirm row -> L29, 2: wait 0.6s on L29, 3: confirm Yes, 4: wait voice/map
        private double _travelPhaseAt, _travelConfirmAt = -1, _travelVoiceDoneAt = -1;
        private long _travelConfirmUpd;
        // Lane B451: the NavMap radar's drawn sweep during the orbit probe's x1 and x3 windows
        private const string RadarAnimation = "0_7_98_144";
        private readonly List<string> _radarRows = new();
        private double _radarWindowAt = -1, _radarLastT = -1, _radarLastAng, _radarDegSum;
        private double _radarMaxStep, _radarRateX1 = -1, _radarRateX3 = -1;
        private int _radarSamples;
        private readonly bool[] _arrows = new bool[4];
        private readonly List<Vector3> _stops = new();
        private readonly SelfTestProgress _stall = new("AirshipLang");
        // Lane B459: --airship-rows=N1,N2,... moves the destination cursor down to each row (Down taps from the list's
        // first cursor) and takes P-rowN.png there, for pictures of the red route arrow over sea and land
        private int[]? _rowTargets;
        private int _rowIndex, _rowTaps;
        private double _rowSettleAt = -1;
        // Lane B400: --airship-completionist also checks the completionist mod's drawn "Left in <region>" window at
        // each cursor row (the lead's rule: the mod's own log line is not evidence of what is drawn). The Runtime
        // asmdef must not reference FFXU.Modding, so the check itself lives in the Modding assembly and registers
        // this hook (CompletionistSelfTest.InstallNavCheck): null = the drawn window matches, a string = the
        // failure to Finish on. devsave 108's checklist state at the two cursor rows of --airship-rows=1,6:
        private bool _withCompletionist;
        internal static Func<int, string?>? CompletionistNavCheck;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-lang") || GameSettings.Arg("selftest-airship-lang") != null)
                new GameObject("Airship language check").AddComponent<AirshipLanguageSelfTest>();
        }

        private void Awake()
        {
            string? mode = GameSettings.Arg("selftest-airship-lang");
            _titleMode = string.Equals(mode, "title", StringComparison.OrdinalIgnoreCase);
            _shotsDir = GameSettings.Arg("airship-shots");
            if (!string.IsNullOrEmpty(_shotsDir) && !Path.IsPathRooted(_shotsDir))
                _shotsDir = Path.Combine(Paths.Data, _shotsDir);
            string? prefix = GameSettings.Arg("airship-prefix");
            if (!string.IsNullOrEmpty(prefix)) _shotPrefix = prefix!;
            _navProbe = GameSettings.Flag("airship-navmap-probe");
            _recordClip = GameSettings.Flag("airship-clip");
            string? ts = GameSettings.Arg("airship-travel-speed");
            if (!string.IsNullOrEmpty(ts) && double.TryParse(ts, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsedTs) && parsedTs > 0)
            {
                _travelSpeed = parsedTs;
                _navProbe = true;
            }
            if (GameSettings.Flag("airship-skip-orbit")) _orbitDone = true;
            _rowTargets = ParseRows(GameSettings.Arg("airship-rows"));
            _withCompletionist = GameSettings.Flag("airship-completionist");
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_done || _capturing || GameHost.Instance is not { } host || host.Game is not { } game) return;
            var s = host.View.Current;
            if (s == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_shotMainDone && NavMapTopMenuMouseSelfTest.Active) return; // lane B587: the mouse check's own limits
            if (now - _started > 150.0) { Finish(false, $"timed out on map {s.World.Map} ({s.World.Level})"); return; }

            if (_titleMode) { DriveTitle(s, now); return; }
            DriveAirship(host, game, s, now);
        }

        private void DriveTitle(Snapshot s, double now)
        {
            if (s.World.Map != PcMenuRouting.TitleMap || StateView3D.Instance is not { } world || world.MapLevel != s.World.Level)
                return;
            if (world.MapLayersForChecks.Pending(world.MapAssetLevel)) return;
            if (_readyAt < 0) _readyAt = now;
            if (now - _readyAt < 1.2) return;

            int shownLayer = -1;
            if (s.Layers.Valid)
                foreach (var e in s.Layers.Entries)
                    if (e.Scene == s.Layers.Scene && e.Shown && shownLayer < 0) shownLayer = e.Id;

            string info = $"title map={s.World.Map} level={s.World.Level} asset={world.MapAssetLevel} lang={s.World.Language} shownLayer={shownLayer}";
            Debug.Log("ffx selftest airship-lang: " + info);
            if (!string.IsNullOrEmpty(_shotsDir))
            {
                _capturing = true;
                StartCoroutine(CaptureShot(Path.Combine(_shotsDir!, $"{_shotPrefix}-title.png"), () => Finish(true, info)));
            }
            else
            {
                Finish(true, info);
            }
        }

        private void DriveAirship(GameHost host, Interop.FfxGame game, Snapshot s, double now)
        {
            if (_walking) return;
            // lane B587: past the top menu's first picture, the mouse check owns the NavMap
            if (_shotMainDone && NavMapTopMenuMouseSelfTest.Active) return;

            if (s.World.Map != _lastLoggedMap)
            {
                if (_navProbe && _travelPhase == 4 && _travelConfirmAt > 0 && _lastLoggedMap == 382 && s.World.Map != 382)
                {
                    double dtTotal = now - _travelConfirmAt;
                    double dtVoice = _travelVoiceDoneAt > 0 ? _travelVoiceDoneAt - _travelConfirmAt : dtTotal;
                    double dtAfter = dtTotal - dtVoice;
                    string msg = FormattableString.Invariant(
                        $"travel speed={_travelSpeed:F1} voiceDone={dtVoice:F3}s newMap={dtTotal:F3}s fadeAndLoad={dtAfter:F3}s destMap={s.World.Map} ({s.World.Level}) orbitX1={_orbitRateX1:F2} orbitX3={_orbitRateX3:F2} radarX1={_radarRateX1:F2} radarX3={_radarRateX3:F2}");
                    Debug.Log("ffx selftest airship-navmap: " + msg);
                    bool ok = (_travelSpeed > 1.5 ? dtVoice < 2.0 : dtVoice < 5.0) && RadarRatesMatch();
                    Finish(ok, ok ? msg : $"dead wait after Cid's line: {msg}");
                    return;
                }
                _lastLoggedMap = s.World.Map;
                _loggedActors = false;
                _stops.Clear();
                _stopIndex = 0;
                _navStep = 0;
                Debug.Log($"ffx selftest airship-lang: entered map={s.World.Map} level={s.World.Level} story={s.World.Story} control={s.World.PlayerControl} lang={s.World.Language}");
            }

            if (s.World.Map == 382)
            {
                ReleaseArrows(game);
                if (!_navProbe && Math.Abs(game.Speed - 1.0) > 1e-6) game.SetSpeed(1.0);
                if (StateView3D.Instance is not { } world || world.MapLevel != s.World.Level) return;
                if (world.MapLayersForChecks.Pending(world.MapAssetLevel)) return;
                if (world.LayerAnimations?.Loading == true) return;

                string expectedAsset = LocalizedAssets.MapLevel(s.World.Level, s.World.Language);
                if (!string.Equals(world.MapAssetLevel, expectedAsset, StringComparison.Ordinal))
                {
                    Finish(false, $"wrong asset level: got {world.MapAssetLevel}, expected {expectedAsset} for lang={s.World.Language}");
                    return;
                }

                byte[]? w1 = null;
                for (int i = 0; i < s.Messages.Count; i++)
                {
                    var m = s.Messages[i];
                    if (m.State == 2 && m.Window == 1 && m.Text.Length > 0) w1 = m.Text;
                }

                if (!_shotMainDone)
                {
                    if (Math.Abs(game.Speed - 1.0) > 1e-6) game.SetSpeed(1.0);
                    if (w1 == null) return;
                    if (_readyAt < 0) { _readyAt = now; _w1MainHash = BytesHash(w1); return; }
                    if (now - _readyAt < 0.7) return;
                    _shotMainDone = true;
                    Debug.Log($"ffx selftest airship-lang: navmap main ready map=382 lang={s.World.Language} asset={world.MapAssetLevel} size={Screen.width}x{Screen.height} uiOverlay={MapLayers.UiOverlayActive} leftDocked={MapLayers.UiOverlayLeftDocked} shown=[{ShownLayerList(s)}]");
                    if (!string.IsNullOrEmpty(_shotsDir))
                    {
                        _capturing = true;
                        StartCoroutine(CaptureShot(Path.Combine(_shotsDir!, $"{_shotPrefix}-main.png"), () =>
                        {
                            _capturing = false;
                            _nextTap = Time.realtimeSinceStartupAsDouble + 0.25;
                        }));
                    }
                    return;
                }

                if (!_shotListDone)
                {
                    if (Math.Abs(game.Speed - 1.0) > 1e-6) game.SetSpeed(1.0);
                    bool listVisible = IsLayerShown(s, 10) || IsLayerShown(s, 11) || IsLayerShown(s, 12)
                        || (w1 != null && BytesHash(w1) != _w1MainHash);
                    if (!listVisible)
                    {
                        if (now >= _nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                        {
                            _listConfirmed = true;
                            _nextTap = now + 0.65;
                            Debug.Log($"ffx selftest airship-lang: Confirm List button (shown=[{ShownLayerList(s)}])");
                        }
                        if (_listConfirmed && now - _readyAt > 25.0)
                            Finish(false, $"List did not open after Confirm (lang={s.World.Language}, asset={world.MapAssetLevel}, shown=[{ShownLayerList(s)}])");
                        return;
                    }
                    if (_listOpenedAt < 0) _listOpenedAt = now;
                    if (now - _listOpenedAt < 1.3) return;
                    _shotListDone = true;
                    string summary = $"map=382 lang={s.World.Language} asset={world.MapAssetLevel} size={Screen.width}x{Screen.height} uiOverlay={MapLayers.UiOverlayActive} leftDocked={MapLayers.UiOverlayLeftDocked} listLayer10={IsLayerShown(s, 10)} listLayer11={IsLayerShown(s, 11)} shown=[{ShownLayerList(s)}]";
                    Debug.Log("ffx selftest airship-lang: navmap list ready " + summary);
                    Action afterList = () =>
                    {
                        _capturing = false;
                        if (_navProbe && !_orbitDone)
                        {
                            _orbitPhase = 0;
                        }
                        else if (_rowTargets != null)
                        {
                            _rowIndex = 0;
                            _rowSettleAt = -1;
                            _nextTap = Time.realtimeSinceStartupAsDouble + 0.35;
                        }
                        else if (_navProbe && _travelSpeed > 0)
                        {
                            _navStep = 0;
                            _travelPhase = 0;
                            _travelPhaseAt = Time.realtimeSinceStartupAsDouble;
                            _nextTap = _travelPhaseAt + 0.35;
                        }
                        else
                        {
                            Finish(true, summary);
                        }
                    };
                    if (!string.IsNullOrEmpty(_shotsDir))
                    {
                        _capturing = true;
                        StartCoroutine(CaptureShot(Path.Combine(_shotsDir!, $"{_shotPrefix}-list.png"), afterList));
                    }
                    else
                    {
                        afterList();
                    }
                    return;
                }

                if (_rowTargets != null)
                {
                    DriveRowShots(host, s, now);
                    return;
                }

                if (_navProbe && !_orbitDone)
                {
                    DriveOrbitProbe(game, s, now);
                    return;
                }

                if (_navProbe && _travelSpeed > 0 && !_travelDone)
                {
                    DriveTravelProbe(host, game, s, now);
                }
                return;
            }

            if (CheckStall(s, now)) return;

            // On non-bridge maps (e.g. sins00 map 322 on devsave=108): use the Save Sphere -> row 1 ("Board airship").
            if (s.World.Map != 194 && s.World.Map != 255 && s.World.Map != 374)
            {
                if (Ui.Instance?.Messages.Choices is { Cursor: >= 0 } choices && now >= _nextTap)
                {
                    if (PressRow(choices, 1))
                    {
                        _nextTap = now + 1.2;
                        Debug.Log("ffx selftest airship-lang: clicked Save Sphere row-1 (Board airship)");
                        return;
                    }
                }
                for (int i = 0; i < s.Messages.Count; i++)
                {
                    var m = s.Messages[i];
                    if (m.State == 2 && m.Window == 2 && m.Text.Length > 0)
                    {
                        if (now >= _nextTap)
                        {
                            if (_navStep == 0)
                            {
                                if (SelfTestInput.TapIfIdle(host, ScanCode.Of(Key.DownArrow)!.Value, 2))
                                {
                                    _navStep = 1;
                                    _nextTap = now + 0.35;
                                    Debug.Log("ffx selftest airship-lang: Save Sphere Down -> Board airship");
                                }
                            }
                            else
                            {
                                if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                                {
                                    _navStep = 0;
                                    _nextTap = now + 1.0;
                                    Debug.Log("ffx selftest airship-lang: Save Sphere Confirm Board airship");
                                }
                            }
                        }
                        return;
                    }
                }
                if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading) return;
                if (StateView3D.Instance?.MapLevel != s.World.Level) return;
                if (!_loggedActors && PlayerAt(s, out var spPlayer))
                {
                    _loggedActors = true;
                    foreach (var a in s.Actors)
                    {
                        if (a.Kind == 5)
                        {
                            var pos = GameStateView.FieldPoint(a.Position);
                            Debug.Log($"ffx selftest airship-lang: save sphere id={a.Id} pos={pos:F1} dist={Flat(pos - spPlayer).magnitude:F1}");
                            _stops.Add(pos);
                        }
                    }
                }
                if (_stopIndex < _stops.Count)
                {
                    game.SetSpeed(1.5);
                    _walking = true;
                    var dest = _stops[_stopIndex++];
                    StartCoroutine(WalkToPoint(host, dest, _stopIndex));
                }
                else if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
                {
                    _nextTap = now + 0.45;
                }
                return;
            }

            if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading)
            {
                if (!s.World.MapChange && !s.World.SceneLoading && now >= _nextTap && HasWaitingPlainMessage(s)
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 1))
                    _nextTap = now + 0.35;
                return;
            }

            if (StateView3D.Instance?.MapLevel != s.World.Level) return;

            if (!_loggedActors && PlayerAt(s, out var playerPos))
            {
                _loggedActors = true;
                var candidates = new List<(float Dist, Vector3 Pos, int Id)>();
                foreach (var a in s.Actors)
                {
                    if (a.Kind != 2) continue;
                    var pos = GameStateView.FieldPoint(a.Position);
                    float d = Flat(pos - playerPos).magnitude;
                    if (d > 0.5f && d < 260f) candidates.Add((d, pos, a.Id));
                }
                candidates.Sort((a, b) => a.Id == 8449 ? -1 : b.Id == 8449 ? 1 : a.Dist.CompareTo(b.Dist));
                foreach (var c in candidates)
                {
                    Debug.Log($"ffx selftest airship-lang: bridge npc id={c.Id} pos={c.Pos:F1} dist={c.Dist:F1}");
                    _stops.Add(c.Pos);
                }
            }

            if (_stopIndex < _stops.Count)
            {
                game.SetSpeed(1.5);
                _walking = true;
                var dest = _stops[_stopIndex++];
                StartCoroutine(WalkToPoint(host, dest, _stopIndex));
            }
            else if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
            {
                _nextTap = now + 0.45;
            }
        }

        private void DriveOrbitProbe(Interop.FfxGame game, Snapshot s, double now)
        {
            if (!s.Camera.Valid) return;
            var eye = s.Camera.Eye;
            var target = s.Camera.Target;
            double az = Math.Atan2(eye.z - target.z, eye.x - target.x) * (180.0 / Math.PI);

            if (_orbitPhase == 0)
            {
                game.SetSpeed(1.0);
                // Wait for worker 0 e8's 30-frame ease (~1.0 s + settle) to finish and enter the steady 15 deg/s loop.
                if (now - _listOpenedAt < 4.0) return;
                _orbitStartAt = now;
                _orbitStartUpd = s.Update;
                _orbitDegSum = 0;
                _orbitLastAz = az;
                _orbitHasAz = true;
                _orbitPhase = 1;
                return;
            }
            if (_orbitPhase == 1)
            {
                if (_orbitHasAz) _orbitDegSum += Mathf.DeltaAngle((float)_orbitLastAz, (float)az);
                _orbitLastAz = az;
                SampleRadar(now);
                double dt = now - _orbitStartAt;
                if (dt >= 3.0)
                {
                    _orbitRateX1 = Math.Abs(_orbitDegSum) / dt;
                    long upds = s.Update - _orbitStartUpd;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx selftest airship-navmap: orbit x1: rate={_orbitRateX1:F2} deg/s (deg={_orbitDegSum:F1}, dt={dt:F3}s, updates={upds})"));
                    EndRadarWindow(now, "x1");
                    game.SetSpeed(3.0);
                    _orbitStartAt = now;
                    _orbitPhase = 2;
                }
                return;
            }
            if (_orbitPhase == 2)
            {
                if (now - _orbitStartAt >= 0.35)
                {
                    _orbitStartAt = now;
                    _orbitStartUpd = s.Update;
                    _orbitDegSum = 0;
                    _orbitLastAz = az;
                    _orbitHasAz = true;
                    _orbitPhase = 3;
                }
                return;
            }
            if (_orbitPhase == 3)
            {
                if (_orbitHasAz) _orbitDegSum += Mathf.DeltaAngle((float)_orbitLastAz, (float)az);
                _orbitLastAz = az;
                SampleRadar(now);
                double dt = now - _orbitStartAt;
                if (dt >= 3.0)
                {
                    _orbitRateX3 = Math.Abs(_orbitDegSum) / dt;
                    long upds = s.Update - _orbitStartUpd;
                    double ratio = _orbitRateX1 > 0.1 ? _orbitRateX3 / _orbitRateX1 : 0.0;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx selftest airship-navmap: orbit x3: rate={_orbitRateX3:F2} deg/s (deg={_orbitDegSum:F1}, dt={dt:F3}s, updates={upds}, ratio={ratio:F2})"));
                    EndRadarWindow(now, "x3");
                    game.SetSpeed(1.0);
                    _orbitPhase = 4;
                    _orbitDone = true;
                    _navStep = 0;
                    _travelPhase = 0;
                    _travelPhaseAt = now;
                    _nextTap = now + 0.35;
                    if (_orbitRateX1 < 10.0 || _orbitRateX1 > 20.0 || ratio < 0.85 || ratio > 1.15)
                        Finish(false, FormattableString.Invariant($"orbit speed mismatch: x1={_orbitRateX1:F2} deg/s, x3={_orbitRateX3:F2} deg/s, ratio={ratio:F2}"));
                    else if (!RadarRatesMatch())
                        Finish(false, FormattableString.Invariant($"radar speed mismatch: x1={_radarRateX1:F2} frames/s, x3={_radarRateX3:F2} frames/s"));
                    else if (_travelSpeed <= 0)
                        Finish(true, FormattableString.Invariant($"orbit ok: x1={_orbitRateX1:F2} deg/s, x3={_orbitRateX3:F2} deg/s, ratio={ratio:F2}; radar x1={_radarRateX1:F2} frames/s, x3={_radarRateX3:F2} frames/s"));
                }
            }
        }

        /// <summary>Lane B451: one drawn frame of the radar's playhead during an orbit window (armed by the first
        /// sample, ended by <see cref="EndRadarWindow"/>): its drawn angle, the per-draw frame step, and a CSV of
        /// every drawn frame when shots are asked.</summary>
        private void SampleRadar(double now)
        {
            if (StateView3D.Instance is not { } world) return;
            var radar = world.LayerAnimations?.FindForTest(RadarAnimation);
            if (radar == null || radar.Frames.Length < 2) return;
            double ang = radar.Position / radar.Frames.Length * 360.0;
            if (_radarWindowAt < 0)
            {
                _radarWindowAt = now; _radarLastT = now; _radarLastAng = ang;
                _radarDegSum = 0; _radarMaxStep = 0; _radarSamples = 0;
                _radarRows.Clear();
                _radarRows.Add("t,angle_deg,frame,blend");
                if (_recordClip && !string.IsNullOrEmpty(_shotsDir))
                {
                    // The window's tag follows the orbit phase it samples in (1: x1, 3: x3).
                    string tag = _orbitPhase == 3 ? "x3" : "x1";
                    _radarClip = new FrameClip(Path.Combine(_shotsDir!, $"clip-radar-{tag}"), 300);
                    StartCoroutine(RecordRadarClip());
                }
                return;
            }
            double dt = now - _radarLastT;
            if (dt > 0)
                _radarMaxStep = Math.Max(_radarMaxStep, Math.Abs(Mathf.DeltaAngle((float)_radarLastAng, (float)ang)) / 360.0 * radar.Frames.Length);
            _radarDegSum += Mathf.DeltaAngle((float)_radarLastAng, (float)ang);
            _radarLastAng = ang; _radarLastT = now; _radarSamples++;
            if (_radarRows.Count < 4000)
                _radarRows.Add(FormattableString.Invariant($"{now - _radarWindowAt:F3},{ang:F1},{radar.DisplayFrame},{radar.BlendWeight:F3}"));
        }

        /// <summary>Lane B455: one picture per drawn frame while a radar window's clip is open, each logged with the
        /// game's update number (the column is called <c>update</c>; B451 wrote the frame counter there). A picture is
        /// taken only after <see cref="WaitForEndOfFrame"/>, when the frame is drawn: this check samples in LateUpdate,
        /// where FrameClip refuses a frame (every frame of B451's clips was near black).</summary>
        private IEnumerator RecordRadarClip()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (_radarClip != null)
            {
                yield return endOfFrame;
                _radarClip?.Frame(GameHost.Instance?.View.Current?.Update ?? 0);
            }
        }

        private void EndRadarWindow(double now, string tag)
        {
            if (_radarWindowAt < 0 || _radarSamples < 10)
            {
                _radarWindowAt = -1;
                _radarClip?.Close();
                _radarClip = null;
                return;
            }
            double dt = now - _radarWindowAt;
            double framesPerSec = _radarDegSum / 360.0 / Math.Max(dt, 1e-6);
            double degPerSec = Math.Abs(_radarDegSum) / Math.Max(dt, 1e-6);
            if (tag == "x1") _radarRateX1 = framesPerSec; else _radarRateX3 = framesPerSec;
            Debug.Log(FormattableString.Invariant(
                $"ffx selftest airship-navmap: radar {tag}: rate={framesPerSec:F2} frames/s ({degPerSec:F1} deg/s) dt={dt:F3}s draws={_radarSamples} ({_radarSamples / Math.Max(dt, 1e-6):F1} fps) maxStep={_radarMaxStep:F2} frame"));
            if (!string.IsNullOrEmpty(_shotsDir))
            {
                try { File.WriteAllLines(Path.Combine(_shotsDir!, $"radar-{tag}.csv"), _radarRows); }
                catch (Exception e) { Debug.LogWarning($"ffx selftest airship-navmap: radar csv: {e.Message}"); }
                if (_radarClip != null)
                    Debug.Log(FormattableString.Invariant(
                        $"ffx selftest airship-navmap: radar {tag} clip: {_radarClip.Frames} frames written ({_radarClip.Skipped} skipped, {_radarClip.Refused} refused) in {Path.Combine(_shotsDir!, $"clip-radar-{tag}")}"));
            }
            _radarClip?.Close();
            _radarClip = null;
            _radarWindowAt = -1;
        }

        private bool RadarRatesMatch() =>
            _radarRateX1 > 0 && _radarRateX3 > 0 && Math.Abs(_radarRateX3 / _radarRateX1 - 1.0) <= 0.15;

        private void DriveTravelProbe(GameHost host, Interop.FfxGame game, Snapshot s, double now)
        {
            if (Math.Abs(game.Speed - _travelSpeed) > 1e-6) game.SetSpeed(_travelSpeed);
            if (_travelPhase == 0)
            {
                // Move down 2 rows to Besaid Island (avoids Sin's extra confirmation / special path).
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, ScanCode.Of(Key.DownArrow)!.Value, 2))
                {
                    _navStep++;
                    _nextTap = now + 0.30;
                    if (_navStep >= 2) { _travelPhase = 1; _travelPhaseAt = now; }
                }
                return;
            }
            if (_travelPhase == 1)
            {
                if (IsLayerShown(s, 29))
                {
                    _travelPhase = 2;
                    _travelPhaseAt = now;
                    Debug.Log($"ffx selftest airship-navmap: Yes/No popup L29 shown at speed={_travelSpeed:F1}");
                    return;
                }
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                    _nextTap = now + 0.65;
                if (now - _travelPhaseAt > 10.0)
                    Finish(false, "Yes/No popup L29 did not appear after Confirm on destination row");
                return;
            }
            if (_travelPhase == 2)
            {
                // Dwell 0.6 s real time on L29 (reproducing owner timing where Window 1 ticks_open grows before Confirm).
                if (now - _travelPhaseAt >= 0.6)
                {
                    _travelPhase = 3;
                    _nextTap = now;
                }
                return;
            }
            if (_travelPhase == 3)
            {
                if (!IsLayerShown(s, 29))
                {
                    _travelConfirmAt = now;
                    _travelConfirmUpd = s.Update;
                    _travelVoiceDoneAt = -1;
                    _travelPhase = 4;
                    Debug.Log($"ffx selftest airship-navmap: Yes confirmed (L29 hidden) at speed={_travelSpeed:F1}, upd={_travelConfirmUpd}");
                    return;
                }
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                    _nextTap = now + 0.5;
                return;
            }
            if (_travelPhase == 4)
            {
                if (_travelVoiceDoneAt < 0 && !IsLayerShown(s, 0) && !IsLayerShown(s, 1))
                {
                    _travelVoiceDoneAt = now;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx selftest airship-navmap: Cid voice done (L0/L1 hidden) after {_travelVoiceDoneAt - _travelConfirmAt:F3}s (upd +{s.Update - _travelConfirmUpd})"));
                }
                if (now - _travelConfirmAt > 15.0)
                    Finish(false, $"map did not change within 15 s after confirming destination at speed={_travelSpeed:F1}");
            }
        }

        /// <summary>Lane B459: the rows of <c>--airship-rows=N1,N2,...</c> (ascending, each 0..30), or null.</summary>
        internal static int[]? ParseRows(string? arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) return null;
            var rows = new List<int>();
            foreach (var part in arg!.Split(','))
                if (int.TryParse(part.Trim(), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int r) && r >= 0 && r <= 30)
                    rows.Add(r);
            rows.Sort();
            return rows.Count > 0 ? rows.ToArray() : null;
        }

        private void DriveRowShots(GameHost host, Snapshot s, double now)
        {
            var rows = _rowTargets!;
            if (_rowIndex >= rows.Length)
            {
                Finish(true, $"row pictures {string.Join(",", rows)} taken");
                return;
            }
            if (_rowTaps < rows[_rowIndex])
            {
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, ScanCode.Of(Key.DownArrow)!.Value, 2))
                {
                    _rowTaps++;
                    _nextTap = now + 0.35;
                    _rowSettleAt = -1;
                }
                return;
            }
            if (_rowSettleAt < 0) { _rowSettleAt = now; return; }
            // the route arrow turns to the new destination over about a second
            if (now - _rowSettleAt < 1.6) return;
            int row = rows[_rowIndex++];
            Debug.Log($"ffx selftest airship-lang: row {row} shown=[{ShownLayerList(s)}]");
            if (_withCompletionist && CompletionistNavCheck is { } check)
            {
                string? bad = check(row);
                if (bad != null) { Finish(false, bad); return; }
            }
            if (_done || string.IsNullOrEmpty(_shotsDir)) return;
            _capturing = true;
            StartCoroutine(CaptureShot(Path.Combine(_shotsDir!, $"{_shotPrefix}-row{row}.png"), () =>
            {
                _capturing = false;
                _nextTap = Time.realtimeSinceStartupAsDouble + 0.25;
            }));
        }

        private static bool PressRow(MenuList list, int row)
        {
            var element = list.Root.Q($"row-{row}");
            if (element == null || element.worldBound.width < 1) return false;
            var at = element.worldBound.center;
            var touch = new Touch { fingerId = 0, phase = UnityEngine.TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
            using (var down = PointerDownEvent.GetPooled(touch, default)) { down.target = element; element.SendEvent(down); }
            touch.phase = UnityEngine.TouchPhase.Ended;
            using (var up = PointerUpEvent.GetPooled(touch, default)) { up.target = element; element.SendEvent(up); }
            return true;
        }

        private static bool IsLayerShown(Snapshot s, int id)
        {
            if (!s.Layers.Valid) return false;
            foreach (var e in s.Layers.Entries)
                if (e.Scene == s.Layers.Scene && e.Id == id && e.Shown) return true;
            return false;
        }

        private static string ShownLayerList(Snapshot s)
        {
            if (!s.Layers.Valid) return "";
            var sb = new System.Text.StringBuilder();
            foreach (var e in s.Layers.Entries)
            {
                if (e.Scene == s.Layers.Scene && e.Shown)
                {
                    if (sb.Length > 0) sb.Append(',');
                    sb.Append(e.Id);
                }
            }
            return sb.ToString();
        }

        private IEnumerator WalkToPoint(GameHost host, Vector3 goal, int stopNumber)
        {
            var s0 = host.View.Current!;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(from), s0.World.Map);
            if (data?.Walk == null || !PlayerAt(s0, out var start))
            { _walking = false; Finish(false, $"{from} has no walkmesh or player"); yield break; }
            var way = Route(data.Walk, start, goal);
            if (way.Count == 0) { _walking = false; yield break; }

            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble, nextTalk = progressed + 0.25, arrivedAt = -1;
            bool flipped = false;
            while (!_done && host.View.Current is { } s)
            {
                if (s.World.Level != from || s.World.MapChange) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p)) { Steer(host, Vector3.zero, side); break; }
                if (now >= nextTalk && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2)) nextTalk = now + 0.35;
                float distToGoal = Flat(goal - p).magnitude;
                if (distToGoal < 10f)
                {
                    if (arrivedAt < 0) arrivedAt = now;
                    if (now - arrivedAt > 1.2) break;
                    Steer(host, Flat(goal - p), side);
                    yield return null;
                    continue;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                float left = distToGoal + (way.Count - 1 - near) * 1000f;
                if (left < best - 1) { best = left; progressed = now; }
                else if (!flipped && now - progressed > 2.0) { flipped = true; side = -side; best = float.MaxValue; progressed = now; }
                else if (now - progressed > StallSeconds) break;
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            _walking = false;
        }

        private bool CheckStall(Snapshot s, double now)
        {
            ulong h = 14695981039346656037UL;
            h = (h ^ s.World.Map) * 1099511628211UL;
            h = (h ^ s.World.Story) * 1099511628211UL;
            h = (h ^ (s.World.PlayerControl ? 1UL : 0UL)) * 1099511628211UL;
            if (PlayerAt(s, out var p))
            {
                h = (h ^ (ulong)(int)Math.Round(p.x * 2)) * 1099511628211UL;
                h = (h ^ (ulong)(int)Math.Round(p.z * 2)) * 1099511628211UL;
            }
            if (!s.World.PlayerControl && s.World.Map != 0) h = (h ^ s.World.EventFrame) * 1099511628211UL;
            if (!_stall.Check(now, $"airship-lang map {s.World.Map}", unchecked((long)h), () => $"map={s.World.Map} level={s.World.Level} ctrl={s.World.PlayerControl}"))
                return false;
            Finish(false, _stall.Message);
            return true;
        }

        private IEnumerator CaptureShot(string path, Action onDone)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest airship-lang: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
            onDone();
        }

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            if (GameHost.Instance?.Game is { } game) ReleaseArrows(game);
            Debug.Log($"ffx selftest airship-lang: {(pass ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 1) { position = GameStateView.FieldPoint(a.Position); return true; }
            position = Vector3.zero;
            return false;
        }

        private static bool HasWaitingPlainMessage(Snapshot s)
        {
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 2 && (m.Mode & 0x10) != 0 && (m.Mode & 0x22) == 0 && m.Choice < 0 && m.Text.Length > 0)
                    return true;
            }
            return false;
        }

        private static ulong BytesHash(byte[] bytes)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < bytes.Length; i++) h = (h ^ bytes[i]) * 1099511628211UL;
            return h;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > .38f); Hold(host, 1, ahead < -.38f); Hold(host, 2, across < -.38f); Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private void ReleaseArrows(Interop.FfxGame game)
        {
            for (int i = 0; i < _arrows.Length; i++)
            {
                if (!_arrows[i]) continue;
                _arrows[i] = false;
                if (ScanCode.Of(Arrows[i]) is int scan) game.ScanInput(scan, false);
            }
        }

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);
    }
}
