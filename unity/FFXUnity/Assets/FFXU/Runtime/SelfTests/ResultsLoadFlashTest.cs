// FFXU (lane B106, results-load-flash): per-frame logger, 60 fps clip recorder and live check for battle-end loading flash.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B106 live diagnostic and verification check (<c>--selftest-results-load-flash</c>).
    /// <list type="bullet">
    /// <item><c>--rlf-mode=win|flee|room</c>: win N battles in a row (default), flee from battles (no results), or
    /// verify a real cold room change still shows the loading screen.</item>
    /// <item><c>--rlf-mode=auto|autooff</c> (lane B411): auto battle fights (F4, then the supercharge) and the check
    /// never taps first. <c>auto</c> (<c>--auto-battle-results=on</c>) needs each battle's results taken through by the
    /// row's skip, never into the equipment exchange; <c>autooff</c> (<c>--auto-battle-results=off</c>) needs them to
    /// wait 6 s for a press, then taps on as a player would. Each battle's line adds <c>autoTaps=</c> (the skip's
    /// Confirm taps), <c>resS=</c>, <c>resUpdates=</c> (how long the results stayed), <c>items=</c>, <c>gear=</c>,
    /// <c>levelUp=</c> and <c>ok=</c>.</item>
    /// <item><c>--rlf-battles=N</c> (default 10), <c>--rlf-speeds=1,4</c>, <c>--rlf-always1x=on|off|both</c>,
    /// <c>--battle=F,G,N</c> (default 6,0,0).</item>
    /// <item><c>--rlf-clip=DIR</c>: 60 fps <see cref="FrameClip"/> of battle #1's end through results and back to field.</item>
    /// <item><c>--rlf-log=FILE</c>: per-frame CSV around every battle end (default <c>results-load-flash.csv</c> in data dir).</item>
    /// <item><c>--rlf-allow-flash</c>: report flash counts without failing (for before-fix evidence).</item>
    /// <item><c>--rlf-music-gaps</c> (lanes B190, B279): also fail when a battle start, battle end/results/field return
    /// (<c>startPauses</c>, <c>endPauses</c>), or cold room change (<c>--rlf-mode=room</c>) paused the game's mix or the
    /// output ran dry; each battle/room line reports both either way.</item>
    /// <item><c>--rlf-room-jump=MAP</c> or <c>--rlf-room-devsave=N</c>: target for <c>--rlf-mode=room</c>.</item>
    /// <item><c>--rlf-census=DIR</c> (lane B248 review): a texture census of each battle's end and the 3 s after it
    /// (<see cref="TextureCensus"/>): <c>census.csv</c>, new render textures' contents and saturated frames as JPEGs.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class ResultsLoadFlashTest : MonoBehaviour
    {
        private const int ConfirmKey = 0x1c, RightKey = 0xcd, PowerupKey = 0x3c, AutoBattleKey = 0x3e;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private string _mode = "win";
        private int _battleField = 6, _battleGroup = 0, _battleFormation = 0;
        private int _battleCount = 10;
        private double[] _speeds = { 1.0, 4.0 };
        private string _always1xMode = "on";
        private bool _allowFlash;
        /// <summary>
        /// Lane B411: <c>--rlf-mode=auto</c> leaves each battle's results to auto battle's skip, which must take them
        /// through (nothing else taps them); <c>--rlf-mode=autooff</c> checks the results wait for a press with the
        /// skip off, then taps on as a player would.
        /// </summary>
        private bool AutoResults => _mode == "auto" || _mode == "autooff";
        /// <summary>"auto" fails when a battle's results stay open this long: the skip did not take them through.</summary>
        private const double AutoResultsMaxSeconds = 15;
        /// <summary>"autooff": how long the results must stay open with no press before the check goes on as a player.</summary>
        private const double AutoOffWaitSeconds = 6;
        private int _autoPassed;
        /// <summary>Lane B190/B279 (<c>--rlf-music-gaps</c>): fail when a battle's start, end or room return paused the
        /// game's mix (a gap in the music) or the output ran dry.</summary>
        private bool _musicGaps;
        private int _totalStartPauses;
        private int _totalEndPauses;
        private long _totalStartUnderruns;
        private string? _clipDir;
        /// <summary>Lane B248 review (<c>--rlf-census=DIR</c>): every texture new or re-made from the results until 3 s
        /// after the field is back, and every finished frame's saturated share (<see cref="TextureCensus"/>).</summary>
        private TextureCensus? _census;
        private string _logPath = "";
        private StreamWriter? _csv;
        private FrameClip? _clip;
        private bool _clipActive;
        private bool _started, _finished;
        private int _totalShownFrames, _totalFlashEvents;
        private float _overallMaxAlpha;
        private readonly SelfTestProgress _stall = new("ResultsLoadFlash");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-results-load-flash") || GameHost.Instance == null) return;
            new GameObject("Results load flash check").AddComponent<ResultsLoadFlashTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("rlf-mode") ?? "win").ToLowerInvariant();
            _battleCount = Math.Max(1, GameSettings.Int("rlf-battles", 10));
            _allowFlash = GameSettings.Flag("rlf-allow-flash");
            _musicGaps = GameSettings.Flag("rlf-music-gaps");
            _always1xMode = (GameSettings.Arg("rlf-always1x") ?? "on").ToLowerInvariant();

            string battleArg = GameSettings.Arg("battle") ?? "6,0,0";
            string[] bp = battleArg.Split(',');
            if (bp.Length == 3 && int.TryParse(bp[0], out int f) && int.TryParse(bp[1], out int g) && int.TryParse(bp[2], out int fm))
            { _battleField = f; _battleGroup = g; _battleFormation = fm; }

            if (GameSettings.Arg("rlf-speeds") is { Length: > 0 } spArg)
            {
                var parsed = new List<double>();
                foreach (var tok in spArg.Split(','))
                    if (double.TryParse(tok.Trim(), NumberStyles.Float, Inv, out double v) && v > 0) parsed.Add(v);
                if (parsed.Count > 0) _speeds = parsed.ToArray();
            }

            if (GameSettings.Arg("rlf-clip") is { Length: > 0 } cdir)
                _clipDir = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);

            if (GameSettings.Arg("rlf-census") is { Length: > 0 } cen)
                _census = new TextureCensus(Path.IsPathRooted(cen) ? cen : Path.Combine(Paths.Data, cen));

            string logArg = GameSettings.Arg("rlf-log") ?? "results-load-flash.csv";
            _logPath = Path.IsPathRooted(logArg) ? logArg : Path.Combine(Paths.Data, logArg);
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private void OnDestroy()
        {
            AlwaysAtOne.Forced = null;
            GameHost.Instance?.Game?.SetSpeed(1.0);
            _clipActive = false;
            _clip?.Close();
            _csv?.Dispose();
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            _csv = new StreamWriter(_logPath) { AutoFlush = true };
            _csv.WriteLine("battle_idx,speed,always1x,frame,real_time_s,dt_ms,update,world_level,map_level,battle,map_change,scene_loading,map_loading,chars_loading,player_control,fading,results_open,results_state,view_open,backdrop_open,waiting,shown,alpha");

            while (!Late() && !CleanField(host))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, "rlf initial field", 0, SelfTestProgress.BootStallSeconds, "a clean field with player control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            if (Late()) { Finish(false, "initial field never settled"); yield break; }
            // Let showcase spare stage so any flash shows the full loading screen (black + rotating item).
            var screen = LoadingScreen.Instance;
            if (screen == null) { Finish(false, "LoadingScreen.Instance is null"); yield break; }
            for (double until = Time.realtimeSinceStartupAsDouble + 3.0; Time.realtimeSinceStartupAsDouble < until && screen.SpareReady.Length == 0;)
                yield return null;
            var initReveal = new RevealSettleWait(RevealSettleWait.DefaultCapSeconds, 0);
            while (!Late())
            {
                var (revealHolding, foliageReady) = FoliageState();
                if (initReveal.Step(Time.realtimeSinceStartupAsDouble, revealHolding, foliageReady, screen.Shown)) break;
                yield return null;
            }
            if (Late()) { Finish(false, "initial field foliage reveal never finished"); yield break; }
            if (initReveal.CapFailure("initial field") is { } initCap) { Finish(false, initCap); yield break; }
            Debug.Log($"ffx rlf: ready on {host.View.Current?.World.Level} (map {host.View.Current?.World.Map}), spare='{screen.SpareReady}', mode={_mode}");

            if (_mode == "room")
            {
                yield return RunRoomChange(host, screen, Late);
                yield break;
            }

            // Lane B411: a self-test run has the row off unless asked, so the mode says which it needs
            if (AutoResults && FFXU.Runtime.UI.Battle.AutoBattleResultsSkip.Active != (_mode == "auto"))
            { Finish(false, $"--rlf-mode={_mode} needs --auto-battle-results={(_mode == "auto" ? "on" : "off")}"); yield break; }

            bool boostersEnabled = false;
            int battlesDone = 0;
            var perBattle = new List<string>();
            for (int b = 0; b < _battleCount && !Late(); b++)
            {
                double speed = _speeds[Math.Min(_speeds.Length - 1, b * _speeds.Length / _battleCount)];
                bool always1x = _always1xMode == "off" ? false : _always1xMode == "both" ? (b % 2 == 0) : true;
                AlwaysAtOne.Forced = always1x;
                host.Game!.SetSpeed(speed);

                string fieldLevel = host.View.Current!.World.Level;
                // lane B190: the mix's pauses and the output's underruns from the request until the battle draws
                int pauses0 = AudioPause.NativePauses;
                long underruns0 = host.Game.State.AudioUnderruns;
                int startPauses = -1;
                long startUnderruns = -1;
                if (!host.Game.RequestBattle(_battleField, _battleGroup, _battleFormation))
                { Finish(false, $"battle #{b + 1} refused: {host.Game.LastError}"); yield break; }

                // Wait for battle to start and battle arena to draw cleanly.
                bool sawBattle = false, sawCleanBattle = false;
                string battleLevel = "";
                double cleanBattleAt = -1;
                double nextTap = 0;
                bool inEndWindow = false;
                var returnWait = new RevealSettleWait(RevealSettleWait.DefaultCapSeconds, 1.2);
                int shownFrames = 0, flashEvents = 0, waitingFrames = 0;
                bool prevShown = false;
                float maxAlpha = 0f;
                double waitStreakStart = -1, maxWaitMs = 0;
                bool sawResults = false;
                bool clipForThis = _clipDir != null && b == 0;
                string fleeMenuSeen = "";
                uint fleeTapAt = 0;
                bool sawView = false;
                int skipped0 = BattleData.Shared.EmptySkip.SkippedCount;
                // Lane B411 (auto|autooff): when the results opened, how long they stayed, what they showed, the skip's taps
                int autoTaps0 = BattleData.Shared.EmptySkip.AutoTaps;
                double resultsAt = -1, resultsSeconds = -1;
                uint resultsUpdates = 0, waitedState = 0;
                int resItems = 0, resGear = 0, resFlashing = 0;
                bool resGearFull = false, resExchange = false, offWaited = false;

                while (!Late())
                {
                    yield return new WaitForEndOfFrame();
                    if (_finished) yield break;
                    var s = host.View.Current;
                    var world = StateView3D.Instance;
                    var ui = Ui.Instance;
                    if (s == null || world == null) continue;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (_stall.Check(now, $"rlf battle {b + 1}", s.Update, 12, "the battle to keep updating (battle animation)"))
                    { Finish(false, _stall.Message); yield break; }

                    bool battle = s.World.Battle;
                    var end = s.Menus.BattleEnd;
                    bool viewOpen = ui?.Battle?.End?.Open ?? false;
                    bool backdropOpen = ui?.Battle?.End?.BackdropOpen ?? false;
                    bool fadeOut = ResultsBackdropCapture.HasFadeOut(s, Effects.EffectsRuntime.Instance?.Fade.Visible == true);

                    if (battle) sawBattle = true;
                    if (battle && ResultsBackdropCapture.IsBattleMap(s.World.Level) && world.MapLevel == s.World.Level && !fadeOut)
                    {
                        if (!sawCleanBattle)
                        {
                            sawCleanBattle = true; battleLevel = s.World.Level; cleanBattleAt = now;
                            // the intro music has started by now; another 2 s of it is checked below
                        }
                    }

                    if (startPauses < 0 && sawCleanBattle && now - cleanBattleAt >= 2.0)
                    {
                        startPauses = AudioPause.NativePauses - pauses0;
                        startUnderruns = host.Game.State.AudioUnderruns - underruns0;
                    }

                    if (end.Open || viewOpen) sawResults = true;

                    // Enter the battle-end observation window once the battle has drawn cleanly and starts ending.
                    if (!inEndWindow && sawCleanBattle && (now - cleanBattleAt > 0.3)
                        && (end.Open || viewOpen || !battle || s.World.Level != battleLevel || fadeOut))
                    {
                        // the start's window ends with the battle (a short won battle can end within 2 s; the end
                        // window below separately counts pauses through results and the field return)
                        if (startPauses < 0)
                        {
                            startPauses = AudioPause.NativePauses - pauses0;
                            startUnderruns = host.Game.State.AudioUnderruns - underruns0;
                        }
                        inEndWindow = true;
                        _census?.Baseline();
                        Debug.Log($"ffx rlf: battle #{b + 1} end window started at update {s.Update} (level={s.World.Level}, map={world.MapLevel}, battle={battle}, fadeOut={fadeOut}, results={end.Open})");
                        if (clipForThis && _clip == null)
                        {
                            QualitySettings.vSyncCount = 0;
                            Application.targetFrameRate = 60;
                            _clip = new FrameClip(_clipDir!, 1200);
                            _clipActive = true;
                        }
                    }

                    bool waiting = screen.Waiting;
                    bool shown = screen.Shown;
                    float alpha = screen.Alpha;

                    if (inEndWindow)
                    {
                        if (waiting)
                        {
                            waitingFrames++;
                            if (waitStreakStart < 0) waitStreakStart = now;
                            double ms = (now - waitStreakStart) * 1000.0;
                            if (ms > maxWaitMs) maxWaitMs = ms;
                        }
                        else waitStreakStart = -1;

                        if (shown)
                        {
                            shownFrames++;
                            if (!prevShown) flashEvents++;
                            if (alpha > maxAlpha) maxAlpha = alpha;
                        }
                        prevShown = shown;
                    }

                    if (inEndWindow || (sawBattle && (waiting || shown)))
                    {
                        _csv.WriteLine(string.Format(Inv,
                            "{0},{1:F1},{2},{3},{4:F4},{5:F2},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17:X2},{18},{19},{20},{21},{22:F4}",
                            b + 1, speed, always1x ? 1 : 0, Time.frameCount, now, Time.unscaledDeltaTime * 1000.0, s.Update,
                            s.World.Level, world.MapLevel,
                            battle ? 1 : 0, s.World.MapChange ? 1 : 0, s.World.SceneLoading ? 1 : 0,
                            s.World.MapLoading ? 1 : 0, s.World.CharactersLoading,
                            s.World.PlayerControl ? 1 : 0, s.World.Fading ? 1 : 0,
                            end.Open ? 1 : 0, end.State, viewOpen ? 1 : 0, backdropOpen ? 1 : 0,
                            waiting ? 1 : 0, shown ? 1 : 0, alpha));
                    }

                    if (inEndWindow && _census != null)
                    {
                        string phase = battle || end.Open || viewOpen ? "end" : "field";
                        _census.Scan(b + 1, phase, s.Update);
                        if (phase == "field") { _census.ScreenFrame(b + 1, phase, s.Update); _census.EffectDraws(b + 1, phase); }
                    }

                    if (_clipActive && _clip != null)
                    {
                        QualitySettings.vSyncCount = 0;
                        Application.targetFrameRate = 60;
                        _clip.Frame(s.Update);
                    }

                    // Lane B411: in auto|autooff nothing is tapped in the results before their time. "auto" waits for the
                    // row's skip to take them through; "autooff" checks they stay open until the check goes on, below.
                    if (AutoResults)
                    {
                        bool resultsShown = end.Open || viewOpen;
                        if (resultsShown)
                        {
                            if (resultsAt < 0) { resultsAt = now; resultsUpdates = s.Update; }
                            if (end.Items.Count > resItems) resItems = end.Items.Count;
                            if (end.GearSpoils.Count > resGear) resGear = end.GearSpoils.Count;
                            if (end.GearFull) resGearFull = true;
                            if (end.State >= 0x1c) resExchange = true;
                            var rows = end.Rows;
                            int flashing = 0;
                            for (int i = 0; i < rows.Count; i++) if (rows[i].Flash > 0) flashing++;
                            if (flashing > resFlashing) resFlashing = flashing;
                            if (_mode == "auto" && now - resultsAt > AutoResultsMaxSeconds)
                            {
                                Finish(false, $"auto battle's skip left battle #{b + 1}'s results open {AutoResultsMaxSeconds} s at state 0x{end.State:x} (items={resItems}, gear={resGear}, gearFull={resGearFull})");
                                yield break;
                            }
                        }
                        else if (resultsAt >= 0 && resultsSeconds < 0)
                        {
                            resultsSeconds = now - resultsAt;
                            resultsUpdates = unchecked(s.Update - resultsUpdates);
                            // lane B402's own skip hides results with nothing on them and passes them: nobody pressed anything
                            bool emptied = BattleData.Shared.EmptySkip.SkippedCount != skipped0;
                            if (_mode == "autooff" && !offWaited && !emptied)
                            {
                                Finish(false, $"battle #{b + 1}'s results went on by themselves with the skip off, after {resultsSeconds:F2} s");
                                yield break;
                            }
                        }
                    }

                    // Input driving
                    if (_mode == "win")
                    {
                        if (sawBattle && now >= nextTap)
                        {
                            if (battle && !end.Open && !boostersEnabled)
                            {
                                if (!s.Boosters.Powerup) { host.Tap(PowerupKey); nextTap = now + 0.3; }
                                else if (!s.Boosters.AutoBattle) { host.Tap(AutoBattleKey); nextTap = now + 0.3; boostersEnabled = true; }
                                else { boostersEnabled = true; }
                            }
                            else if (((end.Open && !ResultsBackdropCapture.IsClosingState(end.State)) || (battle && !s.Boosters.AutoBattle))
                                && SelfTestInput.TapIfIdle(host, ConfirmKey, 2))
                            {
                                nextTap = now + (end.Open ? 0.35 : 0.35);
                            }
                        }
                    }
                    else if (_mode is "auto" or "autooff")
                    {
                        // Lane B411: auto battle fights, with the supercharge as in "win"; nothing is tapped while the
                        // results show until their time. "autooff": once the results have waited AutoOffWaitSeconds with
                        // no press, Confirm goes on as a player would press it.
                        if (sawBattle && now >= nextTap && battle && !end.Open && !boostersEnabled)
                        {
                            if (!s.Boosters.Powerup) { host.Tap(PowerupKey); nextTap = now + 0.3; }
                            else if (!s.Boosters.AutoBattle) { host.Tap(AutoBattleKey); nextTap = now + 0.3; boostersEnabled = true; }
                            else boostersEnabled = true;
                        }
                        else if (_mode == "autooff" && end.Open && resultsAt >= 0 && now >= nextTap)
                        {
                            if (!offWaited && now - resultsAt >= AutoOffWaitSeconds) { offWaited = true; waitedState = end.State; }
                            if (offWaited && !ResultsBackdropCapture.IsClosingState(end.State)
                                && SelfTestInput.TapIfIdle(host, ConfirmKey, 2)) nextTap = now + 0.35;
                        }
                    }
                    else if (_mode == "flee")
                    {
                        // lane B402: Confirm only while the results are on the screen, as a player would; empty results
                        // stay hidden and the game is walked through them by EmptyResultsSkip alone
                        if (viewOpen) sawView = true;
                        if (viewOpen && end.Open && !ResultsBackdropCapture.IsClosingState(end.State) && now >= nextTap
                            && SelfTestInput.TapIfIdle(host, ConfirmKey, 2))
                        {
                            nextTap = now + 0.35;
                        }
                        // Turn off auto-battle if on, then choose Escape on the right command page.
                        else if (sawBattle && battle && !end.Open && now >= nextTap && unchecked(s.Update - fleeTapAt) >= 6)
                        {
                            var m = s.Menus;
                            var data = BattleData.Shared;
                            var list = data.View.List;
                            int press = 0;
                            if (s.Boosters.AutoBattle) { host.Tap(AutoBattleKey); nextTap = now + 0.3; }
                            else if (m.BattleTarget.Open)
                            {
                                press = ConfirmKey;
                            }
                            else if (m.BattleWindow != 0 && data.View.ActingActor == BattleView.NoActor)
                            {
                                bool onRight = list.Open && BattleMenuView.TabFor(m.BattleDepth, list.Page) == BattleMenuView.PageTab.Right;
                                if (!onRight)
                                {
                                    press = RightKey;
                                }
                                else if (list.Count > 0)
                                {
                                    int want = -1;
                                    for (int i = 0; i < list.Count; i++)
                                    {
                                        if (list.Cells[i].Blank || list.Cells[i].Locked) continue;
                                        string label = data.Text?.Kernel(list.Cells[i].Id) ?? "";
                                        if (label.IndexOf("Escape", StringComparison.OrdinalIgnoreCase) >= 0) { want = i; break; }
                                    }
                                    if (want < 0) want = Math.Min(2, list.Count - 1);
                                    int step = CommandList.Step(list.Cursor, want, list.Columns, list.Count);
                                    press = step != 0 ? step : ConfirmKey;
                                }
                                else press = RightKey;
                            }
                            if (press != 0)
                            {
                                string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{list.Open}/{list.Window}/{list.Cursor}";
                                bool settled = seen == fleeMenuSeen;
                                fleeMenuSeen = seen;
                                nextTap = now + 0.3;
                                if (press != ConfirmKey || settled)
                                {
                                    host.TapUpdates(press, 1);
                                    fleeTapAt = s.Update;
                                }
                            }
                        }
                    }

                    // Check completion: returned to clean field after battle ended (wait for any foliage reveal hold first).
                    if (inEndWindow && !battle && !end.Open && !viewOpen && CleanField(host) && s.World.Level == fieldLevel)
                    {
                        var (revealHolding, foliageReady) = FoliageState();
                        if (returnWait.Step(now, revealHolding, foliageReady)) break;
                    }
                    else
                    {
                        returnWait.Reset();
                    }
                }

                if (Late()) { Finish(false, $"timed out during battle #{b + 1}"); yield break; }
                if (returnWait.CapFailure($"battle #{b + 1} field return") is { } returnCap) { Finish(false, returnCap); yield break; }

                if (_clipActive && _clip != null)
                {
                    _clipActive = false;
                    double drainDeadline = Time.realtimeSinceStartupAsDouble + 15.0;
                    while (_clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drainDeadline) yield return null;
                    Debug.Log($"ffx rlf: clip saved {_clip.Frames} frames ({_clip.Skipped} skipped) to {_clipDir}");
                    _clip.Close();
                    _clip = null;
                    Application.targetFrameRate = -1;
                }

                if (startPauses < 0) { startPauses = AudioPause.NativePauses - pauses0; startUnderruns = host.Game.State.AudioUnderruns - underruns0; }
                int totalPauses = AudioPause.NativePauses - pauses0;
                int endPauses = Math.Max(0, totalPauses - startPauses);
                _totalStartPauses += startPauses;
                _totalEndPauses += endPauses;
                _totalStartUnderruns += startUnderruns;
                battlesDone++;
                _totalShownFrames += shownFrames;
                _totalFlashEvents += flashEvents;
                if (maxAlpha > _overallMaxAlpha) _overallMaxAlpha = maxAlpha;
                string line = $"#{b + 1}(x{speed:F0},a1x={(always1x ? 1 : 0)},res={(sawResults ? 1 : 0)},view={(sawView ? 1 : 0)},skipped={BattleData.Shared.EmptySkip.SkippedCount - skipped0}):waitF={waitingFrames},maxWait={maxWaitMs:F0}ms,shownF={shownFrames},flashes={flashEvents},maxA={maxAlpha:F3},startPauses={startPauses},endPauses={endPauses},startUnderruns={startUnderruns}";
                perBattle.Add(line);
                // Lane B411: what the results showed and who took them through
                if (AutoResults)
                {
                    int autoTaps = BattleData.Shared.EmptySkip.AutoTaps - autoTaps0;
                    // lane B402's own skip passed them (nothing on them): no press was needed either way
                    bool emptied = BattleData.Shared.EmptySkip.SkippedCount != skipped0;
                    bool passed = _mode == "auto"
                        ? sawResults && resultsSeconds >= 0 && (resGearFull || !resExchange) && (autoTaps > 0 || emptied)
                        : sawResults && autoTaps == 0 && (offWaited || emptied);
                    if (passed) _autoPassed++;
                    line += $", autoTaps={autoTaps}, resS={(resultsSeconds < 0 ? 0 : resultsSeconds):F2}, resUpdates={resultsUpdates}"
                        + $", items={resItems}, gear={resGear}, gearFull={(resGearFull ? 1 : 0)}, levelUp={(resFlashing > 0 ? 1 : 0)}"
                        + $", waitedAt={(offWaited ? "0x" + waitedState.ToString("x") : "-")}, ok={(passed ? 1 : 0)}";
                    perBattle[perBattle.Count - 1] = line;
                }
                Debug.Log("ffx rlf: battle " + line);

                // Brief breather between battles on clean field (the census watches 3 s more of it).
                for (double until = Time.realtimeSinceStartupAsDouble + (_census != null ? 3.0 : 0.4); Time.realtimeSinceStartupAsDouble < until;)
                {
                    yield return new WaitForEndOfFrame();
                    if (_census != null && host.View.Current is { } cs)
                    {
                        _census.Scan(b + 1, "after", cs.Update);
                        _census.ScreenFrame(b + 1, "after", cs.Update);
                        _census.EffectDraws(b + 1, "after");
                    }
                }
            }

            AlwaysAtOne.Forced = null;
            host.Game?.SetSpeed(1.0);
            bool ok = battlesDone == _battleCount && (_allowFlash || _totalShownFrames == 0)
                && (!_musicGaps || _totalStartPauses == 0 && _totalEndPauses == 0 && _totalStartUnderruns == 0)
                && (!AutoResults || _autoPassed == _battleCount);
            Finish(ok, $"{_mode}: {battlesDone}/{_battleCount} battles, totalShownFrames={_totalShownFrames}, flashEvents={_totalFlashEvents}, maxAlpha={_overallMaxAlpha:F3}, startPauses={_totalStartPauses}, endPauses={_totalEndPauses}, startUnderruns={_totalStartUnderruns}; {string.Join("; ", perBattle)}");
        }

        private IEnumerator RunRoomChange(GameHost host, LoadingScreen screen, Func<bool> late)
        {
            string fromLevel = host.View.Current!.World.Level;
            int pauses0 = AudioPause.NativePauses;
            long underruns0 = host.Game!.State.AudioUnderruns;
            int jumpMap = GameSettings.Int("rlf-room-jump", 0);
            int devSave = GameSettings.Int("rlf-room-devsave", 0);
            if (jumpMap > 0)
            {
                if (!host.Game!.RequestMapJump(jumpMap, 0))
                { Finish(false, $"RequestMapJump({jumpMap}, 0) refused: {host.Game.LastError}"); yield break; }
            }
            else
            {
                int targetSave = devSave > 0 ? devSave : 33;
                if (!host.Game!.RequestDevSave(targetSave))
                { Finish(false, $"RequestDevSave({targetSave}) refused: {host.Game.LastError}"); yield break; }
            }

            double began = Time.realtimeSinceStartupAsDouble;
            bool leftOld = false, arrived = false;
            int waitingFrames = 0, shownFrames = 0;
            float maxAlpha = 0f;
            double waitMs = 0;
            string toLevel = "";

            while (!late())
            {
                yield return new WaitForEndOfFrame();
                var s = host.View.Current;
                var world = StateView3D.Instance;
                if (s == null || world == null) continue;
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, "rlf room change", s.Update, 30, "the destination room to load"))
                { Finish(false, _stall.Message); yield break; }
                if (s.World.Level != fromLevel && MapPrefetch.IsMapLevel(s.World.Level))
                {
                    if (!leftOld) { leftOld = true; began = now; toLevel = s.World.Level; }
                    if (screen.Waiting) waitingFrames++;
                    if (screen.Shown) { shownFrames++; if (screen.Alpha > maxAlpha) maxAlpha = screen.Alpha; }
                    if (world.MapLevel == s.World.Level)
                    {
                        waitMs = (now - began) * 1000.0;
                        arrived = true;
                        break;
                    }
                }
            }

            if (!arrived) { Finish(false, $"room change from {fromLevel} never completed"); yield break; }
            var revealWait = new RevealSettleWait();
            while (!late())
            {
                yield return new WaitForEndOfFrame();
                if (screen.Waiting) waitingFrames++;
                if (screen.Shown) { shownFrames++; if (screen.Alpha > maxAlpha) maxAlpha = screen.Alpha; }
                var (revealHolding, foliageReady) = FoliageState();
                if (revealWait.Step(Time.realtimeSinceStartupAsDouble, revealHolding, foliageReady, screen.Shown))
                    break;
            }
            if (late()) { Finish(false, $"room {fromLevel}->{toLevel} timed out waiting for foliage reveal"); yield break; }
            if (revealWait.CapFailure($"room {fromLevel}->{toLevel}") is { } roomCap) { Finish(false, roomCap); yield break; }
            int pauses = AudioPause.NativePauses - pauses0;
            long underruns = host.Game!.State.AudioUnderruns - underruns0;
            bool ok = shownFrames > 0 && (!_musicGaps || pauses == 0 && underruns == 0);
            Debug.Log($"ffx rlf: room change {fromLevel} -> {toLevel}: wait={waitMs:F0}ms, revealWait={revealWait.RevealWaitMs:F0}ms, waitingFrames={waitingFrames}, shownFrames={shownFrames}, maxAlpha={maxAlpha:F3}, pauses={pauses}, underruns={underruns}");
            Finish(ok, $"room {fromLevel}->{toLevel}: wait={waitMs:F0}ms, revealWait={revealWait.RevealWaitMs:F0}ms, shownFrames={shownFrames}, maxAlpha={maxAlpha:F3}, pauses={pauses}, underruns={underruns}");
        }

        private static (bool RevealHolding, bool FoliageReady) FoliageState()
        {
            var foliage = Looks.Foliage.FoliageRuntime.Instance;
            return (foliage is { RevealHolding: true }, foliage is not { Ready: false });
        }

        private static bool CleanField(GameHost host) =>
            host.View.Current is { } s && s.Save.Valid && !s.World.Battle && !s.World.MapChange
            && !s.World.SceneLoading && !s.World.MapLoading && s.World.PlayerControl
            && MapPrefetch.IsMapLevel(s.World.Level) && StateView3D.Instance?.MapLevel == s.World.Level;

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            AlwaysAtOne.Forced = null;
            GameHost.Instance?.Game?.SetSpeed(1.0);
            _clipActive = false;
            _clip?.Close();
            _clip = null;
            _csv?.Dispose();
            _csv = null;
            if (_census != null)
            {
                string c = $"census new={_census.NewTextures} remade={_census.Remade} saturatedRts={_census.Saturated} saturatedFrames={_census.FlaggedFrames}";
                Debug.Log("ffx rlf: " + c);
                _census.Close(c);
                _census = null;
            }
            Debug.Log($"ffx rlf: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }

    /// <summary>
    /// Lane B287: waits for a room's foliage reveal hold to finish (<see cref="Looks.Foliage.FoliageRuntime.RevealHolding"/>
    /// and <see cref="Looks.Foliage.FoliageRuntime.Ready"/>, plus any covering loading screen when requested), capped at
    /// <see cref="CapSeconds"/>, before running a post-reveal settle window. Pure (no Unity calls) for EditMode tests.
    /// </summary>
    internal sealed class RevealSettleWait
    {
        /// <summary>Upper bound on waiting for a room's foliage reveal to finish, seconds (above <see cref="Looks.Foliage.FoliageRevealHold.DefaultLimitSeconds"/>).</summary>
        internal const double DefaultCapSeconds = 6.0;
        /// <summary>Post-reveal settle window after foliage reveal and loading screen clear, seconds.</summary>
        internal const double DefaultSettleSeconds = 1.0;

        public readonly double CapSeconds;
        public readonly double SettleSeconds;
        private double _startedAt = -1;
        private double _revealedAt = -1;

        public bool RevealFinished { get; private set; }
        public bool TimedOut { get; private set; }
        public double RevealWaitMs { get; private set; }

        public RevealSettleWait(double capSeconds = DefaultCapSeconds, double settleSeconds = DefaultSettleSeconds)
        {
            CapSeconds = capSeconds > 0 ? capSeconds : DefaultCapSeconds;
            SettleSeconds = settleSeconds >= 0 ? settleSeconds : DefaultSettleSeconds;
        }

        /// <summary>
        /// Review of B287: the self-test's failure line when the wait ended on <see cref="CapSeconds"/> rather than the
        /// reveal's done signal (null otherwise). A capped wait is a failure, never a pass: the picture read after it may
        /// still be held by the reveal.
        /// </summary>
        public string? CapFailure(string where) => TimedOut
            ? FormattableString.Invariant($"{where}: foliage reveal or loading screen still holding after the {CapSeconds:F1} s cap")
            : null;

        public void Reset()
        {
            _startedAt = -1;
            _revealedAt = -1;
            RevealFinished = false;
            TimedOut = false;
            RevealWaitMs = 0;
        }

        /// <summary>
        /// Advances one frame at <paramref name="now"/>. Returns <c>true</c> once the foliage reveal has finished and
        /// <see cref="SettleSeconds"/> of post-reveal time has elapsed, or immediately once <see cref="CapSeconds"/>
        /// elapses without the reveal finishing (<see cref="TimedOut"/>).
        /// </summary>
        public bool Step(double now, bool revealHolding, bool foliageReady, bool screenCovering = false)
        {
            if (_startedAt < 0) _startedAt = now;
            if (!RevealFinished)
            {
                bool pending = revealHolding || !foliageReady || screenCovering;
                if (!pending)
                {
                    RevealFinished = true;
                    _revealedAt = now;
                    RevealWaitMs = Math.Max(0, (now - _startedAt) * 1000.0);
                }
                else if (now - _startedAt >= CapSeconds)
                {
                    RevealFinished = true;
                    TimedOut = true;
                    _revealedAt = now;
                    RevealWaitMs = Math.Max(0, (now - _startedAt) * 1000.0);
                    return true;
                }
                else
                {
                    return false;
                }
            }
            return now - _revealedAt >= SettleSeconds;
        }
    }
}
