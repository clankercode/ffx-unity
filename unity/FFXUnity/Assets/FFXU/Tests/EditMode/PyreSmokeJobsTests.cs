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
            // (NUnit walks a list an object at a time: it is asked only for the words of a difference)
            bool sameIndices = jobs.Idx.Count == managed.Idx.Count;
            for (int i = 0; sameIndices && i < jobs.Idx.Count; i++) sameIndices = jobs.Idx[i] == managed.Idx[i];
            if (!sameIndices) Assert.That(jobs.Idx, Is.EqualTo(managed.Idx), what + ": indices");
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
                if (px <= MaxPixels && d <= Loose) continue;
                string at = $"{what}: vertex {i} of {jobs.Pos.Count} jobs {Full(jobs.Pos[i], jobs.A[i], jobs.B[i], jobs.C[i])} "
                    + $"managed {Full(managed.Pos[i], managed.A[i], managed.B[i], managed.C[i])}";
                if (!(px <= MaxPixels)) Assert.Fail($"{at}: {px:G4} px apart");
                Assert.Fail($"{at}: attribute difference {d:G4}");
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

        [Test]
        public void EdgeCountsInfFarOffScreenAndShortTrailsBuildTheSameMesh()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests edges");
            var smoke = new PyreSmoke(null);
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 6, -60), new Vector3(0, 6, 0));
                var tick = new EffectContext(1f / 60f, 0, null, camera, true, null, Matrix4x4.identity);

                // 0 flies
                var (j0, m0) = BuildBoth(smoke, camera);
                Assert.That(j0.Pos.Count, Is.EqualTo(0));
                AssertSame(j0, m0, "0 flies");

                // 1 placed fly with very short trail (2 samples, tiny dt) and near-straight bend (atan2 stability)
                var h1 = smoke.SpawnPlaced(new Vector3(0, 6, 0), 0.9f, 1.2f, 101u, group: 1);
                var (j1, m1) = BuildBoth(smoke, camera);
                Assert.That(j1.Pos.Count, Is.EqualTo(4), "1 fly single sample: quad only");
                AssertSame(j1, m1, "1 fly no trail");

                smoke.UpdatePlaced(h1, new Vector3(0.001f, 6f, 0f), 0.9f, 1.2f, 1e-4f);
                var (js, ms) = BuildBoth(smoke, camera);
                AssertSame(js, ms, "1 fly very short trail");

                // Stationary coincident samples + near-straight 0.002 rad turns
                var straight = smoke.SpawnPlaced(new Vector3(-5, 6, 0), 0.9f, 1.4f, 102u, group: 1);
                for (int k = 1; k <= 20; k++)
                {
                    float x = -5f + k * 0.5f;
                    float y = 6f + (k % 2 == 0 ? 0f : 0.001f); // ~0.002 rad zig-zag (where acos suffered cancellation)
                    smoke.UpdatePlaced(straight, new Vector3(x, y, 0f), 0.9f, 1.4f, 1f / 60f);
                }
                var stationary = smoke.SpawnPlaced(new Vector3(5, 6, 0), 0.8f, 1.0f, 103u, group: 1);
                for (int k = 0; k < 10; k++) smoke.UpdatePlaced(stationary, new Vector3(5, 6, 0), 0.8f, 1.0f, 1f / 60f);
                var (jb, mb) = BuildBoth(smoke, camera);
                float bendDiff = AssertSame(jb, mb, "near-straight + stationary");
                Assert.That(bendDiff, Is.LessThan(1e-4f), "atan2 turn cap matches tightly on near-straight segments");

                // Far off-screen, behind camera, NaN, +Inf, -Inf placed flies
                var far = smoke.SpawnPlaced(new Vector3(1e5f, 1e5f, 1e5f), 0.9f, 1.2f, 104u, group: 2);
                var behind = smoke.SpawnPlaced(new Vector3(0, 6, -500f), 0.9f, 1.2f, 105u, group: 2);
                var posInf = smoke.SpawnPlaced(new Vector3(float.PositiveInfinity, 6, 0), 0.9f, 1.2f, 106u, group: 2);
                var negInf = smoke.SpawnPlaced(new Vector3(0, float.NegativeInfinity, 0), 0.9f, 1.2f, 107u, group: 2);
                var infSample = smoke.SpawnPlaced(new Vector3(1, 6, 0), 0.9f, 1.2f, 108u, group: 2);
                for (int k = 1; k <= 6; k++)
                {
                    smoke.UpdatePlaced(far, new Vector3(1e5f + k, 1e5f, 1e5f), 0.9f, 1.2f, 1f / 60f);
                    smoke.UpdatePlaced(behind, new Vector3(0, 6 + k, -500f), 0.9f, 1.2f, 1f / 60f);
                    smoke.UpdatePlaced(posInf, new Vector3(float.PositiveInfinity, 6, 0), 0.9f, 1.2f, 1f / 60f);
                    smoke.UpdatePlaced(negInf, new Vector3(0, float.NegativeInfinity, 0), 0.9f, 1.2f, 1f / 60f);
                    smoke.UpdatePlaced(infSample, k == 3 ? new Vector3(0, float.PositiveInfinity, 0) : new Vector3(1 + k * 0.2f, 6, 0), 0.9f, 1.2f, 1f / 60f);
                }
                var (je, me) = BuildBoth(smoke, camera);
                Assert.That(je.Culled, Is.GreaterThanOrEqualTo(4), "far/behind/inf heads culled");
                AssertSame(je, me, "far/behind/inf/nan placed");

                // Max capacity: 2 x 200 = 400 burst flies + 256 placed flies (B581)
                smoke.Kill();
                smoke.Play(new Vector3(-15, 2, 0), 80f, 501u, 0, 1.2f);
                smoke.Play(new Vector3(15, 2, 0), 80f, 502u, 0, 0.2f); // includes flash
                Assert.That(smoke.ActiveFlies, Is.EqualTo(PyreSmoke.MaxBurstFlies));
                var allPlaced = new PyreSmoke.PlacedFlyHandle[PyreSmoke.MaxPlaced];
                for (int i = 0; i < PyreSmoke.MaxPlaced; i++)
                {
                    allPlaced[i] = smoke.SpawnPlaced(new Vector3((i % 16) * 2f - 15f, 2f + (i / 16) * 0.5f, 5f), 0.85f, 1.1f, (uint)(2000 + i), group: 3);
                }
                for (int step = 0; step < 5; step++)
                {
                    smoke.Tick(null, tick);
                    for (int i = 0; i < PyreSmoke.MaxPlaced; i++)
                        smoke.UpdatePlaced(allPlaced[i], new Vector3((i % 16) * 2f - 15f + step * 0.1f, 2f + (i / 16) * 0.5f + step * 0.05f, 5f), 0.85f, 1.1f, 1f / 60f);
                }
                var (jmax, mmax) = BuildBoth(smoke, camera);
                Assert.That(jmax.Pos.Count, Is.GreaterThan(5000));
                Assert.That(jmax.Pos.Count, Is.LessThanOrEqualTo(PyreSmoke.MaxVertices));
                Assert.That(jmax.Idx.Count, Is.LessThanOrEqualTo(PyreSmoke.MaxIndices));
                AssertSame(jmax, mmax, "max capacity (192 burst + 256 placed)");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void RoomChangesDisposalDeterminismAndSpeedSwitchesAreSafe()
        {
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests lifecycle");
            var prevSandbox = PyreSmoke.SandboxCamera;
            try
            {
                var camera = MakeCamera(go, new Vector3(0, 6, -55), new Vector3(0, 6, 0));
                PyreSmoke.SandboxCamera = camera;

                // 20 full create/build/Kill/Dispose cycles (plus double Dispose): no NativeArray leak or crash
                for (int cycle = 0; cycle < 20; cycle++)
                {
                    var s = new PyreSmoke(null);
                    s.UseJobs = true;
                    s.Play(new Vector3(0, 2, 0), 15f, (uint)(cycle + 1), 0, 0.8f);
                    var h = s.SpawnPlaced(new Vector3(cycle * 0.1f, 5, 0), 0.9f, 1.2f, (uint)(cycle + 100));
                    s.UpdatePlaced(h, new Vector3(cycle * 0.1f + 0.5f, 5.5f, 0), 0.9f, 1.2f, 1f / 30f);
                    s.FlushForTest(camera, gamma: true);
                    Assert.That(s.Vertices, Is.GreaterThan(0));
                    s.Kill();
                    s.Dispose();
                    s.Dispose(); // idempotent
                }

                // Determinism, x1/x2/x4 speed steps, look switch (UseJobs toggle), and B79 skip-rebuild when paused
                var smoke = new PyreSmoke(null);
                try
                {
                    smoke.UseJobs = true;
                    var h = smoke.SpawnPlaced(new Vector3(-2, 6, 0), 0.9f, 1.4f, 77u, group: 1);
                    float[] speeds = { 1f, 2f, 4f, 1f };
                    float x = -2f;
                    for (int si = 0; si < speeds.Length; si++)
                    {
                        float dt = speeds[si] / 60f;
                        var stepCtx = new EffectContext(dt, 0, null, camera, true, null, Matrix4x4.identity);
                        for (int k = 0; k < 5; k++)
                        {
                            x += 0.2f * speeds[si];
                            smoke.Tick(null, stepCtx);
                            smoke.UpdatePlaced(h, new Vector3(x, 6f + 0.1f * k, 0f), 0.9f, 1.4f, dt);
                        }
                        var (j, m) = BuildBoth(smoke, camera);
                        AssertSame(j, m, $"speed x{speeds[si]}");
                    }

                    // Determinism: two jobs builds of the exact same state match bit-for-bit
                    smoke.UseJobs = true;
                    smoke.FlushForTest(camera, gamma: true);
                    var d1 = new Snap(); d1.Take(smoke, camera);
                    smoke.FlushForTest(camera, gamma: true);
                    var d2 = new Snap(); d2.Take(smoke, camera);
                    Assert.That(d2.Pos, Is.EqualTo(d1.Pos), "jobs build is deterministic");
                    Assert.That(d2.A, Is.EqualTo(d1.A));
                    Assert.That(d2.B, Is.EqualTo(d1.B));
                    Assert.That(d2.C, Is.EqualTo(d1.C));
                    Assert.That(d2.Idx, Is.EqualTo(d1.Idx));

                    // Paused skip-rebuild rule under UseJobs = true
                    var pauseCtx = new EffectContext(0f, 0, null, camera, true, null, Matrix4x4.identity);
                    var lastPos = new Vector3(x, 6f + 0.4f, 0f);
                    long buildsBefore = smoke.Builds;
                    for (int i = 0; i < 6; i++)
                    {
                        smoke.Tick(null, pauseCtx);
                        smoke.UpdatePlaced(h, lastPos, 0.9f, 1.4f, 0f);
                        smoke.NotePlacedContext(camera, gamma: true);
                        smoke.EnqueueForTest(camera);
                    }
                    Assert.That(smoke.Builds, Is.EqualTo(buildsBefore), "jobs path skips rebuild on unchanged paused frames");
                }
                finally { smoke.Dispose(); }
            }
            finally
            {
                PyreSmoke.SandboxCamera = prevSandbox;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BenchProbeAllocsDoesNotCountOwnSpanCreationAndResetsDepth()
        {
            bool prevOn = BenchProbe.On;
            bool prevAllocs = BenchProbe.Allocs;
            try
            {
                BenchProbe.Reset();
                BenchProbe.On = true;
                BenchProbe.Allocs = true;

                // Unpaired Begin followed by Reset must not poison the next span's alloc stack
                BenchProbe.Begin();
                BenchProbe.Reset();

                long s = BenchProbe.Begin();
                BenchProbe.End("review.zero", s);
                BenchProbe.EndFrame();

                var list = new List<BenchCost>();
                BenchProbe.Report(list, 1);
                Assert.That(list.Count, Is.EqualTo(1));
                Assert.That(list[0].marker, Is.EqualTo("probe/review.zero"));
                // First-time GetOrAdd allocates ~1.5 MB for BenchSeries; End must read AllocCounter before GetOrAdd
                Assert.That(list[0].alloc_bytes_per_frame, Is.LessThan(4096.0),
                    "BenchProbe must not attribute its own Span/BenchSeries allocation to the measured span");
            }
            finally
            {
                BenchProbe.On = prevOn;
                BenchProbe.Allocs = prevAllocs;
                BenchProbe.Reset();
            }
        }
    
        [Test]
        public void ACameraInsideTheSwarmSeesCappedDimmedFliesTheSameInBothBuilds()
        {
            // lane B581 (owner 2026-12-20 sins06 close-up): a battle's close-up camera (16.4 degrees) inside a big death's
            // swarm; before, a fly a metre off filled the frame with haze. Now no trail is wider than NearMaxHalfPx of
            // 540 on the screen, no light shows at or before the near plane, and the jobs build agrees with the managed one
            if (!PyreSmoke.Available) Assert.Ignore("PyreSmoke's shader does not run here");
            var go = new GameObject("PyreSmokeJobsTests swarm camera");
            var smoke = new PyreSmoke(null);
            try
            {
                smoke.Play(new Vector3(0, 10, 0), 60f, 7771u, 0, 1.4f);
                Assert.That(smoke.LastFlyCount, Is.EqualTo(PyreSmoke.MaxFlies), "a body this big releases the full 200");
                var camera = MakeCamera(go, new Vector3(0, 30, -200), new Vector3(0, 10, 0));
                camera.fieldOfView = 16.4f;
                camera.nearClipPlane = 0.5f;
                smoke.FlushForTest(camera, gamma: true);
                // the eye a metre behind a fly that is out and rising, looking along the same line as before
                Vector3 head = default;
                bool found = false;
                for (int b = 0; b < PyreSmoke.Bursts && !found; b++)
                    for (int f = 20; f < 60 && !found; f++)
                        found = smoke.Head(b, f, out head);
                Assert.That(found, "a fly of the burst is out");
                var forward = (new Vector3(0, 10, 0) - new Vector3(0, 30, -200)).normalized;
                camera.transform.SetPositionAndRotation(head - forward * 1.0f, Quaternion.LookRotation(forward));
                var (jobs, managed) = BuildBoth(smoke, camera);
                AssertSame(jobs, managed, "camera inside the swarm");

                float pxPerDist = PyreSmoke.ViewHeight(camera) / 540f;
                var eye = camera.transform.position;
                int ribbons = 0, capped = 0;
                for (int i = 0; i + 1 < managed.Pos.Count; i += 2)
                {
                    // ribbon vertices come in pairs with A.w 0 (quads carry their kind there, 1 or more)
                    if (managed.A[i].w != 0f || managed.A[i + 1].w != 0f) continue;
                    ribbons++;
                    var p = 0.5f * (managed.Pos[i] + managed.Pos[i + 1]);
                    float depth = Vector3.Dot(p - eye, forward);
                    float halfPx = managed.B[i].w / (Mathf.Max(0.5f, depth) * pxPerDist);
                    Assert.That(halfPx, Is.LessThanOrEqualTo(PyreSmokeMath.NearMaxHalfPx * 1.001f), $"ribbon pair {i / 2} at depth {depth:F2}");
                    if (halfPx > PyreSmokeMath.NearMaxHalfPx * 0.99f) capped++;
                    if (depth <= camera.nearClipPlane) Assert.That(managed.B[i].z, Is.EqualTo(0f), $"no light at the near plane (pair {i / 2})");
                    Assert.That(managed.B[i].z, Is.LessThanOrEqualTo(1.0001f).And.GreaterThanOrEqualTo(0f));
                }
                Assert.That(ribbons, Is.GreaterThan(100), "the swarm's trails were built");
                Assert.That(capped, Is.GreaterThan(0), "the camera really is inside the swarm (some trail meets the cap)");
                for (int i = 0; i < managed.Pos.Count; i++)
                {
                    if (managed.A[i].w < 1.5f) continue; // the flash quads (kind 2)
                    Assert.That(managed.B[i].z, Is.InRange(0f, 1.0001f), "flash light stays within 0-1");
                }
                TestContext.WriteLine($"camera in the swarm: {ribbons} ribbon points, {capped} at the {PyreSmokeMath.NearMaxHalfPx} px cap");
            }
            finally { smoke.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
        }

        [TestCase(0.1f, 1f, 1f, 80f, 0.1f, 1f)]
        [TestCase(0.08f, 1f, 1f / 1000f, 80f, 0.08f, 1f)]
        [TestCase(0.16f, 1f, 1f / 1000f, 80f, 0.08f, 0.5f)]
        [TestCase(1f, 2f, 1f / 1000f, 80f, 0.16f, 0.16f)]
        public void NearCapHoldsTheScreenWidthAndDimsByTheSameRatio(float half, float dist, float pxPerDist, float maxPx, float want, float wantDim)
        {
            float got = PyreSmokeMath.NearCap(half, dist, pxPerDist, maxPx, out float dim);
            Assert.That(got, Is.EqualTo(want).Within(1e-5f));
            Assert.That(dim, Is.EqualTo(wantDim).Within(1e-5f));
        }

        [Test]
        public void NearCapAndFadeGuardTheirEdges()
        {
            Assert.That(float.IsNaN(PyreSmokeMath.NearCap(float.NaN, 1f, 0.001f, 80f, out float d0)) && d0 == 1f, "NaN passes through");
            Assert.That(PyreSmokeMath.NearCap(5f, 0f, 0.001f, 80f, out float d1), Is.EqualTo(5f), "no cap at zero reach");
            Assert.That(d1, Is.EqualTo(1f));
            Assert.That(PyreSmokeMath.NearFade(0.4f, 0.5f), Is.EqualTo(0f), "before the near plane");
            Assert.That(PyreSmokeMath.NearFade(0.5f, 0.5f), Is.EqualTo(0f), "at the near plane");
            Assert.That(PyreSmokeMath.NearFade(0.75f, 0.5f), Is.EqualTo(0.5f).Within(1e-5f), "half way, smooth");
            Assert.That(PyreSmokeMath.NearFade(1f, 0.5f), Is.EqualTo(1f), "all from twice the near distance");
            Assert.That(PyreSmokeMath.NearFade(50f, 0.5f), Is.EqualTo(1f));
            Assert.That(PyreSmokeMath.NearFade(float.NaN, 0.5f), Is.EqualTo(0f));
            Assert.That(PyreSmokeMath.NearFade(3f, 0f), Is.EqualTo(1f), "no near plane: all");
        }
}
}
