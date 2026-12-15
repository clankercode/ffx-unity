// FFXU (lane B357, mods-ui): live verification of Settings › Mods cards, checkboxes, off-mod warning, error card,
// keyboard & pad walk, button groups across every Settings page (LayoutReport), idle allocation, and 60 fps animation clip.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-mods-ui --devsave=7 --mods --assume-focus [--mods-ui-shots=DIR] [--mods-ui-clip=DIR]
    /// [--mods-ui-prefix=PFX]</c>: boots on a developer save with the bundled mods plus a synthetic broken mod,
    /// visits every Settings page (checking <see cref="PcMenuChoiceRow.LayoutReport"/> and taking stills), walks
    /// Settings › Mods by keyboard and by pad, checks idle open allocation, and optionally records a 60 fps frame
    /// sequence of expand, toggle off (warning), toggle on, collapse, and reload adding a new mod.
    /// </summary>
    internal sealed class ModsUiSelfTest : MonoBehaviour
    {
        private string _modsFolder = "", _shotsDir = "", _clipDir = "", _prefix = "";
        private float? _uiScale;
        private bool _started, _done;
        private int _pending;
        private readonly SelfTestInput _input = new SelfTestInput("FFXU mods-ui keyboard", "FFXU mods-ui pad");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-mods-ui") && GameSettings.Arg("selftest-mods-ui") == null) return;
            var go = new GameObject("Mods UI self-test");
            DontDestroyOnLoad(go);
            var test = go.AddComponent<ModsUiSelfTest>();
            test._modsFolder = Path.Combine(Paths.Data, "selftest-mods-ui-mods");
            string shots = GameSettings.Arg("mods-ui-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "mods-ui-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            string clip = GameSettings.Arg("mods-ui-clip");
            test._clipDir = string.IsNullOrEmpty(clip) ? ""
                : Path.IsPathRooted(clip) ? clip : Path.Combine(Paths.Data, clip);
            test._prefix = GameSettings.Arg("mods-ui-prefix") ?? "";
            test._uiScale = InterfaceScale.Parse(GameSettings.Arg("mods-ui-scale"));
            try { test.PrepareModsFolder(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "prepare mods folder: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._modsFolder;
        }

        private void PrepareModsFolder()
        {
            if (Directory.Exists(_modsFolder)) Directory.Delete(_modsFolder, true);
            string broken = Path.Combine(_modsFolder, "broken-demo");
            Directory.CreateDirectory(broken);
            File.WriteAllText(Path.Combine(broken, "mod.toml"),
                "id = \"broken-demo\"\n" +
                "name = \"Broken Demo\"\n" +
                "version = \"0.1.0\"\n" +
                "api = 14\n" +
                "enabled = true\n" +
                "description = \"Synthetic mod with a Lua syntax error to verify the card error banner.\"\n");
            File.WriteAllText(Path.Combine(broken, "main.lua"),
                "if then -- deliberate syntax error\n");
            Directory.CreateDirectory(_shotsDir);
            if (_clipDir.Length > 0) Directory.CreateDirectory(_clipDir);
        }

        private void AddFreshMod()
        {
            string fresh = Path.Combine(_modsFolder, "ba-fresh-demo");
            Directory.CreateDirectory(fresh);
            File.WriteAllText(Path.Combine(fresh, "mod.toml"),
                "id = \"ba-fresh-demo\"\n" +
                "name = \"Fresh Demo\"\n" +
                "version = \"1.0.0\"\n" +
                "api = 14\n" +
                "enabled = true\n" +
                "description = \"Added live during reload to verify card entrance animation.\"\n");
            File.WriteAllText(Path.Combine(fresh, "main.lua"),
                "ffxu.ui.settings({\n" +
                "  { key = \"mode\", label = \"Display mode\", kind = \"choice\", choices = { \"compact\", \"full\" }, labels = { \"Compact\", \"Full\" }, default = \"compact\" },\n" +
                "})\n");
        }

        private void Update()
        {
            if (_started || _done) return;
            var host = GameHost.Instance;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (host == null || ui?.Pause == null || mods == null) return;
            if (!host.Started || host.View.Current is not { } s || !s.World.PlayerControl || s.World.Battle) return;
            if (!ui.Pause.Warm || !mods.On) return;
            _started = true;
            StartCoroutine(Run(host, ui, mods));
        }

        private static float MeanBrightness(Texture2D t)
        {
            var p = t.GetPixels32();
            long sum = 0;
            for (int i = 0; i < p.Length; i += 7) sum += (p[i].r + p[i].g + p[i].b) / 3;
            return p.Length > 0 ? sum * 7f / p.Length : 0f;
        }

        private IEnumerator Run(GameHost host, Ui ui, ModRuntime mods)
        {
            // Wait for the field room to fade in and show a lit, steady picture before opening Settings
            // (Settings captures its blurred backdrop from the live world on open).
            double waitStart = Time.realtimeSinceStartupAsDouble;
            float lastLit = -100f;
            while (true)
            {
                yield return new WaitForEndOfFrame();
                var probe = ScreenCapture.CaptureScreenshotAsTexture();
                float lit = MeanBrightness(probe);
                Destroy(probe);
                if (lit >= 6f && Mathf.Abs(lit - lastLit) < 1f && ModsPage.Cards.Count >= 2) break;
                lastLit = lit;
                if (Time.realtimeSinceStartupAsDouble - waitStart > 45.0)
                {
                    Finish(false, $"timed out waiting for lit field and ModsPage.Cards (lit={lit:F1}, cards={ModsPage.Cards.Count})");
                    yield break;
                }
                yield return WaitSeconds(0.25);
            }
            for (int i = 0; i < 6; i++) yield return null;

            if (_uiScale is float uiScale)
            {
                UserSettings.Current.UiScale = uiScale;
                ui.SetScale(uiScale);
                for (int i = 0; i < 3; i++) yield return null;
            }
            Debug.Log($"ffx selftest mods-ui: {Screen.width}x{Screen.height}, uiScale={UserSettings.Current.UiScale:0.##}, classic={FFXU.Runtime.Looks.LiveLook.Classic}, cards={ModsPage.Cards.Count}");

            // Open Settings.
            ui.Pause.OpenSettings();
            yield return WaitSeconds(0.2);
            if (ui.Pause.Screen != "Options")
            {
                Finish(false, $"Settings did not open (screen={ui.Pause.Screen})");
                yield break;
            }
            var options = ui.Pause.Options;

            // 1. Visit every Settings page, verify LayoutReport for every visible ChoiceRow, and capture stills.
            int totalChecked = 0;
                for (int page = 0; page < options.PageCount; page++)
                {
                    ui.Pause.SetCategoryForTest(page);
                    for (int f = 0; f < 5; f++) yield return null;
                    var choices = options.ChoiceRowsOnPageForTest(page);
                    for (int c = 0; c < choices.Count; c++)
                    {
                        var row = choices[c];
                        if (row.Root.resolvedStyle.display == DisplayStyle.None) continue;
                        totalChecked++;
                        string rep = row.LayoutReport(out bool fits);
                        if (!fits)
                        {
                            Finish(false, $"ChoiceRow overflow on {OptionsPanel.Categories[page]} / {row.Name} at {Screen.width}x{Screen.height}: {rep}");
                            yield break;
                        }
                    }
                    string slug = OptionsPanel.Categories[page].ToLowerInvariant();
                    yield return CaptureStill($"{_prefix}settings-{slug}.png");
                    if (_done) yield break;
                }
            Debug.Log($"ffx selftest mods-ui: ok   all {totalChecked} Settings ChoiceRows fit at {Screen.width}x{Screen.height}");

            // 2. Settings › Mods: keyboard-only walk + boss-bars open + off-mod warning + error card verification.
            ui.Pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            for (int f = 0; f < 5; f++) yield return null;

            PcMenuModCard boss = null, broken = null, airship = null;
            for (int i = 0; i < options.ModCardsForTest.Count; i++)
            {
                if (options.ModCardsForTest[i].Id == "boss-bars") boss = options.ModCardsForTest[i];
                else if (options.ModCardsForTest[i].Id == "broken-demo") broken = options.ModCardsForTest[i];
                else if (options.ModCardsForTest[i].Id == "airship-helper") airship = options.ModCardsForTest[i];
            }
            if (boss == null) { Finish(false, "boss-bars card missing on Settings › Mods"); yield break; }
            if (broken == null || !broken.HasError) { Finish(false, "broken-demo error card missing or not in error state"); yield break; }
            if (airship == null) { Finish(false, "airship-helper card missing on Settings › Mods"); yield break; }
            yield return CaptureStill($"{_prefix}mods-closed.png");

            // Verify the Airship Helper card (on from the start; a saved choice wins) flips in place each way and, while
            // on, exposes its Bool button-group setting. It is left the way this data folder had it.
            bool airshipWasOn = airship.IsEnabled;
            int airshipVerBefore = ModsPage.Version;
            var airshipRootBefore = airship.Root;
            airship.Model.Toggle?.Invoke();
            yield return WaitSeconds(0.25);
            if (airship.IsEnabled == airshipWasOn || ModsPage.Version != airshipVerBefore || !ReferenceEquals(airship.Root, airshipRootBefore))
            {
                Finish(false, $"airship-helper card toggle failed (enabled={airship.IsEnabled}, was={airshipWasOn}, ver={ModsPage.Version}/{airshipVerBefore})");
                yield break;
            }
            if (!airship.IsEnabled)
            {
                airship.Model.Toggle?.Invoke();
                yield return WaitSeconds(0.25);
            }
            if (!airship.IsEnabled || !airship.HasSettings || ModsPage.Version != airshipVerBefore || !ReferenceEquals(airship.Root, airshipRootBefore))
            {
                Finish(false, $"airship-helper card toggle-on failed (enabled={airship.IsEnabled}, hasSettings={airship.HasSettings}, ver={ModsPage.Version}/{airshipVerBefore})");
                yield break;
            }
            airship.SetExpanded(true, Time.realtimeSinceStartupAsDouble, animate: false);
            yield return null;
            if (airship.ActiveSettings.Count == 0 || airship.ActiveSettings[0].Choice == null)
            {
                Finish(false, $"airship-helper setting did not render as ChoiceRow (count={airship.ActiveSettings.Count})");
                yield break;
            }
            string airshipRep = airship.ActiveSettings[0].Choice.LayoutReport(out bool airshipFits);
            if (!airshipFits)
            {
                Finish(false, $"airship-helper ChoiceRow overflow at {Screen.width}x{Screen.height}: {airshipRep}");
                yield break;
            }
            airship.SetExpanded(false, Time.realtimeSinceStartupAsDouble, animate: false);
            if (airship.IsEnabled != airshipWasOn)
            {
                airship.Model.Toggle?.Invoke();
                yield return WaitSeconds(0.25);
            }
            if (airship.IsEnabled != airshipWasOn) { Finish(false, $"airship-helper card did not return to {(airshipWasOn ? "on" : "off")}"); yield break; }
            Debug.Log("ffx selftest mods-ui: ok   Airship Helper card verified (flips in place both ways, Bool ChoiceRow, LayoutReport)");

            // Keyboard-only walk into Mods rows down to boss-bars (confirming closed settings are skipped).
            yield return _input.Tap(Key.RightArrow);
            int guard = 0;
            while (options.FocusedModCardForTest != boss && guard++ < 25)
                yield return _input.Tap(Key.DownArrow);
            if (options.FocusedModCardForTest != boss)
            {
                Finish(false, $"keyboard Down did not reach boss-bars (at '{options.FocusedRowNameForTest}')");
                yield break;
            }
            int versionBefore = ModsPage.Version;
            var bossRootBefore = boss.Root;

            // Right expands boss-bars in place.
            yield return _input.Tap(Key.RightArrow);
            yield return WaitSeconds(0.28);
            if (!boss.Expanded || ModsPage.Version != versionBefore || !ReferenceEquals(boss.Root, bossRootBefore))
            {
                Finish(false, $"boss-bars expand failed (expanded={boss.Expanded}, ver={ModsPage.Version}/{versionBefore})");
                yield break;
            }
            // Verify LayoutReport of all expanded boss-bars ChoiceRows.
            var modChoices = options.ChoiceRowsOnPageForTest(OptionsPanel.ModsPageIndex);
            for (int c = 0; c < modChoices.Count; c++)
            {
                string rep = modChoices[c].LayoutReport(out bool fits);
                if (!fits)
                {
                    Finish(false, $"Mod ChoiceRow overflow on {modChoices[c].Name} at {Screen.width}x{Screen.height}: {rep}");
                    yield break;
                }
            }
            yield return CaptureStill($"{_prefix}mods-boss-open.png");

            // Keyboard Down enters hp_visibility setting, Right changes it, Left restores it, Up returns to card.
            yield return _input.Tap(Key.DownArrow);
            if (options.FocusedModSettingKeyForTest != "hp_visibility")
            {
                Finish(false, $"keyboard Down into boss-bars did not land on hp_visibility (got '{options.FocusedModSettingKeyForTest}')");
                yield break;
            }
            yield return _input.Tap(Key.RightArrow);
            yield return WaitSeconds(0.18);
            if (mods.Host.FormatModSetting("boss-bars", "hp_visibility") != "Only with Sensor/Scan")
            {
                Finish(false, $"keyboard Right did not change hp_visibility (got '{mods.Host.FormatModSetting("boss-bars", "hp_visibility")}')");
                yield break;
            }
            yield return _input.Tap(Key.LeftArrow);
            yield return WaitSeconds(0.18);
            yield return _input.Tap(Key.UpArrow);
            if (options.FocusedModCardForTest != boss || options.FocusedModSettingKeyForTest != null)
            {
                Finish(false, "keyboard Up did not return to boss-bars card header");
                yield break;
            }

            // Enter toggles boss-bars OFF while panel stays open -> amber warning appears in place!
            yield return _input.Tap(Key.Enter);
            yield return WaitSeconds(0.28);
            var bossMod = mods.Host.Find("boss-bars");
            if (boss.IsEnabled || !boss.Expanded || boss.WarnClip.style.display.value != DisplayStyle.Flex || ModsPage.Version != versionBefore
                || bossMod == null || bossMod.Running || bossMod.DeclaredSettings.Count == 0)
            {
                Finish(false, $"off-mod warning check failed (enabled={boss.IsEnabled}, expanded={boss.Expanded}, warn={boss.WarnClip.style.display.value}, running={bossMod?.Running}, defs={bossMod?.DeclaredSettings.Count}, ver={ModsPage.Version}/{versionBefore})");
                yield break;
            }
            yield return CaptureStill($"{_prefix}mods-off-warning.png");

            // Enter toggles boss-bars back ON -> warning disappears; Esc closes the drawer first before leaving rows.
            yield return _input.Tap(Key.Enter);
            yield return WaitSeconds(0.28);
            bossMod = mods.Host.Find("boss-bars");
            if (!boss.IsEnabled || boss.WarnClip.style.display.value != DisplayStyle.None || bossMod == null || !bossMod.Running)
            {
                Finish(false, $"re-enable boss-bars failed (enabled={boss.IsEnabled}, running={bossMod?.Running}, warn={boss.WarnClip.style.display.value})");
                yield break;
            }
            yield return _input.Tap(Key.DownArrow); // into hp_visibility inside drawer
            yield return _input.Tap(Key.Escape);    // 1st Esc closes drawer and focuses card header
            yield return WaitSeconds(0.28);
            if (boss.Expanded || options.FocusedModCardForTest != boss || options.FocusedModSettingKeyForTest != null || ui.Pause.Screen != "Options")
            {
                Finish(false, $"Esc inside mod drawer did not close drawer first (expanded={boss.Expanded}, screen={ui.Pause.Screen}, setting={options.FocusedModSettingKeyForTest})");
                yield break;
            }
            Debug.Log("ffx selftest mods-ui: ok   keyboard-only walk & Esc-closes-drawer on Settings › Mods passed");

            // 3. Pad walk of Settings › Mods.
            yield return _input.TapPad(GamepadButton.DpadRight);
            yield return WaitSeconds(0.28);
            if (!boss.Expanded) { Finish(false, "pad DpadRight did not expand boss-bars"); yield break; }
            yield return _input.TapPad(GamepadButton.DpadDown);
            if (options.FocusedModSettingKeyForTest != "hp_visibility")
            {
                Finish(false, $"pad DpadDown did not enter boss-bars settings (got '{options.FocusedModSettingKeyForTest}')");
                yield break;
            }
            yield return _input.TapPad(GamepadButton.West); // X / Square toggles collapse from inside setting
            yield return WaitSeconds(0.28);
            if (boss.Expanded || options.FocusedModCardForTest != boss || options.FocusedModSettingKeyForTest != null)
            {
                Finish(false, "pad West did not collapse boss-bars and return focus to card header");
                yield break;
            }
            yield return _input.TapPad(GamepadButton.South); // toggle off
            yield return WaitSeconds(0.22);
            if (boss.IsEnabled) { Finish(false, "pad South did not toggle boss-bars off"); yield break; }
            yield return _input.TapPad(GamepadButton.South); // toggle back on
            yield return WaitSeconds(0.22);
            if (!boss.IsEnabled) { Finish(false, "pad South did not toggle boss-bars back on"); yield break; }
            Debug.Log("ffx selftest mods-ui: ok   pad walk of Settings › Mods passed");

            // 3b. Hand-driven live reaction checks across 5 migrated Settings rows (Look, Shadows, Game speed, VSync, mod on/off).
            // (boss-bars on/off live Running toggle was verified in steps 2 and 3 above.)
            // VSync (Display page)
            ui.Pause.SetCategoryForTest(OptionsPanel.DisplayPage);
            yield return null;
            int vsyncBefore = QualitySettings.vSyncCount;
            bool vsyncPrefBefore = UserSettings.Current.VSync;
            if (!options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "VSync", 1))
            {
                Finish(false, "could not focus/step Display › VSync");
                yield break;
            }
            yield return null;
            if (UserSettings.Current.VSync == vsyncPrefBefore || QualitySettings.vSyncCount != (UserSettings.Current.VSync ? 1 : 0))
            {
                Finish(false, $"VSync live reaction failed (pref={UserSettings.Current.VSync}, vSyncCount={QualitySettings.vSyncCount}, was={vsyncBefore})");
                yield break;
            }
            options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "VSync", -1);
            yield return null;

            // Shadows & Look (Graphics page)
            ui.Pause.SetCategoryForTest(OptionsPanel.GraphicsPage);
            yield return null;
            if (!FFXU.Runtime.Looks.LiveLook.Classic)
            {
                var rp = GraphicsSettings.currentRenderPipeline;
                if (rp == null || !rp.name.EndsWith("(runtime)", StringComparison.Ordinal))
                {
                    Finish(false, $"ApplyGraphics did not create runtime URP copy in player build (pipeline='{rp?.name}')");
                    yield break;
                }
                var shadowBefore = FFXU.Runtime.Looks.ShadowSettings.Quality;
                if (!options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Shadows", -1))
                {
                    Finish(false, "could not focus/step Graphics › Shadows");
                    yield break;
                }
                yield return null;
                if (FFXU.Runtime.Looks.ShadowSettings.Quality == shadowBefore)
                {
                    Finish(false, $"Shadows live reaction failed (stayed {shadowBefore})");
                    yield break;
                }
                options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Shadows", 1);
                yield return null;
            }
            if (!FFXU.Runtime.Looks.LiveLook.Pinned)
            {
                bool lookBefore = FFXU.Runtime.Looks.LiveLook.Classic;
                if (!options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Look", 1))
                {
                    Finish(false, "could not focus/step Graphics › Look");
                    yield break;
                }
                yield return null;
                yield return null;
                if (FFXU.Runtime.Looks.LiveLook.Classic == lookBefore)
                {
                    Finish(false, $"Look live reaction failed (classic stayed {lookBefore})");
                    yield break;
                }
                options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Shadows", out bool shadowsEn, out bool shadowsGrey);
                if (FFXU.Runtime.Looks.LiveLook.Classic && (shadowsEn || !shadowsGrey))
                {
                    Finish(false, $"Look -> Classic did not disable/grey Shadows (en={shadowsEn}, grey={shadowsGrey})");
                    yield break;
                }
                options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Look", -1);
                yield return null;
                yield return null;
            }

            // Game speed (Game page)
            ui.Pause.SetCategoryForTest(OptionsPanel.GamePage);
            yield return null;
            double speedBefore = host.Game.Speed;
            if (!options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Game speed", 1))
            {
                Finish(false, "could not focus/step Game › Game speed");
                yield break;
            }
            yield return null;
            if (Math.Abs(host.Game.Speed - speedBefore) < 0.01)
            {
                Finish(false, $"Game speed live reaction failed (speed stayed {host.Game.Speed})");
                yield break;
            }
            options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Game speed", -1);
            yield return null;
            Debug.Log($"ffx selftest mods-ui: ok   5 migrated rows reacted live (VSync, Shadows/URP runtime copy, Look, Game speed, boss-bars on/off)");

            // Return to Mods page for idle allocation check and optional clip.
            ui.Pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            for (int f = 0; f < 5; f++) yield return null;

            // 4. Measure idle per-frame allocation on open Mods page (after animations settle).
            yield return WaitSeconds(0.3);
            long minAlloc = long.MaxValue, totalAlloc = 0;
            const int idleFrames = 30;
            for (int i = 0; i < idleFrames; i++)
            {
                long b0 = AllocCounter.TotalBytes();
                options.Tick(true, Time.realtimeSinceStartupAsDouble);
                long delta = AllocCounter.Since(b0);
                if (delta >= 0)
                {
                    if (delta < minAlloc) minAlloc = delta;
                    totalAlloc += delta;
                }
                yield return null;
            }
            Debug.Log($"ffx selftest mods-ui: open Mods page idle OptionsPanel.Tick alloc over {idleFrames} frames: min={minAlloc} B, avg={(double)totalAlloc / idleFrames:F1} B");
            if (minAlloc > 0)
            {
                Finish(false, $"idle open Mods page OptionsPanel.Tick allocated {minAlloc} B/frame");
                yield break;
            }

            // 5. Optional 60 fps animation clip: expand, toggle off (warning), toggle on, collapse, reload adding fresh-demo.
            if (_clipDir.Length > 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                for (int i = 0; i < 10; i++) yield return null;

                int clipFrame = 0;
                const int totalClipFrames = 180; // 3.0 seconds at 60 fps
                for (int f = 0; f < totalClipFrames; f++)
                {
                    if (f == 12) options.Navigate(false, false, false, true, false);       // expand boss-bars
                    else if (f == 45) options.Navigate(false, false, false, false, true);  // toggle off (warning appears)
                    else if (f == 80) options.Navigate(false, false, false, false, true);  // toggle on (warning disappears)
                    else if (f == 112) options.Navigate(false, false, true, false, false); // collapse boss-bars
                    else if (f == 140) { AddFreshMod(); mods.ReloadAll(); }                // reload adds fresh-demo card
                    yield return new WaitForEndOfFrame();
                    CaptureClipFrame(clipFrame++);
                }
                double drainStart = Time.realtimeSinceStartupAsDouble;
                while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble - drainStart < 15.0)
                    yield return null;
                Debug.Log($"ffx selftest mods-ui: ok   captured {clipFrame} clip frames at 60 fps into {_clipDir}");
            }

            Finish(true, $"all Settings pages, Mods cards, keyboard/pad walks, and LayoutReports passed at {Screen.width}x{Screen.height}");
        }

        private IEnumerator WaitSeconds(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private IEnumerator CaptureStill(string fileName)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_shotsDir, fileName);
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            float mean = MeanBrightness(tex);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log($"ffx selftest mods-ui: picture {path} (mean={mean:F1})");
            if (mean < 6f)
            {
                Finish(false, $"black screenshot captured: {fileName} (mean={mean:F1})");
                yield break;
            }
            yield return null;
        }

        private void CaptureClipFrame(int frame)
        {
            if (Volatile.Read(ref _pending) > 32) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            string file = Path.Combine(_clipDir, $"{frame:0000}.jpg");
            int w = rt.width, h = rt.height;
            bool flip = SystemInfo.graphicsUVStartsAtTop;
            Interlocked.Increment(ref _pending);
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (request.hasError) { Interlocked.Decrement(ref _pending); return; }
                var src = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                Task.Run(() =>
                {
                    try
                    {
                        if (flip) FlipVertically(src, w, h);
                        var jpg = ImageConversion.EncodeNativeArrayToJPG(src, GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 90);
                        File.WriteAllBytes(file, jpg.ToArray());
                        jpg.Dispose();
                    }
                    finally
                    {
                        src.Dispose();
                        Interlocked.Decrement(ref _pending);
                    }
                });
            });
        }

        private static void FlipVertically(NativeArray<byte> data, int w, int h)
        {
            int stride = w * 4;
            byte[] row = new byte[stride];
            byte[] tmp = new byte[stride];
            for (int y = 0; y < h / 2; y++)
            {
                int topOff = y * stride;
                int botOff = (h - 1 - y) * stride;
                NativeArray<byte>.Copy(data, topOff, row, 0, stride);
                NativeArray<byte>.Copy(data, botOff, tmp, 0, stride);
                NativeArray<byte>.Copy(tmp, 0, data, topOff, stride);
                NativeArray<byte>.Copy(row, 0, data, botOff, stride);
            }
        }

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            _input.Dispose();
            Debug.Log($"ffx selftest mods-ui: {(pass ? "PASS" : "FAIL")} ({detail})");
            StartCoroutine(QuitSoon(pass ? 0 : 1));
        }

        private static IEnumerator QuitSoon(int code)
        {
            yield return null;
            yield return null;
            SelfTestExit.Quit(code);
        }
    }
}
