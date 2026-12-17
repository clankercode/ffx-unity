using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    // lane B503 decal-flicker: the lead's directive — near=1 alone cannot keep the 52 m layers apart
    // (a 1e-4 gap spans 0.62 depth steps even there), so coplanar layers must draw in the game's layer
    // order with a per-renderer depth offset. These tests pin that order: layers 1e-4 apart at 52 m keep
    // their order, single-order and unshared-plane clusters keep no offset, and one rank clears the
    // depth step comfortably at every measured camera distance.
    public class CoplanarBiasTests
    {
        static long Key(float offset) => CoplanarBias.PlaneKey(new Vector3(0, 0, 1), offset);

        // the lead's case: layers 1e-4 apart at 52 m keep their order — the later layer (bigger game
        // render order) gets the bigger offset, and the separation clears the depth step there.
        [Test]
        public void LayersTenToTheMinusFourApartAt52MetresKeepTheirOrder()
        {
            long wall = Key(51.7f), glyph = Key(51.7f + 1e-4f);
            Assert.AreEqual(wall, glyph, "a 1e-4 layer gap sits in one quantized plane cluster");
            var biases = CoplanarBias.Biases(new[] { wall, wall }, new[] { 100L, 200L });
            Assert.That(biases[1], Is.GreaterThan(biases[0]), "the later game layer offsets in front");
            double step = StateView3D.DepthBufferStep(1f, 52f);
            Assert.That((biases[1] - biases[0]) / step, Is.GreaterThan(3),
                "one rank separates the layers by more than three depth steps at 52 m with near 1");
        }

        // omeg00's actual glyph wall: the widest near-coplanar gap the census found is 0.0005 —
        // still one quantized cluster, so both layers are offset and keep the game's order.
        [Test]
        public void TheGlyphWallGapIsOneClusterAndKeepsItsOrder()
        {
            long wall = Key(51.7f), glyph = Key(51.7f + 0.0005f);
            Assert.AreEqual(wall, glyph);
            var biases = CoplanarBias.Biases(new[] { wall, wall }, new[] { 100L, 200L });
            Assert.That(biases[0], Is.GreaterThan(0f));
            Assert.That(biases[1], Is.GreaterThan(biases[0]));
        }

        // a cluster whose layers share one game order needs no offset — nothing can fight.
        [Test]
        public void ASingleOrderClusterTakesNoBias() =>
            Assert.AreEqual(new[] { 0f, 0f }, CoplanarBias.Biases(new[] { Key(1f), Key(1f) }, new[] { 7L, 7L }));

        // layers on genuinely different planes never share a cluster, so no offset: planes a bucket apart
        // (0.2 m > the 0.1 m bucket) or with a different orientation
        [Test]
        public void UnsharedPlanesTakeNoBias()
        {
            var biases = CoplanarBias.Biases(new[] { Key(1f), Key(1.2f), CoplanarBias.PlaneKey(new Vector3(1, 0, 0), 1f) },
                new[] { 100L, 200L, 300L });
            Assert.AreEqual(new[] { 0f, 0f, 0f }, biases);
        }

        // one rank clears two depth steps at the measured camera distances, both near planes —
        // the census margin after the fix, uniform for every room whatever its depth steps
        // (the tightest: 3.10 steps at 52 m with near 0.5; the game camera's near 1: 6.20 there).
        [TestCase(52f, .5f, 2)]
        [TestCase(52f, 1f, 6)]
        [TestCase(27f, .5f, 2)]
        [TestCase(27f, 1f, 2)]
        [TestCase(7f, .5f, 2)]
        [TestCase(7f, 1f, 2)]
        public void OneRankClearsTheDepthStep(float distance, float near, int atLeast)
        {
            double steps = CoplanarBias.BiasPerRank / StateView3D.DepthBufferStep(near, distance);
            Assert.That(steps, Is.GreaterThan(atLeast), $"1 mm at {distance} m near {near} spans {steps:0.0} steps");
        }

        // the plane quantization matches the census: canonical sign means opposite normals are one plane.
        [Test]
        public void OppositeNormalsAreOnePlane() =>
            Assert.AreEqual(CoplanarBias.PlaneKey(new Vector3(0, 0, 1), 5f),
                CoplanarBias.PlaneKey(new Vector3(0, 0, -1), -5f));
    }
}
