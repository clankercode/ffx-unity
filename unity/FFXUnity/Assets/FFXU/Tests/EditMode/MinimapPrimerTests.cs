using FFXU.Api;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B297: untaken Al Bhed primers are marked like chests. Every primer's script gives <c>f011</c> the stand
    /// motion and hides it with the event hide bit once its bit of the game's primer flags is set (census:
    /// <c>native/ffx-unity-core/src/primers.rs</c>); the two <c>f011</c> props in the Thunder Plains agency
    /// (<c>kami0100</c>) never get the motion.
    /// </summary>
    public sealed class MinimapPrimerTests
    {
        [Test]
        public void APrimerInItsStandMotionIsMarked() =>
            Assert.That(MapMarkers.Classify(5, "f011", false, 0x500B1000), Is.EqualTo(MarkerKind.Primer));

        [TestCase(0u, Description = "kami0100's f011 props: no motion set")]
        [TestCase(0x500B1001u, Description = "another motion")]
        public void AnF011WithoutTheStandMotionIsNotMarked(uint motion) =>
            Assert.That(MapMarkers.Classify(5, "f011", false, motion), Is.EqualTo(MarkerKind.None));

        [Test]
        public void OnlyAnObjectIsAPrimer() =>
            Assert.That(MapMarkers.Classify(2, "f011", false, 0x500B1000), Is.Not.EqualTo(MarkerKind.Primer));

        /// <summary>bika02's two primers: the untaken one present, the taken one hidden by its script, a far one culled.</summary>
        [Test]
        public void ATakenPrimerIsLeftOutAndAFarOneKept()
        {
            var primer = new Actor { Kind = 5, Model = "f011", Motion = 0x500B1000, Alpha = 1 };
            primer.World[0] = primer.World[5] = primer.World[10] = 1;
            Assert.That(MapMarkers.Present(primer), Is.True, "untaken");
            primer.Hidden = 8;
            Assert.That(MapMarkers.Present(primer), Is.True, "untaken, culled by distance");
            primer.Hidden = 1;
            Assert.That(MapMarkers.Present(primer), Is.False, "taken: Native_ChrHide 1");
        }

        [Test]
        public void PrimersPinLikeChestsWithTheirOwnShapeColourAndLegendRow()
        {
            var primer = MapMarker.Of(MarkerKind.Primer, Vector3.zero);
            var chest = MapMarker.Of(MarkerKind.Chest, Vector3.zero);
            Assert.That(primer.Pinned, Is.True, "an untaken primer pins to the rim like a closed chest");
            Assert.That(primer.Layer, Is.EqualTo(chest.Layer));
            Assert.That(MapMarkers.Shape(MarkerKind.Primer), Is.Not.EqualTo(MapMarkers.Shape(MarkerKind.Chest)));
            Assert.That(MapMarkers.Colour(MarkerKind.Primer), Is.Not.EqualTo(MapMarkers.Colour(MarkerKind.Chest)));
            Assert.That(MapView.LegendKinds, Does.Contain(MarkerKind.Primer));
        }
    }
}
