// FFXU (lane B62, lua-mods): the mods' check on the game: a panel that follows the game, a live reload, a battle's events.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using FFXU.Runtime;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-mods=SAMPLES --devsave=7 [--battle=3,0,0] [--mods-cost=S]</c>: copies the sample mods of SAMPLES
    /// (the repo's <c>samples/mods</c>) into the run's own mods folder (<c>&lt;data&gt;/selftest-mods</c>) and checks,
    /// in order: both load and run; <c>hello-ffxu</c>'s panel shows the map and the party and changes across two game
    /// updates; an edit of its <c>main.lua</c> on disk shows in the panel within a second, without reloading
    /// <c>battle-log</c>; a battle (<c>--battle</c>, default 3,0,0; 8,0,4, Yuna's summon tutorial, never ends under the boosters) gives <c>battle-log</c>'s start toast, and its end (the
    /// game's own boosters fight it) the end toast with the battle's length. <c>--mods-cost=S</c> then measures S seconds
    /// each of mods off, on, off, on in the field: the mods' own main-thread time and allocations per frame, and the
    /// frame's main-thread work minus waits, render thread and GPU (mean, p95, p99). Every step fails after 5 s without
    /// progress (the game's updates standing still), the battle after 180 s.
    /// <para>API 2 (lane B91): it also copies <c>widgets</c> and FFXU's own <c>encounters</c> (switched on in the copy)
    /// and checks in the field: both windows drawn (a picture), a click on widgets' button and a list row reach Lua,
    /// <c>H</c> (encounters' bound key) hides the counter, an edit of encounters' <c>main.lua</c> reloads it with the
    /// counter still hidden (<c>ffxu.store</c> kept), and <c>H</c> shows it with the edited title (the times go to
    /// the log). In the battle: an HP bar over a party member (a window that follows a battler; a picture), widgets'
    /// turn and damage events, and back in the field the counter's one battle. <c>--mods-battle-stay=S</c> leaves
    /// the battle after S seconds instead of waiting for its end (8,0,4), and stops there. Pictures go to
    /// <c>&lt;data&gt;/mods-shots</c>.</para>
    /// </summary>
    internal sealed class ModsSelfTest : MonoBehaviour
    {
        private const string Hello = "hello-ffxu", BattleLog = "battle-log", Widgets = "widgets", Counter = "encounters";
        private string _samples = "", _folder = "", _bundled = "", _shots = "";
        private Keyboard _keys;
        private Mouse _mouse;
        private bool _started, _finish;
        private double _lastProgress;
        private long _lastUpdate = -1;
        private string _step = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-mods") is not { Length: > 0 } samples) return;
            var test = new GameObject("Mods check").AddComponent<ModsSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._samples = Path.GetFullPath(samples);
            test._folder = Path.Combine(Paths.Data, "selftest-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-bundled-mods");
            test._shots = Path.Combine(Paths.Data, "mods-shots");
            try { test.Copy(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { test.Finish(false, "copying the samples: " + e.Message); return; }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-mod-stores");
        }

        private void OnDestroy()
        {
            if (_keys != null) { InputSystem.RemoveDevice(_keys); _keys = null; }
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
        }

        /// <summary>The samples, fresh, into the run's folder (the check edits them).</summary>
        private void Copy()
        {
            foreach (var dir in new[] { _folder, _bundled, _shots, Path.Combine(Paths.Data, "selftest-mod-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            foreach (var id in new[] { Hello, BattleLog, Widgets }) CopyMod(Path.Combine(_samples, id), Path.Combine(_folder, id));
            // FFXU's own counter, from the player's StreamingAssets, switched on in the copy (it ships off)
            string counter = Path.Combine(_bundled, Counter);
            CopyMod(Path.Combine(Application.streamingAssetsPath, "mods", Counter), counter);
            string toml = Path.Combine(counter, "mod.toml");
            string text = File.ReadAllText(toml);
            if (!text.Contains("enabled = false")) throw new IOException("the bundled counter's mod.toml lacks 'enabled = false'");
            File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
            Directory.CreateDirectory(_shots);
        }

        private static void CopyMod(string from, string to)
        {
            if (!Directory.Exists(from)) throw new IOException($"no mod folder {from}");
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from))
                if (!file.EndsWith(".meta", StringComparison.Ordinal)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        private static string Clock() => DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 4; i++) yield return null;
            Debug.Log($"ffx selftest mods: picture {name}: {file}");
        }

        private IEnumerator TapKey(Key key)
        {
            if (_keys == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>("FFXU virtual mods keyboard");
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(key));
            for (int i = 0; i < 3; i++) yield return null;
            InputSystem.QueueStateEvent(_keys, new KeyboardState());
            for (int i = 0; i < 3; i++) yield return null;
        }

        /// <summary>A left click on element <paramref name="index"/> of a window (row <paramref name="row"/> of a list),
        /// with the virtual mouse; false when it isn't drawn.</summary>
        private IEnumerator Click(ModRuntime mods, ModWindow w, int index, int row, bool[] done)
        {
            done[0] = false;
            if (_mouse == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual mods mouse");
                // events queued on a device in the frame it is added are lost
                for (int i = 0; i < 3; i++) yield return null;
            }
            _mouse.MakeCurrent();
            if (!mods.ScreenPoint(w, index, row, out var at)) yield break;
            _clickAt = at;
            for (int k = 3; k >= 0; k--)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = at + new Vector2(k * 10, 0), delta = new Vector2(-10, 0) });
                for (int i = 0; i < 2; i++) yield return null;
            }
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at }.WithButton(MouseButton.Left, true));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            for (int i = 0; i < 2; i++) yield return null;
            done[0] = true;
        }

        private Vector2 _clickAt;

        private static int LogIndex(ModRuntime mods, int from, string start)
        {
            for (int i = Math.Max(0, Math.Min(from, mods.Logs.Count)); i < mods.Logs.Count; i++)
                if (mods.Logs[i].StartsWith(start, StringComparison.Ordinal)) return i;
            return -1;
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        /// <summary>The stall rule: progress is the game's update moving on (or a step saying so).</summary>
        private bool Stalled(GameHost host, string step)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            long update = host.View.Current is { } now0 ? (long)now0.Update : -1;
            if (step != _step || update != _lastUpdate) { _step = step; _lastUpdate = update; _lastProgress = now; return false; }
            if (now - _lastProgress <= 5) return false;
            Finish(false, $"{step}: no progress for 5 s (update {update})");
            return true;
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && s.World.PlayerControl && !s.World.Battle && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            var game = host.Game;
            // 1. the save in free control, the two mods running
            while (!Settled(host))
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "the developer save never settled"); yield break; }
                yield return null;
            }
            var mods = ModRuntime.Instance;
            double since = Time.realtimeSinceStartupAsDouble;
            while (mods == null || !mods.On || mods.Host.Find(Hello) == null || mods.Host.Find(BattleLog) == null
                || mods.Host.Find(Widgets) == null || mods.Host.Find(Counter) == null)
            {
                if (Time.realtimeSinceStartupAsDouble - since > 5) { Finish(false, $"the mods never loaded (loader on: {mods?.On})"); yield break; }
                yield return null;
                mods = ModRuntime.Instance;
            }
            foreach (var m in mods.Host.Mods)
                if (!m.Running) { Finish(false, $"{m.Id} is not running: {m.Error}"); yield break; }
            if (!mods.Host.Find(Counter).Bundled) { Finish(false, "the counter did not load as a bundled mod"); yield break; }
            Debug.Log("ffx selftest mods: check ok: the samples and FFXU's own counter load and run");

            // 2. the panel follows the game across two updates
            var panels = new List<(long Update, string Text)>();
            while (panels.Count < 3)
            {
                if (Stalled(host, "the panel")) yield break;
                long update = mods.State.Update;
                string text = mods.PanelText(Hello);
                if (text != null && (panels.Count == 0 || panels[panels.Count - 1].Update != update)) panels.Add((update, text));
                yield return null;
            }
            string first = panels[0].Text, last = panels[2].Text;
            if (first == last) { Finish(false, "the panel did not change across two updates: " + Flat(last)); yield break; }
            if (!last.StartsWith("Hello FFXU\n", StringComparison.Ordinal) || !last.Contains("HP ") || !last.Contains("Speed x")
                || mods.State.MapName.Length == 0 || !last.Contains(mods.State.MapName) || !last.Contains("update " + panels[2].Update))
            { Finish(false, "the panel lacks the map, the party, the speed or the update: " + Flat(last)); yield break; }
            Debug.Log($"ffx selftest mods: check ok: the panel follows the game (updates {panels[0].Update}, {panels[1].Update}, {panels[2].Update}): {Flat(last)}");

            // 3. a live reload: edit the script on disk, see it within a second, the other mod untouched
            int reloads = mods.Reloads;
            var battleLog = mods.Host.Find(BattleLog);
            string script = Path.Combine(_folder, Hello, "main.lua");
            string source = File.ReadAllText(script);
            const string Before = "ffxu.ui.panel(title, now)", After = "ffxu.ui.panel(title .. \" (edited)\", now)";
            if (!source.Contains(Before)) { Finish(false, $"the sample's main.lua lacks '{Before}'"); yield break; }
            var clock = Stopwatch.StartNew();
            File.WriteAllText(script, source.Replace(Before, After));
            while (mods.PanelText(Hello) is not { } edited || !edited.StartsWith("Hello FFXU (edited)", StringComparison.Ordinal))
            {
                if (clock.Elapsed.TotalSeconds > 5) { Finish(false, $"the edit did not show within 5 s (reloads {mods.Reloads - reloads}, error '{mods.Host.Find(Hello)?.Error}')"); yield break; }
                yield return null;
            }
            double seconds = clock.Elapsed.TotalSeconds;
            if (seconds > 1) { Finish(false, $"the edit showed after {seconds:F2} s (over 1 s)"); yield break; }
            if (mods.Reloads - reloads != 1 || !ReferenceEquals(mods.Host.Find(BattleLog), battleLog) || mods.Host.Find(Hello).HandlerCount != 2)
            { Finish(false, $"the reload was not of hello-ffxu alone (reloads {mods.Reloads - reloads}, its handlers {mods.Host.Find(Hello).HandlerCount})"); yield break; }
            Debug.Log($"ffx selftest mods: check ok: the edit showed in the panel after {seconds:F2} s; battle-log not reloaded");

            // 3b. API 2 in the field: the windows, clicks, a bound key, a live edit that keeps ffxu.store
            string api2 = null;
            var api2Run = Api2Field(host, mods, r => api2 = r);
            while (api2Run.MoveNext()) yield return api2Run.Current;
            if (_finish || api2 == null) yield break;

            // 4. a battle: battle-log's start and end toasts
            var b = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
            if (b.Length != 3 || !int.TryParse(b[0], out int field) || !int.TryParse(b[1], out int group) || !int.TryParse(b[2], out int formation))
            { Finish(false, "--battle is not FIELD,GROUP,FORMATION"); yield break; }
            int toasts = mods.Toasts.Count;
            if (!game.RequestBattle(field, group, formation)) { Finish(false, "the battle was refused: " + game.LastError); yield break; }
            while (host.View.Current is not { World: { Battle: true } })
            {
                if (Stalled(host, "the battle starting")) yield break;
                yield return null;
            }
            string startToast = null;
            for (int frames = 0; startToast == null; frames++)
            {
                startToast = Find(mods.Toasts, toasts, "Battle 1 starts");
                if (startToast == null && frames > 30) { Finish(false, "no start toast from battle-log: " + string.Join(" | ", mods.Toasts)); yield break; }
                yield return null;
            }
            Debug.Log("ffx selftest mods: check ok: battle-log's start toast: " + startToast);
            int battleLogs = mods.Logs.Count;
            double battleStarted = Time.realtimeSinceStartupAsDouble;
            string follow = null;
            while (follow == null)
            {
                foreach (var w in mods.Host.Find(Widgets).OpenWindows)
                    if (w.Follow >= 0 && mods.DrawnTitle(Widgets, w.Id) != null) { follow = w.Id; break; }
                if (follow != null) break;
                if (Time.realtimeSinceStartupAsDouble - battleStarted > 30)
                { Finish(false, $"no window followed a party member within 30 s ({mods.Host.Find(Widgets).OpenWindows.Count} widgets windows)"); yield break; }
                yield return null;
            }
            for (int i = 0; i < 10; i++) yield return null;
            // the enemies' names come with the battle's view (until then a name reads "?"): wait for them, 10 s at most
            for (double namesBy = Time.realtimeSinceStartupAsDouble + 10; !EnemiesNamed(mods) && Time.realtimeSinceStartupAsDouble < namesBy;)
                yield return null;
            yield return Shot("battle");
            Debug.Log($"ffx selftest mods: check ok: widgets' window {follow} follows its battler; enemies shown to mods: {EnemyLine(mods)}");
            int stay = GameSettings.Int("mods-battle-stay", 0);
            double battleDeadline = Time.realtimeSinceStartupAsDouble + (stay > 0 ? stay : 180), nextTap = 0;
            string endToast = null;
            bool shotLater = false;
            int boosters = 0; // F2 and F4 once each: the snapshot's flags lag a tap, and a second tap turns them off again
            while (endToast == null)
            {
                var s = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > battleDeadline)
                {
                    if (stay <= 0) { Finish(false, "the battle did not end within 180 s"); yield break; }
                    string events = BattleEvents(mods, battleLogs);
                    if (events == null) yield break;
                    Finish(true, $"{api2}; in battle for {stay} s: window {follow} followed its battler, {events}");
                    yield break;
                }
                if (!shotLater && now - battleStarted > 12) { shotLater = true; yield return Shot("battle-later"); }
                if (Stalled(host, "the battle")) yield break;
                if (s != null && now >= nextTap)
                {
                    nextTap = now + .5;
                    // the game's own boosters (some battles refuse Auto battle), then Enter: the default command each
                    // turn, and the results
                    if (s.World.Battle && boosters == 0 && !s.Boosters.Powerup) { host.Tap(0x3c); boosters = 1; } // F2
                    else if (s.World.Battle && boosters <= 1 && !s.Boosters.AutoBattle) { host.Tap(0x3e); boosters = 2; } // F4
                    else { boosters = Math.Max(boosters, 2); host.TapUpdates(0x1c, 2); }
                }
                endToast = Find(mods.Toasts, toasts, "Battle 1 over in ");
                yield return null;
            }
            Debug.Log("ffx selftest mods: check ok: battle-log's end toast: " + endToast);
            string battleEvents = BattleEvents(mods, battleLogs);
            if (battleEvents == null) yield break;
            while (!Settled(host))
            {
                if (Stalled(host, "back in the field after the battle")) yield break;
                yield return null;
            }
            double back = Time.realtimeSinceStartupAsDouble;
            while (mods.Window(Counter, "counter") is not { } cw || cw.Count < 2 || cw.Items[0].Value != "1")
            {
                if (Time.realtimeSinceStartupAsDouble - back > 5)
                { Finish(false, $"the counter does not count the battle: {CounterLine(mods)}"); yield break; }
                yield return null;
            }
            // the self-test wins its battle (Auto battle, Enter each turn): battle_end must say so
            if (!CounterLine(mods).Contains("Won / fled / lost 1 / 0 / 0"))
            { Finish(false, $"the counter didn't count a win: {CounterLine(mods)}"); yield break; }
            // its gil: the results screen adds the battle's gil to the party's as it closes (Enter)
            for (double tap = 0; CounterLine(mods).Contains("Gil from battles 0,");)
            {
                if (Time.realtimeSinceStartupAsDouble - back > 30)
                { Finish(false, $"the counter didn't count the battle's gil: {CounterLine(mods)}"); yield break; }
                if (host.View.Current is { } r && r.Menus.BattleEnd.Open && Time.realtimeSinceStartupAsDouble >= tap)
                { tap = Time.realtimeSinceStartupAsDouble + .5; host.TapUpdates(0x1c, 2); }
                yield return null;
            }
            // close the results (Enter) and wait for the field; the game keeps updating meanwhile, so a time limit
            for (double tap = 0, closeBy = Time.realtimeSinceStartupAsDouble + 30;
                 !Settled(host) || host.View.Current is { Menus: { BattleEnd: { Open: true } } };)
            {
                if (Time.realtimeSinceStartupAsDouble > closeBy) { Finish(false, "the results screen never closed"); yield break; }
                if (host.View.Current is { Menus: { BattleEnd: { Open: true } } } && Time.realtimeSinceStartupAsDouble >= tap)
                { tap = Time.realtimeSinceStartupAsDouble + .5; host.TapUpdates(0x1c, 2); }
                yield return null;
            }
            for (int i = 0; i < 10; i++) yield return null;
            yield return Shot("field-after-battle");
            Debug.Log($"ffx selftest mods: check ok: after the battle the counter reads {CounterLine(mods)}; {battleEvents}");
            string summary = $"panel over updates {panels[0].Update}-{panels[2].Update}, edit shown in {seconds:F2} s, battle toasts '{startToast}' / '{endToast}'; {api2}; battle: window {follow}, {battleEvents}, counter {CounterLine(mods)}";

            // 5. the cost, if asked: in the field again
            int costSeconds = GameSettings.Int("mods-cost", 0);
            if (costSeconds > 0)
            {
                while (!Settled(host))
                {
                    if (Stalled(host, "back in the field")) yield break;
                    yield return null;
                }
                var lines = new List<string>();
                yield return Cost(costSeconds, lines);
                File.WriteAllLines(Path.Combine(Paths.Data, "mods-cost.txt"), lines);
                summary += "; cost in " + Path.Combine(Paths.Data, "mods-cost.txt");
            }
            Finish(true, summary);
        }

        /// <summary>API 2 in the field (step 3b); gives a summary, or finishes with a failure.</summary>
        private IEnumerator Api2Field(GameHost host, ModRuntime mods, Action<string> result)
        {
            // both windows drawn
            double since = Time.realtimeSinceStartupAsDouble;
            while (mods.DrawnTitle(Widgets, "all") == null || mods.DrawnTitle(Counter, "counter") != "Encounters")
            {
                if (Time.realtimeSinceStartupAsDouble - since > 5)
                { Finish(false, $"the windows are not drawn (widgets '{mods.DrawnTitle(Widgets, "all")}', counter '{mods.DrawnTitle(Counter, "counter")}', errors '{mods.Host.Find(Widgets).Error}' / '{mods.Host.Find(Counter).Error}')"); yield break; }
                yield return null;
            }
            for (int i = 0; i < 10; i++) yield return null;
            yield return Shot("field");
            Debug.Log($"ffx selftest mods: check ok: widgets' and the counter's windows are drawn ({mods.WindowsShown} shown)");

            // a click on widgets' button (element 8) and its list's second row (element 7)
            var all = mods.Window(Widgets, "all");
            var done = new bool[1];
            int logs = mods.Logs.Count;
            // a virtual click can be dropped on a busy shared desktop (the UI picks the button, no click event follows):
            // one that reached nothing is tried again, at most 3 times, and each retry is logged
            for (int attempt = 1; ; attempt++)
            {
                yield return Click(mods, all, 8, 0, done);
                if (!done[0]) { Finish(false, "widgets' button is not drawn"); yield break; }
                since = Time.realtimeSinceStartupAsDouble;
                while (LogIndex(mods, logs, "widgets: clicked") < 0 && Time.realtimeSinceStartupAsDouble - since <= 2) yield return null;
                if (LogIndex(mods, logs, "widgets: clicked") >= 0) break;
                string why = $"pointer over a window: {ModRuntime.PointerOverWindow}; at {_clickAt} of {Screen.width}x{Screen.height} the UI picks {mods.PickedAt(_clickAt)}; widgets: '{mods.Host.Find(Widgets)?.Error}'";
                if (attempt == 3) { Finish(false, $"the click on widgets' button never reached Lua in 3 tries ({why})"); yield break; }
                Debug.Log($"ffx selftest mods: click {attempt} on widgets' button reached nothing ({why}); again");
            }
            if (LogIndex(mods, logs, "widgets: clicked 1") < 0) { Finish(false, "widgets' button counted more than one click"); yield break; }
            for (int attempt = 1; ; attempt++)
            {
                yield return Click(mods, all, 7, 2, done);
                if (!done[0]) { Finish(false, "widgets' list is not drawn"); yield break; }
                since = Time.realtimeSinceStartupAsDouble;
                while ((LogIndex(mods, logs, "widgets: picked Classic look") < 0 || all.Items[7].Selected != 2)
                       && Time.realtimeSinceStartupAsDouble - since <= 2) yield return null;
                if (LogIndex(mods, logs, "widgets: picked Classic look") >= 0 && all.Items[7].Selected == 2) break;
                if (attempt == 3) { Finish(false, $"the list's row 2 was not picked in 3 tries (selected {all.Items[7].Selected})"); yield break; }
                Debug.Log($"ffx selftest mods: click {attempt} on widgets' list row 2 reached nothing; again");
            }
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(Screen.width * .5f, Screen.height * .5f) });
            for (int i = 0; i < 6; i++) yield return null;
            yield return Shot("field-clicked");
            if (all.Items[8].Text != "Clicked 1 times") { Finish(false, "the button's label did not change: " + all.Items[8].Text); yield break; }
            Debug.Log("ffx selftest mods: check ok: clicks reach Lua (button 'Clicked 1 times', list row 2 picked)");

            // H (the counter's bound key) hides it; an edit reloads it still hidden (ffxu.store kept); H shows the edit
            if (ModKeys.Holder(Key.H) is not { } holder || !holder.Contains("Encounter counter"))
            { Finish(false, $"H is not bound to the counter ({ModKeys.Holder(Key.H)})"); yield break; }
            yield return TapKey(Key.H);
            since = Time.realtimeSinceStartupAsDouble;
            while (mods.DrawnTitle(Counter, "counter") != null)
            {
                if (Time.realtimeSinceStartupAsDouble - since > 2) { Finish(false, "H did not hide the counter"); yield break; }
                yield return null;
            }
            Debug.Log($"ffx selftest mods: check ok: H hid the counter at {Clock()}");
            string script = Path.Combine(_bundled, Counter, "main.lua");
            string source = File.ReadAllText(script);
            const string Before = "local TITLE = \"Encounters\"", After = "local TITLE = \"Encounters (edited live)\"";
            if (!source.Contains(Before)) { Finish(false, $"the counter's main.lua lacks '{Before}'"); yield break; }
            int reloadLogs = mods.Logs.Count;
            var clock = Stopwatch.StartNew();
            File.WriteAllText(script, source.Replace(Before, After));
            string written = Clock();
            while (LogIndex(mods, reloadLogs, "encounters: encounter counter") < 0) // main.lua logs it as it starts
            {
                if (clock.Elapsed.TotalSeconds > 5) { Finish(false, $"the counter did not reload within 5 s (error '{mods.Host.Find(Counter)?.Error}')"); yield break; }
                yield return null;
            }
            double reloadSeconds = clock.Elapsed.TotalSeconds;
            string reloadedAt = Clock();
            for (int i = 0; i < 10; i++) yield return null;
            if (mods.DrawnTitle(Counter, "counter") != null) { Finish(false, "after the reload the counter shows again: ffxu.store was not kept"); yield break; }
            yield return TapKey(Key.H);
            since = Time.realtimeSinceStartupAsDouble;
            while (mods.DrawnTitle(Counter, "counter") != "Encounters (edited live)")
            {
                if (Time.realtimeSinceStartupAsDouble - since > 2) { Finish(false, $"H after the reload did not show the edited counter ('{mods.DrawnTitle(Counter, "counter")}')"); yield break; }
                yield return null;
            }
            string shownAt = Clock();
            for (int i = 0; i < 6; i++) yield return null;
            yield return Shot("field-edited");
            Debug.Log($"ffx selftest mods: check ok: live edit of encounters/main.lua written {written}, reloaded {reloadedAt} ({reloadSeconds:F2} s) still hidden (store kept), H showed 'Encounters (edited live)' {shownAt}");
            result($"clicks reach Lua, H hides/shows the counter, live edit reloaded in {reloadSeconds:F2} s with the store kept");
        }

        private string BattleEvents(ModRuntime mods, int from)
        {
            int turns = 0, damage = 0;
            for (int i = Math.Max(0, from); i < mods.Logs.Count; i++)
            {
                if (mods.Logs[i].StartsWith("widgets: turn: ", StringComparison.Ordinal)) turns++;
                else if (mods.Logs[i].StartsWith("widgets: damage ", StringComparison.Ordinal)) damage++;
            }
            if (turns == 0) { Finish(false, $"no turn event from widgets in the battle ({damage} damage events)"); return null; }
            return $"{turns} turn and {damage} damage events";
        }

        private static bool EnemiesNamed(ModRuntime mods)
        {
            foreach (var e in mods.State.Battlers) if (e.Enemy && (string.IsNullOrEmpty(e.Name) || e.Name == "?")) return false;
            return true;
        }

        private static string EnemyLine(ModRuntime mods)
        {
            var b = new System.Text.StringBuilder();
            foreach (var e in mods.State.Battlers)
                if (e.Enemy) b.Append(b.Length > 0 ? ", " : "").Append(e.Name).Append(e.Revealed ? $" {e.Hp}/{e.MaxHp}" : " (HP hidden)");
            return b.Length > 0 ? b.ToString() : "none";
        }

        private static string CounterLine(ModRuntime mods)
        {
            if (mods.Window(Counter, "counter") is not { } w) return "(no counter)";
            var b = new System.Text.StringBuilder();
            for (int i = 0; i < w.Count && i < 4; i++) b.Append(i > 0 ? ", " : "").Append(w.Items[i].Text).Append(' ').Append(w.Items[i].Value);
            return b.ToString();
        }

        private static string Find(List<string> toasts, int from, string start)
        {
            for (int i = Math.Max(0, Math.Min(from, toasts.Count)); i < toasts.Count; i++)
                if (toasts[i].StartsWith(start, StringComparison.Ordinal)) return toasts[i];
            // the list keeps the last 64: look at all of it if it rolled over
            foreach (var t in toasts) if (t.StartsWith(start, StringComparison.Ordinal)) return t;
            return null;
        }

        private static string Flat(string text) => text?.Replace('\n', '/') ?? "(none)";

        // ---- the cost: mods off and on, twice, the game running in the field ---------------------------------------

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(int seconds, List<string> lines)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            ProfilerRecorder gc = default;
            try { gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame"); }
            catch (ArgumentException) { }
            var timings = new FrameTiming[1];
            var mods = ModRuntime.Instance;
            try
            {
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    ModRuntime.ForceOff = !on;
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    if (on && (!mods.On || mods.Host.Find(Hello) is not { Running: true }))
                    { Finish(false, $"cost {name}: the mods are not running"); yield break; }
                    var gap = new List<double>(8192); var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var modMs = new List<double>(8192); var modBytes = new List<double>(8192); var gcBytes = new List<double>(8192);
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
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0) g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gpuMs.Add(g);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency);
                        if (mods.LastFrameBytes >= 0) modBytes.Add(mods.LastFrameBytes);
                        if (gc.Valid && gc.Count > 0) gcBytes.Add(gc.LastValue);
                    }
                    long gameUpdates = (GameHost.Instance.View.Current is { } c1 ? (long)c1.Update : 0) - firstUpdate;
                    string line = FormattableString.Invariant(
                        $"{name} (frames {gap.Count}, game updates {gameUpdates}): mods {Stat(modMs, "ms")}, mods alloc {Stat(modBytes, "B")} (thread counter), frame GC alloc {Stat(gcBytes, "B")}, mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    lines.Add(line);
                    Debug.Log("ffx selftest mods: cost " + line);
                }
            }
            finally
            {
                ModRuntime.ForceOff = false;
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                if (gc.Valid) gc.Dispose();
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
            return $"mean {(sum / values.Count).ToString(f, System.Globalization.CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} / p99 {p99.ToString(f, System.Globalization.CultureInfo.InvariantCulture)}";
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            ModRuntime.ForceOff = false;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-mods: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            Application.Quit(pass ? 0 : 1);
        }
    }
}
