#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime.Saves
{
    [Serializable]
    public sealed class SaveDetails
    {
        public int map, entrance, place, playSeconds;
        public int[] party = Array.Empty<int>();
        public float[] position = Array.Empty<float>();
    }

    /// <summary>The PC save header's display fields (play time, gil, place). The party is not read from the header
    /// (bytes +5..+0xc hold menu memory that can be front-line-only); use <see cref="SaveLibrary.ReadParty(SaveEntry)"/>.</summary>
    public sealed class SaveHeader
    {
        public uint PlaySeconds { get; }
        public uint Gil { get; }
        public int Place { get; }

        internal SaveHeader(byte[] bytes)
        {
            PlaySeconds = U32(bytes, 0x10);
            Gil = U32(bytes, 0x14);
            Place = bytes[0x18] | bytes[0x19] << 8;
        }

        private static uint U32(byte[] data, int i) => (uint)data[i] | (uint)data[i + 1] << 8
            | (uint)data[i + 2] << 16 | (uint)data[i + 3] << 24;
    }

    public sealed class SavedPartyMember
    {
        public int Id { get; }
        public uint Hp { get; }
        public uint Mp { get; }
        public uint MaxHp { get; }
        public uint MaxMp { get; }
        public byte SphereLevels { get; }
        public byte[] Name { get; }
        public byte Language { get; }
        /// <summary>One of the save's front line (the three who fight). False for the reserve, and for a member who has
        /// joined but is in neither list (away with the story).</summary>
        public bool FrontLine { get; }

        internal SavedPartyMember(int id, byte language, ReadOnlySpan<byte> bytes, bool frontLine = true)
        {
            Id = id;
            Language = language;
            FrontLine = frontLine;
            // PC header + PartyMember record and name table (ffx-state save reader).
            int record = 0x40 + 0x55cc + id * 0x94;
            Hp = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(record + 0x1c, 4));
            Mp = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(record + 0x20, 4));
            MaxHp = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(record + 0x24, 4));
            MaxMp = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(record + 0x28, 4));
            SphereLevels = bytes[record + 0x3b];
            var rawName = bytes.Slice(0x40 + 0x634c + id * 20, 20);
            int end = rawName.IndexOf((byte)0);
            Name = (end >= 0 ? rawName.Slice(0, end) : rawName).ToArray();
        }

        internal SavedPartyMember(int id, byte language, BinaryReader reader, bool frontLine = true)
        {
            Id = id;
            Language = language;
            FrontLine = frontLine;
            // PC header + PartyMember record and name table (ffx-state save reader).
            long record = 0x40 + 0x55cc + id * 0x94;
            reader.BaseStream.Position = record + 0x1c;
            Hp = reader.ReadUInt32();
            Mp = reader.ReadUInt32();
            MaxHp = reader.ReadUInt32();
            MaxMp = reader.ReadUInt32();
            reader.BaseStream.Position = record + 0x3b;
            SphereLevels = reader.ReadByte();
            reader.BaseStream.Position = 0x40 + 0x634c + id * 20;
            var name = reader.ReadBytes(20);
            int end = Array.IndexOf(name, (byte)0);
            if (end >= 0) Array.Resize(ref name, end);
            Name = name;
        }
    }

    [Serializable]
    public sealed class SaveEntry
    {
        public int version = 1;
        public string id = "", label = "", saved = "", metadata = "";
        public bool kept;
        /// <summary>A quick save's place in the order quick saves were made (higher: newer); 0 for saves from before
        /// it was kept. Rotation goes by this, never by the clock, which can go back.</summary>
        public long sequence;
        /// <summary>A quick save made before a load ("Before loading …"): these rotate among themselves. Set when the
        /// save is made, so a rename never moves a save between the two pools.</summary>
        public bool undo;
        [NonSerialized] public bool Classic, Stock;
        /// <summary>A numbered slot whose file is empty or cut short and has no backup: listed, never loaded.</summary>
        [NonSerialized] public bool Damaged;
        /// <summary>A numbered save whose label the player chose (the sidecar's); otherwise it is "Save N".</summary>
        [NonSerialized] public bool Named;
        [NonSerialized] public string File = "", Thumbnail = "";
        /// <summary>The player's note for this save (lane B473): one line in the sidecar, at most
        /// <see cref="SaveLibrary.MaxNote"/> letters, empty when there is none.</summary>
        public string note = "";
        public string Id => id;
        public string Label => label;
        /// <summary>The note as shown; never null (sidecars from before notes have none).</summary>
        public string Note => note ?? "";
        /// <summary>Whether the player pinned this quick save with Pin.</summary>
        public bool Kept => kept;
        /// <summary>Whether rotation never drops this save: pinned by the player, or carrying a note (the note's pin
        /// goes when the note is cleared; the player's own pin is theirs to take off).</summary>
        public bool Pinned => kept || Note.Length != 0;
        /// <summary>A quick save's short name ("Q-23"), or empty for numbered saves and legacy quick saves without a sequence.</summary>
        public string ShortName => !Stock && sequence > 0 ? "Q-" + sequence.ToString(CultureInfo.InvariantCulture) : "";
        public SaveHeader? Header { get; internal set; }
        [NonSerialized] private string? _sceneOf;
        [NonSerialized] private bool _scene;
        /// <summary>Lane B546: the save was made in a cutscene (<see cref="SaveRules.MadeInScene"/> on its metadata), so
        /// it loads at the room's entrance. Read from <see cref="metadata"/> once per text (the metadata is kept
        /// verbatim; a sidecar's may replace an entry's).</summary>
        public bool MadeInScene
        {
            get
            {
                if (ReferenceEquals(_sceneOf, metadata)) return _scene;
                _scene = SaveRules.MadeInScene(metadata);
                _sceneOf = metadata;
                return _scene;
            }
        }
    }

    /// <summary>What <see cref="SaveLibrary.Repair"/> found in one numbered slot.</summary>
    public sealed class SaveRepair
    {
        public bool Classic { get; }
        public int Slot { get; }
        /// <summary>The size the slot's file had (0: empty).</summary>
        public long Length { get; }
        /// <summary>The slot has its last good copy back; false: there was none, and the slot stays damaged.</summary>
        public bool Restored { get; }
        internal SaveRepair(bool classic, int slot, long length, bool restored)
        { Classic = classic; Slot = slot; Length = length; Restored = restored; }

        public string Describe()
        {
            string name = $"{(Classic ? "Classic" : "Anywhere")} {(Slot == 0 ? "autosave" : "save " + Slot.ToString(CultureInfo.InvariantCulture))}";
            string what = Length == 0 ? "empty" : "cut short";
            return Restored ? $"{name} was {what}: its last good copy was restored."
                : $"{name} is damaged ({what}), and there is no backup of it.";
        }

        /// <summary>One notice for everything a check found.</summary>
        public static string Describe(IReadOnlyList<SaveRepair> repairs)
        {
            var text = new System.Text.StringBuilder();
            foreach (var repair in repairs) text.Append(text.Length == 0 ? "" : " ").Append(repair.Describe());
            return text.ToString();
        }
    }

    /// <summary>
    /// File operations only. Call from a worker, and serialize writes per library.
    ///
    /// Every write of FFXU's own goes to a temporary file (or folder) beside its target, is flushed to the disk, and
    /// is renamed into place, so a stop at any moment leaves the save from before or the new one, never a partial
    /// file. The game's own writers empty the file first (ffx-host opens it with truncation); the native guard
    /// (native <c>abi/saves/guard.rs</c>) keeps each slot's last good copy as <c>ffx_NNN.bak</c> before they run, and
    /// <see cref="Repair"/> puts it back when a slot is found empty or short.
    /// </summary>
    public sealed class SaveLibrary
    {
        private const string FileName = "ffx_001";
        public const int SaveSize = 0x6900;
        /// <summary>A slot written less than this long ago may be a write in progress: <see cref="Repair"/> leaves it.</summary>
        public const double RepairAgeSeconds = 2;
        private const string BackupSuffix = ".bak";
        /// <summary>The label a quick save gets, and the longest label a save can have.</summary>
        public const string QuickLabel = "Quick save";
        public const int MaxLabel = 48;
        /// <summary>The longest note a save can have.</summary>
        public const int MaxNote = 120;
        /// <summary>Monotonic counter of quick-save sequence numbers, stored beside the quick saves in <c>anywhere/quick/</c>.</summary>
        internal const string CounterFile = "counter.txt";
        /// <summary>How the quick save made before a load is labelled ("Before loading Save 3"), and how many of them
        /// are kept.</summary>
        public const string UndoLabel = "Before loading ";
        public const int UndoSlots = 3;
        private int _quickSlots = 10;
        /// <summary>Tests: called between the steps of a numbered write (each one a whole file or one rename), so a
        /// test can look at what a stop at that moment would leave on the disk.</summary>
        internal static Action<string>? StepForTest;
        /// <summary>How many quick saves rotate (the oldest that is not pinned, by the player or by a note, goes
        /// first). 1 to 99; the default is 10.
        /// Lowering it removes nothing at once: each new quick save removes at most one old one.</summary>
        public int QuickSlots { get => _quickSlots; set => _quickSlots = Math.Max(1, Math.Min(99, value)); }
        private readonly string _root, _quick;
        private readonly object _gate = new();
        /// <summary>The cross-process lock every numbered-slot write, quick save and autosave copy takes
        /// (<see cref="SaveLocks"/>; the owner, 2026-12-06: two games on one folder copied one autosave twice). Held
        /// for file operations only (milliseconds); a game that waits longer than this gives up with a message.</summary>
        internal const string LockName = "saves";
        internal static TimeSpan LockWait = TimeSpan.FromSeconds(5);
        /// <summary>How many taken slots a copy steps past before it gives up (each one taken by someone else between
        /// the pick and the move).</summary>
        private const int SlotRetries = 64;
        /// <summary>The record of the last autosave the keeper copied, per book, in <c>&lt;data&gt;/locks/</c>.</summary>
        internal static string KeptRecordName(bool classic) => classic ? "autosave-classic.kept" : "autosave-anywhere.kept";
        public SaveLibrary(string data)
        {
            _root = Path.GetFullPath(data);
            _quick = Path.Combine(_root, "anywhere", "quick");
        }

        /// <summary>The cross-process save lock (<see cref="LockName"/>), or an <see cref="IOException"/> when
        /// another game holds it longer than <see cref="LockWait"/>.</summary>
        private IDisposable Exclusive() => SaveLocks.Take(_root, LockName, LockWait)
            ?? throw new IOException("Another FFXU game is writing saves in this folder; try again.");

        private static bool IsPlain(string path, bool directory)
        {
            try
            {
                var attrs = System.IO.File.GetAttributes(path);
                return (attrs & FileAttributes.ReparsePoint) == 0 &&
                       ((attrs & FileAttributes.Directory) != 0) == directory;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static void EnsureDirectory(string path)
        {
            Directory.CreateDirectory(path);
            if (!IsPlain(path, true)) throw new IOException("Save folder must not be a link.");
        }

        /// <summary>Writes a new file and flushes it to the disk, so that the rename that follows never publishes a
        /// name whose bytes are still only in memory.</summary>
        private static void WriteDurable(string path, byte[] bytes)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }

        /// <summary>
        /// Restores every numbered slot of both books that is empty or not <see cref="SaveSize"/> bytes long from its
        /// <c>.bak</c> (the last good copy, kept by the native guard before the game's writer ran). A slot without a
        /// usable backup is reported with <see cref="SaveRepair.Restored"/> false and stays as it is: the list shows
        /// it as damaged. Slots written less than <paramref name="minAgeSeconds"/> ago are left alone (the game may
        /// be between its open and its write). Called at start-up and whenever the list is read.
        /// </summary>
        public List<SaveRepair> Repair(double minAgeSeconds = RepairAgeSeconds)
        {
            var results = new List<SaveRepair>();
            lock (_gate)
            {
                foreach (bool classic in new[] { true, false })
                {
                    if (StockDirectory(classic) is not { } directory) continue;
                    SweepTemporary(directory);
                    foreach (int slot in SlotNumbers(directory))
                    {
                        string file = SlotPath(directory, slot);
                        long length;
                        try
                        {
                            if (!IsPlain(file, false)) continue;
                            var info = new FileInfo(file);
                            length = info.Length;
                            if (length == SaveSize) continue;
                            double age = (DateTime.UtcNow - info.LastWriteTimeUtc).TotalSeconds;
                            if (age >= 0 && age < minAgeSeconds) continue;
                        }
                        catch (IOException) { continue; }
                        catch (UnauthorizedAccessException) { continue; }
                        bool restored = false;
                        try { restored = RestoreBackup(directory, file); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                        results.Add(new SaveRepair(classic, slot, length, restored));
                    }
                }
            }
            return results;
        }

        /// <summary>
        /// Whether <paramref name="bytes"/> are a save the game would load: its size, and the check of
        /// <c>SaveDataCheckCrc</c> (the word at <c>+0x1a</c> equals the one at <c>+0x64f4</c> and <c>TkCRC</c> of the
        /// 0x64b8 bytes from <c>+0x40</c> with that word cleared). The same test as the native guard's
        /// (<c>abi/saves/guard.rs</c> <c>is_good</c>).
        /// </summary>
        public static bool IsGood(byte[] bytes)
        {
            const int data = 0x40, length = 0x64b8, word = 0x64f4;
            if (bytes.Length != SaveSize) return false;
            uint stored = (uint)(bytes[0x1a] | bytes[0x1b] << 8);
            if ((bytes[word] | bytes[word + 1] << 8 | bytes[word + 2] << 16 | bytes[word + 3] << 24) != stored) return false;
            uint crc = 0xffff;
            for (int i = data; i < data + length; ++i)
            {
                byte b = i >= word && i < word + 4 ? (byte)0 : bytes[i];
                crc = (crc << 8 & 0xffff) ^ CrcTable[(crc >> 8 ^ b) & 0xff];
            }
            return (~crc & 0xffff) == stored;
        }

        /// <summary><c>TkCRC</c>'s table: CRC-16/CCITT (0x1021) with entry 255 left zero, as the game builds it.</summary>
        private static readonly ushort[] CrcTable = BuildCrcTable();
        private static ushort[] BuildCrcTable()
        {
            var table = new ushort[256];
            for (int i = 0; i < 255; ++i)
            {
                uint v = (uint)i << 8;
                for (int bit = 0; bit < 8; ++bit) v = (v & 0x8000) != 0 ? v << 1 ^ 0x1021 : v << 1;
                table[i] = (ushort)v;
            }
            return table;
        }

        /// <summary><c>TkCRC</c> over <paramref name="data"/> (tests: the stored word of a made-up save).</summary>
        internal static ushort Crc(byte[] data, int start, int length)
        {
            uint crc = 0xffff;
            for (int i = start; i < start + length; ++i) crc = (crc << 8 & 0xffff) ^ CrcTable[(crc >> 8 ^ data[i]) & 0xff];
            return (ushort)~crc;
        }

        private static bool RestoreBackup(string directory, string file)
        {
            string backup = file + BackupSuffix;
            if (!IsPlain(backup, false) || new FileInfo(backup).Length != SaveSize) return false;
            var bytes = System.IO.File.ReadAllBytes(backup);
            // a backup the game would refuse is not a last good copy
            if (!IsGood(bytes)) return false;
            string staged = Path.Combine(directory, ".restore-" + Guid.NewGuid().ToString("N"));
            try
            {
                WriteDurable(staged, bytes);
                System.IO.File.Replace(staged, file, null);
            }
            finally { if (System.IO.File.Exists(staged)) System.IO.File.Delete(staged); }
            return true;
        }

        /// <summary>Copies a slot that holds a good save (<see cref="IsGood"/>) to its <c>.bak</c>, through a temporary
        /// file; a slot that is empty, short or fails its check leaves the earlier backup alone (as the native guard
        /// does).</summary>
        private static void KeepAsBackup(string directory, string target)
        {
            string backup = target + BackupSuffix;
            if (SidecarExists(backup) && !IsPlain(backup, false)) return;
            if (!IsPlain(target, false) || new FileInfo(target).Length != SaveSize) return;
            var bytes = System.IO.File.ReadAllBytes(target);
            if (!IsGood(bytes)) return;
            string temp = Path.Combine(directory, ".backup-" + Guid.NewGuid().ToString("N"));
            try
            {
                WriteDurable(temp, bytes);
                StepForTest?.Invoke("backup staged");
                if (SidecarExists(backup)) System.IO.File.Replace(temp, backup, null);
                else System.IO.File.Move(temp, backup);
                StepForTest?.Invoke("backup kept");
            }
            finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
        }

        /// <summary>A slot that is new must not inherit a backup left by a save that once had its number.</summary>
        private static void DropStaleBackup(string target)
        {
            string backup = target + BackupSuffix;
            if (IsPlain(backup, false)) System.IO.File.Delete(backup);
        }

        /// <summary>
        /// Writes a quick save and rotates the unpinned ones: the newest <see cref="QuickSlots"/> stay. The saves made
        /// before a load ("Before loading …", <see cref="UndoLabel"/>) rotate among themselves, <see cref="UndoSlots"/>
        /// of them: loading the same save again and again never pushes out a quick save the player made.
        /// </summary>
        /// <param name="protect">A quick save the rotation must not remove this time (the one about to be loaded).</param>
        /// <param name="undo">The save is made before a load: it rotates with the other "Before loading" saves.</param>
        public SaveEntry Save(byte[] bytes, string metadata, byte[]? thumbnail, string label, bool kept, string? protect = null,
            bool undo = false)
        {
            if (bytes.Length != SaveSize) throw new InvalidDataException("Not an FFX PC save.");
            lock (_gate)
            {
                EnsureDirectory(_root);
                using var exclusive = Exclusive(); // another game's quick save must not take the same Q-N number
                EnsureDirectory(Path.Combine(_root, "anywhere"));
                EnsureDirectory(_quick);
                SweepTemporary(_quick);
                var entries = ReadQuick();
                long sequence = ReadCounter();
                foreach (var old in entries) sequence = Math.Max(sequence, old.sequence);
                var entry = new SaveEntry { id = Guid.NewGuid().ToString("N"), label = CleanLabel(label), kept = kept,
                    saved = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), metadata = metadata,
                    sequence = checked(sequence + 1), undo = undo };
                var pending = Path.Combine(_quick, ".write-" + entry.id);
                var final = Path.Combine(_quick, entry.id);
                Directory.CreateDirectory(pending);
                try
                {
                    WriteDurable(Path.Combine(pending, FileName), bytes);
                    if (thumbnail != null) WriteDurable(Path.Combine(pending, "preview.png"), thumbnail);
                    WriteDurable(Path.Combine(pending, "save.json"), System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(entry)));
                    WriteCounter(entry.sequence);
                    Directory.Move(pending, final);
                }
                finally { if (Directory.Exists(pending)) Directory.Delete(pending, true); }
                // newest first by the order they were made; the save just written is never rotated out, whatever the
                // clock said when the others were made. A new save makes room for itself and no more: it removes the
                // oldest unpinned save of its own pool when that pool is full, so lowering "Quick save slots" never
                // deletes the saves beyond the new number at once (they go one per new save, or when the player
                // deletes them)
                int limit = entry.undo ? UndoSlots : _quickSlots, count = 1;
                SaveEntry? oldest = null;
                foreach (var old in entries)
                {
                    if (old.Pinned || old.undo != entry.undo) continue; // pinned by the player, or carrying a note
                    ++count;
                    if (old.Id != protect) oldest = old;
                }
                if (count > limit && oldest != null) Delete(oldest);
                SetPaths(entry, final);
                return entry;
            }
        }

        /// <summary>Temporary files and folders a stop left behind (FFXU's own writes; never a save): removed when
        /// they are older than a minute, so a write in progress in another run is left alone.</summary>
        private static void SweepTemporary(string directory)
        {
            try
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(directory, ".*"))
                {
                    string name = Path.GetFileName(path);
                    if (!(name.StartsWith(".write-", StringComparison.Ordinal) || name.StartsWith(".copy-", StringComparison.Ordinal)
                        || name.StartsWith(".restore-", StringComparison.Ordinal) || name.StartsWith(".edit-", StringComparison.Ordinal)
                        || name.StartsWith(".delete-", StringComparison.Ordinal) || name.StartsWith(".backup-", StringComparison.Ordinal)))
                        continue;
                    var attrs = System.IO.File.GetAttributes(path);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) { System.IO.File.Delete(path); continue; }
                    bool folder = (attrs & FileAttributes.Directory) != 0;
                    var written = folder ? Directory.GetLastWriteTimeUtc(path) : System.IO.File.GetLastWriteTimeUtc(path);
                    if ((DateTime.UtcNow - written).TotalSeconds is >= 0 and < 60) continue;
                    if (folder) Directory.Delete(path, true); else System.IO.File.Delete(path);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Pins a quick save (it no longer rotates) and sets its label.</summary>
        public void Keep(SaveEntry entry, string label) => Edit(entry, label, true, null);
        /// <summary>Pins or unpins a quick save; its label and note stay.</summary>
        public void SetKept(SaveEntry entry, bool kept) => Edit(entry, null, kept, null);

        /// <summary>A note as it is stored (lane B473): one line, at most <see cref="MaxNote"/> letters. Line breaks,
        /// tabs and other blanks each become one space, and runs of them one space; control characters go, and so does
        /// a character outside the Basic Multilingual Plane (an emoji): both of its UTF-16 halves are met one at a time
        /// here and each is dropped. A note is typed on one line and shown on one (a list row) or wrapped (the
        /// details), so it never breaks a layout.</summary>
        public static string CleanNote(string? note)
        {
            var text = new System.Text.StringBuilder();
            bool space = false;
            foreach (char c in note ?? "")
            {
                if (char.IsSurrogate(c)) continue;
                if (char.IsWhiteSpace(c)) { space = text.Length > 0; continue; }
                if (char.IsControl(c)) continue;
                if (space) { text.Append(' '); space = false; }
                text.Append(c);
            }
            if (text.Length <= MaxNote) return text.ToString();
            // every character left is one UTF-16 unit (the halves of a pair were dropped above), so the cut is safe
            return text.ToString(0, MaxNote).TrimEnd(); // the cut may land just after a space
        }

        /// <summary>
        /// Sets a save's note (lane B473; the sidecar's: the game's file is never touched). An empty note clears it.
        /// A quick save with a note is never rotated out (<see cref="SaveEntry.Pinned"/>); the note does not touch the
        /// player's own pin, and clearing it leaves that pin as the player set it. A numbered save gets or keeps a
        /// sidecar beside it, as for a name. The autosave has no note: the game rewrites it.
        /// </summary>
        public void SetNote(SaveEntry entry, string? note)
        {
            note = CleanNote(note);
            if (!entry.Stock) { Edit(entry, null, null, note); return; }
            lock (_gate)
            {
                var (directory, slot, file) = NumberedFile(entry);
                if (slot == 0) throw new IOException("The autosave can't be noted.");
                EditNumberedSidecar(directory, file, null, note);
            }
        }

        /// <summary>A label as it is stored: one line, trimmed, at most <see cref="MaxLabel"/> characters.</summary>
        public static string CleanLabel(string? label)
        {
            var text = new System.Text.StringBuilder();
            foreach (char c in label ?? "")
                if (!char.IsControl(c) && !char.IsSurrogate(c)) text.Append(c);
            string clean = text.ToString().Trim();
            return clean.Length > MaxLabel ? clean.Substring(0, MaxLabel).TrimEnd() : clean;
        }

        /// <summary>
        /// Sets a save's label (the sidecar's; the game's file is never touched). A quick save keeps whether it is
        /// pinned. A numbered save gets or keeps a sidecar beside it; an empty label gives back "Save N". The autosave
        /// has no label of its own: the game rewrites it.
        /// </summary>
        public void Rename(SaveEntry entry, string label)
        {
            label = CleanLabel(label);
            if (!entry.Stock) { Edit(entry, label.Length == 0 ? QuickLabel : label, null, null); return; }
            lock (_gate)
            {
                var (directory, slot, file) = NumberedFile(entry);
                if (slot == 0) throw new IOException("The autosave can't be renamed.");
                EditNumberedSidecar(directory, file, label, null);
            }
        }

        /// <summary>
        /// Rewrites a numbered save's sidecar beside its file with what the call gives (null: the field stays as
        /// stored, from an edit made on another screen), keeping the rest: the details FFXU shows. A sidecar that
        /// cannot be read starts over, as a save with no sidecar does.
        /// </summary>
        private static void EditNumberedSidecar(string directory, string file, string? label, string? note)
        {
            string path = file + ".json";
            var sidecar = new SaveEntry();
            if (SidecarExists(path))
            {
                if (!IsPlain(path, false) || new FileInfo(path).Length > 65536) throw new IOException("Save sidecar must be a regular file.");
                try { sidecar = JsonUtility.FromJson<SaveEntry>(System.IO.File.ReadAllText(path)) ?? new SaveEntry(); }
                catch (ArgumentException) { sidecar = new SaveEntry(); }
            }
            sidecar.version = 1;
            sidecar.note = CleanNote(sidecar.note);
            if (label != null) sidecar.label = CleanLabel(label);
            if (note != null) sidecar.note = CleanNote(note);
            string temp = Path.Combine(directory, ".edit-" + Guid.NewGuid().ToString("N"));
            try
            {
                WriteDurable(temp, System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(sidecar)));
                if (SidecarExists(path)) System.IO.File.Replace(temp, path, null);
                else System.IO.File.Move(temp, path);
            }
            finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
        }

        private (string Directory, int Slot, string File) NumberedFile(SaveEntry entry)
        {
            var directory = StockDirectory(entry.Classic);
            if (!entry.Stock || directory == null
                || !int.TryParse(entry.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
                throw new IOException("Not a numbered save.");
            string file = SlotPath(directory, slot);
            if (!IsPlain(file, false)) throw new IOException("The save is no longer there.");
            return (directory, slot, file);
        }

        /// <summary>
        /// Removes a numbered save (never the autosave) with its sidecar and picture. A whole save stays beside its
        /// old place as <c>ffx_NNN.bak</c> until the number is used again, so a delete can be undone by hand; a
        /// damaged one is removed outright.
        /// </summary>
        public void DeleteNumbered(SaveEntry entry)
        {
            lock (_gate)
            {
                var (_, slot, file) = NumberedFile(entry);
                if (slot == 0) throw new IOException("The autosave can't be deleted: the game writes it again.");
                string backup = file + BackupSuffix;
                if (SidecarExists(backup) && !IsPlain(backup, false)) throw new IOException("The save's backup must be a regular file.");
                foreach (var suffix in new[] { ".json", ".png" })
                    if (IsPlain(file + suffix, false)) System.IO.File.Delete(file + suffix);
                if (new FileInfo(file).Length == SaveSize && IsGood(System.IO.File.ReadAllBytes(file)))
                {
                    if (SidecarExists(backup)) System.IO.File.Replace(file, backup, null);
                    else System.IO.File.Move(file, backup);
                }
                else System.IO.File.Delete(file);
            }
        }

        /// <summary>
        /// Rewrites a quick save's sidecar from what is on the disk, changing what the call gives (null: as stored),
        /// so an entry read before another edit never puts an old name, pin or note back.
        /// </summary>
        private void Edit(SaveEntry entry, string? label, bool? kept, string? note)
        {
            lock (_gate)
            {
                var dir = EntryDirectory(entry);
                var sidecar = Path.Combine(dir, "save.json");
                if (!IsPlain(sidecar, false)) throw new IOException("Missing save details.");
                var stored = ReadSidecar(sidecar);
                var edited = new SaveEntry
                {
                    id = entry.id, label = CleanLabel(label ?? stored?.label ?? entry.label), kept = kept ?? stored?.kept ?? entry.kept,
                    note = CleanNote(note ?? stored?.note ?? entry.note), saved = stored?.saved ?? entry.saved,
                    metadata = stored?.metadata ?? entry.metadata, sequence = stored?.sequence ?? entry.sequence,
                    undo = stored?.undo ?? entry.undo,
                };
                var temp = Path.Combine(dir, ".edit-" + Guid.NewGuid().ToString("N"));
                try
                {
                    WriteDurable(temp, System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(edited)));
                    System.IO.File.Replace(temp, sidecar, null);
                }
                finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
            }
        }

        /// <summary>A quick save's sidecar as stored (version 1), or null when it is not there or cannot be read.</summary>
        private static SaveEntry? ReadSidecar(string path)
        {
            if (!IsPlain(path, false) || new FileInfo(path).Length > 65536) return null;
            try
            {
                var stored = JsonUtility.FromJson<SaveEntry>(System.IO.File.ReadAllText(path));
                return stored is { version: 1 } ? stored : null;
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public void Delete(SaveEntry entry)
        {
            lock (_gate)
            {
                var dir = EntryDirectory(entry);
                // Keep the highest seen sequence before removing an old save from a folder without a counter file yet.
                long sequence = entry.sequence;
                if (sequence <= 0)
                {
                    var sidecar = Path.Combine(dir, "save.json");
                    if (IsPlain(sidecar, false) && new FileInfo(sidecar).Length <= 65536)
                    {
                        try { sequence = JsonUtility.FromJson<SaveEntry>(System.IO.File.ReadAllText(sidecar))?.sequence ?? 0; }
                        catch (ArgumentException) { }
                        catch (IOException) { }
                    }
                }
                if (sequence > ReadCounter()) WriteCounter(sequence);
                // Remove the entry from the visible index before cleaning up.
                var discarded = Path.Combine(_quick, ".delete-" + Guid.NewGuid().ToString("N"));
                Directory.Move(dir, discarded);
                Directory.Delete(discarded, true);
            }
        }

        private long ReadCounter()
        {
            string path = Path.Combine(_quick, CounterFile);
            if (!SidecarExists(path)) return 0;
            if (!IsPlain(path, false)) throw new IOException("Quick save counter must be a regular file.");
            try
            {
                if (new FileInfo(path).Length > 64) return 0;
                string text = System.IO.File.ReadAllText(path).Trim();
                return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
                    && value < long.MaxValue ? value : 0;
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        private void WriteCounter(long sequence)
        {
            string path = Path.Combine(_quick, CounterFile);
            if (SidecarExists(path) && !IsPlain(path, false))
                throw new IOException("Quick save counter must be a regular file.");
            string temp = Path.Combine(_quick, ".edit-" + Guid.NewGuid().ToString("N"));
            try
            {
                WriteDurable(temp, System.Text.Encoding.ASCII.GetBytes(sequence.ToString(CultureInfo.InvariantCulture) + "\n"));
                if (SidecarExists(path)) System.IO.File.Replace(temp, path, null);
                else System.IO.File.Move(temp, path);
            }
            finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
        }

        private string EntryDirectory(SaveEntry entry)
        {
            if (entry.Stock || entry.Classic || !Guid.TryParseExact(entry.id, "N", out _)
                || !PlainQuick()) throw new IOException("Not a managed Anywhere entry.");
            var dir = Path.Combine(_quick, entry.id);
            if (!IsPlain(dir, true)) throw new IOException("Save entry does not exist or is a link.");
            return dir;
        }

        public byte[] Load(SaveEntry entry)
        {
            lock (_gate)
            {
                string file;
                if (entry.Stock)
                {
                    var stock = StockDirectory(entry.Classic);
                    if (stock == null || !int.TryParse(entry.id, NumberStyles.None, CultureInfo.InvariantCulture, out var slot))
                        throw new IOException("Invalid stock save slot.");
                    file = SlotPath(stock, slot);
                }
                else file = Path.Combine(EntryDirectory(entry), FileName);
                if (!IsPlain(file, false)) throw new IOException("Missing save file or unsafe path.");
                using var stream = System.IO.File.OpenRead(file);
                if (entry.Stock && stream.Length != SaveSize)
                    throw new InvalidDataException("This save is damaged (its file is empty or cut short) and has no backup.");
                if (stream.Length != SaveSize) throw new InvalidDataException("Not an FFX PC save.");
                using var reader = new BinaryReader(stream);
                var bytes = reader.ReadBytes(SaveSize);
                if (bytes.Length != SaveSize) throw new InvalidDataException("The save was truncated.");
                return bytes;
            }
        }

        internal byte[] ReadPicture(SaveEntry entry, bool japanese)
        {
            using var reader = new BinaryReader(new MemoryStream(Load(entry), writable: false));
            if (entry.Thumbnail.Length != 0 && IsPlain(entry.Thumbnail, false))
            {
                try
                {
                    using var png = new BinaryReader(System.IO.File.OpenRead(entry.Thumbnail));
                    if (png.BaseStream.Length is > 0 and <= 2097152)
                    {
                        var bytes = png.ReadBytes((int)png.BaseStream.Length);
                        // Only accept bounded PNG dimensions before handing bytes to Unity.
                        if (bytes.Length >= 24 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 &&
                            bytes[16] == 0 && bytes[17] == 0 && bytes[18] < 8 &&
                            bytes[20] == 0 && bytes[21] == 0 && bytes[22] < 8) return bytes;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            reader.BaseStream.Position = 0xdc;
            var position = new[] { reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() };
            return Interop.FfxGame.SavePicture(entry.Header?.Place ?? 0, position, japanese);
        }

        /// <summary>In a save file: <c>g_SaveInParty</c>, the front line (3 slots, 0xff when empty).</summary>
        public const int FrontLineOffset = 0x40 + 0x3d58;
        /// <summary>In a save file: <c>g_SaveOutParty</c>, the reserve (17 slots).</summary>
        public const int ReserveOffset = 0x40 + 0x3d5b;
        private const int FrontLineSize = 3, ReserveSize = 17;
        private const int PlyOffset = 0x40 + 0x55cc, PlySize = 0x94, PlyFlags = 0x2c;
        private const int NamesOffset = 0x40 + 0x634c, NameSize = 20;
        /// <summary><c>ply_save</c> flags: bit 0 <c>MsGetSavePlyJoin</c> (currently in the party), bit 4
        /// <c>MsGetSavePlyJoined</c> (has joined the party; the developer saves from story 922 to 2420 have it for
        /// Seymour too, a guest; and for each aeon once obtained). Bits 5..7 are unused by FFX and mark corrupt bytes.</summary>
        private const byte Join = 0x01, Joined = 0x10, JoinOrJoined = Join | Joined, UnusedFlagsMask = 0xe0;
        /// <summary>Rikku (0..6 are the permanent party); 7 is Seymour (a guest, listed only where a save has him in a
        /// slot); 8..17 are aeons and are never listed.</summary>
        private const int LastMember = 6, MaxListedId = 7;
        /// <summary>Minimum save length containing header, party slots, ply records, and character names (covers both
        /// 0x6900 PC saves and 0x64f8 PS2 / developer saves).</summary>
        internal const int MinPartySaveSize = NamesOffset + (MaxListedId + 1) * NameSize;

        /// <summary>
        /// Everyone who has joined in this save, for the save screens' table: the front line, then the reserve, then
        /// any other member (one who is away with the story), each once; aeons and unjoined characters are never listed.
        /// <para>The header's bytes +5..+0xc are not the party. <c>MenuSave_PackSave</c> fills them from the game
        /// menu's player list (<c>MENU_PLAYERS</c>, memory: the list as the menu last built it, 0xff padded) and then
        /// writes the front line over +5..+7. A save packed while that list was short holds the front line and
        /// nothing else: lane B420, the owner's late saves showed three of seven. So the party is read from the save
        /// body, which every save has whatever the menu was doing (110 developer saves agree where the header is
        /// full).</para>
        /// </summary>
        public List<SavedPartyMember> ReadParty(SaveEntry entry) => ReadParty(Load(entry));

        /// <summary>Reads the joined party from raw save bytes (PC 0x6900 or PS2/developer 0x64f8). Short or corrupt
        /// buffers return an empty list without throwing or listing unjoined/aeon/junk entries.</summary>
        public static List<SavedPartyMember> ReadParty(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < MinPartySaveSize) return new List<SavedPartyMember>(0);
            // MenuSave_PackSave writes TOGetFFXLang here; stock Load also uses it to detect a rename.
            byte language = bytes[0xc];
            var party = new List<SavedPartyMember>(MaxListedId + 1);
            Span<bool> listed = stackalloc bool[MaxListedId + 1];
            for (int pass = 0; pass < 2; pass++)
            {
                int at = pass == 0 ? FrontLineOffset : ReserveOffset;
                int count = pass == 0 ? FrontLineSize : ReserveSize;
                for (int i = 0; i < count; i++)
                {
                    byte id = bytes[at + i];
                    if (id > MaxListedId || listed[id]) continue;   // 0xff empty, 8..17 aeons, >=18 invalid; list once
                    byte flags = bytes[PlyOffset + id * PlySize + PlyFlags];
                    if ((flags & UnusedFlagsMask) != 0 || (flags & JoinOrJoined) == 0) continue;
                    listed[id] = true;
                    party.Add(new SavedPartyMember(id, language, bytes, pass == 0));
                }
            }
            for (int id = 0; id <= LastMember; id++)
            {
                if (listed[id]) continue;
                byte flags = bytes[PlyOffset + id * PlySize + PlyFlags];
                if ((flags & UnusedFlagsMask) == 0 && (flags & Joined) != 0)
                    party.Add(new SavedPartyMember(id, language, bytes, false));
            }
            return party;
        }

        public List<SaveEntry> Read()
        {
            lock (_gate)
            {
                var results = ReadQuick();
                ReadStock(results, false);
                ReadStock(results, true);
                return results;
            }
        }

        private bool PlainQuick() => IsPlain(_root, true) && IsPlain(Path.Combine(_root, "anywhere"), true) && IsPlain(_quick, true);

        internal List<SaveEntry> ReadManagedEntries()
        {
            lock (_gate) return ReadQuick();
        }

        private List<SaveEntry> ReadQuick()
        {
            var list = new List<SaveEntry>();
            if (!PlainQuick()) return list;
            foreach (var dir in Directory.EnumerateDirectories(_quick))
            {
                var id = Path.GetFileName(dir);
                if (!Guid.TryParseExact(id, "N", out _) || !IsPlain(dir, true)) continue;
                var path = Path.Combine(dir, "save.json");
                if (!IsPlain(path, false) || new FileInfo(path).Length > 65536 || !IsPlain(Path.Combine(dir, FileName), false)) continue;
                try
                {
                    var entry = JsonUtility.FromJson<SaveEntry>(System.IO.File.ReadAllText(path));
                    if (entry == null || entry.version != 1 || entry.id != id ||
                        !DateTime.TryParseExact(entry.saved, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)) continue;
                    entry.note = CleanNote(entry.note); // empty in a sidecar from before notes
                    SetPaths(entry, dir);
                    using var reader = new BinaryReader(System.IO.File.OpenRead(entry.File));
                    if (reader.BaseStream.Length != SaveSize) continue;
                    var header = reader.ReadBytes(0x40);
                    if (header.Length != 0x40) continue;
                    entry.Header = new SaveHeader(header);
                    list.Add(entry);
                }
                catch (ArgumentException) { }
                catch (IOException) { }
            }
            // newest first: by the order they were made (the clock can go back), then by the time
            list.Sort((a, b) =>
            {
                if (a.sequence != b.sequence) return b.sequence.CompareTo(a.sequence);
                var date = string.CompareOrdinal(b.saved, a.saved);
                return date != 0 ? date : string.CompareOrdinal(b.id, a.id);
            });
            return list;
        }

        private static void SetPaths(SaveEntry entry, string directory)
        {
            entry.File = Path.Combine(directory, FileName);
            var png = Path.Combine(directory, "preview.png");
            if (IsPlain(png, false) && new FileInfo(png).Length < 2 * 1024 * 1024) entry.Thumbnail = png;
        }

        private string? StockDirectory(bool classic)
        {
            var path = _root;
            if (!IsPlain(path, true)) return null;
            string[] names = classic ? new[] { "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X" } : new[] { "anywhere" };
            foreach (var part in names)
            {
                path = Path.Combine(path, part);
                if (!IsPlain(path, true)) return null;
            }
            return path;
        }

        private void ReadStock(List<SaveEntry> list, bool classic)
        {
            var directory = StockDirectory(classic);
            if (directory == null) return;
            foreach (var slot in SlotNumbers(directory))
            {
                var file = SlotPath(directory, slot);
                if (!IsPlain(file, false)) continue;
                var entry = NumberedEntry(file, slot, classic);
                entry.Damaged = new FileInfo(file).Length != SaveSize;
                list.Add(entry);
            }
        }

        private static string SlotPath(string directory, int slot) =>
            Path.Combine(directory, "ffx_" + slot.ToString("D3", CultureInfo.InvariantCulture));

        private static List<int> SlotNumbers(string directory)
        {
            var slots = new List<int>();
            foreach (var path in Directory.EnumerateFileSystemEntries(directory, "ffx_*"))
            {
                var name = Path.GetFileName(path);
                if (name.StartsWith("ffx_", StringComparison.Ordinal)
                    && int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
                    && name == Path.GetFileName(SlotPath(directory, slot))) slots.Add(slot);
            }
            slots.Sort();
            return slots;
        }

        // Indexing touches names only. The view can schedule a single page's
        // file reads on a worker when its rows first scroll into view.
        public List<int> IndexSlots(bool classic)
        {
            lock (_gate) return StockDirectory(classic) is { } directory ? SlotNumbers(directory) : new List<int>();
        }

        /// <summary>The book's slots, newest first (the owner, 2026-12-04: "Newest should be at the top"): by the
        /// file's last write, then by the higher slot number. One file-system stat per slot and no reads, so a list of
        /// 1,000 saves still indexes at once on a worker.</summary>
        public List<int> IndexSlotsNewestFirst(bool classic) => IndexSlotsNewestFirstTimed(classic).ConvertAll(s => s.Slot);

        /// <summary><see cref="IndexSlotsNewestFirst"/> with each slot's last write (UTC ticks; 0: unknown), so the
        /// Anywhere tab can mix the numbered saves with the quick saves by time (lane B187).</summary>
        public List<(int Slot, long Ticks)> IndexSlotsNewestFirstTimed(bool classic)
        {
            lock (_gate)
            {
                var result = new List<(int Slot, long Ticks)>();
                if (StockDirectory(classic) is not { } directory) return result;
                foreach (int slot in SlotNumbers(directory))
                {
                    long ticks;
                    try { ticks = System.IO.File.GetLastWriteTimeUtc(SlotPath(directory, slot)).Ticks; }
                    catch (IOException) { ticks = 0; }
                    catch (UnauthorizedAccessException) { ticks = 0; }
                    catch (ArgumentOutOfRangeException) { ticks = 0; }
                    result.Add((slot, ticks));
                }
                result.Sort((a, b) => a.Ticks != b.Ticks ? b.Ticks.CompareTo(a.Ticks) : b.Slot.CompareTo(a.Slot));
                return result;
            }
        }

        /// <summary>When a quick save was written (UTC ticks, from its <c>saved</c> field; 0: unknown).</summary>
        public static long SavedTicks(SaveEntry? entry)
        {
            if (entry == null || !DateTime.TryParseExact(entry.saved, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                return 0;
            return date.Kind == DateTimeKind.Unspecified ? date.Ticks : date.ToUniversalTime().Ticks;
        }

        public List<SaveEntry> ReadSlotPage(bool classic, IReadOnlyList<int> slots, int start, int count)
        {
            if (start < 0 || count < 0 || start > slots.Count) throw new ArgumentOutOfRangeException();
            lock (_gate)
            {
                var result = new List<SaveEntry>();
                var directory = StockDirectory(classic);
                if (directory == null) return result;
                int end = start + Math.Min(count, slots.Count - start);
                for (int i = start; i < end; ++i)
                {
                    var slot = slots[i];
                    if (slot < 0) continue;
                    try
                    {
                        var entry = ReadNumberedEntry(SlotPath(directory, slot), slot, classic);
                        if (entry != null) result.Add(entry);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return result;
            }
        }

        private static SaveEntry NumberedEntry(string file, int slot, bool classic) => new()
        {
            Stock = true, Classic = classic, File = file,
            id = slot.ToString(CultureInfo.InvariantCulture), label = slot == 0 ? "Autosave" : $"Save {slot}",
            saved = System.IO.File.GetLastWriteTimeUtc(file).ToString("O", CultureInfo.InvariantCulture)
        };

        private static SaveEntry? ReadNumberedEntry(string file, int slot, bool classic)
        {
            if (!IsPlain(file, false)) return null;
            using var reader = new BinaryReader(System.IO.File.OpenRead(file));
            var entry = NumberedEntry(file, slot, classic);
            // empty or cut short with no backup (Repair ran when the list was read): shown, never loaded
            if (reader.BaseStream.Length != SaveSize) { entry.Damaged = true; return entry; }
            var bytes = reader.ReadBytes(0x40);
            if (bytes.Length != 0x40) { entry.Damaged = true; return entry; }
            entry.Header = new SaveHeader(bytes);
            var json = file + ".json";
            if (IsPlain(json, false) && new FileInfo(json).Length <= 65536)
            {
                try
                {
                    var sidecar = JsonUtility.FromJson<SaveEntry>(System.IO.File.ReadAllText(json));
                    if (sidecar?.version == 1)
                    {
                        entry.metadata = sidecar.metadata;
                        string label = CleanLabel(sidecar.label);
                        // the autosave is the game's: no name and no note of its own
                        if (slot != 0 && label.Length != 0) { entry.label = label; entry.Named = true; }
                        if (slot != 0) entry.note = CleanNote(sidecar.note);
                    }
                }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (IsPlain(file + ".png", false)) entry.Thumbnail = file + ".png";
            return entry;
        }

        public void WriteNumbered(bool classic, SaveEntry? overwrite, byte[] bytes,
            string? metadata = null, byte[]? thumbnail = null) =>
            WriteNumberedSlot(classic, overwrite, bytes, metadata, thumbnail);

        internal int WriteNumberedSlot(bool classic, SaveEntry? overwrite, byte[] bytes,
            string? metadata = null, byte[]? thumbnail = null)
        {
            if (bytes.Length != SaveSize) throw new InvalidDataException("Not an FFX PC save.");
            lock (_gate)
            {
                EnsureDirectory(_root);
                using var exclusive = Exclusive();
                var directory = _root;
                foreach (var part in classic ? new[] { "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X" } : new[] { "anywhere" })
                {
                    directory = Path.Combine(directory, part);
                    EnsureDirectory(directory);
                }
                int slot = 1;
                if (overwrite != null)
                {
                    if (!overwrite.Stock || overwrite.Classic != classic
                        || !int.TryParse(overwrite.Id, NumberStyles.None, CultureInfo.InvariantCulture, out slot)
                        || slot <= 0 || !IsPlain(SlotPath(directory, slot), false))
                        throw new IOException("The selected save is no longer available to overwrite.");
                }
                else
                {
                    var occupied = new HashSet<int>(SlotNumbers(directory));
                    while (occupied.Contains(slot) || SidecarExists(SlotPath(directory, slot) + ".json")
                        || SidecarExists(SlotPath(directory, slot) + ".png")) slot = checked(slot + 1);
                }
                string target = SlotPath(directory, slot);
                string staged = Path.Combine(directory, ".write-" + Guid.NewGuid().ToString("N"));
                // saving over a save the player named or noted keeps its name and its note
                string kept = overwrite is { Named: true } ? CleanLabel(overwrite.label) : "";
                string note = overwrite != null && overwrite.Note.Length > 0 ? CleanNote(overwrite.note) : "";
                var sidecars = new[]
                {
                    (Suffix: ".json", Bytes: metadata == null && kept.Length == 0 && note.Length == 0 ? null : System.Text.Encoding.UTF8.GetBytes(
                        JsonUtility.ToJson(new SaveEntry { metadata = metadata ?? "", label = kept, note = note }))),
                    (Suffix: ".png", Bytes: thumbnail),
                };
                // Publish sidecars first, then commit the game file. Readers of this
                // library take the same lock. Keep backups until the commit succeeds.
                int published = 0;
                bool committed = false;
                try
                {
                    WriteDurable(staged, bytes);
                    StepForTest?.Invoke("staged");
                    foreach (var (suffix, payload) in sidecars)
                    {
                        if (overwrite != null && SidecarExists(target + suffix) && !IsPlain(target + suffix, false))
                            throw new IOException("Save sidecar must be a regular file.");
                        if (payload != null) WriteDurable(staged + suffix, payload);
                    }
                    StepForTest?.Invoke("sidecars staged");
                    foreach (var (suffix, payload) in sidecars)
                    {
                        string path = target + suffix, temp = staged + suffix, backup = temp + ".old";
                        if (overwrite != null && IsPlain(path, false))
                        {
                            if (payload != null) System.IO.File.Replace(temp, path, backup);
                            else System.IO.File.Move(path, backup);
                        }
                        else if (payload != null) SaveLocks.MoveNoClobber(temp, path);
                        ++published;
                        StepForTest?.Invoke("published " + suffix);
                    }
                    if (overwrite == null) { DropStaleBackup(target); SaveLocks.MoveNoClobber(staged, target); }
                    else
                    {
                        // the save that was there becomes the slot's backup first, as a copy, so the slot itself only
                        // ever changes by one rename: a stop at any moment leaves the old save or the new one in it
                        KeepAsBackup(directory, target);
                        System.IO.File.Replace(staged, target, null);
                    }
                    committed = true;
                    StepForTest?.Invoke("committed");
                }
                finally
                {
                    if (!committed)
                    {
                        for (int i = published - 1; i >= 0; --i)
                        {
                            var (suffix, payload) = sidecars[i];
                            string path = target + suffix, backup = staged + suffix + ".old";
                            if (System.IO.File.Exists(backup))
                            {
                                if (payload != null) System.IO.File.Replace(backup, path, null);
                                else System.IO.File.Move(backup, path);
                            }
                            else if (payload != null) System.IO.File.Delete(path);
                        }
                    }
                    System.IO.File.Delete(staged);
                    foreach (var (suffix, _) in sidecars)
                    {
                        System.IO.File.Delete(staged + suffix);
                        if (committed) System.IO.File.Delete(staged + suffix + ".old");
                    }
                }
                return slot;
            }
        }

        private static bool SidecarExists(string path)
        {
            try { System.IO.File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
        }

        /// <summary>The book's autosave file (<c>ffx_000</c>), or null when the book's folder doesn't exist yet.</summary>
        public string? AutosavePath(bool classic)
        {
            lock (_gate) return StockDirectory(classic) is { } directory ? SlotPath(directory, 0) : null;
        }

        public SaveEntry CopyAutosave(bool classic) => KeepAsSave(new SaveEntry { id = "0", Stock = true, Classic = classic });

        /// <summary>
        /// The keeper's copy (<see cref="AutosaveKeeper"/>): copies the book's autosave as <see cref="CopyAutosave"/>
        /// does, unless that exact autosave (by its content) was the last one any game kept. Under the cross-process
        /// lock, so two games watching one folder copy each autosave write once (the owner, 2026-12-06: slots 88/89
        /// and 92/93 were byte-identical pairs). Null when it was already kept.
        /// </summary>
        public SaveEntry? CopyAutosaveOnce(bool classic)
        {
            lock (_gate)
            {
                using var exclusive = Exclusive();
                var entry = new SaveEntry { id = "0", Stock = true, Classic = classic };
                var bytes = Load(entry);
                string hash = Hash(bytes);
                string record = Path.Combine(_root, SaveLocks.Folder, KeptRecordName(classic));
                if (ReadRecord(record) == hash) return null;
                var copy = KeepAsSaveHeld(entry, bytes);
                WriteRecord(record, hash);
                return copy;
            }
        }

        internal static string Hash(byte[] bytes)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private static string? ReadRecord(string path)
        {
            try { return IsPlain(path, false) && new FileInfo(path).Length <= 256 ? System.IO.File.ReadAllText(path).Trim() : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static void WriteRecord(string path, string hash)
        {
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                WriteDurable(temp, System.Text.Encoding.ASCII.GetBytes(hash + "\n"));
                if (SidecarExists(path)) System.IO.File.Replace(temp, path, null);
                else System.IO.File.Move(temp, path);
            }
            catch (IOException error)
            {
                Debug.LogWarning($"ffx: saves: could not write autosave record ({error.Message})");
            }
            catch (UnauthorizedAccessException error)
            {
                Debug.LogWarning($"ffx: saves: could not write autosave record ({error.Message})");
            }
            finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
        }

        /// <summary>
        /// "Keep as a save" (the owner's "promote", 2026-12-04): copies the autosave or a quick save byte for byte, with
        /// its sidecar and picture, to the next free numbered slot of the same book. Books never mix: the Classic
        /// autosave becomes a Classic save; the Anywhere autosave and every quick save become Anywhere saves. The
        /// source stays as it is. A quick save's own label goes with it; "Quick save" becomes "Save N".
        ///
        /// The slot is picked when the files move, not from a list read earlier: a move never replaces a file
        /// (<see cref="SaveLocks.MoveNoClobber"/>), and a slot taken in between (by the game's own save menu, or a game
        /// without the lock) sends the copy to the next free one.
        /// </summary>
        public SaveEntry KeepAsSave(SaveEntry entry)
        {
            lock (_gate)
            {
                using var exclusive = Exclusive();
                return KeepAsSaveHeld(entry, Load(entry));
            }
        }

        /// <summary><see cref="KeepAsSave"/> with both locks held and the source's bytes read.</summary>
        private SaveEntry KeepAsSaveHeld(SaveEntry entry, byte[] bytes)
        {
            bool classic = entry.Stock && entry.Classic;
            if (entry.Stock && entry.Id != "0") throw new IOException("This is already a kept save.");
            string sourcePicture;
            byte[]? details = null;
            if (entry.Stock)
            {
                string source = SlotPath(StockDirectory(classic) ?? throw new IOException("No autosave in this book."), 0);
                sourcePicture = source + ".png";
                if (IsPlain(source + ".json", false) && new FileInfo(source + ".json").Length <= 65536)
                    details = System.IO.File.ReadAllBytes(source + ".json");
            }
            else
            {
                string quick = EntryDirectory(entry);
                sourcePicture = Path.Combine(quick, "preview.png");
                string label = CleanLabel(entry.label);
                details = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(
                    new SaveEntry { metadata = entry.metadata, label = label == QuickLabel ? "" : label, note = CleanNote(entry.note) }));
                EnsureDirectory(Path.Combine(_root, "anywhere"));
            }
            var directory = StockDirectory(classic) ?? throw new IOException("This book has no folder yet.");
            var staged = Path.Combine(directory, ".copy-" + Guid.NewGuid().ToString("N"));
            try
            {
                WriteDurable(staged, bytes);
                var parts = new List<string>(); // the suffixes staged beside the save: its sidecar, its picture
                if (details != null) { WriteDurable(staged + ".json", details); parts.Add(".json"); }
                if (IsPlain(sourcePicture, false) && new FileInfo(sourcePicture).Length <= 2 * 1024 * 1024)
                {
                    System.IO.File.Copy(sourcePicture, staged + ".png");
                    parts.Add(".png");
                }
                int slot = 0;
                for (int attempt = 0; ; ++attempt)
                {
                    slot = FreeSlot(directory, slot + 1);
                    string target = SlotPath(directory, slot);
                    StepForTest?.Invoke("slot picked");
                    var published = new List<string>();
                    string trying = "";
                    try
                    {
                        // sidecars first, then the game's file: the slot only shows once it is whole
                        foreach (string suffix in parts)
                        {
                            trying = target + suffix;
                            SaveLocks.MoveNoClobber(staged + suffix, trying);
                            published.Add(suffix);
                        }
                        trying = target;
                        SaveLocks.MoveNoClobber(staged, target);
                        // after the move, so a clash never drops the backup of a save someone else just put there
                        DropStaleBackup(target);
                        return ReadNumberedEntry(target, slot, classic) ?? throw new IOException("Copied save is unavailable.");
                    }
                    catch (IOException) when (attempt < SlotRetries && trying.Length != 0 && SidecarExists(trying))
                    {
                        // the slot was taken between the pick and the move: take ours back and try the next one
                        foreach (string suffix in published) System.IO.File.Move(target + suffix, staged + suffix);
                        Debug.Log($"ffx: saves: slot {slot} was taken while copying; trying the next free one");
                    }
                    catch
                    {
                        foreach (string suffix in published) System.IO.File.Delete(target + suffix);
                        throw;
                    }
                }
            }
            finally
            {
                foreach (var suffix in new[] { "", ".json", ".png" })
                    if (System.IO.File.Exists(staged + suffix)) System.IO.File.Delete(staged + suffix);
            }
        }

        /// <summary>The first slot from <paramref name="from"/> on whose number nothing uses (the save, its sidecar or
        /// picture), read from the folder now.</summary>
        private static int FreeSlot(string directory, int from)
        {
            var occupied = new HashSet<int>(SlotNumbers(directory));
            for (int slot = Math.Max(1, from); ; slot = checked(slot + 1))
            {
                string target = SlotPath(directory, slot);
                if (!occupied.Contains(slot) && !SidecarExists(target + ".json") && !SidecarExists(target + ".png")) return slot;
            }
        }
    }
}
