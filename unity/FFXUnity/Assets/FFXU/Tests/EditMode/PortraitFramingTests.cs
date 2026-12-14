using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>Lane B37: the turn bar's framing modes for fiends and aeons (PortraitFraming), on made-up bodies.</summary>
    public sealed class PortraitFramingTests
    {
        // points filling a box (a grid), offset and rotated about y
        private static Vector3[] Box(Vector3 size, Vector3 at, float yaw = 0, int per = 6)
        {
            var list = new List<Vector3>();
            var turn = Quaternion.AngleAxis(yaw, Vector3.up);
            for (int x = 0; x < per; x++)
                for (int y = 0; y < per; y++)
                    for (int z = 0; z < per; z++)
                        list.Add(at + turn * Vector3.Scale(size, new Vector3(x / (per - 1f) - .5f, y / (per - 1f), z / (per - 1f) - .5f)));
            return list.ToArray();
        }

        private static Vector3[] Join(params Vector3[][] parts)
        {
            var all = new List<Vector3>();
            foreach (var p in parts) all.AddRange(p);
            return all.ToArray();
        }

        private static PortraitMode Classify(Vector3[] points, Vector3 head) =>
            PortraitFraming.Classify(PortraitFraming.Measure(points, points.Length, head));

        [Test]
        public void ATallBodyWithItsHeadOnTopIsHumanoid()
        {
            var body = Box(new Vector3(6, 20, 4), Vector3.zero);
            Assert.That(Classify(body, new Vector3(0, 19, 0)), Is.EqualTo(PortraitMode.Humanoid));
        }

        [Test]
        public void ALongBodyWithItsHeadAtOneEndIsQuadrupedWhicheverWayItFaces()
        {
            // a wolf, 30 long, 12 high, 8 wide, its head at the front end; turned 0, 37 and 130 degrees
            foreach (float yaw in new[] { 0f, 37f, 130f })
            {
                var turn = Quaternion.AngleAxis(yaw, Vector3.up);
                var body = Box(new Vector3(8, 12, 30), Vector3.zero, yaw);
                var head = turn * new Vector3(0, 10, 14);
                var shape = PortraitFraming.Measure(body, body.Length, head);
                Assert.That(shape.Length, Is.EqualTo(30).Within(.6f), $"turned {yaw}");
                Assert.That(shape.Width, Is.EqualTo(8).Within(.6f), $"turned {yaw}");
                Assert.That(shape.HeadAtEnd, Is.GreaterThan(.8f), $"turned {yaw}");
                Assert.That(PortraitFraming.Classify(shape), Is.EqualTo(PortraitMode.Quadruped), $"turned {yaw}");
            }
        }

        [Test]
        public void ARoundBodyIsMidpointEvenWithItsHeadPointAbove()
        {
            // the Larva: about as tall as it is wide; the game's head point a little above its top
            var body = Box(new Vector3(19, 20, 16), Vector3.zero);
            Assert.That(Classify(body, new Vector3(-1.5f, 20.8f, -1.3f)), Is.EqualTo(PortraitMode.Midpoint));
            // a long body whose head is in its middle (a turtle's shell seen whole) is not a quadruped
            var shell = Box(new Vector3(14, 10, 30), Vector3.zero);
            Assert.That(Classify(shell, new Vector3(0, 9, 1)), Is.EqualTo(PortraitMode.Midpoint));
        }

        [Test]
        public void PartsFloatingApartAreFramedWhole()
        {
            // the Gold Element: orbs in a column and two arms circling it
            var parts = new List<Vector3[]>();
            for (int i = 0; i < 9; i++) parts.Add(Box(Vector3.one * 2.5f, new Vector3(0, 4 * i, 0), 0, 3));
            parts.Add(Box(Vector3.one * 3, new Vector3(-13, 18, 11), 0, 3));
            parts.Add(Box(Vector3.one * 3, new Vector3(13, 18, -11), 0, 3));
            var all = Join(parts.ToArray());
            // the parts' boxes: nine of 2.5 and two of 3, in a body about 29 × 34 × 25
            float solid = (9 * 2.5f * 2.5f * 2.5f + 2 * 27f) / (29f * 34f * 25f);
            var shape = PortraitFraming.Measure(all, all.Length, new Vector3(0, 35, 0), solid);
            Assert.That(shape.Solid, Is.LessThan(PortraitFraming.Sparse));
            Assert.That(PortraitFraming.Classify(shape), Is.EqualTo(PortraitMode.FrameAll));
        }

        [Test]
        public void TheModelTableNamesTheOwnersTwo()
        {
            Assert.That(PortraitFraming.ByModel["m209"], Is.EqualTo(PortraitMode.Midpoint), "the Larva");
            Assert.That(PortraitFraming.ByModel["m080"], Is.EqualTo(PortraitMode.FrameAll), "the Gold Element");
        }

        [Test]
        public void TheModeCanBeForced()
        {
            Assert.That(PortraitFraming.Forced("quadruped"), Is.EqualTo(PortraitMode.Quadruped));
            Assert.That(PortraitFraming.Forced("frame-all"), Is.EqualTo(PortraitMode.FrameAll));
            Assert.That(PortraitFraming.Forced("legacy"), Is.EqualTo(PortraitMode.Legacy));
            Assert.That(PortraitFraming.Forced(null), Is.EqualTo(PortraitMode.Auto));
            Assert.That(PortraitFraming.Forced("nonsense"), Is.EqualTo(PortraitMode.Auto));
        }

        // where a point lands in the picture framed at centre/radius from direction, -1..1 each way
        private static Vector2 Seen(Vector3 p, Vector3 centre, float radius, Vector3 direction)
        {
            float tan = Mathf.Tan(PortraitFraming.Fov * .5f * Mathf.Deg2Rad);
            var d = direction.normalized;
            var eye = centre + d * (radius / tan);
            var right = Vector3.Cross(Vector3.up, d).normalized;
            var up = Vector3.Cross(d, right);
            float z = Vector3.Dot(eye - p, d);
            var q = p - eye;
            return new Vector2(Vector3.Dot(q, right), Vector3.Dot(q, up)) / (z * tan);
        }

        private static void Spread(Vector3[] points, Vector3 centre, float radius, Vector3 direction, out Vector2 min, out Vector2 max)
        {
            min = Vector2.positiveInfinity; max = Vector2.negativeInfinity;
            foreach (var p in points)
            {
                var s = Seen(p, centre, radius, direction);
                min = Vector2.Min(min, s); max = Vector2.Max(max, s);
            }
        }

        [Test]
        public void MidpointCentresTheBodyNotItsHeadPoint()
        {
            // the Larva's case: the head point floats above and to one side; the picture is centred on the body
            var body = Box(new Vector3(19, 20, 16), new Vector3(20, 13, 39));
            var head = new Vector3(19, 34, 38);
            var direction = new Vector3(-.68f, .14f, -.72f);
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, body, body.Length, head, direction, out var centre, out float radius), Is.True);
            // lane B108: Midpoint keeps the outer silhouette (2% trim, 99th-percentile top) inside ~84% of the disc
            // so round bodies show their top outline and backdrop instead of filling 100%, while still ignoring a
            // floating head point above the body.
            var xs = new float[body.Length]; var ys = new float[body.Length];
            for (int i = 0; i < body.Length; i++) { var s = Seen(body[i], centre, radius, direction); xs[i] = s.x; ys[i] = s.y; }
            PortraitFraming.Range(xs, xs.Length, PortraitFraming.MidpointCut, float.NaN, out float x0, out float x1);
            PortraitFraming.Range(ys, ys.Length, PortraitFraming.MidpointCut, float.NaN, out float y0, out float y1);
            // centred on the body, not on the head point above it
            Assert.That(Mathf.Abs(x0 + x1) * .5f, Is.LessThan(.06f));
            Assert.That(Mathf.Abs(y0 + y1) * .5f, Is.LessThan(.06f));
            // body fills <= ~85% of the avatar's span, leaving clear headroom around the top silhouette
            Assert.That(Mathf.Max(x1 - x0, y1 - y0) * .5f, Is.InRange(.76f, .87f));
            Assert.That(y1, Is.LessThanOrEqualTo(.88f));
            Assert.That(Seen(head, centre, radius, direction).y, Is.GreaterThan(y1));
        }

        [Test]
        public void MidpointKeepsAHeadPointOnTheBody()
        {
            // a flan: its face at the top of a round body; the 80% picture must not cut it off
            var body = Box(new Vector3(10, 10, 10), Vector3.zero);
            var face = new Vector3(0, 9.8f, 4f);
            var direction = new Vector3(0, .14f, 1);
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, body, body.Length, face, direction, out var centre, out float radius), Is.True);
            var seen = Seen(face, centre, radius, direction);
            Assert.That(Mathf.Abs(seen.x), Is.LessThan(1f)); Assert.That(Mathf.Abs(seen.y), Is.LessThan(1f));
        }

        [Test]
        public void ATallCurveWithItsTipAsTheHeadIsFramedWhole()
        {
            // Geneaux's tentacle as measured: 98.6 high, 68 long, the head point at its tip; a Qactuar (head centred) is not
            var tentacle = new PortraitShape { Height = 98.6f, Length = 68f, Width = 54.2f, HeadAlong = .88f, HeadUp = 1, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(tentacle), Is.EqualTo(PortraitMode.FrameAll));
            var qactuar = new PortraitShape { Height = 7.2f, Length = 3.4f, Width = 4.9f, HeadAlong = .46f, HeadUp = .93f, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(qactuar), Is.EqualTo(PortraitMode.Humanoid));
            var echuilles = new PortraitShape { Height = 133.3f, Length = 71.8f, Width = 62.3f, HeadAlong = .39f, HeadUp = .99f, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(echuilles), Is.EqualTo(PortraitMode.Humanoid));
        }

        [Test]
        public void BroadOrCentredBodiesAreMidpointAsMeasured()
        {
            // Sinspawn Geneaux, a broad shell with its face on one side; Buer and Lord Ochu (the head in the middle);
            // a flan (round); Geosgaeno; all as their battles measured them
            var shapes = new[]
            {
                new PortraitShape { Height = 54.3f, Length = 64.7f, Width = 64.5f, HeadAlong = .66f, HeadUp = .77f, Solid = 1, Points = 192 },
                new PortraitShape { Height = 24.7f, Length = 39.3f, Width = 9.2f, HeadAlong = .51f, HeadUp = .60f, Solid = 1, Points = 192 },
                new PortraitShape { Height = 9.6f, Length = 10.2f, Width = 10.9f, HeadAlong = .57f, HeadUp = 1, Solid = 1, Points = 192 },
                new PortraitShape { Height = 68.6f, Length = 91.4f, Width = 62.9f, HeadAlong = .50f, HeadUp = .93f, Solid = 1, Points = 192 },
            };
            foreach (var shape in shapes) Assert.That(PortraitFraming.Classify(shape), Is.EqualTo(PortraitMode.Midpoint), shape.ToString());
            // a Dingo and Melusine as measured are quadrupeds
            var dingo = new PortraitShape { Height = 12.8f, Length = 16.5f, Width = 11.5f, HeadAlong = .82f, HeadUp = .79f, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(dingo), Is.EqualTo(PortraitMode.Quadruped));
            var condor = new PortraitShape { Height = 15.6f, Length = 30.3f, Width = 28.0f, HeadAlong = .71f, HeadUp = .96f, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(condor), Is.EqualTo(PortraitMode.Quadruped));
            var melusine = new PortraitShape { Height = 10.5f, Length = 39.6f, Width = 13.9f, HeadAlong = .09f, HeadUp = .55f, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(melusine), Is.EqualTo(PortraitMode.Quadruped));
        }

        [Test]
        public void FrameAllHoldsEveryPartInThePicture()
        {
            var parts = new List<Vector3[]>();
            for (int i = 0; i < 9; i++) parts.Add(Box(Vector3.one * 2.5f, new Vector3(-10, 12 + 4 * i, 40), 0, 3));
            parts.Add(Box(Vector3.one * 3, new Vector3(-23, 30, 51), 0, 3));
            parts.Add(Box(Vector3.one * 3, new Vector3(3, 30, 28), 0, 3));
            var all = Join(parts.ToArray());
            var direction = new Vector3(-.2f, .14f, -.97f);
            Assert.That(PortraitFraming.Fit(PortraitMode.FrameAll, all, all.Length, new Vector3(-10, 46, 40), direction, out var centre, out float radius), Is.True);
            Spread(all, centre, radius, direction, out var min, out var max);
            // all in (a 1% tip may lie a hair outside), and filling the picture its longer way
            Assert.That(min.x, Is.GreaterThan(-1.05f)); Assert.That(max.x, Is.LessThan(1.05f));
            Assert.That(min.y, Is.GreaterThan(-1.05f)); Assert.That(max.y, Is.LessThan(1.05f));
            Assert.That(Mathf.Max(max.x - min.x, max.y - min.y) * .5f, Is.GreaterThan(.85f));
            Assert.That(Mathf.Abs(min.x + max.x) * .5f, Is.LessThan(.06f));
            Assert.That(Mathf.Abs(min.y + max.y) * .5f, Is.LessThan(.06f));
        }

        [Test]
        public void QuadrupedFramesTheHeadAndTheFront()
        {
            // a wolf facing +z, its head at the front end; seen from its side and front
            var body = Box(new Vector3(8, 12, 30), Vector3.zero);
            var head = new Vector3(0, 10, 14);
            var direction = new Vector3(.82f, .14f, .57f);
            Assert.That(PortraitFraming.Fit(PortraitMode.Quadruped, body, body.Length, head, direction, out var centre, out float radius), Is.True);
            var h = Seen(head, centre, radius, direction);
            // the head with room round it for the snout
            Assert.That(Mathf.Abs(h.x), Is.LessThan(.8f)); Assert.That(Mathf.Abs(h.y), Is.LessThan(.8f));
            // the tail end is past the picture's edge or at it: it shows the front, not all of the body
            var tail = Seen(new Vector3(0, 4, -15), centre, radius, direction);
            Assert.That(Mathf.Max(Mathf.Abs(tail.x), Mathf.Abs(tail.y)), Is.GreaterThan(.95f));
            // and the middle of the picture is on the front half of the body
            Assert.That(Vector3.Dot(centre, Vector3.forward), Is.GreaterThan(0));
        }

        [Test]
        public void HumanoidHoldsTheHeadNearTheTop()
        {
            var body = Box(new Vector3(6, 20, 4), Vector3.zero);
            var head = new Vector3(0, 18.5f, 0);
            var direction = new Vector3(0, .14f, 1);
            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, body, body.Length, head, direction, out var centre, out float radius), Is.True);
            var h = Seen(head, centre, radius, direction);
            Assert.That(h.y, Is.InRange(0f, 1f), "the head in the upper half");
            // the feet are well out of the picture
            Assert.That(Seen(Vector3.zero, centre, radius, direction).y, Is.LessThan(-1.2f));
        }

        [Test]
        public void FewPointsInAModesPartFallBackToTheWholeBody()
        {
            // a humanoid mode on a body whose head point is far above every point: nothing near the head
            var body = Box(new Vector3(10, 10, 10), Vector3.zero, 0, 4);
            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, body, body.Length, new Vector3(0, 60, 0), Vector3.forward, out var centre, out float radius), Is.True);
            Assert.That(centre.y, Is.InRange(0f, 10f));
            Assert.That(radius, Is.GreaterThan(3f));
        }

        [Test]
        public void NoPointsGiveNoPicture()
        {
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, new Vector3[4], 0, Vector3.zero, Vector3.forward, out _, out _), Is.False);
        }

        [Test]
        public void RangeCutsBothTailsAndKeepsAPoint()
        {
            var values = new float[101];
            for (int i = 0; i <= 100; i++) values[i] = i;
            PortraitFraming.Range(values, 101, .10f, float.NaN, out float lo, out float hi);
            Assert.That(lo, Is.EqualTo(10)); Assert.That(hi, Is.EqualTo(90));
            PortraitFraming.Range(values, 101, .10f, 95, out lo, out hi);
            Assert.That(hi, Is.EqualTo(95));
        }

        // A skinned wolf for PortraitBody: a body bone at the hips, a head bone at the front (named as the game's), the
        // body's vertices on the first and the head's on the second; bound standing on all fours, 30 long and 12 high.
        private sealed class Wolf : System.IDisposable
        {
            public readonly GameObject Root;
            public readonly Transform Hips, Head;
            public readonly ClassicLibrary.Instance Model;
            public readonly Mesh Mesh;
            public Wolf()
            {
                Root = new GameObject("chr m999");
                Hips = new GameObject("SkeletonNode_0").transform; Hips.SetParent(Root.transform, false);
                Head = new GameObject("SkeletonNode_1").transform; Head.SetParent(Hips, false); Head.localPosition = new Vector3(0, 10, 14);
                var skinned = new GameObject("MeshNode_0"); skinned.transform.SetParent(Root.transform, false);
                var vertices = new List<Vector3>(); var weights = new List<BoneWeight>();
                foreach (var p in Box(new Vector3(8, 10, 26), new Vector3(0, 0, -2), 0, 7)) { vertices.Add(p); weights.Add(new BoneWeight { boneIndex0 = 0, weight0 = 1 }); }
                foreach (var p in Box(new Vector3(4, 4, 5), new Vector3(0, 8, 14), 0, 4)) { vertices.Add(p); weights.Add(new BoneWeight { boneIndex0 = 1, weight0 = 1 }); }
                Mesh = new Mesh { name = "wolf" };
                Mesh.SetVertices(vertices);
                Mesh.boneWeights = weights.ToArray();
                var bones = new[] { Hips, Head };
                var binds = new Matrix4x4[2];
                for (int i = 0; i < 2; i++) binds[i] = bones[i].worldToLocalMatrix * skinned.transform.localToWorldMatrix;
                Mesh.bindposes = binds;
                Mesh.RecalculateBounds();
                var skin = skinned.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = Mesh; skin.bones = bones; skin.rootBone = Hips;
                Model = new ClassicLibrary.Instance(Root);
                Model.Parts.Add(new ClassicLibrary.Part(skin, Mesh, default, 0, 0));
            }
            /// <summary>The game's head point: a little above the head bone.</summary>
            public Vector3 HeadPoint => Head.TransformPoint(new Vector3(0, 1, 0));
            public void Dispose() { Object.DestroyImmediate(Root); Object.DestroyImmediate(Mesh); }
        }

        [Test]
        public void TheSameModelGetsTheSameModeWhateverItsFirstPose()
        {
            // the Water Flan was humanoid in one battle and midpoint in the next: the mode came from the first pose seen.
            // A wolf first seen standing and first seen rearing up (an attack) must get the same mode, from its rest.
            var scratch = new Vector3[PortraitBody.Most];
            var posed = new Vector3[PortraitBody.Most];
            using var wolf = new Wolf();
            var body = PortraitBody.Sample(wolf.Model, "SkeletonNode_1");
            Assert.That(body, Is.Not.Null);
            Assert.That(body!.RestIsBound, Is.True);
            Assert.That(body.Spaces, Is.EqualTo(2), "the points hang on the two bones, each read once a frame");

            var standing = PortraitFraming.Classify(body.RestShape(wolf.HeadPoint, scratch));
            int n = body.Pose(posed);
            var standingSeen = PortraitFraming.Classify(PortraitFraming.Measure(posed, n, wolf.HeadPoint));

            // rearing up on its hind legs, turned and moved across the field
            wolf.Hips.localRotation = Quaternion.Euler(-80, 0, 0);
            wolf.Root.transform.SetPositionAndRotation(new Vector3(40, 3, -12), Quaternion.Euler(0, 130, 0));
            var rearing = PortraitFraming.Classify(body.RestShape(wolf.HeadPoint, scratch));
            n = body.Pose(posed);
            var rearingSeen = PortraitFraming.Classify(PortraitFraming.Measure(posed, n, wolf.HeadPoint));

            Assert.That(standing, Is.EqualTo(PortraitMode.Quadruped));
            Assert.That(rearing, Is.EqualTo(standing), "the mode from the rest pose does not depend on the pose first seen");
            // the old way (the pose first seen) would have told them apart: the test can fail
            Assert.That(standingSeen, Is.EqualTo(PortraitMode.Quadruped));
            Assert.That(rearingSeen, Is.Not.EqualTo(PortraitMode.Quadruped));
        }

        [Test]
        public void PosedPointsFollowTheirBonesAsTheSkinDoes()
        {
            // each point is its bone's matrix times its place in that bone as bound: what the skin draws for a vertex
            // a single bone moves whole
            using var wolf = new Wolf();
            var body = PortraitBody.Sample(wolf.Model, "SkeletonNode_1")!;
            wolf.Hips.localRotation = Quaternion.Euler(-30, 20, 0);
            wolf.Head.localRotation = Quaternion.Euler(0, 45, 0);
            wolf.Root.transform.position = new Vector3(5, 0, 9);
            var posed = new Vector3[PortraitBody.Most];
            int n = body.Pose(posed);
            Assert.That(n, Is.EqualTo(body.Count));
            var vertices = new List<Vector3>(); wolf.Mesh.GetVertices(vertices);
            var binds = new List<Matrix4x4>(); wolf.Mesh.GetBindposes(binds);
            var bones = new[] { wolf.Hips, wolf.Head };
            var weights = wolf.Mesh.boneWeights;
            // every posed point is one of the vertices skinned
            for (int i = 0; i < n; i++)
            {
                float best = float.PositiveInfinity;
                for (int v = 0; v < vertices.Count; v++)
                {
                    int b = weights[v].boneIndex0;
                    var skinned = bones[b].localToWorldMatrix.MultiplyPoint3x4(binds[b].MultiplyPoint3x4(vertices[v]));
                    best = Mathf.Min(best, (skinned - posed[i]).sqrMagnitude);
                }
                Assert.That(best, Is.LessThan(1e-6f), $"point {i}");
            }
        }

        [Test]
        public void FiguresBoundWithTheirArmsOutAreHumanoidByTheTable()
        {
            // the owner, 2026-12-05: Kimahri as a foe (m112, Besaid bsil04_00) was framed midpoint, his top third empty;
            // the Ronso (m134, m135) the same. The table frames them as the party are
            Assert.That(PortraitFraming.ByModel["m112"], Is.EqualTo(PortraitMode.Humanoid), "Kimahri");
            Assert.That(PortraitFraming.ByModel["m134"], Is.EqualTo(PortraitMode.Humanoid), "Biran Ronso");
            Assert.That(PortraitFraming.ByModel["m135"], Is.EqualTo(PortraitMode.Humanoid), "Yenke Ronso");
            // why a table and not the shape: their skins are bound with the arms out, so at rest (as measured) their box is
            // as wide as it is tall with the head point on top, which the shape rule cannot tell from a round body with its
            // head point above (the Larva, a flan as first seen), which must stay midpoint
            var kimahri = new PortraitShape { Height = 22.0f, Length = 20.2f, Width = 25.2f, HeadAlong = .55f, HeadUp = 1.06f, Solid = 1.16f, Points = 192 };
            var biran = new PortraitShape { Height = 27.3f, Length = 23.4f, Width = 22.1f, HeadAlong = .50f, HeadUp = .98f, Solid = 1.03f, Points = 192 };
            var flan = new PortraitShape { Height = 9.6f, Length = 10.2f, Width = 10.9f, HeadAlong = .57f, HeadUp = 1, Solid = 1, Points = 192 };
            Assert.That(PortraitFraming.Classify(kimahri), Is.EqualTo(PortraitFraming.Classify(flan)));
            Assert.That(PortraitFraming.Classify(biran), Is.EqualTo(PortraitMode.Midpoint));
        }

        [Test]
        public void RangeMatchesASortOnShuffledAndRepeatedValues()
        {
            // the selection gives the same percentiles as sorting did, whatever the order, with repeated values too
            var random = new System.Random(37);
            foreach (int n in new[] { 1, 2, 7, 60, 192 })
                for (int round = 0; round < 20; round++)
                {
                    var values = new float[n];
                    for (int i = 0; i < n; i++) values[i] = random.Next(0, n / 2 + 2) * .5f;
                    var sorted = (float[])values.Clone();
                    System.Array.Sort(sorted);
                    foreach (float cut in new[] { 0f, .01f, .03f, .10f })
                    {
                        int a = Mathf.Clamp(Mathf.FloorToInt(cut * (n - 1)), 0, n - 1), b = Mathf.Clamp(Mathf.CeilToInt((1 - cut) * (n - 1)), 0, n - 1);
                        PortraitFraming.Range(values, n, cut, float.NaN, out float lo, out float hi);
                        Assert.That(lo, Is.EqualTo(sorted[a]), $"n {n} cut {cut}");
                        Assert.That(hi, Is.EqualTo(sorted[b]), $"n {n} cut {cut}");
                    }
                }
        }

        // Lane B160: a party member's picture is taken from the way it faces (its heading), whatever side the foes are on
        [Test]
        public void APartyMemberIsSeenFromTheWayItFaces()
        {
            var foesBehind = BattlePortraits.FromSide(new Vector3(-1, 0, 0));
            foreach (float heading in new[] { 0f, Mathf.PI / 2, Mathf.PI, -2.5f })
            {
                var d = BattlePortraits.PersonFacing(heading, foesBehind);
                var flat = new Vector3(d.x, 0, d.z).normalized;
                var faces = new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading));
                // in front of it (turned 24 degrees to one side), a little above
                Assert.That(Vector3.Angle(flat, faces), Is.EqualTo(24).Within(.5f), $"heading {heading}");
                Assert.That(d.y, Is.GreaterThan(0).And.LessThan(.2f));
                Assert.That(d.magnitude, Is.EqualTo(1).Within(1e-4f));
            }
            // facing away from the foes: still its face, not the back of its head
            var away = BattlePortraits.PersonFacing(0, foesBehind);
            Assert.That(Vector3.Dot(away, Vector3.right), Is.GreaterThan(.8f));
        }

        [Test]
        public void APartyMemberWithoutAHeadingIsSeenFromTheFoesSide()
        {
            var fallback = BattlePortraits.FromSide(Vector3.back);
            Assert.That(BattlePortraits.PersonFacing(float.NaN, fallback), Is.EqualTo(fallback));
            Assert.That(BattlePortraits.PersonFacing(float.PositiveInfinity, fallback), Is.EqualTo(fallback));
            // a zero or broken flat direction falls back to forward, never NaN
            Assert.That(float.IsNaN(BattlePortraits.FromSide(Vector3.zero).x), Is.False);
            Assert.That(float.IsNaN(BattlePortraits.FromSide(new Vector3(float.NaN, 0, 0)).x), Is.False);
        }

        [Test]
        public void PortraitBodySampleMatchesNumberedSkeletonHeadBone()
        {
            var scratch = new Vector3[PortraitBody.Most];
            using var wolf = new Wolf();
            // Rename the wolf's head bone to a numbered copy (SkeletonNode2_1) as on m130's secondary skeleton.
            wolf.Head.name = "SkeletonNode2_1";
            var byElem = PortraitBody.Sample(wolf.Model, headElement: 1);
            var byName = PortraitBody.Sample(wolf.Model, "SkeletonNode_1");
            Assert.That(byElem, Is.Not.Null);
            Assert.That(byName, Is.Not.Null);

            // Rearing up and rotated: RestShape must still classify as Quadruped via SkeletonNode2_1's bindpose.
            wolf.Hips.localRotation = Quaternion.Euler(-80, 0, 0);
            wolf.Root.transform.SetPositionAndRotation(new Vector3(40, 3, -12), Quaternion.Euler(0, 130, 0));
            Assert.That(PortraitFraming.Classify(byElem!.RestShape(wolf.HeadPoint, scratch)), Is.EqualTo(PortraitMode.Quadruped));
            Assert.That(PortraitFraming.Classify(byName!.RestShape(wolf.HeadPoint, scratch)), Is.EqualTo(PortraitMode.Quadruped));
        }

        // Lane B353: a thin line of points (a chain, ribbon, weapon or long tail) from a to b
        private static Vector3[] Chain(Vector3 a, Vector3 b, int count)
        {
            var pts = new Vector3[count];
            for (int i = 0; i < count; i++)
                pts[i] = Vector3.Lerp(a, b, count > 1 ? i / (float)(count - 1) : 0f);
            return pts;
        }

        [Test]
        public void TallBodyWithFarChainsClassifiesAndFramesLikeTheBodyAlone()
        {
            // Anima's class: a tall humanoid torso (~22 x 34 x 13) with four long thin chains/anchors reaching ~+-48, +-50
            // (~23% of total points), seen from the front-quarter direction.
            var body = Box(new Vector3(22, 34, 13), Vector3.zero, per: 6); // 216 points
            var head = new Vector3(0, 33, 0);
            var direction = new Vector3(.40f, .14f, .90f);

            var chains = Join(
                Chain(new Vector3(-32, 4, -20), new Vector3(-48, 2, -50), 16),
                Chain(new Vector3(32, 4, -20), new Vector3(48, 2, -50), 16),
                Chain(new Vector3(-32, 4, 10), new Vector3(-48, 6, 30), 16),
                Chain(new Vector3(32, 4, 10), new Vector3(48, 6, 30), 16));
            var withChains = Join(body, chains);

            var cleanShape = PortraitFraming.Measure(body, body.Length, head);
            var chainShape = PortraitFraming.Measure(withChains, withChains.Length, head);

            Assert.That(PortraitFraming.Classify(cleanShape), Is.EqualTo(PortraitMode.Humanoid));
            Assert.That(PortraitFraming.Classify(chainShape), Is.EqualTo(PortraitMode.Humanoid),
                $"far chains must not turn a tall body into {PortraitFraming.Classify(chainShape)} ({chainShape})");
            Assert.That(chainShape.Length, Is.EqualTo(cleanShape.Length).Within(cleanShape.Length * .15f));
            Assert.That(chainShape.Width, Is.EqualTo(cleanShape.Width).Within(cleanShape.Width * .15f));

            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, body, body.Length, head, direction, out var c0, out float r0), Is.True);
            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, withChains, withChains.Length, head, direction, out var c1, out float r1), Is.True);
            Assert.That(r1, Is.EqualTo(r0).Within(r0 * .15f), "chains must not zoom out Humanoid framing");
            Assert.That(Vector3.Distance(c1, c0), Is.LessThan(r0 * .15f), "chains must not pull Humanoid centre");
        }

        [Test]
        public void MidpointBodyWithSymmetricOrOneSidedOutliersFramesLikeTheBodyAlone()
        {
            var body = Box(new Vector3(18, 20, 16), Vector3.zero, per: 6); // 216 points
            var head = new Vector3(0, 18, 0);
            var direction = new Vector3(.35f, .14f, .92f);

            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, body, body.Length, head, direction, out var c0, out float r0), Is.True);

            // Symmetric thin chains/cloth reaching +-70 on both sides (20% of points)
            var symmetric = Join(body,
                Chain(new Vector3(-35, 6, 0), new Vector3(-70, 4, -20), 27),
                Chain(new Vector3(35, 6, 0), new Vector3(70, 4, 20), 27));
            Assert.That(Classify(symmetric, head), Is.EqualTo(PortraitMode.Midpoint));
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, symmetric, symmetric.Length, head, direction, out var cs, out float rs), Is.True);
            Assert.That(rs, Is.EqualTo(r0).Within(r0 * .15f), "symmetric chains must not zoom out Midpoint framing");
            Assert.That(Vector3.Distance(cs, c0), Is.LessThan(r0 * .15f));

            // One-sided long weapon/ribbon/effect reaching +80 on one side (15% of points)
            var oneSided = Join(body, Chain(new Vector3(36, 10, 0), new Vector3(80, 12, 10), 38));
            Assert.That(Classify(oneSided, head), Is.EqualTo(PortraitMode.Midpoint));
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, oneSided, oneSided.Length, head, direction, out var co, out float ro), Is.True);
            Assert.That(ro, Is.EqualTo(r0).Within(r0 * .15f), "one-sided long prop must not zoom out Midpoint framing");
            Assert.That(Vector3.Distance(co, c0), Is.LessThan(r0 * .15f));
        }

        [Test]
        public void QuadrupedWithLongTrailingOutlierStillFramesHeadAndFront()
        {
            var wolf = Box(new Vector3(8, 12, 30), Vector3.zero, per: 6); // 216 points
            var head = new Vector3(0, 10, 14);
            var direction = new Vector3(.82f, .14f, .57f);
            var withTail = Join(wolf, Chain(new Vector3(0, 4, -40), new Vector3(0, 3, -95), 40));

            Assert.That(Classify(withTail, head), Is.EqualTo(PortraitMode.Quadruped));
            Assert.That(PortraitFraming.Fit(PortraitMode.Quadruped, wolf, wolf.Length, head, direction, out var c0, out float r0), Is.True);
            Assert.That(PortraitFraming.Fit(PortraitMode.Quadruped, withTail, withTail.Length, head, direction, out var c1, out float r1), Is.True);
            Assert.That(r1, Is.EqualTo(r0).Within(r0 * .20f), "a far trailing tail/chain must not inflate Quadruped extent");
            Assert.That(Vector3.Distance(c1, c0), Is.LessThan(r0 * .20f));
        }

        [Test]
        public void FrameAllIgnoresFarThinOutliersWhileKeepingFloatingParts()
        {
            // A compact body with a far thin attached effect/chain must not zoom out even in FrameAll.
            var body = Box(new Vector3(16, 18, 14), Vector3.zero, per: 6);
            var head = new Vector3(0, 17, 0);
            var direction = new Vector3(.2f, .14f, .97f);
            var withOutlier = Join(body,
                Chain(new Vector3(-40, 8, 0), new Vector3(-85, 8, 0), 24),
                Chain(new Vector3(40, 8, 0), new Vector3(85, 8, 0), 24));

            Assert.That(PortraitFraming.Fit(PortraitMode.FrameAll, body, body.Length, head, direction, out var c0, out float r0), Is.True);
            Assert.That(PortraitFraming.Fit(PortraitMode.FrameAll, withOutlier, withOutlier.Length, head, direction, out var c1, out float r1), Is.True);
            Assert.That(r1, Is.EqualTo(r0).Within(r0 * .15f), "far thin outliers must not set FrameAll bounds");
            Assert.That(Vector3.Distance(c1, c0), Is.LessThan(r0 * .15f));
        }

        [Test]
        public void CoreCentreAndEdgeCasesStaySafeAndUnbiased()
        {
            // CoreCentre resists an asymmetric far outlier (used by quadruped camera yaw in BattlePortraits.Modes)
            var body = Box(new Vector3(8, 10, 12), new Vector3(10, 0, -5), per: 5);
            var cleanCentre = PortraitFraming.CoreCentre(body, body.Length);
            var withSpike = Join(body, Chain(new Vector3(50, 5, -5), new Vector3(140, 5, -5), 25));
            var spikeCentre = PortraitFraming.CoreCentre(withSpike, withSpike.Length);
            Assert.That(Vector3.Distance(spikeCentre, cleanCentre), Is.LessThan(0.5f));

            // Edge cases: empty, <8 points, coincident points, in-place aliasing when kept<8, and NaN/Infinity points
            var scratch = new Vector3[16];
            Assert.That(PortraitFraming.Core(scratch, 0, scratch, out _), Is.EqualTo(0));
            var few = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward };
            Assert.That(PortraitFraming.Core(few, few.Length, scratch, out _), Is.EqualTo(4));

            var coincident = new Vector3[12];
            for (int i = 0; i < coincident.Length; i++) coincident[i] = new Vector3(3, 4, 5);
            Assert.That(PortraitFraming.Core(coincident, coincident.Length, scratch, out var cMed), Is.EqualTo(12));
            Assert.That(cMed, Is.EqualTo(new Vector3(3, 4, 5)));

            // Small set (10 points) with 6 core + 4 far outliers where kept < 8: in-place must preserve all 10 points uncorrupted
            var inPlace = new Vector3[10];
            for (int i = 0; i < 6; i++) inPlace[i] = new Vector3(i * 0.1f, 0, 0);
            for (int i = 6; i < 10; i++) inPlace[i] = new Vector3(100f + i * 20f, 0, 0);
            var snapshot = (Vector3[])inPlace.Clone();
            int n = PortraitFraming.Core(inPlace, inPlace.Length, inPlace, out _);
            Assert.That(n, Is.EqualTo(10));
            Assert.That(inPlace, Is.EqualTo(snapshot));

            // Non-finite points are excluded cleanly without poisoning median, Measure or Fit
            var withBad = Join(body, new[] { new Vector3(float.NaN, 0, 0), new Vector3(float.PositiveInfinity, 1, 2) });
            int cleanN = PortraitFraming.Core(withBad, withBad.Length, new Vector3[withBad.Length], out var med);
            Assert.That(cleanN, Is.EqualTo(body.Length));
            Assert.That(float.IsFinite(med.x + med.y + med.z), Is.True);
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, withBad, withBad.Length, new Vector3(10, 9, -5), Vector3.forward, out var fc, out float fr), Is.True);
            Assert.That(float.IsFinite(fc.x + fc.y + fc.z + fr), Is.True);
        }

        [Test]
        public void WingedBodyKeepsFullWingspanAndMidpointFraming()
        {
            // Valefor / Bahamut class: dense torso + head with wide connected wings reaching ~3.4x median radius.
            // Core must not amputate the wings and turn a winged silhouette into a tight torso close-up.
            var torso = Box(new Vector3(12, 18, 12), new Vector3(0, 3, 0), per: 5); // 125 points
            var leftWing = new List<Vector3>();
            var rightWing = new List<Vector3>();
            for (int ix = 0; ix < 6; ix++)
                for (int iy = 0; iy < 4; iy++)
                {
                    float x = 7f + ix * 4.8f; // reaches +-31 (~3.4x median radius)
                    float y = 7f + iy * 4.5f;
                    leftWing.Add(new Vector3(-x, y, -2f));
                    rightWing.Add(new Vector3(x, y, -2f));
                }
            var winged = Join(torso, leftWing.ToArray(), rightWing.ToArray());
            var head = new Vector3(0, 20, 4);

            var coreOut = new Vector3[winged.Length];
            int kept = PortraitFraming.Core(winged, winged.Length, coreOut, out _);
            Assert.That(kept, Is.EqualTo(winged.Length), "connected wings within normal reach must stay in the core");

            var shape = PortraitFraming.Measure(winged, winged.Length, head);
            Assert.That(PortraitFraming.Classify(shape), Is.EqualTo(PortraitMode.Midpoint));
            Assert.That(shape.Length, Is.GreaterThan(55f), "full wingspan (~62 units) must not be clipped");
        }

        [Test]
        public void QuadrupedWithNaturalTailKeepsQuadrupedMode()
        {
            // Ixion class: dense horse body + head/legs with a connected tail reaching ~3.0x median radius.
            // Clipping the tail shrinks Length below 1.15 * Height and regresses Quadruped -> Midpoint.
            var body = Box(new Vector3(10, 18, 20), new Vector3(0, 0, 2), per: 5); // 125 points (Length 20, Height 18 -> Midpoint without tail)
            var tail = new List<Vector3>();
            for (int iz = 0; iz < 4; iz++)
                for (int iy = 0; iy < 2; iy++)
                    for (int ix = 0; ix < 2; ix++)
                        tail.Add(new Vector3(-1.5f + ix * 3f, 8f + iy * 4f, -10f - iz * 4.5f)); // reaches z = -23.5 (Length ~35.5 >= 1.15*18)
            var horse = Join(body, tail.ToArray());
            var head = new Vector3(0, 17, 11);

            var coreOut = new Vector3[horse.Length];
            int kept = PortraitFraming.Core(horse, horse.Length, coreOut, out _);
            Assert.That(kept, Is.EqualTo(horse.Length), "a quadruped's natural tail must stay in the core");

            var shape = PortraitFraming.Measure(horse, horse.Length, head);
            Assert.That(PortraitFraming.Classify(shape), Is.EqualTo(PortraitMode.Quadruped),
                $"natural tail must not regress Quadruped into {PortraitFraming.Classify(shape)} ({shape})");
        }

        [Test]
        public void CompactWingedBodyDoesNotFlipFromMidpointToHumanoid()
        {
            // Mindy class: compact upright torso/head (height 11, width 3.5) with wings reaching ~2.8x median radius
            // (total span ~15 > height 11, so B37 classifies her Midpoint). Clipping the wings leaves height 11 > 1.25 * 5
            // and flips her to Humanoid (producing an extreme close-up helmet crop).
            var torso = Box(new Vector3(3.5f, 11f, 3.5f), Vector3.zero, per: 5); // 125 points
            var wings = new List<Vector3>();
            for (int ix = 0; ix < 4; ix++)
                for (int iy = 0; iy < 3; iy++)
                {
                    float x = 3.2f + ix * 1.8f; // reaches +-8.6 (~2.8x median radius)
                    float y = 4.5f + iy * 2.0f;
                    wings.Add(new Vector3(-x, y, -1.5f));
                    wings.Add(new Vector3(x, y, -1.5f));
                }
            var bee = Join(torso, wings.ToArray());
            var head = new Vector3(0, 10.2f, 0.5f);

            var coreOut = new Vector3[bee.Length];
            int kept = PortraitFraming.Core(bee, bee.Length, coreOut, out _);
            Assert.That(kept, Is.EqualTo(bee.Length), "compact insect wings must stay in the core");

            var shape = PortraitFraming.Measure(bee, bee.Length, head);
            Assert.That(PortraitFraming.Classify(shape), Is.EqualTo(PortraitMode.Midpoint),
                $"clipping wings must not flip Midpoint into {PortraitFraming.Classify(shape)} ({shape})");
        }

        [Test]
        public void FitFallbackRunsCoreOnceAndSteadyStateAllocatesZeroBytes()
        {
            // Anima-like 192-point cloud (148 body + 44 far chains) and compact 192-point cloud.
            var body = Box(new Vector3(22, 34, 13), Vector3.zero, per: 6); // 216
            var compact192 = new Vector3[PortraitBody.Most];
            System.Array.Copy(body, compact192, PortraitBody.Most);

            var chains = Join(
                Chain(new Vector3(-32, 4, -20), new Vector3(-88, 2, -90), 11),
                Chain(new Vector3(32, 4, -20), new Vector3(88, 2, -90), 11),
                Chain(new Vector3(-32, 4, 10), new Vector3(-88, 6, 70), 11),
                Chain(new Vector3(32, 4, 10), new Vector3(88, 6, 70), 11));
            var anima192 = new Vector3[PortraitBody.Most];
            System.Array.Copy(body, anima192, 148);
            System.Array.Copy(chains, 0, anima192, 148, 44);

            var head = new Vector3(0, 33, 0);
            var farHead = new Vector3(0, 120, 0); // triggers Humanoid n < 6 fallback to FrameAll
            var dir = new Vector3(.40f, .14f, .90f);

            // Warm-up JIT
            PortraitFraming.Fit(PortraitMode.Humanoid, anima192, anima192.Length, head, dir, out _, out _);
            PortraitFraming.Fit(PortraitMode.Midpoint, compact192, compact192.Length, head, dir, out _, out _);

            // 1. Fit fallback (n < 6 -> FrameAll) must not re-run Core a second time.
            int beforeCalls = PortraitFraming.CoreCalls;
            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, anima192, anima192.Length, farHead, dir, out _, out _), Is.True);
            Assert.That(PortraitFraming.CoreCalls - beforeCalls, Is.EqualTo(1), "Fit fallback must reuse already-computed Core points");

            // 1b. Quadruped single-pass path (Core -> MeanPoint -> FitCore) matches CoreCentre + Fit while calling Core once.
            var quadScratch = (Vector3[])anima192.Clone();
            beforeCalls = PortraitFraming.CoreCalls;
            int coreN = PortraitFraming.Core(quadScratch, quadScratch.Length, quadScratch, out _);
            var singleMid = PortraitFraming.MeanPoint(quadScratch, coreN);
            Assert.That(PortraitFraming.FitCore(PortraitMode.Quadruped, quadScratch, coreN, head, dir, out var singleC, out float singleR), Is.True);
            Assert.That(PortraitFraming.CoreCalls - beforeCalls, Is.EqualTo(1), "single-pass Quadruped framing must call Core once");
            Assert.That(singleMid, Is.EqualTo(PortraitFraming.CoreCentre(anima192, anima192.Length)));
            Assert.That(PortraitFraming.Fit(PortraitMode.Quadruped, anima192, anima192.Length, head, dir, out var refC, out float refR), Is.True);
            Assert.That(singleC, Is.EqualTo(refC));
            Assert.That(singleR, Is.EqualTo(refR));

            // 2. Measure per-portrait-update cost and verify strictly 0 B allocated (including 320-point rigid boxes).
            var rigid320 = new Vector3[320];
            for (int i = 0; i < rigid320.Length; i++) rigid320[i] = compact192[i % compact192.Length];

            const int rounds = 200;
            long b0 = System.GC.GetAllocatedBytesForCurrentThread();
            var swFast = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < rounds; i++)
                PortraitFraming.Fit(PortraitMode.Midpoint, compact192, compact192.Length, head, dir, out _, out _);
            swFast.Stop();
            var swSlow = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < rounds; i++)
                PortraitFraming.Fit(PortraitMode.Humanoid, anima192, anima192.Length, head, dir, out _, out _);
            swSlow.Stop();
            PortraitFraming.Fit(PortraitMode.Midpoint, rigid320, rigid320.Length, head, dir, out _, out _);
            long alloc = System.GC.GetAllocatedBytesForCurrentThread() - b0;

            double fastUs = swFast.Elapsed.TotalMilliseconds * 1000.0 / rounds;
            double slowUs = swSlow.Elapsed.TotalMilliseconds * 1000.0 / rounds;
            Debug.Log($"ffx portraits perf: Fit 192pt fast={fastUs:F1}us/call slow(outliers)={slowUs:F1}us/call alloc={alloc}B");

            Assert.That(alloc, Is.EqualTo(0L), "steady-state portrait Core+Fit must allocate 0 bytes (up to 320 points)");
        }
    }
}
