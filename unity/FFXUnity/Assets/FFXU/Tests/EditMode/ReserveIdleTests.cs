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
}
