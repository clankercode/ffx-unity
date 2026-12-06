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
    private static readonly string FixturePath = Path.Combine("game", "FFXU.Game.Tests", "Fixtures", "atel-shadow.bin");

    // The checkout's root is the first folder above the project that holds the fixture: tools/unity.sh runs the
    // tests in a mirror under .scratch/unity-mirror/, so a fixed "../../.." from Assets lands inside .scratch.
    private static byte[] Fixture()
    {
        for (var dir = new DirectoryInfo(Application.dataPath); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, FixturePath);
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }
        throw new FileNotFoundException($"{FixturePath} not found above {Application.dataPath}");
    }

    private sealed class Native : IShadowNative
    {
        public byte[] Log = Array.Empty<byte>();
        public byte[] Workers = Array.Empty<byte>();
        public string AtelDisasm(string which) => "";
        public string? MessageText(uint update, uint window, string language) => null;
        public int BattleView(ref byte[] buffer) => 0;
        public int BattleCameras(byte[] buffer) => 0;
        public bool RequestBattle(int field, int group, int formation) => false;
        public int AtelWorkers(ref byte[] buffer)
        {
            if (Workers.Length == 0) return 0;
            if (buffer.Length < Workers.Length) buffer = new byte[Workers.Length];
            Array.Copy(Workers, buffer, Workers.Length);
            return Workers.Length;
        }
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
    public void LockstepComparesWorkersAgainstAtlw()
    {
        // Build a 1-worker ATLW packet matching the fixture's worker 0 after replay (W0 = 0x00300000, pc = 0x00341014)
        byte[] BuildAtlw(uint pc)
        {
            var buf = new byte[16 + 24];
            buf[0] = (byte)'A'; buf[1] = (byte)'T'; buf[2] = (byte)'L'; buf[3] = (byte)'W';
            BitConverter.GetBytes(1UL).CopyTo(buf, 4);
            BitConverter.GetBytes(1u).CopyTo(buf, 12);
            buf[16 + 0] = 0; // controller 0
            buf[16 + 1] = 0; // level 0
            buf[16 + 2] = 0; // wait 0
            buf[16 + 3] = 1; // has_instruction
            BitConverter.GetBytes((ushort)0).CopyTo(buf, 16 + 4); // index 0
            BitConverter.GetBytes((ushort)0).CopyTo(buf, 16 + 6); // entry 0
            BitConverter.GetBytes(pc).CopyTo(buf, 16 + 8);
            BitConverter.GetBytes(0xffffffffu).CopyTo(buf, 16 + 12);
            BitConverter.GetBytes(0x00300000u).CopyTo(buf, 16 + 20); // worker address
            return buf;
        }

        var rOk = new ShadowReport();
        var nOk = new Native { Log = Fixture(), Workers = BuildAtlw(0x00341014u) };
        var cOk = new ShadowContext(rOk, new ShadowSources(_ => throw new Exception("no archive")), nOk) { Snapshot = new Snapshot { Update = 5 } };
        var cpOk = new AtelVmCheckpoint(lockstep: true, plantAt: -1);
        Assert.That(cpOk.Observe(cOk), Is.True);
        cpOk.Finish(cOk);
        Assert.That(rOk.Mismatches, Is.EqualTo(0), rOk.ToJson());
        Assert.That(rOk.Run["atelVm.workerChecks"], Is.EqualTo("1"));
        Assert.That(rOk.Run["atelVm.opcodesSeen"], Is.EqualTo("14,20,2e,35"));

        var rBad = new ShadowReport();
        var nBad = new Native { Log = Fixture(), Workers = BuildAtlw(0x00341018u) };
        var cBad = new ShadowContext(rBad, new ShadowSources(_ => throw new Exception("no archive")), nBad) { Snapshot = new Snapshot { Update = 5 } };
        var cpBad = new AtelVmCheckpoint(lockstep: true, plantAt: -1);
        Assert.That(cpBad.Observe(cBad), Is.True);
        cpBad.Finish(cBad);
        Assert.That(rBad.Mismatches, Is.EqualTo(1));
        Assert.That(rBad.Fields["atelVm.worker.pc"].FirstMismatch!.Field, Is.EqualTo("atelVm.ctrl[0].worker[0].level[0].pc"));
    }

    [Test]
    public void FieldsDropTheirIndices()
    {
        Assert.That(AtelVmCheckpoint.Field("ctrl[0].worker[3].level[1].pc"), Is.EqualTo("ctrl.worker.level.pc"));
        Assert.That(AtelVmCheckpoint.Field("0x01326b28"), Is.EqualTo("memory"));
    }
}
