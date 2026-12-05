// FFXU (lane B44, debug-launcher): the launcher's key, its entries and its window.
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class DebugLauncherTests
    {
        private GameObject _host;

        [TearDown]
        public void TearDown()
        {
            if (_host != null) Object.DestroyImmediate(_host);
            LauncherEntries.Remove("test-a");
            LauncherEntries.Remove("test-b");
            LauncherEntries.Remove("test-toggle");
            LauncherEntries.Remove("test-refused");
        }

        private (DebugLauncher launcher, VisualElement root) Built()
        {
            _host = new GameObject("launcher test");
            var launcher = _host.AddComponent<DebugLauncher>(); // Awake does not run in EditMode
            var root = new VisualElement();
            Assert.That(launcher.Build(root), Is.True);
            return (launcher, root);
        }

        private static void Click(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(EventBase) }, null);
            Assert.That(invoke, Is.Not.Null, "Clickable.Invoke(EventBase)");
            using (var click = ClickEvent.GetPooled())
            {
                click.target = button;
                invoke.Invoke(button.clickable, new object[] { click });
            }
        }

        [Test]
        public void TildeIsAFixedWithheldReservedDeveloperKey()
        {
            var info = FfxuKeys.Info(FfxuAction.DebugLauncher);
            Assert.That(info.Default, Is.EqualTo(Key.Backquote));
            Assert.That(info.Rebindable, Is.False, "fixed, as F12");
            Assert.That(info.Withheld, Is.True, "the game never gets it");
            Assert.That(info.Fixed, Is.EqualTo("~"), "the Controls page shows ~");
            Assert.That(FfxuKeys.Reserved(Key.Backquote), Is.True, "no rebind may take it");
            Assert.That(FfxuKeys.Withheld(Key.Backquote), Is.True);
            Assert.That(GameInput.OwnKey(Key.Backquote), Is.True);
            Assert.That(ScanCode.Of(Key.Backquote), Is.EqualTo(DebugLauncher.TildeScan), "DIK 0x29");
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, Key.Backquote), Does.Contain("reserved"));
            Assert.That(FfxuKeys.GameConflict(prefs, DebugLauncher.TildeScan), Does.Contain("reserved"), "no game action onto ~ either");
        }

        [Test]
        public void TheGamesDefaultTableLeavesTildeFree()
        {
            // the game's own bindings (ffxKeyBinding, defaults): nothing is on DIK 0x29, so taking it costs the player nothing
            var prefs = new UserSettings();
            foreach (var (action, name) in GameInput.KeyActions)
                Assert.That(GameInput.ControlOf(prefs, action, false), Is.Not.EqualTo(DebugLauncher.TildeScan), name);
        }

        [Test]
        public void EntriesAreAddedWithOneCallAndReplacedById()
        {
            int before = LauncherEntries.Entries.Count, version = LauncherEntries.Version;
            int opened = 0;
            LauncherEntries.Add("test-a", "Test A", "One line.", () => opened++);
            LauncherEntries.Add("test-b", "Test B", "Another line.", () => { });
            Assert.That(LauncherEntries.Entries.Count, Is.EqualTo(before + 2));
            Assert.That(LauncherEntries.Version, Is.GreaterThan(version));
            LauncherEntries.Add("test-a", "Test A again", "Replaced.", () => opened += 10);
            Assert.That(LauncherEntries.Entries.Count, Is.EqualTo(before + 2), "same id: replaced, not added");
            Assert.That(LauncherEntries.Find("test-a").Name, Is.EqualTo("Test A again"));
            int a = -1, b = -1;
            for (int i = 0; i < LauncherEntries.Entries.Count; i++)
            {
                if (LauncherEntries.Entries[i].Id == "test-a") a = i;
                if (LauncherEntries.Entries[i].Id == "test-b") b = i;
            }
            Assert.That(a, Is.LessThan(b), "a replaced entry keeps its place");
            LauncherEntries.Find("test-a").Open();
            Assert.That(opened, Is.EqualTo(10));
        }

        [Test]
        public void AToggleShowsItsStateAndStaysOpen()
        {
            bool on = false;
            var e = LauncherEntries.Toggle("test-toggle", "Thing", "Shows a thing.", () => on, v => on = v);
            Assert.That(e.StaysOpen, Is.True);
            Assert.That(LauncherEntries.Line(e), Is.EqualTo("Thing  ·  Off"));
            e.Open();
            Assert.That(on, Is.True);
            Assert.That(LauncherEntries.Line(e), Is.EqualTo("Thing  ·  On"));
        }

        [Test]
        public void TheWindowListsEveryEntryWithItsLineAndTheXClosesIt()
        {
            LauncherEntries.Add("test-a", "Test A", "One line about A.", () => { });
            var (launcher, root) = Built();
            launcher.OpenForTest();
            Assert.That(launcher.IsOpen, Is.True);
            Assert.That(launcher.RowCount, Is.EqualTo(LauncherEntries.Entries.Count));
            int at = -1;
            for (int i = 0; i < launcher.RowCount; i++) if (launcher.RowName(i) == "Test A") at = i;
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "the entry is drawn");
            Assert.That(launcher.RowLine(at), Is.EqualTo("One line about A."), "with its one line");
            var x = launcher.CloseButton;
            Assert.That(x, Is.Not.Null);
            Assert.That(x.ClassListContains("ops-close"), Is.True, "the operations menu's X");
            Assert.That(x.parent, Is.SameAs(root.Q("debug-launcher")));
            Assert.That(root.Q("debug-launcher").ClassListContains("pc-shell"), Is.True, "the operations menu's shell");
            Click(x);
            Assert.That(launcher.IsOpen, Is.False);
            Assert.That(root.Q("launcher-layer").style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void ChoosingAnEntryClosesTheLauncherOrSaysWhyNot()
        {
            int opened = 0;
            LauncherEntries.Add("test-a", "Test A", "Opens.", () => opened++);
            LauncherEntries.Add("test-refused", "Refused", "Can't open.", () => opened += 100, () => "not here");
            var (launcher, _) = Built();
            launcher.OpenForTest();
            Assert.That(launcher.Choose("test-refused"), Is.True);
            Assert.That(launcher.IsOpen, Is.True, "a refused entry leaves the launcher open");
            Assert.That(launcher.Said, Is.EqualTo("Refused: not here"));
            Assert.That(opened, Is.EqualTo(0));
            Assert.That(launcher.Choose("test-a"), Is.True);
            Assert.That(launcher.IsOpen, Is.False, "the launcher closes before the entry runs");
            Assert.That(opened, Is.EqualTo(0), "the entry runs on the next frame, not with the press that chose it");
            Assert.That(launcher.Choose("no-such-entry"), Is.False);
        }

        [Test]
        public void ItDoesNotOpenOverAnotherScreenThatHoldsTheInput()
        {
            Assert.That(DebugLauncher.MayOpen(false, false, false, false, false, false), Is.True);
            Assert.That(DebugLauncher.MayOpen(true, false, false, false, false, false), Is.False, "F12 or another captor");
            Assert.That(DebugLauncher.MayOpen(false, true, false, false, false, false), Is.False, "name entry");
            Assert.That(DebugLauncher.MayOpen(false, false, true, false, false, false), Is.False, "a screen claimed Escape");
            Assert.That(DebugLauncher.MayOpen(false, false, false, true, false, false), Is.False, "the Esc menu");
            Assert.That(DebugLauncher.MayOpen(false, false, false, false, true, false), Is.False, "the room map");
            Assert.That(DebugLauncher.MayOpen(false, false, false, false, false, true), Is.False, "the operations menu");
        }
    }
}
