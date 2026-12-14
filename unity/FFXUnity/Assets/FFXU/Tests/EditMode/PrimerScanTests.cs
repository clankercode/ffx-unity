// FFXU (lane B365, primer-scan): the 26 primer bits in a save file, and the scan of every save FFXU can see.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Runtime.Saves;
using FFXU.Tests.EditMode;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PrimerScanTests
    {
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-primer-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        /// <summary>A good save (its check word right) whose primer word is <paramref name="bits"/>.</summary>
        private static byte[] Save(int seed, uint bits)
        {
            byte[] bytes = TestSaves.Good(seed);
            for (int i = 0; i < 4; i++) bytes[Primers.Offset + i] = (byte)(bits >> (8 * i));
            Stamp(bytes);
            return bytes;
        }

        /// <summary>The game's check word (<c>TkCRC</c> over the data block) written into the header and the block.</summary>
        private static void Stamp(byte[] bytes)
        {
            const int word = 0x64f4;
            Array.Clear(bytes, word, 4);
            ushort crc = SaveLibrary.Crc(bytes, 0x40, 0x64b8);
            bytes[0x1a] = (byte)crc; bytes[0x1b] = (byte)(crc >> 8);
            bytes[word] = (byte)crc; bytes[word + 1] = (byte)(crc >> 8);
        }

        private string Anywhere(int slot, uint bits, int seed = 1)
        {
            string dir = Path.Combine(_dir, "anywhere");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ffx_" + slot.ToString("D3", CultureInfo.InvariantCulture));
            File.WriteAllBytes(file, Save(seed, bits));
            return file;
        }

        private string Classic(int slot, uint bits, int seed = 1)
        {
            string dir = Path.Combine(_dir, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ffx_" + slot.ToString("D3", CultureInfo.InvariantCulture));
            File.WriteAllBytes(file, Save(seed, bits));
            return file;
        }

        private void Quick(uint bits, long sequence, int seed = 1)
        {
            string dir = Path.Combine(_dir, "anywhere", "quick", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "ffx_001"), Save(seed, bits));
            var entry = new SaveEntry
            {
                version = 1, id = Path.GetFileName(dir), label = SaveLibrary.QuickLabel,
                saved = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), sequence = sequence,
            };
            File.WriteAllText(Path.Combine(dir, "save.json"), JsonUtility.ToJson(entry));
        }

        private static int IndexOf(PrimerScanResult result, string book, int slot)
        {
            for (int i = 0; i < result.Saves.Count; i++)
                if (result.Saves[i].Book == book && result.Saves[i].Slot == slot) return i;
            return -1;
        }

        // ---- the bits ------------------------------------------------------------------------------------------------

        [Test]
        public void PrimerBitsDecodeNoneSomeAndAll()
        {
            Assert.That(Primers.Offset, Is.EqualTo(0x3d50));
            Assert.That(Primers.All, Is.EqualTo(0x03ff_ffffu));
            Assert.That(Primers.Letters, Is.EqualTo(26));

            Assert.That(Primers.Decode(Save(1, 0)), Is.EqualTo(0u), "none");
            Assert.That(Primers.Count(0), Is.EqualTo(0));
            Assert.That(Primers.Decode(Save(2, 0x0000_0005)), Is.EqualTo(5u), "some: primers I and III");
            Assert.That(Primers.Count(5), Is.EqualTo(2));
            Assert.That(Primers.Decode(Save(3, Primers.All)), Is.EqualTo(Primers.All), "all");
            Assert.That(Primers.Count(Primers.All), Is.EqualTo(26));

            // little endian, where the word is
            Assert.That(Primers.Decode(new byte[] { 0x01, 0x00, 0x00, 0x00 }, 0), Is.EqualTo(1u));
            Assert.That(Primers.Decode(new byte[] { 0x05, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00 }, 4), Is.EqualTo(1u), "where the word is");
            // only the 26 letter bits are primers
            Assert.That(Primers.Decode(Save(4, 0xffff_ffff)), Is.EqualTo(Primers.All));
            Assert.That(Primers.Count(0xfc00_0000), Is.EqualTo(0));
            Assert.That(() => Primers.Decode(new byte[3], 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => Primers.Decode(new byte[8], 5), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void PrimerNumeralsRunIToXXVI()
        {
            Assert.That(Primers.Numeral(1), Is.EqualTo("I"));
            Assert.That(Primers.Numeral(4), Is.EqualTo("IV"));
            Assert.That(Primers.Numeral(8), Is.EqualTo("VIII"));
            Assert.That(Primers.Numeral(9), Is.EqualTo("IX"));
            Assert.That(Primers.Numeral(14), Is.EqualTo("XIV"));
            Assert.That(Primers.Numeral(19), Is.EqualTo("XIX"));
            Assert.That(Primers.Numeral(20), Is.EqualTo("XX"));
            Assert.That(Primers.Numeral(21), Is.EqualTo("XXI"));
            Assert.That(Primers.Numeral(26), Is.EqualTo("XXVI"));
            Assert.That(Primers.Numeral(27), Is.EqualTo("27"));
            Assert.That(Primers.Numeral(0), Is.EqualTo("0"));
        }

        // ---- the scan -----------------------------------------------------------------------------------------------

        [Test]
        public void PrimerScanUnionsBothBooksTheAutosavesAndTheQuickSavesWhateverTheSlotNumber()
        {
            Anywhere(200, 0x0000_007f);        // primers I..VII: beyond the game's own list (slots 1..199)
            Anywhere(250, 0x01ff_ffff);       // I..XXV
            Anywhere(1000, 0x0000_0001);
            Anywhere(0, 0x0180_0000);         // the Anywhere autosave: XXIV, XXV
            Classic(472, 0x0000_0007);        // a Classic book slot beyond 199 too
            Classic(3, 0x8000_0000);          // no letter (only bits outside the 26)
            Classic(0, 0x0200_0000);          // the Classic autosave: XXVI
            Quick(0x0000_0018, 7);            // Q-7: IV, V
            File.WriteAllBytes(Path.Combine(_dir, "anywhere", "ffx_300"), new byte[100]);   // cut short: not a save
            File.WriteAllBytes(Path.Combine(_dir, "anywhere", "notes.txt"), new byte[10]);

            var result = new PrimerScanner(new SaveLibrary(_dir)).Scan();

            Assert.That(result.Error, Is.Null);
            Assert.That(result.Scanned, Is.EqualTo(8), "both books' slots whatever their number, both autosaves, the quick saves");
            Assert.That(result.Union, Is.EqualTo(Primers.All), "the 26 letters are all in the saves together");
            Assert.That(result.UnionCount, Is.EqualTo(26));
            Assert.That(result.Missing, Is.EqualTo(0));
            Assert.That(result.BytesRead, Is.EqualTo((long)SaveLibrary.SaveSize * 8), "each save read once, whole, for its check word; nothing else read");

            string[] listed = result.Saves.Select(s => s.Book + ":" + s.Slot).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            Assert.That(listed, Is.EqualTo(new[] { "Anywhere:0", "Anywhere:1000", "Anywhere:200", "Anywhere:250", "Classic:0", "Classic:3", "Classic:472", "Quick:-1" }.OrderBy(s => s, StringComparer.Ordinal).ToArray()));
            Assert.That(result.Saves[IndexOf(result, "Anywhere", 250)].Bits, Is.EqualTo(0x01ff_ffffu));
            Assert.That(result.Saves[IndexOf(result, "Anywhere", 250)].Count, Is.EqualTo(25));
            Assert.That(result.Saves[IndexOf(result, "Anywhere", 1000)].Name, Is.EqualTo("Save 1000"));
            Assert.That(result.Saves[IndexOf(result, "Anywhere", 200)].Name, Is.EqualTo("Save 200"));
            Assert.That(result.Saves[IndexOf(result, "Classic", 472)].Name, Is.EqualTo("Save 472"));
            Assert.That(result.Saves[IndexOf(result, "Classic", 3)].Bits, Is.EqualTo(0u));
            Assert.That(result.Saves[IndexOf(result, "Classic", 0)].Name, Is.EqualTo("Autosave"));
            Assert.That(result.Saves[IndexOf(result, "Anywhere", 0)].Bits, Is.EqualTo(0x0180_0000u));
            Assert.That(result.Saves[IndexOf(result, "Quick", -1)].Name, Is.EqualTo("Q-7"));
            Assert.That(result.Saves[IndexOf(result, "Quick", -1)].Bits, Is.EqualTo(0x18u));

            // the save that holds the most, and which saves hold each primer
            Assert.That(result.Best.Length, Is.EqualTo(1));
            Assert.That(result.Saves[result.Best[0]].Slot, Is.EqualTo(250));
            Assert.That(result.Holders.Length, Is.EqualTo(26));
            string[] primerOne = result.Holders[0].Select(i => result.Saves[i].Book + ":" + result.Saves[i].Slot).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            Assert.That(primerOne, Is.EqualTo(new[] { "Anywhere:1000", "Anywhere:200", "Anywhere:250", "Classic:472" }));
            Assert.That(result.Holders[25].Select(i => result.Saves[i].Book + ":" + result.Saves[i].Slot), Is.EqualTo(new[] { "Classic:0" }));
            Assert.That(result.Holders[25].Select(i => result.Saves[i].Name), Is.EqualTo(new[] { "Autosave" }));
            Assert.That(result.Holders[3].Select(i => result.Saves[i].Book + ":" + result.Saves[i].Slot).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                Is.EqualTo(new[] { "Anywhere:200", "Anywhere:250", "Quick:-1" }.OrderBy(s => s, StringComparer.Ordinal).ToArray()), "primer IV: the two Anywhere slots and the quick save");
        }

        [Test]
        public void PrimerScanOfSavesWithAFewPrimersLeavesTheRestMissing()
        {
            var result = new PrimerScanner(new SaveLibrary(_dir)).Scan();
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Scanned, Is.EqualTo(0));
            Assert.That(result.Union, Is.EqualTo(0u));
            Assert.That(result.Best, Is.Empty);
            Assert.That(result.Holders.Length, Is.EqualTo(26));
            Assert.That(result.Holders[7], Is.Empty);

            Anywhere(12, 0x0000_0006);        // II, III
            Classic(40, 0x0000_0018);         // IV, V
            result = new PrimerScanner(new SaveLibrary(_dir)).Scan();
            Assert.That(result.Scanned, Is.EqualTo(2));
            Assert.That(result.Union, Is.EqualTo(0x1eu));
            Assert.That(result.UnionCount, Is.EqualTo(4));
            Assert.That(result.Missing, Is.EqualTo(22));
            Assert.That(result.Best.Length, Is.EqualTo(2), "both saves hold two");
            Assert.That(result.Holders[1].Length, Is.EqualTo(1));
            Assert.That(result.Saves[result.Holders[1][0]].Slot, Is.EqualTo(12));
            Assert.That(result.Holders[0], Is.Empty, "primer I is in no save");
        }

        [Test]
        public void PrimerScanListsSavesNewestFirst()
        {
            string a = Anywhere(1, 1), b = Anywhere(2, 3), c = Classic(5, 7);
            File.SetLastWriteTimeUtc(a, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(b, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(c, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            var result = new PrimerScanner(new SaveLibrary(_dir)).Scan();
            Assert.That(result.Saves.Select(s => s.Book + ":" + s.Slot).ToArray(),
                Is.EqualTo(new[] { "Anywhere:2", "Classic:5", "Anywhere:1" }));
        }

        // Review of B365: a file of the right size whose check word is wrong (a torn write, a disk error, a file
        // edited by hand) is not a save the game would load; its primer word is noise and must not reach "learn from my
        // saves". The game's own check (TkCRC over the data block, SaveLibrary.IsGood) decides, as for a load.
        [Test]
        public void PrimerScanSkipsFullSizeSavesWhoseCheckWordIsWrong()
        {
            Anywhere(10, 0x0000_0003);                     // good: I, II
            string torn = Anywhere(11, Primers.All);       // all 26, then one data byte changes: the check fails
            byte[] bytes = File.ReadAllBytes(torn);
            bytes[0x2000] ^= 0x5a;
            File.WriteAllBytes(torn, bytes);
            string bad = Classic(12, 0x0000_0100);          // IX, then the primer word itself changes: the check fails
            bytes = File.ReadAllBytes(bad);
            bytes[Primers.Offset + 2] = 0xff;
            File.WriteAllBytes(bad, bytes);

            var result = new PrimerScanner(new SaveLibrary(_dir)).Scan();

            Assert.That(result.Error, Is.Null);
            Assert.That(result.Saves.Select(s => s.Book + ":" + s.Slot).ToArray(), Is.EqualTo(new[] { "Anywhere:10" }),
                "only the save the game would load is listed");
            Assert.That(result.Union, Is.EqualTo(0x3u), "a save that fails its check gives no primers");
        }

        // The developer saves (the game's own savesforviewer folder, 110 saves): FFXU_PRIMER_SCAN_DIR points at a
        // folder of copies. Never owner saves.
        [Test]
        public void PrimerScanTimeOnTheDeveloperSaves()
        {
            string source = Environment.GetEnvironmentVariable("FFXU_PRIMER_SCAN_DIR");
            if (string.IsNullOrEmpty(source))
            {
                Assert.Ignore("FFXU_PRIMER_SCAN_DIR is unset: a folder of developer saves");
                return;
            }
            string[] files = Directory.GetFiles(source)
                .OrderBy(f => int.Parse(Path.GetFileName(f), CultureInfo.InvariantCulture), Comparer<int>.Default).ToArray();
            Assert.That(files.Length, Is.GreaterThan(0));
            var expected = new uint[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                byte[] original = File.ReadAllBytes(files[i]);
                // the word as the file has it, read independently of the scanner
                expected[i] = (uint)(original[0x3d50] | original[0x3d51] << 8 | original[0x3d52] << 16 | original[0x3d53] << 24) & 0x03ff_ffff;
                // FFXU's file: the game's save, padded to FFXU's size, with the game's check word over its data
                byte[] bytes = new byte[SaveLibrary.SaveSize];
                Array.Copy(original, bytes, original.Length);
                Array.Clear(bytes, 0x64f4, 4);
                ushort crc = SaveLibrary.Crc(bytes, 0x40, 0x64b8);
                bytes[0x1a] = (byte)crc; bytes[0x1b] = (byte)(crc >> 8);
                bytes[0x64f4] = (byte)crc; bytes[0x64f5] = (byte)(crc >> 8);
                string dir = Path.Combine(_dir, "anywhere");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "ffx_" + (i + 1).ToString("D3", CultureInfo.InvariantCulture)), bytes);
            }
            uint union = 0;
            foreach (uint bits in expected) union |= bits;

            var scanner = new PrimerScanner(new SaveLibrary(_dir));
            PrimerScanResult warm = scanner.Scan(), result = scanner.Scan();
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Scanned, Is.EqualTo(files.Length));
            Assert.That(result.Union, Is.EqualTo(union));
            Assert.That(result.BytesRead, Is.EqualTo((long)SaveLibrary.SaveSize * files.Length));
            for (int i = 0; i < files.Length; i++)
                Assert.That(result.Saves[IndexOf(result, "Anywhere", i + 1)].Bits, Is.EqualTo(expected[i]), "developer save " + (i + 1));
            TestContext.Out.WriteLine($"primer scan: {files.Length} developer saves: first scan {warm.Milliseconds} ms, second {result.Milliseconds} ms, {result.BytesRead} bytes read, union 0x{union:x7} ({Primers.Count(union)} letters)");
            Assert.That(result.Milliseconds, Is.LessThan(2000), "110 saves of 27 KB must not take seconds: one read a save");
        }
    }
}
