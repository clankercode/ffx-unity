// FFXU (lane B566): the menus are built without a display server (a Linux editor started over ssh) without Unity being
// asked for monitors, which crashed the editor (SIGSEGV in GetDisplayLayout).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B566 (testbox-builds-2): <see cref="DisplayServer"/> decides whether Unity may be asked about the window's
    /// display, and every such question in the menus goes through it. On a Linux editor with no display server Unity
    /// crashed (a null dereference inside GetDisplayLayout) the moment the Settings pages were built.
    /// </summary>
    public sealed class DisplayServerTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>The monitor questions Unity crashed on, or that make no sense without a display.</summary>
        private const string DisplayQuestions =
            @"\bScreen\.(mainWindowDisplayInfo|GetDisplayLayout|resolutions|currentResolution|fullScreenMode"
            + "|mainWindowPosition|safeArea|dpi)\b";

        private GameObject? _hostGo;
        private PauseView? _view;

        [TearDown]
        public void TearDown()
        {
            DisplayServer.NoneForTest = null;
            ModsPage.SetCards(Array.Empty<ModsPage.ModCard>(), Array.Empty<ModsPage.Row>(), "");
            OptionsPanel.ApShareArgForTest = null;
            OptionsPanel.ApShareFlagForTest = false;
            OptionsPanel.AlwaysSensorArgForTest = null;
            OptionsPanel.AlwaysSensorFlagForTest = false;
            OptionsPanel.MessageSkipArgForTest = null;
            OptionsPanel.SkipFmvArgForTest = null;
            OptionsPanel.SkipCutsceneArgForTest = null;
            OptionsPanel.EscMusicArgForTest = null;
            OptionsPanel.BlitzAutoTechCopyArgForTest = null;
            OptionsPanel.BlitzAutoTechCopyFlagForTest = false;
            _view?.Dispose();
            _view = null;
            if (_hostGo != null) UnityEngine.Object.DestroyImmediate(_hostGo);
        }

        [Test]
        public void NoDisplayIsLinuxWithoutXAndWithoutWayland()
        {
            Assert.That(DisplayServer.IsNone(linux: true, display: null, waylandDisplay: null), Is.True, "an ssh session");
            Assert.That(DisplayServer.IsNone(linux: true, display: "", waylandDisplay: null), Is.True, "an empty DISPLAY");
            Assert.That(DisplayServer.IsNone(linux: true, display: ":0", waylandDisplay: null), Is.False, "X11 (XWayland too)");
            Assert.That(DisplayServer.IsNone(linux: true, display: null, waylandDisplay: "wayland-0"), Is.False, "Wayland");
            Assert.That(DisplayServer.IsNone(linux: false, display: null, waylandDisplay: null), Is.False,
                "the rule is Linux's: nowhere else was a crash seen");
        }

        [Test]
        public void TheTestSeamDecidesOverTheEnvironmentOnlyWhileItIsSet()
        {
            DisplayServer.NoneForTest = true;
            Assert.That(DisplayServer.None, Is.True);
            DisplayServer.NoneForTest = false;
            Assert.That(DisplayServer.None, Is.False);
            DisplayServer.NoneForTest = null;
            Assert.That(DisplayServer.None, Is.EqualTo(DisplayServer.IsNone(
                Application.platform == RuntimePlatform.LinuxPlayer || Application.platform == RuntimePlatform.LinuxEditor,
                Environment.GetEnvironmentVariable("DISPLAY"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))));
        }

        [Test]
        public void WithoutADisplayTheGuardAnswersWithoutAskingAndTheMenusFallBack()
        {
            DisplayServer.NoneForTest = true;
            var displays = new List<DisplayInfo>();
            Assert.That(() => DisplayServer.Layout(displays), Throws.Nothing);
            Assert.That(displays, Is.Empty, "no monitors are reported");
            Assert.That(DisplayServer.Resolutions, Is.Empty, "the caller falls back to the window's size");
            Assert.That(DisplayServer.MainDisplay.width, Is.Zero);
            Assert.That(DisplayServer.CurrentResolution.width, Is.Zero);
            Assert.That(DisplayServer.WindowPosition, Is.EqualTo(Vector2Int.zero));
            Assert.That(DisplayServer.WindowMode, Is.EqualTo(FullScreenMode.Windowed));
        }

        [Test]
        public void WithADisplayTheGuardAsksUnity()
        {
            // Forcing Unity's monitor questions on an editor with no display server is the crash itself (2026-12-20: an
            // editor on test-box started with no display died in GetDisplayLayout from this very test), so the real
            // answer is read first (the seam is null here): where there is no display there is nothing to prove.
            if (DisplayServer.None)
            {
                Assert.Ignore("no display server on this host: Unity's monitor questions crash the editor here");
            }
            DisplayServer.NoneForTest = false;
            var displays = new List<DisplayInfo>();
            Assert.That(() => DisplayServer.Layout(displays), Throws.Nothing, "the call Unity crashed on is made with a display");
            Assert.That(DisplayServer.Resolutions, Is.Not.Null);
            Assert.That(DisplayServer.WindowMode, Is.EqualTo(Screen.fullScreenMode));
            Assert.That(DisplayServer.MainDisplay.width, Is.EqualTo(Screen.mainWindowDisplayInfo.width));
            Assert.That(DisplayServer.CurrentResolution.width, Is.EqualTo(Screen.currentResolution.width));
            Assert.That(DisplayServer.WindowPosition, Is.EqualTo(Screen.mainWindowPosition));
        }

        /// <summary>
        /// The crash itself: building the pause menu (it builds every Settings page) in an editor with no display server.
        /// The monitor list stays empty, the Monitor row says Current, the window mode reads Windowed, and a frame of
        /// the open menu and the window keeper's calls end without an exception.
        /// </summary>
        [Test]
        public void ThePauseMenuIsBuiltWithoutADisplay()
        {
            DisplayServer.NoneForTest = true;
            try
            {
                BuildPauseMenu();
                var options = _view!.Options;
                var monitors = (List<DisplayInfo>)typeof(OptionsPanel).GetField("_monitors", Any)!.GetValue(options)!;
                Assert.That(monitors, Is.Empty, "Unity was not asked for the monitors");

                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Monitor", out string monitor), Is.True);
                Assert.That(monitor, Does.Contain("Current"), "no monitor to name");
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string mode), Is.True);
                Assert.That(mode, Is.Not.Empty, "the row has its text without a display (the guard reads Windowed)");

                double now = 1000.0;
                for (int i = 0; i < 3; i++, now += 1.0 / 60.0)
                {
                    Assert.That(() => options.Tick(true, now), Throws.Nothing, "an open menu's frame");
                    Assert.That(() => OptionsPanel.FinishRequestedWindow(now), Throws.Nothing, "the window keeper");
                    Assert.That(() => OptionsPanel.ObserveWindow(640, 480, windowed: true, now), Throws.Nothing);
                }
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Monitor", out string after), Is.True);
                Assert.That(after, Does.Contain("Current"));
            }
            finally
            {
                DisplayServer.NoneForTest = null;
            }
        }

        /// <summary>
        /// The class of the bug: the menus build their rows as the game does, so one monitor question asked directly
        /// anywhere under Runtime/UI is a crash on a machine without a display. Every one of them goes through
        /// <see cref="DisplayServer"/>, the only file allowed to ask.
        /// </summary>
        [Test]
        public void TheMenusAskUnityAboutTheDisplayOnlyThroughDisplayServer()
        {
            string ui = Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI");
            Assert.That(Directory.Exists(ui), Is.True, "missing " + ui);
            var offenders = Directory.GetFiles(ui, "*.cs", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f) != "DisplayServer.cs")
                .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
                .Where(x =>
                {
                    int comment = x.line.IndexOf("//", StringComparison.Ordinal);
                    string code = comment >= 0 ? x.line.Substring(0, comment) : x.line;
                    return Regex.IsMatch(code, DisplayQuestions);
                })
                .Select(x => $"{x.f}:{x.i + 1}: {x.line.Trim()}")
                .ToArray();
            Assert.That(offenders, Is.Empty,
                "ask through FFXU.Runtime.UI.DisplayServer (WindowMode, MainDisplay, CurrentResolution, WindowPosition,"
                + " Resolutions, Layout): with no display server these Screen calls crash Unity");
        }

        private void BuildPauseMenu()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            _hostGo = new GameObject("display server test");
            var ui = _hostGo.AddComponent<Ui>();
            var root = new VisualElement();
            _view = new PauseView(root, ui);
            _view.OpenForTest();
            _view.Options.SuppressSaveForTest = true;
        }
    }
}
