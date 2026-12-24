using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B357 (mods-ui), Slice 1: Settings › Mods card layout, checkboxes, collapsible settings panels,
    /// disabled-mod warning, unscaled-time animations, in-place updates (no ModsPage.Version rebuild on toggle/expand),
    /// and keyboard/pad navigation.
    /// </summary>
    public sealed class ModsPageUiTests
    {
        private GameObject _hostGo;
        private PauseView _view;
        private VisualElement _root;
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-mods-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _hostGo = new GameObject("mods ui test");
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
            _view?.Dispose();
            _view = null;
            if (_hostGo != null) UnityEngine.Object.DestroyImmediate(_hostGo);
            if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
                try { Directory.Delete(_tempDir, true); } catch (IOException) { }
        }

        [Test]
        public void DisablingRunningModPreservesDeclaredSettingsAndAllowsSavingWhileOff()
        {
            string modsDir = Path.Combine(_tempDir, "mods");
            string settingsDir = Path.Combine(_tempDir, "mod-settings");
            string modDir = Path.Combine(modsDir, "demo-mod");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"demo-mod\"\n" +
                "name = \"Demo Mod\"\n" +
                "version = \"1.2.3\"\n" +
                "api = 14\n" +
                "enabled = true\n" +
                "description = \"One line description for testing.\"\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"),
                "ffxu.ui.settings({\n" +
                "  { key = \"hp_mode\", label = \"HP visibility\", kind = \"choice\", choices = { \"all\", \"sensor\" }, labels = { \"Show all HP\", \"Only with Sensor/Scan\" }, default = \"all\" },\n" +
                "  { key = \"flag\", label = \"Show banner\", kind = \"bool\", default = true },\n" +
                "  { key = \"count\", label = \"Crowd size\", kind = \"int\", min = 0, max = 8, step = 1, default = 4 },\n" +
                "})\n");

            bool enabledChoice = true;
            var host = new ModHost(new StubServices(), new ModState(), id => id == "demo-mod" ? enabledChoice : (bool?)null);
            host.SettingsFolder = settingsDir;
            host.LoadAll(modsDir);

            var mod = host.Find("demo-mod");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True);
            Assert.That(mod.Description, Is.EqualTo("One line description for testing."));
            Assert.That(mod.DeclaredSettings.Count, Is.EqualTo(3));
            Assert.That(host.FormatModSetting("demo-mod", "hp_mode"), Is.EqualTo("Show all HP"));

            // Turning the mod off preserves its declared settings so an open settings panel stays editable
            // with the off-mod warning, and edits persist for when the mod is turned back on.
            enabledChoice = false;
            host.SetEnabled("demo-mod", false);
            Assert.That(mod.Enabled, Is.False);
            Assert.That(mod.Running, Is.False);
            Assert.That(mod.DeclaredSettings.Count, Is.EqualTo(3), "disabling a mod must preserve its declared settings");
            Assert.That(host.StepModSetting("demo-mod", "hp_mode", 1), Is.True, "settings should remain editable while mod is off");
            Assert.That(host.FormatModSetting("demo-mod", "hp_mode"), Is.EqualTo("Only with Sensor/Scan"));

            // Re-enabling loads the value saved while the mod was off.
            enabledChoice = true;
            host.SetEnabled("demo-mod", true);
            var reloaded = host.Find("demo-mod");
            Assert.That(reloaded.Running, Is.True);
            Assert.That(host.FormatModSetting("demo-mod", "hp_mode"), Is.EqualTo("Only with Sensor/Scan"));
        }

        [Test]
        public void ModsPageBuildsCardElementsWithCheckboxDescriptionDisclosureAndError()
        {
            bool bossOn = true;
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    Version = "1.0.0",
                    Description = "Herald boss HP bars and fiend plates.",
                    IsEnabled = () => bossOn,
                    IsRunning = () => bossOn,
                    Toggle = () => bossOn = !bossOn,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting { Key = "hp_visibility", Label = "HP visibility", Kind = ModsPage.SettingKind.Choice, Labels = new[] { "Show all HP", "Only with Sensor/Scan" }, ReadText = () => "Show all HP" },
                    },
                },
                new ModsPage.ModCard
                {
                    Id = "plain-mod",
                    Name = "Plain mod",
                    Version = "0.5.0",
                    Description = "",
                    IsEnabled = () => false,
                    IsRunning = () => false,
                },
                new ModsPage.ModCard
                {
                    Id = "broken-mod",
                    Name = "Broken mod",
                    Version = "0.1.0",
                    IsEnabled = () => true,
                    IsRunning = () => false,
                    StatusBadge = () => "Error",
                    Error = () => "Last error: syntax error near 'end'",
                },
            }, new[]
            {
                new ModsPage.Row { Name = "Reload all mods", Read = () => "Reload" },
            }, "1 of 3 mods running.");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            Assert.That(options.ModCardsForTest.Count, Is.EqualTo(3));
            var boss = options.ModCardsForTest[0];
            var plain = options.ModCardsForTest[1];
            var broken = options.ModCardsForTest[2];

            Assert.That(boss.Checkbox.ClassListContains("pc-mod-checkbox-on"), Is.True);
            Assert.That(boss.HasSettings, Is.True);
            Assert.That(boss.Arrow.parent.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(boss.CardBox.Q<Label>(className: "pc-mod-desc").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(boss.CardBox.Q<Label>(className: "pc-mod-desc").text, Is.EqualTo("Herald boss HP bars and fiend plates."));

            Assert.That(plain.Checkbox.ClassListContains("pc-mod-checkbox-on"), Is.False);
            Assert.That(plain.HasSettings, Is.False);
            Assert.That(plain.Arrow.parent.style.display.value, Is.EqualTo(DisplayStyle.None), "no disclosure arrow without settings");
            Assert.That(plain.CardBox.Q<Label>(className: "pc-mod-desc").style.display.value, Is.EqualTo(DisplayStyle.None), "no description line when empty");

            Assert.That(broken.HasError, Is.True);
            Assert.That(broken.Checkbox.ClassListContains("pc-mod-checkbox-error"), Is.True);
            Assert.That(broken.ErrorClip.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(broken.ErrorLabel.text, Is.EqualTo("Last error: syntax error near 'end'"));
        }

        [Test]
        public void ToggleAndExpandUpdateElementsInPlaceWithoutModsPageVersionRebuild()
        {
            bool enabled = true;
            int settingVal = 0;
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    Version = "1.0.0",
                    IsEnabled = () => enabled,
                    IsRunning = () => enabled,
                    Toggle = () => { enabled = !enabled; ModsPage.SetStatus(enabled ? "1 running" : "0 running"); },
                    Settings = new[]
                    {
                        new ModsPage.ModSetting
                        {
                            Key = "hp_visibility",
                            Label = "HP visibility",
                            Kind = ModsPage.SettingKind.Choice,
                            Labels = new[] { "Show all HP", "Only with Sensor/Scan" },
                            ReadText = () => settingVal == 0 ? "Show all HP" : "Only with Sensor/Scan",
                            Step = dir => settingVal = (settingVal + 2 + Math.Sign(dir)) % 2,
                        },
                    },
                },
            }, Array.Empty<ModsPage.Row>(), "1 running");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 10.0);

            int versionBefore = ModsPage.Version;
            var cardBefore = options.ModCardsForTest[0];
            var rootBefore = cardBefore.Root;
            var checkboxBefore = cardBefore.Checkbox;
            var drawerBefore = cardBefore.DrawerClip;

            // Enter rows and move down to Boss bars card (Lua mods -> Allow cheat mods -> Allow network mods -> Multiplayer relay -> Boss bars; Mod actions is disabled when count == 0)
            options.Navigate(false, false, false, true, false); // into rows (Lua mods)
            options.Navigate(false, true, false, false, false); // Allow cheat mods
            options.Navigate(false, true, false, false, false); // Allow network mods
            options.Navigate(false, true, false, false, false); // Multiplayer relay
            options.Navigate(false, true, false, false, false); // Boss bars card
            Assert.That(options.FocusedModCardForTest, Is.SameAs(cardBefore));

            // Right expands in place
            options.Navigate(false, false, false, true, false);
            Assert.That(cardBefore.Expanded, Is.True);
            Assert.That(ModsPage.Version, Is.EqualTo(versionBefore), "expand must not bump ModsPage.Version");
            Assert.That(options.ModCardsForTest[0], Is.SameAs(cardBefore));
            Assert.That(options.ModCardsForTest[0].Root, Is.SameAs(rootBefore));
            Assert.That(options.ModCardsForTest[0].Checkbox, Is.SameAs(checkboxBefore));
            Assert.That(options.ModCardsForTest[0].DrawerClip, Is.SameAs(drawerBefore));

            // Confirm toggles mod in place (stays on same card, same VisualElements, no Version bump)
            options.Navigate(false, false, false, false, true);
            Assert.That(enabled, Is.False);
            Assert.That(ModsPage.Version, Is.EqualTo(versionBefore), "toggle must not bump ModsPage.Version");
            Assert.That(options.ModCardsForTest[0], Is.SameAs(cardBefore));
            Assert.That(options.ModCardsForTest[0].Root, Is.SameAs(rootBefore));
            Assert.That(options.ModCardsForTest[0].Checkbox, Is.SameAs(checkboxBefore));
            Assert.That(options.FocusedModCardForTest, Is.SameAs(cardBefore), "cursor stays put on the toggled card");
        }

        [Test]
        public void WarningShownIffPanelOpenAndModOffAndAnimatesOnUnscaledTime()
        {
            bool enabled = true;
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    IsEnabled = () => enabled,
                    IsRunning = () => enabled,
                    Toggle = () => enabled = !enabled,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting { Key = "k1", Label = "Option 1", ReadText = () => "On" },
                    },
                },
            }, Array.Empty<ModsPage.Row>(), "1 running");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            var card = options.ModCardsForTest[0];
            Assert.That(card.WarningLabel.text, Is.EqualTo(PcMenuModCard.DisabledWarningText));

            // Panel closed & mod on -> warning hidden
            Assert.That(card.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Focus card
            options.Navigate(false, false, false, true, false); // Lua mods
            options.Navigate(false, true, false, false, false); // Allow cheat mods
            options.Navigate(false, true, false, false, false); // Allow network mods
            options.Navigate(false, true, false, false, false); // Multiplayer relay
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedModCardForTest, Is.SameAs(card));

            // Open panel while mod is on -> drawer animates open, warning stays hidden
            options.Navigate(false, false, false, true, false);
            Assert.That(card.Expanded, Is.True);
            options.Tick(true, 1.08);
            Assert.That(card.DrawerProgressForTest, Is.GreaterThan(0f).And.LessThan(1f), "drawer animates smoothly mid-flight");
            options.Tick(true, 1.30);
            Assert.That(card.DrawerProgressForTest, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(card.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.None), "warning hidden when open and mod on");

            // Turn mod off while panel is open -> warning animates IN, checkbox tick animates OUT
            options.Navigate(false, false, false, false, true);
            Assert.That(enabled, Is.False);
            options.Tick(true, 1.37);
            Assert.That(card.WarnProgressForTest, Is.GreaterThan(0f).And.LessThan(1f), "warning animates in");
            Assert.That(card.TickProgressForTest, Is.GreaterThan(0f).And.LessThan(1f), "tick animates out");
            options.Tick(true, 1.60);
            Assert.That(card.WarnProgressForTest, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(card.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.Flex), "warning shown when open and mod off");

            // Turn mod back on while panel is open -> warning animates OUT
            options.Navigate(false, false, false, false, true);
            Assert.That(enabled, Is.True);
            options.Tick(true, 1.68);
            Assert.That(card.WarnProgressForTest, Is.GreaterThan(0f).And.LessThan(1f), "warning animates out");
            options.Tick(true, 1.90);
            Assert.That(card.WarnProgressForTest, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(card.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.None), "warning hidden after turning mod back on");

            // Turn mod off again, then collapse panel -> warning hidden when panel is closed
            options.Navigate(false, false, false, false, true);
            options.Tick(true, 2.20);
            Assert.That(card.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            options.Navigate(false, false, true, false, false); // Left collapses
            options.Tick(true, 2.50);
            Assert.That(card.Expanded, Is.False);
            Assert.That(card.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.None), "warning hidden when panel closed and mod off");
            Assert.That(card.DrawerClip.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void KeyboardAndPadNavigationWalksCardsAndOpenSettingsNeverLandsInClosedPanel()
        {
            bool modAOn = true, modBOn = false;
            int optVal = 0;
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "mod-a",
                    Name = "Mod A",
                    IsEnabled = () => modAOn,
                    IsRunning = () => modAOn,
                    Toggle = () => modAOn = !modAOn,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting
                        {
                            Key = "s1",
                            Label = "Setting 1",
                            Kind = ModsPage.SettingKind.Choice,
                            Labels = new[] { "First", "Second" },
                            ReadIndex = () => optVal,
                            WriteIndex = i => optVal = i,
                            ReadText = () => optVal == 0 ? "First" : "Second",
                            Step = d => optVal = (optVal + 2 + Math.Sign(d)) % 2,
                        },
                        new ModsPage.ModSetting { Key = "s2", Label = "Setting 2", Kind = ModsPage.SettingKind.Int, ReadText = () => "Val2" },
                    },
                },
                new ModsPage.ModCard
                {
                    Id = "mod-b",
                    Name = "Mod B",
                    IsEnabled = () => modBOn,
                    IsRunning = () => modBOn,
                    Toggle = () => modBOn = !modBOn,
                },
            }, new[]
            {
                new ModsPage.Row { Name = "Reload all mods", Read = () => "Reload" },
            }, "1 of 2 running.");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            // Enter rows: Lua mods -> Allow cheat mods -> Allow network mods -> Multiplayer relay -> Mod A -> Mod B -> Reload all mods (never Mod A's closed settings!)
            options.Navigate(false, false, false, true, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Lua mods"));
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Allow cheat mods"));
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Allow network mods"));
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Multiplayer relay"));
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Mod A"));
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Mod B"), "closed settings must be skipped");
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Reload all mods"));

            // Back up to Mod A and expand via Right
            options.Navigate(true, false, false, false, false); // Mod B
            options.Navigate(true, false, false, false, false); // Mod A
            Assert.That(options.FocusedRowNameForTest, Is.EqualTo("Mod A"));
            options.Navigate(false, false, false, true, false); // Right opens settings
            Assert.That(options.ModCardsForTest[0].Expanded, Is.True);

            // Down now walks Setting 1 -> Setting 2 -> Mod B
            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedModSettingKeyForTest, Is.EqualTo("s1"));
            // Right on Setting 1 steps it
            options.Navigate(false, false, false, true, false);
            Assert.That(optVal, Is.EqualTo(1));

            options.Navigate(false, true, false, false, false);
            Assert.That(options.FocusedModSettingKeyForTest, Is.EqualTo("s2"));

            // Toggle (Tab / Pad X) while focused on an inner setting collapses the card and focuses the card header
            options.Navigate(false, false, false, false, false, toggle: true);
            Assert.That(options.ModCardsForTest[0].Expanded, Is.False);
            Assert.That(options.FocusedModCardForTest, Is.SameAs(options.ModCardsForTest[0]));
            Assert.That(options.FocusedModSettingKeyForTest, Is.Null, "focus never stays inside a closed panel");

            // Toggle again opens it; Left closes it
            options.Navigate(false, false, false, false, false, toggle: true);
            Assert.That(options.ModCardsForTest[0].Expanded, Is.True);
            options.Navigate(false, false, true, false, false);
            Assert.That(options.ModCardsForTest[0].Expanded, Is.False);
        }

        [Test]
        public void ReloadDiffAnimatesAddedAndRemovedCardsAndIdleAllocatesZero()
        {
            var cardA = new ModsPage.ModCard { Id = "a", Name = "Alpha", IsEnabled = () => true, IsRunning = () => true };
            var cardB = new ModsPage.ModCard { Id = "b", Name = "Beta", IsEnabled = () => true, IsRunning = () => true };
            ModsPage.SetCards(new[] { cardA, cardB }, Array.Empty<ModsPage.Row>(), "2 running");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            var existingA = options.ModCardsForTest[0];
            Assert.That(existingA.Id, Is.EqualTo("a"));

            // Reload removes Beta and adds Gamma: Alpha stays the exact same instance, Gamma animates in, Beta animates out then detaches
            var cardC = new ModsPage.ModCard { Id = "c", Name = "Gamma", IsEnabled = () => true, IsRunning = () => true };
            ModsPage.SetCards(new[] { cardA, cardC }, Array.Empty<ModsPage.Row>(), "2 running");
            options.Tick(true, 2.0);

            Assert.That(options.ModCardsForTest.Count, Is.EqualTo(3), "leaving Beta stays briefly to animate out");
            PcMenuModCard foundA = null, foundB = null, foundC = null;
            foreach (var c in options.ModCardsForTest)
            {
                if (c.Id == "a") foundA = c;
                else if (c.Id == "b") foundB = c;
                else if (c.Id == "c") foundC = c;
            }
            Assert.That(foundA, Is.SameAs(existingA), "surviving card is preserved in place");
            Assert.That(foundB.Leaving, Is.True);
            Assert.That(foundC.CardAppearProgressForTest, Is.EqualTo(0f).Within(1e-4f));

            options.Tick(true, 2.09);
            Assert.That(foundC.CardAppearProgressForTest, Is.GreaterThan(0f).And.LessThan(1f), "added card animates in");
            Assert.That(foundB.CardAppearProgressForTest, Is.GreaterThan(0f).And.LessThan(1f), "removed card animates out");

            options.Tick(true, 2.30);
            Assert.That(options.ModCardsForTest.Count, Is.EqualTo(2), "leaving card detaches once finished");
            Assert.That(foundC.CardAppearProgressForTest, Is.EqualTo(1f).Within(1e-4f));

            // Mod settings appearing when a mod starts animate in place without rebuilding the card
            cardA.Settings = new[] { new ModsPage.ModSetting { Key = "k", Label = "New opt", ReadText = () => "On" } };
            cardA.SettingsRevision++;
            ModsPage.NotifyCardStateChanged();
            options.Tick(true, 3.0);
            Assert.That(foundA.HasSettings, Is.True);
            Assert.That(options.ModCardsForTest[0], Is.SameAs(existingA));
            options.Tick(true, 3.30);

            // Once settled, idle ticks on the open Mods page allocate 0 bytes.
            options.Tick(true, 4.0);
            Assert.That(Allocations.Least(() => options.Tick(true, 5.0)), Is.Zero, "idle Mods page frame must allocate 0 bytes");
        }

        [Test]
        public void ModDescriptionAndSettingLabelsCapLengthStripNewlinesAndDisableRichText()
        {
            string modsDir = Path.Combine(_tempDir, "mods-sanitize");
            string modDir = Path.Combine(modsDir, "markup-mod");
            Directory.CreateDirectory(modDir);
            string longDesc = "<b>" + new string('D', 240) + "</b>";
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"markup-mod\"\n" +
                "name = \"<color=red>Markup Mod</color>\"\n" +
                "version = \"<b>1.0</b>\"\n" +
                "api = 14\n" +
                "enabled = true\n" +
                "description = \"" + longDesc + "\"\n");
            string longLabel = "<color=red>A\\nB</color>" + new string('x', 80);
            File.WriteAllText(Path.Combine(modDir, "main.lua"),
                "ffxu.ui.settings({\n" +
                "  { key = \"flag\", label = \"<b>Flag\\nTitle</b>\", kind = \"bool\", default = true, labels = { \"" + longLabel + "\", \"<i>On\\nNow</i>\" } },\n" +
                "  { key = \"mode\", label = \"Mode\", kind = \"choice\", choices = { \"a\", \"b\" }, labels = { \"<size=80>Alpha\\n1</size>\", \"Beta\" }, default = \"a\" },\n" +
                "  { key = \"num\", label = \"<color=yellow>Count\\nRows</color>\", kind = \"int\", min = 1, max = 5, step = 1, default = 2 },\n" +
                "})\n");

            var host = new ModHost(new StubServices(), new ModState(), _ => null);
            host.LoadAll(modsDir);
            var mod = host.Find("markup-mod");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True);
            Assert.That(mod.Description.Length, Is.LessThanOrEqualTo(200), "mod.toml description must be capped at 200 chars");
            Assert.That(mod.DeclaredSettings.Count, Is.EqualTo(3));

            var boolDef = mod.DeclaredSettings[0];
            Assert.That(boolDef.Label.IndexOf('\n'), Is.LessThan(0), "setting label must be single-line");
            Assert.That(boolDef.ChoiceLabels[0].Length, Is.LessThanOrEqualTo(48), "Bool label must be capped at 48 chars");
            Assert.That(boolDef.ChoiceLabels[0].IndexOf('\n'), Is.LessThan(0), "Bool label must strip newlines");
            Assert.That(boolDef.ChoiceLabels[1].IndexOf('\n'), Is.LessThan(0), "Bool label must strip newlines");

            var choiceDef = mod.DeclaredSettings[1];
            Assert.That(choiceDef.ChoiceLabels[0].IndexOf('\n'), Is.LessThan(0), "Choice label must strip newlines");

            var intDef = mod.DeclaredSettings[2];
            Assert.That(intDef.Label.IndexOf('\n'), Is.LessThan(0), "Int setting label must strip newlines");

            // Render card in OptionsPanel and verify rich text is disabled on every label and button.
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = mod.Id,
                    Name = mod.Name,
                    Version = mod.Version,
                    Description = mod.Description,
                    IsEnabled = () => true,
                    IsRunning = () => true,
                    Settings = new[]
                    {
                        new ModsPage.ModSetting { Key = boolDef.Key, Label = boolDef.Label, Kind = ModsPage.SettingKind.Bool, Labels = boolDef.ChoiceLabels.ToArray(), ReadIndex = () => 1 },
                        new ModsPage.ModSetting { Key = choiceDef.Key, Label = choiceDef.Label, Kind = ModsPage.SettingKind.Choice, Labels = choiceDef.ChoiceLabels.ToArray(), ReadIndex = () => 0 },
                        new ModsPage.ModSetting { Key = intDef.Key, Label = intDef.Label, Kind = ModsPage.SettingKind.Int, ReadText = () => "2" },
                    },
                },
            }, Array.Empty<ModsPage.Row>(), "1 running");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            var card = options.ModCardsForTest[0];
            foreach (var lbl in card.Root.Query<Label>().ToList())
                Assert.That(lbl.enableRichText, Is.False, $"Label '{lbl.text}' must disable rich text to block markup injection");
            foreach (var btn in card.Root.Query<Button>().ToList())
                Assert.That(btn.enableRichText, Is.False, $"Button '{btn.text}' must disable rich text to block markup injection");
        }

        [Test]
        public void BackClosesOpenModDrawerBeforeLeavingRowsAndSettings()
        {
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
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
                            ReadIndex = () => 0,
                        },
                    },
                },
            }, Array.Empty<ModsPage.Row>(), "1 running");

            _view.SelectHome(PauseView.HomeRow.Settings);
            _view.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            var options = _view.Options;
            options.Tick(true, 1.0);

            // Enter rows -> Boss bars -> expand -> Down into inner setting.
            _view.HandleOpenInput(new PauseView.MenuKeys { Right = true }); // Lua mods
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });  // Allow cheat mods
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });  // Allow network mods
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });  // Multiplayer relay
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });  // Boss bars
            _view.HandleOpenInput(new PauseView.MenuKeys { Right = true }); // expand
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });  // hp_visibility
            Assert.That(options.ModCardsForTest[0].Expanded, Is.True);
            Assert.That(options.FocusedModSettingKeyForTest, Is.EqualTo("hp_visibility"));

            // 1st Back (Esc / pad B / mouse-back) closes the open drawer and focuses the card header.
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true });
            Assert.That(_view.Screen, Is.EqualTo("Options"));
            Assert.That(options.ModCardsForTest[0].Expanded, Is.False, "Back from inside a mod drawer must close the drawer first");
            Assert.That(options.FocusedModCardForTest, Is.SameAs(options.ModCardsForTest[0]), "focus returns to the card header");
            Assert.That(options.FocusedModSettingKeyForTest, Is.Null);

            // Expand again (focused on card header, as after mouse click) -> Back closes drawer first.
            _view.HandleOpenInput(new PauseView.MenuKeys { Right = true });
            Assert.That(options.ModCardsForTest[0].Expanded, Is.True);
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true });
            Assert.That(options.ModCardsForTest[0].Expanded, Is.False, "Back on an expanded card header must close its drawer first");
            Assert.That(options.FocusedRowIndexForTest, Is.GreaterThanOrEqualTo(0), "focus stays on card header in rows");

            // Next Back leaves rows to category rail; final Back returns to Home.
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true });
            Assert.That(_view.Screen, Is.EqualTo("Options"));
            Assert.That(options.FocusedRowIndexForTest, Is.EqualTo(-1), "second Back returns to category rail");
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true });
            Assert.That(_view.Screen, Is.EqualTo("Home"), "third Back closes Settings back to Home");
        }

        [Test]
        public void CardWithNoSettingsNeverStartsExpandedOrShowsOffWarning()
        {
            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    IsEnabled = () => true,
                    IsRunning = () => true,
                    Settings = new[] { new ModsPage.ModSetting { Key = "k1", Label = "Opt", ReadText = () => "On" } },
                },
            }, Array.Empty<ModsPage.Row>(), "1 running");

            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);

            // Expand boss-bars so its id is remembered in _expandedModIds.
            options.Navigate(false, false, false, true, false); // Lua mods
            options.Navigate(false, true, false, false, false);  // Allow cheat mods
            options.Navigate(false, true, false, false, false);  // Allow network mods
            options.Navigate(false, true, false, false, false);  // Multiplayer relay
            options.Navigate(false, true, false, false, false);  // Boss bars
            options.Navigate(false, false, false, true, false);  // expand
            Assert.That(options.ModCardsForTest[0].Expanded, Is.True);

            // Simulate reload removing then re-adding the mod disabled with 0 settings (e.g. off after restart / error).
            ModsPage.SetCards(Array.Empty<ModsPage.ModCard>(), Array.Empty<ModsPage.Row>(), "0 running");
            options.Tick(true, 2.0);
            options.Tick(true, 3.0); // detach leaving card

            ModsPage.SetCards(new[]
            {
                new ModsPage.ModCard
                {
                    Id = "boss-bars",
                    Name = "Boss bars",
                    IsEnabled = () => false,
                    IsRunning = () => false,
                    Settings = Array.Empty<ModsPage.ModSetting>(),
                },
            }, Array.Empty<ModsPage.Row>(), "0 running");
            options.Tick(true, 4.0);

            var recreated = options.ModCardsForTest[0];
            Assert.That(recreated.HasSettings, Is.False);
            Assert.That(recreated.Expanded, Is.False, "card with no settings must never start in expanded state");
            Assert.That(recreated.CardBox.ClassListContains("pc-mod-card-open"), Is.False);
            Assert.That(recreated.WarnClip.style.display.value, Is.EqualTo(DisplayStyle.None), "off-mod warning must stay hidden when there is no drawer");
        }

        [Test]
        public void VersionTagsStayInlineOnNameLineAcrossAllModRowsAndScales()
        {
            // Owner report 2026-12-16_0125_lchb08 (2643x1347, UI scale 85% / panel 0.68):
            // .pc-mod-title-left had flex-wrap: wrap without flex-grow: 1, so fractional scaling dropped
            // 1.0.0 onto a second line below the mod name on many rows.
            using (var laid = new LaidOutPanel("mods-version-layout-test"))
            {
                var pause = laid.Pause;

                ModsPage.SetCards(new[]
                {
                    new ModsPage.ModCard { Id = "airship-helper", Name = "Airship Helper", Version = "1.0.0", Description = "", IsEnabled = () => true, IsRunning = () => true, Settings = new[] { new ModsPage.ModSetting { Key = "k", Label = "S", Kind = ModsPage.SettingKind.Bool, Labels = new[] { "Off", "On" } } } },
                    new ModsPage.ModCard { Id = "blitz-scorers", Name = "Blitzball top scorers", Version = "1.0.0", Description = "Shows current League or Tournament top scorers on the half-time card and in a compact bottom-right match window.", IsEnabled = () => true, IsRunning = () => true },
                    new ModsPage.ModCard { Id = "blitz-editor", Name = "Blitz Scorers Editor", Version = "1.0.0", Description = "View and edit Spira League or Yevon Cup top scorers under Esc > Mods.", IsEnabled = () => true, IsRunning = () => true },
                    new ModsPage.ModCard { Id = "blitz-menu", Name = "Blitzball top scorers (menu)", Version = "1.0.0", Description = "Shows the current League or Tournament top scorers table under Esc > Mods (read-only on API 21).", IsEnabled = () => false, IsRunning = () => false },
                    new ModsPage.ModCard { Id = "boss-bars", Name = "Boss bars", Version = "1.0.0", Description = "Herald boss HP bars, phase transitions, Overdrive gauges, helper plates, and anchored fiend plates.", IsEnabled = () => true, IsRunning = () => true, Settings = new[] { new ModsPage.ModSetting { Key = "k", Label = "S", Kind = ModsPage.SettingKind.Bool, Labels = new[] { "Off", "On" } } } },
                    new ModsPage.ModCard { Id = "capture-helper", Name = "Capture helper", Version = "1.0.0", Description = "", IsEnabled = () => true, IsRunning = () => true },
                    new ModsPage.ModCard { Id = "encounters", Name = "Encounter counter", Version = "1.0.0", Description = "", IsEnabled = () => true, IsRunning = () => true },
                }, Array.Empty<ModsPage.Row>(), "6 running");

                pause.Options.SetCategory(OptionsPanel.ModsPageIndex);
                pause.Options.Tick(true, 1.0);

                var cases = new[]
                {
                    (2643, 1347, 0.85f),
                    (1920, 1080, 0.85f),
                    (1920, 1080, 1.00f),
                    (1920, 1080, 1.50f),
                    (1440, 1080, 0.85f),
                    (1440, 1080, 1.00f),
                    (1440, 1080, 1.50f),
                };

                foreach (var (w, h, uiScale) in cases)
                {
                    laid.LayoutAt(w, h, uiScale);
                    foreach (var card in pause.Options.ModCardsForTest)
                    {
                        var nameLabel = card.Header.Q<Label>(className: "pc-mod-name");
                        var verLabel = card.Header.Q<Label>(className: "pc-mod-version");
                        var descLabel = card.Header.Q<Label>(className: "pc-mod-desc");
                        Assert.That(nameLabel, Is.Not.Null);
                        Assert.That(verLabel, Is.Not.Null);
                        Rect nr = nameLabel.worldBound;
                        Rect vr = verLabel.worldBound;
                        Assert.That(nr.width, Is.GreaterThan(10f), $"{card.Id} name not laid out at {w}x{h} {uiScale}");
                        Assert.That(vr.width, Is.GreaterThan(10f), $"{card.Id} version not laid out at {w}x{h} {uiScale}");
                        Assert.That(Mathf.Abs(vr.center.y - nr.center.y), Is.LessThan(6f),
                            $"{card.Id} version tag dropped off name line at {w}x{h} {uiScale}: name.y={nr.center.y:F1}, ver.y={vr.center.y:F1}");
                        Assert.That(vr.xMin, Is.GreaterThanOrEqualTo(nr.xMax - 1f),
                            $"{card.Id} version tag must sit to the right of name at {w}x{h} {uiScale}: name.xMax={nr.xMax:F1}, ver.xMin={vr.xMin:F1}");
                        if (descLabel != null && descLabel.resolvedStyle.display != DisplayStyle.None)
                        {
                            Rect dr = descLabel.worldBound;
                            Assert.That(vr.yMax, Is.LessThanOrEqualTo(dr.yMin + 1f),
                                $"{card.Id} version tag must sit above description at {w}x{h} {uiScale}: ver.yMax={vr.yMax:F1}, desc.yMin={dr.yMin:F1}");
                        }
                    }
                }
            }
        }

        [Test]
        public void AListRowShowsWhatTheModLastMadeAtTheNextSyncAndOpen()
        {
            // Review B485: Settings › Mods reads a card's list row each time it syncs the card: when the page opens or
            // opens again, and whenever a mod's state changes on it (ModsPage.NotifyCardStateChanged). The lane's card
            // held those reads back for "500 ms" counted on a clock of seconds (the page passes
            // Time.realtimeSinceStartup), so for 500 s after its first read the checklist kept its old lines: a sphere
            // taken, the page opened again, the same n / 10. The times here are seconds, as the page's are.
            const string id = "list-ten";
            var host = WriteListMod(3, Path.Combine(_tempDir, "mods-list-sync"), id);
            var model = ListCard(host, id);
            ModsPage.SetCards(new[] { model }, Array.Empty<ModsPage.Row>(), "1 running");
            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ModsPageIndex);
            options.Tick(true, 1.0);
            var card = options.ModCardsForTest[0];
            card.SetExpanded(true, 1.0, animate: false);
            options.Tick(true, 1.1);
            var entry = card.ActiveSettings[1];
            Assert.That(entry.List, Is.Not.Null, "the list row is the card's second setting");
            Assert.That(entry.ListTexts.Count, Is.EqualTo(10), "ten lines");
            Assert.That(entry.ListSummary!.text, Is.EqualTo("3 / 10"));

            // the mod ran (an update handler found one more): the next sync shows it, a tenth of a second after a read
            host.Fire(ModEvent.Update);
            ModsPage.NotifyCardStateChanged();
            options.Tick(true, 1.2);
            Assert.That(entry.ListSummary!.text, Is.EqualTo("4 / 10"), "the sync after the mod ran");
            Assert.That(entry.ListBoxes[3].ClassListContains("pc-mod-list-box-on"), Is.True, "the fourth is found");
            Assert.That(entry.ListBoxes[4].ClassListContains("pc-mod-list-box-on"), Is.False, "the fifth is not");

            // and so does opening the page again: the page closed, the mod ran, the page opens a minute later
            options.Hide();
            host.Fire(ModEvent.Update);
            options.Show(null, null);
            options.Tick(true, 61.0);
            Assert.That(entry.ListSummary!.text, Is.EqualTo("5 / 10"), "a page opened again reads the list again");
            Assert.That(entry.ListBoxes[4].ClassListContains("pc-mod-list-box-on"), Is.True, "the fifth is found");
            Assert.That(entry.ListBoxes[5].ClassListContains("pc-mod-list-box-on"), Is.False, "the sixth is not");

            // at rest the lines stay as they are through sync after sync (the mod is not asked: ModdingApi42Tests)
            for (int i = 0; i < 5; i++)
            {
                ModsPage.NotifyCardStateChanged();
                options.Tick(true, 61.1 + i);
            }
            Assert.That(entry.ListSummary!.text, Is.EqualTo("5 / 10"));
            Assert.That(entry.ListTexts[9].text, Is.EqualTo("Mt. Gagazet"), "the same lines");

            // While the lines stay as they are nothing is made for the row. The page syncs a card when it opens or a
            // mod's state changes on it, never per frame, so a frame of the page with the list shown costs nothing; and
            // the host gives the rows the card already has, so a sync of the card at rest builds nothing.
            for (int i = 0; i < 5; i++) options.Tick(true, 62.0 + i); // the last sync's animation ends
            Assert.That(Allocations.Least(() => options.Tick(true, 67.0)), Is.Zero,
                "a frame of the Mods page with a list row shown must allocate nothing");
            Allocations.None("a card with a list row synced again while its lines are the same",
                () => card.SyncFromModel(model, 67.0, false));
            host.UnloadAll();
        }

        /// <summary>
        /// Review B485: a mod of API 42 made as the bundled Jecht Spheres is for the card: a bool row; a list row with
        /// the ten areas, the first FOUND found and "FOUND / 10" at its right; an update handler that finds one more.
        /// </summary>
        private const string ListModLua = @"
local AREAS = { 'Besaid', 'S.S. Liki', 'Luca', ""Mi'ihen Highroad"", 'Mushroom Rock Road', 'Moonflow', 'Thunder Plains',
  'Macalania Woods - South', 'Macalania Woods - Spring', 'Mt. Gagazet' }
local found = FOUND
ffxu.ui.settings({
  { key = 'counter', label = 'Count window', kind = 'bool', default = false },
  { key = 'spheres', label = 'Jecht Spheres', kind = 'list', empty = 'No game is running: there is nothing to count yet.',
    summary = function() return found .. ' / 10' end,
    rows = function()
      local rows = {}
      for i = 1, #AREAS do rows[i] = { text = AREAS[i], found = i <= found } end
      return rows
    end },
})
ffxu.on('update', function() found = math.min(found + 1, 10) end)
";

        private ModHost WriteListMod(int found, string modsDir, string id)
        {
            string modDir = Path.Combine(modsDir, id);
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "mod.toml"),
                "id = \"" + id + "\"\nname = \"Jecht Spheres\"\nversion = \"1.2.0\"\napi = 42\nenabled = true\n");
            File.WriteAllText(Path.Combine(modDir, "main.lua"), ListModLua.Replace("FOUND", found.ToString()));
            var host = new ModHost(new StubServices(), new ModState(), _ => null);
            host.LoadAll(modsDir);
            Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            return host;
        }

        /// <summary>The mod's card as ModRuntime fills it (its list row reads through the host).</summary>
        private static ModsPage.ModCard ListCard(ModHost host, string id)
        {
            var def = host.Find(id).DeclaredSettings[1];
            return new ModsPage.ModCard
            {
                Id = id,
                Name = "Jecht Spheres",
                Version = "1.2.0",
                IsEnabled = () => true,
                IsRunning = () => true,
                Settings = new[]
                {
                    new ModsPage.ModSetting
                    {
                        Key = "counter", Label = "Count window", Kind = ModsPage.SettingKind.Bool,
                        Labels = new[] { "Off", "On" }, ReadIndex = () => 0,
                    },
                    new ModsPage.ModSetting
                    {
                        Key = def.Key, Label = def.Label, Kind = ModsPage.SettingKind.List,
                        ReadList = () => host.ReadModSettingList(id, def.Key),
                    },
                },
            };
        }

        [Test]
        public void TwoListsShowTheSameLinesWhenTheirRowsSayTheSame()
        {
            // Review B485: a list row keeps what it drew while two reads give the same lines
            // (ModsPage.ModSettingList.SameLinesAs). The host gives the same array and the same strings again, which is
            // told apart at once; another reader may give new ones that say the same.
            ModsPage.ModSettingList Make() => new ModsPage.ModSettingList
            {
                Rows = new[]
                {
                    new ModsPage.ModSettingRow { Text = "Besaid", Found = true },
                    new ModsPage.ModSettingRow { Text = "Luca", Found = false },
                },
                Note = "",
                Summary = "1 / 10",
            };
            var a = Make();
            var copy = a;
            Assert.That(a.SameLinesAs(copy), Is.True, "the same array and strings");
            Assert.That(a.SameLinesAs(Make()), Is.True, "another array and strings that say the same");

            var b = Make();
            b.Rows[1] = new ModsPage.ModSettingRow { Text = "Luca", Found = true };
            Assert.That(a.SameLinesAs(b), Is.False, "a row is found");
            b = Make();
            b.Rows[1] = new ModsPage.ModSettingRow { Text = "Djose", Found = false };
            Assert.That(a.SameLinesAs(b), Is.False, "another text");
            b = Make();
            b.Rows = new[] { b.Rows[0] };
            Assert.That(a.SameLinesAs(b), Is.False, "fewer rows");
            b = Make();
            b.Summary = "2 / 10";
            Assert.That(a.SameLinesAs(b), Is.False, "another summary");
            b = Make();
            b.Note = "none";
            Assert.That(a.SameLinesAs(b), Is.False, "another note");

            b = default; // no rows and no note: what a row without a reader gives
            Assert.That(b.SameLinesAs(default), Is.True, "nothing and nothing");
            Assert.That(a.SameLinesAs(b), Is.False, "rows and nothing");
            b.Note = "No game is running";
            Assert.That(a.SameLinesAs(b), Is.False, "a note where there were rows");
        }

        [Test]
        public void TheJechtListFitsItsCardAtUi75And150Percent()
        {
            // Review B485: the checklist's ten lines are drawn with inline styles only, so nothing else sizes them. Each
            // area name is one line inside the list, and the summary sits at the right of the label on the label's line:
            // at UI 75 % and 150 %, 16:9 and 4:3 (4:3 at 150 % leaves the card the least room).
            const string id = "list-ten";
            var host = WriteListMod(10, Path.Combine(_tempDir, "mods-list-layout"), id);
            using (var laid = new LaidOutPanel("mods-list-layout-test"))
            {
                ModsPage.SetCards(new[] { ListCard(host, id) }, Array.Empty<ModsPage.Row>(), "1 running");
                laid.Pause.Options.SetCategory(OptionsPanel.ModsPageIndex);
                laid.Pause.Options.Tick(true, 1.0);
                var card = laid.Pause.Options.ModCardsForTest[0];
                card.SetExpanded(true, 1.0, animate: false);
                laid.Pause.Options.Tick(true, 1.1);
                var entry = card.ActiveSettings[1];
                Assert.That(entry.List, Is.Not.Null, "the list row");
                Assert.That(entry.ListTexts.Count, Is.EqualTo(10), "ten lines");
                var list = entry.Inner;
                var label = list.Q<Label>(className: "pc-mod-list-label");
                Assert.That(label, Is.Not.Null);
                var cases = new[] { (1920, 1080, 0.75f), (1920, 1080, 1.50f), (1440, 1080, 0.75f), (1440, 1080, 1.50f) };
                foreach (var (w, h, uiScale) in cases)
                {
                    laid.LayoutAt(w, h, uiScale);
                    string at = $"{w}x{h} at UI {uiScale:0.##}";
                    Rect box = list.worldBound;
                    Rect lr = label.worldBound, sr = entry.ListSummary!.worldBound;
                    Assert.That(lr.width, Is.GreaterThan(10f), "the label is laid out, " + at);
                    Assert.That(sr.width, Is.GreaterThan(10f), "the summary is laid out, " + at);
                    Assert.That(sr.xMin, Is.GreaterThanOrEqualTo(lr.xMax - 1f), "the summary sits right of the label, " + at);
                    Assert.That(Mathf.Abs(sr.center.y - lr.center.y), Is.LessThan(6f), "the summary stays on the label's line, " + at);
                    Assert.That(sr.xMax, Is.LessThanOrEqualTo(box.xMax + 0.5f), "the summary ends inside the list, " + at);
                    float oneLine = entry.ListTexts[0].layout.height; // "Besaid" cannot wrap
                    Assert.That(oneLine, Is.GreaterThan(8f), "the lines are laid out, " + at);
                    for (int i = 0; i < entry.ListTexts.Count; i++)
                    {
                        var text = entry.ListTexts[i];
                        Assert.That(text.text, Is.EqualTo(SphereAreas[i]), at);
                        Assert.That(text.layout.height, Is.EqualTo(oneLine).Within(0.5f), SphereAreas[i] + " is one line, " + at);
                        Assert.That(text.worldBound.xMin, Is.GreaterThanOrEqualTo(box.xMin), SphereAreas[i] + " starts inside the list, " + at);
                        Assert.That(text.worldBound.xMax, Is.LessThanOrEqualTo(box.xMax + 0.5f), SphereAreas[i] + " ends inside the list, " + at);
                    }
                }
            }
            host.UnloadAll();
        }

        /// <summary>The ten areas of the Jecht Spheres checklist, in the bundled mod's order (the story's).</summary>
        private static readonly string[] SphereAreas =
        {
            "Besaid", "S.S. Liki", "Luca", "Mi'ihen Highroad", "Mushroom Rock Road", "Moonflow", "Thunder Plains",
            "Macalania Woods - South", "Macalania Woods - Spring", "Mt. Gagazet",
        };

        /// <summary>
        /// An editor panel laid out by hand at a window size and UI scale: the game panel's style sheets and font, the
        /// interface scale (<see cref="InterfaceScale.Panel"/>) and the root the game's panel has in that window. For
        /// tests of where a mod card's text lands (B460's version tags; review B485's list row).
        /// </summary>
        private sealed class LaidOutPanel : IDisposable
        {
            private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

            private readonly object _panel;
            private readonly System.Reflection.MethodInfo _updatePhase;
            private readonly object _updater;
            private readonly Type _phaseType;
            private readonly object _dispatcher;
            private readonly System.Reflection.MethodInfo _processEvents;
            private readonly System.Reflection.PropertyInfo _scale;
            private readonly System.Reflection.PropertyInfo _pixelsPerPoint;
            private readonly PanelSettings _owner;
            private readonly GameObject _hostGo;
            private UnityEngine.TextCore.Text.FontAsset _fontAsset;

            internal readonly VisualElement Root;
            internal readonly PauseView Pause;

            internal LaidOutPanel(string name)
            {
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                _panel = create.Invoke(null, new object[] { _owner });
                var basePanelType = _panel.GetType();
                _phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = basePanelType.GetField("m_VisualTreeUpdater", Any).GetValue(_panel);
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { _phaseType }, null);
                _dispatcher = basePanelType.GetProperty("dispatcher", Any)?.GetValue(_panel);
                _processEvents = _dispatcher?.GetType().GetMethod("ProcessEventQueue", Any, null, Type.EmptyTypes, null);
                _scale = basePanelType.GetProperty("scale", Any);
                _pixelsPerPoint = basePanelType.GetProperty("pixelsPerPoint", Any);

                Root = (VisualElement)basePanelType.GetProperty("visualTree", Any).GetValue(_panel);
                Root.AddToClassList("ui-game");
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var ffxuSheet = Resources.Load<StyleSheet>("ffxu");
                if (ffxuSheet != null) Root.styleSheets.Add(ffxuSheet);
                var pcMenu = Resources.Load<StyleSheet>("pc-menu");
                if (pcMenu != null) Root.styleSheets.Add(pcMenu);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _fontAsset = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(font);
                    if (_fontAsset != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_fontAsset));
                }

                _hostGo = new GameObject(name);
                var ui = _hostGo.AddComponent<Ui>();
                Pause = new PauseView(Root, ui);
                Pause.OpenForTest();
                Pause.Options.SuppressSaveForTest = true;
            }

            /// <summary>Lays the panel out as the game's would be in a <paramref name="w"/> × <paramref name="h"/> window
            /// at UI scale <paramref name="uiScale"/> (1 = "100 %").</summary>
            internal void LayoutAt(int w, int h, float uiScale)
            {
                var reference = SafeArea.Reference(w, h);
                float k = Mathf.Min(w / (float)reference.x, h / (float)reference.y);
                float panelScale = InterfaceScale.Panel(uiScale, w, h);
                float pixelsPerUnit = k * panelScale;
                if (_scale != null && _scale.CanWrite) _scale.SetValue(_panel, panelScale);
                if (_pixelsPerPoint != null && _pixelsPerPoint.CanWrite) _pixelsPerPoint.SetValue(_panel, k);
                Root.style.width = w / pixelsPerUnit;
                Root.style.height = h / pixelsPerUnit;

                for (int pass = 0; pass < 3; pass++)
                {
                    Phase("Styles");
                    Phase("Layout");
                    Phase("TransformClip");
                    _processEvents?.Invoke(_dispatcher, null);
                }
            }

            private void Phase(string name) => _updatePhase.Invoke(_updater, new[] { Enum.Parse(_phaseType, name) });

            public void Dispose()
            {
                Pause?.Dispose();
                if (_panel is IDisposable d) d.Dispose();
                TextCoreTestFonts.Destroy(_fontAsset);
                UnityEngine.Object.DestroyImmediate(_owner);
                UnityEngine.Object.DestroyImmediate(_hostGo);
            }
        }

        private sealed class StubServices : IModServices
        {
            public void Log(string modId, string text, bool error) { }
            public void Toast(string modId, string text, bool error) { }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = "stub"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "stub"; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "stub"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error) { bones = null; sockets = null; kind = null; error = "stub"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error) { frame = default; error = "stub"; return false; }
        }
    }
}
