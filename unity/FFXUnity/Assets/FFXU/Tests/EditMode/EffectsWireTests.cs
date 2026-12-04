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
    public void FrameBufferSampleDoesNotFlipWhenTheCopyOriginIsTheTop()
    {
        // Vulkan's copy reads v = 0 at the visual top (save 4, cdsp07: flipping inverted the
        // corridor). OpenGL's copy reads v = 0 at the visual bottom, so that path flips.
        // A two-row copy: row 0 is what shader v = 0 reads.
        var storedBottom = new Color(0f, 0f, 1f, 1f);
        var storedTop = new Color(1f, 0f, 0f, 1f);
        Color Sample(Vector2 uv, bool originIsBottom) => (originIsBottom ? 1f - uv.y : uv.y) < 0.5f ? storedBottom : storedTop;
        Assert.That(Sample(new Vector2(0.5f, 0.1f), false), Is.EqualTo(storedBottom), "top-origin copy: v = 0 is the stored first row");
        Assert.That(Sample(new Vector2(0.5f, 0.1f), true), Is.EqualTo(storedTop), "bottom-origin copy: flip so v = 0 is the visual top");
        string root = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources");
        string effect = File.ReadAllText(Path.Combine(root, "ClassicEffect.shader"));
        int block = effect.IndexOf("#if FFX_FRAME_BUFFER", System.StringComparison.Ordinal);
        int end = effect.IndexOf("#elif FFX_TEXTURE", System.StringComparison.Ordinal);
        AssertOpenGlOnlyFlip(effect.Substring(block, end - block), "uv.y=1-uv.y");
        string screen = File.ReadAllText(Path.Combine(root, "ClassicScreenEffects.shader"));
        int grid = screen.IndexOf("Varyings Grid(", System.StringComparison.Ordinal);
        int ripple = screen.IndexOf("float4 Ripple(", grid, System.StringComparison.Ordinal);
        AssertOpenGlOnlyFlip(screen.Substring(grid, ripple - grid), "o.uv.y=1-o.uv.y");
    }

    // The flip that inverted save 4 was `#if UNITY_UV_STARTS_AT_TOP` (Vulkan) or a flip with no gate.
    // A mention of the macro name is not enough: the flip must sit inside the OpenGL-only gate.
    static void AssertOpenGlOnlyFlip(string block, string flip)
    {
        var code = new System.Text.StringBuilder();
        foreach (var line in block.Split('\n'))
        {
            int slash = line.IndexOf("//", System.StringComparison.Ordinal);
            code.AppendLine(slash < 0 ? line : line.Substring(0, slash));
        }
        string text = code.ToString();
        const string gate = "#if !UNITY_UV_STARTS_AT_TOP";
        int at = text.IndexOf(gate, System.StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "flip only where UNITY_UV_STARTS_AT_TOP is off");
        int close = text.IndexOf("#endif", at, System.StringComparison.Ordinal);
        Assert.That(close, Is.GreaterThan(at));
        Assert.That(text.Substring(at, close - at), Does.Contain(flip));
        string outside = text.Remove(at, close + "#endif".Length - at);
        Assert.That(outside, Does.Not.Contain(flip), "a flip outside the OpenGL gate inverts Vulkan");
        Assert.That(outside, Does.Not.Contain("#if UNITY_UV_STARTS_AT_TOP"), "a reversed gate flips Vulkan");
        Assert.That(text, Does.Not.Contain("_ffx_copy_bottom_left"));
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

    // Render data kind 1 (the game's rain) holds two indices per line; grouping them in threes made grey sheets.
    [Test]
    public void LineListDrawsEmitIndexPairsAndTrianglesKeepTheirWinding()
    {
        var f = new EffectDrawView.Frame();
        for (int i = 0; i < 6; i++) { f.Positions[i] = new Vector3(i, 0, 0); f.Colours[i] = Color.white; }
        f.Positions[5] = new Vector3(1e8f, 0, 0); // invalid: the primitives naming it are dropped
        // lines (0,1), (2,2) degenerate, (3,9) out of range, (4,5) invalid vertex, (1,3), then an odd trailing index
        int[] lineIndices = { 0, 1, 2, 2, 3, 9, 4, 5, 1, 3, 4 };
        // triangles (0,1,2), (0,0,1) degenerate, then a trailing partial pair
        int[] triangleIndices = { 0, 1, 2, 0, 0, 1, 3, 4 };
        lineIndices.CopyTo(f.Indices, 0);
        triangleIndices.CopyTo(f.Indices, lineIndices.Length);
        var lines = new EffectDrawView.Draw { LineList = true, First = 0, Vertices = 6, IndexFirst = 0, IndexCount = lineIndices.Length };
        var triangles = new EffectDrawView.Draw { First = 0, Vertices = 6, IndexFirst = lineIndices.Length, IndexCount = triangleIndices.Length };
        var output = new int[32];

        int used = EffectDrawView.AppendPrimitives(f, lines, output, 0);
        Assert.That(Slice(output, 0, used), Is.EqualTo(new[] { 0, 1, 1, 3 }), "one index pair per valid line");
        int end = EffectDrawView.AppendPrimitives(f, triangles, output, used);
        Assert.That(Slice(output, used, end), Is.EqualTo(new[] { 0, 2, 1 }), "a triangle per three indices, winding reversed");

        var offset = new EffectDrawView.Draw { LineList = true, First = 2, Vertices = 2, IndexFirst = 0, IndexCount = 2 };
        Assert.That(EffectDrawView.AppendPrimitives(f, offset, output, 0), Is.EqualTo(2));
        Assert.That(Slice(output, 0, 2), Is.EqualTo(new[] { 2, 3 }), "indices are local to the draw's first vertex");
    }

    private static int[] Slice(int[] array, int from, int to)
    {
        var part = new int[to - from];
        System.Array.Copy(array, from, part, 0, part.Length);
        return part;
    }
}
