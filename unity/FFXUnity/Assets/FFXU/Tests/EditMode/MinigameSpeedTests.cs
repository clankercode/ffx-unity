using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B163: game speed ×1 while a timed mini-game runs (<see cref="MinigameSpeed"/>). A fake game takes each speed
    /// the rule sets; the saved setting is never part of it.
    /// </summary>
    public sealed class MinigameSpeedTests
    {
        private sealed class Fake
        {
            public readonly MinigameSpeed Rule = new MinigameSpeed();
            public double Speed = 1;
            public double Now;
            public MinigameSpeed.Action Frame(int reason, double dt = 1.0 / 60)
            {
                Now += dt;
                var a = Rule.Tick(reason, Speed, Now, out double target);
                if (a != MinigameSpeed.Action.None) Speed = target;
                return a;
            }
            public void Quiet(double seconds)
            {
                for (double t = 0; t < seconds; t += 0.1) Frame(0, 0.1);
            }
        }

        [Test]
        public void TheJechtShotAtX2DropsToX1AndTheSpeedComesBack()
        {
            var g = new Fake { Speed = 2 };
            Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(1));
            Assert.AreEqual(1, g.Speed);
            Assert.AreEqual(2, g.Rule.Saved);
            for (int i = 0; i < 300; i++) Assert.AreEqual(MinigameSpeed.Action.None, g.Frame(1));
            Assert.AreEqual(1, g.Speed, "held at x1 while it runs");
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(2, g.Speed, "the player's x2 comes back");
            Assert.IsFalse(g.Rule.Held);
        }

        [Test]
        public void ABriefGapBetweenAttemptsKeepsX1()
        {
            var g = new Fake { Speed = 4 };
            g.Frame(1);
            g.Quiet(MinigameSpeed.ReleaseSeconds - 0.5);
            Assert.AreEqual(1, g.Speed, "not back yet");
            g.Frame(1);
            g.Quiet(MinigameSpeed.ReleaseSeconds - 0.5);
            Assert.AreEqual(1, g.Speed, "the gap restarted with the second attempt");
            g.Quiet(1);
            Assert.AreEqual(4, g.Speed);
        }

        [Test]
        public void SpeedsAtOrBelowX1AreLeftAlone()
        {
            foreach (double s in new[] { 0.25, 0.5, 1.0 })
            {
                var g = new Fake { Speed = s };
                Assert.AreEqual(MinigameSpeed.Action.None, g.Frame(2));
                Assert.AreEqual(s, g.Speed);
                g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
                Assert.AreEqual(s, g.Speed);
                Assert.IsFalse(g.Rule.Held);
            }
        }

        [Test]
        public void ASpeedThePlayerChoseDuringTheMinigameIsKept()
        {
            var g = new Fake { Speed = 2 };
            g.Frame(3);
            g.Speed = 1.5; // the player pressed a speed key during the match
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(1.5, g.Speed, "never overwritten with the old speed");
            Assert.IsFalse(g.Rule.Held);
        }

        [Test]
        public void ResetForgetsTheHoldWithoutRestoring()
        {
            var g = new Fake { Speed = 8 };
            g.Frame(4);
            g.Rule.Reset();
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(1, g.Speed);
            g.Speed = 8;
            Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(4), "a new hold starts fresh");
        }

        [Test]
        public void ReasonsHaveNames()
        {
            Assert.AreEqual("a raw-pad loop", MinigameSpeed.ReasonName(1));
            Assert.AreEqual("an Overdrive window", MinigameSpeed.ReasonName(2));
            Assert.AreEqual("a booster map", MinigameSpeed.ReasonName(3));
            Assert.AreEqual("booster magic", MinigameSpeed.ReasonName(4));
            Assert.AreEqual("a game clock", MinigameSpeed.ReasonName(5));
            Assert.AreEqual("a blitzball match", MinigameSpeed.ReasonName(6));
            Assert.AreEqual("a challenge loop", MinigameSpeed.ReasonName(7));
            Assert.AreEqual("a patrol", MinigameSpeed.ReasonName(8));
            Assert.AreEqual("the conveyor", MinigameSpeed.ReasonName(9));
            Assert.AreEqual("none", MinigameSpeed.ReasonName(0));
        }
    }
}
