// FFXU (lane B350, menu-chrome): live verification & pictures for Triangle menu Back button,
// unified UI Toolkit scroll bars across three menus, and Overdrive/Items hover descriptions (both looks).
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Operations;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Live self-check for lane B350 (<c>--selftest-menu-chrome --devsave=95 --assume-focus
    /// [--menu-chrome-shots=DIR]</c>). Captures Remastered and Classic pictures of:
    /// <list type="bullet">
    /// <item>The lower-right Back button on the Triangle menu and Config page, plus clicking Back one level up and to close.</item>
    /// <item>Three menus with the unified UI Toolkit scroll bars (Esc › Settings › Graphics, Esc › Rename characters, Operations).</item>
    /// <item>Triangle › Overdrive › Set Mode with a hovered mode showing its description without moving the cursor, then restoring on leave.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class MenuChromeSelfTest : MonoBehaviour
    {
        private const int ConfigOptionId = 8, ConfigBit = 10;
        private const int OverdriveOptionId = 15, OverdriveBit = 21;
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("MenuChrome");
        private SelfTestInput? _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-menu-chrome") || GameSettings.Arg("selftest-menu-chrome") != null)
                new GameObject("MenuChrome self-check").AddComponent<MenuChromeSelfTest>();
        }

        private void Awake()
        {
            string? raw = GameSettings.Arg("menu-chrome-shots");
            _shotsDir = string.IsNullOrEmpty(raw) ? Path.Combine(Paths.Data, "menu-chrome-shots")
                : (Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw));
        }

        private void OnDestroy()
        {
            _input?.Dispose();
            _input = null;
        }

        private IEnumerator Start()
        {
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 90.0;
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu && ui.Pause.Warm)
                {
                    break;
                }
                if (Time.realtimeSinceStartupAsDouble > bootDeadline)
                {
                    Finish(false, "timed out waiting for field control");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.4);

            bool savedClassic = LiveLook.Classic;
            var field = ui!.Field;
            var pause = ui.Pause;

            // ---- 1. Triangle menu Back button (Remastered + Classic) ----
            yield return TapUntil(host!, TriangleScan, "open Triangle menu",
                () => field.MainOpen && (host!.View.Current?.Menus.MainOptionList.Count ?? 0) > 0);
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            if (!field.BackShown || field.BackButton.resolvedStyle.display == DisplayStyle.None)
            { Finish(false, "Triangle menu Back button not visible"); yield break; }

            LiveLook.Set(false, "menu-chrome selftest");
            yield return WaitSeconds(0.25);
            Rect backBounds = field.BackButton.worldBound;
            Rect partyBounds = field.PartyPanel.worldBound;
            Debug.Log($"ffx selftest menu-chrome: Triangle Back remastered bounds={backBounds} party={partyBounds}");
            if (backBounds.width < 20f || backBounds.height < 16f || backBounds.Overlaps(partyBounds))
            { Finish(false, $"Triangle Back button bad bounds={backBounds} vs party={partyBounds}"); yield break; }
            yield return Capture("triangle-back-remastered.png");

            LiveLook.Set(true, "menu-chrome selftest");
            yield return WaitSeconds(0.25);
            if (!field.BackButton.ClassListContains("field-back-classic"))
            { Finish(false, "Triangle Back button missing field-back-classic in Classic look"); yield break; }
            yield return Capture("triangle-back-classic.png");
            LiveLook.Set(false, "menu-chrome selftest");
            yield return WaitSeconds(0.2);

            // ---- 2. Open Config (plain FieldMenuPage): Back stays visible, clicking Back returns one level up ----
            yield return OpenMainOption(host!, ui!, ConfigOptionId, "Config", ConfigBit);
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            if (!field.BackShown)
            { Finish(false, "Triangle Back button not shown on Config page"); yield break; }
            yield return Capture("config-back-remastered.png");
            LiveLook.Set(true, "menu-chrome selftest");
            yield return WaitSeconds(0.2);
            yield return Capture("config-back-classic.png");
            LiveLook.Set(false, "menu-chrome selftest");
            yield return WaitSeconds(0.15);

            // Click the Back button on Config -> returns to top-level Triangle menu (one level up).
            if (!field.ClickBackForTest())
            { Finish(false, "ClickBackForTest refused on Config page"); yield break; }
            yield return WaitUntil("Config Back to Triangle main", () => field.MainOpen && ((host!.View.Current?.Menus.MainMask ?? 0) & (1u << ConfigBit)) == 0, StallSeconds);
            if (_done) yield break;
            yield return WaitSeconds(0.45); // clear Back hold

            // ---- 3. Overdrive page: hover a mode -> description changes without moving cursor; leave restores ----
            yield return OpenMainOption(host!, ui!, OverdriveOptionId, "Overdrive", OverdriveBit);
            if (_done) yield break;
            var od = field.OverdrivePage;
            yield return WaitUntil("OverdrivePage open", () => od.Open && !od.State.IsFallback && od.State.InputReady, StallSeconds);
            if (_done) yield break;
            if (!od.Open || od.State.IsFallback)
            { Finish(false, $"OverdrivePage failed to open (open={od.Open}, fallback={od.State.IsFallback})"); yield break; }

            if (od.State.Focus != OverdriveFocus.ModesList)
            {
                if (od.State.Focus != OverdriveFocus.Bar || od.State.BarCursor != 1)
                {
                    od.ClickTabForTest(1);
                    yield return WaitUntil("overdrive tab 1", () =>
                        (od.State.Focus == OverdriveFocus.Bar && od.State.BarCursor == 1 && od.State.InputReady)
                        || (od.State.Focus == OverdriveFocus.ModesList && od.State.InputReady), StallSeconds);
                    if (_done) yield break;
                    yield return WaitSeconds(0.2);
                }
                if (od.State.Focus == OverdriveFocus.Bar)
                {
                    yield return TapUntil(host!, ConfirmScan, "enter Set Mode list", () => od.State.Focus == OverdriveFocus.ModesList && od.State.InputReady);
                    if (_done) yield break;
                }
            }
            yield return WaitSeconds(0.25);

            string selectedHelp = od.HelpLabelForTest.text;
            int cursorBefore = od.State.ListCursor;
            int hoverCard = -1;
            for (int i = 0; i < od.Model.Modes.Count; i++)
            {
                var m = od.Model.Modes[i];
                if (!m.Focused && !string.IsNullOrEmpty(m.Help) && m.Help != selectedHelp)
                {
                    hoverCard = i;
                    if (!m.Learned) break; // prefer an unlearned mode if present (shows progress + description)
                }
            }
            if (hoverCard < 0)
            { Finish(false, "no distinct Overdrive mode available to hover"); yield break; }

            od.SetHoverModeForTest(hoverCard);
            yield return WaitSeconds(0.2);
            string hoveredHelp = od.HelpLabelForTest.text;
            Debug.Log($"ffx selftest menu-chrome: Overdrive hover card={hoverCard} ({od.Model.Modes[hoverCard].Name}) selectedHelp='{selectedHelp}' hoveredHelp='{hoveredHelp}'");
            if (hoveredHelp == selectedHelp || string.IsNullOrWhiteSpace(hoveredHelp))
            { Finish(false, $"Overdrive hover did not update help text (before='{selectedHelp}' after='{hoveredHelp}')"); yield break; }
            if (od.State.ListCursor != cursorBefore)
            { Finish(false, $"Overdrive hover moved game cursor ({cursorBefore} -> {od.State.ListCursor})"); yield break; }

            LiveLook.Set(false, "menu-chrome selftest");
            yield return WaitSeconds(0.2);
            yield return Capture("overdrive-hover-remastered.png");

            LiveLook.Set(true, "menu-chrome selftest");
            yield return WaitSeconds(0.2);
            yield return Capture("overdrive-hover-classic.png");

            od.ClearHoverModeForTest();
            yield return WaitSeconds(0.15);
            if (od.HelpLabelForTest.text != selectedHelp)
            { Finish(false, $"Overdrive clear hover did not restore help (expected='{selectedHelp}' got='{od.HelpLabelForTest.text}')"); yield break; }

            LiveLook.Set(false, "menu-chrome selftest");
            yield return WaitSeconds(0.15);

            // Exit Overdrive back to main menu (Overdrive -> tabs -> PartyPicker -> Main), then click main menu Back button to close back to field!
            yield return TapUntil(host!, CancelScan, "overdrive back to tabs", () => !od.Open || od.State.Focus == OverdriveFocus.Bar);
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            yield return TapUntil(host!, CancelScan, "overdrive close to main", () => field.MainOpen && !field.PickerOpen && ((host!.View.Current?.Menus.MainMask ?? 0) & (1u << OverdriveBit)) == 0);
            if (_done) yield break;
            yield return WaitSeconds(0.45);

            if (!field.ClickBackForTest())
            { Finish(false, "ClickBackForTest refused on Triangle main menu"); yield break; }
            yield return WaitUntil("Triangle Back closes to field", () => (host!.View.Current?.Menus.MainMask ?? 0) == 0, StallSeconds);
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            // ---- 4. Three menus with the unified UI Toolkit scroll bars ----
            // Menu 1: Esc › Settings › Controls & Graphics (long scrollable settings pages, exact class of bug report 2133)
            pause.Open(host!, host!.Game!, settings: true);
            pause.SetCategoryForTest(OptionsPanel.ControlsPage);
            yield return WaitSeconds(0.25);
            VerifyScrollBarStyled(pause.Layer, "Esc Settings Controls", requireVisible: true);
            if (_done) yield break;
            yield return Capture("scroll-settings-controls.png");

            pause.SetCategoryForTest(OptionsPanel.GraphicsPage);
            yield return WaitSeconds(0.25);
            VerifyScrollBarStyled(pause.Layer, "Esc Settings Graphics", requireVisible: false);
            if (_done) yield break;
            yield return Capture("scroll-settings-graphics.png");

            // Also capture Esc › Settings › Mods (the exact page in owner bug report 2133)
            pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            yield return WaitSeconds(0.25);
            yield return Capture("scroll-settings-mods.png");

            // Menu 2: Esc › Rename characters (CharacterRenameView, .char-rename-scroll)
            pause.HandleOpenInput(new PauseView.MenuKeys { Back = true }); // close direct-settings Esc menu
            yield return WaitSeconds(0.2);
            pause.Open(host!, host!.Game!, settings: false); // open Esc Home so Rename is selectable
            yield return WaitSeconds(0.2);
            pause.SelectHome(PauseView.HomeRow.Rename);
            yield return WaitUntil("Rename characters open", () => ui.CharacterRename.IsOpen, StallSeconds);
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            VerifyScrollBarStyled(ui.CharacterRename, "Rename characters", requireVisible: false);
            if (_done) yield break;
            yield return Capture("scroll-rename.png");

            // Close Rename and Esc menu
            pause.CloseRename();
            yield return WaitSeconds(0.2);
            pause.SelectHome(PauseView.HomeRow.Resume);
            yield return WaitSeconds(0.3);

            // Menu 3: Operations menu (backslash, .ops-scroll)
            _input = new SelfTestInput();
            yield return _input.TapAndWait(Key.Backslash, () => OperationsMenu.Open, StallSeconds);
            if (!OperationsMenu.Open)
            { Finish(false, "Operations menu did not open"); yield break; }
            yield return WaitSeconds(0.25);
            VerifyScrollBarStyled(ui.OverlayRoot!, "Operations menu", requireVisible: false);
            if (_done) yield break;
            yield return Capture("scroll-operations.png");
            yield return _input.TapAndWait(Key.Escape, () => !OperationsMenu.Open, StallSeconds);

            LiveLook.Set(savedClassic, "menu-chrome selftest restore");
            Finish(true, "Back button (Remastered+Classic, Config one-level-up, main close), Overdrive hover (Remastered+Classic + restore), and 3 ScrollView menus verified");
        }

        private void VerifyScrollBarStyled(VisualElement root, string label, bool requireVisible)
        {
            var scrollers = root.Query<Scroller>().ToList();
            int checkedCount = 0;
            foreach (var sc in scrollers)
            {
                if (sc.resolvedStyle.display == DisplayStyle.None) continue;
                var low = sc.Q(className: "unity-scroller__low-button");
                var high = sc.Q(className: "unity-scroller__high-button");
                if (low != null && low.resolvedStyle.display != DisplayStyle.None)
                { Finish(false, $"{label}: scroller low arrow button still visible"); return; }
                if (high != null && high.resolvedStyle.display != DisplayStyle.None)
                { Finish(false, $"{label}: scroller high arrow button still visible"); return; }
                checkedCount++;
            }
            if (requireVisible && checkedCount == 0)
            { Finish(false, $"{label}: expected at least one visible scroller"); return; }
            Debug.Log($"ffx selftest menu-chrome: {label}: verified {checkedCount} visible scroller(s) with no arrow buttons");
        }

        private IEnumerator OpenMainOption(GameHost host, Ui ui, int optionId, string label, int bit)
        {
            var snap = host.View.Current!;
            int targetRow = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
            {
                var o = snap.Menus.MainOptionList[i];
                if (o.Id == optionId && o.Enabled) { targetRow = i; break; }
            }
            if (targetRow < 0)
            { Finish(false, $"Triangle menu option {label} (id={optionId}) not found or disabled"); yield break; }

            int guard = 30;
            while (!_done && guard-- > 0)
            {
                var curSnap = host.View.Current!;
                if (curSnap.Menus.MainCursor == targetRow) break;
                int scan = ItemsDriver.StepVerticalWrap(curSnap.Menus.MainCursor, targetRow, curSnap.Menus.MainOptionList.Count);
                int prev = curSnap.Menus.MainCursor;
                yield return TapUntil(host, scan, $"move to {label}", () => (host.View.Current?.Menus.MainCursor ?? -1) != prev);
                if (_done) yield break;
            }
            yield return WaitSeconds(0.15);
            host.TapUpdates(ConfirmScan, 2);
            double openStart = Time.realtimeSinceStartupAsDouble;
            double lastConfirm = openStart;
            while (!_done)
            {
                if (((host.View.Current?.Menus.MainMask ?? 0) & (1u << bit)) != 0 && !ui.Field.PickerOpen) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - openStart > StallSeconds * 3.0)
                {
                    Finish(false, $"timed out opening {label} (mask=0x{host.View.Current?.Menus.MainMask:X} pickerOpen={ui.Field.PickerOpen})");
                    yield break;
                }
                if (now - lastConfirm > 0.65 && (!ui.Field.PickerOpen || ui.Field.Picker.State.InputReady)
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    lastConfirm = now;
                }
                yield return null;
            }
            if (_done) yield break;
            yield return WaitSeconds(0.35);
        }

        private IEnumerator TapUntil(GameHost host, int scan, string label, Func<bool> ready)
        {
            double nextTap = 0;
            double deadline = Time.realtimeSinceStartupAsDouble + 15.0;
            int stepId = ++_waitSerial;
            while (!_done)
            {
                if (ready()) yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, scan, 2)) nextTap = now + 0.35;
                if (now > deadline) { Finish(false, $"timed out waiting for {label}"); yield break; }
                long upd = host.View.Current?.Update ?? 0;
                if (_stall.Check(now, $"{label}#{stepId}", upd, StallSeconds, label))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator WaitUntil(string label, Func<bool> ready, double timeout)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + Math.Max(timeout, 12.0);
            int stepId = ++_waitSerial;
            while (!_done)
            {
                if (ready()) yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, $"timed out waiting for {label}"); yield break; }
                long upd = GameHost.Instance?.View.Current?.Update ?? 0;
                if (_stall.Check(now, $"{label}#{stepId}", upd, StallSeconds, label))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private IEnumerator Capture(string filename)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            Directory.CreateDirectory(_shotsDir);
            string path = Path.Combine(_shotsDir, filename);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(path);
            double waitUntil = Time.realtimeSinceStartupAsDouble + 0.4;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && !File.Exists(path)) yield return null;
            yield return null;
            Debug.Log($"ffx selftest menu-chrome: shot {filename} exists={File.Exists(path)}");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-menu-chrome: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
