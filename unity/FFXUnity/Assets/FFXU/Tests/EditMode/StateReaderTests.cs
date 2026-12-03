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
