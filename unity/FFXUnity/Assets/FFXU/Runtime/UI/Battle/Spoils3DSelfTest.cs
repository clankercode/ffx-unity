#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B107's live verification check: <c>--selftest-drops-3d --devsave=7 --battle=8,0,4</c>.
    /// <list type="bullet">
    /// <item><c>--drops-3d-shots=DIR</c>: fights a real battle (8,0,4 Garuda = 100% item + 100% equipment drop),
    /// captures the live results screen, checks layout/cleanup, and optionally saves the survey options + gear exchange
    /// (<c>--drops-3d-survey=DIR</c>).</item>
    /// <item><c>--drops-3d-clip=DIR</c>: captures every rendered frame at 60 fps from the battle-end fade through
    /// results opening and 2.5 s of 3D spoil rotation.</item>
    /// <item><c>--drops-3d-cost</c>: uncapped 3 rounds × 4 s alternating 3D spoils off vs on, reporting main-thread
    /// work (minus waits), render thread, GPU, and frame gap as mean/p95/p99, plus opening-frame time and managed
    /// bytes per frame (the shared AllocCounter; "allocation: not measurable in this build" where a build has no source).</item>
    /// <item><c>--drops-3d-leak=N</c>: runs N consecutive real battles (20 for sign-off), checking that every close
    /// leaves no spoil render texture, stage or model alive (counted by name among Unity's objects), that the
    /// render texture count is not still growing at the last close, and what memory did. Fastest with
    /// <c>--speed=4</c> (about 160 s for 20 battles); at x1 the check allows 240 s plus 35 s per battle.</item>
    /// </list>
    /// </summary>
    internal sealed class Spoils3DSelfTest : MonoBehaviour
    {
        private const int ConfirmKey = 0x1c;
        private int _phase, _frame, _shots, _shotFrame, _leakTarget, _leakDone;
        private double _started, _entered, _readySince = -1, _battleCleanSince = -1, _nextTap, _progressAt;
        private double _limit;
        private uint _lastUpdate;
        private bool _finish, _cost, _costStarted, _clipActive, _clipDone;
        private UnityEngine.Camera? _restingCam;
        private bool _restingCamWas;
        private long _fallbackBefore;
        private int _fallbackFrames;
        private string? _shotDir, _surveyDir, _clipDir;
        private FrameClip? _clip;
        private double _firstOpenMs, _firstOpenSpoilsMs;
        private int _battle1Rts = -1, _battle20Rts = -1, _peakRts = -1;
        private long _battle1Mem = -1, _battle20Mem = -1;
        // Leak check: render textures alive at each close by name (now, at the close before, at the first close).
        private Dictionary<string, int> _rtNow = new(), _rtPrev = new(), _rtFirst = new();
        private string _costSummary = "";
        // Lane B182 (--drops-3d-fill): every frame from the results opening until all is counted (the owner's
        // "framey while it fills and the S.Lv bars rise"): the work, the screen's own Render/Tick share, GC.
        private bool _fill;
        private ProfilerRecorder _fMain, _fRender, _fGpu, _fPresentWait, _fTargetWait;
        private readonly List<double> _fillMain = new(4096), _fillRenderThread = new(4096), _fillGpu = new(4096),
            _fillGap = new(4096), _fillView = new(4096);
        private readonly List<(double Ms, uint State, double At)> _fillWorst = new();
        private long _fillGcLast, _fillGcBytes, _fillViewLast, _fillOwnLast;
        private int _fillGcFrames;
        // what the frames were made of (the UI Toolkit panels' own time, collections) and how evenly the counts moved:
        // per frame while any count was behind the game's, the distance shown that frame (0 = a frame with no motion)
        private readonly List<double> _fillPanel = new(4096), _fillStep = new(4096);
        private readonly List<(double Gap, double Work, double Panel, bool Gc, uint State, double At)> _fillGaps = new();
        private PcMenuMeasurements? _fillLoop;
        private bool _fillOwnLoop;
        private int _fillGcCount, _fillCollectFrames;
        private double _fillStarted, _fillStateSince;
        private uint _fillState = uint.MaxValue;
        private SurveyProceduralItems? _procItems;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-drops-3d")) return;
            new GameObject("Drops 3D check").AddComponent<Spoils3DSelfTest>();
        }

        private void Awake()
        {
            _started = _entered = _progressAt = Time.realtimeSinceStartupAsDouble;
            _cost = GameSettings.Flag("drops-3d-cost");
            _fill = GameSettings.Flag("drops-3d-fill");
            _leakTarget = GameSettings.Int("drops-3d-leak", 0);
            // Read the time limit once. A leak check runs whole battles one after another (about 25 s each at x1 on a
            // busy box), so its limit grows with their number; 280 s is for the modes that fight one battle.
            int limit = GameSettings.Int("selftest-timeout", 280);
            _limit = _leakTarget > 0 ? Math.Max(limit, 240 + 35 * _leakTarget) : limit;
            if (GameSettings.Arg("drops-3d-shots") is { } sdir)
                _shotDir = Path.IsPathRooted(sdir) ? sdir : Path.Combine(Paths.Data, sdir);
            // lane B590: the survey's staged drop shows these weapon models (--drops-3d-models=064,061,...), and
            // --drops-3d-legacy draws them as the stage did before lane B590 (no per-draw skinning flag, bind-pose bounds)
            SpoilsModelStage.LegacySkinningForTest = GameSettings.Flag("drops-3d-legacy");
            if (GameSettings.Arg("drops-3d-survey") is { } svdir)
                _surveyDir = Path.IsPathRooted(svdir) ? svdir : Path.Combine(Paths.Data, svdir);
            if (GameSettings.Arg("drops-3d-clip") is { } cdir)
            {
                _clipDir = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
            }
        }

        private void OnDestroy()
        {
            RestoreRestingCamera();
            SpoilsModelStage.SuppressRender = false;
            BattleEndView.CountAllocations = false;
            if (_fillOwnLoop) { _fillLoop?.Dispose(); _fillLoop = null; }
            _procItems?.Dispose();
            _procItems = null;
            _clip?.Close();
        }

        private void RestoreRestingCamera()
        {
            if (_restingCam != null)
            {
                _restingCam.enabled = _restingCamWas;
                _restingCam = null;
            }
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > _limit)
            {
                var st = host.View.Current?.Menus.BattleEnd;
                Finish(false, $"timed out in phase {_phase} (battles {_leakDone}/{_leakTarget}, endOpen={st?.Open}, state=0x{st?.State:x})");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s) return;
            _frame++;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (!_costStarted && now - _progressAt > 8.0)
            {
                Finish(false, $"game update stalled at {s.Update} in phase {_phase}");
                return;
            }

            var end = s.Menus.BattleEnd;
            var view = ui.Battle.End;
            bool classic = Looks.LiveLook.Classic;

            // Start 60 fps clip capture on the battle-end fade so the results screen opening is caught cleanly.
            bool fadeOut = ResultsBackdropCapture.HasFadeOut(s, Effects.EffectsRuntime.Instance?.Fade.Visible == true);
            if (_phase == 1 && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                && ResultsBackdropCapture.IsBattleMap(s.World.Level) && !fadeOut)
            {
                if (_battleCleanSince < 0) _battleCleanSince = now;
            }
            if (_clipDir != null && _clip == null && !_clipDone && _phase == 1
                && _battleCleanSince >= 0 && now - _battleCleanSince > 1.5 && fadeOut)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                _clip = new FrameClip(_clipDir, 900);
                _clipActive = true;
                StartCoroutine(RecordClip());
                Debug.Log($"ffx drops-3d: clip recording started at update {s.Update}");
            }

            switch (_phase)
            {
                // Phase 0: wait for clean overworld, then start battle.
                case 0 when FieldReady(s, now) && (_leakDone > 0 || _frame > 30):
                {
                    string[] parts = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field)
                        || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    _battleCleanSince = -1;
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue battle"); break; }
                    Next(now);
                    break;
                }

                // Phase 1: fight until BattleEnd opens.
                case 1 when end.Open && view.Open && _fill:
                    StartFill(view, now);
                    _phase = 50;
                    _entered = now;
                    break;
                case 1 when end.Open && view.Open:
                    _firstOpenMs = view.FirstOpenMs;
                    _firstOpenSpoilsMs = view.FirstOpenSpoilsMs;
                    Debug.Log($"ffx drops-3d: results opened at update {s.Update}; firstOpenMs={F(_firstOpenMs)} (spoils {F(_firstOpenSpoilsMs)}), "
                        + $"items={end.Items.Count}, gear={end.GearSpoils.Count}, models={view.SpoilModelCount}, "
                        + $"tiles={view.VisibleSpoilTiles}, shown={view.ModelsShown}, classic={classic}");
                    Next(now);
                    break;
                case 1 when s.World.Battle && now >= _nextTap:
                    Tap(host, now, _leakTarget > 0 ? 0.15 : 0.30);
                    break;

                // Phase 2: settle AP/gil counts to state 0x1a and wait for 3D models and 2D item icons to be ready.
                case 2:
                {
                    if (!end.Open && !s.World.Battle) { Finish(false, "results closed before inspection"); break; }
                    var r = BattleData.Shared.Results;
                    bool settled = r.Done && end.State == 0x1a && now - _entered > (_leakTarget > 0 ? 0.45 : 1.0);
                    bool models3d = SpoilsModelRules.Active();
                    bool modelsReady = !models3d || view.SpoilModelCount == 0
                        || (view.ModelsStage.ReadyCount > 0 && view.ModelsStage.AtlasDraws >= 2);
                    bool iconsReady = end.Items.Count == 0 || ItemIcons.Ready || StateView3D.Instance?.Library is not { Open: true };
                    if (settled && ((modelsReady && iconsReady) || now - _entered > 8.0))
                    {
                        if (models3d && view.SpoilModelCount > 0 && view.ModelsStage.ReadyCount == 0)
                        { Finish(false, $"3D spoil model did not render within 8 s (models={view.SpoilModelCount})"); break; }
                        if (!models3d && (view.ModelsShown || view.ModelsStage.HasRenderTarget))
                        { Finish(false, $"3D spoils are off (classic={classic}) but shown or an RT is allocated"); break; }
                        if (end.Items.Count > 0 && StateView3D.Instance?.Library is { Open: true } && !ItemIcons.Ready)
                        { Finish(false, "2D item icon atlas did not decode within 8 s"); break; }
                        if (!view.SpoilsFit || !view.SpoilTilesClearText)
                        { Finish(false, $"spoil layout failed (fit={view.SpoilsFit}, clear={view.SpoilTilesClearText})"); break; }

                        if (_leakTarget > 0)
                        {
                            Tap(host, now, 0.3);
                            _phase = 20;
                            _entered = now;
                            break;
                        }
                        if (_cost) { _phase = 10; _entered = now; break; }
                        if (_shotDir != null) { _phase = 3; _entered = now; break; }
                        if (_clipActive) { _phase = 5; _entered = now; break; }
                        Tap(host, now, 0.4); _phase = 6; _entered = now;
                    }
                    else if ((!r.Done || end.State < 0x1a) && now - _entered > 0.6 && now >= _nextTap)
                    {
                        Tap(host, now, _leakTarget > 0 ? 0.35 : 0.7);
                    }
                    break;
                }

                // Phase 50 (--drops-3d-fill): sample every frame until everything is counted; Confirm only when the
                // game waits between pages (never inside a count, which it would skip).
                case 50:
                    if (!end.Open) { Finish(false, "results closed during the fill measurement"); break; }
                    SampleFill(view, end.State, now);
                    if (end.State != _fillState) { _fillState = end.State; _fillStateSince = now; }
                    var fr = BattleData.Shared.Results;
                    bool countingNow = end.State >= 0xb && end.State <= 0xd || end.State >= 0x14 && end.State <= 0x18;
                    if (fr.Done && end.State >= 0x1a && now - _fillStateSince > 0.5) { EndFill(view, classic); break; }
                    if (now - _fillStarted > 40) { EndFill(view, classic); break; }
                    if (!countingNow && now - _fillStateSince > 1.2 && now >= _nextTap) Tap(host, now, 1.2);
                    break;

                // Phase 3: capture live real battle drop screenshot.
                case 3 when now - _entered > 0.4:
                {
                    string look = classic ? "classic" : "remastered";
                    string aspect = AspectTag();
                    Shot(_shotDir!, $"real-drop-{look}-{aspect}");
                    _shotFrame = _frame;
                    Debug.Log($"ffx drops-3d: shot real-drop-{look}-{aspect} (ready={view.ModelsStage.ReadyCount}, "
                        + $"draws={view.ModelsStage.AtlasDraws}, fallback={view.ModelsStage.FallbackDraws}, "
                        + $"itemIconsReady={ItemIcons.Ready}, fit={view.SpoilsFit}, "
                        + $"clear={view.SpoilTilesClearText}, " + Geometry(view) + $", menuBackground={PcMenuBackdrop.Settings.Mode})");
                    // Lane B182: hover the first piece of gear won; its card (abilities, stats, owner) is pictured next
                    if (end.GearSpoils.Count > 0) { view.HoverGearRowForTest(0); _phase = 60; _entered = now; break; }
                    _phase = 4;
                    break;
                }

                // Phases 60-61 (lane B182; 30-36 are the survey's): the hovered piece's card shows, beside its row, with the
                // owner in the row.
                case 60 when now - _entered > 0.5:
                {
                    string look = classic ? "classic" : "remastered";
                    string owner = view.GearOwnerText(0), card = view.CardText;
                    if (view.CardRow != 0) { Finish(false, $"hover card not shown for row 0 (card row {view.CardRow})"); break; }
                    Shot(_shotDir!, $"card-{look}-{AspectTag()}");
                    _shotFrame = _frame;
                    Debug.Log($"ffx drops-3d: card row 0: owner '{owner}', card '{card}'");
                    _phase = 61;
                    break;
                }
                case 61 when _frame > _shotFrame + 2:
                    view.HoverGearRowForTest(-1);
                    _phase = 4;
                    break;

                // Phase 4: exercise the resting-camera fallback once (as under Blur/Dim backdrop), then close results.
                case 4 when _frame > _shotFrame + 2:
                    if (SpoilsModelRules.Active() && view.ModelsStage.ReadyCount > 0
                        && StateView3D.ClassicCamera is { enabled: true } cam)
                    {
                        _restingCam = cam;
                        _restingCamWas = cam.enabled;
                        _fallbackBefore = view.ModelsStage.FallbackDraws;
                        _fallbackFrames = 0;
                        cam.enabled = false;
                        _phase = 42;
                        _entered = now;
                        break;
                    }
                    Tap(host, now, 0.4);
                    _phase = 6;
                    _entered = now;
                    break;

                // Phase 42: hold ClassicCamera resting for a few frames and verify FallbackDraws increments.
                case 42:
                    _fallbackFrames++;
                    if (view.ModelsStage.FallbackDraws > _fallbackBefore)
                    {
                        RestoreRestingCamera();
                        Debug.Log($"ffx drops-3d: resting-camera fallback verified (fallback={view.ModelsStage.FallbackDraws}, "
                            + $"draws={view.ModelsStage.AtlasDraws}, frames={_fallbackFrames})");
                        Tap(host, now, 0.4);
                        _phase = 6;
                        _entered = now;
                    }
                    else if (_fallbackFrames >= 12)
                    {
                        RestoreRestingCamera();
                        Finish(false, $"resting-camera fallback did not draw after {_fallbackFrames} frames (fallback={view.ModelsStage.FallbackDraws})");
                    }
                    break;

                // Phase 5: hold ~2.5 s on live results for 60 fps rotation clip, then close.
                case 5 when now - _entered > 2.5:
                    Tap(host, now, 0.4);
                    _phase = 6;
                    _entered = now;
                    break;

                // Phase 6: wait for results screen to close and assert zero leftover RT/instances.
                case 6 when !end.Open && !view.Open:
                    if (view.ModelsStage.HasRenderTarget || view.ModelsStage.ActiveInstanceCount != 0)
                    {
                        Finish(false, $"cleanup leak on close (rt={view.ModelsStage.HasRenderTarget}, inst={view.ModelsStage.ActiveInstanceCount})");
                        break;
                    }
                    Debug.Log($"ffx drops-3d: close cleanup verified (rt=False, inst=0, firstOpenMs={F(_firstOpenMs)})");
                    if (_surveyDir != null && SpoilsModelRules.Active())
                    {
                        StageSurveyDrop(s, view, Stress ? GameMostGear : 0);
                        view.SurveyItemOption = 0;
                        _phase = 30;
                        _entered = now;
                    }
                    else if (_clipActive)
                    {
                        _phase = 9;
                        _entered = now;
                    }
                    else
                    {
                        Finish(true, BuildSummary(classic));
                    }
                    break;
                case 6 when end.Open && now - _entered > 2.0 && now >= _nextTap:
                    Tap(host, now, 0.5);
                    break;

                // Phase 9: keep recording clip ~1.0 s after results close, then drain.
                case 9 when now - _entered > 1.0:
                    _clipActive = false;
                    _clipDone = true;
                    StartCoroutine(DrainClipAndFinish(classic));
                    _phase = 99;
                    break;

                // Phase 10: uncapped frame-work cost benchmark (3D spoils OFF vs ON).
                case 10 when !_costStarted:
                    _costStarted = true;
                    StartCoroutine(RunCost(view, classic));
                    break;

                // Phase 20: 20-battle leak check close, wait 1 frame for Unity end-of-frame Object.Destroy, then verify.
                case 20 when !end.Open && !view.Open:
                    _shotFrame = _frame;
                    _phase = 21;
                    _entered = now;
                    break;
                case 20 when end.Open && now - _entered > 1.5 && now >= _nextTap:
                    Tap(host, now, 0.4);
                    break;
                case 21 when _frame > _shotFrame + 1:
                {
                    if (view.ModelsStage.HasRenderTarget || view.ModelsStage.ActiveInstanceCount != 0)
                    {
                        Finish(false, $"leak at battle {_leakDone + 1}: rt={view.ModelsStage.HasRenderTarget}, inst={view.ModelsStage.ActiveInstanceCount}");
                        break;
                    }
                    int rts = CountRenderTextures(out string own);
                    if (own.Length != 0)
                    {
                        Finish(false, $"leak at battle {_leakDone + 1}: the stage dropped its references, but Unity still holds {own}");
                        break;
                    }
                    _leakDone++;
                    long mem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                    if (_leakDone == 1)
                    {
                        _battle1Rts = _peakRts = rts;
                        _battle1Mem = mem;
                        foreach (var kv in _rtNow) _rtFirst[kv.Key] = kv.Value;
                    }
                    else if (rts > _peakRts) _peakRts = rts;
                    _battle20Rts = rts;
                    _battle20Mem = mem;
                    // the first close lists every render texture alive, later ones what changed since the close before
                    string textures = _leakDone == 1 ? RenderTextureList(_rtNow) : Against(_rtNow, _rtPrev);
                    (_rtPrev, _rtNow) = (_rtNow, _rtPrev);
                    _rtNow.Clear();
                    string label = _leakDone == 1 ? "; render textures: " : "; since the close before: ";
                    Debug.Log($"ffx drops-3d: leak battle {_leakDone}/{_leakTarget} closed clean (spoilRT=0, spoilInst=0, "
                        + $"totalRTs={rts}, allocMB={mem / 1048576.0:F1})" + (textures.Length > 0 ? label + textures : ""));
                    if (_leakDone >= _leakTarget)
                    {
                        double memDeltaMb = (_battle20Mem - _battle1Mem) / 1048576.0;
                        // Other features make render textures of their own the first time they draw (portraits, a backdrop
                        // capture), so the first battles close with fewer than the last. A leak shows as a count that is
                        // still at its highest at the last close; textures made after the first battle are listed by name.
                        if (_peakRts >= 0 && _battle20Rts > _peakRts)
                        {
                            Finish(false, $"RenderTexture count still growing after {_leakTarget} battles "
                                + $"(first {_battle1Rts}, highest before the last {_peakRts}, last {_battle20Rts}); "
                                + $"against the first close: {LateRenderTextures()}");
                            break;
                        }
                        string late = LateRenderTextures();
                        Finish(true, $"leak {_leakDone} battles PASS: spoilRT=0 spoilInst=0 totalRTs {_battle1Rts}->{_battle20Rts}, at most {Mathf.Max(_peakRts, _battle20Rts)}, alloc {_battle1Mem / 1048576.0:F1}->{_battle20Mem / 1048576.0:F1} MB (delta {memDeltaMb:+0.0;-0.0;0.0} MB)"
                            + (late.Length > 0 ? $"; against the first close: {late}" : ""));
                        break;
                    }
                    _phase = 0;
                    _entered = now;
                    break;
                }

                // Phases 30..36: capture the 3 Step-1 survey item options + staged gear exchange with weapons & armour
                // (in stress mode phase 40 comes first: eight rows, more than the game lists, where the tray may have
                // nothing to show).
                case 30 when now - _entered > 15.0:
                    Finish(false, $"survey models timed out (ready={view.ModelsStage.ReadyCount}, tiles={view.VisibleSpoilTiles}, shown={view.ModelsShown})");
                    break;
                case 30 when now - _entered > 1.0 && SurveyDrawn(view, now - _entered):
                    if (!view.SpoilsFit || !view.SpoilTilesClearText)
                    { Finish(false, $"survey opt A layout failed (fit={view.SpoilsFit}, clear={view.SpoilTilesClearText})"); break; }
                    Shot(_surveyDir!, Stress ? "stress-" + (classic ? "classic" : "remastered")
                        : "survey-opt-a-nothing");
                    Debug.Log($"ffx drops-3d: staged drop (stress={Stress}, classic={classic}): " + State(view)
                        + $", rows={view.Staged?.Rows.Count}, " + Geometry(view));
                    _shotFrame = _frame;
                    _phase = 31;
                    break;
                case 31 when _frame > _shotFrame + 2:
                    view.SurveyItemOption = 1;
                    _entered = now;
                    _phase = 32;
                    break;
                case 32 when now - _entered > 0.35:
                    Shot(_surveyDir!, "survey-opt-b-icons");
                    _shotFrame = _frame;
                    _phase = 33;
                    break;
                case 33 when _frame > _shotFrame + 2:
                    view.SurveyItemOption = 0;
                    _procItems = new SurveyProceduralItems(view.ItemsColumn);
                    _entered = now;
                    _phase = 34;
                    break;
                case 34:
                    _procItems?.Tick(Time.unscaledDeltaTime);
                    if (now - _entered > 0.45)
                    {
                        Shot(_surveyDir!, "survey-opt-c-procedural");
                        _shotFrame = _frame;
                        _phase = 35;
                    }
                    break;
                case 35 when _frame > _shotFrame + 2:
                    _procItems?.Dispose();
                    _procItems = null;
                    if (Stress)
                    {
                        StageSurveyDrop(s, view, StressGear.Length);
                        _entered = now;
                        _phase = 40;
                        break;
                    }
                    StageExchange(s, view);
                    _entered = now;
                    _phase = 36;
                    break;
                case 40 when now - _entered > 15.0:
                    Finish(false, $"staged overflow timed out (ready={view.ModelsStage.ReadyCount}, "
                        + State(view) + ")");
                    break;
                case 40 when now - _entered > 1.0 && SurveyDrawn(view, now - _entered):
                    if (!view.SpoilsFit || !view.SpoilTilesClearText)
                    { Finish(false, $"staged overflow failed (" + State(view) + ")"); break; }
                    Shot(_surveyDir!, "stress-overflow");
                    Debug.Log($"ffx drops-3d: staged overflow (stress=True, classic={classic}): " + State(view)
                        + $", rows={view.Staged?.Rows.Count}, " + Geometry(view));
                    _shotFrame = _frame;
                    _phase = 41;
                    break;
                case 41 when _frame > _shotFrame + 2:
                    StageExchange(s, view);
                    _entered = now;
                    _phase = 36;
                    break;
                case 36 when now - _entered > 15.0:
                    Finish(false, $"staged exchange models timed out (open={view.ExchangeOpen}, ready={view.ModelsStage.ReadyCount}, tiles={view.VisibleSpoilTiles})");
                    break;
                case 36 when now - _entered > 0.9 && view.ModelsStage.ReadyCount >= 2:
                    if (!view.ExchangeOpen || !view.SpoilsFit || !view.SpoilTilesClearText)
                    { Finish(false, $"staged exchange failed (open={view.ExchangeOpen}, fit={view.SpoilsFit}, clear={view.SpoilTilesClearText})"); break; }
                    Shot(_surveyDir!, Stress ? "stress-exchange-" + (classic ? "classic" : "remastered")
                        : "staged-exchange-remastered");
                    Debug.Log($"ffx drops-3d: staged exchange (stress={Stress}, classic={classic}): "
                        + State(view) + ", "
                        + Geometry(view));
                    _shotFrame = _frame;
                    _phase = 37;
                    break;
                case 37 when _frame > _shotFrame + 2:
                    view.Staged = null;
                    view.StagedView = null;
                    _entered = now;
                    _phase = 38;
                    break;
                case 38 when now - _entered > 0.25:
                    if (view.ModelsStage.HasRenderTarget || view.ModelsStage.ActiveInstanceCount != 0)
                    { Finish(false, "staged close did not release spoil stage"); break; }
                    Finish(true, BuildSummary(classic));
                    break;
            }
        }

        private IEnumerator RecordClip()
        {
            var eof = new WaitForEndOfFrame();
            while (_clipActive && _clip != null)
            {
                yield return eof;
                if (!_clipActive || _clip == null) break;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                uint u = GameHost.Instance?.View.Current?.Update ?? 0;
                _clip.Frame(u);
            }
        }

        private IEnumerator DrainClipAndFinish(bool classic)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 15.0;
            while (_clip != null && _clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            int frames = _clip?.Frames ?? 0;
            int skipped = _clip?.Skipped ?? 0;
            _clip?.Close();
            _clip = null;
            Finish(true, $"{BuildSummary(classic)}; clip {frames} frame(s), {skipped} skipped");
        }

        private IEnumerator RunCost(BattleEndView view, bool classic)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            yield return new WaitForSecondsRealtime(1.0f);

            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var main = Recorder(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            var render = Recorder(ProfilerCategory.Internal, "CPU Render Thread Frame Time");
            var presentWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var targetWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            // Managed allocation per frame comes from Boehm's running total (AllocatedBytes below): Mono's own count
            // reads 0 in players, and the profiler's per-frame GC counter is not there either. The total covers every
            // thread, so the lists are sized once and nothing of this check allocates inside a measured pass.
            const int rounds = 3;
            const double seconds = 4.0;
            const int room = 16384;
            var mainWork = new[] { new List<double>(room), new List<double>(room) };
            var renderWork = new[] { new List<double>(room), new List<double>(room) };
            var gpuWork = new[] { new List<double>(room), new List<double>(room) };
            var frameGap = new[] { new List<double>(room), new List<double>(room) };
            var gcBytes = new double[2];
            var gcFrames = new int[2];
            bool gcKnown = AllocatedBytes() >= 0;

            long[] drawsDelta = new long[2];
            for (int round = 0; round < rounds; round++)
            {
                for (int p = 0; p < 2; p++)
                {
                    SpoilsModelStage.SuppressRender = p == 0;
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    // When turning 3D spoils back on, wait until models re-instantiate and actually draw before timing.
                    double waitUntil = Time.realtimeSinceStartupAsDouble + 8.0;
                    long beforeWarm = view.ModelsStage.AtlasDraws;
                    if (p == 1)
                    {
                        while (Time.realtimeSinceStartupAsDouble < waitUntil
                            && (view.ModelsStage.ReadyCount == 0 || view.ModelsStage.AtlasDraws <= beforeWarm))
                            yield return null;
                        if (view.ModelsStage.ReadyCount == 0 || view.ModelsStage.AtlasDraws <= beforeWarm)
                        {
                            SpoilsModelStage.SuppressRender = false;
                            Finish(false, $"cost benchmark ON pass did not re-enable 3D spoils (tiles={view.VisibleSpoilTiles}, shown={view.ModelsShown}, ready={view.ModelsStage.ReadyCount}, draws={view.ModelsStage.AtlasDraws})");
                            yield break;
                        }
                    }
                    yield return new WaitForSecondsRealtime(0.8f);

                    long drawsStart = view.ModelsStage.AtlasDraws;
                    long gcLast = AllocatedBytes();
                    double until = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < until)
                    {
                        yield return null;
                        frameGap[p].Add(Time.unscaledDeltaTime * 1000.0);
                        // frames of the open results screen on which anything was allocated on the managed heap
                        long gcNow = AllocatedBytes();
                        if (gcNow > gcLast) { gcBytes[p] += gcNow - gcLast; gcFrames[p]++; }
                        if (gcNow >= 0) gcLast = gcNow;
                        if (main.Valid && main.Count > 0 && main.LastValue > 0)
                        {
                            double m = main.LastValue * 1e-6;
                            double w1 = presentWait.Valid && presentWait.Count > 0 ? Math.Max(0.0, presentWait.LastValue * 1e-6) : 0.0;
                            double w2 = targetWait.Valid && targetWait.Count > 0 ? Math.Max(0.0, targetWait.LastValue * 1e-6) : 0.0;
                            mainWork[p].Add(Math.Max(0.0, m - w1 - w2));
                        }
                        if (render.Valid && render.Count > 0 && render.LastValue > 0)
                            renderWork[p].Add(render.LastValue * 1e-6);
                        if (gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0)
                            gpuWork[p].Add(gpu.LastValue * 1e-6);
                    }
                    drawsDelta[p] += view.ModelsStage.AtlasDraws - drawsStart;
                }
            }
            if (drawsDelta[1] == 0)
            {
                SpoilsModelStage.SuppressRender = false;
                Finish(false, "cost benchmark ON pass recorded 0 atlas draws");
                yield break;
            }

            SpoilsModelStage.SuppressRender = false;
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();
            if (presentWait.Valid) presentWait.Dispose();
            if (targetWait.Valid) targetWait.Dispose();

            string[] names = { "off", "on" };
            var mStats = new (double Mean, double P95, double P99)[2];
            var rStats = new (double Mean, double P95, double P99)[2];
            var gStats = new (double Mean, double P95, double P99)[2];
            var fStats = new (double Mean, double P95, double P99)[2];
            for (int p = 0; p < 2; p++)
            {
                mStats[p] = Stats(mainWork[p]);
                rStats[p] = Stats(renderWork[p]);
                gStats[p] = Stats(gpuWork[p]);
                fStats[p] = Stats(frameGap[p]);
                Debug.Log($"ffx drops-3d: cost {names[p]} ({Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, models={view.SpoilModelCount}, tiles={view.VisibleSpoilTiles}, atlasDraws={drawsDelta[p]}): "
                    + $"main-work {Fmt(mStats[p])} ms, render {Fmt(rStats[p])} ms, gpu {Fmt(gStats[p])} ms, frame-gap {Fmt(fStats[p])} ms ({frameGap[p].Count} frames); "
                    + (gcKnown
                        ? $"GC {F(gcBytes[p] / Math.Max(1, frameGap[p].Count))} B/frame ({gcFrames[p]} of {frameGap[p].Count} frame(s) with any)"
                        : AllocCounter.NotMeasurable));
            }
            _costSummary = $"cost {Screen.width}x{Screen.height} (firstOpen {F(_firstOpenMs)} ms): "
                + $"main-work delta {F(mStats[1].Mean - mStats[0].Mean)} ms (off {Fmt(mStats[0])} -> on {Fmt(mStats[1])}), "
                + $"render delta {F(rStats[1].Mean - rStats[0].Mean)} ms (off {Fmt(rStats[0])} -> on {Fmt(rStats[1])}), "
                + $"gpu delta {F(gStats[1].Mean - gStats[0].Mean)} ms (off {Fmt(gStats[0])} -> on {Fmt(gStats[1])}); "
                + (gcKnown
                    ? $"GC {F(gcBytes[0] / Math.Max(1, frameGap[0].Count))} -> {F(gcBytes[1] / Math.Max(1, frameGap[1].Count))} B/frame "
                        + $"({gcFrames[0]} and {gcFrames[1]} frame(s) with any)"
                    : AllocCounter.NotMeasurable);
            Debug.Log("ffx drops-3d: " + _costSummary);
            Finish(true, $"{BuildSummary(classic)}; {_costSummary}");
        }

        /// <summary>ffx-rust's BTL_END_MAX_GEAR: the most equipment one battle's results list.</summary>
        private const int GameMostGear = 6;

        /// <summary>
        /// <c>--drops-3d-stress</c> (review, lane B107): with <c>--drops-3d-survey</c>, the staged screens take every joined
        /// member (the 7-member rows), 8 items and the game's most gear (<see cref="GameMostGear"/> rows; 6 tiles at
        /// most), then eight rows (more than the game lists: the tray must show nothing rather than cover them; shot
        /// <c>stress-overflow</c>), and the gear-full exchange with 6. Without it the three survey screens are as
        /// before. In Classic too when the command line asks for the models (<c>--spoils-3d=on</c>).
        /// </summary>
        private static bool Stress => GameSettings.Flag("drops-3d-stress");

        /// <summary>
        /// Where the equipment rows end and the tray sits (world px) for a staged log: the tray starts at or below the rows.
        /// </summary>
        private static string Geometry(BattleEndView view)
        {
            var g = view.SpoilLayout;
            return $"y: rows..{g.Rows:F0}, tray {g.TrayTop:F0}..{g.TrayBottom:F0}, column..{g.Column:F0}";
        }
        private static readonly (ushort Name, byte Character)[] StressGear =
        {
            (0x5001, 0), (0x504d, 0), (0x504a, 1), (0x504a, 0), (0x5001, 0), (0x504d, 0), (0x504a, 1), (0x504a, 0),
        };

        /// <summary>Lane B590: the weapon model numbers <c>--drops-3d-models</c> names (064,061 or w064,w061).</summary>
        private static List<int> ModelsArg()
        {
            var list = new List<int>();
            if (GameSettings.Arg("drops-3d-models") is not { Length: > 0 } raw) return list;
            foreach (var part in raw.Split(','))
            {
                string t = part.Trim().TrimStart('w', 'W');
                if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0
                    && n <= SpoilsModelResolver.ArmorModelMax) list.Add(n);
            }
            return list;
        }

        private static void StageSurveyDrop(Snapshot s, BattleEndView view, int stressGear)
        {
            bool stress = Stress;
            var data = BattleData.Shared;
            var e = new BattleEnd
            {
                Open = true, State = 0x1a, GearFull = false, GilWon = 480, GilLeft = 0, GilStep = 16,
                Ap = new byte[4 * BattleView.MaxCharacters],
            };
            var v = new BattleView { CharacterCount = BattleView.MaxCharacters };
            Array.Copy(data.View.Growth, v.Growth, v.Growth.Length);
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || m.Index >= 7 || (!stress && e.Rows.Count >= 3)) continue;
                e.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = true });
            }
            // Items: Potion (0x2000), Power Sphere (0x2046), Phoenix Down (0x2006)
            e.Items.Add(new ItemStack { Slot = 0, Id = 0x2000, Count = 2 });
            e.Items.Add(new ItemStack { Slot = 1, Id = 0x2046, Count = 1 });
            e.Items.Add(new ItemStack { Slot = 2, Id = 0x2006, Count = 1 });
            for (int i = e.Items.Count; stress && i < 8; i++)
                e.Items.Add(new ItemStack { Slot = (byte)i, Id = (ushort)(i % 2 == 0 ? 0x2000 : 0x2046), Count = (byte)(1 + i) });
            // Equipment won: Tidus Brotherhood (weapon w001), Tidus Buckler/Crystal Shield (armour w068), Yuna Solomon Ring (armour w075)
            e.GearSpoils.Add(new GearSpoil { Id = 0xb000, Used = true, NameId = 0x5001, Character = 0 });
            e.GearSpoils.Add(new GearSpoil { Id = 0xb001, Used = true, NameId = 0x504d, Character = 0 });
            e.GearSpoils.Add(new GearSpoil { Id = 0xb002, Used = true, NameId = 0x504a, Character = 1 });
            if (stress)
            {
                e.GearSpoils.Clear();
                for (int i = 0; i < Math.Min(stressGear, StressGear.Length); i++)
                    e.GearSpoils.Add(new GearSpoil { Id = (ushort)(0xb000 + i), Used = true, NameId = StressGear[i].Name, Character = StressGear[i].Character });
            }
            else if (ModelsArg() is { Count: > 0 } models && GameHost.Instance?.Game is { } game && Ui.Instance is { } ui)
            {
                e.GearSpoils.Clear();
                for (int i = 0; i < models.Count && i < GameMostGear; i++)
                {
                    var g = GearExchangeSelfTest.FindGearForModel(game, ui.GameText, SpoilsModelResolver.WeaponModelPrefix | models[i],
                        preferName: null, fallbackName: 0x5001, fallbackChr: 0);
                    e.GearSpoils.Add(new GearSpoil { Id = (ushort)(0xb000 + i), Used = true, NameId = g.Name, Character = g.Character });
                    Debug.Log($"ffx drops-3d: staged model w{models[i]:000} as gear name 0x{g.Name:x4} character {g.Character}"
                        + (SpoilsModelStage.LegacySkinningForTest ? " (legacy skinning)" : ""));
                }
            }
            view.Staged = e;
            view.StagedView = v;
        }

        /// <summary>
        /// The staged screen is settled: its tiles are drawn, or (stress) the layout shows none because the rows leave
        /// no room, and the stage is then released.
        /// </summary>
        /// <summary>Tiles, whether the tray is shown, and the two layout checks, for a staged log line.</summary>
        private static string State(BattleEndView view) =>
            $"tiles={view.VisibleSpoilTiles} of {view.SpoilModelCount}, shown={view.ModelsShown}, fit={view.SpoilsFit}, "
            + $"clear={view.SpoilTilesClearText}";

        private static bool SurveyDrawn(BattleEndView view, double waited) =>
            (view.ModelsStage.ReadyCount >= Math.Min(3, view.VisibleSpoilTiles) && view.ModelsStage.AtlasDraws >= 4)
            || (Stress && waited > 2.0 && !view.ModelsShown && view.VisibleSpoilTiles == 0
                && !view.ModelsStage.HasRenderTarget);

        private static void StageExchange(Snapshot s, BattleEndView view)
        {
            var data = BattleData.Shared;
            var e = new BattleEnd
            {
                Open = true, State = 0x20, GearFull = true, GilWon = 960, GilLeft = 0, GilStep = 24,
                Side = 0, Cursor = 1, CursorWon = 0, Picked = false, Ap = new byte[4 * BattleView.MaxCharacters],
            };
            var v = new BattleView { CharacterCount = BattleView.MaxCharacters, GearCount = 0, GearKana = false };
            Array.Copy(data.View.Growth, v.Growth, v.Growth.Length);
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || !m.WeaponGear.Used || m.Index >= 7) continue;
                if (e.Rows.Count < (Stress ? 7 : 4))
                    e.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = e.Rows.Count < (Stress ? 7 : 3) });
                for (int copy = 0; copy < 5 && v.GearCount < 24; copy++)
                    v.Gear[v.GearCount++] = new GearInfo
                    {
                        Id = 0x5000 + v.GearCount, NameRecord = m.WeaponGear.NameId, Character = m.WeaponGear.Character,
                        InUse = copy != 3, WornBy = copy == 0 ? m.Index : 0xff,
                    };
            }
            e.GearSpoils.Add(new GearSpoil { Id = 0xb000, Used = true, NameId = 0x5001, Character = 0 });
            e.GearSpoils.Add(new GearSpoil { Id = 0xb001, Used = true, NameId = 0x504d, Character = 0 });
            if (Stress)
            {
                e.GearSpoils.Clear();
                for (int i = 0; i < 6; i++)
                    e.GearSpoils.Add(new GearSpoil { Id = (ushort)(0xb000 + i), Used = true, NameId = StressGear[i].Name, Character = StressGear[i].Character });
            }
            e.GearList = v.GearCount;
            e.Top = Math.Max(0, Math.Min(3, v.GearCount - 6));
            view.Staged = e;
            view.StagedView = v;
        }

        private void StartFill(BattleEndView view, double now)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _fMain = Recorder(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            _fRender = Recorder(ProfilerCategory.Internal, "CPU Render Thread Frame Time");
            _fGpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _fPresentWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _fTargetWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            _fillStarted = _fillStateSince = now;
            _fillGcLast = AllocatedBytes();
            _fillViewLast = view.RenderTicks + view.TickTicks;
            BattleEndView.CountAllocations = true;
            _fillOwnLast = view.OwnAllocated;
            _fillGcCount = GC.CollectionCount(0);
            // the player loop's UI Toolkit phase (layout, styles, text) is timed by the PC menu's bracket
            _fillLoop = PcMenuMeasurements.Current;
            if (_fillLoop == null) { _fillLoop = new PcMenuMeasurements(); _fillOwnLoop = true; }
            // --pc-menu-alloc-trace: a window over the fill names the player-loop steps that allocate (the collector is
            // off inside it, so a traced run's frame times are not the ones to quote)
            if (GameSettings.Flag("pc-menu-alloc-trace") && _fillLoop.Installed) _fillLoop.BeginWindow();
            _firstOpenMs = view.FirstOpenMs;
            Debug.Log($"ffx drops-3d: fill measurement started (firstOpen {F(_firstOpenMs)} ms)");
        }

        private void SampleFill(BattleEndView view, uint state, double now)
        {
            _fillGap.Add(Time.unscaledDeltaTime * 1000.0);
            long gc = AllocatedBytes();
            if (gc > _fillGcLast) { _fillGcBytes += gc - _fillGcLast; _fillGcFrames++; }
            if (gc >= 0) _fillGcLast = gc;
            long viewNow = view.RenderTicks + view.TickTicks;
            _fillView.Add((viewNow - _fillViewLast) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            _fillViewLast = viewNow;
            int collections = GC.CollectionCount(0);
            bool collected = collections != _fillGcCount;
            if (collected) _fillCollectFrames++;
            _fillGcCount = collections;
            double panel = _fillLoop is { Installed: true } ? _fillLoop.LastPanelMs : -1;
            if (panel >= 0) _fillPanel.Add(panel);
            // frames on which a count was behind the game's at the frame's start: what each of them moved
            if (view.LastBehind) _fillStep.Add(view.LastMotion);
            double work = -1;
            if (_fMain.Valid && _fMain.Count > 0 && _fMain.LastValue > 0)
            {
                double w1 = _fPresentWait.Valid && _fPresentWait.Count > 0 ? Math.Max(0.0, _fPresentWait.LastValue * 1e-6) : 0.0;
                double w2 = _fTargetWait.Valid && _fTargetWait.Count > 0 ? Math.Max(0.0, _fTargetWait.LastValue * 1e-6) : 0.0;
                work = Math.Max(0.0, _fMain.LastValue * 1e-6 - w1 - w2);
                _fillMain.Add(work);
                _fillWorst.Add((work, state, now - _fillStarted));
            }
            _fillGaps.Add((Time.unscaledDeltaTime * 1000.0, work, panel, collected, state, now - _fillStarted));
            if (_fRender.Valid && _fRender.Count > 0 && _fRender.LastValue > 0) _fillRenderThread.Add(_fRender.LastValue * 1e-6);
            if (_fGpu.Valid && _fGpu.Count > 0 && _fGpu.LastValue > 0) _fillGpu.Add(_fGpu.LastValue * 1e-6);
        }

        private void EndFill(BattleEndView view, bool classic)
        {
            _fillWorst.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            var worst = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(5, _fillWorst.Count); i++)
                worst.Append(i == 0 ? "" : ", ").Append(F(_fillWorst[i].Ms)).Append(" ms @").Append(F(_fillWorst[i].At))
                    .Append(" s state 0x").Append(_fillWorst[i].State.ToString("x"));
            int over = 0;
            foreach (var w in _fillWorst) if (w.Ms > 16.7) over++;
            int frames = _fillGap.Count;
            double worstMain = _fillMain.Count > 0 ? Max(_fillMain) : 0, worstView = _fillView.Count > 0 ? Max(_fillView) : 0;
            double worstGap = frames > 0 ? Max(_fillGap) : 0;
            var m = Stats(_fillMain); var r = Stats(_fillRenderThread); var g = Stats(_fillGpu); var gap = Stats(_fillGap); var v = Stats(_fillView);
            var pnl = Stats(_fillPanel);
            double worstPanel = _fillPanel.Count > 0 ? Max(_fillPanel) : 0;
            // even motion: among frames with a count behind, the ones that showed no movement, and how much
            // the distance moved per frame varied (its spread over its mean; the old ease runs fast then stops)
            int stalls = 0; double stepSum = 0, stepSq = 0;
            foreach (var x in _fillStep) { if (x <= 1e-6) stalls++; stepSum += x; stepSq += x * x; }
            int steps = _fillStep.Count;
            double stepMean = steps > 0 ? stepSum / steps : 0;
            double stepCv = steps > 1 && stepMean > 0 ? Math.Sqrt(Math.Max(0, stepSq / steps - stepMean * stepMean)) / stepMean : 0;
            long own = view.OwnAllocated - _fillOwnLast;
            _fillGaps.Sort((a, b) => b.Gap.CompareTo(a.Gap));
            var gaps = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(3, _fillGaps.Count); i++)
            {
                var x = _fillGaps[i];
                gaps.Append(i == 0 ? "" : ", ").Append(F(x.Gap)).Append(" ms (work ").Append(F(x.Work)).Append(", panels ")
                    .Append(F(x.Panel)).Append(x.Gc ? ", GC" : "").Append(") @").Append(F(x.At)).Append(" s state 0x").Append(x.State.ToString("x"));
            }
            _costSummary = $"fill {Screen.width}x{Screen.height} {frames} frames {F(Time.realtimeSinceStartupAsDouble - _fillStarted)} s "
                + $"(firstOpen {F(_firstOpenMs)} ms): main-work {Fmt(m)} / worst {F(worstMain)} ms ({over} over 16.7 ms), "
                + $"results view {Fmt(v)} / worst {F(worstView)} ms, render {Fmt(r)}, gpu {Fmt(g)}, "
                + $"frame-gap {Fmt(gap)} / worst {F(worstGap)} ms, GC {F(_fillGcBytes / (double)Math.Max(1, frames))} B/frame "
                + $"({_fillGcFrames} frame(s) with any), results view's own {F(own / (double)Math.Max(1, frames))} B/frame, "
                + $"{_fillCollectFrames} collection(s); UI Toolkit panels {Fmt(pnl)} / worst {F(worstPanel)} ms; "
                + $"motion ({(CountFollow.Legacy ? "legacy ease" : "count speed")}): {steps} frame(s) with a count behind, "
                + $"{stalls} with no movement, step spread {F(stepCv)}; worst frames: {worst}; longest gaps: {gaps}";
            Debug.Log("ffx drops-3d: " + _costSummary);
            foreach (var rec in new[] { _fMain, _fRender, _fGpu, _fPresentWait, _fTargetWait }) if (rec.Valid) rec.Dispose();
            if (GameSettings.Flag("pc-menu-alloc-trace") && _fillLoop is { Installed: true })
                Debug.Log(_fillLoop.EndWindow("results fill").Format("results fill"));
            BattleEndView.CountAllocations = false;
            if (_fillOwnLoop) { _fillLoop?.Dispose(); _fillLoop = null; }
            Finish(true, $"{BuildSummary(classic)}; {_costSummary}");
        }

        private static double Max(List<double> values)
        {
            double m = double.MinValue;
            foreach (var x in values) if (x > m) m = x;
            return m;
        }

        private static (double Mean, double P95, double P99) Stats(List<double> values)
        {
            if (values.Count == 0) return (0, 0, 0);
            values.Sort();
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            int i95 = Math.Min(values.Count - 1, (int)(values.Count * 0.95));
            int i99 = Math.Min(values.Count - 1, (int)(values.Count * 0.99));
            return (sum / values.Count, values[i95], values[i99]);
        }

        private static string Fmt((double Mean, double P95, double P99) s) =>
            $"mean {F(s.Mean)} / p95 {F(s.P95)} / p99 {F(s.P99)}";

        private string AspectTag()
        {
            float a = Screen.width / (float)Math.Max(1, Screen.height);
            return a < 1.45f ? "4x3" : a > 2.0f ? "21x9" : "16x9";
        }

        private string BuildSummary(bool classic) =>
            $"drops-3d ({(classic ? "classic" : "remastered")}, {Screen.width}x{Screen.height}, firstOpen {F(_firstOpenMs)} ms, {_shots} shot(s))";

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && s.World.PlayerControl && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > (_leakDone > 0 ? 0.25 : 0.6);
        }

        private void Next(double now) { _phase++; _entered = now; _progressAt = now; }
        private void Tap(GameHost host, double now, double gap) { host.TapUpdates(ConfirmKey); _nextTap = now + gap; }

        private void Shot(string dir, string name)
        {
            Directory.CreateDirectory(dir);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            _shots++;
        }

        // The one shared cumulative counter (B133): Boehm's running total in players, the editor's own in the editor;
        // -1 where a build has no source, so the cost lines say "not measurable in this build", never a fake 0.
        private static long AllocatedBytes() => AllocCounter.TotalBytes();

        private static ProfilerRecorder Recorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch { return default; }
        }

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>
        /// Every render texture alive, counted by name into <c>_rtNow</c>; <paramref name="own"/> lists the spoil
        /// stage's textures, stage and pivots among Unity's objects, which may outlive the stage's references to them.
        /// </summary>
        private int CountRenderTextures(out string own)
        {
            var text = new StringBuilder();
            int rts = 0;
            foreach (var rt in Resources.FindObjectsOfTypeAll<RenderTexture>())
            {
                rts++;
                string name = rt.name.Length > 0 ? rt.name : "(unnamed)";
                if (name == SpoilsModelStage.AtlasName) text.Append($", 1 \"{name}\"");
                _rtNow.TryGetValue(name, out int n);
                _rtNow[name] = n + 1;
            }
            int stages = 0, pivots = 0;
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go.name == SpoilsModelStage.StageName) stages++;
                else if (go.name.StartsWith(SpoilsModelStage.PivotPrefix, StringComparison.Ordinal)) pivots++;
            }
            if (stages > 0) text.Append($", {stages} stage(s)");
            if (pivots > 0) text.Append($", {pivots} pivot(s)");
            own = text.Length > 0 ? text.ToString(2, text.Length - 2) : "";
            return rts;
        }

        private static string RenderTextureList(Dictionary<string, int> counts)
        {
            var text = new StringBuilder();
            foreach (var kv in counts) text.Append($", {kv.Value}x \"{kv.Key}\"");
            return text.Length > 0 ? text.ToString(2, text.Length - 2) : "";
        }

        /// <summary>Renders <paramref name="counts"/> against <paramref name="before"/>: <c>+4 "name"</c>, <c>-1 "name"</c>.</summary>
        private static string Against(Dictionary<string, int> counts, Dictionary<string, int> before)
        {
            var text = new StringBuilder();
            foreach (var kv in counts)
            {
                before.TryGetValue(kv.Key, out int was);
                if (kv.Value > was) text.Append($", +{kv.Value - was} \"{kv.Key}\"");
            }
            foreach (var kv in before)
            {
                counts.TryGetValue(kv.Key, out int now);
                if (now < kv.Value) text.Append($", -{kv.Value - now} \"{kv.Key}\"");
            }
            return text.Length > 0 ? text.ToString(2, text.Length - 2) : "";
        }

        /// <summary>How the last close's render textures differ from the first close's, then forgets this run's counts.</summary>
        private string LateRenderTextures()
        {
            string late = Against(_rtPrev, _rtFirst);
            _rtNow.Clear();
            _rtPrev.Clear();
            _rtFirst.Clear();
            return late;
        }

        private void Finish(bool pass, string reason)
        {
            if (_finish) return;
            _finish = true;
            RestoreRestingCamera();
            SpoilsModelStage.SuppressRender = false;
            BattleEndView.CountAllocations = false;
            if (_fillOwnLoop) { _fillLoop?.Dispose(); _fillLoop = null; }
            _procItems?.Dispose();
            _procItems = null;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>
        /// Survey-only mockup for Step 1 Option C: renders three simple FFXU-generated procedural 3D primitives
        /// (potion flask, glowing sphere, crystal feather) under the Items column so the owner can compare all three
        /// options visually in real screenshots. Never created during normal play.
        /// </summary>
        private sealed class SurveyProceduralItems : IDisposable
        {
            private readonly VisualElement _tray;
            private readonly GameObject _root;
            private readonly Transform[] _pivots = new Transform[3];
            private readonly RenderTexture[] _rts = new RenderTexture[3];
            private readonly UnityEngine.Camera _cam;
            private readonly Material[] _mats = new Material[3];
            private float _angle;

            internal SurveyProceduralItems(VisualElement itemsColumn)
            {
                _tray = new VisualElement { pickingMode = PickingMode.Ignore };
                _tray.AddToClassList("br-models");
                var grid = new VisualElement { pickingMode = PickingMode.Ignore };
                grid.AddToClassList("br-spoil-grid");
                _tray.Add(grid);
                itemsColumn.Add(_tray);

                _root = new GameObject("Survey procedural items") { hideFlags = HideFlags.HideAndDontSave };
                _root.transform.position = new Vector3(0f, -900f, 0f);
                var lightGo = new GameObject("Light") { hideFlags = HideFlags.HideAndDontSave, layer = 31 };
                lightGo.transform.SetParent(_root.transform, false);
                lightGo.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                var light = lightGo.AddComponent<UnityEngine.Light>();
                light.type = LightType.Directional;
                light.intensity = 1.4f;
                light.cullingMask = 1 << 31;

                var camGo = new GameObject("Cam") { hideFlags = HideFlags.HideAndDontSave };
                camGo.transform.SetParent(_root.transform, false);
                _cam = camGo.AddComponent<UnityEngine.Camera>();
                _cam.enabled = false;
                _cam.cullingMask = 1 << 31;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = new Color32(10, 30, 40, 255);
                _cam.fieldOfView = 26f;

                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
                string[] labels = { "Potion", "Power Sphere", "Phoenix Down" };
                Color[] colors = { new Color(0.28f, 0.85f, 0.56f), new Color(0.32f, 0.78f, 0.96f), new Color(0.98f, 0.74f, 0.34f) };

                for (int i = 0; i < 3; i++)
                {
                    _mats[i] = new Material(shader) { color = colors[i], hideFlags = HideFlags.HideAndDontSave };
                    var pivot = new GameObject("Item" + i) { hideFlags = HideFlags.HideAndDontSave, layer = 31 };
                    pivot.transform.SetParent(_root.transform, false);
                    pivot.transform.localPosition = new Vector3(i * 6f, 0f, 0f);
                    _pivots[i] = pivot.transform;

                    if (i == 0)
                    {
                        // Simple potion flask: bulb + neck + stopper
                        AddPart(PrimitiveType.Sphere, pivot.transform, new Vector3(0f, -0.18f, 0f), new Vector3(0.75f, 0.72f, 0.75f), _mats[i]);
                        AddPart(PrimitiveType.Cylinder, pivot.transform, new Vector3(0f, 0.28f, 0f), new Vector3(0.26f, 0.25f, 0.26f), _mats[i]);
                        AddPart(PrimitiveType.Cylinder, pivot.transform, new Vector3(0f, 0.52f, 0f), new Vector3(0.34f, 0.08f, 0.34f), _mats[i]);
                    }
                    else if (i == 1)
                    {
                        // Faceted/ringed sphere
                        AddPart(PrimitiveType.Sphere, pivot.transform, Vector3.zero, Vector3.one * 0.88f, _mats[i]);
                        AddPart(PrimitiveType.Cylinder, pivot.transform, Vector3.zero, new Vector3(1.12f, 0.05f, 1.12f), _mats[i]);
                    }
                    else
                    {
                        // Stylized crystal / feather diamond
                        var d = AddPart(PrimitiveType.Cube, pivot.transform, Vector3.zero, new Vector3(0.55f, 0.85f, 0.24f), _mats[i]);
                        d.transform.localRotation = Quaternion.Euler(15f, 25f, 35f);
                    }

                    _rts[i] = new RenderTexture(160, 160, 16, GraphicsFormat.R8G8B8A8_UNorm)
                    { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
                    _rts[i].Create();

                    var card = new VisualElement { pickingMode = PickingMode.Ignore };
                    card.AddToClassList("br-spoil-card");
                    card.style.width = 92f;
                    card.style.height = 108f;
                    card.style.marginRight = i < 2 ? 8f : 0f;
                    var frame = new VisualElement { pickingMode = PickingMode.Ignore };
                    frame.AddToClassList("br-spoil-frame");
                    frame.style.width = 92f;
                    frame.style.height = 92f;
                    frame.style.backgroundImage = Background.FromRenderTexture(_rts[i]);
                    card.Add(frame);
                    var cap = new Label(labels[i]) { pickingMode = PickingMode.Ignore };
                    cap.AddToClassList("br-spoil-caption");
                    card.Add(cap);
                    grid.Add(card);
                }
                Tick(0f);
            }

            private static GameObject AddPart(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
            {
                var go = GameObject.CreatePrimitive(type);
                go.layer = 31;
                go.hideFlags = HideFlags.HideAndDontSave;
                if (go.TryGetComponent<Collider>(out var col)) Object.Destroy(col);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                go.transform.localScale = scale;
                go.GetComponent<Renderer>().sharedMaterial = mat;
                return go;
            }

            internal void Tick(float dt)
            {
                _angle += dt * 35f;
                for (int i = 0; i < 3; i++)
                {
                    _pivots[i].localRotation = Quaternion.Euler(12f, _angle + i * 40f, 0f);
                    _cam.transform.position = _pivots[i].position + new Vector3(0f, 0.35f, -3.2f);
                    _cam.transform.LookAt(_pivots[i].position);
                    _cam.targetTexture = _rts[i];
                    _cam.Render();
                    _cam.targetTexture = null;
                }
            }

            public void Dispose()
            {
                _tray.RemoveFromHierarchy();
                for (int i = 0; i < _rts.Length; i++)
                {
                    if (_rts[i] != null) { _rts[i].Release(); Object.Destroy(_rts[i]); }
                    if (_mats[i] != null) Object.Destroy(_mats[i]);
                }
                if (_root != null) Object.Destroy(_root);
            }
        }
    }
}
