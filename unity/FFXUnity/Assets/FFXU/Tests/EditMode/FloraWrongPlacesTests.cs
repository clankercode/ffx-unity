// Lane B295 (flora-wrong-places): no Remastered greenery on desert sand or in roofed stone tunnels. One test per
// rule; each fails without its change. (The B295 camera-view shrink was removed by lane B531: no flora layer may
// visibly scale down as the camera approaches — see NearShrinkBelow.)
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

        // Lane B531 (flora-near-shrink): no flora layer may visibly scale down as the camera approaches. The shader
        // maths mirrored here: drawnScale = baseScale * farFade(far), where farFade is 1 well inside _MaxDistance —
        // constant across every near distance. The only near-camera effect is FloraNearKeep feeding a screen-door
        // dither in the fragment shaders at the near plane; it never touches scale.
        private static float FarFade(float far, float maxD)
        {
            float fade = Mathf.Clamp01((maxD - far) / (.28f * maxD));
            return fade * fade * (3.0f - 2.0f * fade);
        }

        private static float NearKeep(float far, float size, float near)
        {
            float depth = Mathf.Max(far - size, 0.0f);
            return Mathf.Clamp01((depth - near * 1.4f) / (near * 3.0f));
        }

        [Test]
        public void DrawnScaleIsConstantAsTheCameraApproaches()
        {
            // representative pieces: (size fed to the near keep, base scale, _MaxDistance) per layer
            var pieces = new[]
            {
                (size: 23.0f, scale: 2.3f, maxD: 720f),  // Macalania spray seedling (kind 1: 10 * scale)
                (size: 10.4f, scale: 2.3f, maxD: 720f),  // Macalania leaf rosette (kind 0: 4.5 * scale)
                (size: 1.8f, scale: 1.3f, maxD: 260f),   // crystal mote (1.4 * scale)
                (size: 6.0f, scale: 1.0f, maxD: 400f),   // grass clump
                (size: 5.0f, scale: 1.0f, maxD: 300f),   // ground cover (5 * scale)
                (size: 4.0f, scale: 1.0f, maxD: 175f),   // detail stem (4 * scale)
                (size: 1.2f, scale: 1.0f, maxD: 240f),   // joint plant (1.2 * scale)
                (size: 8.0f, scale: 1.0f, maxD: 420f),   // bush (scale.y)
                (size: 12.0f, scale: 1.0f, maxD: 460f),  // underwater kelp (scale.y)
            };
            float[] distances = { 4f, 6f, 8f, 12f, 20f, 30f, 50f, 80f, 120f };
            foreach (var p in pieces)
            {
                float at20m = p.scale * FarFade(20f, p.maxD);
                foreach (float far in distances)
                {
                    Assert.That(p.scale * FarFade(far, p.maxD), Is.EqualTo(at20m).Within(1e-5f),
                        $"size {p.size} at {far} m: drawn scale must not change as the camera nears");
                    // beyond the near band the piece is fully kept; inside it the dither only discards fragments —
                    // drawn scale (asserted above) never changes either way
                    if (far - p.size > 4.5f)
                        Assert.That(NearKeep(far, p.size, .5f), Is.EqualTo(1f),
                            $"size {p.size} at {far} m is past the near band: fully kept, no dither");
                }
            }
            // the near band itself: only within ~2 near-plane depths of the lens, and dither only (scale untouched)
            Assert.That(NearKeep(3.0f, 1.8f, .5f), Is.InRange(.3f, .7f), "a mote 1.2 m deep is part-dithered");
            Assert.That(NearKeep(1.0f, 1.8f, .5f), Is.EqualTo(0f), "a piece on the lens is fully dithered out");
            Assert.That(NearKeep(24.0f, 23.0f, .5f), Is.EqualTo(0.2f).Within(1e-5f), "a huge piece 1 m clear of the lens is mostly dithered out");
            Assert.That(NearKeep(23.5f, 23.0f, .5f), Is.EqualTo(0f), "a huge piece whose near point is at the lens dithers out");
            Assert.That(NearKeep(28.0f, 23.0f, .5f), Is.GreaterThan(.9f), "the same piece 5 m out is almost fully kept");
        }

        [Test]
        public void NoFloraShaderShrinksNearTheCamera()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look");
            string hlsl = File.ReadAllText(Path.Combine(root, "Foliage", "Foliage.hlsl"));
            StringAssert.Contains("float FloraNearKeep(", hlsl);
            StringAssert.Contains("void FloraNearDitherClip(", hlsl);
            StringAssert.Contains("_ProjectionParams.y", hlsl, "the keep band follows the drawing camera's near plane");
            StringAssert.DoesNotContain("FloraViewFade(", hlsl, "the B295 view-share shrink is gone (lane B531)");
            StringAssert.DoesNotContain("FloraViewShare(", hlsl, "no screen-share shrink remains");
            string[] shaders =
            {
                Path.Combine("Foliage", "Resources", "FoliageGrass.shader"),
                Path.Combine("Flora", "Resources", "FloraBush.shader"),
                Path.Combine("Flora", "Resources", "FloraCover.shader"),
                Path.Combine("Flora", "Resources", "FloraDetail.shader"),
                Path.Combine("Flora", "Resources", "FloraJointPlant.shader"),
                Path.Combine("Flora", "Resources", "FloraUnderwater.shader"),
                Path.Combine("Flora", "Resources", "FloraCrystal.shader"),
            };
            foreach (string s in shaders)
            {
                string text = File.ReadAllText(Path.Combine(root, s));
                StringAssert.DoesNotContain("FloraViewFade(", text, s + ": no scale shrink on approach");
                StringAssert.DoesNotContain("FloraViewShare(", text, s + ": no screen-share shrink on approach");
                Assert.That(text.Split("FloraNearKeep(").Length - 1, Is.GreaterThanOrEqualTo(1), s + ": near keep computed");
                Assert.That(text.Split("FloraNearDitherClip(").Length - 1, Is.EqualTo(3),
                    s + ": the dither rides every pass (forward, depth, depth-normals) so shadows match the picture");
                Assert.That(text.Split("o.nearKeep = nearKeep;").Length - 1, Is.EqualTo(1), s + ": near keep carried to the fragments");
            }
            // the vine's restyled strands use the same near-plane dither as every other layer (all three passes)
            string vine = File.ReadAllText(Path.Combine(root, "Flora", "Resources", "FloraVine.shader"));
            StringAssert.DoesNotContain("FloraViewFade(", vine, "the vine never shrinks near the camera either");
            Assert.That(vine.Split("FloraNearDitherClip(").Length - 1, Is.EqualTo(3),
                "the vine dithers at the near plane in forward, depth and depth-normals");
            StringAssert.Contains("o.nearKeep = nearKeep;", vine, "the vine's near keep is carried to the fragments");
            // the underwater near smoothsteps that scaled motes and kelp down are gone too
            string sea = File.ReadAllText(Path.Combine(root, "Flora", "Resources", "FloraUnderwater.shader"));
            StringAssert.DoesNotContain("smoothstep(6.0, 22.0, far)", sea, "motes keep their size near the camera");
            StringAssert.DoesNotContain("smoothstep(8.0, 22.0, far)", sea, "kelp keeps its size near the camera");
        }

        [Test]
        public void FloraPiecesCarryNoColliders()
        {
            // Lane B531, brief item 4 (owner visual-only rule): the Macalania additions (and every flora layer)
            // are GPU-instanced draws (DrawMeshInstancedProcedural from structured buffers), never GameObjects
            // with colliders. Nothing may collide, block a walk, change the walk mesh or camera collision, or
            // sit on a physics layer click-to-move / the third-person boom raycasts (RoomColliders.Layer=30,
            // built only from the room's own MapParts in Cameras/RoomColliders.cs — not from flora).
            string flora = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora");
            string foliage = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Foliage");
            int files = 0;
            foreach (string dir in new[] { flora, foliage })
            {
                foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(file);
                    if (name.Contains("SelfTest") || name == "FoliageViews.cs") continue;
                    files++;
                    string text = File.ReadAllText(file);
                    StringAssert.DoesNotContain("Collider", text, name + ": flora must never create a collider");
                    StringAssert.DoesNotContain("AddComponent<Mesh", text, name + ": no per-piece mesh objects");
                }
            }
            Assert.That(files, Is.GreaterThan(10), "the scan covered the flora and foliage sources");
            // lane grass-cull: both draw through PlantView, what the camera sees of the buffer
            string view = File.ReadAllText(Path.Combine(flora, "PlantCells.cs"));
            StringAssert.Contains("DrawMeshInstancedProcedural", view, "plant draws are GPU-instanced, not collidable objects");
            string batch = File.ReadAllText(Path.Combine(flora, "FloraBatch.cs"));
            StringAssert.Contains("_view.Draw(cmd,", batch, "the flora draws through it");
            string grass = File.ReadAllText(Path.Combine(foliage, "FoliageGrass.cs"));
            StringAssert.Contains("_view.Draw(cmd,", grass, "and so does the grass");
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

        [Test]
        public void SolidOccluderOpenSeabedQueriesStayFastAtScale()
        {
            // Lane B369 review: dense seabed rooms (bjyt02, cdsp08, bsil03) carry 8k-25k opaque triangles inside the
            // water footprint. Open seabed queries (all cell geometry at y <= yLo) must short-circuit without scanning
            // every seabed triangle on every query.
            const int grid = 70; // 70*70*2 = 9,800 triangles packed inside 200x200 u
            const float size = 200f;
            var verts = new Vector3[(grid + 1) * (grid + 1)];
            for (int iz = 0; iz <= grid; iz++)
                for (int ix = 0; ix <= grid; ix++)
                    verts[iz * (grid + 1) + ix] = new Vector3(ix * (size / grid), 10f, iz * (size / grid));
            var tris = new int[grid * grid * 6];
            int p = 0;
            for (int iz = 0; iz < grid; iz++)
                for (int ix = 0; ix < grid; ix++)
                {
                    int v0 = iz * (grid + 1) + ix;
                    int v1 = v0 + 1;
                    int v2 = v0 + (grid + 1);
                    int v3 = v2 + 1;
                    tris[p++] = v0; tris[p++] = v2; tris[p++] = v1;
                    tris[p++] = v1; tris[p++] = v2; tris[p++] = v3;
                }

            var occ = new FloraUnderwater.SolidOccluder();
            occ.AddMesh(verts, tris, Matrix4x4.identity, 0f, size, 0f, size, 120f - FloraUnderwater.OcclusionClearance);
            // Add an upper solid shelf in one corner so global MaxY > yLo and per-cell MaxY must short-circuit open cells.
            occ.AddMesh(
                new[] { new Vector3(180f, 60f, 180f), new Vector3(180f, 60f, 200f), new Vector3(200f, 60f, 200f), new Vector3(200f, 60f, 180f) },
                new[] { 0, 1, 2, 0, 2, 3 },
                Matrix4x4.identity, 0f, size, 0f, size, 120f - FloraUnderwater.OcclusionClearance);
            Assert.IsTrue(occ.HasTriangles);
            Assert.IsTrue(occ.HasSolidBetween(190f, 11.5f, 118.5f, 190f), "corner shelf above y=11.5 occludes");

            // Warm up JIT once, then time 60,000 open-seabed queries (typical ComputeData budget on dense rooms),
            // against the machine's speed at the moment (LoadFreeTiming, lane B557: a fixed 50 ms measured the box).
            Assert.IsFalse(occ.HasSolidBetween(50f, 11.5f, 118.5f, 50f));
            const int Queries = 60000;
            int hits = 0;
            void Ask()
            {
                for (int i = 0; i < Queries; i++)
                {
                    float x = ((i * 73) % 1700) * 0.1f + 0.5f;
                    float z = ((i * 137) % 1700) * 0.1f + 0.5f;
                    if (occ.HasSolidBetween(x, 11.5f, 118.5f, z)) hits++;
                }
            }
            Ask();
            // 0.96 of the machine loop the 60k queries on an idle box (lane B557; 3.1 ms against 3.2 ms), 1.15 with
            // a busy loop pinned to every logical CPU; the old limit of 50 ms was 15x the idle figure and measured
            // the box. 2.5x the idle figure is the limit, under the 3x of a busy loop planted before the queries
            // (2.9).
            const double QueriesPerMachineMs = 2.4;
            var least = LoadFreeTiming.Least(Ask);
            Assert.That(hits, Is.EqualTo(0), "open seabed has no solid occluder above y=11.5");
            string cost = $"{least.WorkMs:0.0} ms with the machine loop at {least.MachineMs:0.00} ms "
                + $"({least.Ratio:0.000} of it the queries; an idle box gives about 0.96, "
                + $"the limit {QueriesPerMachineMs})";
            TestContext.WriteLine("60k open-seabed HasSolidBetween queries: " + cost);
            Assert.That(least.Ratio, Is.LessThan(QueriesPerMachineMs),
                "60k open-seabed HasSolidBetween queries must short-circuit cells below yLo: " + cost);
        }

        [Test]
        public void HiddenDynamicObjectsDoNotCountTowardCeiling()
        {
            // Lane B369 review: ceiling coverage counts visible parts (including tall multi-level cave shells like
            // mtgz06 obj 3) and zone-culled static map sections (obj 0 / null, like mtgz07 cave0Shape1..5), but skips
            // sky domes and hidden dynamic/script-toggled objects (obj > 0) that may be off-screen debris or props
            // hidden until a later cutscene.
            Assert.IsFalse(FoliageRuntime.CountsTowardCeiling(isSky: true, visible: true, objId: 0), "sky dome never counts");
            Assert.IsTrue(FoliageRuntime.CountsTowardCeiling(isSky: false, visible: true, objId: 3), "visible ceiling part (mtgz06) counts");
            Assert.IsTrue(FoliageRuntime.CountsTowardCeiling(isSky: false, visible: false, objId: 0), "zone-culled static cave shell (mtgz07) counts");
            Assert.IsTrue(FoliageRuntime.CountsTowardCeiling(isSky: false, visible: false, objId: -1), "static part without positive ObjId counts");
            Assert.IsTrue(FoliageRuntime.CountsTowardCeiling(isSky: false, visible: false, objId: null), "static part without ObjId counts");
            Assert.IsFalse(FoliageRuntime.CountsTowardCeiling(isSky: false, visible: false, objId: 12), "hidden dynamic/script object (obj > 0) must not count");
        }
    }
}
