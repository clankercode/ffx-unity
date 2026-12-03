#nullable enable
using System;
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

    [Serializable]
    public sealed class SaveEntry
    {
        public int version = 1;
        public string id = "", label = "", saved = "", metadata = "";
        public bool kept;
        [NonSerialized] public bool Classic, Stock;
        [NonSerialized] public string File = "", Thumbnail = "";
        public string Id => id;
        public string Label => label;
        public bool Kept => kept;
    }

    /// <summary>File operations only. Call from a worker, and serialize writes per library.</summary>
    public sealed class SaveLibrary
    {
        private const string FileName = "ffx_001";
        public const int SaveSize = 0x6900;
        private readonly string _root, _quick;
        private readonly object _gate = new();
        public SaveLibrary(string data)
        {
            _root = Path.GetFullPath(data);
            _quick = Path.Combine(_root, "anywhere", "quick");
        }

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

        public SaveEntry Save(byte[] bytes, string metadata, byte[]? thumbnail, string label, bool kept)
        {
            if (bytes.Length != SaveSize) throw new InvalidDataException("Not an FFX PC save.");
            lock (_gate)
            {
                EnsureDirectory(_root);
                EnsureDirectory(Path.Combine(_root, "anywhere"));
                EnsureDirectory(_quick);
                var entry = new SaveEntry { id = Guid.NewGuid().ToString("N"), label = label, kept = kept,
                    saved = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), metadata = metadata };
                var pending = Path.Combine(_quick, ".write-" + entry.id);
                var final = Path.Combine(_quick, entry.id);
                Directory.CreateDirectory(pending);
                try
                {
                    System.IO.File.WriteAllBytes(Path.Combine(pending, FileName), bytes);
                    if (thumbnail != null) System.IO.File.WriteAllBytes(Path.Combine(pending, "preview.png"), thumbnail);
                    System.IO.File.WriteAllText(Path.Combine(pending, "save.json"), JsonUtility.ToJson(entry));
                    Directory.Move(pending, final);
                }
                finally { if (Directory.Exists(pending)) Directory.Delete(pending, true); }
                var entries = ReadQuick();
                for (int i = 0, quick = 0; i < entries.Count; ++i)
                    if (!entries[i].Kept && ++quick > 10) Delete(entries[i]);
                SetPaths(entry, final);
                return entry;
            }
        }

        public void Keep(SaveEntry entry, string label)
        {
            lock (_gate)
            {
                var dir = EntryDirectory(entry);
                var sidecar = Path.Combine(dir, "save.json");
                if (!IsPlain(sidecar, false)) throw new IOException("Missing save details.");
                var edited = new SaveEntry { id = entry.id, label = label, kept = true,
                    saved = entry.saved, metadata = entry.metadata };
                var temp = Path.Combine(dir, ".edit-" + Guid.NewGuid().ToString("N"));
                try
                {
                    System.IO.File.WriteAllText(temp, JsonUtility.ToJson(edited));
                    System.IO.File.Replace(temp, sidecar, null);
                }
                finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
            }
        }

        public void Delete(SaveEntry entry)
        {
            lock (_gate)
            {
                var dir = EntryDirectory(entry);
                // Remove the entry from the visible index before cleaning up.
                var discarded = Path.Combine(_quick, ".delete-" + Guid.NewGuid().ToString("N"));
                Directory.Move(dir, discarded);
                Directory.Delete(discarded, true);
            }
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
                    if (stock == null || !int.TryParse(entry.id, out var slot) || slot < 0 || slot > 199)
                        throw new IOException("Invalid stock save slot.");
                    file = Path.Combine(stock, $"ffx_{slot:D3}");
                }
                else file = Path.Combine(EntryDirectory(entry), FileName);
                if (!IsPlain(file, false)) throw new IOException("Missing save file or unsafe path.");
                using var stream = System.IO.File.OpenRead(file);
                if (stream.Length != SaveSize) throw new InvalidDataException("Not an FFX PC save.");
                using var reader = new BinaryReader(stream);
                var bytes = reader.ReadBytes(SaveSize);
                if (bytes.Length != SaveSize) throw new InvalidDataException("The save was truncated.");
                return bytes;
            }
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
                    SetPaths(entry, dir);
                    list.Add(entry);
                }
                catch (ArgumentException) { }
                catch (IOException) { }
            }
            list.Sort((a, b) => { var date = string.CompareOrdinal(b.saved, a.saved); return date != 0 ? date : string.CompareOrdinal(b.id, a.id); });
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
            for (int slot = 0; slot < 200; slot++)
            {
                var file = Path.Combine(directory, $"ffx_{slot:D3}");
                if (!IsPlain(file, false) || new FileInfo(file).Length != SaveSize) continue;
                list.Add(new SaveEntry { Stock = true, Classic = classic, File = file,
                    id = slot.ToString(CultureInfo.InvariantCulture), label = slot == 0 ? "Autosave" : $"Save {slot}",
                    saved = System.IO.File.GetLastWriteTimeUtc(file).ToString("O", CultureInfo.InvariantCulture) });
            }
        }
    }
}
