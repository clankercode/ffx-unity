using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B404: the general scene classifier. The cases are the numbers the census measured on real rooms (named in
    /// each test), so a rule change that reads those rooms wrongly fails here as it would in <c>tools/scene-census.py</c>.
    /// The first five are the misreadings of the classifier's first rule set (forest floor as a prop, crystal trees as
    /// sky, frost as light, a far painted forest as a wall, mossy ground as soil).
    /// </summary>
    public sealed class SceneClassifierTests
    {
        // ---- builders ---------------------------------------------------------------------------------------------

        /// <summary>A measured texture: mean colour (0-255), its mean luminance, saturation from the mean colour.</summary>
        private static FoliageMeasures Tex(int r, int g, int b, double lum, int triangles = 200, float upright = .1f)
        {
            Color.RGBToHSV(new Color(r / 255f, g / 255f, b / 255f), out _, out float s, out _);
            return new FoliageMeasures
            {
                TextureMeasured = true, MeanR = r / 255f, MeanG = g / 255f, MeanB = b / 255f, Saturation = s,
                MeanLum = (float)lum, Triangles = triangles, UprightShare = upright, FineGrain = .04f, DarkTailRatio = .7f,
            };
        }

        private static FoliageMeasures CutTex(FoliageMeasures m, float cutShare, float ragged)
        {
            m.Cut = true; m.CutShare = cutShare; m.Ragged = ragged;
            return m;
        }

        private static SceneMaterialFacts Facts(FoliageMeasures m, float minY, float maxY, float width, float walkArea,
            float aboveWalk, float fromWalk, float levelArea, int islands = 0, float islandHeight = 0, float islandWidth = 0,
            float islandTris = 0)
        {
            m.LevelArea = levelArea;
            m.Height = maxY - minY;
            return new SceneMaterialFacts
            {
                Measures = m, MinY = minY, MaxY = maxY, Width = width, WalkArea = walkArea, AboveWalk = aboveWalk,
                FromWalk = fromWalk, LevelArea = levelArea, Islands = islands, IslandHeight = islandHeight,
                IslandWidth = islandWidth, IslandTris = islandTris,
            };
        }

        private static SceneKind Kind(in SceneMaterialFacts f) => SceneClassifier.Classify(f);

        // ---- the first rule set's misreadings -----------------------------------------------------------------------

        [Test]
        public void ALowerForestFloorFarBelowTheWalkIsCrystalGround()
        {
            // mcfr00: the crystal forest floor seen beyond the road, 9.5 m below it
            var f = Facts(Tex(42, 85, 95, .286, 255, .034f), -20.5f, -2.5f, 177, 577, -9.5f, 7.9f, 12344, 2, 9.9f, 93.6f, 127.5f);
            Assert.AreEqual(SceneKind.GroundCrystal, Kind(f));
        }

        [Test]
        public void CrystalCardsSpreadOverTheWholeRoomAreCrystalTreesNotSky()
        {
            // mcfr00: crystal leaf cards in 122 pieces over the room, level area six times the walk floor
            var m = CutTex(Tex(21, 48, 49, .158, 976, .633f), .494f, 7.8f);
            var f = Facts(m, -16, 89, 189, 577, 11.7f, 17.6f, 3387, 122, 15.7f, 15.7f, 8);
            f.Blended = true;
            Assert.AreEqual(SceneKind.CrystalTree, Kind(f));
            f.Islands = 3; // the same area in a few pieces is a dome
            Assert.AreEqual(SceneKind.Sky, Kind(f));
        }

        [Test]
        public void AFlatBrightBlendedFrostDecalIsIceGroundNotLight()
        {
            // maca02: frost patches on the lake road
            var m = CutTex(Tex(201, 208, 215, .81, 179, .034f), .358f, 7.6f);
            var f = Facts(m, 0, 1.6f, 49, 1395, .11f, .42f, 23.4f, 6, .59f, 4.3f, 30.5f);
            f.Blended = true;
            Assert.AreEqual(SceneKind.GroundIce, Kind(f));
            f.Measures.UprightShare = .9f; // the same card standing up is a glow card
            Assert.AreEqual(SceneKind.Light, Kind(f));
        }

        [Test]
        public void APaintedCardFarFromTheWalkIsABackdropNearItAWall()
        {
            // mcfr12: one painted forest card, 30 m tall, 54 m from the walkable area
            var m = Tex(39, 67, 92, .242, 10, .986f);
            m.Cut = true;
            var f = Facts(m, 5.4f, 35.2f, 57, 297, 19.2f, 54.5f, 0, 1, 29.9f, 57.4f, 10);
            f.Blended = true;
            Assert.AreEqual(SceneKind.Backdrop, Kind(f));
            f.FromWalk = 5;
            Assert.AreEqual(SceneKind.Wall, Kind(f));
        }

        [Test]
        public void MossyGreenGroundIsGrassGround()
        {
            // klyt00: the mossy forest floor (cut flag, nothing cut away)
            var m = Tex(62, 68, 39, .245, 3036, .208f);
            m.Cut = true; m.CutShare = 0; m.YellowGreenShare = .995f;
            var f = Facts(m, 1.5f, 9.4f, 116, 930, 1.0f, 2.4f, 2602, 17, 3.2f, 20.4f, 170);
            Assert.AreEqual(SceneKind.GroundGrass, Kind(f));
        }

        // ---- sky, water, light ------------------------------------------------------------------------------------

        [Test]
        public void ADomeHighAboveTheFloorIsSky()
        {
            // mcfr00: the sky dome
            var f = Facts(Tex(114, 146, 184, .552, 16, .43f), 66, 228, 330, 577, 154, 134, 30446, 2, 135, 184, 8);
            Assert.AreEqual(SceneKind.Sky, Kind(f));
        }

        [Test]
        public void TheRuntimeSkyFlagOrAWideScrollingLayerIsSky()
        {
            // klyt00: the scrolling cloud layer
            var m = CutTex(Tex(93, 117, 181, .46, 278, .142f), .203f, 1.1f);
            var f = Facts(m, -40, 89, 912, 930, 40, 96, 728945, 3, 18.6f, 275, 90);
            f.Blended = true; f.UvScroll = true;
            Assert.AreEqual(SceneKind.Sky, Kind(f));
            f.UvScroll = false; f.SkyFlag = true; f.AboveWalk = 0; f.MinY = 0; f.MaxY = 10;
            Assert.AreEqual(SceneKind.Sky, Kind(f));
        }

        [Test]
        public void WaterAndEmptyMaterials()
        {
            var f = Facts(Tex(40, 80, 120, .3f), 0, 1, 50, 300, 0, 0, 400);
            f.Water = true;
            Assert.AreEqual(SceneKind.Water, Kind(f));
            var empty = Facts(Tex(40, 80, 120, .3f, 0), 0, 1, 50, 300, 0, 0, 0);
            Assert.AreEqual(SceneKind.Unknown, Kind(empty));
        }

        [Test]
        public void AnAdditiveEffectIsLight()
        {
            // mcfr12: light shafts drawn with the game's additive effect
            var m = CutTex(Tex(192, 225, 255, .855, 352, .911f), .543f, 5.7f);
            var f = Facts(m, -.4f, 18.5f, 89, 297, 6.9f, 10.1f, 0, 22, 8.1f, 5.7f, 16);
            f.Blended = true; f.Additive = true;
            Assert.AreEqual(SceneKind.Light, Kind(f));
        }

        // ---- cards, trunks, roots, walls, props -----------------------------------------------------------------

        [Test]
        public void AFarGreenCardRowIsABackdrop()
        {
            // klyt00: green forest cards 20 m from the walkable area, 18 m tall pieces
            var m = CutTex(Tex(63, 79, 45, .275, 616, .996f), .199f, 2.9f);
            var f = Facts(m, -20, 22, 167, 930, -.6f, 20.3f, 44, 38, 18, 14.2f, 12);
            Assert.AreEqual(SceneKind.Backdrop, Kind(f));
        }

        [Test]
        public void NarrowTallPiecesAreTrunks()
        {
            var card = Tex(70, 55, 40, .3f, 40, .97f);
            var f = Facts(card, 0, 50, 30, 500, 20, 8, 0, 6, 50, 5, 6);
            Assert.AreEqual(SceneKind.Trunk, Kind(f), "a narrow painted card is a trunk or column");
            var solid = Tex(80, 60, 40, .3f, 1800, .85f);
            var g = Facts(solid, -1, 30, 60, 500, 12, 4, 2, 6, 30, 4, 300);
            Assert.AreEqual(SceneKind.Trunk, Kind(g), "a solid trunk of many triangles");
        }

        [Test]
        public void ATrunkBuiltFromManyShortSegmentsIsATrunk()
        {
            // mcfr00: the giant crystal-wood trunks, 174 opaque segments 2.5 m tall and 2.9 m wide, 109 m in all
            var f = Facts(Tex(80, 92, 94, .35f, 13208, .912f), -15, 94, 190, 577, 10.5f, 2.5f, 529, 174, 2.49f, 2.91f, 67);
            Assert.AreEqual(SceneKind.Trunk, Kind(f));
            var windows = f; windows.IslandTris = 4; // a building's many small window panes are not a trunk
            Assert.AreNotEqual(SceneKind.Trunk, Kind(windows));
            var wide = f; wide.IslandWidth = 12; // wide pieces are a wall or a prop
            Assert.AreNotEqual(SceneKind.Trunk, Kind(wide));
        }

        [Test]
        public void LumpyPiecesAtTheFloorAreMoundsAndWideUprightOnesWalls()
        {
            var mound = Facts(Tex(70, 60, 45, .28f, 480, .55f), -1, 3, 40, 500, .5f, 2, 30, 4, 2.5f, 10, 120);
            Assert.AreEqual(SceneKind.Mound, Kind(mound));
            var wall = Facts(Tex(90, 90, 95, .35f, 400, .8f), -2, 22, 120, 500, 8, 3, 10, 2, 20, 60, 200);
            Assert.AreEqual(SceneKind.Wall, Kind(wall));
            var prop = Facts(Tex(120, 100, 80, .4f, 200, .5f), 0, 2, 10, 500, 1, 1, 2, 10, 2, 2, 20);
            Assert.AreEqual(SceneKind.Prop, Kind(prop));
        }

        [Test]
        public void ABankOfManyRootLumpsIsAMoundAndSmallFittingsAreNot()
        {
            // the Macalania spring's root banks (mcfr03 material 4): 174 lighter pieces of ~34 triangles, each 2.5 m
            // across and tall; below the 60-triangle piece rule, but a bank of that many metre-sized lumps is ground
            var bank = Facts(Tex(60, 70, 72, .30f, 7372, .69f), -6, 4, 60, 577, .8f, 2.5f, 120, 174, 2.5f, 2.5f, 34);
            bank.Measures.AxisStructure = .54f; bank.Measures.MirrorSymmetry = .17f;
            Assert.AreEqual(SceneKind.Mound, Kind(bank));
            // an airship's small fittings (hiku08): many light pieces, but each well under a metre
            var fittings = Facts(Tex(90, 80, 60, .42f, 1449, .71f), 0, 3, 40, 500, .5f, 2, 30, 36, .6f, .8f, 38);
            Assert.AreNotEqual(SceneKind.Mound, Kind(fittings));
            // a few light lumps are still props
            var few = bank; few.Islands = 12;
            Assert.AreNotEqual(SceneKind.Mound, Kind(few));
        }

        [Test]
        public void IslandsAreWeldedPiecesPerMaterial()
        {
            var islands = new SceneIslands();
            // material 0: two quads sharing an edge (one piece, 20 x 10 units = 2 m x 1 m) and a separate quad
            Quad(islands, 0, new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(10, 10, 0), new Vector3(0, 10, 0));
            Quad(islands, 0, new Vector3(10, 0, 0), new Vector3(20, 0, 0), new Vector3(20, 10, 0), new Vector3(10, 10, 0));
            Quad(islands, 0, new Vector3(50, 0, 0), new Vector3(60, 0, 0), new Vector3(60, 30, 0), new Vector3(50, 30, 0));
            // material 1 shares material 0's corners but is its own piece
            Quad(islands, 1, new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(10, 10, 0), new Vector3(0, 10, 0));
            // corners within half a centimetre weld
            Quad(islands, 2, new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(10, 10, 0), new Vector3(0, 10, 0));
            Quad(islands, 2, new Vector3(10.04f, 0, 0), new Vector3(20, 0, 0), new Vector3(20, 10, 0), new Vector3(10.04f, 10, 0));
            var p = islands.Measure(4, .1f);
            Assert.AreEqual(2, p[0].Count);
            Assert.AreEqual(3f, p[0].Tris, 1e-4f, "median of 4 and 2 triangles");
            Assert.AreEqual(2f, p[0].Height, 1e-4f, "median of 1 m and 3 m tall");
            Assert.AreEqual(1.5f, p[0].Width, 1e-4f, "median of 2 m and 1 m wide");
            Assert.AreEqual(1, p[1].Count);
            Assert.AreEqual(1, p[2].Count, "a corner moved under a centimetre still joins");
            Assert.AreEqual(0, p[3].Count, "a material with no triangles has no pieces");
        }

        private static void Quad(SceneIslands s, int material, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            s.Add(material, a, b, c);
            s.Add(material, a, c, d);
        }

        [Test]
        public void ABuiltPieceOfTheSameShapeIsNotAMound()
        {
            // Luca's trim and rails, an airship's banded fittings: lumpy, small, at the floor, but their texture is made
            // (straight bands along one axis, or a mirrored motif). The mound rule reads the texture as the ground rules do.
            var banded = Facts(Tex(79, 62, 52, .31f, 312, .51f), -1, 3, 40, 500, .5f, 2, 30, 4, 2.5f, 10, 120);
            banded.Measures.AxisStructure = .83f;
            Assert.AreNotEqual(SceneKind.Mound, Kind(banded));
            var motif = Facts(Tex(117, 80, 38, .3f, 595, .35f), -1, 3, 40, 500, .5f, 2, 30, 4, 2.5f, 10, 120);
            motif.Measures.MirrorSymmetry = .82f;
            Assert.AreNotEqual(SceneKind.Mound, Kind(motif));
            // bark and rock keep some grain along one axis: still a mound below the limits
            var bark = Facts(Tex(99, 84, 99, .33f, 1172, .53f), -1, 3, 40, 500, .5f, 2, 30, 4, 2.5f, 10, 120);
            bark.Measures.AxisStructure = .53f; bark.Measures.MirrorSymmetry = .18f;
            Assert.AreEqual(SceneKind.Mound, Kind(bark));
        }

        [Test]
        public void ALevelSurfaceFarAboveTheFloorIsNotGround()
        {
            // a roof or a ledge 12 m up
            var f = Facts(Tex(110, 90, 70, .4f, 120, .05f), 12, 13, 20, 500, 12, 3, 300, 1, 1, 20, 120);
            Assert.IsFalse(SceneClassifier.IsGround(Kind(f)));
        }

        // ---- foliage and crystal ------------------------------------------------------------------------------------

        [Test]
        public void LeafCardsAreCanopyHighAndUndergrowthLow()
        {
            var m = CutTex(Tex(60, 90, 40, .3f, 300, .6f), .4f, 6);
            var low = Facts(m, 0, 3, 20, 500, 1, 3, 5, 20, 1.5f, 2, 12);
            low.Foliage = FoliageKind.Leaf;
            Assert.AreEqual(SceneKind.Undergrowth, Kind(low));
            var high = low; high.AboveWalk = 14; high.MaxY = 25;
            Assert.AreEqual(SceneKind.Canopy, Kind(high));
        }

        [Test]
        public void ACyanFrondIsCrystalFoliageAndAGreenOneUndergrowth()
        {
            // mcfr00: crystal bushes by the road
            var m = CutTex(Tex(41, 79, 91, .27f, 903, .428f), .216f, 7.4f);
            var f = Facts(m, -15.6f, 13.8f, 84, 577, .11f, 1.6f, 105, 52, 1.9f, 2.5f, 8);
            f.Foliage = FoliageKind.Frond; f.Blended = true;
            Assert.AreEqual(SceneKind.CrystalFoliage, Kind(f));
            f.Measures = CutTex(Tex(60, 95, 40, .27f, 903, .428f), .216f, 7.4f);
            Assert.AreEqual(SceneKind.Undergrowth, Kind(f));
        }

        [Test]
        public void FoliageGroundIsGrassGround()
        {
            var f = Facts(Tex(80, 110, 50, .35f, 400, .1f), 0, 1, 60, 500, 0, 1, 400);
            f.Foliage = FoliageKind.Ground;
            Assert.AreEqual(SceneKind.GroundGrass, Kind(f));
        }

        // ---- what ground is made of -----------------------------------------------------------------------------

        [Test]
        public void GroundKindsFromTheTexture()
        {
            var sand = Tex(190, 160, 110, .62f);
            sand.SandShare = .95f; sand.DarkTailRatio = .8f; sand.DarkCreviceShare = .01f;
            Assert.AreEqual(SceneKind.GroundSand, SceneClassifier.GroundKind(sand, SceneClassifier.Hue(sand)));

            var soil = Tex(126, 113, 76, .443f); // klyt00: a warm path, too cracked for sand
            soil.SandShare = .859f; soil.DarkCreviceShare = .063f; soil.AxisStructure = .353f; soil.BandShare = .356f;
            Assert.AreEqual(SceneKind.GroundSoil, SceneClassifier.GroundKind(soil, SceneClassifier.Hue(soil)));

            var rock = Tex(100, 100, 104, .4f);
            Assert.AreEqual(SceneKind.GroundRock, SceneClassifier.GroundKind(rock, SceneClassifier.Hue(rock)));

            var cracked = Tex(70, 90, 50, .3f);
            cracked.DarkCreviceShare = .12f;
            Assert.AreEqual(SceneKind.GroundRock, SceneClassifier.GroundKind(cracked, SceneClassifier.Hue(cracked)),
                "cracked green stone is rock, not grass");

            var planks = Tex(120, 85, 50, .35f);
            planks.AxisStructure = .6f; planks.BandShare = .3f;
            Assert.AreEqual(SceneKind.GroundWood, SceneClassifier.GroundKind(planks, SceneClassifier.Hue(planks)));

            var rug = Tex(150, 40, 40, .3f);
            rug.MirrorSymmetry = .7f;
            Assert.AreEqual(SceneKind.GroundPaving, SceneClassifier.GroundKind(rug, SceneClassifier.Hue(rug)));

            var unmeasured = new FoliageMeasures { Triangles = 10 };
            Assert.AreEqual(SceneKind.GroundSoil, SceneClassifier.GroundKind(unmeasured, 0));
        }

        [Test]
        public void TheGamesIceShaderMakesIceGroundWhateverItsColour()
        {
            var lake = Tex(30, 60, 120, .25f);
            Assert.AreEqual(SceneKind.GroundCrystal, SceneClassifier.GroundKind(lake, SceneClassifier.Hue(lake)));
            Assert.AreEqual(SceneKind.GroundIce, SceneClassifier.GroundKind(lake, SceneClassifier.Hue(lake), true));
            var f = Facts(lake, 0, 1, 200, 1395, 0, 5, 5000, 1, 1, 200, 400);
            f.IceShader = true;
            Assert.AreEqual(SceneKind.GroundIce, Kind(f));
        }

        [Test]
        public void KindGroups()
        {
            Assert.IsTrue(SceneClassifier.IsGround(SceneKind.GroundCrystal));
            Assert.IsTrue(SceneClassifier.IsGround(SceneKind.GroundPaving));
            Assert.IsFalse(SceneClassifier.IsGround(SceneKind.Wall));
            Assert.IsTrue(SceneClassifier.IsCrystal(SceneKind.CrystalTree));
            Assert.IsTrue(SceneClassifier.IsCrystal(SceneKind.GroundCrystal));
            Assert.IsFalse(SceneClassifier.IsCrystal(SceneKind.GroundIce));
            Assert.IsFalse(SceneClassifier.TryException("any/texture.dds", out _), "the exceptions table starts empty");
            Assert.IsFalse(SceneClassifier.TryException(null, out _));
        }

        // ---- per-patch density -----------------------------------------------------------------------------------

        [Test]
        public void DensityIsNoneOnTheWalkRisesAtItsEdgeAndIsFullerAtTheSides()
        {
            var on = new ScenePatch { FromWalk = 0, FromCamera = 20 };
            Assert.AreEqual(0f, ScenePatchRules.Density(on));
            float edge = ScenePatchRules.Density(new ScenePatch { FromWalk = 1, FromCamera = 20 });
            float past = ScenePatchRules.Density(new ScenePatch { FromWalk = 3, FromCamera = 20 });
            float far = ScenePatchRules.Density(new ScenePatch { FromWalk = 20, FromCamera = 20 });
            Assert.That(edge, Is.GreaterThan(0f).And.LessThan(past));
            Assert.That(far, Is.GreaterThan(past));
            Assert.That(far, Is.EqualTo(1 + ScenePatchRules.SideBoost).Within(1e-4f));
        }

        [Test]
        public void DensityThinsNearTheCameraAndStopsOnSteepFaces()
        {
            float clear = ScenePatchRules.Density(new ScenePatch { FromWalk = 20, FromCamera = 1 });
            float full = ScenePatchRules.Density(new ScenePatch { FromWalk = 20, FromCamera = 20 });
            Assert.That(clear, Is.EqualTo(.25f * full).Within(1e-4f));
            Assert.AreEqual(0f, ScenePatchRules.Density(new ScenePatch { FromWalk = 20, FromCamera = 20, Slope = .8f }));
            Assert.That(ScenePatchRules.Density(new ScenePatch { FromWalk = 20, FromCamera = 20, Slope = .45f }),
                Is.LessThan(full));
        }

#nullable enable
        // ---- the census, recomputed ---------------------------------------------------------------------------------

#pragma warning disable 0649 // filled by JsonUtility
        [Serializable] private sealed class CensusTexture
        {
            public float cut_share, ragged, yellow_green_share, sand_share, mean_lum, dark_crevice_share, dark_tail_ratio;
            public float axis_structure, mirror_symmetry, band_share;
            public int[]? mean_rgb;
        }
        [Serializable] private sealed class CensusMaterial
        {
            public int material, triangles, islands;
            public string? foliage, kind;
            public bool cut, water, blended, additive, uv_scroll, ice_shader, sky_flag;
            public float saturation, hue, walk_area, upright, level_area, min_y, max_y, width, above_walk, from_walk;
            public float island_height, island_width, island_tris;
            public CensusTexture? texture;
        }
        [Serializable] private sealed class CensusRoom { public string? key, region; public CensusMaterial[]? materials; }
#pragma warning restore 0649

        private static SceneMaterialFacts FactsOf(CensusMaterial c)
        {
            var t = c.texture;
            bool measured = t != null && t.mean_rgb != null && t.mean_rgb.Length == 3; // JsonUtility fills a null object
            var m = new FoliageMeasures { Cut = c.cut, Triangles = c.triangles, UprightShare = c.upright, LevelArea = c.level_area };
            if (measured)
            {
                m.TextureMeasured = true;
                m.MeanR = t!.mean_rgb![0] / 255f; m.MeanG = t.mean_rgb[1] / 255f; m.MeanB = t.mean_rgb[2] / 255f;
                m.Saturation = c.saturation; m.MeanLum = t.mean_lum; m.CutShare = t.cut_share; m.Ragged = t.ragged;
                m.YellowGreenShare = t.yellow_green_share; m.SandShare = t.sand_share; m.DarkCreviceShare = t.dark_crevice_share;
                m.DarkTailRatio = t.dark_tail_ratio; m.AxisStructure = t.axis_structure; m.MirrorSymmetry = t.mirror_symmetry;
                m.BandShare = t.band_share;
            }
            var foliage = c.foliage switch
            {
                "Leaf" => FoliageKind.Leaf, "Grass" => FoliageKind.Grass, "Frond" => FoliageKind.Frond,
                "SeaPlant" => FoliageKind.SeaPlant, "Ground" => FoliageKind.Ground, _ => FoliageKind.None,
            };
            return new SceneMaterialFacts
            {
                Measures = m, Foliage = foliage, Water = c.water, Additive = c.additive, Blended = c.blended,
                UvScroll = c.uv_scroll, IceShader = c.ice_shader, SkyFlag = c.sky_flag, MinY = c.min_y, MaxY = c.max_y,
                Width = c.width, FromWalk = c.from_walk, AboveWalk = c.above_walk, WalkArea = c.walk_area, LevelArea = c.level_area,
                Islands = c.islands, IslandHeight = c.island_height, IslandWidth = c.island_width, IslandTris = c.island_tris,
            };
        }

        private static readonly float[] HueEdges =
        {
            SceneClassifier.CrystalHueMin, SceneClassifier.CrystalHueMax, SceneClassifier.WoodHueMin, SceneClassifier.WoodHueMax,
            SceneClassifier.GreenHueMin, SceneClassifier.GreenHueMax,
        };

        /// <summary>
        /// Review B404: the census (tools/scene-census.py over every room the game has, kept as JSON) is recomputed from
        /// the C# classifier that ships: every material of every region, not only Macalania, takes the kind the census
        /// wrote. The only difference allowed is a material whose hue sits on a rule's edge, where the census's stored
        /// hue (rounded to 0.1°) and the hue C# takes from the mean colour fall on either side. Needs
        /// FFXU_SCENE_CENSUS_DIR (a folder of the census's room JSON, e.g. tools/scene-census.py --out ... rooms/).
        /// </summary>
        [Test]
        public void TheCensusOfEveryRoomIsRecomputedByTheClassifier()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_SCENE_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_SCENE_CENSUS_DIR to the scene census's rooms/ folder (tools/scene-census.py)");

            int rooms = 0, materials = 0, onEdge = 0;
            var regions = new HashSet<string>();
            var wrong = new List<string>();
            foreach (string file in Directory.GetFiles(dir!, "*.json"))
            {
                var room = JsonUtility.FromJson<CensusRoom>(File.ReadAllText(file));
                if (room?.materials == null) continue;
                rooms++;
                if (room.region != null) regions.Add(room.region);
                foreach (var c in room.materials)
                {
                    materials++;
                    var f = FactsOf(c);
                    string kind = SceneClassifier.Classify(f).ToString();
                    if (kind == c.kind) continue;
                    float hue = SceneClassifier.Hue(f.Measures);
                    bool edge = false;
                    foreach (float e in HueEdges)
                        if ((c.hue - e) * (hue - e) <= 0 && Mathf.Abs(c.hue - hue) < .1f) edge = true;
                    if (edge) onEdge++;
                    else wrong.Add($"{room.key} material {c.material}: census {c.kind}, C# {kind}");
                }
            }
            Assert.That(rooms, Is.GreaterThan(100), "the census covers the game's rooms");
            Assert.That(regions.Count, Is.GreaterThan(10), "and many regions, not only Macalania");
            Assert.That(wrong, Is.Empty, $"{wrong.Count} of {materials} materials read differently in C# than in the census");
            Assert.That(onEdge, Is.LessThanOrEqualTo(materials / 1000), "only a handful sit on a hue edge");
        }
#nullable restore
    }
}
