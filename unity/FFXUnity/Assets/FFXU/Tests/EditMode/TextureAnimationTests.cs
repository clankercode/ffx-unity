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
    public void TwoAnimationsOfOneNameAreTakenInTheGamesOrder()
    {
        var rows = TextureAnimations.Parse(Side);
        var (ownA, ownB) = (Texture("own a"), Texture("own b"));
        var (first, second) = (Material(ownA), Material(ownB));
        rows[0].Materials.Add((first, ownA));
        // a second animation of the same name, as two scenes' layers may have
        var twin = TextureAnimations.Parse(Side)[0];
        twin.Materials.Add((second, ownB));
        rows.Insert(1, twin);
        var animations = new TextureAnimations(rows, "/map/test/");
        var (a, b) = (new[] { Texture("a0"), Texture("a1"), Texture("a2") }, new[] { Texture("b0"), Texture("b1"), Texture("b2") });
        for (int i = 0; i < 3; i++) { animations.Set(rows[0], i, a[i]); animations.Set(rows[1], i, b[i]); }
        var state = State(1, ("0_8_184_140", 1, 3, false), ("0_8_184_140", 2, 3, false));
        animations.Apply(state.Bytes, state.Length); animations.Show();
        Assert.That(first.GetTexture(TexId), Is.SameAs(a[1]));
        Assert.That(second.GetTexture(TexId), Is.SameAs(b[2]));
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
