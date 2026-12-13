// FFXU (lane B249 farplane-look): a far field pyrefly's glow follows its card; a near one is as before.
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PyreFarFlyTests
    {
        [Test]
        public void ANearFlysGlowIsAsBeforeAndAFarOneFollowsItsCard()
        {
            void Glow(float cardPx, float size, float quad, float extent)
            {
                PyreSmokeMath.PlacedGlow(cardPx * 4.4f, size, farFlyFade: true, out float halfPx, out float scale);
                Assert.That(halfPx, Is.EqualTo(quad).Within(1e-4f), $"quad at {cardPx} px, size {size}");
                Assert.That(scale, Is.EqualTo(extent).Within(1e-4f), $"extent at {cardPx} px, size {size}");
            }
            // as before this lane: the quad 13..34 px, the scale 20..32
            Glow(4f, 1f, 17.6f, 20f);
            Glow(20f, 1f, 34f, 32f);
            Glow(5f, 2f, 22f, 20f);
            // far: the quad is the card's own size and never under 1.5 px; the scale stays where the floor put it
            Glow(0.5f, 1f, 2.2f, 20f);
            Glow(0.1f, 1f, 1.5f, 20f);
            Glow(0.25f, 2f, 1.5f, 20f);
            Glow(0.5f, 0.5f, 2.2f, 21.6667f);
            Assert.That(PyreSmokeMath.LightQuadYScale(PyreSmoke.PlacedKind, 100f), Is.EqualTo(PyreSmokeMath.LightQuadYScale(1f, 100f)),
                "a placed fly's quad is a normal light quad to the y scale");
        }

        [Test]
        public void AFarFlyWarmsTowardTheGamesHueWhileANearOneStaysExact()
        {
            // Lane B269 (B262 follow-up b): warmth starts at the exact same threshold as the far glow fade (13 px).
            Assert.That(PyreSmokeMath.FarWarmthFloorPx, Is.EqualTo(PyreSmokeMath.FarGlowFloorPx),
                "far warmth starts at the far fade threshold (13 px)");
            // near/mid flies (>= 1) and far-fly fade off: exact 0 warmth (palette unchanged)
            Assert.That(PyreSmokeMath.FarWarmth(1f, farFlyFade: true), Is.EqualTo(0f));
            Assert.That(PyreSmokeMath.FarWarmth(15.5f / PyreSmokeMath.FarWarmthFloorPx, farFlyFade: true), Is.EqualTo(0f),
                "13-20 px unfaded flies get zero warmth");
            Assert.That(PyreSmokeMath.FarWarmth(2.5f, farFlyFade: true), Is.EqualTo(0f));
            Assert.That(PyreSmokeMath.FarWarmth(0.2f, farFlyFade: false), Is.EqualTo(0f));
            // far flies (< 1): smooth monotonic ramp up to MaxFarWarmth
            float mid = PyreSmokeMath.FarWarmth(0.5f, farFlyFade: true);
            float far = PyreSmokeMath.FarWarmth(0.15f, farFlyFade: true);
            Assert.That(mid, Is.GreaterThan(0.2f).And.LessThan(PyreSmokeMath.MaxFarWarmth));
            Assert.That(far, Is.GreaterThan(mid).And.LessThanOrEqualTo(PyreSmokeMath.MaxFarWarmth));
            Assert.That(PyreSmokeMath.FarWarmth(0f, farFlyFade: true), Is.EqualTo(PyreSmokeMath.MaxFarWarmth).Within(1e-5f));

            // End-to-end mesh vertices (both Burst jobs and managed):
            // - near placed fly (z=86, rawQuadPx ~ 26 px) writes C.y == 0 on light quad and ribbon;
            // - unfaded mid-band placed fly (z=147, rawQuadPx ~ 15.5 px in 13..20 px) writes C.y == 0 on both;
            // - far placed fly (z=340, rawQuadPx ~ 6.7 px < 13 px) writes C.y > 0.3 on both;
            // - death burst at far distance (z=340) writes C.y == 0 on every vertex (flash, light quad, ribbon);
            // - with FarFlyFade off (--no-far-fly-fade) every vertex writes C.y == 0 in both jobs and managed.
            if (!PyreSmoke.Available) return;
            var go = new GameObject("PyreFarFlyTests warmth camera");
            var smoke = new PyreSmoke(null);
            bool prevFade = PyreSmoke.FarFlyFade;
            try
            {
                PyreSmoke.FarFlyFade = true;
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = 30f;
                cam.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var nearH = smoke.SpawnPlaced(new Vector3(0f, 0f, 86f), 0.9f, 1.025f, 11u, history: 0.7f, group: 0x197);
                var midH = smoke.SpawnPlaced(new Vector3(0f, 0f, 147f), 0.9f, 1.025f, 15u, history: 0.7f, group: 0x197);
                var farH = smoke.SpawnPlaced(new Vector3(0f, 0f, 340f), 0.9f, 1.025f, 22u, history: 0.7f, group: 0x197);
                for (int step = 1; step <= 6; step++)
                {
                    smoke.UpdatePlaced(nearH, new Vector3(step * 0.2f, 0f, 86f), 0.9f, 1.025f, 1f / 60f);
                    smoke.UpdatePlaced(midH, new Vector3(step * 0.2f, 0f, 147f), 0.9f, 1.025f, 1f / 60f);
                    smoke.UpdatePlaced(farH, new Vector3(step * 0.2f, 0f, 340f), 0.9f, 1.025f, 1f / 60f);
                }
                foreach (bool useJobs in new[] { true, false })
                {
                    smoke.UseJobs = useJobs;
                    smoke.FlushForTest(cam, gamma: true);
                    var pos = new System.Collections.Generic.List<Vector3>();
                    var a = new System.Collections.Generic.List<Vector4>();
                    var b = new System.Collections.Generic.List<Vector4>();
                    var c = new System.Collections.Generic.List<Vector2>();
                    var idx = new System.Collections.Generic.List<ushort>();
                    smoke.SnapshotMeshForTest(pos, a, b, c, idx);
                    float nearLightWarm = -1f, midLightWarm = -1f, farLightWarm = -1f;
                    float nearRibbonWarm = -1f, midRibbonWarm = -1f, farRibbonWarm = -1f;
                    for (int i = 0; i < pos.Count; i++)
                    {
                        bool isLight = a[i].w > 0.5f;
                        float z = pos[i].z;
                        if (z < 115f)
                        {
                            if (isLight) nearLightWarm = Mathf.Max(nearLightWarm, c[i].y);
                            else nearRibbonWarm = Mathf.Max(nearRibbonWarm, c[i].y);
                        }
                        else if (z < 200f)
                        {
                            if (isLight) midLightWarm = Mathf.Max(midLightWarm, c[i].y);
                            else midRibbonWarm = Mathf.Max(midRibbonWarm, c[i].y);
                        }
                        else
                        {
                            if (isLight) farLightWarm = Mathf.Max(farLightWarm, c[i].y);
                            else farRibbonWarm = Mathf.Max(farRibbonWarm, c[i].y);
                        }
                    }
                    string mode = useJobs ? "jobs" : "managed";
                    Assert.That(nearLightWarm, Is.EqualTo(0f), $"{mode}: near light quad keeps exact palette");
                    Assert.That(nearRibbonWarm, Is.EqualTo(0f), $"{mode}: near ribbon keeps exact palette");
                    Assert.That(midLightWarm, Is.EqualTo(0f), $"{mode}: 13-20 px unfaded light quad keeps exact palette");
                    Assert.That(midRibbonWarm, Is.EqualTo(0f), $"{mode}: 13-20 px unfaded ribbon keeps exact palette");
                    Assert.That(farLightWarm, Is.GreaterThan(0.3f), $"{mode}: far light quad warms toward game hue");
                    Assert.That(farRibbonWarm, Is.GreaterThan(0.3f), $"{mode}: far ribbon warms toward game hue");
                }
                // FarFlyFade=false (--no-far-fly-fade) keeps every vertex at zero warmth in both jobs and managed.
                PyreSmoke.FarFlyFade = false;
                foreach (bool useJobs in new[] { true, false })
                {
                    smoke.UseJobs = useJobs;
                    smoke.FlushForTest(cam, gamma: true);
                    var cOff = new System.Collections.Generic.List<Vector2>();
                    smoke.SnapshotMeshForTest(new System.Collections.Generic.List<Vector3>(), new System.Collections.Generic.List<Vector4>(),
                        new System.Collections.Generic.List<Vector4>(), cOff, new System.Collections.Generic.List<ushort>());
                    float maxOff = 0f;
                    for (int i = 0; i < cOff.Count; i++) maxOff = Mathf.Max(maxOff, cOff[i].y);
                    Assert.That(maxOff, Is.EqualTo(0f), $"{(useJobs ? "jobs" : "managed")}: FarFlyFade=false writes zero warmth");
                }
                // Death bursts stay exact (zero warmth on flash, light quads, and ribbons) even at far distance.
                PyreSmoke.FarFlyFade = true;
                smoke.ClearPlaced();
                smoke.Play(new Vector3(0f, 0f, 340f), radius: 1f, seed: 33u, points: 0, time: 0.35f, flight: 1f);
                foreach (bool useJobs in new[] { true, false })
                {
                    smoke.UseJobs = useJobs;
                    smoke.FlushForTest(cam, gamma: true);
                    var cBurst = new System.Collections.Generic.List<Vector2>();
                    smoke.SnapshotMeshForTest(new System.Collections.Generic.List<Vector3>(), new System.Collections.Generic.List<Vector4>(),
                        new System.Collections.Generic.List<Vector4>(), cBurst, new System.Collections.Generic.List<ushort>());
                    Assert.That(cBurst.Count, Is.GreaterThan(0), $"{(useJobs ? "jobs" : "managed")}: burst emitted vertices");
                    float maxBurst = 0f;
                    for (int i = 0; i < cBurst.Count; i++) maxBurst = Mathf.Max(maxBurst, cBurst[i].y);
                    Assert.That(maxBurst, Is.EqualTo(0f), $"{(useJobs ? "jobs" : "managed")}: death burst writes zero warmth");
                }
            }
            finally { PyreSmoke.FarFlyFade = prevFade; smoke.Dispose(); Object.DestroyImmediate(go); }
        }
    }
}
