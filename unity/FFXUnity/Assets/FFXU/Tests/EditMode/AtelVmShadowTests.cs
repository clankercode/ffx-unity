// FFXU (lane C2, atel-vm): the atelVm checkpoint under Unity's runtime, on the record ffx-rust's interpreter made in the
// native crate's test (game/FFXU.Game.Tests/Fixtures/atel-shadow.bin).
#nullable enable
using System;
using System.IO;
using FFXU.Api;
using FFXU.Game.Atel.Vm;
using FFXU.Shadow;
using NUnit.Framework;
using UnityEngine;

public sealed class AtelVmShadowTests
{
    private static byte[] Fixture() => File.ReadAllBytes(Path.Combine(Application.dataPath, "..", "..", "..",
        "game", "FFXU.Game.Tests", "Fixtures", "atel-shadow.bin"));

    private sealed class Native : IShadowNative
    {
        public byte[] Log = Array.Empty<byte>();
        public string AtelDisasm(string which) => "";
        public string? MessageText(uint update, uint window, string language) => null;
        public int BattleView(ref byte[] buffer) => 0;
        public int BattleCameras(byte[] buffer) => 0;
        public bool RequestBattle(int field, int group, int formation) => false;
        public int AtelWorkers(ref byte[] buffer) => 0;
        public int AtelShadowLog(uint update, ref byte[] buffer)
        {
            if (Log.Length == 0) return 0;
            if (buffer.Length < Log.Length) buffer = new byte[Log.Length];
            Array.Copy(Log, buffer, Log.Length);
            return Log.Length;
        }
    }

    private static (ShadowReport, AtelVmCheckpoint) Run(byte[] log, long plant)
    {
        var r = new ShadowReport();
        var c = new ShadowContext(r, new ShadowSources(_ => throw new Exception("no archive")), new Native { Log = log })
        {
            Snapshot = new Snapshot { Update = 5 },
        };
        var cp = new AtelVmCheckpoint(lockstep: false, plantAt: plant);
        Assert.That(cp.Observe(c), Is.True);
        cp.Finish(c);
        return (r, cp);
    }

    [Test]
    public void TheRecordReplaysUnderUnitysRuntime()
    {
        var (r, cp) = Run(Fixture(), -1);
        Assert.That(r.Mismatches, Is.EqualTo(0), r.ToJson());
        Assert.That(r.Matches, Is.EqualTo(2));
        Assert.That(r.Run["atelVm.instructions"], Is.EqualTo("9"));
        Assert.That(r.Run["atelVm.nativesReplayed"], Is.EqualTo("1"));
        Assert.That(cp.Replay.Calls, Is.EqualTo(2));
        Assert.That(r.Run["atelVm.reseed"], Is.EqualTo("off"));
        Assert.That(r.Run["atelVm.reseeds"], Is.EqualTo("0"));
        Assert.That(long.Parse(r.Run["atelVm.computedBytes"]), Is.GreaterThan(0));
        // the fixture's native writes nothing and Script_FinishNative's push is the VM's own: nothing taken from calls
        Assert.That(r.Run["atelVm.takenBytes.call"], Is.EqualTo("0"));
        Assert.That(long.Parse(r.Run["atelVm.takenResults"]), Is.GreaterThan(0));
        Assert.That(r.Run["atelVm.overlapBytes"], Is.EqualTo("0"));
        Assert.That(r.Run["atelVm.perUpdate"], Does.StartWith("computed "));
    }

    [Test]
    public void APlantedMismatchIsReportedWithItsPathAndTrail()
    {
        var (r, _) = Run(Fixture(), 0);
        Assert.That(r.Mismatches, Is.EqualTo(1));
        Assert.That(r.Run["atelVm.reseeds"], Is.EqualTo("0"));
        Assert.That(long.Parse(r.Run["atelVm.takenBytes.resync"]), Is.GreaterThan(0));
        var f = r.Fields["atelVm.ctrl.worker.local"].FirstMismatch!;
        Assert.That(f.Field, Is.EqualTo("atelVm.ctrl[0].worker[0].local[0x0]"));
        Assert.That(r.Run["atelVm.firstMismatch"], Does.Contain("last instructions: 00341000"));
        // the run total names the update the mismatch was in, and the plant is noted once
        Assert.That(r.Run["atelVm.firstMismatch"], Does.StartWith("atelVm: first mismatch at update 5 "));
        var json = r.ToJson();
        Assert.That(json.Split("atelVm: planted at update").Length - 1, Is.EqualTo(1), json);
    }

    [Test]
    public void NoRecordIsMissingNotAMismatch()
    {
        var r = new ShadowReport();
        var c = new ShadowContext(r, new ShadowSources(_ => throw new Exception()), null) { Snapshot = new Snapshot { Update = 1 } };
        var cp = new AtelVmCheckpoint(false, -1);
        cp.Observe(c);
        Assert.That((r.Mismatches, r.Missing), Is.EqualTo((0, 1)));
    }

    [Test]
    public void FieldsDropTheirIndices()
    {
        Assert.That(AtelVmCheckpoint.Field("ctrl[0].worker[3].level[1].pc"), Is.EqualTo("ctrl.worker.level.pc"));
        Assert.That(AtelVmCheckpoint.Field("0x01326b28"), Is.EqualTo("memory"));
    }
}
