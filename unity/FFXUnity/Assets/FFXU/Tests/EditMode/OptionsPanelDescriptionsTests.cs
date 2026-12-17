// FFXU (lane B406, settings-descriptions): a description line under every Settings row, or a listed reason for none.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B406: every Settings row on every player page either has a non-blank description or is on the allow-list in
    /// <see cref="Blank"/> with its reason; no description is over 120 characters; no description equals its row's
    /// label; and every description is one label that sits right under its row.
    /// </summary>
    public sealed class OptionsPanelDescriptionsTests
    {
        private const int MaxLength = 120;

        /// <summary>The rows without a description, each with the reason (the brief: "blank is fine but list every blank row").</summary>
        private static readonly Dictionary<(int Page, string Name), string> Blank = new Dictionary<(int, string), string>
        {
            // Display: a note right under the row already says everything there is to say about it.
            { (OptionsPanel.DisplayPage, "Pause while minimized"), "a note right under the row says what it pauses" },
            { (OptionsPanel.DisplayPage, "Frame limit when unfocused"), "a note right under the row says what it caps" },
            // Graphics: a note right under each row says what it draws and what it costs.
            { (OptionsPanel.GraphicsPage, "Ambient occlusion"), "a note right under the row says what it draws and costs" },
            { (OptionsPanel.GraphicsPage, "High-detail field models"), "a note right under the row says what it uses and what stays rigid" },
            // Game: a note right under each row says what it does.
            { (OptionsPanel.GamePage, "AP share"), "a note right under the row says what it gives" },
            { (OptionsPanel.GamePage, "Sensor"), "a note right under the row says what it shows" },
            { (OptionsPanel.GamePage, "Auto Tech Copy"), "a note right under the row says what it presses" },
            // Audio: a volume slider whose label is all there is to say.
            { (OptionsPanel.AudioPage, "Music"), "the label says it all: the music's volume" },
            { (OptionsPanel.AudioPage, "Sound effects"), "the label says it all: the sound effects' volume" },
            { (OptionsPanel.AudioPage, "Voice"), "the label says it all: the voices' volume" },
            // Audio: the label says it, and the note under the group's rows says what keeps playing.
            { (OptionsPanel.AudioPage, "Music in the Esc menu"), "the label says it all, and the note under the rows says more" },
        };

        private GameObject _hostGo;
        private PauseView _view;
        private OptionsPanel _options;

        [SetUp]
        public void SetUp()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            _hostGo = new GameObject("settings descriptions test");
            var ui = _hostGo.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            _options = _view.Options;
            _options.SuppressSaveForTest = true;
            _options.Show(null, null);
        }

        [TearDown]
        public void TearDown()
        {
            ModsPage.SetCards(Array.Empty<ModsPage.ModCard>(), Array.Empty<ModsPage.Row>(), "");
            _view?.Dispose();
            _view = null;
            if (_hostGo != null) UnityEngine.Object.DestroyImmediate(_hostGo);
        }

        /// <summary>
        /// The setting rows of every player page: those the shared helpers build. Controls key bindings (a two-column
        /// table, out of this lane's scope), mod cards (they carry their own text) and the Developer page (dev builds
        /// only: tuning rows, not player settings) are left out on purpose.
        /// </summary>
        private IEnumerable<(int Page, string Name, string Description, VisualElement Element, Label Label)> Settings()
        {
            for (int page = 0; page < OptionsPanel.Categories.Length; page++)
            {
                if (page == OptionsPanel.DeveloperPageIndex) continue;
                foreach (var row in _options.RowsForTest(page))
                    if (row.Kind == OptionsPanel.RowKind.Setting)
                        yield return (page, row.Name, row.Description, row.Element, row.Label);
            }
        }

        private static string Where(int page, string name) => OptionsPanel.Categories[page] + " › " + name;

        [Test]
        public void EverySettingsRowHasADescriptionOrIsOnTheAllowList()
        {
            var settings = Settings().ToList();
            var missing = settings.Where(row => string.IsNullOrWhiteSpace(row.Description) && !Blank.ContainsKey((row.Page, row.Name)))
                .Select(row => Where(row.Page, row.Name)).ToList();
            Assert.That(missing, Is.Empty, "Settings rows without a description and without a place on the allow-list");

            // The list is not empty and no player page went without descriptions.
            Assert.That(settings.Count(row => !string.IsNullOrWhiteSpace(row.Description)), Is.GreaterThanOrEqualTo(60));
        }

        [Test]
        public void AllowListedRowsExistAndAreReallyBlank()
        {
            var stale = new List<string>();
            foreach (var entry in Blank)
            {
                var row = _options.RowsForTest(entry.Key.Page).FirstOrDefault(r => r.Name == entry.Key.Name);
                if (row.Name == null || row.Kind != OptionsPanel.RowKind.Setting)
                {
                    stale.Add(Where(entry.Key.Page, entry.Key.Name) + ": no longer a settings row, so its entry is stale");
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(row.Description) || row.Label != null)
                    stale.Add(Where(entry.Key.Page, entry.Key.Name) + ": has a description now, so its entry is stale");
            }
            Assert.That(stale, Is.Empty, "allow-list entries that no longer match the pages");
        }

        [Test]
        public void NoDescriptionIsOver120CharactersOrEqualsItsLabel()
        {
            var problems = new List<string>();
            foreach (var (page, name, description, _, _) in Settings())
            {
                if (string.IsNullOrWhiteSpace(description)) continue; // the allow-list tests cover blank rows
                string where = Where(page, name) + ": " + description;
                if (description.Length > MaxLength) problems.Add($"{description.Length} characters (limit {MaxLength}): {where}");
                if (string.Equals(description.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) problems.Add("equals its label: " + where);
                if (description != description.Trim()) problems.Add("leading or trailing blank: " + where);
            }
            Assert.That(problems, Is.Empty, "descriptions that break the rules");
        }

        /// <summary>
        /// Review of lane B406: the line of Interface › Minimap: room number quotes the text the map really shows. It
        /// first said "its area's short name"; the second half of that text is the room's own code
        /// (<see cref="FFXU.Runtime.RoomMap.MapView.RoomNumberText"/>).
        /// </summary>
        [Test]
        public void RoomNumberLineQuotesTheTextTheMapShows()
        {
            var row = Settings().Single(r => r.Page == OptionsPanel.InterfacePage && r.Name == "Minimap: room number");
            Assert.That(row.Description, Does.Contain(FFXU.Runtime.RoomMap.MapView.RoomNumberText(53, "/map/ptkl/ptkl10/")));
        }

        [Test]
        public void EveryDescriptionIsOneLabelRightUnderItsRowAndBlankRowsHaveNone()
        {
            var problems = new List<string>();
            foreach (var (page, name, description, element, label) in Settings())
            {
                string where = Where(page, name);
                string labelName = "desc-" + name.ToLowerInvariant().Replace(' ', '-');
                if (string.IsNullOrWhiteSpace(description))
                {
                    if (label != null) problems.Add("a row on the allow-list has a label: " + where);
                    if (element.parent.Query<Label>(name: labelName).First() != null) problems.Add("a blank row has a label on the page: " + where);
                    continue;
                }
                if (label == null) { problems.Add("no label shows the description: " + where); continue; }
                if (label.text != description) problems.Add("the label shows other text than the description: " + where);
                if (label.name != labelName) problems.Add($"the label is named \"{label.name}\", not \"{labelName}\": " + where);
                if (!label.ClassListContains("pc-setting-desc")) problems.Add("the label lacks the pc-setting-desc class: " + where);
                if (label.focusable || label.pickingMode != PickingMode.Ignore) problems.Add("the label takes focus or pointer picks: " + where);
                // Right under its row, in the same container, so it scrolls with the page and hides with the row.
                if (element == null || element.parent == null) { problems.Add("the row is not on its page: " + where); continue; }
                if (label.parent != element.parent || element.parent.IndexOf(label) != element.parent.IndexOf(element) + 1)
                    problems.Add("the label is not right under its row: " + where);
            }
            Assert.That(problems, Is.Empty, "description labels that are not one line under their row");
        }

        /// <summary>
        /// Lanes B520/B528 item 3: the Battle camera controls row's description (the separate "Battle free camera"
        /// row is gone) and the Controls page note name the Free camera key as bound (not a hard-coded "F"), and
        /// follow a rebind while the panel stays open.
        /// </summary>
        [Test]
        public void BattleFreeCameraStringsUseTheBoundKey()
        {
            var saved = UserSettings.Current.FfxuKeyBindings;
            try
            {
                UserSettings.Current.FfxuKeyBindings = Array.Empty<FfxuKeyBinding>();
                _options.RefreshForTest(OptionsPanel.GamePage);
                Assert.That(_options.TryRowDescriptionForTest(OptionsPanel.GamePage, "Battle camera controls", out string description, out Label label), Is.True);
                Assert.That(description, Does.Contain("F in battle"), "with the default binding the row names F");
                Assert.That(label.text, Is.EqualTo(description));

                _options.BeginFfxuBindingForTest(FfxuAction.FreeCamera);
                Assert.That(_options.CaptureBinding(false, UnityEngine.InputSystem.Key.G, 0), Is.True);
                Assert.That(FfxuKeys.KeyOf(UserSettings.Current, FfxuAction.FreeCamera), Is.EqualTo(UnityEngine.InputSystem.Key.G), "the rebind took");

                _options.RefreshForTest(OptionsPanel.GamePage);
                Assert.That(_options.TryRowDescriptionForTest(OptionsPanel.GamePage, "Battle camera controls", out description, out label), Is.True);
                Assert.That(description, Does.Contain("G in battle"), "the row's description follows the bound key");
                Assert.That(description, Does.Contain("G again"), "the row's description follows the bound key a second time");
                Assert.That(description, Does.Not.Contain("F in battle"), "no hard-coded F is left");
                Assert.That(label.text, Is.EqualTo(description));

                _options.RefreshForTest(OptionsPanel.ControlsPage);
                Assert.That(_options.TryBindingNoteForTest(out Label note), Is.True, "the Controls page has its binding note");
                Assert.That(note.text, Does.Contain("G also in a battle"), "the Controls note follows the bound key");
                Assert.That(note.text, Does.Not.Contain("; F also"), "no hard-coded F is left in the note");
            }
            finally
            {
                UserSettings.Current.FfxuKeyBindings = saved;
            }
        }
    }
}
