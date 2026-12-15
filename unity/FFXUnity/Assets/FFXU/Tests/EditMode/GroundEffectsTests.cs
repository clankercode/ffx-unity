using System;
using System.Buffers.Binary;
using System.IO;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public sealed class GroundEffectsTests
    {
        [Test]
        public void GroundSpecialLookIsTexturedWritesDepthAndIsNotUntexturedForm3()
        {
            // Exact captured state of magic_0272 (Leaping Swing) & magic_0273 (Double Reaper) draw 51/52.
            byte[] blends = { 0, 2, 1, 1, 2, 1, 1, 15 };
            var draw = new EffectDrawView.Draw
            {
                Flags = 0x80000000u,
                Texture = EffectDrawView.RwttTextureName,
                Technique = 2,
                BlendAt = 0,
            };

            var look = EffectDrawView.LookOf(draw, blends);

            Assert.That(look.Textured, Is.True, "VSP_GROUND_SPECIAL samples RWTT even without bit 0x8");
            Assert.That(look.Write, Is.True, "VfxGroundSpecialShader enables depth write");
            Assert.That(look.Test, Is.EqualTo(CompareFunction.LessEqual));
            Assert.That(look.Src, Is.EqualTo(BlendMode.One));
            Assert.That(look.Dst, Is.EqualTo(BlendMode.Zero));
            Assert.That(look.Mask, Is.EqualTo(15));
            Assert.That(look.Form, Is.EqualTo(EffectDrawView.GroundSpecialForm));
            Assert.That(look.IsGroundSpecial, Is.True);
            Assert.That(look.NeedsScreenCopy, Is.True);
            Assert.That(look.IgnoresVertexColour, Is.True);
        }

        [Test]
        public void PersZClearAndZClearWriteDepthAlwaysWithZeroColorMask()
        {
            byte[] persBlends = { 0, 2, 1, 1, 2, 1, 1, 0 };
            var pers = new EffectDrawView.Draw
            {
                Flags = 0x10000000u,
                Texture = EffectDrawView.RwttTextureName,
                Technique = 2,
                BlendAt = 0,
            };
            var persLook = EffectDrawView.LookOf(pers, persBlends);
            Assert.That(persLook.Textured, Is.False);
            Assert.That(persLook.Test, Is.EqualTo(CompareFunction.Always));
            Assert.That(persLook.Write, Is.True);
            Assert.That(persLook.Mask, Is.EqualTo(0));
            Assert.That(persLook.Form, Is.EqualTo(EffectDrawView.PersZClearForm));
            Assert.That(persLook.IsDepthClear, Is.True);

            byte[] zBlends = { 1, 1, 2, 1, 2, 1, 1, 0 };
            var zclear = new EffectDrawView.Draw
            {
                Flags = 0x40000000u,
                Texture = "NoTexture",
                Technique = 1,
                BlendAt = 0,
            };
            var zLook = EffectDrawView.LookOf(zclear, zBlends);
            Assert.That(zLook.Textured, Is.False);
            Assert.That(zLook.Test, Is.EqualTo(CompareFunction.Always));
            Assert.That(zLook.Write, Is.True);
            Assert.That(zLook.Mask, Is.EqualTo(0));
            Assert.That(zLook.Form, Is.EqualTo(EffectDrawView.ZClearForm));
            Assert.That(zLook.Form, Is.Not.EqualTo(persLook.Form), "clip-space ZClear and perspective PersZClear need distinct forms");
        }

        [Test]
        public void SpecialExclusiveVspShadersWithoutBit8RemainTextured()
        {
            byte[] blends = { 1, 2, 6, 1, 2, 1, 1, 15 };

            // VSP_GRAY_SCALE (0x4000) — e.g. Iron Giant / petrify break shatter mesh (m181.dds.phyre).
            var gray = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x4000u,
                Texture = "m181.dds.phyre",
                Technique = 1,
                BlendAt = 0,
            }, blends);
            Assert.That(gray.Textured, Is.True, "VSP_GRAY_SCALE samples TextureSampler");
            Assert.That(gray.Form, Is.EqualTo(EffectDrawView.GrayScaleForm));

            // VSP_NOISE_BLUR (0x20000000) — magic_0276 Sonic Tail / magic_0350 Metamorphosis (D3D11FrameBuffer).
            Assert.That(EffectDrawView.IsFrameBuffer(EffectDrawView.D3D11FrameBufferName), Is.True);
            var noise = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x20000000u,
                Texture = EffectDrawView.D3D11FrameBufferName,
                Technique = 1,
                BlendAt = 0,
            }, blends);
            Assert.That(noise.Textured, Is.True, "VSP_NOISE_BLUR samples D3D11FrameBuffer");
            Assert.That(noise.Test, Is.EqualTo(CompareFunction.Always));
            Assert.That(noise.Form, Is.EqualTo(EffectDrawView.ClipSpaceTexForm));

            // VSP_NOISE_BLUR_ADDITIVE (0x08000000) — magic_0706 Judgment Day.
            var noiseAdd = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x08000000u,
                Texture = "some_tex.dds.phyre",
                Technique = 1,
                BlendAt = 0,
            }, blends);
            Assert.That(noiseAdd.Textured, Is.True, "VSP_NOISE_BLUR_ADDITIVE samples TextureSampler");
            Assert.That(noiseAdd.Test, Is.EqualTo(CompareFunction.Always));
            Assert.That(noiseAdd.Form, Is.EqualTo(EffectDrawView.ClipSpaceTexForm));

            // VSP_SCREEN_FILTER (0x10000) — magic_0430 / magic_0588 Summon.
            var screenFilter = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x10000u,
                Texture = EffectDrawView.FrameBufferName,
                Technique = 1,
                BlendAt = 0,
            }, blends);
            Assert.That(screenFilter.Textured, Is.True);
            Assert.That(screenFilter.Test, Is.EqualTo(CompareFunction.Always));
            Assert.That(screenFilter.Write, Is.True);
            Assert.That(screenFilter.Form, Is.EqualTo(EffectDrawView.ClipSpaceScreenFilterForm));

            // VSP_DTT_SPECIAL (0x1000) — Anima dismiss.
            var dtt = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x1000u,
                Texture = "dtt_tex.dds.phyre",
                Technique = 1,
                BlendAt = 0,
            }, blends);
            Assert.That(dtt.Textured, Is.True, "VSP_DTT_SPECIAL samples TextureSampler");
            Assert.That(dtt.Form, Is.EqualTo(EffectDrawView.DttSpecialForm));
        }

        [Test]
        public void NClipSetsBackCullUnderXMirrorAndAlphaTestFlagsSetClipThreshold()
        {
            byte[] blends = { 1, 5, 6, 1, 2, 1, 1, 15 };
            // D3D11 NClip passes set CullMode=FRONT, FrontCounterClockwise=false -> Unity CullMode.Back under X-mirror.
            var nclip = EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x8048u, Texture = "RWTT", BlendAt = 0 }, blends);
            Assert.That(nclip.Cull, Is.EqualTo(CullMode.Back));
            Assert.That(nclip.Write, Is.True);
            Assert.That(nclip.Textured, Is.True);

            var plain = EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x8u, Texture = "tex", BlendAt = 0 }, blends);
            Assert.That(plain.Cull, Is.EqualTo(CullMode.Off));
            Assert.That(plain.AlphaClip, Is.EqualTo(0f));

            var alphaTest = EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x100048u, Texture = "tex", BlendAt = 0 }, blends);
            Assert.That(alphaTest.AlphaClip, Is.EqualTo(0.03f).Within(1e-5f));

            var noBlend = EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x248u, Texture = "tex", BlendAt = 0 }, blends);
            Assert.That(noBlend.AlphaClip, Is.EqualTo(0.01f).Within(1e-5f));
            var noBlendNoZ = EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x208u, Texture = "tex", BlendAt = 0 }, blends);
            Assert.That(noBlendNoZ.AlphaClip, Is.EqualTo(0.003f).Within(1e-5f));
        }

        [Test]
        public void GroundSpecialAndZClearKeepVerticesWithUnwrittenColorOrFlatFloorUv()
        {
            var f = new EffectDrawView.Frame();
            // Triangle 0 (0,1,2): flat ground-collar (|y| <= 0.1) with unwritten 0xCDCDCDCD colour and unwritten UVs (-557).
            float garbage = BitConverter.Int32BitsToSingle(unchecked((int)0xCDCDCDCD));
            for (int i = 0; i < 3; i++)
            {
                f.Positions[i] = new Vector3(i * 10f, 0f, i * 5f);
                f.Colours[i] = new Color(garbage, garbage, garbage, garbage);
                f.Uvs[i] = new Vector2(-557f, -716f);
            }
            // Triangle 1 (3,4,5): raised ground (|y| > 0.1) with unwritten colour and valid UVs.
            for (int i = 3; i < 6; i++)
            {
                f.Positions[i] = new Vector3(i * 10f, 3.5f, i * 5f);
                f.Colours[i] = new Color(garbage, garbage, garbage, garbage);
                f.Uvs[i] = new Vector2(0.25f, 0.75f);
            }
            // Triangle 2 (6,7,8): raised ground (|y| > 0.1) with out-of-range UV (must be rejected).
            for (int i = 6; i < 9; i++)
            {
                f.Positions[i] = new Vector3(i * 10f, 3.5f, i * 5f);
                f.Colours[i] = new Color(0.5f, 0.5f, 0.5f, 0.5f);
                f.Uvs[i] = new Vector2(500f, 500f);
            }
            f.VertexCount = 9;
            for (int i = 0; i < 9; i++) f.Indices[i] = i;
            f.IndexCount = 9;
            var flags = f.VertexFlags();
            var groundDraw = new EffectDrawView.Draw
            {
                Flags = 0x80000000u,
                Texture = EffectDrawView.RwttTextureName,
                First = 0,
                Vertices = 9,
                IndexFirst = 0,
                IndexCount = 9,
            };

            var outRef = new int[16];
            var outFast = new int[16];
            int nRef = EffectDrawView.AppendPrimitives(f, groundDraw, outRef, 0);
            int nFast = EffectDrawView.AppendPrimitives(f, groundDraw, outFast, 0, flags);
            Assert.That(nRef, Is.EqualTo(6), "flat floor tri + valid raised tri kept; invalid-UV raised tri dropped");
            Assert.That(nFast, Is.EqualTo(nRef), "flags fast path matches reference path");
            for (int i = 0; i < nRef; i++) Assert.That(outFast[i], Is.EqualTo(outRef[i]));

            // Perspective Z-clear (0x10000000) keeps triangles even when colours and UVs are unwritten.
            var zDraw = groundDraw;
            zDraw.Flags = 0x10000000u;
            int nzRef = EffectDrawView.AppendPrimitives(f, zDraw, outRef, 0);
            int nzFast = EffectDrawView.AppendPrimitives(f, zDraw, outFast, 0, flags);
            Assert.That(nzRef, Is.EqualTo(9));
            Assert.That(nzFast, Is.EqualTo(9));
        }

        [Test]
        public void RwttStateDecodesWireAndBuildsTopDownOrthoCamera()
        {
            var wire = new byte[RwttState.WireLength];
            BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(0, 4), 0x54545752u); // "RWTT"
            BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(4, 4), 7u);
            BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(8, 4), 1u);
            BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(12, 4), 0x0431u);
            // Identity rotation + translation (tx=3, ty=0, tz=5)
            float[] m =
            {
                1, 0, 0, 0,
                0, 1, 0, 0,
                0, 0, 1, 0,
                3, 0, 5, 1,
            };
            for (int i = 0; i < 16; i++)
                BinaryPrimitives.WriteInt32LittleEndian(wire.AsSpan(16 + 4 * i, 4), BitConverter.SingleToInt32Bits(m[i]));
            float[] bounds = { -20f, 20f, -15f, 15f };
            for (int i = 0; i < 4; i++)
                BinaryPrimitives.WriteInt32LittleEndian(wire.AsSpan(80 + 4 * i, 4), BitConverter.SingleToInt32Bits(bounds[i]));

            var state = default(RwttState);
            Assert.That(RwttState.Decode(wire, ref state), Is.True);
            Assert.That(state.Generation, Is.EqualTo(7u));
            Assert.That(state.Enabled, Is.True);
            Assert.That(state.MapCode, Is.EqualTo(0x0431u));
            Assert.That(state.Left, Is.EqualTo(-20f));
            Assert.That(state.Top, Is.EqualTo(15f));

            RwttCamera.Build(in state, out var view, out var proj, out var eye, out float orthoSize);
            // Game pos = (3*10, 40, -5*10) = (30, 40, -50); Unity X-mirror = (-30, 40, -50).
            Assert.That(eye, Is.EqualTo(new Vector3(-30f, 40f, -50f)));
            Assert.That(orthoSize, Is.EqualTo(150f).Within(1e-4f));

            // Point directly under the camera on the floor (y = 0) projects to NDC (0, 0).
            Vector4 clip = proj * view * new Vector4(-30f, 0f, -50f, 1f);
            Assert.That(clip.x / clip.w, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(clip.y / clip.w, Is.EqualTo(0f).Within(1e-4f));

            // Point at +200 in Unity X (right edge) projects to NDC x = +1; +150 in Unity Z (top edge) projects to NDC y = +1.
            Vector4 rightClip = proj * view * new Vector4(-30f + 200f, 0f, -50f, 1f);
            Assert.That(rightClip.x / rightClip.w, Is.EqualTo(1f).Within(1e-4f));
            Vector4 topClip = proj * view * new Vector4(-30f, 0f, -50f + 150f, 1f);
            Assert.That(topClip.y / topClip.w, Is.EqualTo(1f).Within(1e-4f));

            // Map codes 0x0c04 / 0x0b48 apply the h3_glue63 swap: tz = tx, tx = ty.
            state.MapCode = 0x0c04u;
            state.Matrix[12] = 4f; // tx -> tz
            state.Matrix[13] = 7f; // ty -> tx
            state.Matrix[14] = 99f;
            RwttCamera.Build(in state, out _, out _, out var swapEye, out _);
            Assert.That(swapEye, Is.EqualTo(new Vector3(-70f, 40f, -40f)));
        }

        [Test]
        public void ClassicEffectShaderImplementsGroundSpecialZClearGrayScaleAndRwttFlip()
        {
            string path = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicEffect.shader");
            string src = File.ReadAllText(path);

            Assert.That(src, Does.Contain("abs(i.worldY)>0.1"), "VfxGroundSpecialShader height threshold");
            Assert.That(src, Does.Contain("_TexRenderTarget"), "distinguishes RWTT render targets from top-first Texture2Ds");
            Assert.That(src, Does.Contain("#if UNITY_REVERSED_Z"), "Z-clear passes handle reversed-Z");
            Assert.That(src, Does.Contain("_AlphaClip"), "alpha-test / ETN no-blend shaders discard transparent pixels");
            Assert.That(src, Does.Contain("if (_Form==8)"), "VfxGrayScaleShader luminance branch");
        }

        [Test]
        public void RwttPassClearsDepthWithoutDiscardForForwardZOpenGl()
        {
            string path = Path.Combine(Application.dataPath, "FFXU/Runtime/Effects/EffectRenderPasses.cs");
            string src = File.ReadAllText(path);
            int start = src.IndexOf("private sealed class RwttPass", StringComparison.Ordinal);
            int end = src.IndexOf("private sealed class GeometryPass", start, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0));
            Assert.That(end, Is.GreaterThan(start));
            string block = src.Substring(start, end - start);

            Assert.That(block, Does.Not.Contain("AccessFlags.WriteAll"),
                "WriteAll sets Discard and skips LoadAction.Clear, leaving forward-Z OpenGL depth at 0.0");
            Assert.That(block, Does.Contain("ClearRenderTarget(true, true,"),
                "RwttPass explicitly clears both depth and color for forward-Z OpenGL and reversed-Z Vulkan");
            Assert.That(block, Does.Contain("OffscreenRoomClip.Begin("));
            Assert.That(block, Does.Contain("OffscreenRoomClip.End("));
        }

        [Test]
        public void RwttTargetReleasesRenderTextureOnReset()
        {
            using var rwtt = new RwttTarget();
            Assert.That(rwtt.Texture, Is.Null, "RWTT must stay unallocated until an RWTT draw needs it");
            Assert.That(rwtt.NeedsRender, Is.False);

            rwtt.SetStateForTest(new RwttState { Enabled = true, Generation = 3 });
            Assert.That(rwtt.NeedsRender, Is.False, "no active RWTT draw in capture must never trigger RwttPass");

            var handle = rwtt.EnsureColorHandle();
            Assert.That(handle, Is.Not.Null);
            Assert.That(rwtt.Texture, Is.Not.Null);
            rwtt.SetActiveInCapture(true);

            // Release(clearState: false) (look / resolution change) frees the RenderTexture while preserving state for rebuild.
            rwtt.Release(clearState: false);
            Assert.That(rwtt.Texture, Is.Null, "Release on look/resolution change must free the RWTT RenderTexture");
            Assert.That(rwtt.State.Enabled, Is.True);

            // Re-allocate, then Reset (battle end / room change / restore) frees the RT and clears state.
            rwtt.EnsureColorHandle();
            Assert.That(rwtt.Texture, Is.Not.Null);
            rwtt.Reset();
            Assert.That(rwtt.Texture, Is.Null, "Reset (battle end / room change / restore) must release the RWTT RenderTexture");
            Assert.That(rwtt.ColorHandle, Is.Null);
            Assert.That(rwtt.State.Enabled, Is.False);
            Assert.That(rwtt.State.Generation, Is.EqualTo(0u));
            Assert.That(rwtt.ActiveInCapture, Is.False);
            Assert.That(rwtt.NeedsRender, Is.False);
        }

        [Test]
        public void GeometryPassIsolatesDepthClearFromActiveSceneDepth()
        {
            string path = Path.Combine(Application.dataPath, "FFXU/Runtime/Effects/EffectRenderPasses.cs");
            string src = File.ReadAllText(path);
            int start = src.IndexOf("private sealed class GeometryPass", StringComparison.Ordinal);
            int end = src.IndexOf("private sealed class ScreenPass", start, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0));
            Assert.That(end, Is.GreaterThan(start));
            string block = src.Substring(start, end - start);

            Assert.That(block, Does.Contain("HasDepthClear"),
                "GeometryPass must isolate Z-clear draws on a scratch depth copy so later passes (outlines, fire, falling water, smoke) keep untouched scene depth");
            Assert.That(block, Does.Contain("CopyDepth("),
                "GeometryPass must copy activeDepthTexture into a scratch depth attachment when a pass contains Z-clear draws");

            var view = new EffectDrawView();
            var tex = new Texture2D(2, 2);
            try
            {
                var f = view.Capture;
                for (int i = 0; i < 3; i++)
                {
                    f.Positions[i] = new Vector3(i, 1f, 0f);
                    f.Colours[i] = Color.white;
                    f.Uvs[i] = new Vector2(0.5f, 0.5f);
                    f.Indices[i] = i;
                }
                f.VertexCount = 3;
                f.IndexCount = 3;
                f.Draws.Add(new EffectDrawView.Draw
                {
                    Flags = 0x8u,
                    Texture = "ordinary.dds",
                    Pass = EffectDrawView.PassMain,
                    First = 0, Vertices = 3, IndexFirst = 0, IndexCount = 3, BlendAt = -1,
                });
                view.BuildForTest("/btlmap/sins02_03/", new uint[] { 0 }, tex);
                Assert.That(view.HasDepthClear[EffectDrawView.PassMain], Is.False,
                    "ordinary draws must not pay for a scratch depth copy");

                f.Draws[0] = new EffectDrawView.Draw
                {
                    Flags = 0x10000000u,
                    Texture = "NoTexture",
                    Pass = EffectDrawView.PassMain,
                    First = 0, Vertices = 3, IndexFirst = 0, IndexCount = 3, BlendAt = -1,
                };
                view.BuildForTest("/btlmap/sins02_03/", new uint[] { 0 }, tex);
                Assert.That(view.HasDepthClear[EffectDrawView.PassMain], Is.True,
                    "VfxPersZClearShader must flag HasDepthClear so activeDepthTexture is preserved");

                f.Draws[0] = new EffectDrawView.Draw
                {
                    Flags = 0x40000000u,
                    Texture = "NoTexture",
                    Pass = EffectDrawView.PassMain,
                    First = 0, Vertices = 3, IndexFirst = 0, IndexCount = 3, BlendAt = -1,
                };
                view.BuildForTest("/btlmap/sins02_03/", new uint[] { 0 }, tex);
                Assert.That(view.HasDepthClear[EffectDrawView.PassMain], Is.True,
                    "VfxZClearShader must flag HasDepthClear so activeDepthTexture is preserved");
            }
            finally
            {
                view.DisposeForTest();
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void DttSpecialNoiseBlurAddEtnAlphaClipAndClipSpaceMatchGameShaders()
        {
            // VfxDttSpecialShader (0x1000) with FrameBuffer (Anima dismiss DTT) must keep DttSpecialForm and ONE/INV_SRC_ALPHA blend.
            byte[] dttBlends = { 1, 2, 6, 1, 2, 1, 1, 15 };
            var dttFb = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x1000u,
                Texture = EffectDrawView.FrameBufferName,
                Technique = 1,
                BlendAt = 0,
            }, dttBlends);
            Assert.That(dttFb.Form, Is.EqualTo(EffectDrawView.DttSpecialForm));
            Assert.That(dttFb.Src, Is.EqualTo(BlendMode.One));
            Assert.That(dttFb.Dst, Is.EqualTo(BlendMode.OneMinusSrcAlpha));

            // VfxNoiseBlurShaderAdditive (0x08000000) with D3D11FrameBuffer must keep additive blend (SRC_ALPHA / ONE).
            byte[] addBlends = { 1, 5, 2, 1, 2, 1, 1, 15 };
            var noiseAddFb = EffectDrawView.LookOf(new EffectDrawView.Draw
            {
                Flags = 0x08000000u,
                Texture = EffectDrawView.D3D11FrameBufferName,
                Technique = 1,
                BlendAt = 0,
            }, addBlends);
            Assert.That(noiseAddFb.Dst, Is.EqualTo(BlendMode.One));

            // Exact DXBC alpha-clip thresholds across VfxETNBleding* variants:
            // 0x248 (VfxETNBledingZWriteShader) and 0x20248 (Light) discard at 0.01;
            // 0x208 (VfxETNBledingShader) discards at 0.003;
            // 0x8248 (NClip) and 0x249 (ZMat) have no discard in DXBC.
            Assert.That(EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x248u, Texture = "t", BlendAt = -1 }).AlphaClip,
                Is.EqualTo(0.01f).Within(1e-5f));
            Assert.That(EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x20248u, Texture = "t", BlendAt = -1 }).AlphaClip,
                Is.EqualTo(0.01f).Within(1e-5f));
            Assert.That(EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x208u, Texture = "t", BlendAt = -1 }).AlphaClip,
                Is.EqualTo(0.003f).Within(1e-5f));
            Assert.That(EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x8248u, Texture = "t", BlendAt = -1 }).AlphaClip,
                Is.EqualTo(0f));
            Assert.That(EffectDrawView.LookOf(new EffectDrawView.Draw { Flags = 0x249u, Texture = "t", BlendAt = -1 }).AlphaClip,
                Is.EqualTo(0f));

            // ClassicEffect.shader: clip-space Y uses _ProjectionParams.x, clip-space Form 9/10 skips 16:9 scale on 21:9,
            // and Form 11 clamps 2*vc.a to [0, 1] without discarding PS2 0x80 full opacity.
            string shaderPath = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicEffect.shader");
            string src = File.ReadAllText(shaderPath);
            Assert.That(src, Does.Contain("p.y*_ProjectionParams.x"), "clip-space Y uses _ProjectionParams.x for RT/backbuffer parity");
            Assert.That(src, Does.Contain("else if (_Form==9) {"), "clip-space Form 9 keeps 1:1 UVs on 21:9");
            Assert.That(src, Does.Contain("else if (_Form==10) {"), "clip-space Form 10 keeps 1:1 UVs on 21:9");
            Assert.That(src, Does.Contain("saturate(i.c.a*2.0)"), "VfxDttSpecialShader Form 11 clamps 2*vc.a");
        }

        [Test]
        public void DttSpecialFormPreservesFullOpacityPs2Alpha0x80()
        {
            // Lane B383 (owner report 1606): PS2 full-opacity alpha 0x80 arrives as 128/255 = 0.50196 (2*a = 1.00392).
            // In D3D11 VfxDttSpecialShader runs two complementary passes (clip(1-2a) then 2a>1); in our single-pass
            // ClassicEffect.shader, discarding 1 - 2*a < 0 punched a razor-sharp horizontal cut across Anima's
            // KeDttMdl shockwave ring. Form 11 must saturate(i.c.a * 2.0) without discarding 0x80.
            string shaderPath = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicEffect.shader");
            string src = File.ReadAllText(shaderPath);
            int form11 = src.IndexOf("else if (_Form==11)", StringComparison.Ordinal);
            Assert.That(form11, Is.GreaterThan(0));
            int form1 = src.IndexOf("else if (_Form==1)", form11, StringComparison.Ordinal);
            var code = new System.Text.StringBuilder();
            foreach (string line in src.Substring(form11, form1 - form11).Split('\n'))
            {
                int slash = line.IndexOf("//", StringComparison.Ordinal);
                code.AppendLine(slash < 0 ? line : line.Substring(0, slash));
            }
            string block = code.ToString();
            Assert.That(block, Does.Contain("saturate(i.c.a*2.0)"), "Form 11 must clamp 2*a to [0,1] for 0x80 full opacity");
            Assert.That(block, Does.Not.Contain("discard"), "single-pass Form 11 must not discard PS2 0x80 (128/255 -> 2*a = 1.0039)");
        }

        [Test]
        public void CopyDepthUsesRasterPassInsteadOfUnsafeCopyTexture()
        {
            // Lane B354 review: AddUnsafePass + CopyTexture on activeDepthTexture fails silently on Vulkan MSAA 4x
            // (leaving scratch depth empty so sunken ground slabs/shockwaves draw through the floor) and causes
            // Vulkan RADV DCC corruption when RenderGraph recycles attachments after the pass ends.
            // CopyDepth must use a RasterRenderPass sampling activeDepthTexture into SV_Depth (matching URP CopyDepthPass).
            string passPath = Path.Combine(Application.dataPath, "FFXU/Runtime/Effects/EffectRenderPasses.cs");
            string src = File.ReadAllText(passPath);
            int start = src.IndexOf("private static TextureHandle CopyDepth(", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), "CopyDepth helper must exist");
            int end = src.IndexOf("private static TextureHandle Copy(", start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start));
            string block = src.Substring(start, end - start);

            Assert.That(block, Does.Not.Contain("AddUnsafePass"),
                "CopyDepth must not use AddUnsafePass on activeDepthTexture (breaks Vulkan MSAA 4x depth and RADV layout transitions)");
            Assert.That(block, Does.Not.Contain("CopyTexture("),
                "CopyDepth must not call CommandBuffer.CopyTexture on RenderGraph depth attachments");
            Assert.That(block, Does.Contain("AddRasterRenderPass"),
                "CopyDepth must use AddRasterRenderPass so URP auto-resolves MSAA depth and preserves Native Render Pass layout tracking");
            Assert.That(block, Does.Contain("SetRenderAttachmentDepth"),
                "CopyDepth must write scratch depth via SetRenderAttachmentDepth");

            string shaderPath = Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/Resources/ClassicScreenEffects.shader");
            string shaderSrc = File.ReadAllText(shaderPath);
            Assert.That(shaderSrc, Does.Contain("SV_Depth"),
                "ClassicScreenEffects.shader must provide an SV_Depth CopyDepth pass for raster depth isolation");
        }

        [Test]
        public void EffectPassesClearGlobalEffectCopyAfterDrawing()
        {
            // Lane B354 review: ClassicEffect.shader's Form 5 (VfxGroundSpecialShader) references _ffx_effect_copy
            // outside FFX_FRAME_BUFFER, so every ClassicEffect variant binds _ffx_effect_copy in Vulkan descriptor sets.
            // Both GeometryPass and ScreenPass must reset _ffx_effect_copy to Texture2D.blackTexture after drawing so
            // a transient RenderGraph copy handle is never left bound when RenderGraph recycles it as activeColorTexture
            // (which triggers a Vulkan read-write feedback hazard and RADV DCC 8x8 tile corruption on subsequent frames).
            string passPath = Path.Combine(Application.dataPath, "FFXU/Runtime/Effects/EffectRenderPasses.cs");
            string src = File.ReadAllText(passPath);

            int geomStart = src.IndexOf("private sealed class GeometryPass", StringComparison.Ordinal);
            int geomEnd = src.IndexOf("private sealed class CopyDepthData", geomStart, StringComparison.Ordinal);
            Assert.That(geomStart, Is.GreaterThan(0));
            Assert.That(geomEnd, Is.GreaterThan(geomStart));
            string geomBlock = src.Substring(geomStart, geomEnd - geomStart);
            Assert.That(geomBlock, Does.Contain("defaultResources.blackTexture"),
                "GeometryPass must reset _ffx_effect_copy to defaultResources.blackTexture after DrawPass");
            Assert.That(geomBlock, Does.Contain("SetGlobalTexture(CopyId, p.Black)"),
                "GeometryPass must clear _ffx_effect_copy after DrawPass so transient RenderGraph handles cannot dangle");

            int screenStart = src.IndexOf("private sealed class ScreenPass", StringComparison.Ordinal);
            int screenEnd = src.IndexOf("private static void Quad(", screenStart, StringComparison.Ordinal);
            Assert.That(screenStart, Is.GreaterThan(0));
            Assert.That(screenEnd, Is.GreaterThan(screenStart));
            string screenBlock = src.Substring(screenStart, screenEnd - screenStart);
            Assert.That(screenBlock, Does.Contain("defaultResources.blackTexture"),
                "ScreenPass must reset _ffx_effect_copy to defaultResources.blackTexture after drawing");
            Assert.That(screenBlock, Does.Contain("SetGlobalTexture(CopyId, p.Black)"),
                "ScreenPass must clear _ffx_effect_copy after drawing so transient RenderGraph handles cannot dangle");
        }
    }
}
