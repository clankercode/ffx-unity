using System;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class StateReaderTests
    {
        [Test]
        public void DecodesLittleEndianNumbersAndUtf8()
        {
            var reader = new StateReader(new byte[] { 0x34, 0x12, 0, 0, 0x80, 0x3f, 2, 0, 0xc3, 0xa9 });
            Assert.AreEqual(0x1234, reader.U16());
            Assert.AreEqual(1f, reader.F32());
            Assert.AreEqual("é", reader.Str());
        }

        [Test]
        public void BulkFloatsVec3AndF64MatchLittleEndian()
        {
            var expected = new float[] { -3.5f, 0f, 1.25f, 42.75f, float.Epsilon, -1e6f };
            double expectedDouble = 123456.7890123;
            var expectedVec = new Vector3(1.5f, -2.25f, 9.75f);
            var bytes = new byte[expected.Length * 4 + 8 + 12];
            Buffer.BlockCopy(expected, 0, bytes, 0, expected.Length * 4);
            Buffer.BlockCopy(BitConverter.GetBytes(expectedDouble), 0, bytes, expected.Length * 4, 8);
            Buffer.BlockCopy(new float[] { expectedVec.x, expectedVec.y, expectedVec.z }, 0, bytes, expected.Length * 4 + 8, 12);

            var reader = new StateReader(bytes);
            var reuse = new float[expected.Length];
            var got = reader.Floats(reuse, expected.Length);
            Assert.AreSame(reuse, got);
            Assert.AreEqual(expected, got);
            Assert.AreEqual(expectedDouble, reader.F64());
            Assert.AreEqual(expectedVec, reader.Vec3());

            // Empty read succeeds without consuming bytes; truncated/huge read throws FormatException before allocating.
            Assert.AreEqual(0, reader.Floats(null, 0).Length);
            Assert.Throws<FormatException>(() =>
            {
                var shortReader = new StateReader(new byte[7]);
                shortReader.Floats(null, 2);
            });
            Assert.Throws<FormatException>(() =>
            {
                var hugeReader = new StateReader(new byte[8]);
                hugeReader.Floats(null, int.MaxValue / 2);
            });
            Assert.Throws<FormatException>(() =>
            {
                var negReader = new StateReader(new byte[8]);
                negReader.Floats(null, -1);
            });
        }

        [Test]
        public void RejectsTruncatedPacket() => Assert.Throws<FormatException>(
            () => StateApi.Decode(new byte[] { 0x46, 0x46, 0x58, 0x53, (byte)StateApi.Version, 0, 0, 0 }));

        [Test]
        public void ActorWarpDisablesInterpolation()
        {
            var view = new GameStateView();
            var a = new Actor { Id = 1, World = IdentityAt(0) };
            var b = new Actor { Id = 1, World = IdentityAt(50) };
            Assert.IsTrue(view.Interpolates(a, b));
            b.World[12] = 51;
            Assert.IsFalse(view.Interpolates(a, b));
        }

        [Test]
        public void FieldPointNegatesOnlyYInUnitySpace() =>
            Assert.AreEqual(new Vector3(2, -3, 4), GameStateView.FieldPoint(new Vector3(2, 3, 4)));

        private static float[] IdentityAt(float x) => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, 0, 0, 1 };
    }
}
