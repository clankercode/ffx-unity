// FFXU (lane B569, screen-keys-vs-mods): the owner's report of 2026-12-18, "[T] key doesn't work for grid stats".
// Smarter Autobattle's pause key had T: P is FFXU's, T was its next choice, and nothing said T was the Sphere Grid's.
using System.IO;
using System.Linq;
using NUnit.Framework;
using Key = UnityEngine.InputSystem.Key;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // T and G are the Sphere Grid's (FfxuKeys.ScreenKeys): the bind is refused, the mod goes on to a later choice,
        // its panel names the key it got, that key pauses and resumes, and the grid keeps T and G with the mod loaded.
        // A real T press is not had in EditMode: the parameterless InputSystem.Update() there is an editor update,
        // which does not fill a button's wasPressedThisFrame (Input System 1.20.1, and Update takes no update type).
        // The press is the live self-test's (--selftest-sphere-grid=stats, which taps T).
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
    }
}
