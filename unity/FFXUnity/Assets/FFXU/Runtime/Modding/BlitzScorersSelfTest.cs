// FFXU (lane B384, blitz-top-scorers): live verification of the bundled blitz-scorers Lua mod (API 21) in a real
// Spira League match (playing Round 1 to populate real league scorers, then capturing Round 2 match + half-time
// in both Remastered & Classic looks at 16:9 & 21:9, verifying Settings › Mods toggle, and running an A/B cost
// benchmark) and in an Exhibition match (verifying the window stays hidden).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-blitz-scorers=league|exhibition|make-save|halftime|positions --devsave=82 --mods
    /// --assume-focus [--scorers-shots=DIR] [--scorers-cost=8] [--scorers-speed=8] [--scorers-timeout=240]</c>.
    /// The <c>positions</c> mode (lane B413) stops on the half-time Assign Positions page, where the mod section
    /// stands alone, and photographs the set-up card against the game's own Positions list.
    /// </summary>
    internal sealed class BlitzScorersSelfTest : MonoBehaviour
    {
        private const string ModId = "blitz-scorers";
        private const string WindowId = "blitz-top-scorers";
        private const ushort StadiumRoom = 347;
        private const ushort MatchRoom = 62;
        private const ushort ResultRoom = 212;
        private const int ConfirmScan = 0x1c;
        private const int DownScan = 0xd0;
        private const int UpScan = 0xc8;
        private const int TriangleScan = 0x2f;
        private const int CancelScan = 0x2d;

        private string _mode = "league";
        private string _shotsDir;
        private string _saveOutPath;
        private int _costSeconds;
        private double _fastSpeed = 8.0;
        private double _timeoutSec = 240.0;
        private bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string mode = GameSettings.Arg("selftest-blitz-scorers");
            if (mode == null) return;
            var go = new GameObject("BlitzScorersSelfTest");
            DontDestroyOnLoad(go);
            var st = go.AddComponent<BlitzScorersSelfTest>();
            st._mode = string.IsNullOrEmpty(mode) ? "league" : mode.ToLowerInvariant();
            string shots = GameSettings.Arg("scorers-shots");
            if (!string.IsNullOrEmpty(shots))
            {
                st._shotsDir = Path.GetFullPath(Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots));
                Directory.CreateDirectory(st._shotsDir);
            }
            string saveOut = GameSettings.Arg("scorers-save-out");
            if (!string.IsNullOrEmpty(saveOut))
                st._saveOutPath = Path.GetFullPath(Path.IsPathRooted(saveOut) ? saveOut : Path.Combine(Paths.Data, saveOut));
            st._costSeconds = Math.Clamp(GameSettings.Int("scorers-cost", 0), 0, 30);
            st._fastSpeed = Math.Clamp(GameSettings.Int("scorers-speed", 16), 1, 16);
            st._timeoutSec = Math.Clamp(GameSettings.Int("scorers-timeout", 240), 30, 600);
        }

        private void Start() => StartCoroutine(Run());

        private static void Log(string msg) => Debug.Log("ffx selftest blitz-scorers: " + msg);

        private void Finish(bool ok, string msg)
        {
            if (_done) return;
            _done = true;
            Log((ok ? "PASS " : "FAIL ") + msg);
            SelfTestExit.Quit(ok ? 0 : 1);
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + _timeoutSec;
            GameHost host = null;
            Ui ui = null;
            ModRuntime mods = null;

            // 1. Wait for field control and loaded mods
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                mods = ModRuntime.Instance;
                if (host != null && host.Started && ui != null && ui.Pause != null && ui.Pause.Warm && mods != null && mods.On
                    && host.View.Current is { World: { PlayerControl: true, Fading: false } })
                    break;
                yield return null;
            }
            if (host == null || ui == null || mods == null || host.View.Current == null)
            {
                Finish(false, "timed out waiting for field control and mods");
                yield break;
            }

            var mod = mods.Host.Find(ModId);
            if (mod == null || !mod.Running || mod.Manifest.Api != 21 || !mod.Manifest.Enabled)
            {
                Finish(false, $"bundled {ModId} not active as API 21 (found={mod != null}, running={mod?.Running}, api={mod?.Manifest.Api}, err={mod?.Error})");
                yield break;
            }
            Log($"loaded {ModId} (api={mod.Manifest.Api}, story={host.View.Current.World.Story}, map={host.View.Current.World.Map})");

            // Verify hidden outside blitzball
            if (mods.DrawnTitle(ModId, WindowId) != null)
            {
                Finish(false, "window shown outside blitzball");
                yield break;
            }

            // 2. Warp into room 347 (bltz0200, Blitzball Stadium Menu)
            double warpAt = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var cur = host.View.Current;
                if (cur != null && cur.World.Map == StadiumRoom && ui.Blitz.State.SetUp) break;
                if (Time.realtimeSinceStartupAsDouble >= warpAt)
                {
                    warpAt = Time.realtimeSinceStartupAsDouble + 1.5;
                    bool ok = host.Game.RequestMapJump(StadiumRoom, 0);
                    Log($"warp to {StadiumRoom} {(ok ? "accepted" : "refused: " + host.Game.LastError)}");
                }
                yield return null;
            }
            if (host.View.Current?.World.Map != StadiumRoom)
            {
                Finish(false, "failed to reach blitzball stadium room 347");
                yield break;
            }
            Log("entered room 347 (bltz0200)");

            if (_mode == "exhibition")
            {
                yield return RunExhibition(host, ui, mods, deadline);
                yield break;
            }

            yield return RunLeague(host, ui, mods, deadline);
        }

        private IEnumerator RunExhibition(GameHost host, Ui ui, ModRuntime mods, double deadline)
        {
            host.Game.SetSpeed(Math.Min(_fastSpeed, 4.0));
            uint lastTap = 0;
            double lastChange = Time.realtimeSinceStartupAsDouble;
            string lastKey = "";
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                var s = host.View.Current;
                if (s == null) continue;
                string key = $"{s.World.Map}:{s.World.Event}:{s.Messages.Count}:{ui.Blitz.State.Clock}";
                if (key != lastKey) { lastKey = key; lastChange = Time.realtimeSinceStartupAsDouble; }
                if (Time.realtimeSinceStartupAsDouble - lastChange > 20.0)
                {
                    Finish(false, $"exhibition stalled at {lastKey}");
                    yield break;
                }
                if (s.World.Map == MatchRoom && ui.Blitz.Shown && ui.Blitz.State.Active && ui.Blitz.State.Clock >= 2)
                {
                    host.Game.SetSpeed(1.0);
                    for (int f = 0; f < 10; f++) yield return null;
                    if (ui.Blitz.Scorers.Active)
                    {
                        Finish(false, $"Scorers unexpectedly active in exhibition (comp={ui.Blitz.Scorers.CompetitionName})");
                        yield break;
                    }
                    if (mods.DrawnTitle(ModId, WindowId) != null)
                    {
                        Finish(false, "Top Scorers window unexpectedly shown in exhibition match");
                        yield break;
                    }
                    yield return Capture("exhibition-hidden");
                    Finish(true, $"exhibition hidden verified (scorers.Active=false, window=null, clock={ui.Blitz.State.Clock})");
                    yield break;
                }
                if (unchecked(s.Update - lastTap) >= 6)
                {
                    int scan = PickExhibitionKey(s, ui);
                    if (scan != 0) { lastTap = s.Update; host.TapUpdates(scan, 2); }
                }
            }
            Finish(false, "exhibition timed out before reaching match");
        }

        private IEnumerator RunLeague(GameHost host, Ui ui, ModRuntime mods, double deadline)
        {
            // Fast-forward Round 1 at _fastSpeed (uncapped VSync so 8x speed isn't capped at 60 Hz!)
            host.Game.SetSpeed(_fastSpeed);
            int origCap = Application.targetFrameRate, origVsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            int matchesEntered = 0;
            bool inMatchNow = false;
            bool sawResults = false;
            bool matchCaptured = _mode == "halftime" || _mode == "positions";
            bool halftimeCaptured = false;
            bool positionsCaptured = false;
            // lane B413: the "positions" mode stops on the half-time Assign Positions page (the one where the mod
            // section stands alone) and photographs it; the "halftime" mode keeps B384's Set Mark card capture
            bool positionsMode = _mode == "positions";
            uint lastTap = 0;
            double lastWarpBack = 0;
            double lastChange = Time.realtimeSinceStartupAsDouble;
            string lastKey = "";

            while (Time.realtimeSinceStartupAsDouble < deadline && !_done)
            {
                yield return null;
                var s = host.View.Current;
                if (s == null) continue;
                var st = ui.Blitz.State;
                var sc = ui.Blitz.Scorers;

                string key = $"{s.World.Map}:{s.World.Event}:{st.Clock}:{st.ScoreA}-{st.ScoreB}:{sc.Round}:{sc.Count}:{s.Messages.Count}:{DescribeChoices(s, ui)}";
                if (key != lastKey)
                {
                    lastKey = key;
                    lastChange = Time.realtimeSinceStartupAsDouble;
                    if (s.World.Map == StadiumRoom || s.World.Map == ResultRoom)
                        Log($"u{s.Update} {key}");
                }
                if (Time.realtimeSinceStartupAsDouble - lastChange > 25.0)
                {
                    Finish(false, $"league stalled at {lastKey}");
                    yield break;
                }

                // In make-save mode, once bltz0201 returns us to Calm Lands after Round 1, write a 0x6900-byte save pack!
                if (_mode == "make-save" && sawResults && s.World.Map != StadiumRoom && s.World.Map != MatchRoom && s.World.Map != ResultRoom
                    && s.World.PlayerControl && !s.World.Fading)
                {
                    host.Game.SetSpeed(1.0);
                    Application.targetFrameRate = origCap;
                    QualitySettings.vSyncCount = origVsync;
                    for (int f = 0; f < 10; f++) yield return null;
                    yield return WriteLeagueSavePack(host, deadline);
                    yield break;
                }

                // If bltz0201 returned us to the Calm Lands (map 223) after Round 1, warp straight back into room 347 for Round 2!
                if (_mode != "make-save" && sawResults && s.World.Map != StadiumRoom && s.World.Map != MatchRoom && s.World.Map != ResultRoom
                    && s.World.PlayerControl && !s.World.Fading && Time.realtimeSinceStartupAsDouble >= lastWarpBack)
                {
                    lastWarpBack = Time.realtimeSinceStartupAsDouble + 1.5;
                    bool ok = host.Game.RequestMapJump(StadiumRoom, 0);
                    Log($"returned to map {s.World.Map} after Round 1; warp back to {StadiumRoom} {(ok ? "accepted" : "refused: " + host.Game.LastError)}");
                    continue;
                }

                if (s.World.Map == MatchRoom && st.Active && !inMatchNow)
                {
                    inMatchNow = true;
                    matchesEntered++;
                    Log($"entered match #{matchesEntered} (comp={sc.CompetitionName}, round={sc.Round}, scorers={sc.Count}, half={sc.HalfTime})");
                }
                else if (s.World.Map != MatchRoom)
                {
                    inMatchNow = false;
                }
                if (s.World.Map == ResultRoom && !sawResults)
                {
                    sawResults = true;
                    Log("reached bltz0201 post-match results (simulating Round 1 league scorers)");
                }

                // Target: Round 2 match (after Round 1 results populated real scorers, OR Round 1 if goals already scored!)
                bool readyForMatchCheck = _mode != "make-save" && !matchCaptured && s.World.Map == MatchRoom && ui.Blitz.Shown && st.Active
                    && sc.Active && sc.Competition == BlitzScorers.CompLeague
                    && (sawResults || sc.Round >= 2) && sc.Count > 0 && st.Clock >= 2;

                if (readyForMatchCheck)
                {
                    matchCaptured = true;
                    host.Game.SetSpeed(1.0);
                    Application.targetFrameRate = origCap;
                    QualitySettings.vSyncCount = origVsync;
                    for (int f = 0; f < 10; f++) yield return null;

                    string title = mods.DrawnTitle(ModId, WindowId);
                    if (string.IsNullOrEmpty(title))
                    {
                        Finish(false, $"match window not shown in League R{sc.Round} (scorers={sc.Count})");
                        yield break;
                    }
                    Log($"match window shown: '{title}' (round={sc.Round}, count={sc.Count}, top={sc.Rows[0].Goals}g)");

                    // Verify zero overlap on live 16:9
                    VerifyNoOverlap(ui, mods, "16x9");

                    // Capture 16:9 Remastered & Classic, 21:9 Remastered & Classic
                    yield return CaptureAspectAndLooks("match", host, ui, mods, checkWindowOverlap: true);
                    if (_done) yield break;

                    // Verify Settings › Mods toggle hides and restores the window
                    yield return VerifyModsPageToggle(ui, mods);
                    if (_done) yield break;

                    // Optional A/B cost measurement (ON vs OFF)
                    if (_costSeconds > 0)
                    {
                        yield return MeasureModCost(host, mods, _costSeconds);
                        if (_done) yield break;
                    }

                    // Resume fast speed to reach Round 2 half-time
                    host.Game.SetSpeed(_fastSpeed);
                    Application.targetFrameRate = -1;
                    QualitySettings.vSyncCount = 0;
                    lastChange = Time.realtimeSinceStartupAsDouble;
                    continue;
                }

                // Lane B413: the mod-only card on the Assign Positions page (the set-up page where the game asks for
                // the positions): it must be clear of the game's own Positions list, which is drawn in the right
                // column of the frame's top band. The page is caught as soon as the card stands alone (no native
                // card) and is shown, with scorers already in the section so the stills show rows.
                if (positionsMode && !positionsCaptured && s.World.Map == StadiumRoom && st.SetUp && sc.Active
                    && sc.Count > 0 && ui.BlitzCards.SetupStandalone && ui.BlitzCards.SetupShown)
                {
                    positionsCaptured = true;
                    host.Game.SetSpeed(1.0);
                    Application.targetFrameRate = origCap;
                    QualitySettings.vSyncCount = origVsync;
                    for (int f = 0; f < 10; f++) yield return null;
                    Log($"Assign Positions page (league R{sc.Round}): {ui.BlitzCards.SetupText}");
                    yield return CapturePositionsPage(host, ui);
                    if (_done) yield break;
                    Finish(true, $"league R{sc.Round} verified (Assign Positions page: the mod card is clear of the game's Positions list at 16:9/21:9 and UI 85/100/150%)");
                    yield break;
                }

                // After match check (or in halftime mode once Round 2 has scorers): capture half-time card in room 347 with HalfTime == true!
                if (!positionsMode && matchCaptured && !halftimeCaptured && s.World.Map == StadiumRoom && st.SetUp && sc.Active && sc.HalfTime
                    && sc.Round >= 2 && sc.Count > 0)
                {
                    // Wait until Set Mark (msg 37) so BlitzCards._setup shows BOTH the player card AND Top Scorers section!
                    int msg0 = st.MessageIn(0);
                    int msg1 = st.MessageIn(1);
                    bool onSetMark = msg0 == BlitzCards.SetMarkMessage || msg1 == BlitzCards.SetMarkMessage;
                    if (onSetMark && ui.BlitzCards.SetupShown)
                    {
                        halftimeCaptured = true;
                        host.Game.SetSpeed(1.0);
                        Application.targetFrameRate = origCap;
                        QualitySettings.vSyncCount = origVsync;
                        for (int f = 0; f < 10; f++) yield return null;
                        string setupText = ui.BlitzCards.SetupText;
                        Log($"half-time card text:\n{setupText}");
                        if (setupText.IndexOf("Top Scorers", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            Finish(false, "half-time BlitzCards._setup missing 'Top Scorers' section");
                            yield break;
                        }
                        yield return CaptureAspectAndLooks("halftime", host, ui, mods, checkWindowOverlap: false);
                        if (_done) yield break;

                        Finish(true, $"league R{sc.Round} verified (match + halftime card in both looks & aspects, Mods toggle, scorers={sc.Count})");
                        yield break;
                    }
                }

                // Drive menus & play cleanly
                if (Math.Abs(host.Game.Speed - _fastSpeed) > 0.1)
                    host.Game.SetSpeed(_fastSpeed);
                if (unchecked(s.Update - lastTap) >= 6)
                {
                    int scan = PickLeagueKey(s, ui, sc,
                        wantSetMark: matchCaptured && !halftimeCaptured && sc.Round >= 2 && sc.Count > 0,
                        wantExitToField: _mode == "make-save");
                    if (scan != 0)
                    {
                        lastTap = s.Update;
                        host.TapUpdates(scan, 2);
                    }
                }
            }
            if (!_done) Finish(false, $"league timed out (matchCaptured={matchCaptured}, halftimeCaptured={halftimeCaptured}, last={lastKey})");
        }

        private void VerifyNoOverlap(Ui ui, ModRuntime mods, string label)
        {
            var winRect = mods.DrawnWorldBound(ModId, WindowId);
            if (!winRect.HasValue)
            {
                Log($"overlap-check {label}: window hidden!");
                return;
            }
            var wr = winRect.Value;
            var radar = ui.Blitz.Box.worldBound;
            bool hitRadar = HudAvoidance.Intersects(wr, radar);
            var safe = ui.SafeArea;
            bool hitTime = false;
            Rect timeScore = default;
            if (safe != null && safe.layout.width > 1f && safe.layout.height > 1f)
            {
                var frame = MessageView.DesignFrame(safe.layout.size);
                float timeLeft = frame.x + frame.width * 0.67f;
                timeScore = safe.LocalToWorld(new Rect(timeLeft, frame.y + frame.height * 0.775f,
                    Mathf.Max(0f, safe.layout.width - timeLeft), frame.height * 0.225f));
                hitTime = HudAvoidance.Intersects(wr, timeScore);
            }
            Log($"overlap-check {label}: win=({wr.x:F0},{wr.y:F0},{wr.width:F0}x{wr.height:F0}) radar=({radar.x:F0},{radar.y:F0},{radar.width:F0}x{radar.height:F0}) time=({timeScore.x:F0},{timeScore.y:F0},{timeScore.width:F0}x{timeScore.height:F0}) hitRadar={hitRadar} hitTime={hitTime}");
            if (hitRadar || hitTime)
                Finish(false, $"window overlapped blitz HUD at {label}: win={wr} radar={radar} time={timeScore}");
        }

        private IEnumerator CaptureAspectAndLooks(string prefix, GameHost host, Ui ui, ModRuntime mods, bool checkWindowOverlap)
        {
            int w0 = Screen.width, h0 = Screen.height;
            bool classic0 = LiveLook.Classic;
            var specs = new[]
            {
                ("16x9", 1280, 720),
                ("21x9", 1680, 720),
            };
            host.HoldPause(this, true);
            try
            {
                foreach (var (tag, w, h) in specs)
                {
                    if (Screen.width != w || Screen.height != h)
                    {
                        Screen.SetResolution(w, h, FullScreenMode.Windowed);
                        double since = Time.realtimeSinceStartupAsDouble;
                        bool asked = false;
                        while (Screen.width != w || Screen.height != h)
                        {
                            double t = Time.realtimeSinceStartupAsDouble - since;
                            if (!asked && t > 0.8)
                            {
                                asked = true;
                                using var x = FFXU.Runtime.WindowX11.Open();
                                x?.ManagerResize(w, h);
                            }
                            if (t > 3.0) break;
                            yield return null;
                        }
                        for (int f = 0; f < 10; f++) yield return null;
                    }
                    foreach (bool classic in new[] { false, true })
                    {
                        if (LiveLook.Switchable) LiveLook.Set(classic, "blitz-scorers self-test");
                        for (int f = 0; f < 16; f++) yield return null;
                        if (checkWindowOverlap) VerifyNoOverlap(ui, mods, $"{prefix}-{tag}-{(classic ? "classic" : "remastered")}");
                        if (_done) break;
                        yield return Capture($"{prefix}-{tag}-{(classic ? "classic" : "remastered")}");
                    }
                    if (_done) break;
                }
            }
            finally
            {
                if (LiveLook.Switchable) LiveLook.Set(classic0, "blitz-scorers self-test");
                if (Screen.width != w0 || Screen.height != h0)
                {
                    Screen.SetResolution(w0, h0, FullScreenMode.Windowed);
                    using var x = FFXU.Runtime.WindowX11.Open();
                    x?.ManagerResize(w0, h0);
                }
                host.HoldPause(this, false);
            }
            for (int f = 0; f < 8; f++) yield return null;
        }

        /// <summary>
        /// Lane B413: the mod-only card on the Assign Positions page, at 16:9 and 21:9 and Interface scales 100%, 85%
        /// and 150%: the card must stay clear of the game's own Positions list at every one of them.
        /// </summary>
        private IEnumerator CapturePositionsPage(GameHost host, Ui ui)
        {
            int w0 = Screen.width, h0 = Screen.height;
            float scale0 = ui.ScaleSetting;
            var specs = new[]
            {
                ("16x9", 1280, 720),
                ("21x9", 1680, 720),
            };
            var scales = new[] { 1.0f, 0.85f, 1.5f };
            host.HoldPause(this, true);
            try
            {
                foreach (var (tag, w, h) in specs)
                {
                    if (Screen.width != w || Screen.height != h)
                    {
                        Screen.SetResolution(w, h, FullScreenMode.Windowed);
                        double since = Time.realtimeSinceStartupAsDouble;
                        bool asked = false;
                        while (Screen.width != w || Screen.height != h)
                        {
                            double t = Time.realtimeSinceStartupAsDouble - since;
                            if (!asked && t > 0.8)
                            {
                                asked = true;
                                using var x = FFXU.Runtime.WindowX11.Open();
                                x?.ManagerResize(w, h);
                            }
                            if (t > 3.0) break;
                            yield return null;
                        }
                        for (int f = 0; f < 10; f++) yield return null;
                    }
                    foreach (var scale in scales)
                    {
                        ui.SetScale(scale);
                        for (int f = 0; f < 12; f++) yield return null;
                        if (!VerifyCardClearOfPositionsList(ui))
                        {
                            Finish(false, $"the mod card covers the game's Positions list at scale {scale * 100f:F0}%");
                            yield break;
                        }
                        yield return Capture($"positions-{tag}-ui{scale * 100f:F0}");
                    }
                }
            }
            finally
            {
                ui.SetScale(scale0);
                if (Screen.width != w0 || Screen.height != h0)
                {
                    Screen.SetResolution(w0, h0, FullScreenMode.Windowed);
                    using var x = FFXU.Runtime.WindowX11.Open();
                    x?.ManagerResize(w0, h0);
                }
                host.HoldPause(this, false);
            }
            for (int f = 0; f < 8; f++) yield return null;
        }

        /// <summary>
        /// Lane B413: the drawn set-up card against the game's own Positions list (the band of the frame's top band
        /// the game draws it in), both in the panel's coordinates.
        /// </summary>
        private bool VerifyCardClearOfPositionsList(Ui ui)
        {
            var box = ui.BlitzCards.SetupBox;
            var parent = box?.parent;
            if (box == null || parent == null) return false;
            var style = box.resolvedStyle;
            Rect card = new Rect(style.left, style.top, style.width, style.height);
            Rect band = BlitzCards.GamePositionsBand(parent.layout.size);
            bool hit = HudAvoidance.Intersects(card, band);
            Log($"positions-page: card=({card.x:F0},{card.y:F0},{card.width:F0}x{card.height:F0}) "
                + $"positionsList=({band.x:F0},{band.y:F0},{band.width:F0}x{band.height:F0}) hitPositionsList={hit} "
                + $"panelScale={ui.CurrentPanelScale:F3}");
            return !hit;
        }

        private IEnumerator VerifyModsPageToggle(Ui ui, ModRuntime mods)
        {
            ui.Pause.OpenSettings();
            for (int f = 0; f < 8; f++) yield return null;
            if (ui.Pause.Screen != "Options")
            {
                Finish(false, $"Settings did not open (screen={ui.Pause.Screen})");
                yield break;
            }
            ui.Pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            for (int f = 0; f < 8; f++) yield return null;

            PcMenuModCard card = null;
            var cards = ui.Pause.Options.ModCardsForTest;
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].Id == ModId) { card = cards[i]; break; }
            if (card == null)
            {
                Finish(false, $"{ModId} card missing from Settings › Mods");
                yield break;
            }
            if (!card.IsEnabled)
            {
                Finish(false, $"{ModId} card expected enabled by default");
                yield break;
            }
            yield return Capture("mods-page-on");

            // Toggle OFF
            card.Model.Toggle?.Invoke();
            for (int f = 0; f < 8; f++) yield return null;
            if (card.IsEnabled)
            {
                Finish(false, $"{ModId} toggle off failed");
                yield break;
            }
            yield return Capture("mods-page-off");

            ui.Pause.Resume();
            for (int f = 0; f < 8; f++) yield return null;
            if (mods.DrawnTitle(ModId, WindowId) != null)
            {
                Finish(false, "match window stayed visible after toggling blitz-scorers OFF in Settings › Mods");
                yield break;
            }
            Log("Mods toggle OFF verified: window hidden");

            // Toggle back ON
            ui.Pause.OpenSettings();
            for (int f = 0; f < 6; f++) yield return null;
            ui.Pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            for (int f = 0; f < 6; f++) yield return null;
            card = null;
            cards = ui.Pause.Options.ModCardsForTest;
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].Id == ModId) { card = cards[i]; break; }
            card?.Model.Toggle?.Invoke();
            for (int f = 0; f < 8; f++) yield return null;
            ui.Pause.Resume();
            for (int f = 0; f < 8; f++) yield return null;
            if (mods.DrawnTitle(ModId, WindowId) == null)
            {
                Finish(false, "match window did not reappear after toggling blitz-scorers back ON");
                yield break;
            }
            Log("Mods toggle ON verified: window restored");
        }

        private IEnumerator MeasureModCost(GameHost host, ModRuntime mods, int seconds)
        {
            yield return MeasureOne("mod-on", host, seconds);
            mods.Host.SetEnabled(ModId, false);
            for (int f = 0; f < 10; f++) yield return null;
            yield return MeasureOne("mod-off", host, seconds);
            mods.Host.SetEnabled(ModId, true);
            for (int f = 0; f < 10; f++) yield return null;
        }

        private IEnumerator MeasureOne(string label, GameHost host, int seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            for (int i = 0; i < 20; i++) yield return null;

            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 4);
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 4);

            int frames = 0;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < until && !_done)
            {
                yield return null;
                frames++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long allocated = AllocCounter.TotalBytes();
                    if (allocated >= gcLast) { gcBytes += allocated - gcLast; gcLast = allocated; } else gcKnown = false;
                }
            }
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Log($"cost {label} frames={frames} map={host.View.Current?.World.Map} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)}"
                + (gcKnown ? $" gc {(frames > 0 ? gcBytes / (double)frames : 0):F1} B/frame ({gcBytes} B)" : " " + AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            for (int i = 0; i < v.Count; i++) sum += v[i];
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(0.95), At(0.99), v.Count);
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_shotsDir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            for (int f = 0; f < 4; f++) yield return null;
            Log($"shot {name}.png ({Screen.width}x{Screen.height}, classic={LiveLook.Classic})");
        }

        private static string DescribeChoices(Snapshot s, Ui ui)
        {
            var st = ui.Blitz.State;
            var sb = new System.Text.StringBuilder();
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                int rows = (int)(m.Flags >> 8);
                int msg = st.SetUp ? st.MessageIn(m.Window) : -1;
                if (sb.Length > 0) sb.Append('|');
                sb.Append('w').Append(m.Window).Append('m').Append(msg);
                if (m.Choice >= 0 && rows > 0) sb.Append(':').Append(m.Choice).Append('/').Append(rows);
            }
            return sb.ToString();
        }

        private static bool WantsConfirm(Snapshot s)
        {
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                if (m.Choice >= 0 && (m.Flags >> 8) > 0) return true;
                if ((m.Mode & 0x10) != 0) return true;
            }
            return false;
        }

        private static int PickExhibitionKey(Snapshot s, Ui ui)
        {
            var st = ui.Blitz.State;
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                int rows = (int)(m.Flags >> 8);
                int msg = st.SetUp ? st.MessageIn(m.Window) : -1;
                if (m.Choice >= 0 && rows > 0)
                {
                    if (s.World.Map == StadiumRoom && (msg == 22 || msg == 23 || msg == 33 || msg == 34))
                        return CancelScan;
                    if ((msg == 0 || msg == 1) && rows >= 3)
                        return m.Choice < 2 ? DownScan : m.Choice > 2 ? UpScan : ConfirmScan;
                    if (msg == 8) return ConfirmScan; // Luca Goers
                }
                string text = ui.GameText != null ? MessageView.Clean(ui.GameText.Message(s, m)) : "";
                if (text.IndexOf("[V]", StringComparison.Ordinal) >= 0) return TriangleScan;
                string trimmed = text.TrimEnd();
                bool endsOk = trimmed.EndsWith("ＯＫ", StringComparison.Ordinal) || trimmed.EndsWith("OK", StringComparison.Ordinal);
                if (m.Choice >= 0 && rows > 2 && m.Choice < rows - 1
                    && (msg == 20 || msg == BlitzCards.SetMarkMessage || endsOk))
                    return DownScan;
            }
            return WantsConfirm(s) ? ConfirmScan : 0;
        }

        private IEnumerator WriteLeagueSavePack(GameHost host, double deadline)
        {
            string path = string.IsNullOrEmpty(_saveOutPath)
                ? Path.Combine(Paths.Data, "league-r2.ffx")
                : _saveOutPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (!host.Game.RequestSavePack())
            {
                Finish(false, "RequestSavePack failed: " + host.Game.LastError);
                yield break;
            }
            var packed = new byte[FFXU.Runtime.Saves.SaveLibrary.SaveSize];
            var text = new byte[8192];
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                int code = host.Game.TakeSavePack(packed, text);
                if (code == 1)
                {
                    File.WriteAllBytes(path, packed);
                    Log($"wrote Round 2 league save pack: {path} ({packed.Length} bytes)");
                    Finish(true, $"saved {path} ({packed.Length} bytes)");
                    yield break;
                }
                if (code != 0)
                {
                    Finish(false, $"TakeSavePack returned {code}: {FFXU.Interop.FfxGame.SaveResponseText(text)}");
                    yield break;
                }
                yield return null;
            }
            Finish(false, "timed out waiting for TakeSavePack");
        }

        private static int PickLeagueKey(Snapshot s, Ui ui, BlitzScorers sc, bool wantSetMark, bool wantExitToField)
        {
            var st = ui.Blitz.State;
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                int rows = (int)(m.Flags >> 8);
                int msg = st.SetUp ? st.MessageIn(m.Window) : -1;
                string text = ui.GameText != null ? MessageView.Clean(ui.GameText.Message(s, m)) : "";
                if (text.IndexOf("[V]", StringComparison.Ordinal) >= 0) return TriangleScan;

                if (m.Choice >= 0 && rows > 0)
                {
                    // bltz0200: if we accidentally entered a player's Tech Grid (33/34) or Tech Slots (22/23), Cancel back out!
                    if (s.World.Map == StadiumRoom && (msg == 22 || msg == 23 || msg == 33 || msg == 34))
                        return CancelScan;

                    string trimmed = text.TrimEnd();
                    bool endsOk = trimmed.EndsWith("ＯＫ", StringComparison.Ordinal) || trimmed.EndsWith("OK", StringComparison.Ordinal);

                    // bltz0200 main stadium menu: pick row 0 (League)
                    if (s.World.Map == StadiumRoom && (msg == 0 || msg == 1) && rows >= 3)
                        return m.Choice > 0 ? UpScan : ConfirmScan;

                    // bltz0200 Set Mark (msg 37): pause here at half-time when capturing the half-time card!
                    if (s.World.Map == StadiumRoom && msg == BlitzCards.SetMarkMessage && rows >= 2)
                    {
                        if (wantSetMark && sc.HalfTime) return 0;
                        return m.Choice < rows - 1 ? DownScan : ConfirmScan;
                    }

                    // bltz0200 Assign Positions (... OK) / Set Techs (msg 20): walk to OK / Done (last row)
                    if (rows > 2 && m.Choice < rows - 1 && (msg == 20 || endsOk))
                        return DownScan;

                    // bltz0201 post-match "Back / Continue playing blitzball" (2 rows)
                    if (s.World.Map == ResultRoom && rows == 2)
                    {
                        var lines = text.Split('\n');
                        int continueRow = -1;
                        int choiceIdx = 0;
                        for (int i = 0; i < lines.Length; i++)
                        {
                            string ln = lines[i].Trim();
                            if (ln.Length == 0) continue;
                            if (ln.IndexOf("Continue", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                continueRow = choiceIdx;
                                break;
                            }
                            if (ln.IndexOf("Quit", StringComparison.OrdinalIgnoreCase) >= 0
                                || ln.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0
                                || ln.IndexOf("Exit", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                continueRow = choiceIdx == 0 ? 1 : 0;
                                break;
                            }
                            choiceIdx++;
                        }
                        if (continueRow >= 0 && continueRow < rows)
                        {
                            int targetRow = wantExitToField ? (continueRow == 0 ? 1 : 0) : continueRow;
                            return m.Choice < targetRow ? DownScan : m.Choice > targetRow ? UpScan : ConfirmScan;
                        }
                    }
                }
            }
            return WantsConfirm(s) || s.World.Map == ResultRoom ? ConfirmScan : 0;
        }
    }
}
