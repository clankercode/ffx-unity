// FFXU (lane B241, cloth-own-cameras): the C# cloth's cost a surface: the bones of a renderer are read once for all
// of its cloth surfaces, the Burst step writes the atlas texels, and a character small on screen steps at half rate
// and is drawn blended between its steps (never a 30 Hz step).
#nullable enable
using System;
using System.Collections.Generic;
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
        private static void Same(Matrix4x4 expected, Matrix4x4 actual, string what) =>
            Assert.That((expected - actual).FrobeniusNorm(), Is.EqualTo(0f), what);

        [Test]
        public void SurfacesOfOneRendererReadEachBoneOnce()
        {
            var bones = new[] { Bone(Vector3.zero, Vector3.zero), Bone(new Vector3(1f, 2f, 3f), new Vector3(0f, 30f, 0f)), Bone(new Vector3(-2f, 1f, 4f), new Vector3(20f, 0f, 0f)) };
            var bind = new[] { Matrix4x4.identity, Matrix4x4.Translate(new Vector3(0.5f, -1f, 0f)), Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 15f)) };
            var frame = new ClothFallback.BoneFrame { Bones = bones, Bindposes = bind, M = new Matrix4x4[3], Stamp = new int[3] };
            var caps = new[] { new ClothFallback.Capsule(0, new Vector3(-1f, -3f, 1f), new Vector3(4f, -3f, 1f), 0.8f) };
            // three surfaces of one renderer riding on overlapping bones; the first two also share a body capsule
            var a = On(RowsOnBones(3, 3, 3), frame, caps);   // bones 0 and 1
            var b = On(RowsOnBones(3, 3, 3), frame, caps);   // bones 0 and 1
            var c = On(RowsOnBones(3, 4, 3), frame);         // bones 0, 1 and 2
            var batch = new List<ClothFallback.State> { a, b, c };

            ClothFallback.BoneReads = 0;
            ClothFallback.PoseShared(batch);
            Assert.AreEqual(3, ClothFallback.BoneReads, "one read a bone for the whole renderer (three surfaces would read 7)");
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
            Assert.AreEqual(6, ClothFallback.BoneReads, "three more reads, not six or seven");
            foreach (var st in batch)
                foreach (int i in st.SkinBones) Same(bones[i].localToWorldMatrix * bind[i], st.SkinM[i], $"bone {i}, second pass");

            // a surface posed alone (PoseNow) reads its own bones and gets the same matrices
            bones[0].position = new Vector3(3f, 0f, 0f);
            ClothFallback.BoneReads = 0;
            Assert.IsTrue(ClothFallback.PoseNow(b));
            Assert.AreEqual(2, ClothFallback.BoneReads, "its two bones, with no other surface to share them");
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
    }
}
