using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FFXU.Tests
{
    /// <summary>Lane B87: coverage-mask, supersampling and behind-model compositing rules for CTB avatar outlines.</summary>
    public sealed class PortraitOutlineTests
    {
        [Test]
        public void CanvasCarriesAlphaCoverageAndAtlasStaysOpaque()
        {
            Assert.That(GraphicsFormatUtility.HasAlphaChannel(PortraitOutlineMask.CanvasFormat), Is.True,
                "offscreen portrait canvas must carry an alpha channel for hardware-resolved MSAA coverage");
            Assert.That(GraphicsFormatUtility.HasAlphaChannel(PortraitOutlineMask.AtlasFormat), Is.False,
                "final UI Toolkit portrait atlas stays single-sampled opaque RGB");
            Assert.That(PortraitOutlineMask.TargetMsaa, Is.EqualTo(4));
        }

        [Test]
        public void BackdropClearForcesZeroAlphaWithoutAlteringRgb()
        {
            var party = new Color(0.016f, 0.060f, 0.078f, 1f);
            var cleared = PortraitOutlineMask.BackdropClearColor(party);
            Assert.That(cleared.r, Is.EqualTo(party.r));
            Assert.That(cleared.g, Is.EqualTo(party.g));
            Assert.That(cleared.b, Is.EqualTo(party.b));
            Assert.That(cleared.a, Is.EqualTo(0f));
        }

        [Test]
        public void SupersamplingAndSmallSlotFloorHoldThinPartsAcrossResolutions()
        {
            // 1080p: big=76, small=45 -> canvas cell=152; party always renders at 152 (4-tap for small, 1-tap for big)
            int slot1080 = PortraitOutlineMask.CanvasSlotSize(76);
            Assert.That(slot1080, Is.EqualTo(152));
            Assert.That(PortraitOutlineMask.RenderSize(76, slot1080, false), Is.EqualTo(152));
            Assert.That(PortraitOutlineMask.RenderSize(45, slot1080, false), Is.EqualTo(152));
            Assert.That(PortraitOutlineMask.UsesFourTapDownsample(152, 76), Is.False);
            Assert.That(PortraitOutlineMask.UsesFourTapDownsample(152, 45), Is.True);
            // Fiends at 1080p: 2x output size (152 when big, 90 when small -> 1-tap box filter)
            Assert.That(PortraitOutlineMask.RenderSize(76, slot1080, true), Is.EqualTo(152));
            Assert.That(PortraitOutlineMask.RenderSize(45, slot1080, true), Is.EqualTo(90));
            Assert.That(PortraitOutlineMask.UsesFourTapDownsample(90, 45), Is.False);

            // 720p: big=52, small=31 -> floor raises canvas cell to MinCanvasSize (128) so pins stay above mip cut
            int slot720 = PortraitOutlineMask.CanvasSlotSize(52);
            Assert.That(slot720, Is.EqualTo(PortraitOutlineMask.MinCanvasSize));
            Assert.That(PortraitOutlineMask.RenderSize(52, slot720, false), Is.EqualTo(128));
            Assert.That(PortraitOutlineMask.RenderSize(31, slot720, false), Is.EqualTo(128));
            Assert.That(PortraitOutlineMask.UsesFourTapDownsample(128, 52), Is.True);
            Assert.That(PortraitOutlineMask.UsesFourTapDownsample(128, 31), Is.True);

            // 4K: big=152 -> capped at MaxCanvasSize (256)
            Assert.That(PortraitOutlineMask.CanvasSlotSize(152), Is.EqualTo(PortraitOutlineMask.MaxCanvasSize));
        }

        [Test]
        public void MaskDependsOnDrawCoverageNeverOnColourDifferenceFromBackdrop()
        {
            var backdrop = new Color(0.016f, 0.060f, 0.078f, 1f);
            var outline = BattlePortraits.OutlineColour.linear;
            outline.a = BattlePortraits.OutlineColour.a;

            // A drawn model pixel whose RGB matches the backdrop identically still has coverage = 1:
            // - its neighbours receive full ring contribution (the old colour key gave 0!)
            Assert.That(PortraitOutlineMask.RingContribution(1f), Is.EqualTo(1f));
            // - the pixel itself is protected as interior (no outline bleeds onto it)
            var interior = PortraitOutlineMask.Composite(backdrop, 1f, 16f, backdrop, outline);
            Assert.That(interior.r, Is.EqualTo(backdrop.r).Within(1e-5f));
            Assert.That(interior.g, Is.EqualTo(backdrop.g).Within(1e-5f));
            Assert.That(interior.b, Is.EqualTo(backdrop.b).Within(1e-5f));
            Assert.That(interior.a, Is.EqualTo(1f));

            // Sub-pixel coverage (1/16, 2/16, 4/16 from 2x + 4x MSAA) stays strictly positive and monotonic
            float c1 = PortraitOutlineMask.RingContribution(1f / 16f);
            float c2 = PortraitOutlineMask.RingContribution(2f / 16f);
            float c4 = PortraitOutlineMask.RingContribution(4f / 16f);
            Assert.That(c1, Is.GreaterThan(0f));
            Assert.That(c2, Is.GreaterThan(c1));
            Assert.That(c4, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void BlendedGlassOverOpaqueBodyStaysProtectedAndEdgesCompositeBehindModel()
        {
            var backdrop = new Color(0.016f, 0.060f, 0.078f, 1f);
            var outline = BattlePortraits.OutlineColour.linear;
            outline.a = BattlePortraits.OutlineColour.a;

            // FFX_CHAR_GLASS (Larva shell, Rikku goggles) blended over opaque body can yield alpha 0.75:
            // InteriorCoverage maps >= 0.70 to 1.0 so no outline leaks onto the glass.
            var glassColour = new Color(0.20f, 0.25f, 0.30f, 1f);
            var glassOut = PortraitOutlineMask.Composite(glassColour, 0.75f, 12f, backdrop, outline);
            Assert.That(glassOut.r, Is.EqualTo(glassColour.r).Within(1e-5f));
            Assert.That(glassOut.g, Is.EqualTo(glassColour.g).Within(1e-5f));
            Assert.That(glassOut.b, Is.EqualTo(glassColour.b).Within(1e-5f));

            // Pure backdrop pixel (coverage = 0) with full ring hits equals standard lerp(backdrop, outline, outline.a)
            var pureOut = PortraitOutlineMask.Composite(backdrop, 0f, 4f, backdrop, outline);
            var expected = Color.Lerp(backdrop, outline, outline.a);
            Assert.That(pureOut.r, Is.EqualTo(expected.r).Within(1e-5f));
            Assert.That(pureOut.g, Is.EqualTo(expected.g).Within(1e-5f));
            Assert.That(pureOut.b, Is.EqualTo(expected.b).Within(1e-5f));
            Assert.That(pureOut.a, Is.EqualTo(1f));

            // Outline disabled (alpha = 0) passes source RGB through untouched
            var disabled = PortraitOutlineMask.Composite(backdrop, 0f, 12f, backdrop, new Color(1, 1, 1, 0));
            Assert.That(disabled.r, Is.EqualTo(backdrop.r).Within(1e-5f));
            Assert.That(disabled.g, Is.EqualTo(backdrop.g).Within(1e-5f));
            Assert.That(disabled.b, Is.EqualTo(backdrop.b).Within(1e-5f));
        }

        [Test]
        public void PortraitOutlineShaderUsesDrawCoverageNotColourKey()
        {
            var shader = Resources.Load<Shader>("PortraitOutline");
            Assert.That(shader, Is.Not.Null, "PortraitOutline shader must load from Resources");
            string path = Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "Resources", "PortraitOutline.shader");
            Assert.That(File.Exists(path), Is.True, path);
            string source = File.ReadAllText(path);
            Assert.That(source, Does.Not.Contain("abs(c - _PoBack"), "old colour-key difference must be removed");
            Assert.That(source, Does.Not.Contain("step(.004"), "old colour-key threshold must be removed");
            Assert.That(source, Does.Contain("src.a"), "shader must read draw-coverage alpha");
        }

        [Test]
        public void RenderTargetsReuseWithinBattleAndReleaseAcrossTwentyBattlesAndResizes()
        {
            var portraits = new BattlePortraits();
            try
            {
                int liveBefore = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
                // 20 battles: each creates RTs once, reuses across frames, and releases them on battle end / title return
                for (int battle = 0; battle < 20; battle++)
                {
                    portraits.Pass(0, -1, 78, 46);
                    portraits.EnsureTargets();
                    var tex = portraits.Texture;
                    var canvas = portraits.CanvasForTest;
                    Assert.That(tex, Is.Not.Null, $"battle {battle}: atlas created");
                    Assert.That(canvas, Is.Not.Null, $"battle {battle}: canvas created");
                    Assert.That(portraits.HasRenderTargets, Is.True);

                    // Second frame at same size reuses the exact same RT instances
                    portraits.Pass(0, 20, 78, 46);
                    portraits.EnsureTargets();
                    Assert.That(portraits.Texture, Is.SameAs(tex), $"battle {battle}: atlas reused");
                    Assert.That(portraits.CanvasForTest, Is.SameAs(canvas), $"battle {battle}: canvas reused");

                    // Battle end / title return releases all RTs
                    portraits.Clear();
                    Assert.That(portraits.HasRenderTargets, Is.False, $"battle {battle}: RTs released on Clear");
                    Assert.That(portraits.Texture, Is.Null);
                    Assert.That(portraits.CanvasForTest, Is.Null);
                }

                // Resolution change (1080p -> 720p -> 2160p) and UI-scale change (80% -> 130%) release old RTs immediately
                portraits.Pass(0, -1, 78, 46);
                portraits.EnsureTargets();
                var rt1080 = portraits.CanvasForTest;
                Assert.That(rt1080, Is.Not.Null);

                // UI scale 130% at 1080p (big=102, small=60)
                portraits.Pass(0, -1, 102, 60);
                Assert.That(portraits.HasRenderTargets, Is.False, "UI-scale change releases previous RTs");
                portraits.EnsureTargets();
                Assert.That(portraits.CanvasForTest, Is.Not.Null);
                Assert.That(portraits.CanvasForTest, Is.Not.SameAs(rt1080));

                // Resolution change to 2160p (big=156, small=92)
                portraits.Pass(0, -1, 156, 92);
                Assert.That(portraits.HasRenderTargets, Is.False, "resolution change releases previous RTs");
                portraits.EnsureTargets();
                Assert.That(portraits.CanvasWidth, Is.EqualTo(BattlePortraits.Columns * (PortraitOutlineMask.MaxCanvasSize + 2)));

                portraits.Clear();
                Assert.That(portraits.HasRenderTargets, Is.False);
                int liveAfter = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
                Assert.That(liveAfter, Is.LessThanOrEqualTo(liveBefore), "no RenderTexture leaked across 20 battles and resizes");
            }
            finally
            {
                portraits.Dispose();
            }
        }

        [Test]
        public void FormatAndMsaaFallbacksStepDownCleanlyWhenFloatOr4xUnavailable()
        {
            // Canvas format: R16G16B16A16_SFloat -> R16G16B16A16_UNorm -> R8G8B8A8_UNorm (all with alpha, linear)
            Assert.That(PortraitOutlineMask.ResolveCanvasFormat((_, _) => true),
                Is.EqualTo(GraphicsFormat.R16G16B16A16_SFloat));
            Assert.That(PortraitOutlineMask.ResolveCanvasFormat((f, _) => f != GraphicsFormat.R16G16B16A16_SFloat),
                Is.EqualTo(GraphicsFormat.R16G16B16A16_UNorm));
            // Missing Blend on SFloat must fall back too (needed for FFX_CHAR_GLASS)
            Assert.That(PortraitOutlineMask.ResolveCanvasFormat((f, u) =>
                    !(f == GraphicsFormat.R16G16B16A16_SFloat && u == GraphicsFormatUsage.Blend)),
                Is.EqualTo(GraphicsFormat.R16G16B16A16_UNorm));
            Assert.That(PortraitOutlineMask.ResolveCanvasFormat((_, _) => false),
                Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));

            // Atlas format: B10G11R11 -> R16G16B16A16_SFloat -> R8G8B8A8_UNorm
            Assert.That(PortraitOutlineMask.ResolveAtlasFormat((_, _) => true),
                Is.EqualTo(GraphicsFormat.B10G11R11_UFloatPack32));
            Assert.That(PortraitOutlineMask.ResolveAtlasFormat((f, _) => f != GraphicsFormat.B10G11R11_UFloatPack32),
                Is.EqualTo(GraphicsFormat.R16G16B16A16_SFloat));
            Assert.That(PortraitOutlineMask.ResolveAtlasFormat((_, _) => false),
                Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));

            // Depth format: D24_S8 -> D32_S8 -> D24 -> D16
            Assert.That(PortraitOutlineMask.ResolveDepthFormat((_, _) => true),
                Is.EqualTo(GraphicsFormat.D24_UNorm_S8_UInt));
            Assert.That(PortraitOutlineMask.ResolveDepthFormat((f, _) => f != GraphicsFormat.D24_UNorm_S8_UInt),
                Is.EqualTo(GraphicsFormat.D32_SFloat_S8_UInt));
            Assert.That(PortraitOutlineMask.ResolveDepthFormat((_, _) => false),
                Is.EqualTo(GraphicsFormat.D16_UNorm));

            // MSAA step-down (always power-of-two, never exceeds target or supported)
            Assert.That(PortraitOutlineMask.ResolveMsaa(0), Is.EqualTo(1));
            Assert.That(PortraitOutlineMask.ResolveMsaa(1), Is.EqualTo(1));
            Assert.That(PortraitOutlineMask.ResolveMsaa(2), Is.EqualTo(2));
            Assert.That(PortraitOutlineMask.ResolveMsaa(3), Is.EqualTo(2));
            Assert.That(PortraitOutlineMask.ResolveMsaa(4), Is.EqualTo(4));
            Assert.That(PortraitOutlineMask.ResolveMsaa(8), Is.EqualTo(4));
        }

        [Test]
        public void DrawListSortsOpaqueBeforeBlendedGlassPreservingSubmeshOrder()
        {
            // Mirrors Rikku (c041: p0 opaque, p1 FFX_CHAR_GLASS, p2..p4 opaque) and m070 (p0 glass, p1..p2 opaque):
            // glass has ZWrite=On and must draw after opaque so it blends over opaque alpha (1.0), not empty backdrop (0.0).
            var draws = new List<BattlePortraits.Draw>
            {
                new BattlePortraits.Draw { Submesh = 0, Queue = 2000 },
                new BattlePortraits.Draw { Submesh = 1, Queue = 3100 },
                new BattlePortraits.Draw { Submesh = 2, Queue = 2000 },
                new BattlePortraits.Draw { Submesh = 3, Queue = 3100 },
                new BattlePortraits.Draw { Submesh = 4, Queue = 2000 },
            };
            BattlePortraits.SortDrawsByQueue(draws);
            Assert.That(draws[0].Submesh, Is.EqualTo(0));
            Assert.That(draws[1].Submesh, Is.EqualTo(2));
            Assert.That(draws[2].Submesh, Is.EqualTo(4));
            Assert.That(draws[3].Submesh, Is.EqualTo(1));
            Assert.That(draws[4].Submesh, Is.EqualTo(3));
        }

        [Test]
        public void RenderSizeNeverOverflowsCanvasSlotAndBoxTapStaysWithinOutputPixel()
        {
            // Output slot larger than MaxCanvasSize (e.g. 8K where Pass allows big up to 512): never overflow canvas cell
            int slot8k = PortraitOutlineMask.CanvasSlotSize(312);
            Assert.That(slot8k, Is.EqualTo(PortraitOutlineMask.MaxCanvasSize));
            Assert.That(PortraitOutlineMask.RenderSize(312, slot8k, false), Is.LessThanOrEqualTo(slot8k));
            Assert.That(PortraitOutlineMask.RenderSize(312, slot8k, true), Is.LessThanOrEqualTo(slot8k));
            Assert.That(PortraitOutlineMask.RenderSize(512, slot8k, false), Is.EqualTo(slot8k));

            // 1080p at 80% UI scale: big=63, canvas=128 (ratio 2.03x) — box tap must stay inside output pixel footprint (no neighbor blur!)
            float q203 = PortraitOutlineMask.BoxTapOffset(128, 63);
            Assert.That(q203, Is.GreaterThan(0f));
            // Half-footprint in canvas texels: q * renderSize + 1.0 (bilinear reach) must equal renderSize / (2 * outputSize)
            Assert.That(q203 * 128f + 1f, Is.EqualTo(128f / (2f * 63f)).Within(1e-4f));
            Assert.That(q203, Is.LessThan(0.25f / 63f), "must not use full 0.25/out offset at 2.03x");

            // 720p at 100% UI scale: big=52, canvas=128 (ratio 2.46x) — exact area match
            float q246 = PortraitOutlineMask.BoxTapOffset(128, 52);
            Assert.That(q246 * 128f + 1f, Is.EqualTo(128f / (2f * 52f)).Within(1e-4f));

            // Exact 4x (ratio 4.0): equals 0.25 / out; >4x (720p 80% small 25->128, 5.12x): capped at 0.25 / out
            Assert.That(PortraitOutlineMask.BoxTapOffset(128, 32), Is.EqualTo(0.25f / 32f).Within(1e-6f));
            Assert.That(PortraitOutlineMask.BoxTapOffset(128, 25), Is.EqualTo(0.25f / 25f).Within(1e-6f));
            // <= 2x: 0 (1-tap bilinear)
            Assert.That(PortraitOutlineMask.BoxTapOffset(156, 78), Is.EqualTo(0f));
            Assert.That(PortraitOutlineMask.BoxTapOffset(256, 156), Is.EqualTo(0f));

            // Gutter-safe clamp pad stays strictly above 0.5 / renderSize so fp32 rounding cannot sample uncleared gutter
            float pad = PortraitOutlineMask.ClampPad(152);
            Assert.That(pad, Is.GreaterThan(0.5f / 152f));
            Assert.That(pad, Is.LessThan(0.51f / 152f));
        }
    }
}
