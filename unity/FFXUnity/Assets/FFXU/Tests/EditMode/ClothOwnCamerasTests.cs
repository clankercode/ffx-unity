// FFXU (lane B241, cloth-own-cameras): the C# cloth's cost a surface: the bones of a renderer are read once for all
// of its cloth surfaces, the Burst step writes the atlas texels, and a character small on screen steps at half rate
// and is drawn blended between its steps (never a 30 Hz step).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothOwnCamerasTests
    {
        private readonly List<GameObject> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _made.Clear();
            ClothFallback.ClearCaches();
        }

        /// <summary>
        /// A horizontal sheet of <paramref name="w"/> × <paramref name="h"/> slots whose row <c>r</c> hangs from bone
        /// <c>r % bones</c>; row 0 is pinned. As ClothFallbackTests.Sheet, with a choice of bones a row rides on.
        /// </summary>
        private static ClothFallback.Topology RowsOnBones(int w, int h, int bones)
        {
            var verts = new List<Vector3>();
            var u = new List<float>();
            var red = new List<float>();
            var weights = new BoneWeight[w * h];
            for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                verts.Add(new Vector3(c, 0f, r));
                u.Add(10 + r * w + c);
                red.Add(r == 0 ? 0.2f : 1f);
                weights[r * w + c] = new BoneWeight { boneIndex0 = (r == 0 ? 0 : 1 + (r - 1) % (bones - 1)), weight0 = 1f };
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
            return t!;
        }

        private Transform Bone(Vector3 position, Vector3 euler)
        {
            var go = new GameObject("cloth-bone");
            _made.Add(go);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(euler));
            return go.transform;
        }

        private static ClothFallback.State On(ClothFallback.Topology t, ClothFallback.BoneFrame frame, ClothFallback.Capsule[]? caps = null)
        {
            var st = new ClothFallback.State
            {
                Topo = t, Bones = frame.Bones, Bindposes = frame.Bindposes, Frame = frame,
                Capsules = caps ?? Array.Empty<ClothFallback.Capsule>(),
            };
            ClothFallback.Allocate(st);
            return st;
        }

        /// <summary>Exactly equal, component by component (a shared matrix must be the one the surface would have read).</summary>
        private static void Same(Matrix4x4 expected, Matrix4x4 actual, string what)
        {
            float sum = 0f;
            for (int i = 0; i < 16; i++) sum += Mathf.Abs(expected[i] - actual[i]);
            Assert.That(sum, Is.EqualTo(0f), what);
        }

        [Test]
        public void SurfacesOfOneRendererReadEachBoneOnce()
        {
            var bones = new[] { Bone(Vector3.zero, Vector3.zero), Bone(new Vector3(1f, 2f, 3f), new Vector3(0f, 30f, 0f)), Bone(new Vector3(-2f, 1f, 4f), new Vector3(20f, 0f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.5f, -1f, 0f)), Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 15f)) };
            var frame = new ClothFallback.BoneFrame { Bones = bones, Bindposes = bind, M = new Matrix4x4[3], Stamp = new int[3] };
            var caps = new[] { new ClothFallback.Capsule(0, new Vector3(-1f, -3f, 1f), new Vector3(4f, -3f, 1f), 0.8f) };
            // three surfaces of one renderer riding on overlapping bones; the first two also share a body capsule
            var a = On(RowsOnBones(3, 3, 3), frame, caps);   // bones 0, 1 and 2
            var b = On(RowsOnBones(3, 3, 3), frame, caps);   // the same three
            var c = On(RowsOnBones(3, 4, 3), frame);         // bones 0, 1 and 2
            var batch = new List<ClothFallback.State> { a, b, c };

            ClothFallback.BoneReads = 0;
            ClothFallback.PoseShared(batch);
            Assert.AreEqual(3, ClothFallback.BoneReads, "one read a bone for the whole renderer (three surfaces would read 9)");
            foreach (var st in batch)
            {
                foreach (int i in st.SkinBones) Same(bones[i].localToWorldMatrix * bind[i], st.SkinM[i], $"bone {i} of a surface");
                Assert.IsTrue(ClothFallback.HasScale(st));
            }
            Assert.AreEqual(a.CapCount, 1);
            Assert.AreEqual(a.CapA[0], b.CapA[0], "the capsule's ends are shared too");
            Assert.AreEqual(a.CapA[0], a.SkinM[0].MultiplyPoint3x4(caps[0].A), "and the same as from the surface's own matrix");
            Assert.AreEqual(a.CapB[0], a.SkinM[0].MultiplyPoint3x4(caps[0].B));

            // the next pass reads the bones again: nothing is kept from the frame before
            bones[1].position += new Vector3(0f, 5f, 0f);
            bones[2].rotation = Quaternion.Euler(0f, 45f, 0f);
            ClothFallback.PoseShared(batch);
            Assert.AreEqual(6, ClothFallback.BoneReads, "three more reads, not nine");
            foreach (var st in batch)
                foreach (int i in st.SkinBones) Same(bones[i].localToWorldMatrix * bind[i], st.SkinM[i], $"bone {i}, second pass");

            // a surface posed alone (PoseNow) reads its own bones and gets the same matrices
            bones[0].position = new Vector3(3f, 0f, 0f);
            ClothFallback.BoneReads = 0;
            Assert.IsTrue(ClothFallback.PoseNow(b));
            Assert.AreEqual(3, ClothFallback.BoneReads, "its three bones, with no other surface to share them");
            Same(bones[0].localToWorldMatrix * bind[0], b.SkinM[0], "bone 0 after it moved");
            // a pass after it reads each bone once again: PoseNow's pass is over, its stamps are stale
            ClothFallback.BoneReads = 0;
            ClothFallback.PoseShared(batch);
            Assert.AreEqual(3, ClothFallback.BoneReads);
        }

        /// <summary>One frame through the Burst job, as ClothView steps it.</summary>
        private static void JobStep(ClothFallback.State st, float dt)
        {
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            Assert.IsTrue(ClothFallback.PoseNow(st));
            bool start = !st.Running || !st.HasSkinPrev;
            ClothFallbackJob.Batch.Add(st); ClothFallbackJob.BatchDt.Add(dt); ClothFallbackJob.BatchStart.Add(start); ClothFallbackJob.BatchFresh.Add(false);
            ClothFallbackJob.Run(results);
            Assert.AreEqual(0, results[0].Status & ClothFallbackJob.SkinBad);
            ClothFallback.AfterJob(st, results[0], start, 0);
        }

        [Test]
        public void TheJobWritesTheAtlasTexelsAsTheManagedWrite()
        {
            var t = RowsOnBones(4, 5, 2);
            var bone = Bone(Vector3.zero, Vector3.zero);
            var st = new ClothFallback.State { Topo = t, Bones = new[] { bone, bone }, Bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity } };
            ClothFallback.Allocate(st);
            var managed = new Vector4[2 * t.Count];
            for (int f = 0; f < 90; f++)
            {
                bone.SetPositionAndRotation(new Vector3(0.4f * f, 0.3f * Mathf.Sin(f * 0.1f), 0f), Quaternion.Euler(0f, f * 0.5f, 25f * Mathf.Sin(f * 0.03f)));
                JobStep(st, 1f / 60f);
            }
            var job = ClothFallbackJob.TexelsOf(0);
            Assert.AreEqual(2 * t.Count, job.Length);
            ClothFallback.Write(st, managed, 0);
            int free = 0, pinned = 0;
            for (int i = 0; i < t.Count; i++)
            {
                Assert.AreEqual(managed[2 * i], job[2 * i], $"slot {i}, the previous texel");
                Assert.AreEqual(job[2 * i], job[2 * i + 1], $"slot {i}: both texels of a slot are the same");
                if (t.Pinned[i]) { pinned++; Assert.AreEqual(0f, job[2 * i].w, "a pin draws skinned"); }
                else
                {
                    free++;
                    Assert.AreEqual(1f, job[2 * i].w, "a free slot draws at its place");
                    Assert.AreEqual(st.X[i], (Vector3)job[2 * i]);
                }
            }
            Assert.AreEqual(t.Free, free);
            Assert.Greater(pinned, 0);

            // the copy ClothView makes into the atlas lands the surface's texels at its place and nowhere else
            var atlas = new Vector4[2 * (t.Count + 6)];
            for (int i = 0; i < atlas.Length; i++) atlas[i] = new Vector4(7f, 7f, 7f, 7f);
            ClothFallbackJob.CopyTexels(0, atlas, 5);
            for (int i = 0; i < 2 * 5; i++) Assert.AreEqual(new Vector4(7f, 7f, 7f, 7f), atlas[i], $"texel {i} before the surface");
            for (int i = 0; i < 2 * t.Count; i++) Assert.AreEqual(job[i], atlas[2 * 5 + i], $"texel {i} of the surface");
            for (int i = 2 * (5 + t.Count); i < atlas.Length; i++) Assert.AreEqual(new Vector4(7f, 7f, 7f, 7f), atlas[i], $"texel {i} after the surface");
        }

        [Test]
        public void TheJobsTexelsAreClearedWhereTheManagedWriteClearsThem()
        {
            // a slot with no mesh vertex, and a free slot that is not finite: skinned, never a NaN in the atlas
            var verts = new List<Vector3> { Vector3.zero, new Vector3(1, 0, 0), new Vector3(float.NaN, 0, 1), new Vector3(1, 0, 1) };
            var t = ClothFallback.Build(verts, new List<float> { 0, 1, 2, 3 }, new List<float> { 0.2f, 1, 1, 1 }, new List<int> { 0, 1, 3 },
                null, 0, 4);
            Assert.IsNotNull(t);
            Assert.AreEqual(-1, t!.Rep[2], "a non-finite vertex has no slot");
            var st = new ClothFallback.State { Topo = t, Bones = null, Bindposes = null, Rigid = Bone(Vector3.zero, Vector3.zero) };
            ClothFallback.Allocate(st);
            JobStep(st, 1f / 60f);
            int bad = -1;
            for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0 && !t.Pinned[i]) bad = i;
            Assert.GreaterOrEqual(bad, 0, "a free slot to poison");
            st.X[bad] = new Vector3(float.NaN, 0f, 0f);
            // a paused frame holds the free slots (no solver runs), so the poisoned slot reaches the texel write
            JobStep(st, 0f);
            var job = ClothFallbackJob.TexelsOf(0);
            var managed = new Vector4[2 * t.Count];
            ClothFallback.Write(st, managed, 0);
            for (int i = 0; i < t.Count; i++)
                Assert.IsTrue(float.IsFinite(job[2 * i].x + job[2 * i].y + job[2 * i].z + job[2 * i].w), $"slot {i} is finite");
            Assert.AreEqual(Vector4.zero, job[2 * bad], "the poisoned slot's texel is cleared");
            Assert.AreEqual(managed[2 * bad], job[2 * bad], "as the managed write clears it");
            Assert.AreEqual(Vector4.zero, job[2 * 2], "a slot with no mesh vertex is cleared (it drew a stale skin before)");
            int sound = -1;
            for (int i = 0; i < t.Count; i++) if (i != bad && t.Rep[i] >= 0 && !t.Pinned[i]) { sound = i; break; }
            Assert.GreaterOrEqual(sound, 0, "a sound free slot");
            Assert.AreEqual(1f, job[2 * sound].w, "a sound free slot still draws at its place");
        }
        /// <summary>
        /// One frame of a surface as ClothView's StepFallbacks and CompleteStep run it (lane B241), near or far: the place
        /// of each slot as drawn (the job's texels), the job's result, the step it took and the game time it simulated.
        /// </summary>
        private static (Vector3[] Drawn, ClothFallbackJob.Result Result, ClothFallback.StepKind Kind, float Time) Frame(ClothFallback.State st, float dt, bool far)
        {
            bool start = !st.Running || !st.HasSkinPrev;
            float clock = st.FarClock;
            var kind = ClothFallback.StepKindOf(st, start, far, dt);
            float time = kind == ClothFallback.StepKind.FarHold ? 0f
                : ClothFallback.StepTime(new ClothFallback.State { FarClock = clock }, kind, dt);
            Assert.IsTrue(ClothFallback.PoseNow(st));
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
            ClothFallbackJob.Batch.Add(st);
            ClothFallbackJob.BatchDt.Add(time);
            ClothFallbackJob.BatchStart.Add(start); ClothFallbackJob.BatchFresh.Add(false);
            ClothFallbackJob.BatchFar.Add((int)kind);
            ClothFallbackJob.BatchLag.Add(ClothFallback.LagAt(st, kind, dt));
            ClothFallbackJob.HalfRate = true;
            ClothFallbackJob.Run(results);
            var r = results[0];
            Assert.AreEqual(0, r.Status & ClothFallbackJob.SkinBad);
            var texels = ClothFallbackJob.TexelsOf(0);
            var t = st.Topo!;
            var drawn = new Vector3[t.Count];
            for (int i = 0; i < t.Count; i++) drawn[i] = texels[2 * i];
            if (kind == ClothFallback.StepKind.FarHold) ClothFallback.StepRan(st, kind, dt, false);
            else
            {
                ClothFallback.AfterJob(st, r, start, 0);
                if (start) { st.Far = false; st.FarClock = 0f; }
                else ClothFallback.StepRan(st, kind, dt, st.Snapped);
            }
            return (drawn, r, kind, time);
        }

        private (ClothFallback.BoneFrame Frame, Transform Bone) Rider()
        {
            var bone = Bone(Vector3.zero, Vector3.zero);
            var frame = new ClothFallback.BoneFrame
            {
                Bones = new[] { bone, bone }, Bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity }, M = new Matrix4x4[2], Stamp = new int[2],
            };
            return (frame, bone);
        }

        [Test]
        public void AFarSurfaceStepsEveryOtherFrameAndItsClothStillMovesEveryFrame()
        {
            float dt = 1f / 60f, way = 0.02f;   // the bone's way in a frame, world units
            var (frame, bone) = Rider();
            var st = On(RowsOnBones(3, 3, 2), frame);
            int slot = -1;
            for (int i = 0; i < st.Topo!.Count; i++) if (!st.Topo.Pinned[i]) { slot = i; break; }
            Assert.GreaterOrEqual(slot, 0, "a free slot to watch");

            // near: a full step a frame; the cloth travels with its bone
            Vector3 prev = default, delta = Vector3.zero;
            for (int f = 0; f < 120; f++)
            {
                bone.position = new Vector3(way * (f + 1), 0f, 0f);
                var (drawn, _, kind, _) = Frame(st, dt, false);
                Assert.AreEqual(ClothFallback.StepKind.Full, kind);
                Assert.AreEqual(st.X[slot], drawn[slot], "near, the cloth draws where its step went");
                if (f == 109) prev = drawn[slot];
                if (f >= 110) delta += drawn[slot] - prev;
                prev = drawn[slot];
            }
            float pace = (delta / 10f).x;
            Assert.That(pace, Is.EqualTo(way).Within(way * 0.15f), "settled cloth travels with its bone");
            float lastStretch = 0f;
            for (int f = 0; f < 30; f++) { bone.position += new Vector3(way, 0f, 0f); lastStretch = Mathf.Max(lastStretch, Frame(st, dt, false).Result.MaxStretch); }
            prev = st.X[slot];

            // far: a step every other frame; the time stepped adds up to the frames' own; what is drawn moves every frame
            int entries = 0, steps = 0, holds = 0, fulls = 0;
            float stepped = 0f, farStretch = 0f, farSpeed = 0f;
            const int frames = 120;
            for (int f = 0; f < frames; f++)
            {
                bone.position += new Vector3(way, 0f, 0f);
                var (drawn, r, kind, time) = Frame(st, dt, true);
                float advance = (drawn[slot] - prev).x;
                prev = drawn[slot];
                stepped += time;
                switch (kind)
                {
                    case ClothFallback.StepKind.Full: fulls++; break;
                    case ClothFallback.StepKind.EnterFar: entries++; break;
                    case ClothFallback.StepKind.FarStep:
                        steps++; farStretch = Mathf.Max(farStretch, r.MaxStretch); farSpeed = Mathf.Max(farSpeed, r.MaxSpeed); break;
                    case ClothFallback.StepKind.FarHold: holds++; break;
                }
                // held or stepped, a far surface's cloth goes the bone's way every frame: it is drawn a frame ahead of its
                // last step, at that step's velocity, so it neither steps at 30 Hz nor trails its pins
                Assert.That(advance, Is.InRange(pace * 0.6f, pace * 1.4f), $"far frame {f}: no stall and no jump ({advance:F4} against {pace:F4})");
            }
            Assert.AreEqual(1, entries, "it enters far once");
            Assert.AreEqual(0, fulls, "a far surface that runs takes no full step");
            Assert.AreEqual(frames - 1, steps + holds, "every other frame steps");
            Assert.That(steps, Is.EqualTo(holds).Within(1));
            Assert.IsFalse(ClothFallbackJob.HalfRate, "the step consumed the far lists");
            // every step simulates just the frames it covers: 119 frames' time here, the last held frame's being still to come
            Assert.That(stepped, Is.EqualTo((frames - 1) * dt).Within(1e-4f), "no game time is lost or stepped twice");
            Assert.That(farStretch, Is.LessThan(lastStretch + 0.1f), $"stretch at half rate {farStretch:F3} against {lastStretch:F3}");
            Assert.IsTrue(st.Far);
            Assert.That(st.FarClock, Is.InRange(0f, dt + 1e-5f));

            // back near: from the place that was drawn, the bone's way a frame (no pop), at the speed it had (no jolt)
            for (int f = 0; f < 30; f++)
            {
                bone.position += new Vector3(way, 0f, 0f);
                var (drawn, r, kind, _) = Frame(st, dt, false);
                float advance = (drawn[slot] - prev).x;
                prev = drawn[slot];
                Assert.AreEqual(f == 0 ? ClothFallback.StepKind.LeaveFar : ClothFallback.StepKind.Full, kind);
                Assert.IsFalse(st.Far);
                Assert.AreEqual(0f, st.FarClock);
                Assert.That(advance, Is.InRange(pace * 0.6f, pace * 1.4f), $"near again, frame {f}: {advance:F4} against {pace:F4}");
                Assert.That(r.MaxSpeed, Is.LessThan(farSpeed * 1.3f + 2f), $"no jolt as it leaves (speed {r.MaxSpeed:F0} against {farSpeed:F0})");
            }
        }

        [Test]
        public void TheStepCanBeScheduledAndCompletedApart()
        {
            float dt = 1f / 60f;
            var bones = new[] { Bone(Vector3.zero, Vector3.zero), Bone(new Vector3(1f, 2f, 3f), new Vector3(0f, 30f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.5f, -1f, 0f)) };
            var frame = new ClothFallback.BoneFrame { Bones = bones, Bindposes = bind, M = new Matrix4x4[2], Stamp = new int[2] };
            var together = On(RowsOnBones(3, 3, 2), frame);
            var apart = On(RowsOnBones(3, 3, 2), frame);
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.ModeOverride = 1;
            for (int f = 0; f < 40; f++)
            {
                bones[1].position = new Vector3(1f + 0.03f * f, 2f, 3f);
                // at once
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
                ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
                Assert.IsTrue(ClothFallback.PoseNow(together));
                ClothFallbackJob.Batch.Add(together); ClothFallbackJob.BatchDt.Add(dt); ClothFallbackJob.BatchStart.Add(!together.Running); ClothFallbackJob.BatchFresh.Add(false);
                ClothFallbackJob.Run(results);
                var atOnce = results[0];
                ClothFallback.AfterJob(together, atOnce, !together.HasSkinPrev, 0);
                // in three parts: the job is in flight between its schedule and its completion
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
                Assert.IsTrue(ClothFallback.PoseNow(apart));
                ClothFallbackJob.Batch.Add(apart); ClothFallbackJob.BatchDt.Add(dt); ClothFallbackJob.BatchStart.Add(!apart.Running); ClothFallbackJob.BatchFresh.Add(false);
                Assert.AreEqual(1, ClothFallbackJob.Pack(0, 0));
                Assert.IsFalse(ClothFallbackJob.Pending, "packed, not started");
                ClothFallbackJob.Schedule();
                Assert.IsTrue(ClothFallbackJob.PackMs > 0f);
                ClothFallbackJob.Complete(results);
                Assert.IsFalse(ClothFallbackJob.Pending, "completed");
                Assert.AreEqual(atOnce.Status, results[0].Status);
                Assert.AreEqual(atOnce.MaxStretch, results[0].MaxStretch, "the same step, in three parts");
                ClothFallback.AfterJob(apart, results[0], !apart.HasSkinPrev, 0);
                for (int i = 0; i < apart.Topo!.Count; i++)
                    Assert.That(Vector3.Distance(together.X[i], apart.X[i]), Is.LessThan(1e-4f), $"slot {i}");
            }
        }

        [Test]
        public void TheHalfRateRuleHasTwoSizesAndCountsTheBodyOnScreen()
        {
            // under 80 pixels high it turns far, and stays far until the body is 104 pixels high again
            Assert.IsTrue(ClothFallback.FarNow(false, 79.9f));
            Assert.IsFalse(ClothFallback.FarNow(false, 80f));
            Assert.IsTrue(ClothFallback.FarNow(true, 103.9f), "no change at one line");
            Assert.IsFalse(ClothFallback.FarNow(true, 104f));
            Assert.IsFalse(ClothFallback.FarNow(true, float.PositiveInfinity));
            // a body 2 units tall, 20 from the eye, a 1000-pixel-high camera of half-angle tan 0.5: 100 pixels
            Assert.That(ClothFallback.BodyPixels(2f, 20f, 0.5f, 1000f), Is.EqualTo(100f).Within(1e-3f));
            Assert.That(ClothFallback.BodyPixels(2f, 40f, 0.5f, 1000f), Is.EqualTo(50f).Within(1e-3f), "half the size at twice the distance");
            Assert.IsTrue(float.IsPositiveInfinity(ClothFallback.BodyPixels(2f, 0f, 0.5f, 1000f)), "no distance: no size");
            Assert.IsTrue(float.IsPositiveInfinity(ClothFallback.BodyPixels(2f, 20f, 0f, 1000f)), "no camera: nobody is far");
            Assert.AreEqual(1f / 30f, ClothFallback.FarStep);

            // the view's decision, frame by frame, from the root drawn this frame
            using var cloth = new ClothView();
            var view = new GameStateView { FrameOverride = 5 };
            const ushort Walker = 17, Still = 4;
            Actor At(ushort slot, string model, float z) => new Actor
            {
                Slot = slot, Id = (ushort)(0x2000 + slot), Kind = 2, Model = model, Drawn = false, Alpha = 1,
                World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, z, 1 },
            };
            void Decide(float z)
            {
                var s = new Snapshot { Update = 3 };
                s.Actors.Add(At(Walker, "w012", z)); s.Actors.Add(At(Still, "c003", 400f));
                view.SetStateForTest(null, s, 1f, decoded: 1);
                // a camera 1000 pixels high, half-angle tan 0.4: a body one unit tall is 1250 / distance pixels
                cloth.DecideFarForTest(view, Vector3.zero, 0.4f, 1000f, 5, Walker, Still);
            }
            Decide(10f);   // 125 pixels
            Assert.IsFalse(cloth.IsFar(Walker), "close: at full rate");
            Assert.IsTrue(cloth.IsFar(Still), "far away across the room: at half rate");
            Decide(16f);   // 78 pixels
            Assert.IsTrue(cloth.IsFar(Walker), "under 80 pixels: far");
            Decide(14f);   // 89 pixels
            Assert.IsTrue(cloth.IsFar(Walker), "over 80 but under 104: still far");
            Decide(13f);   // 96 pixels
            Assert.IsTrue(cloth.IsFar(Walker));
            Decide(12f);   // 104 pixels
            Assert.IsFalse(cloth.IsFar(Walker), "104 pixels: near again");
            Decide(13f);
            Assert.IsFalse(cloth.IsFar(Walker), "96 pixels from near: still near");
            // a forced character is never far, however small
            ClothFallback.Forced.Add("c003");
            try
            {
                Decide(10f);
                Assert.IsFalse(cloth.IsFar(Still), "a forced character's cloth always steps at full rate");
                Assert.IsFalse(cloth.IsFar(Walker), "the other one is judged as before");
            }
            finally { ClothFallback.Forced.Remove("c003"); }
            // with no eye nobody is far
            var planes = new Plane[6];   // no camera: only the far answer is read from this call
            cloth.DecideOffScreenForTest(view, planes, 9, Walker, Still);
            Assert.IsFalse(cloth.IsFar(Still), "no camera: at full rate");
        }
    }
}
