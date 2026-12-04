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
}
