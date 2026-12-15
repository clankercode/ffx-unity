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
    public void DistortionGridFlipsOnOpenGlAndFrameBufferFlipsOnTopOriginApis()
    {
        // Vulkan's copy reads v = 0 at the visual top; OpenGL's copy reads v = 0 at the visual bottom.
        // The distortion grid's captured UVs are y-down (ffx-host applies 1 - v), so ClassicScreenEffects
        // flips only on OpenGL (#if !UNITY_UV_STARTS_AT_TOP) — save 4, cdsp07.
        // FrameBuffer (DTT) draws' captured UVs from KeDttSpr/KeDttMdl are y-up (v = 0 at bottom of the
        // game's 16:9 frame), so ClassicEffect flips only on top-origin APIs (#if UNITY_UV_STARTS_AT_TOP)
        // and anchors the distortion delta around GetNormalizedScreenSpaceUV.
        string root = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources");
        string screen = File.ReadAllText(Path.Combine(root, "ClassicScreenEffects.shader"));
        int grid = screen.IndexOf("Varyings Grid(", System.StringComparison.Ordinal);
        int ripple = screen.IndexOf("float4 Ripple(", grid, System.StringComparison.Ordinal);
        AssertOpenGlOnlyFlip(screen.Substring(grid, ripple - grid), "o.uv.y=1-o.uv.y");

        string effect = File.ReadAllText(Path.Combine(root, "ClassicEffect.shader"));
        int block = effect.IndexOf("#if FFX_FRAME_BUFFER", System.StringComparison.Ordinal);
        int end = effect.IndexOf("#elif FFX_TEXTURE", System.StringComparison.Ordinal);
        string fbBlock = StripComments(effect.Substring(block, end - block));
        Assert.That(fbBlock, Does.Contain("GetNormalizedScreenSpaceUV(i.p)"));
        Assert.That(fbBlock, Does.Contain("_ffx_fb_params"));
        Assert.That(fbBlock, Does.Contain("_ffx_fb_texel"));
        Assert.That(fbBlock, Does.Contain("copyBottomLeft"));
        Assert.That(fbBlock, Does.Contain("deltaUp.y*scale.y*vSign"));
        Assert.That(fbBlock, Does.Contain("uv.y=1-uv.y"));
        Assert.That(fbBlock, Does.Not.Contain("#if UNITY_UV_STARTS_AT_TOP"), "FrameBuffer V orientation follows bound copy TextureUVOrigin, not UNITY_UV_STARTS_AT_TOP");
        Assert.That(fbBlock, Does.Not.Contain("#if !UNITY_UV_STARTS_AT_TOP"), "y-up FrameBuffer UVs must not invert OpenGL");

        // Copy and ScreenPass.Overlay must resolve MSAA so TEXTURE2D_X reads cleanly under MSAA 2x/4x.
        string passes = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Effects/EffectRenderPasses.cs"));
        int copyStart = passes.IndexOf("private static TextureHandle Copy(", System.StringComparison.Ordinal);
        int copyEnd = passes.IndexOf("return copy;", copyStart, System.StringComparison.Ordinal);
        string copyBlock = passes.Substring(copyStart, copyEnd - copyStart);
        Assert.That(copyBlock, Does.Contain("MSAASamples.None"));
        Assert.That(copyBlock, Does.Contain("bindTextureMS = false"));

        int overlayStart = passes.IndexOf("private TextureHandle Overlay(", System.StringComparison.Ordinal);
        int overlayEnd = passes.IndexOf("return target;", overlayStart, System.StringComparison.Ordinal);
        string overlayBlock = passes.Substring(overlayStart, overlayEnd - overlayStart);
        Assert.That(overlayBlock, Does.Contain("MSAASamples.None"));
        Assert.That(overlayBlock, Does.Contain("bindTextureMS = false"));
    }

    [Test]
    public void FrameBufferShaderUsesCopyOriginAndDirectYDownForModelReflections()
    {
        // Lane B383 (owner reports 1604/1605/1606):
        // 1) RenderGraph intermediate color textures on Vulkan (and OpenGL) have TextureUVOrigin.BottomLeft
        //    (v = 1 at visual top, v = 0 at visual bottom). Binding GetTextureUVOrigin(copy) == BottomLeft into
        //    _ffx_fb_params.w avoids the broken UNITY_UV_STARTS_AT_TOP inversion on Vulkan intermediate RTs.
        // 2) Model-segment FrameBuffer reflections (h4_m8 0xd00/0x1a00, e.g. Shiva's ice shards _Form == 0,
        //    flags 0x208) carry direct y-down authored UVs (v = 0 top, v = 0.811 bottom), not y-up KeDttSpr
        //    deltas (_Form == 11). Anchoring them as y-up deltas drew Shiva's face upside down on OpenGL and
        //    clamped/squished 2.8x on Vulkan.
        string passes = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Effects/EffectRenderPasses.cs"));
        int geomStart = passes.IndexOf("private sealed class GeometryPass", System.StringComparison.Ordinal);
        int geomEnd = passes.IndexOf("private sealed class CopyDepthData", geomStart, System.StringComparison.Ordinal);
        string geomBlock = passes.Substring(geomStart, geomEnd - geomStart);
        Assert.That(geomBlock, Does.Contain("GetTextureUVOrigin("),
            "GeometryPass must query RenderGraph GetTextureUVOrigin(copy) instead of assuming UNITY_UV_STARTS_AT_TOP means TopLeft");

        string effect = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicEffect.shader"));
        int block = effect.IndexOf("#if FFX_FRAME_BUFFER", System.StringComparison.Ordinal);
        int end = effect.IndexOf("#elif FFX_TEXTURE", System.StringComparison.Ordinal);
        string fbBlock = StripComments(effect.Substring(block, end - block));
        Assert.That(fbBlock, Does.Contain("_Form==11"),
            "anchored y-up DTT delta mapping must apply only to VSP_DTT_SPECIAL (_Form == 11), not model reflections");
        Assert.That(fbBlock, Does.Contain("_ffx_fb_params.w"),
            "FrameBuffer V orientation must follow the bound copy TextureUVOrigin (_ffx_fb_params.w)");
        Assert.That(fbBlock, Does.Not.Contain("#if UNITY_UV_STARTS_AT_TOP"),
            "FrameBuffer V orientation must not hardcode UNITY_UV_STARTS_AT_TOP (wrong for Vulkan intermediate RTs)");
    }

    [Test]
    public void FrameBufferTopLeftCopyFlipsNormalizedScreenSpaceUv()
    {
        // Lane B383 review: URP's GetNormalizedScreenSpaceUV(i.p) always outputs BottomLeft coordinates
        // (v = 1 visual top, v = 0 visual bottom) via TransformNormalizedScreenUV/_ScaleBiasRt, even when
        // rendering to a TopLeft target. When _ffx_fb_params.w indicates a TopLeft copy (!copyBottomLeft),
        // Form 11's screenUv base and Form 5's flat-ground scene copy UV must flip V to match the copy's origin.
        string effect = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicEffect.shader"));
        int fbStart = effect.IndexOf("#if FFX_FRAME_BUFFER", System.StringComparison.Ordinal);
        int fbEnd = effect.IndexOf("#elif FFX_TEXTURE", System.StringComparison.Ordinal);
        string fbBlock = StripComments(effect.Substring(fbStart, fbEnd - fbStart));
        Assert.That(fbBlock, Does.Contain("if (!copyBottomLeft) screenUv.y=1-screenUv.y;"),
            "Form 11 must convert BottomLeft GetNormalizedScreenSpaceUV to TopLeft when !copyBottomLeft");

        int form5Start = effect.IndexOf("if (_Form==5)", System.StringComparison.Ordinal);
        int form5End = effect.IndexOf("float4 c=t*i.c*2;", form5Start, System.StringComparison.Ordinal);
        string form5Block = StripComments(effect.Substring(form5Start, form5End - form5Start));
        Assert.That(form5Block, Does.Contain("_ffx_fb_params.w<-0.5"),
            "Form 5 scene copy must flip GetNormalizedScreenSpaceUV.y when the bound copy is TopLeft");
    }

    [Test]
    public void FrameBufferParamsAndTexelBoundsAndWorldToCameraMatchContracts()
    {
        var f21 = FFXU.Runtime.Viewport.For(21f / 9f);
        var pDirect = FrameBufferSample.ParamsFor(f21, hasGameVp: false, isGameCamera: true, copyBottomLeft: true);
        var pGame = FrameBufferSample.ParamsFor(f21, hasGameVp: true, isGameCamera: true, copyBottomLeft: true);
        var pOwn = FrameBufferSample.ParamsFor(f21, hasGameVp: true, isGameCamera: false, copyBottomLeft: false);
        Assert.That(pDirect.x, Is.EqualTo(FFXU.Runtime.Viewport.LayerScaleX(f21)).Within(1e-5f));
        Assert.That(pDirect.y, Is.EqualTo(FFXU.Runtime.Viewport.LayerScaleY(f21)).Within(1e-5f));
        Assert.That(pDirect.z, Is.EqualTo(FrameBufferSample.ModeDirect));
        Assert.That(pDirect.w, Is.EqualTo(1f));
        Assert.That(pGame.z, Is.EqualTo(FrameBufferSample.ModeGameCamera));
        Assert.That(pGame.w, Is.EqualTo(1f));
        Assert.That(pOwn.z, Is.EqualTo(FrameBufferSample.ModeOwnCamera));
        Assert.That(pOwn.w, Is.EqualTo(-1f));

        Assert.That(FrameBufferSample.TexelBounds(0, 0), Is.EqualTo(new Vector4(0f, 0f, 1f, 1f)));
        Assert.That(FrameBufferSample.TexelBounds(-4, 100), Is.EqualTo(new Vector4(0f, 0f, 1f, 1f)));
        Assert.That(FrameBufferSample.TexelBounds(1, 1), Is.EqualTo(new Vector4(0.5f, 0.5f, 0.5f, 0.5f)));
        Assert.That(FrameBufferSample.TexelBounds(100, 50), Is.EqualTo(new Vector4(0.005f, 0.01f, 0.995f, 0.99f)));

        // Verify WorldToCameraOf matches Unity's Camera.worldToCameraMatrix for an arbitrary pose.
        var go = new GameObject("TestCam");
        try
        {
            var cam = go.AddComponent<Camera>();
            var pos = new Vector3(12.5f, -3.25f, 41f);
            var rot = Quaternion.Euler(17f, -63f, 8f);
            cam.transform.SetPositionAndRotation(pos, rot);
            var actual = FFXU.Runtime.StateView3D.WorldToCameraOf(pos, rot);
            var expected = cam.worldToCameraMatrix;
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    Assert.That(actual[r, c], Is.EqualTo(expected[r, c]).Within(1e-4f));
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void FrameBufferDirectMappingMatchesAspectAndApiOrigin()
    {
        // Bottom-left of the game's 16:9 frame: gameUvUp = (0.2, 0.25) (y-up: 25% above bottom).
        var uvUp = new Vector2(0.2f, 0.25f);
        var f16 = FFXU.Runtime.Viewport.For(16f / 9f);
        var f21 = FFXU.Runtime.Viewport.For(21f / 9f);
        var f43 = FFXU.Runtime.Viewport.For(4f / 3f);
        var fPort = FFXU.Runtime.Viewport.For(9f / 16f);

        // TopLeft copy (v = 0 at visual top): v = 1 - 0.25 = 0.75 (bottom quarter of screen).
        var v16 = FrameBufferSample.MapDirectUv(uvUp, f16, copyBottomLeft: false);
        Assert.That(v16.x, Is.EqualTo(0.2f).Within(1e-5f));
        Assert.That(v16.y, Is.EqualTo(0.75f).Within(1e-5f));

        // BottomLeft copy (OpenGL and Vulkan intermediate RT; v = 0 at visual bottom): v = 0.25.
        var g16 = FrameBufferSample.MapDirectUv(uvUp, f16, copyBottomLeft: true);
        Assert.That(g16.x, Is.EqualTo(0.2f).Within(1e-5f));
        Assert.That(g16.y, Is.EqualTo(0.25f).Within(1e-5f));

        // 21:9 Hor+: X compresses by (16/9)/(21/9) = 16/21 toward center 0.5; Y stays unchanged.
        var v21 = FrameBufferSample.MapDirectUv(uvUp, f21, copyBottomLeft: false);
        Assert.That(v21.x, Is.EqualTo(0.5f + (0.2f - 0.5f) * (16f / 21f)).Within(1e-5f));
        Assert.That(v21.y, Is.EqualTo(0.75f).Within(1e-5f));

        // 4:3 crop: X expands by (16/9)/(4/3) = 4/3 from center 0.5.
        var v43 = FrameBufferSample.MapDirectUv(uvUp, f43, copyBottomLeft: false);
        Assert.That(v43.x, Is.EqualTo(0.5f + (0.2f - 0.5f) * (4f / 3f)).Within(1e-5f));
        Assert.That(v43.y, Is.EqualTo(0.75f).Within(1e-5f));

        // Portrait 9:16 (Vert-): ScaleY = (4/3)/(9/16) = 64/27, LayerScaleY = 27/64, LayerScaleX = 4/3.
        var vPort = FrameBufferSample.MapDirectUv(uvUp, fPort, copyBottomLeft: false);
        Assert.That(vPort.x, Is.EqualTo(0.5f + (0.2f - 0.5f) * FFXU.Runtime.Viewport.LayerScaleX(fPort)).Within(1e-5f));
        float expectedVUp = 0.5f + (0.25f - 0.5f) * FFXU.Runtime.Viewport.LayerScaleY(fPort);
        Assert.That(vPort.y, Is.EqualTo(1f - expectedVUp).Within(1e-5f));

        // Model-segment FrameBuffer reflections (Shiva's ice shards: y-down UVs v = 0.022 top .. 0.811 bottom):
        // on BottomLeft copies (OpenGL + Vulkan intermediate RT), top of shard (v=0.022) samples visual top (v=0.978)
        // and bottom of shard (v=0.811) samples visual bottom (v=0.189), keeping Shiva's face upright!
        var bounds = FrameBufferSample.TexelBounds(1280, 720);
        var shardTopBl = FrameBufferSample.MapModelUv(new Vector2(0.479f, 0.022f), f16, copyBottomLeft: true, bounds);
        var shardBotBl = FrameBufferSample.MapModelUv(new Vector2(0.422f, 0.811f), f16, copyBottomLeft: true, bounds);
        Assert.That(shardTopBl.y, Is.EqualTo(0.978f).Within(1e-5f));
        Assert.That(shardBotBl.y, Is.EqualTo(0.189f).Within(1e-5f));
        var shardTopTl = FrameBufferSample.MapModelUv(new Vector2(0.479f, 0.022f), f16, copyBottomLeft: false, bounds);
        Assert.That(shardTopTl.y, Is.EqualTo(0.022f).Within(1e-5f));
        var shard21 = FrameBufferSample.MapModelUv(new Vector2(0.20f, 0.10f), f21, copyBottomLeft: true, bounds);
        Assert.That(shard21.x, Is.EqualTo(0.5f + (0.20f - 0.5f) * (16f / 21f)).Within(1e-5f));
        Assert.That(shard21.y, Is.EqualTo(0.90f).Within(1e-5f));
    }

    [Test]
    public void FrameBufferAnchoredMappingPreservesDeltaAcrossAspectsApisAndCameras()
    {
        var bounds = FrameBufferSample.TexelBounds(640, 360); // 0.5 render scale of 1280x720
        var f21 = FFXU.Runtime.Viewport.For(21f / 9f);
        // Vertex projects to expectedUp = (0.20, 0.30) in 16:9 game space; gameClip = ((0.20*2-1)*w, (0.30*2-1)*w, 0, w).
        var clip = new Vector4(-0.6f * 10f, -0.4f * 10f, 0f, 10f);
        // Heat-shimmer offset deltaUp = (+0.02 right, +0.03 up).
        var gameUvUp = new Vector2(0.22f, 0.33f);
        var screenUvTopLeft = new Vector2(0.27f, 0.70f);
        var screenUvBottomLeft = new Vector2(0.27f, 0.30f);

        float sx = FFXU.Runtime.Viewport.LayerScaleX(f21);
        float sy = FFXU.Runtime.Viewport.LayerScaleY(f21);

        // TopLeft copy (v = 0 top): positive deltaUp.y shifts v DOWNWARD (-deltaUp.y * sy).
        var tl = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, gameUvUp, clip, f21, copyBottomLeft: false, true, true, bounds);
        Assert.That(tl.x, Is.EqualTo(screenUvTopLeft.x + 0.02f * sx).Within(1e-5f));
        Assert.That(tl.y, Is.EqualTo(screenUvTopLeft.y - 0.03f * sy).Within(1e-5f));

        // BottomLeft copy (OpenGL and Vulkan intermediate RT; v = 0 bottom): positive deltaUp.y shifts v UPWARD (+deltaUp.y * sy).
        var bl = FrameBufferSample.MapAnchoredUv(screenUvBottomLeft, gameUvUp, clip, f21, copyBottomLeft: true, true, true, bounds);
        Assert.That(bl.x, Is.EqualTo(screenUvBottomLeft.x + 0.02f * sx).Within(1e-5f));
        Assert.That(bl.y, Is.EqualTo(screenUvBottomLeft.y + 0.03f * sy).Within(1e-5f));

        // Behind-camera vertex (gameClip.w <= 0 or tiny positive near-zero w): falls back to local screenUv.
        var behind = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, gameUvUp, new Vector4(1f, 1f, 0f, -2f), f21, copyBottomLeft: false, true, true, bounds);
        Assert.That(behind, Is.EqualTo(screenUvTopLeft));
        var nearZero = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, gameUvUp, new Vector4(1f, 1f, 0f, 1e-4f), f21, copyBottomLeft: false, true, true, bounds);
        Assert.That(nearZero, Is.EqualTo(screenUvTopLeft));

        // Invalid NaN or extreme out-of-range delta in game camera: falls back to local screenUv.
        var nanUv = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, new Vector2(float.NaN, 0.5f), clip, f21, copyBottomLeft: false, true, true, bounds);
        Assert.That(nanUv, Is.EqualTo(screenUvTopLeft));
        var hugeDelta = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, new Vector2(5f, 0.3f), clip, f21, copyBottomLeft: false, true, true, bounds);
        Assert.That(hugeDelta, Is.EqualTo(screenUvTopLeft));

        // Own camera (third-person / free): moderate delta clamped to +/-0.25; large delta (> 0.5) falls back to screenUv.
        var ownClamped = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, new Vector2(0.55f, 0.30f), clip, f21, copyBottomLeft: false, true, false, bounds);
        Assert.That(ownClamped.x, Is.EqualTo(screenUvTopLeft.x + 0.25f * sx).Within(1e-5f));
        Assert.That(ownClamped.y, Is.EqualTo(screenUvTopLeft.y).Within(1e-5f));
        var ownReject = FrameBufferSample.MapAnchoredUv(screenUvTopLeft, new Vector2(0.90f, 0.30f), clip, f21, copyBottomLeft: false, true, false, bounds);
        Assert.That(ownReject, Is.EqualTo(screenUvTopLeft));

        // Half-texel clamping prevents sampling outside [0.5/W, 1 - 0.5/W].
        var clampedEdge = FrameBufferSample.MapAnchoredUv(new Vector2(0.0001f, 0.9999f), new Vector2(0.18f, 0.28f), clip, f21, copyBottomLeft: false, true, true, bounds);
        Assert.That(clampedEdge.x, Is.EqualTo(bounds.x).Within(1e-6f));
        Assert.That(clampedEdge.y, Is.EqualTo(bounds.w).Within(1e-6f));
    }

    static string StripComments(string block)
    {
        var code = new System.Text.StringBuilder();
        foreach (var line in block.Split('\n'))
        {
            int slash = line.IndexOf("//", System.StringComparison.Ordinal);
            code.AppendLine(slash < 0 ? line : line.Substring(0, slash));
        }
        return code.ToString();
    }

    // The flip that inverted save 4 was `#if UNITY_UV_STARTS_AT_TOP` (Vulkan) or a flip with no gate.
    // A mention of the macro name is not enough: the flip must sit inside the OpenGL-only gate.
    static void AssertOpenGlOnlyFlip(string block, string flip)
    {
        string text = StripComments(block);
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
