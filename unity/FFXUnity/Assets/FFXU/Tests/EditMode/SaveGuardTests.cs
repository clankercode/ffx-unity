using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Runtime.Saves;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>The empty-save guard's file side (lane B14): restore from <c>.bak</c>, damaged slots, and FFXU's own
    /// writes through a temporary file and a rename.</summary>
    public sealed class SaveGuardTests
    {
        private string _root = "";
        private string Anywhere => Path.Combine(_root, "anywhere");
        private string Classic => Path.Combine(_root, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-guard-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Anywhere);
            Directory.CreateDirectory(Classic);
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        private static byte[] Save(int seed) => TestSaves.Good(seed);

        private static string[] Names(string directory) =>
            Directory.GetFileSystemEntries(directory).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        [TestCase(true, 0)]
        [TestCase(false, 0)]
        [TestCase(true, 100)]
        [TestCase(false, 26879)]
        public void AnEmptyOrShortSlotGetsItsBackupBack(bool classic, int length)
        {
            string book = classic ? Classic : Anywhere, other = classic ? Anywhere : Classic;
            File.WriteAllBytes(Path.Combine(book, "ffx_000"), new byte[length]);
            File.WriteAllBytes(Path.Combine(book, "ffx_000.bak"), Save(1));
            File.WriteAllBytes(Path.Combine(book, "ffx_003"), Save(2));
            File.WriteAllBytes(Path.Combine(other, "ffx_000"), Save(3));
            var library = new SaveLibrary(_root);

            Assert.That(library.Repair(), Is.Empty, "a slot written a moment ago may be a write in progress");
            Assert.That(new FileInfo(Path.Combine(book, "ffx_000")).Length, Is.EqualTo(length));

            var repairs = library.Repair(0);
            Assert.That(repairs, Has.Count.EqualTo(1));
            Assert.That(repairs[0].Classic, Is.EqualTo(classic));
            Assert.That(repairs[0].Slot, Is.EqualTo(0));
            Assert.That(repairs[0].Length, Is.EqualTo(length));
            Assert.That(repairs[0].Restored, Is.True);
            Assert.That(repairs[0].Describe(), Is.EqualTo(
                $"{(classic ? "Classic" : "Anywhere")} autosave was {(length == 0 ? "empty" : "cut short")}: its last good copy was restored."));
            Assert.That(File.ReadAllBytes(Path.Combine(book, "ffx_000")), Is.EqualTo(Save(1)));
            Assert.That(File.ReadAllBytes(Path.Combine(book, "ffx_000.bak")), Is.EqualTo(Save(1)), "the backup stays");
            Assert.That(File.ReadAllBytes(Path.Combine(book, "ffx_003")), Is.EqualTo(Save(2)));
            Assert.That(File.ReadAllBytes(Path.Combine(other, "ffx_000")), Is.EqualTo(Save(3)), "books never mix");
            Assert.That(Names(book), Is.EqualTo(new[] { "ffx_000", "ffx_000.bak", "ffx_003" }), "no temporary file is left");
            Assert.That(library.Repair(0), Is.Empty);

            var entry = library.ReadSlotPage(classic, new[] { 0 }, 0, 1)[0];
            Assert.That(entry.Damaged, Is.False);
            Assert.That(library.Load(entry), Is.EqualTo(Save(1)));
        }

        [Test]
        public void ASlotWithoutAUsableBackupIsListedAsDamagedAndNeverLoads()
        {
            File.WriteAllBytes(Path.Combine(Classic, "ffx_000"), Array.Empty<byte>());           // no backup at all
            File.WriteAllBytes(Path.Combine(Classic, "ffx_002"), new byte[12]);
            File.WriteAllBytes(Path.Combine(Classic, "ffx_002.bak"), new byte[SaveLibrary.SaveSize - 1]); // a short backup
            File.WriteAllBytes(Path.Combine(Classic, "ffx_004"), Save(4));
            var library = new SaveLibrary(_root);

            var repairs = library.Repair(0);
            Assert.That(repairs.Select(r => (r.Slot, r.Restored)), Is.EqualTo(new[] { (0, false), (2, false) }));
            Assert.That(repairs[0].Describe(), Is.EqualTo("Classic autosave is damaged (empty), and there is no backup of it."));
            Assert.That(repairs[1].Describe(), Is.EqualTo("Classic save 2 is damaged (cut short), and there is no backup of it."));
            Assert.That(SaveRepair.Describe(repairs), Is.EqualTo(repairs[0].Describe() + " " + repairs[1].Describe()));
            Assert.That(new FileInfo(Path.Combine(Classic, "ffx_000")).Length, Is.EqualTo(0), "nothing is invented");

            Assert.That(library.IndexSlots(true), Is.EqualTo(new[] { 0, 2, 4 }), "the damaged slots stay in the list");
            var page = library.ReadSlotPage(true, new[] { 0, 2, 4 }, 0, 3);
            Assert.That(page.Select(e => (e.Id, e.Damaged)), Is.EqualTo(new[] { ("0", true), ("2", true), ("4", false) }));
            Assert.That(page[0].Header, Is.Null);
            Assert.That(page[0].Label, Is.EqualTo("Autosave"));
            var listed = library.Read().FindAll(e => e.Stock && e.Classic);
            Assert.That(listed.Select(e => (e.Id, e.Damaged)), Is.EqualTo(new[] { ("0", true), ("2", true), ("4", false) }));
            var error = Assert.Throws<InvalidDataException>(() => library.Load(page[0]));
            Assert.That(error!.Message, Does.Contain("damaged"));
            Assert.Throws<InvalidDataException>(() => library.ReadParty(page[1]));
            Assert.Throws<InvalidDataException>(() => library.CopyAutosave(true), "a damaged autosave is not copied");
            Assert.That(library.IndexSlots(true), Is.EqualTo(new[] { 0, 2, 4 }), "and nothing was added");
        }

        [Test]
        public void BackupsAndTemporaryFilesAreNeverSlots()
        {
            foreach (var name in new[] { "ffx_001.bak", "ffx_001.bak.tmp", "ffx_007.bak", ".write-0123", ".restore-0123", ".copy-0123" })
                File.WriteAllBytes(Path.Combine(Anywhere, name), Save(1));
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), Save(2));
            var library = new SaveLibrary(_root);
            Assert.That(library.IndexSlots(false), Is.EqualTo(new[] { 1 }));
            Assert.That(library.IndexSlotsNewestFirst(false), Is.EqualTo(new[] { 1 }));
            Assert.That(library.Read().FindAll(e => e.Stock), Has.Count.EqualTo(1));
            Assert.That(library.Repair(0), Is.Empty);
        }

        /// <summary>
        /// The overwrite of a numbered save, stopped at every step (a stop of the process leaves exactly what is on
        /// the disk then): the slot always holds a whole save, the old one or the new one, and the old one is always
        /// somewhere a player gets it back from (the slot or its backup). Each step is one whole file or one rename:
        /// on Linux, Unity's Mono does <c>File.Replace(staged, target, null)</c> as a single <c>rename</c> (traced
        /// with strace, 2026-12-04: no unlink or second rename of the target).
        /// </summary>
        [Test]
        public void AnOverwriteStoppedAtAnyStepLeavesAWholeSave()
        {
            var library = new SaveLibrary(_root);
            library.WriteNumbered(false, null, Save(1), "first", new byte[] { 1 });
            var entry = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
            string slot = Path.Combine(Anywhere, "ffx_001"), backup = slot + ".bak";
            var steps = new List<string>();
            try
            {
                SaveLibrary.StepForTest = step =>
                {
                    steps.Add(step);
                    var now = File.ReadAllBytes(slot);
                    bool old = now.SequenceEqual(Save(1)), made = now.SequenceEqual(Save(2));
                    Assert.That(old || made, Is.True, $"at '{step}' the slot holds a whole save");
                    if (!made) return;
                    Assert.That(File.Exists(backup) && File.ReadAllBytes(backup).SequenceEqual(Save(1)), Is.True,
                        $"at '{step}' the old save is the backup once the new one is in the slot");
                };
                library.WriteNumbered(false, entry, Save(2), "second", new byte[] { 2 });
            }
            finally { SaveLibrary.StepForTest = null; }
            Assert.That(steps, Is.EqualTo(new[] { "staged", "sidecars staged", "published .json", "published .png",
                "backup staged", "backup kept", "committed" }));
            Assert.That(File.ReadAllBytes(slot), Is.EqualTo(Save(2)));
            Assert.That(File.ReadAllBytes(backup), Is.EqualTo(Save(1)));
        }

        /// <summary>A failure at any step (a full disk, a file taken) leaves the old save in its slot, with its own
        /// sidecars, and no temporary file.</summary>
        [TestCase("staged")]
        [TestCase("sidecars staged")]
        [TestCase("published .json")]
        [TestCase("published .png")]
        [TestCase("backup staged")]
        [TestCase("backup kept")]
        public void AnOverwriteThatFailsAtAnyStepKeepsTheOldSave(string failAt)
        {
            var library = new SaveLibrary(_root);
            library.WriteNumbered(false, null, Save(1), "first", new byte[] { 1 });
            var entry = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
            string slot = Path.Combine(Anywhere, "ffx_001");
            try
            {
                SaveLibrary.StepForTest = step => { if (step == failAt) throw new IOException("disk full"); };
                Assert.Throws<IOException>(() => library.WriteNumbered(false, entry, Save(2), "second", new byte[] { 2 }));
            }
            finally { SaveLibrary.StepForTest = null; }
            Assert.That(File.ReadAllBytes(slot), Is.EqualTo(Save(1)));
            Assert.That(File.ReadAllBytes(slot + ".png"), Is.EqualTo(new byte[] { 1 }), "its own picture");
            Assert.That(library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0].metadata, Is.EqualTo("first"), "its own details");
            Assert.That(Names(Anywhere).Where(n => n.StartsWith(".")), Is.Empty, "no temporary file is left");
        }

        [Test]
        public void ABackupTheGameWouldRefuseIsNotRestored()
        {
            var broken = Save(1); broken[0x200] ^= 0x40; // the right size, a failed check
            File.WriteAllBytes(Path.Combine(Classic, "ffx_001.bak"), broken);
            File.WriteAllBytes(Path.Combine(Classic, "ffx_001"), Array.Empty<byte>());
            var repairs = new SaveLibrary(_root).Repair(0);
            Assert.That(repairs.Select(r => (r.Slot, r.Restored)), Is.EqualTo(new[] { (1, false) }));
            Assert.That(new FileInfo(Path.Combine(Classic, "ffx_001")).Length, Is.EqualTo(0), "listed as damaged, never loaded");
        }

        [Test]
        public void AnOverwriteKeepsOnlyAGoodSaveAsTheBackup()
        {
            var library = new SaveLibrary(_root);
            library.WriteNumbered(false, null, Save(1));
            var entry = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
            library.WriteNumbered(false, entry, Save(2));
            var broken = Save(3); broken[0x300] ^= 1;
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), broken);
            library.WriteNumbered(false, entry, Save(4));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(Save(4)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001.bak")), Is.EqualTo(Save(1)),
                "a save that fails the check never replaces the good backup");
            Assert.That(Names(Anywhere), Is.EqualTo(new[] { "ffx_001", "ffx_001.bak" }), "no temporary file is left");
        }

        [Test]
        public void TemporaryFilesAStopLeftAreClearedOnceTheyAreOld()
        {
            string quick = Path.Combine(Anywhere, "quick");
            Directory.CreateDirectory(quick);
            var old = DateTime.UtcNow.AddMinutes(-5);
            foreach (var name in new[] { ".write-0123", ".copy-0123", ".restore-0123", ".backup-0123", ".edit-0123" })
            {
                File.WriteAllBytes(Path.Combine(Classic, name), Save(1));
                File.SetLastWriteTimeUtc(Path.Combine(Classic, name), old);
            }
            File.WriteAllBytes(Path.Combine(Classic, ".write-fresh"), Save(1)); // another run's write in progress
            Directory.CreateDirectory(Path.Combine(quick, ".write-0123"));
            Directory.SetLastWriteTimeUtc(Path.Combine(quick, ".write-0123"), old);
            File.WriteAllBytes(Path.Combine(Classic, "ffx_001"), Save(2));
            var library = new SaveLibrary(_root);
            Assert.That(library.Repair(0), Is.Empty);
            Assert.That(Names(Classic), Is.EqualTo(new[] { ".write-fresh", "ffx_001" }));
            library.Save(Save(3), "", null, SaveLibrary.QuickLabel, false);
            Assert.That(Directory.GetDirectories(quick).Select(Path.GetFileName).Where(n => n!.StartsWith(".")), Is.Empty);
        }

        [Test]
        public void ABackupThatIsALinkIsNotFollowed()
        {
            string outside = Path.Combine(_root, "outside");
            File.WriteAllBytes(outside, Save(5));
            string backup = Path.Combine(Anywhere, "ffx_001.bak");
            if (Path.DirectorySeparatorChar == '\\' || !Symlink(outside, backup)) Assert.Ignore("no symbolic links here");
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), Array.Empty<byte>());
            var repairs = new SaveLibrary(_root).Repair(0);
            Assert.That(repairs, Has.Count.EqualTo(1));
            Assert.That(repairs[0].Restored, Is.False);
            Assert.That(new FileInfo(Path.Combine(Anywhere, "ffx_001")).Length, Is.EqualTo(0));
        }

        private static bool Symlink(string target, string link)
        {
            try
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ln", $"-s \"{target}\" \"{link}\"") { UseShellExecute = false });
                process!.WaitForExit();
                return process.ExitCode == 0 && File.Exists(link);
            }
            catch (Exception) { return false; }
        }

        [Test]
        public void OverwritingASaveKeepsTheOldOneAsItsBackup()
        {
            var library = new SaveLibrary(_root);
            library.WriteNumbered(false, null, Save(1), "first");
            Assert.That(Names(Anywhere), Is.EqualTo(new[] { "ffx_001", "ffx_001.json" }), "a new save has no backup");
            var entry = library.ReadSlotPage(false, new[] { 1 }, 0, 1)[0];
            library.WriteNumbered(false, entry, Save(2), "second");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(Save(2)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001.bak")), Is.EqualTo(Save(1)));
            library.WriteNumbered(false, entry, Save(3), "third");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(Save(3)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001.bak")), Is.EqualTo(Save(2)));
            Assert.That(Names(Anywhere), Is.EqualTo(new[] { "ffx_001", "ffx_001.bak", "ffx_001.json" }), "no temporary file is left");

            // a slot left empty (the game's writer stopped): saving over it keeps the good backup, not the empty file
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), Array.Empty<byte>());
            library.WriteNumbered(false, entry, Save(4), "fourth");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(Save(4)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001.bak")), Is.EqualTo(Save(2)));
        }

        [Test]
        public void ANewSlotNeverInheritsABackupLeftUnderItsNumber()
        {
            // backups of saves that no longer exist
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001.bak"), Save(8));
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_002.bak"), Save(9));
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_000"), Save(1));
            var library = new SaveLibrary(_root);
            library.WriteNumbered(false, null, Save(2));
            Assert.That(library.CopyAutosave(false).Id, Is.EqualTo("2"));
            Assert.That(Names(Anywhere), Is.EqualTo(new[] { "ffx_000", "ffx_001", "ffx_002" }));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(Save(2)));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_002")), Is.EqualTo(Save(1)));
        }

        [Test]
        public void EveryWriteOfFfxusLeavesWholeFilesAndNoTemporaryOnes()
        {
            var library = new SaveLibrary(_root);
            var picture = new byte[] { 1, 2, 3 };
            var quick = library.Save(Save(1), "{\"map\":70}", picture, "Quick save", false);
            library.Keep(quick, "Kept");
            library.WriteNumbered(true, null, Save(2), "numbered", picture);
            File.WriteAllBytes(Path.Combine(Classic, "ffx_000"), Save(3));
            library.CopyAutosave(true);

            string quickRoot = Path.Combine(Anywhere, "quick");
            Assert.That(Names(quickRoot), Is.EqualTo(new[] { SaveLibrary.CounterFile, quick.Id }.OrderBy(n => n, StringComparer.Ordinal).ToArray()));
            Assert.That(Names(Path.Combine(quickRoot, quick.Id)), Is.EqualTo(new[] { "ffx_001", "preview.png", "save.json" }));
            Assert.That(File.ReadAllBytes(Path.Combine(quickRoot, quick.Id, "ffx_001")), Is.EqualTo(Save(1)));
            Assert.That(library.ReadManagedEntries().Single().Kept, Is.True);
            Assert.That(Names(Classic), Is.EqualTo(new[] { "ffx_000", "ffx_001", "ffx_001.json", "ffx_001.png", "ffx_002" }));
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_001")), Is.EqualTo(Save(2)));
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_002")), Is.EqualTo(Save(3)));

            // a temporary file left by a stop mid-write is not a save and does not block the next write
            File.WriteAllBytes(Path.Combine(Classic, ".write-" + Guid.NewGuid().ToString("N")), new byte[100]);
            Directory.CreateDirectory(Path.Combine(quickRoot, ".write-" + Guid.NewGuid().ToString("N")));
            Assert.That(library.IndexSlots(true), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(library.ReadManagedEntries(), Has.Count.EqualTo(1));
            library.WriteNumbered(true, null, Save(4));
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_003")), Is.EqualTo(Save(4)));
        }

        [Test]
        public void TheGamesOwnWritesAreParsedAndOnlyFailuresGetANotice()
        {
            var events = SaveController.ParseGuard(
                "[{\"book\":0,\"kind\":\"saved\",\"playSeconds\":754,\"slot\":0},{\"book\":1,\"kind\":\"kept\",\"playSeconds\":760,\"slot\":0},"
                + "{\"book\":0,\"kind\":\"failed\",\"playSeconds\":761,\"slot\":12}]");
            Assert.That(events.Select(e => (e.Classic, e.slot, e.kind, e.playSeconds)), Is.EqualTo(new[]
                { (true, 0, "saved", 754), (false, 0, "kept", 760), (true, 12, "failed", 761) }));
            Assert.That(SaveController.GuardNotice(events[0]), Is.Null);
            Assert.That(SaveController.GuardNotice(events[1]), Is.EqualTo("The game could not write the autosave. The previous one was kept."));
            Assert.That(SaveController.GuardNotice(events[2]), Is.EqualTo("The game could not write save 12, and there was no earlier copy to keep."));
            Assert.That(SaveController.ParseGuard("[]"), Is.Empty);
            Assert.That(SaveController.ParseGuard("not json"), Is.Empty);
        }
    }
}
