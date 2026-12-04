using System.IO;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class EffectsWireTests
{
    [TestCase(0, 0f, 1f, 10f / 127f, 20)] // Save 9's white mix filter, not a ~79/255 lift.
    [TestCase(0, 0.5f, 0f, 0.5f, 64)] // Halfway through a black fade.
    [TestCase(1, 0.5f, 1f, 0.25f, 191)]
    [TestCase(2, 0.5f, 1f, 0.25f, 64)]
    public void ScreenOverlayBlendsInGamma(int pass, float background, float source, float alpha, int expected)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
            Assert.Ignore("Screen overlay shader test requires a graphics device with a float render target.");
        var mat = new Material(Resources.Load<Shader>("ClassicScreenEffects"));
        var target = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var input = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        var pixel = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        var saved = RenderTexture.active;
        var copyId = Shader.PropertyToID("_ffx_effect_copy");
        var savedCopy = Shader.GetGlobalTexture(copyId);
        var colourId = Shader.PropertyToID("_ffx_overlay_colour");
        var savedColour = Shader.GetGlobalVector(colourId);
        try
        {
            float linear = Mathf.GammaToLinearSpace(background);
            var scene = new Color(linear, linear, linear, 1);
            input.SetPixel(0, 0, scene);
            input.Apply();
            RenderTexture.active = target;
            GL.Clear(false, true, scene);
            Shader.SetGlobalTexture(copyId, input);
            Shader.SetGlobalVector(colourId, new Vector4(source, source, source, alpha));
            Assert.That(mat.SetPass(pass), Is.True);
            Graphics.DrawProceduralNow(MeshTopology.Triangles, 3);
            pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            Assert.That(Mathf.LinearToGammaSpace(pixel.GetPixel(0, 0).r) * 255f, Is.EqualTo(expected).Within(1));
        }
        finally
        {
            Shader.SetGlobalVector(colourId, savedColour);
            Shader.SetGlobalTexture(copyId, savedCopy);
            RenderTexture.active = saved;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(pixel);
            Object.DestroyImmediate(input);
            Object.DestroyImmediate(mat);
        }
    }

    [Test]
    public void FxdrGlowOrderDoesNotLeakAcrossFrames()
    {
        var bytes = new byte[40]; // Header and empty distortion record, FXDR v5.
        bytes[0] = (byte)'F'; bytes[1] = (byte)'X'; bytes[2] = (byte)'D'; bytes[3] = (byte)'R';
        bytes[4] = 5;
        bytes[6] = 1;
        var frame = new EffectDrawView.Frame();
        Assert.That(frame.Decode(bytes, bytes.Length), Is.True);
        Assert.That(frame.GlowAfterMain, Is.True);
        bytes[6] = 0;
        Assert.That(frame.Decode(bytes, bytes.Length), Is.True);
        Assert.That(frame.GlowAfterMain, Is.False);
        bytes[6] = 1;
        Assert.That(frame.Decode(bytes, 25), Is.False);
        Assert.That(frame.GlowAfterMain, Is.False);
    }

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
        Assert.That(d.LineList, Is.False, "legacy captures keep triangle topology");
        Assert.That(f.ApplyTopologies(new byte[] { 1, 0 }, 1), Is.True);
        Assert.That(f.Draws[0].LineList, Is.True);
        Assert.That(f.ApplyTopologies(new byte[] { 0 }, 0), Is.False, "metadata must cover every draw");
        Assert.That(f.Decode(bytes, bytes.Length), Is.True);
        Assert.That(f.Draws[0].LineList, Is.False, "topology must not leak across captures");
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
