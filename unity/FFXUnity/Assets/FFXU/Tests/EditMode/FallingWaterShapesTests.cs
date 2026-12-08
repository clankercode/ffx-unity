// FFXU (lane R10, falling-water): the setting, the water's clock, the shapes the look keeps and the measures it takes.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.FallingWater;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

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

    private static (EffectDrawView.Frame Frame, EffectDrawView.Draw Draw) QuadCapture(
        float uvShiftU = 0, float uvShiftV = 0, int addrU = 1, int addrV = 1, bool emptyIndices = false, Color? col = null)
    {
        var frame = new EffectDrawView.Frame(16, 16);
        var c = col ?? new Color(.5f, .5f, .5f, .4f);
        frame.Positions[0] = new Vector3(0, 0, 0);
        frame.Positions[1] = new Vector3(100, 0, 0);
        frame.Positions[2] = new Vector3(100, 200, 0);
        frame.Positions[3] = new Vector3(0, 200, 0);
        frame.Uvs[0] = new Vector2(0 + uvShiftU, 0 + uvShiftV);
        frame.Uvs[1] = new Vector2(1 + uvShiftU, 0 + uvShiftV);
        frame.Uvs[2] = new Vector2(1 + uvShiftU, 1 + uvShiftV);
        frame.Uvs[3] = new Vector2(0 + uvShiftU, 1 + uvShiftV);
        for (int i = 0; i < 4; i++) frame.Colours[i] = c;
        frame.VertexCount = 4;
        frame.Indices[0] = 0; frame.Indices[1] = 1; frame.Indices[2] = 2;
        frame.Indices[3] = 0; frame.Indices[4] = 2; frame.Indices[5] = 3;
        frame.IndexCount = emptyIndices ? 0 : 6;
        var d = new EffectDrawView.Draw
        {
            Texture = "tex_water", First = 0, Vertices = 4, IndexFirst = 0, IndexCount = frame.IndexCount,
            Pass = EffectDrawView.PassMain, AddressU = addrU, AddressV = addrV, Flags = 8, BlendAt = -1,
        };
        return (frame, d);
    }

    [Test]
    public void EmptyRoomAndRoomChangeClearKeptShapes()
    {
        var shapes = new FallingWaterShapes();
        // an empty room keeps nothing and does not bump Revision
        shapes.Begin("/map/other/empty/", 1);
        shapes.End();
        Assert.That(shapes.Count, Is.EqualTo(0));
        Assert.That(shapes.Revision, Is.EqualTo(0));

        // Besaid adds a sheet
        var (frame, d) = QuadCapture();
        shapes.Begin("/map/bsil/bsil05/", 10);
        shapes.Note("bsil05-fp4", FallingWaterRules.Part.Sheet, frame, d, null, 1, 0);
        shapes.End();
        Assert.That(shapes.Count, Is.EqualTo(1));
        Assert.That(shapes.Level, Is.EqualTo("/map/bsil/bsil05/"));
        int rev = shapes.Revision;

        // moving to an empty room drops all previous shapes and bumps Revision
        shapes.Begin("/map/bsil/bsil02/", 11);
        shapes.End();
        Assert.That(shapes.Count, Is.EqualTo(0));
        Assert.That(shapes.Level, Is.EqualTo("/map/bsil/bsil02/"));
        Assert.That(shapes.Revision, Is.GreaterThan(rev));
    }

    [Test]
    public void EffectWithNoTextureLoadsLaterAndSheetWithZeroTrianglesIsSafe()
    {
        var shapes = new FallingWaterShapes();
        // a sheet with zero triangles is never kept
        var (emptyFrame, emptyDraw) = QuadCapture(emptyIndices: true);
        shapes.Begin("/map/bsil/bsil05/", 1);
        shapes.Note("bsil05-fp0", FallingWaterRules.Part.Sheet, emptyFrame, emptyDraw, null, 1, 0);
        shapes.End();
        Assert.That(shapes.Count, Is.EqualTo(0));
        Assert.That(shapes.Revision, Is.EqualTo(0));

        // Measure and ScrollOf on a zero-triangle shape stay finite
        var zero = new FallingWaterShapes.Shape { Effect = "bsil05-fp0", Part = FallingWaterRules.Part.Sheet };
        var measured = FallingWaterRuntime.Measure(zero);
        Assert.That(float.IsFinite(measured.Top) && float.IsFinite(measured.Bottom) && float.IsFinite(measured.Height), Is.True);
        Assert.That(measured.Height, Is.GreaterThanOrEqualTo(1f));
        Assert.That(measured.Width, Is.GreaterThanOrEqualTo(1f));
        Assert.That(FallingWaterRuntime.ScrollOf(zero), Is.EqualTo(Vector2.zero));
        Assert.That(FallingWaterRuntime.Measure(new List<FallingWaterShapes.Shape>()).Height, Is.EqualTo(1f));

        // an effect captured before its texture finishes loading updates cleanly once the texture arrives
        var (frame, d) = QuadCapture();
        shapes.Begin("/map/bsil/bsil05/", 2);
        shapes.Note("bsil05-fp4", FallingWaterRules.Part.Sheet, frame, d, null, 1, 0);
        shapes.End();
        Assert.That(shapes.Count, Is.EqualTo(1));
        int rev = shapes.Revision;
        Texture2D tex = new Texture2D(4, 4);
        try
        {
            shapes.Begin("/map/bsil/bsil05/", 2); // same update, texture now ready
            shapes.Note("bsil05-fp4", FallingWaterRules.Part.Sheet, frame, d, tex, 1, 0);
            shapes.End();
            Assert.That(shapes.Revision, Is.GreaterThan(rev));
            foreach (var s in shapes.All) Assert.That(s.TextureObject, Is.SameAs(tex));
        }
        finally { Object.DestroyImmediate(tex); }
    }

    [Test]
    public void ShapesMeasureScrollAndDropWhenStoppedAndDontDoubleAddEmptyFlipbook()
    {
        var shapes = new FallingWaterShapes();
        // sheet scrolls -0.04 in u per update across updates 1..8
        for (int u = 1; u <= 8; u++)
        {
            var (frame, d) = QuadCapture(uvShiftU: -0.04f * u);
            shapes.Begin("/map/bsil/bsil05/", u);
            shapes.Note("bsil05-fp4", FallingWaterRules.Part.Sheet, frame, d, null, 1, 0);
            shapes.End();
        }
        FallingWaterShapes.Shape sheet = null;
        foreach (var s in shapes.All) sheet = s;
        Assert.That(sheet, Is.Not.Null);
        Assert.That(sheet.Measures, Is.GreaterThanOrEqualTo(3));
        var scroll = FallingWaterRuntime.ScrollOf(sheet);
        Assert.That(scroll.x, Is.EqualTo(-0.04f * (float)EffectClock.UpdatesPerSecond).Within(1e-3f));
        Assert.That(scroll.y, Is.EqualTo(0f).Within(1e-3f));
        // clamped sheet never scrolls
        sheet.AddressU = 3;
        Assert.That(FallingWaterRuntime.ScrollOf(sheet), Is.EqualTo(Vector2.zero));

        // flipbook empty update rebuilt twice on the same update adds only one empty frame
        var (stripFrame, stripDraw) = QuadCapture(addrU: 3, addrV: 3);
        var (emptyStrip, emptyStripDraw) = QuadCapture(addrU: 3, addrV: 3, emptyIndices: true);
        shapes.Begin("/map/bsil/bsil05/", 9);
        shapes.Note("bsil05-fp4", FallingWaterRules.Part.Sheet, stripFrame, stripDraw, null, 1, 0);
        shapes.Note("bsil05-fp2", FallingWaterRules.Part.Strip, stripFrame, stripDraw, null, 1, 0);
        shapes.End();
        shapes.Begin("/map/bsil/bsil05/", 10);
        shapes.Note("bsil05-fp2", FallingWaterRules.Part.Strip, emptyStrip, emptyStripDraw, null, 1, 0);
        shapes.End();
        shapes.Begin("/map/bsil/bsil05/", 10); // rebuild on same update 10
        shapes.Note("bsil05-fp2", FallingWaterRules.Part.Strip, emptyStrip, emptyStripDraw, null, 1, 0);
        shapes.End();
        FallingWaterShapes.Shape strip = null;
        foreach (var s in shapes.All) if (s.Effect == "bsil05-fp2") strip = s;
        Assert.That(strip, Is.Not.Null);
        Assert.That(strip.Loop.Count, Is.EqualTo(2), "update 9 + one empty frame for update 10 (not double-added)");

        // stopping a fall for more than DropAfter updates drops it
        shapes.Begin("/map/bsil/bsil05/", 10 + FallingWaterShapes.DropAfter + 1);
        shapes.End();
        Assert.That(shapes.Count, Is.EqualTo(0));
    }

    [Test]
    public void ClockAtFourXWithAlwaysAtOneOffFollowsGameSpeedAndFreezesOnLoadWithoutJumpOnResume()
    {
        var clock = new EffectClock();
        double water = 0;
        const double frame = 1.0 / 60.0;
        // 60 frames (1 wall second) at 4x (2 updates per 60fps frame = 120 updates/s) with Always 1x OFF
        for (int f = 0; f <= 60; f++)
        {
            long update = 100 + f * 2L;
            float dt = clock.Advance(update, 0f, frozen: false);
            water += FallingWaterRuntime.WaterStep(dt, frame, frozen: false, speed: 4, atOne: false, sinceUpdate: 0);
        }
        Assert.That(water, Is.EqualTo(4.0).Within(.05), "4x with Always 1x off advances 4 water-seconds per wall second");

        // freeze during a room load (updates keep ticking underneath for 1 second): water holds completely still
        double beforeLoad = water;
        Assert.That(FallingWaterRuntime.IsFrozen(paused: false, escMenu: false, viewFrozen: false, held: false, loading: true), Is.True);
        Assert.That(FallingWaterRuntime.IsFrozen(paused: false, escMenu: false, viewFrozen: false, held: true, loading: false), Is.True);
        Assert.That(FallingWaterRuntime.IsFrozen(paused: false, escMenu: false, viewFrozen: false, held: false, loading: false), Is.False);
        for (int f = 1; f <= 60; f++)
        {
            long update = 220 + f * 2L;
            float dt = clock.Advance(update, 0f, frozen: true);
            water += FallingWaterRuntime.WaterStep(dt, frame, frozen: true, speed: 4, atOne: false, sinceUpdate: 0);
        }
        Assert.That(water, Is.EqualTo(beforeLoad), "still during room load");

        // resume: first frame advances by one frame's step, never jumping by the frozen second
        float resumeDt = clock.Advance(342, 0f, frozen: false);
        double resumeStep = FallingWaterRuntime.WaterStep(resumeDt, frame, frozen: false, speed: 4, atOne: false, sinceUpdate: 0);
        Assert.That(resumeStep, Is.GreaterThan(0).And.LessThanOrEqualTo(.1), "no jump on resume");
    }

    [Test]
    public void BlendEncodingAcceptsStandardBlendsAndLeavesUnsupportedDrawsWithClassic()
    {
        EffectDrawView.Look Base(BlendMode src, BlendMode dst, BlendOp op = BlendOp.Add, bool textured = true, int mask = 15) =>
            new EffectDrawView.Look { Src = src, Dst = dst, Op = op, Textured = textured, Mask = mask };

        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha)), Is.EqualTo(0));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.SrcAlpha, BlendMode.One)), Is.EqualTo(1));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.One, BlendMode.One)), Is.EqualTo(2));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.One, BlendMode.OneMinusSrcAlpha)), Is.EqualTo(3));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.One, BlendMode.Zero)), Is.EqualTo(4));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.SrcAlpha, BlendMode.One, BlendOp.ReverseSubtract)), Is.EqualTo(-1));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.SrcAlpha, BlendMode.One, textured: false)), Is.EqualTo(-1));
        Assert.That(EffectDrawView.FallingWaterBlend(Base(BlendMode.SrcAlpha, BlendMode.One, mask: 0)), Is.EqualTo(-1));

        var (_, draw) = QuadCapture();
        Assert.That(EffectDrawView.CanTakeFall(draw, null), Is.True);
        var line = draw; line.LineList = true;
        Assert.That(EffectDrawView.CanTakeFall(line, null), Is.False);
        var dtt = draw; dtt.Pass = EffectDrawView.PassDtt;
        Assert.That(EffectDrawView.CanTakeFall(dtt, null), Is.False);
        var noTex = draw; noTex.Texture = "NoTexture";
        Assert.That(EffectDrawView.CanTakeFall(noTex, null), Is.False);
        var fb = draw; fb.Texture = EffectDrawView.FrameBufferName;
        Assert.That(EffectDrawView.CanTakeFall(fb, null), Is.False);
    }

    [Test]
    public void MissingUpdatesPushEmptyFramesIntoFlipbookLoopAndStripsDoNotScrollUvs()
    {
        var shapes = new FallingWaterShapes();
        var (frame, d) = QuadCapture();
        // A strip that emits a draw only 1 update out of 4 (completely absent from _staging on the other 3 updates)
        for (int u = 1; u <= 8; u++)
        {
            shapes.Begin("/map/bsil/bsil05/", u);
            if (u % 4 == 1)
                shapes.Note("bsil05-fp18", FallingWaterRules.Part.Strip, frame, d, null, 1, 0);
            shapes.End();
        }
        FallingWaterShapes.Shape strip = null;
        foreach (var s in shapes.All) strip = s;
        Assert.That(strip, Is.Not.Null);
        Assert.That(strip.Loop.Count, Is.EqualTo(FallingWaterShapes.LoopFrames));
        int nonEmpty = 0;
        foreach (var f in strip.Loop) if (f.Triangles.Count > 0) nonEmpty++;
        Assert.That(nonEmpty, Is.EqualTo(2), "silent updates record empty frames so duty cycle stays 2/8, not 8/8");
        Assert.That(FallingWaterRuntime.ScrollOf(strip), Is.EqualTo(Vector2.zero), "flipbook strips never scroll atlas UVs");
    }
}
