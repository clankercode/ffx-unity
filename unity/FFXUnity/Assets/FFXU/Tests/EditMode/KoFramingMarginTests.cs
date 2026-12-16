// FFXU (lane B441, battle-small-4): the KO framing keeps a lying body a modest margin in from the frame's edges and the
// HUD panels' edges: a share of the body's own size (world units across the view), not a share of the frame. Owner
// report, build 204 (Calm Lands Arena, Earth Eater, two party members KO'd): "The camera pulled back after tidus
// ragdolled, but it is pulling back too much I think. Like we have a lot of room around the character bodies." Lane
// B425 kept 8 % of the frame at every edge and again around each panel. In that shot (18.2 degrees, about 188 units to
// the party) the rule as it was then stepped the whole 54 units back and widened the view by 6 to 24 %, and left a body
// beside the command menu 12 to 14 units clear of it; this one leaves the same bodies 2.25 units clear
// (TheRuleBeforeThisOneSteppedAllTheWayBackAndWidenedForTheSameBody keeps a copy of the old rule for that).
#nullable enable
using System.Text;
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class KoFramingMarginTests
    {
        /// <summary>The owner's shot: its vertical field of view, and how far the party stands from the camera.</summary>
        private const float Fov = 18.2f, Near = 1f, Party = 188f;
        private const float MostBack = 54f;
        /// <summary>The margin of a fighter of the usual size (18 units): an eighth of it, in world units across the view.</summary>
        private static float Margin => KoFraming.MarginFor(KoFraming.UsualSize);
        /// <summary>
        /// The command menu as a covered corner (side, inner edge x, top y) at UI 100 %: the lower-left of the frame, to
        /// 22.5 % across and 41.5 % up, as the 1280x720 stills show it; and at UI 85 %, as the owner plays.
        /// </summary>
        private static readonly Vector3[] MenuAt100 = { new Vector3(-1, -.55f, -.17f) }, MenuAt85 = { new Vector3(-1, -.62f, -.29f) };

        private static bool Fit(Matrix4x4 proj, Vector3[] body, Vector3[] covers, out float back, out float wider) =>
            KoFraming.Fit(Vector3.zero, Quaternion.identity, proj.m00, 0, proj.m11, 0, Near, body, body.Length, covers, covers.Length,
                MostBack, KoFraming.WiderLimit(Fov), out back, out wider);

        /// <summary>A body lying beside the party, its left end <paramref name="under"/> of the frame's width in under the menu's edge.</summary>
        private static Vector3[] BodyBesideTheMenu(Vector3 menu, float under, Matrix4x4 proj)
        {
            float left = menu.y - under, right = left + .13f, low = menu.z - .38f;
            var ends = new Vector3[8];
            for (int i = 0; i < ends.Length; i++)
            {
                bool far = i >= 4;
                float across = far ? left + .02f + (i - 4) * .0266f : left + i * .0266f;
                ends[i] = new Vector3(across * Party / proj.m00, (low + (i % 2) * .05f) * Party / proj.m11, Party + (far ? 8 : 0));
            }
            return ends;
        }

        /// <summary>
        /// How much room the nearest part of a body has to spare, in world units across the view at the part's depth: in
        /// from the frame's edges and, for a part on a panel's side of its inner edge and below its top, in from that edge
        /// or up from that top, whichever is more (a fit leaves the nearest part exactly a margin to spare).
        /// </summary>
        private static float Clearance(Vector3[] body, Matrix4x4 proj, float back, float wider, Vector3[] covers)
        {
            float least = float.MaxValue;
            foreach (var p in body)
            {
                float d = p.z + back, across = d * wider / proj.m00, up = d * wider / proj.m11;
                float x = proj.m00 / wider * p.x / d, y = proj.m11 / wider * p.y / d;
                float clear = Mathf.Min(across * (1 - Mathf.Abs(x)), up * (1 - Mathf.Abs(y)));
                foreach (var c in covers)
                {
                    float inward = c.x < 0 ? across * (x - c.y) : across * (c.y - x);
                    float above = up * (y - c.z);
                    // outside the covered corner, or a margin in from its nearer edge: the room the fit leaves the part
                    clear = Mathf.Min(clear, Mathf.Max(inward, above));
                }
                least = Mathf.Min(least, clear);
            }
            return least;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ABodyBesideTheCommandMenuIsKeptTheMarginClearWithAModestStepBack(bool smallUi)
        {
            var proj = Matrix4x4.Perspective(Fov, 16f / 9, Near, 2000);
            var menu = smallUi ? MenuAt85 : MenuAt100;
            var log = new StringBuilder();
            foreach (float under in new[] { .01f, .04f, .07f })
            {
                var body = BodyBesideTheMenu(menu[0], under, proj);
                Assert.That(Fit(proj, body, menu, out float back, out float wider), Is.True, $"reachable (menu {menu[0].y}, {under} under)");
                float clear = Clearance(body, proj, back, wider, menu);
                string how = $"UI {(smallUi ? 85 : 100)} %, a body {under:F2} of the frame under the menu: back {back:F1}, wider x{wider:F3}, {clear:F2} units clear";
                log.AppendLine(how);
                Assert.That(clear, Is.GreaterThanOrEqualTo(Margin - .05f), $"no less than the margin clear of the menu ({how})");
                Assert.That(clear, Is.LessThanOrEqualTo(Margin + .15f), $"no more room than the margin ({how})");
                // just far enough: the part furthest under the menu's edge, a margin in from it
                var nearest = body[0];
                float need = proj.m00 * (Mathf.Abs(nearest.x) + Margin) / Mathf.Abs(menu[0].y);
                Assert.That(nearest.z + back, Is.EqualTo(need).Within(.5f), $"the nearest part a margin in from the menu's edge ({how})");
            }
            // a body just under the menu's edge (a hundredth of the frame): no wide pull-back
            var slight = BodyBesideTheMenu(menu[0], .01f, proj);
            Assert.That(Fit(proj, slight, menu, out float justBack, out float noWider), Is.True);
            Assert.That(justBack, Is.LessThanOrEqualTo(20f), $"a body just under the menu's edge steps back modestly, not {justBack:F0} units");
            Assert.That(noWider, Is.EqualTo(1f).Within(1e-3f), "and without widening the shot");
            TestContext.WriteLine(log.ToString());
            Debug.Log("ko framing margin:\n" + log);
        }

        [Test]
        public void ABodyOverTheFramesEdgeIsKeptTheMarginInsideIt()
        {
            var proj = Matrix4x4.Perspective(Fov, 16f / 9, Near, 2000);
            // a body lying off the right edge of the shot, beside the party: its far end 58.8 units off centre, 196 deep
            var body = new[]
            {
                new Vector3(1.02f * Party / proj.m00, -.4f * Party / proj.m11, Party),
                new Vector3(1.10f * Party / proj.m00, -.4f * Party / proj.m11, Party + 8),
            };
            Assert.That(Fit(proj, body, System.Array.Empty<Vector3>(), out float back, out float wider), Is.True, "reachable");
            float clear = Clearance(body, proj, back, wider, System.Array.Empty<Vector3>());
            Assert.That(back, Is.GreaterThan(0), "it steps back");
            Assert.That(clear, Is.GreaterThanOrEqualTo(Margin - .05f), $"no less than the margin inside the frame ({clear:F2})");
            Assert.That(clear, Is.LessThanOrEqualTo(Margin + .15f), $"no more room than the margin ({clear:F2})");
            // 3.517 x (58.8 + 2.25) = 215 deep: 19 back, a tenth of the way to the party
            Assert.That(back, Is.LessThanOrEqualTo(20f), $"a body a little over the edge steps back modestly, not {back:F0} units");
        }

        [Test]
        public void TheMarginIsAnEighthOfTheBodyThatLies()
        {
            var proj = Matrix4x4.Perspective(Fov, 16f / 9, Near, 2000);
            foreach (float size in new[] { KoFraming.UsualSize, 60f })
            {
                // a body of that size lying a little over the right edge of the shot, beside the party
                float reach = 1.02f * Party / proj.m00;
                var body = new[]
                {
                    new Vector3(reach, -.4f * Party / proj.m11, Party),
                    new Vector3(reach + size * .1f, -.4f * Party / proj.m11, Party + 8),
                };
                float margin = KoFraming.MarginFor(size);
                Assert.That(KoFraming.Fit(Vector3.zero, Quaternion.identity, proj.m00, 0, proj.m11, 0, Near, body, body.Length, null, 0,
                    margin, MostBack, KoFraming.WiderLimit(Fov), out float back, out float wider), Is.True, $"reachable (a body of {size} units)");
                Assert.That(Clearance(body, proj, back, wider, System.Array.Empty<Vector3>()), Is.EqualTo(margin).Within(.05f),
                    $"a body of {size} units lies {margin} units inside the edge, and no further");
            }
            Assert.That(KoFraming.MarginFor(KoFraming.UsualSize), Is.EqualTo(KoFraming.UsualSize / 8f).Within(1e-4f), "an eighth of the body's size");
        }

        [Test]
        public void WhateverTheGameSShotShowsStaysInShotWhenTheFramingMoves()
        {
            // stepping back along the view and widening only move what is in frame toward its middle: the standing
            // fighters, in the game's own idle shot, stay in it
            var proj = Matrix4x4.Perspective(Fov, 16f / 9, Near, 2000);
            var random = new System.Random(441);
            var fighters = new Vector3[12];
            for (int i = 0; i < fighters.Length; i++)
            {
                float d = 80 + (float)random.NextDouble() * 120;
                fighters[i] = new Vector3(((float)random.NextDouble() * 2 - 1) * .95f * d / proj.m00,
                    ((float)random.NextDouble() * 2 - 1) * .95f * d / proj.m11, d);
            }
            var body = BodyBesideTheMenu(MenuAt100[0], .07f, proj);
            Assert.That(Fit(proj, body, MenuAt100, out float back, out float wider), Is.True);
            Assert.That(back > 0 || wider > 1, Is.True, "the framing moves");
            foreach (var p in fighters)
            {
                float d = p.z + back;
                Assert.That(proj.m00 / wider * Mathf.Abs(p.x) / d, Is.LessThanOrEqualTo(proj.m00 * Mathf.Abs(p.x) / p.z + 1e-4f), $"stays as far inside the frame's sides: {p}");
                Assert.That(proj.m11 / wider * Mathf.Abs(p.y) / d, Is.LessThanOrEqualTo(proj.m11 * Mathf.Abs(p.y) / p.z + 1e-4f), $"stays as far inside the frame's top and bottom: {p}");
            }
        }

        // ---- the rule before the lane (lane B425) as it was: to say what it did to the same body ----

        private const float OldMargin = .08f;

        private static bool OldFit(Matrix4x4 proj, Vector3[] body, Vector3[] covers, out float back, out float wider)
        {
            back = 0; wider = 1;
            float need = OldNeeded(proj, body, covers, 1);
            if (need <= 0) return true;
            if (need <= MostBack) { back = need; return true; }
            back = MostBack;
            float most = KoFraming.WiderLimit(Fov);
            if (OldNeeded(proj, body, covers, most) > MostBack) { wider = Mathf.Max(1, most); return false; }
            float lo = 1, hi = most;
            for (int k = 0; k < 24; k++)
            {
                float mid = .5f * (lo + hi);
                if (OldNeeded(proj, body, covers, mid) <= MostBack) hi = mid; else lo = mid;
            }
            wider = hi;
            back = Mathf.Max(0, OldNeeded(proj, body, covers, wider));
            return true;
        }

        private static float OldNeeded(Matrix4x4 proj, Vector3[] body, Vector3[] covers, float wider)
        {
            float edge = 1 - 2 * OldMargin, most = float.MinValue;
            foreach (var p in body)
            {
                float needX = OldDepthFor(p.x, proj.m00 / wider, edge), needY = OldDepthFor(p.y, proj.m11 / wider, edge);
                most = Mathf.Max(most, Mathf.Max(Mathf.Max(needX, needY), Near * 2) - p.z);
            }
            if (covers.Length == 0) return most;
            float back = Mathf.Max(0, most);
            bool moved = false;
            for (int pass = 0; pass <= body.Length * covers.Length; pass++)
            {
                bool again = false;
                foreach (var p in body)
                {
                    float d = p.z + back;
                    foreach (var c in covers)
                    {
                        float clear = OldClearOf(c, d, proj.m00 / wider * p.x, proj.m11 / wider * p.y);
                        if (clear <= d) continue;
                        if (clear >= float.MaxValue / 8) return float.MaxValue / 4;
                        back = clear - p.z + 1e-3f; d = clear + 1e-3f; again = moved = true;
                    }
                }
                if (!again) break;
            }
            return moved ? back : most;
        }

        private static float OldClearOf(Vector3 cover, float depth, float ux, float uy)
        {
            float k = -cover.x, edge = cover.y - cover.x * 2 * OldMargin, top = cover.z + 2 * OldMargin;
            if (!UnderRange(0, k * ux, k * edge, out float lo1, out float hi1)) return 0;
            if (!UnderRange(0, uy, top, out float lo2, out float hi2)) return 0;
            float lo = Mathf.Max(lo1, lo2), hi = Mathf.Min(hi1, hi2), t = 1 / depth;
            if (hi <= lo || t <= lo || t >= hi) return 0;
            return lo > 1e-6f ? 1 / lo : float.MaxValue / 4;
        }

        /// <summary>The t &gt; 0 where <c>a + b t &lt; e</c>: from <paramref name="lo"/> to <paramref name="hi"/>; false: none.</summary>
        private static bool UnderRange(float a, float b, float e, out float lo, out float hi)
        {
            lo = 0; hi = float.PositiveInfinity;
            if (b > 0) hi = (e - a) / b;
            else if (b < 0) lo = Mathf.Max(0, (e - a) / b);
            else if (a >= e) return false;
            return hi > lo;
        }

        private static float OldDepthFor(float off, float scale, float edge) => off == 0 ? 0 : scale * Mathf.Abs(off) / edge;

        /// <summary>
        /// What the rule before this one did to the bodies of this file's first test, and what this one does: there the
        /// old rule went to its limit of step back and widened the shot, and left the body 12 to 14 units of room; here it
        /// steps back as far as the body needs and no further, without widening, and leaves it the margin.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TheRuleBeforeThisOneSteppedAllTheWayBackAndWidenedForTheSameBody(bool smallUi)
        {
            var proj = Matrix4x4.Perspective(Fov, 16f / 9, Near, 2000);
            var menu = smallUi ? MenuAt85 : MenuAt100;
            var log = new StringBuilder();
            foreach (float under in new[] { .01f, .04f, .07f })
            {
                var body = BodyBesideTheMenu(menu[0], under, proj);
                string how = $"UI {(smallUi ? 85 : 100)} %, a body {under:F2} of the frame under the menu";
                Assert.That(OldFit(proj, body, menu, out float oldBack, out float oldWider), Is.True, $"the old rule reached it ({how})");
                float oldClear = Clearance(body, proj, oldBack, oldWider, menu);
                Assert.That(oldBack, Is.EqualTo(MostBack).Within(.05f), $"the old rule stepped back as far as it might ({how}): {oldBack:F2}");
                Assert.That(oldWider, Is.InRange(1.06f, 1.24f), $"then widened the shot by 6 to 24 % ({how}): x{oldWider:F4}");
                Assert.That(oldClear, Is.InRange(11.5f, 14f), $"and left the body 12 to 14 units of room ({how}): {oldClear:F2}");
                Assert.That(Fit(proj, body, menu, out float back, out float wider), Is.True);
                float clear = Clearance(body, proj, back, wider, menu);
                Assert.That(back, Is.InRange(15f, 39f), $"this rule steps back 16 to 38 units for the same body ({how}): {back:F2}");
                Assert.That(wider, Is.EqualTo(1f).Within(1e-3f), $"without widening the shot ({how})");
                Assert.That(clear, Is.EqualTo(Margin).Within(.05f), $"and leaves the body the margin ({how}): {clear:F2}");
                log.AppendLine($"{how}: as it was, back {oldBack:F2}, x{oldWider:F4}, {oldClear:F2} units of room; now back {back:F2}, x{wider:F4}, {clear:F2}");
            }
            TestContext.WriteLine(log.ToString());
        }
    }
}
