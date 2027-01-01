// FFXU (lane B543, flakes-244): deciding that nothing of a thing is kept alive.
using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B543: what a test that asks "is nothing of it kept alive?" collects. One round is <c>GC.Collect()</c>, its
    /// finalizers and a collection again. A reference that is really kept (a rooted field, an event, a cache) is alive
    /// after every round. What is not kept, but still named for a moment by the editor's own threads (a work item the
    /// thread pool has not run yet, a callback on its way) is not: it clears when they have run.
    /// <para>
    /// Release 244's full run found one of ten reloaded mods alive after one round
    /// (<c>ModdingTests.TasksGoWithTheirModOverManyReloads</c>, a hundred of them then); 240 runs of it under a load of
    /// 40 to 90, and every run alone, found none. So the test asks for a few rounds, a breath apart, and fails on what
    /// is alive after them: a leak never clears, whatever the rounds.
    /// </para>
    /// </summary>
    internal static class Garbage
    {
        /// <summary>How long the editor's threads get between rounds to run what they were holding (ms).</summary>
        internal const int BreathMs = 20;

        /// <summary>
        /// How many of <paramref name="weak"/> are still alive once nothing more is collected: up to
        /// <paramref name="rounds"/> rounds, stopping at the first after which none survive. <paramref name="taken"/> is
        /// the number of rounds it took.
        /// </summary>
        internal static int AliveAfter(IReadOnlyList<WeakReference> weak, int rounds, out int taken)
        {
            taken = 0;
            int alive, first = 0;
            do
            {
                if (taken > 0) Thread.Sleep(BreathMs);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                taken++;
                alive = 0;
                foreach (var reference in weak) if (reference.IsAlive) alive++;
                if (taken == 1) first = alive;
            } while (alive > 0 && taken < rounds);
            if (taken > 1)
                TestContext.WriteLine("garbage: " + first + " of " + weak.Count + " weak reference(s) alive after one round; "
                    + alive + " after " + taken + " round(s) of collection, a breath apart");
            return alive;
        }
    }
}
