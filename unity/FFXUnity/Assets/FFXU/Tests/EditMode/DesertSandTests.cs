// FFXU (lane B393, desert-sand): tests for carried-over ring-buffer quads in GrowthHold (bika03-fp15 sand flash)
// and Unity-to-field view matrix conversion for own-camera VFX (bika03-fp14 sand sphere).
#nullable enable
using System;
using System.IO;
using System.Text;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class DesertSandTests
    {
        private static void WriteQuad(Vector3[] pos, Color[] col, int q, Vector3 center, float half, Color c)
        {
            int b = q * 4;
            pos[b + 0] = center + new Vector3(-half, half, 0);
            pos[b + 1] = center + new Vector3(half, half, 0);
            pos[b + 2] = center + new Vector3(-half, -half, 0);
            pos[b + 3] = center + new Vector3(half, -half, 0);
            col[b + 0] = c;
            col[b + 1] = c;
            col[b + 2] = c;
            col[b + 3] = c;
        }

        private static (Vector3[] Pos, Color[] Col) SandBatch(int quads, float drift, float alphaShift, bool insertAtHead)
        {
            var sandRgb = new Color(0.421f, 0.406f, 0.271f, 1f);
            int total = insertAtHead ? quads + 1 : quads;
            var pos = new Vector3[total * 4];
            var col = new Color[total * 4];
            int offset = 0;
            if (insertAtHead)
            {
                WriteQuad(pos, col, 0, new Vector3(195f, -65f, -170f), 120f,
                    new Color(sandRgb.r, sandRgb.g, sandRgb.b, 0.019f));
                offset = 1;
            }
            for (int q = 0; q < quads; q++)
            {
                var ctr = new Vector3(260f + q * 11f + drift, -40f + (q % 3) * 15f + drift * 0.15f, -175f);
                float alpha = 0.20f + 0.03f * (q % 10) + alphaShift;
                WriteQuad(pos, col, q + offset, ctr, 160f + drift * 0.1f,
                    new Color(sandRgb.r, sandRgb.g, sandRgb.b, alpha));
            }
            return (pos, col);
        }

        [Test]
        public void RingBufferWrapShiftingLiveQuadIntoTailIsNotHeld()
        {
            // Models bika03-fp15 (key D28BB800000004, pppDrawShapeField): 14 live sand quads (56 verts).
            // On the spawn tick, a newborn inserts into an earlier free ring slot before the oldest alpha-0 slot
            // retires, shifting all live quads up by +1 (+4 verts -> 60 verts) so tail quad 14 is old quad 13
            // with smooth motion (~0.7 u on a 320 u quad) and smooth alpha. Holding tail quad 14 hid a bright
            // sand cloud for 1 update every 10 updates (the owner's periodic sand flash in 1740/1743_bika03).
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var g = new GrowthHold();
                var prev = SandBatch(14, 0f, 0f, insertAtHead: false);
                g.Begin(349);
                Assert.AreEqual(56, g.Visible(0xD28BB800000004UL, "14272_sand", 56, prev.Pos, 0, prev.Col));
                Assert.IsFalse(g.LastCarried);
                g.End();

                var curr = SandBatch(14, 0.7f, 0.015f, insertAtHead: true);
                g.Begin(350);
                int vis = g.Visible(0xD28BB800000004UL, "14272_sand", 60, curr.Pos, 0, curr.Col);
                Assert.IsTrue(g.LastCarried, "shifted live tail quad must be released by the carried-quad rule");
                g.End();

                Assert.AreEqual(60, vis, "shifted live tail quad (old q13 at q14) must draw whole without a 1-tick flash");

                // Rebuilding the exact same capture (e.g. look toggle) must give the exact same answer.
                g.Begin(350);
                Assert.AreEqual(60, g.Visible(0xD28BB800000004UL, "14272_sand", 60, curr.Pos, 0, curr.Col));
                Assert.IsTrue(g.LastCarried);
                g.End();
            }
            finally { GrowthHold.LastOnly = was; }
        }

        [Test]
        public void CarriedQuadsStillHoldsStaleUnwrittenAndBrandNewTails()
        {
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var prev = SandBatch(14, 0f, 0f, insertAtHead: false);

                // 1. B248 kami00-style stale tail: same position, leftover colour (0, 1, 0.25, 1) -> HELD.
                var g = new GrowthHold();
                g.Begin(400); g.Visible(1, "mist", 56, prev.Pos, 0, prev.Col); g.End();
                var stale = SandBatch(14, 0.5f, 0.01f, insertAtHead: true);
                for (int k = 56; k < 60; k++) stale.Col[k] = new Color(0f, 1f, 0.25f, 1f);
                g.Begin(401);
                Assert.AreEqual(56, g.Visible(1, "mist", 60, stale.Pos, 0, stale.Col), "B248 stale colour tail stays held");
                Assert.IsFalse(g.LastCarried);
                g.End();

                // 2. Garbage float colour (azit03-style -15.775, 169.739) -> HELD.
                g = new GrowthHold();
                g.Begin(410); g.Visible(1, "smoke", 56, prev.Pos, 0, prev.Col); g.End();
                var garbage = SandBatch(14, 0.5f, 0.01f, insertAtHead: true);
                garbage.Col[58] = new Color(-15.775f, 169.739f, 0.5f, 1f);
                g.Begin(411);
                Assert.AreEqual(56, g.Visible(1, "smoke", 60, garbage.Pos, 0, garbage.Col), "unset/garbage colour corner stays held");
                g.End();

                // 3. New spatial row far from any prior quad (growing mist sheet / brand-new tail particle) -> HELD.
                g = new GrowthHold();
                g.Begin(420); g.Visible(1, "mist", 56, prev.Pos, 0, prev.Col); g.End();
                var newRow = SandBatch(14, 0.5f, 0.01f, insertAtHead: true);
                for (int k = 56; k < 60; k++) newRow.Pos[k] += new Vector3(0f, 0f, 120f);
                g.Begin(421);
                Assert.AreEqual(56, g.Visible(1, "mist", 60, newRow.Pos, 0, newRow.Col), "new tail quad at new location stays held");
                g.End();

                // 4. Degenerate zero-size quad in tail -> HELD.
                g = new GrowthHold();
                g.Begin(430); g.Visible(1, "mist", 56, prev.Pos, 0, prev.Col); g.End();
                var degen = SandBatch(14, 0.5f, 0.01f, insertAtHead: true);
                for (int k = 56; k < 60; k++) degen.Pos[k] = degen.Pos[56];
                g.Begin(431);
                Assert.AreEqual(56, g.Visible(1, "mist", 60, degen.Pos, 0, degen.Col), "degenerate tail quad stays held");
                g.End();

                // 5. --fx-hold-last-only disables carried-quad release for A/B comparison.
                GrowthHold.LastOnly = true;
                g = new GrowthHold();
                g.Begin(440); g.Visible(1, "sand", 56, prev.Pos, 0, prev.Col); g.End();
                var valid = SandBatch(14, 0.7f, 0.015f, insertAtHead: true);
                g.Begin(441);
                Assert.AreEqual(56, g.Visible(1, "sand", 60, valid.Pos, 0, valid.Col), "--fx-hold-last-only holds carried tail");
                Assert.IsFalse(g.LastCarried);
                g.End();
            }
            finally { GrowthHold.LastOnly = was; }
        }

        [Test]
        public void CarriedQuadsReleasesGradientAlphaQuadShiftedIntoTail()
        {
            // Review B393: TrySummarizeQuad accepts quads with at least one corner a > 0 (e.g. soft-edged
            // gradient quads with two corners a = 0 and two corners a = 0.5). SameCarriedColour must not
            // reject the a = 0 corners of an identical carried-over gradient quad.
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var prev = SandBatch(14, 0f, 0f, insertAtHead: false);
                var curr = SandBatch(14, 0.7f, 0.015f, insertAtHead: true);
                // Make the tail-bound quad (prev q13 -> curr q14) a soft-edged gradient quad (top corners a = 0).
                int pBase = 13 * 4, cBase = 14 * 4;
                for (int k = 0; k < 2; k++)
                {
                    var pc = prev.Col[pBase + k]; pc.a = 0f; prev.Col[pBase + k] = pc;
                    var cc = curr.Col[cBase + k]; cc.a = 0f; curr.Col[cBase + k] = cc;
                }

                var g = new GrowthHold();
                g.Begin(500);
                Assert.AreEqual(56, g.Visible(0xD28BB800000004UL, "grad_sand", 56, prev.Pos, 0, prev.Col));
                g.End();

                g.Begin(501);
                int vis = g.Visible(0xD28BB800000004UL, "grad_sand", 60, curr.Pos, 0, curr.Col);
                Assert.IsTrue(g.LastCarried, "gradient-alpha carried quad must be released");
                Assert.AreEqual(60, vis);
                g.End();
            }
            finally { GrowthHold.LastOnly = was; }
        }

        [Test]
        public void CarriedQuadsRejectsManyToOneMatchForIdenticalParticles()
        {
            // Review B393: two tail quads of the same size/colour cannot both claim one prior quad.
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var col = new Color(0.42f, 0.40f, 0.27f, 0.50f);
                var prevPos = new Vector3[4];
                var prevCol = new Color[4];
                WriteQuad(prevPos, prevCol, 0, new Vector3(100f, 0f, 100f), 40f, col);

                // 1 quad -> 3 quads: two new tail quads near the single prior quad with identical size/colour.
                var curPos = new Vector3[12];
                var curCol = new Color[12];
                WriteQuad(curPos, curCol, 0, new Vector3(100f, 0f, 100f), 40f, col);
                WriteQuad(curPos, curCol, 1, new Vector3(102f, 0f, 100f), 40f, col);
                WriteQuad(curPos, curCol, 2, new Vector3(98f, 0f, 100f), 40f, col);

                var g = new GrowthHold();
                g.Begin(510);
                Assert.AreEqual(4, g.Visible(0xD28BB800000004UL, "same_sand", 4, prevPos, 0, prevCol));
                g.End();

                g.Begin(511);
                int vis = g.Visible(0xD28BB800000004UL, "same_sand", 12, curPos, 0, curCol);
                Assert.IsFalse(g.LastCarried, "one prior quad cannot justify two tail quads");
                Assert.AreEqual(4, vis, "many-to-one growth stays held");
                g.End();

                // 2 distinct identical-looking quads -> 4 quads with 2 shifted into the tail: both match 1-to-1.
                var p2Pos = new Vector3[8];
                var p2Col = new Color[8];
                WriteQuad(p2Pos, p2Col, 0, new Vector3(100f, 0f, 100f), 40f, col);
                WriteQuad(p2Pos, p2Col, 1, new Vector3(120f, 0f, 100f), 40f, col);

                var c2Pos = new Vector3[16];
                var c2Col = new Color[16];
                WriteQuad(c2Pos, c2Col, 0, new Vector3(10f, 0f, 10f), 30f, new Color(col.r, col.g, col.b, 0.02f));
                WriteQuad(c2Pos, c2Col, 1, new Vector3(20f, 0f, 20f), 30f, new Color(col.r, col.g, col.b, 0.02f));
                WriteQuad(c2Pos, c2Col, 2, new Vector3(100.5f, 0f, 100f), 40f, col);
                WriteQuad(c2Pos, c2Col, 3, new Vector3(120.5f, 0f, 100f), 40f, col);

                g.Reset();
                g.Begin(520);
                Assert.AreEqual(8, g.Visible(0xD28BB800000004UL, "same_sand", 8, p2Pos, 0, p2Col));
                g.End();

                g.Begin(521);
                int vis2 = g.Visible(0xD28BB800000004UL, "same_sand", 16, c2Pos, 0, c2Col);
                Assert.IsTrue(g.LastCarried, "two distinct prior quads shifted into tail match 1-to-1");
                Assert.AreEqual(16, vis2);
                g.End();
            }
            finally { GrowthHold.LastOnly = was; }
        }

        private static byte[] MakeFrameBytes(uint update, ulong key, string tex, Vector3[] pos, Color[] col, ushort[] idx)
        {
            byte[] texBytes = Encoding.ASCII.GetBytes(tex);
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(0x52445846u); // "FXDR"
            w.Write((ushort)5);
            w.Write((ushort)0);
            w.Write(update);
            w.Write(0u);
            w.Write(0u);
            w.Write(1u); // drawCount
            w.Write(0u);
            w.Write((uint)key);
            w.Write((uint)(key >> 32));
            w.Write(0u);
            w.Write(texBytes.Length > 0 ? 8u : 0u);
            w.Write((ushort)0);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write(new byte[48]);
            w.Write((ushort)texBytes.Length);
            if (texBytes.Length > 0) w.Write(texBytes);
            w.Write((uint)pos.Length);
            w.Write((uint)idx.Length);
            for (int v = 0; v < pos.Length; v++) { w.Write(pos[v].x); w.Write(pos[v].y); w.Write(pos[v].z); }
            for (int v = 0; v < col.Length; v++) { w.Write(col[v].r); w.Write(col[v].g); w.Write(col[v].b); w.Write(col[v].a); }
            for (int v = 0; v < pos.Length; v++) { w.Write((float)(v & 1)); w.Write((float)((v >> 1) & 1)); }
            for (int i = 0; i < idx.Length; i++) w.Write(idx[i]);
            w.Write(0u); w.Write(0f); w.Write(0u); w.Write(0u);
            return ms.ToArray();
        }

        [Test]
        public void GrowthHoldSkipsQuadExceptionsForNonQuadMeshesAndLines()
        {
            // Review B393: a LineList (e.g. Thunder Plains rain) or non-quad triangle mesh whose vertex count
            // happens to be a multiple of 4 (IndexCount != Vertices * 3 / 2) must not be treated as quads by
            // CarriedQuads or PairedQuads when it grows.
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var prev = SandBatch(2, 0f, 0f, insertAtHead: false); // 8 verts
                var curr = SandBatch(2, 0.5f, 0.01f, insertAtHead: true); // 12 verts (shifted live tail)

                // 1. Non-quad triangle mesh: 8 verts -> 6 indices (2 triangles), growing to 12 verts -> 9 indices (3 triangles).
                ushort[] prevTriIdx = { 0, 1, 2, 3, 4, 5 };
                ushort[] currTriIdx = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };
                var f1 = new EffectDrawView.Frame();
                var f2 = new EffectDrawView.Frame();
                byte[] b1 = MakeFrameBytes(600, 0xABC100000001UL, "mesh_tex", prev.Pos, prev.Col, prevTriIdx);
                byte[] b2 = MakeFrameBytes(601, 0xABC100000001UL, "mesh_tex", curr.Pos, curr.Col, currTriIdx);
                Assert.IsTrue(f1.Decode(b1, b1.Length));
                Assert.IsTrue(f2.Decode(b2, b2.Length));

                var hold = new GrowthHold();
                hold.Apply(f1);
                hold.Apply(f2);
                Assert.AreEqual(4, f2.Draws[0].HeldVertices, "non-quad triangle mesh growth must stay held");
                Assert.AreEqual(0, hold.CarriedDraws.Count);

                // 2. LineList draw: 8 verts -> 12 verts with topology = 1 (LineList).
                ushort[] prevLineIdx = { 0, 1, 2, 3, 4, 5, 6, 7 };
                ushort[] currLineIdx = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
                byte[] l1 = MakeFrameBytes(610, 0xABC200000001UL, "", prev.Pos, prev.Col, prevLineIdx);
                byte[] l2 = MakeFrameBytes(611, 0xABC200000001UL, "", curr.Pos, curr.Col, currLineIdx);
                Assert.IsTrue(f1.Decode(l1, l1.Length));
                Assert.IsTrue(f1.ApplyTopologies(new byte[] { 1 }, 1));
                Assert.IsTrue(f2.Decode(l2, l2.Length));
                Assert.IsTrue(f2.ApplyTopologies(new byte[] { 1 }, 1));

                hold.Reset();
                hold.Apply(f1);
                hold.Apply(f2);
                Assert.AreEqual(4, f2.Draws[0].HeldVertices, "LineList growth must stay held");
                Assert.AreEqual(0, hold.CarriedDraws.Count);
            }
            finally { GrowthHold.LastOnly = was; }
        }

        [Test]
        public void CarriedQuadsScalesTolerancesAcrossMultiUpdateStepsAtHighSpeed()
        {
            // Review B393: at 2x/4x speed, GrowthHold compares captures up to MostApart (4) updates apart.
            // Over a 2-update step (500 -> 502), a carried live quad can grow by ~12% (size 100 -> 112),
            // drift by ~18% (18 u on a 100 u quad), and fade by ~0.16 alpha while keeping the same RGB.
            // A 1-update step (500 -> 501) must still reject that same jump, and RGB mismatches must stay rejected.
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var colPrev = new Color(0.42f, 0.40f, 0.27f, 0.40f);
                var colNext = new Color(0.42f, 0.40f, 0.27f, 0.24f); // |da| = 0.16 > 0.12 (1-step), <= 0.24 (2-step)

                var prevPos = new Vector3[4];
                var prevCol = new Color[4];
                WriteQuad(prevPos, prevCol, 0, new Vector3(100f, 0f, 100f), 50f, colPrev); // size = 100

                var curPos = new Vector3[8];
                var curCol = new Color[8];
                WriteQuad(curPos, curCol, 0, new Vector3(10f, 0f, 10f), 20f, new Color(0.42f, 0.40f, 0.27f, 0.02f));
                WriteQuad(curPos, curCol, 1, new Vector3(118f, 0f, 100f), 56f, colNext); // size = 112 (+12%), dx = +18 (+18%)

                // 1. Over a 1-update step, +12% size / +18% move / -0.16 alpha exceeds 1-step tolerances and stays held.
                var g = new GrowthHold();
                g.Begin(500);
                Assert.AreEqual(4, g.Visible(0xD28BB800000004UL, "sand_hs", 4, prevPos, 0, prevCol));
                g.End();

                g.Begin(501);
                Assert.AreEqual(4, g.Visible(0xD28BB800000004UL, "sand_hs", 8, curPos, 0, curCol));
                Assert.IsFalse(g.LastCarried, "1-update step must keep strict 1-step tolerances");
                g.End();

                // 2. Over a 2-update step (x2), the same carried quad is released.
                g.Reset();
                g.Begin(500);
                Assert.AreEqual(4, g.Visible(0xD28BB800000004UL, "sand_hs", 4, prevPos, 0, prevCol));
                g.End();

                g.Begin(502);
                int vis2 = g.Visible(0xD28BB800000004UL, "sand_hs", 8, curPos, 0, curCol);
                Assert.IsTrue(g.LastCarried, "2-update step at 2x must release smoothly moving/growing/fading carried quad");
                Assert.AreEqual(8, vis2);
                g.End();

                // 3. Even over a 4-update step (x4), a stale green/purple RGB colour mismatch must stay held.
                var badCol = new Color[8];
                Array.Copy(curCol, badCol, 8);
                WriteQuad(curPos, badCol, 1, new Vector3(118f, 0f, 100f), 56f, new Color(0f, 1f, 0.25f, 0.24f));

                g.Reset();
                g.Begin(500);
                Assert.AreEqual(4, g.Visible(0xD28BB800000004UL, "sand_hs", 4, prevPos, 0, prevCol));
                g.End();

                g.Begin(504);
                Assert.AreEqual(4, g.Visible(0xD28BB800000004UL, "sand_hs", 8, curPos, 0, badCol));
                Assert.IsFalse(g.LastCarried, "RGB tolerance stays tight even across 4-update steps");
                g.End();
            }
            finally { GrowthHold.LastOnly = was; }
        }

        private static ushort[] MakeQuadIndices(int quads)
        {
            var idx = new ushort[quads * 6];
            for (int q = 0; q < quads; q++)
            {
                int v = q * 4, o = q * 6;
                idx[o + 0] = (ushort)(v + 0);
                idx[o + 1] = (ushort)(v + 1);
                idx[o + 2] = (ushort)(v + 2);
                idx[o + 3] = (ushort)(v + 2);
                idx[o + 4] = (ushort)(v + 1);
                idx[o + 5] = (ushort)(v + 3);
            }
            return idx;
        }

        [Test]
        public void CarriedQuadsAndEffectBlendCoexistWithZeroAllocations()
        {
            // Review B393 + B383: GrowthHold.Apply (CarriedQuads) + EffectBlend.Begin/Starts work together
            // cleanly on 56 -> 60 -> 60 carried ring-buffer cycles and on 56 -> 60 held stale growths,
            // with 0 B managed allocations per steady-state tick.
            bool was = GrowthHold.LastOnly;
            try
            {
                GrowthHold.LastOnly = false;
                var b56 = SandBatch(14, 0f, 0f, insertAtHead: false);
                var b60a = SandBatch(14, 0.7f, 0.01f, insertAtHead: true);
                var b60b = SandBatch(14, 1.4f, 0.02f, insertAtHead: true);
                var idx14 = MakeQuadIndices(14);
                var idx15 = MakeQuadIndices(15);

                byte[] w56 = MakeFrameBytes(700, 0xD28BB800000004UL, "14272_sand", b56.Pos, b56.Col, idx14);
                byte[] w60a = MakeFrameBytes(701, 0xD28BB800000004UL, "14272_sand", b60a.Pos, b60a.Col, idx15);
                byte[] w60b = MakeFrameBytes(702, 0xD28BB800000004UL, "14272_sand", b60b.Pos, b60b.Col, idx15);

                var frame = new EffectDrawView.Frame();
                var hold = new GrowthHold();
                var blend = new EffectBlend();

                // 1. 56 -> 60 carried growth: GrowthHold releases all 60 verts; EffectBlend does not smear across 56 != 60.
                Assert.IsTrue(frame.Decode(w56, w56.Length));
                hold.Apply(frame);
                blend.Begin(frame, blend: true, warp: 40f);
                blend.Starts(frame);
                Assert.AreEqual(0, frame.Draws[0].HeldVertices);

                Assert.IsTrue(frame.Decode(w60a, w60a.Length));
                hold.Apply(frame);
                blend.Begin(frame, blend: true, warp: 40f);
                blend.Starts(frame);
                Assert.AreEqual(0, frame.Draws[0].HeldVertices, "carried growth drawn whole");
                Assert.AreEqual(1, hold.CarriedDraws.Count);
                Assert.AreEqual(0, blend.Matched, "56 -> 60 vertex-count shift must not cross-slot blend");

                // 2. 60 -> 60 next update: EffectBlend matches and blends cleanly.
                Assert.IsTrue(frame.Decode(w60b, w60b.Length));
                hold.Apply(frame);
                blend.Begin(frame, blend: true, warp: 40f);
                blend.Starts(frame);
                Assert.AreEqual(0, frame.Draws[0].HeldVertices);
                Assert.AreEqual(1, blend.Matched, "steady 60 -> 60 resumes blending cleanly");

                // 3. Steady-state zero-allocation check across repeated carried cycles (56 -> 60 -> 56 -> 60).
                uint u = 800;
                // Warm dictionaries & arrays.
                for (int k = 0; k < 4; k++)
                {
                    var bytes = (k & 1) == 0 ? w56 : w60a;
                    SetFrameUpdate(bytes, ++u);
                    Assert.IsTrue(frame.Decode(bytes, bytes.Length));
                    hold.Apply(frame);
                    blend.Begin(frame, blend: true, warp: 40f);
                    blend.Starts(frame);
                }

                long allocated = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 0; k < 40; k++)
                    {
                        var bytes = (k & 1) == 0 ? w56 : w60a;
                        SetFrameUpdate(bytes, ++u);
                        frame.Decode(bytes, bytes.Length);
                        hold.Apply(frame);
                        blend.Begin(frame, blend: true, warp: 40f);
                        blend.Starts(frame);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.AreEqual(0L, allocated, "CarriedQuads + EffectBlend steady state must allocate 0 B");
            }
            finally { GrowthHold.LastOnly = was; }
        }

        private static void SetFrameUpdate(byte[] wire, uint update)
        {
            wire[8] = (byte)update;
            wire[9] = (byte)(update >> 8);
            wire[10] = (byte)(update >> 16);
            wire[11] = (byte)(update >> 24);
        }

        [Test]
        public void BuildFieldViewMatrixMatchesFfxCameraMatrixConvention()
        {
            var m = new float[16];

            // 1. Canonical camera at Unity (-269.8, +40.5, -213.6) looking along +Z with Unity up +Y.
            // Field space is (x, -y, z), so field eye = (-269.8, -40.5, -213.6), forward d = (0,0,1),
            // field up = (0,-1,0), side c = d x up = (1,0,0), screen-down e = d x c = (0,1,0).
            var eyeU = new Vector3(-269.8f, 40.5f, -213.6f);
            Assert.IsTrue(CameraMath.BuildFieldViewMatrix(eyeU, Vector3.forward, Vector3.up, m));
            Assert.AreEqual(1f, m[0], 1e-5f); Assert.AreEqual(0f, m[1], 1e-5f); Assert.AreEqual(0f, m[2], 1e-5f); Assert.AreEqual(0f, m[3], 1e-5f);
            Assert.AreEqual(0f, m[4], 1e-5f); Assert.AreEqual(1f, m[5], 1e-5f); Assert.AreEqual(0f, m[6], 1e-5f); Assert.AreEqual(0f, m[7], 1e-5f);
            Assert.AreEqual(0f, m[8], 1e-5f); Assert.AreEqual(0f, m[9], 1e-5f); Assert.AreEqual(1f, m[10], 1e-5f); Assert.AreEqual(0f, m[11], 1e-5f);
            Assert.AreEqual(269.8f, m[12], 1e-4f);
            Assert.AreEqual(40.5f, m[13], 1e-4f);
            Assert.AreEqual(213.6f, m[14], 1e-4f);
            Assert.AreEqual(1f, m[15], 1e-5f);

            // 2. Arbitrary rotated + pitched third-person camera: verify M maps field eye to (0,0,0,1),
            // M's 3x3 is proper orthogonal (det = +1), and inv(M) places eye at row 3.
            var rot = Quaternion.Euler(18f, 158f, 0f);
            var eye2 = new Vector3(-327.4f, 25.2f, -96.8f);
            Assert.IsTrue(CameraMath.BuildFieldViewMatrix(eye2, rot * Vector3.forward, rot * Vector3.up, m));

            var fieldEye = new Vector3(eye2.x, -eye2.y, eye2.z);
            float vx = fieldEye.x * m[0] + fieldEye.y * m[4] + fieldEye.z * m[8] + m[12];
            float vy = fieldEye.x * m[1] + fieldEye.y * m[5] + fieldEye.z * m[9] + m[13];
            float vz = fieldEye.x * m[2] + fieldEye.y * m[6] + fieldEye.z * m[10] + m[14];
            Assert.AreEqual(0f, vx, 1e-3f, "eye maps to view origin x");
            Assert.AreEqual(0f, vy, 1e-3f, "eye maps to view origin y");
            Assert.AreEqual(0f, vz, 1e-3f, "eye maps to view origin z");

            // Point 10 units ahead of camera in Unity space must map to (0, 0, +10) in FFX view space.
            var aheadU = eye2 + rot * Vector3.forward * 10f;
            var aheadF = new Vector3(aheadU.x, -aheadU.y, aheadU.z);
            float ax = aheadF.x * m[0] + aheadF.y * m[4] + aheadF.z * m[8] + m[12];
            float ay = aheadF.x * m[1] + aheadF.y * m[5] + aheadF.z * m[9] + m[13];
            float az = aheadF.x * m[2] + aheadF.y * m[6] + aheadF.z * m[10] + m[14];
            Assert.AreEqual(0f, ax, 1e-3f);
            Assert.AreEqual(0f, ay, 1e-3f);
            Assert.AreEqual(10f, az, 1e-3f);

            // Orthonormal right-handed 3x3 (det = +1)
            var c0 = new Vector3(m[0], m[4], m[8]);
            var c1 = new Vector3(m[1], m[5], m[9]);
            var c2 = new Vector3(m[2], m[6], m[10]);
            Assert.AreEqual(1f, Vector3.Dot(Vector3.Cross(c0, c1), c2), 1e-4f, "proper right-handed rotation");

            // 3. Reject degenerate / non-finite inputs.
            Assert.IsFalse(CameraMath.BuildFieldViewMatrix(new Vector3(float.NaN, 0, 0), Vector3.forward, Vector3.up, m));
            Assert.IsFalse(CameraMath.BuildFieldViewMatrix(Vector3.zero, Vector3.zero, Vector3.up, m));
            Assert.IsFalse(CameraMath.BuildFieldViewMatrix(Vector3.zero, Vector3.up, Vector3.up, m));
            Assert.IsFalse(CameraMath.BuildFieldViewMatrix(Vector3.zero, Vector3.forward, Vector3.up, new float[8]));
        }
    }
}
