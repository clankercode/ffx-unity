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
            // review B241: how a test chose the steps run is not left to the classes that run after it
            ClothFallbackJob.ModeOverride = -1;
            ClothFallback.ClearCaches();
        }

        /// <summary>
        /// A horizontal sheet of <paramref name="w"/> × <paramref name="h"/> slots whose row <c>r</c> hangs from bone
        /// <c>r % bones</c>; row 0 is pinned. As ClothFallbackTests.Sheet, with a choice of bones a row rides on
        /// (<paramref name="blend"/>: the other rows hang from their bone by 0.6 and from the next by 0.3, weights that do
        /// not sum to 1).
        /// </summary>
        internal static ClothFallback.Topology RowsOnBones(int w, int h, int bones, bool blend = false)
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
                weights[r * w + c] = r == 0 ? new BoneWeight { boneIndex0 = 0, weight0 = 1f }
                    : blend ? new BoneWeight { boneIndex0 = 1 + (r - 1) % (bones - 1), weight0 = 0.6f, boneIndex1 = (r + 1) % bones, weight1 = 0.3f }
                    : new BoneWeight { boneIndex0 = 1 + (r - 1) % (bones - 1), weight0 = 1f };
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
            ClothFallbackJob.WriteState(st);   // lane B243: the job keeps the state; a poke goes into its memory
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
            // as ClothView.CompleteStep keeps the books (review B241: from the step's own report of whether it began again)
            if (kind == ClothFallback.StepKind.FarHold && (r.Status & ClothFallbackJob.Started) == 0) ClothFallback.StepRan(st, kind, dt, false);
            else
            {
                ClothFallback.AfterJob(st, r, start, 0);
                if (st.Snapped) { st.Far = false; st.FarClock = 0f; }
                else ClothFallback.StepRan(st, kind, dt, false);
            }
            return (drawn, r, kind, time);
        }

        /// <summary>A cloth binding on a renderer of its own, its surface on <paramref name="frame"/>: what ClothView ticks.</summary>
        private (ClothView.Binding Item, ClothFallback.State State) Surface(ClothFallback.BoneFrame frame)
        {
            var go = new GameObject("cloth-renderer");
            _made.Add(go);
            var st = On(RowsOnBones(3, 3, 2), frame);
            return (new ClothView.Binding { Renderer = go.AddComponent<MeshRenderer>(), Fallback = st }, st);
        }

        [Test]
        public void AStepThatRanOnIsNotAStartInTheViewsBooks()
        {
            // review B241: the view took every full-rate step for a start (AfterJob's flag from the step's kind), so every
            // surface near the camera was counted as started each frame (51 a frame in the hall), and its slip and its
            // pins' speed were never recorded: the checks that read them saw nothing
            float dt = 1f / 60f;
            var (frame, bone) = Rider();
            var (item, st) = Surface(frame);
            using var cloth = new ClothView();
            var items = new[] { item };
            bool Step(bool cut)
            {
                if (!cloth.StepForTest(items, dt, cut)) return false;
                cloth.CompleteStep();
                ClothFallbackJob.ReadBatch();   // lane B243: the game's step copies nothing back; the test reads the state it asks about
                return true;
            }
            Assert.IsTrue(Step(cut: true));
            Assert.AreEqual(1, ClothView.FallbackStarts, "a cut begins the surface: one start");
            Assert.IsTrue(st.Snapped && st.Running);
            Assert.Greater(st.MaxStretch, 0f, "measured");
            Assert.AreEqual(0, ClothView.FallbackFar);
            Assert.IsFalse(cloth.StepPending, "completed: no step is left in flight");
            for (int f = 1; f <= 60; f++)
            {
                bone.position += new Vector3(0.02f, 0f, 0f);
                Assert.IsTrue(Step(cut: false), $"frame {f}: stepped");
                Assert.AreEqual(0, ClothView.FallbackStarts, $"frame {f}: a step that ran on began nothing");
            }
            Assert.IsFalse(st.Snapped);
            Assert.IsFalse(st.Far, "near the camera: never at half rate");
            Assert.AreEqual(0, ClothView.FallbackFar);
            Assert.Greater(cloth.FallbackPeakPinSpeed, 1f, "the pins' speed is recorded (0.02 units a frame is 1.2 a second)");
            Assert.Greater(cloth.FallbackPeakSlip, 0f, "and the step's slip (a start's is not measured: it read 0 on every frame)");
            Assert.Greater(cloth.FallbackEdges, 0L);
            // a teleport begins it: counted once, in its own frame
            bone.position += new Vector3(50f, 0f, 0f);
            Assert.IsTrue(Step(cut: false));
            Assert.AreEqual(1, ClothView.FallbackStarts, "a warp begins the surface");
            Assert.IsTrue(st.Snapped);
            bone.position += new Vector3(0.02f, 0f, 0f);
            Assert.IsTrue(Step(cut: false));
            Assert.AreEqual(0, ClothView.FallbackStarts, "and not the frame after");
        }

        [Test]
        public void TheViewsBooksCountAHeldFrameAndAWarpOnOne()
        {
            float dt = 1f / 60f;
            var (frame, bone) = Rider();
            var (item, st) = Surface(frame);
            int slot = -1;
            for (int i = 0; i < st.Topo!.Count; i++) if (!st.Topo.Pinned[i]) { slot = i; break; }
            using var cloth = new ClothView();
            var items = new[] { item };
            void Step(bool cut)
            {
                Assert.IsTrue(cloth.StepForTest(items, dt, cut, 0), "stepped: this character is far");
                cloth.CompleteStep();
                ClothFallbackJob.ReadBatch();   // lane B243: the game's step copies nothing back; the test reads the state it asks about
            }
            Step(cut: true);
            Assert.AreEqual(1, ClothView.FallbackStarts);
            Assert.AreEqual(0, ClothView.FallbackFar, "a cut is a full step");
            Step(cut: false);                                   // entering far: a full step
            Assert.IsTrue(st.Far);
            Assert.AreEqual(0, ClothView.FallbackFar);
            Assert.AreEqual(0, ClothView.FallbackStarts);
            for (int f = 0; f < 6; f++)                         // held, step, held, step ...
            {
                Step(cut: false);
                Assert.AreEqual(1, ClothView.FallbackFar, $"far frame {f}");
                Assert.AreEqual(f % 2 == 0 ? 1 : 0, ClothView.FallbackFarHeld, $"far frame {f}: every other frame is held");
                Assert.AreEqual(0, ClothView.FallbackStarts, $"far frame {f}");
                Assert.IsFalse(st.Snapped);
            }
            // a teleport on the next held frame: begun there (a start, so not a held frame), at full rate from there
            bone.position += new Vector3(30f, 0f, 0f);
            Step(cut: false);
            Assert.AreEqual(1, ClothView.FallbackStarts, "a warp on a held frame begins the surface that frame");
            Assert.AreEqual(1, ClothView.FallbackFar);
            Assert.AreEqual(0, ClothView.FallbackFarHeld);
            Assert.IsTrue(st.Snapped && st.Running);
            Assert.IsFalse(st.Far);
            Assert.AreEqual(0f, st.FarClock);
            Assert.Greater(st.X[slot].x, 25f, $"from this frame's skin, where the body is now ({st.X[slot].x:F1})");
            Step(cut: false);                                   // far again: enters with a full step, then holds
            Assert.IsTrue(st.Far);
            Assert.AreEqual(0, ClothView.FallbackStarts);
            Assert.AreEqual(0, ClothView.FallbackFar);
            Step(cut: false);
            Assert.AreEqual(1, ClothView.FallbackFar);
            Assert.AreEqual(1, ClothView.FallbackFarHeld);
        }

        [Test]
        public void AStepInFlightWhoseBuffersAreFreedCompletesToNothing()
        {
            // review B241: ClothView.CompleteStep reads the job's results per surface of its batch: freed while the step was
            // in flight (ClothFallbackJob.Dispose), they are nothing, and the frame ends on the atlas as it is
            float dt = 1f / 60f;
            var (frame, _) = Rider();
            var (item, st) = Surface(frame);
            using var cloth = new ClothView();
            var items = new[] { item };
            Assert.IsTrue(cloth.StepForTest(items, dt, cut: true));
            Assert.IsTrue(cloth.StepPending);
            ClothFallbackJob.Dispose();
            cloth.CompleteStep();
            ClothFallbackJob.ReadBatch();   // lane B243: the game's step copies nothing back; the test reads the state it asks about
            Assert.IsFalse(cloth.StepPending);
            Assert.IsFalse(ClothFallbackJob.HasBuffers);
            Assert.IsFalse(st.Running, "the surface is left as it was; the frame one of them steps begins it again");
            Assert.AreEqual(0, ClothView.FallbackStarts, "nothing came back to count");
            Assert.IsFalse(cloth.StepForTest(new ClothView.Binding[] { }, dt, cut: false), "nothing to step");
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
            float stepped = 0f, farStretch = 0f, farSpeed = 0f, heldStretch = 0f;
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
                    case ClothFallback.StepKind.FarHold:
                        // review B241: the frame between two steps is measured as drawn (its free slots ahead of their state)
                        holds++; heldStretch = Mathf.Max(heldStretch, r.MaxStretch);
                        Assert.Greater(r.Edges, 0, $"held frame {f}: its edges are measured");
                        Assert.AreEqual(0, r.Status & ClothFallbackJob.Started, $"held frame {f}: nothing began again");
                        break;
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
            Assert.That(heldStretch, Is.LessThan(lastStretch + 0.1f), $"stretch on the held frames {heldStretch:F3} against {lastStretch:F3}");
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
                // (lane B243: a pack this small can take no clock tick, so PackMs may read 0: the step below is the proof it ran)
                ClothFallbackJob.Complete(results);
                Assert.IsFalse(ClothFallbackJob.Pending, "completed");
                ClothFallbackJob.ReadState(apart);   // lane B243: the step leaves its state in the job's memory; a copy for the test
                Assert.AreEqual(atOnce.Status, results[0].Status);
                Assert.AreEqual(atOnce.MaxStretch, results[0].MaxStretch, "the same step, in three parts");
                ClothFallback.AfterJob(apart, results[0], !apart.HasSkinPrev, 0);
                for (int i = 0; i < apart.Topo!.Count; i++)
                    Assert.That(Vector3.Distance(together.X[i], apart.X[i]), Is.LessThan(1e-4f), $"slot {i}");
            }
        }

        /// <summary>Review B241: far and running, then the frame after its next half-rate step (a held one).</summary>
        private (ClothFallback.State State, Transform Bone, int Slot, ClothFallback.StepKind Last) ToAHeldFrame()
        {
            float dt = 1f / 60f;
            var (frame, bone) = Rider();
            var st = On(RowsOnBones(3, 3, 2), frame);
            int slot = -1;
            for (int i = 0; i < st.Topo!.Count; i++) if (!st.Topo.Pinned[i]) { slot = i; break; }
            Assert.GreaterOrEqual(slot, 0, "a free slot to watch");
            ClothFallback.StepKind kind = ClothFallback.StepKind.Full;
            for (int f = 0; f < 16 && kind != ClothFallback.StepKind.FarStep; f++) kind = Frame(st, dt, true).Kind;
            Assert.AreEqual(ClothFallback.StepKind.FarStep, kind, "far and running: a half-rate step just ended");
            return (st, bone, slot, kind);
        }

        [Test]
        public void AWarpOnAHeldFrameBeginsTheSurfaceAgainThatFrame()
        {
            // review B241: the frame between two half-rate steps ran no warp test, so a teleport there was drawn a frame
            // late (the cloth where the body was), and caught one frame late by the next step
            float dt = 1f / 60f, limit = ClothFallback.PinJumpBind(dt);   // a held frame's pins move in one frame's game time
            var (st, bone, slot, _) = ToAHeldFrame();

            // a pin at its usual speed on a held frame: its move is measured there, nothing begins, the half rate goes on
            bone.position += new Vector3(0.02f, 0f, 0f);
            var (drawn, r, kind, _) = Frame(st, dt, true);
            Assert.AreEqual(ClothFallback.StepKind.FarHold, kind, "the frame between two steps");
            Assert.AreEqual(0, r.Status & ClothFallbackJob.Started, "at its usual speed: a held frame begins nothing");
            Assert.IsTrue(st.Far);
            Assert.That(r.PinMove * st.Scale, Is.EqualTo(0.02f).Within(1e-3f), "the held frame's pins' move, as a step's");
            float ahead = (drawn[slot] - st.X[slot]).magnitude;
            Assert.That(ahead, Is.LessThan(0.5f), $"a held frame draws its state a frame ahead, not at the pins ({ahead:F2} units)");

            // the half-rate step between; then the body teleports on the next held frame: over the limit for a frame's
            // game time (not a paused frame's teleport size, and not a half-rate step's doubled time)
            bone.position += new Vector3(0.02f, 0f, 0f);
            Assert.AreEqual(ClothFallback.StepKind.FarStep, Frame(st, dt, true).Kind);
            Assert.That(ClothFallback.LagAt(st, ClothFallback.StepKind.FarHold, dt), Is.EqualTo(dt).Within(1e-6f), "the next frame is held");
            float jump = limit * 1.5f;
            Assert.That(jump, Is.LessThan(ClothFallback.PinJumpBind(2f * dt)), "...a jump the next step alone would let pass");
            bone.position += new Vector3(jump, 0f, 0f);
            Vector3 was = st.X[slot];
            var (after, warped, kind2, _) = Frame(st, dt, true);
            Assert.AreEqual(ClothFallback.StepKind.FarHold, kind2);
            Assert.AreNotEqual(0, warped.Status & ClothFallbackJob.Started, "a held frame tests its pins: it began again that frame");
            Assert.IsTrue(st.Snapped && st.Running);
            Assert.IsFalse(st.Far, "at full rate from here, as any surface that began again");
            Assert.AreEqual(0f, st.FarClock);
            // from this frame's skin: the cloth is drawn where the body is now, not where it was a frame ago
            Assert.That(st.Skin[slot].x - was.x, Is.EqualTo(jump).Within(0.5f), "the state's skin is this frame's");
            Assert.That(after[slot].x - was.x, Is.GreaterThan(jump - 3f), $"the cloth drew at the body's new place ({after[slot].x - was.x:F1} of {jump:F1})");

            // the frame after enters far again from that place (nothing moves), and the half rate goes on as before
            var (next, r3, kind3, _) = Frame(st, dt, true);
            Assert.AreEqual(ClothFallback.StepKind.EnterFar, kind3);
            Assert.AreEqual(0, r3.Status & ClothFallbackJob.Started, "no second start");
            Assert.That((next[slot] - after[slot]).magnitude, Is.LessThan(0.5f), "no jump the frame after");
            Assert.IsTrue(st.Far);
            Assert.AreEqual(ClothFallback.StepKind.FarHold, Frame(st, dt, true).Kind);
        }

        [Test]
        public void AHeldFrameKeepsItsClothWithAPinThatMoved()
        {
            // review B241: the frame between two half-rate steps drew its free slots straight ahead of their state, at the
            // last step's velocity. A pin that moved since (under the warp's limit: a fast arm or leg) was not in that
            // velocity, and the edges from it to its cloth drew up to 9x their length (kino07, the orbit): the step's
            // constraints hold over the places a held frame draws now
            float dt = 1f / 60f, move = ClothFallback.PinJumpBind(dt) * 0.8f;   // most of a frame's limit: not a warp
            var (st, bone, slot, _) = ToAHeldFrame();
            Vector3 was = st.X[slot];
            float rest = 0f;
            for (int e = 0; e < st.Topo!.EdgeA.Length; e++)
                if (st.Topo.EdgeA[e] != slot && st.Topo.EdgeB[e] != slot) continue;
                else rest = Mathf.Max(rest, st.Topo.EdgeLen[e] * st.Scale);
            Assert.That(move, Is.GreaterThan(4f * rest), "a move that would stretch the slot's longest edge over 4x, drawn as it was");

            bone.position += new Vector3(move, 0f, 0f);
            var (drawn, r, kind, _) = Frame(st, dt, true);
            Assert.AreEqual(ClothFallback.StepKind.FarHold, kind, "the frame between two steps");
            Assert.AreEqual(0, r.Status & ClothFallbackJob.Started, "under the limit: the half rate goes on");
            Assert.That(r.PinMove * st.Scale, Is.EqualTo(move).Within(1e-3f), "the pin's move is measured there");
            Assert.That(drawn[slot].x - was.x, Is.GreaterThan(move * 0.5f), $"the cloth drew with its pin ({drawn[slot].x - was.x:F1} of {move:F1})");
            Assert.That(r.MaxStretch, Is.LessThan(2f), $"no edge drawn over 2x (the most stretched {r.MaxStretch:F2}x)");
            Assert.AreEqual(was, st.X[slot], "and the surface's state is not moved: the next step starts from where it was");

            // the half-rate step after it goes on from that state, at its pins: begun again by nothing
            var (next, r2, kind2, _) = Frame(st, dt, true);
            Assert.AreEqual(ClothFallback.StepKind.FarStep, kind2);
            Assert.AreEqual(0, r2.Status & ClothFallbackJob.Started, "the step after a held frame begins nothing");
            Assert.That(r2.MaxStretch, Is.LessThan(2f), $"nor does it draw an edge over 2x ({r2.MaxStretch:F2}x)");
            Assert.That((next[slot] - drawn[slot]).magnitude, Is.LessThan(move * 0.5f), "no jump from what the held frame drew");
        }

        [Test]
        public void AHeldFrameDrawsItsClothAFrameAheadAtItsVelocity()
        {
            // lane B241: between two half-rate steps nothing steps, so the cloth is drawn where its state will be a frame
            // on, at that state's velocity: cloth that moves on its own (a sleeve after its arm stops) moves every frame,
            // not every other one. As far as its pins' constraints leave it, which is as far as a step's (the twin here)
            float dt = 1f / 60f;
            var (st, _, slot, _) = ToAHeldFrame();
            var (frame, _) = Rider();
            var twin = On(RowsOnBones(3, 3, 2), frame);          // the same surface, to take a step over the same frame
            ClothFallback.StepKind kind = ClothFallback.StepKind.Full;
            for (int f = 0; f < 16 && kind != ClothFallback.StepKind.FarStep; f++) kind = Frame(twin, dt, true).Kind;
            Assert.AreEqual(ClothFallback.StepKind.FarStep, kind, "the twin is where the first is");
            Vector3 was = st.X[slot], twinWas = twin.X[slot];
            Assert.That((twinWas - was).magnitude, Is.LessThan(1e-3f), "in the same state");
            var swing = new Vector3(6f, 0f, 0f);                // world units a second: the free slots' own move, sideways
            for (int i = 0; i < st.Topo!.Count; i++) if (!st.Topo.Pinned[i]) { st.V[i] = swing; twin.V[i] = swing; }
            ClothFallbackJob.WriteState(st); ClothFallbackJob.WriteState(twin);   // lane B243: the job keeps the state; the pokes go into its memory
            var (drawn, r, heldKind, _) = Frame(st, dt, true);
            var (stepped, r2, stepKind, _) = Frame(twin, dt, false);
            Assert.AreEqual(ClothFallback.StepKind.FarHold, heldKind, "the frame between two steps");
            Assert.AreEqual(ClothFallback.StepKind.LeaveFar, stepKind, "the twin steps over the same frame");
            Assert.AreEqual(0, (r.Status | r2.Status) & ClothFallbackJob.Started, "the pins stood still: nothing begins again");
            Assert.That(r.PinMove, Is.EqualTo(0f), "what moves here is the cloth's own velocity");
            float held = drawn[slot].x - was.x, step = stepped[slot].x - twinWas.x;
            Assert.That(step, Is.GreaterThan(0.01f), $"a step carries the cloth on by its velocity ({step:F3})");
            Assert.That(held, Is.GreaterThan(step * 0.5f), $"the held frame carries it on too ({held:F3} against {step:F3})");
            Assert.That(held, Is.LessThan(step * 2f + 0.01f), $"and no further than a step ({held:F3} against {step:F3})");
        }

        [Test]
        public void AStepInFlightIsCompletedBeforeItsBuffersAreFreed()
        {
            // review B241: the buffers are freed on quit, before a domain reload and when the caches are cleared. A step
            // scheduled but not completed is waited for first, and its completion returns nothing (no throw, no stale copy)
            float dt = 1f / 60f;
            var (frame, _) = Rider();
            var st = On(RowsOnBones(3, 3, 2), frame);
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.ModeOverride = 1;
            void Pack()
            {
                Assert.IsTrue(ClothFallback.PoseNow(st));
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
                ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
                ClothFallbackJob.Batch.Add(st); ClothFallbackJob.BatchDt.Add(dt); ClothFallbackJob.BatchStart.Add(true); ClothFallbackJob.BatchFresh.Add(false);
                ClothFallbackJob.BatchFar.Add(0); ClothFallbackJob.BatchLag.Add(0f);
                ClothFallbackJob.HalfRate = true;
                Assert.AreEqual(1, ClothFallbackJob.Pack(0, 0));
            }
            for (int round = 0; round < 3; round++)
            {
                Pack();
                Assert.IsTrue(ClothFallbackJob.HasBuffers);
                ClothFallbackJob.Schedule();
                ClothFallbackJob.Dispose();
                ClothFallbackJob.Complete(results);   // ClothView.CompleteStep's call, after the frame ended early
                Assert.AreEqual(0, results.Count, "nothing comes back for a step whose buffers are gone");
                Assert.IsFalse(ClothFallbackJob.HasBuffers, "the buffers stay freed");
                Assert.IsFalse(ClothFallbackJob.Pending);
                Assert.IsFalse(ClothFallbackJob.HalfRate);
                Assert.IsFalse(st.Running, "the surface's state is not touched");
                // and the next step packs, is scheduled and completed again (the buffers are made anew)
                Pack();
                ClothFallbackJob.Schedule();
                ClothFallbackJob.Complete(results);
                Assert.AreEqual(1, results.Count, $"round {round}: scheduled, then completed");
                Assert.AreNotEqual(0, results[0].Status & ClothFallbackJob.Started, "a first frame begins");
                Assert.AreEqual(0, results[0].Status & ClothFallbackJob.SkinBad);
                Assert.Greater(results[0].MaxStretch, 0f, "a measured step came back");
                ClothFallback.AfterJob(st, results[0], true, 0);
                Assert.IsTrue(st.Running);
                st.Running = false;
            }
        }

        [Test]
        public void AFrameIsSharedOnlyOverTheSameSkeleton()
        {
            // review B241: a shared frame's bones and bind poses skin every surface that takes it (a renderer's bones are
            // read once a pass), so a surface may take one only when both are its own: a renderer's mesh swapped in
            // place (ClassicLibrary.SwapSkinnedMesh) brings its bind poses, and a binding may still be on the last mesh's
            var bones = new[] { Bone(Vector3.zero, Vector3.zero), Bone(new Vector3(1f, 2f, 3f), new Vector3(0f, 30f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.5f, -1f, 0f)) };
            var swapped = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.25f, -2f, 0f)) };
            var go = new GameObject("cloth-renderer");
            _made.Add(go);
            var renderer = go.AddComponent<MeshRenderer>();
            var modelCloth = new List<ClothView.Binding>();
            ClothFallback.State Of(Transform[] b, Matrix4x4[] p)
            {
                var st = new ClothFallback.State
                {
                    Topo = RowsOnBones(3, 3, 2), Bones = b, Bindposes = p, Capsules = Array.Empty<ClothFallback.Capsule>(),
                };
                ClothFallback.Allocate(st);
                st.Frame = ClothFallback.SharedFrame(st, renderer, modelCloth);
                Assert.IsNotNull(st.Frame);
                return st;
            }
            void Bind(ClothFallback.State st) => modelCloth.Add(new ClothView.Binding { Renderer = renderer, Fallback = st });

            var first = Of(bones, bind);
            Assert.IsNull(ClothFallback.SharedFrame(new ClothFallback.State { Bones = null, Bindposes = null }, renderer, modelCloth), "a rigid surface: no frame");
            Bind(first);
            // the same skeleton, as a renderer gives it twice (other arrays, the same bones and bind poses): shared
            var second = Of(new[] { bones[0], bones[1] }, new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.5f, -1f, 0f)) });
            Assert.AreSame(first.Frame, second.Frame, "a surface of the same skeleton shares the renderer's frame");
            Assert.AreEqual(2, second.SkinM.Length);
            // another mesh's bind poses on the same bones, or another bone in the list, or another count: a frame of its own
            var other = Of(bones, swapped);
            Assert.AreNotSame(first.Frame, other.Frame, "another mesh's bind poses are not a frame's to share");
            Assert.AreEqual(swapped[1], other.Frame!.Bindposes[1]);
            var reboned = Of(new[] { bones[0], Bone(Vector3.zero, Vector3.zero) }, bind);
            Assert.AreNotSame(first.Frame, reboned.Frame, "a replaced bone is not shared");
            var one = Of(new[] { bones[1] }, new[] { bind[1] });
            Assert.AreNotSame(first.Frame, one.Frame, "another count is not shared");

            // the renderer's mesh is swapped in place: its surfaces are prepared again over the new bind poses, while a
            // binding earlier in the list is still on the last mesh's. The next surface of the swapped mesh takes the
            // swapped frame, and every surface is skinned from its own skeleton
            modelCloth.Clear();
            Bind(second);                                    // still the last mesh's
            var again = Of(new[] { bones[0], bones[1] }, new[] { swapped[0], swapped[1] });
            Bind(again);                                     // the first surface, prepared again
            Assert.AreSame(again.Frame, ClothFallback.SharedFrame(again, renderer, modelCloth), "asked again: its own frame");
            var late = Of(new[] { bones[0], bones[1] }, new[] { swapped[0], swapped[1] });
            Assert.AreSame(again.Frame, late.Frame, "a second surface of the swapped mesh shares its frame");
            Assert.AreNotSame(second.Frame, late.Frame);
            Bind(late);
            Bind(reboned);
            Bind(one);
            var batch = new List<ClothFallback.State> { second, again, late, reboned, one };
            ClothFallback.BoneReads = 0;
            ClothFallback.PoseShared(batch);
            foreach (var st in batch)
                foreach (int i in st.SkinBones)
                    if (i < st.Bones!.Length) Same(st.Bones[i].localToWorldMatrix * st.Bindposes![i], st.SkinM[i], $"bone {i} of a surface over its own frame");
            // each skeleton's bones are read once: 2 for the last mesh's frame, 2 for the swapped one (two surfaces), 1 each
            // for the reboned and the one-bone surface
            Assert.AreEqual(7, ClothFallback.BoneReads);
            Assert.AreEqual(again.SkinM[1], late.SkinM[1]);
            Assert.AreNotEqual(second.SkinM[1], late.SkinM[1], "the last mesh's bind pose does not skin the swapped mesh's cloth");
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
