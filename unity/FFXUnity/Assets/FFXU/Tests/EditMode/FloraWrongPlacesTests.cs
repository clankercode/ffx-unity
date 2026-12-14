// Lane B295 (flora-wrong-places): no Remastered greenery on desert sand or in roofed stone tunnels, and generated
// flora never fills the camera's view. One test per rule; each fails without its change.
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FloraWrongPlacesTests
    {
        private const int Size = 64;

        // a flat colour with per-texel noise of +-amp on every channel (same xorshift as FoliageRulesTests)
        private static FoliageMeasures Measure(byte r, byte g, byte b, int amp, uint seed = 2463534242u)
        {
            var texels = new Color32[Size * Size];
            uint rng = seed;
            for (int i = 0; i < texels.Length; i++)
            {
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                int n = (int)(rng % (uint)(2 * amp + 1)) - amp;
                texels[i] = new Color32((byte)Mathf.Clamp(r + n, 0, 255), (byte)Mathf.Clamp(g + n, 0, 255),
                    (byte)Mathf.Clamp(b + n, 0, 255), 255);
            }
            var m = new FoliageMeasures { Cut = false, Water = false, UprightShare = .03f, Triangles = 400 };
            FoliageRules.MeasureTexture(texels, Size, .5f, ref m);
            return m;
        }

        private static FoliageMeasures Dune() => Measure(168, 148, 100, 10);

        [Test]
        public void SunlitDuneSandIsASandSurface()
        {
            var sand = Dune();
            Assert.That(sand.SandShare, Is.GreaterThan(.95f), "dune texels are sand-coloured");
            Assert.That(sand.MeanLum, Is.InRange(.5f, .65f));
            Assert.IsTrue(FoliageRules.IsSandSurface(sand), "the Oasis dunes (bika00) are sand");
        }

        [Test]
        public void DirtGrassAndStoneAreNotSand()
        {
            Assert.IsFalse(FoliageRules.IsSandSurface(Measure(75, 65, 49, 8)), "dark shaded dirt");
            Assert.IsFalse(FoliageRules.IsSandSurface(Measure(120, 105, 70, 8)), "dim path dirt (mihn06, lum .41)");
            Assert.IsFalse(FoliageRules.IsSandSurface(Measure(60, 120, 40, 10)), "green grass");
            Assert.IsFalse(FoliageRules.IsSandSurface(Measure(120, 118, 112, 10)), "grey stone");
            var wetSand = Dune(); wetSand.Water = true;
            Assert.IsFalse(FoliageRules.IsSandSurface(wetSand), "water is never ground");
            var unmeasured = new FoliageMeasures { Triangles = 10 };
            Assert.IsFalse(FoliageRules.IsSandSurface(unmeasured), "no texture, no verdict");
        }

        [Test]
        public void SandNeverTakesMossButDirtStillDoes()
        {
            var sand = Dune();
            var dirt = Measure(120, 105, 70, 8);
            Assert.IsFalse(FloraMoss.IsCandidate(sand, 0f, 1f, Vector4.zero, 40f), "dune sand refuses moss");
            Assert.IsTrue(FloraMoss.IsCandidate(sand, 0f, 1f, Vector4.zero, 40f, refuseSand: false),
                "dev --flora-legacy-b295 gives the old moss back");
            Assert.IsTrue(FloraMoss.IsCandidate(dirt, 0f, 1f, Vector4.zero, 40f), "dirt keeps its moss");
        }

        [Test]
        public void ADesertIsASandFloorWithNoGrassGround()
        {
            Assert.IsTrue(FloraBiomeRules.IsDesertRoom(9690f, 9786f, 0), "the Oasis (bika00): 99% sand floor");
            Assert.IsFalse(FloraBiomeRules.IsDesertRoom(9690f, 9786f, 1), "grass ground makes it green (Besaid beach)");
            Assert.IsFalse(FloraBiomeRules.IsDesertRoom(3900f, 9786f, 0), "40% sand floor is a beach path, not a desert");
            Assert.IsFalse(FloraBiomeRules.IsDesertRoom(0f, 0f, 0), "no level floor measured");
        }

        [Test]
        public void SeaFloraOnlyUnderOpenWater()
        {
            Assert.IsFalse(FloraBiomeRules.AllowsSeaFlora(.04f, 1f, false), "Via Purifico (bvyt10): roofed stone tunnel");
            Assert.IsFalse(FloraBiomeRules.AllowsSeaFlora(.04f, 0f, false), "still air, no sky (bvyt09)");
            Assert.IsFalse(FloraBiomeRules.AllowsSeaFlora(.55f, .9f, true), "enclosed room with a sky box");
            Assert.IsTrue(FloraBiomeRules.AllowsSeaFlora(.55f, 0f, true), "Besaid lagoon");
            Assert.IsTrue(FloraBiomeRules.AllowsSeaFlora(.48f, .84f, false), "windy open room with no sky box");
        }

        [Test]
        public void EveryFloraShaderFadesItemsThatFillTheView()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look");
            string hlsl = File.ReadAllText(Path.Combine(root, "Foliage", "Foliage.hlsl"));
            StringAssert.Contains("float FloraViewFade(", hlsl);
            StringAssert.Contains("UNITY_MATRIX_P[1][1]", hlsl, "the fade follows the drawing camera's lens");
            string[] shaders =
            {
                Path.Combine("Foliage", "Resources", "FoliageGrass.shader"),
                Path.Combine("Flora", "Resources", "FloraBush.shader"),
                Path.Combine("Flora", "Resources", "FloraCover.shader"),
                Path.Combine("Flora", "Resources", "FloraDetail.shader"),
                Path.Combine("Flora", "Resources", "FloraJointPlant.shader"),
                Path.Combine("Flora", "Resources", "FloraUnderwater.shader"),
            };
            foreach (string s in shaders)
                StringAssert.Contains("FloraViewFade(", File.ReadAllText(Path.Combine(root, s)), s);
        }

        [Test]
        public void DryFloorBeneathUpperPoolGetsNoUnderwaterFlora()
        {
            // Lane B369 (owner report 1034, mtgz07): upper cave pool water at y = +51.1 with its own seabed rock
            // at y = +10, and a dry lower cave walkway directly below at y = -117.
            var waterSurface = new FloraUnderwater.WaterSurface();
            waterSurface.AddMesh(
                new[]
                {
                    new Vector3(0, 51.1f, 0), new Vector3(0, 51.1f, 120),
                    new Vector3(120, 51.1f, 120), new Vector3(120, 51.1f, 0),
                },
                new[] { 0, 1, 2, 0, 2, 3 },
                Matrix4x4.identity);

            var upperSeabed = new FloraUnderwater.ExtractedSeabedPart
            {
                Verts = new[]
                {
                    new Vector3(0, 10f, 0), new Vector3(0, 10f, 120),
                    new Vector3(120, 10f, 120), new Vector3(120, 10f, 0),
                },
                Norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                Cols = new[] { Color.white, Color.white, Color.white, Color.white },
                OpaqueSubmeshes = new List<(int[], Vector4)> { (new[] { 0, 1, 2, 0, 2, 3 }, Vector4.one) },
                ToWorld = Matrix4x4.identity,
                MinY = 10f,
                MaxY = 10f,
            };

            var dryLowerTunnel = new FloraUnderwater.ExtractedSeabedPart
            {
                Verts = new[]
                {
                    new Vector3(10, -117f, 10), new Vector3(10, -117f, 110),
                    new Vector3(110, -117f, 110), new Vector3(110, -117f, 10),
                },
                Norms = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                Cols = new[] { Color.white, Color.white, Color.white, Color.white },
                OpaqueSubmeshes = new List<(int[], Vector4)> { (new[] { 0, 1, 2, 0, 2, 3 }, Vector4.one) },
                ToWorld = Matrix4x4.identity,
                MinY = -117f,
                MaxY = -117f,
            };

            var data = FloraUnderwater.ComputeData(
                new[] { upperSeabed, dryLowerTunnel },
                51.1f, Rect.MinMaxRect(0, 0, 120, 120), true, waterSurface);

            int upperCount = 0, lowerCount = 0;
            foreach (var item in data.AllItems)
            {
                if (item.Position.y > 0f) upperCount++;
                else if (item.Position.y < -50f) lowerCount++;
            }
            Assert.That(upperCount, Is.GreaterThan(50), "the real upper-pool seabed keeps its underwater flora");
            Assert.That(lowerCount, Is.EqualTo(0), "a dry floor separated from upper water by solid rock gets zero underwater flora");
        }

        [Test]
        public void GagazetCavesAreIndoorsWithNoSeaFlora()
        {
            var cave6 = FoliageWindTable.ForRoom("/map/mtgz/mtgz06/");
            var cave7 = FoliageWindTable.ForRoom("/map/mtgz/mtgz07/");
            var trail = FoliageWindTable.ForRoom("/map/mtgz/mtgz00/");
            Assert.That(cave6.Strength, Is.LessThanOrEqualTo(FloraBiomeRules.IndoorWindMax), "mtgz06 Mountain Cave is indoors");
            Assert.That(cave7.Strength, Is.LessThanOrEqualTo(FloraBiomeRules.IndoorWindMax), "mtgz07 Submerged Passage is indoors");
            Assert.That(trail.Strength, Is.GreaterThan(0.5f), "mtgz00 open mountain trail keeps ExposedWind");
            Assert.IsFalse(FloraBiomeRules.AllowsSeaFlora(cave6.Strength, 0f, false), "mtgz06 refuses sea flora even if ceiling probe is absent");
            Assert.IsFalse(FloraBiomeRules.AllowsSeaFlora(cave7.Strength, 0f, false), "mtgz07 refuses sea flora even if ceiling probe is absent");
        }
    }
}
