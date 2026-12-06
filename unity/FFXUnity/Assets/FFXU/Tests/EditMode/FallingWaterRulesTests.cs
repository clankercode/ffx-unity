// FFXU (lane R10, falling-water): the rule that finds the game's falling water.
using System.Collections.Generic;
using FFXU.Runtime.Looks.FallingWater;
using NUnit.Framework;
using UnityEngine;

public sealed class FallingWaterRulesTests
{
    [Test]
    public void BesaidsFallsAreListedByIdAndPart()
    {
        Assert.That(FallingWaterRules.Effect("bsil05-fp4", out var part), Is.True);
        Assert.That(part, Is.EqualTo(FallingWaterRules.Part.Sheet));
        Assert.That(FallingWaterRules.Effect("bsil05-fp2", out part), Is.True, "a strip lane B43 missed");
        Assert.That(part, Is.EqualTo(FallingWaterRules.Part.Strip));
        Assert.That(FallingWaterRules.Effect("bsil05-fp44", out part), Is.True);
        Assert.That(part, Is.EqualTo(FallingWaterRules.Part.Splash));
        Assert.That(FallingWaterRules.Effect("bsil05_a-fp1", out part), Is.True);
        Assert.That(part, Is.EqualTo(FallingWaterRules.Part.Sheet));
    }

    [Test]
    public void OtherEffectsAreNotFallingWater()
    {
        // the frame buffer's ripple and the two others B43 left out; ids match whole and by map (never battle magic)
        foreach (var id in new[] { "bsil05-fp17", "bsil05-fp46", "bsil05-fp48", "bsil00-fp4", "bsil05_a-fp7", "magic-0004", "bsil05-fp4 ", "BSIL05-fp4", "", null })
            Assert.That(FallingWaterRules.Effect(id), Is.False, id ?? "null");
    }

    [Test]
    public void TheListHasNoDuplicates()
    {
        var seen = new HashSet<string>();
        foreach (var e in FallingWaterRules.Effects) Assert.That(seen.Add(e.Id), Is.True, e.Id);
    }

    [Test]
    public void AnUprightScrollingSheetIsAFall()
    {
        Assert.That(FallingWaterRules.IsFallSurface(true, .9f, 50_000, 300), Is.True);
        Assert.That(FallingWaterRules.IsFallSurface(false, .9f, 50_000, 300), Is.False, "doesn't scroll");
        Assert.That(FallingWaterRules.IsFallSurface(true, .3f, 50_000, 300), Is.False, "lies flat: a pool");
        Assert.That(FallingWaterRules.IsFallSurface(true, .9f, 500, 30), Is.False, "a trim");
        // exact boundaries
        Assert.That(FallingWaterRules.IsFallSurface(true, FallingWaterRules.UprightShare, FallingWaterRules.MinArea, FallingWaterRules.MaxSpan), Is.True);
        Assert.That(FallingWaterRules.IsFallSurface(true, FallingWaterRules.UprightShare - .01f, FallingWaterRules.MinArea, FallingWaterRules.MaxSpan), Is.False);
        Assert.That(FallingWaterRules.IsFallSurface(true, FallingWaterRules.UprightShare, FallingWaterRules.MinArea - 1, FallingWaterRules.MaxSpan), Is.False);
        Assert.That(FallingWaterRules.IsFallSurface(true, FallingWaterRules.UprightShare, FallingWaterRules.MinArea, FallingWaterRules.MaxSpan + 1), Is.False);
        // the survey's skies and seas: domes with upright rims, thousands across
        Assert.That(FallingWaterRules.IsFallSurface(true, 1f, 4_598_125, 4553), Is.False, "bsil05's sea ring");
        Assert.That(FallingWaterRules.IsFallSurface(true, .81f, 595_918_300, 20360), Is.False, "kino02's sky");
    }

    [Test]
    public void TheUprightShareIsByArea()
    {
        // a wall 10 x 10 (upright) and a floor 10 x 30 (flat): a quarter of the area stands up
        var p = new List<Vector3>
        {
            new(0, 0, 0), new(10, 0, 0), new(10, 10, 0), new(0, 10, 0),
            new(0, 0, 0), new(10, 0, 0), new(10, 0, 30), new(0, 0, 30),
        };
        var t = new List<int> { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6 };
        var (upright, area) = FallingWaterRules.Measure(p, t);
        Assert.That(area, Is.EqualTo(400).Within(1e-3));
        Assert.That(upright, Is.EqualTo(.25f).Within(1e-4));
        // degenerate, empty, and NaN triangles count for nothing
        var (u0, a0) = FallingWaterRules.Measure(new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.zero }, new List<int> { 0, 1, 2 });
        Assert.That(a0, Is.EqualTo(0)); Assert.That(u0, Is.EqualTo(0));
        var (ue, ae) = FallingWaterRules.Measure(new List<Vector3>(), new List<int>());
        Assert.That(ae, Is.EqualTo(0)); Assert.That(ue, Is.EqualTo(0));
        var (un, an) = FallingWaterRules.Measure(new List<Vector3> { new(float.NaN, 0, 0), new(10, 0, 0), new(0, 10, 0) }, new List<int> { 0, 1, 2 });
        Assert.That(an, Is.EqualTo(0)); Assert.That(un, Is.EqualTo(0));
    }
}
