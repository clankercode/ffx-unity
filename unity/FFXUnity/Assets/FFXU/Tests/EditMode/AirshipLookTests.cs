// FFXU (lane B463b, airship-map-design): the looks' pure pieces: easing curves (never linear, ends pinned), tweens
// that never jump on a retarget, every look's label contrast (active/selected at least 4.5:1, idle quieter but still
// readable), the land field's coast and bands, the cut cards' outlines (closed loops) and the meshes' facing. Each
// test names the broken variant it catches.
using System.Collections.Generic;
using FFXU.Runtime.AirshipMapLooks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipLookTests
    {
        // ---------- motion ----------

        [Test]
        public void EveryCurveStartsAtZeroEndsAtOneAndIsNotLinear()
        {
            // catches: a curve left linear (t), or one that does not land on its target
            foreach (LookCurve c in System.Enum.GetValues(typeof(LookCurve)))
            {
                Assert.That(LookEase.Apply(c, 0f), Is.EqualTo(0f).Within(1e-5f), c + " at 0");
                Assert.That(LookEase.Apply(c, 1f), Is.EqualTo(1f).Within(1e-5f), c + " at 1");
                float worst = 0f;
                for (int i = 1; i < 20; i++)
                {
                    float t = i / 20f;
                    worst = Mathf.Max(worst, Mathf.Abs(LookEase.Apply(c, t) - t));
                }
                Assert.That(worst, Is.GreaterThan(0.05f), c + " is eased, not linear");
            }
        }

        [Test]
        public void OutAndInOutCurvesNeverGoBackwards()
        {
            // catches: a sign slip that makes a hover or select ease run backwards part way
            foreach (var c in new[] { LookCurve.OutCubic, LookCurve.InOutCubic, LookCurve.InOutQuad })
            {
                float last = 0f;
                for (int i = 1; i <= 100; i++)
                {
                    float v = LookEase.Apply(c, i / 100f);
                    Assert.That(v, Is.GreaterThanOrEqualTo(last - 1e-6f), c + " at " + i);
                    last = v;
                }
            }
        }

        [Test]
        public void OutBackOvershootsALittleThenSettles()
        {
            // catches: an overshoot big enough to read as a bounce (over 6 %)
            float peak = 0f;
            for (int i = 0; i <= 200; i++) peak = Mathf.Max(peak, LookEase.Apply(LookCurve.OutBack, i / 200f));
            Assert.That(peak, Is.GreaterThan(1.01f));
            Assert.That(peak, Is.LessThan(1.06f));
        }

        [Test]
        public void ATweenRetargetedMidwayStartsFromWhereItIs()
        {
            // catches: a retarget that restarts from the old start (a visible jump back)
            var tw = new LookTween();
            tw.Snap(0f);
            tw.To(1f, 0f, 0.5f, LookCurve.OutCubic);
            float mid = tw.Value(0.2f);
            tw.To(0f, 0.2f, 0.5f, LookCurve.OutCubic);
            Assert.That(tw.Value(0.2f), Is.EqualTo(mid).Within(1e-5f));
            Assert.That(tw.Value(0.7f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(tw.Settled(0.7f), Is.True);
            Assert.That(tw.Settled(0.5f), Is.False);
        }

        [Test]
        public void MotionTimingsAreInTheBriefsRanges()
        {
            // catches: a hover slower than 180 ms or a select outside 400-700 ms
            Assert.That(LookDesign.HoverIn, Is.InRange(0.12f, 0.18f));
            Assert.That(LookDesign.HoverOut, Is.InRange(0.10f, 0.18f));
            Assert.That(LookDesign.SelectIn, Is.InRange(0.4f, 0.7f));
            Assert.That(LookDesign.CameraMove, Is.InRange(0.4f, 0.7f));
        }

        // ---------- colour ----------

        [Test]
        public void ContrastMatchesWcagReferencePairs()
        {
            // catches: luminance taken on sRGB values (no linearising), which overstates mid-grey contrast
            Assert.That(LookColour.Contrast(Color.black, Color.white), Is.EqualTo(21f).Within(0.01f));
            Assert.That(LookColour.Contrast(LookColour.Hex("#777777"), Color.white), Is.EqualTo(4.48f).Within(0.02f));
        }

        [Test]
        public void EveryLooksActiveAndSelectedLabelsReachFourAndAHalfToOne()
        {
            // catches: a palette edit that leaves a chosen label hard to read
            foreach (var d in LookDesign.All())
            {
                Assert.That(d.Contrast(2), Is.GreaterThanOrEqualTo(4.5f), d.Id + " active");
                Assert.That(d.Contrast(3), Is.GreaterThanOrEqualTo(4.5f), d.Id + " selected");
                Assert.That(d.Contrast(1), Is.GreaterThanOrEqualTo(4.5f), d.Id + " hover");
            }
        }

        [Test]
        public void IdleLabelsAreQuieterButStillRead()
        {
            // catches: an idle state as loud as active (no hierarchy) or one too faint to read (under 3:1)
            foreach (var d in LookDesign.All())
            {
                float idle = d.Contrast(0) * d.Idle.Alpha + (1f - d.Idle.Alpha);
                Assert.That(idle, Is.GreaterThanOrEqualTo(3f), d.Id + " idle reads");
                Assert.That(d.Idle.Scale, Is.LessThan(d.Hover.Scale), d.Id + " idle smaller");
                Assert.That(d.Selected.Scale, Is.GreaterThan(d.Active.Scale), d.Id + " selected larger");
            }
        }

        [Test]
        public void EachLookHasItsOwnIdeaTypefaceAndSmallPalette()
        {
            // catches: two looks sharing a typeface or a label kind (not distinct art directions)
            var fonts = new HashSet<string>();
            var kinds = new HashSet<LookLabelKind>();
            foreach (var d in LookDesign.All())
            {
                Assert.That(d.Name, Is.Not.Empty);
                Assert.That(d.Idea, Is.Not.Empty);
                Assert.That(fonts.Add(d.Font), Is.True, d.Id + " typeface");
                Assert.That(kinds.Add(d.Labels), Is.True, d.Id + " label kind");
                Assert.That(LookDesign.ById(d.Id), Is.Not.Null);
            }
        }

        // ---------- field ----------

        [Test]
        public void TheSyntheticFieldHasACoastAndAHighland()
        {
            // catches: the signed distance with its sign flipped (sea read as land)
            var f = LookField.Synthetic(96);
            Assert.That(f.LandShare, Is.InRange(0.08f, 0.6f));
            Assert.That(f.IsLand(new Vector2(0.42f, 0.55f)), Is.True, "the main hill is land");
            Assert.That(f.IsLand(new Vector2(0.05f, 0.05f)), Is.False, "the corner is sea");
            Assert.That(f.Sample(f.Height, 0.42f, 0.55f), Is.GreaterThan(f.Sample(f.Height, 0.30f, 0.40f)));
            Assert.That(f.LandUv.xMin, Is.GreaterThan(0f));
            Assert.That(f.LandUv.xMax, Is.LessThan(1f));
        }

        [Test]
        public void LandBandsAscendAndSplitTheLand()
        {
            // catches: thresholds out of order (cards stacked under each other) or all on one height
            var f = LookField.Synthetic(96);
            var t = LookTerraces.LandQuantiles(f, 6);
            Assert.That(t.Length, Is.EqualTo(6));
            for (int k = 1; k < t.Length; k++) Assert.That(t[k], Is.GreaterThan(t[k - 1]));
            var stack = LookTerraces.Make(f, 6, 2f, 0.3f, 0.7f, 0.5f);
            Assert.That(stack.Count, Is.EqualTo(8));
            for (int k = 1; k < stack.Count; k++) Assert.That(stack.Top[k], Is.GreaterThan(stack.Top[k - 1]));
            var h = stack.Heights(f);
            int top = 0;
            for (int i = 0; i < h.Length; i++) if (h[i] >= stack.Top[stack.Count - 1] - 1e-4f) top++;
            Assert.That(top, Is.GreaterThan(0), "the top card is cut somewhere");
        }

        [Test]
        public void CardOutlinesAreClosedLoops()
        {
            // catches: a marching-squares case table slip (open outlines leave walls with gaps)
            var f = LookField.Synthetic(64);
            var stack = LookTerraces.Make(f, 4, 2f, 0.3f, 0.7f, 0.5f);
            var grid = new float[f.N * f.N];
            for (int k = 0; k < stack.Count; k++)
            {
                for (int i = 0; i < grid.Length; i++) grid[i] = stack.Field(k, f.Height[i], f.Signed[i]);
                var ends = new Dictionary<Vector2Int, int>();
                int segments = 0;
                LookBake.MarchingSquares(grid, f.N, (a, b) =>
                {
                    segments++;
                    Count(ends, a);
                    Count(ends, b);
                });
                Assert.That(segments, Is.GreaterThan(0), "card " + k + " has an outline");
                foreach (var kv in ends)
                    Assert.That(kv.Value % 2, Is.EqualTo(0), "card " + k + " outline end at " + kv.Key + " is open");
            }
        }

        private static void Count(Dictionary<Vector2Int, int> ends, Vector2 p)
        {
            var key = new Vector2Int(Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.y * 1000f));
            ends.TryGetValue(key, out int n);
            ends[key] = n + 1;
        }

        // ---------- meshes ----------

        [Test]
        public void SolidPiecesFaceOutward()
        {
            // catches: a winding that culls the outside of a pin (only its inside would draw)
            foreach (var mesh in new[] { LookBake.Sphere(1f, 12, 8), LookBake.Cylinder(0.5f, 2f, 10), LookBake.Rim(-1f, 0f, 2f) })
            {
                var v = mesh.vertices;
                var n = mesh.normals;
                var t = mesh.triangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 face = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    if (face.sqrMagnitude < 1e-12f) continue;
                    Vector3 want = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
                    Assert.That(Vector3.Dot(face, want), Is.GreaterThan(0f), mesh.name + " triangle " + i / 3);
                }
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void TheFrameAndSheetFaceUp()
        {
            // catches: a board or bezel top wound downward (culled from above)
            foreach (var mesh in new[] { LookBake.Frame(0.5f, 0f, 1.2f), LookBake.Sheet(0f, 3f) })
            {
                var v = mesh.vertices;
                var t = mesh.triangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 face = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    Assert.That(face.y, Is.GreaterThan(0f), mesh.name + " triangle " + i / 3);
                }
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void TheFourStillPlacesAreSearchPlaces()
        {
            // catches: a still place that has no Search coordinate (it would sit at a made-up spot)
            Assert.That(AirshipLookSelfTest.PlaceBits.Length, Is.EqualTo(4));
            foreach (int bit in AirshipLookSelfTest.PlaceBits)
            {
                bool found = false;
                foreach (var fact in FFXU.Runtime.AirshipMap.AirshipMapData.Destinations)
                    if (fact.Bit == bit && !fact.IsPassword) found = true;
                Assert.That(found, Is.True, "bit " + bit);
            }
            Assert.That(AirshipLookSelfTest.Looks("paper,chart").Count, Is.EqualTo(2));
            Assert.That(AirshipLookSelfTest.Looks("nope").Count, Is.EqualTo(0));
            Assert.That(AirshipLookSelfTest.Looks(null).Count, Is.EqualTo(LookDesign.All().Length));
        }

        // ---------- the looks on the core's seam ----------

        [Test]
        public void SeamLabelStylesReadAsTheCoreDrawsThem()
        {
            // catches: a seam style that passes on paper but fades below 4.5:1 (or idle/locked below 3:1) once the core
            // multiplies its patch and opacity by Alpha; a locked place louder than an idle one
            foreach (var d in LookDesign.All())
            {
                var look = LookSeam.For(d);
                float Seen(FFXU.Runtime.AirshipMap.AirshipLabelStyle s)
                {
                    LookSeam.Seen(s, d.Ground, out Color text, out Color behind);
                    return LookColour.Contrast(text, behind);
                }
                Assert.That(Seen(look.Hover), Is.GreaterThanOrEqualTo(4.5f), d.Id + " hover");
                Assert.That(Seen(look.Active), Is.GreaterThanOrEqualTo(4.5f), d.Id + " active");
                Assert.That(Seen(look.Selected), Is.GreaterThanOrEqualTo(4.5f), d.Id + " selected");
                float idle = Seen(look.Idle), locked = Seen(look.Locked);
                Assert.That(idle, Is.GreaterThanOrEqualTo(3f), d.Id + " idle reads");
                Assert.That(locked, Is.GreaterThanOrEqualTo(3f), d.Id + " locked reads");
                Assert.That(locked, Is.LessThan(idle), d.Id + " locked quieter than idle");
                Assert.That(look.Locked.SizePx, Is.LessThan(look.Idle.SizePx), d.Id + " locked smaller");
                Assert.That(look.Idle.SizePx, Is.LessThan(look.Selected.SizePx), d.Id + " selected larger");
                Assert.That(look.Sky, Is.EqualTo(d.Clear), d.Id + " sky");
            }
        }

        [Test]
        public void SeamPinTargetsFollowTheCoreStates()
        {
            // catches: a hover that does not lift the pin, a selected pin not chosen, a found place left greyed
            LookSeam.PinTargets(FFXU.Runtime.AirshipMap.AirshipLabelState.Idle, true, out float deco, out float sel, out float locked);
            Assert.That((deco, sel, locked), Is.EqualTo((0f, 0f, 0f)));
            LookSeam.PinTargets(FFXU.Runtime.AirshipMap.AirshipLabelState.Hover, true, out deco, out sel, out locked);
            Assert.That((deco, sel, locked), Is.EqualTo((1f, 0f, 0f)));
            LookSeam.PinTargets(FFXU.Runtime.AirshipMap.AirshipLabelState.Selected, false, out deco, out sel, out locked);
            Assert.That((deco, sel, locked), Is.EqualTo((1f, 1f, 1f)));
            LookSeam.Timing(FFXU.Runtime.AirshipMap.AirshipLabelState.Selected, out float t, out LookCurve c);
            Assert.That(t, Is.EqualTo(LookDesign.SelectIn));
            Assert.That(c, Is.Not.EqualTo(LookCurve.OutBack), "the select's own curve; the pin's settle adds the overshoot");
            LookSeam.Timing(FFXU.Runtime.AirshipMap.AirshipLabelState.Idle, out t, out _);
            Assert.That(t, Is.EqualTo(LookDesign.HoverOut));
        }

        // a terraced island for the route tests: flat sea at 0, cards 0.5 high stepping up to 4 at the middle of the
        // stage, every step a sharp edge (the paper look's cards; the drawn looks' relief is smoother than this)
        private static float Terraces(Vector2 uv)
        {
            float d = Vector2.Distance(uv, new Vector2(0.5f, 0.5f));
            return Mathf.Floor(Mathf.Clamp01(1f - d / 0.3f) * 8f) * 0.5f;
        }

        // the lowest clearance of a path over the ground: each segment checked every 0.02 stage units, across its width
        private static float Clearance(Vector3[] path, System.Func<Vector2, float> ground, float across)
        {
            float worst = float.MaxValue;
            for (int i = 0; i + 1 < path.Length; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / 0.02f));
                Vector2 side = new Vector2(-(b.z - a.z), b.x - a.x);
                side = side.sqrMagnitude > 1e-12f ? side.normalized * across : Vector2.zero;
                for (int k = 0; k <= n; k++)
                {
                    Vector3 p = Vector3.Lerp(a, b, k / (float)n);
                    Vector2 c = new Vector2(p.x, p.z);
                    foreach (Vector2 q in new[] { c, c + side, c - side })
                    {
                        Vector2 uv = q / LookField.StageSize + new Vector2(0.5f, 0.5f);
                        worst = Mathf.Min(worst, p.y - ground(uv));
                    }
                }
            }
            return worst;
        }

        [Test]
        public void SeamRoutesNeverPassThroughTheLand()
        {
            // catches: a route sampled too sparsely (48 points over 60 units cut through the chart's terraces), a route
            // that drapes the thread over every card (the paper's red line stepping up each terrace), an arc whose
            // cap leaves it under the land, ends that leave their places
            Vector2 from = new Vector2(0.12f, 0.2f), to = new Vector2(0.86f, 0.74f);
            var flown = LookSeam.ArchedRoute(from, to, Terraces, 0.35f, 0.18f, 0.8f, 7f);
            var laid = LookSeam.DrapedRoute(from, to, Terraces, 0.17f, 0.22f);
            Assert.That(Clearance(flown, Terraces, 0.09f), Is.GreaterThan(0.3f), "the paper thread clears every card");
            Assert.That(Clearance(laid, Terraces, 0.11f), Is.GreaterThan(0.12f), "the drawn line rides over the relief");
            Assert.That(Vector3.Distance(flown[0], LookField.Stage(from.x, from.y, Terraces(from) + 0.35f)), Is.LessThan(1e-3f));
            Assert.That(Vector3.Distance(flown[flown.Length - 1], LookField.Stage(to.x, to.y, Terraces(to) + 0.35f)), Is.LessThan(1e-3f));
            Assert.That(Vector3.Distance(laid[laid.Length - 1], LookField.Stage(to.x, to.y, Terraces(to) + 0.17f)), Is.LessThan(1e-3f));

            // the thread is one smooth arc: its height never turns up again after it starts down (no stepping)
            int turns = 0;
            for (int i = 1; i + 1 < flown.Length; i++)
            {
                float d0 = flown[i].y - flown[i - 1].y, d1 = flown[i + 1].y - flown[i].y;
                if (d0 < -1e-4f && d1 > 1e-4f) turns++;
            }
            Assert.That(turns, Is.EqualTo(0), "the thread dips and rises again");

            // a cap too low to clear the island: the thread rides over the cards there instead of through them
            var capped = LookSeam.ArchedRoute(from, to, Terraces, 0.35f, 0.18f, 0.5f, 1f);
            Assert.That(Clearance(capped, Terraces, 0.09f), Is.GreaterThan(0.3f), "a capped arc still clears the land");
        }

        [Test]
        public void SeamRouteTubeFacesOutAndDashesLeaveGaps()
        {
            // catches: a tube wound inward (culled from outside), dashes that do not leave gaps
            Vector2 from = new Vector2(0.2f, 0.3f), to = new Vector2(0.8f, 0.6f);
            var path = LookSeam.ArchedRoute(from, to, uv => 1f, 0.5f, 0.2f, 3f, 3f);
            Assert.That(path[path.Length / 2].y, Is.EqualTo(4.5f).Within(0.05f), "the arc peaks at its middle");

            var solid = new Mesh();
            var dashed = new Mesh();
            LookSeamRoutes.Tube(solid, path, 0.1f, 0f, 0f);
            LookSeamRoutes.Tube(dashed, path, 0.1f, 1.4f, 0.9f);
            Assert.That(dashed.triangles.Length, Is.GreaterThan(0));
            Assert.That(dashed.triangles.Length, Is.LessThan(solid.triangles.Length), "dashes leave gaps");
            var v = solid.vertices;
            var t = solid.triangles;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 face = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                if (face.sqrMagnitude < 1e-12f) continue;
                // outward from the path: away from the nearest centre-line point
                Vector3 centre = (v[t[i]] + v[t[i + 1]] + v[t[i + 2]]) / 3f;
                float best = float.MaxValue;
                Vector3 near = path[0];
                for (int k = 0; k + 1 < path.Length; k++)
                {
                    Vector3 ab = path[k + 1] - path[k];
                    float h = Mathf.Clamp01(Vector3.Dot(centre - path[k], ab) / Mathf.Max(ab.sqrMagnitude, 1e-9f));
                    Vector3 p = path[k] + ab * h;
                    float dd = (centre - p).sqrMagnitude;
                    if (dd < best) { best = dd; near = p; }
                }
                Assert.That(Vector3.Dot(face, centre - near), Is.GreaterThan(0f), "triangle " + i / 3);
            }
            Object.DestroyImmediate(solid);
            Object.DestroyImmediate(dashed);
        }
    }
}
