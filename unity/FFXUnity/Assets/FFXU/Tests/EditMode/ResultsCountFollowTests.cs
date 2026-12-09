using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B182: the results screen's bars and amounts follow the game's count at its own speed, so a count the game
    /// moves 60 times a second (×2, often two updates in a frame and none in the next) shows an even motion every frame
    /// rather than a step and a stop per update.
    /// </summary>
    public sealed class ResultsCountFollowTests
    {
        [TearDown]
        public void Restore() => CountFollow.Legacy = false;

        /// <summary>
        /// Drives a follower at 144 fps while the game moves the count by <paramref name="perUpdate"/> at 60 updates a
        /// second, delivered in bursts as a frame-paced host does; returns the distance moved in each frame of the count.
        /// </summary>
        private static List<float> Run(CountFollow f, float perUpdate, int updates)
        {
            const double frame = 1.0 / 144, update = 1.0 / 60;
            var steps = new List<float>();
            f.Aim(0f);
            double t = 0, nextUpdate = 0;
            float value = 0f;
            int sent = 0;
            while (sent < updates || f.Shown < f.Target)
            {
                t += frame;
                // the game's updates are seen at frame starts: none, one or two per frame
                while (sent < updates && nextUpdate <= t) { value += perUpdate; sent++; nextUpdate += update; f.Aim(value); }
                float was = f.Shown;
                f.Step((float)frame);
                steps.Add(f.Shown - was);
                if (steps.Count > 2000) break;
            }
            return steps;
        }

        [Test]
        public void ASteadyCountMovesEveryFrameAtAnEvenSpeed()
        {
            var steps = Run(new CountFollow(), 0.004f, 120);
            // settle past the first update window, then look at the steady part
            var mid = steps.GetRange(60, steps.Count - 120);
            int stalls = 0; double sum = 0, sq = 0;
            foreach (var s in mid) { if (s <= 1e-6f) stalls++; sum += s; sq += s * s; }
            double mean = sum / mid.Count, cv = Math.Sqrt(Math.Max(0, sq / mid.Count - mean * mean)) / mean;
            Assert.That(stalls, Is.EqualTo(0), "no frame of a running count stands still");
            Assert.That(cv, Is.LessThan(0.25), "each frame moves about the same distance");
        }

        private static double Spread(List<float> steps)
        {
            var mid = steps.GetRange(60, steps.Count - 120);
            double sum = 0, sq = 0;
            foreach (var s in mid) { sum += s; sq += s * s; }
            double mean = sum / mid.Count;
            return Math.Sqrt(Math.Max(0, sq / mid.Count - mean * mean)) / mean;
        }

        [Test]
        public void ItMovesMoreEvenlyThanTheOldEase()
        {
            CountFollow.Legacy = true;
            double before = Spread(Run(new CountFollow(), 0.004f, 120));
            CountFollow.Legacy = false;
            double after = Spread(Run(new CountFollow(), 0.004f, 120));
            Assert.That(after, Is.LessThan(before), $"spread per frame {after:F3} vs the old ease's {before:F3}");
        }

        [Test]
        public void ItKeepsUpWithTheCountAndLandsOnIt()
        {
            var f = new CountFollow();
            var steps = Run(f, 0.004f, 120);
            Assert.That(f.Shown, Is.EqualTo(f.Target), "it lands on the count");
            // 120 updates at 60 a second are 2 s; it ends within a few frames of the count (no long tail)
            Assert.That(steps.Count, Is.LessThan(2.0 * 144 + 30));
        }

        [Test]
        public void ASkipOrADropShowsAtOnce()
        {
            var f = new CountFollow();
            f.Aim(0.1f);
            f.Aim(0.9f);
            Assert.That(f.Shown, Is.EqualTo(0.9f), "a skipped count shows its end in the same frame");
            f.Aim(0.2f);
            Assert.That(f.Shown, Is.EqualTo(0.2f), "a value going down (a new count) is not animated backwards");
            f.Reset();
            Assert.That(f.Fresh, Is.True);
        }

        [Test]
        public void AFirstSmallStepCatchesUpQuickly()
        {
            // with no speed measured yet (one update), it closes the gap within the catch-up time
            var f = new CountFollow();
            f.Aim(0f);
            f.Aim(0.05f);
            float t = 0f;
            while (f.Shown < f.Target && t < 1f) { f.Step(1f / 144); t += 1f / 144; }
            Assert.That(t, Is.LessThanOrEqualTo(CountFollow.CatchUp + 0.01f));
        }
    }
}
