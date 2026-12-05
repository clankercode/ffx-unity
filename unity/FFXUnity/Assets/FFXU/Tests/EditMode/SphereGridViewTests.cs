using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B32: the sphere grid view's game-coordinate to screen mapping.</summary>
    public sealed class SphereGridViewTests
    {
        [Test]
        public void ViewMapsGameCoordinatesAroundTheCursorAtTheZoomScale()
        {
            var origin = new UnityEngine.Vector2(640, 380);
            var center = new UnityEngine.Vector2(100, 200);
            Assert.That(SphereGridView.Map(center, center, 0.5f, origin), Is.EqualTo(origin));
            Assert.That(SphereGridView.Map(new UnityEngine.Vector2(110, 190), center, 0.5f, origin),
                Is.EqualTo(origin + new UnityEngine.Vector2(5, -5)));
            Assert.That(SphereGridView.Map(new UnityEngine.Vector2(110, 190), center, 0.125f, origin),
                Is.EqualTo(origin + new UnityEngine.Vector2(1.25f, -1.25f)));
        }
    }
}