using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B404: the Macalania set. Crystal undergrowth, luminous flowers, edge shards and drifting motes grow on the
    /// room's own crystal and ice ground, never on the walked floor, thinning near the path and the camera and fuller at
    /// the sides and in the distance; every colour is one of the room's own texture colours.
    /// </summary>
    public sealed class FloraMacalaniaTests
    {
        private const float Width = 400f; // 40 m of room

        /// <summary>A walk field over 40 m x 40 m whose walkable floor is the strip x &lt; <paramref name="floorEnd"/> units.</summary>
        private static WalkGeometry Field(float floorEnd = 40f, int size = 80)
        {
            var g = new WalkGeometry { FieldSize = size, FieldRect = new Vector4(0, 0, Width, Width), Field = new float[size * size * 2] };
            for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                {
                    float cx = (x + .5f) / size * Width;
                    int i = (z * size + x) * 2;
                    g.Field[i] = Mathf.Max(0, cx - floorEnd);
                    g.Field[i + 1] = 0;
                }
            return g;
        }

        /// <summary>A level ground quad at height <paramref name="y"/> (0 = the walk floor), facing up, white baked light.</summary>
        private static FloraMacalania.Anchor Plane(float x0, float x1, float z0, float z1, SceneKind kind = SceneKind.GroundCrystal,
            float y = 0f)
        {
            return new FloraMacalania.Anchor
            {
                Vertices = new[] { new Vector3(x0, y, z0), new Vector3(x0, y, z1), new Vector3(x1, y, z1), new Vector3(x1, y, z0) },
                Normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                Colours = null,
                Triangles = new[] { 0, 1, 2, 0, 2, 3 },
                LocalToWorld = Matrix4x4.identity,
                MaterialIndex = 3,
                Kind = kind,
            };
        }

        private static FloraMacalania.PaletteSource Source(SceneKind kind, Color mean, int tris) =>
            new FloraMacalania.PaletteSource { Kind = kind, Mean = mean, Triangles = tris };

        private static readonly Color Leaf = new Color(.22f, .55f, .78f), Ground = new Color(.30f, .48f, .62f);

        private static FloraMacalania.Palette Blue() => FloraMacalania.Palette.From(new[]
        {
            Source(SceneKind.CrystalFoliage, Leaf, 900), Source(SceneKind.GroundCrystal, Ground, 1200),
        });

        private static FloraMacalania.BuiltData Build(FloraSet set = FloraSet.Macalania, FloraMacalania.Palette? palette = null,
            SceneKind kind = SceneKind.GroundCrystal, bool high = true, float floorEnd = 40f) =>
            FloraMacalania.ComputeData(set, new[] { Plane(0, Width, 0, Width, kind) }, palette ?? Blue(), Field(floorEnd), null, high);

        private static IEnumerable<FloraMacalania.Item> Rooted(FloraMacalania.BuiltData d) =>
            d.AllItems.Where(i => i.Kind < FloraMacalania.Mote);

        [Test]
        public void OnlyARegionSetBuildsAnything()
        {
            Assert.AreEqual(0, Build(FloraSet.Default).AllItems.Count, "the general set (Kilika and every other region) gets nothing");
            Assert.Greater(Build().AllItems.Count, 500);
        }

        [Test]
        public void NothingGrowsOnTheWalkedFloor()
        {
            // the whole quad lies on the walkable strip
            var d = FloraMacalania.ComputeData(FloraSet.Macalania, new[] { Plane(0, 38, 0, Width) }, Blue(), Field(), null, true);
            Assert.AreEqual(0, d.AllItems.Count);
            var all = Build();
            Assert.IsFalse(all.AllItems.Any(i => i.Kind < FloraMacalania.Mote && i.Position.x < 40f), "nothing rooted on the walk strip");
        }

        [Test]
        public void GrowthRisesPastTheEdgeAndIsFullestAtTheSidesAndInTheDistance()
        {
            var d = Build();
            float Per(float a, float b) => Rooted(d).Count(i => i.Position.x >= a && i.Position.x < b) / (b - a);
            float edge = Per(40, 60), near = Per(80, 120), far = Per(220, 400);
            Assert.Greater(edge, 0f, "something already frames the path's edge");
            Assert.Less(edge, near, "thinner right at the path than a few metres out");
            Assert.Less(near, far, "fullest at the sides and in the distance");
        }

        [Test]
        public void ShardsGatherAtThePathsEdge()
        {
            var d = Build();
            float Per(float a, float b) =>
                d.AllItems.Count(i => i.Kind == FloraMacalania.Shard && i.Position.x >= a && i.Position.x < b) / (float)Rooted(d).Count(i => i.Position.x >= a && i.Position.x < b);
            Assert.Greater(Per(50, 90), 2f * Per(220, 400), "a larger share of shards at the edge (2-5 m) than far out");
        }

        [Test]
        public void EveryPieceKindAppearsInACrystalRoom()
        {
            var d = Build();
            for (int k = 0; k < FloraMacalania.Kinds; k++)
                Assert.Greater(d.KindCount[k], 0, $"kind {k}");
            Assert.AreEqual(d.AllItems.Count, d.KindCount.Sum());
            for (int k = 0; k < FloraMacalania.Kinds; k++)
                for (int i = d.KindStart[k]; i < d.KindStart[k] + d.KindCount[k]; i++)
                    Assert.AreEqual((float)k, d.AllItems[i].Kind, "items are grouped by kind for one draw each");
        }

        [Test]
        public void MotesFloatAboveTheGroundAndDrift()
        {
            var motes = Build().AllItems.Where(i => i.Kind == FloraMacalania.Mote).ToList();
            Assert.IsNotEmpty(motes);
            Assert.IsTrue(motes.All(m => m.Position.y >= 6f), "every mote floats at least 0.6 m up");
            Assert.IsTrue(motes.All(m => m.Extra.y > 0f), "motes drift");
            Assert.IsTrue(Rooted(Build()).All(i => i.Extra.y == 0f), "rooted pieces stay put");
        }

        [Test]
        public void ColoursComeOnlyFromTheRoomsOwnTextures()
        {
            var magenta = new Color(.70f, .15f, .60f);
            var palette = FloraMacalania.Palette.From(new[] { Source(SceneKind.CrystalFoliage, magenta, 500) });
            Color.RGBToHSV(magenta, out float hue, out _, out _);
            var d = Build(palette: palette);
            Assert.Greater(d.AllItems.Count, 0);
            foreach (var it in d.AllItems)
            {
                Color.RGBToHSV(new Color(it.Colour.x, it.Colour.y, it.Colour.z), out float h, out _, out _);
                float diff = Mathf.Abs(h - hue);
                Assert.Less(Mathf.Min(diff, 1 - diff) * 360f, 2f, $"kind {it.Kind}: a colour of the room's own texture");
            }
            Color.RGBToHSV(palette.Glow, out float glowHue, out _, out float glowV);
            Assert.AreEqual(hue, glowHue, .005f, "the glow is the room's colour made bright");
            Assert.AreEqual(1f, glowV, 1e-4f);
        }

        [Test]
        public void NoCrystalTexturesNoSet()
        {
            var green = FloraMacalania.Palette.From(new[]
            {
                Source(SceneKind.Undergrowth, new Color(.2f, .6f, .2f), 800), Source(SceneKind.GroundGrass, new Color(.3f, .5f, .2f), 400),
            });
            Assert.IsTrue(green.IsEmpty, "green woods and grass are not the crystal palette");
            Assert.AreEqual(0, Build(palette: green).AllItems.Count);
            Assert.IsTrue(FloraMacalania.Palette.From(null).IsEmpty);
        }

        [Test]
        public void PaletteTakesTheMostUsedCrystalColoursFirst()
        {
            var a = new Color(.2f, .5f, .8f);
            var b = new Color(.3f, .7f, .8f);
            var p = FloraMacalania.Palette.From(new[]
            {
                Source(SceneKind.CrystalFoliage, a, 100), Source(SceneKind.CrystalTree, b, 900), Source(SceneKind.Undergrowth, Color.green, 5000),
            });
            Assert.AreEqual(2, p.Leaves.Count);
            Assert.AreEqual(b, p.Leaves[0]);
            Assert.AreEqual(a, p.Leaves[1]);
        }

        [Test]
        public void AnIceRoomGrowsShardsAndMotesOnly()
        {
            var ice = FloraMacalania.Palette.From(new[] { Source(SceneKind.GroundIce, new Color(.70f, .78f, .84f), 2000) });
            Assert.IsFalse(ice.IsEmpty);
            Assert.IsFalse(ice.HasLeaves);
            var d = Build(palette: ice, kind: SceneKind.GroundIce);
            Assert.AreEqual(0, d.KindCount[FloraMacalania.Cover] + d.KindCount[FloraMacalania.Spray] + d.KindCount[FloraMacalania.Flower]);
            Assert.Greater(d.KindCount[FloraMacalania.Shard], 0);
            Assert.Greater(d.KindCount[FloraMacalania.Mote], 0);
        }

        [Test]
        public void LeavesNeverGrowOnIceEvenInALeafyRoom()
        {
            var d = Build(kind: SceneKind.GroundIce);
            Assert.AreEqual(0, d.KindCount[FloraMacalania.Cover] + d.KindCount[FloraMacalania.Spray] + d.KindCount[FloraMacalania.Flower]);
            Assert.Greater(d.KindCount[FloraMacalania.Shard], 0);
        }

        [Test]
        public void TheSameRoomGrowsTheSameFlora()
        {
            var a = Build();
            var b = Build();
            Assert.AreEqual(a.AllItems.Count, b.AllItems.Count);
            for (int i = 0; i < a.AllItems.Count; i++)
            {
                Assert.AreEqual(a.AllItems[i].Position, b.AllItems[i].Position);
                Assert.AreEqual(a.AllItems[i].Kind, b.AllItems[i].Kind);
            }
        }

        [Test]
        public void LowQualityKeepsUnderItsCap()
        {
            var low = Build(high: false);
            var high = Build();
            Assert.LessOrEqual(low.AllItems.Count, FloraMacalania.LowMaxItems);
            Assert.LessOrEqual(high.AllItems.Count, FloraMacalania.HighMaxItems);
            Assert.Less(low.AllItems.Count, high.AllItems.Count);
        }

        [Test]
        public void OnlyNaturalGroundTakesGrowth()
        {
            Assert.IsTrue(FloraMacalania.GrowsOn(SceneKind.GroundCrystal));
            Assert.IsTrue(FloraMacalania.GrowsOn(SceneKind.GroundIce));
            Assert.IsTrue(FloraMacalania.GrowsOn(SceneKind.GroundSoil));
            Assert.IsTrue(FloraMacalania.GrowsOn(SceneKind.GroundRock));
            Assert.IsTrue(FloraMacalania.GrowsOn(SceneKind.Mound));
            Assert.IsFalse(FloraMacalania.GrowsOn(SceneKind.GroundPaving), "the temple road's paving stays clear");
            Assert.IsFalse(FloraMacalania.GrowsOn(SceneKind.GroundWood));
            Assert.IsFalse(FloraMacalania.GrowsOn(SceneKind.Wall));
            Assert.IsFalse(FloraMacalania.GrowsOn(SceneKind.Sky));
            Assert.IsFalse(FloraMacalania.GrowsOn(SceneKind.Prop));
        }

        [Test]
        public void PatchReadsTheWalkFieldInMetres()
        {
            var g = Field();
            var p = FloraMacalania.PatchAt(g, new Vector3(140, 20, 200), Vector3.up);
            Assert.AreEqual(10f, p.FromWalk, .3f);
            Assert.AreEqual(2f, p.AboveWalk, 1e-4f);
            Assert.AreEqual(0f, p.Slope, 1e-4f);
            Assert.AreEqual(p.FromWalk, p.FromCamera, "the camera follows the walk path");
            var outside = FloraMacalania.PatchAt(g, new Vector3(Width + 100, 0, 200), Vector3.up);
            Assert.AreEqual((Width - 2.5f - 40f + 100f) / 10f, outside.FromWalk, .3f, "beyond the field the distance keeps growing");
            var steep = FloraMacalania.PatchAt(g, new Vector3(140, 0, 200), new Vector3(0, .5f, .866f));
            Assert.AreEqual(.5f, steep.Slope, 1e-3f);
        }

        [Test]
        public void NothingGrowsHighAboveTheFloorNorOnSteepFaces()
        {
            var high = new FloraMacalania.Anchor
            {
                Vertices = new[] { new Vector3(100, 300, 0), new Vector3(100, 300, Width), new Vector3(Width, 300, Width), new Vector3(Width, 300, 0) },
                Triangles = new[] { 0, 1, 2, 0, 2, 3 },
                LocalToWorld = Matrix4x4.identity,
                Kind = SceneKind.GroundCrystal,
            };
            Assert.AreEqual(0, FloraMacalania.ComputeData(FloraSet.Macalania, new[] { high }, Blue(), Field(), null, true).AllItems.Count,
                "a deck or canopy top 30 m over the floor is not ground");
            var wall = new FloraMacalania.Anchor
            {
                Vertices = new[] { new Vector3(200, 0, 0), new Vector3(200, 200, 0), new Vector3(200, 200, Width), new Vector3(200, 0, Width) },
                Triangles = new[] { 0, 1, 2, 0, 2, 3 },
                LocalToWorld = Matrix4x4.identity,
                Kind = SceneKind.GroundCrystal,
            };
            Assert.AreEqual(0, FloraMacalania.ComputeData(FloraSet.Macalania, new[] { wall }, Blue(), Field(), null, true).AllItems.Count);
        }

        [Test]
        public void VineTintIsTheRegionsPaletteAndOffElsewhere()
        {
            Assert.AreEqual(0f, FloraMacalania.VineTint(FloraSet.Default, Blue()).w, "Kilika's vines stay green");
            Assert.AreEqual(0f, FloraMacalania.VineTint(FloraSet.Macalania, FloraMacalania.Palette.From(null)).w);
            var t = FloraMacalania.VineTint(FloraSet.Macalania, Blue());
            Assert.AreEqual(1f, t.w);
            Color.RGBToHSV(new Color(t.x, t.y, t.z), out float h, out _, out _);
            Color.RGBToHSV(Leaf, out float leafHue, out _, out _);
            Assert.AreEqual(leafHue, h, .01f);
        }

        [TestCase(FloraMacalania.Cover)]
        [TestCase(FloraMacalania.Spray)]
        [TestCase(FloraMacalania.Flower)]
        [TestCase(FloraMacalania.Shard)]
        [TestCase(FloraMacalania.Mote)]
        public void PiecesAreSmallOriginalMeshes(int kind)
        {
            var p = FloraMacalania.Piece(kind);
            int tris = p.Indices.Count / 3;
            Assert.Greater(tris, 0);
            Assert.LessOrEqual(tris, 48, "cheap enough to draw thousands");
            Assert.AreEqual(p.Vertices.Count, p.Normals.Count);
            Assert.AreEqual(p.Vertices.Count, p.Colours.Count);
            Assert.IsTrue(p.Indices.All(i => i >= 0 && i < p.Vertices.Count));
            Assert.AreEqual(p.Vertices.Count, p.Uvs.Count, "every corner wears its texture");
            Assert.IsTrue(p.Uvs.All(t => t.x >= -1e-4f && t.x <= 1.0001f && t.y >= -1e-4f && t.y <= 1.0001f), "inside its window");
            if (kind <= FloraMacalania.Flower)
            {
                Assert.AreEqual(0f, p.Colours.Min(c => c.r), 1e-4f, "rooted at weight 0");
                Assert.AreEqual(1f, p.Colours.Max(c => c.r), 1e-4f, "free tips at weight 1");
                Assert.GreaterOrEqual(p.Vertices.Min(v => v.y), -1e-4f, "grows up from the ground");
            }
            if (kind == FloraMacalania.Flower || kind == FloraMacalania.Mote)
                Assert.AreEqual(1f, p.Colours.Max(c => c.b), 1e-4f, "petals and motes carry their own light");
        }

        // ---- round 4: the pieces wear the room's own textures ------------------------------------------------------

        private const int Tile = 16;

        /// <summary>A probe tile: the left half lit crystal (bright veins on mid blue), the right half cut away.</summary>
        private static Color32[] HalfCut()
        {
            var t = new Color32[Tile * Tile];
            for (int y = 0; y < Tile; y++)
                for (int x = 0; x < Tile; x++)
                    t[y * Tile + x] = x >= Tile / 2 ? new Color32(250, 250, 250, 0)
                        : (x + y) % 5 == 0 ? new Color32(200, 235, 255, 255) : new Color32(40, 90, 150, 255);
            return t;
        }

        private static readonly Color LeafWorn = new Color(.4f, .7f, .9f);
        private static readonly Color GroundWorn = new Color(.2f, .3f, .5f);
        private static readonly Vector4[] LeafWindows = { new Vector4(0, 0, .375f, .375f), new Vector4(.125f, .25f, .375f, .375f) };
        private static readonly Vector4[] GroundWindows = { new Vector4(.5f, .5f, .375f, .375f) };

        private static FloraMacalania.Palette Textured() => FloraMacalania.Palette.From(new[]
        {
            new FloraMacalania.PaletteSource { Kind = SceneKind.CrystalFoliage, Mean = Leaf, Triangles = 900, MaterialIndex = 5,
                Windows = LeafWindows, Glow = new Color(.7f, .9f, 1f), Worn = LeafWorn, Light = new Color(.8f, .85f, .9f, 1f) },
            new FloraMacalania.PaletteSource { Kind = SceneKind.GroundCrystal, Mean = Ground, Triangles = 1200, MaterialIndex = 7,
                Windows = GroundWindows, Glow = new Color(.6f, .8f, .9f), Worn = GroundWorn },
        });

        [Test]
        public void WindowsTakeTheOpaqueLitPartOfATexture()
        {
            var w = FloraMacalania.TextureWindows(HalfCut(), Tile, .5f, out var glow, out var worn);
            Assert.Greater(w.Length, 0);
            Assert.LessOrEqual(w.Length, FloraMacalania.MaxWindows);
            foreach (var r in w)
            {
                Assert.LessOrEqual(r.x + r.z, .5f + 1e-4f, "never over the cut-away half");
                Assert.AreEqual(FloraMacalania.WindowShare, r.z, 1f / Tile);
                Assert.AreEqual(r.z, r.w, 1e-6f);
            }
            Assert.Greater(glow.b, .9f, "the glow is the brightest texels' colour");
            Assert.Greater(glow.g, .85f);
            // the worn mean is the kept texels' own mean (mid blue with some veins): below the glow, never the cut white
            Assert.Less(worn.b, glow.b);
            Assert.Greater(worn.b, 150f / 255f);
            Assert.Less(worn.r, .4f, "the cut-away white is never counted");
            Assert.AreEqual(0, FloraMacalania.TextureWindows(null, Tile, 0f, out _, out _).Length);
            var none = new Color32[Tile * Tile];
            Assert.AreEqual(0, FloraMacalania.TextureWindows(none, Tile, .5f, out _, out _).Length, "a texture cut away entirely gives none");
        }

        [Test]
        public void LeavesTakeTheCardsLightAndNeverGetDarker()
        {
            var ground = new Vector4(.3f, .4f, .9f, 1f);
            var skin = new FloraMacalania.Skin { Light = new Color(.8f, .6f, .5f, 1f), HasLight = true };
            var lifted = FloraMacalania.Lift(ground, skin, .7f);
            Assert.Greater(lifted.x, ground.x, "raised toward the card's light");
            Assert.Greater(lifted.y, ground.y);
            Assert.AreEqual(ground.z, lifted.z, 1e-6f, "never darker than the ground's light");
            Assert.AreEqual(ground, FloraMacalania.Lift(ground, null, .7f));
            Assert.AreEqual(ground, FloraMacalania.Lift(ground, new FloraMacalania.Skin(), .7f), "no known light: the ground's");
        }

        [Test]
        public void EveryPieceWearsAWindowOfItsRoomTextureOneDrawPerTexture()
        {
            var d = Build(palette: Textured());
            Assert.Greater(d.AllItems.Count, 0);
            var all = LeafWindows.Concat(GroundWindows).ToList();
            foreach (var it in Rooted(d))
                Assert.IsTrue(all.Contains(it.Window), "a window of one of the room's own textures");
            for (int k = 0; k < FloraMacalania.Mote; k++) // motes are points of light, untextured
            {
                var groups = d.Groups.Where(g => g.Kind == k).ToList();
                int at = d.KindStart[k];
                foreach (var g in groups)
                {
                    Assert.AreEqual(at, g.Start, "a kind's draws tile its range");
                    Assert.Greater(g.Count, 0);
                    Assert.IsTrue(g.MaterialIndex == 5 || g.MaterialIndex == 7, "textured from the room's own materials");
                    // leaves tone against their texture's mean (lit windows read luminous); shards against the
                    // windows they wear (they average to their ground)
                    var want = k == FloraMacalania.Shard ? (g.MaterialIndex == 5 ? LeafWorn : GroundWorn)
                        : g.MaterialIndex == 5 ? Leaf : Ground;
                    Assert.AreEqual((Vector4)want, g.Mean, "each kind's tone reference");
                    for (int i = g.Start; i < g.Start + g.Count; i++)
                        Assert.IsTrue((g.MaterialIndex == 5 ? LeafWindows : GroundWindows).Contains(d.AllItems[i].Window),
                            "each draw's pieces wear its texture");
                    at += g.Count;
                }
                Assert.AreEqual(d.KindStart[k] + d.KindCount[k], at);
                Assert.AreEqual(groups.Count, groups.Select(g => g.MaterialIndex).Distinct().Count(), "one draw per texture");
            }
        }

        [Test]
        public void UntexturedColoursStillDrawInOneGroup()
        {
            var d = Build();
            Assert.Greater(d.AllItems.Count, 0);
            Assert.IsTrue(d.Groups.All(g => g.MaterialIndex == -1));
            Assert.AreEqual(d.AllItems.Count, d.Groups.Sum(g => g.Count));
            Assert.IsTrue(d.AllItems.All(i => i.Window == new Vector4(0, 0, 1, 1)));
        }

        [Test]
        public void ItemLayoutMatchesTheShader()
        {
            Assert.AreEqual(FloraMacalania.Stride, System.Runtime.InteropServices.Marshal.SizeOf<FloraMacalania.Item>());
        }

        [Test]
        public void VinesWearTheLeadingCrystalTextureInTheRegionOnly()
        {
            Assert.IsNull(FloraMacalania.VineSkin(FloraSet.Default, Textured()), "Kilika's vines keep their own");
            var s = FloraMacalania.VineSkin(FloraSet.Macalania, Textured());
            Assert.IsNotNull(s);
            Assert.AreEqual(5, s!.MaterialIndex);
            Assert.AreEqual(LeafWindows[0], s.Windows[0]);
            Assert.Greater(s.Glow.b, .9f);
        }

        [Test]
        public void ALowerForestFloorFarBelowThePathGetsLess()
        {
            // a floor 10 m below the walk is seen from above: the budget goes to the path's own level first
            int Count(float y) => Rooted(FloraMacalania.ComputeData(FloraSet.Macalania,
                new[] { Plane(0, Width, 0, Width, SceneKind.GroundCrystal, y) }, Blue(), Field(), null, true)).Count();
            int level = Count(0f), below = Count(-100f);
            Assert.Greater(below, 0, "the lower floor still has some");
            Assert.Less(below, level * .6f, "but far less than the path's level");
        }

        /// <summary>
        /// Review B404: HLSL's pow(x, y) is exp2(y * log2(x)), NaN for any x below 0, and a NaN pixel spreads through
        /// MSAA, SSAO and bloom. The crystal rim took pow(1 - abs(dot(n, eye)), 2.5): two unit vectors whose dot rounds a
        /// hair past 1 give a negative base. Every pow in the crystal shader takes a clamped base.
        /// </summary>
        [Test]
        public void EveryPowInTheCrystalShaderTakesAClampedBase()
        {
            string path = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "Resources", "FloraCrystal.shader");
            string src = File.ReadAllText(path);
            var unclamped = new List<string>();
            int count = 0;
            foreach (Match m in Regex.Matches(src, @"\bpow\s*\("))
            {
                int i = m.Index + m.Length, depth = 0, start = i;
                for (; i < src.Length; i++)
                {
                    char c = src[i];
                    if (c == '(') depth++;
                    else if (c == ')') { if (depth == 0) break; depth--; }
                    else if (c == ',' && depth == 0) break;
                }
                string bas = src.Substring(start, i - start).Trim();
                count++;
                if (!Regex.IsMatch(bas, @"^(?:saturate|max)\s*\(")) unclamped.Add(bas);
            }
            Assert.That(count, Is.GreaterThan(2), "the crystal shader's pows were read");
            Assert.That(unclamped, Is.Empty, "a pow base that can fall below 0 gives NaN: wrap it in saturate() or max(0, ...)");
        }

        // ---- lane B532: the crystal looks ---------------------------------------------------------------------------

        private static FloraMacalania.BuiltData BuildLook(FloraMacalania.CrystalLook look) =>
            FloraMacalania.ComputeData(FloraSet.Macalania, new[] { Plane(0, Width, 0, Width) }, Blue(), Field(), null, true, null, look);

        [Test]
        public void TheLookIsReadFromItsArgumentAndDefaultsToCurrent()
        {
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.ParseLook(null));
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.ParseLook("nonsense"));
            Assert.AreEqual(FloraMacalania.CrystalLook.Frost, FloraMacalania.ParseLook(" Frost "));
            Assert.AreEqual(FloraMacalania.CrystalLook.Rooted, FloraMacalania.ParseLook("rooted"));
            Assert.AreEqual(FloraMacalania.CrystalLook.Accents, FloraMacalania.ParseLook("ACCENTS"));
            Assert.AreEqual(FloraMacalania.CrystalLook.Lake, FloraMacalania.ParseLook("lake"));
            Assert.IsNull(FloraMacalania.ParseLookArg("auto"), "auto lets each room take its own look");
        }

        [Test]
        public void LakeRoomsTakeTheLakeAndTheOldLooksStayAskable()
        {
            // lane B548: a frozen lake wears the lake (no pieces); the forest keeps Current; an asked old look wins
            Assert.AreEqual(FloraMacalania.CrystalLook.Lake, FloraMacalania.RoomLook(true, null));
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.RoomLook(false, null));
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.RoomLook(false, FloraMacalania.CrystalLook.Lake),
                "the lake look needs a lake");
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.RoomLook(true, FloraMacalania.CrystalLook.Current));
            Assert.AreEqual(FloraMacalania.CrystalLook.Frost, FloraMacalania.RoomLook(true, FloraMacalania.CrystalLook.Frost));
        }

        [Test]
        public void TheLakeLookPlacesNoPieces()
        {
            var lake = BuildLook(FloraMacalania.CrystalLook.Lake);
            Assert.AreEqual(0, lake.AllItems.Count, "the region gate gives a frozen lake no pieces of ours");
            Assert.Greater(BuildLook(FloraMacalania.CrystalLook.Current).AllItems.Count, 0, "the same ground grows pieces in Current");
        }

        [Test]
        public void FrostPlacesTheSamePiecesAsCurrent()
        {
            var a = BuildLook(FloraMacalania.CrystalLook.Current);
            var b = BuildLook(FloraMacalania.CrystalLook.Frost);
            Assert.AreEqual(a.AllItems.Count, b.AllItems.Count, "frost changes only how the pieces are drawn");
            for (int i = 0; i < a.AllItems.Count; i++) Assert.AreEqual(a.AllItems[i].Position, b.AllItems[i].Position);
        }

        [Test]
        public void RootedGrowsNoLeafCarpetAndFewerLargerClusters()
        {
            var cur = BuildLook(FloraMacalania.CrystalLook.Current);
            var rooted = BuildLook(FloraMacalania.CrystalLook.Rooted);
            Assert.AreEqual(0, rooted.KindCount[FloraMacalania.Cover], "no leaf carpet");
            Assert.Greater(rooted.KindCount[FloraMacalania.Shard], 0);
            Assert.Less(rooted.AllItems.Count, cur.AllItems.Count / 2, "far fewer pieces");
            float MeanShard(FloraMacalania.BuiltData d) => d.AllItems.Where(i => i.Kind == FloraMacalania.Shard).Average(i => i.Scale);
            Assert.Greater(MeanShard(rooted), MeanShard(cur) * 1.3f, "larger clusters");
            Assert.IsTrue(rooted.AllItems.Where(i => i.Kind == FloraMacalania.Shard).All(i => i.Position.y < 0f),
                "clusters are bedded into the ground, never standing on it");
        }

        [Test]
        public void RootedClustersGatherInGroupsWithOpenGroundBetween()
        {
            var shards = BuildLook(FloraMacalania.CrystalLook.Rooted).AllItems.Where(i => i.Kind == FloraMacalania.Shard).ToList();
            // 4 m cells over the far ground: many empty cells and some full ones (groups), not an even sprinkle
            var cells = new Dictionary<(int, int), int>();
            foreach (var s in shards.Where(s => s.Position.x > 120f))
            {
                var key = ((int)(s.Position.x / 40f), (int)(s.Position.z / 40f));
                cells[key] = cells.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            int total = (int)((Width - 120f) / 40f) * (int)(Width / 40f);
            Assert.Greater(total - cells.Count, total / 5, "open ground between the groups");
            Assert.Greater(cells.Values.Max(), 3, "some cells hold a group");
        }

        [Test]
        public void AccentsKeepTheRoomsOwnCrystalAndAddOnlySmallPieces()
        {
            var cur = BuildLook(FloraMacalania.CrystalLook.Current);
            var acc = BuildLook(FloraMacalania.CrystalLook.Accents);
            Assert.AreEqual(0, acc.KindCount[FloraMacalania.Cover]);
            Assert.AreEqual(0, acc.KindCount[FloraMacalania.Spray]);
            Assert.Greater(acc.KindCount[FloraMacalania.Flower] + acc.KindCount[FloraMacalania.Shard], 0);
            Assert.Less(acc.AllItems.Count, cur.AllItems.Count / 4);
            Assert.IsTrue(acc.AllItems.Where(i => i.Kind == FloraMacalania.Shard).All(i => i.Scale <= .85f), "accent shards are small");
        }
    }
}
