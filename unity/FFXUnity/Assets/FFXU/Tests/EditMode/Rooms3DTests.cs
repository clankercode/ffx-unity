// FFXU (lane R13, rooms-3d): plane placement, projective UVs, the scene projector, the game-data reader, scene and
// layer changes, and the dressing hook.
using System.Collections.Generic;
using System.Threading;
using FFXU.Api;
using FFXU.Gd;
using FFXU.Runtime;
using FFXU.Runtime.Looks.AmbientOcclusion;
using FFXU.Runtime.Rooms3D;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public sealed class Rooms3DTests
    {
        // two 2D scenes on one map file: scene 0 and 1 with their cameras, walk pages 0 and 1, page 7 the far quad; a
        // triangle of kind 14 that is not floor; and a 3D-map style camera block with a zero fov (not a scene camera)
        private const string Json = @"{
          ""level"": ""/map/test/test01/"", ""key"": ""test01"",
          ""events"": [{""name"": ""test0100"", ""map"": 263, ""mapFile"": ""m/mapout.vpa"", ""script"": null}],
          ""mapFiles"": {""m/mapout.vpa"": {
            ""cameras"": [
              {""scene"": 0, ""layers"": 3, ""eye"": [2.4, -10.86, -13.56], ""target"": [-0.45, 0.066, -0.19], ""up"": [0, -1, 0], ""fov"": 43.52, ""yOffset"": 0},
              {""scene"": 1, ""layers"": 2, ""eye"": [0, -5, -20], ""target"": [0, -5, 0], ""up"": [0, -1, 0], ""fov"": 50, ""yOffset"": -7},
              {""scene"": 2, ""layers"": 0, ""eye"": [0, 0, 0], ""target"": [0, 0, 0], ""up"": [0, -1, 0], ""fov"": 0, ""yOffset"": 0}
            ],
            ""walkMeshes"": [
              {""page"": 7, ""vertices"": [-500,0,-500, 500,0,-500, 500,0,500], ""triangles"": [0,1,2,-1,-1,-1,0]},
              {""page"": 0, ""vertices"": [-20,0,-20, 20,0,-20, 20,0,20, -20,0,20], ""triangles"": [0,1,2,-1,-1,-1,0, 0,2,3,-1,-1,-1,14]},
              {""page"": 1, ""vertices"": [-10,0,0, 10,0,0, 0,0,10], ""triangles"": [0,1,2,-1,-1,-1,0]}
            ]}}}";

        [TearDown]
        public void TearDown() => RoomDressing.ClearAll();

        [Test]
        public void ReaderTakesSceneCamerasAndWalkPagesInUnitySpace()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            Assert.That(data.Level, Is.EqualTo("/map/test/test01/"));
            Assert.That(data.Cameras.Keys, Is.EquivalentTo(new[] { 0, 1 }), "the zeroed block sets no camera");
            var c = data.Cameras[0];
            // field (x, y, z) is Unity (x, -y, z); the block is a tenth of field units
            Assert.That(c.Eye.x, Is.EqualTo(24f).Within(1e-4f));
            Assert.That(c.Eye.y, Is.EqualTo(108.6f).Within(1e-3f));
            Assert.That(c.Eye.z, Is.EqualTo(-135.6f).Within(1e-3f));
            Assert.That(c.Up, Is.EqualTo(Vector3.up));
            Assert.That(c.VerticalFov, Is.EqualTo(2f * Mathf.Atan(.75f * Mathf.Tan(43.52f * Mathf.Deg2Rad / 2))).Within(1e-6f));
            Assert.That(data.Cameras[1].YOffset, Is.EqualTo(-7));
            Assert.That(data.PageFor(0)!.Page, Is.EqualTo(0));
            Assert.That(data.PageFor(1)!.Page, Is.EqualTo(1));
            Assert.That(data.PageFor(5)!.Page, Is.EqualTo(0), "a scene without its own page stands on the lowest");
            Assert.That(data.PageFor(0)!.Triangles.Length, Is.EqualTo(3), "kind 14 is not floor");
            Assert.That(RoomGameData.Parse("", 1), Is.Null);
            Assert.That(RoomGameData.Parse("{broken", 1), Is.Null);
        }

        [Test]
        public void ProjectorRoundTripsEveryPixelAtEveryDepth()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            foreach (bool squeezed in new[] { true, false })
            {
                var p = RoomProjector.For(data.Cameras[0], squeezed, squeezed ? .03f : 0f);
                foreach (var (x, y) in new[] { (0f, 0f), (512f, 448f), (256f, 224f), (37.5f, 401f), (480f, 12f) })
                    foreach (float d in new[] { 10f, 123.5f, 930f })
                    {
                        var w = p.Unproject(x, y, d);
                        var back = p.Project(w, out float depth);
                        Assert.That(depth, Is.EqualTo(d).Within(d * 1e-5f));
                        Assert.That(back.x, Is.EqualTo(x).Within(2e-3f), $"x at {x},{y} d {d} squeezed {squeezed}");
                        Assert.That(back.y, Is.EqualTo(y).Within(2e-3f), $"y at {x},{y} d {d} squeezed {squeezed}");
                    }
            }
        }

        /// <summary>
        /// The point an unprojected PS2 pixel lands on, seen through the game camera's projection (B51's
        /// <see cref="MapLayers.Projection3D"/>), is the pixel the flat layer pass draws it at, at every window shape.
        /// </summary>
        [Test]
        public void PlaneVerticesLandWhereTheFlatLayerDrawsThem()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            var sc = data.Cameras[0];
            var rotation = RoomProjector.LookAt(sc.Eye, sc.Target, sc.Up);
            foreach (bool squeezed in new[] { true, false })
            {
                float pan = squeezed ? .295f : 0f, mapPan = squeezed ? .02f : 0f;
                float offsetY = squeezed ? .33333337f - 2f * (pan + mapPan) : 0f;
                var cam = new GameStateView.CameraFrame(new Transform3D(new Basis(rotation), sc.Eye), sc.VerticalFov, 65536f,
                    4f / 3f, squeezed, Vector2.zero, pan, offsetY);
                var projector = RoomProjector.For(sc, squeezed, mapPan);
                var view = Matrix4x4.TRS(sc.Eye, rotation, Vector3.one).inverse;
                view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * view;
                foreach (float aspect in new[] { 16f / 9f, 4f / 3f, 2989f / 1343f, 32f / 9f, 1f })
                {
                    var proj = MapLayers.Projection3D(cam, aspect, .5f, 65536f);
                    foreach (var (x, y) in new[] { (0f, 50f), (256f, 224f), (410f, 180f), (512f, 448f) })
                    {
                        var world = projector.Unproject(x, y, 140f);
                        var clip = proj * (view * new Vector4(world.x, world.y, world.z, 1));
                        var ndc = new Vector2(clip.x / clip.w, clip.y / clip.w);
                        var flat = MapLayers.LayerToNdc(x, y, cam, aspect);
                        Assert.That(ndc.x, Is.EqualTo(flat.x).Within(1e-4f), $"x {x},{y} aspect {aspect} squeezed {squeezed}");
                        Assert.That(ndc.y, Is.EqualTo(flat.y).Within(1e-4f), $"y {x},{y} aspect {aspect} squeezed {squeezed}");
                    }
                }
            }
        }

        [Test]
        public void PlaneKeepsEveryVertexAtItsOwnDepthFacingTheCamera()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            var p = RoomProjector.For(data.Cameras[0], true, 0);
            // a layer at two depths (luca04's scene0layer2 has 13.36 and 56.54): x is minus the pixel (glTF mirror)
            var verts = new List<Vector3> { new Vector3(-10, 20, 13.36f), new Vector3(-300, 20, 13.36f), new Vector3(-300, 400, 56.54f) };
            var outV = new List<Vector3>();
            var outN = new List<Vector3>();
            RoomGeometry.Plane(verts, p, 1e6f, outV, outN);
            for (int i = 0; i < verts.Count; i++)
            {
                var px = p.Project(outV[i], out float d);
                Assert.That(d, Is.EqualTo(10f * verts[i].z).Within(1e-2f));
                Assert.That(px.x, Is.EqualTo(-verts[i].x).Within(2e-3f));
                Assert.That(px.y, Is.EqualTo(verts[i].y).Within(2e-3f));
                Assert.That(Vector3.Dot(outN[i], p.Forward), Is.EqualTo(-1f).Within(1e-5f));
            }
            // past the far plane a vertex is put just inside it, as the layer shader does
            RoomGeometry.Plane(new List<Vector3> { new Vector3(-1, 1, 5000) }, p, 900f, outV, outN);
            p.Project(outV[0], out float far);
            Assert.That(far, Is.EqualTo(900f).Within(1e-2f));
        }

        /// <summary>The projective UVs reproduce each layer's own UVs exactly anywhere on a triangle seen from the scene
        /// camera, also where its UVs are not affine in its pixels (the census's keystoned layers).</summary>
        [Test]
        public void ProjectiveUvsGiveTheLayersUvsFromTheSceneCamera()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            var p = RoomProjector.For(data.Cameras[0], true, 0);
            var verts = new List<Vector3> { new Vector3(-20, 30, 12f), new Vector3(-400, 30, 50f), new Vector3(-220, 410, 30f) };
            var uvs = new List<Vector2> { new Vector2(.1f, .9f), new Vector2(.8f, .85f), new Vector2(.45f, .05f) };
            var world = new List<Vector3>();
            var normals = new List<Vector3>();
            RoomGeometry.Plane(verts, p, 1e6f, world, normals);
            var a = new List<Vector2>();
            var b = new List<Vector2>();
            RoomGeometry.ProjectiveUvs(verts, uvs, 1e6f, a, b);
            // a point inside the triangle, by barycentrics in screen space: the rasteriser interpolates a and b
            // perspective-correctly, i.e. linearly in world space; the shader divides
            var bary = new Vector3(.2f, .5f, .3f);
            var w = world[0] * bary.x + world[1] * bary.y + world[2] * bary.z;
            var ia = a[0] * bary.x + a[1] * bary.y + a[2] * bary.z;
            var ib = b[0] * bary.x + b[1] * bary.y + b[2] * bary.z;
            var uv = ia / ib.x;
            // the same point's pixel, and the UV a flat layer would have there (affine in screen space)
            var px = p.Project(w, out _);
            var s0 = RoomGeometry.Pixel(verts[0]); var s1 = RoomGeometry.Pixel(verts[1]); var s2 = RoomGeometry.Pixel(verts[2]);
            var (l0, l1, l2) = Barycentric(px, s0, s1, s2);
            var flatUv = uvs[0] * l0 + uvs[1] * l1 + uvs[2] * l2;
            Assert.That(uv.x, Is.EqualTo(flatUv.x).Within(1e-4f));
            Assert.That(uv.y, Is.EqualTo(flatUv.y).Within(1e-4f));
        }

        private static (float, float, float) Barycentric(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var v0 = b - a; var v1 = c - a; var v2 = p - a;
            float d = v0.x * v1.y - v1.x * v0.y;
            float l1 = (v2.x * v1.y - v1.x * v2.y) / d;
            float l2 = (v0.x * v2.y - v2.x * v0.y) / d;
            return (1 - l1 - l2, l1, l2);
        }

        [Test]
        public void FitFindsTheLayersPixelRectangleAndCornerUvs()
        {
            var verts = new List<Vector3> { new Vector3(-328, 40, 18), new Vector3(-430, 40, 18), new Vector3(-430, 232, 18), new Vector3(-328, 232, 18) };
            var uvs = new List<Vector2> { new Vector2(0, 0), new Vector2(.5f, 0), new Vector2(.5f, .75f), new Vector2(0, .75f) };
            var fit = RoomGeometry.Fit(verts, uvs);
            Assert.That(fit.Valid);
            Assert.That(fit.Rect, Is.EqualTo(new Vector4(328, 40, 430, 232)));
            Assert.That(fit.Uv.x, Is.EqualTo(0).Within(1e-5f));
            Assert.That(fit.Uv.z, Is.EqualTo(.5f).Within(1e-5f));
            Assert.That(fit.Uv.w, Is.EqualTo(.75f).Within(1e-5f));
            Assert.That(fit.Residual, Is.LessThan(1e-3f));
        }

        [Test]
        public void FloorTurnsEveryWalkableTriangleUp()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            RoomGeometry.Floor(data.PageFor(0)!, v, n, t);
            Assert.That(t.Count, Is.EqualTo(3));
            foreach (var normal in n) Assert.That(normal.y, Is.GreaterThan(.99f));
            var face = Vector3.Cross(v[1] - v[0], v[2] - v[0]);
            Assert.That(face.y, Is.GreaterThan(0), "wound to its normal");
        }

        [Test]
        public void TheRebuildDrawsOnlyWhileTheGameCameraIsTheScenes()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            var sc = data.Cameras[0];
            var rot = RoomProjector.LookAt(sc.Eye, sc.Target, sc.Up);
            Assert.That(RoomGeometry.Matches(RoomGeometry.Difference(sc.Eye, rot, sc.VerticalFov, sc)));
            Assert.That(RoomGeometry.Matches(RoomGeometry.Difference(sc.Eye + Vector3.right, rot, sc.VerticalFov, sc)), Is.False);
            Assert.That(RoomGeometry.Matches(RoomGeometry.Difference(sc.Eye, rot * Quaternion.Euler(0, 1, 0), sc.VerticalFov, sc)), Is.False);
            Assert.That(RoomGeometry.Matches(RoomGeometry.Difference(sc.Eye, rot, sc.VerticalFov * 1.1f, sc)), Is.False);
        }

        /// <summary>
        /// A rebuilt room made from two flat layers (scene 0 and 1) follows the game: the planes of the scene shown, only
        /// the layers shown, the flat ones out of the camera's sight while the rebuild draws, everything back in Classic.
        /// </summary>
        [Test]
        public void TheRebuildFollowsScenesShownLayersAndTheLook()
        {
            var objects = new List<Object>();
            var flat0 = Flat("scene0layer0", 0, objects);
            var flat1 = Flat("scene1layer0", 1, objects);
            int baseLayer = flat0.Renderer.gameObject.layer;
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0, flat1 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263;
                s.Camera.Valid = true;
                s.Camera.Squeezed = true;
                s.Layers.Valid = true;
                s.Layers.Scene = 0;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                double end = Time.realtimeSinceStartupAsDouble + 10;
                RebuiltRoom.BuildBudgetMs = 1000;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end)
                {
                    room.Tick(s, frame, null, false, 65536f);
                    if (room.Loading) Thread.Sleep(5);
                }
                Assert.That(room.Built, room.Why);
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                Assert.That(room.Scene, Is.EqualTo(0));
                Assert.That(room.FloorOf(0)!.enabled);
                Assert.That(room.FloorOf(1)!.enabled, Is.False);
                room.Follow(flat0.Renderer, true);
                room.Follow(flat1.Renderer, false);
                Assert.That(room.PlaneOf(flat0.Renderer)!.enabled);
                Assert.That(room.PlaneOf(flat1.Renderer)!.enabled, Is.False);
                Assert.That(flat0.Renderer.gameObject.layer, Is.EqualTo(RebuiltRoom.FlatLayer));
                // a layer the game hides (MapPartHide): its plane goes too
                room.Follow(flat0.Renderer, false);
                Assert.That(room.PlaneOf(flat0.Renderer)!.enabled, Is.False);
                // the 2D scene changes (SetMapIdPage): scene 1's camera and floor
                s.Layers.Scene = 1;
                var frame1 = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[1]);
                room.Tick(s, frame1, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                Assert.That(room.Scene, Is.EqualTo(1));
                Assert.That(room.FloorOf(1)!.enabled);
                Assert.That(room.FloorOf(0)!.enabled, Is.False);
                // the camera leaves the scene's (a cutscene's own camera): the flat layers again
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, Is.False);
                Assert.That(flat0.Renderer.gameObject.layer, Is.EqualTo(baseLayer));
                // Classic: never the rebuild
                room.Tick(s, frame1, null, true, 65536f);
                Assert.That(room.Drawing, Is.False);
                Assert.That(room.Why, Is.EqualTo("Classic look"));
                // the checks' switch: flat layers in the same frame, the rebuild back when it is let go
                room.Tick(s, frame1, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                RebuiltRoom.ForceFlat = true;
                room.Tick(s, frame1, null, false, 65536f);
                Assert.That(room.Drawing, Is.False);
                Assert.That(flat1.Renderer.gameObject.layer, Is.EqualTo(baseLayer));
                RebuiltRoom.ForceFlat = false;
                room.Tick(s, frame1, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                Assert.That(room.BuildFrames, Is.GreaterThan(0));
                Assert.That(room.BuildStepMaxMs, Is.LessThanOrEqualTo(room.BuildMs + 1e-9));
            }
            finally
            {
                RebuiltRoom.ForceFlat = false;
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                foreach (var o in objects) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void TheShownScenesWalkFloorIsPublishedOnlyWhileTheRebuildDraws()
        {
            // Lane B514 (owner report 1617_hiku02): the walk floor of a painted 2D room is invisible, so the wedding
            // dress's train hung through it. The room hands its shown scene's floor to the under-floor depth and to
            // cloth while it draws, and takes it back whenever the flat layers draw (Classic, a cutscene camera, gone).
            WalkFloor.ResetForTest();
            RoomUnderFloor.ResetForTest();
            var objects = new List<Object>();
            var flat0 = Flat("scene0layer0", 0, objects);
            var flat1 = Flat("scene1layer0", 1, objects);
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0, flat1 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true; s.Layers.Scene = 0;
                var data = RoomGameData.Parse(Json, 263)!;
                var frame = FrameOf(data.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                Assert.That(WalkFloor.Active, "the drawn room publishes its walk floor");
                Assert.That(RoomUnderFloor.Active, "the drawn room's floor hides what goes below it");
                var tris = room.FloorTrianglesOf(0)!;
                Assert.That(tris, Is.Not.Null.And.Length.GreaterThan(0));
                Assert.That(tris.Length % 3, Is.Zero);
                Vector3 centre = (tris[0] + tris[1] + tris[2]) / 3f;
                Assert.That(WalkFloor.TryPlaneUnder(centre + Vector3.up * .5f, out var plane), "a point over the floor finds it");
                Assert.That(plane.GetDistanceToPoint(centre), Is.EqualTo(0f).Within(.05f));
                Assert.That(plane.normal.y, Is.GreaterThan(0f), "the floor's normal points up");
                Assert.That(WalkFloor.TryPlaneUnder(centre + Vector3.down * 3f, out _), Is.False, "a floor well overhead is not the floor");
                // another scene: its floor instead
                int version = WalkFloor.Version;
                s.Layers.Scene = 1;
                room.Tick(s, FrameOf(data.Cameras[1]), null, false, 65536f);
                Assert.That(room.Scene, Is.EqualTo(1));
                Assert.That(WalkFloor.Active);
                Assert.That(WalkFloor.Version, Is.Not.EqualTo(version), "the new scene's floor is published");
                // Classic: no floor (Classic draws the painting alone)
                room.Tick(s, FrameOf(data.Cameras[1]), null, true, 65536f);
                Assert.That(room.Drawing, Is.False);
                Assert.That(WalkFloor.Active, Is.False);
                Assert.That(RoomUnderFloor.Active, Is.False);
                Assert.That(Shader.GetGlobalFloat(RoomUnderFloor.OnId), Is.Zero, "characters draw whole again");
                room.Tick(s, FrameOf(data.Cameras[1]), null, false, 65536f);
                Assert.That(WalkFloor.Active && RoomUnderFloor.Active, "back with the rebuild");
                room.Dispose();
                Assert.That(WalkFloor.Active, Is.False, "a disposed room's floor is gone");
                Assert.That(RoomUnderFloor.Active, Is.False);
                Assert.That(RoomUnderFloor.Hooked, Is.False, "no pass is queued with no floor");
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                WalkFloor.ResetForTest();
                RoomUnderFloor.ResetForTest();
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void EveryRoomsWalkMeshIsTheFloorUnderARebuiltRoomsOwn()
        {
            // Lane B577 (owner, maca01: "we should do this for all walkable surfaces"): cloth rested only on a rebuilt 2D
            // room's floor. Every room's walk mesh is now a base floor (open triangles only), and a rebuilt room's own
            // floor wins over it while it draws.
            WalkFloor.ResetForTest();
            try
            {
                var walk = new FFXU.Runtime.RoomMap.WalkMesh
                {
                    // two triangles side by side at field y 0; the second is kind 1 (closed to everyone)
                    Vertices = new float[] { 0, 0, 0, 100, 0, 0, 0, 0, 100, 100, 0, 100 },
                    Triangles = new[] { 0, 1, 2, -1, -1, -1, 0, 1, 3, 2, -1, -1, -1, 1 },
                };
                var tris = WalkMeshFloor.OpenTriangles(walk);
                Assert.That(tris.Length, Is.EqualTo(3), "the closed triangle is no floor");
                var baseOwner = new object();
                WalkFloor.SetBase(baseOwner, tris, tris.Length);
                Assert.That(WalkFloor.Active, "the walk mesh is a floor with no rebuilt room");
                Vector3 centre = (tris[0] + tris[1] + tris[2]) / 3f;
                Assert.That(WalkFloor.TryPlaneUnder(centre + Vector3.up * .5f, out var plane), "a point over the walk mesh finds it");
                Assert.That(plane.GetDistanceToPoint(centre), Is.EqualTo(0f).Within(.05f));
                // a rebuilt room's floor, a unit higher: it wins while published
                var room = new object();
                var raised = new[] { tris[0] + Vector3.up, tris[1] + Vector3.up, tris[2] + Vector3.up };
                int version = WalkFloor.Version;
                WalkFloor.Set(room, raised, raised.Length);
                Assert.That(WalkFloor.Version, Is.Not.EqualTo(version));
                Assert.That(WalkFloor.TryPlaneUnder(centre + Vector3.up * 1.5f, out plane));
                Assert.That(plane.GetDistanceToPoint(centre + Vector3.up), Is.EqualTo(0f).Within(.05f), "the rebuilt room's floor wins");
                WalkFloor.Clear(room);
                Assert.That(WalkFloor.TryPlaneUnder(centre + Vector3.up * .5f, out plane), "back to the walk mesh");
                Assert.That(plane.GetDistanceToPoint(centre), Is.EqualTo(0f).Within(.05f));
                WalkFloor.ClearBase(new object());
                Assert.That(WalkFloor.Active, "another owner cannot withdraw the base floor");
                WalkFloor.ClearBase(baseOwner);
                Assert.That(WalkFloor.Active, Is.False);
            }
            finally { WalkFloor.ResetForTest(); }
        }

        [Test]
        public void TheDrawnFloorStandsBesideTheWalkMeshAndARebuiltRoomsFloorWins()
        {
            // Lane B585 (owner, hiku19: the train "clips into the ground a lot"): in a 3D room the walk mesh lies under
            // the drawn floor plating. A point's floor is the highest of the walk mesh and the drawn floor under it; a
            // rebuilt 2D room's own floor (the drawn floor there) replaces both.
            WalkFloor.ResetForTest();
            try
            {
                Vector3[] Quad(float y) => new[]
                {
                    new Vector3(-10f, y, -10f), new Vector3(10f, y, -10f), new Vector3(10f, y, 10f),
                    new Vector3(-10f, y, -10f), new Vector3(10f, y, 10f), new Vector3(-10f, y, 10f),
                };
                object walk = new object(), drawn = new object(), room = new object();
                var low = Quad(0f);
                WalkFloor.SetBase(walk, low, low.Length);
                WalkFloor.SetDrawn(drawn, FloorTris.Of(Quad(1f)));
                Assert.That(WalkFloor.HasDrawn);
                Assert.That(WalkFloor.TryPlaneUnder(new Vector3(0f, 1.2f, 0f), out var plane));
                Assert.That(-plane.distance, Is.EqualTo(1f).Within(1e-3f), "the drawn plate above the walk mesh is the floor");
                Assert.That(WalkFloor.TryPlaneUnder(new Vector3(0f, -0.6f, 0f), out plane));
                Assert.That(-plane.distance, Is.EqualTo(0f).Within(1e-3f), "a plate more than a step overhead is not the floor");
                float best = 0.5f;
                plane = default;
                Assert.That(WalkFloor.TryDrawnAbove(new Vector3(0f, 2f, 0f), 2f, ref best, ref plane));
                Assert.That(best, Is.EqualTo(1f).Within(1e-3f));
                Assert.That(WalkFloor.TryDrawnAbove(new Vector3(0f, 2f, 0f), .5f, ref best, ref plane), Is.False, "under a ceiling");
                var own = Quad(.5f);
                WalkFloor.Set(room, own, own.Length);
                Assert.That(WalkFloor.HasDrawn, Is.False, "a rebuilt room's own floor replaces the drawn floor");
                Assert.That(WalkFloor.TryPlaneUnder(new Vector3(0f, 1.2f, 0f), out plane));
                Assert.That(-plane.distance, Is.EqualTo(.5f).Within(1e-3f));
                WalkFloor.Clear(room);
                int version = WalkFloor.Version;
                WalkFloor.ClearDrawn(new object());
                Assert.That(WalkFloor.HasDrawn, "another owner cannot withdraw the drawn floor");
                WalkFloor.ClearDrawn(drawn);
                Assert.That(WalkFloor.HasDrawn, Is.False);
                Assert.That(WalkFloor.Version, Is.Not.EqualTo(version), "chains gather again when the drawn floor goes");
            }
            finally { WalkFloor.ResetForTest(); }
        }

        [Test]
        public void ALinksFloorIsTheHighestUnderItNotTheLastItMet()
        {
            // Lane B585: a link kept its last floor triangle while that triangle was still under it. A link that met the
            // lower of two overlapping floors (the walk mesh under a plate, a stair's lower step) kept resting on it
            // after it moved over the higher one, under the drawn floor, until it left the lower triangle's footprint.
            // Rule: the highest triangle under the link (no higher than its joint) is its floor; its last one only
            // breaks a tie.
            var tris = new[]
            {
                new Vector3(-10f, 0f, -10f), new Vector3(10f, 0f, -10f), new Vector3(10f, 0f, 10f),
                new Vector3(-10f, 1f, -10f), new Vector3(10f, 1f, -10f), new Vector3(10f, 1f, 10f),
                new Vector3(-10f, 1.004f, -10f), new Vector3(10f, 1.004f, -10f), new Vector3(10f, 1.004f, 10f),
            };
            var at = new Vector3(5f, 2f, -5f);
            bool was = WalkFloor.HighestFirst;
            try
            {
                WalkFloor.HighestFirst = false;
                Assert.That(WalkFloor.TryPlaneUnderIn(tris, 6, at, 3f, 0, out var plane, out int tri));
                Assert.That(tri, Is.EqualTo(0), "today's rule keeps the lower triangle the link met first (the fault)");
                WalkFloor.HighestFirst = true;
                Assert.That(WalkFloor.TryPlaneUnderIn(tris, 6, at, 3f, 0, out plane, out tri));
                Assert.That(tri, Is.EqualTo(3), "the higher floor under the link wins");
                Assert.That(plane.GetDistanceToPoint(new Vector3(5f, 1f, -5f)), Is.EqualTo(0f).Within(1e-3f));
                Assert.That(WalkFloor.TryPlaneUnderIn(tris, 9, at, 3f, 3, out _, out tri));
                Assert.That(tri, Is.EqualTo(3), "a triangle within a hair of the highest keeps the link (no swapping)");
                Assert.That(WalkFloor.TryPlaneUnderIn(tris, 6, at, .5f, 3, out _, out tri));
                Assert.That(tri, Is.EqualTo(0), "a floor above the joint is not under the link");
            }
            finally { WalkFloor.HighestFirst = was; }
        }

        [Test]
        public void TheGatheredFloorGridFindsWhatTheScanFinds()
        {
            // Lane B585 round 3 (review: cloth 15.5 ms at hiku19, most of it linear scans of the gathered walk triangles):
            // the grid over a driver's gathered triangles must answer every query exactly as the scan did (same triangle,
            // same plane), for overlapping floors, shared edges, points on edges and outside, every ceiling and hint.
            var rnd = new System.Random(585);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            for (int round = 0; round < 8; round++)
            {
                int n = 20 + round * 40;
                var tris = new Vector3[n * 3];
                for (int t = 0; t < n; t++)
                {
                    // a quarter share their corners with the last triangle (an even mesh); the rest overlap freely
                    Vector3 a = t > 0 && t % 4 == 0 ? tris[t * 3 - 1] : new Vector3(R(-20f, 20f), R(-2f, 2f), R(-20f, 20f));
                    tris[t * 3] = a;
                    tris[t * 3 + 1] = a + new Vector3(R(-6f, 6f), R(-0.5f, 0.5f), R(-6f, 6f));
                    tris[t * 3 + 2] = a + new Vector3(R(-6f, 6f), R(-0.5f, 0.5f), R(-6f, 6f));
                }
                var grid = new NearTris();
                grid.Build(tris, tris.Length);
                for (int q = 0; q < 2000; q++)
                {
                    // half the points on a triangle's corner or edge, where the footprint tolerance decides
                    Vector3 at;
                    if (q % 2 == 0)
                    {
                        int t = rnd.Next(n) * 3;
                        float u = (float)rnd.NextDouble();
                        at = Vector3.Lerp(tris[t + rnd.Next(3)], tris[t + rnd.Next(3)], u);
                    }
                    else at = new Vector3(R(-30f, 30f), 0f, R(-30f, 30f));
                    float ceiling = R(-3f, 3f);
                    int hint = q % 3 == 0 ? rnd.Next(n) * 3 : -1;
                    bool a1 = WalkFloor.TryPlaneUnderIn(tris, tris.Length, at, ceiling, hint, out var p1, out int t1);
                    bool a2 = grid.TryPlaneUnder(at, ceiling, hint, out var p2, out int t2);
                    Assert.That(a2, Is.EqualTo(a1), $"round {round} query {q}: found");
                    Assert.That(t2, Is.EqualTo(t1), $"round {round} query {q}: triangle");
                    if (a1)
                    {
                        Assert.That(p2.normal, Is.EqualTo(p1.normal), $"round {round} query {q}: plane");
                        Assert.That(p2.distance, Is.EqualTo(p1.distance), $"round {round} query {q}: plane");
                    }
                }
            }
            var none = new NearTris();
            none.Build(System.Array.Empty<Vector3>(), 0);
            Assert.That(none.TryPlaneUnder(Vector3.zero, 1f, -1, out _, out int tn), Is.False);
            Assert.That(tn, Is.EqualTo(-1));
        }

        [Test]
        public void TheDrawnFloorIsTheRoomsOpaqueUpwardTriangles()
        {
            // Lane B585: the drawn floor is a 3D room's own geometry, chosen as the ragdolls' floor is: opaque triangles
            // that face up. The sky shell, a ceiling, a wall, alpha-cut leaves, water and see-through layers are not
            // floor. A moving piece (a lift, a room animation) is followed where it is.
            var owned = new List<Object>();
            try
            {
                ClassicLibrary.Part Quad(string name, float y, bool down = false, bool wall = false, int queue = 2000,
                    bool alphaTest = false, string shader = null, long dobjKind = 0)
                {
                    var go = new GameObject(name);
                    owned.Add(go);
                    go.AddComponent<MeshFilter>();
                    var mr = go.AddComponent<MeshRenderer>();
                    var mat = new Material((shader != null ? Shader.Find(shader) : null) ?? Shader.Find("FFXU/Classic/Map")
                        ?? Shader.Find("Hidden/InternalErrorShader")) { name = name, renderQueue = queue };
                    if (alphaTest) mat.EnableKeyword("FFX_ALPHA_TEST");
                    owned.Add(mat);
                    mr.sharedMaterial = mat;
                    var mesh = new Mesh();
                    owned.Add(mesh);
                    mesh.SetVertices(wall
                        ? new[] { new Vector3(-5f, y, 0f), new Vector3(-5f, y + 10f, 0f), new Vector3(5f, y + 10f, 0f), new Vector3(5f, y, 0f) }
                        : new[] { new Vector3(-5f, y, -5f), new Vector3(-5f, y, 5f), new Vector3(5f, y, 5f), new Vector3(5f, y, -5f) });
                    mesh.SetTriangles(down ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 }, 0);
                    mesh.RecalculateBounds();
                    go.GetComponent<MeshFilter>().sharedMesh = mesh;
                    var meta = dobjKind != 0 ? FFXU.Runtime.Battle.Ragdolls.RagdollFloor.MakeTestMeshExtras(dobjKind) : default;
                    return new ClassicLibrary.Part(mr, mesh, meta, 0, 0);
                }
                var parts = new List<ClassicLibrary.Part>
                {
                    Quad("plate", 1f),
                    Quad("sky", 50f, dobjKind: 1),
                    Quad("ceiling", 8f, down: true),
                    Quad("wall", 0f, wall: true),
                    Quad("leaves", 2f, alphaTest: true),
                    Quad("see-through", 3f, queue: 3000),
                    Quad("water", 0.5f, shader: "FFXU/Classic/Water"),
                };
                var floor = DrawnFloor.BuildNow(parts);
                Assert.That(floor.Triangles, Is.EqualTo(2), "only the plate's two triangles are floor");
                float best = float.NegativeInfinity;
                Vector3[] arr = null;
                int hit = -1;
                floor.Highest(new Vector3(1f, 5f, 1f), 100f, ref best, ref arr, ref hit);
                Assert.That(best, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(floor.Refresh(), Is.False, "nothing moved");
                parts[0].Renderer.transform.position = new Vector3(20f, 2f, 0f);
                Assert.That(floor.Refresh(), "a moved piece is noted");
                Assert.That(floor.AnyDynamic);
                best = float.NegativeInfinity;
                hit = -1;
                floor.Highest(new Vector3(21f, 5f, 1f), 100f, ref best, ref arr, ref hit);
                Assert.That(best, Is.EqualTo(3f).Within(1e-4f), "the moved plate is found where it is");
                best = float.NegativeInfinity;
                hit = -1;
                floor.Highest(new Vector3(1f, 5f, 1f), 100f, ref best, ref arr, ref hit);
                Assert.That(hit, Is.EqualTo(-1), "and not where it was");
                Assert.That(floor.DynamicTopNear(new Vector3(20f, 3f, 0f), 2f, 4.5f, 0f, out var top));
                Assert.That(top.y, Is.EqualTo(3f).Within(1e-4f));
                parts[0].Renderer.enabled = false;
                Assert.That(floor.Refresh(), "a hidden piece is noted");
                best = float.NegativeInfinity;
                hit = -1;
                floor.Highest(new Vector3(21f, 5f, 1f), 100f, ref best, ref arr, ref hit);
                Assert.That(hit, Is.EqualTo(-1), "a hidden piece is no floor");
            }
            finally
            {
                foreach (var o in owned) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void TheRebuiltRoomsClothFloorReachesTheCollarTheDepthPassCuts()
        {
            // Lane B577 (maca01 flicker): the under-floor depth hides cloth below the walk mesh and its inner collar
            // (floor alpha >= FloorInnerAlpha); cloth rested only on the core (alpha 1), so a train over the collar was
            // cut and nothing held it up. Both now use the same edge.
            Assert.That(RebuiltRoom.FloorCut, Is.LessThan(RoomGeometry.FloorInnerAlpha));
            Assert.That(RebuiltRoom.FloorCut, Is.GreaterThan(RoomGeometry.FloorInnerAlpha - 0.01f));
        }

        private struct ColourStub : RoomUnderFloor.IColourSize
        {
            public Vector2Int Size;
            public bool Throws;
            public Vector2Int Read()
            {
                // a back-buffer colour handle has no descriptor; the render graph throws, and URP drops the camera's frame
                if (Throws) throw new System.ArgumentException("no descriptor (back buffer)");
                return Size;
            }
        }

        [Test]
        public void TheUnderFloorTargetIsSizedWithoutReadingABackBuffer()
        {
            // Lane B463a: the airship map's stage camera draws straight to the back buffer; the under-floor pass,
            // queued on every camera, read its colour descriptor and threw (985 render-graph exceptions in one live run,
            // the stage never drawn). Red: reading the colour on a back-buffer camera.
            var backBuffer = new ColourStub { Throws = true };
            Assert.That(RoomUnderFloor.TargetSize(true, backBuffer, new Vector2Int(1280, 720)),
                Is.EqualTo(new Vector2Int(1280, 720)), "a back-buffer camera is sized from its own target");
            var offscreen = new ColourStub { Size = new Vector2Int(1920, 1080) };
            Assert.That(RoomUnderFloor.TargetSize(false, offscreen, new Vector2Int(1280, 720)),
                Is.EqualTo(new Vector2Int(1920, 1080)), "an intermediate target keeps its own (scaled) size");
            Assert.That(RoomUnderFloor.TargetSize(true, backBuffer, Vector2Int.zero), Is.EqualTo(Vector2Int.one),
                "never an empty texture");
        }

        [Test]
        public void ARegisteredMeshDressesItsLayer()
        {
            var objects = new List<Object>();
            var mesh = new Mesh { name = "dressing" };
            mesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(0, 10, 0) });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            objects.Add(mesh);
            RoomDressing.Register("/map/test/test01/", 0, 0, mesh, "mod.a");
            Assert.That(RoomDressing.Find("test01", 0, 0), Is.SameAs(mesh));
            Assert.That(RoomDressing.Find("test01", 0, 1), Is.Null);
            var flat0 = Flat("scene0layer0", 0, objects);
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                Assert.That(room.DressedCount, Is.EqualTo(1));
                var plane = room.PlaneOf(flat0.Renderer)!;
                var m = plane.sharedMaterial;
                // the dressing's picture comes by the layer's rectangle from the scene camera (not the mesh's UVs)
                Assert.That(m.GetVector("_LayerRect").z, Is.GreaterThan(m.GetVector("_LayerRect").x));
                Assert.That(m.GetFloat("_ShadowReceive"), Is.EqualTo(1));
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                foreach (var o in objects) Object.DestroyImmediate(o);
            }
            Assert.That(RoomDressing.Clear("mod.a"), Is.EqualTo(1));
            Assert.That(RoomDressing.Find("test01", 0, 0), Is.Null);
        }

        [Test]
        public void DisposeHandlesAlreadyDestroyedRenderersWithoutThrowing()
        {
            var objects = new List<Object>();
            var flat0 = Flat("scene0layer0", 0, objects);
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                // simulate Unity destroying scene GameObjects before StateView3D.OnDestroy calls Dispose
                var planeGo = room.PlaneOf(flat0.Renderer)!.gameObject;
                var floorGo = room.FloorOf(0)!.gameObject;
                Object.DestroyImmediate(flat0.Renderer.gameObject);
                Object.DestroyImmediate(planeGo);
                Object.DestroyImmediate(floorGo);
                Assert.DoesNotThrow(() => room.Dispose());
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void SyncTexturesSyncCutsAndMapPanGuardKeepPlanesInStep()
        {
            var objects = new List<Object>();
            var flat0 = Flat("scene0layer0", 0, objects);
            var texA = new Texture2D(2, 2);
            var texB = new Texture2D(2, 2);
            objects.Add(texA); objects.Add(texB);
            flat0.Renderer.sharedMaterial.SetTexture("_Tex", texA);
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, false, 65536f);
                room.Follow(flat0.Renderer, true);
                var plane = room.PlaneOf(flat0.Renderer)!;
                Assert.That(plane.sharedMaterial.GetTexture("_Tex"), Is.SameAs(texA));
                // animated texture swap picked up by SyncTextures
                flat0.Renderer.sharedMaterial.SetTexture("_Tex", texB);
                room.SyncTextures();
                Assert.That(plane.sharedMaterial.GetTexture("_Tex"), Is.SameAs(texB));
                // alpha cut update picked up by SyncCuts
                flat0.Renderer.sharedMaterial.SetFloat("_AlphaThreshold", 0.5f);
                room.SyncCuts();
                Assert.That(plane.sharedMaterial.GetFloat("_AlphaThreshold"), Is.EqualTo(0.5f).Within(1e-5f));
                // texture change while hidden (e.g. Classic F7 or MapPartHide) is picked up on re-show
                room.Tick(s, frame, null, true, 65536f);
                flat0.Renderer.sharedMaterial.SetTexture("_Tex", texA);
                room.Tick(s, frame, null, false, 65536f);
                room.Follow(flat0.Renderer, true);
                Assert.That(plane.enabled);
                Assert.That(plane.sharedMaterial.GetTexture("_Tex"), Is.SameAs(texA));
                // MapPan drift falls back to flat so misaligned planes are never drawn
                s.Camera.MapPan = 0.23f;
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, Is.False);
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void FloorSkirtExtrudesOutwardWithSoftFadeAndCoreFirstOrdering()
        {
            var data = RoomGameData.Parse(Json, 263)!;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            RoomGeometry.Floor(data.PageFor(0)!, v, n, c, t);
            // 1 core triangle (3 indices) + 3 boundary edges * (inner quad + outer quad = 4 tris * 3 indices) = 3 + 36 = 39 indices
            Assert.That(t.Count, Is.EqualTo(39));
            Assert.That(c.Count, Is.EqualTo(v.Count));
            // Core vertices first (alpha == 1)
            for (int i = 0; i < 3; i++) Assert.That(c[i].a, Is.EqualTo(1f).Within(1e-5f));
            // Inner collar next (3 quads = 12 verts, alpha 1 -> FloorInnerAlpha)
            for (int i = 3; i < 15; i += 4)
            {
                Assert.That(c[i].a, Is.EqualTo(1f).Within(1e-5f));
                Assert.That(c[i + 2].a, Is.EqualTo(RoomGeometry.FloorInnerAlpha).Within(1e-5f));
            }
            // Outer fade ring last (3 quads = 12 verts, alpha FloorInnerAlpha -> 0)
            for (int i = 15; i < 27; i += 4)
            {
                Assert.That(c[i].a, Is.EqualTo(RoomGeometry.FloorInnerAlpha).Within(1e-5f));
                Assert.That(c[i + 2].a, Is.EqualTo(0f).Within(1e-5f));
            }
            // Every skirt vertex lies strictly outside the core triangle's interior and keeps upward normals
            foreach (var normal in n) Assert.That(normal.y, Is.GreaterThan(.99f));
            float maxX = float.MinValue, minX = float.MaxValue;
            foreach (var p in v) { maxX = Mathf.Max(maxX, p.x); minX = Mathf.Min(minX, p.x); }
            Assert.That(maxX, Is.GreaterThan(20f + RoomGeometry.FloorInnerMargin), "skirt extends outward beyond core bounds");
            Assert.That(minX, Is.LessThan(-20f - RoomGeometry.FloorInnerMargin));

            // Two adjacent triangles sharing an internal edge produce only 4 outer boundary edges (not 6)
            var quadPage = new WalkPage
            {
                Page = 0,
                Vertices = new[] { new Vector3(-10, 0, -10), new Vector3(10, 0, -10), new Vector3(10, 0, 10), new Vector3(-10, 0, 10) },
                Triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            RoomGeometry.Floor(quadPage, v, n, c, t);
            Assert.That(t.Count, Is.EqualTo(2 * 3 + 4 * 4 * 3), "shared diagonal emits no internal skirt");

            // Steep 65 deg ramp strictly caps skirt slope (|dy|/len <= 0.35 + eps) and rejects non-finite triangles
            float rise = 20f * Mathf.Tan(65f * Mathf.Deg2Rad);
            var steepPage = new WalkPage
            {
                Page = 0,
                Vertices = new[]
                {
                    new Vector3(0, 0, 0), new Vector3(20, 0, 0), new Vector3(0, rise, 20),
                    new Vector3(float.NaN, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1),
                },
                Triangles = new[] { 0, 1, 2, 3, 4, 5 },
            };
            RoomGeometry.Floor(steepPage, v, n, c, t);
            Assert.That(t.Count, Is.GreaterThan(3));
            foreach (var p in v)
            {
                Assert.That(float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z), Is.True, "non-finite triangle skipped");
            }
            // Check inner skirt quads (starting at vertex index 3): vertical drop/rise stays strictly within 0.35 slope cap
            for (int i = 3; i + 3 < v.Count; i += 4)
            {
                var d = v[i + 2] - v[i];
                if (d.magnitude > 1e-4f)
                    Assert.That(Mathf.Abs(d.y) / d.magnitude, Is.LessThanOrEqualTo(0.351f), "skirt slope strictly capped at 0.35");
            }
        }

        [Test]
        public void DressedRebuiltRoomKeepsDepthNormalsAndDoesNotSuppressSsao()
        {
            var objects = new List<Object>();
            var mesh = new Mesh { name = "dressed-prop" };
            mesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(0, 10, 0) });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            objects.Add(mesh);
            RoomDressing.Register("/map/test/test01/", 0, 0, mesh, "mod.b149");
            AmbientOcclusionRuntime.ResetForTest();
            var flat0 = Flat("scene0layer0", 0, objects);
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true; s.Layers.Scene = 0;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                Assert.That(room.DressedCount, Is.EqualTo(1));
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False, "dressed 3D room keeps SSAO active");
                var m = room.PlaneOf(flat0.Renderer)!.sharedMaterial;
                Assert.That(m.GetShaderPassEnabled("DepthNormals"), Is.True, "dressed 3D mesh keeps DepthNormals");
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                AmbientOcclusionRuntime.ResetForTest();
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void RebuiltRoomGatesPlaneDepthPassesAndSuppressesSsaoOnlyWhileUndressedDraws()
        {
            var objects = new List<Object>();
            var flatSolid = Flat("scene0layer0", 0, objects);
            var flatMask = Flat("scene0layer1", 0, objects);
            flatMask.Renderer.sharedMaterial.SetFloat("_ZWrite", 0f);
            AmbientOcclusionRuntime.ResetForTest();
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flatSolid, flatMask }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true; s.Layers.Scene = 0;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, false, 65536f);
                Assert.That(room.Drawing, room.Why);
                Assert.That(room.HasActiveFloor, Is.True);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.True, "undressed rebuilt room suppresses SSAO");

                var solidMat = room.PlaneOf(flatSolid.Renderer)!.sharedMaterial;
                var maskMat = room.PlaneOf(flatMask.Renderer)!.sharedMaterial;
                Assert.That(solidMat.GetFloat("_ShadowReceive"), Is.EqualTo(0f));
                Assert.That(solidMat.GetShaderPassEnabled("DepthOnly"), Is.True);
                Assert.That(solidMat.GetShaderPassEnabled("DepthNormals"), Is.False);
                Assert.That(maskMat.GetShaderPassEnabled("DepthOnly"), Is.False, "MASK_DEPTH plane never joins DepthOnly");
                Assert.That(maskMat.GetShaderPassEnabled("DepthNormals"), Is.False, "MASK_DEPTH plane never joins DepthNormals");

                room.AuditPlanes(out int rcv, out int dn, out int mz);
                Assert.That(rcv, Is.EqualTo(0));
                Assert.That(dn, Is.EqualTo(0));
                Assert.That(mz, Is.EqualTo(0));

                // Floor material has zero camera pull so character boots always win depth
                var floorMat = room.FloorOf(0)!.sharedMaterial;
                Assert.That(floorMat.GetFloat("_FloorPull"), Is.LessThanOrEqualTo(0f));

                // Switching to Classic restores SSAO suppression state cleanly
                room.Tick(s, frame, null, true, 65536f);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);
                AmbientOcclusionRuntime.ResetForTest();
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void RebuiltRoomStopsDrawingWhenTwoDLayersAreUnlinked()
        {
            var objects = new List<Object>();
            var flat0 = Flat("scene0layer0", 0, objects);
            AmbientOcclusionRuntime.ResetForTest();
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true; s.Layers.Scene = 0;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, false, 65536f, layersDrawn: true);
                Assert.That(room.Drawing, Is.True, room.Why);
                Assert.That(room.HasActiveFloor, Is.True);

                // Native_802d / PhyreScene_resetMapObjects unlinks all 2D layers: planes, floor and SSAO suppression must turn off
                room.Tick(s, frame, null, false, 65536f, layersDrawn: false);
                Assert.That(room.Drawing, Is.False, "unlinked 2D room must stop drawing rebuilt planes and walk floor");
                Assert.That(room.HasActiveFloor, Is.False);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);

                // Native_802c / PhyreScene_linkMapObjects re-links them: room draws again
                room.Tick(s, frame, null, false, 65536f, layersDrawn: true);
                Assert.That(room.Drawing, Is.True, "re-linked 2D room resumes drawing");
                Assert.That(room.HasActiveFloor, Is.True);
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                AmbientOcclusionRuntime.ResetForTest();
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void RebuiltRoomHideTurnsOffDrawingFloorAndSsaoWithoutCameraAndRestoresAcrossLookSwitch()
        {
            Assert.That(MapLayers.ShouldHideRebuilt(uiOverlay: false, hasCamera: false, rebuiltDrawing: true, layersDrawn: false), Is.True);
            Assert.That(MapLayers.ShouldHideRebuilt(uiOverlay: true, hasCamera: true, rebuiltDrawing: true, layersDrawn: true), Is.True);
            Assert.That(MapLayers.ShouldHideRebuilt(uiOverlay: false, hasCamera: true, rebuiltDrawing: true, layersDrawn: false), Is.False);
            Assert.That(MapLayers.ShouldHideRebuilt(uiOverlay: false, hasCamera: false, rebuiltDrawing: false, layersDrawn: false), Is.False);
            Assert.That(MapLayers.ShouldHideRebuilt(uiOverlay: false, hasCamera: false, rebuiltDrawing: true, layersDrawn: true), Is.False);

            var objects = new List<Object>();
            var flat0 = Flat("scene0layer0", 0, objects);
            int originalLayer = flat0.Renderer.gameObject.layer;
            AmbientOcclusionRuntime.ResetForTest();
            var room = new RebuiltRoom("/map/test/test01/", 263, new[] { flat0 }, () => Json);
            try
            {
                var s = new Snapshot();
                s.World.Map = 263; s.Camera.Valid = true; s.Camera.Squeezed = true; s.Layers.Valid = true; s.Layers.Scene = 0;
                var frame = FrameOf(RoomGameData.Parse(Json, 263)!.Cameras[0]);
                RebuiltRoom.BuildBudgetMs = 1000;
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (!room.Built && Time.realtimeSinceStartupAsDouble < end) { room.Tick(s, frame, null, false, 65536f); if (room.Loading) Thread.Sleep(5); }
                room.Tick(s, frame, null, classic: false, 65536f, layersDrawn: true);
                room.Follow(flat0.Renderer, true);
                Assert.That(room.Drawing, Is.True, room.Why);
                Assert.That(room.HasActiveFloor, Is.True);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.True);
                Assert.That(flat0.Renderer.gameObject.layer, Is.EqualTo(RebuiltRoom.FlatLayer));

                // Camera-less frame while 2D layers hide: Hide turns off planes, walk floor, flat-layer move and SSAO suppression
                room.Hide("2D layers hidden");
                Assert.That(room.Drawing, Is.False);
                Assert.That(room.HasActiveFloor, Is.False);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);
                Assert.That(flat0.Renderer.gameObject.layer, Is.EqualTo(originalLayer));
                Assert.That(room.PlaneOf(flat0.Renderer)!.enabled, Is.False);

                // F7 look switch while layers remain hidden keeps rebuild off in both looks
                room.Tick(s, frame, null, classic: true, 65536f, layersDrawn: false);
                Assert.That(room.Drawing, Is.False);
                room.Tick(s, frame, null, classic: false, 65536f, layersDrawn: false);
                Assert.That(room.Drawing, Is.False);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);

                // Layers restored: Remastered rebuild resumes, F7 to Classic turns off cleanly, F7 back to Remastered restores
                room.Tick(s, frame, null, classic: false, 65536f, layersDrawn: true);
                room.Follow(flat0.Renderer, true);
                Assert.That(room.Drawing, Is.True);
                Assert.That(room.HasActiveFloor, Is.True);
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.True);
                Assert.That(room.PlaneOf(flat0.Renderer)!.enabled, Is.True);

                room.Tick(s, frame, null, classic: true, 65536f, layersDrawn: true);
                Assert.That(room.Drawing, Is.False);
                Assert.That(flat0.Renderer.gameObject.layer, Is.EqualTo(originalLayer));
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.False);

                room.Tick(s, frame, null, classic: false, 65536f, layersDrawn: true);
                Assert.That(room.Drawing, Is.True);
                Assert.That(room.HasActiveFloor, Is.True);
                Assert.That(room.TryGetActiveFloor(out var activeMesh, out var activeMatrix), Is.True);
                Assert.That(activeMesh, Is.Not.Null);
                Assert.That(activeMesh.triangles.Length, Is.GreaterThan(0));
                Assert.That(activeMatrix, Is.EqualTo(Matrix4x4.identity));
                Assert.That(AmbientOcclusionRuntime.RoomSuppressed, Is.True);

                room.Tick(s, frame, null, classic: true, 65536f, layersDrawn: true);
                Assert.That(room.TryGetActiveFloor(out _, out _), Is.False, "inactive/Classic room must not expose active floor");
            }
            finally
            {
                RebuiltRoom.BuildBudgetMs = 1.0;
                room.Dispose();
                AmbientOcclusionRuntime.ResetForTest();
                foreach (var o in objects) if (o != null) Object.DestroyImmediate(o);
            }
        }

        [Test]
        public void RebuiltRoomFloorMaterialNeverWritesActiveDepth()
        {
            // Lane B352: FfxuRoomFloor receives real-time shadows (FloorShadow, ZWrite Off) without writing the walk-mesh
            // polygon into activeDepthTexture, so 3D FXDR floor/water/cloud effects (sins00, znkd12, znkd13, bvyt03) keep
            // Classic's depth buffer and never shear off at walk-mesh edges.
            var shader = Resources.Load<Shader>("FfxuRoomFloor");
            Assert.That(shader, Is.Not.Null);
            var mat = new Material(shader);
            try
            {
                Assert.That(mat.FindPass("FloorShadow"), Is.GreaterThanOrEqualTo(0), "FloorShadow pass must exist");
                Assert.That(mat.FindPass("FloorDepth"), Is.EqualTo(-1), "FloorDepth pass must not write walk-mesh depth into activeDepthTexture");
                Assert.That(mat.FindPass("DepthOnly"), Is.EqualTo(-1), "DepthOnly pass must not write walk-mesh depth into depth prepass");
            }
            finally { Object.DestroyImmediate(mat); }
        }

        private static GameStateView.CameraFrame FrameOf(SceneCameraData sc) =>
            new GameStateView.CameraFrame(new Transform3D(new Basis(RoomProjector.LookAt(sc.Eye, sc.Target, sc.Up)), sc.Eye),
                sc.VerticalFov, 65536f, 4f / 3f, true, Vector2.zero, 0, .33333337f);

        private static RebuiltRoom.Source Flat(string name, int scene, List<Object> objects)
        {
            var go = new GameObject(name);
            objects.Add(go);
            var mesh = new Mesh { name = name };
            mesh.SetVertices(new[] { new Vector3(0, 0, 50), new Vector3(-512, 0, 50), new Vector3(-512, 448, 50), new Vector3(0, 448, 50) });
            mesh.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            objects.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            var mat = new Material(Resources.Load<Shader>("ClassicLayer"));
            objects.Add(mat);
            r.sharedMaterial = mat;
            return new RebuiltRoom.Source(r, mesh, scene, 0);
        }
    }
}
