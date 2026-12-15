// FFXU (lane B402, battle-ui-polish): a fiend's CTB picture is cropped to its drawn pixels with a minimum fill (the
// owner's Mimic: "a tiny dark blob in a big empty circle"), and a dark fiend is lit up. Made-up pictures only.
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PortraitCropTests
    {
        private const int Size = 32;

        /// <summary>A slot read back: drawn (coverage 1) inside the box [x0, x1) × [y0, y1) of pixels, row 0 at the bottom.</summary>
        private static float[] Blob(int x0, int x1, int y0, int y1)
        {
            var a = new float[Size * Size];
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++) a[y * Size + x] = 1;
            return a;
        }

        /// <summary>Where a picture-space point lands after the crop (the crop's centre and radius).</summary>
        private static float After(float p, float shift, float scale) => (p - shift) / scale;

        [Test]
        public void ASmallPictureIsCroppedToItsDrawnPixelsWithAMinimumFill()
        {
            // the owner's Mimic: a blob a quarter of the disc wide, low and right of the middle
            var p = PortraitCrop.Measure(Blob(18, 26, 6, 13), Size);
            Assert.That(p.Count, Is.EqualTo(8 * 7));
            Assert.That(p.AtEdge, Is.False);
            Assert.That(Mathf.Max(p.X1 - p.X0, p.Y1 - p.Y0) / 2, Is.LessThan(PortraitCrop.MinFill), "before: a speck");
            var crop = PortraitCrop.For(p);
            Assert.That(crop.Scale, Is.LessThan(1), "zoomed in");
            float x0 = After(p.X0, crop.X, crop.Scale), x1 = After(p.X1, crop.X, crop.Scale);
            float y0 = After(p.Y0, crop.Y, crop.Scale), y1 = After(p.Y1, crop.Y, crop.Scale);
            float fill = Mathf.Max(x1 - x0, y1 - y0) / 2;
            Assert.That(fill, Is.GreaterThanOrEqualTo(PortraitCrop.MinFill), "after: at least the minimum fill");
            Assert.That(fill, Is.LessThanOrEqualTo(PortraitCrop.TargetFill + 1e-3f), "and not past the target (the rim stays clear)");
            Assert.That(Mathf.Abs(x0 + x1) / 2, Is.LessThan(.05f), "centred across");
            Assert.That(Mathf.Abs(y0 + y1) / 2, Is.LessThan(.05f), "centred up and down");
            Assert.That(Mathf.Max(Mathf.Abs(x0), Mathf.Abs(x1), Mathf.Abs(y0), Mathf.Abs(y1)), Is.LessThanOrEqualTo(1), "inside the picture");
        }

        [Test]
        public void AWellFilledOrCutOrEmptyPictureIsLeftAlone()
        {
            Assert.That(PortraitCrop.For(PortraitCrop.Measure(Blob(4, 28, 3, 29), Size)).IsNone, Is.True, "already fills its disc");
            Assert.That(PortraitCrop.For(PortraitCrop.Measure(Blob(0, 9, 10, 18), Size)).IsNone, Is.True,
                "reaches the picture's edge: more of the fiend is outside, a zoom would lose it");
            Assert.That(PortraitCrop.For(PortraitCrop.Measure(new float[Size * Size], Size)).IsNone, Is.True, "nothing drawn");
            var speck = Blob(15, 17, 15, 17);
            var crop = PortraitCrop.For(PortraitCrop.Measure(speck, Size));
            Assert.That(crop.Scale, Is.GreaterThanOrEqualTo(1 / PortraitCrop.MostZoom - 1e-4f), "a few pixels are zoomed in only so far");
        }

        [Test]
        public void ADarkFiendIsLitUpAndABrightOneIsNot()
        {
            Assert.That(PortraitCrop.Lift(new Color(.25f, .20f, .18f)), Is.GreaterThan(1.3f), "the Mimic's dark brown");
            Assert.That(PortraitCrop.Lift(new Color(.05f, .05f, .06f)), Is.LessThanOrEqualTo(2f), "never blown out");
            Assert.That(PortraitCrop.Lift(new Color(.80f, .75f, .60f)), Is.EqualTo(1f), "a pale fiend as it is");
            Assert.That(PortraitCrop.Lift(new Color(.15f, .50f, .10f)), Is.EqualTo(1f), "a saturated mid-bright one as it is");
        }

        [Test]
        public void ADarkFiendThatWritesLittleAlphaStillCountsAsDrawn()
        {
            // the owner's Mimic: its picture was read as "none" (the plain backdrop kept); a material writing little
            // coverage alpha is drawn where its colour is not the backdrop's
            var back = new Color(.011f, .010f, .014f, 0);
            var pixels = new Color[Size * Size];
            for (int k = 0; k < pixels.Length; k++) pixels[k] = back;
            for (int y = 6; y < 13; y++)
                for (int x = 18; x < 26; x++) pixels[y * Size + x] = new Color(.05f, .035f, .03f, .1f);
            Assert.That(BattlePortraits.Cleared(pixels, Size, out var cleared), Is.True, "an untouched corner gives the backdrop");
            var coverage = new float[pixels.Length];
            for (int k = 0; k < pixels.Length; k++) coverage[k] = BattlePortraits.DrawnCoverage(pixels[k], cleared);
            var p = PortraitCrop.Measure(coverage, Size);
            Assert.That(p.Count, Is.EqualTo(8 * 7), "every drawn pixel, not just the ones with alpha");
            Assert.That(PortraitCrop.For(p).IsNone, Is.False, "and so it is cropped");
            Assert.That(BattlePortraits.DrawnCoverage(back, cleared), Is.EqualTo(0), "the backdrop is not drawn");
        }
    }
}
