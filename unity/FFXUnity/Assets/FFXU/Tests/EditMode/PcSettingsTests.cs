using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class PcSettingsTests
    {
        private string _dir;
        [SetUp] public void SetUp() => _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        [TearDown] public void TearDown() => Directory.Delete(_dir, true);

        [Test]
        public void MigratesLegacyIndicesOnceWithoutChangingTheirMeaning()
        {
            var legacy = Path.Combine(_dir, "ui-settings.json");
            File.WriteAllText(legacy, "{\"Cap\":5,\"Speed\":2,\"Glow\":false,\"SkipIntro\":true}");
            var first = UserSettings.Load(_dir);
            Assert.That(first.FrameLimit, Is.EqualTo(160));
            Assert.That(first.Speed, Is.EqualTo(2));
            Assert.That(first.Glow, Is.False);
            Assert.That(first.SkipIntro, Is.True);
            Assert.That(File.Exists(Path.Combine(_dir, "settings.json")), Is.True);
            File.WriteAllText(legacy, "{\"Cap\":0}");
            Assert.That(UserSettings.Load(_dir).FrameLimit, Is.EqualTo(160));
        }

        [Test]
        public void ClampsSerializedValuesAndPreservesDefaultsForMissingFields()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"),
                "{\"Master\":-2,\"RenderScale\":10,\"FrameLimit\":133,\"TextLanguage\":\"unknown\"}");
            var settings = UserSettings.Load(_dir);
            Assert.That(settings.Master, Is.Zero);
            Assert.That(settings.RenderScale, Is.EqualTo(1));
            Assert.That(settings.FrameLimit, Is.EqualTo(160));
            Assert.That(settings.TextLanguage, Is.Empty);
            Assert.That(settings.SkipIntro, Is.False, "the opening plays unless the player turned it off");
        }

        [Test]
        public void FrameLimitOffers90AndKeepsItAcrossALoad()
        {
            Assert.That(UserSettings.FrameLimits, Is.EqualTo(new[] { 30, 60, 90, 120, 144, 160, 240, -1 }),
                "the Settings page steps through these in order (the owner asked for 90, build 017)");
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"FrameLimit\":90}");
            Assert.That(UserSettings.Load(_dir).FrameLimit, Is.EqualTo(90));
        }

        [Test]
        public void OpeningPlaysByDefaultAndAutomatedRunsSkipIt()
        {
            static Func<string, string> Args(string skip) => name => name == "skip-intro" ? skip : null;
            Func<string, bool> noFlags = _ => false;
            var fresh = UserSettings.Load(_dir);
            Assert.That(fresh.SkipIntro, Is.False, "default: off, in every build");
            Assert.That(fresh.WithOverrides(Args(null), noFlags).SkipIntro, Is.False, "a normal launch plays it");
            // Self-ending runs (self-tests, benches, shots) and developer saves skip it unless told otherwise.
            Assert.That(UserSettings.IsAutomated(new[] { "--selftest-ux" }, 0), Is.True);
            Assert.That(UserSettings.IsAutomated(new[] { "--ux-shots=x" }, 0), Is.True);
            Assert.That(UserSettings.IsAutomated(new[] { "-screen-width", "1920" }, 7), Is.True);
            Assert.That(UserSettings.IsAutomated(new[] { "-screen-width", "1920" }, 0), Is.False);
            Assert.That(fresh.WithOverrides(Args(null), noFlags, automated: true).SkipIntro, Is.True);
            Assert.That(fresh.WithOverrides(Args("off"), noFlags, automated: true).SkipIntro, Is.False, "--skip-intro=off wins");
            Assert.That(fresh.WithOverrides(Args("false"), noFlags, automated: true).SkipIntro, Is.False);
            Assert.That(fresh.WithOverrides(Args("on"), noFlags).SkipIntro, Is.True, "--skip-intro=on");
            Assert.That(fresh.WithOverrides(Args(null), name => name == "skip-opening").SkipIntro, Is.True, "--skip-opening");
            // An explicit saved choice still wins, and a run override is never saved.
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"SkipIntro\":true}");
            var saved = UserSettings.Load(_dir);
            Assert.That(saved.WithOverrides(Args(null), noFlags).SkipIntro, Is.True);
            fresh.WithOverrides(Args(null), noFlags, automated: true);
            Assert.That(fresh.SkipIntro, Is.False);
        }

        [Test]
        public void SpeedHotkeysStepThroughTheListAndStopAtTheEnds()
        {
            Assert.That(UserSettings.Speeds, Is.EqualTo(new[] { 0.25, 0.5, 1, 1.5, 2, 3, 4, 8, 12, 16 }), "lane B318: x3 between x2 and x4, then x12 and x16");
            Assert.That(UserSettings.SpeedNotices.Length, Is.EqualTo(UserSettings.Speeds.Length));
            Assert.That(UserSettings.SpeedNotices, Is.EqualTo(new[] { "Game speed ×0.25", "Game speed ×0.5", "Game speed ×1", "Game speed ×1.5", "Game speed ×2", "Game speed ×3", "Game speed ×4", "Game speed ×8", "Game speed ×12", "Game speed ×16" }));
            Assert.That(UserSettings.SpeedLabels, Is.EqualTo(new[] { "¼×", "½×", "1×", "1.5×", "2×", "3×", "4×", "8×", "12×", "16×" }), "the Game page's buttons, one per speed");
            double Step(double from, int direction) => UserSettings.Speeds[UserSettings.StepSpeed(from, direction)];
            Assert.That(Step(1, 1), Is.EqualTo(1.5), "x1.5 sits between x1 and x2");
            Assert.That(Step(1.5, 1), Is.EqualTo(2));
            Assert.That(Step(2, -1), Is.EqualTo(1.5));
            Assert.That(Step(1.5, -1), Is.EqualTo(1));
            Assert.That(Step(2, 1), Is.EqualTo(3), "x3 sits between x2 and x4 (the owner, 2026-12-14)");
            Assert.That(Step(3, 1), Is.EqualTo(4));
            Assert.That(Step(4, -1), Is.EqualTo(3));
            Assert.That(Step(4, 1), Is.EqualTo(8));
            Assert.That(Step(8, 1), Is.EqualTo(12));
            Assert.That(Step(12, 1), Is.EqualTo(16));
            Assert.That(Step(16, 1), Is.EqualTo(16), "the fast end stays put");
            Assert.That(Step(0.25, -1), Is.EqualTo(0.25), "the slow end stays put");
            // A value not in the list (a hand-edited file, --speed=6) is the nearest entry, and steps from there; as far
            // from two, the slower.
            Assert.That(UserSettings.SpeedIndex(6), Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 4.0)));
            Assert.That(UserSettings.SpeedIndex(10), Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 8.0)));
            Assert.That(UserSettings.SpeedIndex(14), Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 12.0)));
            Assert.That(UserSettings.SpeedIndex(1.2), Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 1.0)));
            Assert.That(UserSettings.SpeedIndex(100), Is.EqualTo(UserSettings.Speeds.Length - 1));
            Assert.That(UserSettings.SpeedIndex(0), Is.EqualTo(0));
            Assert.That(Step(6, 1), Is.EqualTo(8));
            Assert.That(Step(6, -1), Is.EqualTo(3), "x6 is shown and stepped as x4: Left is x3");
            // A saved x1.5 survives the clamp and the reload.
            var settings = UserSettings.Load(_dir);
            settings.Speed = 1.5;
            settings.Save(_dir);
            Assert.That(UserSettings.Load(_dir).Speed, Is.EqualTo(1.5));
        }

        /// <summary>Lane B318 (speed-16x): the saved speed's range is the list's (to x16), every speed of the list survives a
        /// save and a load, anything past the ends loads as the nearest end, and a mod's request is refused outside it.</summary>
        [Test]
        public void ASavedSpeedLoadsToTheNearestEntryAndKeepsToTheListsRange()
        {
            Assert.That((UserSettings.MinSpeed, UserSettings.MaxSpeed), Is.EqualTo((0.25, 16.0)));
            Assert.That(UserSettings.SpeedRangeNotice, Is.EqualTo("the speed must be from 0.25 to 16"));
            foreach (double speed in UserSettings.Speeds)
            {
                var settings = UserSettings.Load(_dir);
                settings.Speed = speed;
                settings.Save(_dir);
                double loaded = UserSettings.Load(_dir).Speed;
                Assert.That(loaded, Is.EqualTo(speed), $"x{speed} survives a save and a load");
                Assert.That(UserSettings.Speeds[UserSettings.SpeedIndex(loaded)], Is.EqualTo(speed), "and is the entry itself");
            }
            foreach (var (saved, loaded) in new[] { (20.0, 16.0), (100.0, 16.0), (16.0, 16.0), (0.1, 0.25), (-3.0, 0.25) })
            {
                File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"Speed\":" + saved.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}");
                Assert.That(UserSettings.Load(_dir).Speed, Is.EqualTo(loaded), $"x{saved} loads as the list's nearest end");
            }
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"Speed\":6}");
            double between = UserSettings.Load(_dir).Speed;
            Assert.That(between, Is.EqualTo(6.0), "a hand-edited value between two is kept, as before");
            Assert.That(UserSettings.Speeds[UserSettings.SpeedIndex(between)], Is.EqualTo(4.0), "and is shown and stepped as the nearest entry");
        }

        [Test]
        public void CommandLineScreenWinsForTheRunAndDoesNotReplaceTheSavedChoice()
        {
            var saved = UserSettings.Load(_dir);
            saved.Width = 1280; saved.Height = 720; saved.WindowMode = 1; saved.Monitor = 0;
            saved.Save(_dir);
            var args = new[] { "player", "-screen-width", "1920", "-screen-height", "1080", "-screen-fullscreen", "0" };
            var run = DisplayChoice.Resolve(saved.Width, saved.Height, saved.WindowMode, saved.Monitor, args);
            Assert.That(run.Width, Is.EqualTo(1920));
            Assert.That(run.Height, Is.EqualTo(1080));
            Assert.That(run.WindowMode, Is.EqualTo(1), "-screen-fullscreen 0 is windowed");
            Assert.That(run.SizeFromCommandLine, Is.True);
            Assert.That(run.ModeFromCommandLine, Is.True);
            Assert.That(run.Monitor, Is.EqualTo(0), "a monitor the command line did not set stays saved");
            Assert.That(run.MonitorFromCommandLine, Is.False);
            var again = UserSettings.Load(_dir);
            Assert.That(again.Width, Is.EqualTo(1280));
            Assert.That(again.Height, Is.EqualTo(720));
            Assert.That(again.WindowMode, Is.EqualTo(1));
        }

        [Test]
        public void ASavedDisplayIsWhatTheNextStartAppliesAndCurrentLeavesTheWindow()
        {
            var saved = UserSettings.Load(_dir);
            saved.Width = 1600; saved.Height = 900; saved.WindowMode = 0; saved.Monitor = 1;
            saved.Save(_dir);
            var loaded = UserSettings.Load(_dir);
            var run = DisplayChoice.Resolve(loaded.Width, loaded.Height, loaded.WindowMode, loaded.Monitor, new[] { "player" });
            Assert.That(run.ForcesSize, Is.True);
            Assert.That(run.Width, Is.EqualTo(1600));
            Assert.That(run.Height, Is.EqualTo(900));
            Assert.That(run.WindowMode, Is.EqualTo(0));
            Assert.That(run.Monitor, Is.EqualTo(1));
            Assert.That(run.AnyFromCommandLine, Is.False);
            var current = DisplayChoice.Resolve(0, 0, -1, -1, new[] { "player", "--width=10" });
            Assert.That(current.ForcesSize, Is.False, "a size outside 320×240 is ignored, so Current stays");
            Assert.That(current.SizeFromCommandLine, Is.False);
            var own = DisplayChoice.Resolve(1280, 720, -1, -1, new[] { "player", "--width=1920", "--height=1080", "--window-mode=windowed", "--monitor=2" });
            Assert.That(own.Width, Is.EqualTo(1920));
            Assert.That(own.Height, Is.EqualTo(1080));
            Assert.That(own.WindowMode, Is.EqualTo(1));
            Assert.That(own.Monitor, Is.EqualTo(2));
            Assert.That(own.AnyFromCommandLine, Is.True);
        }

        [Test]
        public void ALoadConfirmationStartsOnLoadAndASaveConfirmationDoesNot()
        {
            Assert.That(SaveLoadView.ConfirmCursor(0xb, 1), Is.EqualTo(0), "the title's load prompt selects Load");
            Assert.That(SaveLoadView.ConfirmCursor(0x11, 1), Is.EqualTo(0));
            Assert.That(SaveLoadView.ConfirmCursor(1, 1), Is.EqualTo(1), "a save overwrite keeps the game's Cancel");
            Assert.That(SaveLoadView.ConfirmCursor(0xb, 0), Is.EqualTo(0));
        }

        [Test]
        public void TheLoadPromptSelectsLoadOnTheTitleScreenAndOnTheSavesPage()
        {
            var title = new AnywhereLoadView();
            SaveEntry loaded = null;
            title.Load += entry => loaded = entry;
            title.Present(new[] { new SaveEntry { id = "1", label = "Besaid" } });
            title.Submit();
            Assert.That(title.Confirming, Is.True);
            Assert.That(title.ConfirmAccepts, Is.True);
            Assert.That(title.ConfirmVerb, Is.EqualTo("Load"));
            title.Navigate(false, false, true, false, false); // Left: Cancel
            Assert.That(title.ConfirmAccepts, Is.False);
            title.Navigate(false, false, false, true, false); // Right: Load again
            title.GoBack();
            Assert.That(title.Confirming, Is.False, "Esc still cancels");
            Assert.That(loaded, Is.Null);
            title.Submit();
            title.Navigate(false, false, false, false, true);
            Assert.That(loaded, Is.Not.Null);
        }

        [Test]
        public void ASettledWindowResizeIsSavedAndACommandLineStartIsNot()
        {
            var cli = new WindowSizeWatch { SavedWidth = 1280, SavedHeight = 720 };
            cli.CommandLine(1920, 1080);
            Assert.That(cli.Observe(1910, 1040, true, 0), Is.False);
            Assert.That(cli.Observe(1910, 1040, true, 2), Is.False, "a command-line run never saves, even if the window manager changes the size");
            Assert.That(cli.SavedWidth, Is.EqualTo(1280));
            var current = new WindowSizeWatch();
            Assert.That(current.Observe(1861, 1024, true, 0), Is.False, "the size the window opened at is not a choice");
            Assert.That(current.Observe(1861, 1024, true, 2), Is.False, "Current stays Current");
            Assert.That(current.SavedWidth, Is.EqualTo(0));
            current.HoldCurrent(1600, 900);
            Assert.That(current.Observe(1600, 900, true, 3), Is.False, "choosing Current does not save the live size");
            var watch = new WindowSizeWatch { SavedWidth = 1280, SavedHeight = 720 };
            Assert.That(watch.Observe(1600, 900, true, 1), Is.False, "a resize starts the wait");
            Assert.That(watch.Observe(1600, 900, true, 1.4), Is.False, "half a second has not passed");
            Assert.That(watch.Observe(1700, 900, true, 1.6), Is.False, "dragging resets the wait");
            Assert.That(watch.Observe(1600, 900, true, 2), Is.False);
            Assert.That(watch.Observe(1600, 900, true, 2.5), Is.True, "the size held");
            Assert.That(watch.SavedWidth, Is.EqualTo(1600));
            Assert.That(watch.SavedHeight, Is.EqualTo(900));
            Assert.That(watch.Observe(2560, 1440, false, 9), Is.False, "a fullscreen change is not the windowed size");
            Assert.That(watch.SavedWidth, Is.EqualTo(1600));
            var applied = new WindowSizeWatch { SavedWidth = 1920, SavedHeight = 1080 };
            applied.Expect(1920, 1080);
            Assert.That(applied.Observe(1861, 1024, true, 0), Is.False);
            Assert.That(applied.Observe(1861, 1024, true, 2), Is.False, "a window-manager size is not saved over the choice");
            Assert.That(applied.SavedWidth, Is.EqualTo(1920));
            Assert.That(applied.Observe(1600, 900, true, 3), Is.False);
            Assert.That(applied.Observe(1600, 900, true, 3.6), Is.True, "a later hand resize is saved once the applied size was given up");
        }

        [Test]
        public void AConfigureThatUndoesTheSizeIsAppliedAgainUntilItExpires()
        {
            var apply = new WindowApply();
            Assert.That(apply.Request(1600, 900, 3, 1600, 900, 3, 0), Is.False, "already there: a second SetResolution flashes");
            Assert.That(apply.Request(1600, 900, 3, 1280, 720, 3, 1), Is.True);
            Assert.That(apply.OnConfigure(1280, 720, 3, 1), Is.False, "the same moment is not a new configure");
            Assert.That(apply.OnConfigure(1280, 720, 3, 1.1), Is.True, "a later sample undid the request");
            Assert.That(apply.OnConfigure(1280, 720, 3, 1.1), Is.False, "that moment was already answered");
            Assert.That(apply.Pending, Is.True);
            Assert.That(apply.OnConfigure(1280, 720, 3, 1.2), Is.True, "the same size later is a new configure");
            Assert.That(apply.OnConfigure(1600, 900, 3, 1.3), Is.False, "the window reports the request");
            Assert.That(apply.Pending, Is.False);
            var refused = new WindowApply();
            Assert.That(refused.Request(1600, 900, 3, 1861, 1024, 3, 0), Is.True);
            Assert.That(refused.OnConfigure(1861, 1024, 3, 0.4), Is.True);
            Assert.That(refused.OnConfigure(1861, 1024, 3, 2), Is.False, "about 2 s, then give up");
            Assert.That(refused.Pending, Is.False, "a window the compositor will not resize is given up, and not saved");
        }

        [Test]
        public void TheEscMenuDrawsAboveAGameMessage()
        {
            var root = new VisualElement();
            var message = new VisualElement { name = "message" };
            var menu = new VisualElement { name = "menu" };
            var page = new VisualElement { name = "saves" };
            var toast = new VisualElement { name = "toast" };
            root.Add(menu);
            root.Add(page);
            root.Add(toast);
            root.Add(message); // a window added as it appears paints over the menu
            Ui.KeepMenuAbove(root, menu, page, toast);
            Assert.That(root.IndexOf(message), Is.LessThan(root.IndexOf(menu)));
            Assert.That(root.IndexOf(menu), Is.LessThan(root.IndexOf(page)));
            Assert.That(root.IndexOf(page), Is.LessThan(root.IndexOf(toast)));
            var later = new VisualElement { name = "later" };
            root.Add(later);
            Ui.KeepMenuAbove(root, menu, page, toast);
            Assert.That(root.IndexOf(later), Is.LessThan(root.IndexOf(menu)), "a line that appears while the menu is open is covered too");
            Assert.That(message.parent, Is.SameAs(root), "the window is not moved or hidden, so closing the menu shows it as it was");
        }

        [Test]
        public void ASelfTestOnThePlayersProfileKeepsItsSettingsInMemory()
        {
            Assert.That(UserSettings.HoldsFileFor(new[] { "player", "--selftest-slider-control", "--devsave=7" }), Is.True);
            Assert.That(UserSettings.HoldsFileFor(new[] { "player", "--farplane-probe=out" }), Is.True, "a check with a flag of its own name");
            Assert.That(UserSettings.HoldsFileFor(new[] { "player", "--selftest-display", "--data-dir=/run/data" }), Is.False,
                "a folder of its own is written: a second run reads it");
            Assert.That(UserSettings.HoldsFileFor(new[] { "player", "--devsave=7", "--fps" }), Is.False, "someone plays");
            Assert.That(UserSettings.HoldsFile, Is.False);

            string path = Path.Combine(_dir, "settings.json");
            File.WriteAllText(path, "{\"Music\":0.7,\"NetworkRelay\":\"\"}");
            string before = File.ReadAllText(path);
            var settings = UserSettings.Load(_dir);
            UserSettings.HoldsFile = true;
            settings.Music = 0.85f;
            settings.NetworkRelay = "ws://127.0.0.1:4000/ffxmp";
            settings.Save(_dir);
            Assert.That(File.ReadAllText(path), Is.EqualTo(before), "the player's file is not touched");
            Assert.That(Directory.GetFiles(_dir), Has.Length.EqualTo(1), "nor anything beside it");
            Assert.That(UserSettings.Load(_dir).NetworkRelay, Is.EqualTo(settings.NetworkRelay), "the check reads back what it saved");

            UserSettings.ResetForTest(); // the next start
            Assert.That(UserSettings.Load(_dir).Music, Is.EqualTo(0.7f).Within(1e-6));
            Assert.That(UserSettings.Load(_dir).NetworkRelay, Is.Empty);
        }

        [Test]
        public void AFileWithTheOldVoiceLanguageStillLoads()
        {
            string path = Path.Combine(_dir, "settings.json");
            File.WriteAllText(path, "{\"TextLanguage\":\"fr\",\"VoiceLanguage\":\"jp\",\"Music\":0.7}");
            var settings = UserSettings.Load(_dir);
            Assert.That(settings.TextLanguage, Is.EqualTo("fr"));
            Assert.That(settings.Music, Is.EqualTo(0.7f).Within(1e-6));
            settings.Save(_dir);
            Assert.That(File.ReadAllText(path), Does.Not.Contain("VoiceLanguage"));
        }

        [Test]
        public void RunOverridesNeverReplaceSavedPreferences()
        {
            var settings = UserSettings.Load(_dir);
            settings.Speed = 2;
            settings.TextLanguage = "en";
            var run = settings.WithOverrides(name => name == "speed" ? "0.5" : name == "language" ? "jp" : null, _ => false);
            settings.Save(_dir);
            Assert.That(run.Speed, Is.EqualTo(0.5));
            Assert.That(run.TextLanguage, Is.EqualTo("jp"));
            var loaded = UserSettings.Load(_dir);
            Assert.That(loaded.Speed, Is.EqualTo(2));
            Assert.That(loaded.TextLanguage, Is.EqualTo("en"));
        }
    }
}
