using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B88 (<c>sky-toggle</c>): what counts as sky, and the <c>--no-sky</c> flag. The bounds are the imported maps'
    /// own (mesh bounds in map units, read from the import on 2026-12-06), rounded.
    /// </summary>
    public sealed class SkyToggleTests
    {
        private static Bounds Box(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            var b = new Bounds(); b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1)); return b;
        }

        [Test]
        public void BesaidFallsCloudDomeIsSkyThoughTheGameDoesNotMarkIt()
        {
            // bsil05 (Besaid falls): no m_DObjKind 1 mesh; its UV-scrolled dome, upper and lower half, in a room 561 wide
            Assert.That(SkyToggle.IsSky(false, true, false, Box(-227, 28, -227, 228, 172, 227), 561), Is.True);
            Assert.That(SkyToggle.IsSky(false, true, false, Box(-227, -5, -228, 228, 28, 228), 561), Is.True);
        }

        [Test]
        public void FarBackgroundDomesAreSky()
        {
            // bsil06's kind-1 cloud dome; Zanarkand's (znkd14) kind-1 dome; bjyt00's kind-1 mountains ring
            Assert.That(SkyToggle.IsSky(true, true, false, Box(-450, -41, -450, 450, 245, 450), 1151), Is.True);
            Assert.That(SkyToggle.IsSky(true, false, false, Box(-3339, -1698, -3339, 3339, 1373, 3339), 6678), Is.True);
            Assert.That(SkyToggle.IsSky(true, false, false, Box(-548, -61, -548, 548, 174, 548), 1100), Is.True);
        }

        [Test]
        public void WaterAndFlatPlanesInTheFarClassAreKept()
        {
            // bsil07's kind-1 sea (water shader), bsil06's kind-1 flat plane at y -112, slik02's wave plane
            Assert.That(SkyToggle.IsSky(true, false, true, Box(-476, -102, -476, 476, -98, 476), 952), Is.False);
            Assert.That(SkyToggle.IsSky(true, false, false, Box(-552, -112, -552, 552, -112, 552), 1151), Is.False);
            Assert.That(SkyToggle.IsSky(true, false, true, Box(-883, -1, -883, 883, -1, 883), 1766), Is.False);
        }

        [Test]
        public void DistantSceneryInTheFarClassIsKept()
        {
            // znkd04's kind-1 city pieces: small next to the room (3685 wide)
            Assert.That(SkyToggle.IsSky(true, false, false, Box(-300, -12, -300, 260, 25, 290), 3685), Is.False);
            Assert.That(SkyToggle.IsSky(true, false, false, Box(-170, -133, -170, 170, 132, 170), 3685), Is.False);
        }

        [Test]
        public void ScrolledSceneryAwayFromTheMiddleOrSmallIsKept()
        {
            // bsil00's four UV-scrolled side pieces (half the room, off centre); a small scrolled waterfall sheet
            Assert.That(SkyToggle.IsSky(false, true, false, Box(-78, -1, -310, 298, 211, 0), 734), Is.False);
            Assert.That(SkyToggle.IsSky(false, true, false, Box(-14, -20, -14, 15, 60, 15), 561), Is.False);
            // an unmarked, unscrolled dome-sized mesh (a cliff ring) is not sky either
            Assert.That(SkyToggle.IsSky(false, false, false, Box(-227, -5, -227, 228, 172, 227), 561), Is.False);
        }

        [Test]
        public void DegenerateInputsAreNotSky()
        {
            Assert.That(SkyToggle.IsSky(true, true, false, Box(0, 0, 0, 0, 0, 0), 100), Is.False);
            Assert.That(SkyToggle.IsSky(true, true, false, Box(-50, 0, -50, 50, 50, 50), 0), Is.False);
        }

        [Test]
        public void NoSkyFlagParsesExactly()
        {
            Assert.That(SkyToggle.ParseFlag(new[] { "player", "--devsave=11", "--no-sky" }), Is.True);
            Assert.That(SkyToggle.ParseFlag(new[] { "player", "--devsave=11" }), Is.False);
            Assert.That(SkyToggle.ParseFlag(new[] { "player", "--no-sky=1", "--no-skyline" }), Is.False);
        }

        [Test]
        public void ClearColourFollowsTheToggleLiveAndCountsChanges()
        {
            bool was = SkyToggle.Hidden;
            try
            {
                var look = new Color(.2f, .4f, .8f);
                SkyToggle.Hidden = false;
                int v = SkyToggle.Version;
                Assert.That(SkyToggle.Background(look), Is.EqualTo(look));
                SkyToggle.Hidden = true;
                Assert.That(SkyToggle.Version, Is.EqualTo(v + 1));
                Assert.That(SkyToggle.Background(look), Is.EqualTo(SkyToggle.Clear.gamma), "as the look's colour, in gamma");
                SkyToggle.Hidden = true; // no change, no new version
                Assert.That(SkyToggle.Version, Is.EqualTo(v + 1));
                // neutral grey: equal channels, opaque, neither black nor bright
                var c = SkyToggle.Clear;
                Assert.That(c.r, Is.EqualTo(c.g).And.EqualTo(c.b));
                Assert.That(c.a, Is.EqualTo(1f));
                Assert.That(c.r, Is.InRange(.15f, .35f));
            }
            finally { SkyToggle.Hidden = was; }
        }

        [Test]
        public void ApplyHidesAndRestoresTheSkyRenderers()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bool was = SkyToggle.Hidden;
            try
            {
                var list = new System.Collections.Generic.List<Renderer> { go.GetComponent<Renderer>(), null };
                SkyToggle.Hidden = true; SkyToggle.Apply(list);
                Assert.That(list[0].forceRenderingOff, Is.True);
                Assert.That(list[0].enabled, Is.True, "enabled is left to its owners");
                SkyToggle.Hidden = false; SkyToggle.Apply(list);
                Assert.That(list[0].forceRenderingOff, Is.False);
            }
            finally { SkyToggle.Hidden = was; Object.DestroyImmediate(go); }
        }
    }
}
