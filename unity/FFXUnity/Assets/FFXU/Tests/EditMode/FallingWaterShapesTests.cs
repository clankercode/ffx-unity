// FFXU (lane R10, falling-water): the setting, the water's clock, the shapes the look keeps and the measures it takes.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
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

    [TestCase("classic", FallingWaterLook.Classic)]
    [TestCase("off", FallingWaterLook.Classic)]
    [TestCase("Remastered", FallingWaterLook.Remastered)]
    [TestCase("on", FallingWaterLook.Remastered)]
    public void TheFlagParses(string arg, FallingWaterLook expected) => Assert.That(FallingWaterRuntime.Parse(arg), Is.EqualTo(expected));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("a")]
    public void AnUnknownFlagLeavesTheSetting(string arg) => Assert.That(FallingWaterRuntime.Parse(arg), Is.Null);

    [Test]
    public void TheLookIsRemasteredByDefaultAndSurvivesASave()
    {
        Assert.That(new UserSettings().FallingWater, Is.EqualTo(FallingWaterLook.Remastered));
        var back = JsonUtility.FromJson<UserSettings>(JsonUtility.ToJson(new UserSettings { FallingWater = FallingWaterLook.Classic }));
        Assert.That(back.FallingWater, Is.EqualTo(FallingWaterLook.Classic));
        // a settings file from before this lane has no such field: Remastered
        Assert.That(JsonUtility.FromJson<UserSettings>("{}").FallingWater, Is.EqualTo(FallingWaterLook.Remastered));
    }

    [Test]
    public void TheClassicLookKeepsTheGamesFalls()
    {
        try
        {
            var settings = new UserSettings { FallingWater = FallingWaterLook.Remastered };
            LiveLook.ResetForTest(classic: true, pinned: false);
            Assert.That(FallingWaterRuntime.Effective(settings), Is.EqualTo(FallingWaterLook.Classic), "a live Classic (F7)");
            Assert.That(FallingWaterRuntime.Label(settings), Does.Contain("classic look"));
            LiveLook.ResetForTest(classic: false, pinned: false);
            Assert.That(FallingWaterRuntime.Effective(settings), Is.EqualTo(FallingWaterLook.Remastered));
            settings.FallingWater = FallingWaterLook.Classic;
            Assert.That(FallingWaterRuntime.Effective(settings), Is.EqualTo(FallingWaterLook.Classic), "the row on Classic");
            Assert.That(FallingWaterRuntime.Hides, Is.False, "no runtime (pinned Classic never makes one): nothing hidden");
        }
        finally { LiveLook.ForgetForTest(); }
    }

    [Test]
    public void TheWaterFlowsOnTheGamesClockAndAtTheNormalRateAboveOne()
    {
        const double frame = 1 / 60.0;
        // at 1x: the game's own seconds (its clock between updates)
        Assert.That(FallingWaterRuntime.WaterStep(frame, frame, false, 1, true, 0), Is.EqualTo(frame).Within(1e-9));
        // at 4x with always-1x on: the frame's wall seconds, not 4 times them, however unevenly the updates came
        Assert.That(FallingWaterRuntime.WaterStep(6 * frame, frame, false, 4, true, 0), Is.EqualTo(frame).Within(1e-9));
        Assert.That(FallingWaterRuntime.WaterStep(0, frame, false, 4, true, .02), Is.EqualTo(frame).Within(1e-9));
        // with always-1x off: it follows the game speed
        Assert.That(FallingWaterRuntime.WaterStep(4 * frame, frame, false, 4, false, 0), Is.EqualTo(4 * frame).Within(1e-9));
        // paused (the game's pause or a menu over it): still, at any speed
        Assert.That(FallingWaterRuntime.WaterStep(4 * frame, frame, true, 4, true, 0), Is.EqualTo(0));
        // held (no update for a while): still above 1x too
        Assert.That(FallingWaterRuntime.WaterStep(0, frame, false, 2, true, .5), Is.EqualTo(0));
        // a long frame (a load) is a short step, not a jump
        Assert.That(FallingWaterRuntime.WaterStep(0, 3, false, 2, true, 0), Is.EqualTo(FallingWaterRuntime.HeldAfter));
    }

    [Test]
    public void OnlyTheSheetsGetMistAndFoam()
    {
        var (mist, foam) = FallingWaterRuntime.Counts(FallingWaterRules.Part.Sheet);
        Assert.That(mist, Is.GreaterThan(0));
        Assert.That(foam, Is.GreaterThan(0));
        Assert.That(FallingWaterRuntime.Counts(FallingWaterRules.Part.Strip), Is.EqualTo((0, 0)), "a strip may end on a ledge");
        Assert.That(FallingWaterRuntime.Counts(FallingWaterRules.Part.Splash), Is.EqualTo((0, 0)));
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
