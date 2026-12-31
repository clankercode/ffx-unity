using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.AntiAliasing;
using FFXU.Runtime.Looks.FallingWater;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.Looks.Underwater;
using FFXU.Runtime.Looks.Upscale;
using FFXU.Runtime.Looks.Water;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B357 (mods-ui), Slice 2: button groups (<see cref="PcMenuChoiceRow"/>) for mod Choice/Bool settings
    /// and across all Settings pages, command-line locking, and real Yoga <see cref="PcMenuChoiceRow.LayoutReport"/>
    /// checks at 1280x720 and 1920x1080 for every page.
    /// </summary>
    public sealed class SettingsChoiceGroupsTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private GameObject _hostGo;
        private PauseView _view;
        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            _hostGo = new GameObject("settings choice groups test");
            var ui = _hostGo.AddComponent<Ui>();
            _root = new VisualElement();
            _view = new PauseView(_root, ui);
            _view.OpenForTest();
            _view.Options.SuppressSaveForTest = true;
        }

        [TearDown]
        public void TearDown()
        {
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
        public void ModChoiceAndBoolSettingsAreButtonGroupsAndIntStaysStepper()
        {
            int hpIdx = 0;
            bool barOn = true;
            int crowd = 4;
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    Version = "1.0.0",
                    IsEnabled = () => true,
                    IsRunning = () => true,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting
                        {
                            Key = "hp_visibility",
                            Label = "HP visibility",
                            Kind = ModsPage.SettingKind.Choice,
                            Labels = new[] { "Show all HP", "Only with Sensor/Scan" },
                            ReadIndex = () => hpIdx,
                            WriteIndex = i => hpIdx = i,
                            ReadText = () => hpIdx == 0 ? "Show all HP" : "Only with Sensor/Scan",
                            Step = d => hpIdx = (hpIdx + 2 + Math.Sign(d)) % 2,
                        },
                        new ModsPage.ModSetting
                        {
                            Key = "boss_bar",
                            Label = "Boss bar",
                            Kind = ModsPage.SettingKind.Bool,
                            Labels = new[] { "Off", "On" },
                            ReadIndex = () => barOn ? 1 : 0,
                            WriteIndex = i => barOn = i != 0,
                            ReadText = () => barOn ? "On" : "Off",
                            Step = _ => barOn = !barOn,
                        },
                        new ModsPage.ModSetting
                        {
                            Key = "fiend_compact",
                            Label = "Compact crowd size",
                            Kind = ModsPage.SettingKind.Int,
                            ReadText = () => crowd.ToString(),
                            Step = d => crowd = Math.Max(0, Math.Min(8, crowd + Math.Sign(d))),
                        },
                    },
                },
            }, Array.Empty<ModsPage.Row>(), "1 running");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            var card = options.ModCardsForTest[0];
            var choiceRows = card.DrawerClip.Query<VisualElement>(className: "pc-choice-row").ToList();
            Assert.That(choiceRows.Count, Is.EqualTo(2), "Choice and Bool mod settings must render as PcMenuChoiceRow button groups");

            var hpButtons = choiceRows[0].Query<Button>(className: "pc-choice").ToList();
            Assert.That(hpButtons.Count, Is.EqualTo(2));
            Assert.That(hpButtons[0].text, Is.EqualTo("Show all HP"));
            Assert.That(hpButtons[1].text, Is.EqualTo("Only with Sensor/Scan"));
            Assert.That(hpButtons[0].ClassListContains("pc-choice-on"), Is.True);

            var boolButtons = choiceRows[1].Query<Button>(className: "pc-choice").ToList();
            Assert.That(boolButtons.Count, Is.EqualTo(2));
            Assert.That(boolButtons[0].text, Is.EqualTo("Off"), "Bool order must be [ Off ] [ On ]");
            Assert.That(boolButtons[1].text, Is.EqualTo("On"));
            Assert.That(boolButtons[1].ClassListContains("pc-choice-on"), Is.True);

            // Int setting stays a stepper button (not a choice row)
            var stepperButtons = card.DrawerClip.Query<Button>(className: "pc-mod-setting-row").ToList();
            Assert.That(stepperButtons.Count, Is.EqualTo(1));
            Assert.That(stepperButtons[0].text, Does.Contain("Compact crowd size").And.Contain("4"));
        }

        [Test]
        public void ChoiceRowSelectionChangeAnimatesOver120MsAndIdleAllocatesZero()
        {
            int chosen = 0;
            var row = new PcMenuChoiceRow(new VisualElement(), "Mode", new[] { "Alpha", "Beta", "Gamma" }, () => chosen, i => chosen = i);
            Assert.That(row.IsAnimating, Is.False, "initial build snaps without animating");
            row.Tick(1.0);
            row.Pick(2);
            Assert.That(row.IsAnimating, Is.True, "switching choice starts the ~120 ms transition");
            Assert.That(row.Tick(1.0), Is.True, "anchors start on first tick");
            Assert.That(row.Tick(1.05), Is.True, "still animating mid-flight");
            Assert.That(row.Tick(1.15), Is.False, "settles after 120 ms");
            Assert.That(row.IsAnimating, Is.False);
            Assert.That(Allocations.Least(() => row.Tick(2.0)), Is.Zero, "settled ChoiceRow Tick allocates 0 bytes");

            // Regression (review Finding 1): a later pick after an idle gap must still animate over 120 ms, not snap in 0 frames.
            row.Pick(1);
            Assert.That(row.IsAnimating, Is.True);
            Assert.That(row.Tick(5.0), Is.True, "first tick after idle gap anchors _animStart to 5.0");
            Assert.That(row.Tick(5.06), Is.True, "mid-flight 60 ms later");
            Assert.That(row.Tick(5.15), Is.False, "settles after 120 ms");

            // Regression (review Finding 2): rapid A -> B -> C -> A mid-flight leaves no button stuck with inline opacity.
            row.Pick(0); row.Tick(6.0); row.Tick(6.04);
            row.Pick(1); row.Tick(6.06);
            row.Pick(2); row.Tick(6.08);
            row.Pick(0); row.Tick(6.10);
            row.Tick(6.30);
            for (int i = 0; i < row.Buttons.Count; i++)
                Assert.That(row.Buttons[i].style.opacity.keyword, Is.EqualTo(StyleKeyword.Null), $"button {i} must not keep dimmed inline opacity");
        }

        private static readonly object[][] MigratedRowsTable =
        {
            new object[] { OptionsPanel.DisplayPage, "Window mode", 3 },
            new object[] { OptionsPanel.DisplayPage, "VSync", 2 },
            new object[] { OptionsPanel.DisplayPage, "In the background", 2 },
            new object[] { OptionsPanel.DisplayPage, "Pause while minimized", 2 },
            new object[] { OptionsPanel.DisplayPage, "Frame limit when unfocused", 5 },
            new object[] { OptionsPanel.DisplayPage, "Cutscene width", 3 },
            new object[] { OptionsPanel.DisplayPage, "UI layout", 4 },

            new object[] { OptionsPanel.GraphicsPage, "Look", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Glow", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Pyreflies", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Foliage", 3 },
            new object[] { OptionsPanel.GraphicsPage, "Vines", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Path detail", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Shadows", 3 },
            new object[] { OptionsPanel.GraphicsPage, "Ambient occlusion", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Underwater", 3 },
            new object[] { OptionsPanel.GraphicsPage, "Falling water", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Water", 3 },
            new object[] { OptionsPanel.GraphicsPage, "Smooth hands", 2 },
            new object[] { OptionsPanel.GraphicsPage, "High-detail field models", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Yuna", 3 },
            new object[] { OptionsPanel.GraphicsPage, "Rikku", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Anti-aliasing", -1 },
            new object[] { OptionsPanel.GraphicsPage, "Upscaler", 5 },
            new object[] { OptionsPanel.GraphicsPage, "Anime4K quality", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Apply to", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Skip FMV button", 2 },
            new object[] { OptionsPanel.GraphicsPage, "Skip cutscene button", 2 },
            new object[] { OptionsPanel.GraphicsPage, "60 fps movies", 2 },

            new object[] { OptionsPanel.AudioPage, "Music speed", 2 },
            new object[] { OptionsPanel.AudioPage, "Ambience speed", 2 },
            new object[] { OptionsPanel.AudioPage, "Music in the Esc menu", 2 },

            new object[] { OptionsPanel.GamePage, "Game speed", 10 },
            new object[] { OptionsPanel.GamePage, "Flickering lights at normal speed", 2 },
            new object[] { OptionsPanel.GamePage, "KO'd fighters", 2 },
            new object[] { OptionsPanel.GamePage, "Battle camera controls", 2 },
            new object[] { OptionsPanel.GamePage, "Keep KO'd fighters in view", 2 },
            new object[] { OptionsPanel.GamePage, "AP share", 2 },
            new object[] { OptionsPanel.GamePage, "Sensor", 2 },
            new object[] { OptionsPanel.GamePage, "Item pickups", 2 },
            new object[] { OptionsPanel.GamePage, "Message skip", 2 },
            new object[] { OptionsPanel.GamePage, "Cloister of Trials", 2 },
            new object[] { OptionsPanel.GamePage, "Story tutorials", 2 },
            new object[] { OptionsPanel.GamePage, "Lightning dodge", 2 },
            new object[] { OptionsPanel.GamePage, "Auto Tech Copy", 2 },
            new object[] { OptionsPanel.GamePage, "Skip intro · next launch", 2 },
            new object[] { OptionsPanel.GamePage, "Save anywhere", 2 },

            new object[] { OptionsPanel.ControlsPage, "First person turns the leader", 2 },
            new object[] { OptionsPanel.ControlsPage, "Click to move", 2 },
            new object[] { OptionsPanel.ControlsPage, "Menu repeat speed", 3 },

            new object[] { OptionsPanel.InterfacePage, "Auto-hide cursor", 2 },
            new object[] { OptionsPanel.InterfacePage, "Show FPS", 2 },
            new object[] { OptionsPanel.InterfacePage, "Menu background", 3 },
            new object[] { OptionsPanel.InterfacePage, "3D spoils", 2 },
            new object[] { OptionsPanel.InterfacePage, "Minimap: fog of war", 2 },
            new object[] { OptionsPanel.InterfacePage, "Minimap: room number", 2 },
            new object[] { OptionsPanel.InterfacePage, "Vanilla sphere grid bg", 2 },
            new object[] { OptionsPanel.InterfacePage, "Subtitle background", 2 },
            new object[] { OptionsPanel.InterfacePage, "Subtitle speaker", 4 },
            new object[] { OptionsPanel.InterfacePage, "Autosave indicator", 3 },
            new object[] { OptionsPanel.InterfacePage, "Airship map", 3 },

            new object[] { OptionsPanel.ModsPageIndex, "Lua mods", 2 },
            new object[] { OptionsPanel.ModsPageIndex, "Allow cheat mods", 2 },
            new object[] { OptionsPanel.ModsPageIndex, "Allow network mods", 2 },
        };

        [TestCaseSource(nameof(MigratedRowsTable))]
        public void EachMigratedSettingsRowIsAButtonGroup(int page, string name, int expectedButtons)
        {
            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(page);

            string slug = "choice-" + name.ToLowerInvariant().Replace(' ', '-');
            var el = _root.Q<VisualElement>(slug);
            Assert.That(el, Is.Not.Null, $"Settings page {page} row '{name}' should be a PcMenuChoiceRow (element '{slug}')");
            Assert.That(el.ClassListContains("pc-choice-row"), Is.True);
            var buttons = el.Query<Button>(className: "pc-choice").ToList();
            if (expectedButtons > 0)
                Assert.That(buttons.Count, Is.EqualTo(expectedButtons), $"'{name}' button count");
            else
                Assert.That(buttons.Count, Is.GreaterThanOrEqualTo(3), $"'{name}' button count");

            // Read/write round-trip check for every enabled/visible migrated row (rows like Look or
            // environment-gated Graphics rows that need live hardware/scene stay verified if enabled).
            if (name == "Anime4K quality")
            {
                UserSettings.Current.Upscale.Kind = UpscalerKind.Anime4k;
                _view.Options.Show(null, null);
                _view.Options.SetCategory(page);
            }
            else if (name is "Allow cheat mods" or "Allow network mods")
            {
                UserSettings.Current.Mods = true;
                _view.Options.Show(null, null);
                _view.Options.SetCategory(page);
            }
            if (_view.Options.TryRowEnabledForTest(page, name, out bool enabled, out _) && enabled
                && name != "Look" && name != "Window mode" && name != "Game speed")
            {
                Assert.That(_view.Options.TryRowTextForTest(page, name, out string before), Is.True);
                Assert.That(_view.Options.FocusAndStepRowForTest(page, name, 1), Is.True, $"stepping '{name}'");
                Assert.That(_view.Options.TryRowTextForTest(page, name, out string after), Is.True);
                Assert.That(after, Is.Not.EqualTo(before), $"'{name}' should change value when stepped");
                Assert.That(_view.Options.FocusAndStepRowForTest(page, name, -1), Is.True, $"restoring '{name}'");
                Assert.That(_view.Options.TryRowTextForTest(page, name, out string restored), Is.True);
                Assert.That(restored, Is.EqualTo(before), $"'{name}' should restore when stepped back");
            }
        }

        [Test]
        public void MigratedRowsReadAndWriteTheirSettingsAndRespectCommandLineLocks()
        {
            var prefs = UserSettings.Current;
            var options = _view.Options;
            options.Show(null, null);

            // Sample across every page: verify stepping changes the underlying setting and ChoiceRow reflects it.
            bool vsyncBefore = prefs.VSync;
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "VSync", 1), Is.True);
            Assert.That(prefs.VSync, Is.EqualTo(!vsyncBefore));

            var foliageBefore = prefs.Foliage;
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Foliage", 1), Is.True);
            Assert.That(prefs.Foliage, Is.Not.EqualTo(foliageBefore));

            bool musicBefore = prefs.MusicAtGameSpeed;
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.AudioPage, "Music speed", 1), Is.True);
            Assert.That(prefs.MusicAtGameSpeed, Is.EqualTo(!musicBefore));

            bool apBefore = prefs.ApShare;
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1), Is.True);
            Assert.That(prefs.ApShare, Is.EqualTo(!apBefore));

            bool fpBefore = prefs.FirstPersonTurnsLeader;
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.ControlsPage, "First person turns the leader", 1), Is.True);
            Assert.That(prefs.FirstPersonTurnsLeader, Is.EqualTo(!fpBefore));

            int autosaveBefore = prefs.AutosaveIndicator;
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Autosave indicator", 1), Is.True);
            Assert.That(prefs.AutosaveIndicator, Is.Not.EqualTo(autosaveBefore));

            // Command-line override still locks a migrated ChoiceRow.
            OptionsPanel.ApShareArgForTest = "on";
            prefs.ApShare = false;
            var cliGo = new GameObject("cli choice test");
            PauseView cliView = null;
            try
            {
                var cliUi = cliGo.AddComponent<Ui>();
                var cliRoot = new VisualElement();
                cliView = new PauseView(cliRoot, cliUi);
                cliView.OpenForTest();
                cliView.Options.SuppressSaveForTest = true;
                cliView.Options.Show(null, null);
                cliView.Options.SetCategory(OptionsPanel.GamePage);
                Assert.That(cliView.Options.TryRowEnabledForTest(OptionsPanel.GamePage, "AP share", out _, out bool greyed), Is.True);
                Assert.That(greyed, Is.True, "CLI override must grey the ChoiceRow");
                Assert.That(cliView.Options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out string txt), Is.True);
                Assert.That(txt, Does.Contain("(command line)").And.Contain("On"));
                cliView.Options.FocusAndStepRowForTest(OptionsPanel.GamePage, "AP share", 1);
                Assert.That(prefs.ApShare, Is.False, "CLI override must prevent mutating the saved preference");
            }
            finally
            {
                cliView?.Dispose();
                UnityEngine.Object.DestroyImmediate(cliGo);
            }
        }

        [Test]
        public void AntiAliasingShowsMsaaUnavailableNoteWhenDeviceLacksMsaa()
        {
            if (AntiAliasingSettings.MsaaSupported) Assert.Ignore("requires non-MSAA device (batchmode/Null or OpenGL without depth resolve)");
            UserSettings.Current.AntiAliasing = (int)AntiAliasingMode.Msaa4x;
            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.GraphicsPage);
            Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Anti-aliasing", out string text), Is.True);
            Assert.That(text, Does.Contain("MSAA unavailable"));
            Assert.That(OptionsPanel.LuaModsStatusNote(saved: true, effective: false, commandLinePinned: false), Is.EqualTo("Off (this run)"));
            Assert.That(OptionsPanel.LuaModsStatusNote(saved: false, effective: true, commandLinePinned: false), Is.EqualTo("On (this run)"));
            Assert.That(OptionsPanel.LuaModsStatusNote(saved: true, effective: true, commandLinePinned: false), Is.Null);
            Assert.That(OptionsPanel.LuaModsStatusNote(saved: true, effective: false, commandLinePinned: true), Is.Null);
        }

        [Test]
        public void ChoiceRowWithCommandLineSuffixWrapsInsteadOfOverflowingAtMaxScale()
        {
            // Reproduces live 1280x720 @ 162% scale overflow when "(command line)" widens .pc-choice-header so
            // header + button group barely exceeds the row width: .pc-choice-line must wrap under the header
            // rather than shrinking and letting its flex-shrink:0 button group protrude past the row's right edge.
            OptionsPanel.SetRunDisplayForTest(new DisplayChoice(1280, 720, 1, -1, true, true, false));
            InterfaceScale.WindowForTest = new Vector2Int(1280, 720);
            UserSettings.Current.UiScale = InterfaceScale.Max;
            float panelScale = InterfaceScale.Panel(InterfaceScale.Max, 1280, 720);
            float ppu = InterfaceScale.PixelsPerUnit(1280, 720);
            int logicalW = Mathf.RoundToInt(1280f / (ppu * panelScale));
            int logicalH = Mathf.RoundToInt(720f / (ppu * panelScale));

            using var panel = new MenuPanel(logicalW, logicalH);
            var go = new GameObject("cli wrap layout test");
            PauseView view = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                view = new PauseView(panel.Root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.DisplayPage);
                view.FitShell();
                panel.Layout();

                foreach (var row in options.ChoiceRowsOnPageForTest(OptionsPanel.DisplayPage))
                {
                    if (row.Root.resolvedStyle.display == DisplayStyle.None) continue;
                    string report = row.LayoutReport(out bool fits);
                    Assert.That(fits, Is.True, $"Display / {row.Name} overflowed at 1280x720@162%: {report}");
                }
            }
            finally
            {
                InterfaceScale.WindowForTest = default;
                OptionsPanel.ResetDisplayForTest();
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>The buttons of the Walking model mod's row, the longest there is (ModdingApi72Tests holds them to the mod's own).</summary>
        internal static readonly string[] WalkingModelLabels =
        {
            "Story (Tidus)", "Yuna", "Yuna: wedding dress", "Yuna: FFX-2 Gunner", "Auron", "Wakka", "Lulu", "Kimahri", "Rikku", "Rikku: FFX-2 Thief",
            "Seymour", "Jecht", "Braska", "Yunalesca", "Cid", "Maester Kinoc", "Botta",
        };

        [TestCase(1024, 768, 1.0f, false)]
        [TestCase(1024, 768, 1.62f, false)]
        [TestCase(1024, 768, 1.62f, true)]
        [TestCase(1280, 720, 0.85f, false)]
        [TestCase(1280, 720, 1.0f, false)]
        [TestCase(1280, 720, 1.25f, false)]
        [TestCase(1280, 720, 1.62f, false)]
        [TestCase(1280, 720, 1.62f, true)]
        [TestCase(1920, 1080, 0.85f, false)]
        [TestCase(1920, 1080, 1.0f, false)]
        [TestCase(1920, 1080, 1.25f, false)]
        [TestCase(1920, 1080, 1.62f, false)]
        [TestCase(1920, 1080, 1.62f, true)]
        [TestCase(2560, 1080, 1.0f, false)]
        [TestCase(2560, 1080, 1.62f, false)]
        [TestCase(2560, 1080, 1.62f, true)]
        public void EveryChoiceRowFitsItsLabelsWithoutTruncationOnEveryPage(int width, int height, float uiScale, bool classic)
        {
            LiveLook.ResetForTest(classic: classic, pinned: classic);
            InterfaceScale.WindowForTest = new Vector2Int(width, height);
            UserSettings.Current.UiScale = uiScale;
            float panelScale = InterfaceScale.Panel(uiScale, width, height);
            float ppu = InterfaceScale.PixelsPerUnit(width, height);
            int logicalW = Mathf.RoundToInt(width / (ppu * panelScale));
            int logicalH = Mathf.RoundToInt(height / (ppu * panelScale));

            // Seed Mods page with boss-bars' real settings (including long labels like "Only with Sensor/Scan" and "Crimson Radiance")
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    Version = "1.0.0",
                    Description = "Herald boss HP bars, phase transitions, Overdrive gauges, helper plates, and anchored fiend plates.",
                    IsEnabled = () => true,
                    IsRunning = () => true,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting { Key = "hp_visibility", Label = "HP visibility", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Show all HP", "Only with Sensor/Scan" } },
                        new ModsPage.ModSetting { Key = "multiboss_layout", Label = "Multi-boss layout", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Lead + row", "Peers" } },
                        new ModsPage.ModSetting { Key = "overkill_style", Label = "Overkill banner", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Crimson Radiance", "Gilded Break", "Crimson Shatter", "Radiant" } },
                        new ModsPage.ModSetting { Key = "fiend_theme", Label = "Fiend plate style", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Ink", "Tile", "Numbers", "Bare" } },
                        new ModsPage.ModSetting { Key = "fiend_visibility", Label = "Fiend visibility", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Always", "After hit / target", "Targeted only" } },
                        new ModsPage.ModSetting { Key = "fiend_hud", Label = "Fiend HUD collision", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Move up", "Fade", "Hide" } },
                        new ModsPage.ModSetting { Key = "boss_bar", Label = "Boss bar", Kind = ModsPage.SettingKind.Bool, Labels = new[] { "Off", "On" } },
                    },
                },
                // (mp-full-avatar-roster, review R1: at 125% and up its later buttons were outside the row. The row of the first ten
                // choices, which it was before, is as long as one may be that stays on two lines.)
                new ModsPage.ModCard
                {
                    Id = "walk-model",
                    Name = "Walking model",
                    Version = "1.1.0",
                    Description = "Choose who you walk as.",
                    IsEnabled = () => true,
                    IsRunning = () => true,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting { Key = "walker", Label = "Walk as", Kind = ModsPage.SettingKind.Choice, Labels = WalkingModelLabels },
                        new ModsPage.ModSetting { Key = "ten", Label = "Ten choices", Kind = ModsPage.SettingKind.Choice, Labels = WalkingModelLabels.Take(10).ToArray() },
                    },
                },
            }, Array.Empty<ModsPage.Row>(), "2 of 2 mods running.");

            using var panel = new MenuPanel(logicalW, logicalH);
            var go = new GameObject("layout test");
            PauseView view = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                view = new PauseView(panel.Root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                // Show Anime4K quality row too so even conditional visible: rows are checked
                UserSettings.Current.Upscale.Kind = UpscalerKind.Anime4k;
                options.Show(null, null);
                view.FitShell();

                // Expand both mods so their choice rows are laid out too
                options.SetCategory(OptionsPanel.ModsPageIndex);
                options.Tick(true, 1.0);
                foreach (var card in options.ModCardsForTest) card.SetExpanded(true, 1.0, animate: false);

                List<string> failures = new List<string>(), longest = new List<string>();
                int checkedRows = 0;
                for (int page = 0; page < options.PageCount; page++)
                {
                    options.SetCategory(page);
                    view.FitShell();
                    panel.Layout();
                    foreach (var row in options.ChoiceRowsOnPageForTest(page))
                    {
                        if (row.Root.resolvedStyle.display == DisplayStyle.None) continue;
                        checkedRows++;
                        string report = row.LayoutReport(out bool fits);
                        if (row.Name is "Walk as" or "Ten choices" or "Game speed")
                        {
                            longest.Add(row.Name);
                            TestContext.Out.WriteLine($"{row.Name}: {report} lines of {string.Join(", ", row.Buttons.GroupBy(b => b.worldBound.yMin).Select(l => $"{l.Count()} ({l.Sum(b => b.layout.width):0})"))}");
                        }
                        if (!fits) failures.Add($"[{width}x{height}@{uiScale:0.##} {(classic ? "Classic" : "Remastered")} ({logicalW}x{logicalH}) {OptionsPanel.Categories[page]} / {row.Name}] {report}");
                    }
                }
                Assert.That(longest, Is.EquivalentTo(new[] { "Walk as", "Ten choices", "Game speed" }));
                Assert.That(checkedRows, Is.GreaterThanOrEqualTo(50), "expected all migrated Settings + mod choice rows to be laid out and verified");
                Assert.That(failures, Is.Empty, string.Join("\n", failures));
            }
            finally
            {
                InterfaceScale.WindowForTest = default;
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Whichever choice of a long row is picked, every button stays where it is: none goes to another line from under the pointer.</summary>
        [Test]
        public void PickingAChoiceOfALongRowMovesNoButton([Values(847, 765, 566)] int width) // the Mods page's at 100%, 125% and 162%
        {
            using var panel = new MenuPanel(1280, 720);
            var page = new VisualElement { style = { width = width } };
            panel.Root.Add(page);
            int chosen = 0;
            var row = new PcMenuChoiceRow(page, "Walk as", WalkingModelLabels, () => chosen, i => chosen = i);
            panel.Layout();
            string report = row.LayoutReport(out bool fits);
            Assert.That(fits, Is.True, report);
            var before = row.Buttons.Select(b => b.worldBound).ToList();
            for (int i = 0; i < row.Count; i++)
            {
                row.Pick(i);
                panel.Layout();
                Assert.That(row.Buttons[i].ClassListContains("pc-choice-on"), Is.True);
                Assert.That(row.Buttons.Select(b => b.worldBound), Is.EqualTo(before), WalkingModelLabels[i]);
            }
        }

        [TestCase(1920, 1080, 1.0f, false)]
        [TestCase(1920, 1080, 2.0f, false)]
        [TestCase(1280, 720, 2.0f, true)]
        public void FogOfWarDescriptionWrapsAtUiScale2AndSelectionMoveDoesNotShiftRows(int width, int height, float uiScale, bool forceRawScale2)
        {
            // Lane B397: "Minimap: fog of war" has a wrapped description line under it in smaller, dimmer text,
            // fits inside the page at UI scale 2 (both clamped top scale 162% and raw panel scale 2.0), and moving
            // the cursor across Interface rows does not change any row's position or size.
            InterfaceScale.WindowForTest = new Vector2Int(width, height);
            UserSettings.Current.UiScale = uiScale;
            float panelScale = forceRawScale2 ? 2.0f : InterfaceScale.Panel(uiScale, width, height);
            float ppu = InterfaceScale.PixelsPerUnit(width, height);
            int logicalW = Mathf.RoundToInt(width / (ppu * panelScale));
            int logicalH = Mathf.RoundToInt(height / (ppu * panelScale));

            using var panel = new MenuPanel(logicalW, logicalH);
            var go = new GameObject("fog description layout test");
            PauseView view = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                view = new PauseView(panel.Root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.InterfacePage);
                view.FitShell();
                panel.Layout();

                Assert.That(options.TryRowDescriptionForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out string descText, out Label desc), Is.True);
                Assert.That(descText, Is.EqualTo("Only inside Sin and the Omega Ruins: hides the parts of the map you haven't walked yet."));
                Assert.That(desc, Is.Not.Null);
                Assert.That(desc.ClassListContains("pc-setting-desc"), Is.True);

                var fogRow = panel.Root.Q<VisualElement>("choice-minimap:-fog-of-war");
                var roomNumRow = panel.Root.Q<VisualElement>("choice-minimap:-room-number");
                Assert.That(fogRow, Is.Not.Null);
                Assert.That(roomNumRow, Is.Not.Null);
                var page = fogRow.parent;
                Assert.That(page, Is.Not.Null);

                // Drawn under the row, above the next row, and inside the page's horizontal bounds.
                var rowRect = fogRow.worldBound;
                var descRect = desc.worldBound;
                var nextRect = roomNumRow.worldBound;
                var pageRect = page.worldBound;
                Assert.That(descRect.yMin, Is.GreaterThanOrEqualTo(rowRect.yMax - 1f), "description must sit under the fog row");
                Assert.That(descRect.yMax, Is.LessThanOrEqualTo(nextRect.yMin + 1f), "description must stay above the next row");
                Assert.That(descRect.xMin, Is.GreaterThanOrEqualTo(pageRect.xMin - 0.5f), "description left inside page");
                Assert.That(descRect.xMax, Is.LessThanOrEqualTo(pageRect.xMax + 0.5f), "description right inside page");
                Assert.That(descRect.width, Is.GreaterThan(40f));
                Assert.That(descRect.height, Is.GreaterThan(10f));

                // Smaller font and wrapped text.
                var nameLabel = fogRow.Q<Label>(className: "pc-choice-name");
                Assert.That(nameLabel, Is.Not.Null);
                Assert.That(desc.resolvedStyle.whiteSpace, Is.EqualTo(WhiteSpace.Normal), "description must wrap");
                Assert.That(desc.resolvedStyle.fontSize, Is.LessThan(nameLabel.resolvedStyle.fontSize), "description font must be smaller than the row label");

                if (forceRawScale2 || uiScale >= 1.6f)
                {
                    // At narrow/UI-scale-2 widths, the full sentence exceeds one line and must wrap to >= 2 lines.
                    Vector2 singleLine = desc.MeasureTextSize(desc.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                    if (singleLine.x > descRect.width + 1f)
                        Assert.That(descRect.height, Is.GreaterThan(singleLine.y * 1.4f), $"description should wrap onto multiple lines (singleLine={singleLine}, laidOut={descRect.size})");
                }

                // Moving selection and scrolling across Interface rows must not shift any row's or description's local
                // layout inside the ScrollView content container.
                var rowsBefore = new List<Rect>();
                foreach (var r in options.ChoiceRowsOnPageForTest(OptionsPanel.InterfacePage))
                    rowsBefore.Add(r.Root.layout);
                var descBefore = desc.layout;

                options.Navigate(false, false, false, true, false); // enter rows
                for (int step = 0; step < 6; step++)
                {
                    options.Navigate(false, true, false, false, false);
                    panel.Layout();
                    var choiceRows = options.ChoiceRowsOnPageForTest(OptionsPanel.InterfacePage);
                    for (int i = 0; i < choiceRows.Count; i++)
                    {
                        var after = choiceRows[i].Root.layout;
                        Assert.That(after.y, Is.EqualTo(rowsBefore[i].y).Within(0.5f), $"row '{choiceRows[i].Name}' shifted in layout on selection step {step}");
                        Assert.That(after.height, Is.EqualTo(rowsBefore[i].height).Within(0.5f), $"row '{choiceRows[i].Name}' changed height on selection step {step}");
                    }
                    Assert.That(desc.layout.y, Is.EqualTo(descBefore.y).Within(0.5f), $"description shifted in layout on selection step {step}");
                    Assert.That(desc.layout.height, Is.EqualTo(descBefore.height).Within(0.5f), $"description height changed on selection step {step}");
                }
            }
            finally
            {
                InterfaceScale.WindowForTest = default;
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [TestCase(1920, 1080, 0.85f)]
        [TestCase(1920, 1080, 1.00f)]
        [TestCase(1920, 1080, 1.25f)]
        [TestCase(1920, 1080, 2.00f)]
        [TestCase(2560, 1080, 0.85f)]
        [TestCase(2560, 1080, 1.00f)]
        [TestCase(2560, 1080, 1.25f)]
        [TestCase(2560, 1080, 2.00f)]
        public void LongRowDescriptionWrapsCleanlyAcrossScalesAndAspectsWithoutAffectingEmptyRowsOrFocus(int width, int height, float uiScale)
        {
            // Review B397, lane B406: a row without a description takes no height (one .pc-setting-desc label per
            // described row on Interface, no Map header), long text wraps cleanly inside page bounds at 85/100/125/200%
            // on 16:9 and 21:9, and focus / hit area of the row itself are unchanged.
            InterfaceScale.WindowForTest = new Vector2Int(width, height);
            UserSettings.Current.UiScale = uiScale;
            float panelScale = InterfaceScale.Panel(uiScale, width, height);
            float ppu = InterfaceScale.PixelsPerUnit(width, height);
            int logicalW = Mathf.RoundToInt(width / (ppu * panelScale));
            int logicalH = Mathf.RoundToInt(height / (ppu * panelScale));

            using var panel = new MenuPanel(logicalW, logicalH);
            var go = new GameObject("long description layout test");
            PauseView view = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                view = new PauseView(panel.Root, ui);
                view.OpenForTest();
                var options = view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.InterfacePage);
                view.FitShell();
                panel.Layout();

                // Empty rows take no height: only "Minimap: fog of war" has a .pc-setting-desc label, and no "Map" header exists.
                var fogRow = panel.Root.Q<VisualElement>("choice-minimap:-fog-of-war");
                var roomNumRow = panel.Root.Q<VisualElement>("choice-minimap:-room-number");
                Assert.That(fogRow, Is.Not.Null);
                Assert.That(roomNumRow, Is.Not.Null);
                var page = fogRow.parent;
                // Lane B406: every Interface row has a description, one label each, and nothing else carries the class.
                var described = options.RowsForTest(OptionsPanel.InterfacePage).Where(r => !string.IsNullOrWhiteSpace(r.Description)).ToList();
                Assert.That(described.Count, Is.GreaterThan(0));
                var allDescs = page.Query<Label>(className: "pc-setting-desc").ToList();
                Assert.That(allDescs.Select(l => l.name), Is.EquivalentTo(described.Select(r => r.Label.name)),
                    "each row with a description has one .pc-setting-desc label and no other element has the class");
                foreach (var lbl in page.Query<Label>().ToList())
                    Assert.That(lbl.text, Is.Not.EqualTo("Map"), "standalone Map section header must remain removed");

                // A row without a description takes no extra room: on Audio, "Voice" (no description) sits as close to
                // "Movies" as "Voice" sits to "Sound effects" (no description either). The described row keeps the
                // hit-area height of its neighbour.
                options.SetCategory(OptionsPanel.AudioPage);
                view.FitShell();
                panel.Layout();
                var audio = options.RowsForTest(OptionsPanel.AudioPage);
                VisualElement AudioRow(string name) => audio.First(r => r.Name == name).Element;
                float emptyGap = AudioRow("Movies").layout.yMin - AudioRow("Voice").layout.yMax;
                float baselineGap = AudioRow("Voice").layout.yMin - AudioRow("Sound effects").layout.yMax;
                Assert.That(emptyGap, Is.EqualTo(baselineGap).Within(0.5f), "empty row must add zero extra vertical space");
                Assert.That(fogRow.layout.height, Is.EqualTo(roomNumRow.layout.height).Within(0.5f), "row hit-area height must be unchanged");
                options.SetCategory(OptionsPanel.InterfacePage);
                view.FitShell();
                panel.Layout();

                // Focus / input invariants: description is non-focusable and ignores pointer picking; keyboard navigation
                // steps directly across the described row without landing on the description.
                Assert.That(options.TryRowDescriptionForTest(OptionsPanel.InterfacePage, "Minimap: fog of war", out _, out Label desc), Is.True);
                Assert.That(desc.focusable, Is.False);
                Assert.That(desc.pickingMode, Is.EqualTo(PickingMode.Ignore));

                // Long text (~240 chars) wraps cleanly onto multiple lines inside page bounds without horizontal overflow.
                desc.text = "Only inside Sin (Sea of Sorrow and City of Dying Dreams) and the Omega Ruins: hides the parts of the room you have not walked yet and reveals them softly as you explore, while leaving the story objective arrow and your own marker visible at all times.";
                panel.Layout();

                var descRect = desc.worldBound;
                var pageRect = page.worldBound;
                Vector2 singleLine = desc.MeasureTextSize(desc.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                Assert.That(descRect.xMin, Is.GreaterThanOrEqualTo(pageRect.xMin - 0.5f), "long desc left inside page");
                Assert.That(descRect.xMax, Is.LessThanOrEqualTo(pageRect.xMax + 0.5f), "long desc right inside page");
                Assert.That(descRect.yMin, Is.GreaterThanOrEqualTo(fogRow.worldBound.yMax - 1f), "long desc starts under fog row");
                Assert.That(descRect.yMax, Is.LessThanOrEqualTo(roomNumRow.worldBound.yMin + 1f), "long desc stays above next row");
                Assert.That(descRect.height, Is.GreaterThan(singleLine.y * 1.4f),
                    $"long description must wrap onto >= 2 lines at {width}x{height}@{uiScale:0.##} (singleLine={singleLine}, laidOut={descRect.size})");
            }
            finally
            {
                InterfaceScale.WindowForTest = default;
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void WhitespaceOnlyDescriptionCreatesNoDescriptionElement()
        {
            // Review B397: AttachDescription must ignore whitespace-only strings just like null/empty so a blank
            // description never inserts an empty line into the Settings page. (Lane B406 gave every Interface row a
            // description, so the probe is a fresh row instead of a real one.)
            var options = _view.Options;
            var attach = typeof(OptionsPanel).GetMethod("AttachDescription", Any);
            var rowType = typeof(OptionsPanel).GetNestedType("Row", BindingFlags.NonPublic);
            Assert.That(attach, Is.Not.Null);
            Assert.That(rowType, Is.Not.Null);
            var probe = Activator.CreateInstance(rowType, nonPublic: true);
            rowType!.GetField("Name", Any)!.SetValue(probe, "Whitespace probe");
            attach!.Invoke(options, new object[] { OptionsPanel.InterfacePage, probe, "   \t  " });

            Assert.That(rowType.GetField("Description", Any)!.GetValue(probe), Is.Null, "whitespace-only description must be ignored");
            Assert.That(rowType.GetField("DescriptionLabel", Any)!.GetValue(probe), Is.Null, "whitespace-only description must not create a Label");
            Assert.That(_root.Query<Label>(name: "desc-whitespace-probe").First(), Is.Null, "no label may be added for it");
        }

        [TestCase(2725, 1343, 0.75f, true)]
        [TestCase(1024, 768, 1.62f, true)]
        [TestCase(1024, 768, 1.62f, false)]
        [TestCase(1920, 1080, 1.0f, false)]
        [TestCase(800, 450, 1.62f, true)]
        [TestCase(800, 450, 1.62f, false)]
        public void EverySettingsRowKeepsItsChipOnTheNameLine(int width, int height, float uiScale, bool classic)
        {
            // Lane B461 (the owner, 2026-12-16, Settings > Graphics at 2725x1343 and UI 75% in the Classic look: the
            // chips of Pyreflies and Path detail "are on the next line instead of same line"): over every Settings
            // page, every choice row that shows a chip keeps it beside its name on the name's line, whole inside the
            // row. The first case is the owner's window; 1024x768 at 162% is the narrowest layout there is.
            LiveLook.ResetForTest(classic: classic, pinned: classic);
            InterfaceScale.WindowForTest = new Vector2Int(width, height);
            float uiScaleBefore = UserSettings.Current.UiScale;
            UserSettings.Current.UiScale = uiScale;
            try
            {
                float panelScale = InterfaceScale.Panel(uiScale, width, height);
                float ppu = InterfaceScale.PixelsPerUnit(width, height);
                int logicalW = Mathf.RoundToInt(width / (ppu * panelScale));
                int logicalH = Mathf.RoundToInt(height / (ppu * panelScale));

                using var panel = new MenuPanel(logicalW, logicalH);
                var go = new GameObject("chip rows layout test");
                PauseView view = null;
                try
                {
                    var ui = go.AddComponent<Ui>();
                    view = new PauseView(panel.Root, ui);
                    view.OpenForTest();
                    var options = view.Options;
                    options.SuppressSaveForTest = true;
                    // the Anime4K quality row too, so every row that can show is laid out
                    UserSettings.Current.Upscale.Kind = UpscalerKind.Anime4k;
                    options.Show(null, null);
                    var failures = new List<string>();
                    var ownChips = new List<string>();
                    // long, as a status can be: wider than many a row at the smallest window, to try "never wrap"
                    const string planted = "Remastered (Remastered look), as the command line --look=remastered set it";
                    int chipRows = 0;
                    for (int page = 0; page < options.PageCount; page++)
                    {
                        options.SetCategory(page);
                        view.FitShell();
                        panel.Layout();
                        // every visible choice row wears a chip for this reading: its own (the status the panel gives it,
                        // as on the owner's Pyreflies and Path detail rows in the Classic look) or a planted one
                        foreach (var row in options.ChoiceRowsOnPageForTest(page))
                        {
                            if (row.Root.resolvedStyle.display == DisplayStyle.None) continue;
                            var own = row.Root.Q<Label>(className: "pc-choice-note");
                            bool hasOwn = own != null && own.resolvedStyle.display != DisplayStyle.None;
                            if (hasOwn) ownChips.Add($"{OptionsPanel.Categories[page]} / {row.Name}: '{own!.text}'");
                            row.SetNote(hasOwn ? own!.text : planted);
                        }
                        panel.Layout();
                        foreach (var row in options.ChoiceRowsOnPageForTest(page))
                        {
                            if (row.Root.resolvedStyle.display == DisplayStyle.None) continue;
                            var note = row.Root.Q<Label>(className: "pc-choice-note");
                            if (note == null || note.resolvedStyle.display == DisplayStyle.None) continue;
                            chipRows++;
                            string report = row.LayoutReport(out bool fits);
                            if (!fits) failures.Add($"[{width}x{height}@{uiScale:0.##} {(classic ? "Classic" : "Remastered")} ({logicalW}x{logicalH})"
                                + $" {OptionsPanel.Categories[page]} / {row.Name}, chip '{note.text}'] {report}");
                        }
                    }
                    // the owner's two rows, with the chips the panel itself gives them
                    string where = $"{width}x{height}@{uiScale:0.##} {(classic ? "Classic" : "Remastered")}";
                    if (classic)
                        foreach (string ownerRow in new[] { "Pyreflies", "Path detail" })
                            Assert.That(ownChips, Has.Some.Contains(ownerRow + ":"),
                                $"{where}: '{ownerRow}' shows its own chip (chips seen: {string.Join("; ", ownChips)})");
                    Assert.That(chipRows, Is.GreaterThanOrEqualTo(1), "expected the rows with a chip to be laid out and verified");
                    Assert.That(failures, Is.Empty, string.Join("\n", failures));
                }
                finally
                {
                    InterfaceScale.WindowForTest = default;
                    view?.Dispose();
                    UnityEngine.Object.DestroyImmediate(go);
                }
            }
            finally { UserSettings.Current.UiScale = uiScaleBefore; }
        }

        private sealed class MenuPanel : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset _font;

            internal readonly VisualElement Root;

            internal MenuPanel(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                _panel = create.Invoke(null, new object[] { _owner });
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = _panel.GetType().GetField("m_VisualTreeUpdater", Any).GetValue(_panel);
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null);
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");

                Root = (VisualElement)_panel.GetType().GetProperty("visualTree", Any).GetValue(_panel);
                Root.AddToClassList("ui-game");
                Root.style.width = width;
                Root.style.height = height;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var ffxu = Resources.Load<StyleSheet>("ffxu");
                if (ffxu != null) Root.styleSheets.Add(ffxu);
                var pcMenu = Resources.Load<StyleSheet>("pc-menu");
                if (pcMenu != null) Root.styleSheets.Add(pcMenu);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
            }

            internal void Layout()
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                (_panel as IDisposable)?.Dispose();
                TextCoreTestFonts.Destroy(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }
    }
}
