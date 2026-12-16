// FFXU (lane B425 review, ko-body): KoFraming.Fit against a brute-force search of every step back and widening, with the
// battle HUD's bottom panels as covered corners at UI scale 1 and 2 and at 4:3, 16:9 and 21:9. Answers the lane's open
// question: does Fit call a body "unreachable" (or pick a fit that leaves it under a corner) when some step back and
// widening within the limits would show it?
#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class KoFramingFitTests
    {
        private const float Fov = 40, Near = 1, MostBack = 54;

        /// <summary>
        /// The bottom panels as covered corners (side, inner edge x, top y; -1..1) for a frame of <paramref name="aspect"/>
        /// at UI <paramref name="scale"/>: the command menu bottom left (about 280×295 px of a 1280×720 frame at scale 1)
        /// and the party's HP panel bottom right (about 400×180 px), both growing with the scale.
        /// </summary>
        private static Vector3[] Covers(float aspect, float scale)
        {
            float height = 720, width = height * aspect;
            float menuW = 280 * scale, menuH = 295 * scale, partyW = 400 * scale, partyH = 180 * scale;
            return new[]
            {
                new Vector3(-1, -1 + 2 * Mathf.Min(menuW, width) / width, -1 + 2 * Mathf.Min(menuH, height) / height),
                new Vector3(1, 1 - 2 * Mathf.Min(partyW, width) / width, -1 + 2 * Mathf.Min(partyH, height) / height),
            };
        }

        /// <summary>
        /// Whether every point is in frame and clear of the corners at this step back and widening, with the margin of a
        /// fighter of the usual size (<see cref="KoFraming.MarginFor"/>, in world units across the view) plus
        /// <paramref name="slack"/> such units to spare.
        /// </summary>
        private static bool Seen(Vector3[] points, Vector3[] covers, float m00, float m11, float back, float wider, float slack)
        {
            float margin = KoFraming.MarginFor(KoFraming.UsualSize) + slack;
            foreach (var p in points)
            {
                float d = p.z + back;
                if (d < 2 * Near) return false;
                float x = m00 / wider * p.x / d, y = m11 / wider * p.y / d;
                float across = m00 / wider * margin / d, up = m11 / wider * margin / d;
                if (Mathf.Abs(x) + across > 1 || Mathf.Abs(y) + up > 1) return false;
                foreach (var c in covers)
                {
                    float inner = c.y - c.x * across, top = c.z + up;
                    bool acrossCorner = c.x < 0 ? x < inner : x > inner;
                    if (acrossCorner && y < top) return false;
                }
            }
            return true;
        }

        [Test]
        public void FitFindsEveryReachableFramingUnderTheHudCornersAtEveryAspectAndUiScale()
        {
            var random = new System.Random(425);
            var log = new StringBuilder();
            int cases = 0, reachable = 0, missed = 0, wrong = 0, overLimit = 0;
            foreach (float aspect in new[] { 4f / 3, 16f / 9, 21f / 9 })
            foreach (float scale in new[] { 1f, 2f })
            {
                var covers = Covers(aspect, scale);
                var proj = Matrix4x4.Perspective(Fov, aspect, Near, 2000);
                float m00 = proj.m00, m11 = proj.m11, mostWider = KoFraming.WiderLimit(Fov);
                int localMissed = 0, localWrong = 0, localCases = 0;
                for (int k = 0; k < 400; k++)
                {
                    // a lying body: 8 capsule ends within a body size of a spot somewhere low in front of the camera
                    var at = new Vector3((float)(random.NextDouble() * 2 - 1) * 45, (float)(random.NextDouble() * 2 - 1.3) * 22,
                        20 + (float)random.NextDouble() * 60);
                    var points = new Vector3[8];
                    for (int i = 0; i < points.Length; i++)
                        points[i] = at + new Vector3((float)random.NextDouble() * 16 - 8, (float)random.NextDouble() * 3, (float)random.NextDouble() * 16 - 8);
                    bool fit = KoFraming.Fit(Vector3.zero, Quaternion.identity, m00, 0, m11, 0, Near, points, points.Length, covers, covers.Length,
                        MostBack, mostWider, out float back, out float wider);
                    // brute force: is any step back and widening within the limits enough (a quarter of a unit to spare
                    // beyond the margin, so a framing exactly on an edge doesn't count)?
                    bool any = false;
                    for (int w = 0; w <= 60 && !any; w++)
                    for (int b = 0; b <= 216 && !any; b++)
                        any = Seen(points, covers, m00, m11, MostBack * b / 216f, 1 + (mostWider - 1) * w / 60f, .25f);
                    cases++; localCases++;
                    if (any) reachable++;
                    if (any && !fit) { missed++; localMissed++; }
                    // what Fit picks is seen with a little less than the margin (its nearest part sits right at it)
                    if (fit && (!Seen(points, covers, m00, m11, back, wider, -.05f)))
                    {
                        wrong++; localWrong++;
                        if (back > MostBack + 1e-2f) overLimit++;
                    }
                    if ((any && !fit) || (fit && !Seen(points, covers, m00, m11, back, wider, -.002f)))
                        if (log.Length < 3000)
                            log.Append(string.Format(CultureInfo.InvariantCulture,
                                "aspect {0:F2} scale {1}: body at ({2:F1}, {3:F1}, {4:F1}) fit {5} back {6:F1} wider {7:F3}; brute force {8}\n",
                                aspect, scale, at.x, at.y, at.z, fit, back, wider, any));
                }
                log.Insert(0, string.Format(CultureInfo.InvariantCulture, "aspect {0:F2} UI scale {1}: {2} cases, missed {3}, wrong {4}\n",
                    aspect, scale, localCases, localMissed, localWrong));
            }
            TestContext.WriteLine(log.ToString());
            Debug.Log("ko framing fit:\n" + log);
            Assert.That(reachable, Is.GreaterThan(cases / 4), "the cases exercise reachable framings");
            Assert.That(missed, Is.EqualTo(0), $"Fit called a reachable body unreachable ({missed} of {cases}):\n{log}");
            Assert.That(wrong, Is.EqualTo(0), $"Fit's framing left a point out or under a corner ({wrong} of {cases}, {overLimit} past the step-back limit):\n{log}");
        }
    }
}
