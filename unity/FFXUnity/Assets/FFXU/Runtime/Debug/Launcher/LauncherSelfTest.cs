// FFXU (lane B44, debug-launcher): the launcher's and the test helper's player check.
#nullable enable
using System.Collections;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-debug-launcher --devsave=7 --assume-focus [--launcher-cloisters=besaid,macalania]
    /// [--cloister-warp-pack=besaid:PATH] [--launcher-shots=DIR]</c>. Once the field has the player's control: <c>~</c> on a
    /// virtual keyboard must open the launcher, with the game getting none of it (a picture: <c>launcher.png</c>); a second
    /// <c>~</c> must close it and a third open it again. Its Test helper entry opens the helper, and on its Cloisters tab
    /// (a picture: <c>helper-cloisters.png</c>) each cloister listed runs Warp + skip (with Destruction Sphere), which
    /// checks the game's bits (room left, story at the trial's done value, the Anima bit set and no other). Every step fails
    /// after about 5 s without progress (the warp's own stall rule: no game update or no walking progress for 5 s); the whole
    /// run after <c>--selftest-timeout</c> (420 s).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class LauncherSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5;
        private Keyboard? _keys;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-debug-launcher")) new GameObject("Debug launcher check").AddComponent<LauncherSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest debug-launcher: {what}");

        private void Press(params Key[] keys)
        {
            if (_keys == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>();
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator Tap(Key key)
        {
            Press(key);
            for (int i = 0; i < 3; i++) yield return null;
            Press();
            for (int i = 0; i < 3; i++) yield return null;
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && Ui.Instance is { Pause: { Warm: true } };

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 10; i++) yield return null;
            string file = Path.Combine(dir, name);
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 3; i++) yield return null;
            Say($"picture {file}");
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the field with the player's control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (Ready()) { if (readySince < 0) readySince = now; } else readySince = -1;
                if (readySince >= 0 && now - readySince > 1.5) break;
                yield return null;
            }
            var host = GameHost.Instance!;
            string? shots = GameSettings.Arg("launcher-shots") is { Length: > 0 } d ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            if (DebugLauncher.Instance is not { } launcher) { Finish(false, "the launcher isn't installed (not a dev build?)"); yield break; }
            if (TestHelper.Instance is not { } helper) { Finish(false, "the test helper isn't installed"); yield break; }

            // ~ opens the launcher; the game gets none of it
            Say($"in the field (map {host.View.Current!.World.Map}); pressing ~");
            yield return Tap(Key.Backquote);
            double began = Time.realtimeSinceStartupAsDouble;
            while (!launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "~ did not open the launcher"); yield break; }
                yield return null;
            }
            if (!host.Captured) { Finish(false, "the launcher is open but the game still gets the player's input"); yield break; }
            if (!GameInput.OwnKey(Key.Backquote)) { Finish(false, "~ is not withheld from the game"); yield break; }
            Say($"ok   ~ opened the launcher ({launcher.RowCount} entries; input held: {host.Captured})");
            for (int i = 0; i < launcher.RowCount; i++) Say($"     {launcher.RowName(i)}: {launcher.RowLine(i)}");
            foreach (var id in new[] { "developer", "operations", "room-map", "fps-hud", "frame-times", "test-helper" })
                if (LauncherEntries.Find(id) == null) { Finish(false, $"the launcher has no '{id}' entry"); yield break; }
            yield return Shot(shots, "launcher.png");
            yield return Tap(Key.Backquote);
            began = Time.realtimeSinceStartupAsDouble;
            while (launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "a second ~ did not close the launcher"); yield break; }
                yield return null;
            }
            began = Time.realtimeSinceStartupAsDouble;
            while (DebugLauncher.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "the launcher kept the input after closing"); yield break; }
                yield return null;
            }
            Say("ok   a second ~ closed it and the input went back to the game");
            yield return Tap(Key.Backquote);
            began = Time.realtimeSinceStartupAsDouble;
            while (!launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "a third ~ did not open the launcher"); yield break; }
                yield return null;
            }

            // its Test helper entry opens the helper on the Cloisters tab
            if (!launcher.Choose("test-helper")) { Finish(false, "no Test helper entry"); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            while (!helper.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "the Test helper entry did not open the helper"); yield break; }
                yield return null;
            }
            if (launcher.IsOpen) { Finish(false, "the launcher stayed open under the helper"); yield break; }
            if (!helper.SelectTab(CloisterTab.Name)) { Finish(false, "the helper has no Cloisters tab"); yield break; }
            Say("ok   the Test helper opened on its Cloisters tab");
            for (int i = 0; i < helper.CurrentRows.Count; i++)
                Say($"     {helper.CurrentRows[i].Text}{(helper.CurrentRows[i].Value.Length > 0 ? "  ·  " + helper.CurrentRows[i].Value : "")}");
            yield return Shot(shots, "helper-cloisters.png");

            var tab = (CloisterTab)FindTab();
            string list = GameSettings.Arg("launcher-cloisters") ?? "besaid,macalania";
            int passed = 0;
            foreach (var raw in list.Split(','))
            {
                string item = raw.Trim();
                bool noSphere = item.EndsWith(":no-sphere", System.StringComparison.OrdinalIgnoreCase);
                string siteName = noSphere ? item.Substring(0, item.Length - ":no-sphere".Length) : item;
                var site = CloisterSite.Find(siteName);
                if (site == null) { Finish(false, $"no cloister called '{raw}'"); yield break; }
                tab.Choose(site);
                int before = CloisterWarp.Finished;
                string row = noSphere ? "Warp + skip (no Destruction Sphere)" : "Warp + skip (with Destruction Sphere)";
                if (!helper.ChooseRow(row)) { Finish(false, $"no '{row}' row"); yield break; }
                if (!helper.Busy && CloisterWarp.Finished == before) { Finish(false, $"{site.Name}: the warp did not start"); yield break; }
                Say($"{site.Name}: {row} via {site.Source()}");
                while (CloisterWarp.Finished == before)
                {
                    if (Time.realtimeSinceStartupAsDouble > deadline) { helper.Cancel(); Finish(false, $"{site.Name}: the run's time ran out"); yield break; }
                    yield return null;
                }
                if (site.Source() == "no way yet")
                {
                    // no pack given or kept and no developer save on the way (Besaid without --cloister-warp-pack): the
                    // warp must refuse at once, with a red line in the helper and the reason in the log
                    bool red = helper.Lines.Count > 0 && helper.Lines[helper.Lines.Count - 1].Level == TestHelper.Level.Error;
                    if (CloisterWarp.LastOk || !red || !CloisterWarp.LastResult.Contains("no pack is kept"))
                    { Finish(false, $"{site.Name}: with no way there the warp should refuse with a red line ({CloisterWarp.LastResult})"); yield break; }
                    Say($"ok   {site.Name}: no pack, refused with a red line: {CloisterWarp.LastResult}");
                    passed++;
                    continue;
                }
                if (!CloisterWarp.LastOk) { Finish(false, CloisterWarp.LastResult); yield break; }
                Say($"ok   {CloisterWarp.LastResult}");
                passed++;
                yield return Shot(shots, $"after-{site.Name.ToLowerInvariant()}.png");
                // the room after a cloister may play its own scene (Besaid's: the Valefor movie); the next warp starts from
                // there, as a tester's would: a developer save loads at any point, a pack waits for a moment that allows a load
                double held = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - held < 2) yield return null;
            }
            Finish(true, $"launcher on ~ and the helper's Cloisters tab; {passed} cloister(s) checked: {list}");
        }

        private static TestHelperTab FindTab()
        {
            foreach (var t in TestHelperTabs.Tabs) if (t.Title == CloisterTab.Name) return t;
            throw new System.InvalidOperationException("no Cloisters tab");
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log($"ffx selftest debug-launcher PASS: {detail}");
            else Debug.LogError($"ffx selftest debug-launcher FAIL: {detail}");
#if !UNITY_EDITOR
            Application.Quit(pass ? 0 : 1);
#endif
        }
    }
}
