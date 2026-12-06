using System;
using System.IO;
using FFXU.Game.Atel.Vm;
using Xunit;

namespace FFXU.Game.Tests;

/// <summary>Lane C2 (atel-vm): the C# VM replays a record ffx-rust's own interpreter made
/// (<c>native/ffx-unity-core/src/atel_shadow.rs</c>'s test world: 2 + 3 into a variable, a native that waits one poll,
/// its result + 1).</summary>
public sealed class AtelReplayTests
{
    private static byte[] Fixture() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "atel-shadow.bin"));

    [Fact]
    public void TheRecordReplaysExactly()
    {
        var log = Fixture();
        var replay = new AtelLogReplay();
        bool ok = replay.Replay(log, log.Length);
        Assert.True(ok, string.Join("; ", replay.LastMismatches));
        Assert.Equal(2, replay.Calls);
        Assert.Equal(2, replay.Matched);
        Assert.Equal(9, replay.Instructions);
        Assert.Equal(1, replay.NativesReplayed);
        Assert.True(replay.LinesCompared > 0);
        // what the VM proved itself vs. what it took: the native handler writes nothing here, and Script_FinishNative's
        // push of its result (7) is the interpreter's own, so nothing is taken from calls or from outside the run
        var t = replay.Last;
        Assert.True(t.ComputedBytes > 0);
        Assert.True(t.NewBytes > 0);
        Assert.Equal(0, t.CallBytes + t.OutsideBytes);
        Assert.True(t.ResultFields > 0);
        Assert.Equal(0, t.ResyncBytes);
        Assert.Equal(0, t.OverlapBytes);
        Assert.Equal(9, t.InstructionFields);
        Assert.Equal(0, replay.Reseeds);
    }

    [Fact]
    public void TheMemoryIsKeptAndOutsideChangesAreCountedApart()
    {
        var log = Fixture();
        var replay = new AtelLogReplay();
        Assert.True(replay.Replay(log, log.Length));
        long newFirst = replay.Last.NewBytes;
        // the same update again: the VM's memory now holds var 0 = 8 and the native's state; the record's first
        // seeds say 0, as if the engine had reset them between runs
        Assert.True(replay.Replay(log, log.Length), string.Join("; ", replay.LastMismatches));
        Assert.True(replay.Last.OutsideBytes > 0);
        Assert.True(replay.Last.NewBytes < newFirst);
        Assert.Equal(0, replay.Last.OverlapBytes);
    }

    [Fact]
    public void ANativeWritingOverTheInterpretersBytesIsReported()
    {
        var log = Fixture();
        // after the native starts, the game says var 0 (worker +0x48, written by the interpreter's store) became 6
        const uint line = 0x0030_0040;
        int w = FindLine(log, (byte)'W', line);
        var a = new byte[1 + 4 + AtelLog.Line];
        a[0] = (byte)'A';
        BitConverter.GetBytes(line).CopyTo(a, 1);
        Array.Copy(log, w + 5, a, 5, AtelLog.Line);
        a[5 + 8] = 6;
        int n = Find(log, (byte)'N');
        var edited = new byte[log.Length + a.Length];
        const int nLen = 1 + 20; // N: tag, id, worker, args, stack, EAX
        Array.Copy(log, edited, n + nLen);
        a.CopyTo(edited, n + nLen);
        Array.Copy(log, n + nLen, edited, n + nLen + a.Length, log.Length - n - nLen);
        var replay = new AtelLogReplay();
        Assert.True(replay.Replay(edited, edited.Length), string.Join("; ", replay.LastMismatches));
        Assert.Equal(1, replay.Last.OverlapBytes);
        Assert.Single(replay.Overlaps);
        Assert.Equal("ctrl[0].worker[0].local[0x0]", replay.Overlaps[0].Field);
        Assert.Contains("start 0x1001", replay.Overlaps[0].External);
    }

    [Fact]
    public void TheDebugReseedStillReplays()
    {
        var log = Fixture();
        var replay = new AtelLogReplay { Reseed = true };
        Assert.True(replay.Replay(log, log.Length), string.Join("; ", replay.LastMismatches));
        Assert.True(replay.Reseeds >= 2);
        Assert.Equal(0, replay.Last.TakenBytes);
    }

    [Fact]
    public void APlantedFlipIsTheFirstMismatchWithItsTrail()
    {
        var log = Fixture();
        var replay = new AtelLogReplay();
        replay.Vm.PlantAt = 0;
        Assert.False(replay.Replay(log, log.Length));
        var m = replay.First!;
        Assert.Equal("ctrl[0].worker[0].local[0x0]", m.Field);
        Assert.Contains("Script_Run", m.Call);
        Assert.NotEmpty(m.Trail);
        Assert.NotNull(replay.Vm.Planted);
        // the rest of the call's lines put the VM's memory right (counted apart), so the second call matches again
        Assert.Equal(1, replay.Matched);
        Assert.Equal(1, replay.Mismatched);
        Assert.True(replay.Last.ResyncBytes > 0);
        Assert.Equal(0, replay.Reseeds);
    }

    [Fact]
    public void AChangedNativeArgumentIsCaught()
    {
        var log = Fixture();
        int at = Find(log, (byte)'N');
        log[at + 1] ^= 1; // the native id
        var replay = new AtelLogReplay();
        Assert.False(replay.Replay(log, log.Length));
        Assert.Equal("native.args", replay.First!.Field);
        Assert.Contains("start 0x1001", replay.First.CSharp);
    }

    [Fact]
    public void AChangedNativeFinishArgumentIsCaught()
    {
        var log = Fixture();
        int at = Find(log, (byte)'F');
        log[at + 1] ^= 1; // the native id on F (past N and P in the stream)
        var replay = new AtelLogReplay();
        Assert.False(replay.Replay(log, log.Length));
        Assert.Equal("native.args", replay.First!.Field);
        Assert.Contains("finish 0x1001", replay.First.CSharp);
    }

    [Fact]
    public void BrokenLogsAreRefused()
    {
        Assert.Throws<FormatException>(() => AtelLog.Parse(new byte[] { (byte)'Q' }));
        Assert.Throws<FormatException>(() => AtelLog.Parse(new byte[] { (byte)'R', 1, 2 }));
    }

    /// <summary>The first <paramref name="tag"/> line record for <paramref name="line"/>.</summary>
    private static int FindLine(byte[] log, byte tag, uint line)
    {
        int i = 0;
        foreach (var r in AtelLog.Parse(log))
        {
            if (r.Tag == tag && r.A == line) return OffsetOf(log, r, i);
            i++;
        }
        throw new InvalidOperationException("no such line");
    }

    /// <summary>The first record with tag <paramref name="tag"/> (walking the records, not the bytes).</summary>
    private static int Find(byte[] log, byte tag)
    {
        int i = 0;
        foreach (var r in AtelLog.Parse(log))
        {
            if (r.Tag == tag) return OffsetOf(log, r, i);
            i++;
        }
        throw new InvalidOperationException("no such record");
    }

    private static int OffsetOf(byte[] log, AtelLogRecord target, int index)
    {
        int at = 0, n = 0;
        foreach (var r in AtelLog.Parse(log))
        {
            if (n == index) return at;
            at += 1 + r.Tag switch
            {
                (byte)'R' => 12, (byte)'D' => 8, (byte)'S' or (byte)'W' or (byte)'A' => 4 + AtelLog.Line,
                (byte)'I' or (byte)'E' => 4, (byte)'N' => 20, (byte)'F' => 21, (byte)'P' => 13,
                (byte)'C' => 5 + 4 * r.Count + 4, _ => 0,
            };
            n++;
        }
        throw new InvalidOperationException();
    }
}
