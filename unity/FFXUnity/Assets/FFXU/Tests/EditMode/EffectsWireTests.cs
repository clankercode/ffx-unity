using System.IO;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class EffectsWireTests
{
    [Test]
    public void FxdrReadsDrawsAndRejectsTruncatedKeptBuffer()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(0x52445846u); w.Write((ushort)5); w.Write((ushort)0);
        w.Write(73u); w.Write(0u); w.Write(0u); w.Write(1u);
        w.Write(0u); w.Write(0x1234567887654321ul); w.Write(0u); w.Write(0x848u);
        w.Write(0u); w.Write((byte)1); w.Write((byte)1);
        w.Write(new byte[] {1, 2, 2, 3, 2, 6, 1, 15});
        w.Write((byte)0); w.Write(new byte[48]); w.Write((ushort)3); w.Write(new byte[] {97,98,99});
        w.Write(1u); w.Write(1u);
        w.Write(5f); w.Write(6f); w.Write(7f); w.Write(new byte[24]); w.Write((ushort)0);
        w.Write(0u); w.Write(0f); w.Write(0u); w.Write(0u);
        var bytes = stream.ToArray();
        var f = new EffectDrawView.Frame();
        Assert.That(f.Decode(bytes, bytes.Length), Is.True);
        Assert.That(f.Update, Is.EqualTo(73));
        var d = f.Draws[0];
        Assert.That(d.Key, Is.EqualTo(0x1234567887654321ul));
        Assert.That(d.Texture, Is.EqualTo("abc"));
        Assert.That(f.Positions[0], Is.EqualTo(new Vector3(-5, 6, 7)));
        var look = EffectDrawView.LookOf(d, f.Blends);
        Assert.That(look.Test, Is.EqualTo(CompareFunction.Always));
        Assert.That(look.Write, Is.True);
        Assert.That(look.Op, Is.EqualTo(BlendOp.ReverseSubtract));
        Assert.That(look.Src, Is.EqualTo(BlendMode.One));
        Assert.That(f.Decode(bytes, bytes.Length - 17), Is.False);
        Assert.That(f.Draws, Is.Empty);
    }

    [Test]
    public void ClthIndexesWorldPositionsAndWeightsNotLocalVertices()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(0x48544c43u); w.Write(1u); w.Write(42u); w.Write(1u);
        w.Write((short)2); w.Write(new byte[4]); w.Write((ushort)1);
        w.Write((ushort)4); w.Write((ushort)0); w.Write((ushort)8); w.Write((ushort)10);
        w.Write(0u); w.Write(1u); w.Write(new byte[80]);
        w.Write(5f); w.Write(6f); w.Write(7f); w.Write(0.25f);
        var frame = new ClothView.Frame { Bytes = stream.ToArray() };
        Assert.That(frame.Index(frame.Bytes.Length), Is.True);
        var segment = frame.Segments[0];
        Assert.That((segment.Actor, segment.Instance, segment.Model, segment.Piece), Is.EqualTo((2,4,8,10)));
        Assert.That(frame.Position(segment, 0), Is.EqualTo(new Vector3(-5,6,7)));
        Assert.That(frame.Weight(segment, 0), Is.EqualTo(0.25f));
        Assert.That(frame.Index(frame.Bytes.Length - 1), Is.False);
        Assert.That(frame.Segments, Is.Empty);
    }
}
