// FFXU (lane B224, guad-candles): candles keep one Remastered flame per wick; mirrored halves of one big fire still merge.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.Looks.Fire;
using NUnit.Framework;
using UnityEngine;

public sealed class FireCandleTests
{
    private static FpEntry Entry(int index, ushort prog, Vector3 pos, bool active = true) => new FpEntry
    {
        EntryIndex = (ushort)index, ProgIndex = prog, Pos = pos, Scale = Vector3.one * 0.25f,
        StateFlags = active ? FpEntry.FlagActive : (ushort)0,
    };

    [Test]
    public void GuadosalamGreatHallIsCandlesNotTorches()
    {
        Assert.That(FireCatalogue.TryMatch("guad06", 0, out var rule), Is.True);
        Assert.That(rule.Type, Is.EqualTo(FireType.Candle));
        Assert.That(rule.ExpectedCount, Is.EqualTo(18), "six candelabra of three wicks");
        Assert.That(rule.OneFirePerEntry, Is.True);
    }

    [Test]
    public void OnlyCandleRulesKeepOneFirePerEntry()
    {
        foreach (var r in FireCatalogue.Rules)
            Assert.That(r.OneFirePerEntry, Is.EqualTo(r.Type == FireType.Candle), $"{r.LevelKey} p{r.ProgIndex} {r.Type}");
    }

    [Test]
    public void ThreeWicksOfOneCandelabraAreThreeFires()
    {
        // the owner's save: guad06 entries 0, 1, 2 (-55.3,20,-36), (-56.9,21.2,-37.3), (-58.6,20,-38.6)
        FireCatalogue.TryMatch("guad06", 0, out var rule);
        var wicks = new List<FpEntry>
        {
            Entry(0, 0, new Vector3(-55.3f, 20.0f, -36.0f)),
            Entry(1, 0, new Vector3(-56.9f, 21.2f, -37.3f)),
            Entry(2, 0, new Vector3(-58.6f, 20.0f, -38.6f)),
        };
        for (int i = 0; i < wicks.Count; i++)
            for (int p = 0; p < i; p++)
                Assert.That(FireCatalogue.StacksWith(wicks[p], wicks[i], rule), Is.False, $"wick {i} stands alone beside {p}");
    }

    [Test]
    public void MirroredHalvesOfOneBigFireStillMerge()
    {
        // guad03's fireplace (TempleBrazier): two entries of one program on the same spot are one fire
        FireCatalogue.TryMatch("guad03", 3, out var rule);
        Assert.That(rule.OneFirePerEntry, Is.False);
        var a = Entry(3, 3, new Vector3(10f, 5f, 10f));
        var b = Entry(4, 3, new Vector3(10.5f, 5f, 10f));
        Assert.That(FireCatalogue.StacksWith(a, b, rule), Is.True);
        Assert.That(FireCatalogue.StacksWith(a, Entry(5, 3, new Vector3(20f, 5f, 10f)), rule), Is.False, "far apart");
        Assert.That(FireCatalogue.StacksWith(a, Entry(6, 4, new Vector3(10f, 5f, 10f)), rule), Is.False, "another program");
        Assert.That(FireCatalogue.StacksWith(a, Entry(7, 3, new Vector3(10f, 5f, 10f), active: false), rule), Is.False, "inactive");
    }

    [Test]
    public void ACandleStandingOnTopOfAnotherStaysItsOwnFire()
    {
        FireCatalogue.TryMatch("bsyt04", 0, out var rule);
        Assert.That(rule.Type, Is.EqualTo(FireType.Candle));
        Assert.That(FireCatalogue.StacksWith(Entry(0, 0, Vector3.zero), Entry(1, 0, new Vector3(0.1f, 0f, 0f)), rule), Is.False);
    }
}
