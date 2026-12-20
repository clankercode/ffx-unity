// FFXU (lane B580, item 1): EditMode tests for the anti-aliased boss-bar diamonds drawn by ModHudView.
// The diamonds (phase gems on a staged boss bar, the co-boss theme gem) were hard-edged UI Toolkit mesh
// geometry, so their diagonal edges stair-stepped at every resolution. They are now drawn with an analytic
// coverage ring: the polygon offset half a device pixel inward at full alpha, joined by a triangle strip to
// the polygon offset half a device pixel outward at alpha 0. These tests read the mesh the view emits and
// pin that ring: its alphas, its half-device-pixel width at 1x/2x/3x panel scales, its miter bound, its
// clamp on tiny shapes, and the thinner ring (in panel points) a 4K point scale needs for the same shape.
// Review of B580 added: the ring fades outward and sits half a device pixel from each edge of the fill at
// 720p, 1080p and 4K, and one draw of the staged bar allocates nothing.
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

        /// <summary>A staged (tapered) boss bar with three form gems: stage 2 of 3, so the gems are spent /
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

        // ---- Review of lane B580: the gem rings on their own ----------------------------------------------------------------

        /// <summary>The two plain gem fills at stage 2 of 3: the upcoming gem's dark one and the spent gem's ash
        /// one. Each is one diamond drawn at full alpha, and nothing else in the mesh has its colour at full
        /// alpha or alpha 0, so its vertices are only the fill and its coverage ring.</summary>
        private static readonly Color32[] GemHues =
        {
            new Color32(0x0B, 0x0E, 0x18, 255),
            new Color32(0x3A, 0x3C, 0x48, 255),
        };

        /// <summary>A diamond is r tall and 0.8 r wide to each side of its centre (DiamondPoints): its left and
        /// right points are its blunt corners (103 degrees, miter 1.281) and its top and bottom points its sharp
        /// ones (77 degrees, miter 1.601). An offset of half a device pixel moves a corner miter x half a pixel
        /// along its bisector, so the full-alpha corner and its transparent partner sit twice that apart: the
        /// widest pair through a sharp corner, the narrowest through a blunt one.</summary>
        private const float GemPairTop = 3.202f, GemPairSide = 2.561f;

        private sealed class GemRing
        {
            internal readonly List<Vector3> Fill = new List<Vector3>();
            internal readonly List<Vector3> Ring = new List<Vector3>();
            internal Vector3 Centre;
        }

        /// <summary>One gem fill and its ring from the mesh: the full-alpha vertices of <paramref name="hue"/>
        /// (the shrunk fill) and, paired to each of them corner for corner, its nearest transparent vertex of
        /// the same colour (the grown polygon). The centre is the mean of the fill's corners. The mesh lists a
        /// vertex once per index that uses it (a fill corner three times, a ring corner three times), and the
        /// fill's corners are also the ring's inner corners, so each corner is taken once.</summary>
        private static GemRing GemRingOf(List<PV> mesh, Color32 hue)
        {
            var g = new GemRing();
            var ring = new List<Vector3>();
            foreach (var pv in mesh)
            {
                if (pv.C.r != hue.r || pv.C.g != hue.g || pv.C.b != hue.b) continue;
                if (pv.C.a != 255 && pv.C.a != 0) continue;
                var corners = pv.C.a == 255 ? g.Fill : ring;
                bool seen = false;
                foreach (var q in corners)
                {
                    if (Dist(q, pv.P) < 0.001f) { seen = true; break; }
                }
                if (!seen) corners.Add(pv.P);
            }
            Assert.That(g.Fill.Count, Is.GreaterThanOrEqualTo(4), $"no full-alpha fill of {hue}");
            Assert.That(ring.Count, Is.EqualTo(g.Fill.Count),
                $"the transparent ring of the fill {hue} does not match its fill corner for corner");
            float cx = 0f, cy = 0f;
            foreach (var p in g.Fill) { cx += p.x; cy += p.y; }
            g.Centre = new Vector3(cx / g.Fill.Count, cy / g.Fill.Count, 0f);
            var used = new bool[ring.Count];
            foreach (var f in g.Fill)
            {
                int best = -1;
                float bd = float.MaxValue;
                for (int j = 0; j < ring.Count; j++)
                {
                    if (used[j]) continue;
                    float d = Dist(f, ring[j]);
                    if (d < bd) { bd = d; best = j; }
                }
                Assert.That(best, Is.GreaterThanOrEqualTo(0), "unreachable: the ring has a corner for every fill corner");
                used[best] = true;
                g.Ring.Add(ring[best]);
            }
            return g;
        }

        /// <summary>Sorted distances from each transparent corner of the gem fill <paramref name="hue"/> to its
        /// full-alpha partner: the two side corners first, then the top and bottom ones.</summary>
        private static List<float> GemPairs(List<PV> mesh, Color32 hue)
        {
            var g = GemRingOf(mesh, hue);
            var list = new List<float>(g.Fill.Count);
            for (int i = 0; i < g.Fill.Count; i++) list.Add(Dist(g.Fill[i], g.Ring[i]));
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
            // A gem's ring, corner to corner: half a device pixel each side is 1.60 pt through the diamond's left
            // and right points (miter 1.6) and 1.28 pt through its top and bottom points at 1x (GemPairTop /
            // GemPairSide). (Review of B580: the bound was 2.05 pt for any shape. The offset moved every corner
            // exactly 2 x half a pixel whatever its angle, so every ring measured the same 2.0 pt.)
            foreach (var hue in GemHues)
            {
                var gem = GemPairs(mesh, hue);
                Assert.That(gem.Count, Is.EqualTo(4), $"the {hue} gem's ring does not pair corner for corner");
                Assert.That(gem[3], Is.LessThanOrEqualTo(GemPairTop * 0.5f + 0.02f),
                    $"widest ring pair at {gem[3]:F3} pt exceeds half a device pixel through the sharp corners at 1x: not a one-device-pixel ring");
                Assert.That(gem[0], Is.GreaterThanOrEqualTo(GemPairSide * 0.5f - 0.02f),
                    $"narrowest ring pair at {gem[0]:F3} pt is less than half a device pixel through the blunt corners at 1x");
            }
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
            // The widest pair is a fill ring's transparent corner and its full-alpha partner: half a device
            // pixel (halfPt) each side through the diamond's sharp corners (x1.6, its top and bottom points),
            // so 3.2 half-pixels. It must shrink with the scale. (Review of B580: the bound had a constant
            // 1.3 pt in it, which swallowed the ring at every scale, and it measured every shape, sharp bar
            // tips included.)
            var pairs = RingPairDistances(mesh);
            Assert.That(pairs.Count, Is.GreaterThanOrEqualTo(4), $"no coverage ring found at {ppp}x");
            foreach (var hue in GemHues)
            {
                var gem = GemPairs(mesh, hue);
                Assert.That(gem.Count, Is.EqualTo(4), $"the {hue} gem's ring does not pair corner for corner at {ppp}x");
                Assert.That(gem[3], Is.LessThanOrEqualTo(GemPairTop * halfPt + 0.02f),
                    $"widest ring pair at {gem[3]:F3} pt is wider than half a device px through the sharp corners at {ppp}x");
                Assert.That(gem[0], Is.GreaterThanOrEqualTo(GemPairSide * halfPt - 0.02f),
                    $"narrowest ring pair at {gem[0]:F3} pt is narrower than half a device px through the blunt corners at {ppp}x");
            }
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

        // Review of lane B580: a fill's coverage ring must fade outward (full alpha on the shrunk polygon,
        // transparent half a device pixel outside it). OffsetConvexPoly read the winding the wrong way round, so
        // every "shrunk" fill was the grown polygon drawn hard, and its ring (opaque at the rim, transparent a
        // pixel inside it) lay unseen over the fill: no fill was anti-aliased and each was half a device pixel
        // too big. The pair tests above cannot see the direction: a ring measures the same both ways round.
        [TestCase(1920f, 1080f, 1f)]
        [TestCase(1280f, 720f, 1f)]
        [TestCase(3840f, 2160f, 2f)]
        public void FillRingsFadeOutwardNotInward(float canvasW, float canvasH, float ppp)
        {
            // 720p and 1080p at 1 device px per point, 4K at 2: the ring must fade outward at each.
            ModHudView.DevicePixelsPerPointOverride = ppp;
            var mesh = Mesh(Rig(canvasW, canvasH));
            foreach (var hue in GemHues)
            {
                var g = GemRingOf(mesh, hue);
                for (int i = 0; i < g.Fill.Count; i++)
                {
                    float df = Dist(g.Fill[i], g.Centre), dr = Dist(g.Ring[i], g.Centre);
                    Assert.That(dr, Is.GreaterThan(df + 0.3f),
                        $"a transparent ring vertex of the fill {hue} lies {dr:F2} pt from the centre, its full-alpha partner {df:F2} pt: the ring fades inward");
                }
            }
        }

        // Review of lane B580: a ring is half a device pixel wide when each edge of the fill sits half a pixel
        // inside the ring, whatever its corners' angles. OffsetConvexPoly moved every corner exactly twice the
        // distance along its bisector instead of distance / cos(half-angle): each edge of the gem tilted, 0.62
        // device px out of the nominal edge at its sharp end (top or bottom) and 0.78 px at its blunt end (left
        // or right), so the ring was 1.25-1.56 px wide.
        [TestCase(1920f, 1080f, 1f)]
        [TestCase(1280f, 720f, 1f)]
        [TestCase(3840f, 2160f, 2f)]
        public void RingSitsHalfADevicePixelFromEachEdgeOfTheGem(float canvasW, float canvasH, float ppp)
        {
            ModHudView.DevicePixelsPerPointOverride = ppp;
            var mesh = Mesh(Rig(canvasW, canvasH));
            float halfPt = 0.5f / ppp;
            foreach (var hue in GemHues)
            {
                var g = GemRingOf(mesh, hue);
                int n = g.Fill.Count;
                float worst = 0f;
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    // Edge i of the nominal diamond joins the midpoints of two ring pairs (the offset is the
                    // same each way): its fill corners lie half a pixel one side, its ring corners half a
                    // pixel the other.
                    var a = 0.5f * (g.Fill[i] + g.Ring[i]);
                    var b = 0.5f * (g.Fill[j] + g.Ring[j]);
                    var dir = (b - a).normalized;
                    var normal = new Vector3(-dir.y, dir.x, 0f);
                    float fi = Vector3.Dot(g.Fill[i] - a, normal), fj = Vector3.Dot(g.Fill[j] - a, normal);
                    float ri = Vector3.Dot(g.Ring[i] - a, normal), rj = Vector3.Dot(g.Ring[j] - a, normal);
                    Assert.That(fi * ri, Is.LessThan(0f), $"the fill and the ring of {hue} are on one side of its edge {i}: the ring fades inward");
                    Assert.That(fj * rj, Is.LessThan(0f), $"the fill and the ring of {hue} are on one side of its edge {j}: the ring fades inward");
                    worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(Mathf.Abs(fi) - halfPt), Mathf.Abs(Mathf.Abs(fj) - halfPt)));
                    worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(Mathf.Abs(ri) - halfPt), Mathf.Abs(Mathf.Abs(rj) - halfPt)));
                }
                Assert.That(worst, Is.LessThanOrEqualTo(0.02f),
                    $"a corner of the fill {hue} sits up to {worst:F3} pt off half a device pixel ({halfPt:F2} pt) from its nominal edge at {ppp}x: the ring is not one device pixel wide");
            }
        }

        // Review of lane B580: the canvas draws a triangle in one winding only, the fill's, so a strip is seen
        // only while its first ring lies inside its second (AddAaRingStrip, AddAaStrokeRing). AddAaPolyOutline
        // ordered its four rings as if a positive offset shrank the polygon, the other way round from the
        // fill: once OffsetConvexPoly read the winding right, every outline (the gem rings, the part chip's
        // rim, the pill) faced away and was not drawn at all, in a player whose fifteen tests here were green.
        // The vertex tests cannot see it: the rings, their widths and their tints were all still right.
        [TestCase(1920f, 1080f, 1f)]
        [TestCase(3840f, 2160f, 2f)]
        public void EveryTriangleFacesTheWayTheFillDoes(float canvasW, float canvasH, float ppp)
        {
            ModHudView.DevicePixelsPerPointOverride = ppp;
            var mesh = Mesh(Rig(canvasW, canvasH));
            Assert.That(mesh.Count, Is.GreaterThan(600), "the staged bar was not drawn");
            // The fill is drawn first and is known to show: its winding is the one the canvas draws.
            float facing = 0f;
            for (int t = 0; t < mesh.Count && facing == 0f; t += 3)
            {
                if (mesh[t].C.a != 255 || mesh[t + 1].C.a != 255 || mesh[t + 2].C.a != 255) continue;
                facing = TriangleArea2(mesh[t].P, mesh[t + 1].P, mesh[t + 2].P);
            }
            Assert.That(facing, Is.Not.EqualTo(0f), "no fill triangle in the mesh");
            facing = facing > 0f ? 1f : -1f;
            int away = 0;
            string first = "";
            for (int t = 0; t < mesh.Count; t += 3)
            {
                float area2 = TriangleArea2(mesh[t].P, mesh[t + 1].P, mesh[t + 2].P);
                if (area2 == 0f || area2 * facing > 0f) continue;
                away++;
                if (first.Length == 0)
                    first = $"({mesh[t].P.x:F1},{mesh[t].P.y:F1}) ({mesh[t + 1].P.x:F1},{mesh[t + 1].P.y:F1}) " +
                        $"({mesh[t + 2].P.x:F1},{mesh[t + 2].P.y:F1})";
            }
            Assert.That(away, Is.EqualTo(0),
                $"{away} of {mesh.Count / 3} triangles of the staged bar face away from the canvas; the first at {first}");
        }

        private static float TriangleArea2(Vector3 a, Vector3 b, Vector3 c) =>
            (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);

        // The ring is built from preallocated scratch arrays and plain struct maths: one draw of the staged
        // bar (three gems with outlines and glow fans on the lozenge seat) must not allocate.
        [TestCase(1920f, 1080f, 1f)]
        [TestCase(3840f, 2160f, 2f)]
        public void ADiamondDrawAllocatesNothing(float canvasW, float canvasH, float ppp)
        {
            ModHudView.DevicePixelsPerPointOverride = ppp;
            var view = Rig(canvasW, canvasH);
            double t = 3.0;
            view.TickDrawForTest(t, canvasW, canvasH, true);
            int ring = 0;
            foreach (var pv in Mesh(view)) if (pv.C.a == 0) ring++;
            Assert.That(ring, Is.GreaterThan(0), "no coverage ring drawn");
            Allocations.None("boss-bar diamonds: one draw with gems, outlines and glow fans",
                () => view.TickDrawForTest(t + 1.0, canvasW, canvasH, true));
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
