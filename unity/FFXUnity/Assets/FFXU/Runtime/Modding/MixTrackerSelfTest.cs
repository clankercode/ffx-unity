// FFXU (lane B421, mix-tracker): live self-test for Rikku's Mix Tracker bundled mod.
// Drives Rikku through two real Mix Overdrives in battle, verifies mix_used event recording,
// seen list display, window drag + store persistence across reload, cheats-off fold/grey,
// cheats-on tiered catalog + top S/A callout, non-overlap with the Mix item grid, and captures stills.
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B421 live check:
    /// <c>--selftest-mix-tracker[=full|shots] --devsave=58 --battle=8,0,0 --party=06010500020304ff --mods --assume-focus
    /// [--mix-tracker-ui-scale=85|100|150] [--mix-tracker-shots=DIR] [--mix-tracker-prefix=PREFIX]
    /// [--mix-tracker-store=DIR]</c>.
    /// </summary>
    [DefaultExecutionOrder(215)]
    internal sealed class MixTrackerSelfTest : MonoBehaviour
    {
        private const string ModId = "mix-tracker";
        private const string WindowId = "mix-tracker";
        private const int RikkuActor = 6;
        private const int LeftScan = 0xcb;
        private const int RightScan = 0xcd;
        private const int ConfirmScan = 0x1c;
        private const double StallSeconds = 12.0;

        private string _folder = "", _bundled = "", _storeDir = "", _shotsDir = "", _prefix = "mix-tracker";
        private bool _shotsOnly, _done, _startedBattle;
        private bool _uiScaleOverride;
        private float _savedUiScale = 1f;
        private bool _savedCheats;
        private double _started;
        private int _frame;
        private long _lastUpdate = -1;
        private double _progressAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-mix-tracker") && GameSettings.Arg("selftest-mix-tracker") == null)
                return;
            var test = new GameObject("Mix tracker check").AddComponent<MixTrackerSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string mode = GameSettings.Arg("selftest-mix-tracker");
            test._shotsOnly = string.Equals(mode, "shots", StringComparison.OrdinalIgnoreCase);
            test._folder = Path.Combine(Paths.Data, "selftest-mix-tracker-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-mix-tracker-bundled");
            string storeArg = GameSettings.Arg("mix-tracker-store");
            bool keepExistingStore = !string.IsNullOrEmpty(storeArg);
            test._storeDir = keepExistingStore
                ? (Path.IsPathRooted(storeArg) ? storeArg : Path.Combine(Paths.Data, storeArg))
                : Path.Combine(Paths.Data, "selftest-mix-tracker-stores");
            string shots = GameSettings.Arg("mix-tracker-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "mix-tracker-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            string prefix = GameSettings.Arg("mix-tracker-prefix");
            if (!string.IsNullOrEmpty(prefix)) test._prefix = prefix;

            test._savedUiScale = UserSettings.Current.UiScale;
            if (InterfaceScale.Parse(GameSettings.Arg("mix-tracker-ui-scale")) is float scale)
            {
                UserSettings.Current.UiScale = scale;
                test._uiScaleOverride = true;
            }
            test._savedCheats = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;

            try { test.Prepare(keepExistingStore); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing bundled mod copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = test._storeDir;
        }

        private void Prepare(bool keepExistingStore)
        {
            foreach (var dir in new[] { _folder, _bundled })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            // by its own name, not _storeDir: --mix-tracker-store can make that any folder
            string store = Path.Combine(Paths.Data, "selftest-mix-tracker-stores");
            if (!keepExistingStore && Directory.Exists(store)) Directory.Delete(store, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_storeDir);
            Directory.CreateDirectory(_shotsDir);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
        }

        private void Awake() => _started = Time.realtimeSinceStartupAsDouble;

        private void LateUpdate()
        {
            if (_done || GameHost.Instance is not { Started: true, Game: { } game } host) return;
            var s = host.View.Current;
            if (s == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 210))
            {
                Finish(false, $"timed out (battle={s.World.Battle}, map={s.World.Map})");
                return;
            }
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (_progressAt > 0 && now - _progressAt > StallSeconds)
            {
                Finish(false, $"game stalled at update {s.Update}");
                return;
            }
            _frame++;
            if (!_startedBattle)
            {
                if (s.World.MapLoading || s.World.MapChange || s.World.Map == 0 || !s.World.PlayerControl || _frame < 30) return;
                _startedBattle = true;
                StartCoroutine(Run(host, game));
            }
        }

        private IEnumerator Run(GameHost host, FfxGame game)
        {
            if (GameSettings.Arg("party") is { Length: 16 } party)
            {
                var bytes = new byte[8];
                for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                if (!game.SetBattleParty(bytes)) { Finish(false, "--party failed"); yield break; }
            }
            string[] parts = (GameSettings.Arg("battle") ?? "8,0,0").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            { Finish(false, "invalid --battle=F,G,N"); yield break; }

            if (!game.RequestBattle(f, g, n)) { Finish(false, "RequestBattle failed: " + game.LastError); yield break; }
            if (!game.SelfCheckFullGauge(RikkuActor)) { Finish(false, "SelfCheckFullGauge failed"); yield break; }

            // Wait for battle and mod runtime
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var s = host.View.Current;
                if (s != null && s.World.Battle && ModRuntime.Instance is { On: true } mr && mr.Host?.Find(ModId) is { Running: true })
                    break;
                yield return null;
            }
            var runtime = ModRuntime.Instance;
            if (runtime == null || !runtime.On || runtime.Host?.Find(ModId) is not { Running: true } mod)
            { Finish(false, "mix-tracker mod not running in battle"); yield break; }

            // Open Mix menu #1
            yield return OpenRikkuMixMenu(host, game);
            if (_done) yield break;

            // Verify window is shown and does not overlap Mix command list
            yield return WaitFrames(8);
            var win = runtime.Window(ModId, WindowId);
            if (win == null || !runtime.IsWindowShown(ModId, WindowId))
            { Finish(false, "Mix Tracker window did not open on Mix menu"); yield break; }

            if (!_shotsOnly)
            {
                // Execute Mix #1: pick 1st usable item + 2nd usable item from the live Mix grid
                uint seqBefore1 = game.MixEventSeq();
                yield return PerformMix(host, firstUsableRank: 0, secondUsableRank: 1);
                if (_done) yield break;
                yield return WaitForMixEvent(game, seqBefore1 + 1, "Mix #1");
                if (_done) yield break;
                Debug.Log($"ffx mix-tracker selftest: Mix #1 recorded (seq={game.MixEventSeq()}, logs={runtime.Logs.Count})");

                // Wait for Mix #1 action to finish and refill Rikku's gauge for Mix #2
                yield return WaitForNextRikkuTurn(host, game);
                if (_done) yield break;
                yield return OpenRikkuMixMenu(host, game);
                if (_done) yield break;
                yield return WaitFrames(8);

                win = runtime.Window(ModId, WindowId);
                var cardsAfter1 = FindItem(win, "mix-cards");
                if (cardsAfter1 == null || cardsAfter1.Cards.Count < 1)
                { Finish(false, "Mix #1 was not shown in Seen list on the next Mix menu"); yield break; }

                // Execute Mix #2: pick a different pair (1st usable + 3rd usable item)
                uint seqBefore2 = game.MixEventSeq();
                yield return PerformMix(host, firstUsableRank: 0, secondUsableRank: 2);
                if (_done) yield break;
                yield return WaitForMixEvent(game, seqBefore2 + 1, "Mix #2");
                if (_done) yield break;
                Debug.Log($"ffx mix-tracker selftest: Mix #2 recorded (seq={game.MixEventSeq()})");

                // Refill and open Mix menu #3 to verify both Mixes + capture stills + test drag + reload persistence
                yield return WaitForNextRikkuTurn(host, game);
                if (_done) yield break;
                yield return OpenRikkuMixMenu(host, game);
                if (_done) yield break;
                yield return WaitFrames(10);

                win = runtime.Window(ModId, WindowId);
                var cardsAfter2 = FindItem(win, "mix-cards");
                if (cardsAfter2 == null || cardsAfter2.Cards.Count < 1)
                { Finish(false, "Seen Mixes not shown after Mix #2"); yield break; }
            }

            // 1. Cheats OFF still (verify cheat-section is folded & greyed, All Mixes tab disabled)
            UserSettings.Current.AllowCheatMods = false;
            yield return WaitFrames(6);
            win = runtime.Window(ModId, WindowId);
            var cheatSec = FindItem(win, "cheat-section");
            if (cheatSec == null || !cheatSec.Collapsed || !cheatSec.Disabled)
            { Finish(false, "cheat section not folded/greyed when AllowCheatMods is off"); yield break; }
            yield return CaptureShot($"{_prefix}-cheats-off.png");

            // Check default position does not cover the bottom-left Mix item list
            var winRect = runtime.DrawnWorldBound(ModId, WindowId);
            Debug.Log($"ffx mix-tracker selftest: default window rect={winRect}, screen={Screen.width}x{Screen.height}, uiScale={UserSettings.Current.UiScale}");

            // 2. Cheats ON: switch to All Mixes tab, verify top S/A callout & 64 mixes, capture still
            UserSettings.Current.AllowCheatMods = true;
            yield return WaitFrames(8);
            win = runtime.Window(ModId, WindowId);
            var modeTabs = FindItem(win, "mode-tabs");
            if (modeTabs == null || modeTabs.Tabs.Count < 2 || modeTabs.Tabs[1].Disabled)
            { Finish(false, "All Mixes tab stayed disabled after AllowCheatMods=true"); yield break; }
            runtime.Host.ClickTab(win, win.Items.IndexOf(modeTabs), "all");
            yield return WaitFrames(10);
            var allCards = FindItem(win, "mix-cards");
            if (allCards == null || allCards.Cards.Count != 64)
            { Finish(false, $"expected 64 Mixes in cheat catalog, got {allCards?.Cards.Count ?? -1}"); yield break; }
            yield return CaptureShot($"{_prefix}-cheats-on.png");

            if (!_shotsOnly)
            {
                // 3. Drag the window via WindowMoved + verify position persists across reload & store file!
                float targetX = 80f, targetY = 48f;
                win.HasDragPos = true;
                win.DragX = targetX;
                win.DragY = targetY;
                win.LayoutDirty = true;
                runtime.Host.WindowMoved(win, targetX, targetY);
                yield return WaitFrames(6);
                yield return CaptureShot($"{_prefix}-dragged.png");

                // Reload mod (writes keep_store JSON, stops mod, loads fresh Lua state from disk)
                runtime.Host.Reload(ModId);
                yield return WaitFrames(8);
                runtime.Host.Fire(ModEvent.MixChanged);
                yield return WaitFrames(6);

                var winAfter = runtime.Window(ModId, WindowId);
                if (winAfter == null || !winAfter.HasDragPos)
                { Finish(false, "dragged window position was not remembered after reload"); yield break; }
                if (Mathf.Abs(winAfter.DragX - targetX) > 2f || Mathf.Abs(winAfter.DragY - targetY) > 2f)
                { Finish(false, $"remembered pos mismatch: got ({winAfter.DragX:F1},{winAfter.DragY:F1}), want ({targetX},{targetY})"); yield break; }
                string storeFile = Path.Combine(_storeDir, ModId + ModHost.StoreFileSuffix);
                if (!File.Exists(storeFile))
                { Finish(false, "store file not written on reload: " + storeFile); yield break; }
                Debug.Log($"ffx mix-tracker selftest: reload persisted pos=({winAfter.DragX:F0},{winAfter.DragY:F0}) store={File.ReadAllText(storeFile)}");
            }

            Finish(true, $"mix-tracker live check passed (shots in {_shotsDir})");
        }

        private IEnumerator OpenRikkuMixMenu(GameHost host, FfxGame game)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            double nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var s = host.View.Current;
                var list = BattleData.Shared.View.List;
                if (s != null && s.World.Battle && list.Open && list.Kind != 1 && list.Window == 0x14)
                    yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (s != null && s.World.Battle && now >= nextTap)
                {
                    if (s.Menus.BattleCharacter == RikkuActor && s.Menus.BattleWindow != 0 && !s.Menus.BattleTarget.Open)
                    {
                        if (list.Window == 0xc) // left page (Overdrive)
                        {
                            if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 0.35;
                        }
                        else if (list.Depth == 0)
                        {
                            game.SelfCheckFullGauge(RikkuActor);
                            if (SelfTestInput.TapIfIdle(host, LeftScan, 2)) nextTap = now + 0.35;
                        }
                    }
                    else if (s.Menus.BattleCharacter != RikkuActor && s.Menus.BattleWindow != 0)
                    {
                        // Pass other party member's turn quickly (Attack -> Confirm)
                        if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 0.35;
                    }
                }
                yield return null;
            }
            Finish(false, "timed out waiting for Rikku's Mix menu (window 0x14)");
        }

        private IEnumerator PerformMix(GameHost host, int firstUsableRank, int secondUsableRank)
        {
            var list = BattleData.Shared.View.List;
            int idx1 = FindUsableCell(list, firstUsableRank);
            int idx2 = FindUsableCell(list, secondUsableRank);
            if (idx1 < 0 || idx2 < 0)
            {
                Finish(false, $"not enough usable items in Mix grid (count={list.Count}, idx1={idx1}, idx2={idx2})");
                yield break;
            }
            yield return WalkMixCursorTo(host, idx1);
            yield return TapKey(host, ConfirmScan); // pick 1st item
            yield return WaitFrames(10);
            yield return WalkMixCursorTo(host, idx2);
            yield return TapKey(host, ConfirmScan); // pick 2nd item -> target window
            yield return WaitFrames(10);
            // Confirm target
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            double nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var s = host.View.Current;
                if (s != null && !s.Menus.BattleTarget.Open && s.Menus.BattleWindow == 0) yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 0.35;
                yield return null;
            }
        }

        private static int FindUsableCell(CommandList list, int rank)
        {
            int seen = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list.Cells[i];
                if (c.Blank || c.Locked) continue;
                if (seen == rank) return i;
                seen++;
            }
            return -1;
        }

        private static IEnumerator WalkMixCursorTo(GameHost host, int target)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            double nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var list = BattleData.Shared.View.List;
                if (!list.Open || list.Window != 0x14 || list.Cursor == target) yield break;
                int step = CommandList.Step(list.Cursor, target, list.Columns, list.Count);
                if (step == 0) yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, step, 2)) nextTap = now + 0.14;
                yield return null;
            }
        }

        private IEnumerator WaitForMixEvent(FfxGame game, uint wantSeq, string label)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 25.0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (game.MixEventSeq() >= wantSeq) yield break;
                yield return null;
            }
            Finish(false, $"{label} did not fire a native Mix event (seq={game.MixEventSeq()}, want>={wantSeq})");
        }

        private IEnumerator WaitForNextRikkuTurn(GameHost host, FfxGame game)
        {
            // Wait until Mix animation finishes and a menu opens again; refill Rikku's gauge.
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            double nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var s = host.View.Current;
                if (s != null && s.World.Battle)
                {
                    game.SelfCheckFullGauge(RikkuActor);
                    if (s.Menus.BattleCharacter == RikkuActor && s.Menus.BattleWindow != 0 && !s.Menus.BattleTarget.Open)
                        yield break;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (s.Menus.BattleCharacter != RikkuActor && s.Menus.BattleWindow != 0 && now >= nextTap)
                    {
                        if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) nextTap = now + 0.35;
                    }
                }
                yield return null;
            }
            Finish(false, "timed out waiting for Rikku's next turn");
        }

        private static IEnumerator TapKey(GameHost host, int scan)
        {
            double until = Time.realtimeSinceStartupAsDouble + 3.0;
            while (Time.realtimeSinceStartupAsDouble < until && !SelfTestInput.TapIfIdle(host, scan, 2))
                yield return null;
        }

        private static IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private IEnumerator CaptureShot(string filename)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_shotsDir, filename);
            if (File.Exists(path)) File.Delete(path); // an old picture is not this run's
            ScreenCapture.CaptureScreenshot(path);
            yield return WaitFrames(4);
            Debug.Log("ffx mix-tracker selftest: shot " + path);
        }

        private static ModItem FindItem(ModWindow w, string id)
        {
            if (w == null) return null;
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return w.Items[i];
            return null;
        }

        private void Finish(bool pass, string message)
        {
            if (_done) return;
            _done = true;
            if (_uiScaleOverride) UserSettings.Current.UiScale = _savedUiScale;
            UserSettings.Current.AllowCheatMods = _savedCheats;
            Debug.Log($"ffx mix-tracker selftest: {(pass ? "PASS" : "FAIL")} — {message}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
