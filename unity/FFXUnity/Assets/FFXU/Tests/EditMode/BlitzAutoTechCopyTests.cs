// FFXU (lane B283, blitz-techcopy): the auto Tech Copy setting, its command-line override, its Settings row,
// the result line, and the match record's Tech Copy bytes.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BlitzAutoTechCopyTests
    {
        private const string Row = BlitzAutoTechCopy.RowName;

        [Test]
        public void SettingDefaultsOffPersistsAndTheCommandLineOverridesIt()
        {
            var defaults = new UserSettings();
            Assert.That(defaults.BlitzAutoTechCopy, Is.False, "auto Tech Copy defaults to Off");
            Assert.That(BlitzAutoTechCopy.IsEnabled(defaults.BlitzAutoTechCopy, null), Is.False);
            Assert.That(BlitzAutoTechCopy.Label(false), Is.EqualTo("Off"));
            Assert.That(BlitzAutoTechCopy.Label(true), Is.EqualTo("On"));

            string arg = BlitzAutoTechCopy.ArgName;
            Assert.That(arg, Is.EqualTo("blitz-auto-techcopy"));
            Assert.That(defaults.WithOverrides(n => n == arg ? "on" : null, _ => false).BlitzAutoTechCopy, Is.True,
                "--blitz-auto-techcopy=on overrides Off");
            Assert.That(defaults.WithOverrides(_ => null, n => n == arg).BlitzAutoTechCopy, Is.True,
                "the bare flag turns it on");
            var savedOn = new UserSettings { BlitzAutoTechCopy = true };
            Assert.That(savedOn.WithOverrides(n => n == arg ? "off" : null, _ => false).BlitzAutoTechCopy, Is.False,
                "--blitz-auto-techcopy=off overrides a saved On");
            Assert.That(savedOn.WithOverrides(n => n == arg ? "off" : null, n => n == arg).BlitzAutoTechCopy, Is.False,
                "an explicit value wins over the bare flag");
            Assert.That(savedOn.WithOverrides(n => n == arg ? "bogus" : null, _ => false).BlitzAutoTechCopy, Is.True,
                "an unknown value keeps the saved setting");
            Assert.That(savedOn.WithOverrides(_ => null, _ => false).BlitzAutoTechCopy, Is.True);

            Assert.That(BlitzAutoTechCopy.Parse(" ON "), Is.True);
            Assert.That(BlitzAutoTechCopy.Parse("1"), Is.True);
            Assert.That(BlitzAutoTechCopy.Parse("false"), Is.False);
            Assert.That(BlitzAutoTechCopy.Parse(null), Is.Null);
            Assert.That(BlitzAutoTechCopy.Parse("maybe"), Is.Null);

            string dir = Path.Combine(Path.GetTempPath(), "ffxu-blitz-techcopy-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                savedOn.Save(dir);
                Assert.That(UserSettings.Load(dir).BlitzAutoTechCopy, Is.True, "On is saved");
                new UserSettings().Save(dir);
                Assert.That(UserSettings.Load(dir).BlitzAutoTechCopy, Is.False, "Off is saved");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void WithGamePage(bool saved, string arg, bool flag, Action<OptionsPanel> body)
        {
            bool before = UserSettings.Current.BlitzAutoTechCopy;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.BlitzAutoTechCopy = saved;
                OptionsPanel.BlitzAutoTechCopyArgForTest = arg;
                OptionsPanel.BlitzAutoTechCopyFlagForTest = flag;
                host = new GameObject("auto Tech Copy options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);
                body(options);
            }
            finally
            {
                OptionsPanel.BlitzAutoTechCopyArgForTest = null;
                OptionsPanel.BlitzAutoTechCopyFlagForTest = false;
                UserSettings.Current.BlitzAutoTechCopy = before;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void GamePageHasTheBlitzballRowThatToggles()
        {
            WithGamePage(false, null, false, options =>
            {
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, Row, out string initial), Is.True,
                    "Settings › Game has the Auto Tech Copy row");
                Assert.That(initial, Does.Contain("Off"));
                Assert.That(initial, Does.Not.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, Row, out _, out bool greyed), Is.True);
                Assert.That(greyed, Is.False, "the saved setting's row is not greyed");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, Row, 1), Is.True);
                Assert.That(UserSettings.Current.BlitzAutoTechCopy, Is.True, "stepping saves On");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, Row, out string on), Is.True);
                Assert.That(on, Does.Contain("On"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, Row, 1), Is.True);
                Assert.That(UserSettings.Current.BlitzAutoTechCopy, Is.False, "stepping again saves Off");
            });
        }

        [Test]
        public void TheCommandLineGreysTheRowAndKeepsTheSavedValue()
        {
            WithGamePage(false, "on", false, options =>
            {
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, Row, out string text), Is.True);
                Assert.That(text, Does.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, Row, out _, out bool greyed), Is.True);
                Assert.That(greyed, Is.True, "the command line greys the row");
                Assert.That(text, Does.Contain("On"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, Row, 1), Is.True);
                Assert.That(UserSettings.Current.BlitzAutoTechCopy, Is.False, "the override never writes the saved Off");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, Row, out string after), Is.True);
                Assert.That(after, Does.Contain("On"));
            });
            WithGamePage(false, null, true, options =>
            {
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, Row, out string text), Is.True);
                Assert.That(text, Does.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, Row, out _, out bool greyed), Is.True);
                Assert.That(greyed, Is.True, "the command line greys the row");
                Assert.That(text, Does.Contain("On"), "the bare flag shows On");
            });
            WithGamePage(true, "off", false, options =>
            {
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, Row, out string text), Is.True);
                Assert.That(text, Does.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, Row, out _, out bool greyed), Is.True);
                Assert.That(greyed, Is.True, "the command line greys the row");
                Assert.That(text, Does.Contain("Off"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, Row, 1), Is.True);
                Assert.That(UserSettings.Current.BlitzAutoTechCopy, Is.True, "the override never writes the saved On");
            });
        }

        [Test]
        public void TheResultLineNamesACopyAndSaysAMiss()
        {
            Assert.That(BlitzAutoTechCopy.ResultLine(0, 0, 0, 0, "X"), Is.Null, "nothing new, no line");
            Assert.That(BlitzAutoTechCopy.ResultLine(0, 0, 1, 0, "Tech A"), Is.EqualTo("Tech Copy: Tech A"));
            Assert.That(BlitzAutoTechCopy.ResultLine(0, 0, 1, 0, null), Is.EqualTo("Tech Copy: copied"));
            Assert.That(BlitzAutoTechCopy.ResultLine(2, 3, 2, 4, "Tech A"), Is.EqualTo("Tech Copy missed"));
        }

        private static BlitzState State(bool active, ushort copied, ushort missed, byte flags, byte tech = 7)
        {
            var s = new BlitzState();
            if (active) s.Flags = BlitzState.FlagActive;
            s.TechCopyCopied = copied;
            s.TechCopyMissed = missed;
            s.TechCopyFlags = flags;
            s.TechCopyLastTech = tech;
            return s;
        }

        [Test]
        public void ResultsShowOneLinePerNewResultOnlyWithTheSettingOn()
        {
            const byte on = 0x04;
            var r = new BlitzAutoTechCopy.Results();
            Func<int, string> name = id => "tech " + id;
            Assert.That(r.Step(State(true, 3, 2, on), name), Is.Null, "the first record only primes");
            Assert.That(r.Step(State(true, 3, 2, on), name), Is.Null, "no change, no line");
            Assert.That(r.Step(State(true, 4, 2, on), name), Is.EqualTo("Tech Copy: tech 7"));
            Assert.That(r.Step(State(true, 4, 3, on), name), Is.EqualTo("Tech Copy missed"));
            Assert.That(r.Step(State(true, 5, 3, 0), name), Is.Null, "Off: the game's own result, no FFXU line");
            Assert.That(r.Step(State(false, 6, 3, on), name), Is.Null, "no match, no line");
            Assert.That(r.Step(State(true, 0, 0, on), name), Is.Null, "counts reset (a new run) only prime");
            Assert.That(r.Step(State(true, 1, 0, on, 0), name), Is.EqualTo("Tech Copy: copied"), "no tech id, no name");
            r.Reset();
            Assert.That(r.Step(State(true, 9, 9, on), name), Is.Null, "after Reset the next record primes");
        }

        [Test]
        public void TheMatchRecordCarriesTheTechCopyCounts()
        {
            var b = new byte[BlitzState.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'Z';
            BitConverter.GetBytes(BlitzState.WireVersion).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)BlitzState.WireBytes).CopyTo(b, 6);
            BitConverter.GetBytes((ushort)BlitzState.FlagActive).CopyTo(b, 12);
            BitConverter.GetBytes((ushort)5).CopyTo(b, 788);
            BitConverter.GetBytes((ushort)4).CopyTo(b, 790);
            BitConverter.GetBytes((ushort)3).CopyTo(b, 792);
            BitConverter.GetBytes((ushort)1).CopyTo(b, 794);
            b[796] = 12; b[797] = 9; b[798] = 0x07; b[799] = 2;
            var s = new BlitzState();
            Assert.That(s.Decode(b, BlitzState.WireBytes), Is.True);
            Assert.That(s.TechCopyChances, Is.EqualTo(5));
            Assert.That(s.TechCopyPresses, Is.EqualTo(4));
            Assert.That(s.TechCopyCopied, Is.EqualTo(3));
            Assert.That(s.TechCopyMissed, Is.EqualTo(1));
            Assert.That(s.TechCopyLastTech, Is.EqualTo(12));
            Assert.That(s.TechCopyLastPlayer, Is.EqualTo(9));
            Assert.That(s.TechCopyFlags, Is.EqualTo(0x07));
            Assert.That(s.TechCopyPhase, Is.EqualTo(2));
            s.Clear();
            Assert.That(s.TechCopyCopied, Is.EqualTo(0));
            Assert.That(s.TechCopyLastPlayer, Is.EqualTo(0xff));
        }
    }
}
