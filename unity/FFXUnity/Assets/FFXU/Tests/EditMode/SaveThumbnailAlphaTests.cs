using NUnit.Framework;
using FFXU.Runtime.Saves;

namespace FFXU.Tests
{
    /// <summary>Save thumbnails are opaque: the camera picture's alpha left parts of the owner's quicksaves see-through.</summary>
    public sealed class SaveThumbnailAlphaTests
    {
        [Test]
        public void EveryPixelBecomesOpaqueAndColoursStay()
        {
            var rgba = new byte[] { 10, 20, 30, 0, 40, 50, 60, 128, 70, 80, 90, 255 };
            SaveThumbnail.Opaque(rgba);
            Assert.That(rgba, Is.EqualTo(new byte[] { 10, 20, 30, 255, 40, 50, 60, 255, 70, 80, 90, 255 }));
        }
    }
}
