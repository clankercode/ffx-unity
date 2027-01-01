// FFXU (lane B594, wedding-train-fabric): owner, build 285, hiku05: "yuna's wedding train is kinda like a jellyfish in
// elasticity and movement. would be nice if it were a bit more like fabric." The wedding dress's train (c121's five back
// panels, laid out here as the rig map has them) is walked, turned and stopped on a flat floor, and measured as fabric:
// the cloth between two panels does not stretch past its own width, and after a stop the train settles without
// swinging back and forth.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed partial class ClothChainRulesTests
    {
        /// <summary>c121's train panels (rig map <c>Cloth.3, .2, .6, .4, .5</c>), side by side in that order, each
        /// panel's eight joints in game space (y down, +x her left, +z behind), waist first.</summary>
        private static readonly Vector3[][] WeddingTrain =
        {
            new[] { new Vector3(-1.41f, -8.96f, 0.23f), new Vector3(-1.57f, -7.73f, 0.43f), new Vector3(-1.80f, -6.29f, 0.66f),
                new Vector3(-2.06f, -4.81f, 0.90f), new Vector3(-2.95f, -1.38f, 1.46f), new Vector3(-5.06f, 1.92f, 2.03f),
                new Vector3(-7.16f, 5.71f, 2.68f), new Vector3(-7.86f, 9.19f, 4.52f) },
            new[] { new Vector3(-0.72f, -8.93f, 0.86f), new Vector3(-0.92f, -7.68f, 1.23f), new Vector3(-1.17f, -6.18f, 1.68f),
                new Vector3(-1.44f, -4.51f, 2.18f), new Vector3(-1.97f, -1.23f, 3.15f), new Vector3(-3.27f, 3.27f, 4.16f),
                new Vector3(-4.06f, 7.88f, 5.87f), new Vector3(-4.14f, 13.15f, 8.45f) },
            new[] { new Vector3(0f, -8.84f, 0.86f), new Vector3(0f, -7.57f, 1.39f), new Vector3(0f, -6.05f, 2.02f),
                new Vector3(0f, -4.36f, 2.73f), new Vector3(0f, -1.03f, 4.11f), new Vector3(0f, 3.56f, 6.02f),
                new Vector3(0f, 8.13f, 7.92f), new Vector3(0f, 13.51f, 10.16f) },
            new[] { new Vector3(0.72f, -8.93f, 0.86f), new Vector3(0.92f, -7.68f, 1.23f), new Vector3(1.16f, -6.18f, 1.68f),
                new Vector3(1.44f, -4.51f, 2.18f), new Vector3(1.97f, -1.23f, 3.15f), new Vector3(3.26f, 3.27f, 4.16f),
                new Vector3(4.06f, 7.88f, 5.87f), new Vector3(4.13f, 13.15f, 8.45f) },
            new[] { new Vector3(1.41f, -8.96f, 0.23f), new Vector3(1.57f, -7.73f, 0.43f), new Vector3(1.80f, -6.29f, 0.66f),
                new Vector3(2.05f, -4.81f, 0.90f), new Vector3(2.94f, -1.38f, 1.46f), new Vector3(5.05f, 1.92f, 2.03f),
                new Vector3(7.15f, 5.71f, 2.68f), new Vector3(7.85f, 9.19f, 4.52f) },
        };
        private static readonly string[] WeddingTrainNames = { "Cloth.3", "Cloth.2", "Cloth.6", "Cloth.4", "Cloth.5" };

        /// <summary>Lane B594: the drapes as they were before the fabric rules (no seams, the full pull back to the hanging
        /// line, no damping floor), for the "before" side of an older lane's red-then-green test. Dispose restores.</summary>
        internal readonly struct FabricOff : IDisposable
        {
            private readonly bool _seams;
            private readonly float _pull, _damping;

            private FabricOff(bool seams, float pull, float damping)
            {
                _seams = seams;
                _pull = pull;
                _damping = damping;
            }

            public static FabricOff Begin()
            {
                var off = new FabricOff(ClothChainDriver.FabricSeams, ClothChainDriver.DrapeRestPull,
                    ClothChainDriver.DrapeDampingRatio);
                ClothChainDriver.FabricSeams = false;
                ClothChainDriver.DrapeRestPull = 1f;
                ClothChainDriver.DrapeDampingRatio = 0f;
                return off;
            }

            public void Dispose()
            {
                ClothChainDriver.FabricSeams = _seams;
                ClothChainDriver.DrapeRestPull = _pull;
                ClothChainDriver.DrapeDampingRatio = _damping;
            }
        }

        /// <summary>What <see cref="WalkTurnStop"/> measured.</summary>
        internal struct TrainMotion
        {
            /// <summary>Drawn joints: the largest and RMS share a link is longer than its rest length.</summary>
            public float LinkMax, LinkRms;
            /// <summary>The cloth between neighbour panels: the largest and RMS share a matching joint pair is further
            /// apart than in the authored dress (the sheet's own width there).</summary>
            public float SeamMax, SeamRms;
            /// <summary>The largest seam stretch while she stands before the walk (the train's resting spread).</summary>
            public float SeamStand;
            /// <summary>After the stop: the most times a panel tip swings back past where it comes to rest by more than
            /// <see cref="SettleAmplitude"/>, along any of the body's axes.</summary>
            public int Overshoots;
            /// <summary>After the stop: seconds until every tip stays within <see cref="SettleAmplitude"/> of its rest.</summary>
            public float Settle;
            /// <summary>The largest tip swing after the stop (units).</summary>
            public float Swing;
            /// <summary>Walking straight on: how far the middle panel's tip trails the place it rests standing (units).</summary>
            public float TipLag;
            public string Worst;
        }

        /// <summary>Lane B594: a tip swing smaller than this (units; 2.6 cm on Yuna's 14.3) is not an overshoot.</summary>
        private const float SettleAmplitude = 0.25f;

        /// <summary>The test body with the wedding train's joints hung from its hips (<c>w{panel}_{joint}</c>).</summary>
        private static Body WeddingTrainBody()
        {
            const float hipsGameY = -10.47f, hipsY = 9f;
            Vector3 U(Vector3 g) => new Vector3(-g.x, -g.y - (-hipsGameY - hipsY), g.z);
            return Build(body =>
            {
                var hips = body.ByName[CanonicalRig.Hips];
                for (int p = 0; p < WeddingTrain.Length; p++)
                {
                    Transform parent = hips;
                    Vector3 at = hips.position;
                    for (int j = 0; j < WeddingTrain[p].Length; j++)
                    {
                        Vector3 w = U(WeddingTrain[p][j]);
                        parent = Node(body, $"w{p}_{j}", parent, w - at);
                        at = w;
                    }
                }
            });
        }

        /// <summary>Skins <paramref name="b"/>'s train (down each panel and across to the next) and drives it as the game
        /// does; <paramref name="J"/> is its joints by panel and row, <paramref name="skin"/> (if given) takes its skin.</summary>
        private static ClothChainDriver WeddingTrainDriver(Body b, out Transform[,] J,
            List<(Vector3 P, string A, float WA, string B)>? skin = null)
        {
            int panels = WeddingTrain.Length, joints = WeddingTrain[0].Length;
            var cloth = skin ?? new List<(Vector3 P, string A, float WA, string B)>();
            for (int p = 0; p < panels; p++)
                for (int j = 1; j < joints; j++)
                {
                    string a = $"w{p}_{j}", up = $"w{p}_{j - 1}";
                    cloth.Add((Vector3.Lerp(b.ByName[up].position, b.ByName[a].position, 0.5f), a, 0.5f, up));
                    if (p + 1 < panels)
                    {
                        string nb = $"w{p + 1}_{j}";
                        for (int k = 1; k <= 3; k++)
                            cloth.Add((Vector3.Lerp(b.ByName[a].position, b.ByName[nb].position, k / 4f), a, 1f - k / 4f, nb));
                    }
                }
            Skin(b, cloth);
            var chains = new RigMap.Chain[panels];
            for (int p = 0; p < panels; p++)
            {
                var keys = new string[joints];
                for (int j = 0; j < joints; j++) keys[j] = $"w{p}_{j}";
                chains[p] = Chain(b, WeddingTrainNames[p], keys);
            }
            var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, Map(b, chains), b.Rig, ownMotions: false);
            Assert.AreEqual(panels, specs.Count, "every train panel is a chain");
            foreach (var s in specs) Assert.IsTrue(s.DrapeWithGravity, $"{s.Name} drapes");
            J = new Transform[panels, joints];
            for (int p = 0; p < panels; p++) for (int j = 0; j < joints; j++) J[p, j] = b.ByName[$"w{p}_{j}"];
            return ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
        }

        private static ClothChainDriver SettledTrain(Body body, float dt, out Transform[,] joints)
        {
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            Vector3 At(float x, float z) => new Vector3(x, 0f, z);
            var floor = new[] { At(-60, -60), At(60, -60), At(60, 60), At(-60, -60), At(60, 60), At(-60, 60) };
            FFXU.Runtime.Rooms3D.WalkFloor.SetBase(body, floor, floor.Length);
            var cloth = WeddingTrainDriver(body, out joints);
            for (int i = 0; i <= Mathf.RoundToInt(5f / dt); i++)
                cloth.Tick(null, 0, dt, 1f, i == 0, null, body.Root.transform);
            Assert.IsTrue(cloth.SheetHeld, "start from a sheet held on the ground");
            return cloth;
        }

        [Test]
        public void ASettledTrainFollowsAKneelOverAStillRoot()
        {
            var body = WeddingTrainBody();
            try
            {
                const float dt = 1f / 30f;
                var cloth = SettledTrain(body, dt, out var joints);
                var hips = body.ByName[CanonicalRig.Hips];
                Vector3 start = hips.localPosition;
                var last = new Vector3[5, 8];
                float bend = 0f, stretch = 0f, step = 0f;
                // One second back and down, three kneeling, one to rise, then settle again.
                for (int f = 0; f <= 270; f++)
                {
                    float s = Mathf.SmoothStep(0f, 1f, Mathf.Min(f, 150 - f) * dt);
                    hips.localPosition = start + new Vector3(0f, -3f, 2f) * s;
                    cloth.Tick(null, 0, dt, 1f, false, null, body.Root.transform);
                    if (f == 15) Assert.IsFalse(cloth.SheetHeld, "halfway down the waist has left its standing pose");
                    for (int p = 0; p < 5; p++)
                        for (int j = 1; j < 8; j++)
                        {
                            Vector3 w = joints[p, j].position;
                            if (f > 0) step = Mathf.Max(step, (w - last[p, j]).magnitude);
                            last[p, j] = w;
                            if (j >= 3 && j < 7) bend = Mathf.Max(bend,
                                Vector3.Angle(w - joints[p, j - 1].position, joints[p, j + 1].position - w));
                            if (p < 4) stretch = Mathf.Max(stretch, (w - joints[p + 1, j].position).magnitude
                                / (WeddingTrain[p][j] - WeddingTrain[p + 1][j]).magnitude - 1f);
                        }
                }
                string measured = $"lower bend {bend:F1} deg, seam +{stretch:P1}, step {step:F3}";
                TestContext.WriteLine(measured);
                Assert.Less(bend, 100f, measured);
                Assert.Less(stretch, 0.2f, measured);
                Assert.Less(step, 1f, measured);
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(body.Root);
            }
        }

        [Test]
        public void AStandingPivotCarriesTheTrainAcrossPausedFrames()
        {
            var body = WeddingTrainBody();
            try
            {
                const float dt = 1f / 60f;
                var cloth = SettledTrain(body, dt, out var joints);
                var root = body.Root.transform;
                for (int f = 1; f <= 24; f++)
                {
                    root.rotation = Quaternion.Euler(0f, 180f * f / 24f, 0f);
                    cloth.Tick(null, 0, dt, 1f, false, null, root);
                    if (f % 4 == 0 && f < 24) cloth.Tick(null, 0, 0f, 1f, false, null, root);
                }
                float behind = 0f;
                for (int p = 0; p < 5; p++)
                    for (int j = 5; j <= 7; j++) behind += root.InverseTransformPoint(joints[p, j].position).z;
                Assert.Greater(behind / 15f, 10f, "the train must already be behind her at the end of the turn");
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(body.Root);
            }
        }

        [Test]
        public void AStandingSheetReleasesWhenItsSupportDropsAndReopensOnACut()
        {
            var body = WeddingTrainBody();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            try
            {
                var cloth = WeddingTrainDriver(body, out var joints);
                var root = body.Root.transform;
                void Publish(float y)
                {
                    Vector3 At(float x, float z) => new Vector3(x, y, z);
                    var floor = new[] { At(-60, -60), At(60, -60), At(60, 60), At(-60, -60), At(60, 60), At(-60, 60) };
                    FFXU.Runtime.Rooms3D.WalkFloor.SetBase(body, floor, floor.Length);
                }
                cloth.Tick(null, 0, 0f, 1f, true, null, root, readingWalk: true, readingDrawn: true);
                Assert.Greater(joints[2, 7].position.z, 12f, "already open while both readers are busy");
                Assert.Greater(joints[2, 7].position.y, 0f, "not buried on the zero-time cut");
                Publish(0f);
                cloth.Tick(null, 0, 0f, 1f, false, null, root, readingWalk: false, readingDrawn: true);
                Vector3 At(float x, float z) => new Vector3(x, 0.15f + z * 0.08f, z);
                var drawn = new[] { At(-40, -40), At(40, -40), At(40, 40), At(-40, -40), At(40, 40), At(-40, 40) };
                FFXU.Runtime.Rooms3D.WalkFloor.SetDrawn(body, FFXU.Runtime.Rooms3D.FloorTris.Of(drawn));
                cloth.Tick(null, 0, 0f, 1f, false, null, root);
                Assert.Greater(joints[2, 7].position.y, 1.5f, "the later drawn floor wins immediately");
                for (int i = 0; i < 120; i++) cloth.Tick(null, 0, 1f / 60f, 1f, false, null, root);
                FFXU.Runtime.Rooms3D.WalkFloor.ClearDrawn(body);
                Publish(-2f);
                for (int i = 0; i < 180; i++) cloth.Tick(null, 0, 1f / 60f, 1f, false, null, root);
                Assert.Less(joints[2, 7].position.y, -1f, "no anchor left in mid-air");
                cloth.Reset();
                root.SetPositionAndRotation(new Vector3(10f, -2f, 10f), Quaternion.Euler(0f, 120f, 0f));
                cloth.Tick(null, 0, 0f, 1f, true, null, root);
                Assert.Greater(root.InverseTransformPoint(joints[2, 7].position).z, 12f, "the new actor's facing");
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(body.Root);
            }
        }

        // A load can draw the replacement before the room publishes its floor. The next tick must lay
        // the panels out, not feed a row of buried tips to the seam and skin passes. Test at field
        // coordinates: an idle rocks the hips, but the feet neither translate nor turn.
        [TestCase(1, 0f, 0f)]
        [TestCase(2, 0.12f, 0.04f)]
        [TestCase(4, -0.08f, 0.15f)]
        public void ATrainOpensOnFirstContactAndKeepsItsSpread(int speed, float across, float rise)
        {
            var body = WeddingTrainBody();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            try
            {
                var cloth = WeddingTrainDriver(body, out var joints);
                var root = body.Root.transform;
                root.position = new Vector3(-114f, 33f, -1052f);
                Vector3 At(float x, float z) => root.position + new Vector3(x, across * x + rise * z, z);
                var floor = new[] { At(-40,-40), At(40,-40), At(40,40), At(-40,-40), At(40,40), At(-40,40) };
                var hips = body.ByName[CanonicalRig.Hips];
                float dt = speed / 60f;
                cloth.Tick(null, 0, 0f, 1f, true, null, root);
                FFXU.Runtime.Rooms3D.WalkFloor.SetBase(body, floor, floor.Length);
                float minGap = float.PositiveInfinity, drift = 0f, jump = 0f, height = 0f, behind = float.PositiveInfinity;
                var last = new Vector3[5];
                var settled = new Vector3[5];
                int settle = 4 * 60 / speed;
                for (int f = 0; f <= settle + 360; f++)
                {
                    float breath = Mathf.Sin(f * dt * 2f);
                    hips.localRotation = Quaternion.Euler(1.5f * breath, 2f * breath, breath);
                    cloth.Tick(null, 0, dt, 1f, false, null, root);
                    for (int p = 0; p < 5; p++)
                    {
                        var tip = joints[p, 7].position - root.position;
                        if (p == 2) behind = Mathf.Min(behind, tip.z);
                        for (int j = 5; j <= 7; j++)
                        {
                            Vector3 q = joints[p, j].position - root.position;
                            height = Mathf.Max(height, q.y - across * q.x - rise * q.z);
                            if (p > 0) minGap = Mathf.Min(minGap, joints[p - 1, j].position.x - joints[p, j].position.x);
                        }
                        if (f > 0 && f < 30) jump = Mathf.Max(jump, (tip - last[p]).magnitude);
                        last[p] = tip;
                        if (f == settle) settled[p] = tip;
                        if (f > settle) drift = Mathf.Max(drift, (tip - settled[p]).magnitude);
                    }
                }
                string measured = $"behind {behind:F3}, narrowest gap {minGap:F3}, start step {jump:F3}, drift {drift:F3}, height {height:F3}";
                TestContext.WriteLine(measured);
                Assert.Greater(behind, 12f, measured);
                Assert.Greater(minGap, 0.4f, measured);
                Assert.Less(jump, 0.65f * speed, measured);
                Assert.Less(drift, 0.25f, measured);
                Assert.Less(height, 1.6f, measured);
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(body.Root);
            }
        }

        /// <summary>
        /// Lane B594: the wedding train on a body that stands 2.5 s, walks straight on at <paramref name="walkSpeed"/> units a
        /// second (1.5 s), turns 90 degrees left over half a second still walking, walks on 1.5 s and stops in 0.15 s, then
        /// stands 3.5 s (the slowest settles in 2.2 s, and its rest is the last second). Game time; <paramref name="speed"/> 2 is ×2 (each drawn frame two game frames).
        /// </summary>
        internal static TrainMotion WalkTurnStop(int speed, float walkSpeed = 15f, System.Action<int, float, ClothChainDriver>? each = null)
        {
            int panels = WeddingTrain.Length, joints = WeddingTrain[0].Length;
            var b = WeddingTrainBody();
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var tris = new[]
            {
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, -400f), new Vector3(400f, 0f, 400f),
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, 400f), new Vector3(-400f, 0f, 400f),
            };
            FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
            try
            {
                var drv = WeddingTrainDriver(b, out var J);
                var restLen = new float[panels, joints];
                var restGap = new float[panels, joints];
                for (int p = 0; p < panels; p++)
                    for (int j = 0; j < joints; j++)
                    {
                        if (j > 0) restLen[p, j] = (WeddingTrain[p][j] - WeddingTrain[p][j - 1]).magnitude;
                        if (p + 1 < panels) restGap[p, j] = (WeddingTrain[p + 1][j] - WeddingTrain[p][j]).magnitude;
                    }

                float dt = speed / 60f;
                const float stand = 2.5f, walk = 1.5f, turn = 0.5f, walkOn = 1.5f, stopIn = 0.15f, after = 3.5f;
                float tStop = stand + walk + turn + walkOn;
                float total = tStop + stopIn + after;
                int frames = Mathf.RoundToInt(total / dt);
                float yaw = 0f;
                Vector3 pos = Vector3.zero;
                var r = new TrainMotion { Worst = "" };
                double linkSq = 0, seamSq = 0;
                int linkN = 0, seamN = 0;
                var tips = new List<Vector3>[panels];
                for (int p = 0; p < panels; p++) tips[p] = new List<Vector3>();
                var times = new List<float>();
                Vector3 lagSum = Vector3.zero;
                int lagN = 0;
                var root = b.Root.transform;
                string? traceDir = System.Environment.GetEnvironmentVariable("FFXU_CHAIN_TRACE_DIR");
                var trace = traceDir != null ? new System.Text.StringBuilder("t,seam") : null;
                if (trace != null)
                {
                    for (int p = 0; p < panels; p++) trace.Append($",p{p}x,p{p}y,p{p}z");
                    trace.Append('\n');
                }
                drv.Tick(null, 0, dt, 1f, cut: true, null, root);
                for (int f = 1; f <= frames; f++)
                {
                    float t = f * dt;
                    // the body's speed: up to walkSpeed over 0.25 s, down to 0 over stopIn from tStop
                    float v = t <= stand ? 0f : t < tStop ? walkSpeed * Mathf.Clamp01((t - stand) / 0.25f)
                        : walkSpeed * Mathf.Clamp01(1f - (t - tStop) / stopIn);
                    float t0 = stand + walk;
                    yaw = -90f * Mathf.Clamp01((t - t0) / turn);
                    root.rotation = Quaternion.Euler(0f, yaw, 0f);
                    pos += root.rotation * Vector3.back * (v * dt);
                    root.position = pos;
                    drv.Tick(null, 0, dt, 1f, cut: false, null, root);
                    each?.Invoke(f, t, drv);
                    if (t < 2f) continue;
                    float seamNow = 0f;
                    for (int p = 0; p < panels; p++)
                        for (int j = 1; j < joints; j++)
                        {
                            float s = (J[p, j].position - J[p, j - 1].position).magnitude / restLen[p, j] - 1f;
                            linkSq += s * s; linkN++;
                            if (s > r.LinkMax) r.LinkMax = s;
                            if (p + 1 < panels)
                            {
                                float g = (J[p + 1, j].position - J[p, j].position).magnitude / restGap[p, j] - 1f;
                                float gs = Mathf.Max(0f, g);
                                if (gs > seamNow) seamNow = gs;
                                if (t <= stand && gs > r.SeamStand) r.SeamStand = gs;
                                seamSq += gs * gs; seamN++;
                                if (gs > r.SeamMax) { r.SeamMax = gs; r.Worst = $"seam {WeddingTrainNames[p]}-{WeddingTrainNames[p + 1]} joint {j} at {t:F2} s"; }
                            }
                        }
                    if (trace != null)
                    {
                        trace.Append(FormattableString.Invariant($"{t:F4},{seamNow:F4}"));
                        for (int p = 0; p < panels; p++)
                        {
                            Vector3 q = root.InverseTransformPoint(J[p, joints - 1].position);
                            trace.Append(FormattableString.Invariant($",{q.x:F3},{q.y:F3},{q.z:F3}"));
                        }
                        trace.Append('\n');
                    }
                    if (t > t0 - 1f && t <= t0)
                    {
                        lagSum += root.InverseTransformPoint(J[2, joints - 1].position);
                        lagN++;
                    }
                    if (t >= tStop)
                    {
                        times.Add(t - tStop);
                        for (int p = 0; p < panels; p++) tips[p].Add(root.InverseTransformPoint(J[p, joints - 1].position));
                    }
                }
                if (trace != null)
                {
                    System.IO.Directory.CreateDirectory(traceDir!);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(traceDir!, $"wedding-train-x{speed}-v{walkSpeed:F0}.csv"), trace.ToString());
                }
                r.LinkRms = linkN > 0 ? (float)System.Math.Sqrt(linkSq / linkN) : 0f;
                r.SeamRms = seamN > 0 ? (float)System.Math.Sqrt(seamSq / seamN) : 0f;
                // the tips' rest: their mean over the last second
                int n = times.Count, tail = Mathf.Max(1, Mathf.RoundToInt(1f / dt));
                for (int p = 0; p < panels; p++)
                {
                    Vector3 rest = Vector3.zero;
                    for (int i = n - tail; i < n; i++) rest += tips[p][i];
                    rest /= tail;
                    if (p == 2 && lagN > 0) r.TipLag = (lagSum / lagN - rest).magnitude;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        // an overshoot: the tip crosses its rest and then gets SettleAmplitude past it on the other side
                        int sign = 0, crossings = 0;
                        for (int i = 0; i < n; i++)
                        {
                            float e = (tips[p][i] - rest)[axis];
                            if (Mathf.Abs(e) < SettleAmplitude) continue;
                            int sg = e > 0f ? 1 : -1;
                            if (sign != 0 && sg != sign) crossings++;
                            sign = sg;
                        }
                        if (crossings > r.Overshoots) r.Overshoots = crossings;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        float e = (tips[p][i] - rest).magnitude;
                        if (e > r.Swing) r.Swing = e;
                        if (e > SettleAmplitude && times[i] > r.Settle) r.Settle = times[i];
                    }
                }
                return r;
            }
            finally
            {
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                UnityEngine.Object.DestroyImmediate(b.Root);
            }
        }

        private static string Describe(TrainMotion m) => FormattableString.Invariant(
            $"links +{m.LinkMax:P1} max / {m.LinkRms:P2} rms; seams +{m.SeamMax:P1} max / {m.SeamRms:P2} rms ({m.Worst}), standing {m.SeamStand:P1}; after the stop {m.Overshoots} overshoots, swing {m.Swing:F2}, settled in {m.Settle:F2} s; tip lag walking {m.TipLag:F2}");

        /// <summary>Lane B594: the walk speeds the rules hold at (units a second): a slow step, a walk, and the field walk's
        /// top speed in hiku19 (113/s, B594's before clips).</summary>
        private static readonly float[] TrainWalkSpeeds = { 15f, 60f, 113f };

        /// <summary>The walks of the two tests below: both judge the same six, each walked once.</summary>
        private static TrainMotion Walked(int speed, float walk)
        {
            if (!_walked.TryGetValue((speed, walk), out var m)) _walked[(speed, walk)] = m = WalkTurnStop(speed, walk);
            return m;
        }
        private static readonly Dictionary<(int Speed, float Walk), TrainMotion> _walked = new Dictionary<(int Speed, float Walk), TrainMotion>();

        [TestCase(1)]
        [TestCase(2)]
        public void TheWeddingTrainStretchesNoMoreThanFabric(int speed)
        {
            // Lane B594 (owner, hiku05: "kinda like a jellyfish in elasticity"): each panel's links keep their length, but
            // nothing held the panels to each other: walking, turning and stopping, the cloth between two panels (the
            // sheet the skin draws there) stretched to 7 times its width and closed again, and standing it lay at 3 times.
            // Rule: the sheet between neighbour panels stretches at most a fifth past its authored width, and no link more
            // than 3 %, at x1 and x2, slow or at a walk.
            var fails = new List<string>();
            foreach (float v in TrainWalkSpeeds)
            {
                var m = Walked(speed, v);
                TestContext.WriteLine($"x{speed} walk {v}/s: {Describe(m)}");
                if (m.LinkMax > 0.03f) fails.Add($"walk {v}: a link stretches {m.LinkMax:P1}");
                if (m.SeamMax > 0.2f) fails.Add($"walk {v}: the sheet between panels stretches {m.SeamMax:P0} ({m.Worst})");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void TheWeddingTrainSettlesAfterAStopWithoutSwingingBack(int speed)
        {
            // Lane B594: after she stops, fabric comes to rest without bouncing; the train swung side to side, its tips
            // passing back and forth over where they came to rest up to 6 times. Rule: no tip swings back past its rest by
            // more than SettleAmplitude more than once, at x1 and x2, slow or at a walk.
            var fails = new List<string>();
            foreach (float v in TrainWalkSpeeds)
            {
                var m = Walked(speed, v);
                TestContext.WriteLine($"x{speed} walk {v}/s: {Describe(m)}");
                if (m.Overshoots > 1) fails.Add($"walk {v}: {m.Overshoots} overshoots (swing {m.Swing:F1})");
            }
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }
    }
}
