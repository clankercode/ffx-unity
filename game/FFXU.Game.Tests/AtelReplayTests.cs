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
        // the second call is replayed from its own seeds: it matches again
        Assert.Equal(1, replay.Matched);
        Assert.Equal(1, replay.Mismatched);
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
    public void BrokenLogsAreRefused()
    {
        Assert.Throws<FormatException>(() => AtelLog.Parse(new byte[] { (byte)'Q' }));
        Assert.Throws<FormatException>(() => AtelLog.Parse(new byte[] { (byte)'R', 1, 2 }));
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
                (byte)'R' => 12, (byte)'D' => 8, (byte)'S' or (byte)'W' => 4 + AtelLog.Line,
                (byte)'I' or (byte)'E' => 4, (byte)'N' or (byte)'F' => 16, (byte)'P' => 13,
                (byte)'C' => 5 + 4 * r.Count + 4, _ => 0,
            };
            n++;
        }
        throw new InvalidOperationException();
    }
}
