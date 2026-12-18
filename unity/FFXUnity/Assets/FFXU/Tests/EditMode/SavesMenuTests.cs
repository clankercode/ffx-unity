using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    /// <summary>The Esc menu's Saves page (lane B14, addendum 2): "Keep as a save", what each place allows, the quick
    /// save made before a load, rename / pin / delete, and the menu's own rows.</summary>
    public sealed class SavesMenuTests
    {
        private string _root = "";
        private string Anywhere => Path.Combine(_root, "anywhere");
        private string Classic => Path.Combine(_root, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
        private GameObject _host;
        private PauseView _view;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-saves-menu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Anywhere);
            Directory.CreateDirectory(Classic);
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private static byte[] Save(int seed) => TestSaves.Good(seed);

        private static string[] Names(string directory) =>
            Directory.GetFileSystemEntries(directory).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        private static SaveEntry Slot(SaveLibrary library, bool classic, int slot) => library.ReadSlotPage(classic, new[] { slot }, 0, 1)[0];

        // ---- Keep as a save ----

        [TestCase(true)]
        [TestCase(false)]
        public void KeepAsSaveCopiesTheAutosaveIntoItsOwnBook(bool classic)
        {
            string book = classic ? Classic : Anywhere, other = classic ? Anywhere : Classic;
            var bytes = Save(1);
            var picture = new byte[] { 137, 80, 78, 71, 1, 2, 3 };
            File.WriteAllBytes(Path.Combine(book, "ffx_000"), bytes);
            File.WriteAllText(Path.Combine(book, "ffx_000.json"), "{\"version\":1,\"metadata\":\"auto\"}");
            File.WriteAllBytes(Path.Combine(book, "ffx_000.png"), picture);
            foreach (int slot in new[] { 1, 2, 4 }) File.WriteAllBytes(Path.Combine(book, $"ffx_{slot:D3}"), Save(10 + slot));
            File.WriteAllBytes(Path.Combine(other, "ffx_000"), Save(5));
            var otherBefore = Names(other);
            var library = new SaveLibrary(_root);

            var kept = library.KeepAsSave(Slot(library, classic, 0));

            Assert.That(kept.Id, Is.EqualTo("3"), "the next free number");
            Assert.That(kept.Stock, Is.True);
            Assert.That(kept.Classic, Is.EqualTo(classic), "the same book");
            Assert.That(File.ReadAllBytes(Path.Combine(book, "ffx_003")), Is.EqualTo(bytes), "byte for byte");
            Assert.That(File.ReadAllText(Path.Combine(book, "ffx_003.json")), Is.EqualTo("{\"version\":1,\"metadata\":\"auto\"}"), "the sidecar");
            Assert.That(File.ReadAllBytes(Path.Combine(book, "ffx_003.png")), Is.EqualTo(picture), "the picture");
            Assert.That(kept.metadata, Is.EqualTo("auto"));
            Assert.That(File.ReadAllBytes(Path.Combine(book, "ffx_000")), Is.EqualTo(bytes), "the autosave stays");
            Assert.That(Names(other), Is.EqualTo(otherBefore), "the other book is untouched");
            Assert.That(Names(book).Where(n => n.StartsWith(".", StringComparison.Ordinal)), Is.Empty, "no temporary file is left");
        }

        [TestCase("Quick save", "Save 3", false)]
        [TestCase("Before the temple", "Before the temple", true)]
        public void KeepAsSaveCopiesAQuickSaveIntoTheAnywhereBook(string label, string keptLabel, bool named)
        {
            // the Classic book's next free number is 2 and the Anywhere book's is 3: the copy must take the Anywhere one
            File.WriteAllBytes(Path.Combine(Classic, "ffx_000"), Save(5));
            File.WriteAllBytes(Path.Combine(Classic, "ffx_001"), Save(6));
            foreach (int slot in new[] { 0, 1, 2 }) File.WriteAllBytes(Path.Combine(Anywhere, $"ffx_{slot:D3}"), Save(10 + slot));
            var classicBefore = Names(Classic);
            var bytes = Save(1);
            var picture = new byte[] { 137, 80, 78, 71, 9, 8, 7 };
            var library = new SaveLibrary(_root);
            var quick = library.Save(bytes, "{\"place\":26}", picture, label, false);

            var kept = library.KeepAsSave(quick);

            Assert.That(kept.Id, Is.EqualTo("3"), "the next free number of the Anywhere book");
            Assert.That(kept.Stock, Is.True);
            Assert.That(kept.Classic, Is.False, "a quick save becomes an Anywhere save");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_003")), Is.EqualTo(bytes), "byte for byte");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_003.png")), Is.EqualTo(picture), "the picture");
            Assert.That(kept.metadata, Is.EqualTo("{\"place\":26}"), "the sidecar's details");
            Assert.That(kept.Label, Is.EqualTo(keptLabel));
            Assert.That(kept.Named, Is.EqualTo(named));
            Assert.That(Names(Classic), Is.EqualTo(classicBefore), "the Classic book is untouched");
            var quicks = library.ReadManagedEntries();
            Assert.That(quicks.Select(e => e.Id), Is.EqualTo(new[] { quick.Id }), "the quick save stays");
            Assert.That(library.Load(quicks[0]), Is.EqualTo(bytes));
        }

        [Test]
        public void KeepAsSaveRefusesANumberedSaveAndADamagedAutosave()
        {
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_000"), new byte[0]);
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), Save(1));
            var library = new SaveLibrary(_root);
            Assert.Throws<IOException>(() => library.KeepAsSave(Slot(library, false, 1)));
            Assert.Throws<InvalidDataException>(() => library.KeepAsSave(Slot(library, false, 0)));
            Assert.That(Names(Anywhere), Is.EqualTo(new[] { "ffx_000", "ffx_001" }));
        }

        // ---- What each place allows ----

        private static readonly SaveEntry Quick = new SaveEntry { id = "0123456789abcdef0123456789abcdef", label = "Quick save" };
        private static readonly SaveEntry Pinned = new SaveEntry { id = "1123456789abcdef0123456789abcdef", label = "Boss", kept = true };
        private static readonly SaveEntry Autosave = new SaveEntry { id = "0", label = "Autosave", Stock = true, Classic = true };
        private static readonly SaveEntry Numbered = new SaveEntry { id = "4", label = "Save 4", Stock = true };
        private static readonly SaveEntry Damaged = new SaveEntry { id = "5", label = "Save 5", Stock = true, Damaged = true };

        // the native codes: save 1 free control, 7 a cutscene (lane B546), 3 battle, 4 the title, 8 the game's save
        // screen, 9 name entry, 10 a blitzball match, 2 anything else (a movie, a menu, a map jump); load (lane B148) 1
        // allowed, 7 allowed leaving what runs, 3 battle (left first), 5 map changing and 6 title not ready (waited out),
        // 8 the game's save screen, 9 name entry, 10 a blitzball match, 11 game over, 2 no event yet. The world map is a
        // field to the game: the same codes as the field.
        [TestCase(1, 1, "Load", true, "Quick save", true, TestName = "Field or world map (free control)")]
        [TestCase(3, 3, "Load", true, "Quick save · Not in battle", false, TestName = "Battle (left first)")]
        [TestCase(7, 7, "Load", true, "Quick save", true, TestName = "Cutscene")]
        [TestCase(7, 2, "Load", true, "Quick save · Not right now", false, TestName = "Movie, game menu or map jump")]
        [TestCase(1, 4, "Load", true, "Quick save · Not on the title screen", false, TestName = "Title")]
        [TestCase(6, 4, "Load", true, "Quick save · Not on the title screen", false, TestName = "Title on its way in (waited out)")]
        [TestCase(5, 1, "Load", true, "Quick save", true, TestName = "Map change queued (waited out)")]
        [TestCase(5, 2, "Load", true, "Quick save · Not right now", false, TestName = "Map change queued in a scene")]
        [TestCase(8, 8, "Load · Not while the game's save screen is open", false, "Quick save · Not while the game's save screen is open", false, TestName = "The game's save screen")]
        [TestCase(9, 9, "Load · Not during name entry", false, "Quick save · Not during name entry", false, TestName = "Name entry")]
        [TestCase(10, 10, "Load · Not during a blitzball match", false, "Quick save · Not during a blitzball match", false, TestName = "Blitzball match")]
        [TestCase(11, 3, "Load · Not during game over", false, "Quick save · Not in battle", false, TestName = "Battle game over")]
        [TestCase(2, 2, "Load · Not available yet", false, "Quick save · Not right now", false, TestName = "No event yet")]
        [TestCase(0, 0, "Load · Not available yet", false, "Quick save · Not available yet", false, TestName = "Before the game answers")]
        public void LoadAndQuickSaveFollowThePlace(int load, int save, string loadText, bool loadOn, string saveText, bool saveOn)
        {
            var a = SaveRules.Actions(Quick, true, SaveRules.LoadReason(load), SaveRules.SaveReason(save), true);
            Assert.That(a.Load.Text, Is.EqualTo(loadText));
            Assert.That(a.Load.Enabled, Is.EqualTo(loadOn));
            Assert.That(a.Load.Shown, Is.True, "Load is always shown: disabled with the reason");
            Assert.That(a.LoadLatest.Enabled, Is.EqualTo(loadOn));
            Assert.That(a.QuickSave.Text, Is.EqualTo(saveText));
            Assert.That(a.QuickSave.Enabled, Is.EqualTo(saveOn));
            Assert.That(a.QuickSave.Shown, Is.True);
            // browsing, keeping, renaming, pinning and deleting never depend on the place
            Assert.That(a.Keep.Shown && a.Keep.Enabled, Is.True, "Keep as a save");
            Assert.That(a.Rename.Enabled && a.Pin.Enabled && a.Delete.Enabled, Is.True);
        }

        [Test]
        public void EachKindOfSaveHasItsOwnActions()
        {
            var auto = SaveRules.Actions(Autosave, false, "", "", true);
            Assert.That(auto.Load.Enabled && auto.Keep.Enabled, Is.True);
            Assert.That(auto.Rename.Enabled || auto.Pin.Enabled || auto.Delete.Enabled, Is.False, "the game owns the autosave");
            Assert.That(auto.LoadLatest.Enabled, Is.False, "no quick save to load");

            var numbered = SaveRules.Actions(Numbered, true, "", "", true);
            Assert.That(numbered.Load.Enabled && numbered.Rename.Enabled && numbered.Delete.Enabled, Is.True);
            Assert.That(numbered.Keep.Enabled || numbered.Pin.Enabled, Is.False, "a numbered save is already kept");

            var pinned = SaveRules.Actions(Pinned, true, "", "", true);
            Assert.That(pinned.Pin.Text, Is.EqualTo("Unpin"));
            Assert.That(SaveRules.Actions(Quick, true, "", "", true).Pin.Text, Is.EqualTo("Pin"));

            var damaged = SaveRules.Actions(Damaged, true, "", "", true);
            Assert.That(damaged.Load.Enabled || damaged.Keep.Enabled || damaged.Rename.Enabled, Is.False);
            Assert.That(damaged.Delete.Enabled, Is.True, "a damaged save can be removed");

            var none = SaveRules.Actions(null, false, "", "", true);
            Assert.That(none.Load.Enabled || none.Keep.Enabled || none.Rename.Enabled || none.Pin.Enabled || none.Delete.Enabled, Is.False);
            Assert.That(none.QuickSave.Enabled, Is.True, "an empty list still takes a quick save");
        }

        [Test]
        public void APureRunHidesQuickSaveAndKeepButNeverTheListOrLoad()
        {
            var a = SaveRules.Actions(Quick, true, "", "", false);
            Assert.That(a.QuickSave.Shown, Is.False);
            Assert.That(a.Keep.Shown, Is.False);
            Assert.That(a.Load.Shown && a.Load.Enabled, Is.True);
            Assert.That(a.LoadLatest.Shown && a.LoadLatest.Enabled, Is.True);
            Assert.That(a.Rename.Shown && a.Pin.Shown && a.Delete.Shown, Is.True);
            Assert.That(SaveRules.KeepsProgress(false, 1, true), Is.False, "and a load makes no quick save");
        }

        [Test]
        public void ThePageShowsTheReasonOnItsButtons()
        {
            var page = new AnywhereLoadView();
            page.Present(new[] { Quick, Pinned, Autosave }, menu: true);
            Assert.That(page.MenuMode, Is.True);
            Assert.That(page.Selected, Is.SameAs(Quick));

            page.SetPlace("", "", true, "Last saved 12 min ago (quick save)");
            Assert.That(page.ButtonState(0), Is.EqualTo(("Load", true, true)));
            Assert.That(page.ButtonState(5), Is.EqualTo(("Quick save", true, true)));
            Assert.That(page.ButtonState(6), Is.EqualTo(("Load the latest quick save", true, true)));
            Assert.That(page.LastSavedText, Is.EqualTo("Last saved 12 min ago (quick save)"));

            page.SetPlace(SaveRules.LoadReason(3), SaveRules.SaveReason(3), true, "");
            Assert.That(page.ButtonState(0), Is.EqualTo(("Load", true, true)), "lane B148: a battle is left first");
            Assert.That(page.ButtonState(5), Is.EqualTo(("Quick save · Not in battle", true, false)));
            Assert.That(page.ButtonState(6), Is.EqualTo(("Load the latest quick save", true, true)));

            // lane B546: a cutscene takes a save (it loads at the room's entrance), and a load leaves it
            page.SetPlace(SaveRules.LoadReason(7), SaveRules.SaveReason(7), true, "");
            Assert.That(page.ButtonState(0), Is.EqualTo(("Load", true, true)));
            Assert.That(page.ButtonState(5), Is.EqualTo(("Quick save", true, true)));
            page.SetPlace(SaveRules.LoadReason(9), SaveRules.SaveReason(9), true, "");
            Assert.That(page.ButtonState(5), Is.EqualTo(("Quick save · Not during name entry", true, false)));

            page.SetPlace(SaveRules.LoadReason(8), SaveRules.SaveReason(8), true, "");
            Assert.That(page.ButtonState(0), Is.EqualTo(("Load · Not while the game's save screen is open", true, false)));
            Assert.That(page.ButtonState(5), Is.EqualTo(("Quick save · Not while the game's save screen is open", true, false)));
            Assert.That(page.ButtonState(6), Is.EqualTo(("Load the latest quick save · Not while the game's save screen is open", true, false)));
            page.PressForTest(0);
            Assert.That(page.Confirming, Is.False, "a disabled Load asks nothing");

            page.SetPlace(SaveRules.LoadReason(2), SaveRules.SaveReason(2), false, "");
            Assert.That(page.ButtonState(0), Is.EqualTo(("Load · Not available yet", true, false)));
            Assert.That(page.ButtonState(5).Shown, Is.False, "a pure run: no Quick save");
            Assert.That(page.ButtonState(1).Shown, Is.False, "a pure run: no Keep as a save");
        }

        [Test]
        public void TheGameControlsReachTheBarAndTheActions()
        {
            var page = new AnywhereLoadView();
            page.Present(new[] { Quick, Pinned, Autosave }, menu: true);
            page.SetPlace("", "", true, "");
            string asked = null;
            page.LoadPrompt = entry => asked = $"Load {entry.Label}?";
            SaveEntry loaded = null;
            page.Load += entry => loaded = entry;
            int quickSaves = 0;
            page.QuickSave += () => quickSaves++;
            Assert.That(page.ZoneName, Is.EqualTo("List"));

            page.Navigate(true, false, false, false, false); // Up from the first save: the action bar
            Assert.That(page.ZoneName, Is.EqualTo("Bar"));
            page.Navigate(false, false, false, false, true); // Confirm: Quick save
            Assert.That(quickSaves, Is.EqualTo(1));
            page.Navigate(false, true, false, false, false); // Down: back to the list
            Assert.That(page.ZoneName, Is.EqualTo("List"));

            page.Navigate(false, true, false, false, false); // the pinned save
            Assert.That(page.Selected, Is.SameAs(Pinned));
            page.Navigate(false, false, false, false, true); // Confirm: its actions, Load first
            Assert.That(page.ZoneName, Is.EqualTo("Actions"));
            page.Navigate(false, false, false, false, true); // Confirm: Load asks
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.Prompt, Is.EqualTo("Load Boss?"));
            Assert.That(asked, Is.EqualTo("Load Boss?"));
            Assert.That(page.ConfirmAccepts, Is.True, "Load is selected, on the pad as on the keys");
            Assert.That(page.ConfirmVerb, Is.EqualTo("Load"));
            page.Navigate(false, false, false, false, true); // Confirm loads
            Assert.That(loaded, Is.SameAs(Pinned));

            page.GoBack(); // from the actions to the list, not out of the page
            Assert.That(page.ZoneName, Is.EqualTo("List"));
        }

        // ---- Undo a load ----

        [Test]
        public void TheQuickSaveMadeBeforeALoadNeverRemovesTheSaveBeingLoaded()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 2 };
            var oldest = library.Save(Save(1), "", null, SaveLibrary.QuickLabel, false);
            library.Save(Save(2), "", null, SaveLibrary.QuickLabel, false);
            library.Save(Save(3), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(library.ReadManagedEntries().Select(e => e.Id), Has.No.Member(oldest.Id), "three saves in two slots: the oldest rotates out");

            oldest = library.ReadManagedEntries().Last();
            string label = SaveRules.BeforeLoadingLabel(oldest.Label);
            Assert.That(label, Is.EqualTo("Before loading Quick save"));
            library.Save(Save(4), "", null, SaveLibrary.QuickLabel, false, oldest.Id); // a full rotation, the oldest spared
            var undo = library.Save(Save(9), "", null, label, false, oldest.Id, undo: true);

            var entries = library.ReadManagedEntries();
            Assert.That(entries[0].Id, Is.EqualTo(undo.Id));
            Assert.That(entries[0].Label, Is.EqualTo("Before loading Quick save"));
            Assert.That(library.Load(entries[0]), Is.EqualTo(Save(9)), "the progress from before the load");
            Assert.That(entries.Select(e => e.Id), Has.Member(oldest.Id), "the save being loaded is still there");
            Assert.That(library.Load(oldest), Is.EqualTo(Save(2)));
        }

        [Test]
        public void SavesMadeBeforeLoadsRotateAmongThemselves()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 2 };
            var mine = library.Save(Save(1), "", null, SaveLibrary.QuickLabel, false);
            for (int i = 0; i < SaveLibrary.UndoSlots + 2; i++)
                library.Save(Save(10 + i), "", null, SaveRules.BeforeLoadingLabel("Save " + i), false, undo: true);
            var entries = library.ReadManagedEntries();
            Assert.That(entries.Count(e => e.Label.StartsWith(SaveLibrary.UndoLabel, StringComparison.Ordinal)), Is.EqualTo(SaveLibrary.UndoSlots));
            Assert.That(entries[0].Label, Is.EqualTo("Before loading Save " + (SaveLibrary.UndoSlots + 1)), "the newest stay");
            Assert.That(entries.Select(e => e.Id), Has.Member(mine.Id), "loading again and again never pushes out the player's quick save");
        }

        [Test]
        public void ANewQuickSaveIsNeverRotatedOutWhenTheClockWentBack()
        {
            // quick saves made while the clock ran hours ahead (a machine whose clock is fixed later)
            var library = new SaveLibrary(_root) { QuickSlots = 3 };
            var ahead = new List<SaveEntry>();
            for (int i = 0; i < 3; i++) ahead.Add(library.Save(Save(i), "", null, SaveLibrary.QuickLabel, false));
            foreach (var entry in ahead)
            {
                string sidecar = Path.Combine(_root, "anywhere", "quick", entry.Id, "save.json");
                var stored = JsonUtility.FromJson<SaveEntry>(File.ReadAllText(sidecar));
                stored.saved = DateTime.UtcNow.AddHours(5).ToString("O", CultureInfo.InvariantCulture);
                File.WriteAllText(sidecar, JsonUtility.ToJson(stored));
            }
            var made = library.Save(Save(9), "", null, SaveLibrary.QuickLabel, false);
            var entries = library.ReadManagedEntries();
            Assert.That(entries[0].Id, Is.EqualTo(made.Id), "the save just made is the newest, whatever the clock said");
            Assert.That(library.Load(entries[0]), Is.EqualTo(Save(9)));
            Assert.That(entries.Select(e => e.Id), Has.No.Member(ahead[0].Id), "the oldest made rotates out");
            Assert.That(entries, Has.Count.EqualTo(3));
        }

        [Test]
        public void LoweringTheQuickSaveSlotsNeverDeletesSavesAtOnce()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 10 };
            var made = new List<SaveEntry>();
            for (int i = 0; i < 6; i++) made.Add(library.Save(Save(i), "", null, SaveLibrary.QuickLabel, false));
            library.QuickSlots = 2; // the player lowers the setting
            library.Save(Save(20), "", null, SaveLibrary.QuickLabel, false);
            var entries = library.ReadManagedEntries();
            Assert.That(entries, Has.Count.EqualTo(6), "a new save makes room for itself and removes no more");
            Assert.That(entries.Select(e => e.Id), Has.No.Member(made[0].Id), "the oldest went");
            library.Save(Save(21), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(library.ReadManagedEntries(), Has.Count.EqualTo(6), "one per new save");
            // the player deletes the extra ones; from then on the new number holds
            foreach (var extra in library.ReadManagedEntries().Skip(2)) library.Delete(extra);
            library.Save(Save(22), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(library.ReadManagedEntries(), Has.Count.EqualTo(2));
        }

        [Test]
        public void RenamingNeverMovesASaveBetweenTheQuickAndTheBeforeLoadingSaves()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 2 };
            var mine = library.Save(Save(1), "", null, SaveLibrary.QuickLabel, false);
            library.Rename(mine, "Before loading my own name");
            for (int i = 0; i < SaveLibrary.UndoSlots + 1; i++)
                library.Save(Save(10 + i), "", null, SaveRules.BeforeLoadingLabel("Save " + i), false, undo: true);
            var entries = library.ReadManagedEntries();
            Assert.That(entries.Select(e => e.Id), Has.Member(mine.Id), "a quick save renamed to look like one stays a quick save");
            Assert.That(entries.Count(e => e.undo), Is.EqualTo(SaveLibrary.UndoSlots));
            var undo = entries.First(e => e.undo);
            library.Rename(undo, "Kept by hand");
            Assert.That(library.ReadManagedEntries().First(e => e.Id == undo.Id).undo, Is.True, "a rename keeps the kind");
        }

        [Test]
        public void TheGameCheckIsTheSameAsTheNativeGuards()
        {
            // TkCRC of "123456789" with the game's table (entry 255 zero): the value ffx-menu's tk::crc gives
            var nine = System.Text.Encoding.ASCII.GetBytes("123456789");
            Assert.That(SaveLibrary.Crc(nine, 0, nine.Length), Is.EqualTo(0xd64e));
            var bytes = new byte[256];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)i;
            Assert.That(SaveLibrary.Crc(bytes, 0, bytes.Length), Is.EqualTo(0xf2d6), "a byte that indexes entry 255");
            Assert.That(SaveLibrary.IsGood(Save(3)), Is.True);
            var broken = Save(3); broken[0x100] ^= 1;
            Assert.That(SaveLibrary.IsGood(broken), Is.False);
            Assert.That(SaveLibrary.IsGood(new byte[SaveLibrary.SaveSize - 1]), Is.False);
        }

        [Test]
        public void ALoadKeepsTheProgressOnlyWhereSavingIsAllowedAndSomethingChanged()
        {
            Assert.That(SaveRules.KeepsProgress(true, 1, true), Is.True);
            Assert.That(SaveRules.KeepsProgress(true, 3, true), Is.False, "battle");
            Assert.That(SaveRules.KeepsProgress(true, 2, true), Is.False, "blocked: a movie, a menu");
            Assert.That(SaveRules.KeepsProgress(true, 7, true), Is.False, "a cutscene saves, but undo-a-load keeps its rules (lane B546)");
            Assert.That(SaveRules.KeepsProgress(true, 8, true), Is.False, "the game's save screen");
            Assert.That(SaveRules.KeepsProgress(true, 4, true), Is.False, "title");
            Assert.That(SaveRules.KeepsProgress(true, 1, false), Is.False, "nothing changed since the last save");
            Assert.That(SaveRules.Unsaved(500, -1), Is.True, "nothing saved or loaded in this session");
            Assert.That(SaveRules.Unsaved(500, 500 - SaveRules.ProgressUpdates), Is.False, "the updates a held game spends on requests");
            Assert.That(SaveRules.Unsaved(500, 499 - SaveRules.ProgressUpdates), Is.True);
            Assert.That(SaveRules.LoadPrompt("“Boss”", true, true), Is.EqualTo("Load “Boss”? Your current progress is kept as a quick save first."));
            Assert.That(SaveRules.LoadPrompt("the autosave", false, true), Is.EqualTo("Load the autosave? Unsaved progress will be lost."));
            Assert.That(SaveRules.LoadPrompt("the autosave", false, false), Is.EqualTo("Load the autosave? Nothing has changed since your last save."));
            // lane B148: a load that leaves a scene says so, and promises no quick save it cannot make
            Assert.That(SaveRules.LoadPrompt("Save 3", false, true, "this cutscene"),
                Is.EqualTo("Load Save 3? Leaves this cutscene; progress since your last save is lost."));
            Assert.That(SaveRules.LoadPrompt("Save 3", true, true, "this battle"),
                Is.EqualTo("Load Save 3? Leaves this battle; progress since your last save is lost."));
            Assert.That(SaveRules.BeforeLoadingLabel(new string('x', 80)).Length, Is.EqualTo(SaveLibrary.MaxLabel));
        }

        [Test]
        public void TheLastSavedLineCountsGameTime()
        {
            Assert.That(SaveRules.LastSaved(-1, -1, ""), Is.EqualTo("Not saved yet in this session"));
            Assert.That(SaveRules.LastSaved(1000, -1, ""), Is.EqualTo("Not saved yet in this session"));
            Assert.That(SaveRules.LastSaved(1000, 990, "quick save"), Is.EqualTo("Last saved less than a minute ago (quick save)"));
            Assert.That(SaveRules.LastSaved(1000 + 12 * 60 + 59, 1000, "autosave"), Is.EqualTo("Last saved 12 min ago (autosave)"));
            Assert.That(SaveRules.LastSaved(1000 + 125 * 60, 1000, "sphere save"), Is.EqualTo("Last saved 2 h 5 min ago (sphere save)"));
            Assert.That(SaveRules.LastSaved(1000 + 3 * 60, 1000, SaveRules.LoadedKind), Is.EqualTo("Loaded a save 3 min ago, not saved since"));
            Assert.That(SaveRules.LastSaved(990, 1000, "save"), Is.EqualTo("Last saved less than a minute ago (save)"), "a load put the clock back");
        }

        [Test]
        public void RefusalsSayWhy()
        {
            Assert.That(SaveRules.Refusal("Loading", SaveRules.LoadReason(8)), Is.EqualTo("Loading is off here: not while the game's save screen is open."));
            Assert.That(SaveRules.Refusal("Loading", SaveRules.LoadReason(3)), Is.Empty, "lane B148: a battle is left first");
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(2)), Is.EqualTo("Saving is off here: not right now."));
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(1)), Is.Empty);
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(7)), Is.Empty, "lane B546: a cutscene takes a save");
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(9)), Is.EqualTo("Saving is off here: not during name entry."));
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(10)), Is.EqualTo("Saving is off here: not during a blitzball match."));
        }

        // ---- A save made in a cutscene (lane B546) ----

        // the native pack's details, as the sidecar keeps them (verbatim): "scene" is the lane's one new key
        private const string SceneMetadata =
            "{\"map\":70,\"entrance\":0,\"place\":26,\"playSeconds\":12,\"gil\":0,\"party\":[1,2,3],\"position\":[0,0,0],\"scene\":true}";
        private static readonly SaveEntry SceneSave = new SaveEntry
            { id = "2123456789abcdef0123456789abcdef", label = "Quick save", sequence = 30, metadata = SceneMetadata };

        [Test]
        public void SavingIsAllowedInFreeControlAndInACutsceneOnly()
        {
            Assert.That(SaveRules.SaveReason(1), Is.Empty);
            Assert.That(SaveRules.SaveReason(7), Is.Empty, "a cutscene in a playable room takes a save");
            Assert.That(SaveRules.CanSave(1) && SaveRules.CanSave(7), Is.True);
            Assert.That(SaveRules.CanSave(2), Is.False);
            Assert.That(SaveRules.SaveReason(2), Is.EqualTo("Not right now"), "a menu, a map change, a screen fade, a mini-game");
            Assert.That(SaveRules.SaveReason(2, movie: true), Is.EqualTo("Not during a movie"), "a movie's picture is on screen");
            Assert.That(SaveRules.SaveReason(3), Is.EqualTo("Not in battle"));
            Assert.That(SaveRules.SaveReason(4), Is.EqualTo("Not on the title screen"));
            Assert.That(SaveRules.SaveReason(0), Is.EqualTo("Not available yet"));
            Assert.That(SaveRules.SaveReason(8), Is.EqualTo(SaveRules.LoadReason(8)), "the game's own save screen: the loader's reason");
            Assert.That(SaveRules.SaveReason(11), Is.EqualTo(SaveRules.LoadReason(11)), "a battle's game over: the loader's reason");
            // lane B546 review: codes the native side does not define (and a negative) must not borrow the loader's
            // game-over text; they say the general refusal, and CanSave stays false
            Assert.That(SaveRules.SaveReason(12), Is.EqualTo("Not right now"), "an unknown code above 11");
            Assert.That(SaveRules.SaveReason(-1), Is.EqualTo("Not right now"), "a negative code");
            Assert.That(SaveRules.CanSave(12), Is.False);
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(2, movie: true)), Is.EqualTo("Saving is off here: not during a movie."));
            Assert.That(SaveRules.Refusal("Saving", SaveRules.SaveReason(7)), Is.Empty);

            // a load is still allowed everywhere lane B148 allowed it; only the save waits for the movie
            var movie = SaveRules.Actions(Quick, true, SaveRules.LoadReason(7), SaveRules.SaveReason(2, movie: true), true);
            Assert.That(movie.Load.Text, Is.EqualTo("Load"));
            Assert.That(movie.Load.Enabled, Is.True);
            Assert.That(movie.QuickSave.Text, Is.EqualTo("Quick save · Not during a movie"));
            Assert.That(movie.QuickSave.Enabled, Is.False);
        }

        [Test]
        public void SaveReasonAndCanSaveAllocateNothingPerCall()
        {
            // SaveRules is asked every frame by the HUD and the Saves page (lane B546 review: the new movie
            // parameter and the code-7 arm must not allocate either)
            if (!AllocCounter.Available) return;
            SaveRules.SaveReason(7); SaveRules.SaveReason(2, true); // warm any one-off state
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 200; i++)
                {
                    SaveRules.SaveReason(7);
                    SaveRules.SaveReason(2, true);
                    SaveRules.CanSave(7);
                    SaveRules.CanSave(12);
                }
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0), "SaveReason/CanSave must allocate 0 bytes per call");
        }

        [Test]
        public void ASaveMadeInACutsceneIsKnownByItsMetadata()
        {
            Assert.That(SaveRules.MadeInScene(SceneMetadata), Is.True);
            Assert.That(SaveRules.MadeInScene("{\"map\":70, \"scene\"\t: true}"), Is.True, "spaces and a tab around the colon");
            Assert.That(SaveRules.MadeInScene("{\"scene\":true,\"map\":70}"), Is.True, "wherever the key stands");
            Assert.That(SaveRules.MadeInScene("{\"map\":70,\"scene\":false}"), Is.False);
            Assert.That(SaveRules.MadeInScene("{\"map\":70,\"entrance\":0}"), Is.False, "a save from before the lane");
            Assert.That(SaveRules.MadeInScene("{\"scenery\":true,\"note\":\"a \\\"scene\\\":false\"}"), Is.False, "another key, and a value");
            Assert.That(SaveRules.MadeInScene("{\"scene\":truthy}"), Is.False);
            Assert.That(SaveRules.MadeInScene("{\"scene\""), Is.False, "cut short");
            Assert.That(SaveRules.MadeInScene(""), Is.False);
            Assert.That(SaveRules.MadeInScene(null!), Is.False);

            Assert.That(SceneSave.MadeInScene, Is.True);
            Assert.That(SceneSave.MadeInScene, Is.True, "asked again: the same answer");
            Assert.That(Quick.MadeInScene, Is.False);
            var entry = new SaveEntry { metadata = SceneMetadata };
            Assert.That(entry.MadeInScene, Is.True);
            entry.metadata = "{\"place\":26}";
            Assert.That(entry.MadeInScene, Is.False, "the answer follows the metadata it was read from last");
        }

        [Test]
        public void ASaveMadeInACutsceneSaysWhereItLoads()
        {
            const string where = "The save resumes at the room’s entrance.";
            Assert.That(SaveRules.SceneNote, Is.EqualTo(where));
            var oldSceneSave = new SaveEntry { id = "1123456789abcdef0123456789abcdef", label = "Quick save", metadata = SceneMetadata };

            // the details pane
            Assert.That(SaveRules.DetailNote(SceneSave), Is.EqualTo("Made in a cutscene: it loads at the room’s entrance, where the scene starts over."));
            Assert.That(SaveRules.DetailNote(Quick), Is.EqualTo("Loads at the room’s entrance."));
            Assert.That(SaveRules.DetailNote(Autosave), Is.Empty, "a Classic save has no note");

            // the toast
            Assert.That(SaveRules.QuickSavedNotice(SceneSave), Is.EqualTo("Quick saved: Q-30  ·  " + where));
            Assert.That(SaveRules.QuickSavedNotice(oldSceneSave), Is.EqualTo("Saved here.  ·  " + where));
            Assert.That(SaveRules.QuickSavedNotice(Quick), Is.EqualTo("Saved here."), "a save made in free control is unchanged");

            // the load's question: each form, then where the save resumes
            Assert.That(SaveRules.LoadPrompt("Q-30", false, true, "this cutscene", true),
                Is.EqualTo("Load Q-30? Leaves this cutscene; progress since your last save is lost. " + where));
            Assert.That(SaveRules.LoadPrompt("Q-30", false, true, "", true), Is.EqualTo("Load Q-30? Unsaved progress will be lost. " + where));
            Assert.That(SaveRules.LoadPrompt("Q-30", true, true, "", true),
                Is.EqualTo("Load Q-30? Your current progress is kept as a quick save first. " + where));
            Assert.That(SaveRules.LoadPrompt("Q-30", false, false, "", true), Is.EqualTo("Load Q-30? " + SaveRules.NoChangesNote + " " + where));
            Assert.That(SaveRules.LoadPrompt("Q-30", false, true, "this cutscene"),
                Is.EqualTo("Load Q-30? Leaves this cutscene; progress since your last save is lost."), "a save made in free control is unchanged");
            Assert.That(SaveRules.LoadPrompt("Q-30", false, false), Is.EqualTo("Load Q-30? " + SaveRules.NoChangesNote));

            // the question splits into its heading and the smaller note line
            var (heading, note) = SaveRules.SplitPrompt(SaveRules.LoadPrompt("Q-30", false, true, "this cutscene", true));
            Assert.That(heading, Is.EqualTo("Load Q-30?"));
            Assert.That(note, Is.EqualTo("Leaves this cutscene; progress since your last save is lost. " + where));

            // undo-a-load keeps its rules: a cutscene is no place to keep the progress as a quick save first
            Assert.That(SaveRules.KeepsProgress(true, 7, true), Is.False);
            Assert.That(SaveRules.LoadPrompt("Q-30", SaveRules.KeepsProgress(true, 7, true), true, "this cutscene", true),
                Does.StartWith("Load Q-30? Leaves this cutscene;"), "so the question promises none");

            // a double click still needs nothing to lose
            Assert.That(SaveRules.InstantDoubleClickLoad(true, false, SaveRules.LoadPrompt("Q-30", false, false, "", true)), Is.True);
            Assert.That(SaveRules.InstantDoubleClickLoad(true, false, SaveRules.LoadPrompt("Q-30", false, true, "", true)), Is.False);
            Assert.That(SaveRules.InstantDoubleClickLoad(true, true, SaveRules.LoadPrompt("Q-30", false, false, "", true)), Is.False);
        }

        [Test]
        public void TheSavesPageShowsWhereASceneSaveLoads()
        {
            var page = new AnywhereLoadView();
            page.Present(new[] { SceneSave, Quick }, menu: true);
            Assert.That(page.Selected, Is.SameAs(SceneSave));
            Assert.That(page.DetailNoteShown, Is.True);
            Assert.That(page.DetailNoteForTest, Is.EqualTo("Made in a cutscene: it loads at the room’s entrance, where the scene starts over."));

            var other = new AnywhereLoadView();
            other.Present(new[] { Quick, SceneSave }, menu: true);
            Assert.That(other.DetailNoteShown, Is.True);
            Assert.That(other.DetailNoteForTest, Is.EqualTo("Loads at the room’s entrance."));

            // the menu's question (Ui gives the page its words) ends by saying where the save resumes
            page.LoadPrompt = entry => SaveRules.LoadPrompt(SaveRules.PromptName(entry), false, true, "this cutscene", entry.MadeInScene);
            page.Submit();
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.Prompt, Is.EqualTo("Load Q-30? Leaves this cutscene; progress since your last save is lost. The save resumes at the room’s entrance."));
            Assert.That(page.ConfirmHeading, Is.EqualTo("Load Q-30?"));
            Assert.That(page.ConfirmNote, Is.EqualTo("Leaves this cutscene; progress since your last save is lost. The save resumes at the room’s entrance."));
        }

        // ---- Rename, pin, delete ----

        [Test]
        public void RenamingANumberedSaveWritesOnlyItsSidecar()
        {
            var bytes = Save(1);
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_002"), bytes);
            File.WriteAllText(Path.Combine(Anywhere, "ffx_002.json"), "{\"version\":1,\"metadata\":\"details\"}");
            File.WriteAllBytes(Path.Combine(Classic, "ffx_007"), Save(2));
            var library = new SaveLibrary(_root);

            library.Rename(Slot(library, false, 2), "  Before Sin\t ");
            var renamed = Slot(library, false, 2);
            Assert.That(renamed.Label, Is.EqualTo("Before Sin"));
            Assert.That(renamed.Named, Is.True);
            Assert.That(renamed.metadata, Is.EqualTo("details"), "the sidecar's details stay");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_002")), Is.EqualTo(bytes), "the game's file is never touched");

            library.Rename(Slot(library, true, 7), "Luca"); // a Classic save with no sidecar gets one
            Assert.That(Slot(library, true, 7).Label, Is.EqualTo("Luca"));
            Assert.That(Names(Classic), Is.EqualTo(new[] { "ffx_007", "ffx_007.json" }));

            library.Rename(renamed, "");
            Assert.That(Slot(library, false, 2).Label, Is.EqualTo("Save 2"), "an empty name gives the number back");
            Assert.That(Slot(library, false, 2).Named, Is.False);
            Assert.That(Slot(library, false, 2).metadata, Is.EqualTo("details"));
        }

        [Test]
        public void ANamedSaveKeepsItsNameWhenSavedOver()
        {
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), Save(1));
            var library = new SaveLibrary(_root);
            library.Rename(Slot(library, false, 1), "Kilika");
            library.WriteNumbered(false, Slot(library, false, 1), Save(2), "new details");
            var entry = Slot(library, false, 1);
            Assert.That(entry.Label, Is.EqualTo("Kilika"));
            Assert.That(entry.metadata, Is.EqualTo("new details"));
            Assert.That(library.Load(entry), Is.EqualTo(Save(2)));
        }

        [Test]
        public void TheAutosaveIsNeverRenamedOrDeleted()
        {
            var bytes = Save(1);
            File.WriteAllBytes(Path.Combine(Classic, "ffx_000"), bytes);
            var library = new SaveLibrary(_root);
            var auto = Slot(library, true, 0);
            Assert.Throws<IOException>(() => library.Rename(auto, "Mine"));
            Assert.Throws<IOException>(() => library.DeleteNumbered(auto));
            Assert.That(Names(Classic), Is.EqualTo(new[] { "ffx_000" }));
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_000")), Is.EqualTo(bytes));
        }

        [Test]
        public void RenamingAndPinningAQuickSave()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 1 };
            var quick = library.Save(Save(1), "{\"place\":26}", null, SaveLibrary.QuickLabel, false);
            library.Rename(quick, "Before the trial");
            quick = library.ReadManagedEntries()[0];
            Assert.That(quick.Label, Is.EqualTo("Before the trial"));
            Assert.That(quick.Kept, Is.False, "renaming does not pin");
            Assert.That(quick.metadata, Is.EqualTo("{\"place\":26}"));

            library.SetKept(quick, true);
            library.Save(Save(2), "", null, SaveLibrary.QuickLabel, false);
            library.Save(Save(3), "", null, SaveLibrary.QuickLabel, false);
            var entries = library.ReadManagedEntries();
            Assert.That(entries.Count, Is.EqualTo(2), "one slot, plus the pinned save");
            var pinned = entries.Single(e => e.Id == quick.Id);
            Assert.That(pinned.Kept, Is.True);
            Assert.That(pinned.Label, Is.EqualTo("Before the trial"), "pinning keeps the name");

            library.Rename(pinned, "");
            Assert.That(library.ReadManagedEntries().Single(e => e.Id == quick.Id).Label, Is.EqualTo(SaveLibrary.QuickLabel));
            library.SetKept(pinned, false);
            library.Save(Save(4), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(library.ReadManagedEntries().Select(e => e.Id), Has.No.Member(quick.Id), "unpinned: it rotates again");
        }

        [Test]
        public void DeletingANumberedSaveRemovesItFromTheListAndKeepsACopy()
        {
            var bytes = Save(1);
            File.WriteAllBytes(Path.Combine(Classic, "ffx_000"), Save(9));
            File.WriteAllBytes(Path.Combine(Classic, "ffx_003"), bytes);
            File.WriteAllText(Path.Combine(Classic, "ffx_003.json"), "{\"version\":1,\"label\":\"Old\"}");
            File.WriteAllBytes(Path.Combine(Classic, "ffx_003.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(Classic, "ffx_004"), new byte[0]); // damaged, no backup
            var library = new SaveLibrary(_root);

            library.DeleteNumbered(Slot(library, true, 3));
            library.DeleteNumbered(Slot(library, true, 4));

            Assert.That(library.IndexSlots(true), Is.EqualTo(new[] { 0 }));
            Assert.That(Names(Classic), Is.EqualTo(new[] { "ffx_000", "ffx_003.bak" }), "sidecars gone; the save's bytes stay as its backup");
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_003.bak")), Is.EqualTo(bytes));
            Assert.That(library.Repair(0), Is.Empty, "a deleted save is not brought back by the repair");
            Assert.That(library.IndexSlots(true), Is.EqualTo(new[] { 0 }));
            // the number is used again: the old backup must not be taken for the new save's
            library.KeepAsSave(Slot(library, true, 0));
            library.KeepAsSave(Slot(library, true, 0));
            library.KeepAsSave(Slot(library, true, 0));
            Assert.That(File.Exists(Path.Combine(Classic, "ffx_003.bak")), Is.False);
            Assert.That(library.IndexSlots(true), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        }

        [Test]
        public void LabelsAreOneShortLine()
        {
            Assert.That(SaveLibrary.CleanLabel(null), Is.Empty);
            Assert.That(SaveLibrary.CleanLabel("  a\r\nb\0 "), Is.EqualTo("ab"));
            Assert.That(SaveLibrary.CleanLabel(new string('y', 200)).Length, Is.EqualTo(SaveLibrary.MaxLabel));
        }

        // ---- Settings ----

        [Test]
        public void QuickSlotsStayInRange()
        {
            var library = new SaveLibrary(_root);
            Assert.That(library.QuickSlots, Is.EqualTo(10), "the default");
            library.QuickSlots = 0; Assert.That(library.QuickSlots, Is.EqualTo(1));
            library.QuickSlots = 500; Assert.That(library.QuickSlots, Is.EqualTo(99));
            Assert.That(new UserSettings().QuickSlots, Is.EqualTo(10));
            Assert.That(new UserSettings().AnywhereSaves, Is.True);
            Assert.That(OptionsPanel.NearestQuickSlots(10), Is.EqualTo(10));
            Assert.That(OptionsPanel.NearestQuickSlots(12), Is.EqualTo(10));
            Assert.That(OptionsPanel.NearestQuickSlots(99), Is.EqualTo(50));
            Assert.That(OptionsPanel.NearestQuickSlots(1), Is.EqualTo(3));

            new UserSettings { QuickSlots = 1000, AnywhereSaves = false }.Save(_root);
            var read = UserSettings.Load(_root);
            Assert.That(read.QuickSlots, Is.EqualTo(99));
            Assert.That(read.AnywhereSaves, Is.False);
        }

        // ---- The Esc menu's rows ----

        private void Build()
        {
            _host = new GameObject("Saves menu test");
            var ui = _host.AddComponent<Ui>(); // Awake does not run in EditMode: only the helpers are used
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
        }

        [Test]
        public void HomeHasASavesRowAfterResumeThatOpensThePage()
        {
            Build();
            int shown = 0, hidden = 0, presses = 0;
            _view.SavesPage = on => { if (on) shown++; else hidden++; return true; };
            _view.SavesInput = _ => presses++;
            Assert.That((int)PauseView.HomeRow.Saves, Is.EqualTo((int)PauseView.HomeRow.Resume + 1));

            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            Assert.That(_view.Cursor, Is.EqualTo((int)PauseView.HomeRow.Saves));
            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
            Assert.That(_view.Screen, Is.EqualTo("Saves"));
            Assert.That(shown, Is.EqualTo(1));

            // every press on the page is the page's, Back and Escape included
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true, Escape = true });
            Assert.That(presses, Is.EqualTo(2));
            Assert.That(_view.Screen, Is.EqualTo("Saves"));

            _view.CloseSaves();
            Assert.That(_view.Screen, Is.EqualTo("Home"));
            Assert.That(_view.Cursor, Is.EqualTo((int)PauseView.HomeRow.Saves), "back on the row it came from");
            Assert.That(hidden, Is.EqualTo(1));

            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
            _view.Resume();
            Assert.That(_view.Blocking, Is.False);
            Assert.That(hidden, Is.EqualTo(2), "closing the menu hides the page");
        }

        [Test]
        public void TheQuitPageOffersQuickSaveAndQuitOnlyWhereSavingIsAllowed()
        {
            Build();
            var snapshot = new Snapshot { World = new World { Map = 70, PlayerControl = true } };
            bool can = true;
            int asked = 0;
            _view.CanQuickSave = () => can;
            _view.QuickSaveAndQuit = () => { asked++; return true; };
            _view.SelectHome(PauseView.HomeRow.Quit);
            _view.TickOpen(snapshot, false);
            Assert.That(_view.Screen, Is.EqualTo("Quit"));
            Assert.That(_view.RowCountForTest, Is.EqualTo(4));

            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            Assert.That(_view.Cursor, Is.EqualTo(PauseView.QuitAfterSaveRow));
            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(_view.Screen, Is.EqualTo("Quit"), "the menu stays up until the save is written");

            can = false; // a battle started behind the menu, or the title
            _view.TickOpen(snapshot, false);
            Assert.That(_view.RowCountForTest, Is.EqualTo(3));
            Assert.That(_view.Cursor, Is.EqualTo(0), "the cursor goes to Keep playing, never to Quit to desktop");
        }

        [Test]
        public void LeavingTheQuitPageWhileTheSaveIsWritingNeverQuitsLater()
        {
            Build();
            var snapshot = new Snapshot { World = new World { Map = 70, PlayerControl = true } };
            int left = 0;
            _view.CanQuickSave = () => true;
            _view.QuickSaveAndQuit = () => true;
            _view.LeftQuit = () => left++;
            _view.SelectHome(PauseView.HomeRow.Quit);
            _view.TickOpen(snapshot, false);
            _view.SelectRow(PauseView.QuitAfterSaveRow);
            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true });
            Assert.That(left, Is.EqualTo(1), "Back from the Quit page cancels the quit that was to follow the save");
            Assert.That(_view.Screen, Is.EqualTo("Home"));

            _view.SelectHome(PauseView.HomeRow.Quit);
            _view.HandleOpenInput(new PauseView.MenuKeys { View = true });
            Assert.That(left, Is.EqualTo(2), "so does closing the menu from the Quit page");
            Assert.That(_view.Blocking, Is.False);
        }

        [Test]
        public void TheMenuStaysOpenWhileASaveOrLoadFromTheSavesPageIsOnItsWay()
        {
            Build();
            bool busy = true;
            _view.SavesPage = _ => true;
            _view.SavesBusy = () => busy;
            _view.SavesInput = _ => { };
            _view.SelectHome(PauseView.HomeRow.Saves);
            Assert.That(_view.Screen, Is.EqualTo("Saves"));
            _view.HandleOpenInput(new PauseView.MenuKeys { View = true, Pad = 1 });
            Assert.That(_view.Screen, Is.EqualTo("Saves"), "View does not close the menu under a save or load");
            busy = false;
            _view.HandleOpenInput(new PauseView.MenuKeys { View = true, Pad = 1 });
            Assert.That(_view.Blocking, Is.False);
        }

        [Test]
        public void ASavesPageThatCannotOpenLeavesTheMenuOnHome()
        {
            Build();
            int presses = 0;
            _view.SavesPage = _ => false; // the game is gone
            _view.SavesInput = _ => presses++;
            _view.SelectHome(PauseView.HomeRow.Saves);
            Assert.That(_view.Screen, Is.EqualTo("Home"));
            _view.HandleOpenInput(new PauseView.MenuKeys { Back = true, Escape = true });
            Assert.That(presses, Is.Zero, "Escape is the menu's, never swallowed by a page that is not up");
            Assert.That(_view.Blocking, Is.False);
        }

        // ---- what counts as saved progress ----

        [Test]
        public void TheAutosaveNeverCountsAsProgressKeptBeforeALoad()
        {
            var progress = new SaveProgress();
            progress.Tick(1000, 600, true);
            Assert.That(progress.Unsaved, Is.True, "nothing saved in this session");
            progress.Saved(SaveRules.AutosaveKind, 600); // the room entry wrote the autosave
            progress.Tick(1010, 600, true);
            Assert.That(progress.Unsaved, Is.True, "a load rewrites the autosave when it enters its room: no copy");
            Assert.That(SaveRules.LastSaved(progress.Play, progress.SavedAtPlay, progress.Kind),
                Is.EqualTo("Last saved less than a minute ago (autosave)"), "the line still says what was written");
            progress.Saved("quick save", -1);
            progress.Tick(1020, 601, true);
            Assert.That(progress.Unsaved, Is.False);
            progress.Tick(1020 + SaveRules.ProgressUpdates + 1, 603, true);
            Assert.That(progress.Unsaved, Is.True);
        }

        [Test]
        public void ALoadCountsAsSavedOnceThePlayerHasControlAgain()
        {
            var progress = new SaveProgress();
            progress.Tick(1000, 600, true);
            progress.LoadQueued();
            Assert.That(progress.Unsaved, Is.False, "nothing to keep while the load is on its way");
            progress.Tick(1001, 600, false); // the map load
            for (long u = 1002; u < 1400; u++) progress.Tick(u, 300, false);
            Assert.That(progress.Unsaved, Is.False);
            int changes = progress.Changes;
            progress.Tick(1400, 300, true);
            Assert.That(progress.Unsaved, Is.False);
            Assert.That(progress.Kind, Is.EqualTo(SaveRules.LoadedKind));
            Assert.That(progress.Changes, Is.Not.EqualTo(changes), "the Last saved line is rebuilt");
            progress.Tick(1400 + SaveRules.ProgressUpdates + 1, 302, true);
            Assert.That(progress.Unsaved, Is.True, "play after the load");

            // the load's room writes the autosave: the line names it, and the load still counts from the load
            progress.LoadQueued();
            progress.Tick(1600, 302, false);
            progress.Saved(SaveRules.AutosaveKind, 200);
            progress.Tick(1700, 200, true);
            Assert.That(progress.Kind, Is.EqualTo(SaveRules.AutosaveKind));
            Assert.That(progress.Unsaved, Is.False);
        }

        // ---- Quick save short names (lane B103) ----

        [Test]
        public void QuickSaveNumbersCountUpAndNeverRepeatAcrossRotationAndDeletion()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 2 };
            var q1 = library.Save(Save(1), "", null, SaveLibrary.QuickLabel, false);
            var q2 = library.Save(Save(2), "", null, SaveLibrary.QuickLabel, false);
            library.Rename(q2, "Before boss");
            library.SetKept(library.ReadManagedEntries().Single(e => e.Id == q2.Id), true);
            Assert.That(library.ReadManagedEntries().Single(e => e.Id == q2.Id).ShortName, Is.EqualTo("Q-2"), "rename and pin preserve Q-N");
            library.SetKept(library.ReadManagedEntries().Single(e => e.Id == q2.Id), false);
            var q3 = library.Save(Save(3), "", null, SaveLibrary.QuickLabel, false); // rotates out Q-1
            var q4 = library.Save(Save(4), "", null, SaveRules.BeforeLoadingLabel("Save 1"), false, undo: true);
            Assert.That(new[] { q1.ShortName, q2.ShortName, q3.ShortName, q4.ShortName },
                Is.EqualTo(new[] { "Q-1", "Q-2", "Q-3", "Q-4" }));
            Assert.That(library.ReadManagedEntries().Select(e => e.ShortName), Is.EqualTo(new[] { "Q-4", "Q-3", "Q-2" }));

            // Delete every remaining quick save and reopen the library: numbers still never repeat.
            foreach (var entry in library.ReadManagedEntries()) library.Delete(entry);
            Assert.That(library.ReadManagedEntries(), Is.Empty);

            var reopened = new SaveLibrary(_root) { QuickSlots = 2 };
            var q5 = reopened.Save(Save(5), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(q5.sequence, Is.EqualTo(5));
            Assert.That(q5.ShortName, Is.EqualTo("Q-5"));
            string quickRoot = Path.Combine(Anywhere, "quick");
            Assert.That(File.ReadAllText(Path.Combine(quickRoot, SaveLibrary.CounterFile)).Trim(), Is.EqualTo("5"));
            Assert.That(Names(quickRoot).Where(n => n.StartsWith(".", StringComparison.Ordinal)), Is.Empty, "no temporary file left");
        }

        [Test]
        public void OldQuickSavesWithoutCounterFileStartCounterFromHighestAndKeepTheirNumbers()
        {
            string quickRoot = Path.Combine(Anywhere, "quick");
            Directory.CreateDirectory(quickRoot);
            WriteLegacyQuick(quickRoot, 7, Save(7), SaveLibrary.QuickLabel);
            WriteLegacyQuick(quickRoot, 23, Save(23), "Before boss");
            Assert.That(File.Exists(Path.Combine(quickRoot, SaveLibrary.CounterFile)), Is.False);

            var library = new SaveLibrary(_root);
            var before = library.ReadManagedEntries();
            Assert.That(before.Select(e => e.ShortName), Is.EqualTo(new[] { "Q-23", "Q-7" }));

            var made = library.Save(Save(24), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(made.sequence, Is.EqualTo(24));
            Assert.That(made.ShortName, Is.EqualTo("Q-24"));
            Assert.That(library.ReadManagedEntries().Select(e => e.ShortName), Is.EqualTo(new[] { "Q-24", "Q-23", "Q-7" }));
            Assert.That(File.ReadAllText(Path.Combine(quickRoot, SaveLibrary.CounterFile)).Trim(), Is.EqualTo("24"));

            // Corrupted counter file falls back to the highest existing sequence and repairs itself.
            File.WriteAllText(Path.Combine(quickRoot, SaveLibrary.CounterFile), "corrupt");
            var repaired = library.Save(Save(25), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(repaired.ShortName, Is.EqualTo("Q-25"));
            Assert.That(File.ReadAllText(Path.Combine(quickRoot, SaveLibrary.CounterFile)).Trim(), Is.EqualTo("25"));
        }

        [Test]
        public void DeletingAllOldQuickSavesWithoutCounterFilePreservesHighestNumber()
        {
            string quickRoot = Path.Combine(Anywhere, "quick");
            Directory.CreateDirectory(quickRoot);
            WriteLegacyQuick(quickRoot, 12, Save(12), SaveLibrary.QuickLabel);
            WriteLegacyQuick(quickRoot, 23, Save(23), SaveLibrary.QuickLabel);
            Assert.That(File.Exists(Path.Combine(quickRoot, SaveLibrary.CounterFile)), Is.False);

            var library = new SaveLibrary(_root);
            foreach (var entry in library.ReadManagedEntries()) library.Delete(entry);
            Assert.That(library.ReadManagedEntries(), Is.Empty);

            var next = library.Save(Save(24), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(next.sequence, Is.EqualTo(24));
            Assert.That(next.ShortName, Is.EqualTo("Q-24"));
        }

        private static void WriteLegacyQuick(string quickRoot, long sequence, byte[] bytes, string label)
        {
            string id = Guid.NewGuid().ToString("N");
            string dir = Path.Combine(quickRoot, id);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "ffx_001"), bytes);
            var entry = new SaveEntry
            {
                id = id, label = label, sequence = sequence,
                saved = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            };
            File.WriteAllText(Path.Combine(dir, "save.json"), JsonUtility.ToJson(entry));
        }

        [Test]
        public void QuickSaveNamesFormatListToastDetailsDialogsAndUndoSaves()
        {
            var unnamed = new SaveEntry { id = "0123456789abcdef0123456789abcdef", label = SaveLibrary.QuickLabel, sequence = 23 };
            var renamed = new SaveEntry { id = "1123456789abcdef0123456789abcdef", label = "Before the trial", sequence = 24, kept = true };
            var undo = new SaveEntry { id = "2123456789abcdef0123456789abcdef", label = "Before loading Save 1", sequence = 25, undo = true };
            var legacy = new SaveEntry { id = "3123456789abcdef0123456789abcdef", label = "Old named", sequence = 0 };
            var numbered = new SaveEntry { id = "2", label = "Save 2", Stock = true };
            var namedNumbered = new SaveEntry { id = "3", label = "Kilika", Stock = true, Named = true };

            Assert.That(unnamed.ShortName, Is.EqualTo("Q-23"));
            Assert.That(undo.ShortName, Is.EqualTo("Q-25"));
            Assert.That(legacy.ShortName, Is.Empty);
            Assert.That(numbered.ShortName, Is.Empty);

            // Load list headings and subtitle kind prefixes
            Assert.That(SaveRules.RowHeading(unnamed, "Besaid - Village"), Is.EqualTo("Q-23  ·  Besaid - Village"));
            Assert.That(SaveRules.RowKindPrefix(unnamed), Is.Empty);
            Assert.That(SaveRules.RowHeading(renamed, "Besaid - Village"), Is.EqualTo("Q-24  ·  Before the trial"));
            Assert.That(SaveRules.RowKindPrefix(renamed), Is.Empty, "no 'Quick save' in subtitle once heading has Q-24");
            Assert.That(SaveRules.RowHeading(undo, "Besaid - Village"), Is.EqualTo("Q-25  ·  Before loading Save 1"));
            Assert.That(SaveRules.RowKindPrefix(undo), Is.Empty);
            Assert.That(SaveRules.RowHeading(legacy, "Besaid - Village"), Is.EqualTo("Old named  ·  Besaid - Village"));
            Assert.That(SaveRules.RowKindPrefix(legacy), Is.EqualTo("Quick save  ·  "), "legacy save without Q number keeps Quick save in subtitle");
            Assert.That(SaveRules.RowHeading(numbered, "Besaid - Village"), Is.EqualTo("Save 2  ·  Besaid - Village"));
            Assert.That(SaveRules.RowKindPrefix(numbered), Is.Empty);
            Assert.That(SaveRules.RowHeading(namedNumbered, "Kilika - Port"), Is.EqualTo("Kilika  ·  Kilika - Port"));
            Assert.That(SaveRules.RowKindPrefix(namedNumbered), Is.EqualTo("Save 3  ·  "));

            // Toast, details, dialogs, and undo labels
            Assert.That(SaveRules.QuickSavedNotice(renamed), Is.EqualTo("Quick saved: Q-24"));
            Assert.That(SaveRules.QuickSavedNotice(legacy), Is.EqualTo("Saved here."));
            Assert.That(SaveRules.DetailKind(unnamed), Is.EqualTo("Anywhere quick save Q-23"));
            Assert.That(SaveRules.DetailKind(numbered), Is.EqualTo("Anywhere save 2"));
            Assert.That(SaveRules.DetailKind(Autosave), Is.EqualTo("Classic autosave"));
            Assert.That(SaveRules.DisplayName(unnamed), Is.EqualTo("Q-23"));
            Assert.That(SaveRules.DisplayName(renamed), Is.EqualTo("Q-24 (Before the trial)"));
            Assert.That(SaveRules.PromptName(unnamed), Is.EqualTo("Q-23"));
            Assert.That(SaveRules.PromptName(renamed), Is.EqualTo("Q-24 (Before the trial)"));
            Assert.That(SaveRules.PromptName(numbered), Is.EqualTo("“Save 2”"));
            Assert.That(SaveRules.PromptName(Autosave), Is.EqualTo("the autosave"));
            Assert.That(SaveRules.BeforeLoadingLabel(unnamed), Is.EqualTo("Before loading Q-23"));
            Assert.That(SaveRules.BeforeLoadingLabel(renamed), Is.EqualTo("Before loading Q-24 (Before the trial)"));
            Assert.That(SaveRules.BeforeLoadingLabel(undo), Is.EqualTo("Before loading Q-25"));
            Assert.That(SaveRules.BeforeLoadingLabel(numbered), Is.EqualTo("Before loading Save 2"));

            // Non-menu Load screen confirmation names the quick save by Q number
            var page = new AnywhereLoadView();
            page.Present(new[] { unnamed, numbered }, menu: false);
            page.Submit();
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.Prompt, Is.EqualTo("Load Q-23? Unsaved progress will be lost."));
        }
    }
}
