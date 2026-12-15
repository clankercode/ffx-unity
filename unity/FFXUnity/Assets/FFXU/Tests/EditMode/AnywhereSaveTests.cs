using System;
using System.Collections.Generic;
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

        // Lane B420 (save-party-all): the party comes from the save body. The PC header's bytes +5..+0xc are the
        // game menu's player list when MenuSave_PackSave ran (menu memory, then the front line over +5..+7): a save
        // packed while that list held three has the front line and 0xff (the owner's build 198 report: a late save
        // showed Auron, Rikku and Wakka only). In the body: +0x3d58 g_SaveInParty (3), +0x3d5b g_SaveOutParty (17),
        // ply_save[i] +0x2c bit 4 = MsGetSavePlyJoined.
        private const int FrontLine = 0x40 + 0x3d58, Reserve = 0x40 + 0x3d5b, Ply = 0x40 + 0x55cc;
        private const byte None = 0xff;

        /// <summary>A save whose party slots and join flags are given; each member's HP is id + 1 and S.Lv 20 + id.</summary>
        private static byte[] PartySave(byte[] header, byte[] front, byte[] reserve, byte[] inPartyNow, byte[] joined)
        {
            var bytes = new byte[SaveLibrary.SaveSize];
            for (int i = 5; i < 12; ++i) bytes[i] = None;
            Array.Copy(header, 0, bytes, 5, header.Length);
            for (int i = 0; i < 3; ++i) bytes[FrontLine + i] = None;
            for (int i = 0; i < 17; ++i) bytes[Reserve + i] = None;
            Array.Copy(front, 0, bytes, FrontLine, front.Length);
            Array.Copy(reserve, 0, bytes, Reserve, reserve.Length);
            for (int id = 0; id < 18; id++)
            {
                int flags = Array.IndexOf(inPartyNow, (byte)id) >= 0 ? 0x11 : 0;
                if (flags == 0 && Array.IndexOf(joined, (byte)id) >= 0) flags = 0x10;
                bytes[Ply + id * 0x94 + 0x2c] = (byte)flags;
                bytes[Ply + id * 0x94 + 0x1c] = (byte)(id + 1);
                bytes[Ply + id * 0x94 + 0x3b] = (byte)(20 + id);
            }
            return bytes;
        }

        private static int[] Ids(List<SavedPartyMember> party) => party.ConvertAll(member => member.Id).ToArray();

        private static bool[] Lines(List<SavedPartyMember> party) => party.ConvertAll(member => member.FrontLine).ToArray();

        private static List<SavedPartyMember> ReadPartyOf(byte[] bytes)
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-party-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                return library.ReadParty(library.Save(bytes, "{}", null, "Party", true));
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
                for (int i = 0; i < 3; ++i) bytes[FrontLine + i] = 0xff;
                for (int i = 0; i < 17; ++i) bytes[Reserve + i] = 0xff;
                bytes[FrontLine] = 2;
                const int member = 0x40 + 0x55cc + 2 * 0x94;
                bytes[member + 0x2c] = 0x11;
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
        public void ReadPartyListsTheWholePartyWhenTheHeaderHoldsTheFrontLineOnly()
        {
            // The owner's report: save 638 at Gagazet, header = the front line (Auron, Rikku, Wakka) and nothing else
            // (developer saves 82 and 109 have the same front line and reserve as this).
            byte[] all = { 0, 1, 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 };
            var party = ReadPartyOf(PartySave(
                header: new byte[] { 2, 6, 4 }, front: new byte[] { 2, 6, 4 }, reserve: new byte[] { 3, 1, 5, 0 },
                inPartyNow: all, joined: all));

            Assert.That(party, Has.Count.EqualTo(7), "everyone who joined");
            Assert.That(Ids(party), Is.EqualTo(new[] { 2, 6, 4, 3, 1, 5, 0 }), "front line, then the reserve as saved");
            Assert.That(Lines(party), Is.EqualTo(new[] { true, true, true, false, false, false, false }));
            Assert.That(party[6].Hp, Is.EqualTo(1u), "Tidus's own record");
            Assert.That(party[6].SphereLevels, Is.EqualTo(20));
        }

        [Test]
        public void ReadPartyOnAnEarlySaveListsOnlyThoseWhoJoined()
        {
            // Developer saves 1 (Besaid, Tidus alone), 9 (Valefor obtained) and 10 (Kilika): no one else is listed.
            byte[] tide = { 0 }, tideWakka = { 0, 4, 8 }, kilika = { 0, 1, 4, 5, 8 };

            var alone = ReadPartyOf(PartySave(new byte[] { 0 }, new byte[] { 0 }, Array.Empty<byte>(), tide, tide));
            Assert.That(Ids(alone), Is.EqualTo(new[] { 0 }));

            var two = ReadPartyOf(PartySave(new byte[] { 0, 4 }, new byte[] { 0, 4 }, Array.Empty<byte>(), tideWakka, tideWakka));
            Assert.That(Ids(two), Is.EqualTo(new[] { 0, 4 }), "Valefor has both flags and is not a party member");
            Assert.That(Lines(two), Is.EqualTo(new[] { true, true }));

            var four = ReadPartyOf(PartySave(new byte[] { 0, 4, 5, 1 }, new byte[] { 0, 4, 5 }, new byte[] { 1 }, kilika, kilika));
            Assert.That(Ids(four), Is.EqualTo(new[] { 0, 4, 5, 1 }));
            Assert.That(Lines(four), Is.EqualTo(new[] { true, true, true, false }));
        }

        [Test]
        public void ReadPartyListsJoinedMembersWhoAreAwayAfterTheReserveAndNoAeons()
        {
            // Developer saves 26-29 (Operation Mi'ihen): Yuna and Wakka have joined but are away (flag 0x10 only).
            byte[] joined = { 0, 1, 3, 4, 5, 8, 9 }, present = { 0, 3, 5, 8, 9 };
            var miIhen = ReadPartyOf(PartySave(new byte[] { 5, 0, 3 }, new byte[] { 5, 0, 3 }, Array.Empty<byte>(), present, joined));
            Assert.That(Ids(miIhen), Is.EqualTo(new[] { 5, 0, 3, 1, 4 }), "front line, then the away members in id order");

            // Developer save 44: Seymour (a guest) has the joined flag and is in neither slot list.
            byte[] seymour = { 0, 1, 2, 3, 4, 5, 7, 8, 9, 10 };
            var guest = ReadPartyOf(PartySave(new byte[] { 2, 0, 1, 3, 4, 5 }, new byte[] { 2, 0, 1 }, new byte[] { 3, 4, 5 }, seymour, seymour));
            Assert.That(Ids(guest), Is.EqualTo(new[] { 2, 0, 1, 3, 4, 5 }), "Seymour alone by his flag is not a party member");

            // Seymour in the front line is shown, as the save has him (Tidus is away and still listed after the reserve).
            var withGuest = ReadPartyOf(PartySave(new byte[] { 2, 7, 1, 3, 4, 5 }, new byte[] { 2, 7, 1 }, new byte[] { 3, 4, 5 }, seymour, seymour));
            Assert.That(Ids(withGuest), Is.EqualTo(new[] { 2, 7, 1, 3, 4, 5, 0 }));
        }

        [Test]
        public void ReadPartySkipsRepeatedAndUnknownSlotsAndKeepsAShortFrontLine()
        {
            byte[] first = { 0, 1, 3 };
            // a member twice (front and reserve), an empty slot in the middle, and an aeon id in the reserve
            var messy = ReadPartyOf(PartySave(new byte[] { 0, 1, 0 }, new byte[] { 0, None, 1 }, new byte[] { 3, 3, 8, 1 }, first, first));
            Assert.That(Ids(messy), Is.EqualTo(new[] { 0, 1, 3 }));
            Assert.That(Lines(messy), Is.EqualTo(new[] { true, true, false }), "Yuna is in the front line after the empty slot");

            // Tidus alone (developer saves 62 and 73 have a front line of one): nothing else, whatever the flags of aeons
            byte[] aeons = { 0, 8, 9, 10, 11, 12 };
            var single = ReadPartyOf(PartySave(new byte[] { 0 }, new byte[] { 0, None, None }, Array.Empty<byte>(), aeons, aeons));
            Assert.That(Ids(single), Is.EqualTo(new[] { 0 }));
            Assert.That(single[0].FrontLine, Is.True);
        }

        [Test]
        public void ReadPartyRejectsCorruptShortUnjoinedAndAeonEntriesAndReadsOldSaveSize()
        {
            // All-zero save (front/reserve bytes are 0 = Tidus, but ply_save flags are 0): nobody joined, no phantom Tidus.
            Assert.That(SaveLibrary.ReadParty(new byte[SaveLibrary.SaveSize]), Is.Empty, "zeroed save has no joined party");

            // All-0xff corrupt save (flags byte has unused high bits 0xe0 set): never lists junk.
            var allFf = new byte[SaveLibrary.SaveSize];
            Array.Fill(allFf, (byte)0xff);
            Assert.That(SaveLibrary.ReadParty(allFf), Is.Empty, "0xff-filled corrupt save lists nobody");

            // Short / truncated byte spans: empty without throwing.
            Assert.That(SaveLibrary.ReadParty(ReadOnlySpan<byte>.Empty), Is.Empty);
            Assert.That(SaveLibrary.ReadParty(new byte[64]), Is.Empty);
            Assert.That(SaveLibrary.ReadParty(new byte[SaveLibrary.MinPartySaveSize - 1]), Is.Empty);

            // PS2 / developer save length (0x64f8, without PC's 0x408-byte tail): reads the full party cleanly.
            byte[] all7 = { 0, 1, 2, 3, 4, 5, 6 };
            var fullPc = PartySave(new byte[] { 1, 2, 6 }, new byte[] { 1, 2, 6 }, new byte[] { 3, 0, 4, 5 }, all7, all7);
            var ps2Sized = new byte[0x64f8];
            Array.Copy(fullPc, ps2Sized, ps2Sized.Length);
            var fromPs2 = SaveLibrary.ReadParty(ps2Sized);
            Assert.That(Ids(fromPs2), Is.EqualTo(new[] { 1, 2, 6, 3, 0, 4, 5 }));
            Assert.That(Lines(fromPs2), Is.EqualTo(new[] { true, true, true, false, false, false, false }));

            // Unjoined characters in front/reserve slots, aeons in both front and reserve, and garbage IDs (>=18) are skipped.
            var unjoinedAndAeons = PartySave(
                header: new byte[] { 0, 1, 2 },
                front: new byte[] { 0, 8, 2 },        // Tidus joined, Valefor aeon (8), Auron NOT joined
                reserve: new byte[] { 9, 17, 18, 99, 254, 4, 5 }, // aeons + junk + Wakka joined + Lulu NOT joined
                inPartyNow: new byte[] { 0, 4, 8, 9, 17 },
                joined: new byte[] { 0, 4, 8, 9, 17 });
            var filtered = SaveLibrary.ReadParty(unjoinedAndAeons);
            Assert.That(Ids(filtered), Is.EqualTo(new[] { 0, 4 }), "only joined party members 0..7 are listed; unjoined and aeons skipped");
            Assert.That(Lines(filtered), Is.EqualTo(new[] { true, false }));

            // Corrupt language byte (255) and a 20-byte name without a NUL terminator never throw.
            var weirdName = PartySave(new byte[] { 0 }, new byte[] { 0 }, Array.Empty<byte>(), new byte[] { 0 }, new byte[] { 0 });
            weirdName[0xc] = 255;
            for (int i = 0; i < 20; i++) weirdName[0x40 + 0x634c + i] = (byte)(0x30 + i);
            var one = SaveLibrary.ReadParty(weirdName);
            Assert.That(one, Has.Count.EqualTo(1));
            Assert.That(one[0].Language, Is.EqualTo(255));
            Assert.That(one[0].Name, Has.Length.EqualTo(20));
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
