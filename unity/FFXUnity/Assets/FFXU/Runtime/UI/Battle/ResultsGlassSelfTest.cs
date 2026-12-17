#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B50's live verification check: <c>--selftest-results-glass --devsave=7 --battle=6,0,0</c> fights a battle
    /// to the results screen and checks the Esc-style backdrop across Glass, Blur and Dim (in Remastered) or the
    /// sea-glass gradient (in Classic).
    /// <list type="bullet">
    /// <item><c>--results-glass-shots=DIR</c>: saves screenshots for Glass, Blur and Dim on the real results screen,
    /// plus a staged gear-exchange shot in Remastered.</item>
    /// <item><c>--results-glass-clip=DIR</c>: captures every rendered frame at 60 fps from the battle-end fade through
    /// the results opening, settling and closing back into the live overworld.</item>
    /// <item><c>--results-glass-cost</c>: measures the glass backdrop's GPU and frame cost on the live results screen
    /// (3 rounds × 4 s of gradient off, glass ×1 and glass ×9, uncapped).</item>
    /// </list>
    /// </summary>
    internal sealed class ResultsGlassSelfTest : MonoBehaviour
    {
        private const int ConfirmKey = 0x1c;
        private static readonly MenuBackground[] Modes = { MenuBackground.Glass, MenuBackground.Blur, MenuBackground.Dim };
        private static readonly string[] ModeNames = { "glass", "blur", "dim" };

        private int _phase, _frame, _modeIndex, _shots, _shotFrame, _clipFrame;
        private double _started, _entered, _readySince = -1, _battleCleanSince = -1, _nextTap, _progressAt;
        private uint _lastUpdate;
        private bool _finish, _cost, _costStarted, _clipActive, _clipDone;
        private string? _shotDir, _clipDir;
        private FrameClip? _clip;
        private StreamWriter? _alpha;
        private MenuBackground _savedMode;
        private string _costSummary = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-results-glass")) return;
            new GameObject("Results glass check").AddComponent<ResultsGlassSelfTest>();
        }

        private void Awake()
        {
            _started = _entered = _progressAt = Time.realtimeSinceStartupAsDouble;
            _cost = GameSettings.Flag("results-glass-cost");
            if (GameSettings.Arg("results-glass-shots") is { } sdir)
                _shotDir = Path.IsPathRooted(sdir) ? sdir : Path.Combine(Paths.Data, sdir);
            if (GameSettings.Arg("results-glass-clip") is { } cdir)
            {
                _clipDir = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
            }
            _savedMode = PcMenuBackdrop.Settings.Mode;
        }

        private void OnDestroy()
        {
            BattleEndView.SuppressBackdrop = false;
            BattleEndView.LogFrames = false;
            PcMenuBackdrop.Settings.Mode = _savedMode;
            _clip?.Close();
            CloseAlpha();
        }

        private void CloseAlpha()
        {
            _alpha?.Dispose();
            _alpha = null;
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            {
                Finish(false, $"timed out in phase {_phase}");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s) return;
            _frame++;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (!_costStarted && now - _progressAt > 8)
            {
                Finish(false, $"game update stalled at {s.Update} in phase {_phase}");
                return;
            }

            var end = s.Menus.BattleEnd;
            var view = ui.Battle.End;
            bool classic = Looks.LiveLook.Classic;

            // Start 60 fps clip capture once the battle has actually run cleanly and its battle-end fade begins.
            bool fadeOut = ResultsBackdropCapture.HasFadeOut(s, Effects.EffectsRuntime.Instance?.Fade.Visible == true);
            if (_phase == 1 && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                && ResultsBackdropCapture.IsBattleMap(s.World.Level) && !fadeOut)
            {
                if (_battleCleanSince < 0) _battleCleanSince = now;
            }
            if (_clipDir != null && _clip == null && !_clipDone && _phase == 1
                && _battleCleanSince >= 0 && now - _battleCleanSince > 2.0 && fadeOut)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                _clip = new FrameClip(_clipDir, 900);
                _clipActive = true;
                // Lane B504: the panel's glass, content fade and the backdrop per frame, next to the clip's JPEGs.
                // The view's frame ring (heights, fades, moving) is filled only while a check reads it.
                try
                {
                    _alpha = new StreamWriter(Path.Combine(_clipDir, "panel-alpha.csv"), false, System.Text.Encoding.UTF8);
                    _alpha.WriteLine("clip_frame,update,open,end_state,results_done,panel_px,panel_glass,content_fade,"
                        + "held,phase,height_moving,gradient,backdrop_open,mode,bd_fade,bd_target,bd_dim,bd_has_visual,capture,classic");
                }
                catch (Exception e) { Debug.Log($"ffx results-glass: alpha log unavailable: {e.Message}"); }
                BattleEndView.LogFrames = true;
                _clipFrame = 0;
                StartCoroutine(RecordClip());
                Debug.Log($"ffx results-glass: clip recording started at update {s.Update}");
            }

            switch (_phase)
            {
                // Phase 0: wait for clean overworld, then request the battle.
                case 0 when FieldReady(s, now) && _frame > 30:
                {
                    string[] parts = (GameSettings.Arg("battle") ?? "6,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field)
                        || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue battle"); break; }
                    Next(now);
                    break;
                }

                // Phase 1: fight through the battle until BattleEnd opens.
                case 1 when end.Open && view.Open:
                    Debug.Log($"ffx results-glass: results opened at update {s.Update}; capture={view.CaptureController.Kind} "
                        + $"({view.CaptureController.CapturedLevel}) hasCapture={view.CaptureController.HasCapture} "
                        + $"backdropOpen={view.BackdropOpen} gradient={view.GradientShown} mode={PcMenuBackdrop.Settings.Mode} classic={classic}");
                    Next(now);
                    break;
                case 1 when s.World.Battle && now >= _nextTap:
                    Tap(host, now, 0.35);
                    break;

                // Phase 2: wait for AP/gil counts to finish (tapping Confirm to advance/skip), settling on state 0x1a.
                case 2:
                {
                    if (!end.Open && !s.World.Battle) { Finish(false, "results closed before inspection"); break; }
                    var r = BattleData.Shared.Results;
                    if (r.Done && end.State == 0x1a && now - _entered > 1.2)
                    {
                        if (!classic && !view.CaptureController.HasCapture)
                        { Finish(false, "no pre-fade capture available on results screen"); break; }
                        if (!classic && !view.BackdropOpen)
                        { Finish(false, $"backdrop did not open in Remastered (gradient={view.GradientShown})"); break; }
                        if (classic && (view.BackdropOpen || !view.GradientShown))
                        { Finish(false, $"Classic should keep the gradient (backdropOpen={view.BackdropOpen}, gradient={view.GradientShown})"); break; }

                        if (_cost) { Next(now); _phase = 10; break; }
                        if (_shotDir != null) { _modeIndex = 0; ApplyMode(Modes[0]); Next(now); _phase = 3; break; }
                        if (_clipActive) { Next(now); _phase = 5; break; }
                        Tap(host, now, 0.5); Next(now); _phase = 6;
                    }
                    else if (!r.Done && now - _entered > 1.2 && now >= _nextTap)
                    {
                        Tap(host, now, 0.9);
                    }
                    break;
                }

                // Phase 3: cycle Glass, Blur, Dim and capture a screenshot of each.
                case 3 when now - _entered > 0.75:
                {
                    string look = classic ? "classic" : "remastered";
                    string modeName = ModeNames[_modeIndex];
                    if (!classic && (!view.BackdropOpen || view.GradientShown))
                    { Finish(false, $"mode {modeName}: expected backdrop without gradient (open={view.BackdropOpen}, grad={view.GradientShown})"); break; }
                    if (classic && (view.BackdropOpen || !view.GradientShown))
                    { Finish(false, $"Classic mode {modeName}: expected gradient without backdrop"); break; }
                    Shot($"results-{look}-{modeName}");
                    _shotFrame = _frame;
                    Debug.Log($"ffx results-glass: shot results-{look}-{modeName} (backdropOpen={view.BackdropOpen}, mode={view.BackdropController.Mode}, fade={view.BackdropController.GlassFade:F2}, grad={view.GradientShown})");
                    _phase = 4;
                    break;
                }

                // Phase 4: wait two frames so ScreenCapture reads the current mode before switching to the next.
                case 4 when _frame > _shotFrame + 1:
                {
                    _modeIndex++;
                    if (_modeIndex < Modes.Length)
                    {
                        ApplyMode(Modes[_modeIndex]);
                        _entered = now;
                        _phase = 3;
                    }
                    else
                    {
                        ApplyMode(_savedMode);
                        Tap(host, now, 0.5);
                        Next(now);
                        _phase = 6;
                    }
                    break;
                }

                // Phase 5: hold on live glass for ~1.5 s during clip recording, then confirm to close.
                case 5 when now - _entered > 1.5:
                    Tap(host, now, 0.5);
                    Next(now);
                    _phase = 6;
                    break;

                // Phase 6: wait for results to close and field to return.
                case 6 when !end.Open && !view.Open:
                    if (_shotDir != null && !classic)
                    {
                        // Stage the gear exchange immediately to verify the glass backdrop behind it too.
                        StageExchange(s, view);
                        Next(now);
                        _phase = 7;
                    }
                    else if (_clipActive)
                    {
                        Next(now);
                        _phase = 9;
                    }
                    else
                    {
                        Finish(true, BuildSummary(view, classic));
                    }
                    break;
                case 6 when end.Open && now - _entered > 2.5 && now >= _nextTap:
                    Tap(host, now, 0.6);
                    break;

                // Phase 7: capture staged gear exchange in Remastered Glass.
                case 7 when now - _entered > 0.8:
                    if (!view.ExchangeOpen) { Finish(false, "staged gear exchange did not open"); break; }
                    if (!view.BackdropOpen || view.GradientShown)
                    { Finish(false, $"staged exchange backdrop missing (open={view.BackdropOpen}, grad={view.GradientShown})"); break; }
                    Shot("staged-exchange-remastered-glass");
                    Debug.Log($"ffx results-glass: shot staged-exchange-remastered-glass (backdropOpen={view.BackdropOpen}, grad={view.GradientShown})");
                    Next(now);
                    _phase = 8;
                    break;

                // Phase 8: clear staged exchange and wait 1 frame for capture flush.
                case 8 when now - _entered > 0.25:
                    view.Staged = null;
                    view.StagedView = null;
                    Finish(true, BuildSummary(view, classic));
                    break;

                // Phase 9: keep recording clip ~1.5 s into the live overworld after results close.
                case 9 when now - _entered > 1.5:
                    _clipActive = false;
                    _clipDone = true;
                    StartCoroutine(DrainClipAndFinish(view, classic));
                    _phase = 99;
                    break;

                // Phase 10: GPU cost benchmark on the live results screen.
                case 10 when !_costStarted:
                    _costStarted = true;
                    StartCoroutine(RunCost(view, classic));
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
                LogAlphaFrame(u);
                _clipFrame++;
            }
        }

        /// <summary>Lane B504: one CSV line of the results panel's alphas (glass, content fade) and the backdrop.</summary>
        private void LogAlphaFrame(uint update)
        {
            if (_alpha == null) return;
            var view = Ui.Instance?.Battle.End;
            var s = GameHost.Instance?.View.Current;
            var end = s?.Menus.BattleEnd;
            var bd = view?.BackdropController;
            var cap = view?.CaptureController;
            var fr = view is { LoggedFrames: > 0 } v ? v.LoggedFrame(v.LoggedFrames - 1) : default;
            bool moving = view is { LoggedFrames: > 0 } v2 && v2.LoggedHeightMoving(v2.LoggedFrames - 1);
            bool filled = end is { Open: true } e && e.State == 0x1a && BattleData.Shared.Results.Done;
            _alpha.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5:F1},{6:F3},{7:F3},{8:F2},{9:F0},{10},{11},{12},{13},{14:F2},{15:F2},{16:F2},{17},{18},{19}",
                _clipFrame, update, view?.Open == true ? 1 : 0, end?.State ?? 0u, filled ? 1 : 0,
                view?.PanelHeightForTest ?? 0f, view?.PanelGlassFadeForTest ?? 0f, view?.ContentFadeForTest ?? 0f,
                fr.held, fr.phase, moving ? 1 : 0, view?.GradientShown == true ? 1 : 0,
                view?.BackdropOpen == true ? 1 : 0,
                bd != null ? bd.Mode.ToString().ToLowerInvariant() : "",
                bd?.GlassFade ?? 0f, bd?.GlassTarget ?? 0f, bd?.DimAlpha ?? 0f, bd?.HasVisual == true ? 1 : 0,
                cap != null ? cap.Kind.ToString() : "", Looks.LiveLook.Classic ? 1 : 0));
            if (filled) Debug.Log($"ffx results-glass: results filled at clip frame {_clipFrame}");
        }

        private IEnumerator DrainClipAndFinish(BattleEndView view, bool classic)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (_clip != null && _clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            int frames = _clip?.Frames ?? 0;
            int skipped = _clip?.Skipped ?? 0;
            _clip?.Close();
            _clip = null;
            BattleEndView.LogFrames = false;
            CloseAlpha();
            Finish(true, $"{BuildSummary(view, classic)}; clip {frames} frame(s), {skipped} skipped, alpha log {_clipFrame} line(s)");
        }

        private IEnumerator RunCost(BattleEndView view, bool classic)
        {
            PcMenuBackdrop.Settings.Mode = MenuBackground.Glass;
            BattleEndView.SuppressBackdrop = false;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            yield return new WaitForSecondsRealtime(1.0f);

            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var main = Recorder(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            var render = Recorder(ProfilerCategory.Internal, "CPU Render Thread Frame Time");

            const int rounds = 3;
            const double seconds = 4.0;
            string[] names = { "off", "glass-x1", "glass-x9" };
            double[] frameMs = new double[3], gpuMs = new double[3], mainMs = new double[3], renderMs = new double[3];
            int[] totalFrames = new int[3], totalGpu = new int[3];

            for (int round = 0; round < rounds; round++)
            {
                for (int p = 0; p < 3; p++)
                {
                    BattleEndView.SuppressBackdrop = p == 0;
                    if (view.BackdropController.GlassPass is { } pass) pass.Repeat = p == 2 ? 9 : 1;
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    yield return new WaitForSecondsRealtime(1.0f);
                    if (p != 0 && view.BackdropController.GlassPass is { } pass2) pass2.Repeat = p == 2 ? 9 : 1;

                    int n = 0, gn = 0, mn = 0, rn = 0;
                    double fsum = 0, gsum = 0, msum = 0, rsum = 0;
                    double until = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < until)
                    {
                        yield return null;
                        fsum += Time.unscaledDeltaTime * 1000.0;
                        n++;
                        if (gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0) { gsum += gpu.LastValue * 1e-6; gn++; }
                        if (main.Valid && main.Count > 0 && main.LastValue > 0) { msum += main.LastValue * 1e-6; mn++; }
                        if (render.Valid && render.Count > 0 && render.LastValue > 0) { rsum += render.LastValue * 1e-6; rn++; }
                    }
                    frameMs[p] += fsum / Math.Max(1, n) / rounds;
                    if (gn > 0) gpuMs[p] += gsum / gn / rounds;
                    if (mn > 0) mainMs[p] += msum / mn / rounds;
                    if (rn > 0) renderMs[p] += rsum / rn / rounds;
                    totalFrames[p] += n;
                    totalGpu[p] += gn;
                }
            }

            if (view.BackdropController.GlassPass is { } restore) restore.Repeat = 1;
            BattleEndView.SuppressBackdrop = false;
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();

            for (int p = 0; p < 3; p++)
            {
                Debug.Log($"ffx results-glass: cost {names[p]} ({Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}): "
                    + $"frame {F(frameMs[p])} ms, gpu {F(gpuMs[p])} ms, main {F(mainMs[p])} ms, render {F(renderMs[p])} ms ({totalFrames[p]} frames, {totalGpu[p]} gpu)");
            }
            double deltaGpu = gpuMs[1] - gpuMs[0];
            double perAppGpu = (gpuMs[2] - gpuMs[1]) / 8.0;
            double deltaFrame = frameMs[1] - frameMs[0];
            _costSummary = $"cost {Screen.width}x{Screen.height}: off gpu {F(gpuMs[0])} ms, glass-x1 gpu {F(gpuMs[1])} ms (delta {F(deltaGpu)} ms, frame delta {F(deltaFrame)} ms), per-application blur gpu {F(perAppGpu)} ms";
            Debug.Log("ffx results-glass: " + _costSummary);
            Finish(true, $"{BuildSummary(view, classic)}; {_costSummary}");
        }

        private static void StageExchange(Snapshot s, BattleEndView view)
        {
            var data = BattleData.Shared;
            var e = new BattleEnd
            {
                Open = true, State = 0x20, GearFull = true, GilWon = 1250, GilLeft = 0, GilStep = 25,
                Side = 0, Cursor = 1, CursorWon = 0, Picked = false, Ap = new byte[4 * BattleView.MaxCharacters],
            };
            var v = new BattleView { CharacterCount = BattleView.MaxCharacters, GearCount = 0, GearKana = false };
            Array.Copy(data.View.Growth, v.Growth, v.Growth.Length);
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || !m.WeaponGear.Used || m.Index >= 8) continue;
                if (e.Rows.Count < 4)
                    e.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = e.Rows.Count < 3 });
                for (int copy = 0; copy < 5 && v.GearCount < 24; copy++)
                    v.Gear[v.GearCount++] = new GearInfo
                    {
                        Id = 0x5000 + v.GearCount, NameRecord = m.WeaponGear.NameId, Character = m.WeaponGear.Character,
                        InUse = copy != 3, WornBy = copy == 0 ? m.Index : 0xff,
                    };
                if (e.GearSpoils.Count < 2)
                    e.GearSpoils.Add(new GearSpoil { Id = (ushort)(0xb000 + e.GearSpoils.Count), Used = true, NameId = m.WeaponGear.NameId, Character = m.WeaponGear.Character });
            }
            e.GearList = v.GearCount;
            e.Top = Math.Max(0, Math.Min(3, v.GearCount - 6));
            view.Staged = e;
            view.StagedView = v;
        }

        private static void ApplyMode(MenuBackground mode) => PcMenuBackdrop.Settings.Mode = mode;

        private string BuildSummary(BattleEndView view, bool classic) =>
            $"results-glass ({(classic ? "classic" : "remastered")}, capture={view.CaptureController.Kind} {view.CaptureController.CapturedLevel}, {_shots} shot(s))";

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && s.World.PlayerControl && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 0.6;
        }

        private void Next(double now) { _phase++; _entered = now; _progressAt = now; }

        private void Tap(GameHost host, double now, double gap) { host.TapUpdates(ConfirmKey); _nextTap = now + gap; }

        private void Shot(string name)
        {
            if (_shotDir == null) return;
            Directory.CreateDirectory(_shotDir);
            string path = Path.Combine(_shotDir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            _shots++;
        }

        private static ProfilerRecorder Recorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch { return default; }
        }

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

        private void Finish(bool pass, string reason)
        {
            if (_finish) return;
            _finish = true;
            BattleEndView.SuppressBackdrop = false;
            PcMenuBackdrop.Settings.Mode = _savedMode;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
