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
            // near flies (>= 1) and far-fly fade off: exact 0 warmth (palette unchanged)
            Assert.That(PyreSmokeMath.FarWarmth(1f, farFlyFade: true), Is.EqualTo(0f));
            Assert.That(PyreSmokeMath.FarWarmth(2.5f, farFlyFade: true), Is.EqualTo(0f));
            Assert.That(PyreSmokeMath.FarWarmth(0.2f, farFlyFade: false), Is.EqualTo(0f));
            // far flies (< 1): smooth monotonic ramp up to MaxFarWarmth
            float mid = PyreSmokeMath.FarWarmth(0.5f, farFlyFade: true);
            float far = PyreSmokeMath.FarWarmth(0.15f, farFlyFade: true);
            Assert.That(mid, Is.GreaterThan(0.2f).And.LessThan(PyreSmokeMath.MaxFarWarmth));
            Assert.That(far, Is.GreaterThan(mid).And.LessThanOrEqualTo(PyreSmokeMath.MaxFarWarmth));
            Assert.That(PyreSmokeMath.FarWarmth(0f, farFlyFade: true), Is.EqualTo(PyreSmokeMath.MaxFarWarmth).Within(1e-5f));

            // End-to-end mesh vertices (both Burst jobs and managed): a near placed fly (including at ikai06 near
            // distance z=86) writes C.y == 0 on both its light quad and every ribbon vertex; a far placed fly writes
            // C.y > 0.3 on both; with FarFlyFade off every vertex writes C.y == 0.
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
                var farH = smoke.SpawnPlaced(new Vector3(0f, 0f, 300f), 0.9f, 1.025f, 22u, history: 0.7f, group: 0x197);
                for (int step = 1; step <= 6; step++)
                {
                    smoke.UpdatePlaced(nearH, new Vector3(step * 0.2f, 0f, 86f), 0.9f, 1.025f, 1f / 60f);
                    smoke.UpdatePlaced(farH, new Vector3(step * 0.2f, 0f, 300f), 0.9f, 1.025f, 1f / 60f);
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
                    float nearLightWarm = -1f, farLightWarm = -1f, nearRibbonWarm = -1f, farRibbonWarm = -1f;
                    for (int i = 0; i < pos.Count; i++)
                    {
                        bool isNear = pos[i].z < 150f;
                        bool isLight = a[i].w > 0.5f;
                        if (isNear && isLight) nearLightWarm = Mathf.Max(nearLightWarm, c[i].y);
                        else if (!isNear && isLight) farLightWarm = Mathf.Max(farLightWarm, c[i].y);
                        else if (isNear && !isLight) nearRibbonWarm = Mathf.Max(nearRibbonWarm, c[i].y);
                        else if (!isNear && !isLight) farRibbonWarm = Mathf.Max(farRibbonWarm, c[i].y);
                    }
                    string mode = useJobs ? "jobs" : "managed";
                    Assert.That(nearLightWarm, Is.EqualTo(0f), $"{mode}: near light quad keeps exact palette");
                    Assert.That(nearRibbonWarm, Is.EqualTo(0f), $"{mode}: near ribbon keeps exact palette");
                    Assert.That(farLightWarm, Is.GreaterThan(0.3f), $"{mode}: far light quad warms toward game hue");
                    Assert.That(farRibbonWarm, Is.GreaterThan(0.3f), $"{mode}: far ribbon warms toward game hue");
                }
                PyreSmoke.FarFlyFade = false;
                smoke.UseJobs = true;
                smoke.FlushForTest(cam, gamma: true);
                var cOff = new System.Collections.Generic.List<Vector2>();
                smoke.SnapshotMeshForTest(new System.Collections.Generic.List<Vector3>(), new System.Collections.Generic.List<Vector4>(),
                    new System.Collections.Generic.List<Vector4>(), cOff, new System.Collections.Generic.List<ushort>());
                float maxOff = 0f;
                for (int i = 0; i < cOff.Count; i++) maxOff = Mathf.Max(maxOff, cOff[i].y);
                Assert.That(maxOff, Is.EqualTo(0f), "FarFlyFade=false writes zero warmth");
            }
            finally { PyreSmoke.FarFlyFade = prevFade; smoke.Dispose(); Object.DestroyImmediate(go); }
        }
    }
}
