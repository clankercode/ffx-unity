// FFXU (lane B76, fx-capture-cost): the effects capture's one-pass decode, flags-based primitives, skipped Sanitise and
// flags-based blend starts give exactly what the old per-vertex paths gave.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

public sealed class FxCaptureCostTests
{
    // An FXDR capture (version 5, as the plug-in writes it) built from draws of made-up vertices: nothing of the game.
    private sealed class WireDraw
    {
        public ulong Key = 1; public uint Flags = 8; public string Texture = "t"; public byte Pass;
        public Vector3[] Positions = Array.Empty<Vector3>(); public Color[] Colours = Array.Empty<Color>();
        public Vector2[] Uvs = Array.Empty<Vector2>(); public ushort[] Indices = Array.Empty<ushort>();
        public byte[] Blend; // 8 bytes or null
    }

    private static byte[] Wire(uint update, params WireDraw[] draws)
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        w.Write(0x52445846u); w.Write((ushort)5); w.Write((ushort)0); w.Write(update); w.Write(0u); w.Write(0u); w.Write((uint)draws.Length);
        foreach (var d in draws)
        {
            w.Write(0u); w.Write((uint)d.Key); w.Write((uint)(d.Key >> 32)); w.Write(0u); w.Write(d.Flags); w.Write((ushort)0); w.Write((byte)0); w.Write(d.Pass);
            w.Write((byte)0); // technique
            if (d.Blend != null) { w.Write((byte)1); w.Write(d.Blend); } else w.Write((byte)0);
            w.Write((byte)0); // no sampler block
            w.Write(new byte[48]);
            var name = System.Text.Encoding.ASCII.GetBytes(d.Texture);
            w.Write((ushort)name.Length); w.Write(name);
            w.Write((uint)d.Positions.Length); w.Write((uint)d.Indices.Length);
            foreach (var p in d.Positions) { w.Write(p.x); w.Write(p.y); w.Write(p.z); }
            foreach (var c in d.Colours) { w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); }
            foreach (var u in d.Uvs) { w.Write(u.x); w.Write(u.y); }
            foreach (var i in d.Indices) w.Write(i);
        }
        w.Write(0u); w.Write(0f); w.Write(0u); w.Write(0u); // no distortion grid
        return m.ToArray();
    }

    // quads of particles; some vertices out of range, some colours unset, some indices out of range or degenerate
    private static WireDraw Particles(ulong key, int quads, float x, System.Random rng, bool odd)
    {
        var d = new WireDraw { Key = key, Positions = new Vector3[4 * quads], Colours = new Color[4 * quads], Uvs = new Vector2[4 * quads] };
        var indices = new List<ushort>();
        for (int q = 0; q < quads; q++)
        {
            for (int k = 0; k < 4; k++)
            {
                int i = 4 * q + k;
                d.Positions[i] = new Vector3(x + q + (k & 1) + (float)rng.NextDouble(), (k >> 1) * 2.5f, (float)rng.NextDouble() * 9 - 4);
                d.Colours[i] = new Color((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                d.Uvs[i] = new Vector2((float)rng.NextDouble(), (float)rng.NextDouble());
            }
            if (odd && q % 7 == 3) d.Positions[4 * q + 1] = new Vector3(3e7f, 0, 0);          // out of range: Sanitise's
            if (odd && q % 11 == 5) d.Positions[4 * q + 2] = new Vector3(0, float.NaN, 0);     // NaN: out of range too
            if (odd && q % 5 == 2) d.Colours[4 * q] = new Color(9f, .5f, .5f, 1);             // unset colour
            if (odd && q % 13 == 6) d.Colours[4 * q + 3] = new Color(.5f, -.01f, .5f, 1);     // unset colour
            ushort b = (ushort)(4 * q);
            indices.AddRange(new ushort[] { b, (ushort)(b + 2), (ushort)(b + 1), (ushort)(b + 1), (ushort)(b + 2), (ushort)(b + 3) });
        }
        if (odd) indices.AddRange(new ushort[] { 0, 0, 1, 2, 3, 60000, 1 }); // degenerate, out of range, trailing partial
        d.Indices = indices.ToArray();
        return d;
    }

    private static WireDraw Lines(ulong key, int n, float x, bool odd)
    {
        var d = new WireDraw { Key = key, Positions = new Vector3[n], Colours = new Color[n], Uvs = new Vector2[n], Indices = new ushort[2 * (n - 1) + 1] };
        for (int i = 0; i < n; i++) { d.Positions[i] = new Vector3(x + i, i % 3, -i); d.Colours[i] = Color.white; }
        if (odd) d.Positions[n / 2] = new Vector3(float.PositiveInfinity, 0, 0);
        for (int i = 0; i + 1 < n; i++) { d.Indices[2 * i] = (ushort)i; d.Indices[2 * i + 1] = (ushort)(i + 1); }
        d.Indices[d.Indices.Length - 1] = 0; // a trailing partial line
        return d;
    }

    private static byte[] Capture(uint update, float shift, bool odd)
    {
        var rng = new System.Random(1234 + (int)update);
        var blend = new byte[] { 1, 5, 2, 1, 2, 1, 1, 15 };
        var a = Particles(7, 40, shift, rng, odd); a.Blend = blend;
        var b = Particles(8, 25, 100 + shift, rng, odd);
        var c = Particles(7, 40, 200 + shift, rng, odd); // the second draw of key 7
        var l = Lines(9, 12, shift, odd);
        return Wire(update, a, b, c, l);
    }

    private static bool Same<T>(T[] a, T[] b, int n) where T : struct =>
        MemoryMarshal.AsBytes(a.AsSpan(0, n)).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan(0, n)));

    [TestCase(false)]
    [TestCase(true)]
    public void TheOnePassDecodeEqualsTheOldOneByteForByte(bool odd)
    {
        var bytes = Capture(30, 0, odd);
        var fast = new EffectDrawView.Frame(); var old = new EffectDrawView.Frame();
        Assert.IsTrue(fast.Decode(bytes, bytes.Length));
        Assert.IsTrue(old.Decode(bytes, bytes.Length, true));
        Assert.AreEqual(old.VertexCount, fast.VertexCount); Assert.AreEqual(old.IndexCount, fast.IndexCount);
        Assert.AreEqual(old.BlendCount, fast.BlendCount); Assert.AreEqual(old.Update, fast.Update);
        Assert.AreEqual(old.Draws, fast.Draws);
        Assert.IsTrue(Same(old.Positions, fast.Positions, old.VertexCount), "positions");
        Assert.IsTrue(Same(old.Colours, fast.Colours, old.VertexCount), "colours");
        Assert.IsTrue(Same(old.Uvs, fast.Uvs, old.VertexCount), "uvs");
        Assert.IsTrue(Same(old.Indices, fast.Indices, old.IndexCount), "indices");
        Assert.IsTrue(Same(old.Blends, fast.Blends, old.BlendCount), "blend states");
        var flags = fast.VertexFlags();
        for (int i = 0; i < old.VertexCount; i++)
        {
            Assert.AreEqual(EffectDrawView.ValidPoint(old.Positions[i]), (flags[i] & EffectDrawView.Frame.PointValid) != 0, $"point flag {i}");
            Assert.AreEqual(!EffectDrawView.Unset(old.Colours[i]), (flags[i] & EffectDrawView.Frame.ColourSet) != 0, $"colour flag {i}");
        }
    }

    [Test]
    public void TheFlagsGiveTheOldPrimitivesForEveryDraw()
    {
        var bytes = Capture(31, 0, true);
        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(bytes, bytes.Length));
        // the last draw is a line list (the plug-in's topology bytes)
        var topo = new byte[f.Draws.Count]; topo[topo.Length - 1] = 1;
        Assert.IsTrue(f.ApplyTopologies(topo, topo.Length));
        var fast = new int[f.IndexCount + 8]; var old = new int[f.IndexCount + 8];
        int a = 0, b = 0;
        foreach (var d in f.Draws)
        {
            a = EffectDrawView.AppendPrimitives(f, d, fast, a, f.VertexFlags());
            b = EffectDrawView.AppendPrimitives(f, d, old, b);
            Assert.AreEqual(b, a, $"indices after the draw at {d.First}");
        }
        Assert.Greater(a, 0);
        Assert.IsTrue(fast.AsSpan(0, a).SequenceEqual(old.AsSpan(0, b)));
    }

    [Test]
    public void SanitiseOnTheFlagsEqualsTheOldPassAndKeepsTheFlagsTrue()
    {
        var bytes = Capture(32, 0, true);
        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(bytes, bytes.Length));
        var old = (Vector3[])f.Positions.Clone();
        typeof(EffectDrawView).GetMethod("Sanitise", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { old, f.VertexCount });
        f.SanitisePositions();
        Assert.IsTrue(Same(old, f.Positions, f.VertexCount));
        var flags = f.VertexFlags();
        for (int i = 0; i < f.VertexCount; i++)
        {
            Assert.AreEqual(EffectDrawView.ValidPoint(f.Positions[i]), (flags[i] & EffectDrawView.Frame.PointValid) != 0, $"point flag {i}");
            Assert.AreEqual(!EffectDrawView.Unset(f.Colours[i]), (flags[i] & EffectDrawView.Frame.ColourSet) != 0, $"colour flag {i}");
        }
        // a clean capture has nothing to sanitise: the positions are left as they are
        var clean = Capture(33, 0, false);
        var g = new EffectDrawView.Frame();
        Assert.IsTrue(g.Decode(clean, clean.Length));
        var before = (Vector3[])g.Positions.Clone();
        g.SanitisePositions();
        Assert.IsTrue(Same(before, g.Positions, g.VertexCount));
    }

    [Test]
    public void TheBlendStartsOnTheKeptFlagsEqualTheOldStarts()
    {
        // two captures in a row, the first with vertices out of range and unset (never blended from), the second moved
        // a little and one particle jumped past the warp limit; decoded, built and blended as the view does
        var blend = new EffectBlend();
        var first = Capture(40, 0, true);
        var second = Capture(41, .3f, true);
        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(first, first.Length));
        blend.Begin(f, true, 30f);
        f.SanitisePositions();
        blend.Starts(f);
        Assert.IsTrue(f.Decode(second, second.Length));
        f.Positions[5] += new Vector3(80, 0, 0); // a respawned particle: a jump
        blend.Begin(f, true, 30f);
        Assert.IsTrue(blend.Blending);
        f.SanitisePositions();
        blend.Starts(f);
        var p = new Vector3[0]; var c = new Vector4[0];
        blend.StartsReference(f, ref p, ref c);
        Assert.IsTrue(Same(p, blend.StartPositions, f.VertexCount), "start positions");
        Assert.IsTrue(Same(c, blend.StartColours, f.VertexCount), "start colours");
        // and some vertex does start from the capture before (the test means something)
        int moved = 0;
        for (int i = 0; i < f.VertexCount; i++) if (blend.StartPositions[i] != f.Positions[i]) moved++;
        Assert.Greater(moved, 0);
    }

    [Test]
    public void AFrameFilledByHandWorksOutItsFlags()
    {
        // the always-1x mix and the checks fill frames without a decode: their flags are worked out when asked
        var f = new EffectDrawView.Frame();
        f.Positions[0] = Vector3.one; f.Colours[0] = Color.white;
        f.Positions[1] = new Vector3(2e7f, 0, 0); f.Colours[1] = Color.white;
        f.Positions[2] = Vector3.one; f.Colours[2] = new Color(0, 0, 0, 9);
        f.VertexCount = 3;
        var flags = f.VertexFlags();
        Assert.AreEqual(EffectDrawView.Frame.PointValid | EffectDrawView.Frame.ColourSet, flags[0]);
        Assert.AreEqual(EffectDrawView.Frame.ColourSet, flags[1]);
        Assert.AreEqual(EffectDrawView.Frame.PointValid, flags[2]);
        f.SanitisePositions();
        Assert.AreEqual(Vector3.zero, f.Positions[1]);
    }
}
