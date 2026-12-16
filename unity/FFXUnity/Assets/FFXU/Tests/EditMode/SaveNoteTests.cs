// FFXU (lane B473, mods-requests-2): the owner, 2026-12-16: "For "Anywhere" saves, particularly quicksaves, it'd be
// really useful to have a field where I could add notes to mark particular saves. like this one (Q-173) is "before
// evrae w/ yuna in party". Quicksaves with notes like this should never be automatically cleaned up."
// A note is one line in the save's sidecar, shown under the name in the list and in the details pane; it pins the save.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class SaveNoteTests
    {
        private string _root = "";
        private string Anywhere => Path.Combine(_root, "anywhere");
        private string Classic => Path.Combine(_root, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");

        private const string Old = "0123456789abcdef0123456789abcdef", New = "1123456789abcdef0123456789abcdef";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-note-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Anywhere);
            Directory.CreateDirectory(Classic);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private static byte[] Save(int seed) => TestSaves.Good(seed);
        private static SaveEntry Slot(SaveLibrary library, bool classic, int slot) => library.ReadSlotPage(classic, new[] { slot }, 0, 1)[0];
        private static SaveEntry QuickSave(SaveLibrary library, string id) => library.ReadManagedEntries().Single(e => e.Id == id);
        private static SaveEntry Sidecar(string path) => JsonUtility.FromJson<SaveEntry>(File.ReadAllText(path))!;

        // ---- The library ----

        [Test]
        public void ANoteRoundTripsInTheSidecarAndPinsTheSave()
        {
            var library = new SaveLibrary(_root);
            var quick = library.Save(Save(1), "{\"place\":26}", null, SaveLibrary.QuickLabel, false);

            library.SetNote(quick, "  Before Evrae\r\nw/ Yuna in party\t ");

            var noted = QuickSave(library, quick.Id);
            Assert.That(noted.Note, Is.EqualTo("Before Evrae w/ Yuna in party"), "one line: a line break is a space");
            Assert.That(noted.Pinned, Is.True, "a note pins the save");
            Assert.That(noted.Kept, Is.False, "and never touches the player's own pin");
            Assert.That(noted.Label, Is.EqualTo(SaveLibrary.QuickLabel), "the name stays");
            Assert.That(noted.metadata, Is.EqualTo("{\"place\":26}"));
            Assert.That(noted.sequence, Is.EqualTo(quick.sequence));
            Assert.That(noted.ShortName, Is.EqualTo("Q-1"));
            Assert.That(library.Load(noted), Is.EqualTo(Save(1)), "the game's file is never touched");
            Assert.That(Sidecar(Path.Combine(Anywhere, "quick", quick.Id, "save.json")).note, Is.EqualTo("Before Evrae w/ Yuna in party"));

            // clearing the note leaves the pin as the player set it: this save was never pinned, so the note's pin goes
            library.SetNote(noted, "   ");
            var cleared = QuickSave(library, quick.Id);
            Assert.That(cleared.Note, Is.Empty);
            Assert.That(cleared.Pinned, Is.False, "never pinned by hand: it rotates again");
            Assert.That(Sidecar(Path.Combine(Anywhere, "quick", quick.Id, "save.json")).note, Is.Empty);
            // pinned by hand, then noted, then cleared: the player's pin stays
            library.SetKept(cleared, true);
            library.SetNote(cleared, "before Evrae");
            library.SetNote(QuickSave(library, quick.Id), "");
            var kept = QuickSave(library, quick.Id);
            Assert.That(kept.Kept, Is.True, "clearing a note does not unpin");
            Assert.That(kept.Pinned, Is.True);
        }

        [Test]
        public void RotationNeverDropsANotedQuickSave()
        {
            var library = new SaveLibrary(_root) { QuickSlots = 2 };
            var noted = library.Save(Save(1), "", null, SaveLibrary.QuickLabel, false);
            library.SetNote(noted, "before Evrae, Yuna in party");
            // the entry object from before the note was written: an edit of anything else keeps what is on disk
            library.SetKept(noted, false);
            Assert.That(QuickSave(library, noted.Id).Note, Is.EqualTo("before Evrae, Yuna in party"), "a pin taken off keeps the note");
            Assert.That(QuickSave(library, noted.Id).Pinned, Is.True, "a save with a note is pinned, pin flag or not");

            for (int i = 0; i < 5; i++) library.Save(Save(10 + i), "", null, SaveLibrary.QuickLabel, false);

            var entries = library.ReadManagedEntries();
            Assert.That(entries.Select(e => e.Id), Does.Contain(noted.Id), "the noted save, the oldest, stays");
            Assert.That(entries.Count, Is.EqualTo(3), "two rotating slots, and the noted save");
            Assert.That(entries[0].ShortName, Is.EqualTo("Q-6"));

            // the note gone and the pin off: it is an ordinary quick save again
            library.SetNote(noted, "");
            library.SetKept(noted, false);
            library.Save(Save(20), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(library.ReadManagedEntries().Select(e => e.Id), Has.No.Member(noted.Id), "without its note it rotates");
        }

        [Test]
        public void OldSidecarsWithoutANoteStillLoad()
        {
            // a quick save's sidecar from before notes (lane B473), and a numbered save's
            string dir = Path.Combine(Anywhere, "quick", Old);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "ffx_001"), Save(1));
            File.WriteAllText(Path.Combine(dir, "save.json"), "{\"version\":1,\"id\":\"" + Old + "\",\"label\":\"Quick save\","
                + "\"saved\":\"2026-12-16T14:23:00.0000000Z\",\"metadata\":\"{}\",\"sequence\":173}");
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_004"), Save(2));
            File.WriteAllText(Path.Combine(Anywhere, "ffx_004.json"), "{\"version\":1,\"metadata\":\"details\"}");
            var library = new SaveLibrary(_root);

            var quick = library.ReadManagedEntries();
            Assert.That(quick.Count, Is.EqualTo(1), "the old quick save is listed");
            Assert.That(quick[0].Note, Is.Empty, "no note in an old sidecar");
            Assert.That(quick[0].ShortName, Is.EqualTo("Q-173"));
            Assert.That(quick[0].Pinned, Is.False);
            Assert.That(library.Load(quick[0]), Is.EqualTo(Save(1)));
            var slot = Slot(library, false, 4);
            Assert.That(slot.Note, Is.Empty);
            Assert.That(slot.metadata, Is.EqualTo("details"));

            // a note added on top: the rest of the old sidecar stays
            library.SetNote(quick[0], "before Evrae");
            var noted = QuickSave(library, Old);
            Assert.That(noted.Note, Is.EqualTo("before Evrae"));
            Assert.That(noted.sequence, Is.EqualTo(173));
            Assert.That(noted.metadata, Is.EqualTo("{}"));
            library.SetNote(slot, "before the trial");
            Assert.That(Slot(library, false, 4).Note, Is.EqualTo("before the trial"));
            Assert.That(Slot(library, false, 4).metadata, Is.EqualTo("details"));
        }

        [Test]
        public void NotesAreOneLine()
        {
            Assert.That(SaveLibrary.CleanNote(null), Is.Empty);
            Assert.That(SaveLibrary.CleanNote(""), Is.Empty);
            Assert.That(SaveLibrary.CleanNote("  a\r\nb\t c d\0 "), Is.EqualTo("a b c d"), "breaks, tabs and control characters are spaces");
            Assert.That(SaveLibrary.CleanNote("before\r\n\r\n  Evrae\n\nw/ Yuna"), Is.EqualTo("before Evrae w/ Yuna"), "runs collapse");
            Assert.That(SaveLibrary.CleanNote(new string('n', 200)).Length, Is.EqualTo(SaveLibrary.MaxNote));
            Assert.That(SaveLibrary.CleanNote(new string('n', 119) + " bcdef"), Is.EqualTo(new string('n', 119)), "a cut that lands after a space leaves no space at the end");
            Assert.That(SaveLibrary.CleanNote("evrae \U0001F600 x"), Is.EqualTo("evrae x"), "an emoji (two UTF-16 halves) goes, each half on its own");
            Assert.That(SaveLibrary.CleanNote(new string('a', 119) + "\U0001F600bcdef"), Is.EqualTo(new string('a', 119) + "b"), "the emoji goes before the cut: the cut counts what is left and never ends in half of one");
            Assert.That(SaveLibrary.MaxNote, Is.GreaterThan(SaveLibrary.MaxLabel), "a note has more room than a name");
            Assert.That(SaveLibrary.CleanNote("<b>bold</b>"), Is.EqualTo("<b>bold</b>"), "kept as the plain text it is: the page's labels take no rich text");
        }

        [Test]
        public void RenamingPinningAndKeepingACopyKeepTheNote()
        {
            var library = new SaveLibrary(_root);
            var quick = library.Save(Save(1), "{\"place\":26}", null, SaveLibrary.QuickLabel, false);
            library.SetNote(quick, "before Evrae");
            library.Rename(quick, "Boss");
            library.SetKept(quick, true);
            var renamed = QuickSave(library, quick.Id);
            Assert.That(renamed.Label, Is.EqualTo("Boss"));
            Assert.That(renamed.Note, Is.EqualTo("before Evrae"), "a rename or a pin never drops the note");

            var copy = library.KeepAsSave(renamed);
            Assert.That(copy.Note, Is.EqualTo("before Evrae"), "the copy carries the note");
            Assert.That(copy.Label, Is.EqualTo("Boss"));
            Assert.That(Slot(library, false, int.Parse(copy.Id)).Note, Is.EqualTo("before Evrae"));
        }

        [Test]
        public void ANumberedSaveKeepsItsNoteLikeItsNameAndTheAutosaveHasNone()
        {
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_000"), Save(9));
            var library = new SaveLibrary(_root);
            library.WriteNumbered(false, null, Save(2), "details");
            library.Rename(Slot(library, false, 1), "Kilika");
            library.SetNote(Slot(library, false, 1), "before the trial");
            var slot = Slot(library, false, 1);
            Assert.That(slot.Label, Is.EqualTo("Kilika"));
            Assert.That(slot.Note, Is.EqualTo("before the trial"));
            Assert.That(slot.Named, Is.True);
            Assert.That(slot.Pinned, Is.True, "a numbered save never rotates either way");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(Save(2)), "the game's file is never touched");
            Assert.That(File.ReadAllText(Path.Combine(Anywhere, "ffx_001.json")), Does.Contain("\"note\":\"before the trial\""));

            // saved over: as before, the player's name stays, and so does the note
            library.WriteNumbered(false, slot, Save(3), "new details");
            var overwritten = Slot(library, false, 1);
            Assert.That(overwritten.Label, Is.EqualTo("Kilika"));
            Assert.That(overwritten.Note, Is.EqualTo("before the trial"));
            Assert.That(overwritten.metadata, Is.EqualTo("new details"));
            Assert.That(library.Load(overwritten), Is.EqualTo(Save(3)));

            // renamed again: the note stays; the note changed: the name stays (the entry read before each edit)
            library.Rename(overwritten, "Luca");
            library.SetNote(overwritten, "");
            var again = Slot(library, false, 1);
            Assert.That(again.Label, Is.EqualTo("Luca"));
            Assert.That(again.Note, Is.Empty);

            // the autosave is the game's
            Assert.Throws<IOException>(() => library.SetNote(Slot(library, false, 0), "mine"));
            Assert.That(Slot(library, false, 0).Note, Is.Empty);
        }

        // ---- The rules ----

        private static readonly SaveEntry Quick = new() { id = "0123456789abcdef0123456789abcdef", label = SaveLibrary.QuickLabel, sequence = 173 };
        private static readonly SaveEntry Noted = new() { id = "1123456789abcdef0123456789abcdef", label = SaveLibrary.QuickLabel, sequence = 174, note = "before Evrae", kept = true };
        private static readonly SaveEntry NotedOnly = new() { id = "2123456789abcdef0123456789abcdef", label = SaveLibrary.QuickLabel, sequence = 175, note = "before Evrae" };
        private static readonly SaveEntry Autosave = new() { id = "0", label = "Autosave", Stock = true, Classic = true };
        private static readonly SaveEntry Numbered = new() { id = "4", label = "Save 4", Stock = true };
        private static readonly SaveEntry Damaged = new() { id = "5", label = "Save 5", Stock = true, Damaged = true };
        private static readonly SaveEntry Named = new() { id = "4", label = "Kilika", Stock = true, Named = true };

        [Test]
        public void TheNoteActionFollowsTheSaveKind()
        {
            var plain = SaveRules.Actions(Quick, true, "", "", true);
            Assert.That((plain.Note.Text, plain.Note.Shown, plain.Note.Enabled), Is.EqualTo(("Note", true, true)));
            Assert.That((plain.Pin.Text, plain.Pin.Enabled), Is.EqualTo(("Pin", true)));
            var noted = SaveRules.Actions(Noted, true, "", "", true);
            Assert.That((noted.Note.Text, noted.Note.Shown, noted.Note.Enabled), Is.EqualTo(("Edit note", true, true)));
            Assert.That((noted.Pin.Text, noted.Pin.Shown, noted.Pin.Enabled), Is.EqualTo(("Pinned", true, false)),
                "a save with a note is always pinned: the pin stays on until the note is cleared");
            var notedOnly = SaveRules.Actions(NotedOnly, true, "", "", true);
            Assert.That((notedOnly.Note.Text, notedOnly.Note.Shown, notedOnly.Note.Enabled), Is.EqualTo(("Edit note", true, true)));
            Assert.That((notedOnly.Pin.Text, notedOnly.Pin.Enabled), Is.EqualTo(("Pinned", false)),
                "a note pins by itself, pin flag or not: Pin waits until the note is cleared");
            Assert.That(SaveRules.Actions(new SaveEntry { id = "3123456789abcdef0123456789abcdef", label = SaveLibrary.QuickLabel, sequence = 176, kept = true },
                true, "", "", true).Pin.Text, Is.EqualTo("Unpin"), "a pin by hand still unpins");
            var numbered = SaveRules.Actions(Numbered, true, "", "", true);
            Assert.That((numbered.Note.Text, numbered.Note.Enabled), Is.EqualTo(("Note", true)), "a numbered save takes a note too");
            Assert.That(SaveRules.Actions(Autosave, true, "", "", true).Note.Enabled, Is.False, "the game owns the autosave");
            Assert.That(SaveRules.Actions(Damaged, true, "", "", true).Note.Enabled, Is.False);
            Assert.That(SaveRules.Actions(null, true, "", "", true).Note.Enabled, Is.False);
            // like Rename, Note never depends on the place or on a pure run
            Assert.That(SaveRules.Actions(Quick, true, SaveRules.LoadReason(3), SaveRules.SaveReason(3), false).Note.Enabled, Is.True);
            Assert.That(SaveRules.Actions(Quick, true, SaveRules.LoadReason(3), SaveRules.SaveReason(3), false).Note.Shown, Is.True);
        }

        [Test]
        public void TheNoteBoxSaysWhatANoteDoes()
        {
            Assert.That(SaveRules.NotePrompt(Quick), Is.EqualTo("A note for Q-173? It is shown under the name, and a save with a note never rotates out."));
            Assert.That(SaveRules.NotePrompt(Noted), Is.EqualTo("Change the note on Q-174? An empty box clears it; the save stays pinned."));
            Assert.That(SaveRules.NotePrompt(NotedOnly),
                Is.EqualTo("Change the note on Q-175? An empty box clears it; the save then rotates again unless you pin it."));
            Assert.That(SaveRules.NotePrompt(Numbered), Is.EqualTo("A note for Save 4? It is shown under the name."));
            Assert.That(SaveRules.NotePrompt(Named), Does.StartWith("A note for Kilika?"));
            Assert.That(SaveRules.SplitPrompt(SaveRules.NotePrompt(Quick)).Heading, Is.EqualTo("A note for Q-173?"));

            Assert.That(SaveRules.NoteNotice(Quick, cleared: false), Is.EqualTo("Q-173: noted. It never rotates out."));
            Assert.That(SaveRules.NoteNotice(Quick, cleared: true), Is.EqualTo("Q-173: note removed. It rotates again unless you pin it."));
            Assert.That(SaveRules.NoteNotice(Noted, cleared: true), Is.EqualTo("Q-174: note removed. It stays pinned."));
            Assert.That(SaveRules.NoteNotice(Numbered, cleared: false), Is.EqualTo("Save 4: noted."));
            Assert.That(SaveRules.NoteNotice(Numbered, cleared: true), Is.EqualTo("Save 4: note removed."));
        }

        // ---- The page ----

        [Test]
        public void ThePageStoresANoteTypedInTheBox()
        {
            var library = new SaveLibrary(_root);
            var quick = library.Save(Save(1), "{\"place\":26}", null, SaveLibrary.QuickLabel, false);
            var page = new AnywhereLoadView();
            page.Present(new[] { quick }, menu: true, library: library);
            page.SetPlace("", "", true, "");
            Assert.That(page.ButtonState(7), Is.EqualTo(("Note", true, true)), "7 is Note");
            Assert.That(page.ButtonState(2), Is.EqualTo(("Rename", true, true)), "the numbers of the other buttons stay");
            Assert.That(page.ButtonState(3), Is.EqualTo(("Pin", true, true)));
            Assert.That(page.ButtonState(4), Is.EqualTo(("Delete", true, true)));
            Assert.That(page.ButtonState(5), Is.EqualTo(("Quick save", true, true)));
            Assert.That(page.ButtonState(6), Is.EqualTo(("Load the latest quick save", true, true)));

            page.PressForTest(7);
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.ConfirmHeading, Is.EqualTo("A note for Q-1?"));
            Assert.That(page.ConfirmNote, Is.EqualTo("It is shown under the name, and a save with a note never rotates out."));
            Assert.That(page.ConfirmVerb, Is.EqualTo("Save note"));
            Assert.That(page.Renaming, Is.True, "letters are the box's, as for a rename");
            Assert.That(page.HelpTextForTest, Does.Contain("[Enter] Save note"), page.HelpTextForTest);
            Assert.That(page.HelpTextForTest, Does.Not.Contain("Rename"), page.HelpTextForTest);
            page.Navigate(false, false, false, true, false); // the page's own controls wait while the box has the letters
            Assert.That(page.Confirming, Is.True);

            page.RenameForTest("before Evrae\r\nw/ Yuna in party");
            page.Accept();
            page.WaitForWriteForTest();
            var noted = QuickSave(library, quick.Id);
            Assert.That(noted.Note, Is.EqualTo("before Evrae w/ Yuna in party"));
            Assert.That(noted.Pinned, Is.True, "the page's note pins the save");
            Assert.That(noted.Kept, Is.False, "without touching the player's own pin");
            Assert.That(noted.Label, Is.EqualTo(SaveLibrary.QuickLabel));
            Assert.That(page.Confirming || page.Renaming, Is.False, "the box closed with the save");
            page.Hide(); // no list read after the test's folder is gone

            // Escape leaves everything as it was
            var other = library.Save(Save(2), "", null, SaveLibrary.QuickLabel, false);
            page.Present(new[] { other }, menu: true, library: library);
            page.PressForTest(7);
            page.RenameForTest("typed, then dropped");
            page.Cancel();
            Assert.That(QuickSave(library, other.Id).Note, Is.Empty);
            Assert.That(QuickSave(library, other.Id).Kept, Is.False);
            page.Hide();

            // the same for a numbered save: no pin to speak of
            library.WriteNumbered(false, null, Save(3));
            var slot = Slot(library, false, 1);
            page.Present(new[] { slot }, menu: true, library: library);
            page.PressForTest(7);
            Assert.That(page.ConfirmHeading, Is.EqualTo("A note for Save 1?"));
            page.RenameForTest("before the trial");
            page.Accept();
            page.WaitForWriteForTest();
            Assert.That(Slot(library, false, 1).Note, Is.EqualTo("before the trial"));
            page.Hide();
        }

        [Test]
        public void TheNoteShowsUnderTheNameInTheListAndInTheDetails()
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            var noted = new SaveEntry { id = New, label = SaveLibrary.QuickLabel, sequence = 174, note = "before evrae w/ yuna in party", kept = true,
                saved = "2026-12-16T14:30:00Z" };
            var plain = new SaveEntry { id = Old, label = SaveLibrary.QuickLabel, sequence = 173, saved = "2026-12-16T14:23:00Z" };
            page.Present(new[] { noted, plain }, menu: true);
            host.LayoutAt(1920, 1080, 1.0f);

            var rows = page.Query<VisualElement>(className: "save-row").ToList();
            Assert.That(rows.Count, Is.GreaterThanOrEqualTo(2), "the page lists both saves");
            var heading = rows[0].Q<Label>(className: "save-row-heading")!;
            var subtitle = rows[0].Q<Label>(className: "save-row-subtitle")!;
            var memo = rows[0].Q<Label>(className: "save-row-note");
            Assert.That(memo, Is.Not.Null, "a row has a place for the note");
            Assert.That(memo!.text, Is.EqualTo("before evrae w/ yuna in party"));
            Assert.That(memo.enableRichText, Is.False, "a note in the list is plain text too: no tag of it is read");
            Assert.That(memo.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(heading.text, Does.StartWith("Q-174"), "the name comes first");
            Assert.That(memo.worldBound.yMin, Is.GreaterThanOrEqualTo(heading.worldBound.yMax - 0.5f), "under the name");
            Assert.That(subtitle.worldBound.yMin, Is.GreaterThanOrEqualTo(memo.worldBound.yMax - 0.5f), "over the time line");
            Assert.That(subtitle.worldBound.yMax, Is.LessThanOrEqualTo(rows[0].worldBound.yMax), "the three lines stay inside the row");
            Assert.That(memo.worldBound.height, Is.LessThan(20f), "one line");

            var detail = page.Q<Label>(className: "save-detail-memo");
            Assert.That(detail, Is.Not.Null, "the details pane has a place for the note");
            Assert.That(detail!.text, Is.EqualTo("before evrae w/ yuna in party"));
            Assert.That(detail.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            var place = page.Q<Label>(className: "save-detail-place")!;
            Assert.That(detail.worldBound.yMin, Is.GreaterThanOrEqualTo(place.worldBound.yMax - 0.5f), "under the name in the details");
            Assert.That(detail.enableRichText, Is.False, "a note is plain text");

            // the save without one: no empty line anywhere
            Assert.That(rows[1].Q<Label>(className: "save-row-note")!.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(rows[1].Q<Label>(className: "save-row-subtitle")!.worldBound.yMin,
                Is.GreaterThanOrEqualTo(rows[1].Q<Label>(className: "save-row-heading")!.worldBound.yMax - 0.5f));
            Assert.That(subtitle.text, Does.Contain("Pinned"), "a noted save shows as pinned");
            page.Navigate(false, true, false, false, false); // the plain save
            Assert.That(page.Selected, Is.SameAs(plain));
            host.LayoutAt(1920, 1080, 1.0f);
            Assert.That(detail.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));

            // a long note stays one line and is cut with an ellipsis, as a long name is
            var longNote = new SaveEntry { id = New, label = SaveLibrary.QuickLabel, sequence = 175, note = new string('x', 120), kept = true,
                saved = "2026-12-16T14:40:00Z" };
            page.Present(new[] { longNote }, menu: true);
            host.LayoutAt(1920, 1080, 1.0f);
            var cut = page.Q<Label>(className: "save-row-note")!;
            Assert.That(cut.worldBound.height, Is.LessThan(20f));
            Assert.That(cut.resolvedStyle.whiteSpace, Is.EqualTo(WhiteSpace.NoWrap));
            Assert.That(cut.resolvedStyle.textOverflow, Is.EqualTo(TextOverflow.Ellipsis));
            Assert.That(cut.worldBound.width, Is.LessThanOrEqualTo(rows[0].Q<VisualElement>(className: "save-row-text")!.worldBound.width + 0.5f),
                "never wider than its column");
        }

        [Test]
        public void TheControlsReachTheNoteActionAndANotedSaveCannotBeUnpinned()
        {
            // the file actions need a library behind the page (a fixture without one shows them disabled)
            var library = new SaveLibrary(_root);
            var quick = library.Save(Save(1), "", null, SaveLibrary.QuickLabel, false);
            var saved = library.Save(Save(2), "", null, SaveLibrary.QuickLabel, false);
            library.SetNote(saved, "before Evrae");
            SaveEntry[] rows = { QuickSave(library, quick.Id), QuickSave(library, saved.Id) };
            var page = new AnywhereLoadView();
            page.Present(rows, menu: true, library: library);
            page.SetPlace("", "", true, "");
            page.Navigate(false, false, false, false, true); // Confirm: its actions, Load first
            Assert.That(page.ZoneName, Is.EqualTo("Actions"));
            page.Navigate(false, false, false, true, false); // Keep as a save
            page.Navigate(false, false, false, true, false); // Rename
            page.Navigate(false, false, false, true, false); // Note
            var chosen = page.Query<Button>(className: "save-button-selected").ToList().Single();
            Assert.That(chosen.text, Is.EqualTo("Note"));
            page.Navigate(false, false, false, false, true); // Confirm: the note box asks
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.ConfirmHeading, Is.EqualTo("A note for Q-1?"));
            page.Cancel();

            page.Navigate(true, false, false, false, false); // Up leaves the actions for the list
            page.Navigate(false, true, false, false, false); // the noted save
            Assert.That(page.Selected, Is.SameAs(rows[1]));
            Assert.That(page.ButtonState(7), Is.EqualTo(("Edit note", true, true)));
            Assert.That(page.ButtonState(3), Is.EqualTo(("Pinned", true, false)));
            page.Navigate(false, false, false, false, true); // its actions
            page.Navigate(false, false, false, true, false); // Keep as a save
            page.Navigate(false, false, false, true, false); // Rename
            page.Navigate(false, false, false, true, false); // Note (Pin is skipped: it cannot be pressed)
            chosen = page.Query<Button>(className: "save-button-selected").ToList().Single();
            Assert.That(chosen.text, Is.EqualTo("Edit note"));
            page.Navigate(false, false, false, true, false); // Delete
            chosen = page.Query<Button>(className: "save-button-selected").ToList().Single();
            Assert.That(chosen.text, Is.EqualTo("Delete"));
            page.Hide(); // no list read after the test's folder is gone
        }

        [Test]
        public void TheTitleScreenAndTheSaveSphereHaveNoNoteAction()
        {
            foreach (bool saving in new[] { false, true })
            {
                var page = new AnywhereLoadView();
                page.Present(new[] { Noted }, menu: false, saving: saving);
                page.SetPlace("", "", true, "");
                Assert.That(page.ButtonState(7).Shown, Is.False, "Note is the Esc menu's, as Rename is");
                Assert.That(page.ButtonState(2).Shown, Is.False, "as Rename");
                page.PressForTest(7);
                Assert.That(page.Confirming, Is.False);
            }
        }
    }
}
