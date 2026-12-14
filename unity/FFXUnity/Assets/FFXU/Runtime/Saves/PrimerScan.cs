// FFXU (lane B365, primer-scan): the 26 Al Bhed primer bits in a save file, and a scan of every save FFXU can see.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace FFXU.Runtime.Saves
{
    /// <summary>The 26 Al Bhed primers as the game keeps them: a bit a letter in one word of the save data.</summary>
    public static class Primers
    {
        /// <summary>The word's place in a save file: <c>g_SaveData + 0x3d10</c> (file offset <c>0x3d50</c>).</summary>
        public const int Offset = 0x3d50;
        /// <summary>Bit n (0: A .. 25: Z) is set once that letter's primer has been picked up.</summary>
        public const uint All = 0x03ff_ffff;
        /// <summary>How many primers there are (Primer I .. XXVI).</summary>
        public const int Letters = 26;

        private static readonly string[] Numerals =
        {
            "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI",
            "XVII", "XVIII", "XIX", "XX", "XXI", "XXII", "XXIII", "XXIV", "XXV", "XXVI",
        };

        /// <summary>The letters known in the save file <paramref name="bytes"/>: the word at <paramref name="at"/>, its 26 letter bits.</summary>
        public static uint Decode(byte[] bytes, int at = Offset)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (at < 0 || at + 4 > bytes.Length) throw new ArgumentOutOfRangeException(nameof(at));
            return ((uint)bytes[at] | (uint)bytes[at + 1] << 8 | (uint)bytes[at + 2] << 16 | (uint)bytes[at + 3] << 24) & All;
        }

        /// <summary>How many of the 26 letters <paramref name="mask"/> has.</summary>
        public static int Count(uint mask)
        {
            mask &= All;
            int n = 0;
            while (mask != 0) { mask &= mask - 1; n++; }
            return n;
        }

        /// <summary>Primer <paramref name="primer"/>'s number as the game writes it (1 is "I" .. 26 is "XXVI").</summary>
        public static string Numeral(int primer) =>
            primer >= 1 && primer <= Letters ? Numerals[primer - 1] : primer.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>One save the primer scan read.</summary>
    public sealed class PrimerSaveRow
    {
        /// <summary>"Save 200", "Autosave", the label the player gave, or a quick save's "Q-7".</summary>
        public string Name = "";
        /// <summary>"Classic", "Anywhere" or "Quick".</summary>
        public string Book = "";
        /// <summary>The slot (0: the book's autosave); -1 for a quick save.</summary>
        public int Slot;
        /// <summary>The letters this save knows.</summary>
        public uint Bits;
        /// <summary>How many letters this save knows.</summary>
        public int Count => Primers.Count(Bits);
        /// <summary>When the save was written (UTC ticks; 0: unknown).</summary>
        public long Ticks;
    }

    /// <summary>What one scan of every save found.</summary>
    public sealed class PrimerScanResult
    {
        /// <summary>The saves read, newest first.</summary>
        public IReadOnlyList<PrimerSaveRow> Saves { get; set; } = Array.Empty<PrimerSaveRow>();
        /// <summary>The letters known in at least one save.</summary>
        public uint Union { get; set; }
        /// <summary>How many saves were read.</summary>
        public int Scanned => Saves.Count;
        /// <summary>How many letters <see cref="Union"/> has.</summary>
        public int UnionCount => Primers.Count(Union);
        /// <summary>How many primers no save holds.</summary>
        public int Missing => Primers.Letters - UnionCount;
        /// <summary>The rows in <see cref="Saves"/> (0-based) that hold the most letters; none when no save holds any.</summary>
        public int[] Best { get; set; } = Array.Empty<int>();
        /// <summary>For primer n (0-based): the rows in <see cref="Saves"/> (0-based) that hold it.</summary>
        public int[][] Holders { get; set; } = Array.Empty<int[]>();
        /// <summary>How long the scan took.</summary>
        public long Milliseconds { get; set; }
        /// <summary>How many bytes of the saves it read (the whole file a save: its check word is verified before the primer word is trusted).</summary>
        public long BytesRead { get; set; }
        /// <summary>Why part of the saves could not be read, when one could not (the rest is still in here).</summary>
        public string? Error { get; set; }

        /// <summary>The union of <paramref name="saves"/> (kept in their order), which save holds the most and which hold each primer.</summary>
        public static PrimerScanResult From(IReadOnlyList<PrimerSaveRow> saves)
        {
            if (saves == null) throw new ArgumentNullException(nameof(saves));
            var result = new PrimerScanResult { Saves = saves, Holders = new int[Primers.Letters][] };
            uint union = 0;
            int most = 0;
            for (int i = 0; i < saves.Count; i++)
            {
                saves[i].Bits &= Primers.All;
                union |= saves[i].Bits;
                if (saves[i].Count > most) most = saves[i].Count;
            }
            result.Union = union;
            for (int n = 0; n < Primers.Letters; n++)
            {
                uint bit = 1u << n;
                int held = 0;
                for (int i = 0; i < saves.Count; i++) if ((saves[i].Bits & bit) != 0) held++;
                var rows = new int[held];
                for (int i = 0, k = 0; i < saves.Count; i++) if ((saves[i].Bits & bit) != 0) rows[k++] = i;
                result.Holders[n] = rows;
            }
            int best = 0;
            for (int i = 0; i < saves.Count; i++) if (saves[i].Count == most) best++;
            var bestRows = new int[most > 0 ? best : 0];
            for (int i = 0, k = 0; i < saves.Count && most > 0; i++) if (saves[i].Count == most) bestRows[k++] = i;
            result.Best = bestRows;
            return result;
        }
    }

    /// <summary>
    /// Reads the primer word of every save a <see cref="SaveLibrary"/> can see: both books' slots, whatever their number
    /// (the game's own compilation-sphere list stops at 199), the autosaves and the quick saves. File operations only
    /// and one read a save (the check word, then the primer word), so call it from a worker (<see cref="ScanAsync"/>). Nothing is written.
    /// </summary>
    public sealed class PrimerScanner
    {
        private readonly SaveLibrary _library;

        public PrimerScanner(SaveLibrary library) => _library = library ?? throw new ArgumentNullException(nameof(library));

        /// <summary>The scan on a worker thread.</summary>
        public Task<PrimerScanResult> ScanAsync() => Task.Run(Scan);

        /// <summary>The scan, on the calling thread.</summary>
        public PrimerScanResult Scan()
        {
            long start = Stopwatch.GetTimestamp(), read = 0;
            var rows = new List<PrimerSaveRow>();
            string? error = null;
            try
            {
                AddBook(rows, classic: true, ref read);
                AddBook(rows, classic: false, ref read);
                foreach (SaveEntry entry in _library.ReadManagedEntries())
                    Add(rows, entry, "Quick", -1, SaveLibrary.SavedTicks(entry), ref read);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                error = e.Message;
            }
            rows.Sort((a, b) => a.Ticks != b.Ticks ? b.Ticks.CompareTo(a.Ticks) : b.Slot.CompareTo(a.Slot));
            PrimerScanResult result = PrimerScanResult.From(rows);
            result.Error = error;
            result.BytesRead = read;
            result.Milliseconds = (long)((Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency);
            return result;
        }

        private void AddBook(List<PrimerSaveRow> rows, bool classic, ref long read)
        {
            List<(int Slot, long Ticks)> slots = _library.IndexSlotsNewestFirstTimed(classic);
            if (slots.Count == 0) return;
            var ticks = new Dictionary<int, long>(slots.Count);
            foreach (var (slot, written) in slots) ticks[slot] = written;
            string book = classic ? "Classic" : "Anywhere";
            foreach (SaveEntry entry in _library.ReadSlotPage(classic, slots.ConvertAll(s => s.Slot), 0, slots.Count))
            {
                int slot = int.TryParse(entry.id, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1;
                Add(rows, entry, book, slot, ticks.TryGetValue(slot, out long written) ? written : 0, ref read);
            }
        }

        /// <summary>One save's bytes, reused for every save of the scan (no allocation a save).</summary>
        private readonly byte[] _save = new byte[SaveLibrary.SaveSize];

        /// <summary>
        /// Adds the save when it is one the game would load: the whole file is read once into <see cref="_save"/> and its
        /// check word (<c>TkCRC</c> over the data block, <see cref="SaveLibrary.IsGood"/>) must hold. A file of the right
        /// size that fails it (a torn write, a disk error, a hand edit) has a primer word that is noise, and is skipped
        /// like a short one (review of B365). Only the primer word is decoded.
        /// </summary>
        private void Add(List<PrimerSaveRow> rows, SaveEntry entry, string book, int slot, long ticks, ref long read)
        {
            if (entry.Damaged || string.IsNullOrEmpty(entry.File)) return;
            try
            {
                using var stream = new FileStream(entry.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
                if (stream.Length != SaveLibrary.SaveSize) return;
                int n = 0, got;
                while (n < _save.Length && (got = stream.Read(_save, n, _save.Length - n)) > 0) n += got;
                read += n;
                if (n != _save.Length || !SaveLibrary.IsGood(_save)) return;
                string shortName = entry.ShortName;
                rows.Add(new PrimerSaveRow
                {
                    Name = entry.Stock || shortName.Length == 0 ? entry.label : shortName,
                    Book = book, Slot = slot, Bits = Primers.Decode(_save), Ticks = ticks,
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
