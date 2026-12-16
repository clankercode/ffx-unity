// FFXU (lane B453, esc-menu-shell): pictures of every Esc menu page, at several window shapes and UI scales.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-esc-shell --devsave=7 --assume-focus --mods [--esc-shell-shots=DIR]
    /// [--esc-shell-sizes=WxH,...] [--esc-shell-tag=TAG]</c>: opens the Esc menu in the field and shoots each page (Home,
    /// Saves, Settings › Display, Settings › Mods, Special features, Rename characters, Mods, Quit) at the first size and
    /// 100%, then Home, Settings › Mods and Mods at every other size, at 150% and in the Classic look. Pictures go to DIR
    /// (under the data folder unless absolute) as <c>TAG-PAGE-WxH-SCALE.png</c>. Each page logs an
    /// <c>ffx esc-shell:</c> line with the shell's layout checks (<see cref="PauseView.ShellReport"/>); a failed check
    /// fails the run. A page the save can't open (no mod actions, no rename) is logged as skipped.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class EscShellSelfTest : MonoBehaviour
    {
        private string _dir = "esc-shell-shots", _tag = "shell";
        private readonly List<Vector2Int> _sizes = new();
        private readonly SelfTestProgress _stall = new("EscShell");
        private string _stage = "boot";
        private int _version;
        private bool _done;
        private int _shots, _skipped, _bad;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-esc-shell")) new GameObject("Esc shell check").AddComponent<EscShellSelfTest>();
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            string raw = GameSettings.Arg("esc-shell-shots") ?? "esc-shell-shots";
            _dir = Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
            Directory.CreateDirectory(_dir);
            _tag = GameSettings.Arg("esc-shell-tag") ?? "shell";
            foreach (var item in (GameSettings.Arg("esc-shell-sizes") ?? "1920x1080,2520x1080,1440x1080").Split(','))
            {
                var p = item.Split('x');
                if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h)) _sizes.Add(new Vector2Int(w, h));
            }
            if (_sizes.Count == 0) _sizes.Add(new Vector2Int(1920, 1080));
        }

        private void Step(string stage) { _stage = stage; _version++; }

        private IEnumerator Watch()
        {
            while (!_done)
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, _stage, _version, 30, _stage))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator Start()
        {
            StartCoroutine(Watch());
            Step("field");
            double deadline = Time.realtimeSinceStartupAsDouble + SelfTestProgress.BootStallSeconds;
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance; ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null && ui.Pause.Warm
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl && !s.World.Battle
                    && !s.World.MapLoading && !s.World.Fading && s.Menus.MainMask == 0)
                    break;
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "no field with the player's control"); yield break; }
                yield return null;
            }
            yield return new WaitForSeconds(1.5f);
            var pause = ui!.Pause;
            float savedScale = ui.ScaleSetting;
            bool savedClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            var first = _sizes[0];
            yield return Size(first);

            // every page at the first size, 100%
            ui.SetScale(1f);
            yield return Tour(host!, ui, first, "100", all: true);
            if (_done) yield break;
            // the other shapes, 150%, and Classic: the pages that show the shell's parts best
            for (int i = 1; i < _sizes.Count; i++)
            {
                yield return Size(_sizes[i]);
                yield return Tour(host!, ui, _sizes[i], "100", all: false);
                if (_done) yield break;
            }
            yield return Size(first);
            ui.SetScale(1.5f);
            yield return Tour(host!, ui, first, "150", all: false);
            if (_done) yield break;
            ui.SetScale(1f);
            FFXU.Runtime.Looks.LiveLook.Set(true, "esc-shell selftest");
            yield return new WaitForSeconds(0.5f);
            yield return Tour(host!, ui, first, "100-classic", all: false);
            FFXU.Runtime.Looks.LiveLook.Set(savedClassic, "esc-shell selftest restore");
            ui.SetScale(savedScale);
            Finish(_bad == 0, $"{_shots} pictures in {_dir}, {_skipped} page(s) skipped, {_bad} layout fault(s)");
        }

        private IEnumerator Size(Vector2Int size)
        {
            Step($"size {size.x}x{size.y}");
            Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
            double since = Time.realtimeSinceStartupAsDouble;
            bool asked = false;
            while (Screen.width != size.x || Screen.height != size.y)
            {
                double t = Time.realtimeSinceStartupAsDouble - since;
                if (!asked && t > 1)
                {
                    asked = true;
                    using var x = WindowX11.Open();
                    x?.ManagerResize(size.x, size.y);
                }
                if (t > 3) break;
                yield return null;
            }
            for (int i = 0; i < 10; i++) yield return null;
        }

        private IEnumerator Tour(GameHost host, Ui ui, Vector2Int size, string scale, bool all)
        {
            var pause = ui.Pause;
            // Home
            yield return Open(host, ui);
            if (_done) yield break;
            yield return Shot(pause, "home", size, scale);
            if (all)
            {
                // Saves
                pause.SelectHome(PauseView.HomeRow.Saves);
                yield return Settle();
                if (pause.Screen == "Saves") { yield return Shot(pause, "saves", size, scale, ui.OwnedSaves.ShellReport); pause.CloseSaves(); yield return Settle(); }
                else Skip("saves", pause.Screen);
                // Special features
                pause.SelectHome(PauseView.HomeRow.Features);
                yield return Settle();
                if (pause.Screen == "Features") { yield return Shot(pause, "features", size, scale); pause.BackForTest(); yield return Settle(); }
                else Skip("features", pause.Screen);
                // Rename characters
                pause.SelectHome(PauseView.HomeRow.Rename);
                yield return Settle();
                if (pause.Screen == "Rename") { yield return Shot(pause, "rename", size, scale, ui.CharacterRename.ShellReport); pause.CloseRename(); yield return Settle(); }
                else Skip("rename", pause.Screen);
                // Quit
                pause.SelectHome(PauseView.HomeRow.Quit);
                yield return Settle();
                if (pause.Screen == "Quit") { yield return Shot(pause, "quit", size, scale); pause.BackForTest(); yield return Settle(); }
                else Skip("quit", pause.Screen);
            }
            // Esc › Mods
            pause.SelectHome(PauseView.HomeRow.Mods);
            yield return Settle();
            if (pause.Screen == "Mods") { yield return Shot(pause, "mods", size, scale); pause.BackForTest(); yield return Settle(); }
            else Skip("mods", pause.Screen);
            // Settings › Display, Settings › Mods
            pause.SelectHome(PauseView.HomeRow.Settings);
            yield return Settle();
            if (pause.Screen == "Options")
            {
                if (all)
                {
                    pause.SetCategoryForTest(OptionsPanel.DisplayPage);
                    yield return Settle();
                    yield return Shot(pause, "settings-display", size, scale);
                }
                pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
                yield return Settle();
                yield return Shot(pause, "settings-mods", size, scale);
            }
            else Skip("settings", pause.Screen);
            pause.Resume();
            yield return Settle();
        }

        private IEnumerator Open(GameHost host, Ui ui)
        {
            Step("open");
            if (!ui.Pause.Blocking) ui.Pause.Open(host, host.Game!, false);
            for (int i = 0; i < 60 && !ui.Pause.Blocking; i++) yield return null;
            if (!ui.Pause.Blocking) { Finish(false, "the Esc menu didn't open"); yield break; }
            yield return new WaitForSeconds(0.8f);
        }

        private static IEnumerator Settle()
        {
            for (int i = 0; i < 6; i++) yield return null;
            yield return new WaitForSeconds(0.35f);
        }

        private void Skip(string page, string screen)
        {
            _skipped++;
            Debug.Log($"ffx esc-shell: {page} skipped (the menu shows '{screen}')");
        }

        private IEnumerator Shot(PauseView pause, string page, Vector2Int size, string scale, Func<string>? own = null)
        {
            Step($"shot {page}");
            yield return new WaitForEndOfFrame();
            var picture = ScreenCapture.CaptureScreenshotAsTexture();
            string file = Path.Combine(_dir, $"{_tag}-{page}-{Screen.width}x{Screen.height}-{scale}.png");
            File.WriteAllBytes(file, picture.EncodeToPNG());
            Destroy(picture);
            _shots++;
            // Saves and Rename hide the Esc menu's box and show their own panel: their own checks
            string report = own != null ? own() : ShellReport(pause);
            bool bad = report.Contains("FAULT", StringComparison.Ordinal);
            if (bad) _bad++;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx esc-shell: {0} {1}x{2} scale {3} -> {4} | {5}",
                page, Screen.width, Screen.height, scale, Path.GetFileName(file), report));
        }

        /// <summary>The shell's own layout checks (lane B453, <see cref="PauseView.ShellReport"/>).</summary>
        private static string ShellReport(PauseView pause) => pause.ShellReport();

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-esc-shell: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
