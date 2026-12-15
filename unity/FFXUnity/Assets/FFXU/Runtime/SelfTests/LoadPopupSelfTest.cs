// FFXU (lane B390, load-popup): live verification and screenshot capture for the popup confirm,
// double-click load (mouse), keyboard navigation, top-right [X] close, bigger pictures, and party table.
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// Live self-test for lane B390 (<c>--selftest-load-popup=shots|mouse|keyboard --devsave=7</c>):
    /// <list type="bullet">
    /// <item><c>shots</c>: captures the title Load page, Esc › Saves (Anywhere and Classic books), and the save sphere
    /// screen, each with and without the confirmation popup open, using developer save 7 only.</item>
    /// <item><c>mouse</c>: opens Esc › Saves with unsaved progress, double-clicks a save row via a virtual mouse
    /// device (opening the popup with Load centred under the pointer), clicks once more at the same spot, and verifies
    /// the game loads and reaches the room.</item>
    /// <item><c>keyboard</c>: drives Esc › Saves and its popup via keyboard controls (arrows, Confirm, Left, Tab, Esc
    /// cancel, Confirm load) and verifies the game reaches the loaded room.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class LoadPopupSelfTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c, DownScan = 0xd0, TitleMap = 0x17, OpeningMap = 0x15d, StartScan = 0x30;
        private const double Limit = 260;
        private string _mode = "shots", _tag = "16x9-s1", _step = "start";
        private double _started;
        private bool _done;
        private Mouse? _mouse;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-load-popup") != null || GameSettings.Flag("selftest-load-popup"))
                new GameObject("Load popup check").AddComponent<LoadPopupSelfTest>();
        }

        private IEnumerator Start()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _mode = (GameSettings.Arg("selftest-load-popup") ?? "shots").Trim().ToLowerInvariant();
            _tag = GameSettings.Arg("shot-tag") ?? $"{Screen.width}x{Screen.height}";
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit --data-dir is required"); yield break; }
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=7"); yield break; }

            while (!Late() && (GameHost.Instance is not { Started: true, Game: { } } || Ui.Instance == null)) yield return null;
            if (_done) yield break;
            var host = GameHost.Instance!; var game = host.Game!; var ui = Ui.Instance!;
            host.Capture(this, true);
            game.SetFocus(true);
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;

            // 1. Settle in the field (Besaid beside the save sphere).
            _step = "settle in field";
            yield return Settled(host, ui, 140);
            if (_done) yield break;
            ushort startMap = host.View.Current!.World.Map;

            // 2. Make a quick save with a live 3D thumbnail.
            _step = "quick save 1";
            ui.QuickSaveKey(game);
            if (!ui.SaveBusy) { Finish(false, $"quick save 1 did not start: {ui.SaveNotice}"); yield break; }
            yield return Until(() => !ui.SaveBusy, 12);
            if (_done) yield break;

            if (_mode == "mouse") { yield return RunMouse(host, game, ui, startMap); yield break; }
            if (_mode == "keyboard") { yield return RunKeyboard(host, game, ui, startMap); yield break; }
            yield return RunShots(host, game, ui);
        }

        private IEnumerator RunShots(GameHost host, FfxGame game, Ui ui)
        {
            // Make a second quick save so the Anywhere list has multiple rows with pictures.
            yield return Wait(1.2);
            _step = "quick save 2";
            ui.QuickSaveKey(game);
            if (!ui.SaveBusy) { Finish(false, $"quick save 2 did not start: {ui.SaveNotice}"); yield break; }
            yield return Until(() => !ui.SaveBusy, 12);
            if (_done) yield break;

            // Write Classic save 1 via the save sphere so Classic book & Overwrite popup both have real saves.
            _step = "open sphere 1";
            yield return OpenSphere(host, game, ui);
            if (_done) yield break;
            var page = ui.OwnedSaves;
            yield return Until(() => page.Listed, 8);
            if (_done) yield break;
            if (!page.ClassicBook)
            {
                page.Navigate(false, false, false, true, false);
                yield return Until(() => page.Listed && page.ClassicBook, 8);
                if (_done) yield break;
            }
            page.Submit(); // New save -> Classic slot 1
            yield return Until(() => ui.OwnedSaveKind == 0 && !ui.SaveBusy, 15);
            if (_done) yield break;
            yield return Settled(host, ui, 20);
            if (_done) yield break;

            // Open the save sphere again -> capture Save screen plain & Overwrite popup, then close with [X].
            _step = "open sphere 2 (shots)";
            yield return OpenSphere(host, game, ui);
            if (_done) yield break;
            yield return Until(() => page.Listed, 8);
            if (_done) yield break;
            if (!page.ClassicBook)
            {
                page.Navigate(false, false, false, true, false);
                yield return Until(() => page.Listed && page.ClassicBook, 8);
                if (_done) yield break;
            }
            // Select row 1 (Save 1) so the details panel & party table are populated.
            page.Navigate(false, true, false, false, false);
            yield return Wait(1.0);
            var saveBefore = page.PanelBounds;
            Shot($"save-screen-plain-{_tag}");
            yield return Wait(0.2);

            page.Submit(); // opens "Overwrite this save?" popup
            yield return Wait(0.5);
            if (!page.Confirming) { Finish(false, "Save screen overwrite did not open popup"); yield break; }
            var saveDuring = page.PanelBounds;
            if (Mathf.Abs(saveDuring.height - saveBefore.height) > 1f)
            { Finish(false, $"Save screen resized during popup: {saveBefore.height:F1} -> {saveDuring.height:F1}"); yield break; }
            Shot($"save-screen-popup-{_tag}");
            yield return Wait(0.2);

            // [X] leaves the page even while popup is open.
            page.ClosePage();
            yield return Until(() => ui.OwnedSaveKind == 0, 8);
            if (_done) yield break;

            // Wait 4 s of play so UnsavedProgress is true, then open Esc -> Saves.
            _step = "play before Esc Saves";
            yield return Wait(4.2);
            yield return Settled(host, ui, 20);
            if (_done) yield break;

            _step = "Esc Saves Anywhere shots";
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 6);
            yield return Wait(0.4);
            Keys(ui, down: true); Keys(ui, confirm: true);
            yield return Until(() => ui.SavesPageOpen && page.Listed, 8);
            if (_done) yield break;
            if (page.ClassicBook)
            {
                Keys(ui, left: true);
                yield return Until(() => page.Listed && !page.ClassicBook, 8);
                if (_done) yield break;
            }
            yield return Wait(1.0);
            var menuBefore = page.PanelBounds;
            Shot($"esc-saves-anywhere-plain-{_tag}");
            yield return Wait(0.2);

            Keys(ui, confirm: true); Keys(ui, confirm: true); // Actions -> Load -> popup
            yield return Wait(0.5);
            if (!page.Confirming) { Finish(false, "Esc Saves Anywhere Load did not open popup"); yield break; }
            var menuDuring = page.PanelBounds;
            if (Mathf.Abs(menuDuring.height - menuBefore.height) > 1f)
            { Finish(false, $"Esc Saves resized during popup: {menuBefore.height:F1} -> {menuDuring.height:F1}"); yield break; }
            Shot($"esc-saves-anywhere-popup-{_tag}");
            yield return Wait(0.2);
            Keys(ui, back: true); // cancel popup
            Keys(ui, back: true); // leave Actions back to List
            yield return Wait(0.3);

            // Switch to Classic book in Esc -> Saves.
            _step = "Esc Saves Classic shots";
            Keys(ui, right: true);
            yield return Until(() => page.Listed && page.ClassicBook, 8);
            if (_done) yield break;
            yield return Wait(1.0);
            Shot($"esc-saves-classic-plain-{_tag}");
            yield return Wait(0.2);

            Keys(ui, confirm: true); Keys(ui, confirm: true);
            yield return Wait(0.5);
            if (!page.Confirming) { Finish(false, "Esc Saves Classic Load did not open popup"); yield break; }
            Shot($"esc-saves-classic-popup-{_tag}");
            yield return Wait(0.2);
            page.ClosePage();
            yield return Wait(0.3);
            ui.Pause.Resume();
            yield return Until(() => !ui.Pause.Blocking, 6);
            if (_done) yield break;

            // Jump to title screen and open Title -> Load (New Game is row 0, Load Game is row 1).
            _step = "title Load shots";
            if (!game.SavesTestHook(1)) { Finish(false, $"title jump refused: {game.LastError}"); yield break; }
            double titleStart = Time.realtimeSinceStartupAsDouble;
            while (!_done && ui.OwnedSaveKind != 1)
            {
                if (Late()) yield break;
                if (host.View.Current is { } s)
                {
                    if (s.World.Map == OpeningMap && Time.realtimeSinceStartupAsDouble - titleStart > 1.5)
                    {
                        yield return Tap(game, StartScan);
                        titleStart = Time.realtimeSinceStartupAsDouble;
                    }
                    else if (s.World.Map == TitleMap && ui.Messages.TitleChoices.Cursor >= 0)
                    {
                        if (ui.Messages.TitleChoices.Cursor != 1) yield return Tap(game, DownScan);
                        else yield return Tap(game, ConfirmScan);
                        yield return Wait(0.6);
                    }
                }
                yield return null;
            }
            yield return Until(() => ui.OwnedSaveKind == 1 && page.Listed, 15);
            if (_done) yield break;
            yield return Wait(1.0);
            var titleBefore = page.PanelBounds;
            Shot($"title-load-plain-{_tag}");
            yield return Wait(0.2);

            page.Submit();
            yield return Wait(0.5);
            if (!page.Confirming) { Finish(false, "Title Load did not open popup"); yield break; }
            var titleDuring = page.PanelBounds;
            if (Mathf.Abs(titleDuring.height - titleBefore.height) > 1f)
            { Finish(false, $"Title Load resized during popup: {titleBefore.height:F1} -> {titleDuring.height:F1}"); yield break; }
            Shot($"title-load-popup-{_tag}");
            yield return Wait(0.2);

            Finish(true, $"captured all 8 shots for {_tag} at {Screen.width}x{Screen.height} (panel sizes invariant)");
        }

        private IEnumerator RunMouse(GameHost host, FfxGame game, Ui ui, ushort expectedMap)
        {
            _mouse = InputSystem.AddDevice<Mouse>();
            // Play 4+ s so UnsavedProgress is true -> double-click opens popup under cursor.
            _step = "play for unsaved progress";
            yield return Wait(4.2);
            yield return Settled(host, ui, 20);
            if (_done) yield break;
            if (!ui.UnsavedProgress) { Finish(false, "expected UnsavedProgress after 4 s of play"); yield break; }

            _step = "open Esc Saves for mouse run";
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 6);
            yield return Wait(0.4);
            Keys(ui, down: true); Keys(ui, confirm: true);
            var page = ui.OwnedSaves;
            yield return Until(() => ui.SavesPageOpen && page.Listed, 8);
            if (_done) yield break;
            if (page.ClassicBook)
            {
                Keys(ui, left: true);
                yield return Until(() => page.Listed && !page.ClassicBook, 8);
                if (_done) yield break;
            }
            yield return Wait(0.8);

            var row = page.Q<VisualElement>(className: "save-row");
            if (row == null) { Finish(false, "no save row found for mouse double-click"); yield break; }
            Vector2 panelPt = row.worldBound.center;
            Vector2 screenPt = PanelToScreen(row, panelPt);

            // Real mouse double-click on row 0.
            _step = "mouse double-click row";
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt });
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt, buttons = 1 });
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt, buttons = 0 });
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt, buttons = 1 });
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt, buttons = 0 });
            yield return Wait(0.4);

            if (!page.Confirming) { Finish(false, "mouse double-click did not open load popup"); yield break; }
            if (ui.SaveBusy) { Finish(false, "release of opening double-click fired load prematurely"); yield break; }

            var accept = page.Q<Button>("save-confirm-accept");
            if (accept == null) { Finish(false, "popup Load button missing"); yield break; }
            float dist = Vector2.Distance(accept.worldBound.center, panelPt);
            Debug.Log($"ffx selftest: load-popup mouse: pointer={panelPt}, Load.center={accept.worldBound.center}, dist={dist:F1}px");
            if (dist > 4f) { Finish(false, $"popup Load button not centred on pointer (dist {dist:F1}px)"); yield break; }
            Shot("mouse-popup-under-cursor");
            yield return Wait(0.2);

            // One more click at the EXACT same spot loads the save.
            _step = "mouse second click to load";
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt, buttons = 1 });
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screenPt, buttons = 0 });
            yield return Until(() => ui.SaveBusy || !ui.Pause.Blocking, 6);
            if (_done) yield break;

            _step = "wait for loaded room (mouse)";
            yield return Until(() => !ui.Pause.Blocking && !ui.SaveBusy && !LoadCover.Rule.Active, 50);
            yield return Settled(host, ui, 45);
            if (_done) yield break;
            if (host.View.Current!.World.Map != expectedMap)
            { Finish(false, $"mouse load reached map {host.View.Current.World.Map}, expected {expectedMap}"); yield break; }
            Shot("mouse-loaded-room");
            Finish(true, $"mouse double-click opened popup at pointer (dist {dist:F1}px), one more click loaded map {expectedMap}");
        }

        private IEnumerator RunKeyboard(GameHost host, FfxGame game, Ui ui, ushort expectedMap)
        {
            _step = "play for unsaved progress (keyboard)";
            yield return Wait(4.2);
            yield return Settled(host, ui, 20);
            if (_done) yield break;

            _step = "open Esc Saves for keyboard run";
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 6);
            yield return Wait(0.4);
            Keys(ui, down: true); Keys(ui, confirm: true);
            var page = ui.OwnedSaves;
            yield return Until(() => ui.SavesPageOpen && page.Listed, 8);
            if (_done) yield break;
            if (page.ClassicBook)
            {
                Keys(ui, left: true);
                yield return Until(() => page.Listed && !page.ClassicBook, 8);
                if (_done) yield break;
            }
            yield return Wait(0.6);

            // Open popup via keyboard: Confirm -> Actions -> Confirm (Load).
            _step = "keyboard open popup";
            Keys(ui, confirm: true);
            Keys(ui, confirm: true);
            yield return Wait(0.4);
            if (!page.Confirming || !page.ConfirmAccepts)
            { Finish(false, $"keyboard popup state: confirming={page.Confirming} accepts={page.ConfirmAccepts}"); yield break; }

            // Left selects Cancel, Tab toggles back to Load, Esc cancels just the popup.
            Keys(ui, left: true);
            if (page.ConfirmAccepts) { Finish(false, "Left did not move to Cancel"); yield break; }
            Keys(ui, toggle: true);
            if (!page.ConfirmAccepts) { Finish(false, "Tab did not toggle back to Load"); yield break; }
            Keys(ui, back: true);
            if (page.Confirming || !ui.SavesPageOpen)
            { Finish(false, $"Esc should cancel only the popup (confirming={page.Confirming}, open={ui.SavesPageOpen})"); yield break; }

            // Re-open popup and press Confirm (Load is default).
            _step = "keyboard confirm load";
            Keys(ui, confirm: true);
            if (!page.Confirming) { Finish(false, "re-opening popup from Actions failed"); yield break; }
            Keys(ui, confirm: true);
            yield return Until(() => ui.SaveBusy || !ui.Pause.Blocking, 6);
            if (_done) yield break;

            _step = "wait for loaded room (keyboard)";
            yield return Until(() => !ui.Pause.Blocking && !ui.SaveBusy && !LoadCover.Rule.Active, 50);
            yield return Settled(host, ui, 45);
            if (_done) yield break;
            if (host.View.Current!.World.Map != expectedMap)
            { Finish(false, $"keyboard load reached map {host.View.Current.World.Map}, expected {expectedMap}"); yield break; }
            Finish(true, $"keyboard Left/Tab/Esc/Confirm flow loaded map {expectedMap}");
        }

        private IEnumerator OpenSphere(GameHost host, FfxGame game, Ui ui)
        {
            yield return Tap(game, ConfirmScan);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (!_done && !HasFirstChoice(host) && ui.OwnedSaveKind != 2 && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (_done) yield break;
            if (ui.OwnedSaveKind != 2)
            {
                yield return Wait(0.6);
                yield return Tap(game, ConfirmScan);
                yield return Until(() => ui.OwnedSaveKind == 2, 10);
            }
        }

        private static bool HasFirstChoice(GameHost host)
        {
            if (host.View.Current is not { } s) return false;
            foreach (var m in s.Messages)
                if (m.State != 0 && (m.Flags >> 8) > 0 && m.Choice == 0) return true;
            return false;
        }

        private static Vector2 PanelToScreen(VisualElement element, Vector2 panelPos)
        {
            var root = element.panel.visualTree.worldBound;
            return new Vector2(panelPos.x * Screen.width / root.width, Screen.height - panelPos.y * Screen.height / root.height);
        }

        private static void Keys(Ui ui, bool up = false, bool down = false, bool left = false, bool right = false,
            bool confirm = false, bool back = false, bool toggle = false) =>
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys
            {
                Up = up, Down = down, Left = left, Right = right,
                Confirm = confirm, Back = back, Escape = back, Toggle = toggle, AnyKey = true,
            });

        private IEnumerator Tap(FfxGame game, int scan)
        {
            game.ScanInput(scan, true);
            yield return Wait(0.2);
            game.ScanInput(scan, false);
        }

        private IEnumerator Settled(GameHost host, Ui ui, double seconds)
        {
            double since = 0, limit = Time.realtimeSinceStartupAsDouble + seconds;
            while (!_done && Time.realtimeSinceStartupAsDouble < limit)
            {
                if (Late()) yield break;
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                bool field = host.View.Current is { } s && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading
                    && !s.World.Paused && !s.World.MapChange && StateView3D.Instance?.MapLevel == s.World.Level && !ui.SaveBusy;
                if (!field) since = 0; else if (since == 0) since = Time.realtimeSinceStartupAsDouble;
                if (field && Time.realtimeSinceStartupAsDouble - since > 2.2) yield break;
                yield return null;
            }
            if (!_done) Finish(false, $"timed out waiting to settle in {_step}");
        }

        private IEnumerator Until(Func<bool> predicate, double seconds)
        {
            double limit = Time.realtimeSinceStartupAsDouble + seconds;
            while (!_done && Time.realtimeSinceStartupAsDouble < limit)
            {
                if (Late()) yield break;
                if (predicate()) yield break;
                yield return null;
            }
            if (!_done) Finish(false, $"timed out in {_step} after {seconds:F0} s");
        }

        private IEnumerator Wait(double seconds)
        {
            double limit = Time.realtimeSinceStartupAsDouble + seconds;
            while (!_done && Time.realtimeSinceStartupAsDouble < limit)
            {
                if (Late()) yield break;
                yield return null;
            }
        }

        private bool Late()
        {
            if (Time.realtimeSinceStartupAsDouble - _started <= GameSettings.Int("selftest-timeout", (int)Limit)) return false;
            Finish(false, $"overall timeout in {_step}");
            return true;
        }

        private static void Shot(string name)
        {
            string dir = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest: picture {file}");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
            GameHost.Instance?.Capture(this, false);
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (load-popup {_mode}: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
