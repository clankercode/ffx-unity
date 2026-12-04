using System;
using System.IO;
using FFXU.Runtime.Saves;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class AnywhereSaveTests
    {
        [Test]
        public void NumberedIndexPagesOneThousandSavesAndReadsHeadersOnDemand()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-index-" + Guid.NewGuid().ToString("N"));
            try
            {
                var directory = Directory.CreateDirectory(Path.Combine(root, "anywhere")).FullName;
                var bytes = new byte[SaveLibrary.SaveSize];
                bytes[0x18] = 26;
                bytes[0x14] = 93;
                for (var n = 0; n < 1000; ++n) File.WriteAllBytes(Path.Combine(directory, $"ffx_{n:D3}"), bytes);
                var library = new SaveLibrary(root);
                var index = library.IndexSlots(false);
                Assert.That(index, Has.Count.EqualTo(1000));
                bytes[0x14] = 117;
                File.WriteAllBytes(Path.Combine(directory, "ffx_200"), bytes);
                var page = library.ReadSlotPage(false, index, 199, 3);
                Assert.That(page.ConvertAll(entry => entry.Id), Is.EqualTo(new[] { "199", "200", "201" }));
                Assert.That(page[1].Header!.Gil, Is.EqualTo(117));
                Assert.That(page[1].Header!.Place, Is.EqualTo(26));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void CopyAutosaveKeepsBytesAndSidecarInItsOwnBook()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-copy-" + Guid.NewGuid().ToString("N"));
            try
            {
                var anywhere = Directory.CreateDirectory(Path.Combine(root, "anywhere")).FullName;
                var classic = Directory.CreateDirectory(Path.Combine(root, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X")).FullName;
                var bytes = new byte[SaveLibrary.SaveSize];
                new Random(42).NextBytes(bytes);
                File.WriteAllBytes(Path.Combine(anywhere, "ffx_000"), bytes);
                File.WriteAllText(Path.Combine(anywhere, "ffx_000.json"), "{\"version\":1}");
                for (var n = 1; n <= 199; ++n) File.WriteAllBytes(Path.Combine(anywhere, $"ffx_{n:D3}"), bytes);
                File.WriteAllBytes(Path.Combine(classic, "ffx_000"), new byte[SaveLibrary.SaveSize]);
                var library = new SaveLibrary(root);
                var entry = library.CopyAutosave(false);
                Assert.That(entry.Id, Is.EqualTo("200"));
                Assert.That(entry.Classic, Is.False);
                Assert.That(library.Load(entry), Is.EqualTo(bytes));
                Assert.That(File.ReadAllText(Path.Combine(anywhere, "ffx_200.json")), Is.EqualTo("{\"version\":1}"));
                Assert.That(Directory.GetFiles(classic), Has.Length.EqualTo(1));
                Assert.That(File.ReadAllBytes(Path.Combine(anywhere, "ffx_000")), Is.EqualTo(bytes));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void SlotsListNewestFirstByWriteTime()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-order-" + Guid.NewGuid().ToString("N"));
            try
            {
                var directory = Directory.CreateDirectory(Path.Combine(root, "anywhere")).FullName;
                var bytes = new byte[SaveLibrary.SaveSize];
                // Slot 3 is the newest, then the autosave, then 1; 2 and 5 share a time (the higher slot first).
                var minutes = new[] { (0, 40), (1, 10), (2, 20), (3, 50), (5, 20) };
                foreach (var (slot, minute) in minutes)
                {
                    var path = Path.Combine(directory, $"ffx_{slot:D3}");
                    File.WriteAllBytes(path, bytes);
                    File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 4, 4, minute, 0, DateTimeKind.Utc));
                }
                var library = new SaveLibrary(root);
                Assert.That(library.IndexSlotsNewestFirst(false), Is.EqualTo(new[] { 3, 0, 5, 2, 1 }));
                Assert.That(library.IndexSlots(false), Is.EqualTo(new[] { 0, 1, 2, 3, 5 }), "the plain index keeps slot order");
                Assert.That(new SaveLibrary(Path.Combine(root, "none")).IndexSlotsNewestFirst(true), Is.Empty);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void NewNumberedSavePublishesIntoAnEmptyBook()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-new-slot-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                var data = new byte[SaveLibrary.SaveSize];
                library.WriteNumbered(true, null, data, "new");
                var entry = library.ReadSlotPage(true, new[] { 1 }, 0, 1)[0];
                Assert.That(entry.metadata, Is.EqualTo("new"));
                Assert.That(library.Load(entry), Is.EqualTo(data));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void OverwriteReplacesSidecarsOrRemovesAbsentOnes(bool withMetadata, bool withPicture)
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-overwrite-" + Guid.NewGuid().ToString("N"));
            try
            {
                var directory = Directory.CreateDirectory(Path.Combine(root, "anywhere")).FullName;
                var slot = Path.Combine(directory, "ffx_001");
                var original = TestSaves.Good(7);
                File.WriteAllBytes(slot, original);
                File.WriteAllText(slot + ".json", "{\"version\":1,\"metadata\":\"old\"}");
                File.WriteAllBytes(slot + ".png", new byte[] { 1, 2, 3 });
                var library = new SaveLibrary(root);
                var entry = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
                var replacement = new byte[SaveLibrary.SaveSize];
                replacement[0x14] = 42;
                var picture = new byte[] { 4, 5, 6 };
                library.WriteNumbered(false, entry, replacement, withMetadata ? "new" : null,
                    withPicture ? picture : null);

                Assert.That(File.ReadAllBytes(slot), Is.EqualTo(replacement));
                Assert.That(File.Exists(slot + ".json"), Is.EqualTo(withMetadata));
                Assert.That(File.Exists(slot + ".png"), Is.EqualTo(withPicture));
                var updated = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
                Assert.That(updated.metadata, Is.EqualTo(withMetadata ? "new" : ""));
                if (withPicture) Assert.That(File.ReadAllBytes(updated.Thumbnail), Is.EqualTo(picture));
                else Assert.That(updated.Thumbnail, Is.Empty);
                // the save that was overwritten stays beside the slot as its backup (the empty-save guard)
                Assert.That(File.ReadAllBytes(slot + ".bak"), Is.EqualTo(original));
                Assert.That(Directory.GetFileSystemEntries(directory),
                    Has.Length.EqualTo(2 + (withMetadata ? 1 : 0) + (withPicture ? 1 : 0)));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void SelectedSaveReadsPartyStatsFromItsOwnGameRecord()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-details-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                var bytes = new byte[SaveLibrary.SaveSize];
                for (int i = 5; i < 12; ++i) bytes[i] = 0xff;
                bytes[5] = 2;
                const int member = 0x40 + 0x55cc + 2 * 0x94;
                bytes[member + 0x1c] = 0x34; bytes[member + 0x1d] = 0x12;
                bytes[member + 0x24] = 0x45; bytes[member + 0x25] = 0x23;
                bytes[member + 0x3b] = 12;
                var entry = library.Save(bytes, "{}", null, "Party", true);
                var party = library.ReadParty(entry);
                Assert.That(party, Has.Count.EqualTo(1));
                Assert.That(party[0].Id, Is.EqualTo(2));
                Assert.That(party[0].Hp, Is.EqualTo(0x1234));
                Assert.That(party[0].MaxHp, Is.EqualTo(0x2345));
                Assert.That(party[0].SphereLevels, Is.EqualTo(12));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void QuickRotationLeavesTenAndDoesNotRemoveKeptSaves()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-saves-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                var game = new byte[0x6900];
                var one = library.Save(game, "{\"map\":70}", null, "Besaid", true);
                for (var i = 0; i < 11; ++i)
                    library.Save(game, "{\"map\":70}", null, "Quick " + i, false);
                var entries = library.Read();
                Assert.That(entries, Has.Count.EqualTo(11));
                Assert.That(entries.Exists(e => e.Id == one.Id && e.Kept), Is.True);
                Assert.That(entries.Exists(e => e.Label == "Quick 0"), Is.False);
                Assert.That(entries.Exists(e => e.Label == "Quick 10"), Is.True);
                Assert.Throws<InvalidDataException>(() => library.Save(new byte[1], "{}", null, "Broken", false));
                Assert.That(library.Read(), Has.Count.EqualTo(11));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
