// FFXU (review B315): LoadFreeTiming keeps the block that cost least against the machine's faster reading beside it.
using System;
using System.Threading;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class LoadFreeTimingTests
    {
        [Test]
        public void LeastIsTheCheapestBlockAgainstTheFasterReadingBesideIt()
        {
            // the loop reads 8 before every block and 2 after it; the second block's work sleeps, the others do nothing
            int block = 0, reading = 0;
            var loop = new[] { 8.0, 2.0 };
            var least = LoadFreeTiming.Least(
                () => { if (block == 1) Thread.Sleep(250); block++; },
                blocks: 4,
                machineNow: () => loop[reading++ % loop.Length]);
            Assert.That(block, Is.EqualTo(4), "the work ran once a block");
            Assert.That(reading, Is.EqualTo(1 + 2 * 4), "the loop once to warm, then before and after each block");
            Assert.That(least.MachineMs, Is.EqualTo(2), "a slow reading of the loop alone is not a slow machine");
            Assert.That(least.WorkMs, Is.LessThan(125), "the block that slept is not the one kept");
            Assert.That(least.Ratio, Is.EqualTo(least.WorkMs / 2));
        }

        [Test]
        public void ABlocksSetupIsOutsideItsTime()
        {
            // in order: the loop once to warm, then a block each of a setup, a reading, the work and a reading. The
            // setup alone sleeps (lane B557: a fresh host a block)
            var order = new System.Text.StringBuilder();
            var least = LoadFreeTiming.Least(
                () => { order.Append("P"); Thread.Sleep(250); },
                () => order.Append("W"),
                blocks: 3,
                machineNow: () => { order.Append("M"); return 1.0; });
            Assert.That(order.ToString(), Is.EqualTo("M" + "PMWM" + "PMWM" + "PMWM"),
                "the setup of a block runs after the last block's readings and before its own");
            Assert.That(least.WorkMs, Is.LessThan(125), "the setup's time is not counted as the work's");
            Assert.That(least.MachineMs, Is.EqualTo(1));
        }

        [Test]
        public void TheMachineLoopMeasuresSomething()
        {
            double loop = LoadFreeTiming.MachineMs();
            Assert.That(loop, Is.GreaterThan(0.01), "ms of the fixed float loop");
            Assert.That(double.IsFinite(loop), Is.True);
        }
    }
}
