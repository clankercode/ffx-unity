// FFXU (lane B228, test-gaps): drives FireRuntime's own per-entry merge decision (ClassifyCatalogued, the loop
// StepCataloguedFires uses) instead of only the census.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.Looks.Fire;
using NUnit.Framework;
using UnityEngine;

public sealed class FireRuntimeMergeTests
{
    private static FpEntry Entry(int index, ushort prog, Vector3 pos, bool active = true) => new FpEntry
    {
        EntryIndex = (ushort)index, ProgIndex = prog, Pos = pos, Scale = Vector3.one * 0.25f,
        StateFlags = active ? FpEntry.FlagActive : (ushort)0,
    };

    private static List<FireRuntime.CataloguedKind> Classify(string room, params FpEntry[] entries)
    {
        var kinds = new List<FireRuntime.CataloguedKind>();
        FireRuntime.ClassifyCatalogued(room, entries, kinds);
        return kinds;
    }

    [Test]
    public void ThreeCandleWicks2p4UnitsApartStayThreeFires()
    {
        var kinds = Classify("guad06",
            Entry(0, 0, new Vector3(0f, 20f, 0f)),
            Entry(1, 0, new Vector3(2.4f, 20f, 0f)),
            Entry(2, 0, new Vector3(4.8f, 20f, 0f)));
        Assert.That(kinds, Is.All.EqualTo(FireRuntime.CataloguedKind.Primary));
    }

    [Test]
    public void CandlesNeverMergeEvenOnTheSameSpot()
    {
        var kinds = Classify("guad06", Entry(0, 0, Vector3.zero), Entry(1, 0, new Vector3(0.1f, 0f, 0f)));
        Assert.That(kinds, Is.All.EqualTo(FireRuntime.CataloguedKind.Primary));
    }

    [Test]
    public void TwoMirroredHalvesOfAFireplaceWithin3UnitsAreOneFire()
    {
        var kinds = Classify("guad03",
            Entry(3, 3, new Vector3(10f, 5f, 10f)),
            Entry(4, 3, new Vector3(12.5f, 5f, 10f)));
        Assert.That(kinds, Is.EqualTo(new[] { FireRuntime.CataloguedKind.Primary, FireRuntime.CataloguedKind.MirroredHalf }));
    }

    [Test]
    public void HalvesFurtherThan3UnitsApartAreTwoFires()
    {
        var kinds = Classify("guad03", Entry(3, 3, new Vector3(10f, 5f, 10f)), Entry(4, 3, new Vector3(13.5f, 5f, 10f)));
        Assert.That(kinds, Is.All.EqualTo(FireRuntime.CataloguedKind.Primary));
    }

    [Test]
    public void AnInactiveHalfNeitherMergesNorSpawns()
    {
        var kinds = Classify("guad03",
            Entry(3, 3, new Vector3(10f, 5f, 10f)),
            Entry(4, 3, new Vector3(10.5f, 5f, 10f), active: false));
        Assert.That(kinds, Is.EqualTo(new[] { FireRuntime.CataloguedKind.Primary, FireRuntime.CataloguedKind.Skip }));
    }

    [Test]
    public void ATorchNextToACampfireDoesNotMergeWithIt()
    {
        // bsvr01: p0 is a torch and p8 a campfire (different programs, same spot): never one fire
        var kinds = Classify("bsvr01", Entry(0, 0, Vector3.zero), Entry(8, 8, new Vector3(0.5f, 0f, 0f)));
        Assert.That(kinds, Is.All.EqualTo(FireRuntime.CataloguedKind.Primary));
    }

    [Test]
    public void ATorchProgramBesideCandlesNeitherMergesWithThemNorHidesThem()
    {
        // guad06's candles (p0) with an entry of another program on the same spot: the candle stays its own fire
        // (a program the room's catalogue doesn't list is skipped, never merged into a candle)
        var kinds = Classify("guad06", Entry(0, 0, Vector3.zero), Entry(1, 5, new Vector3(0.2f, 0f, 0f)));
        Assert.That(kinds, Is.EqualTo(new[] { FireRuntime.CataloguedKind.Primary, FireRuntime.CataloguedKind.Skip }));
        // and a rule-level torch/candle pair never stacks: guad07 p3 is a torch, guad06 p0 a candle
        FireCatalogue.TryMatch("guad07", 3, out var torch);
        FireCatalogue.TryMatch("guad06", 0, out var candle);
        Assert.That(FireCatalogue.StacksWith(Entry(0, 0, Vector3.zero), Entry(1, 3, Vector3.zero), torch), Is.False);
        Assert.That(FireCatalogue.StacksWith(Entry(0, 3, Vector3.zero), Entry(1, 0, Vector3.zero), candle), Is.False);
    }
}
