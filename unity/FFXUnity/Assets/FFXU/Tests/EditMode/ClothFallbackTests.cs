// FFXU (lane B194, hd-sleeves): the C# cloth for surfaces the game leaves unsimulated (ClothFallback): it hangs,
// follows its pins, keeps its length, stays out of the body, holds when paused, snaps on warps, agrees across frame
// rates and game speeds, and (with FFXU_HD_CENSUS_DIR) covers every cloth part of c001..c008 and c101..c108.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothFallbackTests
    {
        private readonly List<GameObject> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _made.Clear();
            ClothFallback.ClearCaches();
            ModelRetarget.ClearCache();
            HighDetailClothRetarget.ClearCache();
        }

        /// <summary>
        /// A horizontal sheet <paramref name="w"/> × <paramref name="h"/> slots in bind space (x across, z out from the
        /// body, spacing 1): row 0 pinned (red 0.2, as the exporter marks the skinned rows), the rest free (red 1). It
        /// sticks straight out in its bind pose, as Yuna's sleeves do.
        /// </summary>
        private static ClothFallback.Topology Sheet(int w, int h, bool pins = true, Vector3[]? origins = null)
        {
            var verts = new List<Vector3>();
            var u = new List<float>();
            var red = new List<float>();
            var weights = new BoneWeight[w * h];
            for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                verts.Add(new Vector3(c, 0f, r));
                u.Add(10 + r * w + c); // surface First = 10
                red.Add(pins && r == 0 ? 0.2f : 1f);
                weights[r * w + c] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < h; r++)
            for (int c = 0; c + 1 < w; c++)
            {
                int a = r * w + c, b = a + 1, d = a + w, e = d + 1;
                tris.Add(a); tris.Add(d); tris.Add(b);
                tris.Add(b); tris.Add(d); tris.Add(e);
            }
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, w * h, origins);
            Assert.IsNotNull(t);
            return t!;
        }

        private ClothFallback.State Rig(ClothFallback.Topology t, out Transform bone, ClothFallback.Capsule[]? caps = null,
            ClothFallback.Box[]? boxes = null)
        {
            var go = new GameObject("cloth-bone");
            _made.Add(go);
            bone = go.transform;
            var st = new ClothFallback.State
            {
                Topo = t,
                Bones = new[] { bone },
                Bindposes = new[] { Matrix4x4.identity },
                Capsules = caps ?? Array.Empty<ClothFallback.Capsule>(),
                Boxes = boxes ?? Array.Empty<ClothFallback.Box>(),
            };
            ClothFallback.Allocate(st);
            return st;
        }

        private static void Step(ClothFallback.State st, float dt, bool snap = false)
        {
            Assert.IsTrue(ClothFallback.SkinNow(st));
            ClothFallback.Advance(st, dt, snap);
        }

        private static float MaxEdgeStretch(ClothFallback.State st)
        {
            var t = st.Topo!;
            float most = 0f;
            for (int e = 0; e < t.EdgeA.Length; e++)
                most = Mathf.Max(most, Vector3.Distance(st.X[t.EdgeA[e]], st.X[t.EdgeB[e]]) / (t.EdgeLen[e] * st.Scale));
            return most;
        }

        [Test]
        public void ASheetModelledStickingOutHangsUnderGravityWithoutStretching()
        {
            var t = Sheet(4, 5);
            Assert.AreEqual(4, t.Pins);
            Assert.AreEqual(16, t.Free);
            var st = Rig(t, out _);
            for (int f = 0; f < 120; f++) Step(st, 1f / 60f);
            for (int i = 0; i < t.Count; i++)
            {
                if (t.Pinned[i]) { Assert.That(Vector3.Distance(st.X[i], t.Rest[i]), Is.LessThan(1e-4f), $"pin {i} kept"); continue; }
                int row = i / 4;
                // a row r away from the pins hangs most of its length below them (bind pose: y 0, z r)
                Assert.That(st.X[i].y, Is.LessThan(-0.7f * row), $"slot {i} (row {row}) hangs: {st.X[i]}");
                Assert.That(Vector3.Distance(st.X[i], st.X[t.Anchor[i]]), Is.LessThanOrEqualTo(t.TetherLen[i] * 1.031f));
            }
            Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f), "edges keep their length");
        }

        [Test]
        public void PinsFollowTheSkinAndTheClothSwingsBackToRest()
        {
            var t = Sheet(3, 4);
            var st = Rig(t, out var bone);
            for (int f = 0; f < 90; f++) Step(st, 1f / 60f);
            Vector3 restTip = st.X[t.Count - 1];
            // walk 6 units along x in half a second, then stand
            float trail = 0f;
            for (int f = 0; f < 30; f++)
            {
                bone.position += new Vector3(0.2f, 0, 0);
                Step(st, 1f / 60f);
                trail = Mathf.Max(trail, restTip.x - (st.X[t.Count - 1].x - bone.position.x));
                for (int i = 0; i < t.Count; i++)
                    if (t.Pinned[i]) Assert.That(Vector3.Distance(st.X[i], st.Skin[i]), Is.LessThan(1e-4f));
            }
            // the hem trails the walk (a pendulum: it swings back, then forward again)
            TestContext.WriteLine($"largest trail {trail:F2} units");
            Assert.That(trail, Is.GreaterThan(0.3f), "the hem trails");
            for (int f = 0; f < 240; f++) Step(st, 1f / 60f);
            Assert.That(Vector3.Distance(st.X[t.Count - 1] - bone.position, restTip), Is.LessThan(0.25f), "settles back");
            Assert.That(st.MaxSpeed, Is.LessThan(2f), "at rest");
        }

        [Test]
        public void TheClothStaysOutOfTheBodyCapsules()
        {
            var t = Sheet(5, 6);
            // a torso capsule right below the pins, under where the sheet falls (it starts clear of the bind pose)
            var cap = new ClothFallback.Capsule(0, new Vector3(-2f, -4f, 1.0f), new Vector3(6f, -4f, 1.0f), 1.2f);
            var st = Rig(t, out var bone, new[] { cap });
            Assert.That(st.CapsuleRadius[0], Is.EqualTo(1.2f).Within(1e-4f), "the bind pose is clear of it");
            for (int f = 0; f < 180; f++)
            {
                bone.position = new Vector3(0f, 0f, 0.5f * Mathf.Sin(f * 0.1f));
                Step(st, 1f / 60f);
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Pinned[i]) continue;
                    float d = ClothFallback.DistanceToSegment(st.X[i], st.CapA[0], st.CapB[0]);
                    Assert.That(d, Is.GreaterThan(1.2f - 0.1f), $"frame {f} slot {i} inside the body ({d:F3})");
                }
            }
        }

        [Test]
        public void ACapsuleTheBindPoseSitsInsideShrinksForThatSurface()
        {
            var t = Sheet(3, 3);
            var caps = new[]
            {
                new ClothFallback.Capsule(0, new Vector3(0, 0.5f, 1), new Vector3(2, 0.5f, 1), 2f),   // around the sleeve
                new ClothFallback.Capsule(0, new Vector3(0, 0.1f, 2), new Vector3(2, 0.1f, 2), 2f),   // through it
            };
            var r = ClothFallback.SurfaceRadii(t, caps);
            Assert.That(r[0], Is.LessThan(0.5f).And.GreaterThan(0.4f), "shrunk to clear the slots");
            Assert.AreEqual(0f, r[1], "a capsule through the cloth is dropped");
        }

        /// <summary>
        /// Lane B551: a body bone that is no tube (a slab: a chest, a pelvis, a head) gets a box fitted to its vertices,
        /// and a sheet that falls against it stays outside it. Before the boxes such a bone had no collider at all
        /// (Tidus's hood and collar ride on his chest), and the sheet sank into the slab: the second half of this test
        /// is that same sheet on the same slab with no collider, and it is inside.
        /// </summary>
        [Test]
        public void ASlabBoneGetsABoxThatKeepsTheClothOutOfIt()
        {
            // a slab of body vertices on bone 0 behind the sheet: 9 wide (x), 7 tall (y), 1 thick (z). It is a slab, not a
            // tube: its vertices lie far from any one axis (85th percentile 1.69 x the median), so it takes a box.
            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var body = new List<bool>();
            for (int ix = 0; ix <= 36; ix++)
            for (int iy = 0; iy <= 28; iy++)
            for (int iz = 0; iz <= 4; iz++)
            {
                verts.Add(new Vector3(-1f + ix * 0.25f, -6f + iy * 0.25f, -1.5f + iz * 0.25f));
                weights.Add(new BoneWeight { boneIndex0 = 0, weight0 = 1f });
                body.Add(true);
            }
            var fitted = ClothFallback.FitBody(verts, weights.ToArray(), body.ToArray(), 1);
            Assert.AreEqual(0, fitted.Capsules.Length, "a slab is no tube: no capsule");
            Assert.AreEqual(1, fitted.Boxes.Length, "the slab gets a box");
            var box = fitted.Boxes[0];
            var halves = new[] { box.Half.x, box.Half.y, box.Half.z };
            Array.Sort(halves);
            Assert.That(halves[2], Is.EqualTo(4.5f).Within(0.2f), "the box is as wide as the slab");
            Assert.That(halves[1], Is.EqualTo(3.5f).Within(0.2f), "... as deep");
            Assert.That(halves[0], Is.EqualTo(0.5f).Within(0.05f), "... and as thick");

            // the sheet's bind pose sticks out in front of the slab (the pins at z 0, the slab's front face at z -0.5);
            // under gravity it swings down and back against that face
            var t = Sheet(5, 6);
            var st = Rig(t, out var bone, fitted.Capsules, fitted.Boxes);
            Assert.That(st.BoxHalf[0].x, Is.GreaterThan(0f), "the bind pose is clear of the box: it is kept");
            // the same sheet on the same slab with no collider at all (the bug)
            var plain = Rig(t, out var bone2);
            int inside = 0, insidePlain = 0;
            float deepest = float.MinValue;
            for (int f = 0; f < 240; f++)
            {
                Vector3 at = new Vector3(0f, 0f, 0.5f * Mathf.Sin(f * 0.1f));
                bone.position = at;
                Step(st, 1f / 60f);
                bone2.position = at;
                Step(plain, 1f / 60f);
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Pinned[i]) continue;
                    if (Inside(st, i, 0.05f)) inside++;
                    if (InBox(plain.X[i] - at - box.Center, box, 0.05f)) insidePlain++;
                    Vector3 d = st.X[i] - st.BoxC[0];
                    float depth = Mathf.Min(st.BoxH[0].x - Mathf.Abs(Vector3.Dot(d, st.BoxU[0])),
                        Mathf.Min(st.BoxH[0].y - Mathf.Abs(Vector3.Dot(d, st.BoxV[0])), st.BoxH[0].z - Mathf.Abs(Vector3.Dot(d, st.BoxW[0]))));
                    deepest = Mathf.Max(deepest, depth);
                }
            }
            TestContext.WriteLine($"box centre {box.Center}, axes {box.U} {box.V} {box.W}, halves {box.Half}");
            TestContext.WriteLine($"free slots inside the slab over 240 frames: with the box {inside}, without a collider {insidePlain}; "
                + $"the deepest a free slot with the box gets is {deepest:F3} inside it");
            Assert.AreEqual(0, inside, "the cloth stays out of the slab");
            Assert.That(insidePlain, Is.GreaterThan(0), "without a collider the cloth sinks into the slab");
        }

        /// <summary>
        /// Lane B551: the box a slot collides with is its faces plus the collision margin. A sheet modelled a hair
        /// outside a face (inside the margin, as Tidus's hood is modelled against his back) must not be pushed off
        /// the body on its first step: the face comes in to 0.95 of the slot's distance from the centre less the
        /// margin, so the slot is outside the box it collides with.
        /// </summary>
        [Test]
        public void ASheetModelledAWhiskerOutsideASlabFaceIsNotPushedOffIt()
        {
            // a vertical sheet hanging 0.03 in front of a slab's front face (z -0.5): inside the 0.08 margin
            int w = 5, h = 6;
            var verts = new List<Vector3>();
            var u = new List<float>();
            var red = new List<float>();
            var weights = new BoneWeight[w * h];
            for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                verts.Add(new Vector3(c, -r, -0.47f));
                u.Add(10 + r * w + c);
                red.Add(r == 0 ? 0.2f : 1f);
                weights[r * w + c] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < h; r++)
            for (int c = 0; c + 1 < w; c++)
            {
                int a = r * w + c, b = a + 1, d = a + w, e = d + 1;
                tris.Add(a); tris.Add(d); tris.Add(b);
                tris.Add(b); tris.Add(d); tris.Add(e);
            }
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, w * h);
            Assert.IsNotNull(t);
            var box = new ClothFallback.Box(0, new Vector3(2f, -3f, -1f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(4.5f, 3.5f, 0.5f));
            var st = Rig(t!, out _, null, new[] { box });
            float face = st.BoxCenter[0].z + st.BoxHalf[0].z;
            TestContext.WriteLine($"front face at z {face:F4} (the slab's own is at -0.5), the sheet at -0.47, the margin {ClothFallback.CollisionMargin}");
            Assert.That(face + ClothFallback.CollisionMargin, Is.LessThan(-0.47f), "the face plus the margin is under the sheet");
            // gravity stretches the hanging sheet a little down its own plane (y); the box would push it off the
            // face (z), and nothing else moves it in z
            float off = 0f, sag = 0f;
            for (int f = 0; f < 120; f++)
            {
                Step(st, 1f / 60f);
                for (int i = 0; i < t!.Count; i++)
                {
                    off = Mathf.Max(off, Mathf.Abs(st.X[i].z - t.Rest[i].z));
                    sag = Mathf.Max(sag, t.Rest[i].y - st.X[i].y);
                }
            }
            TestContext.WriteLine($"after 120 still frames the furthest any slot is off the face (z): {off:F4}; the sheet sags {sag:F4} down its own plane");
            Assert.That(off, Is.LessThan(0.01f), "no slot is pushed off the face");
        }

        /// <summary>True when slot <paramref name="i"/> is inside the surface's first box by more than <paramref name="slack"/> on every axis.</summary>
        private static bool Inside(ClothFallback.State st, int i, float slack)
        {
            Vector3 d = st.X[i] - st.BoxC[0];
            return Mathf.Abs(Vector3.Dot(d, st.BoxU[0])) < st.BoxH[0].x - slack
                && Mathf.Abs(Vector3.Dot(d, st.BoxV[0])) < st.BoxH[0].y - slack
                && Mathf.Abs(Vector3.Dot(d, st.BoxW[0])) < st.BoxH[0].z - slack;
        }

        /// <summary>True when a point in the box's bone space is inside <paramref name="box"/> by more than <paramref name="slack"/> on every axis.</summary>
        private static bool InBox(Vector3 d, ClothFallback.Box box, float slack)
        {
            return Mathf.Abs(Vector3.Dot(d, box.U)) < box.Half.x - slack
                && Mathf.Abs(Vector3.Dot(d, box.V)) < box.Half.y - slack
                && Mathf.Abs(Vector3.Dot(d, box.W)) < box.Half.z - slack;
        }

        /// <summary>
        /// Lane B551: a box that a free slot of the bind pose lies inside (its faces plus the collision margin)
        /// shrinks for that surface, as a capsule does: the slot leaves through the face it is nearest to, and that
        /// face comes in to 0.95 of its distance from the centre less the margin, so no slot of the bind pose is
        /// inside the box it collides with. The other faces stay. A box that would shrink below a fifth on an axis,
        /// or whose face would cross the centre, is dropped.
        /// </summary>
        [Test]
        public void ABoxTheBindPoseSitsInsideShrinksForThatSurface()
        {
            var t = Sheet(5, 6); // free slots at x 0..4, y 0, z 1..5
            var boxes = new[]
            {
                // under the sheet's plane and wide: every free slot is inside it and nearest to its top face
                new ClothFallback.Box(0, new Vector3(2f, -0.3f, 2.5f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(10f, 1f, 10f)),
                // the same box moved back: the far rows are nearest to the front face, the near rows to the top
                new ClothFallback.Box(0, new Vector3(2f, -0.3f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(10f, 1f, 10f)),
                // a box the whole part's middle lies in: both side faces come in to the slots, and it is dropped
                new ClothFallback.Box(0, new Vector3(2f, 0f, 3f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(10f, 1f, 10f)),
            };
            var (centers, halves) = ClothFallback.SurfaceBoxes(t, boxes);
            Assert.That(halves[0].x, Is.GreaterThan(0f), "the first box is kept");
            // the top face is 0.95 of the slots' height above the centre less the margin: just under the sheet; nothing else moved
            Assert.That(centers[0].y + halves[0].y, Is.EqualTo(-0.3f + 0.95f * 0.3f - ClothFallback.CollisionMargin).Within(1e-4f), "the top face came in to the slots");
            Assert.That(centers[0].y - halves[0].y, Is.EqualTo(-1.3f).Within(1e-4f), "the bottom face did not move");
            Assert.That(centers[0].x + halves[0].x, Is.EqualTo(12f).Within(1e-4f), "nor the sides");
            Assert.That(centers[0].z - halves[0].z, Is.EqualTo(-7.5f).Within(1e-4f));
            // the second box: its front face came in to the nearest row that is nearer to it than to the top (z = 4)
            Assert.That(centers[1].z + halves[1].z, Is.EqualTo(0.95f * 4f - ClothFallback.CollisionMargin).Within(1e-4f), "the front face came in to the far rows");
            Assert.That(centers[1].z - halves[1].z, Is.EqualTo(-10f).Within(1e-4f), "the back face did not move");
            Assert.That(centers[1].y + halves[1].y, Is.EqualTo(-0.3f + 0.95f * 0.3f - ClothFallback.CollisionMargin).Within(1e-4f), "the top face came in to the near rows");
            for (int b = 0; b < 2; b++)
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    Assert.IsFalse(InBox(t.Rest[i] - centers[b], new ClothFallback.Box(0, centers[b], Vector3.right, Vector3.up, Vector3.forward, halves[b]), -ClothFallback.CollisionMargin),
                        $"slot {i} of the bind pose is outside box {b} and its margin");
                }
            Assert.AreEqual(0f, halves[2].x, "a box the part's middle lies in is dropped");
        }

        /// <summary>
        /// The warp rule (<see cref="ClothFallback.PinJumpBind"/>): a frame snaps when a pin moved more than
        /// max(4, 600 × game dt) bind units, dt the frame's elapsed game time before the step cap; paused, more than 40.
        /// Asserted at the boundary in both solvers: a 343 ms stall (as in kino07, under the cut) allows 205.8 units,
        /// so a 200-unit move (583 units/s of game time) keeps simulating and a 212-unit one (618 units/s) snaps. A
        /// chocobo-fast 400 units/s at 60 fps (6.7 per frame) never snaps; a 15-unit teleport in one 60 fps frame does.
        /// </summary>
        [Test]
        public void TheWarpRuleIsPinSpeedOverGameTime()
        {
            Assert.That(ClothFallback.PinJumpBind(0.343f), Is.EqualTo(205.8f).Within(0.01f));
            Assert.That(ClothFallback.PinJumpBind(1f / 60f), Is.EqualTo(10f).Within(0.01f));
            Assert.That(ClothFallback.PinJumpBind(1f / 1000f), Is.EqualTo(ClothFallback.PinJumpMinBind));
            Assert.That(ClothFallback.PinJumpBind(0f), Is.EqualTo(ClothFallback.TeleportBind), "paused: the fixed warp");

            bool Snaps(float stallMove, float dt)
            {
                var t = Sheet(3, 5);
                var managed = Rig(t, out var boneA);
                var burst = Rig(t, out var boneB);
                for (int f = 0; f < 30; f++)
                {
                    // a chocobo-fast run: 400 units/s
                    boneA.position = boneB.position = new Vector3(f * 400f / 60f, 0f, 0f);
                    Step(managed, 1f / 60f);
                    JobStep(burst, 1f / 60f);
                    Assert.IsFalse(f > 0 && (managed.Snapped || burst.Snapped), $"frame {f}: 400 units/s does not snap");
                }
                boneA.position += new Vector3(stallMove, 0f, 0f); boneB.position = boneA.position;
                Step(managed, dt);
                JobStep(burst, dt);
                Assert.AreEqual(managed.Snapped, burst.Snapped, "both solvers apply the same rule");
                Assert.That(burst.PinMove, Is.EqualTo(managed.PinMove).Within(1e-3f));
                Assert.That(managed.PinMove, Is.EqualTo(stallMove).Within(0.01f));
                foreach (var st in new[] { managed, burst })
                    for (int i = 0; i < t.Count; i++) Assert.IsTrue(float.IsFinite(st.X[i].x), "finite either way");
                if (managed.Snapped)
                    foreach (var st in new[] { managed, burst }) Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f), "a snap starts clean");
                return managed.Snapped;
            }
            Assert.IsFalse(Snaps(200f, 0.343f), "a 343 ms stall, 200 units (583/s): simulated");
            Assert.IsTrue(Snaps(212f, 0.343f), "a 343 ms stall, 212 units (618/s): snaps");
            Assert.IsFalse(Snaps(9.5f, 1f / 60f), "one 60 fps frame, 9.5 units (570/s): simulated");
            Assert.IsTrue(Snaps(15f, 1f / 60f), "one 60 fps frame, 15 units (900/s): a teleport, snaps");
        }

        [Test]
        public void PausedHoldsAndAWarpSnapsWithoutStretch()
        {
            var t = Sheet(3, 4);
            var st = Rig(t, out var bone);
            for (int f = 0; f < 60; f++) Step(st, 1f / 60f);
            var held = (Vector3[])st.X.Clone();
            for (int f = 0; f < 30; f++) Step(st, 0f);
            for (int i = 0; i < t.Count; i++) Assert.AreEqual(held[i], st.X[i], $"slot {i} holds while paused");
            Assert.IsFalse(st.Snapped);
            bone.position += new Vector3(500f, 0f, 0f);
            Step(st, 1f / 60f);
            Assert.IsTrue(st.Snapped, "a warp starts again");
            Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f));
            for (int i = 0; i < t.Count; i++) Assert.That(Vector3.Distance(st.X[i], bone.position), Is.LessThan(10f));
            Step(st, 1f / 60f, snap: true);
            Assert.IsTrue(st.Snapped, "a cut starts again");
        }

        /// <summary>The same 2 s of game time (a sway, then a stop) at 30/60/144 fps and ×1/×2/×4 ends in the same place.</summary>
        [Test]
        public void FrameRateAndGameSpeedAgree()
        {
            var t = Sheet(3, 5);
            var ends = new List<(string Name, Vector3[] X)>();
            foreach (var (fps, speed) in new[] { (60, 1), (30, 1), (144, 1), (60, 2), (60, 4), (30, 4) })
            {
                var st = Rig(t, out var bone);
                float dt = speed / (float)fps;
                int frames = Mathf.RoundToInt(2f / dt);
                for (int f = 0; f <= frames; f++)
                {
                    float time = f * dt;
                    bone.position = new Vector3(time < 1f ? 2f * Mathf.Sin(time * 2f * Mathf.PI) : 0f, 0f, 0f);
                    Step(st, f == 0 ? 0f : dt);
                    Assert.That(MaxEdgeStretch(st), Is.LessThan(1.15f), $"{fps} fps ×{speed} frame {f}");
                }
                ends.Add(($"{fps} fps ×{speed}", (Vector3[])st.X.Clone()));
            }
            for (int k = 1; k < ends.Count; k++)
            {
                float most = 0f;
                for (int i = 0; i < t.Count; i++) most = Mathf.Max(most, Vector3.Distance(ends[0].X[i], ends[k].X[i]));
                TestContext.WriteLine($"{ends[k].Name} vs {ends[0].Name}: {most:F3} units");
                Assert.That(most, Is.LessThan(0.35f), $"{ends[k].Name} ends {most:F3} units from {ends[0].Name}");
            }
        }

        /// <summary>
        /// Host stalls (frames of 0.1-0.3 s, below a cut) never step more than <see cref="ClothFallback.MaxStepSeconds"/>:
        /// the substeps stay at most 1/60 s, so the cloth hangs where a smooth 60 fps run leaves it and nothing stretches.
        /// </summary>
        [Test]
        public void StallFramesStepAtMostTheSubstepCap()
        {
            Assert.AreEqual(ClothFallback.MaxStepSeconds, ClothFallback.StepSeconds(0.3f));
            Assert.AreEqual(0.05f, ClothFallback.StepSeconds(0.05f));
            Assert.AreEqual(0f, ClothFallback.StepSeconds(-1f));
            Assert.That(ClothFallback.MaxStepSeconds, Is.LessThan(ClothFallback.CutSeconds));
            var t = Sheet(3, 5);
            var smooth = Rig(t, out var b1);
            var stalled = Rig(t, out var b2);
            for (int f = 0; f < 240; f++) Step(smooth, 1f / 60f);
            for (int f = 0; f < 16; f++)
            {
                Step(stalled, 0.3f);
                Assert.That(MaxEdgeStretch(stalled), Is.LessThan(1.15f), $"stall frame {f}");
            }
            float most = 0f;
            for (int i = 0; i < t.Count; i++) most = Mathf.Max(most, Vector3.Distance(smooth.X[i], stalled.X[i]));
            Assert.That(most, Is.LessThan(0.35f), $"stalled run hangs {most:F3} units from the smooth one");
            JobStep(stalled, 0.3f);
            Assert.That(MaxEdgeStretch(stalled), Is.LessThan(1.15f), "the job caps the step too");
        }

        /// <summary>A 0.5 s frame (a host stall below none of the caps) never integrates more than 1/60 s at once.</summary>
        [Test]
        public void AHalfSecondFrameNeverStepsMoreThanASixtieth()
        {
            foreach (float dt in new[] { 0.5f, 0.3f, 0.134f, 1f / 30f, 1f / 144f })
            {
                float sim = ClothFallback.StepSeconds(dt);
                int steps = ClothFallback.Substeps(sim);
                Assert.That(sim / steps, Is.LessThanOrEqualTo(ClothFallback.MaxSubstep + 1e-6f), $"{dt} s frame: {steps} × {sim / steps:F4} s");
                Assert.That(steps, Is.LessThanOrEqualTo(ClothFallback.MaxSubsteps));
            }
            Assert.AreEqual(ClothFallback.MaxStepSeconds, ClothFallback.StepSeconds(0.5f), "0.5 s simulates the capped time; the rest is dropped");
        }

        /// <summary>
        /// Off screen then back (ClothView stops a skipped surface; its next frame starts again): the restart, after the
        /// body moved far while unseen, settles in that one frame without stretch or flying slots.
        /// </summary>
        [Test]
        public void ComingBackOnScreenSettlesInOneFrame()
        {
            var t = Sheet(3, 5);
            var st = Rig(t, out var bone);
            for (int f = 0; f < 60; f++) Step(st, 1f / 60f);
            st.Running = false;                      // skipped: off screen
            bone.position += new Vector3(30f, 0f, 5f);  // walked on while unseen
            JobStep(st, 1f / 60f, reentry: true);
            Assert.IsTrue(st.Snapped, "the first frame back starts again");
            // a hard gate on the first drawn frame (not a share of edges): one popping surface is visible
            Assert.That(MaxEdgeStretch(st), Is.LessThanOrEqualTo(1.5f));
            Assert.That(st.MaxStretch, Is.LessThanOrEqualTo(1.5f), "the solver's own measure agrees");
            Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f));
            Assert.That(st.MaxSpeed, Is.LessThan(1f), "a restart has no velocity");
            for (int i = 0; i < t.Count; i++) Assert.That(Vector3.Distance(st.X[i], bone.position), Is.LessThan(10f), $"slot {i} hangs at the body");
            JobStep(st, 1f / 60f);
            Assert.IsFalse(st.Snapped);
            Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f), "the frame after keeps its length");
        }

        /// <summary>One frame through the Burst job, as ClothView steps it.</summary>
        internal static void JobStep(ClothFallback.State st, float dt, bool snap = false, bool reentry = false, uint update = 0, int room = 0)
        {
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            Assert.IsTrue(ClothFallback.PoseNow(st));
            bool start = snap || !st.Running || !st.HasSkinPrev;
            ClothFallbackJob.Batch.Add(st); ClothFallbackJob.BatchDt.Add(dt); ClothFallbackJob.BatchStart.Add(start); ClothFallbackJob.BatchFresh.Add(reentry);
            ClothFallbackJob.Run(results, update, room);
            Assert.AreEqual(0, results[0].Status & ClothFallbackJob.SkinBad);
            ClothFallback.AfterJob(st, results[0], start, update, reentry, room);
        }

        /// <summary>
        /// Back on screen after the game last drew the character (it kept the game's cloth then): those texels are from
        /// before the cull and somewhere else, so the restart settles from this frame's skin, not from them.
        /// </summary>
        [Test]
        public void ComingBackOnScreenIgnoresOldGameCloth()
        {
            var t = Sheet(3, 5);
            var st = Rig(t, out var bone);
            for (int f = 0; f < 60; f++) Step(st, 1f / 60f);
            // the game's cloth of 2 updates ago (within the usual 3-update grace), 200 units from where the body is now
            var far = new Vector4[2 * t.Count];
            for (int i = 0; i < t.Count; i++)
            {
                var g = new Vector4(st.X[i].x - 200f, st.X[i].y, st.X[i].z, 1f);
                far[2 * i] = g; far[2 * i + 1] = g;
            }
            st.GameCur = new Vector4[t.Count]; st.GamePrev = new Vector4[t.Count];
            for (int i = 0; i < t.Count; i++) { st.GameCur[i] = far[2 * i + 1]; st.GamePrev[i] = far[2 * i]; }
            st.GameUpdate = 98; st.HasGame = true;
            st.Running = false;
            JobStep(st, 1f / 60f, reentry: true, update: 100);
            Assert.IsTrue(st.Snapped);
            for (int i = 0; i < t.Count; i++)
                Assert.That(Vector3.Distance(st.X[i], bone.position), Is.LessThan(10f), $"slot {i} settles at the body, not at the old cloth");
            Assert.That(st.MaxStretch, Is.LessThanOrEqualTo(1.5f));
            Assert.IsFalse(st.StartedFromGame, "back on screen: the game's texels of 2 updates ago are not used");

            // a plain restart (a cut while drawn) still starts from the same texels: within the 3-update grace it takes
            // the game's cloth, and its tethers pull it back to the body in the few reconcile steps
            st.Running = false;
            JobStep(st, 1f / 60f, update: 100);
            Assert.IsTrue(st.Snapped);
            Assert.IsTrue(st.StartedFromGame, "a cut while drawn starts from the game's cloth of 2 updates ago");
            for (int i = 0; i < t.Count; i++)
                Assert.That(Vector3.Distance(st.X[i], bone.position), Is.LessThan(10f), $"slot {i} is held by its tether");

            // and a game update older than the grace is not used even then
            st.Running = false;
            JobStep(st, 1f / 60f, update: 102);
            Assert.IsFalse(st.StartedFromGame, "texels 4 updates old are past the grace");

            // back on screen in the update the game wrote them: those texels are used
            st.Running = false;
            JobStep(st, 1f / 60f, reentry: true, update: 98);
            Assert.IsTrue(st.StartedFromGame, "back on screen: this update's game cloth is used");
        }

        /// <summary>
        /// Review B194 (1): when the game takes a surface back it restarts its cloth from the bind pose, so its texels
        /// during the hand-off are not where the cloth hangs. A re-cull within the hand-off settles from the skin; the
        /// game's texels are kept for a later restart only once it held the surface through the whole hand-off.
        /// </summary>
        [Test]
        public void ARecullDuringTheHandoffDoesNotStartFromTheGamesRestart()
        {
            var t = Sheet(3, 5);
            // the game's restart: the bind pose, sticking straight out (y 0) where the C# cloth hangs
            var bindPose = new Vector4[2 * t.Count];
            for (int i = 0; i < t.Count; i++) bindPose[2 * i] = bindPose[2 * i + 1] = new Vector4(t.Rest[i].x, t.Rest[i].y, t.Rest[i].z, 1f);
            ClothFallback.State Hanging(out ClothView.Binding item)
            {
                var st = Rig(t, out _);
                for (int f = 0; f < 60; f++) Step(st, 1f / 60f);
                st.LastFrame = 59;
                item = new ClothView.Binding { Fallback = st };
                return st;
            }

            var a = Hanging(out var itemA);
            var texels = (Vector4[])bindPose.Clone();
            Assert.IsTrue(ClothFallback.GameDrew(itemA, 100, texels, 0, t.Count, 60), "the hand-off blends");
            Assert.AreEqual(ClothFallback.HandoffUpdates, itemA.Handoff);
            Assert.IsFalse(a.Running);
            Assert.IsFalse(a.HasGame, "the game's bind-pose restart is not kept");
            texels = (Vector4[])bindPose.Clone();
            ClothFallback.GameDrew(itemA, 101, texels, 0, t.Count, 61);
            Assert.IsFalse(a.HasGame, "still in the hand-off");
            // culled again 2 updates in: restarts within the usual 3-update grace, but has no game texels to start from
            JobStep(a, 1f / 60f, update: 102);
            Assert.IsTrue(a.Snapped);
            Assert.IsFalse(a.StartedFromGame, "a re-cull in the hand-off settles from the skin");
            for (int i = 0; i < t.Count; i++)
            {
                if (t.Pinned[i]) continue;
                int row = i / 3;
                Assert.That(a.X[i].y, Is.LessThan(-0.5f * row), $"slot {i} (row {row}) hangs, not the game's bind pose: {a.X[i]}");
            }

            // held through the whole hand-off: the game's texels are kept again
            var b = Hanging(out var itemB);
            for (uint u = 100; u <= 100 + ClothFallback.HandoffUpdates; u++)
            {
                texels = (Vector4[])bindPose.Clone();
                bool blended = ClothFallback.GameDrew(itemB, u, texels, 0, t.Count, (int)(u - 40));
                bool last = u == 100 + ClothFallback.HandoffUpdates;
                Assert.AreEqual(!last, blended, $"update {u}");
                Assert.AreEqual(last, b.HasGame, $"update {u}: kept only after the hand-off");
            }
            Assert.AreEqual(0, itemB.Handoff);
            Assert.AreEqual(100u + ClothFallback.HandoffUpdates, b.GameUpdate);
        }

        /// <summary>
        /// The wild-slot measure is slip: a slot's speed against its anchor pin's skin. A body carried at 500 units/s
        /// (a run in a scene event read ~550) moves every slot that fast, but nothing slips; both solvers agree.
        /// </summary>
        [Test]
        public void ABodyRunningFastIsNotAWildSlot()
        {
            var t = Sheet(3, 5);
            var managed = Rig(t, out var boneA);
            var burst = Rig(t, out var boneB);
            float speed = 0f, slip = 0f;
            for (int f = 0; f < 90; f++)
            {
                boneA.position = boneB.position = new Vector3(f * 500f / 60f, 0f, 0f);
                Step(managed, 1f / 60f);
                JobStep(burst, 1f / 60f);
                Assert.IsFalse(f > 0 && (managed.Snapped || burst.Snapped), $"frame {f}: 500 units/s does not snap");
                if (f < 1) continue;
                Assert.That(burst.MaxSlip, Is.EqualTo(managed.MaxSlip).Within(0.05f * Mathf.Max(20f, managed.MaxSlip)), $"frame {f}");
                if (f < 60) continue;
                speed = Mathf.Max(speed, managed.MaxSpeed);
                slip = Mathf.Max(slip, Mathf.Max(managed.MaxSlip, burst.MaxSlip));
            }
            TestContext.WriteLine($"carried at 500 units/s: slot speed {speed:F0}, slip {slip:F1} units/s");
            Assert.That(speed, Is.GreaterThan(400f), "every slot moves with the body");
            Assert.That(slip, Is.LessThan(100f), "but none slips against its pin (the wild-slot check is 400)");
        }

        /// <summary>
        /// The slip measure still catches a real wild slot: the pins hold still and one free slot is flung 20 units off
        /// (a solver fault's signature). Both solvers read it far over the 400 check; a 0.2-unit nudge reads under it.
        /// </summary>
        [Test]
        public void AFlungSlotWithStillPinsIsAWildSlot()
        {
            var t = Sheet(3, 5);
            int flung = t.Count - 2; // a hem slot
            Assert.IsFalse(t.Pinned[flung]);
            float Slip(bool burst, float push)
            {
                var st = Rig(t, out _);
                for (int f = 0; f < 90; f++) { if (burst) JobStep(st, 1f / 60f); else Step(st, 1f / 60f); }
                Assert.That(st.MaxSlip, Is.LessThan(5f), "at rest");
                st.X[flung] += new Vector3(push, 0f, 0f);
                ClothFallbackJob.WriteState(st);   // lane B243: the job keeps the state; a poke goes into its memory
                if (burst) JobStep(st, 1f / 60f); else Step(st, 1f / 60f);
                Assert.IsFalse(st.Snapped, "the pins did not move: no warp, the step runs");
                Assert.That(st.PinMove, Is.LessThan(1e-4f));
                return st.MaxSlip;
            }
            float managed = Slip(false, 20f), burstSlip = Slip(true, 20f);
            float nudgeM = Slip(false, 0.2f), nudgeB = Slip(true, 0.2f);
            TestContext.WriteLine($"flung 20 units: slip managed {managed:F0}, Burst {burstSlip:F0}; nudged 0.2: {nudgeM:F0} / {nudgeB:F0} units/s");
            Assert.That(managed, Is.GreaterThan(400f), "managed: the wild slot is caught");
            Assert.That(burstSlip, Is.GreaterThan(400f), "Burst: the wild slot is caught");
            Assert.That(nudgeM, Is.LessThan(400f));
            Assert.That(nudgeB, Is.LessThan(400f));
        }

        /// <summary>
        /// A stall over <see cref="ClothFallback.CutSeconds"/> with a big pin jump (bvyt09's 2.2 s CdReadSync, the body
        /// moved 1,000 units): the warp rule alone would allow 1,320 units there, so the stall rule must fire first.
        /// ClothView's clock (<see cref="ClothFallback.ClockStep"/>) turns the step into a cut with dt 0 before either
        /// solver runs, and both restart clean at the body.
        /// </summary>
        [Test]
        public void AStallOverTheCutLimitRestartsBeforeTheWarpRule()
        {
            Assert.That(ClothFallback.PinJumpBind(2.2f), Is.EqualTo(1320f).Within(0.1f), "the warp rule alone would let it through");
            float dt = ClothFallback.ClockStep(2.2, out bool cut);
            Assert.IsTrue(cut, "2.2 s is over the 0.35 s cut");
            Assert.AreEqual(0f, dt);
            Assert.AreEqual(0.34f, ClothFallback.ClockStep(0.34, out bool under), 1e-6f);
            Assert.IsFalse(under, "0.34 s is simulated (the warp rule then applies)");
            ClothFallback.ClockStep(-0.01, out bool back);
            Assert.IsTrue(back, "game time going backwards is a cut");

            var t = Sheet(3, 5);
            var managed = Rig(t, out var boneA);
            var burst = Rig(t, out var boneB);
            for (int f = 0; f < 60; f++) { Step(managed, 1f / 60f); JobStep(burst, 1f / 60f); }
            boneA.position = boneB.position = new Vector3(1000f, 0f, 0f);
            // as ClothView: the cut snaps the managed step and starts the Burst task
            Step(managed, dt, snap: cut);
            JobStep(burst, dt, snap: cut);
            foreach (var st in new[] { managed, burst })
            {
                Assert.IsTrue(st.Snapped, "restarted by the stall rule");
                Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f));
                Assert.That(st.MaxSpeed, Is.LessThan(1f), "a restart has no velocity");
                for (int i = 0; i < t.Count; i++) Assert.That(Vector3.Distance(st.X[i], boneA.position), Is.LessThan(10f), $"slot {i} at the body");
            }
        }

        /// <summary>
        /// A welded pair (two free slots at one point, a zero-length edge between them) steps 100 frames of swinging
        /// in both solvers and stays finite: no normalize of a zero vector, no divide by a zero length.
        /// </summary>
        [Test]
        public void AWeldedPairStaysFiniteForAHundredFrames()
        {
            // a 2 × 3 sheet whose two bottom slots sit at one point
            var verts = new List<Vector3> { new(0, 0, 0), new(1, 0, 0), new(0, 0, 1), new(1, 0, 1), new(0.5f, 0, 2), new(0.5f, 0, 2) };
            var u = new List<float>(); var red = new List<float>();
            var weights = new BoneWeight[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                u.Add(10 + i); red.Add(i < 2 ? 0.2f : 1f);
                weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int> { 0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5, 2, 4, 5 };
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, verts.Count, null);
            Assert.IsNotNull(t);
            bool welded = false;
            for (int e = 0; e < t!.EdgeLen.Length; e++) welded |= t.EdgeLen[e] < 1e-6f;
            Assert.IsTrue(welded, "the sheet has a zero-length edge");
            var managed = Rig(t, out var boneA);
            var burst = Rig(t, out var boneB);
            for (int f = 0; f < 100; f++)
            {
                var p = new Vector3(2f * Mathf.Sin(f * 0.2f), 0f, Mathf.Cos(f * 0.15f));
                boneA.position = p; boneB.position = p;
                Step(managed, 1f / 60f);
                JobStep(burst, 1f / 60f);
                for (int i = 0; i < t.Count; i++)
                {
                    Assert.IsTrue(float.IsFinite(managed.X[i].x) && float.IsFinite(managed.X[i].y) && float.IsFinite(managed.X[i].z), $"managed frame {f} slot {i}");
                    Assert.IsTrue(float.IsFinite(burst.X[i].x) && float.IsFinite(burst.X[i].y) && float.IsFinite(burst.X[i].z), $"Burst frame {f} slot {i}");
                }
                Assert.IsFalse(burst.Snapped && f > 0, $"frame {f}: no restart from a non-finite step");
            }
            Assert.That(managed.MaxStretch, Is.LessThan(3f));
            Assert.That(burst.MaxStretch, Is.LessThan(3f));
        }

        /// <summary>
        /// Meshes join two vertices at one point with a zero-length edge. A tiny gap there is not a visible stretch, so
        /// edges shorter than <see cref="ClothFallback.WeldedBind"/> are left out of the measure (a 1,000× reading came from them).
        /// </summary>
        [Test]
        public void AZeroLengthEdgeDoesNotReadAsAHugeStretch()
        {
            // a 3 × 4 sheet whose last row repeats the row before it: zero-length edges between them
            var verts = new List<Vector3>(); var u = new List<float>(); var red = new List<float>();
            int w = 3, h = 4;
            var weights = new BoneWeight[w * h];
            for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                verts.Add(new Vector3(c, 0f, Mathf.Min(r, h - 2)));
                u.Add(10 + r * w + c);
                red.Add(r == 0 ? 0.2f : 1f);
                weights[r * w + c] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < h; r++)
            for (int c = 0; c + 1 < w; c++)
            {
                int a = r * w + c, b = a + 1, d = a + w, e = d + 1;
                tris.Add(a); tris.Add(d); tris.Add(b); tris.Add(b); tris.Add(d); tris.Add(e);
            }
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, w * h, null);
            Assert.IsNotNull(t);
            bool zero = false;
            for (int e = 0; e < t!.EdgeLen.Length; e++) zero |= t.EdgeLen[e] < 1e-6f;
            Assert.IsTrue(zero, "the mesh has a zero-length edge");
            var st = Rig(t, out _);
            for (int f = 0; f < 90; f++) JobStep(st, 1f / 60f);
            Assert.That(st.MaxStretch, Is.LessThan(3f), "a gap at a joined point reads small");
        }

        /// <summary>The Burst step and the managed step agree frame by frame (a swing against a capsule, a pause, a warp).</summary>
        [Test]
        public void TheBurstStepMatchesTheManagedStep()
        {
            var t = Sheet(5, 6);
            var cap = new ClothFallback.Capsule(0, new Vector3(-2f, -4f, 1.0f), new Vector3(6f, -4f, 1.0f), 1.2f);
            // lane B551: a slab beside it, turned off the axes: the sheet falls between the two
            var box = new ClothFallback.Box(0, new Vector3(2f, -2.5f, -0.6f),
                new Vector3(0.8f, 0f, 0.6f), Vector3.up, new Vector3(-0.6f, 0f, 0.8f), new Vector3(2.5f, 1.5f, 0.4f));
            var a = Rig(t, out var boneA, new[] { cap }, new[] { box });
            var b = Rig(t, out var boneB, new[] { cap }, new[] { box });
            float most = 0f;
            for (int f = 0; f < 240; f++)
            {
                var p = new Vector3(0.8f * Mathf.Sin(f * 0.07f), 0f, 0.5f * Mathf.Sin(f * 0.1f));
                if (f == 200) p += new Vector3(300f, 0f, 0f); // a warp
                boneA.position = p; boneB.position = p;
                boneA.rotation = boneB.rotation = Quaternion.Euler(0f, 10f * Mathf.Sin(f * 0.05f), 0f);
                float dt = f >= 120 && f < 140 ? 0f : 1f / 60f; // a pause
                Step(a, dt);
                JobStep(b, dt);
                Assert.AreEqual(a.Snapped, b.Snapped, $"frame {f}: both snap or neither");
                for (int i = 0; i < t.Count; i++) most = Mathf.Max(most, Vector3.Distance(a.X[i], b.X[i]));
                Assert.That(Mathf.Abs(a.MaxSpeed - b.MaxSpeed), Is.LessThan(0.05f * Mathf.Max(1f, a.MaxSpeed)), $"frame {f} speed");
            }
            TestContext.WriteLine($"largest managed-vs-Burst difference {most:E2} units");
            Assert.That(most, Is.LessThan(1e-2f));
        }

        /// <summary>40 surfaces of Yuna's sleeve size (~64 free slots each) step in well under a millisecond (0.45 on
        /// an idle box, over the workers). Measured is the step's own CPU time, run on this thread, against the machine
        /// loop's (<see cref="LoadFreeTiming.LeastCpu"/>): a fixed limit in ms failed on a loaded box (6.9 ms), and the
        /// scheduled step's wall-clock time against the loop's did too (release 294), its threads waiting for a processor
        /// while the loop ran.</summary>
        [Test]
        public void FortySurfacesStepCheaply()
        {
            var states = new List<ClothFallback.State>();
            var bones = new List<Transform>();
            for (int k = 0; k < 40; k++) { var t = Sheet(8, 9); states.Add(Rig(t, out var bone)); bones.Add(bone); }
            var results = new List<ClothFallbackJob.Result>();
            void Frame(int f)
            {
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
                for (int k = 0; k < states.Count; k++)
                {
                    bones[k].position = new Vector3(k * 10f + Mathf.Sin(f * 0.1f), 0f, 0f);
                    ClothFallback.PoseNow(states[k]);
                    ClothFallbackJob.Batch.Add(states[k]); ClothFallbackJob.BatchDt.Add(1f / 60f);
                    ClothFallbackJob.BatchStart.Add(!states[k].Running);
                    ClothFallbackJob.BatchFresh.Add(false);
                }
                ClothFallbackJob.Run(results);
                for (int k = 0; k < states.Count; k++) ClothFallback.AfterJob(states[k], results[k], ClothFallbackJob.BatchStart[k], 0);
            }
            for (int f = 0; f < 10; f++) Frame(f);
            const int Frames = 100;
            // 0.35-0.39 of the machine loop a frame (1.3 ms against 3.6 ms), at most 0.46 in 30 readings beside 0, 4 and 12
            // busy threads in the editor's three cores; twice the work reads 0.62-0.91 there, three times 1.05-1.35. The
            // scheduled step on the wall clock read up to 1.27 for the same work beside 12, and was red 16 times in 20
            const double FramePerMachineMs = 0.80;
            LoadFreeTiming.Block least;
            ClothFallbackJob.ModeOverride = 0;
            try
            {
                Frame(10);
                least = LoadFreeTiming.LeastCpu(() => { for (int f = 10; f < 10 + Frames; f++) Frame(f); });
            }
            finally { ClothFallbackJob.ModeOverride = -1; }
            int free = 0; foreach (var s in states) free += s.Topo!.Free;
            TestContext.WriteLine($"40 surfaces, {free} free slots: {least.WorkMs / Frames:F3} ms of CPU a frame with the machine loop at {least.MachineMs:F2} ms " +
                $"({least.Ratio / Frames:F4} of it a frame; an idle box gives about 0.36, the limit {FramePerMachineMs})");
            Assert.That(least.Ratio / Frames, Is.LessThan(FramePerMachineMs), "a frame of 40 surfaces");

            // zero GC a frame once warm (the step, the hand-back and the atlas copy)
            for (int f = 0; f < 5; f++) Frame(f);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 20; f++) Frame(f);
            long stepBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.WriteLine($"40 surfaces, 20 frames: {stepBytes} B allocated");
            Assert.AreEqual(0, stepBytes, "bytes allocated by 20 warm frames of 40 surfaces");
        }

        /// <summary>The atlas upload's copy: Texture2D.SetPixelData(T[]) allocates; the NativeArray copy must not.</summary>
        [Test]
        public void TheAtlasCopyAllocatesNothing()
        {
            var tex = new Texture2D(64, 8, TextureFormat.RGBAFloat, false, true);
            try
            {
                var texels = new Vector4[64 * 8];
                void Copy()
                {
                    var dst = tex.GetPixelData<Vector4>(0);
                    Unity.Collections.NativeArray<Vector4>.Copy(texels, 0, dst, 0, Math.Min(dst.Length, texels.Length));
                }
                Copy(); tex.SetPixelData(texels, 0);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++) Copy();
                long copyBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++) tex.SetPixelData(texels, 0);
                long setBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                TestContext.WriteLine($"10 copies: NativeArray {copyBytes} B, SetPixelData {setBytes} B");
                Assert.AreEqual(0, copyBytes, "bytes allocated by 10 NativeArray copies");
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        [Test]
        public void APieceWithNoPinHangsFromTheEndNearestItsBone()
        {
            // no pinned slot; the carrying bone sits beyond row 3 (the far edge)
            var t = Sheet(3, 4, pins: false, origins: new[] { new Vector3(1f, 0f, 5f) });
            Assert.That(t.AutoPins, Is.GreaterThan(0));
            for (int i = 0; i < t.Count; i++)
            {
                if (t.Pinned[i]) Assert.AreEqual(3, i / 3, $"auto pin {i} on the row nearest the bone");
                else Assert.That(t.Anchor[i], Is.GreaterThanOrEqualTo(0), $"slot {i} anchored");
            }
            var top = Sheet(3, 4, pins: false);
            for (int i = 0; i < top.Count; i++) if (top.Pinned[i]) Assert.AreEqual(0f, top.Rest[i].y, "without bones: the top");
        }

        [Test]
        public void NonFiniteInputNeverReachesTheAtlas()
        {
            var verts = new List<Vector3> { Vector3.zero, new Vector3(1, 0, 0), new Vector3(float.NaN, 0, 1) };
            var t = ClothFallback.Build(verts, new List<float> { 0, 1, 2 }, new List<float> { 0.2f, 1, 1 }, new List<int> { 0, 1, 2 },
                null, 0, 3);
            Assert.IsNotNull(t);
            Assert.AreEqual(-1, t!.Rep[2], "a non-finite vertex has no slot");
            var st = Rig(t, out _);
            st.X[1] = new Vector3(float.NaN, 0, 0);
            Assert.IsTrue(ClothFallback.SkinNow(st));
            var texels = new Vector4[6];
            ClothFallback.Write(st, texels, 0);
            foreach (var v in texels) Assert.IsTrue(float.IsFinite(v.x + v.y + v.z + v.w), $"{v}");
        }

        /// <summary>The hand-off texel is exactly the blend of the game's cloth toward the C# cloth's place.</summary>
        [Test]
        public void HandoffTexelMatchesTheShadersBlend()
        {
            Vector3 skin = new Vector3(1, 2, 3), target = new Vector3(-4, 0.5f, 7);
            foreach (var g in new[] { new Vector4(5, 6, 7, 1f), new Vector4(5, 6, 7, 0.4f), new Vector4(0, 0, 0, 0f) })
            foreach (float k in new[] { 0f, 0.3f, 1f })
            {
                var c = ClothFallback.Mix(g, target, k);
                Vector3 shaderOut = Vector3.Lerp(skin, new Vector3(c.x, c.y, c.z), Mathf.Clamp01(c.w));
                Vector3 game = Vector3.Lerp(skin, new Vector3(g.x, g.y, g.z), Mathf.Clamp01(g.w));
                Vector3 want = Vector3.Lerp(game, target, k);
                Assert.That(Vector3.Distance(shaderOut, want), Is.LessThan(1e-4f), $"g={g} k={k}");
            }
        }

        /// <summary>
        /// The census: every cloth part of the eight party models, low (c00x) and high-detail (c10x), is driven: by the
        /// game's cloth (through the B158 transfer for c10x) or by the C# cloth, which needs a topology whose every free
        /// slot hangs from a pin. Needs FFXU_HD_CENSUS_DIR (an import cache's chr folder).
        /// </summary>
        [Test]
        public void EveryPartyClothPartIsDriven()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001..c008 and c101..c108");
            int parts = 0, transfers = 0, fallbacks = 0, autoPinned = 0;
            for (int k = 1; k <= 8; k++)
            {
                string low = "c00" + k, high = "c10" + k;
                string lowPath = Path.Combine(dir!, low + ".glb"), highPath = Path.Combine(dir!, high + ".glb");
                var skel = ModelRetarget.Build(low, lowPath, high, highPath, true, true);
                var cloth = HighDetailClothRetarget.GetOrBuild(low, lowPath, high, highPath, skel);
                foreach (var (model, path, swapped) in new[] { (low, lowPath, false), (high, highPath, true) })
                {
                    int matched = 0, total = 0, free = 0, zeroEdges = 0, edges = 0, welded = 0, under2 = 0;
                    float shortest = float.MaxValue;
                    foreach (var (mesh, prim, surface, topo) in HighDetailClothRetarget.FallbackTopologies(path))
                    {
                        parts++; total++;
                        bool transfer = swapped && cloth != null && cloth.TryGetSurface(surface, out _);
                        if (transfer) { matched++; transfers++; }
                        Assert.IsNotNull(topo, $"{model} m{mesh}p{prim}: no C# cloth topology");
                        Assert.That(topo!.Free, Is.GreaterThan(0), $"{model} m{mesh}p{prim}: nothing free");
                        for (int i = 0; i < topo.Count; i++)
                            if (topo.Rep[i] >= 0 && !topo.Pinned[i])
                                Assert.That(topo.Anchor[i], Is.GreaterThanOrEqualTo(0), $"{model} m{mesh}p{prim} slot {i} unanchored");
                        fallbacks++;
                        free += topo.Free;
                        // edge lengths in bind units: welded pairs (left out of the stretch measure) and the shortest real edge
                        // (skip StitchEdges appended at the tail: those are deliberate seam welds across UV/normal splits)
                        int meshEdges = topo.EdgeLen.Length - topo.StitchEdges;
                        for (int e = 0; e < meshEdges; e++)
                        {
                            if (topo.Pinned[topo.EdgeA[e]] && topo.Pinned[topo.EdgeB[e]]) continue;
                            edges++;
                            float len = topo.EdgeLen[e];
                            if (len < 1e-4f) welded++;
                            if (len < ClothFallback.WeldedBind) zeroEdges++;
                            else { shortest = Mathf.Min(shortest, len); if (len < 2f * ClothFallback.WeldedBind) under2++; }
                        }
                        if (topo.AutoPins > 0)
                        {
                            autoPinned++;
                            // review B208: name each part still pinned at its bone, so a reviewer can judge whether it is real
                            TestContext.WriteLine($"  auto-pinned {high} m{mesh}p{prim} ({surface.Count} slots, {topo.Pins} pins, " +
                                $"{topo.AutoPins} auto, {topo.StitchEdges} stitch edges)");
                        }
                        if (swapped && !transfer)
                            TestContext.WriteLine($"  {high} m{mesh}p{prim} ({surface.Count} slots, {topo.Pins} pins, {topo.AutoPins} auto): " +
                                "no c00x counterpart → C# cloth");
                    }
                    TestContext.WriteLine(swapped
                        ? $"{high}: cloth parts {total}, game cloth via transfer {matched}, C# cloth only {total - matched}, free slots {free}"
                        : $"{low}: cloth parts {total}, all game cloth (C# cloth when camera-culled), free slots {free}");
                    TestContext.WriteLine($"  {model} edges: {edges} measured, {zeroEdges} under {ClothFallback.WeldedBind} left out " +
                        $"({welded} of them welded, under 1e-4), {under2} measured under {2f * ClothFallback.WeldedBind}, shortest measured " +
                        (shortest < float.MaxValue ? $"{shortest:F4}" : "none") + " bind units");
                    // the cut-off's blind spot: an edge left out (shorter than WeldedBind) stretched to the orbit gate's 3×
                    // opens a gap of at most 2 × WeldedBind = 0.02 bind units, under a pixel at any camera; and few are left out
                    if (edges > 0)
                        Assert.That(zeroEdges, Is.LessThanOrEqualTo(edges / 20),
                            $"{model}: more than 5 % of the edges are under the welded cut-off and left out of the stretch measure");
                }
            }
            TestContext.WriteLine($"census: {parts} parts, {transfers} transfers, {fallbacks} with a C# cloth, {autoPinned} pinned at their bone");
            Assert.That(parts, Is.GreaterThan(0));
        }

        /// <summary>
        /// A skirt: a tube <paramref name="ring"/> slots round and <paramref name="rows"/> deep, radius
        /// <paramref name="radius"/>, hanging down y from the waist at y 0; the waist row is pinned (red 0.2), all on bone 0.
        /// Slot ids in uv2.x (surface First 0). One submesh: every vertex is cloth, as in a party model's cloth part.
        /// </summary>
        internal static Mesh SkirtMesh(int ring, int rows, float radius)
        {
            var verts = new List<Vector3>();
            var uv = new List<Vector2>();
            var colours = new List<Color>();
            var weights = new List<BoneWeight>();
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < ring; c++)
            {
                float a = c * Mathf.PI * 2f / ring;
                verts.Add(new Vector3(Mathf.Cos(a) * radius, -r, Mathf.Sin(a) * radius));
                uv.Add(new Vector2(r * ring + c, 0f));
                colours.Add(r == 0 ? new Color(0.2f, 0, 0, 1) : Color.white);
                weights.Add(new BoneWeight { boneIndex0 = 0, weight0 = 1f });
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c < ring; c++)
            {
                int a = r * ring + c, b = r * ring + (c + 1) % ring, d = a + ring, e = b + ring;
                tris.Add(a); tris.Add(d); tris.Add(b);
                tris.Add(b); tris.Add(d); tris.Add(e);
            }
            var mesh = new Mesh { name = "skirt" };
            mesh.SetVertices(verts);
            mesh.SetUVs(2, uv);
            mesh.SetColors(colours);
            mesh.SetTriangles(tris, 0);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            return mesh;
        }

        /// <summary>
        /// A leg: a tube of radius <paramref name="radius"/> round x = <paramref name="x"/>, from y <paramref name="top"/>
        /// down to <paramref name="bottom"/>, all on bone 1.
        /// </summary>
        internal static Mesh LegMesh(float x, float radius, float top, float bottom, Matrix4x4[] bind, int ring = 8, int rows = 8)
        {
            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < ring; c++)
            {
                float a = c * Mathf.PI * 2f / ring, y = Mathf.Lerp(top, bottom, r / (rows - 1f));
                verts.Add(new Vector3(x + Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius));
                weights.Add(new BoneWeight { boneIndex0 = 1, weight0 = 1f });
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c < ring; c++)
            {
                int a = r * ring + c, b = r * ring + (c + 1) % ring, d = a + ring, e = b + ring;
                tris.Add(a); tris.Add(b); tris.Add(d);
                tris.Add(b); tris.Add(e); tris.Add(d);
            }
            var mesh = new Mesh { name = "leg" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = bind;
            return mesh;
        }

        /// <summary>
        /// Lane B534 (the owner: "Yuna's boots clip through her dress while walking"): a party model keeps its cloth in
        /// a part of its own, and the legs are another part on the same bones. The cloth's body capsules come from the
        /// model's other parts, so a leg swung forward pushes the skirt out instead of passing through it. Before the
        /// fix the cloth part had no body of its own and no capsule at all. A twin skirt with no body walks alongside:
        /// the leg goes through it, so the measure is real.
        /// </summary>
        [Test]
        public void AClothPartWithNoBodyOfItsOwnStaysOutOfTheOtherPartsLegs()
        {
            var root = new GameObject("model");
            _made.Add(root);
            var hips = new GameObject("hips").transform;
            hips.SetParent(root.transform, false);
            var thigh = new GameObject("thigh").transform;
            thigh.SetParent(hips, false);
            thigh.localPosition = new Vector3(0.9f, -1f, 0f);   // the hip joint: below the waist, off the middle
            var bones = new[] { hips, thigh };
            var bind = new[] { Matrix4x4.identity, thigh.worldToLocalMatrix * root.transform.localToWorldMatrix };

            var skirtMesh = SkirtMesh(16, 6, 2f);
            skirtMesh.bindposes = bind;
            var legMesh = LegMesh(0.9f, 0.8f, -1.2f, -6f, bind);
            SkinnedMeshRenderer Part(string name, Mesh mesh)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = bones;
                return smr;
            }
            var skirt = Part("cloth part", skirtMesh);
            var bare = Part("cloth part, no body", skirtMesh);
            var body = Part("body part", legMesh);
            try
            {
                var surface = new ClothView.Surface(0, 0, 0, 16 * 6, 2);
                var item = new ClothView.Binding { Renderer = skirt, Submesh = 0, Surface = surface };
                var twin = new ClothView.Binding { Renderer = bare, Submesh = 0, Surface = surface };
                var parts = new List<ClassicLibrary.Part>
                {
                    new ClassicLibrary.Part(skirt, skirtMesh, default, 0, 0, clothSubmeshes: new[] { true }),
                    new ClassicLibrary.Part(body, legMesh, default, 1, 1),
                };
                var st = ClothFallback.Prepare(item, new List<ClothView.Binding> { item }, parts: parts);
                var none = ClothFallback.Prepare(twin, new List<ClothView.Binding> { twin });
                Assert.IsNotNull(st);
                Assert.IsNotNull(none);
                Assert.That(none!.Capsules, Is.Empty, "a cloth part on its own has no body");
                Assert.That(st!.Capsules.Length, Is.EqualTo(1), "the leg part gives the skirt one capsule");
                var cap = st.Capsules[0];
                Assert.AreEqual(1, cap.Bone);
                Assert.That(cap.Radius, Is.EqualTo(0.8f).Within(0.05f), "the leg's radius");
                Assert.That(st.CapsuleRadius[0], Is.EqualTo(cap.Radius).Within(1e-4f), "the skirt's bind pose is clear of the leg");
                // Lane B534: the caps reach a radius past the vertices: the capsule covers the leg's whole length
                Assert.That(Mathf.Min(cap.A.y, cap.B.y) - cap.Radius, Is.LessThan(-6f + 0.5f), "the capsule reaches the foot");

                for (int f = 0; f < 60; f++) { JobStep(st, 1f / 60f, snap: f == 0); JobStep(none, 1f / 60f, snap: f == 0); }
                // the walk: the thigh swings 35° forward and back, twice, a second each way
                float with = 0f, without = 0f;
                for (int f = 0; f < 240; f++)
                {
                    thigh.localRotation = Quaternion.AngleAxis(35f * Mathf.Sin(f / 60f * Mathf.PI), Vector3.right);
                    JobStep(st, 1f / 60f);
                    JobStep(none, 1f / 60f);
                    ClothFallbackJob.ReadState(st);
                    ClothFallbackJob.ReadState(none);
                    var m = thigh.localToWorldMatrix * bind[1];
                    Vector3 a = m.MultiplyPoint3x4(cap.A), b = m.MultiplyPoint3x4(cap.B);
                    for (int i = 0; i < st.Topo!.Count; i++)
                    {
                        if (st.Topo.Rep[i] < 0 || st.Topo.Pinned[i]) continue;
                        with = Mathf.Max(with, cap.Radius - ClothFallback.DistanceToSegment(st.X[i], a, b));
                        without = Mathf.Max(without, cap.Radius - ClothFallback.DistanceToSegment(none.X[i], a, b));
                    }
                }
                TestContext.WriteLine($"deepest a skirt slot went into the leg: {with:F3} with its body, {without:F3} without (radius {cap.Radius:F2})");
                Assert.That(without, Is.GreaterThan(0.5f * cap.Radius), "with no body the leg passes through the skirt");
                // the closing tether pass used to pull slots 0.14 of a radius back in; the body now wins last
                Assert.That(with, Is.LessThan(0.02f * cap.Radius), "the skirt stays outside the swinging leg");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(skirtMesh);
                UnityEngine.Object.DestroyImmediate(legMesh);
            }
        }

        /// <summary>
        /// Lane B534 (the owner: "sleeves stand out like wings"): another character's cloth borrowed the drawn
        /// character's strand parameters, and an anchored skirt strand keeps skin retention near 1, which held the
        /// borrowed surface at its bind pose. <see cref="ClothFallback.Foreign"/> caps it, so the sheet hangs.
        /// </summary>
        [Test]
        public void ForeignClothDropsBorrowedSkinRetentionAndHangs()
        {
            var anchored = new FFXU.Interop.ClothStrandParam
            {
                model = 2, strand = 14, gravity = 1000f, damping = 0.20f,
                fixedPts = 17, totalPts = 36, anchors = 17, collisions = 0,
                maxRods = 52, minRods = 0, fixRods = 0,
            };
            var own = ClothFallback.ClothParams.FromStrand(anchored);
            var foreign = ClothFallback.Foreign(own);
            Assert.That(own.SkinRetention, Is.GreaterThan(0.5f), "the strand's own skin retention");
            Assert.That(foreign.SkinRetention, Is.EqualTo(ClothFallback.ForeignSkinRetention).Within(1e-6f));
            Assert.AreEqual(own.TerminalGravity, foreign.TerminalGravity, "only skin retention changes");
            Assert.AreEqual(own.FollowDamping, foreign.FollowDamping);

            var t = Sheet(4, 5);
            var held = Rig(t, out _); held.Params = own;
            var hung = Rig(t, out _); hung.Params = foreign;
            for (int f = 0; f < 120; f++) { Step(held, 1f / 60f); Step(hung, 1f / 60f); }
            int tip = t.Count - 1;
            TestContext.WriteLine($"tip y: own {held.X[tip].y:F2}, foreign {hung.X[tip].y:F2}");
            Assert.That(hung.X[tip].y, Is.LessThan(-0.7f * 4), "the foreign sheet's tip hangs below its pins");
            Assert.That(hung.X[tip].y, Is.LessThan(held.X[tip].y - 1f), "and well below the held one");
        }

        /// <summary>
        /// Lane B534 round 3 (the lead: "sleeves still stand out ~45° like a wing"): a long sleeve of another character's
        /// model, modelled sticking out from a hanging arm, with the live walker's parameters (sub 10: g 9.0, damp 15.3,
        /// compression 0.76, the borrowed skin retention 1). Through <see cref="ClothFallback.Foreign"/> it hangs within
        /// 20° of vertical, standing and while the arm walks forward at the walk's ×1 speed.
        /// </summary>
        [Test]
        public void AForeignSleeveHangsWithinTwentyDegreesOfVertical()
        {
            int w = 4, h = 6;   // c: down the arm, r: out from it
            var verts = new List<Vector3>();
            var u = new List<float>();
            var red = new List<float>();
            var weights = new BoneWeight[w * h];
            for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                verts.Add(new Vector3(0f, -c, r));
                u.Add(10 + r * w + c);
                red.Add(r == 0 ? 0.2f : 1f);
                weights[r * w + c] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < h; r++)
            for (int c = 0; c + 1 < w; c++)
            {
                int a = r * w + c, b = a + 1, d = a + w, e = d + 1;
                tris.Add(a); tris.Add(d); tris.Add(b);
                tris.Add(b); tris.Add(d); tris.Add(e);
            }
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, w * h, null);
            Assert.IsNotNull(t);
            var live = new ClothFallback.ClothParams
            {
                FollowDamping = 15.3f, TerminalGravity = 9.0f, AirDamping = ClothFallback.AirDamping,
                CompressStiffness = 0.76f, SkinRetention = 1f,
            };
            var st = Rig(t!, out var bone);
            st.Params = ClothFallback.Foreign(live);

            float Angle()
            {
                // the free edge's mean against the pinned edge's mean: degrees from straight down
                Vector3 top = Vector3.zero, tip = Vector3.zero;
                for (int c = 0; c < w; c++) { top += st.X[c]; tip += st.X[(h - 1) * w + c]; }
                return ClothFallback.HangDegrees(top / w, tip / w);   // the measure the live cloth line prints
            }
            for (int f = 0; f < 180; f++) Step(st, 1f / 60f);
            float standing = Angle();
            float walking = 0f;
            for (int f = 0; f < 180; f++)
            {
                bone.position += new Vector3(1.5f / 60f, 0f, 0f);   // forward, across the sleeve's plane
                Step(st, 1f / 60f);
                if (f >= 60) walking = Mathf.Max(walking, Angle());
            }
            TestContext.WriteLine($"sleeve from vertical: standing {standing:F1}°, walking at most {walking:F1}°");
            Assert.That(standing, Is.LessThan(20f), "a foreign sleeve hangs, standing");
            Assert.That(walking, Is.LessThan(20f), "a foreign sleeve hangs while walking");
        }

        /// <summary>
        /// Lane B534, the census: every cloth surface of the party models (c001..c008, c101..c108) gets body capsules
        /// from the model's other parts, and Yuna's skirt (c102 submeshes 2 and 16) has live capsules within reach of
        /// its free slots (the legs inside it). Reports, per surface, its free slots, capsules and live capsules. Before the fix every
        /// party cloth surface had none. Needs FFXU_HD_CENSUS_DIR.
        /// </summary>
        [UnityTest]
        public IEnumerator EveryPartyClothSurfaceHasABodyToStayOutOf()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001..c008 and c101..c108");
            var root = new GameObject("BodyCensus");
            var problems = new List<string>();
            var report = new System.Text.StringBuilder();
            try
            {
                foreach (string id in new[] { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008",
                             "c101", "c102", "c103", "c104", "c105", "c106", "c107", "c108" })
                {
                    string path = Path.Combine(dir!, id + ".glb");
                    if (!File.Exists(path)) { problems.Add($"missing {path}"); continue; }
                    var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, System.Threading.CancellationToken.None);
                    while (!load.IsCompleted) yield return null;
                    Assert.IsNull(load.Exception, $"{id}: load failed: {load.Exception}");
                    using var asset = load.Result!;
                    var make = asset.Instantiate(root.transform, System.Threading.CancellationToken.None);
                    while (!make.IsCompleted) yield return null;
                    Assert.IsNull(make.Exception, $"{id}: instantiate failed: {make.Exception}");
                    var inst = make.Result!;
                    try
                    {
                        int surfaces = 0, withBody = 0;
                        var near = new Dictionary<int, int>();
                        foreach (var item in inst.Cloth)
                        {
                            if (item.Renderer is not SkinnedMeshRenderer) continue;
                            var st = ClothFallback.Prepare(item, inst.Cloth, parts: inst.Parts);
                            if (st?.Topo == null) continue;
                            surfaces++;
                            int live = 0;
                            foreach (float r in st.CapsuleRadius) if (r > 0f) live++;
                            if (st.Capsules.Length > 0) withBody++;
                            else problems.Add($"{id} sub {item.Submesh} ({st.Topo.Free} free): no body capsule");
                            int reach = 0;
                            for (int c = 0; c < st.Capsules.Length; c++)
                            {
                                if (st.CapsuleRadius[c] <= 0f) continue;
                                for (int i = 0; i < st.Topo.Count; i++)
                                    if (st.Topo.Rep[i] >= 0 && !st.Topo.Pinned[i]
                                        && ClothFallback.DistanceToSegment(st.Topo.Rest[i], st.Capsules[c].A, st.Capsules[c].B) < 2f * st.CapsuleRadius[c])
                                    { reach++; break; }
                            }
                            near[item.Submesh] = reach;
                            report.Append(FormattableString.Invariant(
                                $"body census {id} sub {item.Submesh}: free {st.Topo.Free}, capsules {st.Capsules.Length}, live {live}, within reach {reach}\n"));
                        }
                        report.Append(FormattableString.Invariant($"body census {id}: {withBody}/{surfaces} cloth surfaces with a body\n"));
                        if (id == "c102")
                        {
                            // Yuna's skirt (submeshes 2 and 16, its two halves): live capsules within reach of its free
                            // slots as modelled (twice the capsule's radius): the legs inside it
                            foreach (int sub in new[] { 2, 16 })
                            {
                                if (!near.TryGetValue(sub, out int n)) { problems.Add($"c102 skirt sub {sub}: not driven"); continue; }
                                report.Append(FormattableString.Invariant($"body census c102 skirt sub {sub}: {n} live capsules within reach\n"));
                                if (n < 2) problems.Add($"c102 skirt sub {sub}: {n} live capsules within reach (want the legs)");
                            }
                        }
                    }
                    finally
                    {
                        inst.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(inst.Root);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                TestContext.WriteLine(report.ToString());
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// <summary>
        /// Lane B551: every bone that carries free slots of a cloth part and has body vertices of its own has a collider
        /// behind that part (a capsule or a box), so that no cloth hangs against a body with nothing to keep it out.
        /// Tidus's hood and collar ride on a chest that had none (owner report, build 176, bjyt12); the same layout is
        /// on the other party members (Yuna's sash and sleeves, Auron's coat, Lulu's dress and belts, Rikku's). And the
        /// rule a box follows: no free slot of the bind pose is inside the box it collides with (its faces plus the
        /// margin), so no part is pushed off the body it was modelled against. Needs FFXU_HD_CENSUS_DIR.
        /// </summary>
        [Test]
        public void EveryClothBoneWithBodyVertsHasACollider()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001..c008 and c101..c108");
            int checkedBones = 0, boxed = 0, capsuled = 0, missing = 0, dropped = 0, boxesChecked = 0, inside = 0;
            for (int k = 1; k <= 8; k++)
            {
                foreach (string model in new[] { "c00" + k, "c10" + k })
                {
                    string path = Path.Combine(dir!, model + ".glb");
                    var (verts, weights, body, boneCount) = HighDetailClothRetarget.CensusBody(path);
                    Assert.That(verts.Length, Is.GreaterThan(0), $"{model}: vertices");
                    var fitted = ClothFallback.FitBody(verts, weights, body, boneCount);
                    // the body vertices each bone dominates (as FitBody counts them)
                    var own = new int[boneCount];
                    for (int v = 0; v < verts.Length; v++)
                    {
                        if (!body[v]) continue;
                        int bone = Dominant(weights[v], out float best);
                        if (best >= 0.6f && bone >= 0 && bone < boneCount) own[bone]++;
                    }
                    foreach (var (mesh, prim, surface, topo) in HighDetailClothRetarget.FallbackTopologies(path))
                    {
                        if (topo == null) continue;
                        // the guarantee, over every box of the body against this part
                        foreach (var box in fitted.Boxes)
                        {
                            var (centres, halves) = ClothFallback.SurfaceBoxes(topo, new[] { box });
                            if (halves[0].x <= 0f) continue;
                            boxesChecked++;
                            for (int i = 0; i < topo.Count; i++)
                            {
                                if (topo.Rep[i] < 0 || topo.Pinned[i]) continue;
                                Vector3 d = topo.Rest[i] - centres[0];
                                if (Mathf.Abs(Vector3.Dot(d, box.U)) < halves[0].x + ClothFallback.CollisionMargin
                                    && Mathf.Abs(Vector3.Dot(d, box.V)) < halves[0].y + ClothFallback.CollisionMargin
                                    && Mathf.Abs(Vector3.Dot(d, box.W)) < halves[0].z + ClothFallback.CollisionMargin)
                                {
                                    inside++;
                                    TestContext.WriteLine($"  {model} m{mesh}p{prim}: slot {i} of the bind pose is inside the box of bone {box.Bone}");
                                }
                            }
                        }
                        var riding = new Dictionary<int, int>();
                        for (int i = 0; i < topo.Count; i++)
                        {
                            if (topo.Rep[i] < 0 || topo.Pinned[i]) continue;
                            int bone = Dominant(topo.Weights[i], out _);
                            riding[bone] = riding.TryGetValue(bone, out int n) ? n + 1 : 1;
                        }
                        foreach (var kv in riding)
                        {
                            // a cloth chain bone, or one with too few vertices of its own, has nothing to fit
                            if (kv.Key < 0 || kv.Key >= boneCount || own[kv.Key] < 24) continue;
                            checkedBones++;
                            bool isCapsule = false, isBox = false, live = false;
                            for (int c = 0; c < fitted.Capsules.Length; c++)
                                if (fitted.Capsules[c].Bone == kv.Key)
                                {
                                    isCapsule = true;
                                    live |= ClothFallback.SurfaceRadii(topo, new[] { fitted.Capsules[c] })[0] > 0f;
                                }
                            for (int c = 0; c < fitted.Boxes.Length; c++)
                                if (fitted.Boxes[c].Bone == kv.Key)
                                {
                                    isBox = true;
                                    live |= ClothFallback.SurfaceBoxes(topo, new[] { fitted.Boxes[c] }).Halves[0].x > 0f;
                                }
                            if (isCapsule) capsuled++;
                            if (isBox) boxed++;
                            if (!isCapsule && !isBox)
                            {
                                missing++;
                                TestContext.WriteLine($"  {model} m{mesh}p{prim}: bone {kv.Key} carries {kv.Value} free slots and {own[kv.Key]} body verts, no collider");
                            }
                            else if (!live)
                            {
                                dropped++;
                                TestContext.WriteLine($"  {model} m{mesh}p{prim}: bone {kv.Key} ({kv.Value} free slots): the collider is dropped for this part (its bind pose is inside it)");
                            }
                        }
                    }
                    TestContext.WriteLine($"{model}: {fitted.Capsules.Length} capsules, {fitted.Boxes.Length} boxes");
                }
            }
            TestContext.WriteLine($"collider census: {checkedBones} cloth-carrying bones with body vertices, {capsuled} on a capsule, {boxed} on a box, {missing} without, {dropped} dropped for their part");
            TestContext.WriteLine($"box rule: {boxesChecked} box-and-part pairs, {inside} free slots of a bind pose inside the box they collide with");
            Assert.That(checkedBones, Is.GreaterThan(0));
            Assert.AreEqual(0, missing, "every bone that carries cloth and has body vertices has a collider");
            Assert.AreEqual(0, inside, "no free slot of a bind pose is inside the box it collides with");
        }

        /// <summary>The bone a weight carries most (the weights are not sorted).</summary>
        private static int Dominant(BoneWeight w, out float best)
        {
            int bone = w.boneIndex0;
            best = w.weight0;
            if (w.weight1 > best) { best = w.weight1; bone = w.boneIndex1; }
            if (w.weight2 > best) { best = w.weight2; bone = w.boneIndex2; }
            if (w.weight3 > best) { best = w.weight3; bone = w.boneIndex3; }
            return bone;
        }

        [Test]
        public void ClearCachesDisposesNativeBuffersAndAllowsReallocation()
        {
            var t = Sheet(3, 4);
            var st = Rig(t, out _);
            JobStep(st, 1f / 60f);
            Assert.IsTrue(ClothFallbackJob.HasBuffers, "native buffers created by Run");
            ClothFallback.ClearCaches();
            Assert.IsFalse(ClothFallbackJob.HasBuffers, "ClearCaches disposes all persistent native buffers");
            JobStep(st, 1f / 60f);
            Assert.IsTrue(ClothFallbackJob.HasBuffers, "subsequent Run reallocates cleanly");
            for (int i = 0; i < t.Count; i++) Assert.IsTrue(float.IsFinite(st.X[i].x + st.X[i].y + st.X[i].z));
        }

        [Test]
        public void PruneClearsDestroyedMeshesAcrossTwentyRoomChanges()
        {
            ClothFallback.ClearCaches();
            for (int room = 0; room < 20; room++)
            {
                var mesh = new Mesh { name = $"room-{room}-cloth" };
                mesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1) });
                mesh.SetUVs(2, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(2, 0), new Vector2(3, 0) });
                mesh.SetColors(new[] { new Color(0.2f, 0, 0, 1), new Color(0.2f, 0, 0, 1), Color.white, Color.white });
                mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
                var go = new GameObject($"room-{room}-actor");
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var item = new ClothView.Binding { Renderer = mr, Submesh = 0, Surface = new ClothView.Surface(0, 0, 0, 4, 2) };
                var st = ClothFallback.Prepare(item, new List<ClothView.Binding> { item });
                Assert.IsNotNull(st);
                JobStep(st!, 1f / 60f);
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(mesh);
                ClothFallback.Prune();
                var counts = ClothFallback.CacheCounts();
                Assert.AreEqual((0, 0, 0), counts, $"room {room}: destroyed meshes pruned without leaking");
            }
        }

        [Test]
        public void MultiFrameCutSnapsOnceAndDoesNotGoBackwards()
        {
            bool set = false;
            double last = 0;
            long decoded = -1;
            // warm up on update 10
            ClothFallback.StepClock(false, 10, false, false, true, 9.966, 10.000, 1f, ref set, ref last, ref decoded, out bool cut);
            Assert.IsFalse(cut);
            // update 11 arrives with view.Cut = true, rendered across 3 frames (60-90 fps)
            float dt1 = ClothFallback.StepClock(true, 11, false, false, true, 10.000, 10.033, 0.1f, ref set, ref last, ref decoded, out bool cut1);
            Assert.IsTrue(cut1, "first rendered frame of a cut snaps");
            Assert.AreEqual(0f, dt1);
            float dt2 = ClothFallback.StepClock(true, 11, false, false, true, 10.000, 10.033, 0.5f, ref set, ref last, ref decoded, out bool cut2);
            Assert.IsFalse(cut2, "second rendered frame of the same cut update must not double-snap");
            Assert.AreEqual(0f, dt2);
            float dt3 = ClothFallback.StepClock(true, 11, false, false, true, 10.000, 10.033, 0.9f, ref set, ref last, ref decoded, out bool cut3);
            Assert.IsFalse(cut3, "third rendered frame of the same cut update holds cleanly");
            Assert.AreEqual(0f, dt3);
            // update 12 resumes normal interpolation from 10.033 -> 10.066
            float dt4 = ClothFallback.StepClock(false, 12, false, false, true, 10.033, 10.066, 0.5f, ref set, ref last, ref decoded, out bool cut4);
            Assert.IsFalse(cut4);
            Assert.That(dt4, Is.EqualTo(0.0165f).Within(1e-4f));
        }

        [Test]
        public void NeedsRebuildTriggersOnOwnCameraSwitch()
        {
            Assert.IsFalse(ClothView.NeedsRebuild(0, 0, 5, 5, 1, 1, 2, 2, 3, 3, false, false));
            Assert.IsTrue(ClothView.NeedsRebuild(0, 0, 5, 5, 1, 1, 2, 2, 3, 3, false, true));
            Assert.IsTrue(ClothView.NeedsRebuild(0, 0, 5, 5, 1, 1, 2, 2, 3, 3, true, false));
        }

        [Test]
        public void GameDrewSkipsRecordingWhenDisabledAndClearsStaleState()
        {
            var t = Sheet(3, 4);
            var texels = new Vector4[2 * t.Count];
            for (int i = 0; i < t.Count; i++) texels[2 * i] = texels[2 * i + 1] = new Vector4(i, -1f, 0f, 1f);
            bool prevEnabled = ClothFallback.Enabled;
            try
            {
                ClothFallback.Enabled = false;
                var freshItem = new ClothView.Binding();
                Assert.IsFalse(ClothFallback.GameDrew(freshItem, 10, texels, 0, t.Count, 50, room: 1));
                Assert.IsNull(freshItem.Fallback, "when disabled, GameDrew does not allocate State or copy texels");

                var st = Rig(t, out _);
                st.Running = true;
                st.OffScreen = true;
                st.LastFrame = 10;
                var item = new ClothView.Binding { Fallback = st };
                ClothFallback.Enabled = true;
                // frame gap (50 vs LastFrame 10): does not start a hand-off, and clears stale Running and OffScreen
                Assert.IsFalse(ClothFallback.GameDrew(item, 10, texels, 0, t.Count, 50, room: 1));
                Assert.IsFalse(st.Running, "stale Running cleared when game drives the surface");
                Assert.IsFalse(st.OffScreen, "stale OffScreen cleared when game drives the surface");
                Assert.IsTrue(st.HasGame);
                Assert.AreEqual(1, st.GameRoom);

                // restart in a new room (room 2) ignores HasGame from room 1 even within the 3-update grace
                var results = new List<ClothFallbackJob.Result>();
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
                Assert.IsTrue(ClothFallback.PoseNow(st));
                ClothFallbackJob.Batch.Add(st); ClothFallbackJob.BatchDt.Add(1f / 60f); ClothFallbackJob.BatchStart.Add(true); ClothFallbackJob.BatchFresh.Add(false);
                ClothFallbackJob.Run(results, update: 11, room: 2);
                ClothFallback.AfterJob(st, results[0], true, update: 11, fresh: false, room: 2);
                Assert.IsFalse(st.StartedFromGame, "texels recorded in room 1 must not seed room 2");
            }
            finally { ClothFallback.Enabled = prevEnabled; }
        }

        [Test]
        public void HandoffBlendReachesZeroContinuouslyOnFinalUpdate()
        {
            var t = Sheet(3, 4);
            var st = Rig(t, out _);
            for (int f = 0; f < 60; f++) Step(st, 1f / 60f);
            st.LastFrame = 59;
            var item = new ClothView.Binding { Fallback = st };
            int free = t.Count - 1;
            Assert.IsFalse(t.Pinned[free]);
            Vector3 fallbackPos = st.X[free];
            Vector3 gamePos = t.Rest[free];
            var gameTexels = new Vector4[2 * t.Count];
            for (int i = 0; i < t.Count; i++) gameTexels[2 * i] = gameTexels[2 * i + 1] = new Vector4(t.Rest[i].x, t.Rest[i].y, t.Rest[i].z, 1f);

            Vector3 prevCur = fallbackPos;
            for (uint u = 100; u < 100 + ClothFallback.HandoffUpdates; u++)
            {
                var tex = (Vector4[])gameTexels.Clone();
                Assert.IsTrue(ClothFallback.GameDrew(item, u, tex, 0, t.Count, (int)(u - 40)));
                Vector3 p = new Vector3(tex[2 * free].x, tex[2 * free].y, tex[2 * free].z);
                Vector3 c = new Vector3(tex[2 * free + 1].x, tex[2 * free + 1].y, tex[2 * free + 1].z);
                Assert.That(Vector3.Distance(p, prevCur), Is.LessThan(1e-4f), $"update {u}: prev matches previous update's cur");
                prevCur = c;
            }
            Assert.That(Vector3.Distance(prevCur, gamePos), Is.LessThan(1e-4f), "final handoff update ends at exact game cloth position (k=0)");
        }

        /// <summary>
        /// B208 Root Cause A: a strip split across UV/normal seams (coincident 0-gap and narrow 0.04-gap boundaries)
        /// stitches back to the pinned root instead of auto-pinning each sub-component in mid-air.
        /// </summary>
        [Test]
        public void SeamStitchingEliminatesMidAirAutoPins()
        {
            // Three disconnected 2x2 quads along z:
            //   quad 0: z = 0..1 (row 0 pinned)
            //   quad 1: z = 1..2 (coincident seam at z=1, unpinned)
            //   quad 2: z = 2.04..3.04 (0.04 bind-unit gap at z=2, unpinned)
            var verts = new List<Vector3>
            {
                new(0, 0, 0), new(1, 0, 0), new(0, 0, 1), new(1, 0, 1),
                new(0, 0, 1), new(1, 0, 1), new(0, 0, 2), new(1, 0, 2),
                new(0, 0, 2.04f), new(1, 0, 2.04f), new(0, 0, 3.04f), new(1, 0, 3.04f),
            };
            var u = new List<float>();
            var red = new List<float>();
            var weights = new BoneWeight[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                u.Add(10 + i);
                red.Add(i < 2 ? 0.2f : 1f);
                weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int>
            {
                0, 2, 1, 1, 2, 3,
                4, 6, 5, 5, 6, 7,
                8, 10, 9, 9, 10, 11,
            };
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, verts.Count, null);
            Assert.IsNotNull(t);
            Assert.AreEqual(0, t!.AutoPins, "stitched seams should leave zero auto-pinned sub-components");
            Assert.That(t.StitchEdges, Is.GreaterThanOrEqualTo(3), "both coincident and narrow-gap seams stitched");
            var st = Rig(t, out _);
            for (int f = 0; f < 120; f++) Step(st, 1f / 60f);
            // The far tip (z=3.04 in bind) must hang down below y = -2 instead of staying frozen at y = 0.
            Assert.That(st.X[10].y, Is.LessThan(-2f), $"far seam-stitched tip hangs: {st.X[10]}");
            Assert.That(st.X[11].y, Is.LessThan(-2f), $"far seam-stitched tip hangs: {st.X[11]}");
        }

        /// <summary>
        /// B208 Root Cause B: a cloth part with only Max-distance rods (CompressStiffness = 0, like Yuna's sleeves)
        /// collapses/folds downward when its pinned edge hangs vertically, instead of locking as a rigid fin.
        /// </summary>
        [Test]
        public void ZeroCompressionStiffnessLetsVerticalSleeveFold()
        {
            // Sheet with pinned edge along a vertical arm (x = 0, y = 0..-3) and fabric sticking out along +z (0..3).
            int w = 4, h = 4;
            var verts = new List<Vector3>();
            var u = new List<float>();
            var red = new List<float>();
            var weights = new BoneWeight[w * h];
            for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                verts.Add(new Vector3(0f, -c, r));
                u.Add(10 + r * w + c);
                red.Add(r == 0 ? 0.2f : 1f);
                weights[r * w + c] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }
            var tris = new List<int>();
            for (int r = 0; r + 1 < h; r++)
            for (int c = 0; c + 1 < w; c++)
            {
                int a = r * w + c, b = a + 1, d = a + w, e = d + 1;
                tris.Add(a); tris.Add(d); tris.Add(b);
                tris.Add(b); tris.Add(d); tris.Add(e);
            }
            var t = ClothFallback.Build(verts, u, red, tris, weights, 10, w * h, null);
            Assert.IsNotNull(t);

            var rigid = Rig(t!, out _);
            rigid.Params = ClothFallback.ClothParams.Default;
            var maxOnly = Rig(t!, out _);
            var maxP = ClothFallback.ClothParams.Default;
            maxP.CompressStiffness = 0f;
            maxOnly.Params = maxP;
            for (int f = 0; f < 120; f++) { Step(rigid, 1f / 60f); Step(maxOnly, 1f / 60f); }
            // Look at the top-outer corner (r=3, c=0): with CompressStiffness=0 it drops significantly lower and closer to the arm (smaller z).
            int tip = 3 * w;
            TestContext.WriteLine($"rigid tip={rigid.X[tip]} vs maxOnly tip={maxOnly.X[tip]}");
            Assert.That(maxOnly.X[tip].y, Is.LessThan(rigid.X[tip].y - 0.5f), "Max-only sleeve hangs lower than rigid-compression sleeve");
            Assert.That(maxOnly.X[tip].z, Is.LessThan(rigid.X[tip].z - 0.3f), "Max-only sleeve folds closer to the arm");
        }

        /// <summary>
        /// B208 Root Cause C: per-part .chr strand parameters (damping, gravity, max/min/fix rods, anchors, fixed ratio)
        /// map into distinct ClothParams and produce visibly different drape (free sleeve vs anchored skirt).
        /// </summary>
        [Test]
        public void PerPartStrandParamsControlDampingGravityAndSkinRetention()
        {
            var sleeveStrand = new FFXU.Interop.ClothStrandParam
            {
                model = 0, strand = 0, gravity = 1000f, damping = 0.25f,
                fixedPts = 14, totalPts = 41, anchors = 0, collisions = 0,
                maxRods = 66, minRods = 0, fixRods = 0,
            };
            var skirtStrand = new FFXU.Interop.ClothStrandParam
            {
                model = 2, strand = 14, gravity = 1000f, damping = 0.20f,
                fixedPts = 17, totalPts = 36, anchors = 17, collisions = 0,
                maxRods = 52, minRods = 0, fixRods = 0,
            };
            var sleeveP = ClothFallback.ClothParams.FromStrand(sleeveStrand);
            var skirtP = ClothFallback.ClothParams.FromStrand(skirtStrand);
            Assert.AreEqual(0f, sleeveP.CompressStiffness, 1e-5f, "Max-only sleeve has zero compression stiffness");
            Assert.AreEqual(0f, sleeveP.SkinRetention, 1e-5f, "unanchored sleeve has zero skin retention");
            Assert.That(skirtP.SkinRetention, Is.GreaterThan(0.5f), "anchored skirt keeps strong skin retention");
            Assert.That(sleeveP.FollowDamping, Is.GreaterThan(30f), "damping=0.25 at 30 Hz produces high follow damping");

            var t = Sheet(4, 5);
            var stSleeve = Rig(t, out _); stSleeve.Params = sleeveP;
            var stSkirt = Rig(t, out _); stSkirt.Params = skirtP;
            for (int f = 0; f < 120; f++) { Step(stSleeve, 1f / 60f); Step(stSkirt, 1f / 60f); }
            float sleeveDist = Vector3.Distance(stSleeve.X[t.Count - 1], stSleeve.Skin[t.Count - 1]);
            float skirtDist = Vector3.Distance(stSkirt.X[t.Count - 1], stSkirt.Skin[t.Count - 1]);
            TestContext.WriteLine($"sleeve tip drift={sleeveDist:F2}, skirt tip drift={skirtDist:F2}");
            Assert.That(skirtDist, Is.LessThan(sleeveDist * 0.6f), "anchored skirt stays closer to skinned pose than free sleeve");
        }

        /// <summary>
        /// B208 Deliverable 3: the 36-step Start settle runs inside Burst StepJob (both from-skin and from-game),
        /// matches managed ClothFallback.Start within 1e-3, allocates 0 B when warm, and settles 40 surfaces quickly.
        /// </summary>
        [Test]
        public void BurstStartSettleMatchesManagedStartAndRunsFast()
        {
            var t = Sheet(6, 7);
            var cap = new ClothFallback.Capsule(0, new Vector3(-2f, -4f, 1.5f), new Vector3(8f, -4f, 1.5f), 1.1f);
            var ps = new ClothFallback.ClothParams { FollowDamping = 40f, TerminalGravity = 80f, AirDamping = 0.6f, CompressStiffness = 0f, SkinRetention = 0.25f };
            var managed = Rig(t, out var boneA, new[] { cap }); managed.Params = ps;
            var burst = Rig(t, out var boneB, new[] { cap }); burst.Params = ps;
            boneA.position = boneB.position = new Vector3(3f, 2f, -1f);
            boneA.rotation = boneB.rotation = Quaternion.Euler(10f, 35f, -5f);

            // 1) 36-step from-skin settle
            Step(managed, 1f / 60f, snap: true);
            JobStep(burst, 1f / 60f, snap: true);
            float diffSkin = 0f;
            for (int i = 0; i < t.Count; i++) diffSkin = Mathf.Max(diffSkin, Vector3.Distance(managed.X[i], burst.X[i]));
            TestContext.WriteLine($"Start from-skin max diff: {diffSkin:E2}");
            Assert.That(diffSkin, Is.LessThan(1e-3f), "Burst 36-step settle matches managed Start");

            // 2) 4-step from-game settle
            var gCur = new Vector4[t.Count];
            for (int i = 0; i < t.Count; i++) gCur[i] = new Vector4(managed.X[i].x + 0.3f, managed.X[i].y - 0.2f, managed.X[i].z, 1f);
            managed.GameCur = (Vector4[])gCur.Clone(); managed.HasGame = true; managed.GameUpdate = 50; managed.GameRoom = 1;
            burst.GameCur = (Vector4[])gCur.Clone(); burst.HasGame = true; burst.GameUpdate = 50; burst.GameRoom = 1;
            Assert.IsTrue(ClothFallback.SkinNow(managed));
            ClothFallback.Advance(managed, 1f / 60f, snap: true, update: 51, gameGap: 3, room: 1);
            JobStep(burst, 1f / 60f, snap: true, reentry: false, update: 51, room: 1);
            Assert.IsTrue(managed.StartedFromGame && burst.StartedFromGame);
            float diffGame = 0f;
            for (int i = 0; i < t.Count; i++) diffGame = Mathf.Max(diffGame, Vector3.Distance(managed.X[i], burst.X[i]));
            TestContext.WriteLine($"Start from-game max diff: {diffGame:E2}");
            Assert.That(diffGame, Is.LessThan(1e-3f), "Burst 4-step from-game settle matches managed Start");

            // 3) 40-surface cut settle timing & 0 B GC when warm
            var states = new List<ClothFallback.State>();
            for (int k = 0; k < 40; k++) { var s = Rig(Sheet(8, 9), out _); s.Params = ps; states.Add(s); }
            var results = new List<ClothFallbackJob.Result>();
            void CutFrame()
            {
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
                for (int k = 0; k < states.Count; k++)
                {
                    ClothFallback.PoseNow(states[k]);
                    ClothFallbackJob.Batch.Add(states[k]); ClothFallbackJob.BatchDt.Add(0f);
                    ClothFallbackJob.BatchStart.Add(true); ClothFallbackJob.BatchFresh.Add(true);
                }
                ClothFallbackJob.Run(results, 0, 0);
                for (int k = 0; k < states.Count; k++) ClothFallback.AfterJob(states[k], results[k], true, 0, true, 0);
            }
            for (int w = 0; w < 3; w++) CutFrame();
            const int Runs = 10;
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int r = 0; r < Runs; r++) CutFrame();
            long alloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Assert.AreEqual(0, alloc, $"0 B GC during {Runs} Burst cut settles");

            // The cost, measured as in FortySurfacesStepCheaply (this thread's CPU time against the loop's). 8.2-9.4 of the
            // machine loop a cut, at most 10.3 in 30 readings beside 0, 4 and 12 busy threads in the editor's three cores;
            // three times the work reads 16-31 there (twice, 10.7-20.9, is not always seen). The scheduled settle on the
            // wall clock read 21 for the same work beside 12, and was red 2 times in 10
            const double CutPerMachineMs = 14.0;
            LoadFreeTiming.Block least;
            ClothFallbackJob.ModeOverride = 0;
            try
            {
                CutFrame();
                least = LoadFreeTiming.LeastCpu(() => { for (int r = 0; r < Runs; r++) CutFrame(); });
            }
            finally { ClothFallbackJob.ModeOverride = -1; }
            TestContext.WriteLine($"40 surfaces 36-step Burst Start settle: {least.WorkMs / Runs:F3} ms of CPU a cut with the machine loop at {least.MachineMs:F2} ms " +
                $"({least.Ratio / Runs:F3} of it a cut; the limit {CutPerMachineMs}), {alloc} B allocated over {Runs} cuts");
            Assert.That(least.Ratio / Runs, Is.LessThan(CutPerMachineMs), "40-surface Burst cut settle runs fast");
        }
    }
}
