using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FFXU.Game.Archive;
using FFXU.Game.Atel.Script;
using FFXU.Game.Atel.Text;
using FFXU.Game.Data;
using FFXU.Game.Saves;
using Xunit;

namespace FFXU.Game.Tests;

public sealed class SyntheticTests
{
    [Fact]
    public void VbfReadsRawAndCompressedBlocks()
    {
        const string name = "test/example.bin";
        byte[] raw = Enumerable.Range(0, VbfArchive.BlockSize).Select(i => (byte)i).ToArray();
        byte[] tail = Enumerable.Repeat((byte)13, 125).ToArray();
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(tail);
        byte[] pathBytes = Encoding.UTF8.GetBytes(name + "\0");
        byte[] header = new byte[64 + 4 + pathBytes.Length + 4];
        U32(header, 0, VbfArchive.Magic);
        U32(header, 4, (uint)header.Length);
        U32(header, 8, 1);
        MD5.HashData(Encoding.UTF8.GetBytes(name)).CopyTo(header, 16);
        U32(header, 40, (uint)(raw.Length + tail.Length));
        U32(header, 48, (uint)header.Length);
        U32(header, 64, (uint)(4 + pathBytes.Length));
        pathBytes.CopyTo(header, 68);
        U16(header, header.Length - 2, (ushort)compressed.Length);
        string path = Path.GetTempFileName();
        try
        {
            using (var file = File.Create(path))
            {
                file.Write(header);
                file.Write(raw);
                file.Write(compressed.ToArray());
                file.Write(MD5.HashData(header));
            }
            using var archive = VbfArchive.Open(path);
            Assert.Single(archive.Entries);
            Assert.Null(archive.Find("missing"));
            Assert.Equal(raw.Concat(tail).ToArray(), archive.Read("TEST\\EXAMPLE.BIN"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VbfRejectsAnEntryLargerThanTheArchive()
    {
        // One entry claiming 2 GB - 1 in a 64 KiB archive: rejected before its size is allocated.
        byte[] pathBytes = Encoding.UTF8.GetBytes("x\0");
        byte[] header = new byte[64 + 4 + pathBytes.Length + 2 * 32768];
        U32(header, 0, VbfArchive.Magic);
        U32(header, 4, (uint)header.Length);
        U32(header, 8, 1);
        U32(header, 40, int.MaxValue);
        U32(header, 64, (uint)(4 + pathBytes.Length));
        pathBytes.CopyTo(header, 68);
        string path = Path.GetTempFileName();
        try
        {
            using (var file = File.Create(path)) { file.Write(header); file.Write(MD5.HashData(header)); }
            using var archive = VbfArchive.Open(path);
            Assert.Throws<InvalidDataException>(() => archive.Read(archive.Entries[0]));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ScriptRejectsWorkersSharingAHugeTable()
    {
        // 65535 workers sharing one header whose tables claim 65535 targets: a 512 KiB block that
        // would otherwise allocate tens of GB.
        const int workers = 0xffff;
        int header = 0x38 + 4 * workers, table = header + ScriptBlock.WorkerHeaderLength;
        byte[] b = new byte[table + 4 * 0xffff + 16];
        U32(b, 0x30, (uint)(b.Length - 4));
        U32(b, 0x00, 4);
        U16(b, 0x34, workers);
        for (int w = 0; w < workers; w++) U32(b, 0x38 + 4 * w, (uint)header);
        U16(b, header + 0x08, 0xffff); U32(b, header + 0x20, (uint)table);
        U16(b, header + 0x0a, 0xffff); U32(b, header + 0x24, (uint)table);
        Assert.Throws<ScriptFormatException>(() => ScriptBlock.Parse(b));
        U32(b, 0x38, uint.MaxValue); // a header offset that overflows
        Assert.Throws<ScriptFormatException>(() => ScriptBlock.Parse(b));
    }

    [Fact]
    public void AssemblesAndReadsSyntheticEvent()
    {
        var assembler = new WorkerAssembler(1, 1);
        assembler.Add("e0:\n pushimm -9\n l0:\n end\n");
        var worker = assembler.Finish();
        var image = new ScriptImage();
        image.Workers.Add(new WorkerImage { Type = 2, Code = worker.Code, Entries = worker.Entries, Labels = worker.Labels });
        var bytes = image.Write();
        var container = new byte[64 + bytes.Length];
        Encoding.ASCII.GetBytes("EV01").CopyTo(container, 0);
        U32(container, 4, 64);
        U32(container, 8, uint.MaxValue);
        bytes.CopyTo(container, 64);
        var file = ScriptFile.Parse(container);
        string disasm = Assembly.Disassemble(file.Script);
        Assert.Contains("pushimm -9", disasm);
        Assert.Equal(container, file.ReplaceScript(Assembly.Assemble(file.Script, disasm)).ToArray());
        Assert.Throws<AssemblyException>(() => Assembly.Assemble(file.Script, "worker 0\ne0:\n end"));
        Assert.Throws<ScriptFormatException>(() => ScriptFile.Parse(new byte[4]));
    }

    [Fact]
    public void DecodesMessagesAndAlternateFlags()
    {
        var charset = new Charset(Encoding.UTF8.GetBytes("xyz"), GameLanguage.English);
        var bytes = charset.Encode("xyz{0a:41}x");
        Assert.Equal("xyz{0a:41}x", charset.Decode(bytes));
        var table = new MessageTable(new Message[] { new(bytes, 7, (bytes, 3)), new(null, 0) });
        byte[] file = table.Write();
        var reread = MessageTable.Parse(file);
        Assert.Equal((ushort)3, reread.Messages[0].Alternate!.Value.Flags);
        Assert.Null(reread.Messages[1].Text);
        Assert.Equal(file, reread.Write());
        file[^1] = 1;
        Assert.Throws<InvalidDataException>(() => MessageTable.Parse(file));
    }

    [Fact]
    public void KernelKeepsSparseIdsAndStringAux()
    {
        var file = new byte[44];
        U16(file, 0, 2);
        U16(file, 8, 4); U16(file, 10, 4); U16(file, 12, 4); U16(file, 14, 4); U32(file, 16, 32);
        U16(file, 20, 8); U16(file, 22, 8); U16(file, 24, 4); U16(file, 26, 4); U32(file, 28, 36);
        U16(file, 34, 7); U16(file, 36, 2);
        Encoding.ASCII.GetBytes("hello\0").AsSpan(0, 4).CopyTo(file.AsSpan(40));
        var table = KernelTable.Parse(file);
        Assert.Equal(new ushort[] { 4, 8 }, table.Ids);
        Assert.Null(table.Record(5));
        Assert.Equal(((ushort)0, (ushort)7), table.StringReference(4, 0));
        Assert.Equal("ll", Encoding.ASCII.GetString(table.String(8, 0)!.Value.Span));
        file[28] = 35;
        Assert.Throws<InvalidDataException>(() => KernelTable.Parse(file));
    }

    [Fact]
    public void EncounterBlocksMayBeSharedAndFormationSlotsMayBeEmpty()
    {
        var bytes = new byte[53];
        U32(bytes, 4, 16); U32(bytes, 8, 44); U32(bytes, 12, 53);
        U16(bytes, 16, 5); U16(bytes, 30, 6);
        new byte[] { 1, 1, 1, 13, 0, 4, 3, 7, 0x23 }.CopyTo(bytes, 44);
        var table = EncounterTable.Parse(bytes);
        Assert.Equal(2, table.Fields.Count);
        var formation = Assert.Single(Assert.Single(Assert.Single(table.Blocks)).Formations);
        Assert.Equal((byte)3, formation.Weight);
        Assert.Equal((byte)2, formation.CurrentWeight);
        var container = new byte[16 + 28];
        U32(container, 0, 3); U32(container, 12, 16);
        U16(container, 28, ushort.MaxValue); U16(container, 30, 0x1001);
        var slots = FormationFile.Parse(container).MonsterSlots!;
        Assert.Null(slots[0]);
        Assert.Equal((ushort)0x1001, slots[1]);
        Assert.Throws<InvalidDataException>(() => MonsterFile.Parse(container));
    }

    [Fact]
    public void SavePreservesAllBytesAndChecksBothChecksums()
    {
        byte[] bytes = new byte[SaveFile.FileSize];
        Assert.Equal((ushort)0xffff, SaveFile.Parse(bytes).ComputedChecksum); // TkCRC's entry 255 is zero.
        U16(bytes, 0x40, 123);
        U16(bytes, 0x40 + 0xbec, 987);
        bytes[^1] = 0x75;
        ushort crc = SaveFile.Parse(bytes).ComputedChecksum;
        U16(bytes, 0x1a, crc); U32(bytes, 0x64f4, crc);
        var save = SaveFile.Read(new MemoryStream(bytes));
        Assert.True(save.HasValidChecksum);
        Assert.Equal((ushort)123, save.Map);
        Assert.Equal((ushort)987, save.StoryProgress);
        Assert.Equal((byte)0x75, save.Tail[^1]);
        using var output = new MemoryStream();
        save.Write(output);
        Assert.Equal(bytes, output.ToArray());
        bytes[0x64f6] = 1;
        Assert.False(SaveFile.Parse(bytes).HasValidChecksum);
        Assert.Throws<InvalidDataException>(() => SaveFile.Parse(bytes.AsSpan(1)));
    }

    [Fact]
    public void ViewerSaveReadsTheStateBlockWithoutTheTail()
    {
        byte[] bytes = new byte[ViewerSave.FileSize];
        Assert.Equal(0x64f8, bytes.Length);
        const int s = SaveFile.StateOffset;
        U16(bytes, s + 0xba, 70); U16(bytes, s + 0xb8, 2); U16(bytes, s + 0xbec, 0x7c);
        U32(bytes, s + 0x3d48, 1234);
        bytes[s + 0x3d58] = 0; bytes[s + 0x3d59] = 4; bytes[s + 0x3d5a] = 0xff;
        U16(bytes, s + 0x3ecc + 2 * 3, 0x2001); bytes[s + 0x40cc + 3] = 9;
        int ply = s + 0x55cc + 0x94 * 4;
        U32(bytes, ply + 0x1c, 500); bytes[ply + 0x2c] = 1; bytes[ply + 0x2d] = 7;
        Encoding.ASCII.GetBytes("ab\0").CopyTo(bytes, s + 0x634c + 20 * 4);
        var state = ViewerSave.Parse(bytes).State;
        Assert.Equal((ushort)70, state.ReturnMap);
        Assert.Equal((ushort)2, state.ReturnEntrance);
        Assert.Equal((ushort)0x7c, state.Scenario);
        Assert.Equal(1234u, state.Gil);
        Assert.Equal(new byte[] { 0, 4, 0xff }, state.Frontline.ToArray());
        Assert.Equal((ushort)0x2001, state.ItemId(3));
        Assert.Equal((byte)9, state.ItemCount(3));
        Assert.True(state.Character(4).Joined);
        Assert.Equal(500u, state.Character(4).Hp);
        Assert.Equal((byte)7, state.Character(4).Weapon);
        Assert.False(state.Character(5).Joined);
        Assert.Equal("ab", Encoding.ASCII.GetString(state.Name(4)));
        // a PC save's block reads the same fields
        byte[] pc = new byte[SaveFile.FileSize];
        bytes.CopyTo(pc, 0);
        Assert.Equal(1234u, SaveFile.Parse(pc).Fields.Gil);
        Assert.Equal(1234u, ViewerSave.Parse(pc).State.Gil);
        Assert.Throws<InvalidDataException>(() => ViewerSave.Parse(bytes.AsSpan(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ViewerSave.ArchivePath(0));
        Assert.Equal("ffx_data/gamedata/ps3data/savesforviewer/7", ViewerSave.ArchivePath(7));
    }

    private static void U16(byte[] data, int at, ushort n) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), n);
    private static void U32(byte[] data, int at, uint n) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), n);
}
