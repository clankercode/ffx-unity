// FFXU (lane B155, f11-movie-fill): EditMode tests for MovieSideFill sizing across movie and window aspects.
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MovieViewFillTests
    {
        [Test]
        public void SixteenNineWindowsNeedNoFillAndAllocateNothing()
        {
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3840, 2160) })
            {
                var plan = MovieSideFill.ComputePlan(1280, 720, w, h);
                Assert.That(plan.Needed, Is.False, $"{w}x{h} is 16:9");
                Assert.That(plan.SideBarWidth, Is.Zero, $"{w}x{h}");
                Assert.That(plan.TopBarHeight, Is.Zero, $"{w}x{h}");
                Assert.That(plan.Output, Is.EqualTo(Vector2Int.zero));
            }
        }

        [Test]
        public void UltrawideAndPortraitWindowsComputeProgressivePyramidSizes()
        {
            // 720p FFX stock FMV on 21:9 (2560x1080): 1/2 -> 1/4 -> 1/8 blur, output at 1/4 (320x180)
            var p21 = MovieSideFill.ComputePlan(1280, 720, 2560, 1080);
            Assert.That(p21.Needed, Is.True);
            Assert.That(p21.PictureSize, Is.EqualTo(new Vector2Int(1920, 1080)));
            Assert.That(p21.SideBarWidth, Is.EqualTo(320));
            Assert.That(p21.TopBarHeight, Is.Zero);
            Assert.That(p21.Down1, Is.EqualTo(new Vector2Int(640, 360)));
            Assert.That(p21.Down2, Is.EqualTo(new Vector2Int(320, 180)));
            Assert.That(p21.Blur, Is.EqualTo(new Vector2Int(160, 90)));
            Assert.That(p21.Output, Is.EqualTo(new Vector2Int(320, 180)));

            // 1080p replacement FMV on 32:9 (3840x1080): blur level lands right on 240x135
            var p32 = MovieSideFill.ComputePlan(1920, 1080, 3840, 1080);
            Assert.That(p32.Needed, Is.True);
            Assert.That(p32.PictureSize, Is.EqualTo(new Vector2Int(1920, 1080)));
            Assert.That(p32.SideBarWidth, Is.EqualTo(960));
            Assert.That(p32.Down1, Is.EqualTo(new Vector2Int(960, 540)));
            Assert.That(p32.Down2, Is.EqualTo(new Vector2Int(480, 270)));
            Assert.That(p32.Blur, Is.EqualTo(new Vector2Int(240, 135)));
            Assert.That(p32.Output, Is.EqualTo(new Vector2Int(480, 270)));

            // 16:10 (1920x1200) and portrait (608x1080): top/bottom letterbox bars need fill
            var p1610 = MovieSideFill.ComputePlan(1280, 720, 1920, 1200);
            Assert.That(p1610.Needed, Is.True);
            Assert.That(p1610.SideBarWidth, Is.Zero);
            Assert.That(p1610.TopBarHeight, Is.EqualTo(60));
            Assert.That(p1610.Blur, Is.EqualTo(new Vector2Int(160, 90)));

            var pTall = MovieSideFill.ComputePlan(1280, 720, 608, 1080);
            Assert.That(pTall.Needed, Is.True);
            Assert.That(pTall.TopBarHeight, Is.GreaterThan(300));
            Assert.That(pTall.Output, Is.EqualTo(new Vector2Int(320, 180)));
        }

        [Test]
        public void FourKAndTinySourcesStayBounded()
        {
            // 4K movie caps Down1 to 960x540 so Blur stays at 240x135 (bounded GPU cost)
            var p4k = MovieSideFill.ComputePlan(3840, 2160, 3440, 1440);
            Assert.That(p4k.Needed, Is.True);
            Assert.That(p4k.Down1.x, Is.LessThanOrEqualTo(MovieSideFill.MaxDown1Width));
            Assert.That(p4k.Down1.y, Is.LessThanOrEqualTo(MovieSideFill.MaxDown1Height));
            Assert.That(p4k.Blur, Is.EqualTo(new Vector2Int(240, 135)));

            // Odd and tiny source sizes never collapse to zero
            var odd = MovieSideFill.ComputePlan(853, 481, 2560, 1080);
            Assert.That(odd.Needed, Is.True);
            Assert.That(odd.Blur.x, Is.GreaterThanOrEqualTo(8));
            Assert.That(odd.Blur.y, Is.GreaterThanOrEqualTo(8));

            var invalid = MovieSideFill.ComputePlan(0, 720, 2560, 1080);
            Assert.That(invalid.Needed, Is.False);
        }

        [Test]
        public void FillModeFlagParsesOffLegacyAndDefaultBlur()
        {
            Assert.That(MovieSideFill.ParseMode(null), Is.EqualTo(MovieFillMode.Blur));
            Assert.That(MovieSideFill.ParseMode(""), Is.EqualTo(MovieFillMode.Blur));
            Assert.That(MovieSideFill.ParseMode("on"), Is.EqualTo(MovieFillMode.Blur));
            Assert.That(MovieSideFill.ParseMode("off"), Is.EqualTo(MovieFillMode.Off));
            Assert.That(MovieSideFill.ParseMode("OFF"), Is.EqualTo(MovieFillMode.Off));
            Assert.That(MovieSideFill.ParseMode("none"), Is.EqualTo(MovieFillMode.Off));
            Assert.That(MovieSideFill.ParseMode("legacy"), Is.EqualTo(MovieFillMode.Legacy));
        }

        [Test]
        public void OffModeAndSixteenNineAllocateNoRenderTargets()
        {
            using var fill = new MovieSideFill();
            var tex = new Texture2D(64, 36);
            try
            {
                Assert.That(fill.Present(tex, 1, 2560, 1080, MovieFillMode.Off, MovieView.FillTint), Is.Null);
                Assert.That(fill.HasAllocatedResources, Is.False);
                Assert.That(fill.Present(tex, 1, 1920, 1080, MovieFillMode.Blur, MovieView.FillTint), Is.Null);
                Assert.That(fill.HasAllocatedResources, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }
    }
}
