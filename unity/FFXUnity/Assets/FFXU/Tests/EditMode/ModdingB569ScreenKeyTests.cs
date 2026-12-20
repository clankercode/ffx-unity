// FFXU (lane B569, screen-keys-vs-mods): the owner's report of 2026-12-18, "[T] key doesn't work for grid stats".
// Smarter Autobattle's pause key had T: P is FFXU's, T was its next choice, and nothing said T was the Sphere Grid's.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FFXU.Modding;
using NUnit.Framework;
using Key = UnityEngine.InputSystem.Key;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // T and G are the Sphere Grid's (FfxuKeys.ScreenKeys): the bind is refused, the mod goes on to a later choice,
        // its panel names the key it got, that key pauses and resumes, and the grid keeps T and G with the mod loaded.
        [Test]
        public void B569SmarterAutobattleLeavesTheGridsKeysAndNamesTheOneItTook()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            try
            {
                var services = new SabKeyServices();
                var host = SabHostOn(services, Path.Combine(_dir, "screen-keys-data"));
                Assert.That(FFXU.Runtime.ModKeys.Holder(Key.T), Is.Null, "T is the Sphere Grid's (Grid Stats)");
                Assert.That(FFXU.Runtime.ModKeys.Holder(Key.G), Is.Null, "and G is (Auto-fill)");
                Assert.That(FFXU.Runtime.FfxuKeys.ModConflict(services.Prefs, Key.T), Is.EqualTo("FFXU: Sphere Grid (Grid Stats)"));
                Assert.That(FFXU.Runtime.FfxuKeys.ModConflict(services.Prefs, Key.G), Is.EqualTo("FFXU: Sphere Grid (Auto-fill)"));
                var root = new VisualElement();
                using var view = new FFXU.Runtime.UI.SphereGridView(root);
                Assert.That(FFXU.Runtime.UI.SphereGridView.StatsKeyFreeForTest, Is.True, "the stats key is the grid's with the mod loaded");
                Assert.That(FFXU.Runtime.UI.SphereGridView.AutoKeyFreeForTest, Is.True, "and Auto-fill's");
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats [T]"), "the title names a key that works");
                Assert.That(view.StatsButtonTextForTest, Is.EqualTo("Stats [T]"), "so does the toolbar button");
                Assert.That(view.AutoButtonTextForTest, Is.EqualTo("Auto-fill [G]"));

                FFXU.Runtime.ModKeys.Entry Entry(string name) =>
                    FFXU.Runtime.ModKeys.Entries.FirstOrDefault(e => e.ModId == Sab && e.Name == name)!;
                var pause = Entry("pause");
                var step = Entry("step");
                Assert.That(pause, Is.Not.Null, "the mod's pause key is bound (P is FFXU's, T the Sphere Grid's: it takes a later choice)");
                Assert.That(step, Is.Not.Null, "the mod's step key is bound");
                Assert.That(pause.Key, Is.Not.EqualTo(Key.T), "the pause key is not the Sphere Grid's");
                Assert.That(pause.Key, Is.Not.EqualTo(Key.G));
                Assert.That(pause.Key, Is.Not.EqualTo(Key.P), "P is held by FFXU (Pause game, free camera, lane B497)");
                Assert.That(step.Key, Is.Not.EqualTo(Key.T), "the step key is not the Sphere Grid's either");
                Assert.That(step.Key, Is.Not.EqualTo(Key.G));
                Assert.That(pause.Key, Is.Not.EqualTo(step.Key), "two actions, two keys");
                foreach (var screen in FFXU.Runtime.FfxuKeys.ScreenKeys)
                {
                    Assert.That(pause.Key, Is.Not.EqualTo(screen.Key), "the pause key is no screen's (" + screen.Screen + ")");
                    Assert.That(step.Key, Is.Not.EqualTo(screen.Key), "nor the step key");
                }
                string pauseKey = FFXU.Runtime.FfxuKeys.KeyName(pause.Key);
                string stepKey = FFXU.Runtime.FfxuKeys.KeyName(step.Key);
                int PauseButton() => ItemIndex(SabWindow("panel"), "pause");
                Assert.That(PauseButton(), Is.GreaterThanOrEqualTo(0), "the panel's pause button has an id");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Is.EqualTo("Pause [" + pauseKey + "]"),
                    "the panel names the key that is bound");
                Assert.That(SabWindow("panel").Items[PauseButton() + 1].Text, Is.EqualTo("Step 1 Turn [" + stepKey + "]"), "and Step's");

                // the bound key pauses and resumes
                host.BoundKey(Sab, "pause");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Resume"), "the pause key pauses");
                Assert.That(services.Held, Is.True, "and holds the game's turn");
                host.BoundKey(Sab, "pause");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Pause"), "and resumes");
                TestContext.Out.WriteLine($"bound with the mod on its own: pause [{pauseKey}], step [{stepKey}]");
                Assert.That(SabErrors(), Is.Empty);
            }
            finally { FFXU.Runtime.ModKeys.Release(Sab); }
        }

        // Input System 1.20.1 internals: the update step the system is in, and the step a device's state last changed
        // in. The player's update copies the first onto the second before a state change lands; the editor's does not.
        private static readonly FieldInfo UpdateStep = typeof(InputSystem).Assembly
            .GetType("UnityEngine.InputSystem.LowLevel.InputUpdate").GetField("s_UpdateStepCount", BindingFlags.Public | BindingFlags.Static);
        private static readonly FieldInfo DeviceStep = typeof(InputDevice)
            .GetField("m_CurrentUpdateStepCount", BindingFlags.NonPublic | BindingFlags.Instance);

        // A real T, with the mod loaded: T is the grid's, the grid reads it and it opens the stats panel; with the free
        // camera's key moved onto T, the grid leaves the key alone and its labels leave "[T]" out. (Lane B569 review.)
        //
        // The lane had dropped its T-press test for "EditMode cannot press a real T", and was close: in edit mode the
        // Input System runs editor updates only (a Dynamic or Manual update does nothing there), and that path never
        // stamps a device with the step its state changed in (InputManager.FlipBuffersForDeviceIfNecessary), so
        // wasPressedThisFrame stays false however the state got there. PlayerFrame below runs the editor's update, puts
        // that stamp on the device (what the player's update does for it) and writes the state to the device itself.
        [Test]
        public void B569TheStatsKeyOpensThePanelWithSmarterAutobattleLoaded()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            var prefs = FFXU.Runtime.UserSettings.Current;
            bool statsWasOpen = prefs.SphereGridStatsOpen;
            var action = FFXU.Runtime.FfxuAction.FreeCamera;
            var was = FFXU.Runtime.FfxuKeys.KeyOf(prefs, action);
            Keyboard keyboard = null;
            try
            {
                Assert.That(UpdateStep, Is.Not.Null, "InputUpdate.s_UpdateStepCount (Input System 1.20.1)");
                Assert.That(DeviceStep, Is.Not.Null, "InputDevice.m_CurrentUpdateStepCount (Input System 1.20.1)");
                var services = new SabKeyServices();
                SabHostOn(services, Path.Combine(_dir, "screen-keys-press-data"));
                var root = new VisualElement();
                using var view = new FFXU.Runtime.UI.SphereGridView(root);
                view.StatsPanelOpen = false; // whatever an earlier test left in the sandbox's settings
                keyboard = InputSystem.AddDevice<Keyboard>("B569StatsKeyKb");
                keyboard.MakeCurrent();
                var kb = keyboard;
                void Frame(params Key[] down) => PlayerFrame(kb, down);
                Frame(); // idle: the new keyboard's first state is not a press
                Assert.That(view.StatsPanelOpen, Is.False, "collapsed to start");
                Frame(Key.T);
                Assert.That(kb.tKey.wasPressedThisFrame, Is.True, "T is down in this frame");
                Assert.That(view.ReadLetterKeysForTest(), Is.True, "T is the grid's with the mod loaded: the grid reads it");
                Assert.That(view.StatsPanelOpen, Is.True, "and it opens the stats panel");
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▾ Grid Stats [T]"), "the title names a key that works");
                Frame();
                Assert.That(kb.tKey.wasPressedThisFrame, Is.False, "T let go: a new frame, and no press in it");
                Assert.That(view.ReadLetterKeysForTest(), Is.False, "nothing to read");
                Assert.That(view.StatsPanelOpen, Is.True, "and the panel stays");
                Frame(Key.T);
                Assert.That(view.ReadLetterKeysForTest(), Is.True, "T again closes it");
                Assert.That(view.StatsPanelOpen, Is.False);
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats [T]"));

                // somebody else's: the free camera's key moves onto T, and the grid leaves the key alone. T is let go
                // first: a key that is down again with the state it had last frame is no change, so no press.
                Assert.That(FFXU.Runtime.FfxuKeys.Bind(prefs, action, Key.T, out var conflict), Is.True, conflict);
                try
                {
                    Assert.That(FFXU.Runtime.UI.SphereGridView.StatsKeyFreeForTest, Is.False, "an FFXU action on T: the grid gives the key up");
                    view.RefreshKeyHintsForTest();
                    Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats"), "the title names a key only when it works");
                    Assert.That(view.StatsButtonTextForTest, Is.EqualTo("Stats"), "so does the toolbar button");
                    Frame();
                    Assert.That(kb.tKey.isPressed, Is.False, "T is up before it is pressed again");
                    Frame(Key.T);
                    Assert.That(kb.tKey.wasPressedThisFrame, Is.True, "T is down in this frame");
                    Assert.That(view.ReadLetterKeysForTest(), Is.False, "T is the free camera's: the grid does not read it");
                    Assert.That(view.StatsPanelOpen, Is.False, "and the panel stays closed");
                    Frame();
                    Assert.That(view.ReadLetterKeysForTest(), Is.False, "T let go: nothing to read either way");
                }
                finally
                {
                    Assert.That(FFXU.Runtime.FfxuKeys.Bind(prefs, action, was, out var back), Is.True, back);
                }
                Assert.That(SabErrors(), Is.Empty);
            }
            finally
            {
                if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
                prefs.SphereGridStatsOpen = statsWasOpen; // the panel's toggles saved it: back for the next test
                InputSystem.Update(); // the editor's own update again, as the other tests expect
                FFXU.Runtime.ModKeys.Release(Sab);
            }
        }

        /// <summary>
        /// One frame of a test keyboard in edit mode: the editor's update (a new step), the device stamped with that
        /// step (see <see cref="B569TheStatsKeyOpensThePanelWithSmarterAutobattleLoaded"/>), and the state written
        /// straight onto the device (InputState.Change, the way the Input System's own tests press keys). Each call
        /// is a new frame: a press is "this frame" in the call it was made and no later one. The keyboard is the
        /// current one again after the update, which may have made the editor's own keyboard current. As in play, a
        /// key that is down again with the state it had in the frame before is no change and so no new press: let it
        /// go (a frame without it) between two presses.
        /// </summary>
        private static void PlayerFrame(Keyboard keyboard, params Key[] down)
        {
            InputSystem.Update();
            keyboard.MakeCurrent();
            DeviceStep.SetValue(keyboard, UpdateStep.GetValue(null));
            InputState.Change(keyboard, new KeyboardState(down), InputUpdateType.Editor);
        }

        /// <summary>A copy of a bundled mod in the test's mods folder, where it shadows the bundled one: the player's
        /// own copy, with room for a settings.toml next to it.</summary>
        private void CopyBundled(string id)
        {
            string from = Path.Combine(Application.streamingAssetsPath, "mods", id);
            string to = Path.Combine(_dir, id);
            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                string target = Path.Combine(to, file.Substring(from.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }

        private void SaveSabKeys(string text)
        {
            File.WriteAllText(Path.Combine(_dir, Sab, ModHost.SettingsFile), text);
        }

        private static FFXU.Runtime.ModKeys.Entry SabEntry(string name) =>
            FFXU.Runtime.ModKeys.Entries.FirstOrDefault(e => e.ModId == Sab && e.Name == name);

        private string PanelText(int row) => SabWindow("panel").Items[ItemIndex(SabWindow("panel"), "pause") + row].Text;

        // A key the player saved for the action in the mod's settings.toml that FFXU now keeps (T is the Sphere Grid's
        // since B569): the action ends without a key, T is not taken, the mod runs on (no error), its panel names no
        // key it does not have, and the mod's log says who holds T. A free key in the same file binds it again when the
        // mod is read again (which is also what saving the file in play does). Settings › Controls lists mod keys; the
        // rebind is the mod's own settings.toml.
        [Test]
        public void B569ASavedKeyTheGridKeepsLeavesTheActionUnboundAndTheLogNamesTheHolder()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            try
            {
                CopyBundled(Sab);
                SaveSabKeys("[keys]\npause = \"T\"\n");
                var services = new SabKeyServices();
                var host = SabHostOn(services, Path.Combine(_dir, "screen-keys-saved-data"));
                var mod = host.Find(Sab);
                Assert.That(mod.Running, Is.True, mod.Error);
                Assert.That(FFXU.Runtime.ModKeys.Holder(Key.T), Is.Null, "T stays the Sphere Grid's: nothing was taken");
                Assert.That(SabEntry("pause"), Is.Null, "pause has no key");
                Assert.That(SabEntry("step"), Is.Not.Null, "Step keeps its own");
                Assert.That(PanelText(0), Is.EqualTo("Pause"), "the panel names no key the mod does not have");
                Assert.That(PanelText(1), Is.EqualTo("Step 1 Turn [O]"), "and Step's");
                string log = string.Join("\n", services.Logs(Sab));
                Assert.That(log, Does.Contain("no key for 'pause': T is held by FFXU: Sphere Grid (Grid Stats)"),
                    "the mod's log says the action has no key and who holds the saved one");
                Assert.That(log, Does.Contain("settings.toml"), "and where to pick another");
                Assert.That(SabErrors(), Is.Empty, "no exception: the mod runs");

                // the player picks a free key in the same file: read again, the mod takes it and names it
                SaveSabKeys("[keys]\npause = \"Y\"\n");
                host.Reload(Sab);
                mod = host.Find(Sab);
                Assert.That(mod, Is.Not.Null);
                Assert.That(mod.Running, Is.True, mod.Error);
                Assert.That(FFXU.Runtime.ModKeys.Holder(Key.Y), Does.StartWith("mod "), "pause is on the player's key now");
                Assert.That(SabEntry("pause")!.Key, Is.EqualTo(Key.Y));
                Assert.That(PanelText(0), Is.EqualTo("Pause [Y]"));
                Assert.That(FFXU.Runtime.ModKeys.Holder(Key.T), Is.Null, "T was never taken");
                Assert.That(services.Logs(Sab), Has.Some.Contains("key for 'pause': Y, the player's own (settings.toml)"));
                Assert.That(SabErrors(), Is.Empty);
            }
            finally { FFXU.Runtime.ModKeys.Release(Sab); }
        }

        // A typical settings file: every bundled mod on (the mix tracker has K, U, J, O and I; the encounter counter
        // H) and the player's FFXU keys moved (pause onto Y, free as shipped; another action onto P). Pause and Step
        // each get a key of their own, neither is a screen's, and the panel names both. (Step's choices were O, L, Y:
        // with pause on L it had none left.)
        [Test]
        public void B569PauseAndStepEachGetAKeyWithEveryModOnAndPauseMovedOntoY()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            try
            {
                var services = new SabKeyServices();
                foreach (var (mod, name, key, label) in new[]
                {
                    ("mix-tracker", "Mix Tracker", "K", "Toggle"), ("mix-tracker", "Mix Tracker", "U", "Scroll up"),
                    ("mix-tracker", "Mix Tracker", "J", "Scroll down"), ("mix-tracker", "Mix Tracker", "O", "Collapse"),
                    ("mix-tracker", "Mix Tracker", "I", "Switch view"), ("encounters", "Encounter Counter", "H", "Show or hide"),
                })
                    Assert.That(FFXU.Runtime.ModKeys.Bind(services.Prefs, mod, name, "k" + key, key, label), Is.Null, key + " is the mod's");
                // FFXU's pause key onto Y, and another FFXU action onto the P the mod asks for first
                services.Prefs.FfxuKeyBindings = new[]
                {
                    new FFXU.Runtime.FfxuKeyBinding { Id = "pause-game", Key = "Y" }, new FFXU.Runtime.FfxuKeyBinding { Id = "free-camera", Key = "P" },
                };
                SabHostOn(services, Path.Combine(_dir, "screen-keys-typical-data"));
                var pause = SabEntry("pause");
                var step = SabEntry("step");
                Assert.That(pause, Is.Not.Null, "pause is bound (P and Y are FFXU's now: L)");
                Assert.That(step, Is.Not.Null, "Step is bound (O the mix tracker's, L pause's, Y FFXU's: Numpad0)");
                Assert.That(pause.Key, Is.Not.EqualTo(step.Key), "two actions, two keys");
                Assert.That(pause.Key, Is.Not.EqualTo(Key.Y), "not the key FFXU was moved onto");
                Assert.That(step.Key, Is.Not.EqualTo(Key.Y));
                Assert.That(step.Key, Is.Not.EqualTo(Key.O), "not another mod's");
                foreach (var screen in FFXU.Runtime.FfxuKeys.ScreenKeys)
                {
                    Assert.That(pause.Key, Is.Not.EqualTo(screen.Key), "the pause key is no screen's (" + screen.Screen + ")");
                    Assert.That(step.Key, Is.Not.EqualTo(screen.Key), "nor the step key (" + screen.Screen + ")");
                }
                Assert.That(PanelText(0), Is.EqualTo("Pause [" + FFXU.Runtime.FfxuKeys.KeyName(pause.Key) + "]"), "the panel names the key it got");
                Assert.That(PanelText(1), Is.EqualTo("Step 1 Turn [" + FFXU.Runtime.FfxuKeys.KeyName(step.Key) + "]"));
                TestContext.Out.WriteLine($"typical settings: pause [{pause.Key}], step [{step.Key}]");
                Assert.That(SabErrors(), Is.Empty);
            }
            finally { FFXU.Runtime.ModKeys.Release(Sab); FFXU.Runtime.ModKeys.Release("mix-tracker"); FFXU.Runtime.ModKeys.Release("encounters"); }
        }
    }
}
