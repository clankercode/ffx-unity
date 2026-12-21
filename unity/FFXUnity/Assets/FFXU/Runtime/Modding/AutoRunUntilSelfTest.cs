// FFXU (lane B524, auto-run-until): live player self-test for the Auto-run Until field window.
// `--selftest-auto-run-until=run --devsave=64 --mods` on an encounter field (devsave 64 settles in
// bika02, map 137, where battles come quickly; devsave 62 is the Oasis save sphere bika00, map 129,
// whose ring saw no battles live): settle the field, F4 on, the window shows, Start runs the leader
// in a circle on the walk mesh (bounded, same room, real movement), three battles in a row pause at
// and resume after (lane B553: the results page included), and the Esc menu and F4 off each stop it.
// Stills (window_rem, running_rem, menu_rem, f4off_rem): `[--auto-run-shots=DIR]`; running_rem is taken
// in the field right after the first resumed battle, with the run on. Optional: `[--auto-run-clip=DIR]`.
// A run that ends while a battle's resume is awaited fails at once with the host's reason and the
// last shape of the battle's tail (one `ffx auto-run selftest: tail` line per change of it).
// Lane B564, `--selftest-auto-run-until=item`: the third condition, Item count. The watched item is the
// party's first held one (the row's default) and the goal is one more than it holds, typed as digits
// over the window; the run ends when the inventory event brings the count to the goal. Loot may or may
// not drop that item, so after two resumed battles without it one is granted in the open field (the
// developer grant, applied at the next frame boundary: the same inventory event the loot fires), and the
// PASS line says which ended the run. Stills: item_window_rem.png, item_stopped_rem.png.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B524 live self-test: <c>--selftest-auto-run-until=run</c> with <c>--devsave=N --mods
    /// [--auto-run-shots=DIR] [--auto-run-clip=DIR]</c>. The Captured-all condition stop is proven in
    /// EditMode (AutoRunUntilTests.CapturedAllConditionStopsTheLoop): no developer save has a nearly
    /// done region to stop on live, and the native self-check arena seed writes no completed region.
    /// Mode <c>item</c> (lane B564) proves the Item count condition live: RunItem.
    /// </summary>
    [DefaultExecutionOrder(1107)]
    internal sealed class AutoRunUntilSelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const int MemoCheckMap = 0x15c;
        private const int LoopDemoMap = 0x15d;
        private const int F4AutoBattle = 0x3e;

        private string _mode = "run";
        private string _shotDir = "auto-run-shots";
        private string _clipDir = "";
        private double _deadline;
        private bool _done;
        private SelfTestInput? _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-auto-run-until") == null) return;
            var go = new GameObject("Auto-run Until self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<AutoRunUntilSelfTest>();
            t._mode = (GameSettings.Arg("selftest-auto-run-until") ?? "run").ToLowerInvariant();
            t._shotDir = GameSettings.Arg("auto-run-shots") ?? "auto-run-shots";
            t._clipDir = GameSettings.Arg("auto-run-clip") ?? "";
            t._input = new SelfTestInput("AutoRunUntil");
        }

        private void Start()
        {
            // Lane B543's rule (RULES.md: a self-test ends in its verdict line, never in a silent wait). The steps run
            // under SelfTestSteps, as the save editor's and the ability curator's do: a throw anywhere in them is a
            // FAIL line at once with where it was thrown. A coroutine of its own would stop without a word, and the
            // run would wait out its limit: the item mode (lane B564) reads the window and the bag on its way.
            double seconds = GameSettings.Int("selftest-timeout", 240);
            _deadline = Time.realtimeSinceStartupAsDouble + seconds;
            SelfTestSteps.Start(this, Run(), seconds, detail => Finish(false, detail));
        }

        private void OnDestroy() => _input?.Dispose();

        private bool Late() => Time.realtimeSinceStartupAsDouble >= _deadline;

        private static void HideDebugOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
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
            Debug.Log($"ffx auto-run: captured {name}");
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

        private static ModWindow? FindWindow(ModHost.Mod mod, string id)
        {
            foreach (var w in mod.OpenWindows) if (w.Id == id) return w;
            return null;
        }

        private static int FindItem(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
            return -1;
        }

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null))
                yield return null;
            if (Late()) { Finish(false, "timed out waiting for boot"); yield break; }
            if (_mode != "run" && _mode != "item") { Finish(false, "unknown mode: " + _mode); yield break; }

            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            HideDebugOverlays();

            // 1. Settle the developer save's field room (the SmartAutobattleSelfTest pattern).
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
                    && world.ModelsPending == 0 && s.World.PlayerControl && !s.World.Battle;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom >= 1.2) break;
                yield return null;
            }
            if (Late()) { Finish(false, "timed out waiting for field settle"); yield break; }
            string level0 = host.View.Current!.World.Level;
            int map0 = host.View.Current.World.Map;
            Debug.Log($"ffx auto-run: field settled level={level0} map={map0}");

            var rt = ModRuntime.Instance;
            if (rt == null || !rt.On || rt.Host == null) { Finish(false, "ModRuntime not active (pass --mods)"); yield break; }
            var mod = rt.Host.Find("smart-autobattle");
            if (mod == null || !mod.Running) { Finish(false, $"smart-autobattle not running: {mod?.Error ?? "missing"}"); yield break; }

            // 2. F4 on; the Auto-run Until window must show in the field.
            yield return ToggleF4(host, true);
            if (Late()) { Finish(false, "timed out turning F4 on"); yield break; }
            double wStart = Time.realtimeSinceStartupAsDouble;
            while (!Late() && rt.DrawnTitle("smart-autobattle", "autorun") == null && Time.realtimeSinceStartupAsDouble - wStart < 15.0)
                yield return null;
            if (rt.DrawnTitle("smart-autobattle", "autorun") == null)
            {
                Finish(false, "the auto-run window did not open with F4 on in the field");
                yield break;
            }
            yield return CapturePng("window_rem.png");
            if (_mode == "item")
            {
                yield return RunItem(host, rt, mod);
                yield break;
            }

            // 3. Start: the leader runs in a bounded circle, same room, real movement.
            var win = FindWindow(mod, "autorun");
            if (win == null) { Finish(false, "autorun window object missing"); yield break; }
            int toggle = FindItem(win, "ar-toggle");
            if (toggle < 0) { Finish(false, "no ar-toggle button in the auto-run window"); yield break; }
            var st = rt.State!;
            float sx = st.LeaderX, sz = st.LeaderZ;
            rt.Host.Click(win, toggle);
            double runEnd;
            {
                double t0 = Time.realtimeSinceStartupAsDouble;
                while (!Late() && !rt.Host.LoopActive && Time.realtimeSinceStartupAsDouble - t0 < 5.0) yield return null;
            }
            if (!rt.Host.LoopActive) { Finish(false, "Start did not run the loop"); yield break; }
            if (rt.Host.LoopOwner != "smart-autobattle") { Finish(false, $"loop owner is {rt.Host.LoopOwner ?? "null"}, wanted smart-autobattle"); yield break; }

            FrameClip? clip = _clipDir.Length > 0 ? new FrameClip(ResolvePath(_clipDir), 3600) : null;
            // Lane B553: the run must survive THREE battles in a row — battle, results page, then the
            // circle resumes — the owner report (nagi05) died at the first won battle's results page.
            // A battle counts as resumed once the leader has walked >30 units after the battle falls.
            bool sawBattle = false;
            int battles = 0, resumedBattles = 0, restarts = 0;
            bool inBattle = false, awaitingResume = false;
            double path = 0.0, pathAtBattleEnd = 0.0, nextRestartAt = 0.0;
            float px = sx, pz = sz, maxR = 0f;
            string tailSig = "", lastTail = "";
            double prevT = Time.realtimeSinceStartupAsDouble;
            string room = level0;
            runEnd = Time.realtimeSinceStartupAsDouble + 240.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < runEnd)
            {
                yield return new WaitForEndOfFrame();
                // The clip frame is taken here, straight after the drawn frame (lane B455's rule): a capture
                // later in this loop yields again, so a Frame() below it would show the next frame.
                clip?.Frame(host.View.Current?.Update ?? 0);
                double now = Time.realtimeSinceStartupAsDouble;
                var s = host.View.Current;
                if (s != null)
                {
                    room = s.World.Level;
                    if (s.World.Battle)
                    {
                        if (!inBattle) { battles++; }
                        inBattle = true;
                        sawBattle = true;
                    }
                    else if (inBattle)
                    {
                        inBattle = false;
                        awaitingResume = true;
                        pathAtBattleEnd = path;
                    }
                    if (awaitingResume) TraceTail(s, st, ref tailSig, ref lastTail);
                }
                if (st.HasLeader && s != null && !s.World.Battle)
                {
                    float dx = st.LeaderX - px, dz = st.LeaderZ - pz;
                    double step = Math.Sqrt(dx * dx + dz * dz);
                    // A step too long for a walk is the field reloading after the battle (or a teleport):
                    // not distance run, or it would count as the resume before the run made one.
                    if (step <= MaxStep) path += step;
                    if (awaitingResume && path - pathAtBattleEnd > 30.0)
                    {
                        resumedBattles++;
                        awaitingResume = false;
                        Debug.Log($"ffx auto-run selftest: battle {resumedBattles} resumed (path {path:F0})");
                        if (resumedBattles == 1) yield return CapturePng("running_rem.png"); // the run on, in the field, after a resumed battle
                    }
                    px = st.LeaderX; pz = st.LeaderZ;
                    float rx = st.LeaderX - sx, rz = st.LeaderZ - sz;
                    float r = (float)Math.Sqrt(rx * rx + rz * rz);
                    if (r > maxR) maxR = r;
                }
                prevT = now;
                // Lane B553 review: a run that ended while a battle's resume was awaited is the owner's bug.
                // Fail at once with the host's own reason and the tail's last shape, not at the timeout
                // with "resumedBattles < 3" (the lane's test could sit out its whole run on that).
                if (awaitingResume && !rt.Host.LoopActive)
                {
                    string ended = $"the run ended while a battle's resume was awaited: ended ({rt.Host.LoopLastEnd}), driver {FieldLoopDriver.Instance?.LastStopReason ?? "-"}; "
                        + $"path={path:F0} battles={battles} resumedBattles={resumedBattles} restarts={restarts}; last tail: {(lastTail.Length > 0 ? lastTail : "none traced")}";
                    Debug.Log($"ffx auto-run: sampled path={path:F0} maxR={maxR:F0} battles={battles} resumedBattles={resumedBattles} restarts={restarts} "
                        + $"loopActive=False lastEnd={rt.Host.LoopLastEnd} room={room}");
                    clip?.Close();
                    Finish(false, ended);
                    yield break;
                }
                // Lane B553 (live finding): a genuine scripted beat in the settle room can end a run
                // ("ended (cutscene)" is now logged, at once). That is the rule working, not a battle
                // death: restart the loop from the settled field and keep counting battles. But a run
                // that ended while awaiting a battle's resume IS the owner's bug — never restart over
                // it, so the test still fails loudly there.
                if (!rt.Host.LoopActive && !awaitingResume && s != null && !s.World.Battle
                    && !s.World.MapChange && !s.World.SceneLoading && s.Messages.Count == 0
                    && !SceneHold.BattleResultsOpen(s) && st.Control && st.HasLeader && now >= nextRestartAt)
                {
                    var w2 = FindWindow(mod, "autorun");
                    int t2 = w2 != null ? FindItem(w2, "ar-toggle") : -1;
                    if (w2 != null && t2 >= 0)
                    {
                        rt.Host.Click(w2, t2);
                        if (rt.Host.LoopActive) { restarts++; Debug.Log($"ffx auto-run selftest: restarted after a genuine end (#{restarts})"); }
                        else nextRestartAt = now + 5.0;
                    }
                    else nextRestartAt = now + 5.0;
                }
                if (resumedBattles >= 3) break;
            }
            clip?.Close();
            Debug.Log($"ffx auto-run: sampled path={path:F0} maxR={maxR:F0} battles={battles} resumedBattles={resumedBattles} restarts={restarts} "
                + $"loopActive={rt.Host.LoopActive} lastStop={FieldLoopDriver.Instance?.LastStopReason ?? "-"} room={room}");
            if (path < 50.0) { Finish(false, $"the leader barely moved (path {path:F0})"); yield break; }
            if (maxR > 260.0) { Finish(false, $"the run wandered (max radius {maxR:F0} from start)"); yield break; }
            if (room != level0) { Finish(false, $"the run left the room ({level0} -> {room})"); yield break; }
            // 4. The Esc menu stops the run (still running, or restarted below if a battle ended it).
            if (!rt.Host.LoopActive)
            {
                win = FindWindow(mod, "autorun");
                if (win == null) { Finish(false, "the auto-run window vanished after the run"); yield break; }
                toggle = FindItem(win, "ar-toggle");
                rt.Host.Click(win, toggle);
                double t0 = Time.realtimeSinceStartupAsDouble;
                while (!Late() && !rt.Host.LoopActive && Time.realtimeSinceStartupAsDouble - t0 < 15.0) yield return null;
                if (!rt.Host.LoopActive) { Finish(false, "the loop did not restart for the menu leg"); yield break; }
            }
            var ui = Ui.Instance;
            if (ui == null || _input == null) { Finish(false, "no Ui/self-test input"); yield break; }
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open the Esc menu"); yield break; }
            yield return CapturePng("menu_rem.png");
            double menuDeadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!Late() && rt.Host.LoopActive && Time.realtimeSinceStartupAsDouble < menuDeadline) yield return null;
            if (rt.Host.LoopActive) { Finish(false, "the loop kept running under the Esc menu"); yield break; }
            for (int i = 0; i < 6 && ui.Pause.Blocking; i++) yield return _input.Tap(Key.Escape);

            // 5. F4 off stops the loop and closes the window.
            win = FindWindow(mod, "autorun");
            if (win != null)
            {
                toggle = FindItem(win, "ar-toggle");
                rt.Host.Click(win, toggle);
                double t0 = Time.realtimeSinceStartupAsDouble;
                while (!Late() && !rt.Host.LoopActive && Time.realtimeSinceStartupAsDouble - t0 < 10.0) yield return null;
            }
            bool restarted = rt.Host.LoopActive;
            yield return ToggleF4(host, false);
            if (Late()) { Finish(false, "timed out turning F4 off"); yield break; }
            yield return WaitFrames(10);
            bool f4Stopped = restarted && !rt.Host.LoopActive;
            // lane B588: a stopped loop must leave no stick held (the driver releases only a stick it set itself)
            bool stickFree = GameInput.SyntheticStick == Vector2.zero;
            bool windowClosed = rt.DrawnTitle("smart-autobattle", "autorun") == null;
            yield return CapturePng("f4off_rem.png");

            bool ok = path >= 50.0 && maxR <= 260.0 && room == level0 && windowClosed && (!restarted || f4Stopped)
                && resumedBattles >= 3 && stickFree;
            Finish(ok, $"path={path:F0} maxR={maxR:F0} battles={battles} resumedBattles={resumedBattles} restarts={restarts} sawBattle={sawBattle} level={level0} map={map0} "
                + $"menuStopped=true f4Stopped={f4Stopped} stickFree={stickFree} windowClosed={windowClosed} clipFrames={(clip?.Frames ?? 0)}");
        }

        /// <summary>The longest leader move between two frames that is a walk (lane B553 review).</summary>
        private const float MaxStep = 12f;

        /// <summary>
        /// Lane B564: the Item count condition, live. The window's third row adds the item row, the goal and its
        /// buttons, the search line and the picker. The watched item is the row's default (the party's first
        /// held item by name); the goal is one more than it holds, typed as digits over the window. The run
        /// then ends when the bag changes to the goal: by loot, wherever it lands (a battle's results page is
        /// where it does, and the host reads the bag there since this lane), or by a grant. Every wait is
        /// bounded: a stuck step fails in seconds, not at the timeout.
        /// </summary>
        private IEnumerator RunItem(GameHost host, ModRuntime rt, ModHost.Mod mod)
        {
            var mh = rt.Host!;
            var st = rt.State!;
            var win = FindWindow(mod, "autorun");
            int cond = win != null ? FindItem(win, "ar-condition") : -1;
            if (win == null || cond < 0) { Finish(false, "no condition list in the auto-run window"); yield break; }
            mh.Click(win, cond, 3); // Item count
            yield return null;
            win = FindWindow(mod, "autorun");
            int itemIdx = win != null ? FindItem(win, "ar-item") : -1;
            bool rows = win != null && itemIdx >= 0 && FindItem(win, "ar-goal") >= 0 && FindItem(win, "ar-pick") >= 0
                && FindItem(win, "ar-goal-steps") >= 0 && FindItem(win, "ar-search") >= 0;
            if (!rows)
            {
                string got = win != null && itemIdx >= 0 && itemIdx < win.Items.Count ? win.Items[itemIdx].Value : "(no row)";
                Finish(false, $"Item count did not add the item rows (mod error: {mod.Error}); the item row reads \"{got}\"");
                yield break;
            }

            // "<name> ×<count>": the party's first held item by name, which the row takes by default.
            string row = win.Items[itemIdx].Value;
            int mark = row.LastIndexOf('×');
            if (mark <= 0) { Finish(false, $"no item was picked: the row reads \"{row}\" (an empty bag?)"); yield break; }
            string itemName = row.Substring(0, mark).TrimEnd();
            if (!int.TryParse(row.Substring(mark + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count >= 99)
            { Finish(false, $"the item row's count is not a number to add to: \"{row}\""); yield break; }
            rt.ReadMixInventory(out _, out var counts);
            int itemId = -1;
            foreach (var kv in counts)
                if (kv.Value > 0 && rt.ResolveMixItemName(kv.Key) == itemName) { itemId = kv.Key; break; }
            if (itemId < 0) { Finish(false, $"\"{itemName}\" is not a held item's name"); yield break; }
            int goal = count + 1;
            Debug.Log($"ffx auto-run: item condition watching {itemName} x{count} (id 0x{itemId:x4}), goal {goal}");

            // The goal, typed: digits while the pointer is over the window (two make one number).
            foreach (char digit in goal.ToString(CultureInfo.InvariantCulture))
                mh.WindowKey(win, "Digit" + digit);
            yield return null;
            win = FindWindow(mod, "autorun");
            int goalIdx = win != null ? FindItem(win, "ar-goal") : -1;
            if (win == null || goalIdx < 0 || win.Items[goalIdx].Value != goal.ToString(CultureInfo.InvariantCulture))
            {
                string got = win != null && goalIdx >= 0 ? win.Items[goalIdx].Value : "(no row)";
                Finish(false, $"typing the goal did not take: wanted {goal}, the row reads \"{got}\"");
                yield break;
            }
            yield return CapturePng("item_window_rem.png");

            mh.Click(win, FindItem(win, "ar-toggle"));
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (!Late() && !mh.LoopActive && Time.realtimeSinceStartupAsDouble - t0 < 5.0) yield return null;
            if (!mh.LoopActive) { Finish(false, $"Start did not run the loop ({itemName} x{count}, goal {goal})"); yield break; }

            // The run. Battles pause it and it resumes after (lane B553); it ends when the bag reaches the goal.
            // Lane B564 live round 2: the loot may not bring the item, so the run is ended by a grant — but only
            // while the loop is truly running in the open field: the leader has walked for a second on end and the
            // host holds nothing. (Round 2 asked on the seam after a battle, where the flag is off and the results
            // page not open yet: to the native grant that page is a game menu, and the grant was refused.)
            int battles = 0, resumed = 0, attempts = 0, need = 0;
            bool inBattle = false, awaitingResume = false, granted = false, wasWalking = false;
            double path = 0.0, pathAtBattleEnd = 0.0, nextGrantAt = 0.0, grantedAt = -1.0, heldSince = -1.0;
            double lastMoveAt = -10.0, walkSince = -10.0;
            float px = st.LeaderX, pz = st.LeaderZ;
            string tailSig = "", lastTail = "";
            double runStart = Time.realtimeSinceStartupAsDouble;
            double deadline = runStart + 240.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return new WaitForEndOfFrame();
                double now = Time.realtimeSinceStartupAsDouble;
                var s = host.View.Current;
                if (s == null) continue;
                if (s.World.Battle)
                {
                    if (!inBattle) battles++;
                    inBattle = true;
                }
                else if (inBattle)
                {
                    inBattle = false;
                    awaitingResume = true;
                    pathAtBattleEnd = path;
                }
                if (awaitingResume) TraceTail(s, st, ref tailSig, ref lastTail);
                if (st.HasLeader && !s.World.Battle)
                {
                    float dx = st.LeaderX - px, dz = st.LeaderZ - pz;
                    double step = Math.Sqrt(dx * dx + dz * dz);
                    if (step <= MaxStep)
                    {
                        path += step;
                        if (step > 0.01) lastMoveAt = now;
                    }
                    if (awaitingResume && path - pathAtBattleEnd > 30.0)
                    {
                        resumed++;
                        awaitingResume = false;
                        Debug.Log($"ffx auto-run selftest: battle {resumed} resumed (path {path:F0})");
                    }
                    px = st.LeaderX; pz = st.LeaderZ;
                }
                if (!mh.LoopActive) break;
                // Walking: a step in the last quarter second (the game moves the leader at its update rate and this
                // loop sees every frame). A stretch that has just begun is not the open field yet.
                bool walking = now - lastMoveAt < 0.25 && !s.World.Battle;
                if (walking && !wasWalking) walkSince = now;
                wasWalking = walking;

                // Held by something that is not a battle (a results page, lost control) for a minute: that page
                // waits for the player (a developer-save run has the results skip Off). Say so now, with the tail's
                // last shape and the flag that turns the skip on, not at the run's timeout.
                bool held = mh.LoopPaused && !s.World.Battle;
                if (held)
                {
                    if (heldSince < 0) heldSince = now;
                    if (now - heldSince > 60.0)
                    {
                        string why = st.Results || SceneHold.BattleResultsOpen(s) ? "the results page" : "lost player control";
                        Debug.Log($"ffx auto-run: held a minute by {why} after battle {battles}; last tail: {(lastTail.Length > 0 ? lastTail : "none traced")}"
                            + " (a developer-save run has the results skip Off: pass --auto-battle-results=on to get past a battle's page)");
                        Finish(false, $"the run stayed paused ({why}) a minute after battle {battles}: {lastTail}"
                            + " (pass --auto-battle-results=on to get past a battle's page)");
                        yield break;
                    }
                }
                else heldSince = -1.0;
                // The grant took but the run runs on: the condition did not stop it.
                if (grantedAt >= 0 && now - grantedAt > 10.0) break;

                // At most three tries, five seconds apart. A grant is applied at the next frame boundary, never
                // in battle: it fires the same inventory event the loot does.
                bool open = !held && walking && now - walkSince >= 1.0 && st.Control && !st.Menu && !st.Results
                    && !s.World.MapChange && !s.World.SceneLoading && s.World.PlayerControl && s.Messages.Count == 0
                    && !SceneHold.BattleResultsOpen(s);
                if (grantedAt < 0 && attempts < 3 && now >= nextGrantAt && open)
                {
                    attempts++;
                    nextGrantAt = now + 5.0;
                    rt.ReadMixInventory(out _, out var before);
                    need = goal - (before.TryGetValue(itemId, out int heldNow) ? heldNow : 0);
                    if (need < 1)
                    {
                        Debug.Log($"ffx auto-run: the bag holds {goal - need} of 0x{itemId:x4} (goal {goal}) and the run is still on");
                        break;
                    }
                    uint amount = (uint)Math.Min(need, 99);
                    long ticket = host.Game.GrantItems(new[] { (uint)itemId }, new[] { amount });
                    if (ticket <= 0) { Finish(false, "GrantItems refused: " + host.Game.LastError); yield break; }
                    double grantEnd = now + 10.0;
                    while (!Late() && Time.realtimeSinceStartupAsDouble < grantEnd)
                    {
                        if (host.Game.GrantItemsResult(ticket, out string json) == FfxGame.GrantState.Done)
                        {
                            // The native answer: {"ok":true,"items":[{"added":n, ...}]} when the bag took the items.
                            granted |= json.Contains("\"ok\":true", StringComparison.Ordinal);
                            if (granted) grantedAt = Time.realtimeSinceStartupAsDouble;
                            Debug.Log($"ffx auto-run selftest: grant #{attempts}: {amount} of 0x{itemId:x4} (held {goal - need}, goal {goal}): {json}");
                            break;
                        }
                        yield return null;
                    }
                }
            }
            bool stopped = !mh.LoopActive;
            rt.ReadMixInventory(out _, out var after0);
            int after = after0.TryGetValue(itemId, out int heldAfter) ? heldAfter : 0;
            Debug.Log($"ffx auto-run: sampled path={path:F0} battles={battles} resumed={resumed} granted={granted} need={need} "
                + $"{itemName} {count}->{after} goal={goal} loopActive={mh.LoopActive} lastEnd={mh.LoopLastEnd}");
            if (!stopped)
            {
                Finish(false, $"the run did not stop on the item count: {itemName} {count}->{after}, goal {goal}, battles={battles}, granted={granted}");
                yield break;
            }

            // Back in the open field, the window names the item and the count it stopped at.
            double back = Time.realtimeSinceStartupAsDouble + 60.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < back)
            {
                var s = host.View.Current;
                if (s != null && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading && st.Control
                    && s.Messages.Count == 0 && !SceneHold.BattleResultsOpen(s) && FindWindow(mod, "autorun") != null) break;
                yield return null;
            }
            win = FindWindow(mod, "autorun");
            int statusIdx = win != null ? FindItem(win, "ar-status") : -1;
            string status = win != null && statusIdx >= 0 ? win.Items[statusIdx].Value : "";
            yield return CapturePng("item_stopped_rem.png");

            bool stickFree = GameInput.SyntheticStick == Vector2.zero; // lane B588: the stopped loop let go of the stick
            bool ok = mh.LoopLastEnd == "stopped" && mh.LoopOwner == null && after >= goal
                && status == $"Stopped: {itemName} ×{after}" && stickFree;
            Finish(ok, $"item={itemName} id=0x{itemId:x4} goal={goal} count {count}->{after} battles={battles} resumed={resumed} "
                + $"granted={granted} lastEnd={mh.LoopLastEnd} stickFree={stickFree} status=\"{status}\" path={path:F0}");
        }

        /// <summary>
        /// Lane B553 review: one line each time the battle's tail changes shape while a resume is awaited: the
        /// game's facts (battle flag, results screen, messages, control, loads, level) and the mod state the
        /// host's rules read. The two tail seams a snapshot can show (a frame with the flag off and the results
        /// not yet open; the screen closed while its windows are still listed) show here first.
        /// </summary>
        private static void TraceTail(Snapshot s, ModState st, ref string sig, ref string last)
        {
            string now = string.Concat(s.World.Battle ? "B" : "-", SceneHold.ResultsScreenOpen(s) ? "R" : "-", s.Messages.Count > 0 ? "M" : "-",
                s.World.PlayerControl ? "P" : "-", s.World.MapChange ? "C" : "-", s.World.MapLoading ? "L" : "-", s.World.SceneLoading ? "S" : "-",
                s.World.Level, "|", st.Menu ? "m" : "-", st.Movie ? "v" : "-", st.Control ? "p" : "-", st.Results ? "r" : "-", st.Scripted ? "s" : "-");
            if (now == sig) return;
            sig = now;
            last = $"tail update={s.Update} battle={s.World.Battle} resultsScreen={SceneHold.ResultsScreenOpen(s)} battleTail={st.Results} msgs={s.Messages.Count} "
                + $"pc={s.World.PlayerControl} control={st.Control} mapChange={s.World.MapChange} mapLoading={s.World.MapLoading} sceneLoading={s.World.SceneLoading} "
                + $"menu={st.Menu} movie={st.Movie} scripted={st.Scripted} level={s.World.Level}";
            Debug.Log("ffx auto-run selftest: " + last);
        }

        private IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest auto-run-until [{_mode}]: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
