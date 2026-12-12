using System.Collections.Generic;
using FFXU.Api;
using FFXU.Gd;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Field.ClickToMove;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B221 (fp-cutscene-lag): a run may start in a camera mode (<c>--camera=</c>, <c>--camera-lock</c>), and
    /// while the game has the control (a cutscene, an event) the own cameras leave the game its own costs.
    /// </summary>
    public sealed class CameraCutsceneTests
    {
        [Test]
        public void AModesNameAsTheCommandLineGivesIt()
        {
            Assert.That(CameraMath.ParseMode("game"), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.ParseMode("free"), Is.EqualTo(CameraMode.Free));
            Assert.That(CameraMath.ParseMode("third"), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.ParseMode("3rd"), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.ParseMode("first"), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode(" FIRST "), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode("1st"), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode("3"), Is.EqualTo(CameraMode.First), "the operations menu's order");
        }

        [Test]
        public void AnythingElseIsNoMode()
        {
            foreach (string text in new string?[] { null, "", " ", "second", "4", "-1", "first person", "gamecamera" })
                Assert.That(CameraMath.ParseMode(text), Is.Null, $"'{text}'");
        }

        private const int NoMagic = -1;

        /// <summary>An NPC the game's camera culled (hidden for its frustum and its clip distance): a unit matrix, a bone.</summary>
        private static Actor Culled(byte hidden = 0x28, bool drawn = false)
        {
            var a = new Actor
            {
                Id = 0x2001, Kind = 2, Model = "n081", Hidden = hidden, Alpha = 1, Drawn = drawn,
                Flags = GameStateView.CullApplies, World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 0, 7, 1 },
            };
            a.Bones = new List<Bone> { new Bone() };
            return a;
        }

        [Test]
        public void AnOwnCameraShowsAGameCulledCharacterOnlyInsideItsFrustum()
        {
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(), NoMagic, inFrustum: true), Is.True,
                "inside the own camera's frustum: shown");
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(0x08), NoMagic, inFrustum: true), Is.True);
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(), NoMagic, inFrustum: false), Is.False,
                "behind the own camera: neither posed nor clothed, as with the game's camera");
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(hidden: 0, drawn: true), NoMagic, inFrustum: false), Is.True,
                "what the game draws stays drawn");
        }

        [Test]
        public void TheLeaderAnOwnCameraFollowsStaysShownWhereverItStands()
        {
            // the eye and the boom reach a teleported leader a few frames late, and the leader is found again only among
            // the shown (CameraModes.FindLeader)
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(), NoMagic, inFrustum: false, followed: true), Is.True,
                "outside the frustum, but followed");
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(0x38), NoMagic, inFrustum: false, followed: true), Is.False,
                "followed does not lift the other hides");
        }

        [Test]
        public void TheGamesCameraKeepsItsWiderFrustumRule()
        {
            Assert.That(GameStateView.Shows(Culled(0x08), NoMagic, ownCamera: false, widerInFrustum: true), Is.True,
                "culled by the game's narrow frustum, inside the wider view");
            Assert.That(GameStateView.Shows(Culled(0x08), NoMagic, ownCamera: false, widerInFrustum: false), Is.False);
            Assert.That(GameStateView.Shows(Culled(), NoMagic, ownCamera: false, widerInFrustum: true), Is.False,
                "past its clip distance: stays hidden");
        }

        [Test]
        public void TheFrustumCullsOnlyOnceAnOwnCameraHasDrawnAFrameWithoutACut()
        {
            Assert.That(GameStateView.OwnCullApplies(true, true, false, true), Is.True);
            Assert.That(GameStateView.OwnCullApplies(true, true, true, true), Is.False, "a cut: the planes are the old view's");
            Assert.That(GameStateView.OwnCullApplies(true, true, false, false), Is.False, "first frame of an own camera");
            Assert.That(GameStateView.OwnCullApplies(true, false, false, true), Is.False, "no camera");
            Assert.That(GameStateView.OwnCullApplies(false, true, false, true), Is.False, "the game's camera");
        }

        [Test]
        public void TheOldOwnCameraRuleIsTheShowsAllOne()
        {
            // the diagnostic A/B --own-camera-shows-all keeps the rule of before the lane
            Assert.That(GameStateView.Shows(Culled(), NoMagic, ownCamera: true), Is.True, "wherever it stands");
        }

        [Test]
        public void TheOtherHidesStillHoldForAnOwnCamera()
        {
            foreach (byte hidden in new byte[] { 0x01, 0x29, 0x38 })
                Assert.That(GameStateView.ShowsInOwnCamera(Culled(hidden), NoMagic, inFrustum: true), Is.False,
                    $"hide 0x{hidden:x}");
            var purged = Culled();
            purged.Flags2 = 0x20;
            Assert.That(GameStateView.ShowsInOwnCamera(purged, NoMagic, inFrustum: true), Is.False, "the model purged");
        }

        // ---- lane B231 (report-frames): size-aware culling padding -------------------------------------------------------

        /// <summary>Camera at origin looking along +Z (30° vertical FOV, 16:9). At z = 140, right frustum edge is x ≈ +66.7.</summary>
        private static Plane[] Frustum16x9()
        {
            var cam = new GameStateView.CameraFrame(
                new Transform3D(Basis.Identity, Vector3.zero),
                30f * Mathf.Deg2Rad, 65536f, 16f / 9f, false, Vector2.zero, 0f, 0f);
            var planes = new Plane[6];
            GameStateView.GameFrustumPlanes(cam, Viewport.For(16f / 9f), planes);
            return planes;
        }

        [Test]
        public void LargeBodyJustOutsideViewCountsAsInWhileSmallOneFarOutsideDoesNot()
        {
            var planes = Frustum16x9();
            // At z = 140, right frustum edge is x ≈ 66.7. Root at x = 155 is ~88.3 units outside the view edge
            // (well beyond the old fixed 35-unit half-extent).
            var rootOutside = new Vector3(155f, 0f, 140f);
            Assert.That(GameStateView.InPaddedFrustum(planes, rootOutside), Is.False,
                "old fixed 35-unit box misses a root 88 units outside the edge");

            // Large monster (Lord Ochu / m153 extent: [-110..110, -19..94, -32..27]).
            var largeBounds = new Bounds(new Vector3(0f, 37.5f, -2.5f), new Vector3(220f, 113f, 59f));
            Assert.That(GameStateView.InPaddedFrustum(planes, rootOutside, Quaternion.identity, Vector3.one, largeBounds), Is.True,
                "large body whose geometry reaches past the frustum edge counts as in before it pops");

            // Small humanoid (Tidus / c001 extent: [-7..7, 0..18, -2.3..2.6]).
            var smallBounds = new Bounds(new Vector3(0f, 9f, 0.15f), new Vector3(14f, 18.2f, 4.9f));
            Assert.That(GameStateView.InPaddedFrustum(planes, rootOutside, Quaternion.identity, Vector3.one, smallBounds), Is.False,
                "small body at the same root 88 units outside stays culled");
            Assert.That(GameStateView.InPaddedFrustum(planes, new Vector3(0f, 0f, -150f), Quaternion.identity, Vector3.one, smallBounds), Is.False,
                "small body far behind the camera stays culled");
        }

        [Test]
        public void AsymmetricLargeBodyPadsAccordingToOrientationAndRootScale()
        {
            var planes = Frustum16x9();
            // Evrae (m119): extends from z = -37.9 to +110.0 in actor-root space (center z = +36.05, size z = 147.9).
            var evrae = new Bounds(new Vector3(0f, 15.37f, 36.05f), new Vector3(10.47f, 52.15f, 147.89f));
            var root = new Vector3(150f, 0f, 140f); // ~83.3 u outside right edge (x ≈ 66.7)

            // Facing -X (local +Z rotated to -X): head reaches 110 u toward the frustum => IN.
            Assert.That(GameStateView.InPaddedFrustum(planes, root, Quaternion.Euler(0f, -90f, 0f), Vector3.one, evrae), Is.True,
                "long monster facing toward the view edge is posed before its head enters view");
            // Facing +X (local +Z rotated away from view): tail only reaches 37.9 u + 20 u turn pad = 57.9 u < 83.3 u => OUT.
            Assert.That(GameStateView.InPaddedFrustum(planes, root, Quaternion.Euler(0f, 90f, 0f), Vector3.one, evrae), Is.False,
                "long monster facing away whose tail is still far outside stays culled");

            // Scaled model (Valefor s001: bind size 15 x 12.8 x 7.3, drawn at RootScale = 4 => 60 x 51.2 x 29.2).
            // At z = 140, x = 122 is outside the old 35 u fallback box's angled frustum reach (corner at z = 175 has edge x ≈ 83.4 < 87).
            var valefor = new Bounds(new Vector3(0f, 1.45f, 2.15f), new Vector3(15.04f, 12.8f, 7.32f));
            var nearEdge = new Vector3(122f, 0f, 140f);
            Assert.That(GameStateView.InPaddedFrustum(planes, nearEdge), Is.False,
                "root lies outside the old 35u fallback box");
            Assert.That(GameStateView.InPaddedFrustum(planes, nearEdge, Quaternion.identity, Vector3.one, valefor), Is.False,
                "unscaled 15u body outside the 35u fallback box stays culled");
            Assert.That(GameStateView.InPaddedFrustum(planes, nearEdge, Quaternion.identity, new Vector3(4f, 4f, 4f), valefor), Is.True,
                "same body scaled 4x by Actor.World counts as in");
        }

        [Test]
        public void RegisteredModelBoundsDriveSizeAwareFrustumTestWithFallback()
        {
            var planes = Frustum16x9();
            var largeBounds = new Bounds(new Vector3(0f, 37.5f, -2.5f), new Vector3(220f, 113f, 59f));
            var smallBounds = new Bounds(new Vector3(0f, 9f, 0.15f), new Vector3(14f, 18.2f, 4.9f));
            GameStateView.RegisterModelBounds("m153", largeBounds);
            GameStateView.RegisterModelBounds("c001", smallBounds);

            // World matrix with normal 0.001 model scale (RootScale = 1) at x = 155, z = 140.
            float[] world = { 0.001f, 0f, 0f, 0f, 0f, 0.001f, 0f, 0f, 0f, 0f, 0.001f, 0f, -155f, 0f, 140f, 1f };
            var root = new Transform3D(Basis.Identity, new Vector3(155f, 0f, 140f));

            var largeActor = new Actor { Model = "m153", World = world };
            var smallActor = new Actor { Model = "c001", World = world };
            var unknownActor = new Actor { Model = "m998_unloaded", World = world };

            Assert.That(GameStateView.InPaddedFrustum(planes, largeActor, in root), Is.True, "registered large model counts as in");
            Assert.That(GameStateView.InPaddedFrustum(planes, smallActor, in root), Is.False, "registered small model stays out");
            Assert.That(GameStateView.InPaddedFrustum(planes, unknownActor, in root), Is.False, "unloaded model falls back to 35u box");

            // End-to-end through GameStateView.Actors() under a wider-than-game 21:9 viewport:
            // Camera at origin looking along +Z (30° vFOV, game 16:9). At z = 140, 21:9 right edge is x ≈ 87.5.
            // Place two game-frustum-culled (Hidden=0x08) actors at x = 165, z = 140 (~77.5 u outside 21:9 edge):
            // m153 (half-width 110 + 20 = 130 > 77.5) must be Shown; c001 (half-width 7 + 20 = 27 < 77.5) stays hidden.
            var savedVp = Viewport.Current;
            try
            {
                Viewport.Update(21f / 9f, false);
                var snap = new Snapshot { Update = 1 };
                snap.Camera = new FFXU.Api.Camera
                {
                    Valid = true,
                    FovY = 30f * Mathf.Deg2Rad,
                    Far = 65536f,
                    Aspect = 16f / 9f,
                    // Identity camera at origin looking along +Z in Unity space (GameStateView.CameraTransform).
                    World = new float[] { 0f, 1f, 0f, -1f, 0f, 0f, -1f, 0f, 0f, 0f, 0f, 0f },
                };
                // FieldPoint maps (-p.x, -p.y, p.z) through Gd.Space.Point (negates x) => (p.x, -p.y, p.z) => root.Origin.x = +165.
                float[] farSideWorld = { 0.001f, 0f, 0f, 0f, 0f, 0.001f, 0f, 0f, 0f, 0f, 0.001f, 0f, 165f, 0f, 140f, 1f };
                var big = new Actor
                {
                    Slot = 1, Id = 0x2001, Kind = 2, Model = "m153", Drawn = false, Hidden = GameStateView.FrustumHideBit,
                    Alpha = 1f, Flags = GameStateView.CullApplies, World = farSideWorld,
                    Bones = new List<Bone> { new Bone() },
                };
                var small = new Actor
                {
                    Slot = 2, Id = 0x2002, Kind = 2, Model = "c001", Drawn = false, Hidden = GameStateView.FrustumHideBit,
                    Alpha = 1f, Flags = GameStateView.CullApplies, World = farSideWorld,
                    Bones = new List<Bone> { new Bone() },
                };
                snap.Actors.Add(big);
                snap.Actors.Add(small);

                var view = new GameStateView { FrameOverride = 42 };
                view.SetStateForTest(null, snap, alpha: 1f, decoded: 1);
                var frames = view.Actors();
                Assert.That(frames.Count, Is.EqualTo(2));
                Assert.That(frames[0].Shown, Is.True, "Actors() shows large culled body whose extent reaches into the frustum");
                Assert.That(frames[1].Shown, Is.False, "Actors() keeps small culled body at the same far root hidden");
            }
            finally
            {
                Viewport.Update(savedVp.WindowAspect > 0.1f ? savedVp.WindowAspect : 16f / 9f, false);
            }
        }

        [Test]
        public void ComputeActorLocalBoundsCombinesPartsAndAppliesFlipXY()
        {
            var root = new GameObject("chr_test_bounds");
            var rigidChild = new GameObject("rigid_tail");
            var skinnedChild = new GameObject("skinned_body");
            var rigidMesh = new Mesh();
            var skinnedMesh = new Mesh();
            try
            {
                rigidChild.transform.SetParent(root.transform, false);
                rigidChild.transform.localPosition = new Vector3(0f, 0f, 80f);
                skinnedChild.transform.SetParent(root.transform, false);

                // Mesh bounds in glTFast space (-Y is up): rigid box [-5..5, -10..0, -10..20] shifted +80 in Z => Z in [70..100].
                rigidMesh.vertices = new[] { new Vector3(-5f, -10f, -10f), new Vector3(5f, 0f, 20f) };
                rigidMesh.RecalculateBounds();
                var mr = rigidChild.AddComponent<MeshRenderer>();
                rigidChild.AddComponent<MeshFilter>().sharedMesh = rigidMesh;

                // Skinned body [-10..10, -40..0, -20..10] in bind space.
                skinnedMesh.vertices = new[] { new Vector3(-10f, -40f, -20f), new Vector3(10f, 0f, 10f) };
                skinnedMesh.RecalculateBounds();
                var smr = skinnedChild.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = skinnedMesh;

                var inst = new ClassicLibrary.Instance(root);
                inst.Parts.Add(new ClassicLibrary.Part(mr, rigidMesh, default, 0, 0));
                inst.Parts.Add(new ClassicLibrary.Part(smr, skinnedMesh, default, 1, 1));

                Assert.That(ClassicLibrary.TryComputeActorLocalBounds(inst, out var bounds), Is.True);
                // Combined in instance space: X [-10..10], Y [-40..0], Z [-20..100].
                // After FlipXY Euler(0, 0, 180): X [-10..10], Y [0..40] (center +20), Z [-20..100] (center +40).
                Assert.That(bounds.min.x, Is.EqualTo(-10f).Within(1e-3f));
                Assert.That(bounds.max.x, Is.EqualTo(10f).Within(1e-3f));
                Assert.That(bounds.min.y, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(bounds.max.y, Is.EqualTo(40f).Within(1e-3f));
                Assert.That(bounds.min.z, Is.EqualTo(-20f).Within(1e-3f));
                Assert.That(bounds.max.z, Is.EqualTo(100f).Within(1e-3f));
            }
            finally
            {
                Object.DestroyImmediate(rigidMesh);
                Object.DestroyImmediate(skinnedMesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PaddedActorBoundsIsNeverSmallerThanFallbackBox()
        {
            var origin = new Vector3(10f, -5f, 40f);
            var fallback = GameStateView.FallbackActorBounds(origin);
            var cases = new (Bounds Local, Quaternion Rot, Vector3 Scale, string Label)[]
            {
                (new Bounds(Vector3.zero, new Vector3(1f, 1f, 1f)), Quaternion.identity, Vector3.one, "tiny prop"),
                (new Bounds(new Vector3(0f, 9f, 0.15f), new Vector3(14f, 18.2f, 4.9f)), Quaternion.Euler(0f, 37f, 0f), Vector3.one, "humanoid c001"),
                (new Bounds(new Vector3(0f, 0f, 60f), new Vector3(10f, 10f, 80f)), Quaternion.Euler(0f, 90f, 0f), Vector3.one, "offset one-sided body"),
                (new Bounds(Vector3.zero, new Vector3(2f, 2f, 2f)), Quaternion.Euler(15f, 45f, 0f), new Vector3(0.5f, 0.5f, 0.5f), "shrunk prop"),
            };
            foreach (var c in cases)
            {
                var padded = GameStateView.PaddedActorBounds(origin, c.Rot, c.Scale, c.Local);
                Assert.That(padded.min.x, Is.LessThanOrEqualTo(fallback.min.x + 1e-4f), c.Label + " min.x");
                Assert.That(padded.min.y, Is.LessThanOrEqualTo(fallback.min.y + 1e-4f), c.Label + " min.y");
                Assert.That(padded.min.z, Is.LessThanOrEqualTo(fallback.min.z + 1e-4f), c.Label + " min.z");
                Assert.That(padded.max.x, Is.GreaterThanOrEqualTo(fallback.max.x - 1e-4f), c.Label + " max.x");
                Assert.That(padded.max.y, Is.GreaterThanOrEqualTo(fallback.max.y - 1e-4f), c.Label + " max.y");
                Assert.That(padded.max.z, Is.GreaterThanOrEqualTo(fallback.max.z - 1e-4f), c.Label + " max.z");
            }

            // A humanoid positioned 32 u outside the right frustum edge (inside the old 35 u box, outside 7 + 20 = 27 u)
            // must still count as in so nothing drawn before B231 is culled now.
            var planes = Frustum16x9();
            var nearOldEdge = new Vector3(98f, 0f, 140f); // right edge at z = 140 is x ≈ 66.7 => ~31.3 u outside
            var smallBounds = new Bounds(new Vector3(0f, 9f, 0.15f), new Vector3(14f, 18.2f, 4.9f));
            Assert.That(GameStateView.InPaddedFrustum(planes, nearOldEdge), Is.True, "old 35u box includes root 31.3 u outside");
            Assert.That(GameStateView.InPaddedFrustum(planes, nearOldEdge, Quaternion.identity, Vector3.one, smallBounds), Is.True,
                "size-aware box for humanoid must not cull what the old 35u box drew");
        }

        [Test]
        public void ModelBoundsUnregisterAndClearFallBackToDefaultBox()
        {
            var largeBounds = new Bounds(new Vector3(0f, 37.5f, -2.5f), new Vector3(220f, 113f, 59f));
            GameStateView.RegisterModelBounds("m153", largeBounds);
            Assert.That(GameStateView.TryGetModelBounds("m153", out _), Is.True);

            var savedVp = Viewport.Current;
            try
            {
                Viewport.Update(21f / 9f, false);
                var snap = new Snapshot { Update = 1 };
                snap.Camera = new FFXU.Api.Camera
                {
                    Valid = true, FovY = 30f * Mathf.Deg2Rad, Far = 65536f, Aspect = 16f / 9f,
                    World = new float[] { 0f, 1f, 0f, -1f, 0f, 0f, -1f, 0f, 0f, 0f, 0f, 0f },
                };
                float[] farSideWorld = { 0.001f, 0f, 0f, 0f, 0f, 0.001f, 0f, 0f, 0f, 0f, 0.001f, 0f, 165f, 0f, 140f, 1f };
                snap.Actors.Add(new Actor
                {
                    Slot = 1, Id = 0x2001, Kind = 2, Model = "m153", Drawn = false, Hidden = GameStateView.FrustumHideBit,
                    Alpha = 1f, Flags = GameStateView.CullApplies, World = farSideWorld,
                    Bones = new List<Bone> { new Bone() },
                });

                var view = new GameStateView { FrameOverride = 10 };
                view.SetStateForTest(null, snap, alpha: 1f, decoded: 1);
                Assert.That(view.Actors()[0].Shown, Is.True, "registered large model is shown");

                // Unregistering the unloaded model bumps the version so Actors() immediately falls back to the 35 u box.
                GameStateView.UnregisterModelBounds("m153");
                Assert.That(GameStateView.TryGetModelBounds("m153", out _), Is.False);
                view.FrameOverride = 11;
                Assert.That(view.Actors()[0].Shown, Is.False, "unregistered model falls back to 35 u box on next frame");

                // Re-registering and clearing drops every entry.
                GameStateView.RegisterModelBounds("m153", largeBounds);
                view.FrameOverride = 12;
                Assert.That(view.Actors()[0].Shown, Is.True);
                GameStateView.ClearModelBounds();
                Assert.That(GameStateView.TryGetModelBounds("m153", out _), Is.False);
                view.FrameOverride = 13;
                Assert.That(view.Actors()[0].Shown, Is.False, "ClearModelBounds falls back to 35 u box");
            }
            finally
            {
                Viewport.Update(savedVp.WindowAspect > 0.1f ? savedVp.WindowAspect : 16f / 9f, false);
            }
        }

        // ---- the rule of --selftest-camera-cutscene (B221; the p95 and the unlike note came with B237's review) ----

        private static string Rule(double ownMean, double ownP95, int ownFrames, double gameMean, double gameP95, int gameFrames, out bool pass) =>
            CameraCutsceneSelfTest.Rule(ownMean, ownP95, ownFrames, gameMean, gameP95, gameFrames, 1.0, out pass);

        [Test]
        public void TheRulePassesACameraWithinTheLimitOnAverageAndAtP95()
        {
            string line = Rule(5.75, 10.25, 1000, 5.5, 9.5, 1200, out bool pass);
            Assert.That(pass, Is.True);
            Assert.That(line, Is.EqualTo("+0.25 ms (limit 1.00) within; p95 10.25 vs 9.50 (+0.75 ms, limit 1.00: within)"));

            // at the limit exactly is within
            line = Rule(6.5, 10.5, 1000, 5.5, 9.5, 1200, out pass);
            Assert.That(pass, Is.True);
            Assert.That(line, Is.EqualTo("+1.00 ms (limit 1.00) within; p95 10.50 vs 9.50 (+1.00 ms, limit 1.00: within)"));

            // a cheaper camera passes: the rule is one-sided (with Math.Abs it failed Free for costing less)
            line = Rule(4.03, 4.92, 5396, 5.30, 8.72, 5200, out pass);
            Assert.That(pass, Is.True);
            Assert.That(line, Is.EqualTo("-1.27 ms (limit 1.00) within; p95 4.92 vs 8.72 (-3.80 ms, limit 1.00: within)"));
        }

        [Test]
        public void TheRuleFailsACameraOverTheLimitOnAverageOrAtP95()
        {
            // fine on average, 1.25 ms worse on the slow frames: before the review this passed (the p95 was only logged)
            string line = Rule(5.75, 10.75, 1000, 5.5, 9.5, 1200, out bool pass);
            Assert.That(pass, Is.False);
            Assert.That(line, Is.EqualTo("+0.25 ms (limit 1.00) within; p95 10.75 vs 9.50 (+1.25 ms, limit 1.00: OVER)"));

            // cheaper on average and over at p95
            line = Rule(4.0, 10.75, 1000, 5.5, 9.5, 1200, out pass);
            Assert.That(pass, Is.False);
            Assert.That(line, Is.EqualTo("-1.50 ms (limit 1.00) within; p95 10.75 vs 9.50 (+1.25 ms, limit 1.00: OVER)"));

            // over on average, fine at p95
            line = Rule(6.75, 9.0, 1000, 5.5, 9.5, 1200, out pass);
            Assert.That(pass, Is.False);
            Assert.That(line, Is.EqualTo("+1.25 ms (limit 1.00) OVER; p95 9.00 vs 9.50 (-0.50 ms, limit 1.00: within)"));
        }

        [Test]
        public void TheRuleJudgesTheP95OnlyWith200SceneFramesOnBothSides()
        {
            // 120 own frames: the p95 would be over, but it is not judged; the mean is
            string line = Rule(5.75, 10.75, 120, 5.5, 9.5, 1300, out bool pass);
            Assert.That(pass, Is.True);
            Assert.That(line, Is.EqualTo("+0.25 ms (limit 1.00) within; p95 10.75 vs 9.50 (+1.25 ms, not checked: 120 and 1300 scene frames, under 200)"));

            // 199 Game frames: still not judged; 200 and 200: judged
            Assert.That(Rule(5.75, 10.75, 1300, 5.5, 9.5, 199, out pass), Does.EndWith("not checked: 1300 and 199 scene frames, under 200)"));
            Assert.That(pass, Is.True);
            Assert.That(Rule(5.75, 10.75, 200, 5.5, 9.5, 200, out pass), Does.EndWith("limit 1.00: OVER)"));
            Assert.That(pass, Is.False);

            // too few frames for the p95 does not hide a mean over the limit
            Assert.That(Rule(6.75, 9.0, 120, 5.5, 9.5, 1300, out pass), Does.StartWith("+1.25 ms (limit 1.00) OVER;"));
            Assert.That(pass, Is.False);
        }

        [Test]
        public void TalkAllEndsARoundOnlyOnceItWalkedToSomeone()
        {
            // The lane's hall2-third log: after two talks the room offered nobody for a moment; that moment spent round 2,
            // the walks after it were logged "round 3", and a run without --camera-cutscene-until-movie ended right there.
            Assert.That(CameraCutsceneSelfTest.NoTarget(talkedThisRound: true, round: 1, talkedEver: true, controlForGood: false),
                Is.EqualTo(CameraCutsceneSelfTest.TalkStep.NextRound));
            Assert.That(CameraCutsceneSelfTest.NoTarget(true, 2, true, false), Is.EqualTo(CameraCutsceneSelfTest.TalkStep.Finished));
            // a round that has walked to nobody waits, unless the control is back for good or nobody was ever walked to
            Assert.That(CameraCutsceneSelfTest.NoTarget(false, 1, true, false), Is.EqualTo(CameraCutsceneSelfTest.TalkStep.Wait));
            Assert.That(CameraCutsceneSelfTest.NoTarget(false, 2, true, false), Is.EqualTo(CameraCutsceneSelfTest.TalkStep.Wait));
            Assert.That(CameraCutsceneSelfTest.NoTarget(false, 1, true, true), Is.EqualTo(CameraCutsceneSelfTest.TalkStep.Finished));
            Assert.That(CameraCutsceneSelfTest.NoTarget(false, 2, true, true), Is.EqualTo(CameraCutsceneSelfTest.TalkStep.Finished));
            Assert.That(CameraCutsceneSelfTest.NoTarget(false, 1, false, false), Is.EqualTo(CameraCutsceneSelfTest.TalkStep.Finished));
        }

        [Test]
        public void TalkAllWalksToPeopleAndSkipsTheRoomsThings()
        {
            // Besaid beach on developer save 7 (the review's run): the nearest talk target is the save sphere, worker 18,
            // an object of kind 5; its Confirm opened the sphere's menu, which never gave the control back.
            Assert.That(CameraCutsceneSelfTest.ObjectKind, Is.EqualTo(5));
            Assert.That(CameraCutsceneSelfTest.TalksTo(CameraCutsceneSelfTest.ObjectKind), Is.False);
            // a party model (0), a person (2), what a character holds (4), and a target the game shows no actor for (-1)
            Assert.That(CameraCutsceneSelfTest.TalksTo(0), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalksTo(2), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalksTo(4), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalksTo(-1), Is.True);
        }

        [Test]
        public void TalkAllTapsNoConfirmWhileThePlayerHasTheControl()
        {
            // The lane's hall2 run: each moment of control opened with the self-test's Confirm at the camera switch, which
            // began the one-line talk of the character beside the player again and cut the walk to the next one short.
            Assert.That(CameraCutsceneSelfTest.TalkAllTaps(talkAll: true, playerHasControl: true), Is.False);
            // the game's scenes go on by Confirm as before
            Assert.That(CameraCutsceneSelfTest.TalkAllTaps(true, false), Is.True);
            // a run without talk-all taps as it always did, whoever has the control
            Assert.That(CameraCutsceneSelfTest.TalkAllTaps(false, true), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkAllTaps(false, false), Is.True);
        }

        [Test]
        public void ATalkIsCountedOnlyWhenTheWalkArrived()
        {
            // The Great Hall from the owner's Q-68 save (lane B239's run): two walks to c005 were counted as talks and
            // tapped Confirm at the stand, which began the one-line talk of the character beside the player instead.
            // The first walk ended at once, 79 units from c005; the second ran out of its 15 s, 36 units short.
            Assert.That(CameraCutsceneSelfTest.TalkCounts(walkerConfirmed: false, stickInRange: false), Is.False);
            // the walker reached the character, turned to it and pressed Confirm: a talk
            Assert.That(CameraCutsceneSelfTest.TalkCounts(true, false), Is.True);
            // the stick walk brought the leader where the game's talk check picks the character: a talk
            Assert.That(CameraCutsceneSelfTest.TalkCounts(false, true), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkCounts(true, true), Is.True);
        }

        [Test]
        public void TalkAllTakesTheFarthestCharacterFirstAndTriesAFailedWalkFromElsewhere()
        {
            // The Great Hall's six people as lane B240's run places them (w1 to w6: c002, c005, c006, c004, c007, c003);
            // c006 is Auron, whom the game keeps the leader 8.5 units off.
            static TalkTargetInfo Person(ushort worker, float x, float z) =>
                new TalkTargetInfo { WorkerId = worker, WorkerType = 1, ActorSlot = worker, PosX = x, PosZ = z };
            var people = new List<TalkTargetInfo>
            {
                Person(1, 40, -35), Person(2, -49, -61), Person(3, -12, -55), Person(4, 44, -48), Person(5, 8, -24), Person(6, 19, -120),
            };
            var failed = new Dictionary<int, Vector3>();
            var talked = new HashSet<int>();
            Vector3 me = new Vector3(-29, 0, -38); // the save's place
            int Pick(System.Func<int, bool> clear = null!) => CameraCutsceneSelfTest.NextTalkTarget(people.Count, i => people[i], _ => 2,
                talked, failed, me, clear ?? (_ => true), new HashSet<int>(), (s, u) => false, _ => Vector3.zero);
            int Worker(int index) => people[index].WorkerId;

            // nearest first took c006, 20 units off, and c005's walk from beside him never arrived; farthest first crosses
            // the hall to c003 by the door and works back over it: c007, c005, then c004, c006 and c002
            Assert.That(Worker(Pick()), Is.EqualTo(6));
            talked.Add(6);
            me = new Vector3(9, 0, -115);
            Assert.That(Worker(Pick()), Is.EqualTo(5));
            talked.Add(5);
            me = new Vector3(13, 0, -26);
            Assert.That(Worker(Pick()), Is.EqualTo(2));
            talked.Add(2);
            me = new Vector3(-45, 0, -55);
            Assert.That(Worker(Pick()), Is.EqualTo(4));
            talked.Add(4);
            me = new Vector3(34, 0, -42);
            Assert.That(Worker(Pick()), Is.EqualTo(3));
            talked.Add(3);
            Assert.That(Worker(Pick()), Is.EqualTo(1));
            talked.Add(1);
            Assert.That(Pick(), Is.EqualTo(-1), "everybody talked to");

            // beside c005 the paths east run by Auron: they are left for later and Auron himself is walked to; with nobody
            // clear left, the farthest is tried once
            talked = new HashSet<int> { 6, 5, 2 };
            me = new Vector3(-45, 0, -55);
            bool EastRunsByAuron(int i) => people[i].WorkerId != 4 && people[i].WorkerId != 1;
            Assert.That(Worker(Pick(EastRunsByAuron)), Is.EqualTo(3));
            talked.Add(3);
            Assert.That(Worker(Pick(EastRunsByAuron)), Is.EqualTo(4));

            // that walk ended short at (-14, -62): c004 is left alone within 15 units of the place, and with the leader
            // further off it is walked to first, over a clear path only
            talked = new HashSet<int> { 3, 5, 6 };
            failed[4] = new Vector3(-14, 0, -62);
            me = new Vector3(-9, 0, -64);
            Assert.That(Worker(Pick(_ => false)), Is.EqualTo(1), "5 units from the walk's end: c002 is the farthest of the rest");
            me = new Vector3(9, 0, -115);
            Assert.That(Worker(Pick(_ => false)), Is.EqualTo(1), "far off, but no clear path: still left alone");
            Assert.That(Worker(Pick(i => people[i].WorkerId == 4)), Is.EqualTo(4), "a clear path: tried first");
            me = new Vector3(-14, 0, -47); // 15 units from the walk's end, to the unit
            Assert.That(Worker(Pick(i => people[i].WorkerId == 4)), Is.EqualTo(1));
            me = new Vector3(-14, 0, -46.9f);
            Assert.That(Worker(Pick(i => people[i].WorkerId == 4)), Is.EqualTo(4));
            Assert.That(CameraCutsceneSelfTest.RetryFromElsewhere, Is.EqualTo(15f));

            // the room's things and the game's triggers are never taken, talked or not
            var things = new List<TalkTargetInfo>
            {
                new TalkTargetInfo { WorkerId = 18, WorkerType = 1, ActorSlot = 18, PosX = 0, PosZ = 0 },
                new TalkTargetInfo { WorkerId = 19, WorkerType = 2, ActorSlot = -1, PosX = 1, PosZ = 1 },
                Person(7, 1, 1),
            };
            int ThingKind(int slot) => slot == 18 ? CameraCutsceneSelfTest.ObjectKind : 2;
            Vector3 far = new Vector3(50, 0, 50);
            Assert.That(CameraCutsceneSelfTest.NextTalkTarget(things.Count, i => things[i], ThingKind, new HashSet<int>(), failed,
                far, _ => true, new HashSet<int>(), (s, u) => false, _ => Vector3.zero), Is.EqualTo(2), "only the person is taken");
            Assert.That(CameraCutsceneSelfTest.NextTalkTarget(things.Count, i => things[i], ThingKind, new HashSet<int> { 7 }, failed,
                far, _ => true, new HashSet<int>(), (s, u) => false, _ => Vector3.zero), Is.EqualTo(-1));
            // nobody offered at all
            Assert.That(CameraCutsceneSelfTest.NextTalkTarget(0, i => things[i], ThingKind, talked, failed, me, _ => true,
                new HashSet<int>(), (s, u) => false, _ => Vector3.zero), Is.EqualTo(-1));
        }

        [Test]
        public void TalkAllGoesToATalkedCharacterBesideWhomThePathIsClear()
        {
            // The Great Hall's six people as lane B240's runs place them (w1 to w6: c002, c005, c006, c004, c007, c003),
            // all with the hall's reach of 13 and a height band about the leader's own height.
            static TalkTargetInfo Person(ushort worker, float x, float z) => new TalkTargetInfo
                { WorkerId = worker, WorkerType = 1, ActorSlot = worker, PosX = x, PosZ = z, Reach = 13, HeightBand = 2 };
            var people = new List<TalkTargetInfo>
            {
                Person(1, 40, -35), Person(2, -49, -61), Person(3, -12, -55), Person(4, 44, -48), Person(5, 8, -24), Person(6, 19, -120),
            };
            Vector3 me = new Vector3(34, 0, -40); // where the leader stood after the talk with c002

            // 10.6 units from c004: in its talk range, so the walker only turns and confirms and no path of c004's can be
            // unclear. Before, the path to c004 was judged by its last corner, within the avoid radius of c002 beside it.
            Assert.That(CameraCutsceneSelfTest.InTalkRange(people[3], me), Is.True, "c004");
            Assert.That(CameraCutsceneSelfTest.InTalkRange(people[1], me), Is.False, "c005 is 83 units off");

            // after c004 only c005 is un-talked, and its path from here passes a corner by Auron: not clear. c003 by the
            // door was talked to before and has a clear path to c005 from beside it, so the leader is walked to c003
            // again, and on to c005 from there.
            var talked = new HashSet<int> { 1, 3, 4, 5, 6 };
            var stones = new HashSet<int>();
            var failed = new Dictionary<int, Vector3>();
            bool OnlyC005IsUnclear(int i) => people[i].WorkerId != 2;
            bool OnlyC003LeadsToC005(int s, int u) => people[s].WorkerId == 6 && people[u].WorkerId == 2;
            int Pick(System.Func<int, bool> clear, System.Func<int, int, bool> leads) => CameraCutsceneSelfTest.NextTalkTarget(
                people.Count, i => people[i], _ => 2, talked, failed, me, clear, stones, leads, _ => Vector3.zero);
            int Worker(int index) => index < 0 ? -1 : people[index].WorkerId;

            Assert.That(Worker(Pick(OnlyC005IsUnclear, OnlyC003LeadsToC005)), Is.EqualTo(6), "c003 again");
            stones.Add(6);
            Assert.That(Worker(Pick(OnlyC005IsUnclear, OnlyC003LeadsToC005)), Is.EqualTo(2), "gone to once: c005 is tried all the same");
            stones.Clear();

            // no character talked to before leads there: c005 is tried once
            Assert.That(Worker(Pick(OnlyC005IsUnclear, (s, u) => false)), Is.EqualTo(2));
            // the way to that character is not clear itself: not taken
            Assert.That(Worker(Pick(i => people[i].WorkerId != 2 && people[i].WorkerId != 6, OnlyC003LeadsToC005)), Is.EqualTo(2));
            // an un-talked character with a clear path comes first: no way around is made
            talked = new HashSet<int> { 1, 3, 5, 6 };
            Assert.That(Worker(Pick(OnlyC005IsUnclear, OnlyC003LeadsToC005)), Is.EqualTo(4), "c004 is clear and un-talked");
            // c005, c006 and c004 un-talked, their paths all unclear, c002, c007 and c003 talked to: of the characters
            // talked to before, the one leading to the farther un-talked is taken (c007 leads to c004, c003 to c005)
            talked = new HashSet<int> { 1, 5, 6 };
            bool StonesAreClear(int i) => talked.Contains(people[i].WorkerId);
            Assert.That(Worker(Pick(StonesAreClear, (s, u) => people[s].WorkerId == 5 && people[u].WorkerId == 4
                || people[s].WorkerId == 6 && people[u].WorkerId == 2)), Is.EqualTo(6));
            // all leading to one, the nearest is taken; c002 by the leader, else c007 before c003
            Assert.That(Worker(Pick(StonesAreClear, (s, u) => people[u].WorkerId == 4)), Is.EqualTo(1));
            Assert.That(Worker(Pick(StonesAreClear, (s, u) => people[u].WorkerId == 4 && people[s].WorkerId != 1)), Is.EqualTo(5));
            // a room's thing is never gone to again as a way, though talked to and the nearest
            talked = new HashSet<int> { 5, 6, 9 };
            people.Add(new TalkTargetInfo { WorkerId = 9, WorkerType = 1, ActorSlot = 9, PosX = 30, PosZ = -45, Reach = 13, HeightBand = 2 });
            int Kind(int slot) => slot == 9 ? CameraCutsceneSelfTest.ObjectKind : 2;
            Assert.That(CameraCutsceneSelfTest.NextTalkTarget(people.Count, i => people[i], Kind, talked, failed, me, StonesAreClear,
                new HashSet<int>(), (s, u) => people[u].WorkerId == 4, _ => Vector3.zero), Is.EqualTo(4), "c007, not the thing 6 units off");
        }

        [Test]
        public void TheWalkToATalkedCharacterEndsWhereItsPathFirstReachesTheTalkRange()
        {
            // lane B240: the walker stops where its path first enters a character's talk range (reach 13 here) and only
            // turns; the approach point it is given, 55 per cent of the reach, is never reached. The place the next path
            // is judged from is that first point.
            static TalkTargetInfo Person(ushort worker, float x, float z) => new TalkTargetInfo
                { WorkerId = worker, WorkerType = 1, ActorSlot = worker, PosX = x, PosZ = z, Reach = 13, HeightBand = 2 };
            Vector3 me = new Vector3(0, 0, 0);
            var path = new List<Vector3> { new Vector3(10, 0, 0) };
            Assert.That(CameraCutsceneSelfTest.StandingAlong(Person(1, 5, 0), me, path), Is.EqualTo(me),
                "in range already: the leader turns where he stands");

            TalkTargetInfo ahead = Person(2, 20, 0);
            Vector3 at = CameraCutsceneSelfTest.StandingAlong(ahead, me, path);
            Assert.That(at.x, Is.GreaterThan(7f).And.LessThanOrEqualTo(7.25f), "13 units from the character is where its range starts");
            Assert.That(CameraCutsceneSelfTest.InTalkRange(ahead, at), Is.True);
            Assert.That(CameraCutsceneSelfTest.InTalkRange(ahead, new Vector3(7f, 0, 0)), Is.False, "13 units off is outside");

            // counted along the path, round its corner
            TalkTargetInfo round = Person(3, 18, 10);
            at = CameraCutsceneSelfTest.StandingAlong(round, me, new List<Vector3> { new Vector3(0, 0, 10), new Vector3(10, 0, 10) });
            Assert.That(at.x, Is.GreaterThan(5f).And.LessThanOrEqualTo(5.25f));
            Assert.That(at.z, Is.EqualTo(10f));
            // never in range: where the path ends; no path: where the leader stands
            TalkTargetInfo far = Person(4, 100, 0);
            Assert.That(CameraCutsceneSelfTest.StandingAlong(far, me, path), Is.EqualTo(new Vector3(10, 0, 0)));
            Assert.That(CameraCutsceneSelfTest.StandingAlong(far, me, new List<Vector3>()), Is.EqualTo(me));
        }

        [Test]
        public void ACharacterWhoseWalkFailedNeverLeavesTheLeaderStanding()
        {
            // lane B240: c005's walk can end where the leader stands, with no clear path from there. Before, such a
            // character was left out of every choice: nobody talked to before was walked to for its sake, and once the
            // rest was talked to, talk-all picked nobody and stood still until its time was up.
            static TalkTargetInfo Person(ushort worker, float x, float z) => new TalkTargetInfo
                { WorkerId = worker, WorkerType = 1, ActorSlot = worker, PosX = x, PosZ = z, Reach = 13, HeightBand = 2 };
            var people = new List<TalkTargetInfo>
            {
                Person(1, 40, -35), Person(2, -49, -61), Person(3, -12, -55), Person(6, 19, -120), Person(4, 44, -48),
            };
            Vector3 failedAt = new Vector3(-9, 0, -64); // the Great Hall: the walker went round Auron's circle
            var failed = new Dictionary<int, Vector3> { [2] = failedAt };
            Vector3 me = failedAt;
            var talked = new HashSet<int> { 1, 3, 4, 6 };
            var stones = new HashSet<int>();
            Vector3 beside = new Vector3(16, 0, -110); // where a walk to c003 by the door ends
            // c002 ends 55 units from the failed place; c006 wherever `beside` says; c006 and c003 near it otherwise
            Vector3 Stand(int i) => people[i].WorkerId == 1 ? new Vector3(30, 0, -36) : beside;
            int Pick(System.Func<int, bool> clear, System.Func<int, int, bool> leads) => CameraCutsceneSelfTest.NextTalkTarget(
                people.Count, i => people[i], _ => 2, talked, failed, me, clear, stones, leads, Stand);
            int Worker(int index) => index < 0 ? -1 : people[index].WorkerId;

            // where the walk ended, and no path is clear: walked to again all the same rather than nobody
            Assert.That(Worker(Pick(_ => false, (s, u) => false)), Is.EqualTo(2));
            // a character talked to before that leads to a clear path from beside it is gone to first
            Assert.That(Worker(Pick(i => people[i].WorkerId == 6, (s, u) => people[s].WorkerId == 6 && people[u].WorkerId == 2)),
                Is.EqualTo(6));
            Assert.That(CameraCutsceneSelfTest.PickWhy, Is.EqualTo("leads"));
            // not when the leader would stand by the place the walk failed: that path would end the same way
            beside = new Vector3(-5, 0, -60);
            Assert.That(Worker(Pick(i => people[i].WorkerId == 6, (s, u) => true)), Is.EqualTo(2));
            // nobody leads there: a character talked to before brings the leader away from that place, the nearest that
            // stands him clear of it (c003, the nearest of all, and c006 would stand him too near still)
            Assert.That(Worker(Pick(i => talked.Contains(people[i].WorkerId), (s, u) => false)), Is.EqualTo(1));
            Assert.That(CameraCutsceneSelfTest.PickWhy, Is.EqualTo("away"));
            // each once since the last talk: then the character is walked to again all the same
            stones.Add(1);
            Assert.That(Worker(Pick(i => talked.Contains(people[i].WorkerId), (s, u) => false)), Is.EqualTo(2));
            // further off than 15 units from that place, its path still not clear: one that never failed goes first, then it
            me = new Vector3(20, 0, -110);
            talked = new HashSet<int> { 1, 3, 6 };
            Assert.That(Worker(Pick(_ => false, (s, u) => false)), Is.EqualTo(4), "c004 never failed");
            Assert.That(CameraCutsceneSelfTest.PickWhy, Is.EqualTo(""));
            talked.Add(4);
            Assert.That(Worker(Pick(_ => false, (s, u) => false)), Is.EqualTo(2));
            // everybody talked to: nobody, whatever was failed before
            talked.Add(2);
            Assert.That(CameraCutsceneSelfTest.NextTalkTarget(people.Count, i => people[i], _ => 2, talked, failed, me, _ => true,
                stones, (s, u) => true, Stand), Is.EqualTo(-1));
        }

        [Test]
        public void AShortWalkTheWalkerEndedItselfIsAFailure()
        {
            // a walk that went on for a second is a failure of its character's, whatever ended it
            Assert.That(CameraCutsceneSelfTest.TalkFailed(15, true, WalkCancelReason.Stuck), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(1.2, true, WalkCancelReason.ControlLost), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(2, false, WalkCancelReason.None), Is.True, "a stick walk");
            // the Great Hall's three frames of control (lane B240's run): the walker stopped at once, and so does one a
            // key, a menu or the room ends: not a failure, the character is walked to again
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.2, true, WalkCancelReason.ControlLost), Is.False);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.3, true, WalkCancelReason.MenuOpened), Is.False);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.3, true, WalkCancelReason.KeyInput), Is.False);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.3, true, WalkCancelReason.RoomChanged), Is.False);
            // ended by the walker itself in under a second: refused, arrived short, stuck. From the same place it would
            // end the same way, so the character is left alone
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.1, true, WalkCancelReason.TalkRefused), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.5, true, WalkCancelReason.Arrived), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.8, true, WalkCancelReason.Stuck), Is.True);
            // a stick walk under a second that did not arrive is one too (lane B244): before it was none, and the next
            // window made it again from the same place until the run's time was up
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.5, false, WalkCancelReason.None), Is.True, "a stick walk under a second");
            Assert.That(CameraCutsceneSelfTest.TalkFailed(0.1, false, WalkCancelReason.ControlLost), Is.True);
            Assert.That(CameraCutsceneSelfTest.TriedSeconds, Is.EqualTo(1f));
        }

        [Test]
        public void TalkAllGivesARoomUpWhenWalksKeepFailing()
        {
            // Lane B240's review: with every un-talked character one whose walk ended where the leader stands, the last
            // resort is that character again, and its walk ends as before. Left alone, talk-all went on making it until
            // the run's time was up; a check that walks stops when it is stuck.
            Assert.That(CameraCutsceneSelfTest.FailedWalksEach, Is.EqualTo(3));
            // two people not talked to in the Great Hall (c004 and c005, lane B240's middle run): a walk for each, then
            // three more, give up on the sixth in a row
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(2, 2), Is.False, "each of the two has had a walk");
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(5, 2), Is.False, "three more");
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(6, 2), Is.True);
            // one left: the walk for it, three more, give up on the fifth in a row
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(4, 1), Is.False);
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(5, 1), Is.True);
            // nobody failed yet
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(0, 1), Is.False);
            Assert.That(CameraCutsceneSelfTest.TalkGivesUp(0, 0), Is.False);
            // the give-up stands while the game is in the event part of the room it was given up in; in another part of
            // the event, or another room, the walks start over
            Assert.That(CameraCutsceneSelfTest.GivenUpStands("guad06 gu/guad0600", "guad06 gu/guad0600"), Is.True);
            Assert.That(CameraCutsceneSelfTest.GivenUpStands("guad06 gu/guad0600", "guad06 gu/guad0601"), Is.False);
            Assert.That(CameraCutsceneSelfTest.GivenUpStands("guad06 gu/guad0600", "guad07 gu/guad0600"), Is.False);
        }

        [Test]
        public void AStickWalksArrivalCountsWhereTheWalkerCannotRun()
        {
            // Lane B240's review: the stick walk brought the leader into the character's talk range. With a walk mesh the
            // walker turns him and confirms there, or refuses when the game's talk check would pick another: its word
            // stands (lane B240). Without a walk mesh the walker cannot start at all, and before lane B240 the stand's
            // Confirm was given: so it is again.
            Assert.That(CameraCutsceneSelfTest.StickArrived(stickInRange: true, walkerTurns: false), Is.True);
            Assert.That(CameraCutsceneSelfTest.StickArrived(true, true), Is.False, "the walker's confirm or refusal decides");
            Assert.That(CameraCutsceneSelfTest.StickArrived(false, false), Is.False, "the stick walk did not arrive");
            Assert.That(CameraCutsceneSelfTest.StickArrived(false, true), Is.False);
            // so a talk counts on the walker's confirm, or on that arrival alone
            Assert.That(CameraCutsceneSelfTest.TalkCounts(walkerConfirmed: false, CameraCutsceneSelfTest.StickArrived(true, false)), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkCounts(false, CameraCutsceneSelfTest.StickArrived(true, true)), Is.False);
            Assert.That(CameraCutsceneSelfTest.TalkCounts(true, CameraCutsceneSelfTest.StickArrived(true, true)), Is.True);
        }

        [Test]
        public void AWalkTheGameCutsShortIsNoTalk()
        {
            var talked = new HashSet<int> { 3, 5 };
            int inRound = 2;
            bool ever = true;
            // the game took the control while the walker was still on its way to w5: w5 is not talked to in this round
            Assert.That(CameraCutsceneSelfTest.TalkCutShort(false, true, 5, talked, ref inRound, true, ref ever), Is.True);
            Assert.That(talked.Contains(5), Is.False);
            Assert.That(talked.Contains(3), Is.True);
            Assert.That(inRound, Is.EqualTo(1));
            Assert.That(ever, Is.True);

            // the first walk of a room, cut short: nobody was ever walked to again, so talk-all may still end here
            talked.Clear();
            talked.Add(5);
            inRound = 1;
            ever = true;
            Assert.That(CameraCutsceneSelfTest.TalkCutShort(false, true, 5, talked, ref inRound, false, ref ever), Is.True);
            Assert.That(talked, Is.Empty);
            Assert.That(inRound, Is.Zero);
            Assert.That(ever, Is.False);

            // the walker arrived and confirmed, and the game took the control for the talk: a talk
            talked.Add(7);
            inRound = 1;
            ever = true;
            Assert.That(CameraCutsceneSelfTest.TalkCutShort(false, false, 7, talked, ref inRound, false, ref ever), Is.False);
            Assert.That(talked.Count, Is.EqualTo(1));
            Assert.That(talked.Contains(7), Is.True);
            Assert.That(inRound, Is.EqualTo(1));
            Assert.That(ever, Is.True);

            // the walk stopped while the player still has the control (no path, out of time): it stays counted
            Assert.That(CameraCutsceneSelfTest.TalkCutShort(true, true, 7, talked, ref inRound, false, ref ever), Is.False);
            Assert.That(talked.Contains(7), Is.True);
            Assert.That(inRound, Is.EqualTo(1));
        }

        [Test]
        public void ARuleLineSaysWhenACameraHeldTheGameStill()
        {
            // Free in the Great Hall (the lane's hall3-free log): 0 upd/s in its windows, the Game camera's 30.1
            Assert.That(CameraCutsceneSelfTest.UnlikeNote("Free", 0, 30.1), Is.EqualTo(
                "; not like for like: Free held the game still (0.0 upd/s in its windows, the Game camera's 30.1), " +
                "so its scene frames lack the game's update: a pass here shows little, an OVER stands"));
            // cameras that let the game run are like for like, and nothing is said when neither ran the game
            Assert.That(CameraCutsceneSelfTest.UnlikeNote("Third person", 29.9, 29.9), Is.Null);
            Assert.That(CameraCutsceneSelfTest.UnlikeNote("First person", 31.0, 29.9), Is.Null);
            Assert.That(CameraCutsceneSelfTest.UnlikeNote("Free", 0, 0), Is.Null);
            // under a tenth of the Game camera's updates a second
            Assert.That(CameraCutsceneSelfTest.UnlikeNote("Free", 2.9, 30.0), Is.Not.Null);
            Assert.That(CameraCutsceneSelfTest.UnlikeNote("Free", 3.0, 30.0), Is.Null);
        }

        [Test]
        public void TalkAllKeepsWhoWasTalkedAcrossARound()
        {
            // Lane B240's First run in the Great Hall: the game took the control for three frames during the walk to c002,
            // nobody un-talked was offered when it came back, the round ended, and round 2 walked to c003, c007 and c006
            // again (11 walks; the Third run's 6). A round in the same room keeps who was talked to (NewRound, lane B244).
            static TalkTargetInfo Person(ushort worker, float x, float z) =>
                new TalkTargetInfo { WorkerId = worker, WorkerType = 1, ActorSlot = worker, PosX = x, PosZ = z };
            var people = new List<TalkTargetInfo>
            {
                Person(1, 40, -35), Person(2, -49, -61), Person(3, -12, -55), Person(4, 44, -48), Person(5, 8, -24), Person(6, 19, -120),
            };
            var talked = new HashSet<int> { 6, 5, 3 };   // c003, c007 and c006
            int talkedInRound = 3;
            Vector3 me = new Vector3(-1, 0, -59);       // where the control came back
            int Pick() => people[CameraCutsceneSelfTest.NextTalkTarget(people.Count, i => people[i], _ => 2, talked,
                new Dictionary<int, Vector3>(), me, _ => true, new HashSet<int>(), (s, u) => false, _ => Vector3.zero)].WorkerId;

            Assert.That(CameraCutsceneSelfTest.NewRound(1, ref talkedInRound, talked), Is.EqualTo(2));
            Assert.That(talkedInRound, Is.Zero, "the round counts its own talks");
            Assert.That(talked, Is.EquivalentTo(new[] { 6, 5, 3 }), "who was talked to stays so");
            // the farthest un-talked from here, never one of the three
            Assert.That(Pick(), Is.EqualTo(2), "c005: 48 units; c002 is 47.5 and c004 46.3");
            talked.Add(2);
            Assert.That(Pick(), Is.EqualTo(1));
            talked.Add(1);
            Assert.That(Pick(), Is.EqualTo(4));
            talked.Add(4);
            Assert.That(CameraCutsceneSelfTest.NextTalkTarget(people.Count, i => people[i], _ => 2, talked,
                new Dictionary<int, Vector3>(), me, _ => true, new HashSet<int>(), (s, u) => false, _ => Vector3.zero), Is.EqualTo(-1), "everybody talked to: nobody is picked");
        }

        [Test]
        public void APickAsksEachPathOnceAndTheSamePlaceNoneAgain()
        {
            // Lane B240's review: NextTalkTarget made O(people squared) FindPath calls a pick (in NextStone a stone's own
            // path once per un-talked it may lead to, beside the leading one). Beside c005 no un-talked has a clear path,
            // so the three talked to before are tried as ways to the un-talked (lane B244: TalkPaths asks each once).
            static TalkTargetInfo Person(ushort worker, float x, float z) =>
                new TalkTargetInfo { WorkerId = worker, WorkerType = 1, ActorSlot = worker, PosX = x, PosZ = z };
            var people = new List<TalkTargetInfo>
            {
                Person(1, 40, -35), Person(2, -49, -61), Person(3, -12, -55), Person(4, 44, -48), Person(5, 8, -24), Person(6, 19, -120),
            };
            var talked = new HashSet<int> { 6, 5, 2 };
            var asked = new Dictionary<string, int>();
            void Ask(string key) => asked[key] = asked.TryGetValue(key, out int n) ? n + 1 : 1;
            var paths = new CameraCutsceneSelfTest.TalkPaths(
                i => { Ask("path " + people[i].WorkerId); return talked.Contains(people[i].WorkerId); },
                i => { Ask("stand " + people[i].WorkerId); return new Vector3(i, 0, 0); },
                (s, u) => { Ask("lead " + people[s].WorkerId + ">" + people[u].WorkerId); return true; });
            Vector3 me = new Vector3(-45, 0, -55);
            int Pick() => CameraCutsceneSelfTest.NextTalkTarget(people.Count, i => people[i], _ => 2, talked,
                new Dictionary<int, Vector3>(), me, new HashSet<int>(), paths);

            Assert.That(people[Pick()].WorkerId, Is.EqualTo(2), "c005 beside the leader leads to c004, the farthest un-talked");
            Assert.That(CameraCutsceneSelfTest.PickWhy, Is.EqualTo("leads"));
            Assert.That(asked.Values, Is.All.EqualTo(1), "each path once a pick: " + string.Join(", ", asked));
            Assert.That(asked.Count, Is.EqualTo(15), "6 paths, 6 leading ones, 3 standing places: 24 searches before lane B244");
            Assert.That(paths.Searches, Is.EqualTo(15));
            int searches = paths.Searches;
            Assert.That(people[Pick()].WorkerId, Is.EqualTo(2));
            Assert.That(paths.Searches, Is.EqualTo(searches), "the same pick at the same place: no path asked again");
            // the leader moved on: another place
            Assert.That(CameraCutsceneSelfTest.TalkPathsAt(new Vector3(-45, 0, -55), new Vector3(-45.3f, 0, -55.2f)), Is.True);
            Assert.That(CameraCutsceneSelfTest.TalkPathsAt(new Vector3(-45, 0, -55), new Vector3(-45.3f, 0, -56.2f)), Is.False);
        }

        [Test]
        public void TheWindowLineSaysReleaseCountersAreNotThereInsteadOfZeros()
        {
            // Lane B244: B240's window line printed zeros for all four counters in a release player, for it read them only
            // when all four were kept and Total Batches Count is kept nowhere; zeros would read as a camera that draws
            // nothing. A release player keeps the other three (the hall run), the Editor the same three.
            string release = CameraCutsceneSelfTest.CountersText(false, false, false, false, false, 0, 0, 0, 0);
            Assert.That(release, Is.EqualTo(" | counters: n/a (release)"));
            Assert.That(release, Does.Not.Contain("draws 0"));
            Assert.That(CameraCutsceneSelfTest.CountersText(false, false, false, false, true, 0, 0, 0, 0), Does.Contain("development player keeps none"));
            string kept = CameraCutsceneSelfTest.CountersText(true, true, true, true, false, 135.4, 120, 44, 210.5);
            Assert.That(kept, Is.EqualTo(" | counters: draws 135 batches 120 setpass 44 tris 211k a frame"));
            // where some exist and some do not (the Editor): each is read where it is
            Assert.That(CameraCutsceneSelfTest.CountersText(true, false, true, true, false, 135.4, 0, 44, 210.5),
                Is.EqualTo(" | counters: draws 135 batches n/a setpass 44 tris 211k a frame"));
        }

        [Test]
        public void TheRenderCountersExistWhereTheProfilerDoes()
        {
            // Where they exist (lane B244): in the Editor three of the four counters are valid from StartNew on. Total
            // Batches Count is not, not even there (found by this test's first run), so each counter is read where it
            // exists. A release player keeps the same three (lane B244's hall run: 122 of 122 window lines read them).
            foreach (string name in new[] { "Draw Calls Count", "SetPass Calls Count", "Triangles Count" })
            {
                using (var recorder = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, name))
                    Assert.That(recorder.Valid, Is.True, name);
            }
        }
    }
}
