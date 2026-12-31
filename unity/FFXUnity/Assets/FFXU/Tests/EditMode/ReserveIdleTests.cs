// FFXU (lane B145, reserve-pose): the idle a reserve party member plays on the battle's swap screen.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

public sealed class ReserveIdleTests
{
    [TearDown]
    public void Reset() => ReserveIdle.ResetForTests();

    /// <summary>A clip's bytes as the native export writes them; bone b's x translation is frame*10+b, its z rotation turns.</summary>
    private static byte[] ClipBytes(int frames, int bones, float fps = 30f)
    {
        var values = new float[frames * bones * ReserveIdle.Clip.Stride];
        for (int f = 0; f < frames; f++)
            for (int b = 0; b < bones; b++)
            {
                int o = (f * bones + b) * ReserveIdle.Clip.Stride;
                values[o] = f * 10 + b;
                var q = Quaternion.AngleAxis(f * 30f, Vector3.forward);
                values[o + 3] = q.x; values[o + 4] = q.y; values[o + 5] = q.z; values[o + 6] = q.w;
                values[o + 7] = values[o + 8] = values[o + 9] = 1f;
            }
        var bytes = new byte[12 + values.Length * 4];
        BitConverter.GetBytes(frames).CopyTo(bytes, 0);
        BitConverter.GetBytes(bones).CopyTo(bytes, 4);
        BitConverter.GetBytes(fps).CopyTo(bytes, 8);
        Buffer.BlockCopy(values, 0, bytes, 12, values.Length * 4);
        return bytes;
    }

    [Test]
    public void EveryPartyMemberHasABattleIdle()
    {
        foreach (var m in new[] { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" })
            Assert.That(ReserveIdle.BattleIdle(m), Is.GreaterThanOrEqualTo(0x1000), m);
        Assert.That(ReserveIdle.BattleIdle("c009"), Is.EqualTo(-1));
        Assert.That(ReserveIdle.BattleIdle("m009"), Is.EqualTo(-1));
    }

    [Test]
    public void CharacterIdsFollowTheModelName()
    {
        Assert.That(ReserveIdle.CharacterId("c001"), Is.EqualTo(1));
        Assert.That(ReserveIdle.CharacterId("c007"), Is.EqualTo(7));
        Assert.That(ReserveIdle.CharacterId("m009"), Is.EqualTo(0x1009));
        Assert.That(ReserveIdle.CharacterId("x001"), Is.EqualTo(-1));
        Assert.That(ReserveIdle.CharacterId("c01"), Is.EqualTo(-1));
        Assert.That(ReserveIdle.CharacterId("cabc"), Is.EqualTo(-1));
    }

    [Test]
    public void CandidatesAreTheBattleIdleThenTheActorsOwnMotion()
    {
        var into = new List<int>();
        ReserveIdle.Candidates("c004", 0x0004_1028, into);
        Assert.That(into, Is.EqualTo(new[] { 0x1006, 0x1028 }));
        // another character's motion is not in this one's groups
        ReserveIdle.Candidates("c004", 0x0006_1029, into);
        Assert.That(into, Is.EqualTo(new[] { 0x1006 }));
        // the actor already plays its battle idle: once
        ReserveIdle.Candidates("c003", 0x0003_1000, into);
        Assert.That(into, Is.EqualTo(new[] { 0x1000 }));
        // no battle idle known, no motion: nothing (the rest pose)
        ReserveIdle.Candidates("c009", 0, into);
        Assert.That(into, Is.Empty);
    }

    [Test]
    public void ParseRefusesBadBytes()
    {
        Assert.That(ReserveIdle.Clip.Parse(Array.Empty<byte>()), Is.Null);
        Assert.That(ReserveIdle.Clip.Parse(new byte[12]), Is.Null, "no frames");
        var good = ClipBytes(3, 2);
        Assert.That(ReserveIdle.Clip.Parse(good), Is.Not.Null);
        var shortBy = new byte[good.Length - 4];
        Array.Copy(good, shortBy, shortBy.Length);
        Assert.That(ReserveIdle.Clip.Parse(shortBy), Is.Null, "truncated");
        var nan = (byte[])good.Clone();
        BitConverter.GetBytes(float.NaN).CopyTo(nan, 12);
        Assert.That(ReserveIdle.Clip.Parse(nan), Is.Null, "NaN value");
        Assert.That(ReserveIdle.Clip.Parse(ClipBytes(3, 2, fps: 0f)), Is.Null, "zero fps");
    }

    [Test]
    public void SampleBlendsBetweenFramesAndLoopsWithoutASeam()
    {
        var clip = ReserveIdle.Clip.Parse(ClipBytes(4, 2))!;
        Assert.That(clip.Length, Is.EqualTo(4f / 30f).Within(1e-6f));
        // half way between frames 1 and 2 of bone 1: x 11 → 21, mirrored into Unity's space (glTFast's -x)
        clip.Sample(1, 1.5f / 30f, out var p, out var r, out var s);
        Assert.That(p.x, Is.EqualTo(-16f).Within(1e-3f));
        // a turn about +z in glTF is the same turn the other way in Unity's mirrored space
        Assert.That(Quaternion.Angle(r, Quaternion.AngleAxis(-45f, Vector3.forward)), Is.LessThan(0.01f));
        Assert.That(s, Is.EqualTo(Vector3.one));
        // past the last frame the pose blends back into the first, and a whole loop later it is the same again
        clip.Sample(0, 3.5f / 30f, out p, out _, out _);
        Assert.That(p.x, Is.EqualTo(-15f).Within(1e-3f));
        clip.Sample(0, 3.5f / 30f + 2 * clip.Length, out var again, out _, out _);
        Assert.That(again.x, Is.EqualTo(p.x).Within(1e-2f));
        // negative and non-finite times stay in the loop
        Assert.That(clip.Frame(-0.5f / 30f), Is.EqualTo(3.5f).Within(1e-3f));
        Assert.That(clip.Frame(float.NaN), Is.EqualTo(0f));
    }

    [Test]
    public void ForPrefersTheBattleIdleThenTheFieldIdleThenTheRestPose()
    {
        var asked = new List<(string, int)>();
        bool battleThere = true, fieldThere = true;
        ReserveIdle.ReadOverride = (m, n) =>
        {
            asked.Add((m, n));
            if (n == 0x1006 && battleThere) return ClipBytes(5, 3);
            if (n == 0x1028 && fieldThere) return ClipBytes(7, 3);
            return Array.Empty<byte>();
        };
        var clip = ReserveIdle.For("c004", 0x0004_1028);
        Assert.That(clip, Is.Not.Null);
        Assert.That(clip!.Motion, Is.EqualTo(0x1006));
        Assert.That(clip.Kind, Is.EqualTo(0));
        Assert.That(ReserveIdle.Chosen["c004"], Is.EqualTo("c004 0x1006 battle idle"));
        // read once and kept
        Assert.That(ReferenceEquals(ReserveIdle.For("c004", 0x0004_1028), clip), Is.True);
        Assert.That(asked.Count, Is.EqualTo(1));

        ReserveIdle.ResetForTests();
        battleThere = false;
        ReserveIdle.ReadOverride = (m, n) => n == 0x1028 && fieldThere ? ClipBytes(7, 3) : Array.Empty<byte>();
        clip = ReserveIdle.For("c004", 0x0004_1028);
        Assert.That(clip!.Motion, Is.EqualTo(0x1028));
        Assert.That(clip.Kind, Is.EqualTo(1));
        Assert.That(ReserveIdle.Chosen["c004"], Is.EqualTo("c004 0x1028 field idle"));

        ReserveIdle.ResetForTests();
        ReserveIdle.ReadOverride = (m, n) => Array.Empty<byte>();
        Assert.That(ReserveIdle.For("c004", 0x0004_1028), Is.Null);
        Assert.That(ReserveIdle.Chosen["c004"], Is.EqualTo("c004 rest pose (no idle clip)"));
    }

    [Test]
    public void ClockBlendsBetweenUpdatesAtAnySpeedAndHoldsWhilePaused()
    {
        var clock = new ReserveIdle.Clock();
        // Anchor on first frame at 1x
        Assert.That(clock.Advance(10.0, 10.0 + 1.0 / 30.0, blend: true, alpha: 0.0f, paused: false), Is.EqualTo(0.0).Within(1e-6));
        // Mid-update blend at 1x (smooth, no 30 Hz step)
        Assert.That(clock.Advance(10.0, 10.0 + 1.0 / 30.0, blend: true, alpha: 0.5f, paused: false), Is.EqualTo(0.5 / 30.0).Within(1e-6));
        Assert.That(clock.Advance(10.0, 10.0 + 1.0 / 30.0, blend: true, alpha: 1.0f, paused: false), Is.EqualTo(1.0 / 30.0).Within(1e-6));
        // Folded 4x update (4 ticks = 4/30 s in one update) advances 4x as fast, blended smoothly
        double t1 = 10.0 + 1.0 / 30.0;
        double t2 = t1 + 4.0 / 30.0;
        Assert.That(clock.Advance(t1, t2, blend: true, alpha: 0.25f, paused: false), Is.EqualTo(2.0 / 30.0).Within(1e-6));
        Assert.That(clock.Advance(t1, t2, blend: true, alpha: 1.0f, paused: false), Is.EqualTo(5.0 / 30.0).Within(1e-6));
        // Game pause / Esc menu: GameTime keeps running, clock holds steady
        double beforePause = clock.Seconds;
        Assert.That(clock.Advance(t2, t2 + 1.0 / 30.0, blend: true, alpha: 0.5f, paused: true), Is.EqualTo(beforePause).Within(1e-6));
        Assert.That(clock.Advance(t2 + 1.0 / 30.0, t2 + 2.0 / 30.0, blend: true, alpha: 1.0f, paused: true), Is.EqualTo(beforePause).Within(1e-6));
        // Unpause: resumes smoothly from the held point with no jump across the paused time
        double tUnpause = t2 + 2.0 / 30.0;
        Assert.That(clock.Advance(tUnpause, tUnpause + 1.0 / 30.0, blend: true, alpha: 0.5f, paused: false),
            Is.EqualTo(beforePause + 0.5 / 30.0).Within(1e-6));
        // Detach + reopen later: no jump across the closed gap
        double beforeClose = clock.Seconds;
        clock.Detach();
        Assert.That(clock.Advance(50.0, 50.0 + 1.0 / 30.0, blend: true, alpha: 0.0f, paused: false), Is.EqualTo(beforeClose).Within(1e-6));
    }

    [Test]
    public void TryForLoadsOffMainThreadAndCacheStaysBounded()
    {
        var gate = new System.Threading.ManualResetEventSlim(false);
        int reads = 0;
        ReserveIdle.AsyncReadOverride = (m, n) =>
        {
            System.Threading.Interlocked.Increment(ref reads);
            gate.Wait(2000);
            return ClipBytes(5, 3);
        };
        // First call returns immediately (pending) without blocking the caller; repeated calls coalesce.
        Assert.That(ReserveIdle.TryFor("c001", 0, out var pending), Is.False);
        Assert.That(pending, Is.Null);
        Assert.That(ReserveIdle.TryFor("c001", 0, out _), Is.False);
        gate.Set();
        var deadline = DateTime.UtcNow.AddSeconds(2);
        ReserveIdle.Clip? loaded = null;
        while (!ReserveIdle.TryFor("c001", 0, out loaded) && DateTime.UtcNow < deadline)
            System.Threading.Thread.Sleep(5);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Motion, Is.EqualTo(0x109e));
        Assert.That(reads, Is.EqualTo(1));

        // Cache stays bounded at MaxCacheEntries even across many distinct (model, motion) keys.
        ReserveIdle.ResetForTests();
        ReserveIdle.ReadOverride = (m, n) => ClipBytes(3, 2);
        for (int i = 1; i <= ReserveIdle.MaxCacheEntries + 20; i++)
            ReserveIdle.For("c009", (uint)(0x0009_0000 | i));
        Assert.That(ReserveIdle.CacheCount, Is.LessThanOrEqualTo(ReserveIdle.MaxCacheEntries));
    }

    /// <summary>Two models that borrow one skeleton's motion number their bones each as they like: neither gets the other's clip,
    /// nor the skeleton's own.</summary>
    [Test]
    public void TwoWearersOfOneMotionHaveAClipEach()
    {
        var asked = new List<string>();
        ReserveIdle.ReadOverride = (m, n) => { asked.Add($"{m} {n:x4}"); return ClipBytes(3, 68); };
        ReserveIdle.WornReadOverride = (wearer, owner, n) => { asked.Add($"{wearer} {owner} {n:x4}"); return ClipBytes(3, wearer == "n175" ? 70 : 84); };
        ReserveIdle.Clip? Of(string wearer, string owner)
        {
            Assert.That(ReserveIdle.TryClip(wearer, owner, 0x1001, out var clip), Is.True);
            return clip;
        }
        var botta = Of("n175", "k004");
        var other = Of("n176", "k004");
        Assert.That(ReserveIdle.TryClip("k004", 0x1001, out var own), Is.True);
        Assert.That((botta!.Bones, other!.Bones, own!.Bones), Is.EqualTo((70, 84, 68)));
        Assert.That((botta.Motion, other.Motion), Is.EqualTo((0x1001, 0x1001)));
        Assert.That((Of("n175", "k004"), Of("n176", "k004"), Of("k004", "k004")), Is.EqualTo((botta, other, own)), "each kept");
        Assert.That(asked, Is.EqualTo(new[] { "n175 k004 1001", "n176 k004 1001", "k004 1001" }), "and read once");
    }

    [Test]
    public void AnAeonsIdleIsTheOneItsChrNamesReadOnceAndThePartyTableNeedsNoRead()
    {
        int reads = 0;
        ReserveIdle.IdleReadOverride = m =>
        {
            reads++;
            return m switch { "s002" => 0x1001, "s001" => 0x1000, "s099" => 0x0fff, _ => -1 };
        };
        // lane B252: the party's verified table wins without a read; an aeon's comes from its .chr
        Assert.That(ReserveIdle.IdleOf("c001"), Is.EqualTo(0x109e));
        Assert.That(reads, Is.EqualTo(0));
        Assert.That(ReserveIdle.IdleOf("s002"), Is.EqualTo(0x1001));
        Assert.That(ReserveIdle.IdleOf("s002"), Is.EqualTo(0x1001));
        Assert.That(reads, Is.EqualTo(1), "kept after the first read");
        // a value that is no motion number, or none, is no idle
        Assert.That(ReserveIdle.IdleOf("s099"), Is.EqualTo(-1));
        Assert.That(ReserveIdle.IdleOf("s005"), Is.EqualTo(-1));
        var into = new List<int>();
        ReserveIdle.Candidates("s001", 0, into);
        Assert.That(into, Is.EqualTo(new[] { 0x1000 }));
    }

    [Test]
    public void TryForGivesAnAeonItsIdleWithoutBlockingTheCaller()
    {
        var gate = new System.Threading.ManualResetEventSlim(false);
        ReserveIdle.IdleReadOverride = m => { gate.Wait(2000); return m == "s003" ? 0x1001 : -1; };
        ReserveIdle.AsyncReadOverride = (m, n) => m == "s003" && n == 0x1001 ? ClipBytes(6, 4) : Array.Empty<byte>();
        // the .chr read is on a worker: the first asks return at once
        Assert.That(ReserveIdle.TryFor("s003", 0, out var none), Is.False);
        Assert.That(none, Is.Null);
        Assert.That(ReserveIdle.TryFor("s003", 0, out _), Is.False);
        gate.Set();
        var deadline = DateTime.UtcNow.AddSeconds(2);
        ReserveIdle.Clip? clip = null;
        while (!ReserveIdle.TryFor("s003", 0, out clip) && DateTime.UtcNow < deadline)
            System.Threading.Thread.Sleep(5);
        Assert.That(clip, Is.Not.Null);
        Assert.That(clip!.Motion, Is.EqualTo(0x1001));
        Assert.That(clip.Kind, Is.EqualTo(0), "the battle idle, not a field idle");
        // a model naming no idle settles on the rest pose
        deadline = DateTime.UtcNow.AddSeconds(2);
        bool done;
        while (!(done = ReserveIdle.TryFor("s005", 0, out clip)) && DateTime.UtcNow < deadline)
            System.Threading.Thread.Sleep(5);
        Assert.That(done, Is.True);
        Assert.That(clip, Is.Null);
    }

    /// <summary>
    /// Lane B568: a 5-bone walker under <paramref name="node"/>: hips, right upper arm, lower arm, hand (canonical, mapped)
    /// and a finger (bone 4, element 4) the canonical rig leaves unmapped; the clip pose that drives it.
    /// </summary>
    internal static FFXU.Runtime.Animation.RetargetClipPose OwnTrackRig(GameObject node, out StateView3D.BoneDriver driver,
        out FFXU.Runtime.Animation.RetargetRig rig, out Transform hand, out Transform finger)
    {
        var rootGo = new GameObject("model");
        rootGo.transform.SetParent(node.transform, false);
        rootGo.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
        Transform Bone(int e, Transform parent, Vector3 p)
        {
            var t = new GameObject("SkeletonNode_" + e).transform;
            t.SetParent(parent, false);
            t.localPosition = p;
            return t;
        }
        var hips = Bone(0, rootGo.transform, new Vector3(0f, -8f, 0f));
        var upper = Bone(1, hips, new Vector3(1.5f, -3f, 0f));
        var lower = Bone(2, upper, new Vector3(2f, 0f, 0f));
        hand = Bone(3, lower, new Vector3(2f, 0f, 0f));
        finger = Bone(4, hand, new Vector3(0.5f, 0f, 0f));
        var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
        skin.bones = new[] { hips, upper, lower, hand, finger };
        var inst = new ClassicLibrary.Instance(rootGo);
        inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));
        driver = new StateView3D.BoneDriver(inst);

        var gameBones = new[]
        {
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Hips, 0, new Vector3(0f, -8f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Spine, 0, new Vector3(0f, -9f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Chest, 0, new Vector3(0f, -10f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Neck, 0, new Vector3(0f, -12f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Head, 0, new Vector3(0f, -13f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftUpperArm, 0, new Vector3(1.5f, -11f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftLowerArm, 0, new Vector3(3.5f, -11f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftHand, 0, new Vector3(5.5f, -11f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightUpperArm, 1, new Vector3(-1.5f, -11f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightLowerArm, 2, new Vector3(-3.5f, -11f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightHand, 3, new Vector3(-5.5f, -11f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftUpperLeg, 0, new Vector3(1f, -7f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftLowerLeg, 0, new Vector3(1f, -3.5f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftFoot, 0, new Vector3(1f, 0f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightUpperLeg, 0, new Vector3(-1f, -7f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightLowerLeg, 0, new Vector3(-1f, -3.5f, 0f), Quaternion.identity),
            new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightFoot, 0, new Vector3(-1f, 0f, 0f), Quaternion.identity),
        };
        var gameMap = FFXU.Runtime.Animation.RigMap.Create(
            "c003", FFXU.Runtime.Animation.RigKind.Person, "test", 5, 14f, 0f, 8f,
            gameBones, Array.Empty<FFXU.Runtime.Animation.RigMap.Chain>(), Array.Empty<FFXU.Runtime.Animation.RigMap.Socket>(), out string err);
        Assert.That(gameMap, Is.Not.Null, err);
        // the finger (bone 4) has no canonical name: the rig leaves it unmapped
        var shownNames = new string?[]
        {
            FFXU.Runtime.Animation.CanonicalRig.Hips, FFXU.Runtime.Animation.CanonicalRig.RightUpperArm,
            FFXU.Runtime.Animation.CanonicalRig.RightLowerArm, FFXU.Runtime.Animation.CanonicalRig.RightHand, null,
        };
        rig = FFXU.Runtime.Animation.RetargetRig.Build(gameMap!, shownNames, driver.Descs, rootGo.transform.localRotation,
            1f, Vector3.zero, FFXU.Runtime.Animation.HipsScaling.LegLength);
        Assert.That(rig.Bones[4].Slot, Is.LessThan(0), "the finger is not a canonical bone");
        var topo = FFXU.Runtime.Animation.GameSkeletonTopology.FromParents(new[] { -1, 0, 1, 2, 3 }, new[] { 0f, 2f, 2f, 2f, 0.5f });
        return new FFXU.Runtime.Animation.RetargetClipPose(rig, topo);
    }

    [Test]
    public void TheOwnClipPosesTheBonesTheCanonicalRigLeavesUnmapped()
    {
        // Lane B568 (owner, build 246): the walking model plays its own character's clip through the canonical rig, which
        // carries only the bones every member shares. Auron's tucked arm, every finger and Kimahri's tail sat at their
        // bind pose: a stiff splayed glove, a hand hanging by the hip, a tail out straight. With the clip's own tracks the
        // unmapped bones take the clip's local pose, under the leader's retargeted motion too (PoseOwnBones).
        var node = new GameObject("b568-own-tracks");
        try
        {
            var pose = OwnTrackRig(node, out var driver, out var rig, out var hand, out var finger);

            // a clip that curls the finger 60 degrees about z
            var curl = Quaternion.AngleAxis(60f, Vector3.forward);
            var vals = new float[2 * 5 * ReserveIdle.Clip.Stride];
            void Write(int f, int b, Vector3 p, Quaternion r)
            {
                int o = (f * 5 + b) * ReserveIdle.Clip.Stride;
                vals[o] = p.x; vals[o + 1] = p.y; vals[o + 2] = p.z;
                vals[o + 3] = r.x; vals[o + 4] = r.y; vals[o + 5] = r.z; vals[o + 6] = r.w;
                vals[o + 7] = 1f; vals[o + 8] = 1f; vals[o + 9] = 1f;
            }
            for (int f = 0; f < 2; f++)
            {
                Write(f, 0, new Vector3(0f, -8f, 0f), Quaternion.identity);
                Write(f, 1, new Vector3(1.5f, -3f, 0f), Quaternion.identity);
                Write(f, 2, new Vector3(2f, 0f, 0f), Quaternion.identity);
                Write(f, 3, new Vector3(2f, 0f, 0f), Quaternion.identity);
                Write(f, 4, new Vector3(0.5f, 0f, 0f), curl);
            }
            var clip = new ReserveIdle.Clip(2, 5, 30f, vals);

            // without the own tracks (before B568) the finger keeps its bind pose
            pose.Evaluate(clip, 0f, driver);
            Assert.That(Quaternion.Angle(finger.localRotation, Quaternion.identity), Is.LessThan(1f), "bind pose before");

            // the clip is the shown model's own: the finger takes its track
            pose.SetOwnTracks(new[] { -1, -1, -1, -1, 4 }, null, null, clipPositions: true);
            Assert.That(pose.OwnTrackCount, Is.EqualTo(1));
            pose.Evaluate(clip, 0f, driver);
            Assert.That(Quaternion.Angle(finger.localRotation, curl), Is.LessThan(0.5f), "the own clip curls the finger");
            Assert.That(Vector3.Distance(finger.localPosition, new Vector3(0.5f, 0f, 0f)), Is.LessThan(1e-3f));

            // under another source (the leader's retargeted motion) only the own-track bones are posed
            finger.localRotation = Quaternion.identity;
            var handBefore = hand.localRotation;
            int posed = pose.PoseOwnBones(clip, 0f, driver);
            Assert.That(posed, Is.EqualTo(1));
            Assert.That(Quaternion.Angle(finger.localRotation, curl), Is.LessThan(0.5f), "the finger takes the own clip");
            Assert.That(hand.localRotation, Is.EqualTo(handBefore), "the shared bones keep the leader's pose");

            // the HD model's bones sit turned against the standard model's: the rest offsets turn the track
            var post = Quaternion.AngleAxis(90f, Vector3.up);
            var pre = Quaternion.AngleAxis(-30f, Vector3.right);
            var preArr = new Unity.Mathematics.quaternion[5];
            var postArr = new Unity.Mathematics.quaternion[5];
            for (int i = 0; i < 5; i++) { preArr[i] = Unity.Mathematics.quaternion.identity; postArr[i] = Unity.Mathematics.quaternion.identity; }
            preArr[4] = pre;
            postArr[4] = post;
            finger.localPosition = new Vector3(0.7f, 0f, 0f);
            pose.SetOwnTracks(new[] { -1, -1, -1, -1, 4 }, preArr, postArr, clipPositions: false);
            pose.PoseOwnBones(clip, 0f, driver);
            Assert.That(Quaternion.Angle(finger.localRotation, pre * curl * post), Is.LessThan(0.5f), "turned by the rest offsets");
            Assert.That(Vector3.Distance(finger.localPosition, rig.Bones[4].RestPosition), Is.LessThan(1e-3f),
                "an HD bone keeps its own rest length");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(node);
        }
    }

    [Test]
    public void RetargetClipPoseDrivesRenumberedSkeletonAndResolvesWeaponSockets()
    {
        // Lane B382: build a synthetic FFX game skeleton (elements 0..4, where 4 is an unskinned weapon socket on 3)
        // and a renumbered FFX-2 replacement skeleton (elements 10, 20, 30, 40) with different rest rotations.
        // RetargetClipPose must drive the replacement skeleton from the FFX clip and resolve both mapped (3) and
        // unskinned child socket (4) frames accurately in world space.
        var node = new GameObject("x2-retarget-test");
        try
        {
            var rootGo = new GameObject("model");
            rootGo.transform.SetParent(node.transform, false);
            rootGo.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);

            var bHips = new GameObject("SkeletonNode_10").transform;
            bHips.SetParent(rootGo.transform, false);
            bHips.localPosition = new Vector3(0f, -8f, 0f);
            bHips.localRotation = Quaternion.Euler(0f, 15f, 0f);

            var bUpper = new GameObject("SkeletonNode_20").transform;
            bUpper.SetParent(bHips, false);
            bUpper.localPosition = new Vector3(1.5f, -3f, 0f);
            bUpper.localRotation = Quaternion.Euler(10f, 0f, -20f);

            var bLower = new GameObject("SkeletonNode_30").transform;
            bLower.SetParent(bUpper, false);
            bLower.localPosition = new Vector3(2.0f, 0f, 0f);
            bLower.localRotation = Quaternion.Euler(0f, 25f, 0f);

            var bHand = new GameObject("SkeletonNode_40").transform;
            bHand.SetParent(bLower, false);
            bHand.localPosition = new Vector3(2.0f, 0f, 0f);
            bHand.localRotation = Quaternion.Euler(-12f, 8f, 5f);

            var bones = new[] { bHips, bUpper, bLower, bHand };
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));
            var driver = new StateView3D.BoneDriver(inst);

            // Minimal valid Person RigMap for game skeleton (elements 0=Hips, 1=RightUpperArm, 2=RightLowerArm, 3=RightHand)
            var gameBones = new[]
            {
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Hips, 0, new Vector3(0f, -8f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Spine, 0, new Vector3(0f, -9f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Chest, 0, new Vector3(0f, -10f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Neck, 0, new Vector3(0f, -12f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Head, 0, new Vector3(0f, -13f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftUpperArm, 0, new Vector3(1.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftLowerArm, 0, new Vector3(3.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftHand, 0, new Vector3(5.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightUpperArm, 1, new Vector3(-1.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightLowerArm, 2, new Vector3(-3.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightHand, 3, new Vector3(-5.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftUpperLeg, 0, new Vector3(1f, -7f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftLowerLeg, 0, new Vector3(1f, -3.5f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftFoot, 0, new Vector3(1f, 0f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightUpperLeg, 0, new Vector3(-1f, -7f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightLowerLeg, 0, new Vector3(-1f, -3.5f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightFoot, 0, new Vector3(-1f, 0f, 0f), Quaternion.identity),
            };
            var gameMap = FFXU.Runtime.Animation.RigMap.Create(
                "c002", FFXU.Runtime.Animation.RigKind.Person, "test", 5, 14f, 0f, 8f,
                gameBones, Array.Empty<FFXU.Runtime.Animation.RigMap.Chain>(), Array.Empty<FFXU.Runtime.Animation.RigMap.Socket>(), out string err);
            Assert.That(gameMap, Is.Not.Null, err);

            var shownNames = new[]
            {
                FFXU.Runtime.Animation.CanonicalRig.Hips,
                FFXU.Runtime.Animation.CanonicalRig.RightUpperArm,
                FFXU.Runtime.Animation.CanonicalRig.RightLowerArm,
                FFXU.Runtime.Animation.CanonicalRig.RightHand,
            };
            var rig = FFXU.Runtime.Animation.RetargetRig.Build(
                gameMap!, shownNames, driver.Descs, rootGo.transform.localRotation, 1f, Vector3.zero,
                FFXU.Runtime.Animation.HipsScaling.LegLength);
            Assert.That(rig.Mapped, Is.EqualTo(4));

            // Game skeleton topology: 0 -> 1 -> 2 -> 3 -> 4 (4 = unskinned weapon socket offset along +X from hand 3)
            var topo = FFXU.Runtime.Animation.GameSkeletonTopology.FromParents(
                new[] { -1, 0, 1, 2, 3 },
                new[] { 0f, 2f, 2f, 2f, 0.5f });
            var retarget = new FFXU.Runtime.Animation.RetargetClipPose(rig, topo);

            // 2-frame clip: frame 0 at rest, frame 1 swings arm (bone 1 rotated +45 deg around Z, weapon socket 4 offset (0.5, 0, 0) with 0 scale)
            var vals = new float[2 * 5 * ReserveIdle.Clip.Stride];
            void WriteBone(int frame, int bone, Vector3 p, Quaternion r, Vector3 s)
            {
                int o = (frame * 5 + bone) * ReserveIdle.Clip.Stride;
                vals[o] = p.x; vals[o + 1] = p.y; vals[o + 2] = p.z;
                vals[o + 3] = r.x; vals[o + 4] = r.y; vals[o + 5] = r.z; vals[o + 6] = r.w;
                vals[o + 7] = s.x; vals[o + 8] = s.y; vals[o + 9] = s.z;
            }
            for (int f = 0; f < 2; f++)
            {
                WriteBone(f, 0, new Vector3(0f, -8f, 0f), Quaternion.identity, Vector3.one);
                WriteBone(f, 1, new Vector3(1.5f, -3f, 0f), f == 0 ? Quaternion.identity : Quaternion.AngleAxis(45f, Vector3.forward), Vector3.one);
                WriteBone(f, 2, new Vector3(2.0f, 0f, 0f), Quaternion.identity, Vector3.one);
                WriteBone(f, 3, new Vector3(2.0f, 0f, 0f), f == 0 ? Quaternion.identity : Quaternion.AngleAxis(30f, Vector3.up), Vector3.one);
                WriteBone(f, 4, new Vector3(0.5f, 0f, 0f), Quaternion.AngleAxis(15f, Vector3.right), Vector3.zero); // 0 scale like FFX sockets
            }
            var clip = new ReserveIdle.Clip(2, 5, 30f, vals);

            int posed0 = retarget.Evaluate(clip, 0f, driver);
            Assert.That(posed0, Is.EqualTo(4));
            Assert.That(retarget.TryElementFrame(3, driver, out var handPos0, out var handRot0), Is.True);
            Assert.That(retarget.TryElementFrame(4, driver, out var sockPos0, out var sockRot0), Is.True);
            // Weapon socket sits 0.5 units from the shown hand!
            Assert.That(Vector3.Distance(sockPos0, handPos0), Is.EqualTo(0.5f).Within(1e-3f));

            // Frame 1: arm swings, hand and weapon socket both move and rotate smoothly with it.
            retarget.Evaluate(clip, 1f / 30f, driver);
            Assert.That(retarget.TryElementFrame(3, driver, out var handPos1, out var handRot1), Is.True);
            Assert.That(retarget.TryElementFrame(4, driver, out var sockPos1, out var sockRot1), Is.True);
            Assert.That(Vector3.Distance(handPos1, handPos0), Is.GreaterThan(0.5f), "arm swing moves shown hand");
            Assert.That(Vector3.Distance(sockPos1, handPos1), Is.EqualTo(0.5f).Within(1e-3f), "weapon socket stays 0.5 from hand");
            Assert.That(Quaternion.Angle(handRot0, handRot1), Is.GreaterThan(20f), "hand rotation follows FFX clip");
            Assert.That(Quaternion.Angle(sockRot0, sockRot1), Is.GreaterThan(20f), "weapon socket rotation follows FFX clip");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(node);
        }
    }

    [Test]
    public void RetargetClipPoseHandlesMissingBonesFewerTracksNaNStaleViaAndZeroGc()
    {
        // Review B382: RetargetClipPose must survive NaN/zero-quat/zero-axis-scale clip samples without writing NaN
        // to transforms, must not treat a child of a missing parent track as a root pose when a clip has fewer tracks,
        // must not return NaN from TryElementFrame when a cached via-bone becomes invalid, must handle missing shown
        // transforms, and must allocate 0 B per steady-state evaluation.
        var node = new GameObject("x2-retarget-edge-test");
        try
        {
            var rootGo = new GameObject("model");
            rootGo.transform.SetParent(node.transform, false);
            rootGo.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);

            var bHips = new GameObject("SkeletonNode_10").transform;
            bHips.SetParent(rootGo.transform, false);
            bHips.localPosition = new Vector3(0f, -8f, 0f);

            var bUpper = new GameObject("SkeletonNode_20").transform;
            bUpper.SetParent(bHips, false);
            bUpper.localPosition = new Vector3(1.5f, -3f, 0f);

            var bLower = new GameObject("SkeletonNode_30").transform;
            bLower.SetParent(bUpper, false);
            bLower.localPosition = new Vector3(2.0f, 0f, 0f);

            var bHand = new GameObject("SkeletonNode_40").transform;
            bHand.SetParent(bLower, false);
            bHand.localPosition = new Vector3(2.0f, 0f, 0f);

            var bHelper = new GameObject("SkeletonNode_50").transform;
            bHelper.SetParent(rootGo.transform, false);
            bHelper.localPosition = new Vector3(1.8f, -11f, 0f);

            var bones = new[] { bHips, bUpper, bLower, bHand, bHelper };
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));
            var driver = new StateView3D.BoneDriver(inst);

            // Game skeleton has non-monotonic parent indices: 0 (Hips) -> 5 (missing in a 5-track clip) -> 1 (RightUpperArm) -> 2 (RightLowerArm) -> 3 (RightHand) -> 4 (weapon socket).
            var gameBones = new[]
            {
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Hips, 0, new Vector3(0f, -8f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Spine, 0, new Vector3(0f, -9f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Chest, 0, new Vector3(0f, -10f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Neck, 0, new Vector3(0f, -12f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.Head, 0, new Vector3(0f, -13f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftUpperArm, 0, new Vector3(1.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftLowerArm, 0, new Vector3(3.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftHand, 0, new Vector3(5.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightUpperArm, 1, new Vector3(-1.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightLowerArm, 2, new Vector3(-3.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightHand, 3, new Vector3(-5.5f, -11f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftUpperLeg, 0, new Vector3(1f, -7f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftLowerLeg, 0, new Vector3(1f, -3.5f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.LeftFoot, 0, new Vector3(1f, 0f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightUpperLeg, 0, new Vector3(-1f, -7f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightLowerLeg, 0, new Vector3(-1f, -3.5f, 0f), Quaternion.identity),
                new FFXU.Runtime.Animation.RigMap.Bone(FFXU.Runtime.Animation.CanonicalRig.RightFoot, 0, new Vector3(-1f, 0f, 0f), Quaternion.identity),
            };
            var gameMap = FFXU.Runtime.Animation.RigMap.Create(
                "c002", FFXU.Runtime.Animation.RigKind.Person, "test", 6, 14f, 0f, 8f,
                gameBones, Array.Empty<FFXU.Runtime.Animation.RigMap.Chain>(), Array.Empty<FFXU.Runtime.Animation.RigMap.Socket>(), out string err);
            Assert.That(gameMap, Is.Not.Null, err);

            var shownNames = new[]
            {
                FFXU.Runtime.Animation.CanonicalRig.Hips,
                FFXU.Runtime.Animation.CanonicalRig.RightUpperArm,
                FFXU.Runtime.Animation.CanonicalRig.RightLowerArm,
                FFXU.Runtime.Animation.CanonicalRig.RightHand,
                null, // detached helper bound via FollowBone
            };
            var rig = FFXU.Runtime.Animation.RetargetRig.Build(
                gameMap!, shownNames, driver.Descs, rootGo.transform.localRotation, 1f, Vector3.zero,
                FFXU.Runtime.Animation.HipsScaling.LegLength);
            Assert.That(rig.HasFollowers, Is.True);

            var topo = FFXU.Runtime.Animation.GameSkeletonTopology.FromParents(
                new[] { -1, 5, 1, 2, 3, 0 },
                new[] { 0f, 2f, 2f, 2f, 0.5f, 1f });
            var retarget = new FFXU.Runtime.Animation.RetargetClipPose(rig, topo);

            static void WriteBone(float[] vals, int bonesCount, int frame, int bone, Vector3 p, Quaternion r, Vector3 s)
            {
                int o = (frame * bonesCount + bone) * ReserveIdle.Clip.Stride;
                vals[o] = p.x; vals[o + 1] = p.y; vals[o + 2] = p.z;
                vals[o + 3] = r.x; vals[o + 4] = r.y; vals[o + 5] = r.z; vals[o + 6] = r.w;
                vals[o + 7] = s.x; vals[o + 8] = s.y; vals[o + 9] = s.z;
            }

            // 1. Valid 6-track clip: warm up _viaCache for unskinned socket 4 -> hand 3.
            var fullVals = new float[1 * 6 * ReserveIdle.Clip.Stride];
            WriteBone(fullVals, 6, 0, 0, new Vector3(0f, -8f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(fullVals, 6, 0, 5, new Vector3(0f, -2f, 0f), Quaternion.AngleAxis(35f, Vector3.up), Vector3.one);
            WriteBone(fullVals, 6, 0, 1, new Vector3(1.5f, -1f, 0f), Quaternion.AngleAxis(40f, Vector3.forward), Vector3.one);
            WriteBone(fullVals, 6, 0, 2, new Vector3(2.0f, 0f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(fullVals, 6, 0, 3, new Vector3(2.0f, 0f, 0f), Quaternion.AngleAxis(25f, Vector3.up), Vector3.one);
            WriteBone(fullVals, 6, 0, 4, new Vector3(0.5f, 0f, 0f), Quaternion.identity, Vector3.zero);
            var fullClip = new ReserveIdle.Clip(1, 6, 30f, fullVals);
            retarget.Evaluate(fullClip, 0f, driver);
            Assert.That(retarget.TryElementFrame(4, driver, out var sockOkPos, out var sockOkRot), Is.True);
            Assert.That(float.IsFinite(sockOkPos.x + sockOkPos.y + sockOkPos.z), Is.True);
            Assert.That(float.IsFinite(sockOkRot.x + sockOkRot.y + sockOkRot.z + sockOkRot.w), Is.True);

            // 2. Zero-GC check on steady-state Evaluate + TryElementFrame (after warmup).
            retarget.Evaluate(fullClip, 0f, driver);
            retarget.TryElementFrame(4, driver, out _, out _);
            if (FFXU.Runtime.Allocation.AllocCounter.Available)
            {
                long allocated = FFXU.Tests.Allocations.LeastBytes(() =>
                {
                    long allocBefore = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    for (int iter = 0; iter < 32; iter++)
                    {
                        retarget.Evaluate(fullClip, iter * 0.01f, driver);
                        retarget.TryElementFrame(4, driver, out _, out _);
                    }
                    return FFXU.Runtime.Allocation.AllocCounter.Since(allocBefore);
                });
                Assert.That(allocated, Is.EqualTo(0L), "RetargetClipPose steady-state evaluation must allocate 0 B");
            }

            // 3. Clip with fewer tracks (only 5 tracks: parent bone 5 is missing!):
            // Child bone 1 (and descendants 2, 3, 4) must NOT treat local pose as root world pose; shown bones must fall back to rest.
            var shortVals = new float[1 * 5 * ReserveIdle.Clip.Stride];
            WriteBone(shortVals, 5, 0, 0, new Vector3(0f, -8f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(shortVals, 5, 0, 1, new Vector3(1.5f, -1f, 0f), Quaternion.AngleAxis(80f, Vector3.forward), Vector3.one);
            WriteBone(shortVals, 5, 0, 2, new Vector3(2.0f, 0f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(shortVals, 5, 0, 3, new Vector3(2.0f, 0f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(shortVals, 5, 0, 4, new Vector3(0.5f, 0f, 0f), Quaternion.identity, Vector3.one);
            var shortClip = new ReserveIdle.Clip(1, 5, 30f, shortVals);
            retarget.Evaluate(shortClip, 0f, driver);
            Assert.That(Quaternion.Angle(bUpper.localRotation, driver.Descs[1].RestPose.Rotation), Is.LessThan(1e-2f),
                "child of missing parent track must fall back to rest rotation rather than using local pose as world root");
            Assert.That(retarget.TryElementFrame(4, driver, out _, out _), Is.False,
                "unskinned socket under missing parent must report false rather than reading stale cached via bone");

            // 4. NaN / zero-quaternion / zero-axis-scale tracks must never write NaN to transforms or TryElementFrame.
            var nanVals = new float[1 * 6 * ReserveIdle.Clip.Stride];
            WriteBone(nanVals, 6, 0, 0, new Vector3(0f, -8f, 0f), Quaternion.identity, new Vector3(0f, 1f, 1f)); // zero X scale!
            WriteBone(nanVals, 6, 0, 5, new Vector3(float.NaN, -2f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(nanVals, 6, 0, 1, new Vector3(1.5f, -1f, 0f), new Quaternion(0f, 0f, 0f, 0f), Vector3.one); // zero quat!
            WriteBone(nanVals, 6, 0, 2, new Vector3(2.0f, 0f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(nanVals, 6, 0, 3, new Vector3(2.0f, 0f, 0f), Quaternion.identity, Vector3.one);
            WriteBone(nanVals, 6, 0, 4, new Vector3(0.5f, 0f, 0f), Quaternion.identity, Vector3.one);
            var nanClip = new ReserveIdle.Clip(1, 6, 30f, nanVals);
            retarget.Evaluate(nanClip, 0f, driver);
            for (int i = 0; i < bones.Length; i++)
            {
                var lp = bones[i].localPosition;
                var lr = bones[i].localRotation;
                var ls = bones[i].localScale;
                Assert.That(float.IsFinite(lp.x + lp.y + lp.z), Is.True, $"bone {i} localPosition finite after NaN clip");
                Assert.That(float.IsFinite(lr.x + lr.y + lr.z + lr.w), Is.True, $"bone {i} localRotation finite after NaN clip");
                Assert.That(float.IsFinite(ls.x + ls.y + ls.z), Is.True, $"bone {i} localScale finite after NaN clip");
            }
            if (retarget.TryElementFrame(4, driver, out var fPos, out var fRot))
            {
                Assert.That(float.IsFinite(fPos.x + fPos.y + fPos.z), Is.True);
                Assert.That(float.IsFinite(fRot.x + fRot.y + fRot.z + fRot.w), Is.True);
            }

            // 5. Missing shown transform (destroyed bone) must not throw.
            UnityEngine.Object.DestroyImmediate(bLower.gameObject);
            Assert.DoesNotThrow(() => retarget.Evaluate(fullClip, 0f, driver));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(node);
        }
    }

    [Test]
    public void HiddenReserveActorReusesActorPoolAfterRevealWithoutStealingReady()
    {
        // Review B382: toggling FFX-2 models live while the picker or battle swap-party menu is open swaps hidden/reserve
        // actors (shown=false). Before reveal, hidden actors must not steal spares counted for shown actors; once revealed,
        // hidden/reserve actors must reuse pooled instances from _actorPool (never _ready) so toggling leaks 0 GameObjects.
        var pooled = new object();
        var ready = new object();
        var readyList = new List<(string Name, object Node)> { ("c002->x2_c001", ready) };
        var poolList = new List<(string Name, object Node)> { ("c002->x2_c001", pooled) };

        // 1. Before room reveal: hidden actor takes nothing from _ready or _actorPool.
        Assert.That(StateView3D.TakeFromLists(readyList, poolList, "c002->x2_c001", shown: false, revealed: false), Is.Null);
        Assert.That(readyList.Count, Is.EqualTo(1));
        Assert.That(poolList.Count, Is.EqualTo(1));

        // 2. After room reveal: hidden/reserve actor reuses _actorPool, still never stealing _ready.
        Assert.That(StateView3D.TakeFromLists(readyList, poolList, "c002->x2_c001", shown: false, revealed: true), Is.SameAs(pooled));
        Assert.That(poolList.Count, Is.EqualTo(0));
        Assert.That(readyList.Count, Is.EqualTo(1), "hidden/reserve actor must never steal reveal spares from _ready");

        // 3. With _actorPool empty, hidden actor still leaves _ready alone; shown actor claims _ready.
        Assert.That(StateView3D.TakeFromLists(readyList, poolList, "c002->x2_c001", shown: false, revealed: true), Is.Null);
        Assert.That(readyList.Count, Is.EqualTo(1));
        Assert.That(StateView3D.TakeFromLists(readyList, poolList, "c002->x2_c001", shown: true, revealed: true), Is.SameAs(ready));
        Assert.That(readyList.Count, Is.EqualTo(0));
    }
}
