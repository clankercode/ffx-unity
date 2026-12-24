// FFXU (lane mp-fiends-host): the motion a fiend stands in, for the fiends mods show in the field (RemoteFigureStage).
// Every monster's model file (.chr) names its motions, and most name another monster's: of the archive's 341 models, 99
// have motions of their own and 316 name a stance that is there. FfxGame.ClassicBattleIdle only answers for a model's own,
// so the name is read here, from the first kilobytes of the .chr in the player's own archive (read-only, on a worker), and
// the clip then comes from its owner through FfxGame.ClassicMotionClip. The other 25 (parts and props) stand in their rest pose,
// and so do the three whose bones are not in their stance's order (Fits).
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace FFXU.Runtime.Field
{
    internal static class FiendStance
    {
        /// <summary>The names lie in the first 0x72c bytes of every monster's file.</summary>
        internal const int HeadBytes = 0x2000;
        /// <summary>The system motion a character stands in, by its place in the table header word 0x40 points at (0x44: how many).
        /// 37 models also name field moves (header word 0x38): 31 of them stand in this one on the field too, six in another
        /// (m112, m124, m153, m235, m250, m323). All are drawn in this one.</summary>
        private const int Stand = 0x10;
        private const int MaxKept = 48;
        private const string Kinds = "cmnswfk";

        private static readonly object Sync = new object();
        private static readonly Dictionary<int, ReserveIdle.Clip?> Kept = new Dictionary<int, ReserveIdle.Clip?>();
        private static readonly HashSet<int> Asked = new HashSet<int>();
        /// <summary>For the tests: replaces the archive (fiend → clip).</summary>
        internal static Func<int, ReserveIdle.Clip?>? ReadForTest;

        /// <summary>
        /// Fiend <paramref name="fiend"/>'s stance without blocking the main thread: false while it is read; true with the clip,
        /// null for a model that names none (its rest pose).
        /// </summary>
        public static bool TryRead(int fiend, out ReserveIdle.Clip? clip)
        {
            lock (Sync)
            {
                if (Kept.TryGetValue(fiend, out clip)) return true;
                if (!Asked.Add(fiend)) return false;
            }
            var host = GameHost.Instance;
            Start(fiend, host != null ? host.GameDirectory : null, host != null ? host.Game : null);
            clip = null;
            return false;
        }

        // a method of its own: its closure is made only when a read starts, not on every call
        private static void Start(int fiend, string? game, Interop.FfxGame? core)
        {
            var read = ReadForTest;
            FrameWorkers.Run(() =>
            {
                ReserveIdle.Clip? found = null;
                try { found = read != null ? read(fiend) : Read(game, core, fiend); }
                catch (Exception) { /* a model file that does not read: the rest pose */ }
                lock (Sync)
                {
                    Asked.Remove(fiend);
                    if (Kept.Count >= MaxKept) Kept.Clear(); // the figures hold on to what they play
                    Kept[fiend] = found;
                }
            });
        }

        internal static void ResetForTest()
        {
            lock (Sync) { Kept.Clear(); Asked.Clear(); }
            ReadForTest = null;
        }

        internal static ReserveIdle.Clip? Read(string? game, Interop.FfxGame? core, int fiend)
        {
            if (game == null || core == null) return null;
            string model = RemoteFigures.FiendModel(fiend);
            byte[]? chr = ArchiveHead(Path.Combine(game, "data", "FFX_Data.vbf"), "ffx_ps2/ffx/master/jppc/chr/mon/" + model + "/mdl/" + model + ".chr", HeadBytes);
            if (chr == null || !Named(chr, out string owner, out int motion, out float scale)) return null;
            if (owner != model && !Fits(core.ClassicCharacterSkeleton(model), core.ClassicCharacterSkeleton(owner))) return null;
            var clip = ReserveIdle.Clip.Parse(Interop.FfxGame.ClassicMotionClip(owner, motion));
            if (clip == null) return null;
            clip.Motion = motion;
            if (scale != 1f)
                for (int i = 0; i < clip.Values.Length; i += ReserveIdle.Clip.Stride)
                    for (int k = 0; k < 3; k++) clip.Values[i + k] *= scale;
            return clip;
        }

        /// <summary>
        /// The stance a <c>.chr</c> names: the model whose motion it is, its number, and by how much its positions are to be scaled
        /// (the file's own scale over the usual 10; one model has 100). False when it names none.
        /// </summary>
        internal static bool Named(byte[] chr, out string owner, out int motion, out float scale)
        {
            owner = "";
            motion = 0;
            scale = 1f;
            uint table = Word(chr, 0x40), id = table != 0 && Word(chr, 0x44) > Stand ? Word(chr, table + 4L * Stand) : 0;
            int kind = (int)(id >> 28), number = (int)(id >> 16 & 0xfff);
            motion = (int)(id & 0xffff);
            if (kind >= Kinds.Length || number is 0 or > 999 || motion < 0x1000) return false;
            owner = Kinds[kind] + number.ToString("000", System.Globalization.CultureInfo.InvariantCulture);
            uint shape = Word(chr, 0x58);
            float own = shape != 0 ? BitConverter.Int32BitsToSingle((int)Word(chr, shape + 0x20L)) : 0f;
            if (own >= 1f && own <= 1000f) scale = own / 10f;
            return true;
        }

        /// <summary>
        /// Whether another model's motion can be played on a skeleton: a clip goes by the bones' numbers, so as far as both go
        /// (a model may have more bones at its end) each bone must hang on the same one. Three monsters' do not (m248 on k004's
        /// motion, m249 and m250 on k014's: a leg's turn would land on an arm). Both as FfxGame.ClassicCharacterSkeleton answers.
        /// </summary>
        internal static bool Fits(string skeleton, string owner)
        {
            int a = 0, b = 0;
            for (int bones = 0; ; bones++)
            {
                bool one = NextParent(skeleton, ref a, out int mine), other = NextParent(owner, ref b, out int its);
                if (!one || !other) return bones > 0;
                if (mine != its) return false;
            }
        }

        /// <summary>The next bone's parent in a skeleton's JSON (-1: a root); false at its end.</summary>
        private static bool NextParent(string json, ref int at, out int parent)
        {
            const string key = "\"parent\":";
            parent = 0;
            int from = json.IndexOf(key, at, StringComparison.Ordinal);
            if (from < 0) return false;
            int end = from += key.Length;
            while (end < json.Length && (json[end] == '-' || json[end] >= '0' && json[end] <= '9')) end++;
            at = end;
            return int.TryParse(json.AsSpan(from, end - from), System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out parent);
        }

        private static uint Word(byte[] b, long at) =>
            at >= 0 && at + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)at)) : 0;

        /// <summary>
        /// The first <paramref name="most"/> bytes of one file of a VBF archive, or null when it has none by that path. Reads
        /// that file's entry and first block, not the archive's whole index (72,000 files), so a fiend costs a worker a few
        /// milliseconds and nothing is kept. The layout: ffx-rust's docs/formats/vbf.md.
        /// </summary>
        internal static byte[]? ArchiveHead(string archive, string path, int most)
        {
            const int digest = 16, record = 32, block = 0x10000;
            using var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            var head = new byte[16];
            if (!Fill(file, 0, head, 16) || Word(head, 0) != 0x4b595253) return null;
            long count = Word(head, 8), index = Find(file, count, path);
            if (index < 0) return null;
            var entry = new byte[record];
            long records = digest + count * digest;
            if (!Fill(file, records + index * record, entry, record)) return null;
            long first = Word(entry, 0), size = BinaryPrimitives.ReadInt64LittleEndian(entry.AsSpan(8)), at = BinaryPrimitives.ReadInt64LittleEndian(entry.AsSpan(16));
            long names = records + count * record;
            if (size <= 0 || !Fill(file, names, head, 4)) return null;
            if (!Fill(file, names + Word(head, 0) + first * 2, head, 2)) return null;
            int stored = BinaryPrimitives.ReadUInt16LittleEndian(head), whole = (int)Math.Min(size, block);
            if (stored == 0) stored = block;
            var packed = new byte[stored];
            if (!Fill(file, at, packed, stored)) return null;
            var bytes = new byte[Math.Min(whole, most)];
            if (stored == whole) { Buffer.BlockCopy(packed, 0, bytes, 0, bytes.Length); return bytes; }
            if (stored < 3) return null;
            // a zlib stream: its two header bytes are skipped, and its checksum lies behind what is read
            using var inflate = new DeflateStream(new MemoryStream(packed, 2, stored - 2), CompressionMode.Decompress);
            return Fill(inflate, bytes, bytes.Length) ? bytes : null;
        }

        /// <summary>A file's place in the archive's index, by its path's MD5; -1 when it is not there.</summary>
        private static long Find(FileStream file, long count, string path)
        {
            using var md5 = new MD5CryptoServiceProvider(); // named, not looked up: IL2CPP
            var want = md5.ComputeHash(Encoding.UTF8.GetBytes(path));
            var part = new byte[0x10000];
            for (long done = 0; done < count;)
            {
                int n = (int)Math.Min(count - done, part.Length / 16);
                if (!Fill(file, 16 + done * 16, part, n * 16)) return -1;
                for (int i = 0; i < n; i++) if (part.AsSpan(i * 16, 16).SequenceEqual(want)) return done + i;
                done += n;
            }
            return -1;
        }

        private static bool Fill(FileStream file, long at, byte[] into, int count)
        {
            if (at < 0 || at + count > file.Length) return false;
            file.Position = at;
            return Fill(file, into, count);
        }

        private static bool Fill(Stream from, byte[] into, int count)
        {
            for (int have = 0; have < count;)
            {
                int n = from.Read(into, have, count - have);
                if (n <= 0) return false;
                have += n;
            }
            return true;
        }
    }
}
