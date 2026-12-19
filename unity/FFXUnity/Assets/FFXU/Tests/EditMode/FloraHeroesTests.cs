using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B550: Macalania's hero pieces. The placements file and the text meshes read exactly (bad lines reported and
    /// skipped), each piece wears the room's own texture by what it looks like (ice the lighter saturated blue, never the
    /// blue rock), a piece nearer the walked floor than its clear distance is not drawn, and the pieces the build ships
    /// read, sit in their rooms and keep clear of the floor.
    /// </summary>
    public sealed class FloraHeroesTests
    {
        private const string Tri = "v 0 0 0 0 1 0 .5 .5 0\nv 1 0 0 0 1 0 .5 .5 0\nv 0 0 1 0 1 0 .5 .5 0\nt 0 2 1\n";

        [Test]
        public void APlacementLineReadsEveryField()
        {
            var errors = new List<string>();
            var list = FloraHeroes.ParsePlacements(
                "# a comment\n\nmaca03 wall-seep maca03-wall-seep 66 42 -520 0 90 0 1.5 ice texscale=6 tint=1.2 rim=0.5 clear=0.5 " +
                "glint=2 pale=0.5 core=0 ice=0.25 # tail\n",
                errors);
            Assert.That(errors, Is.Empty);
            Assert.That(list.Count, Is.EqualTo(1));
            var p = list[0];
            Assert.That(p.Room, Is.EqualTo("maca03"));
            Assert.That(p.Name, Is.EqualTo("wall-seep"));
            Assert.That(p.Mesh, Is.EqualTo("maca03-wall-seep"));
            Assert.That(p.Position, Is.EqualTo(new Vector3(66, 42, -520)));
            Assert.That(p.Euler, Is.EqualTo(new Vector3(0, 90, 0)));
            Assert.That(p.Scale, Is.EqualTo(1.5f));
            Assert.That(p.Skin, Is.EqualTo(FloraHeroes.SkinKind.Ice));
            Assert.That(p.TexScale, Is.EqualTo(6f));
            Assert.That(p.Tint, Is.EqualTo(1.2f));
            Assert.That(p.Rim, Is.EqualTo(.5f));
            Assert.That(p.Clear, Is.EqualTo(.5f));
            Assert.That(p.Glint, Is.EqualTo(2f));
            Assert.That(p.Pale, Is.EqualTo(.5f));
            Assert.That(p.Core, Is.EqualTo(0f));
            Assert.That(p.Ice, Is.EqualTo(.25f));
            Assert.That(p.Line, Is.EqualTo(3));
            // the look keys a line leaves out keep the shader's own defaults
            var bare = FloraHeroes.ParsePlacements("maca05 a b 0 0 0 0 0 0 1 ice\n", errors)[0];
            Assert.That(new[] { bare.Rim, bare.Glint, bare.Pale, bare.Ice, bare.Tint }, Is.All.EqualTo(1f));
            Assert.That(bare.Core, Is.EqualTo(0f), "no deeper core unless a line asks (lane B561: the room's ice has none)");
            Assert.That(bare.TexScale, Is.EqualTo(0f), "no texscale: the room's own texture scale (lane B561)");
            // the matrix scales by metres: a mesh metre is 10 scene units, times the placement's own scale
            var m = p.ToWorld;
            Assert.That(m.MultiplyPoint3x4(Vector3.zero), Is.EqualTo(p.Position));
            Assert.That(m.MultiplyVector(Vector3.right).magnitude, Is.EqualTo(15f).Within(1e-4f));
        }

        [Test]
        public void BadPlacementLinesAreReportedAndSkipped()
        {
            var errors = new List<string>();
            var list = FloraHeroes.ParsePlacements(string.Join("\n",
                "maca03 short mesh 1 2 3",                                 // too few fields
                "maca03 nan mesh 1 NaN 3 0 0 0 1 ice",                       // a number that does not read
                "maca03 skin mesh 1 2 3 0 0 0 1 lava",                       // no such skin
                "maca03 zero mesh 1 2 3 0 0 0 0 ice",                        // scale 0
                "maca03 key mesh 1 2 3 0 0 0 1 ice glow=2",                  // unknown key
                "maca03 bare mesh 1 2 3 0 0 0 1 ice texscale",               // not key=number
                "MACA05 good mesh 1 2 3 0 0 0 1 Crystal texscale=0.01 tint=9 rim=-1 clear=-3 glint=9 pale=-1 core=3 ice=-2"), errors);
            Assert.That(errors.Count, Is.EqualTo(6), string.Join("; ", errors));
            Assert.That(list.Count, Is.EqualTo(1));
            var p = list[0];
            Assert.That(p.Room, Is.EqualTo("maca05"), "rooms are keyed in lower case");
            Assert.That(p.Skin, Is.EqualTo(FloraHeroes.SkinKind.Crystal));
            Assert.That(p.TexScale, Is.EqualTo(.25f), "texscale has a floor");
            Assert.That(p.Tint, Is.EqualTo(4f), "tint is clamped");
            Assert.That(p.Rim, Is.EqualTo(0f), "rim is clamped");
            Assert.That(p.Clear, Is.EqualTo(0f), "clear is never negative");
            Assert.That(p.Glint, Is.EqualTo(4f), "glint is clamped");
            Assert.That(p.Pale, Is.EqualTo(0f), "pale is clamped");
            Assert.That(p.Core, Is.EqualTo(1f), "core is a share");
            Assert.That(p.Ice, Is.EqualTo(0f), "ice is a share");
        }

        [Test]
        public void AMeshReadsAndRejectsWhatDoesNot()
        {
            var mesh = FloraHeroes.ParseMesh("tri", "# header\n" + Tri, out string error);
            Assert.That(mesh, Is.Not.Null, error);
            Assert.That(mesh!.Vertices.Length, Is.EqualTo(3));
            Assert.That(mesh.TriangleCount, Is.EqualTo(1));
            Assert.That(mesh.Colours[0], Is.EqualTo(new Color(.5f, .5f, 0f, 1f)));
            Assert.That(mesh.Bounds.max, Is.EqualTo(new Vector3(1, 0, 1)));

            Assert.That(FloraHeroes.ParseMesh("short", "v 0 0 0\nt 0 0 0\n", out error), Is.Null);
            Assert.That(error, Does.Contain("9 wanted"));
            Assert.That(FloraHeroes.ParseMesh("past", Tri + "t 0 1 3\n", out error), Is.Null);
            Assert.That(error, Does.Contain("past"));
            Assert.That(FloraHeroes.ParseMesh("nan", "v 0 0 NaN 0 1 0 0 0 0\nt 0 0 0\n", out error), Is.Null);
            Assert.That(FloraHeroes.ParseMesh("negative", Tri + "t 0 -1 2\n", out error), Is.Null);
            Assert.That(error, Does.Contain("not an index"));
            // a record the format does not have (an OBJ face, a typo) is an error, not a skipped line
            Assert.That(FloraHeroes.ParseMesh("face", Tri + "f 1 2 3\n", out error), Is.Null);
            Assert.That(error, Does.Contain("not a v or t record"));
            Assert.That(FloraHeroes.ParseMesh("empty", "# nothing\n", out error), Is.Null);
            Assert.That(error, Does.Contain("no vertices"));
            // a zero normal becomes up, colours clamp to 0..1
            var odd = FloraHeroes.ParseMesh("odd", "v 0 0 0 0 0 0 2 -1 .3\nv 1 0 0 0 1 0 0 0 0\nv 0 0 1 0 1 0 0 0 0\nt 0 2 1\n", out error);
            Assert.That(odd, Is.Not.Null, error);
            Assert.That(odd!.Normals[0], Is.EqualTo(Vector3.up));
            Assert.That(odd.Colours[0], Is.EqualTo(new Color(1f, 0f, .3f, 1f)));
        }

        [Test]
        public void AMeshPastTheVertexLimitIsRefused()
        {
            var text = new StringBuilder(65537 * 24);
            for (int i = 0; i < 65536; i++) text.Append("v 0 0 0 0 1 0 0 0 0\n");
            text.Append("t 0 1 2\n");
            Assert.That(FloraHeroes.ParseMesh("big", text.ToString(), out string error), Is.Null);
            Assert.That(error, Does.Contain("65535"));
        }

        [Test]
        public void TheHeroesSwitchPicksPiecesByName()
        {
            Assert.That(FloraHeroes.NameWanted("wall-seep", null), Is.True);
            Assert.That(FloraHeroes.NameWanted("wall-seep", "all"), Is.True);
            Assert.That(FloraHeroes.NameWanted("wall-seep", "off"), Is.False);
            Assert.That(FloraHeroes.NameWanted("wall-seep", "none"), Is.False);
            Assert.That(FloraHeroes.NameWanted("wall-seep", "lip-icicles, Wall-Seep"), Is.True);
            Assert.That(FloraHeroes.NameWanted("wall-seep", "lip-icicles"), Is.False);
            Assert.That(FloraHeroes.NoneWanted("OFF"), Is.True);
            Assert.That(FloraHeroes.NoneWanted("all"), Is.False);
            Assert.That(FloraHeroes.RoomKey("/map/maca/MACA03/"), Is.EqualTo("maca03"));
            Assert.That(FloraHeroes.RoomKey(null), Is.EqualTo(""));
        }

        [Test]
        public void ATableReadsADeveloperFolderBeforeTheBuildsFiles()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ffxu-heroes-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "placements.txt"), "maca03 a tri 0 0 0 0 0 0 1 ice\nmaca03 b gone 0 0 0 0 0 0 1 wall\n");
                File.WriteAllText(Path.Combine(dir, "tri.txt"), Tri);
                var built = new Dictionary<string, string> { { "placements", "maca05 c other 0 0 0 0 0 0 1 ice\n" }, { "other", Tri } };
                var table = FloraHeroes.Read(dir, n => built.TryGetValue(n, out var t) ? t : null);
                Assert.That(table.Source, Is.EqualTo(dir));
                Assert.That(table.ByRoom.ContainsKey("maca05"), Is.False, "a developer's folder replaces the build's placements");
                Assert.That(table.ByRoom["maca03"].Count, Is.EqualTo(2));
                Assert.That(table.MeshTexts.ContainsKey("tri"), Is.True);
                Assert.That(table.Errors, Has.Some.Contains("no mesh 'gone'"));
                Assert.That(FloraHeroes.ForRoom(table, "/map/maca/maca03/", "b").Count, Is.EqualTo(1));
                Assert.That(FloraHeroes.ForRoom(table, "maca03", "off").Count, Is.EqualTo(0));
                Assert.That(FloraHeroes.ForRoom(table, "mcfr00", null).Count, Is.EqualTo(0));

                var fallback = FloraHeroes.Read(null, n => built.TryGetValue(n, out var t) ? t : null);
                Assert.That(fallback.Source, Does.StartWith("Resources/"));
                Assert.That(fallback.ByRoom["maca05"].Count, Is.EqualTo(1));
            }
            finally { Directory.Delete(dir, true); }
        }

        private static FloraHeroes.SkinSource Src(SceneKind kind, float hue, float sat, float lum, int tris, int mat, bool iceShader = false) =>
            new FloraHeroes.SkinSource
            {
                Kind = kind, Hue = hue, Saturation = sat, Luminance = lum, Triangles = tris, MaterialIndex = mat, IceShader = iceShader,
                Mean = new Color(lum, lum, lum, 1), Light = new Color(.5f, .5f, .5f, 1),
            };

        [Test]
        public void IceIsTheLighterBlueNotTheBlueRock()
        {
            // a lake room tinted blue all over: lots of dark blue rock wall, a little light blue ice ground, pale snow
            var skins = FloraHeroes.ChooseSkins(new[]
            {
                Src(SceneKind.Wall, 205, .35f, .18f, 9000, 1),
                Src(SceneKind.GroundIce, 205, .3f, .62f, 900, 2),
                Src(SceneKind.Mound, 205, .3f, .7f, 600, 3),
                Src(SceneKind.GroundIce, 210, .08f, .8f, 1200, 4),
                Src(SceneKind.Sky, 210, .4f, .7f, 50000, 5),
                Src(SceneKind.CrystalFoliage, 200, .5f, .6f, 300, 6),
            });
            Assert.That(skins.Of[(int)FloraHeroes.SkinKind.Ice]!.MaterialIndex, Is.EqualTo(2), "the lighter blue ice ground, not the rock");
            Assert.That(skins.Of[(int)FloraHeroes.SkinKind.Snow]!.MaterialIndex, Is.EqualTo(4), "the pale unsaturated ground");
            Assert.That(skins.Of[(int)FloraHeroes.SkinKind.Crystal]!.MaterialIndex, Is.EqualTo(6));
            Assert.That(skins.Of[(int)FloraHeroes.SkinKind.Wall]!.MaterialIndex, Is.EqualTo(1));
            // the game's ice shader counts four times
            var shader = FloraHeroes.ChooseSkins(new[]
            {
                Src(SceneKind.GroundIce, 205, .3f, .6f, 1000, 1),
                Src(SceneKind.GroundIce, 205, .3f, .6f, 400, 2, iceShader: true),
            });
            Assert.That(shader.Of[(int)FloraHeroes.SkinKind.Ice]!.MaterialIndex, Is.EqualTo(2));
            // never sky, water or a light, however blue
            Assert.That(FloraHeroes.Score(Src(SceneKind.Water, 205, .5f, .6f, 1000, 1), FloraHeroes.SkinKind.Ice), Is.EqualTo(0f));
            Assert.That(FloraHeroes.Score(Src(SceneKind.Light, 205, .5f, .6f, 1000, 1), FloraHeroes.SkinKind.Wall), Is.EqualTo(0f));
        }

        [Test]
        public void AMissingSkinFallsBackToTheNearestTheRoomHas()
        {
            var onlyWall = FloraHeroes.ChooseSkins(new[] { Src(SceneKind.Wall, 30, .2f, .4f, 500, 7) });
            Assert.That(onlyWall.For(FloraHeroes.SkinKind.Ice)!.MaterialIndex, Is.EqualTo(7));
            Assert.That(onlyWall.For(FloraHeroes.SkinKind.Crystal)!.MaterialIndex, Is.EqualTo(7));
            Assert.That(onlyWall.For(FloraHeroes.SkinKind.Snow), Is.Null, "snow falls back to ice or crystal only");
            // a wall piece wears only a wall: no ice or crystal stands in for rock
            var onlyIce = FloraHeroes.ChooseSkins(new[] { Src(SceneKind.GroundIce, 205, .3f, .6f, 900, 2) });
            Assert.That(onlyIce.For(FloraHeroes.SkinKind.Ice)!.MaterialIndex, Is.EqualTo(2));
            Assert.That(onlyIce.For(FloraHeroes.SkinKind.Wall), Is.Null, "a wall piece never wears ice");
            var none = FloraHeroes.ChooseSkins(new FloraHeroes.SkinSource[0]);
            Assert.That(none.For(FloraHeroes.SkinKind.Wall), Is.Null);
        }

        /// <summary>Lane B561: a piece's painted strokes are the room's size. With no <c>texscale=</c> it takes the metres one
        /// repeat of its skin's texture covers on the room's own surfaces, held to 1-40 m; a set scale wins; a room whose
        /// scale is unknown (or not a number) gives the fallback. The plan's log says which.</summary>
        [Test]
        public void APieceTakesTheRoomsTextureScaleUnlessItSetsOne()
        {
            var room = new FloraHeroes.Skin { TexelMetres = 5.5f };
            var own = FloraHeroes.ParsePlacements("maca03 a m 0 0 0 0 0 0 1 ice\n", null)[0];
            var set = FloraHeroes.ParsePlacements("maca03 b m 0 0 0 0 0 0 1 ice texscale=3\n", null)[0];
            Assert.That(FloraHeroes.TexScaleMetres(own, room), Is.EqualTo(5.5f));
            Assert.That(FloraHeroes.TexScaleMetres(set, room), Is.EqualTo(3f), "a set scale wins");
            Assert.That(FloraHeroes.TexScaleMetres(own, new FloraHeroes.Skin()), Is.EqualTo(FloraHeroes.FallbackTexScale));
            Assert.That(FloraHeroes.TexScaleMetres(own, new FloraHeroes.Skin { TexelMetres = float.NaN }),
                Is.EqualTo(FloraHeroes.FallbackTexScale), "not a number: the fallback");
            Assert.That(FloraHeroes.TexScaleMetres(own, new FloraHeroes.Skin { TexelMetres = .01f }), Is.EqualTo(1f), "held to 1 m");
            Assert.That(FloraHeroes.TexScaleMetres(own, new FloraHeroes.Skin { TexelMetres = 900f }), Is.EqualTo(40f), "held to 40 m");
            // the source's measure reaches the skin the piece wears, and the plan's log names where the scale came from
            var src = Src(SceneKind.GroundIce, 205, .3f, .6f, 900, 2);
            src.TexelMetres = 6.4f;
            var skins = FloraHeroes.ChooseSkins(new[] { src });
            Assert.That(skins.For(FloraHeroes.SkinKind.Ice)!.TexelMetres, Is.EqualTo(6.4f));
            var meshes = new Dictionary<string, string> { { "m", Tri } };
            var plan = FloraHeroes.PlanRoom("maca03",
                FloraHeroes.ParsePlacements("maca03 a m 0 0 0 0 0 0 1 ice\nmaca03 b m 0 0 0 0 0 0 1 ice texscale=3\n", null),
                meshes, skins, null);
            Assert.That(plan.Pieces.Count, Is.EqualTo(2));
            Assert.That(plan.Log, Does.Contain("tex 6.4 m (room's)"));
            Assert.That(plan.Log, Does.Contain("tex 3.0 m (set)"));
        }

        /// <summary>Lane B561: the room's texture scale from one of its triangles. A 4 x 4 m square (in tenths of a metre,
        /// the scene's units) mapped to half a repeat each way covers 8 m a repeat; a rotated, flipped or stretched mapping
        /// gives the root of the area ratio; an unmapped or degenerate triangle gives 0 (the room's median skips it).</summary>
        [Test]
        public void ATrianglesTextureScaleIsItsWorldOverItsTextureSize()
        {
            // world: a right triangle 40 x 40 units (4 x 4 m), doubled area 1600; uv: 0.5 x 0.5, doubled area .25
            Vector2 a = Vector2.zero, b = new Vector2(.5f, 0f), c = new Vector2(0f, .5f);
            Assert.That(FloraHeroes.TexelMetresOf(1600f, a, b, c, .1f), Is.EqualTo(8f).Within(1e-4f));
            Assert.That(FloraHeroes.TexelMetresOf(1600f, a, c, b, .1f), Is.EqualTo(8f).Within(1e-4f), "winding does not matter");
            var shift = new Vector2(3.25f, -7f); // a tiled or offset mapping measures the same
            Assert.That(FloraHeroes.TexelMetresOf(1600f, a + shift, b + shift, c + shift, .1f), Is.EqualTo(8f).Within(1e-4f));
            // twice the texture each way: a repeat covers half the metres
            Assert.That(FloraHeroes.TexelMetresOf(1600f, a, b * 2f, c * 2f, .1f), Is.EqualTo(4f).Within(1e-4f));
            Assert.That(FloraHeroes.TexelMetresOf(1600f, a, a, c, .1f), Is.EqualTo(0f), "no texture area");
            Assert.That(FloraHeroes.TexelMetresOf(0f, a, b, c, .1f), Is.EqualTo(0f), "no world area");
            Assert.That(FloraHeroes.TexelMetresOf(float.NaN, a, b, c, .1f), Is.EqualTo(0f), "not a number");
            Assert.That(FloraHeroes.TexelMetresOf(float.PositiveInfinity, a, b, c, .1f), Is.EqualTo(0f));
        }

        /// <summary>A floor field: the walked floor is x &lt; 0 at height 0; distance (units) grows with x.</summary>
        private static Vector2 Field(float x, float z) => new Vector2(Mathf.Max(0f, x), 0f);

        private static FloraHeroes.HeroMesh Cube(float y0, float y1)
        {
            var text = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;
            foreach (var y in new[] { y0, y1 })
                foreach (var x in new[] { 0f, 1f })
                    foreach (var z in new[] { 0f, 1f })
                        text.Append(string.Format(ci, "v {0} {1} {2} 0 1 0 .5 .5 0\n", x, y, z));
            text.Append("t 0 1 2\n");
            return FloraHeroes.ParseMesh("cube", text.ToString(), out _)!;
        }

        [Test]
        public void APieceNearerTheFloorThanItsClearDistanceIsNotDrawn()
        {
            var cube = Cube(0f, 1f);                      // 1 m tall, x 0..1 m
            var at = Matrix4x4.TRS(new Vector3(8f, 0f, 0f), Quaternion.identity, Vector3.one * FloraHeroes.UnitsPerMetre);
            Assert.That(FloraHeroes.FloorClearance(cube, at, Field), Is.EqualTo(.8f).Within(1e-4f), "8 units = 0.8 m");
            // a piece high over the floor (more than 3 m up) overhangs; it is never in the way
            var high = Matrix4x4.TRS(new Vector3(0f, 31f, 0f), Quaternion.identity, Vector3.one * FloraHeroes.UnitsPerMetre);
            Assert.That(float.IsPositiveInfinity(FloraHeroes.FloorClearance(cube, high, Field)), Is.True);
            // every vertex counts: one thin tip among many high ones (a stride would step over it)
            var tip = new StringBuilder();
            for (int i = 0; i < 21; i++)
                tip.Append(i == 13 ? "v 0.2 0 0 0 1 0 .5 .5 0\n" : "v 1 4 0 0 1 0 .5 .5 0\n");
            tip.Append("t 0 1 2\n");
            var tipMesh = FloraHeroes.ParseMesh("tip", tip.ToString(), out _)!;
            var unit = Matrix4x4.Scale(Vector3.one * FloraHeroes.UnitsPerMetre);
            Assert.That(FloraHeroes.FloorClearance(tipMesh, unit, Field), Is.EqualTo(.2f).Within(1e-4f));

            var skins = FloraHeroes.ChooseSkins(new[] { Src(SceneKind.GroundIce, 205, .3f, .6f, 900, 2) });
            var meshes = new Dictionary<string, string>
            {
                { "near", "v 0 0 0 0 1 0 .5 .5 0\nv 1 0 0 0 1 0 .5 .5 0\nv 0 0 1 0 1 0 .5 .5 0\nt 0 2 1\n" },
            };
            var placements = FloraHeroes.ParsePlacements(
                "maca03 tight near 8 0 0 0 0 0 1 ice clear=0.5\nmaca03 wide near 8 0 0 0 0 0 1 ice clear=1\n" +
                "maca03 nowhere missing 8 0 0 0 0 0 1 ice\n", null);
            var plan = FloraHeroes.PlanRoom("maca03", placements, meshes, skins, Field);
            Assert.That(plan.Pieces.Count, Is.EqualTo(1));
            Assert.That(plan.Pieces[0].Placement.Name, Is.EqualTo("tight"));
            Assert.That(plan.Log, Does.Contain("not drawn"));
            Assert.That(plan.Log, Does.Contain("mesh: not found"));
            // no field (a room without a walk mesh) keeps every piece
            Assert.That(FloraHeroes.PlanRoom("maca03", placements, meshes, skins, null).Pieces.Count, Is.EqualTo(2));
            // a room with no skin for the piece draws nothing
            var bare = FloraHeroes.PlanRoom("maca03", placements, meshes, FloraHeroes.ChooseSkins(new FloraHeroes.SkinSource[0]), Field);
            Assert.That(bare.Pieces, Is.Empty);
            Assert.That(bare.Log, Does.Contain("no skin"));
        }

        /// <summary>The pieces the build ships: every placement reads, its mesh is there and reads, keeps under the vertex
        /// limit and a modest triangle count, and sits in a Macalania room.</summary>
        [Test]
        public void TheShippedPiecesRead()
        {
            var dir = Path.Combine(Application.dataPath, "FFXU/Runtime/Look/Flora/Resources", FloraHeroes.ResourceFolder);
            var placementsPath = Path.Combine(dir, FloraHeroes.PlacementsName + ".txt");
            Assert.That(File.Exists(placementsPath), Is.True, placementsPath);
            var errors = new List<string>();
            var list = FloraHeroes.ParsePlacements(File.ReadAllText(placementsPath), errors);
            Assert.That(errors, Is.Empty);
            var seen = new HashSet<string>();
            foreach (var p in list)
            {
                Assert.That(p.Room, Does.StartWith("maca").Or.StartWith("mcfr"), p.Name + ": a Macalania room");
                Assert.That(seen.Add(p.Room + "/" + p.Name), Is.True, p.Name + ": one name per room");
                var meshPath = Path.Combine(dir, p.Mesh + ".txt");
                Assert.That(File.Exists(meshPath), Is.True, meshPath);
                var mesh = FloraHeroes.ParseMesh(p.Mesh, File.ReadAllText(meshPath), out string error);
                Assert.That(mesh, Is.Not.Null, p.Mesh + ": " + error);
                Assert.That(mesh!.TriangleCount, Is.LessThanOrEqualTo(16000), p.Mesh + ": a modest piece");
                Assert.That(mesh.Bounds.size.magnitude, Is.LessThan(30f), p.Mesh + ": metres, not scene units");
                foreach (var c in mesh.Colours)
                    Assert.That(c.r >= 0f && c.r <= 1f && c.g >= 0f && c.g <= 1f && c.b >= 0f && c.b <= 1f, Is.True);
            }
        }
    }
}
