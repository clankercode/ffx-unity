// FFXU (lane B202, smoke-cost): PyreSmoke's Burst build against its managed reference, scene by scene.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PyreSmokeJobsTests
    {
        [SetUp] public void SetUp() => EffectReplacements.Reset();
        [TearDown] public void TearDown() => EffectReplacements.Reset();

        // What the eye sees, not bit equality. Most vertices agree to 1e-5 of their size. Where a ribbon turns on a very
        // short step (its oldest end, a tight coil far off), the turn's width cap is taken from two nearly equal
        // coordinates, and a last-bit difference between Burst's and Mono's floats moves that cap by a per cent or so.
        // (The worst seen: 0.31 px, at a trail's last point, where the smoke has faded to nothing.) So: every vertex
        // within half a 1080p pixel of the reference, every attribute within 2 %, at most one in a hundred (or 8) past 2e-3.
        private const float Tolerance = 2e-3f, Loose = 2e-2f, MaxPixels = 0.5f;

        private sealed class Snap
        {
            public readonly List<Vector3> Pos = new();
            public readonly List<Vector4> A = new(), B = new();
            public readonly List<Vector2> C = new();
            public readonly List<ushort> Idx = new();
            public int Lights, Culled;
            public Camera Camera;
            public void Take(PyreSmoke s, Camera camera) { Camera = camera; s.SnapshotMeshForTest(Pos, A, B, C, Idx); Lights = s.MostLights; Culled = s.PlacedCulled; }
        }

        private static (Snap jobs, Snap managed) BuildBoth(PyreSmoke smoke, Camera camera)
        {
            var jobs = new Snap();
            var managed = new Snap();
            smoke.UseJobs = true;
            smoke.FlushForTest(camera, gamma: true);
            jobs.Take(smoke, camera);
            smoke.UseJobs = false;
            smoke.FlushForTest(camera, gamma: true);
            managed.Take(smoke, camera);
            smoke.UseJobs = true;
            return (jobs, managed);
        }

        private static float AssertSame(Snap jobs, Snap managed, string what)
        {
            Assert.That(jobs.Pos.Count, Is.EqualTo(managed.Pos.Count), what + ": vertices");
            Assert.That(jobs.Idx, Is.EqualTo(managed.Idx), what + ": indices");
            Assert.That(jobs.Culled, Is.EqualTo(managed.Culled), what + ": culled flies");
            float most = 0, pixels = 0;
            int far = 0;
            // a 1080p screen's pixels per world unit at distance 1, from the camera's vertical field of view
            var cam = jobs.Camera;
            float pxPerUnit = 1080f / (2f * Mathf.Tan(0.5f * cam.fieldOfView * Mathf.Deg2Rad));
            var eye = cam.transform.position;
            for (int i = 0; i < jobs.Pos.Count; i++)
            {
                float d = PyreSmoke.VertexDiffForTest(jobs.Pos[i], jobs.A[i], jobs.B[i], jobs.C[i],
                    managed.Pos[i], managed.A[i], managed.B[i], managed.C[i]);
                if (d > most) most = d;
                if (d > Tolerance) far++;
                // by distance from the eye (a vertex behind the camera has no screen size; its distance still bounds the move)
                float depth = Mathf.Max(1f, (managed.Pos[i] - eye).magnitude);
                float px = (jobs.Pos[i] - managed.Pos[i]).magnitude / depth * pxPerUnit;
                if (px > pixels) pixels = px;
                string at = $"{what}: vertex {i} of {jobs.Pos.Count} jobs {Full(jobs.Pos[i], jobs.A[i], jobs.B[i], jobs.C[i])} "
                    + $"managed {Full(managed.Pos[i], managed.A[i], managed.B[i], managed.C[i])}";
                if (!(px <= MaxPixels)) Assert.Fail($"{at}: {px:G4} px apart");
                if (!(d <= Loose)) Assert.Fail($"{at}: attribute difference {d:G4}");
            }
            Assert.That(far, Is.LessThanOrEqualTo(Math.Max(8, jobs.Pos.Count / 100)), $"{what}: vertices past {Tolerance}");
            TestContext.WriteLine($"{what}: {jobs.Pos.Count} vertices, {jobs.Idx.Count} indices, largest difference {most:G4}, "
                + $"{far} past {Tolerance}, largest {pixels:G3} px");
            return most;
        }

        private static string Full(Vector3 p, Vector4 a, Vector4 b, Vector2 c) =>
            $"p({p.x:G9}, {p.y:G9}, {p.z:G9}) a({a.x:G9}, {a.y:G9}, {a.z:G9}) b({b.x:G9}, {b.y:G9}, {b.z:G9}, {b.w:G9}) c({c.x:G9})";

        private static Camera MakeCamera(GameObject go, Vector3 at, Vector3 lookAt)
        {
            var camera = go.AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(at, Quaternion.LookRotation(lookAt - at));
            return camera;
        }

        [Test]
        public void DeathBurstsBuildTheSameMeshAsTheManagedReference()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests bursts");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 8, -70), new Vector3(0, 10, 0));
                // a small, a medium and a maximum-size death at different ages: flashes, rising flies, fading trails
                smoke.Play(new Vector3(-20, 2, 0), 6f, 11u, 0, 0.2f);
                smoke.Play(new Vector3(0, 2, 5), 14f, 22u, 0, 1.4f);
                smoke.Play(new Vector3(22, 4, 10), 40f, 33u, 0, 3.1f);
                Assert.That(smoke.ActiveFlies, Is.GreaterThan(PyreSmoke.Flies * 2));
                var (jobs, managed) = BuildBoth(smoke, camera);
                Assert.That(jobs.Pos.Count, Is.GreaterThan(1000));
                AssertSame(jobs, managed, "three bursts");
                Assert.That(jobs.Lights, Is.EqualTo(managed.Lights), "lights");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void EveryAgeOfAMaximumBurstBuildsTheSameMesh()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests ages");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(5, 12, -55), new Vector3(0, 15, 0));
                var tick = new EffectContext(1f / 30f, 0, null, camera, true, null, Matrix4x4.identity);
                smoke.Play(new Vector3(0, 2, 0), 40f, 4242u, 0, 0f);
                float most = 0;
                int frames = 0;
                // the whole burst, a thirtieth of a second at a time, until it ends
                while (smoke.Showing > 0 && frames < 400)
                {
                    smoke.Tick(null, tick);
                    if (smoke.Showing == 0) break;
                    var (jobs, managed) = BuildBoth(smoke, camera);
                    most = Math.Max(most, AssertSame(jobs, managed, $"frame {frames}"));
                    frames++;
                }
                Assert.That(frames, Is.GreaterThan(100), "the burst played");
                TestContext.WriteLine($"{frames} frames, largest difference {most:G4}");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void PlacedFliesBuildTheSameMeshIncludingCullingAndReleases()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests placed");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 5, -50), new Vector3(0, 5, 0));
                var tick = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                // a field room's crowd: flies in front, far, to the side (culled), behind; one seeded mid-life
                var handles = new List<PyreSmoke.PlacedFlyHandle>();
                for (int i = 0; i < 90; i++)
                {
                    float a = i * 0.37f;
                    var at = new Vector3(Mathf.Sin(a) * (10 + i), 2 + (i % 7), Mathf.Cos(a) * (10 + i) - 10);
                    handles.Add(smoke.SpawnPlaced(at, 0.4f + 0.6f * ((i * 13) % 10) / 10f, 0.8f + (i % 5) * 0.4f, (uint)(1000 + i),
                        history: 0.6f + (i % 4) * 0.2f, group: i % 3, heroBoost: i % 11 == 0 ? 1.4f : 1f));
                }
                var seedPts = new Vector3[10];
                for (int k = 0; k < seedPts.Length; k++) seedPts[k] = new Vector3(-3f - k * 0.5f, 6f - k * 0.3f, 4f);
                smoke.SeedPlacedTrail(handles[1], seedPts, seedPts.Length, 0.9f, 0.7f);
                float t = 0, most = 0;
                for (int step = 0; step < 90; step++)
                {
                    t += 1f / 60f;
                    smoke.Tick(null, tick);
                    for (int i = 0; i < handles.Count; i++)
                    {
                        float a = i * 0.37f + t * (0.5f + (i % 3) * 0.3f);
                        var pos = new Vector3(Mathf.Sin(a) * (10 + i), 2 + (i % 7) + t * 2f, Mathf.Cos(a) * (10 + i) - 10);
                        smoke.UpdatePlaced(handles[i], pos, 0.85f, 1.2f, 1f / 60f);
                    }
                    if (step == 40) for (int i = 0; i < handles.Count; i += 9) smoke.ReleasePlaced(handles[i]);
                    if (step % 6 != 0) continue;
                    var (jobs, managed) = BuildBoth(smoke, camera);
                    most = Math.Max(most, AssertSame(jobs, managed, $"step {step}"));
                }
                var (j, m) = BuildBoth(smoke, camera);
                Assert.That(j.Culled, Is.GreaterThan(0), "some flies are outside the view");
                Assert.That(j.Pos.Count, Is.GreaterThan(500), "and the rest drew trails");
                TestContext.WriteLine($"largest difference {most:G4}");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void BurstsAndPlacedFliesTogetherAndNaNsBuildTheSameMesh()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests mixed");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 6, -60), new Vector3(0, 6, 0));
                var tick = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                smoke.Play(new Vector3(4, 2, 0), 9f, 7777u, 0, 1.1f);
                var h1 = smoke.SpawnPlaced(new Vector3(-12, 8, 5), 0.9f, 1.5f, 11u, group: 1);
                var h2 = smoke.SpawnPlaced(new Vector3(12, 8, 5), 0.9f, 1.5f, 22u, group: 2);
                var bad = smoke.SpawnPlaced(new Vector3(0, 8, 5), 0.9f, 1.5f, 33u, group: 2);
                for (int i = 1; i <= 20; i++)
                {
                    smoke.Tick(null, tick);
                    smoke.UpdatePlaced(h1, new Vector3(-12 + i * 0.2f, 8 + i * 0.1f, 5), 0.9f, 1.5f, 1f / 60f);
                    smoke.UpdatePlaced(h2, new Vector3(12 - i * 0.2f, 8 + i * 0.1f, 5), 0.9f, 1.5f, 1f / 60f);
                    smoke.UpdatePlaced(bad, i == 10 ? new Vector3(float.NaN, 0, 0) : new Vector3(0, 8 + i * 0.1f, 5), 0.9f, 1.5f, 1f / 60f);
                }
                var (jobs, managed) = BuildBoth(smoke, camera);
                AssertSame(jobs, managed, "burst + placed + NaN sample");
                // the NaN as the fly's own place: neither build draws it
                smoke.UpdatePlaced(bad, new Vector3(float.NaN, 0, 0), 0.9f, 1.5f, 1f / 60f);
                (jobs, managed) = BuildBoth(smoke, camera);
                AssertSame(jobs, managed, "NaN head");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void PausedFramesKeepTheJobsMeshBitForBit()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests paused");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 6, -60), new Vector3(0, 6, 0));
                smoke.UseJobs = true;
                smoke.Play(new Vector3(0, 2, 0), 20f, 99u, 0, 1.6f);
                var h = smoke.SpawnPlaced(new Vector3(-8, 8, 5), 0.9f, 1.5f, 11u, group: 1);
                var step = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                var pause = new EffectContext(0f, 0, null, camera, true, null, Matrix4x4.identity);
                // the paused updates repeat the last position exactly (-8 + 20 * 0.3f is not -2f in float)
                var last = Vector3.zero;
                for (int i = 1; i <= 20; i++) { smoke.Tick(null, step); last = new Vector3(-8 + i * 0.3f, 8, 5); smoke.UpdatePlaced(h, last, 0.9f, 1.5f, 1f / 60f); }
                smoke.FlushForTest(camera, gamma: true);
                var first = new Snap(); first.Take(smoke, camera);
                for (int i = 0; i < 5; i++) { smoke.Tick(null, pause); smoke.UpdatePlaced(h, last, 0.9f, 1.5f, 0f); smoke.FlushForTest(camera, gamma: true); }
                var later = new Snap(); later.Take(smoke, camera);
                Assert.That(later.Pos, Is.EqualTo(first.Pos), "positions freeze when paused");
                Assert.That(later.A, Is.EqualTo(first.A));
                Assert.That(later.B, Is.EqualTo(first.B));
                Assert.That(later.C, Is.EqualTo(first.C));
                Assert.That(later.Idx, Is.EqualTo(first.Idx));
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheJobsBuildAllocatesNothingPerFrame()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests alloc");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 6, -60), new Vector3(0, 6, 0));
                var tick = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);
                smoke.UseJobs = true;
                smoke.Play(new Vector3(0, 2, 0), 30f, 5u, 0, 1.2f);
                var handles = new PyreSmoke.PlacedFlyHandle[40];
                for (int i = 0; i < handles.Length; i++) handles[i] = smoke.SpawnPlaced(new Vector3(i - 20, 6, 3), 0.8f, 1.2f, (uint)i);
                float t = 0;
                void Frame()
                {
                    t += 1f / 60f;
                    smoke.Tick(null, tick);
                    for (int i = 0; i < handles.Length; i++)
                        smoke.UpdatePlaced(handles[i], new Vector3(i - 20 + Mathf.Sin(t + i), 6 + t, 3), 0.8f, 1.2f, 1f / 60f);
                    smoke.FlushForTest(camera, gamma: true);
                }
                for (int i = 0; i < 5; i++) Frame();
                FFXU.Tests.Allocations.None("jobs build steady-state frame", Frame);
                Assert.That(smoke.Vertices, Is.GreaterThan(500));
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
