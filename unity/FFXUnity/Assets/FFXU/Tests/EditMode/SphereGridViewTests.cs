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

        [Test]
        public void PanelRowsUseTheGamesNameOrTheirOwnId()
        {
            // Menu-text panels 6/7/9/10/11 use the native name (MsMenuGetText(9, B)).
            Assert.That(SphereGridView.RowName(7, 0x11, 0x1f, "Use", "", ""), Is.EqualTo("Use"));
            Assert.That(SphereGridView.RowName(6, 0, 0x1e, "Move", "", ""), Is.EqualTo("Move"));
            Assert.That(SphereGridView.RowName(11, 0, 0x2c, "Yes", "", ""), Is.EqualTo("Yes"));
            Assert.That(SphereGridView.RowName(9, 0, 0x2c, "", "", ""), Is.EqualTo("#44"));
            // The item panel uses item id B; the ability lists use command id A.
            Assert.That(SphereGridView.RowName(8, 0, 0x2049, "", "", "Ability Sphere"), Is.EqualTo("Ability Sphere"));
            Assert.That(SphereGridView.RowName(8, 0, 0xff, "", "", ""), Is.EqualTo(""));
            Assert.That(SphereGridView.RowName(3, 0x3001, 1, "", "Cheer", ""), Is.EqualTo("Cheer"));
            Assert.That(SphereGridView.RowName(2, 0x3001, 1, "", "", ""), Is.EqualTo("#12289"));
            // No guessed labels for other panels.
            Assert.That(SphereGridView.RowName(1, 0, 9, "", "", ""), Is.EqualTo("#9"));
            Assert.That(SphereGridView.RowName(1, 0, 0, "", "", ""), Is.EqualTo(""));
        }
    }
}