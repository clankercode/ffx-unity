// FFXU (lane B243, cloth-job-state): the C# cloth's state in the job's memory, and the pose in the job.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B243: a C# cloth surface's simulation state lives in ClothFallbackJob's memory: the job reads and writes it
    /// in place, a frame brings only what changed, and the game's step (Pack, Schedule, Complete) copies nothing back.
    /// The main thread poses nothing: the job skins every slot, takes the scale and places the body's capsules from the
    /// bone matrices, each renderer's read once and copied once.
    /// </summary>
    public sealed class ClothJobStateTests
    {
        private readonly List<GameObject> _made = new();

        [SetUp]
        public void SetUp()
        {
            ClothFallbackJob.ModeOverride = 1;
            ClothFallbackJob.Dispose();   // no surface of an earlier test holds memory here
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _made) UnityEngine.Object.DestroyImmediate(go);
            _made.Clear();
            ClothFallbackJob.ModeOverride = -1;
        }

        private Transform Bone(Vector3 position)
        {
            var go = new GameObject("cloth-job-state-bone");
            _made.Add(go);
            go.transform.position = position;
            return go.transform;
        }

        private static ClothFallback.State On(ClothFallback.Topology t, Transform[]? bones, Matrix4x4[]? bind,
            ClothFallback.Capsule[]? caps = null)
        {
            var st = new ClothFallback.State { Topo = t, Bones = bones, Bindposes = bind, Capsules = caps ?? Array.Empty<ClothFallback.Capsule>() };
            ClothFallback.Allocate(st);
            return st;
        }

        /// <summary>A surface stepped once (anywhere), its state in the job's memory: for a test of another part's rule.</summary>
        internal static ClothFallback.State Held()
        {
            var st = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), null, null);
            Step(st, Dt, true);
            Assert.IsNotNull(st.Mem, "its state is the job's");
            return st;
        }

        /// <summary>
        /// The game's step of one surface, as ClothView runs it: packed, scheduled, completed. Nothing is read back into
        /// the managed arrays (<see cref="ClothFallbackJob.ReadState"/> is a copy on request).
        /// </summary>
        private static ClothFallbackJob.Result Step(ClothFallback.State st, float dt, bool start)
        {
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
            ClothFallbackJob.Batch.Add(st);
            ClothFallbackJob.BatchDt.Add(dt);
            ClothFallbackJob.BatchStart.Add(start);
            ClothFallbackJob.BatchFresh.Add(false);
            Assert.AreEqual(1, ClothFallbackJob.Pack(0, 0));
            ClothFallbackJob.Schedule();
            ClothFallbackJob.Complete(results);
            Assert.AreEqual(1, results.Count);
            return results[0];
        }

        private static void Near(Vector3 a, Vector3 b, float within, string because)
        {
            Assert.That(Vector3.Distance(a, b), Is.LessThan(within), $"{because} ({a:F4} against {b:F4})");
        }

        private const float Dt = 1f / 60f;

        [Test]
        public void AKeptFrameStepsOnTheStateTheJobKeeps()
        {
            // a surface's state is the job's from its first step on: a kept frame steps on from where the last one left
            // it, in the same memory, and reaches what a twin stepping a copy of that state reaches
            var t = ClothOwnCamerasTests.RowsOnBones(3, 3, 2);
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0.5f, 0.5f, 0.5f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var st = On(t, bones, bind);
            Assert.IsNull(st.Mem, "no step yet: no memory");
            var first = Step(st, Dt, true);
            Assert.AreNotEqual(0, first.Status & ClothFallbackJob.Started, "a first frame begins");
            Assert.IsNotNull(st.Mem, "its first step takes its memory");
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
            var mem = st.Mem;
            for (int f = 1; f < 30; f++)
            {
                bones[1].position = new Vector3(0.5f + 0.02f * f, 0.5f, 0.5f);
                var r = Step(st, Dt, false);
                Assert.AreEqual(0, r.Status & (ClothFallbackJob.Started | ClothFallbackJob.NotFinite | ClothFallbackJob.SkinBad), $"frame {f}: a kept frame steps on");
                Assert.AreSame(mem, st.Mem, $"frame {f}: the same memory");
            }
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks, "one surface, one block: nothing is taken a frame");

            // ... and it is the state the job kept, whoever the managed arrays are: a twin starts this frame from a copy
            // of it, the managed arrays of the first are cleared, and both end the frame in the same places
            ClothFallbackJob.ReadState(st);
            var twin = On(t, bones, bind);
            Array.Copy(st.X, twin.X, t.Count); Array.Copy(st.V, twin.V, t.Count);
            Array.Copy(st.Skin, twin.Skin, t.Count); Array.Copy(st.SkinPrev, twin.SkinPrev, t.Count);
            Array.Clear(st.X, 0, t.Count); Array.Clear(st.V, 0, t.Count);   // nothing on the main thread keeps the state
            bones[1].position += new Vector3(0.03f, 0.01f, 0f);
            var a = Step(st, Dt, false);
            var b = Step(twin, Dt, false);
            Assert.AreEqual(a.Status, b.Status, "the same step");
            Assert.That(a.MaxStretch, Is.EqualTo(b.MaxStretch).Within(1e-4f));
            ClothFallbackJob.ReadState(st);
            ClothFallbackJob.ReadState(twin);
            for (int i = 0; i < t.Count; i++) Near(st.X[i], twin.X[i], 1e-4f, $"slot {i}: the state the job kept");
        }

        [Test]
        public void TheGamesStepCopiesNoStateBack()
        {
            // the game's step leaves the state where the job wrote it. The managed arrays are not written (whoever reads
            // them asks for a copy), while the texels the job wrote hold the places it stepped to
            var t = ClothOwnCamerasTests.RowsOnBones(4, 4, 2);
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(1f, 0f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var st = On(t, bones, bind);
            Step(st, Dt, true);
            bones[1].position = new Vector3(1f, 0.4f, 0f);
            var r = Step(st, Dt, false);
            Assert.AreEqual(0, r.Status & (ClothFallbackJob.Started | ClothFallbackJob.SkinBad));
            var texels = ClothFallbackJob.TexelsOf(0);
            int free = 0;
            for (int i = 0; i < t.Count; i++)
            {
                Assert.AreEqual(Vector3.zero, st.X[i], $"slot {i}: the game's step copies nothing into the managed arrays");
                Assert.AreEqual(Vector3.zero, st.V[i], $"slot {i}: no velocity either");
                if (t.Pinned[i]) continue;
                free++;
            }
            Assert.Greater(free, 0);
            ClothFallbackJob.ReadState(st);
            for (int i = 0; i < t.Count; i++)
            {
                if (t.Pinned[i]) continue;
                Assert.AreEqual(st.X[i], (Vector3)texels[2 * i], $"slot {i}: the copy is of the place the job drew");
            }
        }

        [Test]
        public void TheJobsPoseMatchesTheManagedPose()
        {
            // the job skins, scales and places the body's capsules itself (ClothFallback.Pose and SkinNow on the main
            // thread, before): bones turned, moved and scaled, frame by frame, a skinned and a rigid surface
            var t = ClothOwnCamerasTests.RowsOnBones(3, 3, 2);
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.2f, -0.1f, 0f)) };
            var caps = new[] { new ClothFallback.Capsule(1, new Vector3(0.1f, -1f, 0.2f), new Vector3(-0.2f, -3f, 0.4f), 0.6f) };
            var st = On(t, bones, bind, caps);
            st.CapsuleRadius[0] = 0.5f;
            var twin = On(t, bones, bind, caps);
            twin.CapsuleRadius[0] = 0.5f;
            // review B243: a surface whose rows hang from two bones by weights that do not sum to 1 (the job normalizes,
            // as the managed skin does): its blend is compared too
            var mixedT = ClothOwnCamerasTests.RowsOnBones(3, 3, 2, blend: true);
            var mixed = On(mixedT, bones, bind);
            var mixedTwin = On(mixedT, bones, bind);
            var rigidT = ClothOwnCamerasTests.RowsOnBones(3, 3, 2);
            var rigid = On(rigidT, null, null);
            rigid.Rigid = bones[0];
            var rigidTwin = On(rigidT, null, null);
            rigidTwin.Rigid = bones[0];
            for (int f = 0; f < 12; f++)
            {
                bones[0].SetPositionAndRotation(new Vector3(0.5f * f, 0.2f * Mathf.Sin(f), 0f), Quaternion.Euler(10f * f, 25f * f, 5f * f));
                bones[0].localScale = new Vector3(1f + 0.05f * f, 1.3f, 0.8f);
                bones[1].SetPositionAndRotation(new Vector3(0.3f * f, 1f, 0.1f * f), Quaternion.Euler(0f, 40f * f, 30f * Mathf.Sin(f * 0.7f)));
                bones[1].localScale = new Vector3(1.2f, 0.7f + 0.03f * f, 1.1f);
                var r = Step(st, Dt, f == 0);
                Assert.AreEqual(0, r.Status & (ClothFallbackJob.SkinBad | ClothFallbackJob.NotFinite), $"frame {f}");
                ClothFallbackJob.ReadState(st);
                ClothFallback.AfterJob(st, r, f == 0, 0);   // as ClothView keeps the books: the job's scale is the surface's
                Assert.IsTrue(ClothFallback.SkinNow(twin), $"frame {f}: the managed pose");
                Assert.That(st.Scale, Is.EqualTo(twin.Scale).Within(1e-3f), $"frame {f}: the scale");
                Assert.That(r.Scale, Is.EqualTo(twin.Scale).Within(1e-3f), $"frame {f}: the scale reported");
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0) continue;
                    Near(st.Skin[i], twin.Skin[i], 1e-3f, $"frame {f}, slot {i}: the skin");
                }
                var placed = ClothFallbackJob.CapsulesOf(st);
                Assert.AreEqual(twin.CapCount, placed.Length, $"frame {f}: the body's capsules");
                for (int c = 0; c < placed.Length; c++)
                {
                    Near(placed[c].A, twin.CapA[c], 1e-3f, $"frame {f}, capsule {c}: one end");
                    Near(placed[c].B, twin.CapB[c], 1e-3f, $"frame {f}, capsule {c}: the other end");
                    Assert.That(placed[c].R, Is.EqualTo(twin.CapR[c] + ClothFallback.CollisionMargin * twin.Scale).Within(1e-3f), $"frame {f}, capsule {c}: the radius");
                }

                // a rigid surface: its own matrix
                var rigidResult = Step(rigid, Dt, f == 0);
                ClothFallbackJob.ReadState(rigid);
                ClothFallback.AfterJob(rigid, rigidResult, f == 0, 0);
                Assert.IsTrue(ClothFallback.SkinNow(rigidTwin));
                Assert.That(rigid.Scale, Is.EqualTo(rigidTwin.Scale).Within(1e-3f), $"frame {f}: a rigid surface's scale");
                for (int i = 0; i < rigidT.Count; i++)
                {
                    if (rigidT.Rep[i] < 0) continue;
                    Near(rigid.Skin[i], rigidTwin.Skin[i], 1e-3f, $"frame {f}, slot {i}: a rigid surface's skin");
                }

                // a blended surface: its rows weighted to two bones, the weights not summing to 1
                var mixedResult = Step(mixed, Dt, f == 0);
                Assert.AreEqual(0, mixedResult.Status & (ClothFallbackJob.SkinBad | ClothFallbackJob.NotFinite), $"frame {f}: the blended surface");
                ClothFallbackJob.ReadState(mixed);
                ClothFallback.AfterJob(mixed, mixedResult, f == 0, 0);
                Assert.IsTrue(ClothFallback.SkinNow(mixedTwin), $"frame {f}: the managed pose of the blended surface");
                Assert.That(mixed.Scale, Is.EqualTo(mixedTwin.Scale).Within(1e-3f), $"frame {f}: the blended surface's scale");
                for (int i = 0; i < mixedT.Count; i++)
                {
                    if (mixedT.Rep[i] < 0) continue;
                    Near(mixed.Skin[i], mixedTwin.Skin[i], 1e-3f, $"frame {f}, blended slot {i}: the skin");
                }
            }
        }

        [Test]
        public void ARenderersBonesAreReadOnceAndItsMatricesCopiedOnce()
        {
            // B241's one-read frame, in the job's pack: a renderer's bones are read once for all of its cloth surfaces,
            // and its skin matrices go into the job's memory once (not a copy a surface)
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var frame = new ClothFallback.BoneFrame { Bones = bones, Bindposes = bind };
            var a = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), bones, bind);
            var b = On(ClothOwnCamerasTests.RowsOnBones(3, 4, 2), bones, bind);
            a.Frame = frame;
            b.Frame = frame;
            var rigid = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), null, null);
            rigid.Rigid = bones[0];
            Step(a, Dt, true);
            Step(b, Dt, true);
            Step(rigid, Dt, true);

            ClothFallback.BoneReads = 0;
            ClothFallbackJob.FrameCopies = 0;
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
            foreach (var s in new[] { a, b, rigid }) { ClothFallbackJob.Batch.Add(s); ClothFallbackJob.BatchDt.Add(Dt); ClothFallbackJob.BatchStart.Add(false); ClothFallbackJob.BatchFresh.Add(false); }
            Assert.AreEqual(3, ClothFallbackJob.Pack(0, 0));
            ClothFallbackJob.Schedule();
            ClothFallbackJob.Complete(results);
            Assert.AreEqual(3, results.Count);
            var union = new HashSet<int>(a.SkinBones);
            foreach (int bone in b.SkinBones) union.Add(bone);
            Assert.AreEqual(union.Count, ClothFallback.BoneReads, "each of the renderer's bones is read once for both of its surfaces (a rigid surface reads none)");
            Assert.AreEqual(1, ClothFallbackJob.FrameCopies, "its skin matrices are copied into the job's memory once (a rigid surface brings its own)");
        }

        [Test]
        public void AStoppedSurfaceGivesItsMemoryBack()
        {
            // off screen, its renderer gone, a bad skin: ClothFallback.Stop. The surface keeps no state, and it takes
            // memory anew when it steps again
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var st = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), bones, bind);
            var mem = st.Mem;
            Assert.IsNull(mem);
            Step(st, Dt, true);
            Assert.IsNotNull(st.Mem);
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
            ClothFallback.Stop(new ClothView.Binding { Fallback = st });
            Assert.IsNull(st.Mem, "a stopped surface holds no memory");
            Assert.AreEqual(0, ClothFallbackJob.LiveBlocks, "and none is held for it");
            Assert.IsFalse(st.Running);
            Step(st, Dt, true);
            Assert.IsNotNull(st.Mem, "it steps again: it takes memory again");
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
        }

        [Test]
        public void QuitFreesEverySurfacesMemoryAndSoDoesTheViewsDispose()
        {
            // ClothFallbackJob.Dispose runs on quit and before a domain reload (its hook); ClothView.Dispose (the effects
            // runtime's OnDestroy; review B243: nothing frees it on a disable alone) runs it too
            var st = Held();
            Assert.IsTrue(ClothFallbackJob.HasBuffers);
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
            ClothFallbackJob.Dispose();
            Assert.IsNull(st.Mem, "quit: no surface keeps its state");
            Assert.AreEqual(0, ClothFallbackJob.LiveBlocks);
            Assert.IsFalse(ClothFallbackJob.HasBuffers, "and the native buffers are freed");

            var again = Held();
            Assert.IsTrue(ClothFallbackJob.HasBuffers);
            var cloth = new ClothView();
            cloth.Dispose();
            Assert.IsNull(again.Mem, "the view's disposal: no surface keeps its state");
            Assert.AreEqual(0, ClothFallbackJob.LiveBlocks);
            Assert.IsFalse(ClothFallbackJob.HasBuffers, "and the native buffers are freed");
        }

        [Test]
        public void AMemoryReleasedWhileAStepIsInFlightIsGivenBackWhenTheStepEnds()
        {
            // a surface that stops between the schedule and the completion lets go of its memory at once, but its ranges
            // are not another surface's while the step is still writing them
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var a = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), bones, bind);
            var b = On(ClothOwnCamerasTests.RowsOnBones(3, 4, 2), bones, bind);
            Step(a, Dt, true);
            Step(b, Dt, true);
            Assert.AreEqual(2, ClothFallbackJob.LiveBlocks);
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
            foreach (var s in new[] { a, b }) { ClothFallbackJob.Batch.Add(s); ClothFallbackJob.BatchDt.Add(Dt); ClothFallbackJob.BatchStart.Add(false); ClothFallbackJob.BatchFresh.Add(false); }
            Assert.AreEqual(2, ClothFallbackJob.Pack(0, 0));
            ClothFallbackJob.Schedule();
            ClothFallbackJob.Release(a);
            Assert.IsNull(a.Mem, "it stopped: it holds no memory");
            Assert.AreEqual(2, ClothFallbackJob.LiveBlocks, "its ranges are not given while the step writes them");
            ClothFallbackJob.Complete(results);
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks, "given back once the step ended");
            // the other surface's state was not touched by it
            var r = Step(b, Dt, false);
            Assert.AreEqual(0, r.Status & (ClothFallbackJob.Started | ClothFallbackJob.NotFinite | ClothFallbackJob.SkinBad), "the other surface steps on");
        }

        [Test]
        public void ARoomChangeWhileAStepIsInFlightGivesEachBlockBackOnce()
        {
            // review B243: a surface stops while a step is in flight, and the room changes before the step ends. The block it
            // let go of waits once to be given back (the room change must not take it again): in the spare list twice, it
            // would be handed to two surfaces of the new room, and they would hold one range
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var a = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), bones, bind);
            var b = On(ClothOwnCamerasTests.RowsOnBones(3, 4, 2), bones, bind);
            Step(a, Dt, true);
            Step(b, Dt, true);
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear(); ClothFallbackJob.BatchFresh.Clear();
            ClothFallbackJob.BatchFar.Clear(); ClothFallbackJob.BatchLag.Clear();
            foreach (var s in new[] { a, b }) { ClothFallbackJob.Batch.Add(s); ClothFallbackJob.BatchDt.Add(Dt); ClothFallbackJob.BatchStart.Add(false); ClothFallbackJob.BatchFresh.Add(false); }
            Assert.AreEqual(2, ClothFallbackJob.Pack(0, 0));
            ClothFallbackJob.Schedule();
            ClothFallbackJob.Release(a);      // its binding is reset before the step ends
            ClothFallbackJob.ReleaseAll();    // and the room changes meanwhile
            Assert.IsNull(b.Mem, "the room change: no surface keeps its memory");
            Assert.AreEqual(2, ClothFallbackJob.LiveBlocks, "nothing is given while the step writes it");
            ClothFallbackJob.Complete(results);
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual(0, ClothFallbackJob.LiveBlocks, "each block once: the step ended");

            // three surfaces of the new room take blocks: three, each its own
            var fresh = new ClothFallback.State[3];
            for (int k = 0; k < fresh.Length; k++)
            {
                fresh[k] = On(ClothOwnCamerasTests.RowsOnBones(3 + k, 3, 2), bones, bind);
                Step(fresh[k], Dt, true);
            }
            Assert.AreEqual(3, ClothFallbackJob.LiveBlocks);
            for (int i = 0; i < fresh.Length; i++)
                for (int j = 0; j < i; j++)
                {
                    Assert.AreNotSame(fresh[j].Mem, fresh[i].Mem, $"surfaces {j} and {i} do not share a block");
                    Assert.AreNotEqual(fresh[j].Mem!.Slot, fresh[i].Mem!.Slot, $"surfaces {j} and {i} do not share a slot range");
                }
            foreach (var s in fresh)
            {
                var r = Step(s, Dt, false);
                Assert.AreEqual(0, r.Status & (ClothFallbackJob.Started | ClothFallbackJob.NotFinite | ClothFallbackJob.SkinBad), "each steps on in its own range");
            }
        }

        [Test]
        public void ASurfaceRebuiltForAnotherMeshTakesNewMemoryAndGivesTheOldBack()
        {
            // review B243: a surface that still holds memory is rebuilt for another topology (the pack's Fits finds the old
            // block the wrong size): it takes a block for the new one, and the old one is given back, not kept
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var st = On(ClothOwnCamerasTests.RowsOnBones(3, 3, 2), bones, bind);
            Step(st, Dt, true);
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks);
            var rebuilt = ClothOwnCamerasTests.RowsOnBones(5, 6, 2);
            st.Topo = rebuilt;
            ClothFallback.Allocate(st);   // as Prepare does for the new mesh
            Step(st, Dt, true);
            Assert.IsNotNull(st.Mem, "it takes memory for the new topology");
            Assert.AreEqual(rebuilt.Count, st.Mem!.Count, "a block of the new topology's size");
            // (the block may be the old one, back from the spare list: what must not stay is a second held block)
            Assert.AreEqual(1, ClothFallbackJob.LiveBlocks, "the old block went back: none is kept for it");
            ClothFallbackJob.Release(st);
            Assert.AreEqual(0, ClothFallbackJob.LiveBlocks, "and the new one with it");
        }

        [Test]
        public void GrowingTheMemoryKeepsTheEarlierSurfacesState()
        {
            // the arenas grow as surfaces come (never a frame's allocation), and what they held is carried over
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(0f, 1f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var first = On(ClothOwnCamerasTests.RowsOnBones(4, 6, 2), bones, bind);
            Step(first, Dt, true);
            for (int f = 0; f < 12; f++) Step(first, Dt, false);
            ClothFallbackJob.ReadState(first);
            var before = (Vector3[])first.X.Clone();
            int slots = first.Topo!.Count;
            for (int k = 0; k < 14; k++)
            {
                var later = On(ClothOwnCamerasTests.RowsOnBones(5 + 2 * k, 8, 2), bones, bind);
                Step(later, Dt, true);
                slots += later.Topo!.Count;
            }
            Assert.Greater(slots, 256, "more slots than the arenas start with: they grew");
            Assert.AreEqual(15, ClothFallbackJob.LiveBlocks);
            var r = Step(first, Dt, false);
            Assert.AreEqual(0, r.Status & (ClothFallbackJob.Started | ClothFallbackJob.NotFinite | ClothFallbackJob.SkinBad), "the first surface steps on, not again");
            ClothFallbackJob.ReadState(first);
            for (int i = 0; i < first.Topo.Count; i++) Near(before[i], first.X[i], 0.05f, $"slot {i}: its place survived the growth");
        }

        [Test]
        public void TheHandoffTakesThePlacesTheJobKept()
        {
            // the game's cloth takes a surface over from where the C# cloth drew it: its places are the job's, not the
            // managed arrays (which the game's step does not write)
            var t = ClothOwnCamerasTests.RowsOnBones(4, 4, 2);
            var bones = new[] { Bone(Vector3.zero), Bone(new Vector3(1f, 0f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var st = On(t, bones, bind);
            Step(st, Dt, true);
            for (int f = 1; f < 6; f++)
            {
                bones[1].position = new Vector3(1f + 0.01f * f, 0.1f * f, 0f);
                Step(st, Dt, false);
            }
            var drawn = ClothFallbackJob.TexelsOf(0);   // the places the last step drew: the state's
            Assert.AreEqual(Vector3.zero, st.X[0], "the managed places were never written by the game's step");
            st.Running = true;
            Assert.IsTrue(ClothFallback.SkinNow(st), "the skin the game's cloth draws from");
            Assert.IsTrue(ClothFallback.BeginHandoff(st, t.Count));
            int compared = 0;
            for (int i = 0; i < t.Count; i++)
            {
                if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                Near(st.Offset[i], (Vector3)drawn[2 * i] - st.Skin[i], 1e-3f, $"slot {i}: the blend starts where the cloth was drawn");
                compared++;
            }
            Assert.Greater(compared, 0);
        }
    }
}
