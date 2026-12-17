// FFXU (lane B76, fx-capture-cost): the effects capture's one-pass decode, flags-based primitives, skipped Sanitise and
// flags-based blend starts give exactly what the old per-vertex paths gave.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFXU.Runtime;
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
        // the last draw is a line list (the plug-in's topology bytes): as triangles every one of its primitives is
        // degenerate, so nothing of it would be drawn or, since lane B479, blended from
        var topo = new byte[4]; topo[3] = 1;
        Assert.IsTrue(f.Decode(first, first.Length));
        Assert.IsTrue(f.ApplyTopologies(topo, topo.Length));
        blend.Begin(f, true, 30f);
        f.SanitisePositions();
        blend.Starts(f);
        Assert.IsTrue(f.Decode(second, second.Length));
        Assert.IsTrue(f.ApplyTopologies(topo, topo.Length));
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

    private static void OldSanitise(Vector3[] positions, int count) =>
        typeof(EffectDrawView).GetMethod("Sanitise", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { positions, count });

    private static void AssertDecodeAndFlagsMatchOld(byte[] bytes)
    {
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
    public void EmptyCaptureAndZeroVertexDrawMatchOldPaths()
    {
        var empty = Wire(50);
        AssertDecodeAndFlagsMatchOld(empty);
        var zeroDraw = Wire(51, new WireDraw { Key = 1 });
        AssertDecodeAndFlagsMatchOld(zeroDraw);

        var f = new EffectDrawView.Frame();
        // decode dirty first, then reuse the same Frame for an empty capture
        var dirty = Capture(52, 0, true);
        Assert.IsTrue(f.Decode(dirty, dirty.Length));
        Assert.IsTrue(f.Decode(empty, empty.Length));
        Assert.AreEqual(0, f.VertexCount);
        Assert.AreEqual(0, f.Draws.Count);
        var flags = f.VertexFlags();
        Assert.IsNotNull(flags);
        f.SanitisePositions();

        var blend = new EffectBlend();
        blend.Begin(f, true, 30f);
        blend.Starts(f);
        var p = Array.Empty<Vector3>(); var c = Array.Empty<Vector4>();
        blend.StartsReference(f, ref p, ref c);
        Assert.AreEqual(0, blend.StartVertices);

        Assert.IsTrue(f.Decode(zeroDraw, zeroDraw.Length));
        var fastIdx = new int[4]; var oldIdx = new int[4];
        Assert.AreEqual(0, EffectDrawView.AppendPrimitives(f, f.Draws[0], fastIdx, 0, f.VertexFlags()));
        Assert.AreEqual(0, EffectDrawView.AppendPrimitives(f, f.Draws[0], oldIdx, 0));
    }

    [Test]
    public void OneVertexAndNonQuadDrawsMatchOldPaths()
    {
        var oneA = new WireDraw
        {
            Key = 10,
            Positions = new[] { new Vector3(1, 2, 3) },
            Colours = new[] { new Color(.2f, .4f, .6f, .8f) },
            Uvs = new[] { new Vector2(.5f, .5f) },
            // unindexed: a draw of indices {0,0,0} is never drawn, so since lane B479 it is not blended from either
            Indices = Array.Empty<ushort>()
        };
        var triA = new WireDraw
        {
            Key = 11,
            Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) },
            Colours = new[] { Color.red, Color.green, Color.blue },
            Uvs = new[] { Vector2.zero, Vector2.right, Vector2.up },
            Indices = new ushort[] { 0, 1, 2 }
        };
        var oneB = new WireDraw
        {
            Key = 10,
            Positions = new[] { new Vector3(2, 2, 3) },
            Colours = new[] { new Color(.3f, .4f, .6f, .8f) },
            Uvs = new[] { new Vector2(.5f, .5f) },
            Indices = Array.Empty<ushort>()
        };
        var triB = new WireDraw
        {
            Key = 11,
            Positions = new[] { new Vector3(100, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) }, // jumped past warp
            Colours = new[] { Color.white, Color.white, Color.white },
            Uvs = new[] { Vector2.zero, Vector2.right, Vector2.up },
            Indices = new ushort[] { 0, 1, 2 }
        };

        var bytesA = Wire(60, oneA, triA);
        var bytesB = Wire(61, oneB, triB);
        AssertDecodeAndFlagsMatchOld(bytesA);
        AssertDecodeAndFlagsMatchOld(bytesB);

        var f = new EffectDrawView.Frame();
        var blend = new EffectBlend();
        Assert.IsTrue(f.Decode(bytesA, bytesA.Length));
        var fast = new int[16]; var old = new int[16];
        int a = 0, b = 0;
        foreach (var d in f.Draws)
        {
            a = EffectDrawView.AppendPrimitives(f, d, fast, a, f.VertexFlags());
            b = EffectDrawView.AppendPrimitives(f, d, old, b);
        }
        Assert.AreEqual(b, a);
        Assert.IsTrue(fast.AsSpan(0, a).SequenceEqual(old.AsSpan(0, b)));
        blend.Begin(f, true, 30f);
        f.SanitisePositions();
        blend.Starts(f);

        Assert.IsTrue(f.Decode(bytesB, bytesB.Length));
        blend.Begin(f, true, 30f);
        Assert.IsTrue(blend.Blending);
        f.SanitisePositions();
        blend.Starts(f);
        var p = Array.Empty<Vector3>(); var c = Array.Empty<Vector4>();
        blend.StartsReference(f, ref p, ref c);
        Assert.IsTrue(Same(p, blend.StartPositions, f.VertexCount), "start positions");
        Assert.IsTrue(Same(c, blend.StartColours, f.VertexCount), "start colours");
        // one-vertex draw moved within warp limit so it blends from A; tri draw jumped so it stays at B
        Assert.AreNotEqual(f.Positions[0], blend.StartPositions[0]);
        Assert.AreEqual(f.Positions[1], blend.StartPositions[1]);
    }

    [Test]
    public void AVertexWithAnUnwrittenUvIsNotDrawn()
    {
        // lane B248 review: Thunder Plains' mist sheets grow by vertices whose colour and point look set but whose UV
        // is memory never written (whole numbers in the hundreds); drawn, they were bars of colour across the screen
        var sheet = new WireDraw
        {
            Key = 21,
            Positions = new[]
            {
                new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 1, 0),
                new Vector3(9, 0, 0), new Vector3(10, 0, 0), new Vector3(9, 1, 0),
            },
            Colours = new[]
            {
                Color.white, Color.white, Color.white,
                new Color(0, 1, .125f, 1), new Color(.125f, 1, .25f, 1), new Color(.25f, 1, .375f, 1),
                Color.white, Color.white, Color.white,
            },
            Uvs = new[]
            {
                new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1),
                new Vector2(-584, 0), new Vector2(0, 1454), new Vector2(1364, -630),
                // a scrolling sheet's UVs run past 1 (kami00's reach about 33): still drawn
                new Vector2(32.5f, -12), new Vector2(33.5f, -12), new Vector2(32.5f, -11),
            },
            Indices = new ushort[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }
        };
        var bytes = Wire(70, sheet);
        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(bytes, bytes.Length));
        var fast = new int[16]; var old = new int[16];
        int a = EffectDrawView.AppendPrimitives(f, f.Draws[0], fast, 0, f.VertexFlags());
        int b = EffectDrawView.AppendPrimitives(f, f.Draws[0], old, 0);
        Assert.AreEqual(6, a, "the unwritten triangle is dropped, the two others kept");
        Assert.AreEqual(a, b, "both builders agree");
        for (int i = 0; i < a; i++)
        {
            Assert.AreEqual(old[i], fast[i]);
            Assert.That(fast[i] < 3 || fast[i] > 5, $"index {fast[i]} is an unwritten vertex");
        }
        Assert.IsFalse(EffectDrawView.UvSet(new Vector2(float.NaN, 0)));
        Assert.IsFalse(EffectDrawView.UvSet(new Vector2(0, 64)));
        Assert.IsTrue(EffectDrawView.UvSet(new Vector2(-63.9f, 63.9f)));
    }

    [Test]
    public void AllOutOfRangeCaptureMatchesOldPaths()
    {
        var bad = new WireDraw
        {
            Key = 20,
            Positions = new[]
            {
                new Vector3(1e7f, 0, 0),
                new Vector3(-1e7f, 0, 0),
                new Vector3(0, 3e7f, 0),
                new Vector3(0, 0, -3e7f),
                new Vector3(float.PositiveInfinity, 0, 0),
                new Vector3(0, float.NegativeInfinity, 0),
                new Vector3(float.NaN, 0, 0),
                new Vector3(0, 0, float.NaN),
            },
            Colours = new[] { Color.white, Color.white, Color.white, Color.white, Color.white, Color.white, Color.white, Color.white },
            Uvs = new Vector2[8],
            Indices = new ushort[] { 0, 1, 2, 3, 4, 5, 6, 7, 0 }
        };
        var good = new WireDraw
        {
            Key = 20,
            Positions = new[]
            {
                new Vector3(1, 0, 0), new Vector3(2, 0, 0), new Vector3(3, 0, 0), new Vector3(4, 0, 0),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(7, 0, 0), new Vector3(8, 0, 0),
            },
            Colours = new[] { Color.white, Color.white, Color.white, Color.white, Color.white, Color.white, Color.white, Color.white },
            Uvs = new Vector2[8],
            Indices = new ushort[] { 0, 1, 2, 3, 4, 5 }
        };

        var badBytes = Wire(70, bad);
        AssertDecodeAndFlagsMatchOld(badBytes);

        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(badBytes, badBytes.Length));
        var flags = f.VertexFlags();
        for (int i = 0; i < f.VertexCount; i++)
            Assert.AreEqual(0, flags[i] & EffectDrawView.Frame.PointValid, $"expected invalid point {i}");

        var fast = new int[16]; var old = new int[16];
        Assert.AreEqual(0, EffectDrawView.AppendPrimitives(f, f.Draws[0], fast, 0, flags));
        Assert.AreEqual(0, EffectDrawView.AppendPrimitives(f, f.Draws[0], old, 0));

        var blend = new EffectBlend();
        blend.Begin(f, true, 30f);

        var oldPos = (Vector3[])f.Positions.Clone();
        OldSanitise(oldPos, f.VertexCount);
        f.SanitisePositions();
        Assert.IsTrue(Same(oldPos, f.Positions, f.VertexCount), "all-out-of-range sanitise");
        for (int i = 0; i < f.VertexCount; i++)
        {
            Assert.AreEqual(Vector3.zero, f.Positions[i]);
            Assert.AreNotEqual(0, f.VertexFlags()[i] & EffectDrawView.Frame.PointValid);
        }

        // blending from the all-out-of-range capture must blend zero vertices
        var goodBytes = Wire(71, good);
        Assert.IsTrue(f.Decode(goodBytes, goodBytes.Length));
        blend.Begin(f, true, 30f);
        f.SanitisePositions();
        blend.Starts(f);
        var p = Array.Empty<Vector3>(); var c = Array.Empty<Vector4>();
        blend.StartsReference(f, ref p, ref c);
        Assert.IsTrue(Same(p, blend.StartPositions, f.VertexCount));
        Assert.IsTrue(Same(c, blend.StartColours, f.VertexCount));
        for (int i = 0; i < f.VertexCount; i++) Assert.AreEqual(f.Positions[i], blend.StartPositions[i]);
    }

    [Test]
    public void NaNAndBoundaryValuesAndColourCastMatchOldPaths()
    {
        var draw = new WireDraw
        {
            Key = 30,
            Positions = new[]
            {
                new Vector3(-0f, 9999999f, -9999999f),          // valid (just inside 1e7)
                new Vector3(1e7f, 0, 0),                        // invalid (exact +1e7)
                new Vector3(-1e7f, 0, 0),                       // invalid (exact -1e7)
                new Vector3(float.NaN, 1, 2),                   // invalid (NaN in x, mirrored)
                new Vector3(1, 2, float.NaN),                   // invalid (NaN in z)
                new Vector3(1, 2, 3),                           // valid point, boundary colour
                new Vector3(1, 2, 4),                           // valid point, colour NaN in r
                new Vector3(1, 2, 5),                           // valid point, colour NaN in a
                new Vector3(1, 2, 6),                           // valid point, colour below -.001
                new Vector3(1, 2, 7),                           // valid point, colour above 8
                new Vector3(1, 2, 8),                           // valid point, colour +Infinity
                new Vector3(1, 2, 9),                           // valid point, exact -.001 and 8
            },
            Colours = new[]
            {
                new Color(-0f, 0f, 1f, 1f),
                Color.white,
                Color.white,
                Color.white,
                Color.white,
                new Color(-.001f, 8f, 0f, 1f),
                new Color(float.NaN, 1, 1, 1),
                new Color(1, 1, 1, float.NaN),
                new Color(-.002f, 1, 1, 1),
                new Color(1, 8.001f, 1, 1),
                new Color(1, 1, float.PositiveInfinity, 1),
                new Color(-.001f, 8f, -.001f, 8f),
            },
            Uvs = new Vector2[12],
            Indices = new ushort[] { 0, 5, 11, 0, 1, 5, 0, 3, 5, 0, 6, 11, 0, 7, 11, 0, 8, 11, 0, 9, 11, 0, 10, 11 }
        };
        var bytes = Wire(80, draw);
        AssertDecodeAndFlagsMatchOld(bytes);

        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(bytes, bytes.Length));
        var fast = new int[32]; var old = new int[32];
        int a = EffectDrawView.AppendPrimitives(f, f.Draws[0], fast, 0, f.VertexFlags());
        int b = EffectDrawView.AppendPrimitives(f, f.Draws[0], old, 0);
        Assert.AreEqual(b, a);
        Assert.IsTrue(fast.AsSpan(0, a).SequenceEqual(old.AsSpan(0, b)));

        // verify MemoryMarshal Color -> Vector4 cast equals Unity's Color->Vector4 conversion bit-for-bit
        var cast = new Vector4[f.VertexCount];
        var conv = new Vector4[f.VertexCount];
        MemoryMarshal.Cast<Color, Vector4>(f.Colours.AsSpan(0, f.VertexCount)).CopyTo(cast);
        for (int i = 0; i < f.VertexCount; i++) conv[i] = f.Colours[i];
        Assert.IsTrue(Same(cast, conv, f.VertexCount), "Color to Vector4 block copy");

        var oldPos = (Vector3[])f.Positions.Clone();
        OldSanitise(oldPos, f.VertexCount);
        f.SanitisePositions();
        Assert.IsTrue(Same(oldPos, f.Positions, f.VertexCount));
    }

    [Test]
    public void FrameReuseAfterDirtyAndFailedDecodesKeepsCleanFlags()
    {
        var f = new EffectDrawView.Frame();
        var dirty = Capture(90, 0, true);
        Assert.IsTrue(f.Decode(dirty, dirty.Length));

        // truncated packet fails and clears flags / invalid count
        var truncated = new byte[40];
        Array.Copy(dirty, truncated, truncated.Length);
        Assert.IsFalse(f.Decode(truncated, truncated.Length));
        Assert.AreEqual(0, f.VertexCount);

        var clean = Capture(91, 0, false);
        Assert.IsTrue(f.Decode(clean, clean.Length));
        var before = (Vector3[])f.Positions.Clone();
        f.SanitisePositions();
        Assert.IsTrue(Same(before, f.Positions, f.VertexCount));
        var flags = f.VertexFlags();
        for (int i = 0; i < f.VertexCount; i++)
        {
            Assert.AreEqual(EffectDrawView.ValidPoint(f.Positions[i]), (flags[i] & EffectDrawView.Frame.PointValid) != 0);
            Assert.AreEqual(!EffectDrawView.Unset(f.Colours[i]), (flags[i] & EffectDrawView.Frame.ColourSet) != 0);
        }
    }

    [Test]
    public void BenchProbeClearSamplesKeepsWarmBuffersAndExcludesUnseenSpans()
    {
        BenchProbe.Reset();
        BenchProbe.On = true;
        try
        {
            long t = BenchProbe.Begin();
            BenchProbe.End("fx.review.seen", t);
            BenchProbe.End("fx.review.settle-only", t);

            BenchProbe.ClearSamples();

            long w = BenchProbe.Begin();
            BenchProbe.End("fx.review.seen", w);
            BenchProbe.EndFrame(true);
            BenchProbe.EndFrame(false);

            var costs = new List<BenchCost>();
            BenchProbe.Report(costs, 2);
            Assert.AreEqual(1, costs.Count);
            Assert.AreEqual("probe/fx.review.seen", costs[0].marker);
            Assert.AreEqual(2, costs[0].sampled_frames);
            Assert.AreEqual(1, costs[0].update_frames.samples);
            Assert.AreEqual(1, costs[0].between_frames.samples);
        }
        finally
        {
            BenchProbe.On = false;
            BenchProbe.Reset();
        }
    }

    [Test]
    public void ADrawsNewVerticesWaitOneUpdate()
    {
        // lane B248 review: kami00's mist sheets grow (16 -> 32, 736 -> 768 vertices) and the update they grow in can hold
        // the new slots before the game wrote them (colours like (0, 1, 0.25, 1) that pass every vertex check): the
        // bars of colour. A grown draw draws only what it had for that one update; then all of it.
        var g = new GrowthHold();
        g.Begin(100);
        Assert.AreEqual(16, g.Visible(7, "mist", 16), "a new draw is drawn whole");
        Assert.AreEqual(8, g.Visible(7, "mist", 8), "the second draw of a key is its own");
        Assert.AreEqual(4, g.Visible(0, "x", 4));
        g.End();

        g.Begin(101);
        Assert.AreEqual(16, g.Visible(7, "mist", 32), "grown: only the vertices it had");
        Assert.AreEqual(8, g.Visible(7, "mist", 8), "the same size: whole");
        Assert.AreEqual(9, g.Visible(0, "x", 9), "a key of 0 is never held");
        Assert.AreEqual(1, g.Held);
        g.End();

        // the same capture built again (a look change) holds back the same draw
        g.Begin(101);
        Assert.AreEqual(16, g.Visible(7, "mist", 32), "a rebuild of the same capture holds the same");
        g.End();

        g.Begin(102);
        Assert.AreEqual(32, g.Visible(7, "mist", 32), "one update later: whole");
        Assert.AreEqual(4, g.Visible(7, "mist", 4), "shrunk: whole");
        g.End();

        g.Begin(103);
        Assert.AreEqual(48, g.Visible(7, "other", 48), "another texture is another draw");
        g.End();

        // too far apart (a pause, a skip): not compared
        g.Begin(110);
        Assert.AreEqual(64, g.Visible(7, "other", 64));
        g.End();

        g.Reset();
        g.Begin(111);
        Assert.AreEqual(80, g.Visible(7, "other", 80), "after a reset: whole");
        g.End();
    }

    // lane B271: a quad (4 points) and, between animation frames, a second quad on the same 4 points (a cross-fade);
    // or 4 more points somewhere else (a sheet growing, B248)
    private static Vector3[] Quads(bool crossFade, int vertices)
    {
        var p = new Vector3[16];
        for (int k = 0; k < 4; k++) p[k] = new Vector3(3.2f + k, 16.2f - k, -45.7f);
        for (int k = 4; k < vertices; k++) p[k] = crossFade ? p[k - 4] : p[k - 4] + new Vector3(0, 0, 2);
        return p;
    }

    private static int[] Run(GrowthHold g, uint from, int[] sizes, bool crossFade = true)
    {
        var shown = new int[sizes.Length];
        for (int i = 0; i < sizes.Length; i++)
        {
            g.Begin(from + (uint)i);
            shown[i] = g.Visible(9, "cold", sizes[i], Quads(crossFade, sizes[i]), 0);
            g.End();
        }
        return shown;
    }

    [Test]
    public void ACrossFadeGrowingBackToARecentWholeSizeIsNotHeld()
    {
        // lane B271 (owner report 1606_2): Shiva's cold air in mcyt06 is sprites that cross-fade between animation
        // frames, one quad on a frame and two at the same place between (4, 8, 8, 4, 4, 8 vertices). Holding each
        // re-growth hid half the sprite on every cross-fade: an every-update flicker at 1.5x. Growing back exactly to
        // the most it was drawn whole with lately, every new point on a kept one, draws whole; anything else is held.
        bool was = GrowthHold.LastOnly;
        try
        {
            GrowthHold.LastOnly = false;
            var g = new GrowthHold();
            CollectionAssert.AreEqual(new[] { 4, 4, 8, 4, 4, 8, 4, 8, 8, 4 },
                Run(g, 200, new[] { 4, 8, 8, 4, 4, 8, 4, 8, 8, 4 }), "cross-fades: only the first growth is held");

            // the same sizes, but the new points are new places (a mist sheet growing back, B248): held every time
            g = new GrowthHold();
            CollectionAssert.AreEqual(new[] { 4, 4, 8, 4, 4, 4, 4, 4, 8, 4 },
                Run(g, 200, new[] { 4, 8, 8, 4, 4, 8, 4, 8, 8, 4 }, crossFade: false), "not a cross-fade: held");

            // growing back to less than the recent most is held, even on the same points (the most was 8)
            g = new GrowthHold();
            Run(g, 300, new[] { 4, 8, 8, 4 });
            g.Begin(304);
            var p = Quads(true, 8); p[6] = p[2]; p[7] = p[3];
            Assert.AreEqual(4, g.Visible(9, "cold", 6, p, 0), "6 of a recent 8: held");
            g.End();

            // a rebuild of the same update draws the same
            g = new GrowthHold();
            Run(g, 600, new[] { 4, 8, 8, 4 });
            g.Begin(604); Assert.AreEqual(8, g.Visible(9, "cold", 8, Quads(true, 8), 0)); g.End();
            g.Begin(604); Assert.AreEqual(8, g.Visible(9, "cold", 8, Quads(true, 8), 0), "a rebuild: the same"); g.End();

            // without the points (a caller that has none) every growth is held, as before B271
            g = new GrowthHold();
            Run(g, 400, new[] { 4, 8, 8, 4 });
            g.Begin(404); Assert.AreEqual(4, g.Visible(9, "cold", 8)); g.End();
        }
        finally { GrowthHold.LastOnly = was; }
    }

    [Test]
    public void ACrossFadeIsRememberedForRecentlyWholeUpdatesExactly()
    {
        // lane B271: 8 drawn whole at update 501; at 4 since. Growing back at 501 + RecentlyWhole draws whole, one
        // update later it is held.
        bool was = GrowthHold.LastOnly;
        try
        {
            GrowthHold.LastOnly = false;
            foreach (uint late in new[] { 0u, 1u })
            {
                var g = new GrowthHold();
                Run(g, 500, new[] { 8, 8 });
                uint back = 501 + GrowthHold.RecentlyWhole + late;
                for (uint u = 502; u < back; u++) { g.Begin(u); g.Visible(9, "cold", 4, Quads(true, 4), 0); g.End(); }
                g.Begin(back);
                Assert.AreEqual(late == 0 ? 8 : 4, g.Visible(9, "cold", 8, Quads(true, 8), 0), $"{back - 501} updates after");
                g.End();
            }
        }
        finally { GrowthHold.LastOnly = was; }
    }

    [Test]
    public void OverlapsNeedsEveryNewPointOnTheKeptOne()
    {
        var p = Quads(true, 8);
        Assert.IsTrue(GrowthHold.Overlaps(p, 0, 4, 8));
        p[7] += new Vector3(0, 0.01f, 0);
        Assert.IsFalse(GrowthHold.Overlaps(p, 0, 4, 8), "one point 0.01 off");
        Assert.IsFalse(GrowthHold.Overlaps(Quads(true, 8), 0, 2, 8), "more new points than kept");
        Assert.IsFalse(GrowthHold.Overlaps(Quads(true, 8), 10, 4, 8), "past the array");
        Assert.IsFalse(GrowthHold.Overlaps(null, 0, 4, 8));
    }

    // lane B296: a waterfall foot's splash sprites (bvyt10-fp1, bvyt00-fp2): 8 quads, and between flipbook frames each
    // quad twice in a row at the same place (the second on the next frame of the strip), 1-2 units apart out of 20-70
    // while the game moves them. The draw's size goes round 32, 60, 36, 64.
    private static Vector3[] Splash(int vertices, int[]? doubled = null)
    {
        var p = new Vector3[vertices];
        int at = 0;
        for (int q = 0; at < vertices; q++)
        {
            var c = new Vector3(-20 + 3 * q, -8, 35 + q);
            Vector3[] quad = { c + new Vector3(-7, 6, 0), c + new Vector3(7, 6, 1), c + new Vector3(-7, -8, -2), c + new Vector3(7, -8, -1) };
            int copies = doubled == null || Array.IndexOf(doubled, q) >= 0 ? 2 : 1;
            for (int n = 0; n < copies && at < vertices; n++)
                for (int k = 0; k < 4 && at < vertices; k++)
                    p[at++] = quad[k] + (n == 1 ? new Vector3(.04f, -.05f, .03f) : Vector3.zero);
        }
        return p;
    }

    // the splash's colours: grey, each sprite's own fade, the same on both of a pair (the game gives both the sprite's)
    private static Color[] Tint(Vector3[] p)
    {
        var c = new Color[p.Length];
        for (int k = 0; k < p.Length; k++) c[k] = new Color(.5f, .5f, .5f, .05f + .01f * Mathf.Round(p[k].z));
        return c;
    }

    [Test]
    public void ASplashCrossFadingQuadByQuadIsNotHeld()
    {
        // lane B296 (owner reports 1957_bvyt00, 2018_bvyt10_2: "flashing water clouds" where the falls meet the pools):
        // each growth was held, so every other update drew 32 of 60 or 36 of 64 vertices, half the splash's light gone
        // and back again. A growth whose every new quad lies on the quad before or after it in the draw is the game's
        // flipbook cross-fade, written: drawn whole.
        bool was = GrowthHold.LastOnly;
        try
        {
            GrowthHold.LastOnly = false;
            int[] sizes = { 32, 60, 36, 64, 32, 60, 36, 64 };
            var g = new GrowthHold();
            for (int i = 0; i < sizes.Length; i++)
            {
                g.Begin((uint)(150 + i));
                // 60: quad 0 single, then 7 doubled; 64: 8 doubled; 32 and 36: singles
                int[]? doubled = sizes[i] == 60 ? new[] { 1, 2, 3, 4, 5, 6, 7 } : sizes[i] == 64 ? null : Array.Empty<int>();
                var p = Splash(sizes[i], doubled);
                Assert.AreEqual(sizes[i], g.Visible(11, "splash", sizes[i], p, 0, Tint(p)), $"update {150 + i}: {sizes[i]} drawn whole");
                g.End();
            }

            // the same growth with its new quads somewhere new (a mist sheet growing, B248): still held
            g = new GrowthHold();
            g.Begin(300); g.Visible(11, "splash", 32, Splash(32, Array.Empty<int>()), 0); g.End();
            g.Begin(301);
            var moved = Splash(60, new[] { 1, 2, 3, 4, 5, 6, 7 });
            var movedTint = Tint(moved);
            for (int k = 32; k < 60; k++) moved[k] += new Vector3(0, 0, 9);
            Assert.AreEqual(32, g.Visible(11, "splash", 60, moved, 0, movedTint), "new quads at new places: held");
            g.End();

            // placed on their neighbours but not yet written (B248: what the memory held before): held
            g = new GrowthHold();
            g.Begin(350); g.Visible(11, "splash", 32, Splash(32, Array.Empty<int>()), 0); g.End();
            g.Begin(351);
            var stale = Splash(60, new[] { 1, 2, 3, 4, 5, 6, 7 });
            var staleTint = Tint(stale);
            for (int k = 32; k < 60; k++) staleTint[k] = new Color(0, 1, .25f, 1);
            Assert.AreEqual(32, g.Visible(11, "splash", 60, stale, 0, staleTint), "on their neighbours, other colours: held");
            g.End();

            // without the colours (a caller that has none) a growth is held, as before B296
            g = new GrowthHold();
            g.Begin(360); g.Visible(11, "splash", 32, Splash(32, Array.Empty<int>()), 0); g.End();
            g.Begin(361);
            Assert.AreEqual(32, g.Visible(11, "splash", 64, Splash(64), 0), "no colours: held");
            g.End();

            // one new quad of the growth on no neighbour: held
            g = new GrowthHold();
            g.Begin(400); g.Visible(11, "splash", 32, Splash(32, Array.Empty<int>()), 0); g.End();
            g.Begin(401);
            var one = Splash(64);
            var oneTint = Tint(one);
            for (int k = 56; k < 60; k++) one[k] += new Vector3(0, 4, 0);
            Assert.AreEqual(32, g.Visible(11, "splash", 64, one, 0, oneTint), "one new quad alone: held");
            g.End();
        }
        finally { GrowthHold.LastOnly = was; }
    }

    [Test]
    public void ThePairRuleSaysWhichDrawsItDrewWhole()
    {
        // lane B296 census: the falling-water probe counts, per effect, the growths the pair rule drew whole; only those
        bool was = GrowthHold.LastOnly;
        try
        {
            GrowthHold.LastOnly = false;
            var g = new GrowthHold();
            g.Begin(400); g.Visible(11, "splash", 32, Splash(32, Array.Empty<int>()), 0); Assert.IsFalse(g.LastPaired, "first sight"); g.End();
            g.Begin(401);
            var p = Splash(60, new[] { 1, 2, 3, 4, 5, 6, 7 });
            Assert.AreEqual(60, g.Visible(11, "splash", 60, p, 0, Tint(p)));
            Assert.IsTrue(g.LastPaired, "the cross-fade growth: drawn whole by the pair rule");
            Assert.AreEqual(5, g.Visible(12, "other", 5), "a draw seen for the first time");
            Assert.IsFalse(g.LastPaired, "reset for each draw");
            g.End();
            GrowthHold.LastOnly = true;
            g.Begin(402); g.Visible(11, "splash", 32, Splash(32, Array.Empty<int>()), 0); g.End();
            g.Begin(403);
            Assert.AreEqual(32, g.Visible(11, "splash", 60, p, 0, Tint(p)), "--fx-hold-last-only: held");
            Assert.IsFalse(g.LastPaired);
            g.End();
        }
        finally { GrowthHold.LastOnly = was; }
    }

    [Test]
    public void PairedQuadsNeedFourPointsOnANeighbour()
    {
        var p = Splash(64);
        var c = Tint(p);
        Assert.IsTrue(GrowthHold.PairedQuads(p, c, 0, 32, 64), "every new quad on its neighbour");
        Assert.IsFalse(GrowthHold.PairedQuads(p, c, 0, 30, 64), "not whole quads kept");
        Assert.IsFalse(GrowthHold.PairedQuads(p, c, 0, 32, 62), "not whole quads drawn");
        Assert.IsFalse(GrowthHold.PairedQuads(p, c, 10, 32, 64), "past the array");
        Assert.IsFalse(GrowthHold.PairedQuads(null, c, 0, 32, 64));
        Assert.IsFalse(GrowthHold.PairedQuads(p, null, 0, 32, 64));
        var off = Splash(64); off[47] += new Vector3(.5f, 0, 0);
        Assert.IsFalse(GrowthHold.PairedQuads(off, c, 0, 32, 64), "one point 0.5 off a 14-wide quad");
        var tint = Tint(p); tint[45] = new Color(.5f, .5f, .5f, .3f);
        Assert.IsFalse(GrowthHold.PairedQuads(p, tint, 0, 32, 64), "one colour not its neighbour's");
        var flat = new Vector3[16];
        Assert.IsFalse(GrowthHold.PairedQuads(flat, new Color[16], 0, 8, 16), "quads of one point (empty memory) are no sprite");
        var far = Splash(64); for (int k = 0; k < 64; k++) far[k].x = float.MaxValue;
        Assert.IsFalse(GrowthHold.PairedQuads(far, c, 0, 32, 64), "points out of range");
    }

    [Test]
    public void LastOnlyFlagHoldsEveryRegrowthAsBefore()
    {
        // lane B271: --fx-hold-last-only keeps the rule before the fix (no cross-fade exception), for the before/after
        // cost and flicker runs on one build
        bool was = GrowthHold.LastOnly;
        try
        {
            GrowthHold.LastOnly = true;
            var g = new GrowthHold();
            int[] sizes = { 4, 8, 8, 4, 8 };
            int[] shown = { 4, 4, 8, 4, 4 };
            for (int i = 0; i < sizes.Length; i++)
            {
                g.Begin((uint)(300 + i));
                Assert.AreEqual(shown[i], g.Visible(9, "cold", sizes[i], Quads(true, sizes[i]), 0), $"update {300 + i}");
                g.End();
            }
        }
        finally { GrowthHold.LastOnly = was; }
    }

    [Test]
    public void HeldVerticesAreNotBlendedFromByTheNextCapture()
    {
        // lane B248 review (census 8): the held update was kept whole by the blend, so the next capture (the same size,
        // matched) blended its new slots in from the stale colours: one more frame of bars. Withheld vertices start at
        // their own place and colour; the others still start from the capture before.
        var first = Capture(40, 0, false);
        var second = Capture(41, .3f, false);
        var f = new EffectDrawView.Frame();
        var blend = new EffectBlend();
        Assert.IsTrue(f.Decode(first, first.Length));
        blend.Begin(f, true);
        var d0 = f.Draws[0];
        int held = d0.First + 8;
        blend.Withhold(held, 4);
        Assert.IsTrue(f.Decode(second, second.Length));
        blend.Begin(f, true);
        Assert.IsTrue(blend.Blending);
        blend.Starts(f);
        var p = Array.Empty<Vector3>(); var c = Array.Empty<Vector4>();
        blend.StartsReference(f, ref p, ref c);
        Assert.IsTrue(Same(p, blend.StartPositions, f.VertexCount), "start positions: flags and reference agree");
        Assert.IsTrue(Same(c, blend.StartColours, f.VertexCount), "start colours: flags and reference agree");
        for (int k = held; k < held + 4; k++)
        {
            Assert.AreEqual(f.Positions[k], blend.StartPositions[k], $"withheld vertex {k} starts at its own place");
            Assert.AreEqual((Vector4)f.Colours[k], blend.StartColours[k], $"withheld vertex {k} starts at its own colour");
        }
        int fromBefore = 0;
        for (int k = d0.First; k < held; k++) if (blend.StartPositions[k] != f.Positions[k]) fromBefore++;
        Assert.Greater(fromBefore, 0, "the vertices not held still blend from the capture before");
        blend.Blend(f, 0);
        for (int k = held; k < held + 4; k++) Assert.AreEqual(f.Colours[k], blend.Colours[k], "the CPU blend agrees");
    }

    [Test]
    public void UnwrittenUvSlotsAreNotBlendedFromByTheNextCapture()
    {
        // lane B479 (kami04 Agency Front): a mist sheet adds a row inside the same vertex count, so GrowthHold holds
        // nothing; the new row's slots hold leftover memory for one update (UV 197.9, colour (0,1,0.125,1)), which Build
        // does not draw. The next capture, written (alpha 0.03), was matched whole and blended the row in from the
        // leftover alpha 1: a full-view green band for one frame. A textured vertex with an unwritten UV is never a
        // blend start; an untextured draw's UVs mean nothing, so its vertices still blend.
        var stale = new Color(0f, 1f, .125f, 1f);
        var mist = new Color(.5f, .5f, .5f, .03f);
        var sheet1 = QuadPair(7, "kami04/mist", 8, 0f, mist, 2f, mist);
        for (int k = 24; k < 32; k++) { sheet1.Colours[k] = stale; sheet1.Uvs[k] = new Vector2(197.965f, -57.894f); }
        var plain1 = QuadPair(9, "", 2, 0f, Color.red, 2f, Color.red, flags: 0);
        for (int k = 0; k < plain1.Uvs.Length; k++) plain1.Uvs[k] = new Vector2(500f, 500f);
        var sheet2 = QuadPair(7, "kami04/mist", 8, 0f, mist, 2f, mist);
        var plain2 = QuadPair(9, "", 2, 0f, Color.blue, 2f, Color.blue, flags: 0);
        for (int k = 0; k < plain2.Uvs.Length; k++) plain2.Uvs[k] = new Vector2(500f, 500f);
        var first = Wire(50, sheet1, plain1);
        var second = Wire(51, sheet2, plain2);
        var f = new EffectDrawView.Frame();
        var blend = new EffectBlend();
        Assert.IsTrue(f.Decode(first, first.Length));
        blend.Begin(f, true);
        int withheld = blend.UnwrittenWithheld;
        Assert.IsTrue(f.Decode(second, second.Length));
        blend.Begin(f, true);
        Assert.IsTrue(blend.Blending);
        blend.Starts(f);
        var p = Array.Empty<Vector3>(); var c = Array.Empty<Vector4>();
        blend.StartsReference(f, ref p, ref c);
        Assert.IsTrue(Same(p, blend.StartPositions, f.VertexCount), "start positions: flags and reference agree");
        Assert.IsTrue(Same(c, blend.StartColours, f.VertexCount), "start colours: flags and reference agree");
        var s = f.Draws[0];
        for (int k = s.First + 24; k < s.First + 32; k++)
            Assert.AreEqual((Vector4)f.Colours[k], blend.StartColours[k], $"unwritten vertex {k} starts at its own colour, not the leftover");
        for (int k = s.First; k < s.First + 24; k++)
            Assert.AreEqual((Vector4)mist, blend.StartColours[k], $"written vertex {k} still blends from the capture before");
        var u = f.Draws[1];
        for (int k = u.First; k < u.First + u.Vertices; k++)
            Assert.AreEqual((Vector4)Color.red, blend.StartColours[k], $"untextured vertex {k} still blends from the capture before");
        blend.Blend(f, 0);
        for (int k = s.First + 24; k < s.First + 32; k++) Assert.AreEqual(f.Colours[k], blend.Colours[k], "the CPU blend agrees");
        Assert.AreEqual(8, withheld, "the 2 unwritten quads are withheld, nothing else");
    }

    [Test]
    public void LeftoverVerticesWithInRangeUvsInAnUndrawnTriangleAreNotBlendedFrom()
    {
        // lane B479 (kami04 live dumps): not every leftover slot has a wild UV. Of a new mist row, some vertices hold
        // (0,-16) or (0.25,0.25) with a leftover colour of alpha 1; Build drops their triangles (a corner's UV is
        // unwritten) so they are never seen, but a UV-only check kept them as blend starts and the next capture faded
        // them in from alpha 1. Only a vertex of a triangle Build draws is a blend start.
        var stale = new Color(.75f, 1f, .875f, 1f);
        var mist = new Color(.43f, .586f, .672f, .004f);
        var sheet1 = QuadPair(7, "kami04/mist", 3, 0f, mist, 2f, mist);
        // quad 2: two corners unwritten, two with in-range junk UVs (the junk the live dumps show)
        for (int k = 8; k < 12; k++) sheet1.Colours[k] = stale;
        sheet1.Uvs[8] = new Vector2(197.965f, -57.894f); sheet1.Uvs[9] = new Vector2(0f, -16f);
        sheet1.Uvs[10] = new Vector2(.25f, .249f); sheet1.Uvs[11] = new Vector2(-4120f, 3f);
        var sheet2 = QuadPair(7, "kami04/mist", 3, 0f, mist, 2f, mist);
        var first = Wire(70, sheet1);
        var second = Wire(71, sheet2);
        var f = new EffectDrawView.Frame();
        var blend = new EffectBlend();
        Assert.IsTrue(f.Decode(first, first.Length));
        blend.Begin(f, true);
        int withheld = blend.UnwrittenWithheld;
        Assert.IsTrue(f.Decode(second, second.Length));
        blend.Begin(f, true);
        Assert.IsTrue(blend.Blending);
        blend.Starts(f);
        var s = f.Draws[0];
        for (int k = s.First + 8; k < s.First + 12; k++)
            Assert.AreEqual((Vector4)f.Colours[k], blend.StartColours[k], $"undrawn vertex {k} starts at its own colour");
        for (int k = s.First; k < s.First + 8; k++)
            Assert.AreEqual((Vector4)mist, blend.StartColours[k], $"drawn vertex {k} still blends from the capture before");
        Assert.AreEqual(4, withheld, "the whole undrawn quad, nothing else");
    }

    [TestCase(0f)]
    [TestCase(.5f)]
    public void CloudSlotNoIndexUsesIsNotBlendedFromWhenItIsDrawn(float weight)
    {
        // lane B405 (sins02 cloud puffs, owner build 195): a 192-vertex puff draw keeps its vertex AND index count from
        // one update to the next, but its indices move between slots. One update no index uses quad 0, which holds
        // leftover memory: colour (0.25,1,0.5,1), a point 168 units away, and UVs that may be in range. The next update
        // uses quad 0 for a new puff at alpha 0, and the blend faded it in from the leftover: a straight-edged bright
        // quad for a frame or two, worse at x4 (more new slots per drawn frame). Neither the vertex count, the UVs nor
        // the colour tells the slot apart; only the index list does, so the quad is no blend start.
        const int quads = 48;
        var stale = new Color(.25f, 1f, .5f, 1f);
        var puff = new Color(.6f, .55f, .5f, .2f);
        var newPuff = new Color(.6f, .55f, .5f, 0f);
        var a = QuadPair(19, "sins02/puff", quads, 0f, puff, 2f, puff);
        for (int k = 0; k < 4; k++)
        {
            a.Colours[k] = stale;
            a.Positions[k] += new Vector3(0, 0, 168f);
            a.Uvs[k] = new Vector2(.25f * (k & 1), .5f + .5f * (k >> 1)); // in range: the UV check alone keeps it
        }
        // the same 288 indices, quad 0 used by none of them (quad 1 drawn twice in its place)
        for (int j = 0; j < 6; j++) a.Indices[j] = (ushort)(a.Indices[6 + j]);
        var b = QuadPair(19, "sins02/puff", quads, 0f, newPuff, 2f, puff);
        Assert.AreEqual(a.Positions.Length, b.Positions.Length);
        Assert.AreEqual(a.Indices.Length, b.Indices.Length);
        var first = Wire(60, a);
        var second = Wire(61, b);
        var f = new EffectDrawView.Frame();
        var blend = new EffectBlend();
        Assert.IsTrue(f.Decode(first, first.Length));
        blend.Begin(f, true);
        int withheld = blend.UnwrittenWithheld;
        Assert.IsTrue(f.Decode(second, second.Length));
        blend.Begin(f, true);
        Assert.IsTrue(blend.Blending);
        blend.Starts(f);
        var p = Array.Empty<Vector3>(); var c = Array.Empty<Vector4>();
        blend.StartsReference(f, ref p, ref c);
        Assert.IsTrue(Same(c, blend.StartColours, f.VertexCount), "start colours: flags and reference agree");
        var d = f.Draws[0];
        for (int k = d.First; k < d.First + 4; k++)
            Assert.AreEqual(0f, blend.StartColours[k].w, $"new puff vertex {k} starts at its own alpha 0, not the leftover 1");
        for (int k = d.First + 4; k < d.First + 4 * quads; k++)
            Assert.AreEqual((Vector4)puff, blend.StartColours[k], $"drawn puff vertex {k} still blends from the capture before");
        blend.Blend(f, weight);
        for (int k = d.First; k < d.First + 4; k++)
        {
            Assert.AreEqual(0f, blend.Colours[k].a, 1e-6f, $"new puff vertex {k} shows at alpha 0 at blend weight {weight}");
            Assert.AreEqual(f.Positions[k], blend.Positions[k], $"new puff vertex {k} does not fly in from the leftover point");
        }
        Assert.AreEqual(4, withheld, "the quad no index uses, nothing else");
    }

    [Test]
    public void GroundSpecialFlatVerticesKeepTheirUvException()
    {
        // lane B479: Build draws a ground-special vertex at |y| <= 0.1 whatever its UV, so the withhold leaves it alone.
        var sheet = QuadPair(7, "g", 2, 0f, Color.white, 2f, Color.white, flags: 0x80000000u);
        for (int k = 0; k < sheet.Uvs.Length; k++) sheet.Uvs[k] = new Vector2(197f, 0f);
        for (int k = 0; k < sheet.Positions.Length; k++) sheet.Positions[k].y = k < 4 ? 0.05f : 3f;
        var f = new EffectDrawView.Frame();
        var wire = Wire(60, sheet);
        Assert.IsTrue(f.Decode(wire, wire.Length));
        var d = f.Draws[0];
        var look = EffectDrawView.LookOf(d, f.Blends);
        Assert.IsTrue(look.Textured && look.IsGroundSpecial);
        var pos = (Vector3[])f.Positions.Clone();
        Assert.AreEqual(4, GrowthHold.WithholdUndrawn(f, pos), "only the raised quad");
        for (int k = 0; k < 4; k++) Assert.AreEqual(f.Positions[d.First + k], pos[d.First + k], "flat vertices kept");
    }

    // B479 review: the shader flags the agreement walk draws with: textured, untextured, ground special (textured,
    // vertex colour ignored), depth clear (untextured, colour ignored), DTT special (textured)
    private static readonly uint[] RuleFlags = { 0x8, 0x2, 0x80000000u, 0x40000000u, 0x1000, 0x48 };

    // a random draw with every kind of leftover the live captures show: out-of-range and NaN points, unset colours,
    // unwritten and NaN UVs, flat corners, indices out of range, degenerate and a trailing partial primitive
    private static WireDraw RandomRuleDraw(System.Random rng, ulong key)
    {
        int n = 3 + rng.Next(30);
        var d = new WireDraw
        {
            Key = key, Flags = RuleFlags[rng.Next(RuleFlags.Length)], Texture = rng.Next(5) == 0 ? "NoTexture" : "t" + rng.Next(3),
            Positions = new Vector3[n], Colours = new Color[n], Uvs = new Vector2[n]
        };
        for (int i = 0; i < n; i++)
        {
            d.Positions[i] = new Vector3(rng.Next(-50, 50), rng.Next(4) == 0 ? (float)rng.NextDouble() * .2f - .1f : rng.Next(-9, 9), rng.Next(-9, 9));
            int bad = rng.Next(12);
            if (bad == 0) d.Positions[i].x = 3e7f;
            if (bad == 1) d.Positions[i].y = float.NaN;
            d.Colours[i] = bad == 2 ? new Color(9f, .5f, .5f, 1) : bad == 3 ? new Color(.5f, -.5f, .5f, 1)
                : new Color((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
            d.Uvs[i] = bad == 4 ? new Vector2(197.965f, -57.894f) : bad == 5 ? new Vector2(-4120f, 3f) : bad == 6 ? new Vector2(float.NaN, 0)
                : bad == 7 ? new Vector2(0f, -16f) : new Vector2((float)rng.NextDouble(), (float)rng.NextDouble());
        }
        var idx = new List<ushort>();
        int count = rng.Next(5) == 0 ? rng.Next(3) : 3 * (1 + rng.Next(2 * n)) + rng.Next(3);
        for (int k = 0; k < count; k++) idx.Add((ushort)(rng.Next(9) == 0 ? n + rng.Next(4) : rng.Next(n)));
        d.Indices = idx.ToArray();
        return d;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WithholdUndrawnWithholdsExactlyTheVerticesNoBuiltPrimitiveUses(bool atOne)
    {
        // B479 review: GrowthHold.WithholdUndrawn must be Build's own rule (EffectDrawView.AppendPrimitives; with atOne,
        // the always-1x mix's BuildAtOneParts): a vertex it keeps as a blend start that Build never drew is a leftover
        // that can flash; one it withholds that Build drew pops. Random frames of every look, leftover and topology,
        // with held tails, are walked by both and must agree vertex for vertex.
        var rng = new System.Random(479);
        var f = new EffectDrawView.Frame();
        int checkedVertices = 0, drawnSeen = 0, withheldSeen = 0;
        for (int frame = 0; frame < 300; frame++)
        {
            int draws = 1 + rng.Next(6);
            var wire = new WireDraw[draws];
            for (int i = 0; i < draws; i++) wire[i] = RandomRuleDraw(rng, (ulong)(1 + rng.Next(4)));
            var bytes = Wire((uint)(100 + frame), wire);
            Assert.IsTrue(f.Decode(bytes, bytes.Length));
            var topo = new byte[draws];
            for (int i = 0; i < draws; i++) topo[i] = (byte)(rng.Next(4) == 0 ? 1 : 0);
            Assert.IsTrue(f.ApplyTopologies(topo, draws));
            for (int i = 0; i < draws; i++)
                if (rng.Next(4) == 0) { var d = f.Draws[i]; d.HeldVertices = rng.Next(d.Vertices + 1); f.Draws[i] = d; }

            var drawn = new bool[f.VertexCount];
            var indices = new int[f.IndexCount + 16];
            byte[] vf = f.VertexFlags();
            foreach (var d in f.Draws)
            {
                if (d.IndexCount < (d.LineList ? 2 : 3)) continue;
                int used = atOne
                    ? EffectDrawView.AppendPrimitives(f, d, indices, 0, vf, EffectDrawView.LookOf(d, f.Blends).Textured)
                    : EffectDrawView.AppendPrimitives(f, d, indices, 0, vf);
                for (int k = 0; k < used; k++) drawn[indices[k]] = true;
            }
            var positions = (Vector3[])f.Positions.Clone();
            var keptFlags = (byte[])vf.Clone();
            int withheld = GrowthHold.WithholdUndrawn(f, positions, keptFlags, atOne);
            int expected = 0;
            foreach (var d in f.Draws)
            {
                bool indexed = d.IndexCount >= (d.LineList ? 2 : 3);
                for (int v = d.First; v < d.First + d.VisibleVertices; v++)
                {
                    bool w = positions[v] == GrowthHold.NeverBlend;
                    // a draw without indices is never drawn and is left alone (its next capture, if indexed, blends)
                    bool shouldWithhold = indexed && !drawn[v];
                    if (shouldWithhold) expected++;
                    Assert.AreEqual(shouldWithhold, w, $"frame {frame}, vertex {v} (draw {d.Key:x}, flags {d.Flags:x}, line {d.LineList}): " +
                        $"Build {(drawn[v] ? "draws it" : "does not draw it")}, the withhold {(w ? "withheld" : "kept")} it");
                    if (w) Assert.AreEqual(0, keptFlags[v], $"frame {frame}, vertex {v}: a withheld vertex's flags are cleared");
                    checkedVertices++; if (drawn[v]) drawnSeen++; if (w) withheldSeen++;
                }
                // a held tail is GrowthHold.WithholdHeld's: this rule leaves it alone
                for (int v = d.First + d.VisibleVertices; v < d.First + d.Vertices; v++)
                {
                    Vector3 a = f.Positions[v], b = positions[v]; // float.Equals: a NaN leftover equals itself
                    Assert.IsTrue(a.x.Equals(b.x) && a.y.Equals(b.y) && a.z.Equals(b.z), $"frame {frame}, held vertex {v} untouched");
                }
            }
            Assert.AreEqual(expected, withheld, $"frame {frame}: the count returned");
        }
        // the walk saw both kinds in numbers, or it proves nothing
        Assert.Greater(drawnSeen, 1000, "drawn vertices walked");
        Assert.Greater(withheldSeen, 1000, "withheld vertices walked");
        Assert.Greater(checkedVertices, drawnSeen + withheldSeen, "vertices of unindexed draws walked too");
    }

    // an always-1x draw (bsyt03-fp0's owner) at x, either one quad whose corner 3 holds an unwritten UV (its second
    // triangle is never drawn) or a 6-vertex mesh whose vertex 5 no index uses (when unwritten; drawn otherwise)
    private static WireDraw AtOneUndrawnCorner(float x, bool quad, bool unwritten)
    {
        int n = quad ? 4 : 6;
        var d = new WireDraw { Key = 7, Flags = 8, Texture = "flame", Positions = new Vector3[n], Colours = new Color[n], Uvs = new Vector2[n] };
        for (int k = 0; k < n; k++)
        {
            d.Positions[k] = new Vector3(x + (k & 1), k >> 1, 0);
            d.Colours[k] = new Color(.5f, .5f, .5f, .5f);
            d.Uvs[k] = new Vector2(k & 1, (k >> 1) * .5f);
        }
        if (quad && unwritten) d.Uvs[3] = new Vector2(197.965f, -57.894f);
        d.Indices = quad ? new ushort[] { 0, 1, 2, 1, 3, 2 }
            : unwritten ? new ushort[] { 0, 1, 2, 1, 3, 2, 2, 3, 4 }
            : new ushort[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 };
        return d;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AlwaysAtOneDrawnVerticesStillBlendBesideAnUndrawnOne(bool quad)
    {
        // B479 review: WithholdUndrawn marks the always-1x state's undrawn vertices NeverBlend in the state itself, and
        // that state is the next blend's target too. AppendBlend and AppendGpuPair counted a NeverBlend target as a
        // jump, so the whole group (a quad, or a whole non-quad mesh) was drawn as the newer state has it: the drawn
        // vertices beside one the game has not written, or one no index uses, stepped at the 1x clock instead of moving.
        var view = new EffectDrawView();
        var tex = new Texture2D(1, 1);
        uint[] owners = { 0x01000000u }; // bsyt03-fp0: on AlwaysAtOne.Entries
        try
        {
            var u100 = Wire(100, AtOneUndrawnCorner(0f, quad, false));
            Assert.IsTrue(view.Capture.Decode(u100, u100.Length));
            var from = (Vector3[])view.Capture.Positions.Clone();
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 100, tex);
            var u101 = Wire(101, AtOneUndrawnCorner(10f, quad, true));
            Assert.IsTrue(view.Capture.Decode(u101, u101.Length));
            var to = (Vector3[])view.Capture.Positions.Clone();
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 101, tex);

            view.AtOneDrawAtForTest(100.5);
            var mix = view.AtOneMixForTest;
            for (int k = 0; k < 3; k++)
                Assert.AreEqual(.5f * (from[k].x + to[k].x), mix.Positions[k].x, 1e-4f, $"CPU: drawn vertex {k} blends midway");

            view.AtOneDrawGpuAtForTest(100.5);
            var starts = new List<Vector3>();
            view.AtOneMeshForTest.GetUVs(1, starts);
            for (int k = 0; k < 3; k++)
                Assert.AreEqual(from[k].x, starts[k].x, 1e-4f, $"GPU: drawn vertex {k} starts at the state before");
        }
        finally
        {
            view.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    [Test]
    public void WithholdUndrawnAllocatesNothingOnceWarm()
    {
        // B479 review: the withhold runs on every kept capture (EffectBlend.Begin) and every always-1x state: 0 B a
        // capture once its scratch has grown to the largest draw.
        var rng = new System.Random(4791);
        var wire = new WireDraw[8];
        for (int i = 0; i < wire.Length; i++) wire[i] = RandomRuleDraw(rng, (ulong)(1 + i));
        var bytes = Wire(500, wire);
        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(bytes, bytes.Length));
        var positions = (Vector3[])f.Positions.Clone();
        var flags = (byte[])f.VertexFlags().Clone();
        GrowthHold.WithholdUndrawn(f, positions, flags);
        long allocated = FFXU.Tests.Allocations.LeastBytes(() =>
        {
            long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
            GrowthHold.WithholdUndrawn(f, positions, flags);
            GrowthHold.WithholdUndrawn(f, positions, flags, atOne: true);
            return FFXU.Runtime.Allocation.AllocCounter.Since(before);
        });
        Assert.AreEqual(0, allocated, "WithholdUndrawn allocates nothing once warm");
    }

    private static WireDraw QuadPair(ulong key, string tex, int quads, float x0, Color c0, float x1, Color c1, uint flags = 8, byte pass = 0)
    {
        var pos = new Vector3[4 * quads];
        var col = new Color[4 * quads];
        var uvs = new Vector2[4 * quads];
        var idx = new ushort[6 * quads];
        for (int q = 0; q < quads; q++)
        {
            float x = q == 0 ? x0 : x1 + (q - 1) * 5f;
            var c = q == 0 ? c0 : c1;
            for (int k = 0; k < 4; k++)
            {
                pos[4 * q + k] = new Vector3(x + (k & 1), k >> 1, 0);
                col[4 * q + k] = c;
                uvs[4 * q + k] = new Vector2(k & 1, k >> 1);
            }
            ushort b = (ushort)(4 * q);
            idx[6 * q + 0] = b; idx[6 * q + 1] = (ushort)(b + 1); idx[6 * q + 2] = (ushort)(b + 2);
            idx[6 * q + 3] = (ushort)(b + 1); idx[6 * q + 4] = (ushort)(b + 3); idx[6 * q + 5] = (ushort)(b + 2);
        }
        return new WireDraw { Key = key, Flags = flags, Texture = tex, Pass = pass, Positions = pos, Colours = col, Uvs = uvs, Indices = idx };
    }

    [Test]
    public void AlwaysAtOneGrowingDrawHoldsNewVerticesOneUpdate()
    {
        // lane B261 (follow-up a): always-1x draws go through the same GrowthHold as Build: a draw that grows holds its
        // new vertices for one update, draws whole on the next update, and does not compare captures > MostApart apart.
        var view = new EffectDrawView();
        var tex = new Texture2D(1, 1);
        uint[] owners = { 0x01000000u }; // bsyt03-fp0: on AlwaysAtOne.Entries
        try
        {
            var u100 = Wire(100, QuadPair(7, "flame", 1, 0f, Color.white, 0f, Color.white));
            Assert.IsTrue(view.Capture.Decode(u100, u100.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 100, tex);
            view.AtOneDrawAtForTest(100);
            Assert.AreEqual(0, view.GrowthHeld);
            Assert.AreEqual(6, view.AtOneMeshForTest.GetIndices(0).Length, "initial quad drawn whole");

            // update 101: grows 4 -> 8 vertices with stale colour on the new slots
            var u101 = Wire(101, QuadPair(7, "flame", 2, 1f, Color.white, 50f, new Color(0, 1, .25f, 1)));
            Assert.IsTrue(view.Capture.Decode(u101, u101.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 101, tex);
            view.AtOneDrawAtForTest(101);
            Assert.AreEqual(1, view.GrowthHeld, "always-1x grown draw is held");
            Assert.AreEqual(4, view.Capture.Draws[0].HeldVertices);
            var idx101 = view.AtOneMeshForTest.GetIndices(0);
            Assert.AreEqual(6, idx101.Length, "only the 4 old vertices are drawn while held");
            foreach (int i in idx101) Assert.Less(i, 4, "no held vertex index emitted");

            // update 102: same size (8 vertices) -> now drawn whole
            var u102 = Wire(102, QuadPair(7, "flame", 2, 2f, Color.white, 10f, Color.white));
            Assert.IsTrue(view.Capture.Decode(u102, u102.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 102, tex);
            view.AtOneDrawAtForTest(102);
            Assert.AreEqual(0, view.GrowthHeld);
            Assert.AreEqual(12, view.AtOneMeshForTest.GetIndices(0).Length, "one update later: all 8 vertices drawn");

            // update 110 (> MostApart from 102): grows 8 -> 12 vertices, NOT held
            var u110 = Wire(110, QuadPair(7, "flame", 3, 3f, Color.white, 12f, Color.white));
            Assert.IsTrue(view.Capture.Decode(u110, u110.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 110, tex);
            view.AtOneDrawAtForTest(110);
            Assert.AreEqual(0, view.GrowthHeld, "captures more than MostApart apart are not compared");
            Assert.AreEqual(18, view.AtOneMeshForTest.GetIndices(0).Length);
        }
        finally
        {
            view.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    [Test]
    public void AlwaysAtOneHeldSlotsAreNotBlendedFromOnNextState()
    {
        // lane B261 (follow-up a): when an always-1x draw grows on update 101 and holds slots 4..7, state 101 -> 102
        // matches by whole vertex count (8 == 8) so slots 0..3 blend smoothly while held slots 4..7 start at state
        // 102's own place and colour (never blended from state 101's stale bar colour/position).
        var view = new EffectDrawView();
        var tex = new Texture2D(1, 1);
        uint[] owners = { 0x01000000u }; // bsyt03-fp0
        try
        {
            var u100 = Wire(100, QuadPair(7, "flame", 1, 0f, new Color(.2f, .2f, .2f, 1), 0f, Color.white));
            Assert.IsTrue(view.Capture.Decode(u100, u100.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 100, tex);

            // update 101: grows 4 -> 8; slots 0..3 valid at x=10, slots 4..7 stale green bar at x=30 (within warp limit!)
            var stale = new Color(0f, 1f, 0.25f, 1f);
            var u101 = Wire(101, QuadPair(7, "flame", 2, 10f, new Color(.4f, .4f, .4f, 1), 30f, stale));
            Assert.IsTrue(view.Capture.Decode(u101, u101.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 101, tex);
            Assert.AreEqual(1, view.GrowthHeld);

            // update 102: 8 vertices; slots 0..3 at x=20, slots 4..7 real mist/flame at x=32 (delta 2 < warp limit!)
            var realCol = new Color(0.5f, 0.5f, 0.5f, 0.1f);
            var u102 = Wire(102, QuadPair(7, "flame", 2, 20f, new Color(.8f, .8f, .8f, 1), 32f, realCol));
            Assert.IsTrue(view.Capture.Decode(u102, u102.Length));
            view.AtOneTakeForTest("/map/bsyt/bsyt03/", owners, 102, tex);

            // halfway between state 101 and state 102 (w = 0.5):
            // note Decode mirrors X (-x), so wire x=10 -> -10, x=20 -> -20, x=32 -> -32
            view.AtOneDrawAtForTest(101.5);
            var mix = view.AtOneMixForTest;
            Assert.AreEqual(12, view.AtOneMeshForTest.GetIndices(0).Length);
            Assert.AreEqual(-15f, mix.Positions[0].x, 1e-4f, "old vertex 0 blends midway between -10 and -20");
            Assert.AreEqual(0.6f, mix.Colours[0].r, 1e-4f, "old vertex 0 colour blends midway between 0.4 and 0.8");
            for (int k = 4; k < 8; k++)
            {
                Assert.AreEqual(view.Capture.Positions[k].x, mix.Positions[k].x, 1e-4f, $"held vertex {k} stays at state 102's position");
                Assert.AreEqual(realCol.g, mix.Colours[k].g, 1e-4f, $"held vertex {k} is not blended from stale green");
                Assert.AreEqual(realCol.a, mix.Colours[k].a, 1e-4f, $"held vertex {k} keeps state 102's alpha");
            }
        }
        finally
        {
            view.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    [Test]
    public void UntexturedDrawsKeepLargeUnusedUvsWhileTexturedDrawsDropStaleUvs()
    {
        // lane B261 (follow-up b): census across 21 scenes (20.17M textured vertices) showed 100% of real textured
        // vertices stay < 4 (max 2.991), while untextured draws (!Look.Textured: save sphere halos, Thunder Plains
        // rain streaks and lightning bolts like D0FD58) never write UVs and hold leftover buffer floats (128.58,
        // -431602080). UvSet applies only to textured draws, keeping untextured draws intact and dropping stale textured UVs.
        var untexturedBolt = new WireDraw
        {
            Key = 0xD0FD580000000Cul, Flags = 0x2, Texture = "NoTexture",
            Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) },
            Colours = new[] { new Color(0.55f, 0.5f, 0.55f, 0.4f), new Color(0.55f, 0.5f, 0.55f, 0.4f), new Color(0.55f, 0.5f, 0.55f, 0.4f) },
            Uvs = new[] { new Vector2(128.58f, -304.58f), new Vector2(-431602080f, -431602080f), new Vector2(1026.77f, 894f) },
            Indices = new ushort[] { 0, 1, 2 },
        };
        var texturedMist = new WireDraw
        {
            Key = 0xD159F800000008ul, Flags = 0x8, Texture = "13824",
            Positions = new[]
            {
                new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 1, 0),
            },
            Colours = new[] { Color.white, Color.white, Color.white, Color.white, Color.white, Color.white },
            Uvs = new[]
            {
                new Vector2(32.5f, -12f), new Vector2(33.5f, -12f), new Vector2(32.5f, -11f), // real scrolling UV < 64
                new Vector2(128.58f, 0f), new Vector2(-584f, 1454f), new Vector2(0f, 64f),     // stale unwritten UV >= 64
            },
            Indices = new ushort[] { 0, 1, 2, 3, 4, 5 },
        };
        var bytes = Wire(75, untexturedBolt, texturedMist);
        var f = new EffectDrawView.Frame();
        Assert.IsTrue(f.Decode(bytes, bytes.Length));
        var flags = f.VertexFlags();
        var fast = new int[16]; var old = new int[16];

        int a0 = EffectDrawView.AppendPrimitives(f, f.Draws[0], fast, 0, flags);
        int b0 = EffectDrawView.AppendPrimitives(f, f.Draws[0], old, 0);
        Assert.AreEqual(3, a0, "untextured draw with leftover 128.58 / -431602080 UVs is kept");
        Assert.AreEqual(a0, b0, "fast and reference builders agree on untextured draw");

        int a1 = EffectDrawView.AppendPrimitives(f, f.Draws[1], fast, 0, flags);
        int b1 = EffectDrawView.AppendPrimitives(f, f.Draws[1], old, 0);
        Assert.AreEqual(3, a1, "textured draw keeps real scrolling UV (< 64) and drops stale UV (>= 64)");
        Assert.AreEqual(a1, b1, "fast and reference builders agree on textured draw");
        for (int i = 0; i < a1; i++) Assert.Less(fast[i], f.Draws[1].First + 3);
    }

    // Lane B275: a grid sheet over the whole view, like a recorded sphere's water sheets (kami03 fp38: 480 vertices,
    // untextured, One/One). Its UV channel is the game's leftover memory: a few slots hold floats past UvLimit.
    private static WireDraw SphereSheet(ulong key, uint flags, string texture, int cells, Func<int, Vector2> uv)
    {
        int side = cells + 1;
        var d = new WireDraw { Key = key, Flags = flags, Texture = texture, Positions = new Vector3[side * side],
            Colours = new Color[side * side], Uvs = new Vector2[side * side], Indices = new ushort[6 * cells * cells] };
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int i = y * side + x;
                d.Positions[i] = new Vector3(x * 10f, y * 10f, 50f);
                d.Colours[i] = new Color(.1f, .3f, .35f, .5f);
                d.Uvs[i] = uv(i);
            }
        int k = 0;
        for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
            {
                ushort a = (ushort)(y * side + x), b = (ushort)(a + 1), c = (ushort)(a + side), e = (ushort)(c + 1);
                d.Indices[k++] = a; d.Indices[k++] = b; d.Indices[k++] = c;
                d.Indices[k++] = b; d.Indices[k++] = e; d.Indices[k++] = c;
            }
        return d;
    }

    [Test]
    public void SphereSheetWithLeftoverUvsIsDrawnWholeByBuild()
    {
        // lane B275 (owner reports 1520 maca00, 1552 kami03, build 150): Jyscal's and the Macalania sphere scenes drew
        // dark, hard-edged holes. Their full-view water sheets are untextured (flags 0x2, NoTexture, One/One) and their
        // UV channel holds leftover floats; build 150 applied B248's UV rule to every draw, so each primitive touching
        // one was dropped. B261 applies it only where the shader samples a texture. This drives the real Build: the
        // untextured sheet is drawn whole, and a textured sheet with the same leftover UVs still loses those primitives.
        const int cells = 8;
        int triangles = 2 * cells * cells;
        Func<int, Vector2> leftover = i => i % 7 == 3 ? new Vector2(-431602080f, 128.58f) : new Vector2((i % 9) / 8f, (i / 9) / 8f);
        var view = new EffectDrawView();
        var tex = new Texture2D(1, 1);
        try
        {
            var bytes = Wire(140, SphereSheet(0xD26D880000000Cul, 0x2, "NoTexture", cells, leftover));
            Assert.IsTrue(view.Capture.Decode(bytes, bytes.Length));
            Assert.IsFalse(EffectDrawView.LookOf(view.Capture.Draws[0], view.Capture.Blends).Textured, "the sheet samples no texture");
            view.BuildForTest("/map/kami/kami03/", new uint[] { 0 }, tex);
            Assert.AreEqual(1, view.Shown.Draws, "the untextured sheet is drawn");
            Assert.AreEqual(3 * triangles, view.BuiltIndicesForTest, "every triangle of the sheet, leftover UVs or not");

            // the same sheet, textured: a leftover UV there is a stale slot, and its triangles stay out (B248's rule)
            bytes = Wire(141, SphereSheet(0xD26D880000000Cul, 0xA, "sheet", cells, leftover));
            Assert.IsTrue(view.Capture.Decode(bytes, bytes.Length));
            view.BuildForTest("/map/kami/kami03/", new uint[] { 0 }, tex);
            Assert.AreEqual(1, view.Shown.Draws);
            var sheet = SphereSheet(0, 0xA, "sheet", cells, leftover);
            int clean = 0;
            for (int t = 0; t < sheet.Indices.Length; t += 3)
                if (EffectDrawView.UvSet(sheet.Uvs[sheet.Indices[t]]) && EffectDrawView.UvSet(sheet.Uvs[sheet.Indices[t + 1]])
                    && EffectDrawView.UvSet(sheet.Uvs[sheet.Indices[t + 2]])) clean++;
            Assert.That(clean, Is.GreaterThan(0).And.LessThan(triangles), "the pattern leaves some triangles whole");
            Assert.AreEqual(3 * clean, view.BuiltIndicesForTest, "a textured draw drops exactly the triangles of stale UVs");
        }
        finally
        {
            view.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    [Test]
    public void SharedGrowthHoldAppliesToFallingWaterAndUi2dPaths()
    {
        // lane B261: GrowthHold.Apply stamps HeldVertices on Capture once; FallingWaterShapes.Note and Ui2dOverlay
        // (via AppendPrimitives) both respect d.VisibleVertices without maintaining separate GrowthHold copies.
        var hold = new GrowthHold();
        var shapes = new FFXU.Runtime.Looks.FallingWater.FallingWaterShapes();
        var f = new EffectDrawView.Frame();
        var ui2dIdx = new int[32];

        // update 200: 1 quad each (fall + ui2d)
        var b200 = Wire(200,
            QuadPair(11, "fall", 1, 0f, Color.white, 0f, Color.white, flags: 8, pass: 0),
            QuadPair(12, "ui2d", 1, 0f, Color.white, 0f, Color.white, flags: 8, pass: 3));
        Assert.IsTrue(f.Decode(b200, b200.Length));
        hold.Apply(f);
        Assert.AreEqual(0, hold.Held);

        // update 201: both grow 4 -> 8 vertices
        var b201 = Wire(201,
            QuadPair(11, "fall", 2, 0f, Color.white, 50f, Color.green, flags: 8, pass: 0),
            QuadPair(12, "ui2d", 2, 0f, Color.white, 50f, Color.green, flags: 8, pass: 3));
        Assert.IsTrue(f.Decode(b201, b201.Length));
        hold.Apply(f);
        Assert.AreEqual(2, hold.Held);
        Assert.AreEqual(4, f.Draws[0].VisibleVertices);
        Assert.AreEqual(4, f.Draws[1].VisibleVertices);

        shapes.Begin("/map/bsil/bsil05/", 201);
        shapes.Note("bsil05-fp4", FFXU.Runtime.Looks.FallingWater.FallingWaterRules.Part.Sheet, f, f.Draws[0], null, 1, 0);
        shapes.End();
        int fallTris201 = 0;
        foreach (var s in shapes.All) fallTris201 += s.Triangles.Count;
        Assert.AreEqual(6, fallTris201, "FallingWaterShapes drops the held quad's triangles");

        int ui2d201 = EffectDrawView.AppendPrimitives(f, f.Draws[1], ui2dIdx, 0);
        Assert.AreEqual(6, ui2d201, "Ui2dOverlay path (AppendPrimitives) drops the held quad");

        // update 202: same size (8 vertices) -> both emit all 12 indices
        var b202 = Wire(202,
            QuadPair(11, "fall", 2, 0f, Color.white, 10f, Color.white, flags: 8, pass: 0),
            QuadPair(12, "ui2d", 2, 0f, Color.white, 10f, Color.white, flags: 8, pass: 3));
        Assert.IsTrue(f.Decode(b202, b202.Length));
        hold.Apply(f);
        Assert.AreEqual(0, hold.Held);

        shapes.Begin("/map/bsil/bsil05/", 202);
        shapes.Note("bsil05-fp4", FFXU.Runtime.Looks.FallingWater.FallingWaterRules.Part.Sheet, f, f.Draws[0], null, 1, 0);
        shapes.End();
        int fallTris202 = 0;
        foreach (var s in shapes.All) fallTris202 += s.Triangles.Count;
        Assert.AreEqual(12, fallTris202, "FallingWaterShapes draws both quads one update later");

        int ui2d202 = EffectDrawView.AppendPrimitives(f, f.Draws[1], ui2dIdx, 0);
        Assert.AreEqual(12, ui2d202, "Ui2dOverlay path draws both quads one update later");
    }

    private static WireDraw FlameDraw(ulong key, string tex, Vector3[] quads, Color[] cols, uint flags = 0xA, byte pass = 0)
    {
        // each entry in quads is (minX, minY, sizeX) with height = 5f
        int qn = quads.Length;
        var pos = new Vector3[4 * qn];
        var col = new Color[4 * qn];
        var uvs = new Vector2[4 * qn];
        var idx = new ushort[6 * qn];
        for (int q = 0; q < qn; q++)
        {
            float x0 = quads[q].x, y0 = quads[q].y, w = quads[q].z, h = 5f;
            pos[4 * q + 0] = new Vector3(x0, y0, 0f);
            pos[4 * q + 1] = new Vector3(x0 + w, y0, 0f);
            pos[4 * q + 2] = new Vector3(x0, y0 + h, 0f);
            pos[4 * q + 3] = new Vector3(x0 + w, y0 + h, 0f);
            for (int k = 0; k < 4; k++)
            {
                col[4 * q + k] = cols[q];
                uvs[4 * q + k] = new Vector2(k & 1, k >> 1);
            }
            ushort b = (ushort)(4 * q);
            idx[6 * q + 0] = b; idx[6 * q + 1] = (ushort)(b + 1); idx[6 * q + 2] = (ushort)(b + 2);
            idx[6 * q + 3] = (ushort)(b + 1); idx[6 * q + 4] = (ushort)(b + 3); idx[6 * q + 5] = (ushort)(b + 2);
        }
        return new WireDraw { Key = key, Flags = flags, Texture = tex, Pass = pass, Positions = pos, Colours = col, Uvs = uvs, Indices = idx };
    }

    [Test]
    public void FireDetectorIgnoresHeldGrowthTail()
    {
        // lane B267 (B261 follow-up a): FireDetector reads d.VisibleVertices so a held growth tail cannot skew
        // MeasureEffect, MeasureCataloguedFire or DetectExtraFires.
        var warm = new Color(0.85f, 0.45f, 0.10f, 0.70f);
        var hold = new GrowthHold();
        var f = new EffectDrawView.Frame();

        var b300 = Wire(300, FlameDraw(21, "flame", new[] { new Vector3(10f, 0f, 3f) }, new[] { warm }));
        Assert.IsTrue(f.Decode(b300, b300.Length));
        hold.Apply(f);
        Assert.AreEqual(0, hold.Held);

        // update 301: grows 4 -> 8; tail quad sits far away at (90..93, 60..65) which would both stretch bounds and
        // exceed DetectExtraFires' MaxFlameHoriz if read.
        var b301 = Wire(301, FlameDraw(21, "flame",
            new[] { new Vector3(10f, 0f, 3f), new Vector3(90f, 60f, 3f) },
            new[] { warm, warm }));
        Assert.IsTrue(f.Decode(b301, b301.Length));
        hold.Apply(f);
        Assert.AreEqual(1, hold.Held);
        Assert.AreEqual(4, f.Draws[0].VisibleVertices);

        string FireId(int _) => "klyt03-fp1";
        Assert.IsTrue(FFXU.Runtime.Looks.Fire.FireDetector.MeasureEffect(f, FireId, "klyt03-fp1", out var obs));
        Assert.Less(obs.CenterY, 10f, "MeasureEffect excludes the held tail at y=60..65");
        Assert.Greater(obs.Base.x, -20f, "MeasureEffect excludes the held tail at x=-93..-90");

        Assert.IsTrue(FFXU.Runtime.Looks.Fire.FireDetector.MeasureCataloguedFire(
            f, FireId, "klyt03-fp1", new Vector3(-11.5f, 0f, 0f), out var measured));
        Assert.Less(measured.RawSpanY, 10f, "MeasureCataloguedFire excludes the held tail at y=60..65");
        Assert.Less(measured.RawSpanX, 10f, "MeasureCataloguedFire horizontal span is not stretched by the held tail");

        var extra = new System.Collections.Generic.List<FFXU.Runtime.Looks.Fire.FireSource>();
        var extraIds = new System.Collections.Generic.List<string>();
        var extraObs = new System.Collections.Generic.List<FFXU.Runtime.Looks.Fire.FireObservation>();
        FFXU.Runtime.Looks.Fire.FireDetector.DetectExtraFires(f, FireId, extra, extraIds, null, extraObs);
        Assert.AreEqual(1, extra.Count, "DetectExtraFires keeps the flame when the oversized tail is held");
        Assert.Less(extraObs[0].CenterY, 10f, "DetectExtraFires observation excludes the held tail");
    }

    [Test]
    public void FallingWaterPlaceIgnoresHeldGrowthTail()
    {
        // lane B267 (B261 follow-up a): FallingWaterPlace.Falls reads d.VisibleVertices so a held growth tail cannot
        // stretch the waterfall bounding box.
        var view = new EffectDrawView();
        var tex = new Texture2D(1, 1);
        uint[] fallOwners = { 0x01000004u }; // bsil05-fp4 (FallingWaterRules.Part.Sheet)
        try
        {
            var w300 = Wire(300, FlameDraw(22, "fall", new[] { new Vector3(10f, 0f, 3f) }, new[] { Color.white }));
            Assert.IsTrue(view.Capture.Decode(w300, w300.Length));
            view.AtOneTakeForTest("/map/bsil/bsil05/", fallOwners, 300, tex);

            var w301 = Wire(301, FlameDraw(22, "fall",
                new[] { new Vector3(10f, 0f, 3f), new Vector3(90f, 60f, 3f) },
                new[] { Color.white, Color.white }));
            Assert.IsTrue(view.Capture.Decode(w301, w301.Length));
            view.AtOneTakeForTest("/map/bsil/bsil05/", fallOwners, 301, tex);
            Assert.AreEqual(4, view.Capture.Draws[0].VisibleVertices);

            var fallBox = FFXU.Runtime.Looks.FallingWater.FallingWaterPlace.Falls(view, sheetsOnly: true);
            Assert.IsTrue(fallBox.HasValue);
            Assert.Less(fallBox!.Value.max.y, 10f, "FallingWaterPlace.Falls excludes held tail vertices at y=60..65");
            Assert.Less(fallBox.Value.size.x, 10f, "FallingWaterPlace.Falls bounds are not stretched by held tail");
        }
        finally
        {
            view.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    [Test]
    public void ScreenFadeViewIgnoresHeldGrowthTail()
    {
        // lane B267 (B261 follow-up a): ScreenFadeView reads d.VisibleVertices so a held PassUi2d tail cannot trigger
        // full-screen black cover detection or alpha early.
        var uiHold = new GrowthHold();
        var uiFrame = new EffectDrawView.Frame();
        var fade = new ScreenFadeView();
        var smallQuad = new WireDraw
        {
            Key = 23, Flags = 0x2, Texture = "NoTexture", Pass = ScreenFadeView.PassUi2d,
            Positions = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f),
                new Vector3(0f, 100f, 0f), new Vector3(100f, 100f, 0f),
            },
            Colours = new[]
            {
                new Color(0, 0, 0, 0.1f), new Color(0, 0, 0, 0.1f),
                new Color(0, 0, 0, 0.1f), new Color(0, 0, 0, 0.1f),
            },
            Uvs = new[] { Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero },
            Indices = new ushort[] { 0, 1, 2, 1, 3, 2 },
        };
        var grownWithCover = new WireDraw
        {
            Key = 23, Flags = 0x2, Texture = "NoTexture", Pass = ScreenFadeView.PassUi2d,
            Positions = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f),
                new Vector3(0f, 100f, 0f), new Vector3(100f, 100f, 0f),
                new Vector3(-960f, -540f, 0f), new Vector3(960f, -540f, 0f),
                new Vector3(-960f, 540f, 0f), new Vector3(960f, 540f, 0f),
            },
            Colours = new[]
            {
                new Color(0, 0, 0, 0.1f), new Color(0, 0, 0, 0.1f),
                new Color(0, 0, 0, 0.1f), new Color(0, 0, 0, 0.1f),
                new Color(0, 0, 0, 0.5f), new Color(0, 0, 0, 0.5f),
                new Color(0, 0, 0, 0.5f), new Color(0, 0, 0, 0.5f),
            },
            Uvs = new Vector2[8],
            Indices = new ushort[] { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 },
        };
        var u400 = Wire(400, smallQuad);
        Assert.IsTrue(uiFrame.Decode(u400, u400.Length));
        uiHold.Apply(uiFrame);

        var u401 = Wire(401, grownWithCover);
        Assert.IsTrue(uiFrame.Decode(u401, u401.Length));
        uiHold.Apply(uiFrame);
        Assert.AreEqual(4, uiFrame.Draws[0].VisibleVertices);
        Assert.IsFalse(ScreenFadeView.IsFullScreenBlackCover(uiFrame, uiFrame.Draws[0]),
            "ScreenFadeView ignores held full-screen tail quad");
        fade.Tick(uiFrame);
        Assert.AreEqual(0f, fade.OverlayBlackAlpha, 1e-5f, "held full-screen tail does not report black cover alpha");

        var u402 = Wire(402, grownWithCover);
        Assert.IsTrue(uiFrame.Decode(u402, u402.Length));
        uiHold.Apply(uiFrame);
        Assert.AreEqual(8, uiFrame.Draws[0].VisibleVertices);
        Assert.IsTrue(ScreenFadeView.IsFullScreenBlackCover(uiFrame, uiFrame.Draws[0]),
            "one update later the unheld full-screen cover is detected");
        fade.Tick(uiFrame);
        Assert.AreEqual(1f, fade.OverlayBlackAlpha, 1e-5f);
    }
}
