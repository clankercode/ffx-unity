// FFXU: EditMode tests for the optional AP share setting, CLI override, and OptionsPanel row.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ApShareTests
    {
        [Test]
        public void SettingDefaultsOffPersistsAndRespectsCommandLineOverride()
        {
            var defaults = new UserSettings();
            Assert.That(defaults.ApShare, Is.False, "AP share defaults to Off");
            Assert.That(ApShare.IsEnabled(defaults.ApShare, null), Is.False);
            Assert.That(ApShare.Label(false), Is.EqualTo("Off"));
            Assert.That(ApShare.Label(true), Is.EqualTo("On"));

            var cliOn = defaults.WithOverrides(name => name == "ap-share" ? "on" : null, _ => false);
            Assert.That(cliOn.ApShare, Is.True, "--ap-share=on overrides default Off");

            var cliFlag = defaults.WithOverrides(_ => null, name => name == "ap-share");
            Assert.That(cliFlag.ApShare, Is.True, "bare --ap-share flag enables AP share");

            var savedOn = new UserSettings { ApShare = true };
            var cliOff = savedOn.WithOverrides(name => name == "ap-share" ? "off" : null, _ => false);
            Assert.That(cliOff.ApShare, Is.False, "--ap-share=off overrides saved On");

            var cliArgWinsOverFlag = savedOn.WithOverrides(name => name == "ap-share" ? "off" : null, name => name == "ap-share");
            Assert.That(cliArgWinsOverFlag.ApShare, Is.False, "explicit --ap-share=off takes precedence over bare flag");

            var cliInvalid = savedOn.WithOverrides(name => name == "ap-share" ? "bogus" : null, _ => false);
            Assert.That(cliInvalid.ApShare, Is.True, "unknown --ap-share value keeps saved setting");

            Assert.That(ApShare.Parse(" ON "), Is.True);
            Assert.That(ApShare.Parse("true"), Is.True);
            Assert.That(ApShare.Parse("1"), Is.True);
            Assert.That(ApShare.Parse("OFF"), Is.False);
            Assert.That(ApShare.Parse("false"), Is.False);
            Assert.That(ApShare.Parse("0"), Is.False);
            Assert.That(ApShare.Parse(null), Is.Null);
            Assert.That(ApShare.Parse("invalid"), Is.Null);

            string dir = Path.Combine(Path.GetTempPath(), "ffxu-ap-share-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                savedOn.Save(dir);
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.ApShare, Is.True, "ApShare=true persists through Save/Load");

                var savedOff = new UserSettings { ApShare = false };
                savedOff.Save(dir);
                var loadedOff = UserSettings.Load(dir);
                Assert.That(loadedOff.ApShare, Is.False, "ApShare=false persists through Save/Load");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void GamePageHasApShareRowThatTogglesAndRespectsCommandLine()
        {
            bool savedBefore = UserSettings.Current.ApShare;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.ApShare = false;
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = false;
                host = new GameObject("AP share options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string initial), Is.True,
                    "Settings › Game has the AP share row");
                Assert.That(initial, Does.Contain("Off"));
                Assert.That(initial, Does.Not.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "AP share", out _, out bool initialGreyed), Is.True);
                Assert.That(initialGreyed, Is.False, "unpinned AP share row is not greyed");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1), Is.True);
                Assert.That(UserSettings.Current.ApShare, Is.True, "stepping switches saved setting to On");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string afterOn), Is.True);
                Assert.That(afterOn, Does.Contain("On"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1), Is.True);
                Assert.That(UserSettings.Current.ApShare, Is.False, "stepping again switches back to Off");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string afterOff), Is.True);
                Assert.That(afterOff, Does.Contain("Off"));
            }
            finally
            {
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = false;
                UserSettings.Current.ApShare = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            // Command-line override locks the row and shows "(command line)".
            host = null;
            view = null;
            try
            {
                UserSettings.Current.ApShare = false;
                OptionsPanel.ApShareArgForTest = "on";
                OptionsPanel.ApShareFlagForTest = false;
                host = new GameObject("AP share cli options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string initial), Is.True);
                Assert.That(initial, Does.Contain("(command line)"));
                Assert.That(initial, Does.Contain("On"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "AP share", out _, out bool cliGreyed), Is.True);
                Assert.That(cliGreyed, Is.True, "--ap-share=on greys the row");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1), Is.True);
                Assert.That(UserSettings.Current.ApShare, Is.False, "CLI override prevents overwriting saved setting");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string afterClick), Is.True);
                Assert.That(afterClick, Does.Contain("On"));
            }
            finally
            {
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = false;
                UserSettings.Current.ApShare = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            // Bare --ap-share flag pins the row On without mutating the saved preference;
            // explicit --ap-share=off overrides a saved On preference.
            host = null;
            view = null;
            try
            {
                UserSettings.Current.ApShare = false;
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = true;
                host = new GameObject("AP share bare flag options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string flagText), Is.True);
                Assert.That(flagText, Does.Contain("(command line)"));
                Assert.That(flagText, Does.Contain("On"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "AP share", out _, out bool flagGreyed), Is.True);
                Assert.That(flagGreyed, Is.True, "bare --ap-share greys the row");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1), Is.True);
                Assert.That(UserSettings.Current.ApShare, Is.False, "bare --ap-share flag keeps saved Off unchanged");
            }
            finally
            {
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = false;
                UserSettings.Current.ApShare = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            host = null;
            view = null;
            try
            {
                UserSettings.Current.ApShare = true;
                OptionsPanel.ApShareArgForTest = "off";
                OptionsPanel.ApShareFlagForTest = false;
                host = new GameObject("AP share cli off options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string offText), Is.True);
                Assert.That(offText, Does.Contain("(command line)"));
                Assert.That(offText, Does.Contain("Off"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "AP share", out _, out bool offGreyed), Is.True);
                Assert.That(offGreyed, Is.True, "--ap-share=off greys the row");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1), Is.True);
                Assert.That(UserSettings.Current.ApShare, Is.True, "--ap-share=off keeps saved On unchanged");
            }
            finally
            {
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = false;
                UserSettings.Current.ApShare = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// Lane B285: <see cref="OptionsPanel"/> adds <c>pc-binding-fixed</c> centrally in <c>Choice(..., commandLine: true)</c>
        /// so every command-line-locked row on Settings › Game (AP share, Sensor, Message skip) carries the greyed class.
        /// </summary>
        [Test]
        public void EveryCommandLineLockedRowOnGamePageCarriesFixedClass()
        {
            GameObject host = null;
            PauseView view = null;
            try
            {
                OptionsPanel.ApShareArgForTest = "on";
                OptionsPanel.ApShareFlagForTest = false;
                OptionsPanel.AlwaysSensorArgForTest = "on";
                OptionsPanel.AlwaysSensorFlagForTest = false;
                OptionsPanel.MessageSkipArgForTest = "classic";

                host = new GameObject("Game page command-line rows test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                var rows = options.PageRowsForTest(OptionsPanel.GamePage);
                var lockedNames = new System.Collections.Generic.List<string>();
                foreach (var (name, commandLine, greyed) in rows)
                {
                    if (!commandLine) continue;
                    lockedNames.Add(name);
                    Assert.That(greyed, Is.True, $"command-line-locked Game page row '{name}' must carry pc-binding-fixed");
                    Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, name, out string text), Is.True);
                    Assert.That(text, Does.Contain("(command line)"), $"'{name}' must show (command line)");
                }
                Assert.That(lockedNames, Is.EquivalentTo(new[] { "AP share", "Sensor", "Message skip" }),
                    "expected all command-line-locked Game page rows to be verified");

                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Save anywhere", out _, out bool saveGreyed), Is.True);
                Assert.That(saveGreyed, Is.False, "non-overridden Game page row must stay ungreyed");
            }
            finally
            {
                OptionsPanel.ApShareArgForTest = null;
                OptionsPanel.ApShareFlagForTest = false;
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = false;
                OptionsPanel.MessageSkipArgForTest = null;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// Lane B285 review: a command-line row that also has <c>enabledWhen</c> (Smooth hands: greyed in Classic) keeps
        /// <c>pc-binding-fixed</c> when <c>Refresh</c> re-enables it after a switch to Remastered, and still refuses
        /// writes, while an unpinned <c>enabledWhen</c> row (Water) loses the grey.
        /// </summary>
        [Test]
        public void PinnedRowStaysGreyedWhenRefreshReenablesIt()
        {
            bool savedSmooth = UserSettings.Current.SmoothHands;
            GameObject host = null;
            PauseView view = null;
            try
            {
                FFXU.Runtime.Looks.ModelDetail.ModelDetailSettings.OverrideCliForTest(smoothHands: true, highDetailField: null);
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
                UserSettings.Current.SmoothHands = false;

                host = new GameObject("Pinned row refresh test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Smooth hands", out bool en0, out bool grey0), Is.True);
                Assert.That(en0, Is.False, "Classic disables Smooth hands");
                Assert.That(grey0, Is.True);
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Water", out _, out bool water0), Is.True);
                Assert.That(water0, Is.True, "Classic greys Water");

                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                options.Show(null, null); // re-reads every page (Refresh)
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Water", out bool waterEn, out bool water1), Is.True);
                Assert.That(waterEn && !water1, Is.True, "Refresh ran: unpinned Water is enabled and not greyed in Remastered");
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Smooth hands", out bool en1, out bool grey1), Is.True);
                Assert.That(en1, Is.True, "Remastered re-enables the row (focusable)");
                Assert.That(grey1, Is.True, "--smooth-hands pins the row: it stays greyed after Refresh");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Smooth hands", 1), Is.True);
                Assert.That(UserSettings.Current.SmoothHands, Is.False, "a pinned row refuses writes");
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "Smooth hands", out _, out bool grey2), Is.True);
                Assert.That(grey2, Is.True, "still greyed after a refused step");
            }
            finally
            {
                FFXU.Runtime.Looks.ModelDetail.ModelDetailSettings.ResetForTest();
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                UserSettings.Current.SmoothHands = savedSmooth;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
