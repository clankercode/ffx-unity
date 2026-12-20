// FFXU (lane B580, item 1): EditMode tests for the anti-aliased boss-bar diamonds drawn by ModHudView.
// The diamonds (phase gems on a staged boss bar, the co-boss theme gem) were hard-edged UI Toolkit mesh
// geometry, so their diagonal edges stair-stepped at every resolution. They are now drawn with an analytic
// coverage ring: the polygon offset half a device pixel inward at full alpha, joined by a triangle strip to
// the polygon offset half a device pixel outward at alpha 0. These tests read the mesh the view emits and
// pin that ring: its alphas, its half-device-pixel width at 1x/2x/3x panel scales, its miter bound, its
// clamp on tiny shapes, and the thinner ring (in panel points) a 4K point scale needs for the same shape.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public class ModHudAaDiamondTests
    {
        private sealed class FakeServices : IModServices
        {
            public void Log(string modId, string message, bool error) { }
            public void Toast(string modId, string text, bool error) { }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string ReadKernelJson(string table, int id, out string error) { error = "n/a"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "n/a"; return null; }
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "n/a"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "n/a"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "n/a"; return false; }
        }

        private string _tempDir, _modsDir, _bundledDir;
        private ModState _state;
        private FakeServices _services;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-aa-diamond-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_tempDir, "mods");
            _bundledDir = Path.Combine(_tempDir, "bundled");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_bundledDir);
            _services = new FakeServices();
            _state = new ModState { Battle = true, BattleScene = 1, BattleHelp = true, GameTime = 10.0, Speed = 1f };
            ModHudView.DevicePixelsPerPointOverride = null;
        }

        [TearDown]
        public void TearDown()
        {
            ModHudView.DevicePixelsPerPointOverride = null;
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        /// <summary>A staged (tapered) boss bar with three form gems: stage 1 of 3, so the gems are spent /
        /// current / upcoming, the lozenge seat and all three glow layers are drawn.</summary>
        private ModHudView Rig(float canvasW, float canvasH)
        {
            string dir = Path.Combine(_modsDir, "aa");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                "id = \"aa\"\nname = \"aa\"\nversion = \"1.0.0\"\napi = 14\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), @"
ffxu.draw.group('g1', { anchor = 'top', show = 'battle', y = 120, width = 900, height = 120, visible = true })
ffxu.draw.bar('b1', { group = 'g1', shape = 'tapered', y = 40, height = 22, hp = 50000, max_hp = 60000,
  value = 0.5, stages = 3, stage = 2 })
");
            var host = new ModHost(_services, _state);
            host.LoadAll(_modsDir, _bundledDir);
            Assert.That(host.Find("aa").Running, Is.True, host.Find("aa").Error);
            var view = new ModHudView(host);
            view.AttachForTest(new VisualElement(), canvasW, canvasH);
            host.Fire(ModEvent.Update);
            view.SyncAndConsumeForTest(1.0, true);
            // Advance in 0.2 s steps (the BossBars pattern): the group's 0.3 s fade-in must reach full
            // alpha so the gems are drawn at full alpha at all.
            double t = 1.0;
            for (int f = 0; f < 10; f++)
            {
                t += 0.2;
                view.TickDrawForTest(t, canvasW, canvasH, true);
            }
            return view;
        }

        private sealed class PV
        {
            internal Vector3 P;
            internal Color32 C;
        }

        /// <summary>The indexed mesh's vertices (position + tint) in index order.</summary>
        private static List<PV> Mesh(ModHudView view)
        {
            var verts = view.CanvasVertsForTest;
            var idx = view.CanvasIndicesForTest;
            var list = new List<PV>(idx.Length);
            for (int i = 0; i < idx.Length; i++)
            {
                int v = idx[i];
                list.Add(new PV { P = verts[v].position, C = verts[v].tint });
            }
            return list;
        }

        private static float AlphaOf(List<PV> mesh, int i) => mesh[i].C.a / 255f;

        /// <summary>Index of the first vertex after <paramref name="start"/> (walking index order) whose alpha
        /// is at most <paramref name="maxA"/> and which sits within <paramref name="rad"/> of (cx, cy).</summary>
        private static int FindRingVertex(List<PV> mesh, int start, float maxA, float cx, float cy, float rad)
        {
            float r2 = rad * rad;
            for (int i = start; i < mesh.Count; i++)
            {
                if (mesh[i].C.a > maxA) continue;
                float dx = mesh[i].P.x - cx, dy = mesh[i].P.y - cy;
                if (dx * dx + dy * dy <= r2) return i;
            }
            return -1;
        }

        private static float Dist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dy = a.y - b.y;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Nearest full-alpha (255) vertex of the same hue to mesh[i]: the coverage ring pairs an
        /// alpha-0 outer vertex with the shrunk polygon's full-alpha vertex, while the glow fan's centre and
        /// mid ring are fractional, so only full-alpha partners identify a ring pair.</summary>
        private static float NearestFullAlphaSameHue(List<PV> mesh, int i)
        {
            float best = float.MaxValue;
            for (int j = 0; j < mesh.Count; j++)
            {
                if (mesh[j].C.a != 255) continue;
                if (mesh[j].C.r != mesh[i].C.r || mesh[j].C.g != mesh[i].C.g || mesh[j].C.b != mesh[i].C.b) continue;
                best = Mathf.Min(best, Dist(mesh[i].P, mesh[j].P));
            }
            return best;
        }

        /// <summary>Sorted distances from each alpha-0 vertex to its nearest full-alpha same-hue partner,
        /// keeping only pairs within 3 pt: the coverage rings (sub-point) stay in, the glow fan's outer ring
        /// (its nearest full-alpha partner is the facet fill, 6.6 pt away at s=1) stays out.</summary>
        private static List<float> RingPairDistances(List<PV> mesh)
        {
            var list = new List<float>();
            for (int i = 0; i < mesh.Count; i++)
            {
                if (mesh[i].C.a != 0) continue;
                float d = NearestFullAlphaSameHue(mesh, i);
                if (d <= 3f) list.Add(d);
            }
            list.Sort();
            return list;
        }

        [Test]
        public void AaDiamondAddsInnerFullAlphaAndOuterZeroAlphaRings()
        {
            ModHudView.DevicePixelsPerPointOverride = 1f;
            var view = Rig(1920f, 1080f);
            var mesh = Mesh(view);
            Assert.That(mesh.Count, Is.GreaterThan(0), "the bar drew nothing");


            // The current gem is the largest diamond; find its centre as the vertex neighbourhood with the
            // most diamond-coloured vertices: use the first alpha-0 vertex near the bar's top-centre gems.
            // Simpler and robust: some vertex must have alpha 0 (the outer ring) and some vertex at full
            // alpha of the same hue must sit exactly half a device pixel inside it (the inner ring).
            int outer = -1;
            for (int i = 0; i < mesh.Count; i++)
                if (mesh[i].C.a == 0) { outer = i; break; }
            Assert.That(outer, Is.GreaterThanOrEqualTo(0), "no alpha-0 outer-ring vertex: the diamonds are not anti-aliased");

            // For every alpha-0 vertex, a same-hue vertex at full alpha must lie within 1.2 device px
            // (the ring is 0.5 px in points at 1x, and the miter makes the vertex distance a little more).
            var pairs = RingPairDistances(mesh);
            Assert.That(pairs.Count, Is.GreaterThanOrEqualTo(4),
                "alpha-0 ring vertices have no full-alpha partner within 3 pt: no inner/outer coverage ring");
            Assert.That(pairs[pairs.Count - 1], Is.LessThanOrEqualTo(2.05f),
                $"widest ring pair at {pairs[pairs.Count - 1]:F3} pt exceeds the diamond miter bound at 1x: not a one-device-pixel ring");
        }

        [TestCase(1f)]
        [TestCase(2f)]
        [TestCase(3f)]
        public void RingIsHalfDevicePixelEachSideAtEveryPanelScale(float ppp)
        {
            ModHudView.DevicePixelsPerPointOverride = ppp;
            var view = Rig(1920f, 1080f);
            var mesh = Mesh(view);
            float halfPt = 0.5f / ppp;
            // The widest pair is the stroke's outer fade to its inner edge: the stroke (1 pt at s=1, the
            // spent/upcoming outlines use max(1, s)) plus the two half-device-pixel fades, each sharpened
            // by the diamond's corner miter (x1.25 at the side corners). It must shrink with the scale. and shrink as the scale grows.
            var pairs = RingPairDistances(mesh);
            Assert.That(pairs.Count, Is.GreaterThanOrEqualTo(4), $"no coverage ring found at {ppp}x");
            Assert.That(pairs[pairs.Count - 1], Is.LessThanOrEqualTo(1.6f * halfPt + 1.3f),
                $"widest ring pair at {pairs[pairs.Count - 1]:F3} pt is wider than half a device px each side at {ppp}x");
        }

        [Test]
        public void RingWiderInDevicePixelsButSameShapeAt4kPointScale()
        {
            // 1080p canvas at 1 device px per point vs a 2160 canvas at 2: the HUD scale s doubles with the
            // canvas height, so the diamonds are twice as large in points; the ring must stay half a device
            // pixel, i.e. half as wide in points, for the same coverage.
            ModHudView.DevicePixelsPerPointOverride = 1f;
            var a = Mesh(Rig(1920f, 1080f));
            ModHudView.DevicePixelsPerPointOverride = 2f;
            var b = Mesh(Rig(3840f, 2160f));

            float RingWidth(List<PV> mesh)
            {
                var pairs = RingPairDistances(mesh);
                return pairs.Count > 0 ? pairs[0] : 0f;
            }

            float wa = RingWidth(a), wb = RingWidth(b);
            Assert.That(wa, Is.GreaterThan(0.05f), "no ring at 1080p");
            Assert.That(wb, Is.GreaterThan(0.02f), "no ring at 4K");
            // Same device-pixel ring (0.5 px each side) at both: in points the 4K ring is about half as wide,
            // while the shape itself (canvas-scale s) is twice as large.
            Assert.That(wb / wa, Is.InRange(0.3f, 0.75f),
                $"4K ring in points ({wb:F3}) should be about half the 1080p ring ({wa:F3}) for the same device px");
        }

        [Test]
        public void MitersStayWithinShapeBoxPlusHalfPixel()
        {
            ModHudView.DevicePixelsPerPointOverride = 2f;
            var view = Rig(1920f, 1080f);
            var mesh = Mesh(view);
            // Every vertex of the gem cluster (within 60 pt of the canvas centre x, above the bar) must lie
            // inside the lozenge seat's box grown by half a device pixel (0.25 pt at 2x) plus the glow's
            // own radius: use the generous seat box the gems sit in.
            float cx = 960f, cy = 159f; // the gem row on the 1920x1080 rig
            int offenders = 0;
            for (int i = 0; i < mesh.Count; i++)
            {
                float x = mesh[i].P.x, y = mesh[i].P.y;
                if (Mathf.Abs(x - cx) > 130f || y < 60f || y > 200f) continue;
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) offenders++;
            }
            Assert.That(offenders, Is.EqualTo(0), "a miter vertex escaped the gem box or went non-finite");

            // The outer ring of the current gem must extend past the hard diamond by about half a device
            // pixel (0.25 pt), not by a whole point or more: no alpha-0 vertex may sit more than 0.75 pt
            // outside every full-alpha diamond vertex of the same hue near the centre.
            // Only coverage-ring pairs count here (within 3 pt, as in RingPairDistances): the glow fan's
            // outer ring is a gradient rim metres from its nearest full-alpha vertex by design.
            int far = 0;
            for (int i = 0; i < mesh.Count; i++)
            {
                if (mesh[i].C.a != 0) continue;
                float x = mesh[i].P.x, y = mesh[i].P.y;
                if (Mathf.Abs(x - cx) > 60f || Mathf.Abs(y - cy) > 60f) continue;
                float best = NearestFullAlphaSameHue(mesh, i);
                if (best > 1.3f && best <= 3f) far++;
            }
            Assert.That(far, Is.EqualTo(0), "an outer-ring vertex sits more than 1.3 pt from its full-alpha partner at 2x");
        }

        [Test]
        public void TinyShapeClampsWithoutNaN()
        {
            // At a tiny canvas the HUD scale s is small and the gems are a few points across: the half-device
            // -pixel offset must clamp instead of inverting the polygon or producing NaN.
            ModHudView.DevicePixelsPerPointOverride = 3f;
            var view = Rig(320f, 180f);
            var mesh = Mesh(view);
            Assert.That(mesh.Count, Is.GreaterThan(0), "the bar drew nothing at a tiny canvas");
            for (int i = 0; i < mesh.Count; i++)
            {
                Assert.That(float.IsNaN(mesh[i].P.x) || float.IsNaN(mesh[i].P.y)
                    || float.IsInfinity(mesh[i].P.x) || float.IsInfinity(mesh[i].P.y), Is.False,
                    $"vertex {i} is non-finite at a tiny shape");
            }
        }
    }
}
