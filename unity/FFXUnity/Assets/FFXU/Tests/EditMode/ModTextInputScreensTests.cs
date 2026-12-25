// FFXU (lane B597, mp-text-input): FFXU's own screens that read the keyboard themselves, with a mod window's text field
// having the keys over them: nothing typed there moves, applies or closes anything under it.
using System;
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Operations;
using FFXU.Runtime.UI;
using FFXU.Tests.EditMode;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>The stage's host as the running game's, for a screen that asks <see cref="GameHost.Instance"/>.</summary>
        private sealed class RunningHost : IDisposable
        {
            private readonly object _before;
            private static PropertyInfo Property => typeof(GameHost).GetProperty("Instance", AnyMember);

            internal RunningHost(TypeStage s)
            {
                FrameCall.Set(s.Game, "<Game>k__BackingField", s.Native);
                FrameCall.Set(s.Game, "<Started>k__BackingField", true);
                _before = Property.GetValue(null);
                Property.SetValue(null, s.Game);
            }

            public void Dispose() => Property.SetValue(null, _before);
        }

        /// <summary>The Input System's player updates in the editor: without them no key is ever "pressed this frame".</summary>
        private sealed class PlayerUpdates : IDisposable
        {
            internal PlayerUpdates() => InputSystem.settings.SetInternalFeatureFlag("RUN_PLAYER_UPDATES_IN_EDIT_MODE", true);
            public void Dispose() => InputSystem.settings.SetInternalFeatureFlag("RUN_PLAYER_UPDATES_IN_EDIT_MODE", false);
        }

        /// <summary>A key goes down on the keyboard, the screen has its frame, and the key goes up again.</summary>
        private static void PressOver(TypeStage s, Action frame, Key key)
        {
            s.Hold(key);
            frame();
            s.Hold();
            frame();
        }

        /// <summary>The typing leaves the screen alone; once the field lets go the same keys are the screen's again.</summary>
        private static void KeysAreTheFieldsThenTheScreens(TypeStage s, Action frame, Func<bool> open, Func<int> cursor)
        {
            s.Click(s.Box("room", "code"));
            Assert.That(ModKeys.TextInputFocused, Is.True);
            frame();
            int at = cursor();
            foreach (var key in new[] { Key.S, Key.DownArrow, Key.D, Key.Space, Key.Enter, Key.Tab, Key.Backspace, Key.Escape })
            {
                PressOver(s, frame, key);
                Assert.That((open(), cursor()), Is.EqualTo((true, at)), key + " is the field's");
            }
            s.Views.TextsForTest.Leave();
            s.Tick();
            s.Tick();
            PressOver(s, frame, Key.S);
            Assert.That(cursor(), Is.Not.EqualTo(at), "the control: S is the screen's without a field");
            PressOver(s, frame, Key.Backspace);
            Assert.That(open(), Is.False, "and so is Backspace");
        }

        [Test]
        public void ModTextInputTypingLeavesTheOperationsMenuAlone()
        {
            using var s = Room();
            using var running = new RunningHost(s);
            using var edges = new PlayerUpdates();
            var go = new GameObject("operations under a field");
            int applied = 0;
            OperationRows.Button("Text input test", "one", "", () => applied++);
            OperationRows.Button("Text input test", "two", "", () => applied++);
            try
            {
                var menu = go.AddComponent<OperationsMenu>(); // Awake does not run in EditMode
                Assert.That(menu.Build(new VisualElement(), null), Is.True);
                menu.OpenForTest();
                KeysAreTheFieldsThenTheScreens(s, FrameCall.Of<Action>(menu, "Update"), () => menu.IsOpen, () => menu.Cursor);
                Assert.That(applied, Is.Zero);
            }
            finally
            {
                OperationRows.Remove("Text input test");
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ModTextInputTypingLeavesTheLauncherAlone()
        {
            using var s = Room();
            using var running = new RunningHost(s);
            using var edges = new PlayerUpdates();
            var go = new GameObject("launcher under a field");
            try
            {
                var launcher = go.AddComponent<DebugLauncher>();
                Assert.That(launcher.Build(new VisualElement()), Is.True);
                LauncherEntries.Add("text-input-a", "A", "", () => { });
                LauncherEntries.Add("text-input-b", "B", "", () => { });
                launcher.OpenForTest();
                KeysAreTheFieldsThenTheScreens(s, FrameCall.Of<Action>(launcher, "Update"), () => launcher.IsOpen, () => launcher.Cursor);
            }
            finally
            {
                LauncherEntries.Remove("text-input-a");
                LauncherEntries.Remove("text-input-b");
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private sealed class TypedOverTab : TestHelperTab
        {
            internal int Chosen;
            public override string Title => "Typed over";
            public override void Rows(System.Collections.Generic.List<TestRow> rows)
            {
                rows.Add(TestRow.Button("One", () => Chosen++));
                rows.Add(TestRow.Button("Two", () => Chosen++));
            }
        }

        [Test]
        public void ModTextInputTypingLeavesTheTestHelperAlone()
        {
            using var s = Room();
            using var running = new RunningHost(s);
            using var edges = new PlayerUpdates();
            var go = new GameObject("helper under a field");
            var tab = new TypedOverTab();
            TestHelperTabs.Add(tab);
            try
            {
                var helper = go.AddComponent<TestHelper>();
                Assert.That(helper.Build(new VisualElement()), Is.True);
                helper.OpenForTest();
                Assert.That(helper.SelectTab(tab.Title), Is.True);
                KeysAreTheFieldsThenTheScreens(s, FrameCall.Of<Action>(helper, "Update"), () => helper.IsOpen, () => helper.Cursor);
                Assert.That(tab.Chosen, Is.Zero);
            }
            finally
            {
                TestHelperTabs.Remove(tab.Title);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // These take the whole window's input as well; each asks for the field where it asks for the bug report's box.
        [TestCase("Debug/RoomGraph/RoomGraphView.cs", "private bool HandleOpenInput(")]
        [TestCase("Debug/AtelView/AtelView.cs", "private bool HandleInput()")]
        [TestCase("Debug/Editors/GameEditorWindow.cs", "TickOpen();")]
        [TestCase("UI/Ui.cs", "private bool TickOwnedSave(")]
        [TestCase("UI/Ui.cs", "internal void TickStoppedInput(")]
        public void ModTextInputIsAskedForByTheOtherScreens(string file, string method)
        {
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", file));
            int at = src.IndexOf(method, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThan(0), method);
            int box = src.IndexOf("if (BugReports.Active", at, StringComparison.Ordinal);
            Assert.That(src.Substring(box, 60), Does.StartWith("if (BugReports.Active || ModKeys.TextInputFocused) return"));
        }

        // The room map turns with the arrows and the sticks while it is open; its own keys ask for the field already.
        [Test]
        public void ModTextInputTypingDoesNotTurnTheRoomMap()
        {
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Map", "MapView.cs"));
            int read = src.IndexOf("private void ReadInput(", StringComparison.Ordinal);
            int turn = src.IndexOf("k.rightArrowKey.isPressed", read, StringComparison.Ordinal);
            Assert.That(read > 0 && turn > read, Is.True);
            Assert.That(src.Substring(read, turn - read), Does.Contain("!focused || consumed || ModKeys.TextInputFocused) return;"));
        }

        // The stopped game's screen covers the window: a field the player cannot see does not keep the keys from it.
        [Test]
        public void ModTextInputLetsGoWhenTheGameStops()
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Quiet();
            s.Quiet();
            Assert.That(s.FocusedId, Is.EqualTo("code"), "the control: no key for two seconds is no leaving");

            s.Type("ab");
            FrameCall.Set(s.Game, "<GameStopped>k__BackingField", true);
            s.Tick();
            s.Type("c");
            Assert.That((s.FocusedId, s.Input("room", "code").Text), Is.EqualTo(("code", "abc")), "the rest of a line being typed is still the field's");
            s.Quiet();
            s.Tick();
            Assert.That((s.FocusedId, s.Game.Captured, ModKeys.TextInputFocused), Is.EqualTo(((string)null, false, false)), "then the screen has the keys");
        }

        // Lane B610 (B597's follow-up a): whoever holds Backspace or moves the caret is typing. Esc, Enter and Tab end a line.
        [TestCase(KeyCode.Backspace, '\b', true)]
        [TestCase(KeyCode.Delete, '\u007f', true)]
        [TestCase(KeyCode.LeftArrow, '\0', true)]
        [TestCase(KeyCode.Home, '\0', true)]
        [TestCase(KeyCode.A, 'a', true)]
        [TestCase(KeyCode.Return, '\n', false)]
        [TestCase(KeyCode.KeypadEnter, '\n', false)]
        [TestCase(KeyCode.Tab, '\t', false)]
        [TestCase(KeyCode.Escape, '\u001b', false)]
        public void ModTextInputEveryEditingKeyKeepsTheFieldWhenTheGameStops(KeyCode code, char c, bool keeps)
        {
            using var s = Room();
            s.Click(s.Box("room", "code"));
            s.Type("abc");
            FrameCall.Set(s.Game, "<GameStopped>k__BackingField", true);
            s.Tick();
            for (int i = 0; i < 4; i++) // two and a half seconds of it, never one second without
            {
                s.Frame += 38;
                s.Key(code, c);
                s.Tick();
            }
            Assert.That(s.FocusedId, Is.EqualTo(keeps ? "code" : null), "while it is held");
            s.Quiet();
            s.Tick();
            Assert.That(s.FocusedId, Is.Null, "one second after the last key the screen has them");
        }

        [Test]
        public void ModTextInputAPasteKeepsTheFieldWhenTheGameStops()
        {
            using var s = Room();
            var box = s.Box("room", "code");
            s.Click(box);
            FrameCall.Set(s.Game, "<GameStopped>k__BackingField", true);
            s.Tick();
            GUIUtility.systemCopyBuffer = "z";
            for (int i = 0; i < 3; i++)
            {
                s.Frame += 38;
                using (var e = ValidateCommandEvent.GetPooled("Paste")) { e.target = box.Q<TextElement>(); box.SendEvent(e); }
                using (var e = ExecuteCommandEvent.GetPooled("Paste")) { e.target = box.Q<TextElement>(); box.SendEvent(e); }
                s.Tick();
            }
            Assert.That((s.FocusedId, s.Input("room", "code").Text), Is.EqualTo(("code", "zzz")));
        }

        // The game may stop while the player types a chat line: the rest of the line must not press the screen's buttons.
        [Test]
        public void ModTextInputTypingLeavesTheStoppedScreenAlone()
        {
            using var s = Room();
            FrameCall.Set(s.Game, "<GameStopped>k__BackingField", true);
            using var edges = new PlayerUpdates();
            var go = new GameObject("stopped screen under a field");
            PauseView pause = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                var stopped = new GameStoppedView();
                pause = new PauseView(s.Panel.Root, ui);
                FrameCall.Set(ui, "<Stopped>k__BackingField", stopped);
                FrameCall.Set(ui, "<Pause>k__BackingField", pause);
                int titles = 0;
                stopped.LoadSaveRequested += () => titles++;
                stopped.ReturnToTitleRequested += () => titles++;
                stopped.ShowStopped("test", "", false);
                Action frame = () => ui.TickStoppedInput(s.Game, s.Native);

                s.Click(s.Box("room", "code"));
                foreach (var key in new[] { Key.C, Key.Space, Key.Enter, Key.Tab, Key.S, Key.DownArrow, Key.Escape })
                {
                    PressOver(s, frame, key);
                    Assert.That((stopped.Cursor, titles, pause.Blocking), Is.EqualTo((0, 0, false)), key + " is the field's");
                }
                s.Views.TextsForTest.Leave();
                s.Tick();
                s.Tick();
                PressOver(s, frame, Key.DownArrow);
                Assert.That(stopped.Cursor, Is.Not.Zero, "the control: the arrows are the screen's without a field");
                stopped.SetCursor(0);
                PressOver(s, frame, Key.Enter);
                Assert.That(titles, Is.EqualTo(1), "and Enter presses its button");
            }
            finally
            {
                pause?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
