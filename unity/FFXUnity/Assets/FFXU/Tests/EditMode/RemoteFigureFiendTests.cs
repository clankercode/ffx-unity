// FFXU (lane mp-fiends-host): the fiends among the figures mods show (RemoteFigures, RemoteFigureStage): which ids are one,
// how many there may be beside the party's figures, the file their stance comes from, and how they are posed.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class RemoteFigureFiendTests
{
    [SetUp, TearDown]
    public void Reset()
    {
        RemoteFigures.ResetForTest();
        FiendStance.ResetForTest();
    }

    private static RemoteFigure Fiend(string owner = "a", int id = 9)
    {
        var f = RemoteFigures.AddFiend(owner, id, out string why);
        Assert.That(f, Is.Not.Null, why);
        return f!;
    }

    [Test]
    public void OnlyANumberOfThreeDigitsIsAFiendAndItsModelIsMadeOfNothingElse()
    {
        foreach (int bad in new[] { 0, -1, 1000, int.MinValue, int.MaxValue, 0x1009 })
        {
            Assert.That(RemoteFigures.AddFiend("a", bad, out string why), Is.Null, bad.ToString());
            Assert.That(why, Is.EqualTo("fiend must be 1 to 999"));
            Assert.That(RemoteFigures.FiendModel(bad), Is.Empty);
        }
        Assert.That(RemoteFigures.All, Is.Empty);
        for (int id = 1; id <= RemoteFigures.MaxFiend; id++)
            Assert.That(RemoteFigures.FiendModel(id), Does.Match("^m[0-9]{3}$"), id.ToString());
        Assert.That(RemoteFigures.FiendModel(9), Is.EqualTo("m009"));
        Assert.That(RemoteFigures.FiendModel(346), Is.EqualTo("m346"));
        Assert.That(RemoteFigures.FiendModel(9), Is.SameAs(RemoteFigures.FiendModel(9)), "made once: it is asked for every frame");
    }

    [Test]
    public void FiendsAndPartyMembersAreCountedApart()
    {
        for (int i = 0; i < 16; i++) Fiend("a", i + 1);
        Assert.That(RemoteFigures.AddFiend("a", 1, out string why), Is.Null, "the seventeenth of one mod");
        Assert.That(why, Is.EqualTo("too many figures"));
        for (int i = 0; i < 8; i++) Assert.That(RemoteFigures.Add("a", 1, out why), Is.Not.Null, "its eight party members still fit: " + why);
        Assert.That(RemoteFigures.Add("a", 1, out _), Is.Null);
        for (int i = 0; i < 8; i++) Fiend("b");
        Assert.That(RemoteFigures.AddFiend("b", 1, out why), Is.Null, "24 over all mods");
        Assert.That(why, Is.EqualTo("too many figures"));
        for (int i = 0; i < 8; i++) Assert.That(RemoteFigures.Add("b", 1, out why), Is.Not.Null, why);
        RemoteFigures.Remove(RemoteFigures.All[0]);
        Fiend("b");
        RemoteFigures.RemoveOwner("a");
        foreach (var f in RemoteFigures.All) Assert.That(f.Owner, Is.EqualTo("b"));
        Assert.That(RemoteFigures.All.Count, Is.EqualTo(17));
    }

    [Test]
    public void AFiendIsShownAndHiddenByTheRulesOfEveryFigure()
    {
        var f = Fiend();
        var scene = new RemoteFigures.Scene { FieldRoom = true, Playing = true, Room = 20 };
        Assert.That(RemoteFigures.Shown(f, scene), Is.False, "no pose yet");
        Assert.That(f.Playout.Push(new RemotePose { T = 1, Room = 20, Gait = 0 }, 1, out string why), Is.True, why);
        Assert.That(RemoteFigures.Shown(f, scene), Is.True);
        scene.Battle = true;
        Assert.That(RemoteFigures.Shown(f, scene), Is.False, "battle");
        scene.Battle = false; scene.Room = 21;
        Assert.That(RemoteFigures.Shown(f, scene), Is.False, "another room");
    }

    // ---- the stance -------------------------------------------------------------------------------------------------

    private static void Put(byte[] b, int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);

    /// <summary>A model file's head whose system motion table names <paramref name="id"/> for standing.</summary>
    private static byte[] Chr(uint id, float scale = 10f, uint motions = 0xac)
    {
        var b = new byte[0x800];
        Put(b, 0x40, 0x100);
        Put(b, 0x44, motions);
        Put(b, 0x58, 0x600);
        Put(b, 0x100 + 0x10 * 4, id);
        BitConverter.GetBytes(scale).CopyTo(b, 0x620);
        return b;
    }

    [TestCase(0x10021005u, "m002", 0x1005)]
    [TestCase(0x30011000u, "s001", 0x1000)]
    [TestCase(0x00041006u, "c004", 0x1006)]
    [TestCase(0x600410e5u, "k004", 0x10e5)]
    public void AStanceMayBeAnotherModelsMotion(uint id, string owner, int motion)
    {
        Assert.That(FiendStance.Named(Chr(id), out string who, out int what, out float scale), Is.True);
        Assert.That((who, what, scale), Is.EqualTo((owner, motion, 1f)));
    }

    [Test]
    public void AFileThatNamesNoStanceIsReadWithoutHarm()
    {
        foreach (uint none in new[] { 0u, 0x70011000u, 0xffffffffu, 0x10001005u, 0x13e81005u, 0x10020fffu })
            Assert.That(FiendStance.Named(Chr(none), out _, out _, out _), Is.False, none.ToString("x"));
        Assert.That(FiendStance.Named(Chr(0x10021005, motions: 0x10), out _, out _, out _), Is.False, "a table that ends before it");
        var far = Chr(0x10021005);
        Put(far, 0x40, 0xfffffff0);
        Assert.That(FiendStance.Named(far, out _, out _, out _), Is.False, "a table outside the file");
        for (int n = 0; n < 0x80; n++) Assert.That(FiendStance.Named(new byte[n], out _, out _, out _), Is.False);
        Assert.That(FiendStance.Named(Chr(0x109f1000, 100f), out _, out _, out float scale), Is.True);
        Assert.That(scale, Is.EqualTo(10f), "the one model whose file has another scale");
        foreach (float odd in new[] { float.NaN, float.PositiveInfinity, -10f, 0f, 1e9f })
        {
            Assert.That(FiendStance.Named(Chr(0x10021005, odd), out _, out _, out scale), Is.True);
            Assert.That(scale, Is.EqualTo(1f), odd.ToString());
        }
    }

    /// <summary>A skeleton as FfxGame.ClassicCharacterSkeleton answers it, of these parents.</summary>
    private static string Skeleton(params int[] parents) =>
        "[" + string.Join(",", Array.ConvertAll(parents, p => "{\"parent\":" + p + ",\"r\":[0.0,90.0,0.0],\"s\":[1.0,1.0,1.0],\"t\":[0.0,-1.5,0.0]}")) + "]";

    [Test]
    public void AStanceIsOnlyPlayedOnBonesInItsOwnersOrder()
    {
        string own = Skeleton(-1, 0, 1, 2, 1, 4);
        Assert.That(FiendStance.Fits(own, own), Is.True);
        Assert.That(FiendStance.Fits(Skeleton(-1, 0, 1, 2, 1, 4, 5, 6), own), Is.True, "bones of its own at the end: they rest");
        Assert.That(FiendStance.Fits(Skeleton(-1, 0, 1, 2), own), Is.True, "a clip's bones past the skeleton's are not looked at");
        Assert.That(FiendStance.Fits(Skeleton(-1, 0, 1, 1, 3, 4), own), Is.False, "an arm where its owner has a leg (m248, m249, m250)");
        Assert.That(FiendStance.Fits(Skeleton(-1, 0, 1, 2, 1, 14), own), Is.False, "the whole number counts");
        foreach (string none in new[] { "", "[]", "null", "[{\"parent\":" })
        {
            Assert.That(FiendStance.Fits(none, own), Is.False, none);
            Assert.That(FiendStance.Fits(own, none), Is.False, none);
        }
    }

    /// <summary>A small archive in the game's format: each file one block, packed or as it is.</summary>
    private static void Archive(string at, params (string Path, byte[] Data, bool Packed)[] files)
    {
        byte[] Pack(byte[] data)
        {
            using var to = new MemoryStream();
            to.WriteByte(0x78); to.WriteByte(0xda);
            using (var d = new DeflateStream(to, System.IO.Compression.CompressionLevel.Optimal, true)) d.Write(data, 0, data.Length);
            to.Write(new byte[4], 0, 4); // its checksum, which a reader of the head never comes to
            return to.ToArray();
        }
        var names = new MemoryStream();
        var data = new List<byte[]>();
        var starts = new List<long>();
        foreach (var f in files)
        {
            starts.Add(names.Length);
            var n = Encoding.UTF8.GetBytes(f.Path + "\0");
            names.Write(n, 0, n.Length);
            data.Add(f.Packed ? Pack(f.Data) : f.Data);
        }
        long head = 16 + files.Length * 48L + 4 + names.Length + files.Length * 2;
        using var w = new BinaryWriter(File.Create(at));
        w.Write(0x4b595253u); w.Write((uint)head); w.Write((uint)files.Length); w.Write(0u);
        using (var md5 = MD5.Create()) foreach (var f in files) w.Write(md5.ComputeHash(Encoding.UTF8.GetBytes(f.Path)));
        long offset = head;
        for (int i = 0; i < files.Length; i++)
        {
            w.Write((uint)i); w.Write(0u); w.Write((long)files[i].Data.Length); w.Write(offset); w.Write(starts[i]);
            offset += data[i].Length;
        }
        w.Write((uint)(4 + names.Length)); w.Write(names.ToArray());
        foreach (var d in data) w.Write((ushort)d.Length);
        foreach (var d in data) w.Write(d);
    }

    [Test]
    public void OneFilesHeadIsReadOutOfAnArchive()
    {
        string at = Path.Combine(Path.GetTempPath(), "ffxu-fiend-" + Guid.NewGuid().ToString("N") + ".vbf");
        try
        {
            var packed = new byte[40000];
            for (int i = 0; i < packed.Length; i++) packed[i] = (byte)(i * 7 >> 3);
            Archive(at, ("a/one.chr", new byte[] { 1, 2, 3 }, false), ("a/two.chr", packed, true), ("a/last.chr", new byte[] { 9 }, false));
            Assert.That(FiendStance.ArchiveHead(at, "a/one.chr", 100), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(FiendStance.ArchiveHead(at, "a/two.chr", 5000), Is.EqualTo(new ArraySegment<byte>(packed, 0, 5000)));
            Assert.That(FiendStance.ArchiveHead(at, "a/last.chr", 100), Is.EqualTo(new byte[] { 9 }));
            Assert.That(FiendStance.ArchiveHead(at, "a/none.chr", 100), Is.Null);
            File.WriteAllBytes(at, new byte[64]);
            Assert.That(FiendStance.ArchiveHead(at, "a/one.chr", 100), Is.Null, "no archive of the game");
        }
        finally { File.Delete(at); }
    }

    [Test]
    public void EveryMonsterOfTheGameNamesAStanceOrNone()
    {
        string? game = Paths.Game;
        string archive = string.IsNullOrEmpty(game) ? "" : Path.Combine(game!, "data", "FFX_Data.vbf");
        if (!File.Exists(archive)) Assert.Ignore("FFX_GAME_DIR not available in this test environment");
        int files = 0, named = 0;
        for (int id = 1; id <= 346; id++)
        {
            string model = RemoteFigures.FiendModel(id);
            var chr = FiendStance.ArchiveHead(archive, "ffx_ps2/ffx/master/jppc/chr/mon/" + model + "/mdl/" + model + ".chr", FiendStance.HeadBytes);
            if (chr == null) continue;
            files++;
            if (FiendStance.Named(chr, out string owner, out int motion, out _)) named++;
            if (id == 9) Assert.That((owner, motion), Is.EqualTo(("m010", 0x1000)), "it stands as its kind does");
        }
        Assert.That((files, named), Is.EqualTo((340, 316)));
    }

    [Test]
    public void AStanceIsReadOnceOnAWorkerAndAFailureIsTheRestPose()
    {
        int reads = 0, main = System.Threading.Thread.CurrentThread.ManagedThreadId, on = main;
        var clip = new ReserveIdle.Clip(1, 1, 30f, new float[ReserveIdle.Clip.Stride]);
        FiendStance.ReadForTest = id =>
        {
            System.Threading.Interlocked.Increment(ref reads);
            on = System.Threading.Thread.CurrentThread.ManagedThreadId;
            return id == 9 ? clip : throw new IOException("no such file");
        };
        ReserveIdle.Clip? Wait(int id)
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            ReserveIdle.Clip? got;
            while (!FiendStance.TryRead(id, out got))
            {
                Assert.That(DateTime.UtcNow, Is.LessThan(until), "it is never read");
                System.Threading.Thread.Sleep(1);
            }
            return got;
        }
        Assert.That(FiendStance.TryRead(9, out _), Is.False, "never waited for");
        Assert.That(Wait(9), Is.SameAs(clip));
        Assert.That(Wait(9), Is.SameAs(clip));
        Assert.That(Wait(10), Is.Null);
        Assert.That(Wait(10), Is.Null, "and not tried again on every frame");
        Assert.That(reads, Is.EqualTo(2));
        Assert.That(on, Is.Not.EqualTo(main));
    }

    // ---- the picture ------------------------------------------------------------------------------------------------

    [Test]
    public void AFiendIsPosedByItsStanceAndWithoutOneStaysInItsRestPose()
    {
        var root = new GameObject("m009");
        var mesh = new Mesh();
        try
        {
            var bone = new GameObject("SkeletonNode_0").transform;
            bone.SetParent(root.transform, false);
            bone.localPosition = new Vector3(0f, 3f, 0f);
            var skin = new GameObject("skin").AddComponent<SkinnedMeshRenderer>();
            skin.transform.SetParent(root.transform, false);
            skin.bones = new[] { bone };
            var model = new ClassicLibrary.Instance(root);
            model.Parts.Add(new ClassicLibrary.Part(skin, mesh, MeshExtras.OfModel(0), 0, 0));
            var bones = new StateView3D.BoneDriver(model);
            var v = new float[2 * ReserveIdle.Clip.Stride];
            for (int f = 0; f < 2; f++)
            {
                int o = f * ReserveIdle.Clip.Stride;
                v[o + 1] = 10f + f * 2f;
                v[o + 6] = v[o + 7] = v[o + 8] = v[o + 9] = 1f;
            }
            var clip = new ReserveIdle.Clip(2, 1, 1f, v);
            RemoteFigureStage.PoseFiend(bones, null, 5.0);
            Assert.That(bone.localPosition.y, Is.EqualTo(3f));
            RemoteFigureStage.PoseFiend(bones, clip, 0.5);
            Assert.That(bone.localPosition.y, Is.EqualTo(11f).Within(1e-4f), "between two frames of the clip");
            RemoteFigureStage.PoseFiend(bones, clip, 200.5);
            Assert.That(bone.localPosition.y, Is.EqualTo(11f).Within(1e-3f), "and round again");

            double at = 0;
            long bytes = FFXU.Tests.Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                for (int i = 0; i < 200; i++) RemoteFigureStage.PoseFiend(bones, clip, at += 0.016);
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            if (bytes >= 0) Assert.That(bytes, Is.Zero, "a frame of a fiend makes no garbage");
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void AFiendAtRestStandsOnTheGroundAndNotInIt()
    {
        var root = new GameObject("m249");
        try
        {
            var clip = new ReserveIdle.Clip(1, 1, 30f, new float[ReserveIdle.Clip.Stride]);
            // its origin is at its hips: 8 of its 14 are under it
            var made = new ClassicLibrary.Instance(root) { HasLocalBounds = true, LocalBounds = new Bounds(new Vector3(0f, -1f, 0f), new Vector3(6f, 14f, 4f)) };
            Assert.That(RemoteFigureStage.SetDown(made, null), Is.EqualTo(8f).Within(1e-4f));
            Assert.That(root.transform.localPosition, Is.EqualTo(new Vector3(0f, 8f, 0f)));

            root.transform.localPosition = Vector3.zero;
            Assert.That(RemoteFigureStage.SetDown(made, clip), Is.Zero, "a stance has the feet where they belong");
            made.LocalBounds = new Bounds(new Vector3(0f, 9f, 0f), new Vector3(6f, 14f, 4f));
            Assert.That(RemoteFigureStage.SetDown(made, null), Is.Zero, "one that hangs in the air is left there");
            made.LocalBounds = new Bounds(new Vector3(0f, float.NaN, 0f), Vector3.one);
            Assert.That(RemoteFigureStage.SetDown(made, null), Is.Zero);
            made.LocalBounds = new Bounds(new Vector3(0f, -1f, 0f), Vector3.one);
            made.HasLocalBounds = false;
            Assert.That(RemoteFigureStage.SetDown(made, null), Is.Zero, "its size is not known");
            Assert.That(root.transform.localPosition, Is.EqualTo(Vector3.zero));
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void ALargeFiendIsDrawnWhileAnyOfItIsInThePicture()
    {
        var go = new GameObject("camera");
        try
        {
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 60f; camera.aspect = 1f; camera.nearClipPlane = 1f; camera.farClipPlane = 1000f;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            var at = new Vector3(150f, 0f, 100f);
            Assert.That(RemoteFigureStage.InView(planes, at, Quaternion.identity, "m999"), Is.False, "its size is not known: a person's");
            GameStateView.RegisterModelBounds("m999", new Bounds(Vector3.zero, new Vector3(200f, 60f, 200f)));
            Assert.That(RemoteFigureStage.InView(planes, at, Quaternion.identity, "m999"), Is.True);
            Assert.That(RemoteFigureStage.InView(planes, new Vector3(0f, 0f, -400f), Quaternion.identity, "m999"), Is.False);
            Assert.That(RemoteFigureStage.InView(null, at, Quaternion.identity, "m999"), Is.True);
        }
        finally
        {
            GameStateView.UnregisterModelBounds("m999");
            Object.DestroyImmediate(go);
        }
    }
}
