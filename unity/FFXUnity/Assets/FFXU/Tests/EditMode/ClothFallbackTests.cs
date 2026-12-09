// FFXU (lane B194, hd-sleeves): the C# cloth for surfaces the game leaves unsimulated (ClothFallback): it hangs,
// follows its pins, keeps its length, stays out of the body, holds when paused, snaps on warps, agrees across frame
// rates and game speeds, and (with FFXU_HD_CENSUS_DIR) covers every cloth part of c001..c008 and c101..c108.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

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

        private ClothFallback.State Rig(ClothFallback.Topology t, out Transform bone, ClothFallback.Capsule[]? caps = null)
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
            JobStep(st, 1f / 60f);
            Assert.IsTrue(st.Snapped, "the first frame back starts again");
            Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f));
            Assert.That(st.MaxSpeed, Is.LessThan(1f), "a restart has no velocity");
            for (int i = 0; i < t.Count; i++) Assert.That(Vector3.Distance(st.X[i], bone.position), Is.LessThan(10f), $"slot {i} hangs at the body");
            JobStep(st, 1f / 60f);
            Assert.IsFalse(st.Snapped);
            Assert.That(MaxEdgeStretch(st), Is.LessThan(1.1f), "the frame after keeps its length");
        }

        /// <summary>One frame through the Burst job, as ClothView steps it.</summary>
        private static void JobStep(ClothFallback.State st, float dt, bool snap = false)
        {
            var results = new List<ClothFallbackJob.Result>();
            ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear();
            Assert.IsTrue(ClothFallback.PoseNow(st));
            bool start = snap || !st.Running || !st.HasSkinPrev;
            ClothFallbackJob.Batch.Add(st); ClothFallbackJob.BatchDt.Add(dt); ClothFallbackJob.BatchStart.Add(start);
            ClothFallbackJob.Run(results);
            Assert.AreEqual(0, results[0].Status & ClothFallbackJob.SkinBad);
            ClothFallback.AfterJob(st, results[0], start, 0);
        }

        /// <summary>The Burst step and the managed step agree frame by frame (a swing against a capsule, a pause, a warp).</summary>
        [Test]
        public void TheBurstStepMatchesTheManagedStep()
        {
            var t = Sheet(5, 6);
            var cap = new ClothFallback.Capsule(0, new Vector3(-2f, -4f, 1.0f), new Vector3(6f, -4f, 1.0f), 1.2f);
            var a = Rig(t, out var boneA, new[] { cap });
            var b = Rig(t, out var boneB, new[] { cap });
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

        /// <summary>40 surfaces of Yuna's sleeve size (~60 free slots each) step in well under a millisecond.</summary>
        [Test]
        public void FortySurfacesStepCheaply()
        {
            var states = new List<ClothFallback.State>();
            var bones = new List<Transform>();
            for (int k = 0; k < 40; k++) { var t = Sheet(8, 9); states.Add(Rig(t, out var bone)); bones.Add(bone); }
            var results = new List<ClothFallbackJob.Result>();
            void Frame(int f)
            {
                ClothFallbackJob.Batch.Clear(); ClothFallbackJob.BatchDt.Clear(); ClothFallbackJob.BatchStart.Clear();
                for (int k = 0; k < states.Count; k++)
                {
                    bones[k].position = new Vector3(k * 10f + Mathf.Sin(f * 0.1f), 0f, 0f);
                    ClothFallback.PoseNow(states[k]);
                    ClothFallbackJob.Batch.Add(states[k]); ClothFallbackJob.BatchDt.Add(1f / 60f);
                    ClothFallbackJob.BatchStart.Add(!states[k].Running);
                }
                ClothFallbackJob.Run(results);
                for (int k = 0; k < states.Count; k++) ClothFallback.AfterJob(states[k], results[k], ClothFallbackJob.BatchStart[k], 0);
            }
            for (int f = 0; f < 10; f++) Frame(f);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int Frames = 100;
            for (int f = 10; f < 10 + Frames; f++) Frame(f);
            double ms = sw.Elapsed.TotalMilliseconds / Frames;
            int free = 0; foreach (var s in states) free += s.Topo!.Free;
            TestContext.WriteLine($"40 surfaces, {free} free slots: {ms:F3} ms a frame (editor)");
            Assert.That(ms, Is.LessThan(5.0), "a frame of 40 surfaces");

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
                    int matched = 0, total = 0, free = 0;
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
                        if (topo.AutoPins > 0) autoPinned++;
                        if (swapped && !transfer)
                            TestContext.WriteLine($"  {high} m{mesh}p{prim} ({surface.Count} slots, {topo.Pins} pins, {topo.AutoPins} auto): " +
                                "no c00x counterpart → C# cloth");
                    }
                    TestContext.WriteLine(swapped
                        ? $"{high}: cloth parts {total}, game cloth via transfer {matched}, C# cloth only {total - matched}, free slots {free}"
                        : $"{low}: cloth parts {total}, all game cloth (C# cloth when camera-culled), free slots {free}");
                }
            }
            TestContext.WriteLine($"census: {parts} parts, {transfers} transfers, {fallbacks} with a C# cloth, {autoPinned} pinned at their bone");
            Assert.That(parts, Is.GreaterThan(0));
        }
    }
}
