// FFXU (lane B312, fx-battle-allocs): zero-allocation regression tests using the shared AllocCounter.
using System;
using System.IO;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.FallingWater;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class EffectAllocTests
    {
        private static byte[] MakeWireCapture(uint update, int drawCount, int vertsPerDraw, string texture = "")
        {
            int quads = vertsPerDraw / 4;
            int indicesPerDraw = quads * 6;
            byte[] texBytes = System.Text.Encoding.ASCII.GetBytes(texture);
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(0x52445846u); // "FXDR"
            w.Write((ushort)5);   // version 5
            w.Write((ushort)0);   // flags
            w.Write(update);
            w.Write(0u);          // reserved
            w.Write(0u);          // events
            w.Write((uint)drawCount);
            for (int d = 0; d < drawCount; d++)
            {
                ulong key = 0x10000ul + (ulong)d;
                w.Write(0u);
                w.Write((uint)key);
                w.Write((uint)(key >> 32));
                w.Write(0u);
                w.Write(texture.Length > 0 ? 8u : 0u); // flags: textured if name given
                w.Write((ushort)0);
                w.Write((byte)0);
                w.Write((byte)0); // PassMain
                w.Write((byte)0); // technique
                w.Write((byte)0); // 0 blends
                w.Write((byte)0); // no sampler block
                w.Write(new byte[48]);
                w.Write((ushort)texBytes.Length);
                if (texBytes.Length > 0) w.Write(texBytes);
                w.Write((uint)vertsPerDraw);
                w.Write((uint)indicesPerDraw);
                for (int v = 0; v < vertsPerDraw; v++)
                {
                    w.Write((float)(d + (v & 1)));
                    w.Write((float)((v >> 1) & 1) + update * 0.05f);
                    w.Write(1.0f);
                }
                for (int v = 0; v < vertsPerDraw; v++)
                {
                    w.Write(1.0f); w.Write(1.0f); w.Write(1.0f); w.Write(0.75f);
                }
                for (int v = 0; v < vertsPerDraw; v++)
                {
                    w.Write((float)(v & 1));
                    w.Write((float)((v >> 1) & 1) + update * 0.02f);
                }
                for (int q = 0; q < quads; q++)
                {
                    ushort b = (ushort)(q * 4);
                    w.Write(b); w.Write((ushort)(b + 2)); w.Write((ushort)(b + 1));
                    w.Write((ushort)(b + 1)); w.Write((ushort)(b + 2)); w.Write((ushort)(b + 3));
                }
            }
            w.Write(0u); w.Write(0f); w.Write(0u); w.Write(0u); // no distortion grid
            return ms.ToArray();
        }

        [Test]
        public void EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures()
        {
            // Mirrors Thunder Plains battle (kami00_a): 60 draws and 6000 vertices.
            byte[] wire1 = MakeWireCapture(10, 60, 100);
            byte[] wire2 = MakeWireCapture(11, 60, 100);
            var f1 = new EffectDrawView.Frame();
            var f2 = new EffectDrawView.Frame();
            Assert.That(f1.Decode(wire1, wire1.Length), Is.True);
            Assert.That(f2.Decode(wire2, wire2.Length), Is.True);

            // Warm JIT once outside measurement.
            var warm = new EffectBlend();
            warm.Begin(f1, true, EffectDrawView.WarpDistance);
            warm.Begin(f2, true, EffectDrawView.WarpDistance);
            warm.Starts(f2);

            // The object is made in the setup argument, outside the gate (lane B562 review): made inside the window's
            // lambda before the counter is read, it is this thread's allocation there, and another thread's bytes
            // inside the window are then answered as its own.
            EffectBlend blend = null, last = null;
            long allocated = Allocations.LeastBytes(() => blend = new EffectBlend(), () =>
            {
                long before = AllocCounter.TotalBytes();
                last = blend;
                blend.Begin(f1, true, EffectDrawView.WarpDistance);
                blend.Begin(f2, true, EffectDrawView.WarpDistance);
                blend.Starts(f2);
                return AllocCounter.Since(before);
            });

            Assert.That(allocated, Is.EqualTo(0), "EffectBlend.Begin + Starts must not allocate for battle-scale captures");
            Assert.That(last.Blending, Is.True);
            Assert.That(last.Matched, Is.EqualTo(60));
            Assert.That(last.Positions.Length, Is.EqualTo(0), "CPU-only Positions array must stay unallocated on the GPU path");
            Assert.That(last.Colours.Length, Is.EqualTo(0), "CPU-only Colours array must stay unallocated on the GPU path");
        }

        [Test]
        public void EffectBlendCpuBlendLazilyAllocatesAndInterpolates()
        {
            byte[] wire1 = MakeWireCapture(10, 2, 4);
            byte[] wire2 = MakeWireCapture(11, 2, 4);
            var f1 = new EffectDrawView.Frame();
            var f2 = new EffectDrawView.Frame();
            Assert.That(f1.Decode(wire1, wire1.Length), Is.True);
            Assert.That(f2.Decode(wire2, wire2.Length), Is.True);

            var blend = new EffectBlend();
            blend.Begin(f1, true, EffectDrawView.WarpDistance);
            blend.Begin(f2, true, EffectDrawView.WarpDistance);
            Assert.That(blend.Positions.Length, Is.EqualTo(0));

            blend.Blend(f2, 0.5f);
            Assert.That(blend.Positions.Length, Is.GreaterThanOrEqualTo(f2.VertexCount));
            Assert.That(blend.Positions[0].y, Is.EqualTo(0.5f * (f1.Positions[0].y + f2.Positions[0].y)).Within(1e-5f));
        }

        [Test]
        public void EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount()
        {
            // Mirrors znkd06 opening: 100 draws (above the 92-draw spike that resized _at and _nth).
            byte[] wire1 = MakeWireCapture(10, 100, 4);
            byte[] wire2 = MakeWireCapture(11, 100, 4);
            var f1 = new EffectDrawView.Frame();
            var f2 = new EffectDrawView.Frame();
            Assert.That(f1.Decode(wire1, wire1.Length), Is.True);
            Assert.That(f2.Decode(wire2, wire2.Length), Is.True);

            var warm = new EffectBlend();
            warm.Begin(f1, true, EffectDrawView.WarpDistance);
            warm.Begin(f2, true, EffectDrawView.WarpDistance);

            // The object is made in the setup argument, outside the gate (lane B562 review): made inside the window's
            // lambda before the counter is read, it is this thread's allocation there, and another thread's bytes
            // inside the window are then answered as its own.
            EffectBlend blend = null;
            long allocated = Allocations.LeastBytes(() => blend = new EffectBlend(), () =>
            {
                long before = AllocCounter.TotalBytes();
                blend.Begin(f1, true, EffectDrawView.WarpDistance);
                blend.Begin(f2, true, EffectDrawView.WarpDistance);
                return AllocCounter.Since(before);
            });

            Assert.That(allocated, Is.EqualTo(0), "EffectBlend.Match dictionaries must be pre-sized for 100+ draws");
        }

        [Test]
        public void FrameDecodeDoesNotAllocateWireIndicesOrFlagsForBattleDraw()
        {
            // Mirrors kami00_a upd=186 where a large single draw triggered _wireIndices resize.
            byte[] wire = MakeWireCapture(20, 1, 4800);
            var warm = new EffectDrawView.Frame();
            Assert.That(warm.Decode(wire, wire.Length), Is.True);

            // The object is made in the setup argument, outside the gate (lane B562 review): made inside the window's
            // lambda before the counter is read, it is this thread's allocation there, and another thread's bytes
            // inside the window are then answered as its own.
            EffectDrawView.Frame frame = null;
            bool decoded = false;
            long allocated = Allocations.LeastBytes(() => frame = new EffectDrawView.Frame(), () =>
            {
                long before = AllocCounter.TotalBytes();
                decoded = frame.Decode(wire, wire.Length);
                return AllocCounter.Since(before);
            });

            Assert.That(decoded, Is.True);
            Assert.That(allocated, Is.EqualTo(0), "Frame.Decode must not allocate _wireIndices or _flags for battle-scale draws");
        }

        [Test]
        public void GrowRoundsToPowerOfTwoWithHeadroom()
        {
            // Properties, not one size: Grow never shrinks, keeps a length that is already enough, gives at least
            // what is asked as a power of two (from 16 up), and a later need up to that length allocates nothing.
            foreach (int start in new[] { 0, 16, 1000, 1024 })
            foreach (int need in new[] { 1, 17, 1024, 1025, 2604, 5208, 10416, 16385 })
            {
                var arr = new int[start];
                EffectDrawView.Grow(ref arr, need);
                if (need <= start) { Assert.That(arr.Length, Is.EqualTo(start), $"{start}->{need}: kept"); continue; }
                Assert.That(arr.Length, Is.GreaterThanOrEqualTo(need), $"{start}->{need}");
                Assert.That(arr.Length, Is.LessThan(2 * Math.Max(Math.Max(need, start), 16)), $"{start}->{need}: at most double");
                if (start <= 16 || (start & (start - 1)) == 0)
                    Assert.That(arr.Length & (arr.Length - 1), Is.EqualTo(0), $"{start}->{need}: a power of two");
            }

            // The object is made in the setup argument, outside the gate (lane B562 review): made inside the window's
            // lambda before the counter is read, it is this thread's allocation there, and another thread's bytes
            // inside the window are then answered as its own.
            int[] grown = null;
            long allocated = Allocations.LeastBytes(
                () => { grown = new int[1024]; EffectDrawView.Grow(ref grown, 2604); },
                () =>
            {
                long before = AllocCounter.TotalBytes();
                int len = grown.Length;
                EffectDrawView.Grow(ref grown, len); // any need up to the length it rounded to
                return AllocCounter.Since(before);
            });

            Assert.That(allocated, Is.EqualTo(0), "Power-of-two Grow must leave headroom so nearby spikes allocate 0 B");
        }

        [Test]
        public void FloatSortMatchesArraySort()
        {
            var rng = new System.Random(312);
            foreach (int n in new[] { 0, 1, 2, 3, 7, 64, 257, 1000 })
            for (int round = 0; round < 4; round++)
            {
                var a = new float[n + 5];
                for (int i = 0; i < a.Length; i++)
                    a[i] = round switch
                    {
                        0 => (float)(rng.NextDouble() * 2 - 1),
                        1 => rng.Next(4) * 0.25f,            // many equal values
                        2 => i % 2 == 0 ? 0f : -0f,          // signed zeros
                        _ => (float)Math.Round(rng.NextDouble() * 10 - 5, 1),
                    };
                var expect = (float[])a.Clone();
                Array.Sort(expect, 0, n);
                var got = (float[])a.Clone();
                FloatSort.Sort(got, n);
                for (int i = 0; i < a.Length; i++)
                    Assert.That(got[i], Is.EqualTo(expect[i]), $"n={n} round={round} at {i} (past n: untouched)");

                var list = new System.Collections.Generic.List<float>(a);
                list.RemoveRange(n, 5);
                var listExpect = new System.Collections.Generic.List<float>(list);
                listExpect.Sort();
                FloatSort.Sort(list);
                Assert.That(list, Is.EqualTo(listExpect), $"list n={n} round={round}");
            }
        }

        [Test]
        public void FallingWaterScrollOfMatchesTheOldSort()
        {
            // the median before lane B312 came from List<float>.Sort(): the same inputs give the same scroll
            var rng = new System.Random(5);
            for (int round = 0; round < 20; round++)
            {
                int n = 1 + rng.Next(80);
                var before = new Vector2[n]; var now = new System.Collections.Generic.List<Vector2>(n);
                for (int k = 0; k < n; k++)
                {
                    before[k] = new Vector2((float)rng.NextDouble() * 4, (float)rng.NextDouble() * 4);
                    var step = new Vector2(0.03f + (float)(rng.NextDouble() - 0.5) * 0.02f, -0.05f + rng.Next(3) * 0.01f);
                    // now and then an unset UV (skipped) or a whole-tile wrap
                    now.Add(rng.Next(10) == 0 ? new Vector2(1e9f, 0) : before[k] + step + new Vector2(rng.Next(2), 0));
                }
                var dx = new System.Collections.Generic.List<float>(); var dy = new System.Collections.Generic.List<float>();
                var got = FallingWaterShapes.ScrollOf(before, now, dx, dy);

                var ox = new System.Collections.Generic.List<float>(); var oy = new System.Collections.Generic.List<float>();
                for (int k = 0; k < n; k++)
                {
                    Vector2 a = before[k], b = now[k];
                    if (!EffectDrawView.UvSet(a) || !EffectDrawView.UvSet(b)) continue;
                    float x = b.x - a.x, y = b.y - a.y;
                    ox.Add(x - Mathf.Round(x)); oy.Add(y - Mathf.Round(y));
                }
                if (ox.Count == 0) { Assert.That(got.HasValue, Is.False); continue; }
                ox.Sort(); oy.Sort();
                Assert.That(got.HasValue, Is.True);
                Assert.That(got.Value.x, Is.EqualTo(ox[ox.Count / 2]), $"round {round} x");
                Assert.That(got.Value.y, Is.EqualTo(oy[oy.Count / 2]), $"round {round} y");
            }
        }

        [Test]
        public void CopiedFramesKeepNoDecodeScratch()
        {
            // the always-1x states (up to 160) are only copied into: a big one must not carry the decode's scratch
            var copied = new EffectDrawView.Frame(9000, 18000);
            var decoding = new EffectDrawView.Frame();
            Assert.That(copied.DecodeScratchBytesForTest, Is.EqualTo(0));
            Assert.That(decoding.DecodeScratchBytesForTest, Is.GreaterThanOrEqualTo(EffectDrawView.InitialVertices + 2 * EffectDrawView.InitialIndices));
            // and it still decodes (growing its scratch) when asked
            byte[] wire = MakeWireCapture(3, 2, 8);
            Assert.That(copied.Decode(wire, wire.Length), Is.True);
            Assert.That(copied.VertexCount, Is.EqualTo(16));
        }

        [Test]
        public void FallingWaterShapesLoopTurnoverAndReentryDoNotAllocate()
        {
            // Mirrors bsil05_a battle: sheet + strip + splash cycling through loop fill, UV measurement,
            // camera-cut drop (DropAfter = 20), and full re-entry.
            const string level = "/btlmap/bsil/bsil05_a/";
            byte[] wireSheet = MakeWireCapture(1, 1, 64, "sheet_tex");
            byte[] wireStrip = MakeWireCapture(1, 1, 32, "strip_tex");
            byte[] wireSplash = MakeWireCapture(1, 1, 24, "splash_tex");
            var fSheet = new EffectDrawView.Frame();
            var fStrip = new EffectDrawView.Frame();
            var fSplash = new EffectDrawView.Frame();
            Assert.That(fSheet.Decode(wireSheet, wireSheet.Length), Is.True);
            Assert.That(fStrip.Decode(wireStrip, wireStrip.Length), Is.True);
            Assert.That(fSplash.Decode(wireSplash, wireSplash.Length), Is.True);

            var shapes = new FallingWaterShapes();
            long upd = 1;
            void StepCycle(int activeUpdates)
            {
                for (int i = 0; i < activeUpdates; i++)
                {
                    upd++;
                    // Vary UVs slightly each update so Measure computes real scroll deltas.
                    for (int k = 0; k < fSheet.VertexCount; k++)
                        fSheet.Uvs[k] = new Vector2((k & 1), ((k >> 1) & 1) + (i % 10) * 0.03f);
                    shapes.Begin(level, upd);
                    shapes.Note("bsil05_a-fp0", FallingWaterRules.Part.Sheet, fSheet, fSheet.Draws[0], null, 0, 0);
                    shapes.Note("bsil05_a-fp1", FallingWaterRules.Part.Strip, fStrip, fStrip.Draws[0], null, 1, 0);
                    if ((i & 1) == 0)
                        shapes.Note("bsil05_a-fp5", FallingWaterRules.Part.Splash, fSplash, fSplash.Draws[0], null, 1, 0);
                    shapes.End();
                }
                // Drop all falls (camera cut > DropAfter updates).
                upd += FallingWaterShapes.DropAfter + 2;
                shapes.Begin(level, upd);
                shapes.End();
            }

            // Warm pools and slot-ID caches with two settled cycles + drops so every pooled shape has grown.
            StepCycle(FallingWaterShapes.SettledAfter + 4);
            Assert.That(shapes.Count, Is.EqualTo(0));
            StepCycle(FallingWaterShapes.SettledAfter + 4);
            Assert.That(shapes.Count, Is.EqualTo(0));

            // The count is checked after the window: an assert that passes allocates, and inside the window that is this
            // thread's allocation in the gate's eyes (lane B562 review).
            long allocated = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                StepCycle(FallingWaterShapes.SettledAfter + 4);
                return AllocCounter.Since(before);
            });
            Assert.That(shapes.Count, Is.EqualTo(0));

            Assert.That(allocated, Is.EqualTo(0), "FallingWaterShapes steady-state loop turnover, UV scroll sort, drop, and re-entry must allocate 0 B");
        }

        [Test]
        public void FallingWaterScrollOfDoesNotAllocate()
        {
            var beforeUv = new Vector2[64];
            var nowUv = new System.Collections.Generic.List<Vector2>(64);
            for (int k = 0; k < 64; k++)
            {
                beforeUv[k] = new Vector2(k * 0.01f, k * 0.02f);
                nowUv.Add(new Vector2(k * 0.01f + 0.03f, k * 0.02f - 0.05f));
            }
            var dx = new System.Collections.Generic.List<float>(64);
            var dy = new System.Collections.Generic.List<float>(64);
            Vector2? warm = FallingWaterShapes.ScrollOf(beforeUv, nowUv, dx, dy);
            Assert.That(warm.HasValue, Is.True);
            Assert.That(warm.Value.x, Is.EqualTo(0.03f).Within(1e-4f));
            Assert.That(warm.Value.y, Is.EqualTo(-0.05f).Within(1e-4f));

            long allocated = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 30; i++)
                    FallingWaterShapes.ScrollOf(beforeUv, nowUv, dx, dy);
                return AllocCounter.Since(before);
            });

            Assert.That(allocated, Is.EqualTo(0), "FallingWaterShapes.ScrollOf must sort in place without Mono List<T>.Sort allocations");
        }

        [Test]
        public void EffectDrawViewSteadyStateBuildDoesNotAllocate()
        {
            byte[] wire = MakeWireCapture(10, 40, 64, "fx_tex");
            var view = new EffectDrawView();
            var tex = new Texture2D(2, 2);
            var owners = new uint[40];
            for (int i = 0; i < owners.Length; i++) owners[i] = (1u << 24) | (uint)i;
            try
            {
                Assert.That(view.Capture.Decode(wire, wire.Length), Is.True);
                // Warm material, owner IDs, GrowthHold, and mesh channels.
                view.BuildForTest("/btlmap/kami/kami00_a/", owners, tex, bumpRevision: true);
                view.BuildForTest("/btlmap/kami/kami00_a/", owners, tex, bumpRevision: true);

                long allocated = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 60; i++)
                    {
                        view.Capture.Decode(wire, wire.Length);
                        view.BuildForTest("/btlmap/kami/kami00_a/", owners, tex, bumpRevision: true);
                    }
                    return AllocCounter.Since(before);
                });

                Assert.That(allocated, Is.EqualTo(0), "Steady-state EffectDrawView.Decode + BuildForTest must allocate 0 B");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
