// FFXU (lane B157, anim-snapshot): C# decoder round-trip and diagnostic tests for API 14 actor motion blend fields.
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class SnapshotMotionBlendTests
    {
        private sealed class ByteWriter
        {
            private readonly List<byte> _buf = new List<byte>();

            public byte[] ToArray() => _buf.ToArray();

            public void U8(byte v) => _buf.Add(v);
            public void Bool(bool v) => _buf.Add(v ? (byte)1 : (byte)0);

            public void U16(ushort v)
            {
                Span<byte> b = stackalloc byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(b, v);
                for (int i = 0; i < 2; i++) _buf.Add(b[i]);
            }

            public void I16(short v)
            {
                Span<byte> b = stackalloc byte[2];
                BinaryPrimitives.WriteInt16LittleEndian(b, v);
                for (int i = 0; i < 2; i++) _buf.Add(b[i]);
            }

            public void U32(uint v)
            {
                Span<byte> b = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(b, v);
                for (int i = 0; i < 4; i++) _buf.Add(b[i]);
            }

            public void F32(float v) => U32((uint)BitConverter.SingleToInt32Bits(v));

            public void Str(string s)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(s);
                U16((ushort)utf8.Length);
                _buf.AddRange(utf8);
            }

            public void Vec3(float x, float y, float z) { F32(x); F32(y); F32(z); }

            public void Zeros(int count)
            {
                for (int i = 0; i < count; i++) _buf.Add(0);
            }
        }

        private static byte[] EncodeActor(
            ushort slot,
            ushort id,
            string model,
            uint motion,
            float motionFrame,
            float motionSpeed,
            ushort motionHokan,
            ushort motionNextHokan,
            ushort motionHokanLeft,
            float motionStart,
            float motionEnd,
            float motionLength,
            short motionLoopsLeft,
            ushort motionLoop)
        {
            var w = new ByteWriter();
            w.U16(slot);
            w.U16(id);
            w.U8((byte)(id >> 12));
            w.Str(model);
            w.Vec3(1f, 2f, 3f); // position
            w.F32(0.5f);        // yaw
            w.Vec3(1f, 1f, 1f); // scale
            w.U8(0);            // hidden
            w.F32(1f);          // alpha
            w.U32(motion);
            w.F32(motionFrame);
            w.F32(motionSpeed);
            w.I16(-1);          // parent
            w.U16(0);           // parent_bone
            w.Bool(true);       // player
            w.Zeros(16 * 4);    // world (mat4)
            w.U16(0);           // bones count
            w.Bool(true);       // drawn
            w.U32(0x10);        // flags
            w.U32(0x20);        // flags2
            w.U16(0);           // models count
            w.U16(motionHokan);
            w.U16(motionNextHokan);
            w.U16(motionHokanLeft);
            w.F32(motionStart);
            w.F32(motionEnd);
            w.F32(motionLength);
            w.I16(motionLoopsLeft);
            w.U16(motionLoop);
            return w.ToArray();
        }

        [Test]
        public void StateApiVersionIs14AndRejectsApi13()
        {
            Assert.AreEqual(14u, StateApi.Version);
            var oldHeader = new byte[] { 0x46, 0x46, 0x58, 0x53, 13, 0, 0, 0 };
            var ex = Assert.Throws<FormatException>(() => StateApi.Decode(oldHeader));
            Assert.That(ex!.Message, Does.Contain("13"));
            Assert.That(ex.Message, Does.Contain("14"));
        }

        [Test]
        public void ActorDecoderReadsMotionBlendClipRangeAndLoopFields()
        {
            float endValue = 30f - (1f / 256f);
            byte[] bytes = EncodeActor(
                slot: 3,
                id: 0x0001,
                model: "c001",
                motion: 0x00011040u,
                motionFrame: 12.25f,
                motionSpeed: 1.5f,
                motionHokan: 4,
                motionNextHokan: 8,
                motionHokanLeft: 3,
                motionStart: 2f,
                motionEnd: endValue,
                motionLength: 28f,
                motionLoopsLeft: 2,
                motionLoop: 0xffff);

            var reader = new StateReader(bytes);
            Actor a = Actor.Read(ref reader);
            Assert.AreEqual(3, a.Slot);
            Assert.AreEqual("c001", a.Model);
            Assert.AreEqual(0x00011040u, a.Motion);
            Assert.That(a.MotionFrame, Is.EqualTo(12.25f).Within(1e-6f));
            Assert.That(a.MotionSpeed, Is.EqualTo(1.5f).Within(1e-6f));
            Assert.AreEqual(4, a.MotionHokan);
            Assert.AreEqual(8, a.MotionNextHokan);
            Assert.AreEqual(3, a.MotionHokanLeft);
            Assert.That(a.MotionStart, Is.EqualTo(2f).Within(1e-6f));
            Assert.That(a.MotionEnd, Is.EqualTo(endValue).Within(1e-6f));
            Assert.That(a.MotionLength, Is.EqualTo(28f).Within(1e-6f));
            Assert.AreEqual(2, a.MotionLoopsLeft);
            Assert.AreEqual(0xffff, a.MotionLoop);

            // Reuse-into path overwrites every new field without leaving stale values.
            byte[] nextBytes = EncodeActor(
                slot: 3,
                id: 0x0001,
                model: "c001",
                motion: 0x00011041u,
                motionFrame: 0f,
                motionSpeed: 1f,
                motionHokan: 0,
                motionNextHokan: 1,
                motionHokanLeft: 0,
                motionStart: 0f,
                motionEnd: -1f / 256f,
                motionLength: 0f,
                motionLoopsLeft: -1,
                motionLoop: 5);

            var reader2 = new StateReader(nextBytes);
            Actor reused = Actor.Read(ref reader2, a);
            Assert.AreSame(a, reused);
            Assert.AreEqual(0, reused.MotionHokan);
            Assert.AreEqual(1, reused.MotionNextHokan);
            Assert.AreEqual(0, reused.MotionHokanLeft);
            Assert.That(reused.MotionStart, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(reused.MotionEnd, Is.EqualTo(-1f / 256f).Within(1e-6f));
            Assert.That(reused.MotionLength, Is.EqualTo(0f).Within(1e-6f));
            Assert.AreEqual(-1, reused.MotionLoopsLeft);
            Assert.AreEqual(5, reused.MotionLoop);
        }

        [Test]
        public void ClipRangeHelperValidatesAndFormatsMotionBlendFields()
        {
            var valid = new Actor
            {
                Slot = 0,
                Model = "c001",
                Motion = 0x00011040u,
                MotionFrame = 10.5f,
                MotionSpeed = 1f,
                MotionHokan = 4,
                MotionNextHokan = 0,
                MotionHokanLeft = 2,
                MotionStart = 0f,
                MotionEnd = 40f - (1f / 256f),
                MotionLength = 40f,
                MotionLoopsLeft = 0,
                MotionLoop = 0xffff,
            };
            Assert.IsTrue(MotionBlendSelfTest.ClipRangeMatches(valid, out string okDetail), okDetail);
            string line = MotionBlendSelfTest.FormatActor("leader", 123, "walk", valid);
            Assert.That(line, Does.Contain("hokan=4"));
            Assert.That(line, Does.Contain("left=2"));
            Assert.That(line, Does.Contain("len=40.00"));
            Assert.That(line, Does.Contain("loops_left=0"));

            var badLength = new Actor
            {
                MotionFrame = 5f,
                MotionStart = 0f,
                MotionEnd = 20f - (1f / 256f),
                MotionLength = 30f,
            };
            Assert.IsFalse(MotionBlendSelfTest.ClipRangeMatches(badLength, out string mismatch));
            Assert.That(mismatch, Does.Contain("length mismatch"));
        }
        // ---- review (B157): the blend countdown's meaning, checked the way SG_UpdateMotion runs it ----

        private const uint Done = MotionBlendSelfTest.BlendDoneFlag;

        private static Actor Sample(uint motion, ushort hokan, ushort left, bool done, float frame,
            float start = 0f, float length = 28f, short loops = 0)
        {
            return new Actor
            {
                Motion = motion,
                MotionFrame = frame,
                MotionSpeed = 1f,
                MotionHokan = hokan,
                MotionHokanLeft = left,
                Flags = done ? Done : 0u,
                MotionStart = start,
                MotionLength = length,
                MotionEnd = start + length - 1f / 256f,
                MotionLoopsLeft = loops,
                MotionLoop = 0xffff,
            };
        }

        [Test]
        public void BlendStepsAndWeightFollowTheGame()
        {
            // hokan 4: Ch_SetMotionSeq loads 4, the same update steps (1/4) and leaves 3; the done bit comes with the 1/1 step.
            var a3 = Sample(1, 4, 3, false, 1f);
            var a1 = Sample(1, 4, 1, false, 3f);
            var a1Done = Sample(1, 4, 1, true, 4f);
            Assert.AreEqual(3, MotionBlendSelfTest.StepsLeft(a3));
            Assert.AreEqual(1, MotionBlendSelfTest.StepsLeft(a1), "left=1 without the done bit is one step short");
            Assert.AreEqual(0, MotionBlendSelfTest.StepsLeft(a1Done));
            Assert.That(MotionBlendSelfTest.BlendWeight(a3), Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(MotionBlendSelfTest.BlendWeight(a1), Is.EqualTo(0.75f).Within(1e-6f));
            Assert.That(MotionBlendSelfTest.BlendWeight(a1Done), Is.EqualTo(1f).Within(1e-6f));
            // hokan 0 is loaded as 1: done on the first update.
            Assert.That(MotionBlendSelfTest.BlendWeight(Sample(1, 0, 1, true, 1f)), Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void TrackerAcceptsTheGamesCountdownAndDoneBit()
        {
            var t = new MotionBlendSelfTest.BlendTracker("leader");
            // stand (done), then walk with hokan 4: 3, 2, 1, then 1 + done bit.
            t.Record(10, Sample(0x11040, 4, 1, true, 20f, 0f, 40f));
            t.Record(11, Sample(0x11094, 4, 3, false, 1f));
            t.Record(12, Sample(0x11094, 4, 2, false, 2f));
            t.Record(13, Sample(0x11094, 4, 1, false, 3f));
            t.Record(14, Sample(0x11094, 4, 1, true, 4f));
            t.Record(15, Sample(0x11094, 4, 1, true, 5f));
            Assert.IsNull(t.Failure, t.Failure);
            Assert.AreEqual(1, t.BlendsChecked);
            Assert.AreEqual(1, t.BlendsCompleted);
            Assert.AreEqual(3, t.CountdownSteps);
        }

        [Test]
        public void TrackerFailsWhenOneIsTakenAsDone()
        {
            // What a reader that treats left=1 as "finished" would produce: the done bit already set at the first 1.
            var t = new MotionBlendSelfTest.BlendTracker("leader");
            t.Record(10, Sample(0x11040, 4, 1, true, 20f, 0f, 40f));
            t.Record(11, Sample(0x11094, 4, 3, false, 1f));
            t.Record(12, Sample(0x11094, 4, 2, false, 2f));
            t.Record(13, Sample(0x11094, 4, 1, true, 3f));
            Assert.IsNotNull(t.Failure);
            Assert.That(t.Failure, Does.Contain("one step per applied update"));
        }

        [Test]
        public void TrackerFailsOnAWrongFirstCountAndASkippedStep()
        {
            var wrongStart = new MotionBlendSelfTest.BlendTracker("leader");
            wrongStart.Record(10, Sample(0x11040, 4, 1, true, 20f, 0f, 40f));
            wrongStart.Record(11, Sample(0x11094, 4, 4, false, 1f));
            Assert.That(wrongStart.Failure, Does.Contain("expected hokan-1=3"));

            var skipped = new MotionBlendSelfTest.BlendTracker("leader");
            skipped.Record(10, Sample(0x11040, 4, 1, true, 20f, 0f, 40f));
            skipped.Record(11, Sample(0x11094, 4, 3, false, 1f));
            skipped.Record(12, Sample(0x11094, 4, 1, false, 2f));
            Assert.That(skipped.Failure, Does.Contain("one step per applied update"));
        }

        [Test]
        public void TrackerCountsAppliedUpdatesFromTheFrame()
        {
            // test-box (2026-12-08): updates 113 and 115-116 were not sampled mid-blend and after it.
            var t = new MotionBlendSelfTest.BlendTracker("leader");
            t.Record(110, Sample(0x11093, 4, 1, true, 10f, 0f, 24f));
            t.Record(111, Sample(0x11040, 4, 3, false, 1f, 0f, 40f));
            t.Record(112, Sample(0x11040, 4, 2, false, 2f, 0f, 40f));
            t.Record(114, Sample(0x11040, 4, 1, true, 4f, 0f, 40f));
            t.Record(117, Sample(0x11040, 4, 1, true, 7f, 0f, 40f));
            t.Record(118, Sample(0x11040, 4, 1, true, 8f, 0f, 40f));
            Assert.IsNull(t.Failure, t.Failure);
            Assert.AreEqual(1, t.BlendsCompleted);

            // test-box at 15 fps: one snapshot update held two motion steps (frame 1 -> 3, left 3 -> 1).
            var two = new MotionBlendSelfTest.BlendTracker("leader");
            two.Record(133, Sample(0x11094, 4, 3, false, 1f, 0f, 28f));
            two.Record(134, Sample(0x11040, 4, 3, false, 1f, 0f, 40f));
            two.Record(135, Sample(0x11040, 4, 1, false, 3f, 0f, 40f));
            two.Record(137, Sample(0x11040, 4, 1, true, 6f, 0f, 40f));
            Assert.IsNull(two.Failure, two.Failure);
            Assert.AreEqual(1, two.BlendsCompleted);

            // A change first seen two applied updates in reads hokan-2.
            var late = new MotionBlendSelfTest.BlendTracker("leader");
            late.Record(1, Sample(0x11093, 4, 1, true, 10f, 0f, 24f));
            late.Record(2, Sample(0x11040, 4, 2, false, 2f, 0f, 40f));
            Assert.IsNull(late.Failure, late.Failure);
            Assert.AreEqual(1, late.BlendsChecked);
            // local-box: a script set a hokan-1 motion after the frame step, before the blend step (frame 0, done).
            var afterStep = new MotionBlendSelfTest.BlendTracker("leader");
            afterStep.Record(91, Sample(0x11093, 4, 1, true, 10f, 0f, 24f));
            afterStep.Record(92, Sample(0x11040, 1, 1, true, 0f, 0f, 40f));
            afterStep.Record(93, Sample(0x11040, 1, 1, true, 1f, 0f, 40f));
            Assert.IsNull(afterStep.Failure, afterStep.Failure);

            // A steady clip passing frame 3 (hokan 4) is not a restart.
            var steady = new MotionBlendSelfTest.BlendTracker("leader");
            steady.Record(1, Sample(0x11040, 4, 1, true, 2f, 0f, 40f));
            steady.Record(2, Sample(0x11040, 4, 1, true, 3f, 0f, 40f));
            Assert.AreEqual(0, steady.BlendsChecked);

            var lateBad = new MotionBlendSelfTest.BlendTracker("leader");
            lateBad.Record(1, Sample(0x11093, 4, 1, true, 10f, 0f, 24f));
            lateBad.Record(2, Sample(0x11040, 4, 1, true, 2f, 0f, 40f));
            Assert.That(lateBad.Failure, Does.Contain("expected hokan-2=2"));
            var tooFar = new MotionBlendSelfTest.BlendTracker("leader");
            tooFar.Record(1, Sample(0x11093, 4, 1, true, 10f, 0f, 24f));
            tooFar.Record(2, Sample(0x11040, 4, 1, false, 1f, 0f, 40f));
            Assert.That(tooFar.Failure, Does.Contain("expected hokan-1=3"));

            var bad = new MotionBlendSelfTest.BlendTracker("leader");
            bad.Record(110, Sample(0x11093, 4, 1, true, 10f, 0f, 24f));
            bad.Record(111, Sample(0x11040, 4, 3, false, 1f, 0f, 40f));
            bad.Record(113, Sample(0x11040, 4, 1, true, 3f, 0f, 40f));
            Assert.That(bad.Failure, Does.Contain("over 2 applied updates"));
        }

        [Test]
        public void TrackerAllowsHeldUpdatesAndChecksLoops()
        {
            var t = new MotionBlendSelfTest.BlendTracker("npc");
            // Mid-blend hold (no motion step this update), then on.
            t.Record(1, Sample(7, 4, 1, true, 5f, 0f, 60f, 2));
            t.Record(2, Sample(8, 4, 3, false, 1f, 0f, 60f, 2));
            t.Record(3, Sample(8, 4, 3, false, 1f, 0f, 60f, 2));
            t.Record(4, Sample(8, 4, 2, false, 2f, 0f, 60f, 2));
            t.Record(5, Sample(8, 4, 1, false, 3f, 0f, 60f, 2));
            t.Record(6, Sample(8, 4, 1, true, 4f, 0f, 60f, 2));
            // A wrap takes one loop off; the last loop parks on the end.
            t.Record(7, Sample(8, 4, 1, true, 59f, 0f, 60f, 2));
            t.Record(8, Sample(8, 4, 1, true, 0f, 0f, 60f, 1));
            t.Record(9, Sample(8, 4, 1, true, 59f, 0f, 60f, 1));
            t.Record(10, Sample(8, 4, 1, true, 59f, 0f, 60f, 1));
            Assert.IsNull(t.Failure, t.Failure);
            Assert.AreEqual(1, t.LoopWraps);

            var bad = new MotionBlendSelfTest.BlendTracker("npc");
            bad.Record(1, Sample(8, 4, 1, true, 58f, 0f, 60f, 1));
            bad.Record(2, Sample(8, 4, 1, true, 1f, 0f, 60f, 1));
            Assert.That(bad.Failure, Does.Contain("last loop"));
        }

        [Test]
        public void VerdictNeedsACompletedBlend()
        {
            var leader = new MotionBlendSelfTest.BlendTracker("leader");
            var npc = new MotionBlendSelfTest.BlendTracker("npc");
            leader.Record(10, Sample(0x11040, 4, 1, true, 20f, 0f, 40f));
            leader.Record(11, Sample(0x11094, 4, 3, false, 1f));
            npc.Record(10, Sample(7, 4, 1, true, 5f, 0f, 60f, 1));
            Assert.That(MotionBlendSelfTest.Verdict(leader, npc), Does.Contain("done bit"));
            leader.Record(12, Sample(0x11094, 4, 2, false, 2f));
            leader.Record(13, Sample(0x11094, 4, 1, false, 3f));
            leader.Record(14, Sample(0x11094, 4, 1, true, 4f));
            Assert.IsNull(MotionBlendSelfTest.Verdict(leader, npc));
        }
    }
}
