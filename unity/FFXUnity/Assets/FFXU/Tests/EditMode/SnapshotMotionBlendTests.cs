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
    }
}
