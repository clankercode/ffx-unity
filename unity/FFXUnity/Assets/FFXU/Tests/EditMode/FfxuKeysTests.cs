// FFXU (lane B54, controls-extra): FFXU's own keys, their rebinds and the conflict rule with the game's bindings.
using System;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class FfxuKeysTests
    {
        // The Controls page tests use the game's and FFXU's default bindings; pin them instead of the machine's rebinds.
        [SetUp]
        public void DefaultBindings()
        {
            var prefs = UserSettings.Current;
            prefs.Keys = Array.Empty<int>();
            prefs.PadButtons = Array.Empty<int>();
            prefs.FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
        }

        [Test]
        public void TheTableHasEveryActionOnceInOrderWithUniqueIds()
        {
            var actions = (FfxuAction[])Enum.GetValues(typeof(FfxuAction));
            Assert.That(FfxuKeys.Table.Length, Is.EqualTo(actions.Length));
            for (int i = 0; i < actions.Length; i++) Assert.That(FfxuKeys.Table[i].Action, Is.EqualTo(actions[i]));
            for (int i = 0; i < actions.Length; i++)
                for (int j = i + 1; j < actions.Length; j++)
                    Assert.That(FfxuKeys.Table[i].Id, Is.Not.EqualTo(FfxuKeys.Table[j].Id));
        }

        [Test]
        public void DefaultsAreTheKeysFfxuAlwaysUsed()
        {
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.QuickSave), Is.EqualTo(Key.F6));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.Settings), Is.EqualTo(Key.F10));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.SpeedDown), Is.EqualTo(Key.LeftBracket));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.SpeedUp), Is.EqualTo(Key.RightBracket));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FpsHud), Is.EqualTo(Key.Minus));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.RoomMap), Is.EqualTo(Key.M));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.SoundReplacements), Is.EqualTo(Key.F8));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.SkipMovie), Is.EqualTo(Key.End));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.CameraLock), Is.EqualTo(Key.Tab));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.OwnConfirm), Is.EqualTo(Key.E));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.OwnCancel), Is.EqualTo(Key.Q));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.OwnMenu), Is.EqualTo(Key.R));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FreeUp), Is.EqualTo(Key.E));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FreeCamera), Is.EqualTo(Key.F)); // lane B497
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.PauseGame), Is.EqualTo(Key.P));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FreeDown), Is.EqualTo(Key.Q));
            Assert.That(FfxuKeys.Info(FfxuAction.FrameTimes).Rebindable, Is.False, "F9 is a developer key");
            Assert.That(FfxuKeys.Info(FfxuAction.DeveloperPanel).Rebindable, Is.False, "F12 is a developer key");
            Assert.That(FfxuKeys.Info(FfxuAction.OperationsMenu).Rebindable, Is.False, "the \\ key stays fixed");
            Assert.That(FfxuKeys.Info(FfxuAction.OperationsMenu).Withheld, Is.True, "\\ is kept from the game");
            Assert.That(FfxuKeys.Shown(prefs, FfxuAction.OperationsMenu), Is.EqualTo("\\"));
            Assert.That(FfxuKeys.GameConflict(prefs, 0x2b), Does.Contain("reserved"), "Backslash is reserved for FFXU");
            Assert.That(FfxuKeys.Info(FfxuAction.Menu).Rebindable, Is.False, "Esc stays");
            Assert.That(FfxuKeys.Info(FfxuAction.Fullscreen).Rebindable, Is.False, "F11 is fixed like F7");
            Assert.That(FfxuKeys.Info(FfxuAction.Fullscreen).Default, Is.EqualTo(Key.F11));
            Assert.That(FfxuKeys.Info(FfxuAction.Fullscreen).Label, Is.EqualTo("Fullscreen"));
            Assert.That(FfxuKeys.Info(FfxuAction.Fullscreen).Withheld, Is.True);
            Assert.That(FfxuKeys.Info(FfxuAction.Fullscreen).Pad, Is.Null);
            Assert.That(FfxuKeys.Shown(prefs, FfxuAction.Fullscreen), Is.EqualTo("F11"));
            Assert.That(FfxuKeys.FullscreenKeyAllowed(focused: true, bindingKey: false), Is.True);
            Assert.That(FfxuKeys.FullscreenKeyAllowed(focused: false, bindingKey: false), Is.False, "unfocused");
            Assert.That(FfxuKeys.FullscreenKeyAllowed(focused: true, bindingKey: true), Is.False, "while binding a key");
            Assert.That(FfxuKeys.Info(FfxuAction.SkipMovie).Withheld, Is.False, "End in a movie still reaches the game");
            Assert.That(FfxuKeys.Shown(prefs, FfxuAction.RoomMap), Does.Contain("R3"), "the pad's room map button is shown");
        }

        [Test]
        public void ARebindIsSavedAndLoadedAndResetRestoresTheDefault()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var prefs = new UserSettings();
                Assert.That(FfxuKeys.Bind(prefs, FfxuAction.FpsHud, Key.K, out var conflict), Is.True, conflict);
                Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FpsHud), Is.EqualTo(Key.K));
                prefs.Save(dir);
                var loaded = UserSettings.Load(dir);
                Assert.That(FfxuKeys.KeyOf(loaded, FfxuAction.FpsHud), Is.EqualTo(Key.K), "kept between runs");
                Assert.That(FfxuKeys.KeyOf(loaded, FfxuAction.QuickSave), Is.EqualTo(Key.F6), "the others keep their default");
                Assert.That(FfxuKeys.Bind(loaded, FfxuAction.FpsHud, Key.Minus, out _), Is.True, "back onto its default");
                Assert.That(loaded.FfxuKeyBindings, Is.Empty, "a default is not stored");
                FfxuKeys.Bind(loaded, FfxuAction.FpsHud, Key.K, out _);
                FfxuKeys.Reset(loaded);
                Assert.That(FfxuKeys.KeyOf(loaded, FfxuAction.FpsHud), Is.EqualTo(Key.Minus));
            }
            finally { if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public void AKeyCantBeBothAGameActionAndAnFfxuAction()
        {
            var prefs = new UserSettings();
            // C is the game's Confirm: the FPS display (kept from the game) can't take it, and says who holds it
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.FpsHud, Key.C, out var conflict), Is.False);
            Assert.That(conflict, Is.EqualTo("Gameplay: Confirm"));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FpsHud), Is.EqualTo(Key.Minus), "nothing changed");
            // another FFXU action's key
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.FpsHud, Key.F6, out conflict), Is.False);
            Assert.That(conflict, Is.EqualTo("FFXU: Quick save"));
            // the game's own extras (a booster) and reserved keys
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, Key.F1), Does.Contain("booster"));
            foreach (var reserved in new[] { Key.Escape, Key.Backslash, Key.F7, Key.F9, Key.F11, Key.F12 })
                Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, reserved), Does.Contain("reserved"), reserved.ToString());
            foreach (var mod in new[] { Key.LeftShift, Key.RightShift, Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.LeftMeta, Key.RightMeta })
                Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, mod), Does.Contain("modifier"), mod.ToString());
            // corrupt numeric key names in settings fall back to default
            prefs.FfxuKeyBindings = new[] { new FfxuKeyBinding { Id = "fps", Key = "999" } };
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FpsHud), Is.EqualTo(Key.Minus));
            prefs.FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
            // the other way: a game action can't be bound to a key FFXU keeps from the game
            Assert.That(FfxuKeys.GameConflict(prefs, 0x0c), Is.EqualTo("FFXU: FPS display"), "Minus");
            Assert.That(FfxuKeys.GameConflict(prefs, 0x58), Does.Contain("reserved"), "F12");
            Assert.That(FfxuKeys.GameConflict(prefs, 0x25), Is.Null, "K is free");
            // lane B520 item 2: the pause key is FFXU's while Free is drawn, so no game action may take it either
            Assert.That(FfxuKeys.GameConflict(prefs, 0x19), Is.EqualTo("FFXU: Pause game (free camera)"), "P is the pause key's DIK");
            // a game action moved off C frees it for FFXU
            GameInput.Bind(prefs, 0x2e, 0x25, false); // Confirm onto K
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, Key.C), Is.Null);
        }

        [Test]
        public void CameraKeysShareGameKeysButNotEachOther()
        {
            var prefs = new UserSettings();
            // own-mode keys take a game key only in their modes: S (the game's L1) is free for the camera lock
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.CameraLock, Key.C), Is.Null, "C is the game's, but only Third/First read Tab's action");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.CameraLock, Key.E), Is.EqualTo("FFXU: Confirm (own cameras)"));
            // Free's up and the own modes' confirm are both E: never at the same time
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FreeUp, Key.E), Is.Null);
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FreeUp, Key.W), Is.EqualTo("FFXU: Walk / fly forward"), "WASD fly in Free too");
            // an always-FFXU key can't be a camera key either
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.CameraLock, Key.M), Is.EqualTo("FFXU: Room map"));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, Key.Tab), Is.EqualTo("FFXU: Camera lock"));
        }

        [Test]
        public void BindArgumentsParseIdsAndKeys()
        {
            var binds = FfxuKeys.ParseBinds("fps:K, quick-save=F5,nope:K,menu:F1,fps:999,fps:1");
            Assert.That(binds, Is.EqualTo(new[] { ("fps", Key.K), ("quick-save", Key.F5) }), "unknown, fixed and numeric keys are dropped");
            Assert.That(FfxuKeys.ParseBinds(null), Is.Empty);
        }

        [Test]
        public void SkipMovieRefusesGameplayKeysAndCanRebindBackToEnd()
        {
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.SkipMovie, Key.C), Is.EqualTo("Gameplay: Confirm"));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.SkipMovie, Key.B), Is.EqualTo("Gameplay: Start"));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.SkipMovie, Key.F1), Does.Contain("booster"));
            Assert.That(FfxuKeys.GameConflict(prefs, 0xcf), Is.EqualTo("FFXU: Skip a movie"), "End is held by Skip a movie");
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.SkipMovie, Key.K, out var conflict), Is.True, conflict);
            Assert.That(FfxuKeys.GameConflict(prefs, 0x25), Is.EqualTo("FFXU: Skip a movie"), "rebound SkipMovie blocks Gameplay");
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.SkipMovie, Key.End, out conflict), Is.True, conflict);
            Assert.That(prefs.FfxuKeyBindings, Is.Empty, "back onto default End");
        }

        [Test]
        public void ResettingEitherColumnClearsCrossColumnCollisions()
        {
            // Gameplay Confirm -> K, FFXU FPS -> C, FFXU QuickSave -> -, FFXU RoomMap -> J; Gameplay reset clears FPS and QuickSave, keeps RoomMap
            var prefs = new UserSettings();
            GameInput.Bind(prefs, 0x2e, 0x25, false);
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.FpsHud, Key.C, out _), Is.True);
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.QuickSave, Key.Minus, out _), Is.True);
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.RoomMap, Key.J, out _), Is.True);
            prefs.Keys = Array.Empty<int>();
            FfxuKeys.DropConflicts(prefs);
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.FpsHud), Is.EqualTo(Key.Minus));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.QuickSave), Is.EqualTo(Key.F6));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.RoomMap), Is.EqualTo(Key.J));

            // FFXU FPS -> K, Gameplay Confirm -> -, Gameplay Cancel -> C, Gameplay Up -> I; FFXU reset frees -, keeps Up on I
            var prefs2 = new UserSettings();
            Assert.That(FfxuKeys.Bind(prefs2, FfxuAction.FpsHud, Key.K, out _), Is.True);
            GameInput.Bind(prefs2, 0x2e, 0x0c, false);
            GameInput.Bind(prefs2, 0x2d, 0x2e, false);
            GameInput.Bind(prefs2, 0xc8, 0x17, false);
            FfxuKeys.Reset(prefs2);
            Assert.That(FfxuKeys.KeyOf(prefs2, FfxuAction.FpsHud), Is.EqualTo(Key.Minus));
            Assert.That(GameInput.ControlOf(prefs2, 0x2e, false), Is.EqualTo(0x2e), "Confirm moved off -");
            Assert.That(GameInput.ControlOf(prefs2, 0x2d, false), Is.EqualTo(0x2d), "Cancel moved off C");
            Assert.That(GameInput.ControlOf(prefs2, 0xc8, false), Is.EqualTo(0x17), "unrelated Gameplay rebind kept");
            Assert.That(FfxuKeys.GameConflict(prefs2, GameInput.ControlOf(prefs2, 0x2e, false)), Is.Null);
        }
        // ---- the Controls page (step 3) ----

        private GameObject _host;
        private PauseView _view;

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
        }

        private OptionsPanel Controls()
        {
            _host = new GameObject("Controls page test");
            var ui = _host.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ControlsPage);
            return options;
        }

        [Test]
        public void TheControlsPageHasBothColumnsAndRefusesAKeyTheOtherColumnHolds()
        {
            var options = Controls();
            Assert.That(options.ControlRowsForTest(0), Is.EqualTo(GameInput.KeyActions.Length + GameInput.PadActions.Length + 1),
                "Gameplay: the game's keys and pad buttons, and its reset");
            Assert.That(options.ControlRowsForTest(1), Is.EqualTo(FfxuKeys.Table.Length + 1), "FFXU: the table, and its reset");
            Assert.That(options.TryRowTextForTest(OptionsPanel.ControlsPage, "Fullscreen", out string fsText), Is.True);
            Assert.That(fsText, Does.Contain("F11"));
            Assert.That(options.TryRowEnabledForTest(OptionsPanel.ControlsPage, "Fullscreen", out bool fsEn, out bool fsGrey), Is.True);
            Assert.That(fsEn, Is.False, "Fullscreen row is fixed");
            Assert.That(fsGrey, Is.True, "Fullscreen row is greyed like F7");
            // the FPS display's row takes C: the game's Confirm holds it, so it is refused and the row says who holds it
            options.BeginFfxuBindingForTest(FfxuAction.FpsHud);
            Assert.That(options.Editing, Is.True);
            Assert.That(options.CaptureBinding(false, Key.C, 0), Is.True);
            Assert.That(options.Editing, Is.True, "the capture goes on after a refused key");
            Assert.That(options.BindingNote, Does.Contain("Gameplay: Confirm"));
            Assert.That(FfxuKeys.KeyOf(UserSettings.Current, FfxuAction.FpsHud), Is.Not.EqualTo(Key.C), "nothing bound");
            Assert.That(options.CaptureBinding(true, Key.None, 0), Is.True, "Esc stops");
            Assert.That(options.Editing, Is.False);
        }

        [Test]
        public void LeftAndRightMoveBetweenTheColumns()
        {
            var options = Controls();
            options.Navigate(false, false, false, true, false);          // into the rows
            int first = options.SelectedColumnForTest;
            Assert.That(first, Is.EqualTo(-1), "the first row is First person turns the leader, over both columns");
            options.Navigate(false, true, false, false, false);          // down to Click to move (also over both columns)
            Assert.That(options.SelectedColumnForTest, Is.EqualTo(-1));
            options.Navigate(false, true, false, false, false);          // down to Menu repeat speed (lane B359, also over both columns)
            Assert.That(options.SelectedColumnForTest, Is.EqualTo(-1));
            options.Navigate(false, true, false, false, false);          // down to Gameplay's first row
            Assert.That(options.SelectedColumnForTest, Is.EqualTo(0));
            options.Navigate(false, false, false, true, false);          // right
            Assert.That(options.SelectedColumnForTest, Is.EqualTo(1));
            options.Navigate(false, false, true, false, false);          // left
            Assert.That(options.SelectedColumnForTest, Is.EqualTo(0));
        }

        // ---- hotkey capture, text focus, and held-key release guard (lane B74) ----

        [Test]
        public void HotkeysFreeRequiresFocusUncapturedAndNoTextFocus()
        {
            Assert.That(FfxuKeys.HotkeysFree(true, false, false), Is.True);
            Assert.That(FfxuKeys.HotkeysFree(false, false, false), Is.False, "unfocused");
            Assert.That(FfxuKeys.HotkeysFree(true, true, false), Is.False, "captured");
            Assert.That(FfxuKeys.HotkeysFree(true, false, true), Is.False, "text field focused");
            Assert.That(FfxuKeys.HotkeysFree(false, true, true), Is.False);

            var go = new GameObject("HotkeysFree host test");
            try
            {
                var host = go.AddComponent<GameHost>();
                var owner = new object();
                host.ForceFocusForTest(true);
                Assert.That(host.HotkeysFree, Is.True);

                host.Capture(owner, true);
                Assert.That(host.HotkeysFree, Is.False, "host captured");
                host.Capture(owner, false);
                Assert.That(host.HotkeysFree, Is.True, "capture released");

                host.CapturePcMenu(true);
                Assert.That(host.HotkeysFree, Is.False, "PC menu captured");
                Assert.That(FfxuKeys.HotkeysFree(host, allowPcMenu: true), Is.True, "F7 allowed in PC menu when not binding");
                FfxuKeys.BindingOverrideForTest = () => true;
                Assert.That(FfxuKeys.HotkeysFree(host, allowPcMenu: true), Is.False, "F7 blocked while Settings > Controls waits for a key bind");
                FfxuKeys.BindingOverrideForTest = null;
                host.CapturePcMenu(false);
                Assert.That(host.HotkeysFree, Is.True, "PC menu released");

                host.ForceFocusForTest(false);
                Assert.That(host.HotkeysFree, Is.False, "window unfocused");
                Assert.That(FfxuKeys.HotkeysFree(host, allowPcMenu: true), Is.False, "F7 blocked while unfocused");
                host.ForceFocusForTest(true);

                FfxuKeys.TextFocusOverrideForTest = () => true;
                Assert.That(host.HotkeysFree, Is.False, "text field focused");
                Assert.That(FfxuKeys.HotkeysFree(host, allowPcMenu: true), Is.False, "F7 blocked while text field focused");
                FfxuKeys.TextFocusOverrideForTest = null;
                Assert.That(host.HotkeysFree, Is.True);
            }
            finally
            {
                FfxuKeys.TextFocusOverrideForTest = null;
                FfxuKeys.BindingOverrideForTest = null;
                FfxuKeys.ClearBlocked();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void IsTextInputRecognizesEditableTextFieldsOnly()
        {
            var text = new TextField();
            var readOnlyText = new TextField { isReadOnly = true };
            var intField = new IntegerField();
            var readOnlyInt = new IntegerField { isReadOnly = true };
            var floatField = new FloatField();
            var readOnlyFloat = new FloatField { isReadOnly = true };
            var button = new Button();
            var label = new Label("plain");

            Assert.That(FfxuKeys.IsTextInput(text), Is.True);
            Assert.That(FfxuKeys.IsTextInput(text.Q(className: TextField.inputUssClassName)), Is.True, "inner text input child");
            Assert.That(FfxuKeys.IsTextInput(readOnlyText), Is.False, "read-only TextField");
            Assert.That(FfxuKeys.IsTextInput(intField), Is.True);
            Assert.That(FfxuKeys.IsTextInput(readOnlyInt), Is.False);
            Assert.That(FfxuKeys.IsTextInput(floatField), Is.True);
            Assert.That(FfxuKeys.IsTextInput(readOnlyFloat), Is.False);
            Assert.That(FfxuKeys.IsTextInput(button), Is.False);
            Assert.That(FfxuKeys.IsTextInput(label), Is.False);
            Assert.That(FfxuKeys.IsTextInput(null), Is.False);
        }

        [Test]
        public void HiddenOrOffScreenTextInputsNeverCountAsVisibleTextInput()
        {
            var root = new VisualElement();
            var container = new VisualElement();
            var tf = new TextField();
            container.Add(tf);
            root.Add(container);

            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.True, "visible text field counts");
            var inner = tf.Q(className: TextField.inputUssClassName);
            Assert.That(FfxuKeys.IsVisibleTextInput(inner), Is.True, "visible inner text input counts");

            // display: none on ancestor
            container.style.display = DisplayStyle.None;
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.False, "display:none ancestor hides text field");
            Assert.That(FfxuKeys.IsVisibleTextInput(inner), Is.False, "display:none ancestor hides inner input");
            container.style.display = DisplayStyle.Flex;
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.True, "restored display:flex counts again");

            // visibility: hidden on ancestor
            container.style.visibility = Visibility.Hidden;
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.False, "visibility:hidden ancestor hides text field");
            container.style.visibility = Visibility.Visible;

            // opacity: 0 on ancestor
            container.style.opacity = 0f;
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.False, "zero-opacity ancestor hides text field");
            container.style.opacity = 1f;

            // off-screen translate (OptionsPanel.Move / BugReports / PauseView)
            OptionsPanel.Move(container, false);
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.False, "off-screen translated ancestor hides text field");
            Assert.That(FfxuKeys.IsVisibleTextInput(inner), Is.False, "off-screen translated ancestor hides inner input");
            Assert.That(FfxuKeys.ShouldRejectFocus(tf, warming: false), Is.True, "FocusIn guard rejects off-screen field when not warming");
            Assert.That(FfxuKeys.ShouldRejectFocus(tf, warming: true), Is.False, "FocusIn guard allows off-screen field during boot warm-up");
            OptionsPanel.Move(container, true);
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.True, "moved back on screen counts again");
            Assert.That(FfxuKeys.ShouldRejectFocus(tf, warming: false), Is.False, "FocusIn guard allows visible on-screen field");

            // read-only field still rejected even when visible
            tf.isReadOnly = true;
            Assert.That(FfxuKeys.IsVisibleTextInput(tf), Is.False, "read-only field never counts");
        }

        [Test]
        public void SetInputFocusableAndDisableFocusRecursiveClearNestedFocusables()
        {
            var tf = new TextField();
            var inner = tf.Q(className: TextField.inputUssClassName);
            var textEl = inner?.Q<TextElement>();

            FfxuKeys.SetInputFocusable(tf, false);
            Assert.That(tf.focusable, Is.False);
            if (inner != null) Assert.That(inner.focusable, Is.False);
            if (textEl != null) Assert.That(textEl.focusable, Is.False);

            FfxuKeys.SetInputFocusable(tf, true);
            Assert.That(tf.focusable, Is.True);
            if (inner != null) Assert.That(inner.focusable, Is.True);
            if (textEl != null) Assert.That(textEl.focusable, Is.True);

            var scroll = new ScrollView();
            FfxuKeys.DisableFocusRecursive(scroll);
            Assert.That(scroll.focusable, Is.False);
            Assert.That(scroll.verticalScroller.slider.focusable, Is.False);
            Assert.That(scroll.horizontalScroller.slider.focusable, Is.False);
        }

        [Test]
        public void DisableFocusRecursiveKeepsAListViewsFocusDelegate()
        {
            // A ListView's Focus() goes to its scroll view's content (delegatesFocus): turning that off left the save
            // screens' list without focus, so Enter and the pad's South chose nothing (review of B139).
            var list = new ListView();
            var scroll = list.Q<ScrollView>();
            FfxuKeys.DisableFocusRecursive(list);
            Assert.That(list.focusable, Is.False, "the list itself is off until its owner turns it on");
            Assert.That(scroll.contentContainer.focusable, Is.True, "the list's focus delegate stays focusable");
            Assert.That(scroll.verticalScroller.slider.focusable, Is.False, "its scroll bars take no focus");
            Assert.That(scroll.horizontalScroller.slider.focusable, Is.False);
        }

        [Test]
        public void AScrolledFarDownListIsStillOnScreen()
        {
            // ScrollView scrolls by translating its content; a long list scrolled past 10000 px is not hidden.
            var root = new VisualElement();
            var scroll = new ScrollView();
            var row = new Button();
            scroll.Add(row);
            root.Add(scroll);
            scroll.contentContainer.style.translate = new Translate(0, -16000);
            Assert.That(FfxuKeys.IsElementVisibleOnScreen(row), Is.True, "scrolled content counts as on screen");
            OptionsPanel.Move(scroll, false);
            Assert.That(FfxuKeys.IsElementVisibleOnScreen(row), Is.False, "a moved-away scroll view is still hidden");
        }

        [Test]
        public void HeldKeysAndPadButtonsAtCaptureReleaseStayBlockedUntilReleased()
        {
            try
            {
                FfxuKeys.ClearBlocked();

                // At frame 10, view releases capture while M, W and R3 are held (and M was pressed on frame 10).
                FfxuKeys.BlockKey(Key.M, 10);
                FfxuKeys.BlockKey(Key.W, 10);
                FfxuKeys.BlockPad(FfxuKeys.PadRightStick, 10);

                // Same frame (10): blocked even if wasPressedThisFrame is true.
                Assert.That(FfxuKeys.IsKeyBlocked(Key.M, isPressed: true, wasPressedThisFrame: true, frame: 10), Is.True, "M blocked on release frame");
                Assert.That(FfxuKeys.IsKeyBlocked(Key.W, isPressed: true, wasPressedThisFrame: false, frame: 10), Is.True, "W blocked on release frame");
                Assert.That(FfxuKeys.IsPadBlocked(FfxuKeys.PadRightStick, isPressed: true, wasPressedThisFrame: true, frame: 10), Is.True, "R3 blocked on release frame");
                // Unrelated key is not blocked.
                Assert.That(FfxuKeys.IsKeyBlocked(Key.Minus, isPressed: true, wasPressedThisFrame: true, frame: 10), Is.False, "unrelated key stays free");

                // Next frame (11): still held -> still blocked.
                Assert.That(FfxuKeys.IsKeyBlocked(Key.M, isPressed: true, wasPressedThisFrame: false, frame: 11), Is.True, "M still held");
                Assert.That(FfxuKeys.IsKeyBlocked(Key.W, isPressed: true, wasPressedThisFrame: false, frame: 11), Is.True, "W still held");
                Assert.That(FfxuKeys.IsPadBlocked(FfxuKeys.PadRightStick, isPressed: true, wasPressedThisFrame: false, frame: 11), Is.True, "R3 still held");

                // Frame 12: released -> unblocked.
                Assert.That(FfxuKeys.IsKeyBlocked(Key.M, isPressed: false, wasPressedThisFrame: false, frame: 12), Is.False, "M released");
                Assert.That(FfxuKeys.IsKeyBlocked(Key.W, isPressed: false, wasPressedThisFrame: false, frame: 12), Is.False, "W released");
                Assert.That(FfxuKeys.IsPadBlocked(FfxuKeys.PadRightStick, isPressed: false, wasPressedThisFrame: false, frame: 12), Is.False, "R3 released");

                // Frame 13: fresh press -> free.
                Assert.That(FfxuKeys.IsKeyBlocked(Key.M, isPressed: true, wasPressedThisFrame: true, frame: 13), Is.False, "fresh M after release");
                Assert.That(FfxuKeys.IsPadBlocked(FfxuKeys.PadRightStick, isPressed: true, wasPressedThisFrame: true, frame: 13), Is.False, "fresh R3 after release");

                // Release + re-press on a later frame without intermediate poll also unblocks.
                FfxuKeys.BlockKey(Key.M, 20);
                Assert.That(FfxuKeys.IsKeyBlocked(Key.M, isPressed: true, wasPressedThisFrame: true, frame: 21), Is.False, "fresh press on later frame unblocks");
            }
            finally
            {
                FfxuKeys.ClearBlocked();
            }
        }
    }
}
