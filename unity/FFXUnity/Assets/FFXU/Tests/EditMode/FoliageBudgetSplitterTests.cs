// FFXU (lane B83, frame-leftovers): EditMode tests for FoliageBudgetSplitter on synthetic work.
using System.Collections.Generic;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class FoliageBudgetSplitterTests
    {
        [Test]
        public void SplitsUniformWorkAcrossFramesWithinBudget()
        {
            double now = 0.0;
            var splitter = new FoliageBudgetSplitter(budgetMs: 2.0, clockMs: () => now);
            var order = new List<int>();
            // 10 items at 0.7 ms each -> 3 items/frame (2.1 ms) stops right after crossing 2.0 ms:
            // frame 1: 0,1,2 (2.1 ms), frame 2: 3,4,5 (2.1 ms), frame 3: 6,7,8 (2.1 ms), frame 4: 9 (0.7 ms).
            splitter.Begin(10, i => { order.Add(i); now += 0.7; });

            var counts = new List<int>();
            while (!splitter.IsDone)
                counts.Add(splitter.Step());

            Assert.That(counts, Is.EqualTo(new[] { 3, 3, 3, 1 }));
            Assert.That(order, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
            Assert.That(splitter.FramesUsed, Is.EqualTo(4));
            Assert.That(splitter.CompletedItems, Is.EqualTo(10));
            Assert.That(splitter.RemainingItems, Is.EqualTo(0));
            Assert.That(splitter.TotalWorkMs, Is.EqualTo(7.0).Within(1e-6));
            Assert.That(splitter.MaxFrameWorkMs, Is.EqualTo(2.1).Within(1e-6));
            Assert.That(splitter.Step(), Is.EqualTo(0), "extra step after completion does nothing");
        }

        [Test]
        public void HeavySingleItemStillMakesForwardProgressWithoutBlockingNextFrame()
        {
            double now = 0.0;
            var costs = new[] { 0.4, 5.0, 0.5, 0.5, 0.5 };
            var splitter = new FoliageBudgetSplitter(budgetMs: 2.0, clockMs: () => now);
            var ran = new List<int>();
            splitter.Begin(costs.Length, i => { ran.Add(i); now += costs[i]; });

            // Frame 1: item 0 (0.4 ms < 2.0) then item 1 (5.0 ms -> total 5.4 ms >= 2.0) stops.
            Assert.That(splitter.Step(), Is.EqualTo(2));
            Assert.IsFalse(splitter.IsDone);
            // Frame 2: items 2, 3, 4 (1.5 ms total) finish cleanly.
            Assert.That(splitter.Step(), Is.EqualTo(3));
            Assert.IsTrue(splitter.IsDone);
            Assert.That(ran, Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
            Assert.That(splitter.MaxFrameWorkMs, Is.EqualTo(5.4).Within(1e-6));
        }

        [Test]
        public void ZeroItemsAndResetHandleCleanly()
        {
            double now = 0.0;
            var splitter = new FoliageBudgetSplitter(budgetMs: 2.0, clockMs: () => now);
            splitter.Begin(0, _ => Assert.Fail("should never invoke"));
            Assert.IsTrue(splitter.IsDone);
            Assert.That(splitter.Step(), Is.EqualTo(0));

            int count = 0;
            splitter.Begin(8, _ => { count++; now += 1.2; });
            Assert.That(splitter.Step(), Is.EqualTo(2));
            Assert.That(count, Is.EqualTo(2));
            splitter.Reset();
            Assert.IsTrue(splitter.IsDone);
            Assert.That(splitter.Step(), Is.EqualTo(0));
            Assert.That(count, Is.EqualTo(2), "reset cancels remaining work");
        }

        [Test]
        public void ExplicitRemainingBudgetHonoursSmallerPerFrameAllowance()
        {
            double now = 0.0;
            var splitter = new FoliageBudgetSplitter(budgetMs: 2.0, clockMs: () => now);
            splitter.Begin(6, _ => now += 0.6);

            // Caller already spent 1.0 ms earlier this frame, leaving 1.0 ms budget -> 2 items (1.2 ms >= 1.0).
            Assert.That(splitter.Step(1.0), Is.EqualTo(2));
            // Full 2.0 ms budget -> 4 items (2.4 ms >= 2.0).
            Assert.That(splitter.Step(), Is.EqualTo(4));
            Assert.IsTrue(splitter.IsDone);
            Assert.That(splitter.FramesUsed, Is.EqualTo(2));
        }
    }
}
