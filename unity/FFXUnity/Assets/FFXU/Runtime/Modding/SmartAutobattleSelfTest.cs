// FFXU (lane B432, smart-autobattle): live player self-test for Smarter Autobattle (API 31).
// Modes: defaults | fallback-vanilla | fallback-mod | f4off | chest | modoff | loadmid | pausekey
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B432 live self-test:
    /// <c>--selftest-smart-autobattle=defaults|fallback-vanilla|fallback-mod|f4off|chest|modoff|loadmid</c>
    /// with <c>--devsave=N --battle=F,G,N [--party=HEX16] [--mods|--no-mods] [--smart-ab-shots=DIR] [--smart-ab-trace=FILE]</c>.
    /// Lane B569: <c>pausekey</c> checks the panel names the pause key the mod was given and that the real key pauses
    /// and resumes in battle (T and G are the Sphere Grid's, so the mod's pause key is a later choice).
    /// </summary>
    [DefaultExecutionOrder(1106)]
    internal sealed class SmartAutobattleSelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const int MemoCheckMap = 0x15c;
        private const int LoopDemoMap = 0x15d;

        private const int F4AutoBattle = 0x3e;
        private const int Confirm = 0x1c;
        private const int Defend = 0x2f;

        private string _mode = "defaults";
        private string _battleArg = "88,0,12";
        private string _partyArg = "";
        private string _shotDir = "smart-ab-shots";
        private string _traceFile = "";
        private int _maxTurns = 6;
        private double _deadline;
        private bool _done;
        private string _saveArg = "";

        // One watcher for a whole run (modoff, loadmid): the same action is never counted twice across phases.
        private readonly List<ObservedAction> _watched = new List<ObservedAction>();
        private int _wActor = -1, _wCmd = -1;
        private uint _wTgts;
        private bool _watch;
        private bool _manualMenu, _manualTarget, _manualActed;

        private struct ObservedAction
        {
            public int Actor;
            public int Command;
            public uint Targets;
            public string Name;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-smart-autobattle") == null) return;
            var go = new GameObject("Smarter Autobattle self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<SmartAutobattleSelfTest>();
            t._mode = (GameSettings.Arg("selftest-smart-autobattle") ?? "defaults").ToLowerInvariant();
            t._battleArg = GameSettings.Arg("battle") ?? "88,0,12";
            t._partyArg = GameSettings.Arg("party") ?? "";
            t._shotDir = GameSettings.Arg("smart-ab-shots") ?? "smart-ab-shots";
            t._traceFile = GameSettings.Arg("smart-ab-trace") ?? "";
            t._maxTurns = Math.Max(1, GameSettings.Int("smart-ab-turns", 6));
            t._saveArg = GameSettings.Arg("devsave") ?? "";
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            if (GameHost.Instance?.Game is { } g) g.SetSpeed(1.0);
        }

        private void Update()
        {
            var host = GameHost.Instance;
            var s = host?.View.Current;
            if (_watch && s != null && s.World.Battle)
                RecordPartyAction(BattleData.Shared, ref _wActor, ref _wCmd, ref _wTgts, _watched);
            // Lane B565: a game over ends this run at once through the one shared watch (SelfTestGameOverWatch),
            // which names the battle and the save; this test keeps no watch of its own (one FAIL line per loss).
        }

        // Once the run is decided no wait goes on (a game over decided it from Update)
        private bool Late() => _done || Time.realtimeSinceStartupAsDouble >= _deadline;

        private static void HideDebugOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private static string ResolvePath(string raw) =>
            Path.IsPathRooted(raw) ? raw : Path.GetFullPath(Path.Combine(Paths.Data, raw));

        private IEnumerator CapturePng(string name)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(ResolvePath(_shotDir), name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log($"ffx smart-ab: captured {name} (look={LiveLook.Label})");
        }

        private IEnumerator ToggleF4(GameHost host, bool wantOn)
        {
            uint lastTapUpdate = 0;
            while (!Late())
            {
                var s = host.View.Current;
                if (s != null && s.Boosters.AutoBattle == wantOn) yield break;
                if (s != null && unchecked(s.Update - lastTapUpdate) >= 10)
                {
                    if (SelfTestInput.TapIfIdle(host, F4AutoBattle, 2))
                        lastTapUpdate = s.Update;
                }
                yield return null;
            }
        }

        private static string CommandLabel(BattleData data, int cmdId)
        {
            if (cmdId == 0xffff) return "";
            string? k = data.Text?.Kernel(cmdId);
            return string.IsNullOrEmpty(k) ? $"0x{cmdId:x4}" : k!;
        }

        private static bool RecordPartyAction(BattleData data, ref int prevActor, ref int prevCmd, ref uint prevTargets, List<ObservedAction> into)
        {
            var v = data.View;
            int actor = v.ActingActor;
            int cmd = v.ActingCommand;
            uint tgts = v.ActingTargets;
            if (actor == BattleView.NoActor || actor >= 8 || cmd == 0xffff)
            {
                if (actor == BattleView.NoActor)
                {
                    prevActor = -1;
                    prevCmd = -1;
                    prevTargets = 0;
                }
                return false;
            }
            if (actor == prevActor && cmd == prevCmd && tgts == prevTargets) return false;
            prevActor = actor;
            prevCmd = cmd;
            prevTargets = tgts;
            string name = CommandLabel(data, cmd);
            into.Add(new ObservedAction { Actor = actor, Command = cmd, Targets = tgts, Name = name });
            Debug.Log($"ffx smart-ab: action #{into.Count} actor={actor} cmd=0x{cmd:x4} ({name}) targets=0x{tgts:x}");
            return true;
        }

        private void DumpEnemies(BattleData data)
        {
            var ab = data.AutoBattle;
            var sb = new StringBuilder();
            sb.Append($"ffx smart-ab: enemies={ab.EnemyCount} reserve={ab.ReserveCount} swap={ab.SwapAllowed}: ");
            for (int i = 0; i < ab.EnemyCount; i++)
            {
                var e = ab.Enemies[i];
                sb.Append($"[{e.Index}:mid=0x{e.MonsterId:x4},fly={e.Flying},arm={e.Armored},steal={e.Stealable},chest={e.Chest}] ");
            }
            for (int i = 0; i < ab.ReserveCount; i++)
            {
                var r = ab.Reserve[i];
                sb.Append($"(res={r.Index},act={r.CanAct},steal={r.CanSteal},mug={r.CanMug}) ");
            }
            Debug.Log(sb.ToString());
        }

        private IEnumerator EnterBattle(GameHost host, StateView3D world)
        {
            // 1. Wait for devsave field room to settle.
            double settleFrom = -1;
            while (!Late())
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                bool ready = s != null && !host.StartupPackPending
                    && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap
                    && MapPrefetch.IsMapLevel(s.World.Level)
                    && world.MapLevel == s.World.Level
                    && !s.World.MapChange && !s.World.SceneLoading && !world.LoadHolding
                    && world.ModelsPending == 0 && s.World.PlayerControl;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom >= 1.2) break;
                yield return null;
            }
            if (Late()) { Finish(false, "timed out waiting for field settle"); yield break; }

            // 2. Optional party override.
            if (_partyArg.Length == 16)
            {
                var bytes = new byte[8];
                for (int i = 0; i < 8; i++)
                    bytes[i] = Convert.ToByte(_partyArg.Substring(2 * i, 2), 16);
                bool okParty = host.Game!.SetBattleParty(bytes);
                Debug.Log($"ffx smart-ab: SetBattleParty({_partyArg}) -> {okParty}");
            }

            // 3. Request battle.
            var bp = _battleArg.Split(',');
            if (bp.Length != 3 || !int.TryParse(bp[0], out int f) || !int.TryParse(bp[1], out int g) || !int.TryParse(bp[2], out int n))
            {
                Finish(false, $"bad --battle={_battleArg}");
                yield break;
            }
            if (!host.Game!.RequestBattle(f, g, n))
            {
                Finish(false, $"RequestBattle({_battleArg}) failed: {host.Game.LastError}");
                yield break;
            }

            // 4. Wait for battle to settle and first party command window to appear. BTL_WINDOW_OPEN
            // (Menus.BattleWindow) read 0 through this wait in the test-box runs, with and without --mods
            // (lane B523 diagnosis, five runs; the battle view's BattleActive stayed false too), yet the
            // native turn_ready, which needs that same flag, reported a ready turn later in the run that
            // passed: the flag opens after the battle's opening, later than this wait can rely on. So
            // mirror BattleWinShortcut's fallback: accept a live battle once it has run 45 game updates,
            // whatever the window flags say.
            double bSettle = -1;
            uint battleUpdates = 0, lastUpdate = 0;
            bool battleSeen = false;
            string lastDiag = "";
            const string diagPrefix = "ffx smart-ab diag battle settle:";
            while (!Late())
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                if (s != null && s.World.Battle)
                {
                    if (!battleSeen) { battleSeen = true; lastUpdate = s.Update; }
                    else if (s.Update != lastUpdate) { lastUpdate = s.Update; battleUpdates++; }
                }
                bool curTurn = s != null && s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
                    && !world.LoadHolding && world.MapLevel == s.World.Level && world.ModelsPending == 0;
                var bd = BattleData.Shared;
                bool viewActive = bd.Available && bd.View.BattleActive;
                bool windowOpen = s != null && s.Menus.BattleWindow != 0;
                bool bReady = curTurn && (windowOpen || battleUpdates >= 45);
                if (!bReady && s != null)
                {
                    string diag = $"{diagPrefix} battle={s.World.Battle} mapChange={s.World.MapChange} sceneLoading={s.World.SceneLoading} loadHolding={world.LoadHolding} levelMatch={world.MapLevel == s.World.Level} modelsPending={world.ModelsPending} window={s.Menus.BattleWindow} battleActive={viewActive} battleUpdates={battleUpdates}";
                    if (diag != lastDiag)
                    {
                        Debug.Log(diag);
                        lastDiag = diag;
                    }
                }
                if (bReady && bSettle < 0) bSettle = Time.realtimeSinceStartupAsDouble;
                if (!bReady) bSettle = -1;
                if (bSettle >= 0 && Time.realtimeSinceStartupAsDouble - bSettle >= 1.0) break;
                yield return null;
            }
            if (Late())
            {
                Finish(false, $"timed out waiting for battle settle (battleUpdates={battleUpdates} seen={battleSeen}; last: {lastDiag.Substring(diagPrefix.Length).Trim()})");
                yield break;
            }
            Debug.Log($"ffx smart-ab: battle settled (battleUpdates={battleUpdates}, window={(host.View.Current?.Menus.BattleWindow ?? 0)})");

            DumpEnemies(BattleData.Shared);
        }

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null))
                yield return null;
            if (Late()) { Finish(false, "timed out waiting for boot"); yield break; }

            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            HideDebugOverlays();

            yield return EnterBattle(host, world);
            if (_done) yield break;

            switch (_mode)
            {
                case "defaults": yield return RunDefaults(host); break;
                case "editor": yield return RunEditor(host); break;
                case "fallback-vanilla": yield return RunFallback(host, withMod: false); break;
                case "fallback-mod": yield return RunFallback(host, withMod: true); break;
                case "f4off": yield return RunF4Off(host); break;
                case "chest": yield return RunChest(host); break;
                case "modoff": yield return RunModOff(host); break;
                case "loadmid": yield return RunLoadMid(host); break;
                case "pausekey": yield return RunPauseKey(host); break;
                default: Finish(false, "unknown mode: " + _mode); break;
            }
        }

        private IEnumerator RunDefaults(GameHost host)
        {
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null)
            {
                Finish(false, "ModRuntime not active (pass --mods)");
                yield break;
            }
            var mod = rt.Host.Find("smart-autobattle");
            if (mod == null || !mod.Running)
            {
                Finish(false, $"smart-autobattle not running: {mod?.Error ?? "missing"}");
                yield break;
            }
            if (!string.Equals(rt.Host.AutoBattleOwner, "smart-autobattle", StringComparison.Ordinal))
            {
                Finish(false, $"expected AutoBattleOwner=smart-autobattle, got {rt.Host.AutoBattleOwner ?? "null"}");
                yield break;
            }

            // Pause first so we can capture crisp Remastered + Dragged + Classic stills before the battle ends quickly.
            rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-run", "pause");
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }

            // Wait for the in-battle Smarter Autobattle window to draw.
            double wStart = Time.realtimeSinceStartupAsDouble;
            while (!Late() && rt.DrawnTitle("smart-autobattle", "panel") == null && Time.realtimeSinceStartupAsDouble - wStart < 10.0)
                yield return null;
            if (rt.DrawnTitle("smart-autobattle", "panel") == null)
            {
                Finish(false, "smart-autobattle panel window did not open when F4 turned on");
                yield break;
            }
            yield return WaitFrames(8);

            var boundBefore = rt.DrawnWorldBound("smart-autobattle", "panel");
            yield return CapturePng("defaults_rem.png");

            // Drag the window and verify bounds actually moved.
            bool dragged = rt.DragWindowForTest("smart-autobattle", "panel", -180f, 80f);
            yield return WaitFrames(8);
            var boundAfter = rt.DrawnWorldBound("smart-autobattle", "panel");
            if (!dragged || boundBefore == null || boundAfter == null
                || (Mathf.Abs(boundAfter.Value.x - boundBefore.Value.x) < 10f && Mathf.Abs(boundAfter.Value.y - boundBefore.Value.y) < 10f))
            {
                Finish(false, $"drag failed: dragged={dragged} before={boundBefore} after={boundAfter}");
                yield break;
            }
            yield return CapturePng("defaults_drag_rem.png");

            // Switch to Classic look (F7 equivalent) and capture dragged window in Classic look.
            LiveLook.Set(true, "smart-autobattle");
            yield return WaitFrames(8);
            yield return CapturePng("defaults_drag_cla.png");
            LiveLook.Set(false, "smart-autobattle");
            yield return WaitFrames(4);

            // Step 1 turn while paused, then Resume and let Smarter Autobattle fight!
            var actions = new List<ObservedAction>();
            int pa = -1, pc = -1;
            uint pt = 0;

            // Step only steps a turn the mod has already held, so wait for the host to report a ready
            // turn before pressing it (pressing early steps nothing and leaves the next turn preview-only).
            double readyDeadline = Time.realtimeSinceStartupAsDouble + 30.0;
            string lastAbDiag = "";
            const string abDiagPrefix = "ffx smart-ab diag turnready:";
            bool turnReady = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < readyDeadline && !turnReady)
            {
                var ab = BattleData.Shared.AutoBattle;
                turnReady = ab.Fetched && ab.InBattle && ab.TurnReady && ab.TurnSeq != 0;
                var sv = host.View.Current;
                string diag = $"{abDiagPrefix} fetched={ab.Fetched} inBattle={ab.InBattle} auto={ab.AutoBattle} override={ab.OverrideActive} ready={ab.TurnReady} seq={ab.TurnSeq} actor={ab.Actor} window={(sv?.Menus.BattleWindow ?? 0)}";
                if (diag != lastAbDiag)
                {
                    Debug.Log(diag);
                    lastAbDiag = diag;
                }
                yield return null;
            }
            if (!turnReady)
            {
                Finish(false, $"paused, but no ready turn seen in 30 s (last: {lastAbDiag.Substring(abDiagPrefix.Length).Trim()})");
                yield break;
            }

            rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-run", "step");
            double stepDeadline = Time.realtimeSinceStartupAsDouble + 12.0;
            double lastStepPress = Time.realtimeSinceStartupAsDouble;
            while (!Late() && Time.realtimeSinceStartupAsDouble < stepDeadline && actions.Count < 1)
            {
                if (RecordPartyAction(BattleData.Shared, ref pa, ref pc, ref pt, actions)) break;
                // Nothing recorded while a turn is ready: either the press above came before the mod held
                // this turn (it decides over a few frames, and Step only steps a held turn), or the turn
                // moved on and the next one is held. Press again, 2 s apart, same turn or not.
                var abNow = BattleData.Shared.AutoBattle;
                double now = Time.realtimeSinceStartupAsDouble;
                if (abNow.Fetched && abNow.TurnReady && abNow.TurnSeq != 0 && now - lastStepPress > 2.0)
                {
                    lastStepPress = now;
                    rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-run", "step");
                }
                yield return null;
            }
            if (actions.Count < 1)
            {
                Finish(false, $"Step 1 Turn did not produce a party action (last: {lastAbDiag.Substring(abDiagPrefix.Length).Trim()})");
                yield break;
            }

            // Resume and observe remaining turns (at 2x speed so battle completes swiftly).
            rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-run", "pause");
            host.Game!.SetSpeed(2.0);
            double fightEnd = Time.realtimeSinceStartupAsDouble + 45.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < fightEnd && actions.Count < _maxTurns)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) break;
                RecordPartyAction(BattleData.Shared, ref pa, ref pc, ref pt, actions);
                yield return null;
            }
            host.Game!.SetSpeed(1.0);

            // Verify JSONL log exists and has rows.
            string logDir = Path.Combine(rt.Host.DataFolder ?? Path.Combine(Paths.Data, "mod-data"), "smart-autobattle", "logs");
            string[] logs = Directory.Exists(logDir) ? Directory.GetFiles(logDir, "session-*.jsonl") : Array.Empty<string>();
            int logLines = 0;
            string latestLog = "";
            if (logs.Length > 0)
            {
                Array.Sort(logs, StringComparer.Ordinal);
                latestLog = logs[logs.Length - 1];
                logLines = File.ReadAllLines(latestLog).Length;
            }
            if (logLines == 0)
            {
                Finish(false, $"no JSONL log lines written in {logDir}");
                yield break;
            }

            WriteTrace(actions);
            Finish(true, $"actions={actions.Count} drag=({boundBefore.Value.x:F0},{boundBefore.Value.y:F0})->({boundAfter.Value.x:F0},{boundAfter.Value.y:F0}) logLines={logLines} file={Path.GetFileName(latestLog)}");
        }

        // Lane B569: the panel names the pause key the mod was given, and that key pauses and resumes in battle. The
        // owner's report of 2026-12-18: the mod's pause key had T (P is the free camera's, T was its next choice), so
        // "[T] key didn't work for grid stats". T and G are the Sphere Grid's now; the key is pressed for real.
        private IEnumerator RunPauseKey(GameHost host)
        {
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null) { Finish(false, "ModRuntime not active (pass --mods)"); yield break; }
            var mod = rt.Host.Find("smart-autobattle");
            if (mod == null || !mod.Running) { Finish(false, $"smart-autobattle not running: {mod?.Error ?? "missing"}"); yield break; }
            ModKeys.Entry? pause = null;
            foreach (var e in ModKeys.Entries) if (e.ModId == "smart-autobattle" && e.Name == "pause") pause = e;
            if (pause == null) { Finish(false, "the mod has no pause key: every choice of its own was refused"); yield break; }
            // The class, not three keys: the key the mod was given is one nobody keeps under the run's settings (P is an
            // FFXU action's as shipped; T and G are two of FfxuKeys.ScreenKeys), so any holder fails this, and is named.
            string? held = FfxuKeys.ModConflict(UserSettings.Effective(), pause.Key);
            if (held != null)
            {
                Finish(false, $"the pause key is {pause.Key}, which is not the mod's to take: {held}");
                yield break;
            }
            string pauseKey = FfxuKeys.KeyName(pause.Key);
            string want = "[" + pauseKey + "]";

            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }
            double wStart = Time.realtimeSinceStartupAsDouble;
            while (!Late() && rt.DrawnTitle("smart-autobattle", "panel") == null && Time.realtimeSinceStartupAsDouble - wStart < 10.0)
                yield return null;
            if (rt.DrawnTitle("smart-autobattle", "panel") == null) { Finish(false, "panel window did not open"); yield break; }
            yield return WaitFrames(8);
            ModWindow? panel = null;
            foreach (var w in mod.OpenWindows) if (w.Id == "panel") panel = w;
            if (panel == null) { Finish(false, "panel window object missing"); yield break; }
            int pauseBtn = -1;
            for (int i = 0; i < panel.Count; i++) if (panel.Items[i].Id == "pause") pauseBtn = i;
            if (pauseBtn < 0) { Finish(false, "panel has no pause button (id=pause)"); yield break; }
            string text = panel.Items[pauseBtn].Text;
            Debug.Log($"ffx smart-ab: pause key {pauseKey}, panel says '{text}'");
            if (!text.EndsWith(want, StringComparison.Ordinal))
            {
                Finish(false, $"the panel says '{text}' for the pause key {pauseKey}");
                yield break;
            }
            yield return CapturePng("pausekey_panel");

            var keyboard = InputSystem.AddDevice<Keyboard>("FFXU smart-autobattle pause key self-test");
            try
            {
                keyboard.MakeCurrent();
                yield return WaitFrames(2); // the new keyboard current with nothing pressed, before the first tap
                for (int tap = 1; tap <= 2; tap++)
                {
                    bool wasResume = text.StartsWith("Resume", StringComparison.Ordinal);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(pause.Key));
                    yield return WaitFrames(6);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return WaitFrames(10);
                    text = panel.Items[pauseBtn].Text;
                    if (text.StartsWith("Resume", StringComparison.Ordinal) == wasResume || !text.EndsWith(want, StringComparison.Ordinal))
                    {
                        Finish(false, $"tap {tap} of {pauseKey}: the panel still says '{text}'");
                        yield break;
                    }
                    yield return CapturePng(wasResume ? "pausekey_resumed" : "pausekey_paused");
                }
            }
            finally { InputSystem.RemoveDevice(keyboard); }
            Finish(true, $"pause key [{pauseKey}]: the panel names it, and it pauses and resumes (panel '{text}')");
        }

        // lane B464: the profile manager, the rule editor and the live rule-flow chart mid-battle —
        // open them from the paused panel, edit the first rule, step a turn, check the chart lit it.
        private IEnumerator RunEditor(GameHost host)
        {
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null) { Finish(false, "ModRuntime not active (pass --mods)"); yield break; }
            var mod = rt.Host.Find("smart-autobattle");
            if (mod == null || !mod.Running) { Finish(false, $"smart-autobattle not running: {mod?.Error ?? "missing"}"); yield break; }

            rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-run", "pause");
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }
            double wStart = Time.realtimeSinceStartupAsDouble;
            while (!Late() && rt.DrawnTitle("smart-autobattle", "panel") == null && Time.realtimeSinceStartupAsDouble - wStart < 10.0)
                yield return null;
            if (rt.DrawnTitle("smart-autobattle", "panel") == null) { Finish(false, "panel window did not open"); yield break; }
            yield return WaitFrames(8);

            ModWindow? panel = null, manager = null, editorWin = null, flow = null;
            foreach (var w in mod.OpenWindows)
            {
                if (w.Id == "panel") panel = w;
                if (w.Id == "manager") manager = w;
                if (w.Id == "editor") editorWin = w;
                if (w.Id == "flow") flow = w;
            }
            if (panel == null) { Finish(false, "panel window object missing"); yield break; }
            if (manager != null) { Finish(false, "the manager opened before its button was pressed"); yield break; }

            int editorBtn = -1;
            for (int i = 0; i < panel.Count; i++) if (panel.Items[i].Id == "editor") editorBtn = i;
            if (editorBtn < 0) { Finish(false, "panel has no [Editor] button (id=editor)"); yield break; }
            rt.Host.Click(panel, editorBtn);
            yield return WaitFrames(8);
            if (rt.DrawnTitle("smart-autobattle", "manager") == null) { Finish(false, "manager window did not open"); yield break; }
            yield return CapturePng("editor_manager_rem.png");

            manager = null; foreach (var w in mod.OpenWindows) if (w.Id == "manager") manager = w;
            int editBtn = -1;
            for (int i = 0; i < manager!.Count; i++) if (manager.Items[i].Id == "edit") editBtn = i;
            rt.Host.Click(manager, editBtn);
            yield return WaitFrames(8);
            if (rt.DrawnTitle("smart-autobattle", "editor") == null) { Finish(false, "editor window did not open"); yield break; }
            yield return CapturePng("editor_rules_rem.png");

            editorWin = null; foreach (var w in mod.OpenWindows) if (w.Id == "editor") editorWin = w;
            int charBtn = -1;
            for (int i = 0; i < editorWin!.Count; i++) if (editorWin.Items[i].Id == "f-character") charBtn = i;
            if (charBtn < 0) { Finish(false, "editor has no character cycle button"); yield break; }
            string profFile = Path.Combine(rt.Host.DataFolder ?? Path.Combine(Paths.Data, "mod-data"), "smart-autobattle", "profiles", "default.txt");
            string before = File.Exists(profFile) ? File.ReadAllText(profFile) : "";
            rt.Host.Click(editorWin, charBtn);
            yield return WaitFrames(4);
            string after = File.Exists(profFile) ? File.ReadAllText(profFile) : "";
            if (after == before || !after.Contains("tidus"))
            { Finish(false, "cycling the character did not reach the profile file"); yield break; }

            // the chart: open it, step one turn while paused, and the taken rule's route must be lit
            manager = null; foreach (var w in mod.OpenWindows) if (w.Id == "manager") manager = w;
            int flowBtn = -1;
            for (int i = 0; i < manager!.Count; i++) if (manager.Items[i].Id == "flow") flowBtn = i;
            rt.Host.Click(manager, flowBtn);
            yield return WaitFrames(8);
            if (rt.DrawnTitle("smart-autobattle", "flow") == null) { Finish(false, "flow window did not open"); yield break; }

            // Step only steps a turn the mod has already held, so press again (2 s apart) until the route is lit.
            string[] path = Array.Empty<string>();
            double flowDeadline = Time.realtimeSinceStartupAsDouble + 12.0, flowPress = -1.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < flowDeadline)
            {
                if (Time.realtimeSinceStartupAsDouble - flowPress > 2.0)
                {
                    flowPress = Time.realtimeSinceStartupAsDouble;
                    rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-run", "step");
                }
                yield return WaitFrames(12);
                flow = null; foreach (var w in mod.OpenWindows) if (w.Id == "flow") flow = w;
                if (flow == null) { Finish(false, "the flow window closed while stepping a turn"); yield break; }
                path = Array.Empty<string>();
                for (int i = 0; i < flow!.Count; i++)
                    if (flow.Items[i].Kind == ModItemKind.Flow) path = flow.Items[i].FlowPath;
                if (path.Length >= 2 && path[0] == "start") break;
            }
            if (path.Length < 2 || path[0] != "start")
            { Finish(false, "the chart did not light the stepped turn's route (path: " + string.Join(",", path) + ")"); yield break; }
            yield return CapturePng("editor_flow_rem.png");
            // all three are open here: the stack still, after the cascade has stepped them apart. The name
            // marks the screen size, so the 1920x1080 and 1280x720 runs keep both stills.
            yield return CapturePng(Screen.width > 1280 ? "editor_stack_rem.png" : "editor_stack_rem_720.png");

            // Close every editor window so the battle still shows the fight, then reopen the
            // manager and step manager, rules, then flow for the Classic stills.
            rt.Host.CloseByPlayer(flow);
            rt.Host.CloseByPlayer(editorWin);
            rt.Host.CloseByPlayer(manager!);
            yield return WaitFrames(6);
            if (rt.DrawnTitle("smart-autobattle", "flow") != null)
            { Finish(false, "flow window did not close before the Classic stills"); yield break; }
            if (rt.DrawnTitle("smart-autobattle", "editor") != null)
            { Finish(false, "editor window did not close before the Classic stills"); yield break; }
            if (rt.DrawnTitle("smart-autobattle", "manager") != null)
            { Finish(false, "manager window did not close before the battle still"); yield break; }

            // The battle, with the panel's Last line showing the rule that just fired. The three editor
            // windows are shut so they do not cover the fight.
            string last = "";
            foreach (var w in mod.OpenWindows)
                if (w.Id == "panel")
                    for (int i = 0; i < w.Count; i++)
                        if (w.Items[i].Id == "last") last = w.Items[i].Value ?? "";
            if (last.Length == 0 || last == "—" || last == "-")
            { Finish(false, "panel Last did not show the fired rule (" + last + ")"); yield break; }
            yield return CapturePng("battle_rule_rem.png");

            rt.Host.Click(panel, editorBtn);
            yield return WaitFrames(8);
            if (rt.DrawnTitle("smart-autobattle", "manager") == null)
            { Finish(false, "manager did not reopen after the battle still"); yield break; }

            LiveLook.Set(true, "smart-autobattle");
            yield return WaitFrames(8);
            yield return CapturePng("editor_manager_cla.png");

            manager = null; foreach (var w in mod.OpenWindows) if (w.Id == "manager") manager = w;
            if (manager == null) { Finish(false, "manager closed before the Classic stills"); yield break; }
            editBtn = -1;
            for (int i = 0; i < manager.Count; i++) if (manager.Items[i].Id == "edit") editBtn = i;
            rt.Host.Click(manager, editBtn);
            yield return WaitFrames(8);
            if (rt.DrawnTitle("smart-autobattle", "editor") == null)
            { Finish(false, "editor window did not reopen for the Classic still"); yield break; }
            yield return CapturePng("editor_rules_cla.png");

            flowBtn = -1;
            for (int i = 0; i < manager.Count; i++) if (manager.Items[i].Id == "flow") flowBtn = i;
            rt.Host.Click(manager, flowBtn);
            yield return WaitFrames(8);
            if (rt.DrawnTitle("smart-autobattle", "flow") == null)
            { Finish(false, "flow window did not reopen for the Classic still"); yield break; }
            yield return CapturePng("editor_flow_cla.png");
            LiveLook.Set(false, "smart-autobattle");

            Finish(true, $"manager+editor+flow ok; stepped route lit: {string.Join(">", path)}");
        }

        private IEnumerator RunFallback(GameHost host, bool withMod)
        {
            if (withMod)
            {
                var rt = ModRuntime.Instance;
                if (rt == null || !rt.On || rt.Host == null)
                {
                    Finish(false, "ModRuntime not active for fallback-mod");
                    yield break;
                }
                if (!string.Equals(rt.Host.AutoBattleOwner, "smart-autobattle", StringComparison.Ordinal))
                {
                    Finish(false, $"expected AutoBattleOwner=smart-autobattle, got {rt.Host.AutoBattleOwner ?? "null"}");
                    yield break;
                }
                // Turn every rule off -> mod submits mode="fallback" every turn.
                rt.Host.RunActionButton("smart-autobattle", "sab-ctrl-rules", "all-off");
                yield return WaitFrames(4);
            }

            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }

            var actions = new List<ObservedAction>();
            int pa = -1, pc = -1;
            uint pt = 0;
            host.Game!.SetSpeed(2.0);
            double fightEnd = Time.realtimeSinceStartupAsDouble + 45.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < fightEnd && actions.Count < _maxTurns)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) break;
                RecordPartyAction(BattleData.Shared, ref pa, ref pc, ref pt, actions);
                yield return null;
            }
            host.Game!.SetSpeed(1.0);

            WriteTrace(actions);
            bool ok = actions.Count >= 1;
            Finish(ok, $"withMod={withMod} actions={actions.Count}");
        }

        private IEnumerator RunF4Off(GameHost host)
        {
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null)
            {
                Finish(false, "ModRuntime not active for f4off");
                yield break;
            }
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }

            // Wait for 1 auto-battle action while window is open.
            var actions = new List<ObservedAction>();
            int pa = -1, pc = -1;
            uint pt = 0;
            double waitAction = Time.realtimeSinceStartupAsDouble + 15.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < waitAction && actions.Count < 1)
            {
                RecordPartyAction(BattleData.Shared, ref pa, ref pc, ref pt, actions);
                yield return null;
            }
            if (actions.Count < 1)
            {
                Finish(false, "no auto-battle action before F4 off");
                yield break;
            }

            // Turn F4 OFF mid-battle.
            yield return ToggleF4(host, false);
            if (Late()) { Finish(false, "timed out turning F4 off"); yield break; }
            yield return WaitFrames(10);

            // Assert Smarter Autobattle window closed promptly.
            if (rt.DrawnTitle("smart-autobattle", "panel") != null)
            {
                Finish(false, "smart-autobattle panel stayed open after F4 turned off");
                yield break;
            }

            // Wait for a manual party command window to appear and verify manual Defend (Triangle) works cleanly.
            double menuWait = Time.realtimeSinceStartupAsDouble + 25.0;
            bool manualMenuSeen = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < menuWait)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) break;
                if (s.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
                {
                    manualMenuSeen = true;
                    break;
                }
                yield return null;
            }
            if (!manualMenuSeen)
            {
                Finish(false, "manual battle command window did not return after F4 off");
                yield break;
            }

            // Wait briefly for the manual command menu slide-in to settle, then confirm Attack -> Target menu opens cleanly.
            yield return WaitFrames(20);
            bool targetOpened = false;
            uint lastTapU = 0;
            double manualWait = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < manualWait)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) break;
                if (s.Menus.BattleTarget.Open)
                {
                    targetOpened = true;
                    break;
                }
                if (unchecked(s.Update - lastTapU) >= 12 && SelfTestInput.TapIfIdle(host, Confirm, 2))
                    lastTapU = s.Update;
                yield return null;
            }
            if (!targetOpened)
            {
                Finish(false, $"autoActions={actions.Count} manualMenu={manualMenuSeen} targetOpened=False");
                yield break;
            }
            // Confirm the target so the manual turn executes cleanly with no stuck input.
            yield return WaitFrames(6);
            bool manualActed = false;
            lastTapU = 0;
            double execWait = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < execWait)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle || BattleData.Shared.View.ActingActor != BattleView.NoActor || !s.Menus.BattleTarget.Open)
                {
                    manualActed = true;
                    break;
                }
                if (unchecked(s.Update - lastTapU) >= 12 && SelfTestInput.TapIfIdle(host, Confirm, 2))
                    lastTapU = s.Update;
                yield return null;
            }
            Finish(manualActed, $"autoActions={actions.Count} manualMenu={manualMenuSeen} targetOpened={targetOpened} manualActed={manualActed}");
        }

        private IEnumerator RunChest(GameHost host)
        {
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null)
            {
                Finish(false, "ModRuntime not active for chest");
                yield break;
            }
            var ab0 = BattleData.Shared.AutoBattle;
            int chestIdx = -1;
            for (int i = 0; i < ab0.EnemyCount; i++)
            {
                if (ab0.Enemies[i].Chest)
                {
                    chestIdx = ab0.Enemies[i].Index;
                    break;
                }
            }
            if (chestIdx < 0)
            {
                Finish(false, "no Treasure Chest (m211) detected in battle formation");
                yield break;
            }

            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }

            var actions = new List<ObservedAction>();
            int pa = -1, pc = -1;
            uint pt = 0;
            bool sawRikkuAct = false;
            bool sawChestStolen = false;
            bool badHitOnChest = false;
            string badDetail = "";

            host.Game!.SetSpeed(1.5);
            double fightEnd = Time.realtimeSinceStartupAsDouble + 60.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < fightEnd)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) break;

                var ab = BattleData.Shared.AutoBattle;
                bool chestStillStealable = false;
                for (int i = 0; i < ab.EnemyCount; i++)
                {
                    if (ab.Enemies[i].Index == chestIdx && ab.Enemies[i].Chest && ab.Enemies[i].Stealable)
                    {
                        chestStillStealable = true;
                        break;
                    }
                }

                if (RecordPartyAction(BattleData.Shared, ref pa, ref pc, ref pt, actions))
                {
                    var last = actions[actions.Count - 1];
                    if (last.Actor == 6) sawRikkuAct = true;
                    bool targetedChest = (last.Targets & (1u << chestIdx)) != 0;
                    if (targetedChest)
                    {
                        bool isSteal = string.Equals(last.Name, "Steal", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(last.Name, "Mug", StringComparison.OrdinalIgnoreCase)
                            || last.Command == 0x3059 || last.Command == 0x305a;
                        if (isSteal)
                            sawChestStolen = true;
                        else if (chestStillStealable)
                        {
                            badHitOnChest = true;
                            badDetail = $"non-steal {last.Name} (0x{last.Command:x4}) targeted stealable chest {chestIdx}";
                        }
                    }
                }

                if (!chestStillStealable && (sawRikkuAct || sawChestStolen))
                {
                    sawChestStolen = true;
                    host.Game!.SetSpeed(1.0);
                    yield return WaitFrames(15);
                    yield return CapturePng("chest_rem.png");
                    break;
                }
                yield return null;
            }
            host.Game!.SetSpeed(1.0);
            WriteTrace(actions);

            bool ok = !badHitOnChest && sawChestStolen && sawRikkuAct;
            Finish(ok, badHitOnChest ? badDetail : $"chestIdx={chestIdx} rikkuActed={sawRikkuAct} chestStolen={sawChestStolen} actions={actions.Count}");
        }

        // Waits, with no input, until the watcher has seen `want` party actions. Returns early when the battle ends.
        private IEnumerator WaitWatched(int want, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!Late() && Time.realtimeSinceStartupAsDouble < until && _watched.Count < want)
            {
                var s = GameHost.Instance!.View.Current;
                if (s == null || !s.World.Battle) yield break;
                yield return null;
            }
        }

        // With F4 off the game's own command window comes back, Confirm opens the target list and Confirm acts.
        // The outcome is in _manualMenu, _manualTarget and _manualActed.
        private IEnumerator TryManualTurn(double menuSeconds)
        {
            _manualMenu = _manualTarget = _manualActed = false;
            var host = GameHost.Instance!;
            double menuWait = Time.realtimeSinceStartupAsDouble + menuSeconds;
            while (!Late() && Time.realtimeSinceStartupAsDouble < menuWait)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) yield break;
                if (s.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
                {
                    _manualMenu = true;
                    break;
                }
                yield return null;
            }
            if (!_manualMenu) yield break;
            yield return WaitFrames(20);
            uint lastTapU = 0;
            double manualWait = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < manualWait)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) yield break;
                if (s.Menus.BattleTarget.Open)
                {
                    _manualTarget = true;
                    break;
                }
                if (unchecked(s.Update - lastTapU) >= 12 && SelfTestInput.TapIfIdle(host, Confirm, 2)) lastTapU = s.Update;
                yield return null;
            }
            if (!_manualTarget) yield break;
            yield return WaitFrames(6);
            lastTapU = 0;
            double execWait = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < execWait)
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle || BattleData.Shared.View.ActingActor != BattleView.NoActor || !s.Menus.BattleTarget.Open)
                {
                    _manualActed = true;
                    yield break;
                }
                if (unchecked(s.Update - lastTapU) >= 12 && SelfTestInput.TapIfIdle(host, Confirm, 2)) lastTapU = s.Update;
                yield return null;
            }
        }

        // The mod is switched off while it drives an auto-battle: its window goes and the takeover is released at
        // once, the game's own auto-battle carries the battle on (F4 is still on), and manual control is back with F4.
        private IEnumerator RunModOff(GameHost host)
        {
            const string id = "smart-autobattle";
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null)
            {
                Finish(false, "ModRuntime not active for modoff");
                yield break;
            }
            if (!string.Equals(rt.Host.AutoBattleOwner, id, StringComparison.Ordinal))
            {
                Finish(false, $"expected AutoBattleOwner={id}, got {rt.Host.AutoBattleOwner ?? "null"}");
                yield break;
            }
            _watch = true;
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }
            yield return WaitWatched(1, 20.0);
            int modActions = _watched.Count;
            if (modActions < 1)
            {
                Finish(false, "no auto-battle action before the mod was switched off");
                yield break;
            }

            rt.Host.SetEnabled(id, false);
            Debug.Log($"ffx smart-ab: mod switched off mid-battle after {modActions} action(s)");
            yield return WaitFrames(10);
            bool windowClosed = rt.DrawnTitle(id, "panel") == null;
            string owner = rt.Host.AutoBattleOwner ?? "null";
            bool f4On = host.View.Current?.Boosters.AutoBattle == true;

            int before = _watched.Count;
            yield return WaitWatched(before + 1, 25.0);
            int vanillaActions = _watched.Count - before;

            yield return ToggleF4(host, false);
            if (Late()) { Finish(false, "timed out turning F4 off"); yield break; }
            yield return TryManualTurn(25.0);
            rt.Host.SetEnabled(id, true);
            bool ok = windowClosed && owner == "null" && f4On && vanillaActions >= 1 && _manualMenu && _manualTarget && _manualActed;
            Finish(ok, $"modActions={modActions} windowClosed={windowClosed} ownerAfter={owner} f4StillOn={f4On} "
                + $"vanillaActions={vanillaActions} manualMenu={_manualMenu} targetOpened={_manualTarget} manualActed={_manualActed}");
        }

        // A save is Loaded while the mod drives an auto-battle: the battle is left, the field comes back, and a
        // second battle under the same mod is driven again and handed back to manual control.
        private IEnumerator RunLoadMid(GameHost host)
        {
            const string id = "smart-autobattle";
            int save = GameSettings.Int("devsave", 0);
            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null)
            {
                Finish(false, "ModRuntime not active for loadmid");
                yield break;
            }
            if (save <= 0)
            {
                Finish(false, "loadmid needs --devsave=N (a developer save)");
                yield break;
            }
            if (!string.Equals(rt.Host.AutoBattleOwner, id, StringComparison.Ordinal))
            {
                Finish(false, $"expected AutoBattleOwner={id}, got {rt.Host.AutoBattleOwner ?? "null"}");
                yield break;
            }
            _watch = true;
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }
            yield return WaitWatched(1, 20.0);
            int modActions = _watched.Count;
            if (modActions < 1)
            {
                Finish(false, "no auto-battle action before the load");
                yield break;
            }

            var ui = FFXU.Runtime.UI.Ui.Instance;
            if (ui == null || !ui.LoadDevSave(host.Game!, save))
            {
                Finish(false, $"LoadDevSave({save}) was refused during the auto-battle");
                yield break;
            }
            Debug.Log($"ffx smart-ab: loading devsave {save} mid-battle after {modActions} action(s)");

            // The field of the loaded save: control back, the room shown, nothing loading.
            var world = StateView3D.Instance!;
            double until = Time.realtimeSinceStartupAsDouble + 90.0;
            double settled = -1;
            bool leftBattle = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < until)
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                if (s != null && !s.World.Battle) leftBattle = true;
                bool ready = s != null && leftBattle && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange
                    && !s.World.SceneLoading && !world.LoadHolding && world.MapLevel == s.World.Level && world.ModelsPending == 0;
                if (ready && settled < 0) settled = Time.realtimeSinceStartupAsDouble;
                if (!ready) settled = -1;
                if (settled >= 0 && Time.realtimeSinceStartupAsDouble - settled >= 1.2) break;
                yield return null;
            }
            var now = host.View.Current;
            bool loaded = settled >= 0 && now != null && now.World.PlayerControl && !now.World.Battle;
            string map = now == null ? "?" : now.World.Map.ToString(CultureInfo.InvariantCulture);
            string ownerAfter = rt.Host.AutoBattleOwner ?? "null";
            bool modRunning = rt.Host.Find(id)?.Running == true;

            // Second battle, driven by the same mod again, then handed back to manual control.
            yield return ToggleF4(host, false);
            if (Late()) { Finish(false, "timed out turning F4 off after the load"); yield break; }
            yield return EnterBattle(host, world);
            if (_done) yield break;
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on for the second battle"); yield break; }
            int second = _watched.Count;
            yield return WaitWatched(second + 1, 25.0);
            int secondActions = _watched.Count - second;
            string ownerSecond = rt.Host.AutoBattleOwner ?? "null";
            yield return ToggleF4(host, false);
            if (Late()) { Finish(false, "timed out turning F4 off in the second battle"); yield break; }
            yield return TryManualTurn(25.0);
            bool ok = loaded && modRunning && secondActions >= 1 && _manualMenu && _manualTarget && _manualActed;
            Finish(ok, $"modActions={modActions} loaded={loaded} map={map} ownerAfterLoad={ownerAfter} modRunning={modRunning} "
                + $"secondActions={secondActions} ownerSecond={ownerSecond} manualMenu={_manualMenu} targetOpened={_manualTarget} manualActed={_manualActed}");
        }

            private void WriteTrace(List<ObservedAction> actions)
        {
            if (_traceFile.Length == 0) return;
            string path = ResolvePath(_traceFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var sb = new StringBuilder();
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                sb.AppendLine(FormattableString.Invariant($"{i + 1}\t{a.Actor}\t0x{a.Command:x4}\t0x{a.Targets:x}\t{a.Name}"));
            }
            File.WriteAllText(path, sb.ToString());
            Debug.Log($"ffx smart-ab: wrote trace ({actions.Count} actions) to {path}");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest smart-autobattle [{_mode}]: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
