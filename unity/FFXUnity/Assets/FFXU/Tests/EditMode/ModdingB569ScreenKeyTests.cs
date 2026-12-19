// FFXU (lane B569, screen-keys-vs-mods): the owner's report of 2026-12-18, "[T] key doesn't work for grid stats".
// Smarter Autobattle's pause key had T: P is FFXU's, T was its next choice, and nothing said T was the Sphere Grid's.
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Key = UnityEngine.InputSystem.Key;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // In EditMode the parameterless InputSystem.Update() is an editor update, which does not fill a button's
        // wasPressedThisFrame; a manual update, as a player loop runs, does (the Input System's own test fixture
        // removes the editor update type for the same reason).
        private static void StepInput()
        {
            try { InputSystem.Update(InputUpdateType.Manual); }
            catch (InvalidOperationException) { InputSystem.Update(InputUpdateType.Dynamic); }
        }

        // T and G are the Sphere Grid's now (FfxuKeys.ScreenKeys): the bind is refused, the mod goes on to a later
        // choice, its panel names the key it got, and that key pauses and resumes.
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
                Assert.That(pause.Key, Is.Not.EqualTo(step.Key), "two actions, two keys");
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

        // The report itself: T pressed on the Sphere Grid with the mod loaded opens the stats panel, and the labels
        // name T and G because the keys are the grid's.
        [Test]
        public void B569TheStatsKeyOpensThePanelWithSmarterAutobattleLoaded()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            var behaviour = InputSystem.settings.backgroundBehavior;
            Keyboard keyboard = null;
            try
            {
                var services = new SabKeyServices();
                var host = SabHostOn(services, Path.Combine(_dir, "screen-keys-press-data"));
                var root = new VisualElement();
                using var view = new FFXU.Runtime.UI.SphereGridView(root);
                Assert.That(FFXU.Runtime.UI.SphereGridView.StatsKeyFreeForTest, Is.True, "no mod holds T with Smarter Autobattle on");
                Assert.That(FFXU.Runtime.UI.SphereGridView.AutoKeyFreeForTest, Is.True, "or G");
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats [T]"), "the title names the key that works");
                Assert.That(view.StatsButtonTextForTest, Is.EqualTo("Stats [T]"), "so does the toolbar button");
                Assert.That(view.AutoButtonTextForTest, Is.EqualTo("Auto-fill [G]"));

                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                keyboard = InputSystem.AddDevice<Keyboard>("B569StatsKeyKb");
                keyboard.MakeCurrent();
                StepInput(); // an idle frame first: the new keyboard is current with nothing pressed
                // A button notes its presses only from its first wasPressedThisFrame read (the grid reads T every
                // frame it is open), so the test reads it once before it presses.
                Assert.That(keyboard.tKey.wasPressedThisFrame, Is.False, "T is up before the test presses it");
                bool Press()
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    StepInput();
                    Assert.That(Keyboard.current, Is.SameAs(keyboard), "the test's keyboard is the current one");
                    Assert.That(keyboard.tKey.isPressed, Is.True, "T is down");
                    return keyboard.tKey.wasPressedThisFrame;
                }
                void LetGo()
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    StepInput();
                }
                Assert.That(Press(), Is.True, "T is down this frame");
                Assert.That(view.ReadLetterKeysForTest(), Is.True, "T is the grid's: it opens the stats panel");
                Assert.That(view.StatsPanelOpen, Is.True);
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▾ Grid Stats [T]"));
                LetGo();
                Assert.That(view.ReadLetterKeysForTest(), Is.False, "T let go: nothing to read");
                Assert.That(view.StatsPanelOpen, Is.True, "and the panel stays");
                Assert.That(Press(), Is.True, "T is down again");
                Assert.That(view.ReadLetterKeysForTest(), Is.True, "T again closes it");
                LetGo();
                Assert.That(view.StatsPanelOpen, Is.False);
                Assert.That(view.StatsHeaderTextForTest, Is.EqualTo("▸ Grid Stats [T]"));
                Assert.That(SabErrors(), Is.Empty);
            }
            finally
            {
                if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = behaviour;
                FFXU.Runtime.ModKeys.Release(Sab);
            }
        }
    }
}
