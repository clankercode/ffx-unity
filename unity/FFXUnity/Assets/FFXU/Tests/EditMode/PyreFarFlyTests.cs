// FFXU (lane B249 farplane-look): a far field pyrefly's glow follows its card; a near one is as before.
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PyreFarFlyTests
    {
        [Test]
        public void ANearFlysGlowIsAsBeforeAndAFarOneFollowsItsCard()
        {
            void Glow(float cardPx, float size, float quad, float extent)
            {
                PyreSmokeMath.PlacedGlow(cardPx * 4.4f, size, farFlyFade: true, out float halfPx, out float scale);
                Assert.That(halfPx, Is.EqualTo(quad).Within(1e-4f), $"quad at {cardPx} px, size {size}");
                Assert.That(scale, Is.EqualTo(extent).Within(1e-4f), $"extent at {cardPx} px, size {size}");
            }
            // as before this lane: the quad 13..34 px, the scale 20..32
            Glow(4f, 1f, 17.6f, 20f);
            Glow(20f, 1f, 34f, 32f);
            Glow(5f, 2f, 22f, 20f);
            // far: the quad is the card's own size and never under 1.5 px; the scale stays where the floor put it
            Glow(0.5f, 1f, 2.2f, 20f);
            Glow(0.1f, 1f, 1.5f, 20f);
            Glow(0.25f, 2f, 1.5f, 20f);
            Glow(0.5f, 0.5f, 2.2f, 21.6667f);
            Assert.That(PyreSmokeMath.LightQuadYScale(PyreSmoke.PlacedKind, 100f), Is.EqualTo(PyreSmokeMath.LightQuadYScale(1f, 100f)),
                "a placed fly's quad is a normal light quad to the y scale");
        }
    }
}
