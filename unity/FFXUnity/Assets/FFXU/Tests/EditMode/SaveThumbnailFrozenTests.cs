using FFXU.Runtime.Saves;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B140: a picture frozen in this run is shown from the pixels kept beside its PNG (until then the main thread
    /// decoded the PNG in every quick save's toast frame, 1.4-1.7 ms); any other picture is still decoded, the two newest
    /// are kept, and a picture is known by its own bytes.
    /// </summary>
    public sealed class SaveThumbnailFrozenTests
    {
        private static Color32[] Colours(byte seed)
        {
            var colours = new Color32[SaveThumbnail.Width * SaveThumbnail.Height];
            for (int i = 0; i < colours.Length; i++)
                colours[i] = new Color32((byte)(seed + i), (byte)(seed * 3 + i / 7), (byte)(i * 5), (byte)(i / 3));
            return colours;
        }

        private static byte[] Bytes(Color32[] colours)
        {
            var bytes = new byte[colours.Length * 4];
            for (int i = 0; i < colours.Length; i++)
            {
                bytes[i * 4] = colours[i].r; bytes[i * 4 + 1] = colours[i].g;
                bytes[i * 4 + 2] = colours[i].b; bytes[i * 4 + 3] = colours[i].a;
            }
            return bytes;
        }

        /// <summary>A picture as the worker in <see cref="SaveThumbnail.Freeze"/> has it: its PNG and its pixels.</summary>
        private static (byte[] Png, byte[] Pixels) Frozen(byte seed)
        {
            var colours = Colours(seed);
            var texture = new Texture2D(SaveThumbnail.Width, SaveThumbnail.Height, TextureFormat.RGBA32, false);
            texture.SetPixels32(colours);
            texture.Apply(false);
            byte[] png = ImageConversion.EncodeToPNG(texture);
            Object.DestroyImmediate(texture);
            return (png, Bytes(colours));
        }

        private static byte[] BytesOf(Texture2D? texture)
        {
            Assert.That(texture, Is.Not.Null);
            try { return Bytes(texture!.GetPixels32()); }
            finally { Object.DestroyImmediate(texture); }
        }

        [Test]
        public void AFrozenPictureIsShownFromItsKeptPixels()
        {
            var (png, pixels) = Frozen(11);
            SaveThumbnail.KeepFrozen(png, pixels);
            Assert.That(SaveThumbnail.FrozenPixels(png), Is.SameAs(pixels));
            Assert.That(BytesOf(SaveThumbnail.Decode(png)), Is.EqualTo(pixels), "as they were frozen, alpha included");
        }

        [Test]
        public void TheKeptPixelsAreWhatThePngDecodesTo()
        {
            var (png, pixels) = Frozen(23);
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(decoded, png, false), Is.True);
                Assert.That(Bytes(decoded.GetPixels32()), Is.EqualTo(pixels));
            }
            finally { Object.DestroyImmediate(decoded); }
        }

        [Test]
        public void APictureNotFrozenHereIsStillDecoded()
        {
            var (png, pixels) = Frozen(5);
            Assert.That(SaveThumbnail.FrozenPixels(png), Is.Null, "nothing was kept beside this one");
            Assert.That(BytesOf(SaveThumbnail.Decode(png)), Is.EqualTo(pixels));
        }

        [Test]
        public void OnlyTheTwoNewestPicturesAreKeptAndOnlyByTheirOwnBytes()
        {
            var first = Frozen(1); var second = Frozen(2); var third = Frozen(3);
            SaveThumbnail.KeepFrozen(first.Png, first.Pixels);
            SaveThumbnail.KeepFrozen(second.Png, second.Pixels);
            SaveThumbnail.KeepFrozen(third.Png, third.Pixels);
            Assert.That(SaveThumbnail.FrozenPixels(first.Png), Is.Null, "the oldest is let go");
            Assert.That(SaveThumbnail.FrozenPixels(second.Png), Is.SameAs(second.Pixels));
            Assert.That(SaveThumbnail.FrozenPixels(third.Png), Is.SameAs(third.Pixels));
            Assert.That(SaveThumbnail.FrozenPixels((byte[])third.Png.Clone()), Is.Null, "a copy of the PNG is another picture");
        }

        [Test]
        public void APictureOfAnotherSizeIsNotShown()
        {
            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            texture.SetPixels32(new Color32[64 * 64]);
            texture.Apply(false);
            byte[] png = ImageConversion.EncodeToPNG(texture);
            Object.DestroyImmediate(texture);
            SaveThumbnail.KeepFrozen(png, new byte[64 * 64 * 4]);
            Assert.That(SaveThumbnail.Decode(png), Is.Null, "kept or not: a toast shows the thumbnail's size");
            Assert.That(SaveThumbnail.Decode(null), Is.Null);
        }
    }
}
