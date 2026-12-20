using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane R6: the rules that recognise plants, and the per-vertex bend weights.</summary>
    public sealed class FoliageRulesTests
    {
        private static FoliageMeasures Leafy() => new FoliageMeasures
        {
            Cut = true, TwoSided = true, CutShare = .4f, Ragged = 8, GreenShare = .9f, YellowGreenShare = .95f,
            Saturation = .5f, UprightShare = .3f, Height = 2, Triangles = 100,
        };

        [Test]
        public void ACutRaggedGreenCardIsALeaf() => Assert.AreEqual(FoliageKind.Leaf, FoliageRules.Classify(Leafy()));

        [Test]
        public void AnUprightLowGreenCardIsGrass()
        {
            var m = Leafy(); m.UprightShare = .8f; m.Height = 3;
            Assert.AreEqual(FoliageKind.Grass, FoliageRules.Classify(m));
        }

        [Test]
        public void ATallUprightCardIsALeafNotGrass()
        {
            // a 15 m tree billboard is upright and green, never grass
            var m = Leafy(); m.UprightShare = .8f; m.Height = 15;
            Assert.AreEqual(FoliageKind.Leaf, FoliageRules.Classify(m));
        }

        [Test]
        public void AnUnderwaterColouredCoralCardIsASeaPlant()
        {
            var m = Leafy();
            m.TwoSided = false; m.UnderWater = true; m.GreenShare = 0; m.YellowGreenShare = 0; m.Saturation = .52f;
            Assert.AreEqual(FoliageKind.SeaPlant, FoliageRules.Classify(m));
            // the same card above water is left alone (not mistaken for a plant)
            m.UnderWater = false;
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(m));
        }

        [Test]
        public void ABrownTwoSidedRaggedCardIsAFrond()
        {
            var m = Leafy(); m.GreenShare = 0; m.YellowGreenShare = .05f; m.Saturation = .45f;
            Assert.AreEqual(FoliageKind.Frond, FoliageRules.Classify(m));
        }

        [Test]
        public void AGreyCutCardIsNothing()
        {
            // a seagull's wing, a grey cloth: cut, ragged and two-sided, but no colour
            var m = Leafy(); m.GreenShare = 0; m.YellowGreenShare = 0; m.Saturation = .08f;
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(m));
        }

        [Test]
        public void AStraightCutIsNotFoliage()
        {
            // a fence or a window: cut, green, but its edge is straight
            var m = Leafy(); m.Ragged = 1;
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(m));
        }

        [Test]
        public void LevelGreenUncutGroundIsGround()
        {
            var m = new FoliageMeasures { Cut = false, GreenShare = .6f, YellowGreenShare = .9f, Saturation = .45f, UprightShare = .05f, Triangles = 300 };
            Assert.AreEqual(FoliageKind.Ground, FoliageRules.Classify(m));
        }

        [Test]
        public void PaleGreenClothIsNotGround()
        {
            var m = new FoliageMeasures { Cut = false, GreenShare = .9f, YellowGreenShare = .9f, Saturation = .2f, UprightShare = .3f, Triangles = 300 };
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(m));
        }

        [Test]
        public void StripedRugOrStallMatIsNotGrassGround()
        {
            // lane B100: Kilika merchant's stall rug (ptkl02 #64) and striped green awnings/mats have strong horizontal/vertical
            // border bands (AxisStructure >= 0.42), whereas organic soil/grass noise stays low (<= 0.35).
            const int size = 32;
            var rug = new Color32[size * size];
            var soil = new Color32[size * size];
            uint rng = 12345u;
            for (int y = 0; y < size; y++)
            {
                bool band = y < 6 || y >= size - 6 || y == 14 || y == 15;
                for (int x = 0; x < size; x++)
                {
                    rug[y * size + x] = band ? new Color32(165, 175, 110, 255) : new Color32(55, 110, 42, 255);
                    rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                    byte v = (byte)(70 + (rng & 63));
                    soil[y * size + x] = new Color32((byte)(v * .65f), (byte)Mathf.Min(255, v * 1.15f), (byte)(v * .38f), 255);
                }
            }
            var rugM = new FoliageMeasures { Cut = false, UprightShare = .05f, Triangles = 96 };
            FoliageRules.MeasureTexture(rug, size, .5f, ref rugM);
            Assert.That(rugM.AxisStructure, Is.GreaterThanOrEqualTo(FoliageRules.GroundMaxAxisStructure), "striped rug has high axis structure");
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(rugM), "green rug/mat is never grassy ground");

            var soilM = new FoliageMeasures { Cut = false, UprightShare = .05f, Triangles = 96 };
            FoliageRules.MeasureTexture(soil, size, .5f, ref soilM);
            Assert.That(soilM.AxisStructure, Is.LessThan(FoliageRules.GroundMaxAxisStructure), "organic grass noise has low axis structure");
            Assert.That(soilM.MirrorSymmetry, Is.LessThan(FoliageRules.GroundMaxMirrorSymmetry), "organic grass noise has low bilateral symmetry");
            Assert.AreEqual(FoliageKind.Ground, FoliageRules.Classify(soilM), "organic green soil remains grassy ground");

            // lane B100: bilateral chevron carpets (ptkl13 #60, ptkl16 #63) have low axis structure because their
            // stripes are diagonal, but strong bilateral mirror correlation (>= 0.53)
            var chevron = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int dx = Mathf.Abs(x - size / 2);
                    bool stripe = Mathf.Abs(y - (8 + dx)) <= 2;
                    chevron[y * size + x] = stripe ? new Color32(190, 165, 85, 255) : new Color32(55, 110, 42, 255);
                }
            var chevronM = new FoliageMeasures { Cut = false, UprightShare = .10f, Triangles = 48 };
            FoliageRules.MeasureTexture(chevron, size, .5f, ref chevronM);
            Assert.That(chevronM.MirrorSymmetry, Is.GreaterThanOrEqualTo(FoliageRules.GroundMaxMirrorSymmetry), "bilateral chevron carpet scores high on mirror symmetry");
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(chevronM), "chevron carpet is never grassy ground");
        }

        [Test]
        public void GrassFadingToDirtAlongOneAxisStaysGround()
        {
            // review of lane B100: Mi'ihen's flowered grass (mihn05) and the Moonflow's grass-to-dirt edges (genk00, genk16)
            // fade along one axis, so their row or column means carry most of the variance (AxisStructure >= 0.42) and a
            // one-axis flip of a one-axis fade looks "symmetric". They have no sharp bands, so they must stay grassy ground.
            const int size = 32;
            var edge = new Color32[size * size];
            uint rng = 98765u;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float t = x / (float)(size - 1);
                    rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                    float n = ((int)(rng & 31) - 16) * .8f;
                    // dark grass (45, 120, 30) to bright dry earth (150, 130, 80): luminance rises along x
                    float r = Mathf.Lerp(45, 150, t) + n, g = Mathf.Lerp(120, 130, t) + n, b = Mathf.Lerp(30, 80, t) + n;
                    edge[y * size + x] = new Color32((byte)Mathf.Clamp(r, 0, 255), (byte)Mathf.Clamp(g, 0, 255),
                        (byte)Mathf.Clamp(b, 0, 255), 255);
                }
            var m = new FoliageMeasures { Cut = false, UprightShare = .05f, Triangles = 471 };
            FoliageRules.MeasureTexture(edge, size, .5f, ref m);
            Assert.That(m.AxisStructure, Is.GreaterThanOrEqualTo(FoliageRules.GroundMaxAxisStructure), "a one-axis fade has high axis structure");
            Assert.That(m.BandShare, Is.LessThan(FoliageRules.GroundMinBandShare), "a smooth fade has no sharp bands");
            Assert.That(m.MirrorSymmetry, Is.LessThan(FoliageRules.GroundMaxMirrorSymmetry), "a fade is not a drawn mirror motif");
            Assert.IsFalse(FoliageRules.IsMadeFloor(m), "a grass-to-dirt edge is not a made floor");
            Assert.AreEqual(FoliageKind.Ground, FoliageRules.Classify(m), "a grass-to-dirt edge stays grassy ground");
        }

        [Test]
        public void CrackedGreenFlagstonesDirtAquaMarbleAndSmoothPaintAreNotGrassGround()
        {
            // Lane B199 (genk16 #29/#30, kino04 #43/#44, lchb13 #64, lchb14 #61):
            // 1) Cracked green flagstones: bright green stone polygons separated by dark mortar cracks
            const int size = 64;
            var flagstone = new Color32[size * size];
            uint rng = 424242u;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                    int n = ((int)(rng & 15)) - 7;
                    // Irregular stone grid (~12 px cells) with 2 px dark mortar joints
                    int gx = (x + (y / 12) * 5) % 12;
                    int gy = (y + (x / 16) * 3) % 12;
                    bool crack = gx < 2 || gy < 2;
                    flagstone[y * size + x] = crack
                        ? new Color32(14, 22, 10, 255)
                        : new Color32((byte)Mathf.Clamp(72 + n, 0, 255), (byte)Mathf.Clamp(98 + n, 0, 255), (byte)Mathf.Clamp(44 + n, 0, 255), 255);
                }
            var flagM = new FoliageMeasures { Cut = false, UprightShare = .04f, Triangles = 344 };
            FoliageRules.MeasureTexture(flagstone, size, .5f, ref flagM);
            Assert.That(flagM.DarkCreviceShare, Is.GreaterThanOrEqualTo(FoliageRules.GroundMaxDarkCrevice), "cracked flagstones have high dark crevice share");
            Assert.IsTrue(FoliageRules.IsCrackedOrSmoothNonGrass(flagM), "cracked green flagstones rejected");
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(flagM), "cracked green flagstones are never grassy ground");

            // 2) Dry brown/tan dirt (hue ~48-52°): old YellowGreenShare (45..170°) accepted it, VegGreenShare (56..120°) rejects it
            var dirt = new Color32[size * size];
            for (int i = 0; i < size * size; i++)
            {
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                int n = ((int)(rng & 31)) - 15;
                dirt[i] = new Color32((byte)Mathf.Clamp(120 + n, 0, 255), (byte)Mathf.Clamp(108 + n, 0, 255), (byte)Mathf.Clamp(64 + n, 0, 255), 255);
            }
            var dirtM = new FoliageMeasures { Cut = false, UprightShare = .02f, Triangles = 69 };
            FoliageRules.MeasureTexture(dirt, size, .5f, ref dirtM);
            Assert.That(dirtM.VegGreenShare, Is.LessThan(FoliageRules.GroundVegGreen), "tan/ochre dirt has low vegetation green share");
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(dirtM), "bare dirt road is never grassy ground");

            // 3) Aqua/cyan marble tile (hue ~135°)
            var aqua = new Color32[size * size];
            for (int i = 0; i < size * size; i++)
            {
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                int n = ((int)(rng & 31)) - 15;
                aqua[i] = new Color32((byte)Mathf.Clamp(72 + n, 0, 255), (byte)Mathf.Clamp(128 + n, 0, 255), (byte)Mathf.Clamp(104 + n, 0, 255), 255);
            }
            var aquaM = new FoliageMeasures { Cut = false, UprightShare = .15f, Triangles = 304 };
            FoliageRules.MeasureTexture(aqua, size, .5f, ref aquaM);
            Assert.That(aquaM.CyanShare, Is.GreaterThanOrEqualTo(FoliageRules.GroundMaxCyan), "aqua marble scores high on CyanShare");
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(aquaM), "aqua marble is never grassy ground");

            // 4) Smooth painted green enamel/trim (nearly zero fine grain)
            var smooth = new Color32[size * size];
            for (int i = 0; i < size * size; i++)
                smooth[i] = new Color32(50, 66, 36, 255);
            var smoothM = new FoliageMeasures { Cut = false, UprightShare = .03f, Triangles = 12 };
            FoliageRules.MeasureTexture(smooth, size, .5f, ref smoothM);
            Assert.That(smoothM.FineGrain, Is.LessThan(FoliageRules.GroundMinFineGrain), "flat painted green has negligible grain");
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(smoothM), "smooth painted green is never grassy ground");
        }

        [Test]
        public void WaterIsNeverFoliage()
        {
            var m = Leafy(); m.Water = true;
            Assert.AreEqual(FoliageKind.None, FoliageRules.Classify(m));
        }

        [Test]
        public void TheTextureMeasuresFindTheCutTheEdgeAndTheGreen()
        {
            // 8 x 8: a green disc on a cut background
            const int size = 8;
            var texels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x - 3.5f, dy = y - 3.5f;
                    bool inside = dx * dx + dy * dy < 9;
                    texels[y * size + x] = inside ? new Color32(60, 140, 40, 255) : new Color32(0, 0, 0, 0);
                }
            var m = new FoliageMeasures();
            FoliageRules.MeasureTexture(texels, size, .5f, ref m);
            Assert.That(m.CutShare, Is.InRange(.4f, .7f));
            Assert.That(m.GreenShare, Is.EqualTo(1).Within(1e-4));
            Assert.That(m.Ragged, Is.GreaterThan(1));
            Assert.That(m.Saturation, Is.GreaterThan(.5f));
        }

        [Test]
        public void TheShapeMeasuresAWallAsUprightAndAFloorAsLevel()
        {
            var positions = new List<Vector3> { new(0, 0, 0), new(1, 0, 0), new(0, 0, 1), new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) };
            var floor = new FoliageMeasures();
            FoliageRules.MeasureShape(positions, new List<int> { 0, 2, 1 }, 1, ref floor);
            Assert.That(floor.UprightShare, Is.EqualTo(0).Within(1e-4));
            var wall = new FoliageMeasures();
            FoliageRules.MeasureShape(positions, new List<int> { 3, 4, 5 }, 1, ref wall);
            Assert.That(wall.UprightShare, Is.EqualTo(1).Within(1e-4));
            Assert.That(wall.Height, Is.EqualTo(1).Within(1e-4));
        }

        [Test]
        public void AnUprightBladeBendsAtItsTipAndStandsAtItsRoot()
        {
            // one blade: a quad from y 0 to 2
            var positions = new List<Vector3> { new(0, 0, 0), new(.1f, 0, 0), new(0, 2, 0), new(.1f, 2, 0) };
            var indices = new List<int> { 0, 1, 2, 2, 1, 3 };
            var w = new Vector4[4];
            FoliageRules.Weights(positions, indices, FoliageKind.Grass, 10, w);
            Assert.That(w[0].x, Is.EqualTo(0).Within(1e-4));
            Assert.That(w[2].x, Is.EqualTo(1).Within(1e-4));
            Assert.That(w[0].y, Is.EqualTo(w[3].y), "one plant, one seed");
            Assert.That(w[0].z, Is.GreaterThan(0));
            Assert.That(FoliageRules.KindOf(w[0]), Is.EqualTo(FoliageKind.Grass));
            Assert.That(FoliageRules.StiffnessOf(w[0]), Is.LessThan(.25f), "small grass has low stiffness (fast flutter)");
        }

        [Test]
        public void TallTreesAreStifferAndSwayLessPerMetreThanGrass()
        {
            // a 15 m tall tree (15 mesh units at x10 scale -> 150 world units) vs a 1 m grass tuft
            var grassPos = new List<Vector3> { new(0, 0, 0), new(.2f, 0, 0), new(0, 1, 0), new(.2f, 1, 0) };
            var treePos = new List<Vector3> { new(0, 0, 0), new(4, 0, 0), new(0, 15, 0), new(4, 15, 0) };
            var idx = new List<int> { 0, 1, 2, 2, 1, 3 };
            var gw = new Vector4[4];
            var tw = new Vector4[4];
            FoliageRules.Weights(grassPos, idx, FoliageKind.Grass, 10, gw);
            FoliageRules.Weights(treePos, idx, FoliageKind.Leaf, 10, tw);
            Assert.That(FoliageRules.StiffnessOf(tw[2]), Is.GreaterThan(.8f), "tall tree sways slowly");
            Assert.That(FoliageRules.StiffnessOf(gw[2]), Is.LessThan(.2f), "grass flutters fast");
            Assert.That(tw[2].z, Is.LessThanOrEqualTo(1.25f), "tree crown sway stays calm and small");
            Assert.That(tw[2].z / 15f, Is.LessThan(gw[2].z / 1f * .2f), "tree bends far less per metre than grass");
        }

        // ---- lane B578: still water ----------------------------------------------------------------------------------

        // positions in world units (scale 1, identity placement)
        private static Vector4[] StillWaterWeights(List<Vector3> positions, FoliageKind kind, float? waterLevel, Rect area)
        {
            var idx = new List<int> { 0, 1, 2, 2, 1, 3 };
            var w = new Vector4[positions.Count];
            FoliageRules.Weights(positions, idx, kind, 1, w, null, Matrix4x4.identity, null, Vector4.one, waterLevel, area);
            return w;
        }

        [Test]
        public void ALilyPadOnStillWaterSwaysSlowlyAndLittle()
        {
            // a 0.6 m lily pad (world units: a tenth of a metre) lying flat a little under the water mesh's top
            // (genk01: pads at -2.3..-2.9 m, the water's top at -2.2 m)
            var pad = new List<Vector3> { new(0, -25, 0), new(6, -25, 0), new(0, -25, 6), new(6, -24.5f, 6) };
            var area = Rect.MinMaxRect(-50, -50, 50, 50);
            var dry = StillWaterWeights(pad, FoliageKind.Leaf, null, default);
            var wet = StillWaterWeights(pad, FoliageKind.Leaf, -22f, area);
            Assert.That(FoliageRules.StiffnessOf(wet[3]), Is.GreaterThanOrEqualTo(FoliageRules.StillWaterStiffness - 1e-3f),
                "no fast grass flutter on still water");
            Assert.That(wet[3].z, Is.EqualTo(dry[3].z * FoliageRules.StillWaterAmplitude).Within(1e-4), "a third of the sway");
            Assert.That(FoliageRules.KindOf(wet[3]), Is.EqualTo(FoliageKind.Leaf), "the kind is kept");
        }

        [Test]
        public void AReedStandingInTheShallowsTakesTheStillWaterProfile()
        {
            // a 1.3 m reed from 0.4 m under the surface (water level y 0) up into the air
            var reed = new List<Vector3> { new(0, -4, 0), new(1, -4, 0), new(0, 9, 0), new(1, 9, 0) };
            var w = StillWaterWeights(reed, FoliageKind.Grass, 0f, Rect.MinMaxRect(-50, -50, 50, 50));
            Assert.That(FoliageRules.StiffnessOf(w[2]), Is.GreaterThanOrEqualTo(FoliageRules.StillWaterStiffness - 1e-3f));
        }

        [Test]
        public void PlantsOutsideTheWaterOrDeepUnderItKeepTheirSway()
        {
            var tuft = new List<Vector3> { new(0, 0, 0), new(1, 0, 0), new(0, 10, 0), new(1, 10, 0) };
            var plain = StillWaterWeights(tuft, FoliageKind.Grass, null, default);
            // a bank tuft beside the water's extent
            var bank = StillWaterWeights(tuft, FoliageKind.Grass, 0f, Rect.MinMaxRect(10, 10, 50, 50));
            Assert.That(bank[2], Is.EqualTo(plain[2]), "beside the water: the wind's own sway");
            // sea grass on a seabed 6 m down (world units: a tenth of a metre) keeps the current's full sway
            var deep = new List<Vector3> { new(0, -60, 0), new(1, -60, 0), new(0, -50, 0), new(1, -50, 0) };
            var deepPlain = StillWaterWeights(deep, FoliageKind.SeaPlant, null, default);
            var deepWet = StillWaterWeights(deep, FoliageKind.SeaPlant, 0f, Rect.MinMaxRect(-50, -50, 50, 50));
            Assert.That(deepWet[2], Is.EqualTo(deepPlain[2]), "a seabed plant keeps the current");
            // a palm on a bank inside the water's rectangle, standing above the surface: too tall for the profile
            var palm = new List<Vector3> { new(0, 0, 0), new(20, 0, 0), new(0, 80, 0), new(20, 80, 0) };
            var palmPlain = StillWaterWeights(palm, FoliageKind.Frond, null, default);
            var palmWet = StillWaterWeights(palm, FoliageKind.Frond, 0f, Rect.MinMaxRect(-50, -50, 50, 50));
            Assert.That(palmWet[2], Is.EqualTo(palmPlain[2]), "a tall plant keeps the wind");
        }

        [TestCase(-2.2f, -2.2f, true)]
        [TestCase(-3.6f, -2.0f, true)]
        [TestCase(-1.0f, 0.5f, false)]
        [TestCase(-1.8f, 0.5f, true)]
        [TestCase(0.0f, 1.0f, false)]
        [TestCase(-8.0f, -6.0f, false)]
        // re-review: a genk01 pad in the sunken surface sheet 0.7 m under the level is still in the water; 1.1 m is not
        [TestCase(-2.9f, -2.9f, true)]
        [TestCase(-3.5f, -3.3f, false)]
        public void StillWaterPlantsAreThoseAtTheSurface(float footM, float topM, bool still)
        {
            // metres around a water level of -2.2 m (world units are a tenth of a metre)
            Assert.That(FoliageRules.IsStillWaterPlant(footM * 10f, topM * 10f, Vector2.zero, -22f, Rect.MinMaxRect(-5, -5, 5, 5)),
                Is.EqualTo(still));
        }

        [Test]
        public void WeightsCountTheStillWaterIslandsButNeverTheSea()
        {
            // two plants (islands) at the surface of water at y 0
            var pos = new List<Vector3>
            {
                new(0, -2, 0), new(1, -2, 0), new(0, 3, 0), new(1, 3, 0),
                new(20, -2, 0), new(21, -2, 0), new(20, 3, 0), new(21, 3, 0),
            };
            var idx = new List<int> { 0, 1, 2, 2, 1, 3, 4, 5, 6, 6, 5, 7 };
            var area = Rect.MinMaxRect(-50, -50, 50, 50);
            var w = new Vector4[pos.Count];
            Assert.AreEqual(2, FoliageRules.Weights(pos, idx, FoliageKind.Leaf, 1, w, null, Matrix4x4.identity, null, Vector4.one, 0f, area));
            Assert.AreEqual(0, FoliageRules.Weights(pos, idx, FoliageKind.SeaPlant, 1, w, null, Matrix4x4.identity, null, Vector4.one, 0f, area),
                "sea grass keeps the current");
            Assert.AreEqual(0, FoliageRules.Weights(pos, idx, FoliageKind.Leaf, 1, w, null, Matrix4x4.identity, null, Vector4.one, null, area),
                "no water, no count");
        }

        [Test]
        public void TwoSeparatePlantsGetTheirOwnSeeds()
        {
            var positions = new List<Vector3> { new(0, 0, 0), new(.1f, 0, 0), new(0, 2, 0), new(5, 0, 3), new(5.1f, 0, 3), new(5, 2, 3) };
            var indices = new List<int> { 0, 1, 2, 3, 4, 5 };
            var w = new Vector4[6];
            FoliageRules.Weights(positions, indices, FoliageKind.Leaf, 10, w);
            Assert.AreNotEqual(w[0].y, w[3].y);
            Assert.AreEqual(w[0].y, w[2].y);
        }

        [Test]
        public void AFlatFrondIsAnchoredAtItsMiddle()
        {
            // a flat, wide card: the middle stays, the ends move
            var positions = new List<Vector3> { new(-2, 0, -.2f), new(2, 0, -.2f), new(-2, 0, .2f), new(2, 0, .2f), new(0, 0, 0) };
            var indices = new List<int> { 0, 4, 2, 4, 1, 3, 0, 1, 4, 2, 4, 3 };
            var w = new Vector4[5];
            FoliageRules.Weights(positions, indices, FoliageKind.Frond, 10, w);
            Assert.That(w[4].x, Is.LessThan(.05f));
            Assert.That(w[0].x, Is.GreaterThan(.9f));
        }

        [Test]
        public void GrassGrowsOnTheFloorAndItsSlopesButNotOnACanopyOverIt()
        {
            // a flat floor 200 x 200 field units at height 0, two open triangles
            var walk = new FFXU.Runtime.RoomMap.WalkMesh
            {
                Vertices = new float[] { 0, 0, 0, 200, 0, 0, 200, 0, 200, 0, 0, 200 },
                Triangles = new[] { 0, 1, 2, -1, -1, 1, 0, 0, 2, 3, 0, -1, -1, 0 },
            };
            var floor = FFXU.Runtime.RoomMap.WalkGeometry.Build(walk, null, 64);
            var on = FFXU.Runtime.RoomMap.MapData.World(100, 0, 100);
            var middle = floor.SampleField(on.x, on.z);
            Assert.That(middle.x, Is.LessThan(5), "the middle of the floor is on it");
            Assert.IsTrue(FoliageRuntime.OnGround(floor, new Vector3(on.x, middle.y + 2, on.z)), "a blade on the floor");
            Assert.IsFalse(FoliageRuntime.OnGround(floor, new Vector3(on.x, middle.y + 120, on.z)), "a canopy over the floor");
            Assert.IsFalse(FoliageRuntime.OnGround(floor, new Vector3(on.x, middle.y - 200, on.z)), "a cave under it");
            // the field clamps to its edge: a point far beyond it, at the floor's height, is not beside the floor
            var far = new Vector3(floor.FieldRect.x + floor.FieldRect.z + 500, middle.y + 2, on.z);
            Assert.IsFalse(FoliageRuntime.OnGround(floor, far), "far outside the floor's field");
        }

        [Test]
        public void TheFlagParses()
        {
            Assert.AreEqual(FoliageQuality.Off, FoliageRuntime.Parse("off"));
            Assert.AreEqual(FoliageQuality.High, FoliageRuntime.Parse("on"));
            Assert.AreEqual(FoliageQuality.Low, FoliageRuntime.Parse("low"));
            Assert.IsNull(FoliageRuntime.Parse(null));
            Assert.IsNull(FoliageRuntime.Parse("maybe"));
        }

        [Test]
        public void WindTableKeepsBesaidBreezeAndStillsDenseWoods()
        {
            // Besaid coast & village keep their exact R6/R9 coastal breeze
            var besaidBeach = FoliageWindTable.ForRoom("/map/bsil/bsil00/");
            var besaidVillage = FoliageWindTable.ForRoom("/map/bsvr/bsvr00/");
            Assert.That(besaidBeach.Strength, Is.EqualTo(.55f).Within(1e-4f));
            Assert.That(besaidBeach.Flutter, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(besaidBeach.Speed, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(besaidVillage.Strength, Is.EqualTo(.55f).Within(1e-4f));

            // Kilika woods & Macalania woods get a near-still canopy (slow small drift, no flutter)
            var kilikaWoods = FoliageWindTable.ForRoom("/map/klyt/klyt00/");
            var kilikaApproach = FoliageWindTable.ForRoom("/map/klyt/klyt01/");
            var kilikaBattle = FoliageWindTable.ForRoom("/btlmap/klyt/klyt00_a/");
            var macalaniaWoods = FoliageWindTable.ForRoom("/map/mcfr/mcfr00/");
            foreach (var p in new[] { kilikaWoods, kilikaApproach, kilikaBattle, macalaniaWoods })
            {
                Assert.That(p.Strength, Is.LessThanOrEqualTo(.12f), p.Preset);
                Assert.That(p.Flutter, Is.EqualTo(0f).Within(1e-4f), "no flutter under dense forest canopy");
                Assert.That(p.Speed, Is.LessThanOrEqualTo(.5f), "slow canopy drift");
            }

            // Calm Lands: open plain keeps breeze, gorge edge/valley/cavern are sheltered or still
            var calmPlain = FoliageWindTable.ForRoom("/map/nagi/nagi00/");
            var calmBridge = FoliageWindTable.ForRoom("/map/nagi/nagi01/");
            var calmGorge = FoliageWindTable.ForRoom("/map/nagi/nagi04/");
            var calmCavern = FoliageWindTable.ForRoom("/map/nagi/nagi05/");
            Assert.That(calmPlain.Strength, Is.GreaterThan(.4f));
            Assert.That(calmBridge.Strength, Is.LessThan(.2f));
            Assert.That(calmGorge.Strength, Is.LessThan(.2f));
            Assert.That(calmCavern.Strength, Is.LessThan(.08f));
            Assert.That(calmCavern.Flutter, Is.EqualTo(0f));

            // Kilika Port (open ocean harbour) keeps its harbour breeze unlike the sheltered woods
            var kilikaPort = FoliageWindTable.ForRoom("/map/ptkl/ptkl13/");
            Assert.That(kilikaPort.Strength, Is.GreaterThan(.4f));
            Assert.That(kilikaPort.Strength, Is.GreaterThan(kilikaWoods.Strength * 3f));

            // Unknown rooms fall back cleanly to the Besaid default
            var unknown = FoliageWindTable.ForRoom("/map/zzzz/zzzz99/");
            Assert.That(unknown.Strength, Is.EqualTo(FoliageWindTable.Default.Strength).Within(1e-4f));
        }
    }
}
