// FFXU (lane B270, ronso-hint): live self-check for API 10 and the bundled ronso-hint Lua mod.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-ronso-hint=teach|no-teach|unjoined|cost|shot --devsave=N --battle=F,G,N [--party=HEX] --mods
    /// --assume-focus [--ronso-shots=DIR] [--ronso-cost=S] [--ronso-ui-scale=F] [--ronso-shot-tag=NAME]</c>:
    /// isolates the bundled <c>ronso-hint</c> mod and verifies:
    /// <list type="bullet">
    /// <item><c>teach</c>: a teaching enemy gets an icon (picture <c>before-lancet.png</c>), Kimahri uses Lancet on it,
    /// <c>rage_learnt</c> fires and the icon disappears (picture <c>after-lancet.png</c>);</item>
    /// <item><c>no-teach</c>: Kimahri joined, enemies teach no Ronso Rage, 0 icons (<c>no-teach.png</c>);</item>
    /// <item><c>unjoined</c>: before Kimahri joins, teaching enemy present, 0 icons (<c>unjoined.png</c>);</item>
    /// <item><c>shot</c>: captures a still of the icon on screen (for 4:3 and UI scale 1.5 visual checks);</item>
    /// <item><c>cost</c>: A/B/A/B main-thread work minus waits, render thread, GPU and GC alloc per frame in battle
    /// with <c>ronso-hint</c> off vs on while an icon is shown.</item>
    /// </list>
    /// </summary>
    internal sealed class RonsoHintSelfTest : MonoBehaviour
    {
        private const string ModId = "ronso-hint";
        private const int KimahriIndex = 3;
        private const int Confirm = 0x1c, Cancel = 0x2d, Triangle = 0x2f;
        private const int Up = 0xc8, Down = 0xd0;

        private string _mode = "";
        private string _folder = "", _bundled = "", _shots = "", _shotTag = "";
        private int _costSeconds = 5;
        private float _uiScale;
        private bool _started, _finish;
        private double _lastProgress;
        private long _lastUpdate = -1;
        private string _step = "";

        private double _nextTap;
        private uint _tapAt;
        private string _menuSeen = "";
        private int _openedDepth0Row = -1;
        private readonly HashSet<int> _triedDepth0Rows = new HashSet<int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-ronso-hint") is not { Length: > 0 } mode) return;
            var test = new GameObject("Ronso hint check").AddComponent<RonsoHintSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._mode = mode.Trim().ToLowerInvariant();
            test._folder = Path.Combine(Paths.Data, "selftest-ronso-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-ronso-bundled");
            string shotsArg = GameSettings.Arg("ronso-shots");
            test._shots = string.IsNullOrEmpty(shotsArg)
                ? Path.Combine(Paths.Data, "ronso-shots")
                : Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            test._costSeconds = Math.Max(2, GameSettings.Int("ronso-cost", 5));
            test._shotTag = GameSettings.Arg("ronso-shot-tag") ?? "";
            if (GameSettings.Arg("ronso-ui-scale") is { Length: > 0 } scaleArg
                && float.TryParse(scaleArg, NumberStyles.Float, CultureInfo.InvariantCulture, out float sc)
                && sc >= 0.5f && sc <= 2.5f)
                test._uiScale = sc;
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing ronso-hint mod folder: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-ronso-stores");
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _shots, Path.Combine(Paths.Data, "selftest-ronso-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException($"missing bundled mod folder {src}");
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private bool Stalled(GameHost host, string step, double maxStallSec = 5.0)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            long update = host.View.Current is { } cur ? (long)cur.Update : -1;
            if (step != _step || update != _lastUpdate)
            {
                _step = step;
                _lastUpdate = update;
                _lastProgress = now;
                return false;
            }
            if (now - _lastProgress <= maxStallSec) return false;
            Finish(false, $"{step}: no progress for {maxStallSec:0.#} s (update {update})");
            return true;
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 6; i++) yield return null;
            Debug.Log($"ffx selftest ronso-hint: picture {name}: {file}");
        }

        private static string DescribeState(ModRuntime mods)
        {
            var s = mods.State;
            var enemies = new List<string>();
            foreach (var b in s.Battlers)
            {
                if (!b.Enemy) continue;
                enemies.Add($"#{b.Index}({b.Name},dead={b.Dead},rage=0x{b.RonsoRage:x4},xy={b.X:F2},{b.Y:F2})");
            }
            var rages = new List<string>();
            foreach (var r in s.KimahriRages) rages.Add($"0x{r:x4}");
            var mod = mods.Host.Find(ModId);
            int wins = mod != null ? mod.OpenWindows.Count : -1;
            return $"battle={s.Battle} joined={s.KimahriJoined} in_battle={s.KimahriInBattle} rages=[{string.Join(",", rages)}] enemies=[{string.Join(", ", enemies)}] openWindows={wins} drawnWindows={mods.WindowsShown}";
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);

            // 1. Wait for ModRuntime to load ronso-hint cleanly.
            ModRuntime mods = null;
            double modWait = Time.realtimeSinceStartupAsDouble;
            while (mods == null || !mods.On || mods.Host.Find(ModId) == null)
            {
                if (Time.realtimeSinceStartupAsDouble - modWait > 15 || Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, $"ronso-hint never loaded (loader on: {mods?.On})"); yield break; }
                yield return null;
                mods = ModRuntime.Instance;
            }
            var mod = mods.Host.Find(ModId);
            if (!mod.Running) { Finish(false, $"ronso-hint failed: {mod.Error}"); yield break; }
            Debug.Log("ffx selftest ronso-hint: mod loaded and running");

            // 1b. If --battle=F,G,N was requested, wait for field control, apply optional --party=HEX, and request it.
            if (GameSettings.Arg("battle") is { Length: > 0 } battleArg)
            {
                string[] parts = battleArg.Split(',');
                if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
                { Finish(false, $"bad --battle={battleArg}"); yield break; }
                double readySince = -1;
                double fieldWait = Time.realtimeSinceStartupAsDouble;
                bool alreadyInBattle = false;
                while (true)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now > deadline || now - fieldWait > 45)
                    { Finish(false, "timed out waiting for field ready before RequestBattle: " + DescribeState(mods)); yield break; }
                    if (host.View.Current is { } fs)
                    {
                        if (fs.World.Battle) { alreadyInBattle = true; break; }
                        if (fs.World.Map != 0 && !fs.World.MapChange && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0)
                        {
                            if (readySince < 0) readySince = now;
                            if (now - readySince > 1.2) break;
                        }
                        else
                        {
                            readySince = -1;
                        }
                    }
                    yield return null;
                }
                if (!alreadyInBattle)
                {
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        Debug.Log(host.Game.SetBattleParty(bytes) ? $"ffx selftest ronso-hint: set party {party}" : "ffx selftest ronso-hint: set party failed");
                    }
                    if (!host.Game.RequestBattle(f, g, n))
                    { Finish(false, $"RequestBattle({f},{g},{n}) refused: {host.Game.LastError}"); yield break; }
                    Debug.Log($"ffx selftest ronso-hint: requested battle {f},{g},{n}");
                }
            }

            // 2. Wait for battle to enter active combat and open its command window.
            double battleStart = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "timed out waiting for battle command window: " + DescribeState(mods)); yield break; }
                if (host.View.Current is { } s && s.World.Battle && BattleData.Shared.View.InBattle && s.Menus.BattleWindow != 0)
                    break;
                if (Time.realtimeSinceStartupAsDouble - battleStart > 60)
                { Finish(false, "battle never reached command window within 60 s: " + DescribeState(mods)); yield break; }
                yield return null;
            }
            // Let follow windows settle on screen for 20 frames.
            if (_uiScale > 0f && Ui.Instance is { } ui)
            {
                UserSettings.Current.UiScale = _uiScale;
                ui.SetScale(_uiScale);
            }
            for (int i = 0; i < 20; i++) yield return null;
            Debug.Log("ffx selftest ronso-hint: battle ready: " + DescribeState(mods));

            // Confirm the mod has no persistent update or frame handler.
            if (mods.Host.Handles(ModEvent.Update) || mods.Host.Handles(ModEvent.Frame))
            { Finish(false, "ronso-hint still holds an update or frame handler"); yield break; }

            if (_mode == "no-teach")
            {
                if (!mods.State.KimahriJoined) { Finish(false, "expected Kimahri joined: " + DescribeState(mods)); yield break; }
                int enemyCount = 0;
                foreach (var b in mods.State.Battlers)
                {
                    if (!b.Enemy) continue;
                    enemyCount++;
                    if (b.RonsoRage != 0) { Finish(false, $"unexpected teaching enemy in no-teach mode: {DescribeState(mods)}"); yield break; }
                }
                if (enemyCount == 0) { Finish(false, "no enemies in battle"); yield break; }
                if (mod.OpenWindows.Count != 0 || mods.WindowsShown != 0)
                { Finish(false, $"expected 0 icons on non-teaching battle: {DescribeState(mods)}"); yield break; }
                yield return Shot("no-teach");
                Finish(true, $"no-teach ok ({enemyCount} enemies, 0 icons): {DescribeState(mods)}");
                yield break;
            }

            if (_mode == "unjoined")
            {
                if (mods.State.KimahriJoined) { Finish(false, "expected Kimahri NOT joined: " + DescribeState(mods)); yield break; }
                bool anyTeaching = false;
                foreach (var b in mods.State.Battlers)
                    if (b.Enemy && b.RonsoRage != 0) { anyTeaching = true; break; }
                if (!anyTeaching) { Finish(false, "expected at least one teaching enemy in unjoined check: " + DescribeState(mods)); yield break; }
                if (mod.OpenWindows.Count != 0 || mods.WindowsShown != 0)
                { Finish(false, $"expected 0 icons before Kimahri joins: {DescribeState(mods)}"); yield break; }
                yield return Shot("unjoined");
                Finish(true, $"unjoined ok (teaching enemy present, kimahri.joined=false, 0 icons): {DescribeState(mods)}");
                yield break;
            }

            // Both `teach` and `cost` expect at least one teaching enemy with an unlearnt Rage and an icon drawn.
            if (!mods.State.KimahriJoined) { Finish(false, "expected Kimahri joined: " + DescribeState(mods)); yield break; }
            int targetIdx = -1, targetRage = 0;
            foreach (var b in mods.State.Battlers)
            {
                if (!b.Enemy || b.Dead || b.RonsoRage == 0) continue;
                if (mods.State.KimahriRages.Contains(b.RonsoRage)) continue;
                targetIdx = b.Index;
                targetRage = b.RonsoRage;
                break;
            }
            if (targetIdx < 0)
            { Finish(false, "no enemy with an unlearnt Ronso Rage found: " + DescribeState(mods)); yield break; }
            if (mod.OpenWindows.Count == 0 || mods.WindowsShown == 0)
            { Finish(false, $"expected icon window drawn for enemy #{targetIdx} (0x{targetRage:x4}): {DescribeState(mods)}"); yield break; }
            var iconWin = mods.Window(ModId, "ronso" + targetIdx);
            if (iconWin == null)
            { Finish(false, $"missing window ronso{targetIdx}: {DescribeState(mods)}"); yield break; }
            if (mods.ScreenPoint(iconWin, 0, 0, out var iconPt))
                Debug.Log($"ffx selftest ronso-hint: icon ronso{targetIdx} drawn at screen ({iconPt.x:F1}, {iconPt.y:F1}) on {Screen.width}x{Screen.height}");

            if (_mode == "shot")
            {
                string tag = string.IsNullOrEmpty(_shotTag) ? $"shot-{Screen.width}x{Screen.height}" : _shotTag;
                yield return Shot(tag);
                Finish(true, $"shot ok ({tag}, {Screen.width}x{Screen.height}, uiScale={(_uiScale > 0f ? _uiScale : UserSettings.Current.UiScale):0.##}): {DescribeState(mods)}");
                yield break;
            }

            if (_mode == "cost")
            {
                yield return Shot("cost-icon");
                var lines = new List<string>();
                yield return MeasureCost(mods, _costSeconds, lines);
                if (_finish) yield break;
                Finish(true, "cost ok: " + string.Join(" | ", lines));
                yield break;
            }

            if (_mode != "teach")
            { Finish(false, $"unknown mode '{_mode}' (use teach, no-teach, unjoined, shot, cost)"); yield break; }

            if (!mods.State.KimahriInBattle)
            { Finish(false, "teach mode requires Kimahri active in battle (--party=03...): " + DescribeState(mods)); yield break; }

            // `teach` mode: capture before-lancet, then drive Kimahri to use Lancet on targetIdx.
            int iconsBefore = mod.OpenWindows.Count;
            yield return Shot("before-lancet");
            Debug.Log($"ffx selftest ronso-hint: driving Kimahri to Lancet enemy #{targetIdx} for rage 0x{targetRage:x4} (iconsBefore={iconsBefore})");

            double driveStart = Time.realtimeSinceStartupAsDouble;
            while (!mods.State.KimahriRages.Contains(targetRage))
            {
                if (_finish) yield break;
                if (Time.realtimeSinceStartupAsDouble > deadline || Time.realtimeSinceStartupAsDouble - driveStart > 60)
                { Finish(false, $"timed out waiting for Lancet to teach 0x{targetRage:x4}: {DescribeState(mods)}"); yield break; }
                if (Stalled(host, "lancet")) yield break;
                if (host.View.Current is { } s)
                {
                    if (!s.World.Battle) { Finish(false, "battle ended before Lancet taught rage: " + DescribeState(mods)); yield break; }
                    DriveLancet(host, s, targetIdx, Time.realtimeSinceStartupAsDouble);
                }
                yield return null;
            }

            // Wait a few frames for the rage_learnt event & window close to render cleanly.
            for (int i = 0; i < 20; i++) yield return null;
            if (!mods.State.Battle)
            { Finish(false, $"battle ended immediately after Lancet before verifying in-battle icon removal: {DescribeState(mods)}"); yield break; }
            int iconsAfter = mod.OpenWindows.Count;
            if (mods.Window(ModId, "ronso" + targetIdx) != null)
            { Finish(false, $"icon ronso{targetIdx} still open after learning 0x{targetRage:x4}: {DescribeState(mods)}"); yield break; }
            // Also verify no enemy teaching targetRage still has an icon.
            foreach (var b in mods.State.Battlers)
            {
                if (b.Enemy && b.RonsoRage == targetRage && mods.Window(ModId, "ronso" + b.Index) != null)
                { Finish(false, $"icon ronso{b.Index} still open for same rage 0x{targetRage:x4}: {DescribeState(mods)}"); yield break; }
            }
            yield return Shot("after-lancet");
            Debug.Log($"ffx selftest ronso-hint: rage 0x{targetRage:x4} learnt; icons before={iconsBefore} after={iconsAfter}; {DescribeState(mods)}");
            Finish(true, $"teach ok (rage 0x{targetRage:x4} learnt, icons {iconsBefore}->{iconsAfter})");
        }

        private void DriveLancet(GameHost host, Snapshot s, int targetIdx, double now)
        {
            var m = s.Menus;
            var view = BattleData.Shared.View;
            var text = BattleData.Shared.Text;
            if (s.Messages.Count > 0)
            {
                if (now >= _nextTap && unchecked(s.Update - _tapAt) >= 5)
                {
                    host.TapUpdates(Confirm, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.35;
                }
                return;
            }
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor || text == null) return;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;

            if (m.BattleTarget.Open)
            {
                if (m.BattleTarget.Character == targetIdx)
                    host.TapUpdates(Confirm, 1);
                else
                    BattleData.Shared.PickTarget?.Invoke(targetIdx, true);
                _tapAt = s.Update;
                _nextTap = now + 0.45;
                return;
            }

            // Pass non-Kimahri turns quickly with Triangle (Defend).
            if (m.BattleCharacter != KimahriIndex)
            {
                host.TapUpdates(Triangle, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.35;
                return;
            }

            if (m.BattleDepth > 0)
            {
                int idx = FindCell(view.List, text, "Lancet");
                if (idx >= 0)
                {
                    int key = CommandList.Step(view.List.Cursor, idx, view.List.Columns, view.List.Count);
                    if (key == 0)
                        Debug.Log($"ffx selftest ronso-hint: confirming Lancet at idx={idx}");
                    host.TapUpdates(key == 0 ? Confirm : key, 1);
                    _tapAt = s.Update;
                    _nextTap = now + (key == 0 ? 0.35 : 0.12);
                    return;
                }
                if (_openedDepth0Row >= 0) _triedDepth0Rows.Add(_openedDepth0Row);
                host.TapUpdates(Cancel, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.35;
                return;
            }

            // Depth 0 on Kimahri's turn: Lancet lives under Special (or Skill).
            int specialRow = FindRow(m, text, "Special");
            int skillRow = FindRow(m, text, "Skill");
            int row = specialRow >= 0 && !_triedDepth0Rows.Contains(specialRow) ? specialRow
                : skillRow >= 0 && !_triedDepth0Rows.Contains(skillRow) ? skillRow
                : -1;
            if (row < 0)
            {
                Finish(false, $"Kimahri's command menu has no usable Lancet under Special ({specialRow}) or Skill ({skillRow})");
                return;
            }
            _openedDepth0Row = row;
            DriveRow(host, s, m, row, now);
        }

        private void DriveRow(GameHost host, Snapshot s, Menus m, int wanted, double now)
        {
            int press = m.BattleCursor == wanted ? Confirm : m.BattleCursor < wanted ? Down : Up;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.35;
            if (press == Confirm && !settled) return;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
        }

        private static int FindRow(Menus m, UiText text, string name)
        {
            int count = m.BattleIds.Length / 2;
            for (int i = 0; i < count; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == 0xffff) continue;
                if (string.Equals(text.Kernel(id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static int FindCell(CommandList list, UiText text, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var c = list.Cells[i];
                if (c.Id == ListCell.Empty || c.Usable < 0) continue;
                if (string.Equals(text.Kernel(c.Id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator MeasureCost(ModRuntime mods, int seconds, List<string> lines)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            // Review B270: the UI Toolkit panel phase is timed too. The mod's own Lua and window updates are `mods`
            // (ModRuntime.LateUpdate), but a follow window moves every frame and its layout runs in that phase.
            var phases = PcMenuMeasurements.Current;
            bool ownPhases = false;
            if (phases == null) { phases = new PcMenuMeasurements(); ownPhases = true; }
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            try
            {
                // Review B270: A/B turns only this mod off and on (the other mods and the loader keep running), so the
                // difference is the mod's own; the lane's first measure turned the whole loader off (ModRuntime.ForceOff).
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    mods.Host.SetEnabled(ModId, on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    if (on && (!mods.On || mods.Host.Find(ModId) is not { Running: true } || mods.WindowsShown == 0))
                    { Finish(false, $"cost {name}: ronso-hint not showing icon ({DescribeState(mods)})"); yield break; }
                    if (!on && mods.Host.Find(ModId) is { Running: true })
                    { Finish(false, $"cost {name}: ronso-hint still running ({DescribeState(mods)})"); yield break; }
                    var panelMs = new List<double>(8192);
                    var gap = new List<double>(8192);
                    var work = new List<double>(8192);
                    var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192);
                    var modMs = new List<double>(8192);
                    var modBytes = new List<double>(8192);
                    var gcBytes = new List<double>(8192);
                    // Review B270: with --pc-menu-alloc-trace every player-loop system is timed; their per-window means
                    // name the system an on/off difference lives in (the mod's own time and the panel phase did not show it).
                    int systems = phases.Installed ? phases.TraceCount : 0;
                    var systemTicks = new double[systems + 1];
                    long firstUpdate = GameHost.Instance.View.Current is { } c0 ? (long)c0.Update : 0;
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render);
                        if (r > 0) renderMs.Add(r);
                        double g = Ms(gpu);
                        if (g > 0) gpuMs.Add(g);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency);
                        if (phases.Installed) panelMs.Add(phases.LastPanelMs);
                        for (int i = 0; i < systems; i++) systemTicks[i] += phases.TraceLastFrameTicks(i);
                        if (systems > 0) systemTicks[systems] += phases.RenderLastFrameTicks;
                        if (mods.LastFrameBytes >= 0) modBytes.Add(mods.LastFrameBytes);
                        if (gcKnown)
                        {
                            long gcNow = AllocCounter.TotalBytes();
                            if (gcNow >= gcLast) { gcBytes.Add(gcNow - gcLast); gcLast = gcNow; }
                            else gcKnown = false;
                        }
                    }
                    long gameUpdates = (GameHost.Instance.View.Current is { } c1 ? (long)c1.Update : 0) - firstUpdate;
                    string line = $"{name} (frames {gap.Count}, game updates {gameUpdates}, icons {mods.WindowsShown}): "
                        + $"mods {Stat(modMs, "ms")}, ui panels {Stat(panelMs, "ms")}, mods alloc {Stat(modBytes, "B")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; "
                        + $"gap {Stat(gap, "ms")} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    lines.Add(line);
                    Debug.Log("ffx selftest ronso-hint: cost " + line);
                    if (systems > 0 && gap.Count > 0)
                    {
                        var parts = new List<string>();
                        double toMs = 1000.0 / Stopwatch.Frequency / gap.Count;
                        for (int i = 0; i < systems; i++)
                            if (systemTicks[i] * toMs >= 0.01)
                                parts.Add($"{phases.TraceName(i)}={(systemTicks[i] * toMs).ToString("F3", CultureInfo.InvariantCulture)}");
                        parts.Add($"(srp_render)={(systemTicks[systems] * toMs).ToString("F3", CultureInfo.InvariantCulture)}");
                        Debug.Log($"ffx selftest ronso-hint: cost systems {name} (ms a frame): " + string.Join(" ", parts));
                    }
                }
            }
            finally
            {
                mods.Host.SetEnabled(ModId, true);
                if (ownPhases) phases.Dispose();
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                Application.targetFrameRate = 60;
            }
        }

        private static string Stat(List<double> values, string unit)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            string f = unit == "ms" ? "F3" : "F0";
            return $"mean {(sum / values.Count).ToString(f, CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, CultureInfo.InvariantCulture)} / p99 {p99.ToString(f, CultureInfo.InvariantCulture)}";
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-ronso-hint: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
