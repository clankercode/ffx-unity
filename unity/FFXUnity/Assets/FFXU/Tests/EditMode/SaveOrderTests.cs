using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B187 (the owner, 2026-12-10): the Anywhere tab lists every save newest first, quick saves and
    /// numbered saves mixed by time; and a numbered save (a sphere) can go to either book after any load.</summary>
    public sealed class SaveOrderTests
    {
        private string _root = "";
        private string Anywhere => Path.Combine(_root, "anywhere");
        private string Classic => Path.Combine(_root, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-order-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Anywhere);
            Directory.CreateDirectory(Classic);
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        // in the past, so a real save made now is always newer
        private static DateTime At(int minute) => new DateTime(2020, 1, 2, 0, minute, 0, DateTimeKind.Utc);
        private static long Ticks(int minute) => At(minute).Ticks;

        private static SaveEntry QuickAt(int minute, long sequence) => new SaveEntry
        {
            id = sequence.ToString("x32", CultureInfo.InvariantCulture), label = SaveLibrary.QuickLabel, sequence = sequence,
            saved = At(minute).ToString("O", CultureInfo.InvariantCulture),
        };

        private static string[] Names(IReadOnlyList<SaveEntry> quick, IReadOnlyList<(int Slot, long Ticks)> slots) =>
            SaveRules.NewestFirst(quick, slots).Select(r => r < 0 ? quick[~r].ShortName : "Save " + slots[r].Slot).ToArray();

        [Test]
        public void QuickAndNumberedSavesMixNewestFirst()
        {
            // the owner's case: Q-63/Q-64 made before Save 16, which was written five minutes ago
            var quick = new[] { QuickAt(30, 64), QuickAt(20, 63), QuickAt(50, 65) };
            var slots = new[] { (16, Ticks(40)), (0, Ticks(45)), (2, Ticks(10)) };
            Assert.That(Names(quick, slots), Is.EqualTo(new[] { "Q-65", "Save 0", "Save 16", "Q-64", "Q-63", "Save 2" }));
        }

        [Test]
        public void TiesAreStableWhateverTheInputOrder()
        {
            var a = QuickAt(10, 3);
            var b = QuickAt(10, 4);
            var slots = new[] { (5, Ticks(10)), (7, Ticks(10)) };
            var expected = new[] { "Q-4", "Q-3", "Save 7", "Save 5" };
            Assert.That(Names(new[] { a, b }, slots), Is.EqualTo(expected), "quick saves first, then by number, higher first");
            Assert.That(Names(new[] { b, a }, slots.Reverse().ToArray()), Is.EqualTo(expected), "the same for any input order");
        }

        [Test]
        public void AnUnreadableTimeGoesLast()
        {
            var bad = new SaveEntry { id = new string('a', 32), label = SaveLibrary.QuickLabel, sequence = 9, saved = "?" };
            var missing = new SaveEntry { id = new string('b', 32), label = SaveLibrary.QuickLabel, sequence = 10, saved = null };
            Assert.That(SaveLibrary.SavedTicks(null), Is.EqualTo(0));
            Assert.That(Names(new[] { bad, missing, QuickAt(1, 2) }, new[] { (1, 0L), (3, Ticks(2)) }),
                Is.EqualTo(new[] { "Save 3", "Q-2", "Q-10", "Q-9", "Save 1" }));
        }

        [Test]
        public void SavedTicksHandlesUtcOffsetAndUnspecifiedWithoutLocalShift()
        {
            var utc = new SaveEntry { saved = "2020-01-02T00:30:00.0000000Z" };
            var offset = new SaveEntry { saved = "2020-01-02T11:30:00.0000000+11:00" };
            var unspecified = new SaveEntry { saved = "2020-01-02T00:30:00.0000000" };
            Assert.That(SaveLibrary.SavedTicks(utc), Is.EqualTo(Ticks(30)));
            Assert.That(SaveLibrary.SavedTicks(offset), Is.EqualTo(Ticks(30)));
            Assert.That(SaveLibrary.SavedTicks(unspecified), Is.EqualTo(Ticks(30)));
        }

        [Test]
        public void TheLibraryGivesEachSlotItsWriteTime()
        {
            var library = new SaveLibrary(_root);
            foreach (var (slot, minute) in new[] { (1, 5), (2, 40), (0, 20) })
            {
                string path = Path.Combine(Anywhere, $"ffx_{slot:D3}");
                File.WriteAllBytes(path, TestSaves.Good(slot + 1));
                File.SetLastWriteTimeUtc(path, At(minute));
            }
            var timed = library.IndexSlotsNewestFirstTimed(false);
            Assert.That(timed.Select(t => t.Slot), Is.EqualTo(new[] { 2, 0, 1 }));
            Assert.That(timed.Select(t => t.Ticks), Is.EqualTo(new[] { Ticks(40), Ticks(20), Ticks(5) }));
            Assert.That(library.IndexSlotsNewestFirst(false), Is.EqualTo(new[] { 2, 0, 1 }));

            // a real quick save written now is newer than all of them, and its time reads back
            var quick = library.Save(TestSaves.Good(7), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(SaveLibrary.SavedTicks(quick), Is.GreaterThan(Ticks(40)));
            var rows = SaveRules.NewestFirst(library.ReadManagedEntries(), timed);
            Assert.That(rows[0], Is.EqualTo(~0), "the quick save just made is on top");
        }

        [Test]
        public void ThePageListsTheBookInOneOrder()
        {
            var page = new AnywhereLoadView();
            var quick = QuickAt(30, 1);
            var slot = new SaveEntry { id = "4", label = "Save 4", Stock = true, saved = At(40).ToString("O", CultureInfo.InvariantCulture) };
            // Present keeps a fixture's order (rows are given already sorted)
            page.Present(new[] { slot, quick });
            Assert.That(page.Selected, Is.SameAs(slot));
            page.Navigate(false, true, false, false, false);
            Assert.That(page.Selected, Is.SameAs(quick));
        }

        // ---- every save kind after every load ----

        // anywhereActive: the book the last load (title, Anywhere, quick, load-anywhere in battle) left the game in
        [TestCase(false, null, true, TestName = "Title or Classic load, F12 save: Classic")]
        [TestCase(true, null, false, TestName = "Anywhere or quick load, F12 save: Anywhere")]
        [TestCase(true, true, true, TestName = "Anywhere load, sphere save on the Classic tab: Classic")]
        [TestCase(false, false, false, TestName = "Classic load, sphere save on the Anywhere tab: Anywhere")]
        [TestCase(true, false, false, TestName = "Anywhere load, sphere save on the Anywhere tab: Anywhere")]
        [TestCase(false, true, true, TestName = "Classic load, sphere save on the Classic tab: Classic")]
        public void ANumberedSaveGoesToTheChosenBook(bool anywhereActive, bool? chosenClassic, bool classic)
        {
            Assert.That(SaveRules.NumberedSaveClassic(anywhereActive, chosenClassic), Is.EqualTo(classic));
        }

        [Test]
        public void TheSaveScreenSwitchesBooksAfterAnAnywhereLoad()
        {
            File.WriteAllBytes(Path.Combine(Classic, "ffx_001"), TestSaves.Good(1));
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), TestSaves.Good(2));
            var library = new SaveLibrary(_root);
            var page = new AnywhereLoadView();
            // a sphere after an Anywhere load: the screen opens on the Anywhere book
            page.Open(library, classic: false, saving: true);
            Assert.That(page.ClassicBook, Is.False);
            Assert.That(page.TabsEnabled, Is.True);
            page.Navigate(false, false, true, true, false); // simultaneous Left+Right: no switch
            Assert.That(page.ClassicBook, Is.False);
            page.Navigate(false, false, false, true, false); // Right: the Classic tab
            Assert.That(page.ClassicBook, Is.True, "the save screen can switch to the Classic book");
            page.Navigate(false, false, true, false, false); // Left: back to Anywhere
            Assert.That(page.ClassicBook, Is.False);
            // tabs disable while an external save/load operation is running and re-enable once idle
            page.Operation(true, "Saving game…");
            Assert.That(page.TabsEnabled, Is.False);
            page.Navigate(false, false, false, true, false);
            Assert.That(page.ClassicBook, Is.False);
            page.Operation(false, "");
            Assert.That(page.TabsEnabled, Is.True);
        }

        [Test]
        public void CopyAutosaveFindsSlotZeroEvenWhenANumberedSaveIsNewer()
        {
            var save1 = new SaveEntry { id = "1", Stock = true, Classic = false };
            var auto = new SaveEntry { id = "0", Stock = true, Classic = false };
            var damaged = new SaveEntry { id = "0", Stock = true, Classic = false, Damaged = true };
            // Save 1 is newer than Autosave, so slot 0 sits at index 1, not index 0
            Assert.That(AnywhereLoadView.CanCopyAutosave(new[] { 1, 0 }, new Dictionary<int, SaveEntry> { [0] = save1, [1] = auto }), Is.True);
            Assert.That(AnywhereLoadView.CanCopyAutosave(new[] { 1, 0 }, new Dictionary<int, SaveEntry> { [0] = save1, [1] = damaged }), Is.False);
            Assert.That(AnywhereLoadView.CanCopyAutosave(new[] { 2, 1 }, new Dictionary<int, SaveEntry> { [0] = save1 }), Is.False);
            Assert.That(AnywhereLoadView.CanCopyAutosave(new[] { 1, 0 }, new Dictionary<int, SaveEntry> { [0] = save1 }), Is.True,
                "unfetched page containing slot 0 keeps Copy enabled until proven damaged");
        }

        [Test]
        public void ANumberedSaveWritesTheChosenBookEitherWay()
        {
            var library = new SaveLibrary(_root);
            // the same pack (made in an Anywhere session) written to each book: the library takes the book it is given
            library.WriteNumbered(true, null, TestSaves.Good(3));
            library.WriteNumbered(false, null, TestSaves.Good(4));
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_001")), Is.EqualTo(TestSaves.Good(3)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(TestSaves.Good(4)));
            // overwriting keeps the overwritten save's book, even if another tab was passed
            var classicSave = library.ReadSlotPage(true, new[] { 1 }, 0, 1)[0];
            var anywhereSave = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
            Assert.That(SaveRules.NumberedSaveClassic(true, chosen: false, overwriteClassic: classicSave.Classic), Is.True);
            Assert.That(SaveRules.NumberedSaveClassic(false, chosen: true, overwriteClassic: anywhereSave.Classic), Is.False);
            library.WriteNumbered(true, classicSave, TestSaves.Good(5));
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_001")), Is.EqualTo(TestSaves.Good(5)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(TestSaves.Good(4)), "overwriting Classic never touches Anywhere");
            Assert.Throws<IOException>(() => library.WriteNumbered(false, classicSave, TestSaves.Good(6)), "refuses to overwrite across books");
        }
    }
}
