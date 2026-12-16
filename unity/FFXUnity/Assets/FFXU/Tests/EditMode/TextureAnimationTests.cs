// FFXU (lane B19, room-animations): a map's texture animations take the frames the game's state names.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Tests;
using NUnit.Framework;
using UnityEngine;

public sealed class TextureAnimationTests
{
    private const string Side = @"{""format"": 1, ""animations"": [
        {""name"": ""0_8_184_140"", ""interval"": 0.5, ""frames"": [""a/f0.dds.phyre"", ""a/f1.dds.phyre"", ""a/f2.dds.phyre""], ""materials"": [8]},
        {""name"": ""12032_20_000_000"", ""interval"": 0.5, ""frames"": [""b/f0.dds.phyre"", ""b/f1.dds.phyre""], ""materials"": [3, 7]},
        {""name"": ""still"", ""interval"": 0.5, ""frames"": [""c/f0.dds.phyre""], ""materials"": [1]}]}";

    private static readonly int TexId = Shader.PropertyToID("_Tex");
    private readonly List<UnityEngine.Object> _made = new();

    [TearDown]
    public void Destroy()
    {
        foreach (var o in _made) if (o) UnityEngine.Object.DestroyImmediate(o);
        _made.Clear();
    }

    private Texture2D Texture(string name)
    {
        var t = new Texture2D(2, 2) { name = name };
        _made.Add(t);
        return t;
    }

    private Material Material(Texture own)
    {
        var m = new Material(Resources.Load<Shader>("ClassicLayer"));
        m.SetTexture(TexId, own);
        _made.Add(m);
        return m;
    }

    /// <summary>The game's state as the native side encodes it (native/ffx-unity-core/src/texanim.rs).</summary>
    private static (byte[] Bytes, int Length) State(uint update, params (string Name, uint Frame, uint Frames, bool Playing)[] rows)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write(Encoding.ASCII.GetBytes("TXAN")); w.Write(update); w.Write((uint)rows.Length);
        foreach (var r in rows)
        {
            w.Write(r.Frame); w.Write(r.Frames); w.Write((byte)(r.Playing ? 1 : 0));
            var name = Encoding.ASCII.GetBytes(r.Name);
            w.Write((byte)name.Length); w.Write(name);
        }
        // room to spare, as the copied buffer has
        w.Write(new byte[64]);
        return (s.ToArray(), (int)s.Length - 64);
    }

    private (TextureAnimations Animations, Material Layer, Texture2D Own, Texture2D[] Frames) Layer()
    {
        var rows = TextureAnimations.Parse(Side);
        var own = Texture("own");
        var layer = Material(own);
        rows[0].Materials.Add((layer, own));
        var animations = new TextureAnimations(rows, "/map/test/");
        var frames = new[] { Texture("f0"), Texture("f1"), Texture("f2") };
        return (animations, layer, own, frames);
    }

    [Test]
    public void TheSideFileGivesTheAnimationsOfMoreThanOneFrame()
    {
        var rows = TextureAnimations.Parse(Side);
        Assert.That(rows, Has.Count.EqualTo(2), "an animation of one frame has nothing to play");
        Assert.That(rows[0].Name, Is.EqualTo("0_8_184_140"));
        Assert.That(rows[0].Frames, Is.EqualTo(new[] { "a/f0.dds.phyre", "a/f1.dds.phyre", "a/f2.dds.phyre" }));
        Assert.That(rows[0].MaterialIndices, Is.EqualTo(new[] { 8 }));
        Assert.That(rows[1].MaterialIndices, Is.EqualTo(new[] { 3, 7 }));
        Assert.Throws<InvalidDataException>(() => TextureAnimations.Parse(@"{""format"": 2, ""animations"": []}"));
        Assert.That(TextureAnimations.Parse(@"{""format"": 1}"), Is.Empty);
    }

    [Test]
    public void AMaterialShowsTheFrameTheGameNames()
    {
        var (animations, layer, own, frames) = Layer();
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);
        Assert.That(animations.Loaded, Is.EqualTo(3));
        Assert.That(animations.Total, Is.EqualTo(5), "three frames and two");

        animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(own), "before the game's state says a frame");

        var state = State(100, ("0_0_512_448", 0, 1, false), ("0_8_184_140", 2, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[2]));

        state = State(101, ("0_8_184_140", 0, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[0]), "frame 0 is a frame's texture too, not the material's own");

        // a frame past the import's, an animation the state no longer names, a state that is not one: the last frame stays
        state = State(102, ("0_8_184_140", 9, 16, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[0]));
        state = State(103, ("other", 1, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[0]));
        animations.Apply(new byte[8], 0); animations.Show();
        animations.Apply(Encoding.ASCII.GetBytes("nope then twelve"), 16); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[0]));

        // a state cut short names nothing past the cut
        state = State(104, ("0_8_184_140", 1, 3, false));
        animations.Apply(state.Bytes, state.Length - 3); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[0]));
    }

    [Test]
    public void AFrameWaitsForItsTextureAndTheModelGetsItsOwnBack()
    {
        var (animations, layer, own, frames) = Layer();
        var a = animations.Animations[0];
        animations.Set(a, 0, frames[0]);
        var state = State(1, ("0_8_184_140", 1, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(own), "frame 1's texture is not read yet: nothing changes");
        animations.Set(a, 1, frames[1]);
        animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[1]), "shown once it is there, without a new state");

        // the frames' textures are this object's: they go with it (the tear-down must not destroy them twice)
        _made.Remove(frames[0]); _made.Remove(frames[1]);
        animations.Dispose();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(own), "the import's material outlives the room");
        Assert.That(animations.Loaded, Is.EqualTo(0));
        Assert.That(a.Textures[1], Is.Null);
    }

    [Test]
    public void ANameTwiceTakesTheGamesFirstOfThatName()
    {
        // The game finds an animation by name and takes the first so named (TextureAnimation_FindByName): a
        // second one of the same name never drives a material. (No map file of the game has a name twice.)
        var rows = TextureAnimations.Parse(Side);
        var (ownA, ownB) = (Texture("own a"), Texture("own b"));
        var (first, second) = (Material(ownA), Material(ownB));
        rows[0].Materials.Add((first, ownA));
        var twin = TextureAnimations.Parse(Side)[0];
        twin.Materials.Add((second, ownB));
        rows.Insert(1, twin);
        var animations = new TextureAnimations(rows, "/map/test/");
        var (a, b) = (new[] { Texture("a0"), Texture("a1"), Texture("a2") }, new[] { Texture("b0"), Texture("b1"), Texture("b2") });
        for (int i = 0; i < 3; i++) { animations.Set(rows[0], i, a[i]); animations.Set(rows[1], i, b[i]); }
        var state = State(1, ("0_8_184_140", 1, 3, false), ("0_8_184_140", 2, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(first.GetTexture(TexId), Is.SameAs(a[1]));
        Assert.That(second.GetTexture(TexId), Is.SameAs(b[1]), "frame 1, the first row's: not the second row's frame 2");
        Assert.That(rows[1].Wanted, Is.EqualTo(1));
    }

    [Test]
    public void ATextureBoundAfterTheModelWasMadeIsTheOneGivenBack()
    {
        var (animations, layer, _, frames) = Layer();
        var a = animations.Animations[0];
        animations.Set(a, 0, frames[0]); animations.Set(a, 1, frames[1]);
        // a water material's textures arrive after the model is made (TextureFetcher.BindWater)
        var late = Texture("bound later");
        layer.SetTexture(TexId, late);
        var state = State(1, ("0_8_184_140", 1, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[1]));
        // a frame is not taken for the material's own
        state = State(2, ("0_8_184_140", 0, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(a.Materials[0].Own, Is.SameAs(late));
        _made.Remove(frames[0]); _made.Remove(frames[1]);
        animations.Dispose();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(late));
    }

    [Test]
    public void AFramesRowsAreTurnedBottomFirst()
    {
        // 2 x 3 pixels, each row its own value; an odd height keeps its middle row
        var pixels = new byte[2 * 3 * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i / 8 + 1);
        TextureAnimations.FlipRows(pixels, 2, 3);
        Assert.That(pixels[0], Is.EqualTo(3));
        Assert.That(pixels[8], Is.EqualTo(2));
        Assert.That(pixels[16], Is.EqualTo(1));
        Assert.That(pixels[23], Is.EqualTo(1));
        TextureAnimations.FlipRows(pixels, 2, 3);
        Assert.That(pixels[0], Is.EqualTo(1), "twice is the picture again");
    }

    // ---- the minimap's own materials (Map/MapRenderer.cs) follow the room's -------------------------------------------

    [Test]
    public void TheMinimapsMaterialTakesTheFrameAndNeverKeepsADestroyedOne()
    {
        var (animations, layer, own, frames) = Layer();
        var a = animations.Animations[0];
        animations.Set(a, 0, frames[0]); animations.Set(a, 1, frames[1]);
        var copy = Material(null);
        var map = new FFXU.Runtime.RoomMap.SurfaceTextures();
        map.Add(layer, copy);
        Assert.That(copy.GetTexture(TexId), Is.SameAs(own));
        Assert.That(map.Refresh(), Is.EqualTo(0), "nothing changed: nothing to redraw");

        var state = State(1, ("0_8_184_140", 1, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(copy.GetTexture(TexId), Is.SameAs(own), "the copy made when the room was set stands still");
        Assert.That(map.Refresh(), Is.EqualTo(1));
        Assert.That(copy.GetTexture(TexId), Is.SameAs(frames[1]), "the frame the room shows");
        Assert.That(map.Refresh(), Is.EqualTo(0));

        // the room is left: its animations give the material its own texture back and destroy their frames
        _made.Remove(frames[0]); _made.Remove(frames[1]);
        animations.Dispose();
        Assert.That(frames[1] == null, "the frame is destroyed");
        Assert.That(map.Refresh(), Is.EqualTo(1));
        Assert.That(copy.GetTexture(TexId), Is.SameAs(own), "not the destroyed frame");

        Allocations.None("the minimap's textures", () => { for (int i = 0; i < 64; i++) map.Refresh(); });
        map.Clear();
        layer.SetTexture(TexId, frames[2]);
        Assert.That(map.Refresh(), Is.EqualTo(0), "a room that was cleared follows nothing");
    }

    // ---- the room check's walk (RoomAnimTest): it stops at once where it cannot pass ---------------------------------

    private const double Dt = 1 / 60.0;

    [Test]
    public void AWalkThatGetsNearerIsNeverStopped()
    {
        var guard = new WalkGuard();
        float left = 500;
        // a minute of walking, with a talk of ten seconds on the way
        for (int i = 0; i < 3600; i++)
        {
            bool talk = i >= 600 && i < 1200;
            var stop = talk ? guard.Scene(Dt) : guard.Walking(Dt, left -= .1f);
            Assert.That(stop, Is.EqualTo(WalkGuard.Stop.No), $"frame {i}");
        }
    }

    [Test]
    public void AWalkThatGetsNoNearerStopsAfterFiveSeconds()
    {
        var guard = new WalkGuard();
        Assert.That(guard.Walking(Dt, 100), Is.EqualTo(WalkGuard.Stop.No));
        int frames = 0;
        // pressing at a wall: back and forth within a step
        while (guard.Walking(Dt, 100 + (frames % 2) * .5f) == WalkGuard.Stop.No && frames < 10000) frames++;
        Assert.That(frames * Dt, Is.EqualTo(WalkGuard.StallSeconds).Within(.1), "stuck, and at once");
        // another way tried (the keys the other way round) gets its own five seconds, once
        guard.Again(100);
        Assert.That(guard.Walking(Dt, 100), Is.EqualTo(WalkGuard.Stop.No));
    }

    [Test]
    public void AGuardWhoTurnsThePlayerBackEndsTheWalk()
    {
        // what the owner watched at Besaid's temple: a scene pushes the player back, the walk presses on again
        var guard = new WalkGuard();
        var stop = WalkGuard.Stop.No;
        double seconds = 0;
        for (float left = 50; left > 7; left -= .2f) { guard.Walking(Dt, left); seconds += Dt; }
        for (int round = 0; round < 100 && stop == WalkGuard.Stop.No; round++)
        {
            // the guard speaks for two seconds, then the player has a second back where he was pushed to
            for (int i = 0; i < 120 && stop == WalkGuard.Stop.No; i++) { stop = guard.Scene(Dt); seconds += Dt; }
            for (int i = 0; i < 60 && stop == WalkGuard.Stop.No; i++) { stop = guard.Walking(Dt, 9 - i * .03f); seconds += Dt; }
        }
        Assert.That(stop, Is.EqualTo(WalkGuard.Stop.TurnedBack).Or.EqualTo(WalkGuard.Stop.Stuck));
        Assert.That(seconds, Is.LessThan(20), "not minutes");
        Assert.That(WalkGuard.Why(stop), Is.Not.Empty);
    }

    [Test]
    public void ASceneThatDoesNotEndStopsTheWalk()
    {
        var guard = new WalkGuard();
        guard.Walking(Dt, 100);
        int frames = 0;
        while (guard.Scene(Dt) == WalkGuard.Stop.No && frames < 100000) frames++;
        Assert.That(frames * Dt, Is.EqualTo(WalkGuard.SceneSeconds).Within(.1));
        // scenes with steps nearer between them are people talking on the way, however many
        guard = new WalkGuard();
        for (int i = 0; i < 600; i++)
        {
            var stop = i % 100 == 99 ? guard.Scene(Dt) : guard.Walking(Dt, 500 - i);
            Assert.That(stop, Is.EqualTo(WalkGuard.Stop.No), $"frame {i}");
        }
    }

    [Test]
    public void ARoomIsNotCompleteBeforeItsLayersAreThere()
    {
        var layers = new MapLayers();
        Assert.That(layers.Pending(""), Is.False, "no room, nothing to wait for");
        Assert.That(layers.Pending("/map/hiku/hiku00/"), Is.True, "a room whose layers were never asked for");
        // a level that is no map has no layers: ready at once, and only that level
        layers.Load(null!, null!, "battle", default);
        Assert.That(layers.Pending("battle"), Is.False);
        Assert.That(layers.Pending("/map/hiku/hiku00/"), Is.True);
    }

    /// <summary>Every state of the pending rule (the review of 34cb5cf): read but not shown is still pending.</summary>
    [Test]
    public void ARoomsLayersArePendingUntilShown()
    {
        const string room = "/map/hiku/hiku00/";
        Assert.That(MapLayers.IsPending(room, "", false, true), Is.True, "not read yet");
        Assert.That(MapLayers.IsPending(room, "/map/other/", true, false), Is.True, "another room's layers are ready");
        Assert.That(MapLayers.IsPending(room, room, true, false), Is.True, "read, not shown yet");
        Assert.That(MapLayers.IsPending(room, room, true, true), Is.False, "read and shown");
        Assert.That(MapLayers.IsPending(room, room, false, true), Is.False, "ready with no layers to show");
    }

    [Test]
    public void TakingTheGamesFramesAllocatesNothing()
    {
        var (animations, _, _, frames) = Layer();
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);
        var states = new[] { State(1, ("0_0_512_448", 0, 1, false), ("0_8_184_140", 1, 3, false)), State(2, ("0_8_184_140", 2, 3, false)) };
        int n = 0;
        Allocations.None("a game update's frames", () =>
        {
            for (int i = 0; i < 64; i++)
            {
                var s = states[n++ & 1];
                animations.Apply(s.Bytes, s.Length);
                animations.Show();
            }
        });
        Assert.That(a.Shown, Is.GreaterThan(0));
    }

    // ---- lane B451: a timer-driven cyclic loop (the airship NavMap radar) draws smoothly at its x1 real-time
    // rate whatever the game speed; everything the game's script sets frame by frame stays on the game's frames --

    [Test]
    public void OnlyACyclicAnimationSeenWrappingIsTheSmoothLoopClass()
    {
        // the radar's driver — the game's timer or the field code that sets the 2D layers' frames each
        // update — does not matter: Cyclic latches only from a fresh observed wrap, and that wrap is the
        // class. A row never seen wrapping is not in it.
        Assert.That(TextureAnimations.IsSmoothLoop(playing: true, cyclic: true), Is.True);
        Assert.That(TextureAnimations.IsSmoothLoop(playing: false, cyclic: true), Is.True, "the live radar row: the field code steps it, playing 0");
        Assert.That(TextureAnimations.IsSmoothLoop(playing: true, cyclic: false), Is.False, "not seen wrapping yet");
        Assert.That(TextureAnimations.IsSmoothLoop(playing: false, cyclic: false), Is.False);
    }

    [Test]
    public void TheLoopRateIsTheX1RealTimeRateWhateverTheGameSpeed()
    {
        // the game updates 30 times a second at x1 (B43), so a timer-driven animation stepping one frame an
        // update turns 30 frames a real second: the same rate at x1, x2, x3 and x4
        Assert.That(TextureAnimations.LoopRatePerSecond(1.0), Is.EqualTo(30.0).Within(1e-9));
        Assert.That(TextureAnimations.LoopRatePerSecond(0.5), Is.EqualTo(15.0).Within(1e-9));
        Assert.That(TextureAnimations.LoopRatePerSecond(2.0), Is.EqualTo(60.0).Within(1e-9));
        // a nonsense estimate is clamped
        Assert.That(TextureAnimations.LoopRatePerSecond(100.0), Is.EqualTo(240.0).Within(1e-9));
        Assert.That(TextureAnimations.LoopRatePerSecond(-1.0), Is.EqualTo(0.0).Within(1e-9));
    }

    [Test]
    public void TheLoopPlayheadBlendsCyclicallyAcrossTheWrap()
    {
        var (display, next, weight) = TextureAnimations.LoopDisplay(29.5, 30);
        Assert.That(display, Is.EqualTo(29));
        Assert.That(next, Is.EqualTo(0), "the wrap blends the last frame into the first");
        Assert.That(weight, Is.EqualTo(0.5f).Within(1e-5));
        (display, next, weight) = TextureAnimations.LoopDisplay(0.25, 30);
        Assert.That(display, Is.EqualTo(0));
        Assert.That(next, Is.EqualTo(1));
        Assert.That(weight, Is.EqualTo(0.25f).Within(1e-5));
        // far past one revolution, still the same place
        (display, _, _) = TextureAnimations.LoopDisplay(90.75, 30);
        Assert.That(display, Is.EqualTo(0));
    }

    [Test]
    public void FramesPerUpdateMovesTowardWhatTheGameMeasured()
    {
        // the game moved the target one frame over three updates: the estimate moves a third of the way
        Assert.That(TextureAnimations.NextFramesPerUpdate(1.0, 1, 3), Is.EqualTo(0.8).Within(1e-9));
        // one frame an update (the radar): the estimate stays
        Assert.That(TextureAnimations.NextFramesPerUpdate(1.0, 1, 1), Is.EqualTo(1.0).Within(1e-9));
        // a nonsense measurement is clamped to 4 frames an update: 0.7 + 4 * 0.3
        Assert.That(TextureAnimations.NextFramesPerUpdate(1.0, 9, 1), Is.EqualTo(1.9).Within(1e-9));
    }

    [Test]
    public void APlayingCyclicLoopDrawsSmoothlyAtItsX1RateAtOneAndThree()
    {
        var (animations, layer, own, frames) = Layer();
        animations.SmoothLoops = true; // lane B451: the 2D prerender room surface opts in (MapLayers' kind)
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);
        Assert.That(a.Cyclic, Is.False, "nothing seen yet");
        Assert.That(a.FramesPerUpdate, Is.EqualTo(1.0).Within(1e-9), "the game's usual step");

        // the game steps its timer: 1, 2, 0 (the wrap marks it cyclic), 1, 2, 0 ... one frame an update
        // (updates 10..15), while the frontend draws at 60 fps
        int[] path = { 1, 2, 0, 1, 2, 0 };
        for (int i = 0; i < path.Length; i++)
        {
            var s = State((uint)(10 + i), ("0_8_184_140", (uint)path[i], 3, true));
            animations.Apply(s.Bytes, s.Length);
        }
        Assert.That(a.Cyclic, Is.True, "0 after 2 is a wrap");
        Assert.That(a.FramesPerUpdate, Is.EqualTo(1.0).Within(1e-6));

        // at x1, drawn frames advance the playhead smoothly (half a frame a draw at 60 fps), never a
        // whole-frame 30 Hz jump, and the drawn frames blend across the wrap; the playhead is re-pinned by
        // whole revolutions to stay near the game's frame, so measure the drawn rotation, not the raw position
        double rot = 0, lastDeg = a.Position / 3.0 * 360.0, maxFrameStep = 0;
        for (int i = 0; i < 60; i++)
        {
            animations.Step(1f / 60f, 1.0, held: false, gameRunning: true);
            double deg = a.Position / 3.0 * 360.0;
            double adv = Math.Abs(Mathf.DeltaAngle((float)lastDeg, (float)deg));
            rot += adv;
            maxFrameStep = Math.Max(maxFrameStep, adv / 120.0);
            lastDeg = deg;
        }
        Assert.That(rot, Is.EqualTo(3600.0).Within(180.0), "one second at the x1 rate: 30 frames = 10 revolutions of 3 frames");
        Assert.That(maxFrameStep, Is.LessThan(0.75), "never a whole-frame jump in one draw (MaxStepPerDraw-like)");
        Assert.That(a.BlendWeight, Is.GreaterThan(0f).And.LessThan(1f), "a fractional playhead blends");
        Assert.That(a.DisplayFrame, Is.Not.EqualTo(a.BlendNext), "cyclic next");

        // at x3 the drawn frames still show the game's updates one a drawn frame (the display is faster than
        // 3x30 updates a second), so Apply sees the same per-update traffic and the EMA reads the same
        // frames-per-update: the playhead turns at the same real-time rate (30 frames/s), not 3x.
        rot = 0; lastDeg = a.Position / 3.0 * 360.0;
        for (int i = 0; i < 60; i++)
        {
            animations.Step(1f / 60f, 3.0, held: false, gameRunning: true);
            double deg = a.Position / 3.0 * 360.0;
            rot += Math.Abs(Mathf.DeltaAngle((float)lastDeg, (float)deg));
            lastDeg = deg;
        }
        Assert.That(rot, Is.EqualTo(3600.0).Within(180.0), "x3 turns no faster than x1 (still 30 frames a second)");

        // held (under the menu) and a game that stopped updating (paused) freeze the loop
        double before = a.Position;
        animations.Step(1f / 60f, 1.0, held: true, gameRunning: true);
        animations.Step(1f / 60f, 1.0, held: false, gameRunning: false);
        Assert.That(a.Position, Is.EqualTo(before).Within(1e-6));

        // the game stops playing it (its script takes the frame back): the exact game frame again
        var stopped = State(40, ("0_8_184_140", 2, 3, false));
        animations.Apply(stopped.Bytes, stopped.Length);
        animations.Step(1f / 60f, 1.0, held: false, gameRunning: true);
        Assert.That(a.DisplayFrame, Is.EqualTo(2), "back on the game's exact frame");
        Assert.That(a.BlendWeight, Is.EqualTo(0f).Within(1e-6));
        animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[2]));
    }

    [Test]
    public void ASmoothOffRunKeepsTheGamesExactFrames()
    {
        var (animations, layer, own, frames) = Layer();
        animations.SmoothLoops = true; // lane B451: the 2D prerender room surface opts in (MapLayers' kind)
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);
        int[] path = { 1, 2, 0, 1 };
        for (int i = 0; i < path.Length; i++)
        {
            var s = State((uint)(10 + i), ("0_8_184_140", (uint)path[i], 3, true));
            animations.Apply(s.Bytes, s.Length);
        }
        Assert.That(a.Cyclic, Is.True);
        TextureAnimations.SmoothOffForTest = true;
        try
        {
            animations.Step(1f / 60f, 1.0, held: false, gameRunning: true);
            animations.Show();
            Assert.That(a.DisplayFrame, Is.EqualTo(1), "the game's frame");
            Assert.That(a.BlendWeight, Is.EqualTo(0f).Within(1e-6), "no blend");
            Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[1]));
        }
        finally { TextureAnimations.SmoothOffForTest = false; }
    }

    [Test]
    public void AScriptSteppedCyclicLoopSmoothsLikeATimerLoop()
    {
        // the live NavMap radar row: the field code sets the 2D layer's frame each update (rcbgSceneProcLayer),
        // so playing is 0; it still steps steadily (one frame every two updates) and wraps, which is the same
        // cyclic loop and must smooth at its measured x1 real-time rate
        var (animations, layer, own, frames) = Layer();
        animations.SmoothLoops = true; // lane B451: the 2D prerender room surface opts in (MapLayers' kind)
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);
        Assert.That(a.Cyclic, Is.False);

        // updates 10, 12, 14, 16 — one frame every two updates; the third change wraps 2 -> 0
        int[] path = { 1, 2, 0, 1 };
        for (int i = 0; i < path.Length; i++)
        {
            var s = State((uint)(10 + 2 * i), ("0_8_184_140", (uint)path[i], 3, false));
            animations.Apply(s.Bytes, s.Length);
        }
        Assert.That(a.Cyclic, Is.True, "a fresh wrap while stepping marks the script row cyclic");
        Assert.That(a.FramesPerUpdate, Is.EqualTo(0.5).Within(0.25), "one frame per two updates (EMA still converging)");

        // the same smooth-loop behaviour as the timer loop: fractional playhead, blend, no whole-frame step,
        // and the drawn rotation is the measured rate (the EMA is still approaching 0.5)
        double rot = 0, lastDeg = a.Position / 3.0 * 360.0, maxFrameStep = 0;
        for (int i = 0; i < 60; i++)
        {
            animations.Step(1f / 60f, 1.0, held: false, gameRunning: true);
            double deg = a.Position / 3.0 * 360.0;
            double adv = Math.Abs(Mathf.DeltaAngle((float)lastDeg, (float)deg));
            rot += adv;
            maxFrameStep = Math.Max(maxFrameStep, adv / 120.0);
            lastDeg = deg;
        }
        double wantDeg = 30.0 * a.FramesPerUpdate * 120.0; // frames/s × degrees per frame, one second
        Assert.That(rot, Is.EqualTo(wantDeg).Within(wantDeg * 0.05), "the drawn rotation is the measured x1 rate");
        Assert.That(maxFrameStep, Is.LessThan(0.75), "never a whole-frame jump in one draw");
        Assert.That(a.BlendWeight, Is.GreaterThan(0f).And.LessThan(1f), "a fractional playhead blends");

        // at x3 the same real-time rate: the playhead keeps the x1-measured rate (Step is speed-free, and
        // the live cadence EMA is fed at x1 and below only — see ACadenceAboveX1NeverFeedsTheRate)
        rot = 0; lastDeg = a.Position / 3.0 * 360.0;
        for (int i = 0; i < 60; i++)
        {
            animations.Step(1f / 60f, 3.0, held: false, gameRunning: true);
            double deg = a.Position / 3.0 * 360.0;
            rot += Math.Abs(Mathf.DeltaAngle((float)lastDeg, (float)deg));
            lastDeg = deg;
        }
        Assert.That(rot, Is.EqualTo(wantDeg).Within(wantDeg * 0.05), "x3 turns no faster than x1");
    }

    [Test]
    public void AStaleOneOffWrapNeverLoops()
    {
        // a script-set row that has not been stepped for over 8 updates and then wraps once (art jumping back
        // across the frame list) is a script jump, not a loop: it never enters the class
        var (animations, layer, own, frames) = Layer();
        animations.SmoothLoops = true;
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);

        var first = State(100, ("0_8_184_140", 2, 3, false));
        animations.Apply(first.Bytes, first.Length);
        var second = State(118, ("0_8_184_140", 1, 3, false));
        animations.Apply(second.Bytes, second.Length); // the row's first measured change: no stamp yet
        var third = State(130, ("0_8_184_140", 0, 3, false));
        animations.Apply(third.Bytes, third.Length); // wraps, but 12 updates since the last change
        Assert.That(a.Cyclic, Is.False, "a stale one-off wrap is a script jump");
        Assert.That(a.FramesPerUpdate, Is.EqualTo(1.0).Within(1e-9), "no rate measured from it");

        animations.Step(1f / 60f, 1.0, held: false, gameRunning: true);
        animations.Show();
        Assert.That(a.DisplayFrame, Is.EqualTo(0), "the game's exact frame");
        Assert.That(a.BlendWeight, Is.EqualTo(0f).Within(1e-6), "no blend");
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[0]));
    }

    [Test]
    public void ACadenceAboveX1NeverFeedsTheRate()
    {
        // above x1 the field code steps the row every update (its accumulator crosses on the speed-scaled
        // dt — the live radar measures 0.5 frames per update at x1 but ~1.2 at x3), so a cadence seen there
        // is the game's sped cap, not the animation's x1 pace: the EMA is fed at x1 and below only, while
        // the wrap latch and its retirement stay live at any speed
        var (animations, layer, own, frames) = Layer();
        animations.SmoothLoops = true;
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);

        animations.MeasureCadence = false; // what Step leaves when the speed is above x1
        int[] path = { 1, 2, 0, 1 };
        for (int i = 0; i < path.Length; i++)
        {
            var s = State((uint)(200 + i), ("0_8_184_140", (uint)path[i], 3, false));
            animations.Apply(s.Bytes, s.Length);
        }
        Assert.That(a.Cyclic, Is.True, "the wrap latch stays live at any speed");
        Assert.That(a.FramesPerUpdate, Is.EqualTo(1.0).Within(1e-9), "no cadence fed above x1");

        // back at x1 the EMA resumes on the row's real cadence: one frame every two updates
        animations.MeasureCadence = true;
        var atX1 = State(205, ("0_8_184_140", 2, 3, false));
        animations.Apply(atX1.Bytes, atX1.Length);
        Assert.That(a.FramesPerUpdate, Is.EqualTo(0.85).Within(0.01), "0.7·1.0 + 0.3·(1 frame / 2 updates)");
    }

    [Test]
    public void ALoopTheGameStopsSteppingDrawsTheGamesExactFrameAgain()
    {
        // the wrap latch can also catch a one-off script transition that happened to jump back across the
        // frame list within 8 updates of its previous change — the two look the same to Apply. The rule that
        // keeps such a row honest: the smooth loop draws only while the row's driver is still stepping it
        // (the game's update cursor within LoopFreshUpdates of the row's last change). Once the row goes
        // quiet past that window, it falls back to the game's exact frame instead of spinning on its own —
        // which is also what a cyclic loop the game itself freezes must do.
        var (animations, layer, own, frames) = Layer();
        animations.SmoothLoops = true; // lane B451: the 2D prerender room surface opts in (MapLayers' kind)
        var a = animations.Animations[0];
        for (int i = 0; i < 3; i++) animations.Set(a, i, frames[i]);

        // the radar's shape: script-stepped (playing 0), one frame every two updates, third change wraps
        int[] path = { 1, 2, 0, 1 };
        for (int i = 0; i < path.Length; i++)
        {
            var s = State((uint)(10 + 2 * i), ("0_8_184_140", (uint)path[i], 3, false));
            animations.Apply(s.Bytes, s.Length);
        }
        Assert.That(a.Cyclic, Is.True);

        // while the driver is fresh (the last change 8 updates ago or less) the loop still draws
        animations.Step(1f / 60f, 1.0, held: false, gameRunning: true, update: 24);
        Assert.That(a.BlendWeight, Is.GreaterThan(0f), "still on the smooth loop at the freshness edge");

        // past the window (the game's cursor moved on, the row never changed again): the game's exact frame
        animations.Step(1f / 60f, 1.0, held: false, gameRunning: true, update: 25);
        Assert.That(a.DisplayFrame, Is.EqualTo(a.Wanted), "the game's exact frame once the driver has gone quiet");
        Assert.That(a.BlendWeight, Is.EqualTo(0f).Within(1e-6), "no blend off the loop");
        Assert.That(a.InLoop, Is.False, "the loop retired");
        animations.Show();
        Assert.That(layer.GetTexture(TexId), Is.SameAs(frames[a.Wanted]));

        // and the driver stepping it again after the quiet retires the loop for good, until a fresh wrap
        var retired = State(30, ("0_8_184_140", 0, 3, false));
        animations.Apply(retired.Bytes, retired.Length); // 14 updates since the last change
        Assert.That(a.Cyclic, Is.False, "stepped again after more than 8 quiet updates: not a steady loop");
        var steps = State(32, ("0_8_184_140", 2, 3, false));
        animations.Apply(steps.Bytes, steps.Length);
        var wrapAgain = State(34, ("0_8_184_140", 0, 3, false)); // 2 -> 0 inside the window
        animations.Apply(wrapAgain.Bytes, wrapAgain.Length);
        Assert.That(a.Cyclic, Is.True, "a fresh wrap while stepping latches it again");
    }
}
