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
            Indices = new ushort[] { 0, 0, 0 }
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
}
