// FFXU (lane B27, game-frames): the time and blend logic that keeps the picture smooth above 1×.
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

public sealed class GameFramesTests
{
    // ---- UpdateCursor ---------------------------------------------------------------------------------------------

    /// <summary>The updates shown, one drawn frame each, for the newest update the game had at each frame.</summary>
    private static List<long> Shown(params long[] newest)
    {
        var cursor = UpdateCursor.Start;
        var shown = new List<long>();
        foreach (long n in newest) shown.Add(cursor.Next(n));
        return shown;
    }

    [Test]
    public void AtOneUpdateAFrameOrLessTheNewestIsShown()
    {
        // ×1 at 60 fps: a new update every other frame
        CollectionAssert.AreEqual(new long[] { 10, 10, 11, 11, 12, 12, 13 }, Shown(10, 10, 11, 11, 12, 12, 13));
        // ×2 at 60 fps with the game keeping exact time: one a frame
        CollectionAssert.AreEqual(new long[] { 10, 11, 12, 13, 14 }, Shown(10, 11, 12, 13, 14));
    }

    [Test]
    public void ABurstOfTwoUpdatesIsShownOneAFrame()
    {
        // ×2 at 60 fps as measured: {0, 1, 2} updates between frames, about one a frame on average. Drawing the newest
        // skipped 12 and 15; the cursor shows every update once
        CollectionAssert.AreEqual(new long[] { 10, 11, 12, 13, 13, 14, 15, 16 }, Shown(10, 11, 13, 13, 13, 14, 16, 16));
    }

    [Test]
    public void TheCursorStaysAtMostOneUpdateBehind()
    {
        // the game runs ahead of the display (×4 at 60 fps: two updates every frame): never more than one behind
        var shown = Shown(10, 12, 14, 16, 18);
        CollectionAssert.AreEqual(new long[] { 10, 11, 13, 15, 17 }, shown);
        long[] newest = { 10, 12, 14, 16, 18 };
        for (int i = 0; i < shown.Count; i++) Assert.LessOrEqual(newest[i] - shown[i], UpdateCursor.MaxBehind);
    }

    [Test]
    public void ALongGapOrAGoingBackJumpsToTheNewest()
    {
        // a load or a stall: the cursor doesn't replay the updates in between
        CollectionAssert.AreEqual(new long[] { 10, 11, 40, 41 }, Shown(10, 11, 40, 41));
        // a new room counts from lower numbers: shown at once
        CollectionAssert.AreEqual(new long[] { 100, 101, 5, 6 }, Shown(100, 101, 5, 6));
    }

    [Test]
    public void ResetAndShowedSetWhereTheCursorGoesOn()
    {
        var cursor = UpdateCursor.Start;
        Assert.AreEqual(10, cursor.Next(10));
        Assert.AreEqual(11, cursor.Next(12));
        cursor.Showed(12); // the update asked for was gone: the newest kept was drawn
        Assert.AreEqual(13, cursor.Next(13));
        cursor.Reset();
        Assert.AreEqual(20, cursor.Next(20));
        Assert.AreEqual(-1, UpdateCursor.Start.Shown);
    }

    [Test]
    public void AtOneTimesAndBelowTheCursorAlwaysShowsTheNewest()
    {
        // review: at 1× the host can still hand over two updates between frames (a late update, a hitch); the cursor
        // must not hold the picture one update back there (1× unchanged by B27), nor paused or below 1×
        foreach (double speed in new[] { 1.0, 0.5, 0.0 })
        {
            var cursor = UpdateCursor.Start;
            var shown = new List<long>();
            foreach (long n in new long[] { 10, 12, 12, 14, 15, 15 }) shown.Add(cursor.Next(n, speed));
            CollectionAssert.AreEqual(new long[] { 10, 12, 12, 14, 15, 15 }, shown, $"at x{speed}");
        }
        Assert.IsFalse(UpdateCursor.Steps(1));
        Assert.IsTrue(UpdateCursor.Steps(2));
        // above 1× the same bursts are stepped through
        var fast = UpdateCursor.Start;
        Assert.AreEqual(10, fast.Next(10, 2));
        Assert.AreEqual(11, fast.Next(12, 2));
        // and back at 1× it catches up at once
        Assert.AreEqual(12, fast.Next(12, 1));
    }

    // ---- GameStateView.IsCut ------------------------------------------------------------------------------------------

    /// <summary>A snapshot whose camera stands at <paramref name="x"/> on the x axis, turned <paramref name="degrees"/> about y.</summary>
    private static Snapshot CameraAt(float x, float degrees = 0)
    {
        var s = new Snapshot();
        s.Camera.Valid = true;
        s.Camera.FovY = 1;
        float c = Mathf.Cos(degrees * Mathf.Deg2Rad), n = Mathf.Sin(degrees * Mathf.Deg2Rad);
        // CameraTransform's layout: basis X = (w3, w7, w11), Y = (w0, w1, w2), Z = (w4, w5, w6), origin (w8, w9, w10)
        var w = s.Camera.World;
        w[3] = c; w[7] = 0; w[11] = -n;
        w[0] = 0; w[1] = 1; w[2] = 0;
        w[4] = n; w[5] = 0; w[6] = c;
        w[8] = x; w[9] = 0; w[10] = 0;
        return s;
    }

    [Test]
    public void ACameraJumpIsACutAtEverySpan()
    {
        // review: save 7's battle cuts move the camera 146-160 units; scaling the 100-unit limit by the ticks folded
        // into an update (9 at ×4) made it 900, and ×4 runs saw no cuts at all (characters blended through them)
        Assert.IsTrue(GameStateView.IsCut(CameraAt(0), CameraAt(150), 1));
        Assert.IsTrue(GameStateView.IsCut(CameraAt(0), CameraAt(150), GameStateView.MostTicks));
        Assert.IsFalse(GameStateView.IsCut(CameraAt(0), CameraAt(30), GameStateView.MostTicks), "a camera moving fast is no cut");
        // the turn limit still widens with the span: 60° in 9 ticks is a pan, in one tick a cut
        Assert.IsTrue(GameStateView.IsCut(CameraAt(0), CameraAt(0, 60), 1));
        Assert.IsFalse(GameStateView.IsCut(CameraAt(0), CameraAt(0, 60), GameStateView.MostTicks));
    }

    [Test]
    public void TheBattleFlagAloneIsNoCut()
    {
        // review (B169): g_BtlStatus turns non-zero (8/10, MsBtlReadFile) while the field level is still drawn, a few
        // updates before the battle map loads; cutting there snapped Classic's camera, props, cloth and ragdolls one
        // update early. The real battle start and end change the level (/map/... <-> /btlmap/...), which is the cut.
        var field = CameraAt(0);
        field.World.Map = 70; field.World.Level = "/map/bsil/bsil00/";
        var reading = CameraAt(0);
        reading.World.Map = 70; reading.World.Level = "/map/bsil/bsil00/"; reading.World.Battle = true;
        var arena = CameraAt(0);
        arena.World.Map = 70; arena.World.Level = "/btlmap/bsil/bsil07_a/"; arena.World.Battle = true;
        Assert.IsFalse(GameStateView.IsCut(field, reading, 1), "the battle flag on the same level, x1");
        Assert.IsFalse(GameStateView.IsCut(field, reading, GameStateView.MostTicks), "the battle flag on the same level, x4");
        Assert.IsFalse(GameStateView.IsCut(reading, field, GameStateView.MostTicks), "the flag off on the same level");
        Assert.IsTrue(GameStateView.IsCut(reading, arena, 1), "the battle map loaded");
        Assert.IsTrue(GameStateView.IsCut(arena, field, GameStateView.MostTicks), "back on the field map");
    }

    // ---- GameStateView.TicksBetween ---------------------------------------------------------------------------------

    private static Snapshot At(double gameTime) => new Snapshot { GameTime = gameTime };

    [Test]
    public void AnUpdateOfOneTickKeepsTheLimitsAsTheyWere()
    {
        Assert.AreEqual(1f, GameStateView.TicksBetween(At(10), At(10 + 1 / 30.0)));
        // the clock between two updates wanders a little around one tick
        Assert.AreEqual(1f, GameStateView.TicksBetween(At(10), At(10 + 1.4 / 30.0)));
        Assert.AreEqual(1f, GameStateView.TicksBetween(At(10), At(10)));
        Assert.AreEqual(1f, GameStateView.TicksBetween(null, At(10)));
    }

    [Test]
    public void AnUpdateThatFoldsTicksWidensTheLimitsUpToTheGamesCap()
    {
        Assert.AreEqual(3f, GameStateView.TicksBetween(At(10), At(10 + 3 / 30.0)));
        Assert.AreEqual(9f, GameStateView.TicksBetween(At(10), At(10 + 0.3)));
        // Sg_FrameSync never runs more than 0.3 s in one update: a longer gap is still at most 9
        Assert.AreEqual(GameStateView.MostTicks, GameStateView.TicksBetween(At(10), At(12)));
    }

    // ---- EffectBlend -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A capture of quads: (key, x) per draw, each draw one quad of 4 vertices at x, with texture "t", its colour's red
    /// x / 100 (the game's colours above 8 are unset, never drawn nor blended from).
    /// </summary>
    private static EffectDrawView.Frame Capture(uint update, params (ulong Key, float X, string Texture)[] draws)
    {
        var f = new EffectDrawView.Frame();
        SetUpdate(f, update);
        foreach (var (key, x, texture) in draws)
        {
            int first = f.VertexCount;
            EffectDrawView.Grow(ref f.Positions, first + 4); EffectDrawView.Grow(ref f.Colours, first + 4); EffectDrawView.Grow(ref f.Uvs, first + 4);
            for (int k = 0; k < 4; k++)
            {
                f.Positions[first + k] = new Vector3(x + (k & 1), k >> 1, 0);
                f.Colours[first + k] = new Color(x / 100f, 0, 0, 1);
                f.Uvs[first + k] = new Vector2(x, k);
            }
            f.Draws.Add(new EffectDrawView.Draw { Key = key, First = first, Vertices = 4, Texture = texture });
            f.VertexCount += 4;
        }
        return f;
    }

    // Frame.Update has a private setter (set by its decode); the tests set it the same way
    private static void SetUpdate(EffectDrawView.Frame f, uint update) =>
        typeof(EffectDrawView.Frame).GetProperty("Update")!.SetValue(f, update);

    [Test]
    public void AMatchedDrawMovesBetweenTwoCaptures()
    {
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t")), true);
        Assert.IsFalse(blend.Blending, "nothing to blend from yet");
        var now = Capture(11, (7, 10f, "t"));
        blend.Begin(now, true);
        Assert.IsTrue(blend.Blending);
        Assert.AreEqual(1, blend.Matched);
        blend.Blend(now, .25f);
        Assert.AreEqual(2.5f, blend.Positions[0].x, 1e-4f);
        Assert.AreEqual(.025f, blend.Colours[0].r, 1e-6f);
        blend.Blend(now, 1f);
        Assert.AreEqual(10f, blend.Positions[0].x, 1e-4f, "at 1 the capture as it is");
        // the capture itself is never changed: its UVs are its own texture frame
        Assert.AreEqual(10f, now.Positions[0].x);
        Assert.AreEqual(10f, now.Uvs[0].x);
    }

    [Test]
    public void DrawsMatchByKeyAndOrderAndOnlyWhenTheyAreTheSameShape()
    {
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t"), (7, 100f, "t"), (8, 200f, "t"), (9, 300f, "a")), true);
        // key 7's draws in the same order, key 8 gone, a new key 5, key 9 with another texture
        var now = Capture(11, (5, 50f, "t"), (7, 10f, "t"), (7, 110f, "t"), (9, 310f, "b"));
        blend.Begin(now, true);
        Assert.AreEqual(2, blend.Matched);
        blend.Blend(now, .5f);
        Assert.AreEqual(50f, blend.Positions[0].x, 1e-4f, "a new draw is drawn as it is");
        Assert.AreEqual(5f, blend.Positions[4].x, 1e-4f, "key 7's first draw blends from key 7's first");
        Assert.AreEqual(105f, blend.Positions[8].x, 1e-4f, "key 7's second from key 7's second");
        Assert.AreEqual(310f, blend.Positions[12].x, 1e-4f, "another texture is another draw");
    }

    [Test]
    public void NoBlendAtOneTimesOrAcrossAGap()
    {
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t")), false);
        blend.Begin(Capture(11, (7, 10f, "t")), false);
        Assert.IsFalse(blend.Blending, "at 1× the capture is drawn as it is");
        blend.Begin(Capture(20, (7, 20f, "t")), true);
        Assert.IsFalse(blend.Blending, "captures more than a few updates apart are not blended");
        blend.Begin(Capture(21, (7, 30f, "t")), true);
        Assert.IsTrue(blend.Blending);
        blend.Reset();
        blend.Begin(Capture(22, (7, 40f, "t")), true);
        Assert.IsFalse(blend.Blending, "after a reset (a new room) the next capture starts afresh");
    }

    [Test]
    public void BlendingFromAKeptCaptureSurvivesTheNextOne()
    {
        // three captures in a row: the second blend must start from the second capture, not the first
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t")), true);
        blend.Begin(Capture(11, (7, 10f, "t")), true);
        var third = Capture(12, (7, 30f, "t"));
        blend.Begin(third, true);
        blend.Blend(third, .5f);
        Assert.AreEqual(20f, blend.Positions[0].x, 1e-4f);
    }

    [Test]
    public void AtOneTimesNothingIsKeptAndStoppingSaysWhetherToRedraw()
    {
        // review: at 1× every capture was copied (positions, colours, draws) for a blend that never came
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t")), false);
        Assert.IsFalse(blend.Kept, "at 1× nothing is kept");
        Assert.IsFalse(blend.Stop(), "nothing blended: the drawn mesh is the capture as it is");
        // above 1×: blending, then back at 1× the blended mesh must be drawn again as the capture has it
        blend.Begin(Capture(11, (7, 0f, "t")), true);
        blend.Begin(Capture(12, (7, 10f, "t")), true);
        Assert.IsTrue(blend.Blending);
        Assert.IsTrue(blend.Stop());
        Assert.IsFalse(blend.Kept);
        Assert.IsFalse(blend.Blending);
    }

    [Test]
    public void AVertexUnsetInTheCaptureBeforeIsNotBlendedFrom()
    {
        // review: the kept copy is taken before Build zeroes out-of-range points, so a vertex the game left unset
        // (1e30, or an unset colour) was mixed in: the blend landed far off, was zeroed, and stretched to the origin
        var blend = new EffectBlend();
        var before = Capture(10, (7, 0f, "t"));
        before.Positions[0] = new Vector3(1e30f, 0, 0);
        before.Colours[1] = new Color(float.NaN, 0, 0, 1);
        blend.Begin(before, true);
        var now = Capture(11, (7, 10f, "t"));
        blend.Begin(now, true);
        blend.Blend(now, .5f);
        Assert.AreEqual(now.Positions[0], blend.Positions[0], "unset position: drawn as the capture has it");
        Assert.AreEqual(now.Colours[1], blend.Colours[1], "unset colour: drawn as the capture has it");
        Assert.AreEqual(5f, blend.Positions[2].x, 1e-4f, "the other vertices still blend");
    }

    [Test]
    public void TheShadersLerpFromTheStartsIsTheBlend()
    {
        // ClassicEffect draws lerp(start, capture, t): the starts must give what the CPU blend gives, matched draws
        // from the capture before, the rest where they are
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t"), (8, 100f, "t")), true);
        var now = Capture(11, (7, 10f, "t"), (9, 300f, "t"));
        blend.Begin(now, true);
        blend.Starts(now);
        foreach (float t in new[] { 0f, .3f, .5f, 1f })
        {
            blend.Blend(now, t);
            for (int i = 0; i < now.VertexCount; i++)
            {
                var gpu = Vector3.LerpUnclamped(blend.StartPositions[i], now.Positions[i], t);
                Assert.AreEqual(blend.Positions[i].x, gpu.x, 1e-4f, $"vertex {i} at {t}");
                Vector4 c = Vector4.LerpUnclamped(blend.StartColours[i], (Vector4)now.Colours[i], t);
                Assert.AreEqual(blend.Colours[i].r, c.x, 1e-4f, $"colour {i} at {t}");
            }
        }
        Assert.AreEqual(300f, blend.StartPositions[4].x, 1e-4f, "an unmatched draw starts where it is: it does not move");
    }

    [Test]
    public void WithoutABlendTheStartsAreTheCaptureItself()
    {
        var blend = new EffectBlend();
        var first = Capture(10, (7, 5f, "t"));
        blend.Begin(first, true);
        blend.Starts(first);
        for (int i = 0; i < first.VertexCount; i++) Assert.AreEqual(first.Positions[i], blend.StartPositions[i]);
    }

    [Test]
    public void ABlendedCaptureThatDrawsNothingDrawsAtWeightOne()
    {
        // review: a blended capture whose draws are all dropped (each waiting on its texture, say) returns from Build
        // before its starts are uploaded; _ffx_fx_t must not keep the weight of a capture before (or -1, never set)
        var view = new EffectDrawView();
        try
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var blend = (EffectBlend)typeof(EffectDrawView).GetField("_blend", flags)!.GetValue(view);
            var build = typeof(EffectDrawView).GetMethod("Build", flags)!;
            var before = Capture(10, (7, 0f, "t"));
            blend.Begin(before, true);
            var now = Capture(11, (7, 10f, "t"), (8, 20f, "t"));
            CopyInto(now, view.Capture);
            blend.Begin(view.Capture, true);
            Assert.IsTrue(blend.Blending, "the capture is blended");
            // no draw passes Build's first check (a pass past the last): nothing is uploaded
            for (int i = 0; i < view.Capture.Draws.Count; i++) { var d = view.Capture.Draws[i]; d.Pass = 9; view.Capture.Draws[i] = d; }
            build.Invoke(view, new object[] { 11u, null, .4f });
            Assert.AreEqual(1f, view.BlendWeight, "nothing blended was uploaded: the weight is 1");
            Vector3[] drawn = null;
            Assert.DoesNotThrow(() => drawn = view.DrawnPositions);
            for (int i = 0; i < view.Capture.VertexCount; i++) Assert.AreEqual(view.Capture.Positions[i], drawn[i]);
        }
        finally
        {
            // Dispose uses Destroy, which edit mode refuses: the view's only object here is its mesh
            var mesh = (Mesh)typeof(EffectDrawView).GetField("_mesh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view);
            Object.DestroyImmediate(mesh);
        }
    }

    private static void CopyInto(EffectDrawView.Frame from, EffectDrawView.Frame to)
    {
        SetUpdate(to, from.Update);
        to.Draws.Clear(); to.Draws.AddRange(from.Draws);
        EffectDrawView.Grow(ref to.Positions, from.VertexCount); EffectDrawView.Grow(ref to.Colours, from.VertexCount); EffectDrawView.Grow(ref to.Uvs, from.VertexCount);
        System.Array.Copy(from.Positions, to.Positions, from.VertexCount);
        System.Array.Copy(from.Colours, to.Colours, from.VertexCount);
        System.Array.Copy(from.Uvs, to.Uvs, from.VertexCount);
        to.VertexCount = from.VertexCount;
    }

    [Test]
    public void TheEffectsRuntimeStoppingLeavesTheWeightAtOne()
    {
        // review: _ffx_fx_t is a global only EffectsRuntime.LateUpdate sets; disabled or destroyed mid-blend, it must
        // not leave a later frame drawing a blend's start
        var go = new GameObject("fx weight test");
        try
        {
            var runtime = go.AddComponent<EffectsRuntime>();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            EffectDrawView.SetBlendWeight(.3f);
            typeof(EffectsRuntime).GetMethod("OnDisable", flags)!.Invoke(runtime, null);
            Assert.AreEqual(1f, Shader.GetGlobalFloat("_ffx_fx_t"), "disabled: the weight is 1");
            EffectDrawView.SetBlendWeight(.3f);
            typeof(EffectsRuntime).GetMethod("OnEnable", flags)!.Invoke(runtime, null);
            Assert.AreEqual(1f, Shader.GetGlobalFloat("_ffx_fx_t"), "enabled again: 1 until the first tick");
        }
        finally { EffectDrawView.SetBlendWeight(1); Object.DestroyImmediate(go); }
    }

    [Test]
    public void EveryEffectUploadCarriesTheBlendStartsSoAnyWeightLeavesItInPlace()
    {
        // ClassicEffect lerps from TEXCOORD1/2 by the global _ffx_fx_t. EffectDrawView is the shader's only user, and an
        // upload without starts writes the vertices themselves there: whatever the weight, nothing moves
        var f = Capture(10, (7, 5f, "t"), (8, 50f, "t"));
        var parts = new List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)>
            { (null, 0, 0, 6, MeshTopology.Triangles) };
        var indices = new[] { 0, 1, 2, 4, 5, 6 };
        var mesh = new Mesh();
        try
        {
            EffectDrawView.Upload(mesh, f.Positions, f.Colours, f.Uvs, f.VertexCount, indices, parts);
            var starts = new List<Vector3>(); mesh.GetUVs(1, starts);
            var colours = new List<Vector4>(); mesh.GetUVs(2, colours);
            Assert.AreEqual(f.VertexCount, starts.Count);
            Assert.AreEqual(f.VertexCount, colours.Count);
            for (int i = 0; i < f.VertexCount; i++)
            {
                Assert.AreEqual(f.Positions[i], starts[i]);
                Assert.AreEqual((Vector4)f.Colours[i], colours[i]);
            }
        }
        finally { Object.DestroyImmediate(mesh); }
        // the shader's only user is the effect view (lane B27 relies on it for the starts)
        string root = System.IO.Path.Combine(Application.dataPath, "FFXU");
        int users = 0;
        foreach (var file in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            if (!file.Contains("Tests") && System.IO.File.ReadAllText(file).Contains("Resources.Load<Shader>(\"ClassicEffect\")")) users++;
        Assert.AreEqual(1, users, "another user of ClassicEffect must fill TEXCOORD1/2 (lane B27)");
    }

    // ---- the recorder's step measure ----------------------------------------------------------------------------------

    [Test]
    public void TheStepMeasureCountsStillFramesWhileMoving()
    {
        // moving every frame: never still
        var smooth = new List<Vector3>();
        for (int i = 0; i < 20; i++) smooth.Add(new Vector3(i, 0, 0));
        Assert.AreEqual(0, GameFramesTest.StillShare(smooth, 1e-4f).Still);
        // moving every other frame (30 Hz drawn at 60): half the moving frames still
        var stepped = new List<Vector3>();
        for (int i = 0; i < 20; i++) stepped.Add(new Vector3(i / 2, 0, 0));
        var (still, moving) = GameFramesTest.StillShare(stepped, 1e-4f);
        Assert.Greater(moving, 0);
        Assert.AreEqual(.5, still / (double)moving, .1);
        // standing still: no moving frames at all
        var standing = new List<Vector3>();
        for (int i = 0; i < 20; i++) standing.Add(Vector3.one);
        Assert.AreEqual(0, GameFramesTest.StillShare(standing, 1e-4f).Moving);
    }

    // ---- lane B36: ×1 included, jumps not smeared -------------------------------------------------------------------

    [Test]
    public void EffectsBlendAtOneTimesUnlessNoSmooth3d()
    {
        bool noBlend = EffectDrawView.NoBlend, noSmooth = EffectDrawView.NoSmooth;
        try
        {
            EffectDrawView.NoBlend = false; EffectDrawView.NoSmooth = false;
            Assert.IsTrue(EffectDrawView.Blends(1), "1×: blended (lane B36)");
            Assert.IsTrue(EffectDrawView.Blends(.5), "below 1× too");
            Assert.IsTrue(EffectDrawView.Blends(4));
            EffectDrawView.NoSmooth = true;
            Assert.IsFalse(EffectDrawView.Blends(1), "--no-smooth-3d: 1× as lane B27 left it");
            Assert.IsTrue(EffectDrawView.Blends(2), "--no-smooth-3d keeps B27's blend above 1×");
            EffectDrawView.NoBlend = true;
            Assert.IsFalse(EffectDrawView.Blends(4), "--no-fx-blend: never");
        }
        finally { EffectDrawView.NoBlend = noBlend; EffectDrawView.NoSmooth = noSmooth; }
    }

    [Test]
    public void ADrawThatJumpsFurtherThanTheWarpLimitIsNotBlended()
    {
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t"), (8, 100f, "t")), true, 50f);
        // key 7 moves 10 (motion), key 8 jumps 400 (a reused particle slot, a teleport)
        var now = Capture(11, (7, 10f, "t"), (8, 500f, "t"));
        blend.Begin(now, true, 50f);
        Assert.IsTrue(blend.Blending);
        blend.Blend(now, .5f);
        Assert.AreEqual(5f, blend.Positions[0].x, 1e-4f, "the moving draw halfway");
        Assert.AreEqual(500f, blend.Positions[4].x, 1e-4f, "the jumping draw as the game has it, no smear");
        blend.Starts(now);
        Assert.AreEqual(0f, blend.StartPositions[0].x, 1e-4f, "the GPU's start: the moving draw from where it was");
        Assert.AreEqual(500f, blend.StartPositions[4].x, 1e-4f, "the GPU's start: the jumping draw where it is");
    }

    [Test]
    public void EveryDrawJumpingDrawsTheCaptureAsItIs()
    {
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t")), true, 50f);
        var now = Capture(11, (7, 1000f, "t"));
        blend.Begin(now, true, 50f);
        blend.Starts(now);
        for (int i = 0; i < now.VertexCount; i++) Assert.AreEqual(now.Positions[i], blend.StartPositions[i]);
    }

    /// <summary>One draw of <paramref name="quads"/> particles (four vertices each), the i-th at x = i * 10 + shift.</summary>
    private static EffectDrawView.Frame Batch(uint update, int quads, float shift, int respawned = -1, float to = 0)
    {
        var f = new EffectDrawView.Frame();
        SetUpdate(f, update);
        int n = quads * 4;
        EffectDrawView.Grow(ref f.Positions, n); EffectDrawView.Grow(ref f.Colours, n); EffectDrawView.Grow(ref f.Uvs, n);
        for (int v = 0; v < n; v++)
        {
            float x = v / 4 == respawned ? to : v / 4 * 10 + shift;
            f.Positions[v] = new Vector3(x + (v & 1), (v >> 1) & 1, 0);
            f.Colours[v] = Color.white;
        }
        f.Draws.Add(new EffectDrawView.Draw { Key = 7, First = 0, Vertices = n, Texture = "t" });
        f.VertexCount = n;
        return f;
    }

    [Test]
    public void AParticleRespawnedInABatchIsNotSmearedWhileTheOthersMove()
    {
        // review (B36): the warp check took a draw's middle, so one respawned particle of a ten-particle batch moved it
        // by a tenth of its jump (170 → 17, under the 50 limit) and was drawn sliding across the screen
        var blend = new EffectBlend();
        blend.Begin(Batch(10, 10, 0), true, 50f);
        var now = Batch(11, 10, 2, respawned: 3, to: 200);
        blend.Begin(now, true, 50f);
        blend.Starts(now);
        blend.Blend(now, .5f);
        for (int v = 0; v < now.VertexCount; v++)
        {
            if (v / 4 == 3)
            {
                Assert.AreEqual(now.Positions[v], blend.StartPositions[v], "the respawned particle starts where it is");
                Assert.AreEqual(now.Positions[v].x, blend.Positions[v].x, 1e-4f);
            }
            else
            {
                Assert.AreEqual(now.Positions[v].x - 2, blend.StartPositions[v].x, 1e-4f, $"vertex {v} moves from where it was");
                Assert.AreEqual(now.Positions[v].x - 1, blend.Positions[v].x, 1e-4f, $"vertex {v} halfway");
            }
        }
    }

    [Test]
    public void AParticleIsBlendedWholeOrNotAtAll()
    {
        // one vertex of a quad over the limit: the whole quad is drawn as the game has it, never torn
        var blend = new EffectBlend();
        blend.Begin(Batch(10, 2, 0), true, 50f);
        var now = Batch(11, 2, 1);
        now.Positions[1] += new Vector3(60, 0, 0);
        blend.Begin(now, true, 50f);
        blend.Starts(now);
        for (int v = 0; v < 4; v++) Assert.AreEqual(now.Positions[v], blend.StartPositions[v], $"vertex {v}");
        for (int v = 4; v < 8; v++) Assert.AreEqual(now.Positions[v].x - 1, blend.StartPositions[v].x, 1e-4f, $"vertex {v}");
    }

    [Test]
    public void AMeshThatIsNotQuadsBlendsWholeOrNotAtAll()
    {
        // a 3-vertex draw (a mesh, not a particle batch) with one vertex over the limit: the whole draw as it is
        var blend = new EffectBlend();
        var before = Tri(10, 0, 0);
        blend.Begin(before, true, 50f);
        var now = Tri(11, 1, 60);
        blend.Begin(now, true, 50f);
        blend.Starts(now);
        for (int v = 0; v < 3; v++) Assert.AreEqual(now.Positions[v], blend.StartPositions[v], $"vertex {v}");
        blend.Begin(Tri(12, 2, 1), true, 50f);
        Assert.IsTrue(blend.Blending, "a small move still blends");
    }

    private static EffectDrawView.Frame Tri(uint update, float shift, float lastExtra)
    {
        var f = new EffectDrawView.Frame();
        SetUpdate(f, update);
        for (int v = 0; v < 3; v++) { f.Positions[v] = new Vector3(v + shift + (v == 2 ? lastExtra : 0), 0, 0); f.Colours[v] = Color.white; }
        f.Draws.Add(new EffectDrawView.Draw { Key = 9, First = 0, Vertices = 3, Texture = "t" });
        f.VertexCount = 3;
        return f;
    }

    [Test]
    public void WithoutAWarpLimitEveryMatchedVertexBlends()
    {
        // above 1× with no limit given (the B27 call): a far move still blends
        var blend = new EffectBlend();
        blend.Begin(Capture(10, (7, 0f, "t")), true);
        var now = Capture(11, (7, 1000f, "t"));
        blend.Begin(now, true);
        blend.Starts(now);
        Assert.AreEqual(0f, blend.StartPositions[0].x, 1e-4f);
    }

    [Test]
    public void TheStartColoursAreTheCapturesColoursWhereNothingBlends()
    {
        var blend = new EffectBlend();
        var first = Capture(10, (7, 5f, "t"), (8, 30f, "t"));
        first.Colours[5] = new Color(.1f, .2f, .3f, .4f);
        blend.Begin(first, true);
        blend.Starts(first);
        for (int i = 0; i < first.VertexCount; i++) Assert.AreEqual((Vector4)first.Colours[i], blend.StartColours[i], $"colour {i}");
    }

    /// <summary>Lane B383: an indexed non-quad triangle mesh draw (3 vertices per triangle, IndexCount == Vertices).</summary>
    private static EffectDrawView.Frame TriMesh(uint update, Vector3[] positions)
    {
        var f = new EffectDrawView.Frame();
        SetUpdate(f, update);
        int n = positions.Length;
        EffectDrawView.Grow(ref f.Positions, n); EffectDrawView.Grow(ref f.Colours, n);
        EffectDrawView.Grow(ref f.Uvs, n); EffectDrawView.Grow(ref f.Indices, n);
        for (int i = 0; i < n; i++)
        {
            f.Positions[i] = positions[i];
            f.Colours[i] = Color.white;
            f.Uvs[i] = new Vector2(0.5f, 0.5f);
            f.Indices[i] = i;
        }
        f.Draws.Add(new EffectDrawView.Draw { Key = 0x46650900000000Aul, First = 0, Vertices = n, IndexFirst = 0, IndexCount = n, Texture = "ice" });
        f.VertexCount = n;
        f.IndexCount = n;
        return f;
    }

    [Test]
    public void ScrambledTriangleMeshStreamDoesNotBlendWhileCoherentMeshStillBlends()
    {
        // Lane B383 (owner reports 1604 & 1606): FFX's model-VFX / KeDttMdl fills compact backface-culled triangles
        // into fixed buffers (e.g. 357/384 verts on Shiva's ice crystals, 768 verts on Anima's shockwaves). When a
        // triangle is culled, every later triangle shifts left by 3 vertices; vertex k jumps 10-35 units (under
        // WarpDistance = 50), so EffectBlend tore every crystal into exploding spikes.
        // Build 4 triangles (12 vertices: divisible by 4, NOT quads because IndexCount == Vertices == 12).
        Vector3[] frameA =
        {
            new(0, 0, 0), new(4, 0, 0), new(2, 4, 0),       // tri 0
            new(10, 0, 0), new(14, 0, 0), new(12, 4, 0),    // tri 1
            new(0, 18, 0), new(4, 18, 0), new(2, 22, 0),    // tri 2
            new(15, 18, 0), new(19, 18, 0), new(17, 22, 0), // tri 3
        };
        // Frame B: tri 0 culled, tri 1..3 shift left by one triangle, tail collapsed — every vertex jump is 10..26 (< 50!).
        Vector3[] frameBScrambled =
        {
            new(10, 0, 0), new(14, 0, 0), new(12, 4, 0),    // was tri 1 (jump 10)
            new(0, 18, 0), new(4, 18, 0), new(2, 22, 0),    // was tri 2 (jump 20.6)
            new(15, 18, 0), new(19, 18, 0), new(17, 22, 0), // was tri 3 (jump 15)
            new(5, 5, 0), new(5, 5, 0), new(5, 5, 0),       // collapsed tail (jump ~18)
        };
        // Twist vertices differently inside the shifted slots (as different crystal facets have different shapes/orientations)
        frameBScrambled[1] = new(16, 1, 3);
        frameBScrambled[4] = new(3, 25, -4);
        frameBScrambled[7] = new(21, 14, 5);

        var blend = new EffectBlend();
        blend.Begin(TriMesh(10, frameA), true, 50f);
        var scrambled = TriMesh(11, frameBScrambled);
        blend.Begin(scrambled, true, 50f);
        blend.Starts(scrambled);
        for (int i = 0; i < scrambled.VertexCount; i++)
            Assert.AreEqual(scrambled.Positions[i], blend.StartPositions[i], $"scrambled mesh vertex {i} must not blend");

        // A coherently moving 12-vertex triangle mesh (every triangle translates by (2, 1, 0)) MUST still blend smoothly!
        var frameBCoherent = new Vector3[frameA.Length];
        for (int i = 0; i < frameA.Length; i++) frameBCoherent[i] = frameA[i] + new Vector3(2, 1, 0);
        var blend2 = new EffectBlend();
        blend2.Begin(TriMesh(20, frameA), true, 50f);
        var coherent = TriMesh(21, frameBCoherent);
        blend2.Begin(coherent, true, 50f);
        blend2.Starts(coherent);
        for (int i = 0; i < coherent.VertexCount; i++)
            Assert.AreEqual(frameA[i], blend2.StartPositions[i], $"coherent mesh vertex {i} must still blend");

        // A 12-vertex triangle mesh (IndexCount == 12, NOT quads!) with one vertex jumping > warp must reject the
        // WHOLE draw rather than splitting triangles across 4-vertex groups.
        var frameBOneWarp = (Vector3[])frameBCoherent.Clone();
        frameBOneWarp[5] += new Vector3(60, 0, 0); // vertex 5 is in tri 1 (indices 3,4,5) -> crosses 4-vertex boundary (0..3 / 4..7)!
        var blend3 = new EffectBlend();
        blend3.Begin(TriMesh(30, frameA), true, 50f);
        var warped = TriMesh(31, frameBOneWarp);
        blend3.Begin(warped, true, 50f);
        blend3.Starts(warped);
        Assert.AreEqual(warped.Positions[3], blend3.StartPositions[3], "vertex 3 of triangle (3,4,5) must not tear from warped vertex 5");
    }

    [Test]
    public void AtOneCrossFadeStillFadesScrambledTriangleMesh()
    {
        // Lane B383 review: EffectDrawView.AtOne.AppendBlend previously used `continue` when TrianglesScrambled
        // fired, skipping the cross-fade `share` colour scaling for scrambled triangle draws.
        Vector3[] frameA =
        {
            new(0, 0, 0), new(4, 0, 0), new(2, 4, 0),
            new(10, 0, 0), new(14, 0, 0), new(12, 4, 0),
            new(0, 18, 0), new(4, 18, 0), new(2, 22, 0),
            new(15, 18, 0), new(19, 18, 0), new(17, 22, 0),
        };
        Vector3[] frameBScrambled =
        {
            new(10, 0, 0), new(16, 1, 3), new(12, 4, 0),
            new(0, 18, 0), new(3, 25, -4), new(2, 22, 0),
            new(15, 18, 0), new(21, 14, 5), new(17, 22, 0),
            new(5, 5, 0), new(5, 5, 0), new(5, 5, 0),
        };
        var a = TriMesh(10, frameA);
        var b = TriMesh(11, frameBScrambled);
        var view = new EffectDrawView();
        view.AtOneAppendBlendForTest(a, b, w: 0.5f, span: 1.0, share: 0.25f);
        var mix = view.AtOneMixForTest;
        Assert.AreEqual(b.VertexCount, mix.VertexCount);
        for (int i = 0; i < mix.VertexCount; i++)
        {
            Assert.AreEqual(b.Positions[i], mix.Positions[i], $"scrambled vertex {i} position must not blend");
            Assert.That(mix.Colours[i].a, Is.EqualTo(0.25f).Within(1e-4f), $"scrambled vertex {i} alpha must still scale by cross-fade share");
        }
    }
}
