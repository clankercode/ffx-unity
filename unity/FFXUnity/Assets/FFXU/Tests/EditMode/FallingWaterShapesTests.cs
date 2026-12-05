// FFXU (lane R10, falling-water): the shapes the look keeps, and the measures it takes of them.
using System.Collections.Generic;
using FFXU.Runtime.Looks.FallingWater;
using NUnit.Framework;
using UnityEngine;

public sealed class FallingWaterShapesTests
{
    [Test]
    public void TheScrollIsTheMedianStepWrappedToATile()
    {
        var before = new List<Vector2> { new(0.10f, 0.5f), new(0.90f, 0.2f), new(0.40f, 0.9f), new(1e8f, 0) };
        // each vertex moved -0.03 in u; the second wrapped by a whole tile; the unset vertex (huge) is left out
        var now = new List<Vector2> { new(0.07f, 0.5f), new(1.87f, 0.2f), new(0.37f, 0.9f), new(-3e8f, 0) };
        var step = FallingWaterShapes.ScrollOf(before, now, new List<float>(), new List<float>());
        Assert.That(step, Is.Not.Null);
        Assert.That(step!.Value.x, Is.EqualTo(-0.03f).Within(1e-4f));
        Assert.That(step.Value.y, Is.EqualTo(0).Within(1e-4f));
        Assert.That(FallingWaterShapes.ScrollOf(new List<Vector2> { new(1e8f, 0) }, new List<Vector2> { new(0, 0) },
            new List<float>(), new List<float>()), Is.Null, "no sound pair");
    }

    [Test]
    public void TheUpGradientIsHowTheTextureChangesUpTheFall()
    {
        // a wall 100 wide (x) and 200 high (y): v runs 0 at the bottom to 1 at the top, u across
        var p = new List<Vector3> { new(0, 0, 0), new(100, 0, 0), new(100, 200, 0), new(0, 200, 0) };
        var uv = new List<Vector2> { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        var t = new List<int> { 0, 1, 2, 0, 2, 3 };
        var g = FallingWaterRuntime.UpGradient(p, uv, t);
        Assert.That(g.x, Is.EqualTo(0).Within(1e-5f));
        Assert.That(g.y, Is.EqualTo(1f / 200).Within(1e-6f));
    }

    [Test]
    public void AShapeSpreadsAlongItsLongerSide()
    {
        var p = new List<Vector3> { new(0, 0, 0), new(100, 0, 100), new(0, 50, 0), new(100, 50, 100) };
        var axis = FallingWaterShapes.AcrossAxis(p, new List<int> { 0, 1, 2, 3 });
        Assert.That(Mathf.Abs(axis.x), Is.EqualTo(Mathf.Sqrt(.5f)).Within(1e-4f));
        Assert.That(Mathf.Abs(axis.y), Is.EqualTo(Mathf.Sqrt(.5f)).Within(1e-4f));
    }

    [Test]
    public void StylesAreParsedAndClassicDrawsNothingOfItsOwn()
    {
        Assert.That(FallingWaterRuntime.ParseStyle("b"), Is.EqualTo(FallingWaterStyle.B));
        Assert.That(FallingWaterRuntime.ParseStyle("C"), Is.EqualTo(FallingWaterStyle.C));
        Assert.That(FallingWaterRuntime.ParseStyle("classic"), Is.EqualTo(FallingWaterStyle.Classic));
        Assert.That(FallingWaterRuntime.ParseStyle("d"), Is.Null);
        var (mist, spray, foam, drift) = FallingWaterRuntime.Counts(FallingWaterStyle.A, FallingWaterRules.Part.Sheet);
        Assert.That(spray + drift, Is.EqualTo(0), "style A: soft mist and foam only");
        Assert.That(mist + foam, Is.GreaterThan(0));
        Assert.That(FallingWaterRuntime.Counts(FallingWaterStyle.C, FallingWaterRules.Part.Sheet).Drift, Is.GreaterThan(0));
    }

    [Test]
    public void EachVertexKeepsTheStrongestItHasBeen()
    {
        var kept = new FallingWaterShapes.Shape();
        var staged = new FallingWaterShapes.Shape();
        kept.Colours.AddRange(new[] { new Color(.5f, .5f, .5f, .2f), new Color(.5f, .5f, .5f, .01f) });
        staged.Colours.AddRange(new[] { new Color(.5f, .5f, .5f, .05f), new Color(.5f, .5f, .5f, .3f) });
        kept.Triangles.AddRange(new[] { 0, 1, 1 });
        Assert.That(FallingWaterShapes.Envelope(kept, staged), Is.True);
        Assert.That(kept.Colours[0].a, Is.EqualTo(.2f), "kept where it was stronger");
        Assert.That(kept.Colours[1].a, Is.EqualTo(.3f), "raised where the band has passed");
        Assert.That(FallingWaterShapes.Envelope(kept, staged), Is.False, "settled: no rebuild");
        // an unset vertex (the game's sentinel colour) never raises it
        staged.Colours[0] = new Color(-1e8f, 0, 0, 1e8f);
        Assert.That(FallingWaterShapes.Envelope(kept, staged), Is.False);
    }

    [Test]
    public void AFlipbookKeepsItsLastFramesAndStopsRebuildingOnceFull()
    {
        var shapes = new FallingWaterShapes();
        var kept = new FallingWaterShapes.Shape();
        int rebuilds = 0;
        for (int i = 0; i < 3 * FallingWaterShapes.LoopFrames; i++)
        {
            // the game draws a quad one update in four, nothing between
            var staged = new FallingWaterShapes.Shape();
            if (i % 4 == 0)
            {
                staged.Positions.AddRange(new[] { Vector3.zero, Vector3.right, Vector3.up });
                staged.Uvs.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.up });
                staged.Colours.AddRange(new[] { Color.white, Color.white, Color.white });
                staged.Triangles.AddRange(new[] { 0, 1, 2 });
            }
            if (shapes.AddToLoop(kept, staged)) rebuilds++;
        }
        Assert.That(kept.Loop.Count, Is.EqualTo(FallingWaterShapes.LoopFrames));
        Assert.That(rebuilds, Is.EqualTo(FallingWaterShapes.LoopFrames), "rebuilt only while the loop fills");
        int drawn = 0;
        foreach (var f in kept.Loop) if (f.Triangles.Count > 0) drawn++;
        Assert.That(drawn, Is.EqualTo(FallingWaterShapes.LoopFrames / 4), "the empty updates are kept as empty frames");
        for (int i = 3 * FallingWaterShapes.LoopFrames; i < 6 * FallingWaterShapes.LoopFrames; i++)
            if (shapes.AddToLoop(kept, new FallingWaterShapes.Shape())) rebuilds++;
        Assert.That(rebuilds, Is.EqualTo(FallingWaterShapes.LoopFrames + 1), "and once more when it has settled");
    }

    [Test]
    public void SeedsAreStableAndSpread()
    {
        Assert.That(FallingWaterRuntime.Seed("bsil05-fp4"), Is.EqualTo(FallingWaterRuntime.Seed("bsil05-fp4")));
        Assert.That(FallingWaterRuntime.Seed("bsil05-fp4"), Is.Not.EqualTo(FallingWaterRuntime.Seed("bsil05-fp16")));
        float s = FallingWaterRuntime.Seed("bsil05_a-fp1");
        Assert.That(s, Is.GreaterThanOrEqualTo(0).And.LessThan(1));
    }
}
