// FFXU (lane B548, macalania-lake): the frozen lake's rules. Which rooms are frozen lakes, which of their materials wear
// the lake (and which of those are the lake's own deep ice), the strengths a run asks for, and the shader's passes.
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FloraLakeTests
    {
        // the census of the lake rooms (B532 r2 logs): level ice triangles, crystal tree materials
        [TestCase(21540, 0, true, TestName = "maca00 is a frozen lake")]
        [TestCase(21182, 0, true, TestName = "maca02 is a frozen lake")]
        [TestCase(1007, 0, true, TestName = "maca04 (the far lake under fog) is a frozen lake")]
        [TestCase(2000, 3, false, TestName = "the crystal forest (crystal trees) is not")]
        [TestCase(69, 0, false, TestName = "mcfr14 (a little snow) is not")]
        public void AFrozenLakeIsMacalaniasSetWithLevelIceAndNoCrystalTrees(int iceTris, int crystalTrees, bool lake)
        {
            Assert.AreEqual(lake, FloraLake.IsLakeRoom(FloraSet.Macalania, iceTris, crystalTrees));
        }

        [Test]
        public void OnlyMacalaniasSetHasFrozenLakes()
        {
            Assert.IsFalse(FloraLake.IsLakeRoom(FloraSet.Default, 50000, 0), "an icy room elsewhere keeps the general flora");
        }

        private static FoliageMeasures Measured(float r, float g, float b, float sat, int tris = 400) => new FoliageMeasures
        {
            TextureMeasured = true, MeanR = r, MeanG = g, MeanB = b, Saturation = sat, Triangles = tris,
        };

        private static readonly FoliageMeasures BlueIce = Measured(.20f, .36f, .52f, .32f);
        private static readonly FoliageMeasures LilacSnow = Measured(.74f, .76f, .84f, .08f);
        private static readonly FoliageMeasures WarmWood = Measured(.46f, .34f, .22f, .30f);

        [Test]
        public void IceSnowBanksAndIceBlocksWearTheLake()
        {
            foreach (var kind in new[] { SceneKind.GroundIce, SceneKind.GroundCrystal, SceneKind.GroundRock, SceneKind.Mound, SceneKind.Wall })
                Assert.IsTrue(FloraLake.IsCandidate(kind, BlueIce, 0f, 1f, Vector4.zero), kind.ToString());
            Assert.IsTrue(FloraLake.IsCandidate(SceneKind.Prop, LilacSnow, 0f, 1f, Vector4.zero), "a snow drift prop");
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.Prop, WarmWood, 0f, 1f, Vector4.zero), "machina, tents and signs keep theirs");
        }

        [Test]
        public void WaterSkyLightsPlantsCardsAndBlendsNeverWearTheLake()
        {
            foreach (var kind in new[] { SceneKind.Water, SceneKind.Sky, SceneKind.Light, SceneKind.CrystalTree, SceneKind.CrystalFoliage,
                         SceneKind.Canopy, SceneKind.Undergrowth, SceneKind.Trunk, SceneKind.Backdrop })
                Assert.IsFalse(FloraLake.IsCandidate(kind, BlueIce, 0f, 1f, Vector4.zero), kind.ToString());
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.GroundIce, BlueIce, 1f, 1f, Vector4.zero), "additive");
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.GroundIce, BlueIce, 0f, 0f, Vector4.zero), "no depth write");
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.GroundIce, BlueIce, AlphaBlend, 0f, Vector4.zero), "a blended sheet without depth");
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.GroundIce, BlueIce, 0f, 1f, new Vector4(.6f, .6f, .6f, 0)), "glowing");
            var water = BlueIce;
            water.Water = true;
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.GroundIce, water, 0f, 1f, Vector4.zero), "the game's water");
            var cut = LilacSnow;
            cut.Cut = true;
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.Prop, cut, 0f, 1f, Vector4.zero), "alpha-cut cards");
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.Prop, LilacSnow, AlphaBlend, 1f, Vector4.zero), "blended props");
            Assert.IsFalse(FloraLake.IsCandidate(SceneKind.CrystalFoliage, cut, 0f, 1f, Vector4.zero), "crystal cards");
        }

        private const float AlphaBlend = (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha;

        // maca00/maca03 r3 census: the lake's own sheets are the game's soft-edged layers (PhyreIceShader and lit ice, dst
        // OneMinusSrcAlpha with a depth write, some alpha cut at the shore); they are most of the lake and wear it
        [Test]
        public void TheLakesSoftEdgedSheetsWearTheLake()
        {
            var cutIce = BlueIce;
            cutIce.Cut = true;
            foreach (var kind in new[] { SceneKind.GroundIce, SceneKind.GroundCrystal, SceneKind.GroundRock, SceneKind.Mound, SceneKind.Wall })
            {
                Assert.IsTrue(FloraLake.IsCandidate(kind, cutIce, AlphaBlend, 1f, Vector4.zero), kind + " blended over the bed");
                Assert.IsTrue(FloraLake.IsCandidate(kind, cutIce, 0f, 1f, Vector4.zero), kind + " alpha cut at the shore");
            }
            Assert.IsTrue(FloraLake.IsDeepIce(SceneKind.GroundIce, cutIce), "a blended lake sheet is deep ice");
        }

        [Test]
        public void EveryRefusalIsNamedForTheCensus()
        {
            Assert.IsNull(FloraLake.Refusal(SceneKind.GroundIce, BlueIce, 0f, 1f, Vector4.zero));
            Assert.AreEqual("blended", FloraLake.Refusal(SceneKind.GroundIce, BlueIce, 1f, 1f, Vector4.zero));
            Assert.AreEqual("blended", FloraLake.Refusal(SceneKind.Prop, LilacSnow, AlphaBlend, 1f, Vector4.zero));
            Assert.AreEqual("no depth write", FloraLake.Refusal(SceneKind.GroundIce, BlueIce, 0f, 0f, Vector4.zero));
            Assert.AreEqual("no depth write", FloraLake.Refusal(SceneKind.GroundIce, BlueIce, AlphaBlend, 0f, Vector4.zero));
            Assert.AreEqual("glows", FloraLake.Refusal(SceneKind.GroundIce, BlueIce, 0f, 1f, new Vector4(.6f, 0, 0, 0)));
            Assert.AreEqual("warm prop", FloraLake.Refusal(SceneKind.Prop, WarmWood, 0f, 1f, Vector4.zero));
            Assert.AreEqual("kind", FloraLake.Refusal(SceneKind.Sky, BlueIce, 0f, 1f, Vector4.zero));
            var cut = LilacSnow;
            cut.Cut = true;
            Assert.AreEqual("cut", FloraLake.Refusal(SceneKind.Prop, cut, 0f, 1f, Vector4.zero));
            var empty = BlueIce;
            empty.Triangles = 0;
            Assert.AreEqual("empty", FloraLake.Refusal(SceneKind.GroundIce, empty, 0f, 1f, Vector4.zero));
        }

        [Test]
        public void DeepIceIsTheLakesOwnBlueLevelIce()
        {
            Assert.IsTrue(FloraLake.IsDeepIce(SceneKind.GroundIce, BlueIce));
            Assert.IsTrue(FloraLake.IsDeepIce(SceneKind.GroundCrystal, BlueIce), "the far frozen floor");
            // the lake's big ground sheets paint snow and ice in one texture (grey on average, blue by vertex colour):
            // they may carry cracks, and the shader keeps them to the ice's own texels
            Assert.IsTrue(FloraLake.IsDeepIce(SceneKind.GroundIce, LilacSnow), "mixed snow-and-ice ground: cracks on its ice texels");
            Assert.IsFalse(FloraLake.IsDeepIce(SceneKind.GroundIce, WarmWood), "warm ground: no cracks");
            Assert.IsFalse(FloraLake.IsDeepIce(SceneKind.Mound, BlueIce), "banks and mounds: no cracks");
            Assert.IsFalse(FloraLake.IsDeepIce(SceneKind.Wall, BlueIce), "walls: no cracks");
        }

        [Test]
        public void DeepCracksKeepToTheFloorsHeight()
        {
            // the lake's level ice is the floor walked on: whole cracks there and below it
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(0f));
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(-40f), "ice below the floor (a sunken shelf) keeps its cracks");
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(FloraLake.DeepFullAboveFloor), "a floe or ledge a little above the floor");
            // ground rising above the floor (a snow ridge across the lake, a mountain's faces) carries none
            Assert.AreEqual(0f, FloraLake.DeepFloorFade(FloraLake.DeepNoneAboveFloor));
            Assert.AreEqual(0f, FloraLake.DeepFloorFade(34f), "maca00's far ridge, a median 3.4 m above the floor (r8 masks)");
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(-12f), "maca00's far lake, 1.2 m below the floor");
            Assert.AreEqual(0f, FloraLake.DeepFloorFade(600f), "a mountain face 60 m up");
            float mid = FloraLake.DeepFloorFade((FloraLake.DeepFullAboveFloor + FloraLake.DeepNoneAboveFloor) * .5f);
            Assert.That(mid, Is.InRange(.4f, .6f), "a soft fade between, never a cut line along a contour");
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(float.NaN), "no floor height: cracks as the material allows");
            for (float h = -10f; h < 120f; h += 5f)
                Assert.LessOrEqual(FloraLake.DeepFloorFade(h + 5f), FloraLake.DeepFloorFade(h), "fades only upward");

            // near the floor ice tilted up to about 28 degrees may crack (a gentle lake shore, a tilted floe by the path),
            // never a ridge's or bank's steeper faces ...
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(0f, 20f, .9f), 1e-4f);
            Assert.AreEqual(0f, FloraLake.DeepFloorFade(0f, 20f, .8f), 1e-4f, "a bank's face by the path (37 degrees)");
            // ... far from it only ice lying flat: the frozen lake far out keeps its cracks, a mountain's foot or a far
            // drift at the floor's height (tilted 15-25 degrees) carries none
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(0f, 600f, 1f), 1e-4f, "the far lake, flat");
            Assert.Greater(FloraLake.DeepFloorFade(0f, 600f, .995f), .99f, "the far lake, a degree or two off level");
            Assert.AreEqual(0f, FloraLake.DeepFloorFade(0f, 600f, .96f), 1e-4f, "a far slope at the floor's height (16 degrees)");
            Assert.AreEqual(0f, FloraLake.DeepFloorFade(0f, 600f, .9f), 1e-4f, "a mountain's foot (25 degrees)");
            for (float d = 0f; d < 800f; d += 25f)
                Assert.LessOrEqual(FloraLake.DeepFloorFade(0f, d + 25f, .97f), FloraLake.DeepFloorFade(0f, d, .97f) + 1e-6f,
                    "a tilted texel only loses cracks further out");
            Assert.AreEqual(1f, FloraLake.DeepFloorFade(0f, float.NaN, float.NaN), "no field: cracks as the material allows");

            // the shader draws the same rule from the room's walk-mesh floor field
            string surface = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "FloraLakeSurface.hlsl"));
            float Define(string name) => float.Parse(Regex.Match(surface, "#define " + name + @"\s+([\d.]+)").Groups[1].Value,
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(FloraLake.DeepFullAboveFloor, Define("LAKE_DEEP_ABOVE_FULL"));
            Assert.AreEqual(FloraLake.DeepNoneAboveFloor, Define("LAKE_DEEP_ABOVE_NONE"));
            Assert.AreEqual(FloraLake.DeepFlatNear, Define("LAKE_DEEP_FLAT_NEAR"));
            Assert.AreEqual(FloraLake.DeepFlatFar, Define("LAKE_DEEP_FLAT_FAR"));
            Assert.AreEqual(FloraLake.DeepFlatNearUp, Define("LAKE_DEEP_FLAT_NEAR_UP"), 1e-6f);
            Assert.AreEqual(FloraLake.DeepFlatUp, Define("LAKE_DEEP_FLAT_UP"), 1e-6f);
            StringAssert.Contains("crackable *= LakeFloorFade(v.world, N.y);", surface, "deep cracks fade by the floor's height and flatness");
            StringAssert.Contains("float deepK = iceK * crackable;", surface);
        }

        [Test]
        public void StrengthsAreReadFromTheArgument()
        {
            // lane B559: the subtle look ships by default (no flag); "new" keeps B548's full strengths for A/B
            Assert.AreEqual(new Vector3(.6f, .55f, .65f), FloraLake.DefaultStrengths);
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths(null));
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths(""));
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths("nonsense"));
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths("subtle"));
            Assert.AreEqual(Vector3.one, FloraLake.ParseStrengths(" New "));
            Assert.AreEqual(Vector3.one, FloraLake.ParseStrengths("1,1,1"));
            // review: off and classic leave the game's surfaces (FoliageRuntime.LakeOn); nothing else does
            Assert.IsTrue(FloraLake.IsOff("off"));
            Assert.IsTrue(FloraLake.IsOff(" Classic "));
            Assert.IsFalse(FloraLake.IsOff(null));
            Assert.IsFalse(FloraLake.IsOff("subtle"));
            Assert.IsFalse(FloraLake.IsOff("new"));
            Assert.AreEqual(new Vector3(1f, 0f, 0f), FloraLake.ParseStrengths("ice"));
            Assert.AreEqual(new Vector3(0f, 1f, 0f), FloraLake.ParseStrengths(" Wind "));
            Assert.AreEqual(new Vector3(.5f, 2f, 0f), FloraLake.ParseStrengths(".5,9,-1"), "clamped to 0..2");
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths("NaN,1,1"));
            var subtle = FloraLake.ParseStrengths("subtle");
            var strong = FloraLake.ParseStrengths("strong");
            Assert.Less(subtle.x, 1f);
            Assert.Greater(strong.x, 1f);
            Assert.IsTrue(FloraLake.IsMaskView(" Masks "), "the census mask view");
            Assert.IsFalse(FloraLake.IsMaskView("strong"));
            Assert.IsFalse(FloraLake.IsMaskView(null));
            Assert.IsTrue(FloraLake.IsPlaceView(" Place "), "the place view (height, distance, tilt)");
            Assert.IsFalse(FloraLake.IsPlaceView("masks"));
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths("place"), "the place view keeps the default strengths");
            Assert.AreEqual(FloraLake.DefaultStrengths, FloraLake.ParseStrengths("masks"), "the mask view keeps the default strengths");
        }

        [Test]
        public void TheLakeShaderWrapsTheClassicSurfaceWithEveryPass()
        {
            var shader = Resources.Load<Shader>("FloraLakeMap");
            Assert.IsNotNull(shader, "Resources/FloraLakeMap.shader");
            Assert.AreEqual("FFXU/Flora/LakeMap", shader.name);
            string dir = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora");
            string text = File.ReadAllText(Path.Combine(dir, "Resources", "FloraLakeMap.shader"));
            foreach (var mode in new[] { "UniversalForward", "DepthOnly", "DepthNormals", "ShadowCaster" })
                Assert.IsTrue(Regex.IsMatch(text, "\"LightMode\"\\s*=\\s*\"" + mode + "\""), mode);
            string surface = File.ReadAllText(Path.Combine(dir, "FloraLakeSurface.hlsl"));
            StringAssert.Contains("#include \"Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl\"", surface);
            // the depth pass is the game's: Frag cuts as the see-through does and by the texture's alpha, and writes depth
            // only where the material does (the lake's blended and alpha-cut sheets)
            StringAssert.IsMatch(@"float4 LakeDepthFrag\(Varyings v\) : SV_Target\s*\{\s*Frag\(v\);", surface, "the depth pass runs the game's cuts");
            var depthPass = Regex.Match(text, "\"LightMode\"\\s*=\\s*\"DepthOnly\".*?ENDHLSL", RegexOptions.Singleline).Value;
            StringAssert.Contains("ZWrite [_ZWrite]", depthPass, "depth only where the game writes it");
            StringAssert.Contains("multi_compile_local _ FFX_ALPHA_TEST", depthPass, "alpha-cut sheets cut their depth");
            StringAssert.Contains("float4 colour = Frag(v);", surface, "the game's colour first, the lake on top");
            StringAssert.Contains("if (master <= .001) return colour;", surface, "off draws the game's surface exactly");
            // the lake accepts blended ground of any source factor: a premultiplied sheet (src One) is worked on straight
            // and premultiplied again, so the lake's added light keeps to the sheet's alpha
            StringAssert.IsMatch(@"#if FFX_PREMUL\s+//[^#]*float3 straight = colour\.rgb / max\(colour\.a, 1e-4\);", surface,
                "a premultiplied sheet is unpremultiplied first");
            StringAssert.IsMatch(@"#if FFX_PREMUL\s+rgb \*= colour\.a;\s+#endif\s+return float4\(rgb, colour\.a\);", surface,
                "and premultiplied again last");
        }

        [Test]
        public void MovingPatternsWrapWithTheWindClock()
        {
            // the wind clock wraps at 1024 s; a pattern moving along x repeats every `period` cells, and must move a whole
            // number of periods in one clock so the wrap is seamless
            string surface = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "FloraLakeSurface.hlsl"));
            var periods = new System.Collections.Generic.HashSet<float>();
            foreach (Match m in new Regex(@"LakeNoiseX\([^;]*?,\s*([\d.]+)\)").Matches(surface))
                periods.Add(float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            int count = 0;
            foreach (Match m in new Regex(@"\bt\s*\*\s*\(([\d.]+)\s*\*\s*([\d.]+)\s*/\s*1024\.0\)").Matches(surface))
            {
                float turns = float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                float period = float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.AreEqual(Mathf.Round(turns), turns, m.Value + ": a whole number of periods per clock");
                Assert.IsTrue(periods.Contains(period), m.Value + ": moves by a pattern's own period " + string.Join(",", periods));
                count++;
            }
            foreach (Match m in new Regex(@"\bt\s*\*\s*\(([\d.]+)\s*\*\s*FOLIAGE_W\)").Matches(surface))
            {
                float turns = float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.AreEqual(Mathf.Round(turns), turns, m.Value + ": whole turns per clock");
            }
            Assert.That(count, Is.GreaterThanOrEqualTo(2), "the snakes and the far haze");
        }

        // lane B558: the warm-ground gate reproduces the shader's ice + snow mask at room load
        [Test]
        public void TheMaskTouchesCoolIceAndSnowButNotWarmGround()
        {
            Assert.That(FloraLake.MaskWeight(.25f, .35f, .5f), Is.GreaterThan(.5f), "pale blue snow");
            Assert.That(FloraLake.MaskWeight(.08f, .14f, .30f), Is.GreaterThan(.01f), "deep blue ice");
            Assert.AreEqual(0f, FloraLake.MaskWeight(.4f, .28f, .18f), 1e-6f, "warm brown soil");
            Assert.AreEqual(0f, FloraLake.MaskWeight(.3f, .3f, .2f), 1e-6f, "olive moss");
        }

        private static Color32[] Fill(int size, Color32 a, Color32 b, int everyB)
        {
            var t = new Color32[size * size];
            for (int i = 0; i < t.Length; i++) t[i] = everyB > 0 && i % everyB == 0 ? b : a;
            return t;
        }

        [Test]
        public void AWarmTextureHasNoMaskShareAndACoolOneDoes()
        {
            var warm = new Color32(102, 72, 46, 255);
            var blue = new Color32(64, 90, 128, 255);
            var one = new Vector4(1, 1, 1, 1);
            var lights = new System.Collections.Generic.List<Color> { new Color(.5f, .5f, .5f), new Color(1f, 1f, 1f) };
            Assert.AreEqual(0f, FloraLake.MaskShare(Fill(64, warm, warm, 0), 64, 0, one, Vector3.one, lights), "warm soil keeps the game's material");
            Assert.That(FloraLake.MaskShare(Fill(64, blue, blue, 0), 64, 0, one, Vector3.one, lights), Is.EqualTo(1f), "blue ice wears the lake");
            float mixed = FloraLake.MaskShare(Fill(64, warm, blue, 50), 64, 0, one, Vector3.one, lights);
            Assert.That(mixed, Is.GreaterThan(FloraLake.MinMaskShare), "a few cool texels in warm ground keep the lake");
            Assert.That(FloraLake.MaskShare(Fill(64, blue, blue, 0), 64, 0, one, new Vector3(1.4f, 1f, .6f), lights), Is.LessThan(1f),
                "the room's colour scale counts (a warm room look)");
            Assert.AreEqual(1f, FloraLake.MaskShare(null, 64, 0, one, Vector3.one, lights), "no texture: the shader decides");
            var cut = Fill(64, blue, blue, 0);
            for (int i = 0; i < cut.Length; i++) cut[i].a = 0;
            Assert.AreEqual(0f, FloraLake.MaskShare(cut, 64, .5f, one, Vector3.one, lights), "alpha-cut texels never draw");
        }

        /// <summary>
        /// Lane B558 (B548 review finding 3): the four flora map shaders (lake, moss, path, foliage map) replace ClassicMap
        /// on the room's own surfaces, so they keep its forward stencil (clear bit 128 only, lane B185): each one's is
        /// ClassicMap's own block, read from ClassicMap.shader here rather than a second copy of its text. The SRP Batcher
        /// takes each of them: every Material property a map shader lists (a float, a vector; never its textures or its
        /// render states) is declared in ClassicSurface.hlsl's UnityPerMaterial, none left loose beside it (a loose vector
        /// made every copy a batch of its own). The game's map keywords stay plain local keywords for both stages:
        /// per-stage keywords compiled as many variants and made the Vulkan blobs about 5x bigger (lane B558 build logs).
        /// </summary>
        [Test]
        public void FloraMapShadersKeepClassicMapStencilAndBatching()
        {
            string look = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look");
            string classic = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Shaders", "ClassicSurface.hlsl"));
            var cbuffer = Regex.Match(classic, "CBUFFER_START\\(UnityPerMaterial\\).*?CBUFFER_END", RegexOptions.Singleline).Value;
            var declared = new System.Collections.Generic.HashSet<string>();
            foreach (Match m in Regex.Matches(cbuffer, @"\b(_[A-Za-z0-9]+)\b")) declared.Add(m.Groups[1].Value);
            Assert.IsTrue(declared.Contains("_FloraLakeMat") && declared.Contains("_PathReliefScale"), "the lake's and the path's per-material vectors");
            foreach (var surface in new[] { "Flora/FloraLakeSurface.hlsl", "Flora/FloraMossSurface.hlsl", "Flora/FloraPathSurface.hlsl", "Foliage/FoliageSurface.hlsl" })
            {
                string text = File.ReadAllText(Path.Combine(look, surface));
                Assert.IsFalse(Regex.IsMatch(text, @"^\s*float4\s+(_FloraLakeMat|_PathReliefScale)\s*;", RegexOptions.Multiline), surface + ": no loose per-material vector");
            }
            string classicMap = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Shaders", "Resources", "ClassicMap.shader"));
            string stencil = Normalise(ForwardPass(classicMap, @"Stencil\s*\{[^}]*\}"));
            StringAssert.StartsWith("Stencil", stencil, "ClassicMap's forward pass has a stencil to keep");
            // textures are not uniforms of the buffer, and the render states are Unity's own
            var notUniform = new System.Collections.Generic.HashSet<string> { "_Cull", "_ZTest", "_ZWrite", "_SrcBlend", "_DstBlend", "_BlendOp", "_AlphaToMask" };
            foreach (var shader in new[] { "Flora/Resources/FloraLakeMap.shader", "Flora/Resources/FloraMossMap.shader", "Flora/Resources/FloraPathMap.shader", "Foliage/Resources/FoliageMap.shader" })
            {
                string text = File.ReadAllText(Path.Combine(look, shader));
                string forward = Regex.Match(text, "\"LightMode\"\\s*=\\s*\"UniversalForward\".*?ENDHLSL", RegexOptions.Singleline).Value;
                Assert.AreEqual(stencil, Normalise(ForwardPass(text, @"Stencil\s*\{[^}]*\}")), shader + ": ClassicMap's own forward stencil");
                int listed = 0;
                var properties = Regex.Match(text, @"Properties\s*\{(.*?)\n\s*\}", RegexOptions.Singleline);
                Assert.IsTrue(properties.Success, shader + ": a Properties block");
                foreach (Match p in Regex.Matches(properties.Groups[1].Value, @"^\s*(?:\[[^\]]*\]\s*)*(_[A-Za-z0-9]+)\s*\(\s*""[^""]*""\s*,\s*(\w+)", RegexOptions.Multiline))
                {
                    string type = p.Groups[2].Value;
                    if (type == "2D" || type == "Cube" || notUniform.Contains(p.Groups[1].Value)) continue;
                    listed++;
                    Assert.IsTrue(declared.Contains(p.Groups[1].Value), shader + ": " + p.Groups[1].Value + " is a Material property outside UnityPerMaterial");
                }
                Assert.GreaterOrEqual(listed, 20, shader + ": its Properties block was read");
                foreach (var k in new[] { "FFX_FOG", "FFX_ALPHA_TEST", "FFX_UV1" })
                    StringAssert.Contains("multi_compile_local _ " + k, forward, shader + ": " + k + " a plain local keyword");
            }
            // lane B563: the nine other flora shaders' Properties floats moved into the same buffer (a second
            // UnityPerMaterial is illegal; left loose, the SRP Batcher skips the shader).
            // The floats are every name on the buffer's flora lines (the ones holding _MaxDistance and _SkinMean), so
            // one added there is guarded too (review: a hard-coded list missed the hero's six, and a loose
            // `float _Rim;` in FloraHero passed this test).
            var moved = new System.Collections.Generic.List<string>();
            foreach (Match line in Regex.Matches(cbuffer, @"^float[^;]*\b(?:_MaxDistance|_SkinMean)\b[^;]*;", RegexOptions.Multiline))
                foreach (Match n in Regex.Matches(line.Value, @"(_[A-Za-z0-9]+)\b")) moved.Add(n.Value);
            Assert.AreEqual(15, moved.Count, "the flora floats ClassicSurface.hlsl declares (B563)");
            string movedNames = string.Join("|", moved);
            foreach (var shader in new[]
            {
                "Flora/Resources/FloraBush.shader", "Flora/Resources/FloraCover.shader", "Flora/Resources/FloraCrystal.shader",
                "Flora/Resources/FloraDetail.shader", "Flora/Resources/FloraHero.shader", "Flora/Resources/FloraJointPlant.shader",
                "Flora/Resources/FloraUnderwater.shader", "Flora/Resources/FloraVine.shader", "Foliage/Resources/FoliageGrass.shader",
            })
            {
                string text = File.ReadAllText(Path.Combine(look, shader));
                var properties = Regex.Match(text, @"Properties\s*\{(.*?)\n\s*\}", RegexOptions.Singleline);
                Assert.IsTrue(properties.Success, shader + ": a Properties block");
                int listed = 0;
                foreach (Match p in Regex.Matches(properties.Groups[1].Value, @"^\s*(?:\[[^\]]*\]\s*)*(_[A-Za-z0-9]+)\s*\(\s*""[^""]*""\s*,\s*(\w+)", RegexOptions.Multiline))
                {
                    string type = p.Groups[2].Value;
                    if (type == "2D" || type == "Cube" || notUniform.Contains(p.Groups[1].Value)) continue;
                    listed++;
                    Assert.IsTrue(declared.Contains(p.Groups[1].Value), shader + ": " + p.Groups[1].Value + " is a Material property outside UnityPerMaterial");
                }
                Assert.Greater(listed, 0, shader + ": its Properties block was read");
                Assert.IsFalse(Regex.IsMatch(text, @"^\s*float[24]?\s+[^=;]*\b(" + movedNames + @")\b", RegexOptions.Multiline),
                    shader + ": a Properties float redeclared beside the shared buffer");
            }
        }

        /// <summary>
        /// Lane B563: every shader that replaces ClassicMap on map geometry has ClassicMap's TargetMask and TargetId
        /// passes (same names, same LightMode tags). The set is the map family's comparison in <c>MapSurfaces.Of</c>
        /// (not its water early-out: water is not a ClassicMap copy) plus every Resources shader a Look script copies
        /// onto a classic material.
        /// The passes are ClassicMap's, via UsePass. An include-only program is dropped: Unity reads #pragma before
        /// expanding includes, so FindPass never sees that pass.
        /// What ships today: the outline draws battlers and depth-tests the scene's depth, and battle grounds are
        /// ClassicMap, so no draw goes through these two passes. A renderer wearing one of these shaders would take
        /// ClassicMap's pass instead of the outline's fallback pass (<c>BattleTargetOutline.PassesFor</c>).
        /// </summary>
        [Test]
        public void MapReplacingShadersHaveClassicMapTargetPasses()
        {
            string runtime = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            var names = new System.Collections.Generic.HashSet<string>();
            string map = File.ReadAllText(Path.Combine(runtime, "Map", "MapRenderer.cs"));
            // Of() names Classic/Water before the family check and returns Solid. That is not a ClassicMap replacement.
            var of = Regex.Match(map, @"family != ""FFXU/Classic/Map"".*?return SurfaceKind\.None", RegexOptions.Singleline);
            Assert.IsTrue(of.Success, "MapRenderer.Of lists the map family");
            foreach (Match m in Regex.Matches(of.Value, @"""(FFXU/[^""]+)""")) names.Add(m.Groups[1].Value);
            foreach (string cs in Directory.GetFiles(Path.Combine(runtime, "Look"), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(cs);
                if (text.IndexOf("Resources.Load<Shader>(\"", System.StringComparison.Ordinal) < 0) continue; // no load to match
                // a bake shader loaded beside a copy is not a replacer: only the variable passed to new Material
                // whose copy then takes the classic material's properties
                foreach (Match load in Regex.Matches(text, @"(\w+)\s*=\s*Resources\.Load<Shader>\(""([^""]+)""\)"))
                {
                    string variable = load.Groups[1].Value;
                    var made = Regex.Match(text, @"new Material\(\s*" + variable + @"\s*\)");
                    if (!made.Success) continue;
                    string after = text.Substring(made.Index, System.Math.Min(400, text.Length - made.Index));
                    if (after.IndexOf("CopyPropertiesFromMaterial", System.StringComparison.Ordinal) < 0) continue;
                    names.Add(load.Groups[2].Value);
                }
            }
            foreach (string need in new[] { "FFXU/Classic/Map", "FFXU/Foliage/Map", "FFXU/Flora/MossMap", "FFXU/Flora/PathMap", "FFXU/Flora/LakeMap", "FoliageMap", "FloraMossMap", "FloraPathMap", "FloraLakeMap" })
                Assert.IsTrue(names.Contains(need), "the census missed " + need);
            var classic = Resources.Load<Shader>("ClassicMap");
            Assert.IsNotNull(classic, "ClassicMap");
            var lightMode = new UnityEngine.Rendering.ShaderTagId("LightMode");
            var classicMat = new Material(classic);
            int classicMask = classicMat.FindPass(BattleTargetOutline.MaskPassName);
            int classicId = classicMat.FindPass(BattleTargetOutline.IdPassName);
            UnityEngine.Object.DestroyImmediate(classicMat);
            var maskTag = classic.FindPassTagValue(classicMask, lightMode);
            var idTag = classic.FindPassTagValue(classicId, lightMode);
            Assert.AreEqual(new UnityEngine.Rendering.ShaderTagId("FFXU_TargetMask"), maskTag);
            Assert.AreEqual(new UnityEngine.Rendering.ShaderTagId("FFXU_TargetId"), idTag);
            string classicPass = Regex.Match(File.ReadAllText(Path.Combine(runtime, "Shaders", "Resources", "ClassicMap.shader")),
                "Name \"TargetMask\".*?ENDHLSL", RegexOptions.Singleline).Value;
            foreach (string k in new[] { "FFX_ALPHA_TEST", "FFX_UV_ANIM", "FFX_UV1", "FFX_UV_MORPH", "FFX_UV_SCROLL", "FFX_MAP" })
                StringAssert.Contains(k, classicPass, "ClassicMap's TargetMask still has " + k);
            var seen = new System.Collections.Generic.HashSet<Shader>();
            var sources = new System.Collections.Generic.List<(string File, string Text)>();   // read once, not once a name
            foreach (string file in Directory.GetFiles(runtime, "*.shader", SearchOption.AllDirectories)) sources.Add((file, File.ReadAllText(file)));
            foreach (string name in names)
            {
                Shader shader = name.IndexOf('/') >= 0 ? Shader.Find(name) : Resources.Load<Shader>(name);
                if (shader == null && name.IndexOf('/') >= 0)
                {
                    string byName = ShaderFile(sources, name);
                    if (byName != null && byName.Replace('\\', '/').Contains("/Resources/"))
                        shader = Resources.Load<Shader>(Path.GetFileNameWithoutExtension(byName));
                }
                Assert.IsNotNull(shader, name);
                if (!seen.Add(shader)) continue;
                var mat = new Material(shader);
                try
                {
                    int mask = mat.FindPass(BattleTargetOutline.MaskPassName);
                    int id = mat.FindPass(BattleTargetOutline.IdPassName);
                    Assert.GreaterOrEqual(mask, 0, shader.name + " is missing TargetMask");
                    Assert.GreaterOrEqual(id, 0, shader.name + " is missing TargetId");
                    Assert.AreEqual(maskTag, shader.FindPassTagValue(mask, lightMode), shader.name + " TargetMask LightMode");
                    Assert.AreEqual(idTag, shader.FindPassTagValue(id, lightMode), shader.name + " TargetId LightMode");
                }
                finally { UnityEngine.Object.DestroyImmediate(mat); }
                if (shader == classic) continue;
                string file = ShaderFile(sources, shader.name);
                Assert.IsNotNull(file, shader.name + " source");
                string text = File.ReadAllText(file);
                StringAssert.Contains("UsePass \"FFXU/Classic/Map/TARGETMASK\"", text, shader.name + ": TargetMask is ClassicMap's pass");
                StringAssert.Contains("UsePass \"FFXU/Classic/Map/TARGETID\"", text, shader.name + ": TargetId is ClassicMap's pass");
            }
        }

        private static string ShaderFile(System.Collections.Generic.List<(string File, string Text)> sources, string shaderName)
        {
            string head = "Shader \"" + shaderName + "\"";
            foreach (var (file, text) in sources) if (text.Contains(head)) return file;
            return null;
        }

        // lane B558 review: cut (b) skips the long crack's veil where its fade is already 0, which is the whole reason the
        // cut leaves the picture as it was. The skip's depth bound and the fade's end are two literals in the shader, so
        // they are pinned together; and cut (c) reads the same cuts flag, so --lake-cuts=off is the whole before picture.
        [Test]
        public void TheFarVeilIsSkippedOnlyWhereItsFadeIsZero()
        {
            string surface = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "FloraLakeSurface.hlsl"));
            var skip = Regex.Match(surface, @"if \(\(depth < (\S+) && onLong > 0\) \|\| _FloraLakeView\.w > \.5\)\s*\{(?<veil>[^}]*)\}");
            Assert.IsTrue(skip.Success, "the far veil's skip, which --lake-cuts=off bypasses");
            var fade = Regex.Match(skip.Groups["veil"].Value,
                @"curtain = max\(curtain, onLong \* LakeCurtain\(lngR, [^;]*\* \(1 - smoothstep\(\s*(\S+?),\s*(\S+?),\s*depth\s*\)\)\);");
            Assert.IsTrue(fade.Success, "what the skip leaves out is the long veil, fading with the view depth");
            Assert.AreEqual(Number(skip.Groups[1].Value), Number(fade.Groups[2].Value),
                "the skip starts where the fade reaches 0: earlier thins the veil, later changes nothing");
            StringAssert.IsMatch(@"float2 LakeWarp\(float2 w, float px\)\s*\{\s*px \*= 1 - _FloraLakeView\.w;", surface,
                "cut (c) reads the cuts flag: with it on the footprint is 0, and every warp octave is drawn");
        }

        /// <summary>The first match of <paramref name="pattern"/> in a shader's UniversalForward pass ("" when there is none).</summary>
        private static string ForwardPass(string shader, string pattern) =>
            Regex.Match(Regex.Match(shader, "\"LightMode\"\\s*=\\s*\"UniversalForward\".*?ENDHLSL", RegexOptions.Singleline).Value, pattern).Value;

        private static string Normalise(string text) => Regex.Replace(text, @"\s+", " ").Trim();

        private static float Number(string text) => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        // lane B558: a deep-ice keyword doubled FloraLakeMap's forward variants (512 -> 1024, about +620 s of shader
        // compile CPU per graphics API) for no GPU gain (the dynamic branch already skips the crack network), so the deep
        // ice stays a per-material value (_FloraLakeMat.x) on one shader.
        [Test]
        public void DeepIceIsAMaterialValueNotAKeyword()
        {
            string shader = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "Resources", "FloraLakeMap.shader"));
            StringAssert.DoesNotContain("FFXU_LAKE_DEEP", shader, "no deep-ice keyword");
        }

        // lane B559: B548's snow drew regular ridges across the walk paths of every lake room: a sine sastrugi (~.7 m
        // apart) and a grain normal from finite differences of value noise (its square lattice). The snow keeps neither:
        // no periodic term, no noise-derivative normal, and its drifts lie flatter on the walk floor.
        [Test]
        public void TheSnowHasNoPeriodicRidges()
        {
            string surface = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "FloraLakeSurface.hlsl"));
            string snow = Regex.Match(surface, @"// ---- snow.*?// ---- wind", RegexOptions.Singleline).Value;
            Assert.IsNotEmpty(snow, "the snow block");
            // the code only (comments name the old terms)
            string code = Regex.Replace(snow, @"//[^\n]*", "");
            Assert.IsFalse(Regex.IsMatch(code, @"\b(sin|cos|sincos|tan)\s*\("), "no periodic (sine) term in the snow");
            Assert.IsFalse(Regex.IsMatch(code, @"\b(ddx|ddy|ddx_fine|ddy_fine|ddx_coarse|ddy_coarse|fwidth)\s*\("),
                "no screen-derivative normal in the snow");
            // review: every LakeNoise sample in the snow is on the rotated grid, and no two sample the same point with
            // only an offset added (a finite-difference normal, which shows the value noise's square lattice: B548's
            // grain took LakeNoise(g), LakeNoise(g + (.35, 0)), LakeNoise(g + (0, .35)))
            var bases = new System.Collections.Generic.List<string>();
            foreach (Match call in Regex.Matches(code, @"LakeNoise\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)"))
            {
                string b = call.Groups[1].Value.Trim();
                string was;
                do
                {
                    was = b;
                    b = Regex.Replace(b, @"\s*[+-]\s*(float2\([^()]*\)|[\w.]+)\s*$", "");
                } while (was != b);
                StringAssert.IsMatch(@"\b(dq|rot)\b", b, $"LakeNoise({call.Groups[1].Value}) is off the rotated grid");
                CollectionAssert.DoesNotContain(bases, b, $"two LakeNoise samples of {b} apart by an offset (a finite difference)");
                bases.Add(b);
            }
            Assert.GreaterOrEqual(bases.Count, 2, "the drift octaves are found");
            StringAssert.IsMatch(@"snow \*= 1 \+ drift \* [.\d]+ \* level \* \(1 - [.\d]+ \* onWalk\);", snow,
                "drifts lie flatter on the walk floor");
            StringAssert.Contains("const float2x2 rot", code, "the drift octaves are rotated off the noise grid");
        }
    }
}
