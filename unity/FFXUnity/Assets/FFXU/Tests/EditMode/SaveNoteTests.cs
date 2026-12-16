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
    }
}
